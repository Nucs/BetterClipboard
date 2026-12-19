using System.Diagnostics;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Shell;
using Microsoft.UI.Dispatching;

namespace BetterClipboard.App;

/// <summary>
/// Windows, or another program, asking BetterClipboard to close: the app exits at once, and no exit may stall past a
/// deadline (CLAUDE.md §2.82).
/// </summary>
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
/// version again, in the tray (<c>PackagedRestart</c>, CLAUDE.md §2.47).
/// </para>
/// <para>
/// <b>Another program closing the panel's window</b> (since 2026-12-13). Task Manager's <em>End task</em>, <c>taskkill</c>
/// without <c>/F</c> and a script's <c>CloseMainWindow</c> close only visible windows, which here is the panel (cloaked, but
/// shown, CLAUDE.md §2.27). The panel used to take every close like Alt+F4 and stay, so Task Manager waited for a window
/// that never went, logged an "Application Hang" (event 1002) and then ended the process: a hang in the Microsoft Store's
/// count [verified on Windows 11 26200, 2026-12-13]. The panel now tells the user's close from another program's
/// (<see cref="WindowCloseWatch"/>): the user's (Alt+F4, the system menu) still only puts the panel away; another program's
/// lets the window go and asks for the exit here (<see cref="PanelClosedFromOutside"/>). Task Manager ends the process 40 to
/// 50 ms after its windows went, so that exit seldom gets far; an open editor's change is queued for writing inside the
/// close, before that end can come.
/// </para>
/// <para>
/// <b>Windows closing the panel's window</b> (since 2026-12-13). During a package update Windows closes the panel's window
/// too, about 2 ms after the tray icon agreed to close, and that close reads like another program's to the panel's close
/// watch [verified on Windows 11 26200 with the Microsoft Store edition 1.2.17.0, updated by <c>Add-AppxPackage
/// -ForceApplicationShutdown</c>: the log blamed "another program"]. So the panel weighs what the app heard of Windows'
/// end, its own window's (<see cref="EndSessionWatch"/>) and the tray icon's (<see cref="WindowsEndSession"/>): while
/// Windows ends the app or the session, every close of the panel goes, also one that reads like the user's, and is
/// counted as Windows' (<see cref="WindowCloseWatch.Attribute"/>).
/// </para>
/// <para>
/// <b>The deadline.</b> An exit that stalls (a UI thread that never runs the queued exit, a teardown that waits forever, a
/// process that does not end after <c>Application.Exit</c>) would be ended by Windows and counted as a hang when Windows
/// asked for it, and until then it holds the instance lock, so a new start only signals the dying process. So every exit
/// starts a timer on the thread pool, independent of the UI thread, that ends the process <see cref="ExitDeadline"/> later
/// (<see cref="StartExitDeadline"/>): a close request when it is taken, every other exit (the tray's Exit, <c>--exit</c>,
/// an update's installer, a restart) when <see cref="ExitAsync"/> begins. It ends it with <c>TerminateProcess</c>: no error
/// report, and nothing more that could stall. Queued captures not yet stored by then are lost, as they would be when
/// Windows ends the process.
/// </para>
/// <para>
/// <b>Before the tray icon exists</b> (the Microsoft Store edition's setup: its welcome, the move from another copy, the
/// language picker) a request reaches only those windows. WinUI closes them on it [verified 2026-12-05 on Windows 11
/// 26200, updates by <c>Add-AppxPackage -ForceApplicationShutdown</c>]: the welcome counts that as "Not now" and the setup
/// quits (exit code 0, 2 to 3 s into the update, no hang event). The language picker counted it as the user's answer and
/// saved the language; it now tells Windows' close, and another program's, apart (<c>LanguageWindow.ClosedFromOutside</c>),
/// saves nothing, and asks for the exit here itself (<see cref="TakeCloseRequest"/>, which takes it once whoever asks).
/// The setup's window refused every close while a check or the move ran, Windows' and Task Manager's included; since
/// 2026-12-13 it refuses only the user's and asks for the exit on the others (<see cref="SetupClosedFromOutside"/>).
/// </para>
/// <para>
/// <b>Not covered.</b> A process that Modern Standby keeps suspended cannot answer at all.
/// </para>
/// </remarks>
public sealed partial class AppController
{
    /// <summary>
    /// How long an exit may take before the process ends itself: well inside the ~30 s after which Windows ends a process
    /// that did not answer its close request (and the Microsoft Store counts a hang), and far beyond the second or two an
    /// exit takes.
    /// </summary>
    internal static readonly TimeSpan ExitDeadline = TimeSpan.FromSeconds(15);

    /// <summary>
    /// 1 once a close request was taken (any thread): the exit is asked for once. Read through <see cref="ClosingDown"/>.
    /// </summary>
    private int closeRequestTaken;

    /// <summary>
    /// The exit's deadline (<see cref="ExitDeadline"/>), set once by <see cref="StartExitDeadline"/> and kept here so the
    /// timer cannot be collected before it fires.
    /// </summary>
    private Timer? exitDeadlineTimer;

    /// <summary>
    /// Whether the app is on its way out: <see cref="ExitAsync"/> began, or an exit was asked for and waits in the UI
    /// thread's queue (a close request taken by <see cref="TakeCloseRequest"/>, on any thread). Everything that would start
    /// new work or open a window asks this, not <c>exiting</c> alone.
    /// </summary>
    /// <remarks>
    /// Two flags, because a request cannot set <c>exiting</c>: <see cref="ExitAsync"/> takes a set <c>exiting</c> for an
    /// exit under way and returns, so the exit the request queued would never run. Between the request and that exit (a
    /// moment: it is queued at high priority) a shortcut, a queued warm-up or a restart would otherwise build a new panel
    /// for the exit to tear down at once, or open a window over it.
    /// </remarks>
    private bool ClosingDown => exiting || Volatile.Read(ref closeRequestTaken) != 0;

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
    /// What the tray icon's window has heard of Windows ending this app or the session (<see cref="TrayIcon.EndSession"/>),
    /// or nothing while no icon exists (the Microsoft Store edition's setup, the moments before the start creates it). The
    /// clipboard panel weighs it with its own window's state when its window is closed (CLAUDE.md §2.82).
    /// </summary>
    internal EndSessionState WindowsEndSession => tray?.EndSession ?? default;

    /// <summary>
    /// The panel's window was closed from outside, and the window let it close: by Windows ending the app or the session (a
    /// package update or removal, an installer, a sign-out), or by another program (Task Manager's <em>End task</em>,
    /// <c>taskkill</c> without <c>/F</c>, a script's <c>CloseMainWindow</c>). BetterClipboard exits (CLAUDE.md §2.82). UI
    /// thread, called from inside that close.
    /// </summary>
    /// <param name="byWindows">
    /// Windows closed it while ending the app or the session; <see langword="false"/> when another program did. Only the
    /// reason's words differ (the panel logs which it was).
    /// </param>
    /// <remarks>
    /// <para>
    /// The panel is forgotten at once: its window is going away, so nothing may reach for it any more (the exit's teardown,
    /// a shortcut pressed meanwhile). From here on the gates read <see cref="ClosingDown"/>, so no new panel is built
    /// either.
    /// </para>
    /// <para>
    /// The exit itself is queued (<see cref="TakeCloseRequest"/>), never run inside the close: the close's message must end
    /// quickly, since Task Manager counts a window that has not gone within about 0.75 s as hung. The crash watcher gets its
    /// stop before anything else (in <see cref="TakeCloseRequest"/>), so the end Task Manager brings 40 to 50 ms after the
    /// windows went (exit code 1) is never started again either way.
    /// </para>
    /// </remarks>
    internal void PanelClosedFromOutside(bool byWindows)
    {
        flyout = null;

        // When the tray icon heard Windows first, its own close request may already be taken (TakeCloseRequest runs once):
        // this reason then changes nothing, and the log keeps the tray's line.
        TakeCloseRequest(
            byWindows ? "Windows closed the panel's window" : "another program closed the panel's window",
            cameEarlier: false);
    }

    /// <summary>
    /// The Microsoft Store edition's setup window was closed from outside: by Windows ending the app or the session (an
    /// update or removal of this edition, a sign-out), or by another program (Task Manager's <em>End task</em>,
    /// <c>taskkill</c> without <c>/F</c>, a script's <c>CloseMainWindow</c>). BetterClipboard exits (CLAUDE.md §2.82). UI
    /// thread, called from inside that close, after the window answered its waiting steps with "quit".
    /// </summary>
    /// <param name="byAnotherProgram">
    /// Another program closed it; <see langword="false"/> when Windows did. Only the log's words and the reason differ.
    /// </param>
    /// <remarks>
    /// <para>
    /// The exit is asked for here and not left to the setup's own way out (the step that waits for a button quits, then
    /// <see cref="QuitSetupAsync"/> exits): a check or a move under way waits for no button, and would keep the process
    /// for seconds past its window (an uninstall runs Windows PowerShell), which Windows counts as a hang about 30 s after
    /// its question. No tray icon exists yet to hear Windows either. The exit is queued at high priority and takes the
    /// move with it: what it copied stays marked unfinished, and the next start settles it (CLAUDE.md §2.47).
    /// </para>
    /// <para>
    /// The setup's window stays in its field: a closed window ignores what it is asked, and the setup's own code still
    /// holds on to it for a moment (<see cref="ExitAsync"/>'s closes).
    /// </para>
    /// </remarks>
    internal void SetupClosedFromOutside(bool byAnotherProgram)
    {
        if (byAnotherProgram)
        {
            AppLog.Info("Another program closed the Microsoft Store edition's setup window (Task Manager's End task, taskkill, a script's CloseMainWindow): BetterClipboard exits; a move under way is settled at the next start.");
            TakeCloseRequest("another program closed the setup's window", cameEarlier: false);
        }
        else
        {
            AppLog.Info("Windows closed the Microsoft Store edition's setup window (it is ending BetterClipboard or the session: an update, a removal, a sign-out): BetterClipboard exits; a move under way is settled at the next start.");
            TakeCloseRequest("Windows closed the setup's window", cameEarlier: false);
        }
    }

    /// <summary>
    /// Takes a request to close the app once: starts the deadline and queues the exit to the UI thread. Any thread; never
    /// blocks. Asked by the tray icon for Windows (its thread), and on the UI thread by the language picker and the
    /// Microsoft Store edition's setup window that Windows or another program closed, and by the panel whose window
    /// Windows or another program closed.
    /// </summary>
    /// <param name="reason">What asked (content-free), for the log.</param>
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
        StartExitDeadline(reason);

        // High priority: ahead of a list refresh or thumbnail decodes queued meanwhile. ExitAsync ignores a second call, so a
        // user's Exit at the same moment is harmless. A queue that is already gone means the app is ending anyway.
        ui.TryEnqueueGuarded(DispatcherQueuePriority.High, () => _ = ExitAsync());
    }

    /// <summary>
    /// Starts the exit's deadline once (any thread): <see cref="ExitDeadline"/> from now, a thread-pool timer ends the
    /// process if the exit has not (<see cref="EndStalledExit"/>). A later call (the exit that a close request queued)
    /// keeps the first timer and its reason.
    /// </summary>
    /// <param name="reason">What began the exit (content-free), for the log line the deadline writes.</param>
    private void StartExitDeadline(string reason)
    {
        // Made stopped and started only once it is the one kept: two callers at the same moment (the tray thread and the
        // UI thread) leave one running timer, and the other is disposed before it could fire.
        var timer = new Timer(_ => EndStalledExit(reason), null, Timeout.Infinite, Timeout.Infinite);
        if (Interlocked.CompareExchange(ref exitDeadlineTimer, timer, null) is null)
        {
            timer.Change(ExitDeadline, Timeout.InfiniteTimeSpan);
        }
        else
        {
            timer.Dispose();
        }
    }

    /// <summary>
    /// The deadline: the exit did not end the process in time, so the process ends itself, before Windows ends it (which
    /// the Microsoft Store would count as a hang) and before a new start waits on it. Runs on a thread-pool thread.
    /// </summary>
    /// <param name="reason">What began the exit, for the log.</param>
    private static void EndStalledExit(string reason)
    {
        // Never let an exception out of here: one that leaves a timer's callback ends the process as a crash, with an error
        // report that the Microsoft Store counts. The log swallows I/O failures by itself; this covers anything else.
        try
        {
            AppLog.Warn($"An exit did not finish within {ExitDeadline.TotalSeconds:0} s ({reason}): ending the process now, before Windows ends it as hung or a new start waits on it.");

            // The log's lines are written as they come; closing it here only lets go of the file before the end.
            AppLog.Shutdown();
        }
        catch (Exception)
        {
            // Nothing to report to: the end below matters more than the line.
        }

        // TerminateProcess on this process: no Windows Error Reporting (Environment.FailFast would file a crash), and no exit
        // handlers, finalizers or XAML teardown that could stall a second time.
        Process.GetCurrentProcess().Kill();
    }
}
