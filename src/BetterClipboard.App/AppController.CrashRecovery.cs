using System.ComponentModel;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Settings;
using BetterClipboard.Windows.Diagnostics;
using BetterClipboard.Windows.Input;
using Microsoft.UI.Dispatching;

namespace BetterClipboard.App;

/// <summary>
/// Crash recovery (CLAUDE.md §2.85): the app's side of the crash watcher, a small process of this program that starts
/// BetterClipboard again after a crash or a minute without an answer, unless it crashed five times within ten minutes.
/// </summary>
/// <remarks>
/// <para>
/// <b>When it runs.</b> From the end of the start (<see cref="StartCrashRecovery"/>, once storage, capture, the shortcuts
/// and the tray run) until the exit, while Settings › App › <em>Restart after a crash</em> is on (the default). A start the
/// watcher made after a crash adopts that watcher, so its count of crashes goes on; every other start makes its own.
/// </para>
/// <para>
/// <b>Every deliberate exit tells the watcher first:</b> <see cref="ExitAsync"/> stops crash recovery right after it marks the
/// app as exiting, and Windows' close request (<see cref="TakeCloseRequest"/>) does so on the tray thread before it queues
/// the exit, so an exit that stalls and is ended by its deadline is not taken for a crash either. Quitting from the tray, an
/// update, the silent restart after Settings, <em>Restart now</em> and a newer copy taking over all go through
/// <see cref="ExitAsync"/>. An end without it (a crash, Task Manager) is the watcher's to judge.
/// </para>
/// <para>
/// <b>The heartbeat</b> is a <see cref="DispatcherQueueTimer"/> on the UI thread: it beats only while the UI thread runs its
/// queue, which is what a frozen app no longer does. Footgun: work that holds the UI thread for a minute or longer is ended
/// as a freeze; such work belongs on the thread pool anyway.
/// </para>
/// <para>
/// <b>The panel comes back only where it was.</b> The panel tells the link when it is presented and put away
/// (<see cref="NotePanelOnScreen"/>), and the link mirrors that in the panel event, which the watcher reads once the app
/// ended: a restart shows the panel again only when it was on screen at the first crash or freeze within the span, through
/// <see cref="CrashWatch.RestorePanelSwitch"/> and <see cref="RestorePanelAfterCrash"/>; every other restart stays in the
/// notification area. A link that starts while the panel shows (the setting turned on beside a pinned panel) is told at once
/// (<see cref="Follow"/>).
/// </para>
/// </remarks>
public sealed partial class AppController
{
    /// <summary>
    /// The link to the watcher while crash recovery runs; <see langword="null"/> otherwise. Written on the UI thread, read
    /// on the tray thread too (<see cref="TakeCloseRequest"/>), so it goes through <see cref="Volatile"/>.
    /// </summary>
    private CrashWatchLink? crashWatch;

    /// <summary>The heartbeat's timer (UI thread); <see langword="null"/> while crash recovery does not run.</summary>
    private DispatcherQueueTimer? crashBeatTimer;

    /// <summary>
    /// Whether the start got as far as crash recovery: until then a change of the setting starts nothing (the Microsoft Store
    /// edition's setup can change settings before the app runs, CLAUDE.md §2.47).
    /// </summary>
    private bool crashRecoveryReady;

    /// <summary>
    /// Starts crash recovery at the end of the start (see the class remarks): adopts the watcher that started this process
    /// again after a crash, or starts one, when the setting is on. UI thread. Never throws: the app runs without crash
    /// recovery when the watcher cannot start, and says so in the log.
    /// </summary>
    private void StartCrashRecovery()
    {
        crashRecoveryReady = true;
        if (options.WatchedBy is { } handOver)
        {
            var adopted = CrashWatchLink.Adopt(NewCrashWatchLaunch(), handOver);
            if (adopted is not null)
            {
                if (!Settings.Current.RestartAfterCrash)
                {
                    // Only a settings file edited by hand gets here (turning the switch off tells the watcher at once): the
                    // watcher that brought the app back is let go, and nothing is watched from now on.
                    adopted.Stop();
                    adopted.Dispose();
                    AppLog.Info("Crash recovery is off (Settings › App › Restart after a crash): the watcher that started BetterClipboard again was let go.");
                    return;
                }

                AppLog.Info($"Crash recovery: started again by the crash watcher (process {adopted.WatcherProcessId}), which goes on watching.");
                Follow(adopted);
                return;
            }

            AppLog.Info("Crash recovery: the watcher that started BetterClipboard again is gone; a new one is started.");
        }

        if (!Settings.Current.RestartAfterCrash)
        {
            AppLog.Info("Crash recovery is off (Settings › App › Restart after a crash).");
            return;
        }

        StartNewCrashWatch();
    }

    /// <summary>
    /// Follows a change of Settings › App › <em>Restart after a crash</em> (UI thread; idempotent): on starts a watcher, off
    /// tells the running one to stop. Nothing before the start got as far as crash recovery, or while the app exits.
    /// </summary>
    /// <param name="next">The settings now.</param>
    private void ApplyCrashRecoverySetting(AppSettings next)
    {
        if (!crashRecoveryReady || exiting)
        {
            return;
        }

        bool running = Volatile.Read(ref crashWatch) is not null;
        if (next.RestartAfterCrash && !running)
        {
            StartNewCrashWatch();
        }
        else if (!next.RestartAfterCrash && running)
        {
            StopCrashRecovery();
            AppLog.Info("Crash recovery turned off in Settings: the crash watcher was told to stop.");
        }
    }

    /// <summary>
    /// Stops crash recovery (UI thread; idempotent): the watcher is told that the app means what comes next, the heartbeat
    /// stops, and the link lets go of its handles.
    /// </summary>
    private void StopCrashRecovery()
    {
        if (crashBeatTimer is { } timer)
        {
            timer.Stop();
            timer.Tick -= CrashBeatTimer_Tick;
            crashBeatTimer = null;
        }

        if (Interlocked.Exchange(ref crashWatch, null) is { } link)
        {
            // Stop first: the watcher holds its own handles to the events, so the stop it sees outlives this process's.
            link.Stop();
            link.Dispose();
        }
    }

    /// <summary>
    /// Tells the watcher that the app is about to exit, from any thread (Windows' close request comes on the tray thread):
    /// only the stop, since the heartbeat's timer belongs to the UI thread, which <see cref="ExitAsync"/> stops it on.
    /// </summary>
    private void SignalCrashWatchStop() => Volatile.Read(ref crashWatch)?.Stop();

    /// <summary>
    /// Replaces the running watcher with a new one, for a change its command line carries (the error reports' folder,
    /// AppController.ErrorReports.cs): the old one is told to stop first, so it never takes the switch for a crash, then a new
    /// one starts with what <see cref="NewCrashWatchLaunch"/> says now. UI thread. Nothing while crash recovery is off or not
    /// started yet, or while the app exits: the next watcher gets the right command line anyway.
    /// </summary>
    /// <remarks>
    /// The new watcher counts crashes afresh, as the one after Settings' silent restart does (§2.46): the change comes from
    /// the user, not from a crash loop. Between the stop and the start (a few milliseconds) nothing watches the app.
    /// </remarks>
    /// <param name="why">Why, for the log.</param>
    private void ReplaceCrashWatch(string why)
    {
        if (!crashRecoveryReady || exiting || Volatile.Read(ref crashWatch) is null)
        {
            return;
        }

        StopCrashRecovery();
        AppLog.Info($"Crash recovery: the crash watcher is replaced, since {why}.");
        StartNewCrashWatch();
    }

    /// <summary>Starts a watcher of this process's own and follows it; a failure is logged and leaves crash recovery off.</summary>
    private void StartNewCrashWatch()
    {
        try
        {
            var link = CrashWatchLink.Start(NewCrashWatchLaunch());
            AppLog.Info($"Crash recovery: watched by process {link.WatcherProcessId}, which starts BetterClipboard again after a crash or a freeze (Settings › App › Restart after a crash).");
            Follow(link);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or WaitHandleCannotBeOpenedException)
        {
            // The app works without it, as it did before crash recovery existed; only a crash would go unrecovered.
            AppLog.Warn($"Crash recovery could not start ({ex.Message}): BetterClipboard runs without it until its next start.");
        }
    }

    /// <summary>
    /// Keeps <paramref name="link"/>, tells it whether the panel shows, and starts the heartbeat, with a first beat at once
    /// (UI thread).
    /// </summary>
    /// <param name="link">The link (owned from now on).</param>
    private void Follow(CrashWatchLink link)
    {
        Volatile.Write(ref crashWatch, link);

        // A new link's panel event starts "not on screen", and an adopted one was cleared by the watcher before this start;
        // the panel may show already (a pinned panel open while the setting is turned on), and only a presentation or a
        // put-away tells the link otherwise.
        link.SetPanelOnScreen(flyout?.IsOpen == true);

        // At once: an adopting watcher counts its minute from its start of the app, and the first tick comes only after an
        // interval.
        link.Beat();
        var timer = ui.CreateTimer();
        timer.Interval = CrashWatch.BeatInterval;
        timer.IsRepeating = true;
        timer.Tick += CrashBeatTimer_Tick;
        timer.Start();
        crashBeatTimer = timer;
    }

    /// <summary>
    /// Tells the crash watcher whether the panel is on screen (see the class remarks): the panel calls it as it is presented
    /// and as it is put away. UI thread; does nothing while crash recovery does not run.
    /// </summary>
    /// <param name="onScreen">Whether the panel is on screen from now on.</param>
    internal void NotePanelOnScreen(bool onScreen)
    {
        hotkeys?.SetPanelOpen(onScreen);
        Volatile.Read(ref crashWatch)?.SetPanelOnScreen(onScreen);
    }

    /// <summary>
    /// Shows the panel once a start by the crash watcher runs, when the watcher asked for it (<see cref="CrashWatch.RestorePanelSwitch"/>:
    /// the panel was on screen at the first crash or freeze within its span). UI thread, queued at the end of the start.
    /// Nothing when the app exits, or when the panel shows already (a shortcut pressed meanwhile).
    /// </summary>
    /// <remarks>
    /// Shown as a second launch's <c>--show-flyout</c> shows it: with the window in front now as the paste target, which is
    /// most often the one the user was about to paste into when the app went down. The panel leaves the keyboard with that
    /// window by default (CLAUDE.md §2.59), so a panel that comes back while the user types elsewhere takes no keys from them.
    /// </remarks>
    private void RestorePanelAfterCrash()
    {
        if (ClosingDown || flyout is { IsOpen: true })
        {
            return;
        }

        AppLog.Info("Crash recovery: the panel was on screen when BetterClipboard went down, so it is shown again.");
        ShowFlyout(ForegroundContext.Capture());
    }

    /// <summary>
    /// What every watcher of this process gets (see <see cref="CrashWatchLaunch"/>), the error reports' folder included while
    /// reports are kept (AppController.ErrorReports.cs, CLAUDE.md §2.86).
    /// </summary>
    /// <returns>The launch.</returns>
    private CrashWatchLaunch NewCrashWatchLaunch()
    {
        var (reportsFolder, reportEdition) = ErrorReportWatchArguments();
        return new(ExecutablePath, paths.LogDirectory, paths.InstanceName, UiText.Current.Tag, UiAccess.StartedWithUiAccess, reportsFolder, reportEdition);
    }

    /// <summary>One heartbeat: the UI thread got here (see the class remarks).</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Unused.</param>
    private void CrashBeatTimer_Tick(DispatcherQueueTimer sender, object args) =>
        UiCallbacks.Run(() => Volatile.Read(ref crashWatch)?.Beat());
}
