using System.Diagnostics;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Shell;
using Microsoft.UI.Dispatching;

namespace BetterClipboard.App;

/// <summary>Windows asking BetterClipboard to close: the app exits at once (CLAUDE.md §2.82).</summary>
/// <remarks>
/// <para>
/// <b>Why.</b> Before it updates or removes a package, Windows asks every running process of it to close: it sends its
/// top-level windows <c>WM_QUERYENDSESSION</c>, then <c>WM_ENDSESSION</c>, both with <c>ENDSESSION_CLOSEAPP</c>, and ends a
/// process that is still there about 30 s later. The Microsoft Store counts that end as a hang: the two hangs it reported
/// for the week of 2026-11-28 were most likely BetterClipboard ignoring the request (the reports carry no stack)
/// [reproduced on Windows 11 26200: the running 1.2.13.0 was ended 35.8 s into an update to 1.2.14.0, and 31.2 s into its
/// removal, each with an "Application Hang" event 1002]. Installers that use the Restart Manager ask the same way.
/// </para>
/// <para>
/// <b>How.</b> The tray icon's hidden window is BetterClipboard's one top-level window for the app's whole run, so it hears
/// the request (<see cref="TrayIcon.CloseRequested"/>; a <c>WM_CLOSE</c> sent to it counts too); the exit goes to the UI
/// thread at high priority, the usual <see cref="ExitAsync"/> [verified: the process ended 0.5 s after the request, with
/// exit code 0 and no hang event]. After an update the Microsoft Store edition comes back by itself: Windows starts the new
/// version again, in the tray (<c>PackagedRestart</c>, CLAUDE.md §2.47). <c>taskkill</c> without <c>/F</c> is no such
/// request: it closes only visible windows, which here is the panel, and the panel takes that like Alt+F4.
/// </para>
/// <para>
/// <b>The deadline.</b> An exit that stalls (a UI thread that never runs the queued exit, a teardown that waits forever)
/// would still be ended by Windows and counted as a hang, so a request also starts a timer on the thread pool, independent
/// of the UI thread, that ends the process <see cref="CloseRequestDeadline"/> later. It ends it with
/// <c>TerminateProcess</c>: no error report, and nothing more that could stall. Queued captures not yet stored by then are
/// lost, as they would be when Windows ends the process.
/// </para>
/// <para>
/// <b>Before the tray icon exists</b> (the Microsoft Store edition's setup: its welcome, the move from another copy, the
/// language picker) a request reaches only those windows. WinUI closes them on it [verified 2026-12-05 on Windows 11
/// 26200, updates by <c>Add-AppxPackage -ForceApplicationShutdown</c>]: the welcome counts that as "Not now" and the setup
/// quits (exit code 0, 2 to 3 s into the update, no hang event). The language picker counted it as the user's answer and
/// saved the language; it now tells Windows' close apart (<c>LanguageWindow.ClosedByWindows</c>), saves nothing, and
/// asks for the exit here itself (<see cref="TakeCloseRequest"/>, which takes it once whoever asks).
/// </para>
/// <para>
/// <b>Not covered.</b> A move from another copy under way when Windows asks (not tried). A process that Modern Standby
/// keeps suspended cannot answer at all.
/// </para>
/// </remarks>
public sealed partial class AppController
{
    /// <summary>
    /// How long an exit Windows asked for may take before the process ends itself: well inside the ~30 s after which Windows
    /// ends it and the Microsoft Store counts a hang, and far beyond the second or two an exit takes.
    /// </summary>
    internal static readonly TimeSpan CloseRequestDeadline = TimeSpan.FromSeconds(15);

    /// <summary>1 once a close request was taken (any thread): the exit is asked for and the deadline started once.</summary>
    private int closeRequestTaken;

    /// <summary>The deadline's timer (<see cref="CloseRequestDeadline"/>), kept here so it cannot be collected before it fires.</summary>
    private Timer? closeRequestDeadlineTimer;

    /// <summary>
    /// Listens for Windows' request to close the app on the tray icon's window, and takes a request that came before
    /// anyone listened (to a silent restart's icon, while this process was still starting).
    /// </summary>
    /// <param name="icon">The tray icon the app keeps for its whole run.</param>
    /// <remarks>
    /// The handler runs on the tray thread and only queues: the exit disposes the icon, which waits for that very thread
    /// (<see cref="TrayIcon.CloseRequested"/>'s footgun). A request raised between the subscription and the check is seen
    /// twice and taken once (<see cref="TakeCloseRequest"/>).
    /// </remarks>
    private void WatchCloseRequests(TrayIcon icon)
    {
        icon.CloseRequested += (_, reason) => TakeCloseRequest(reason, cameEarlier: false);
        if (icon.CloseRequest is { } earlier)
        {
            TakeCloseRequest(earlier, cameEarlier: true);
        }
    }

    /// <summary>
    /// Takes Windows' close request once: starts the deadline and queues the exit to the UI thread. Any thread; never blocks.
    /// Asked by the tray icon (its thread) and by the language picker that Windows closed (the UI thread).
    /// </summary>
    /// <param name="reason">What Windows sent (content-free), for the log.</param>
    /// <param name="cameEarlier">
    /// The request came before this process listened: its icon could log nothing then (a silent restart's icon is made
    /// before the log is set up), so it is logged here.
    /// </param>
    private void TakeCloseRequest(string reason, bool cameEarlier)
    {
        if (Interlocked.Exchange(ref closeRequestTaken, 1) != 0)
        {
            return;
        }

        if (cameEarlier)
        {
            AppLog.Info($"Windows asked BetterClipboard to close ({reason}) while it was starting: exiting.");
        }

        // Before the deadline exists: an exit that stalls and is ended by it is meant too, and must not be taken for a crash
        // (AppController.CrashRecovery.cs). Only the stop here: the rest of crash recovery belongs to the UI thread.
        SignalCrashWatchStop();

        // First, so a UI thread that never gets to the exit (stuck, or already torn down) cannot keep the process past it.
        closeRequestDeadlineTimer = new Timer(_ => EndStalledExit(reason), null, CloseRequestDeadline, Timeout.InfiniteTimeSpan);

        // High priority: ahead of a list refresh or thumbnail decodes queued meanwhile. ExitAsync ignores a second call, so a
        // user's Exit at the same moment is harmless. A queue that is already gone means the app is ending anyway.
        ui.TryEnqueueGuarded(DispatcherQueuePriority.High, () => _ = ExitAsync());
    }

    /// <summary>
    /// The deadline: the exit Windows asked for did not end the process in time, so the process ends itself before Windows
    /// does (which the Microsoft Store would count as a hang). Runs on a thread-pool thread.
    /// </summary>
    /// <param name="reason">What Windows sent, for the log.</param>
    private static void EndStalledExit(string reason)
    {
        AppLog.Warn($"The exit Windows asked for ({reason}) did not finish within {CloseRequestDeadline.TotalSeconds:0} s: ending the process now, before Windows does.");

        // The log's lines are written as they come; closing it here only lets go of the file before the end.
        AppLog.Shutdown();

        // TerminateProcess on this process: no Windows Error Reporting (Environment.FailFast would file a crash), and no exit
        // handlers, finalizers or XAML teardown that could stall a second time.
        Process.GetCurrentProcess().Kill();
    }
}
