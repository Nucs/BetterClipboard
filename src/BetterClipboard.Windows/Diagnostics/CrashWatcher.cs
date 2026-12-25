using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Diagnostics;

/// <summary>Why a crash watcher's watch ended (<see cref="CrashWatcher.Watch"/>).</summary>
public enum CrashWatchOutcome
{
    /// <summary>The app set the stop event: an exit it meant (quitting, an update, the setting turned off).</summary>
    Stopped,

    /// <summary>Windows or another program asked the watcher to close (a sign-out, a package update, <c>WM_CLOSE</c>).</summary>
    CloseRequested,

    /// <summary>
    /// The app ended in a way that is not started again (quit without telling the watcher, ended in Task Manager), or
    /// someone else started BetterClipboard meanwhile, or its program is gone.
    /// </summary>
    Ended,

    /// <summary>The app crashed or froze <see cref="CrashWatch.CrashesToGiveUp"/> times within the span: it is not started again.</summary>
    GaveUp,

    /// <summary>The watcher could not go on: a wait failed. Nothing is started.</summary>
    Failed,
}

/// <summary>
/// A crash or a freeze the watcher saw, for its error report (<see cref="ICrashWatchSystem.ReportFailure"/>, CLAUDE.md §2.86).
/// </summary>
/// <param name="ProcessId">The app's process id.</param>
/// <param name="StartTicks">Its start time (UTC ticks): a report the app wrote of its own end is newer than this.</param>
/// <param name="Exit">What the end was (<see cref="CrashWatchExit.Crashed"/> or <see cref="CrashWatchExit.Frozen"/>).</param>
/// <param name="ExitCode">The exit code.</param>
/// <param name="FrozenFor">For a freeze, how long the app had gone without a beat; zero for a crash.</param>
/// <param name="Stack">For a freeze, where its UI thread stood (or why that is not known); <see langword="null"/> for a crash.</param>
public sealed record CrashWatchFailure(int ProcessId, long StartTicks, CrashWatchExit Exit, uint ExitCode, TimeSpan FrozenFor, FrozenStack? Stack);

/// <summary>
/// What a crash watcher needs of Windows and of the app's program: clocks, the session's state, Windows' crash reports, the
/// app's lock, a restart, the tray icon a crashed app leaves, and the log. The production one is
/// <see cref="CrashWatchSystem"/>; tests replace it to play a sleeping PC, a crash report or a failing start.
/// </summary>
public interface ICrashWatchSystem
{
    /// <summary>A clock that stands still while the PC sleeps or hibernates (the freeze's minute).</summary>
    TimeSpan UnbiasedNow { get; }

    /// <summary>A clock that never goes back and runs while the PC sleeps (the crashes' ten minutes, which are the user's).</summary>
    TimeSpan Now { get; }

    /// <summary>Whether the session is ending (sign-out, restart, shutdown), or Windows asked whether it may end it.</summary>
    bool SessionEnding { get; }

    /// <summary>How many times the PC resumed from sleep since the watcher started: a change gives the app a new minute.</summary>
    int ResumeCount { get; }

    /// <summary>
    /// Whether Windows Error Reporting is writing a crash report of <paramref name="processId"/>: the process then looks
    /// frozen and must not be ended (the report is what the Microsoft Store's failure data comes from).
    /// </summary>
    /// <param name="processId">The app's process id.</param>
    /// <returns><see langword="true"/> while one runs, and when it cannot be told.</returns>
    bool IsReportingCrash(int processId);

    /// <summary>Whether a BetterClipboard of this instance runs (its lock exists): then nothing is started.</summary>
    /// <returns>Whether one runs.</returns>
    bool IsAppRunning();

    /// <summary>Whether the app's program is still there (not uninstalled or moved meanwhile).</summary>
    /// <returns>Whether it exists.</returns>
    bool ProgramExists();

    /// <summary>
    /// Starts BetterClipboard again into the notification area, handing it this watcher (<see cref="CrashWatchHandOver"/>),
    /// with its panel on screen when <paramref name="restorePanel"/> asks for it, and follows the new process.
    /// </summary>
    /// <param name="handOver">What the new app needs to stay watched by this watcher.</param>
    /// <param name="restorePanel">
    /// Whether the new app shows its panel once it runs (<see cref="CrashWatch.RestorePanelSwitch"/>): the panel was on
    /// screen when the app crashed or froze, and this is the first crash or freeze within the span
    /// (<see cref="CrashWatch.RestoresPanel"/>). <see langword="false"/> keeps the new app in the notification area.
    /// </param>
    /// <returns>The new process.</returns>
    /// <exception cref="Win32Exception">Windows refused to start it.</exception>
    /// <exception cref="InvalidOperationException">The shell started it but handed back no process.</exception>
    WatchedProcess StartApp(CrashWatchHandOver handOver, bool restorePanel);

    /// <summary>The app's notification-area icon window, noted while the app runs (<see cref="RemoveTrayIcon"/> needs it after a crash).</summary>
    /// <param name="processId">The app's process id.</param>
    /// <returns>The window, or 0 while it has none.</returns>
    nint FindTrayWindow(int processId);

    /// <summary>Removes the icon a crashed app left in the notification area.</summary>
    /// <param name="trayWindow">The window noted while the app ran.</param>
    void RemoveTrayIcon(nint trayWindow);

    /// <summary>
    /// Reads where a frozen app's UI thread stands, for its freeze report (CLAUDE.md §2.86), right before the watcher ends it.
    /// Bounded in time, and done by a process of its own (<see cref="FrozenStackCommand"/>), so a fault or a hang of the reading
    /// never keeps the watcher from ending the app. Never throws.
    /// </summary>
    /// <param name="processId">The frozen app's process id.</param>
    /// <param name="startTicks">Its start time (UTC ticks).</param>
    /// <returns>The stack, or why there is none (also "error reports are off" when this watcher keeps none).</returns>
    FrozenStack ReadFrozenStack(int processId, long startTicks);

    /// <summary>
    /// Keeps a report of a crash or a freeze on disk for the app's next start to offer or send (CLAUDE.md §2.86): a freeze with
    /// its stack; a crash only when the app wrote no report of its own end (its own has the error and its stack). Nothing when
    /// error reports are off. Called only while no app runs (between an end and a restart), like <see cref="Log"/>. Never throws.
    /// </summary>
    /// <param name="failure">What ended the app.</param>
    void ReportFailure(CrashWatchFailure failure);

    /// <summary>
    /// Writes a line to the app's log. Called only while no BetterClipboard process runs (between a crash and a restart):
    /// the app keeps its log open, and two writers in one file write over each other's lines.
    /// </summary>
    /// <param name="level">Three-letter level tag.</param>
    /// <param name="message">Content-free message text, English.</param>
    void Log(string level, string message);
}

/// <summary>
/// The times a crash watcher works with: the owner's numbers by default (<see cref="CrashWatch"/>), shorter in tests.
/// </summary>
public sealed record CrashWatcherTiming
{
    /// <summary>How often the loop looks at the clock while nothing happens.</summary>
    public TimeSpan LookInterval { get; init; } = CrashWatch.LookInterval;

    /// <summary>The wait before a restart.</summary>
    public TimeSpan RestartDelay { get; init; } = CrashWatch.RestartDelay;

    /// <summary>How long without a beat counts as frozen.</summary>
    public TimeSpan FreezeAfter { get; init; } = CrashWatch.FreezeAfter;

    /// <summary>How long the loop may go without running before its clock is doubted.</summary>
    public TimeSpan LoopGap { get; init; } = CrashWatch.LoopGap;

    /// <summary>The crash within <see cref="CrashWindow"/> at which the watcher gives up.</summary>
    public int CrashesToGiveUp { get; init; } = CrashWatch.CrashesToGiveUp;

    /// <summary>The span for <see cref="CrashesToGiveUp"/>.</summary>
    public TimeSpan CrashWindow { get; init; } = CrashWatch.CrashWindow;
}

/// <summary>
/// The crash watcher's loop (CLAUDE.md §2.85): waits for the app to end, tells a crash or a freeze from an end someone meant,
/// starts the app again, and gives up at the limit. Runs on the watcher process's own thread; nothing else of it is shared.
/// </summary>
/// <remarks>
/// <para>
/// <b>One wait for everything.</b> <c>WaitForMultipleObjects</c> on the stop event, the close request, the app's process and
/// the beat event, in that order: when several are set, the lowest index wins, so an app that set the stop event and then
/// ended is never taken for a crash. Every <see cref="CrashWatcherTiming.LookInterval"/> without an event, the loop asks the
/// <see cref="HeartbeatMonitor"/> whether the app froze.
/// </para>
/// <para>
/// <b>A freeze is ended only when it is certain to be one.</b> Not while a debugger is attached or that cannot be asked, not
/// while Windows writes a crash report of the app, not while the session ends; and only once per process (a refusal is not
/// tried again until the app beats once more). The end arrives through the wait, with
/// <see cref="CrashWatch.FrozenExitCode"/>, and is handled like a crash.
/// </para>
/// <para>
/// <b>The panel comes back only where it was.</b> The panel event (<see cref="CrashWatch.PanelEventName"/>) is read once the
/// app ended: set, the user had the panel on screen at the crash or freeze, and the first crash or freeze within the span
/// starts the app again with its panel (<see cref="CrashWatch.RestoresPanel"/>); otherwise it comes back into the
/// notification area. The decision is made once per end and kept through the starts that fail, and the event is reset before
/// every start, so the new app's own panel, and nothing of the crashed one's, decides the next end.
/// </para>
/// <para>
/// <b>The log.</b> Lines are written only while no app process runs: at an end, before a restart (see
/// <see cref="ICrashWatchSystem.Log"/>). Something to say while the app runs (an end Windows refused) waits for its end.
/// </para>
/// </remarks>
public sealed class CrashWatcher
{
    /// <summary>The wait index of the stop event.</summary>
    private const uint StopIndex = 0;

    /// <summary>The wait index of the close request.</summary>
    private const uint CloseIndex = 1;

    /// <summary>The wait index of the app's process.</summary>
    private const uint ProcessIndex = 2;

    /// <summary>The wait index of the beat event.</summary>
    private const uint BeatIndex = 3;

    /// <summary>What the watcher needs of Windows.</summary>
    private readonly ICrashWatchSystem system;

    /// <summary>The times.</summary>
    private readonly CrashWatcherTiming timing;

    /// <summary>Creates a watcher.</summary>
    /// <param name="system">What it needs of Windows.</param>
    /// <param name="timing">The times; <see langword="null"/> for the owner's numbers.</param>
    /// <exception cref="ArgumentNullException"><paramref name="system"/> is <see langword="null"/>.</exception>
    public CrashWatcher(ICrashWatchSystem system, CrashWatcherTiming? timing = null)
    {
        ArgumentNullException.ThrowIfNull(system);
        this.system = system;
        this.timing = timing ?? new CrashWatcherTiming();
    }

    /// <summary>
    /// Watches <paramref name="app"/> and every BetterClipboard it starts again, until the watch ends (see the class remarks).
    /// </summary>
    /// <param name="app">The app as opened at the watcher's start (owned from now on: disposed when the watch ends).</param>
    /// <param name="stop">The stop event (manual reset), set by the app before an exit it means.</param>
    /// <param name="beat">The beat event (auto reset), set by the app every few seconds.</param>
    /// <param name="closeRequested">Set when Windows or a program asks the watcher to close.</param>
    /// <param name="handOver">What a restarted app needs to stay watched by this watcher.</param>
    /// <param name="panel">
    /// The panel event (manual reset), set by the app exactly while its panel is on screen; <see langword="null"/> when the
    /// watcher could not open it (the watch goes on without it), and a restart then never shows the panel.
    /// </param>
    /// <returns>Why the watch ended.</returns>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="panel"/> is <see langword="null"/>.</exception>
    public CrashWatchOutcome Watch(WatchedProcess app, EventWaitHandle stop, EventWaitHandle beat, WaitHandle closeRequested, CrashWatchHandOver handOver, EventWaitHandle? panel = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(stop);
        ArgumentNullException.ThrowIfNull(beat);
        ArgumentNullException.ThrowIfNull(closeRequested);
        ArgumentNullException.ThrowIfNull(handOver);

        var ledger = new CrashLedger(timing.CrashesToGiveUp, timing.CrashWindow);
        var current = app;
        try
        {
            while (true)
            {
                var watch = new ProcessWatch(current, new HeartbeatMonitor(timing.FreezeAfter, timing.LoopGap));
                if (WaitForEnd(watch, stop, beat, closeRequested) is { } early)
                {
                    return early;
                }

                if (HandleEnd(watch, stop, closeRequested, panel, ledger, out bool restorePanel) is { } done)
                {
                    return done;
                }

                if (Restart(beat, panel, closeRequested, ledger, handOver, restorePanel, out var next) is { } stopped)
                {
                    return stopped;
                }

                current.Dispose();
                current = next!;
            }
        }
        finally
        {
            current.Dispose();
        }
    }

    /// <summary>
    /// Waits until the process ends (returns <see langword="null"/>) or the watch ends (returns why), beating the heartbeat
    /// and ending a freeze on the way.
    /// </summary>
    /// <param name="watch">The process and what is known of it.</param>
    /// <param name="stop">The stop event.</param>
    /// <param name="beat">The beat event.</param>
    /// <param name="closeRequested">The close request.</param>
    /// <returns><see langword="null"/> when the process ended; otherwise why the watch ended.</returns>
    private unsafe CrashWatchOutcome? WaitForEnd(ProcessWatch watch, EventWaitHandle stop, EventWaitHandle beat, WaitHandle closeRequested)
    {
        // The handles stay valid while the wait handles and the process live, which they do for the whole method.
        nint* handles = stackalloc nint[4];
        handles[StopIndex] = stop.SafeWaitHandle.DangerousGetHandle();
        handles[CloseIndex] = closeRequested.SafeWaitHandle.DangerousGetHandle();
        handles[ProcessIndex] = watch.Process.Handle;
        handles[BeatIndex] = beat.SafeWaitHandle.DangerousGetHandle();
        uint lookMs = (uint)Math.Clamp(timing.LookInterval.TotalMilliseconds, 1, int.MaxValue);
        int resumes = system.ResumeCount;
        while (true)
        {
            uint result = WaitForMultipleObjects(4, handles, bWaitAll: false, lookMs);
            var now = system.UnbiasedNow;

            // A resume since the last wake: the minute is the app's again only from now (the PC slept, the app with it).
            int resumesNow = system.ResumeCount;
            if (resumesNow != resumes)
            {
                resumes = resumesNow;
                watch.Heartbeat.Resumed(now);
            }

            switch (result)
            {
                case WAIT_OBJECT_0 + StopIndex:
                    return CrashWatchOutcome.Stopped;
                case WAIT_OBJECT_0 + CloseIndex:
                    return CrashWatchOutcome.CloseRequested;
                case WAIT_OBJECT_0 + ProcessIndex:
                    return null;
                case WAIT_OBJECT_0 + BeatIndex:
                    watch.Heartbeat.Beat(now);

                    // A beat after a refused end: the app answered again, so a later freeze is tried anew.
                    watch.EndRefused = false;
                    if (watch.TrayWindow == 0)
                    {
                        // The icon window appears a moment after the app's start; looked for at beats until found, never
                        // later (a crashed app's window can no longer be found).
                        watch.TrayWindow = system.FindTrayWindow(watch.Process.Id);
                    }

                    break;
                case WAIT_TIMEOUT:
                    if (watch.Heartbeat.IsFrozen(now))
                    {
                        TryEndFreeze(watch, now, beat);
                    }

                    break;
                default:
                    // WAIT_FAILED (a handle no longer valid) or an abandoned-mutex result none of these objects can give:
                    // the loop cannot tell anything any more, and starting something blind would be worse than stopping.
                    return CrashWatchOutcome.Failed;
            }
        }
    }

    /// <summary>
    /// Ends a frozen app when that is safe (see the class remarks), once; the end then arrives through the wait. Reads where
    /// its UI thread stands first, for the freeze's error report (CLAUDE.md §2.86), and leaves the app running when it answered
    /// while that was read.
    /// </summary>
    /// <param name="watch">The process.</param>
    /// <param name="now">The unbiased clock.</param>
    /// <param name="beat">The beat event: a beat during the read means the app answered again.</param>
    private void TryEndFreeze(ProcessWatch watch, TimeSpan now, EventWaitHandle beat)
    {
        if (watch.EndRequested || watch.EndRefused)
        {
            return;
        }

        // Each check is asked at every look while the freeze lasts: a developer may detach, a report may finish.
        if (system.SessionEnding || watch.Process.IsDebuggerAttached() != false || system.IsReportingCrash(watch.Process.Id))
        {
            return;
        }

        watch.FrozenFor = watch.Heartbeat.SinceLastBeat(now);

        // Read before the end: once ended, nothing of the UI thread is left to read. The read holds the app still for a few
        // milliseconds and takes a fraction of a second in all (a helper process starts).
        watch.Stack = system.ReadFrozenStack(watch.Process.Id, watch.StartTicks);

        // An auto-reset event: taking it here is taking the beat, so it is counted as one. The app answered after a minute:
        // a slow moment, not a freeze, and its stack no longer says where it stands.
        if (beat.WaitOne(0))
        {
            watch.Heartbeat.Beat(system.UnbiasedNow);
            watch.Stack = null;
            return;
        }

        if (watch.Process.TryEnd(CrashWatch.FrozenExitCode, out int error))
        {
            watch.EndRequested = true;
        }
        else
        {
            // Said once the app ended (the watcher writes no line while it runs); tried again after its next beat.
            watch.EndRefused = true;
            watch.RefusedError = error;
        }
    }

    /// <summary>
    /// Reads why the process ended and decides what follows: <see langword="null"/> to start it again, otherwise why the
    /// watch ends. Writes the end's line, and removes the icon a crashed app left.
    /// </summary>
    /// <param name="watch">The ended process.</param>
    /// <param name="stop">The stop event.</param>
    /// <param name="closeRequested">The close request.</param>
    /// <param name="panel">The panel event, or <see langword="null"/> when there is none.</param>
    /// <param name="ledger">The recent crashes.</param>
    /// <param name="restorePanel">
    /// Whether the app is started again with its panel on screen (see the class remarks); <see langword="false"/> whenever
    /// this returns why the watch ends.
    /// </param>
    /// <returns><see langword="null"/> to start it again; otherwise why the watch ends.</returns>
    private CrashWatchOutcome? HandleEnd(ProcessWatch watch, EventWaitHandle stop, WaitHandle closeRequested, EventWaitHandle? panel, CrashLedger ledger, out bool restorePanel)
    {
        restorePanel = false;

        // A second guard, true in no order measured: an exit the app means sets the stop event before the process ends, and
        // the wait gives the stop the lowest index, so such an exit wakes it as a stop, never as the process (the mutation
        // check of 2026-12-09 that removed this line passed every test). Asked again all the same, so that a change to the
        // wait's order can never turn an exit someone meant into a crash that is started again.
        if (stop.WaitOne(0))
        {
            return CrashWatchOutcome.Stopped;
        }

        if (closeRequested.WaitOne(0) || system.SessionEnding)
        {
            return CrashWatchOutcome.CloseRequested;
        }

        // Kept from a freeze earlier in this process's life, whether it answered again since or not: said now that it ended.
        if (watch.RefusedError is { } refused)
        {
            system.Log("WRN", string.Create(CultureInfo.InvariantCulture,
                $"Crash watcher: BetterClipboard (process {watch.Process.Id}) had stopped responding for {watch.FrozenFor.TotalSeconds:0} s, and Windows refused to end it (error {refused})."));
        }

        if (watch.Process.ExitCode() is not { } code)
        {
            system.Log("WRN", $"Crash watcher: BetterClipboard (process {watch.Process.Id}) ended, and Windows did not say how; it is not started again.");
            return CrashWatchOutcome.Ended;
        }

        var exit = CrashWatch.Classify(code);
        string what = CrashWatch.Describe(exit, code);
        if (!CrashWatch.IsRestarted(exit))
        {
            system.Log("INF", $"Crash watcher: BetterClipboard (process {watch.Process.Id}) {what}; it is not started again.");
            return CrashWatchOutcome.Ended;
        }

        // The crashed app's icon stays in the notification area until the mouse passes over it; the restarted app adds its
        // own, so the dead one goes first.
        if (watch.TrayWindow != 0)
        {
            system.RemoveTrayIcon(watch.TrayWindow);
        }

        // Its error report (CLAUDE.md §2.86), the fifth crash's too: written now, while no app runs, so the app started next
        // finds it. A failed start is not reported: it is no failure of a running app, and Windows counts none.
        if (exit is CrashWatchExit.Crashed or CrashWatchExit.Frozen)
        {
            system.ReportFailure(new CrashWatchFailure(
                watch.Process.Id,
                watch.StartTicks,
                exit,
                code,
                exit == CrashWatchExit.Frozen ? watch.FrozenFor : TimeSpan.Zero,
                exit == CrashWatchExit.Frozen ? watch.Stack : null));
        }

        string frozen = exit == CrashWatchExit.Frozen
            ? string.Create(CultureInfo.InvariantCulture, $" after {watch.FrozenFor.TotalSeconds:0} s without an answer")
            : string.Empty;
        if (!ledger.Record(system.Now))
        {
            system.Log("WRN", string.Create(CultureInfo.InvariantCulture,
                $"Crash watcher: BetterClipboard (process {watch.Process.Id}) {what}{frozen}: {ledger.Count} crashes or freezes within {timing.CrashWindow.TotalMinutes:0} minutes, so it is not started again. A notification-area icon starts it."));
            return CrashWatchOutcome.GaveUp;
        }

        // Read now that the app ended: only the app sets or resets the event, so it still says whether the user had the panel
        // on screen at the crash or freeze (a freeze keeps it as it was when the UI thread stopped).
        bool panelOnScreen = panel?.WaitOne(0) == true;
        restorePanel = CrashWatch.RestoresPanel(panelOnScreen, ledger.Count);
        string panelNote = !panelOnScreen ? string.Empty
            : restorePanel ? " Its panel was on screen, so it is shown again."
            : string.Create(CultureInfo.InvariantCulture,
                $" Its panel was on screen; it stays closed, since only the first crash or freeze within {timing.CrashWindow.TotalMinutes:0} minutes shows it again.");
        system.Log("WRN", string.Create(CultureInfo.InvariantCulture,
            $"Crash watcher: BetterClipboard (process {watch.Process.Id}) {what}{frozen}; starting it again (crash or freeze {ledger.Count} within {timing.CrashWindow.TotalMinutes:0} minutes; the watcher gives up at {timing.CrashesToGiveUp}).{panelNote}"));
        return null;
    }

    /// <summary>
    /// Starts the app again after the restart delay, trying again while starts fail (each failure counts like a crash).
    /// </summary>
    /// <param name="beat">The beat event (cleared before the start).</param>
    /// <param name="panel">The panel event (cleared before the start), or <see langword="null"/> when there is none.</param>
    /// <param name="closeRequested">The close request, heard during the delay.</param>
    /// <param name="ledger">The recent crashes.</param>
    /// <param name="handOver">What the new app needs to stay watched.</param>
    /// <param name="restorePanel">
    /// Whether the new app shows its panel (decided at the end, <see cref="HandleEnd"/>, and kept through failed starts: a
    /// start Windows refused says nothing about the panel).
    /// </param>
    /// <param name="started">The new process, when one was started.</param>
    /// <returns><see langword="null"/> when <paramref name="started"/> is the new process; otherwise why the watch ends.</returns>
    private CrashWatchOutcome? Restart(EventWaitHandle beat, EventWaitHandle? panel, WaitHandle closeRequested, CrashLedger ledger, CrashWatchHandOver handOver, bool restorePanel, out WatchedProcess? started)
    {
        started = null;
        while (true)
        {
            // The delay lets go of what the crashed process held (its log, its history's files); a sign-out meanwhile wins.
            if (closeRequested.WaitOne(timing.RestartDelay) || system.SessionEnding)
            {
                return CrashWatchOutcome.CloseRequested;
            }

            if (!system.ProgramExists())
            {
                system.Log("INF", "Crash watcher: BetterClipboard's program is gone (uninstalled or moved meanwhile), so it is not started again.");
                return CrashWatchOutcome.Ended;
            }

            if (system.IsAppRunning())
            {
                // Someone started it meanwhile, and that start has a watcher of its own. No line: that app writes its log now.
                return CrashWatchOutcome.Ended;
            }

            // A beat the crashed app set before it ended must not arm the new app's minute before it started. Nor may the
            // crashed app's panel speak for the new app: should the new app crash before it showed a panel of its own, its
            // end must read "no panel" (the new app sets the event once its restored panel is on screen).
            beat.Reset();
            panel?.Reset();
            try
            {
                started = system.StartApp(handOver, restorePanel);
                return null;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                // A start that failed counts like a crash, so a lasting failure ends at the same limit.
                if (!ledger.Record(system.Now))
                {
                    system.Log("WRN", string.Create(CultureInfo.InvariantCulture,
                        $"Crash watcher: starting BetterClipboard again failed ({ex.Message}): {ledger.Count} crashes, freezes or failed starts within {timing.CrashWindow.TotalMinutes:0} minutes, so it is not tried again. A notification-area icon starts it."));
                    return CrashWatchOutcome.GaveUp;
                }

                system.Log("WRN", $"Crash watcher: starting BetterClipboard again failed ({ex.Message}); trying again.");
            }
        }
    }

    /// <summary>What the watcher knows of one watched process.</summary>
    /// <param name="process">The process.</param>
    /// <param name="heartbeat">A new monitor for its beats: unarmed until its first beat.</param>
    private sealed class ProcessWatch(WatchedProcess process, HeartbeatMonitor heartbeat)
    {
        /// <summary>The process.</summary>
        public WatchedProcess Process { get; } = process;

        /// <summary>Its beats.</summary>
        public HeartbeatMonitor Heartbeat { get; } = heartbeat;

        /// <summary>Its notification-area icon window, once found.</summary>
        public nint TrayWindow { get; set; }

        /// <summary>Whether the watcher asked Windows to end it as frozen.</summary>
        public bool EndRequested { get; set; }

        /// <summary>Whether Windows refused the last such request (cleared at the next beat, so the next freeze is tried).</summary>
        public bool EndRefused { get; set; }

        /// <summary>Windows' error code of the last refusal, kept until the process ends (the log line is written then).</summary>
        public int? RefusedError { get; set; }

        /// <summary>How long it had gone without a beat when the watcher tried to end it.</summary>
        public TimeSpan FrozenFor { get; set; }

        /// <summary>
        /// Its start time (UTC ticks), read while it runs: a report it wrote of its own end is newer, and the stack reader
        /// checks with it that the id still names this process.
        /// </summary>
        public long StartTicks { get; } = WatchedProcess.StartTicksOf(process.Handle);

        /// <summary>Where its UI thread stood when the watcher ended it as frozen; <see langword="null"/> before that.</summary>
        public FrozenStack? Stack { get; set; }
    }
}
