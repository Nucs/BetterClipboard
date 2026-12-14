using System.ComponentModel;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Shell;
using BetterClipboard.Windows.Updates;
using Microsoft.Win32.SafeHandles;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Diagnostics;

/// <summary>
/// What the app hands every crash watcher it starts (CLAUDE.md §2.85), beyond its own process and the token: where the
/// watcher writes the log while no app runs, which instance's lock tells that BetterClipboard runs, the language of the
/// give-up icon and notification, and how BetterClipboard is started again.
/// </summary>
/// <param name="ProgramPath">The app's program (the watcher is a mode of it, and starts it again).</param>
/// <param name="LogDirectory">The app's log folder.</param>
/// <param name="InstanceName">The app's instance name (<c>AppPaths.InstanceName</c>), whose lock tells that it runs.</param>
/// <param name="Language">The interface language's tag, for the give-up icon and notification.</param>
/// <param name="UiAccess">
/// Whether this copy runs with Windows' UI access (CLAUDE.md §2.63): the watcher is then started without it
/// (<c>RunAsInvoker</c>), and starts the app again through the shell, the only start that gives it UI access.
/// </param>
/// <param name="ReportsDirectory">
/// The error reports' folder, where the watcher keeps a report of a freeze or of a crash the app could not report itself
/// (CLAUDE.md §2.86); <see langword="null"/> while the user turned reports off or this copy sends none: the watcher then
/// reads no frozen stack and writes no report.
/// </param>
/// <param name="ReportEdition">How this copy was installed, for those reports; <see langword="null"/> exactly when <paramref name="ReportsDirectory"/> is.</param>
public sealed record CrashWatchLaunch(string ProgramPath, string LogDirectory, string InstanceName, string Language, bool UiAccess, string? ReportsDirectory = null, string? ReportEdition = null);

/// <summary>
/// The app's side of crash recovery (CLAUDE.md §2.85): the three named events it shares with its watcher, the watcher's
/// process, and what the app does when that process ends while the app still runs.
/// </summary>
/// <remarks>
/// <para>
/// <b>Started or adopted.</b> A start by hand, at sign-in, after an update or a silent restart starts a watcher of its own
/// (<see cref="Start(CrashWatchLaunch)"/>): a new token, three new events, a new process. An app the watcher started again after a crash or a
/// freeze adopts that watcher (<see cref="Adopt(CrashWatchLaunch, CrashWatchHandOver)"/>): the same token and events, so the watcher's count of crashes goes on.
/// </para>
/// <para>
/// <b>The three events.</b> <see cref="Stop"/> sets the manual-reset stop event before every exit the app means (quitting, an
/// update, a silent restart, Windows' close request, the setting turned off): an end after it is never started again,
/// whatever its exit code. <see cref="Beat"/> sets the auto-reset beat event, every <see cref="CrashWatch.BeatInterval"/>
/// from the UI thread: a minute without one is a freeze. <see cref="SetPanelOnScreen"/> keeps the manual-reset panel event
/// set exactly while the panel is on screen: the watcher reads it once the app ended, and shows the panel again after the
/// first crash or freeze within its span only when it was there (<see cref="CrashWatch.RestoresPanel"/>).
/// </para>
/// <para>
/// <b>A watcher that ends while the app runs.</b> A crash of the watcher itself (an exit code a crash leaves) starts one
/// new watcher, with the same token, once per run of the app; any other end (it could not watch, Windows asked it to close,
/// someone ended it) leaves crash recovery off until BetterClipboard starts again, said once in the log. Nothing is said for
/// an end after <see cref="Stop"/>: the app asked for it.
/// </para>
/// <para>
/// <b>Threads.</b> <see cref="Beat"/>, <see cref="SetPanelOnScreen"/>, <see cref="Stop"/> and <see cref="Dispose"/> may come from any thread (the close
/// request comes from the tray icon's); the watcher's end is reported on a thread-pool thread. One lock orders them.
/// </para>
/// </remarks>
public sealed class CrashWatchLink : IDisposable
{
    /// <summary>The variable that makes Windows ignore a program's request for UI access (CLAUDE.md §2.63).</summary>
    private const string CompatibilityLayerVariable = "__COMPAT_LAYER";

    /// <summary>Orders <see cref="Beat"/>, <see cref="SetPanelOnScreen"/>, <see cref="Stop"/>, <see cref="Dispose"/> and the watcher's end.</summary>
    private readonly object gate = new();

    /// <summary>What every watcher of this link gets.</summary>
    private readonly CrashWatchLaunch launch;

    /// <summary>The stop event (manual reset).</summary>
    private readonly EventWaitHandle stop;

    /// <summary>The beat event (auto reset).</summary>
    private readonly EventWaitHandle beat;

    /// <summary>
    /// The panel event (manual reset), set exactly while the panel is on screen; <see langword="null"/> when an adopted
    /// watcher's event could not be opened (crash recovery then goes on, and a restart never shows the panel).
    /// </summary>
    private readonly EventWaitHandle? panel;

    /// <summary>The watcher's process; <see langword="null"/> once it ended, or the link stopped.</summary>
    private WatchedProcess? watcher;

    /// <summary>The thread pool's wait for the watcher's end; <see langword="null"/> while none is registered.</summary>
    private RegisteredWaitHandle? watcherWait;

    /// <summary>What <see cref="watcherWait"/> waits on: a handle of its own, closed only once the pool lets go of it.</summary>
    private WaitHandle? watcherEnd;

    /// <summary>Whether <see cref="Stop"/> ran.</summary>
    private bool stopped;

    /// <summary>Whether <see cref="Dispose"/> ran.</summary>
    private bool disposed;

    /// <summary>Whether a crashed watcher was replaced already (once per run of the app).</summary>
    private bool replaced;

    /// <summary>
    /// Starts a watcher process: <see cref="StartWatcherProcess"/>, or in tests a stand-in program they end as they like (a
    /// watcher started for real would watch the test process itself, and start the test host again after its end).
    /// </summary>
    private readonly Func<CrashWatchLaunch, CrashWatchArguments, WatchedProcess> startWatcher;

    /// <summary>Creates the link around its open events; the watcher is followed afterwards.</summary>
    /// <param name="launch">What every watcher gets.</param>
    /// <param name="token">The events' token.</param>
    /// <param name="stop">The stop event (owned from now on).</param>
    /// <param name="beat">The beat event (owned from now on).</param>
    /// <param name="panel">The panel event (owned from now on), or <see langword="null"/> (see <see cref="panel"/>).</param>
    /// <param name="startWatcher">Starts a watcher process (see <see cref="startWatcher"/>).</param>
    private CrashWatchLink(CrashWatchLaunch launch, string token, EventWaitHandle stop, EventWaitHandle beat, EventWaitHandle? panel, Func<CrashWatchLaunch, CrashWatchArguments, WatchedProcess> startWatcher)
    {
        this.launch = launch;
        Token = token;
        this.stop = stop;
        this.beat = beat;
        this.panel = panel;
        this.startWatcher = startWatcher;
    }

    /// <summary>The token of the events this link shares with its watcher.</summary>
    public string Token { get; }

    /// <summary>The watcher's process id, for the log; 0 once it ended or the link stopped.</summary>
    public int WatcherProcessId
    {
        get
        {
            lock (gate)
            {
                return watcher?.Id ?? 0;
            }
        }
    }

    /// <summary>
    /// Starts a watcher for this process (see the class remarks): a new token, the three events, and the watcher's process.
    /// </summary>
    /// <param name="launch">What the watcher gets.</param>
    /// <returns>The link.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="launch"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">An event with the new token's name exists already (another program made it).</exception>
    /// <exception cref="Win32Exception">Windows refused to start the watcher.</exception>
    /// <exception cref="IOException">An event could not be created.</exception>
    /// <exception cref="UnauthorizedAccessException">An event of that name exists with security that refuses this process.</exception>
    /// <exception cref="WaitHandleCannotBeOpenedException">Another kind of object (a mutex, say) holds an event's name.</exception>
    public static CrashWatchLink Start(CrashWatchLaunch launch) => Start(launch, StartWatcherProcess);

    /// <summary>
    /// <see cref="Start(CrashWatchLaunch)"/> with the way a watcher process is started given: tests start a stand-in program
    /// they control.
    /// </summary>
    /// <param name="launch">What the watcher gets.</param>
    /// <param name="startWatcher">
    /// Starts a watcher process for the arguments it is given, and hands it over to be followed (owned by the link from then
    /// on). May throw what <see cref="StartWatcherProcess"/> throws.
    /// </param>
    /// <returns>The link.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">An event with the new token's name exists already (another program made it).</exception>
    /// <exception cref="Win32Exception">Windows refused to start the watcher.</exception>
    /// <exception cref="IOException">An event could not be created.</exception>
    /// <exception cref="UnauthorizedAccessException">An event of that name exists with security that refuses this process.</exception>
    /// <exception cref="WaitHandleCannotBeOpenedException">Another kind of object (a mutex, say) holds an event's name.</exception>
    internal static CrashWatchLink Start(CrashWatchLaunch launch, Func<CrashWatchLaunch, CrashWatchArguments, WatchedProcess> startWatcher)
    {
        ArgumentNullException.ThrowIfNull(launch);
        ArgumentNullException.ThrowIfNull(startWatcher);
        string token = CrashWatch.NewToken();
        var stop = new EventWaitHandle(false, EventResetMode.ManualReset, CrashWatch.StopEventName(token), out bool stopIsNew);
        EventWaitHandle beat;
        bool beatIsNew;
        try
        {
            beat = new EventWaitHandle(false, EventResetMode.AutoReset, CrashWatch.BeatEventName(token), out beatIsNew);
        }
        catch
        {
            // The first event would otherwise stay open for the life of the process.
            stop.Dispose();
            throw;
        }

        // Not on screen to begin with: the app tells the link where the panel stands as soon as it keeps the link.
        EventWaitHandle panel;
        bool panelIsNew;
        try
        {
            panel = new EventWaitHandle(false, EventResetMode.ManualReset, CrashWatch.PanelEventName(token), out panelIsNew);
        }
        catch
        {
            // Nor may the first two.
            stop.Dispose();
            beat.Dispose();
            throw;
        }

        // 128 random bits never meet by chance: an event that exists already was made by someone who guessed the name, and
        // a stop event set from outside would keep BetterClipboard down after its next crash (a panel event set from outside
        // would bring the panel up after it).
        if (!stopIsNew || !beatIsNew || !panelIsNew)
        {
            stop.Dispose();
            beat.Dispose();
            panel.Dispose();
            throw new InvalidOperationException("The crash watch's events exist already.");
        }

        var link = new CrashWatchLink(launch, token, stop, beat, panel, startWatcher);
        try
        {
            lock (link.gate)
            {
                link.StartWatcherLocked();
            }
        }
        catch
        {
            link.Dispose();
            throw;
        }

        return link;
    }

    /// <summary>
    /// Takes over the watcher that started this process again after a crash or a freeze (see the class remarks): its events
    /// and its process, named on the command line (<see cref="CrashWatchHandOver"/>).
    /// </summary>
    /// <param name="launch">What a replacement watcher would get, should that watcher crash.</param>
    /// <param name="handOver">What the watcher handed over.</param>
    /// <returns>
    /// The link; <see langword="null"/> when the watcher is gone (its events or its process) or cannot be reached: the caller
    /// then starts a watcher of its own.
    /// </returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static CrashWatchLink? Adopt(CrashWatchLaunch launch, CrashWatchHandOver handOver) => Adopt(launch, handOver, StartWatcherProcess);

    /// <summary>
    /// <see cref="Adopt(CrashWatchLaunch, CrashWatchHandOver)"/> with the way a replacement watcher is started given: tests
    /// start a stand-in program they control.
    /// </summary>
    /// <param name="launch">What a replacement watcher would get, should that watcher crash.</param>
    /// <param name="handOver">What the watcher handed over.</param>
    /// <param name="startWatcher">
    /// Starts a replacement watcher process (as for
    /// <see cref="Start(CrashWatchLaunch, Func{CrashWatchLaunch, CrashWatchArguments, WatchedProcess})"/>).
    /// </param>
    /// <returns>The link, or <see langword="null"/> when the watcher is gone or cannot be reached.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    internal static CrashWatchLink? Adopt(CrashWatchLaunch launch, CrashWatchHandOver handOver, Func<CrashWatchLaunch, CrashWatchArguments, WatchedProcess> startWatcher)
    {
        ArgumentNullException.ThrowIfNull(launch);
        ArgumentNullException.ThrowIfNull(handOver);
        ArgumentNullException.ThrowIfNull(startWatcher);
        if (!TryOpenEvent(CrashWatch.StopEventName(handOver.Token), out var stop))
        {
            return null;
        }

        if (!TryOpenEvent(CrashWatch.BeatEventName(handOver.Token), out var beat))
        {
            stop.Dispose();
            return null;
        }

        // By id and start time, and only while it runs (WatchedProcess.Open): a watcher that ended meanwhile is refused,
        // whether or not another program's handle still keeps its process, and so is a stranger that got its id.
        var watcher = WatchedProcess.Open(handOver.WatcherProcessId, handOver.WatcherStartTicks);
        if (watcher is null)
        {
            stop.Dispose();
            beat.Dispose();
            return null;
        }

        // The panel event is the one the link can do without: missing, the watcher still restarts the app after a crash,
        // only never with its panel (it reads the panel event it holds, and then holds none).
        var panel = TryOpenEvent(CrashWatch.PanelEventName(handOver.Token), out var openedPanel) ? openedPanel : null;
        var link = new CrashWatchLink(launch, handOver.Token, stop, beat, panel, startWatcher);
        lock (link.gate)
        {
            link.FollowLocked(watcher);
        }

        return link;
    }

    /// <summary>Tells the watcher that the app is alive (its UI thread got to this). Does nothing once stopped.</summary>
    public void Beat()
    {
        lock (gate)
        {
            if (!disposed && !stopped)
            {
                beat.Set();
            }
        }
    }

    /// <summary>
    /// Tells the watcher whether the panel is on screen (see the class remarks): set while it is, reset once it is put away.
    /// Does nothing once stopped, or when the link has no panel event. Any thread; one kernel call under the lock.
    /// </summary>
    /// <param name="onScreen">Whether the panel is on screen from now on.</param>
    public void SetPanelOnScreen(bool onScreen)
    {
        lock (gate)
        {
            if (disposed || stopped || panel is null)
            {
                return;
            }

            if (onScreen)
            {
                panel.Set();
            }
            else
            {
                panel.Reset();
            }
        }
    }

    /// <summary>
    /// Tells the watcher that the app is about to exit on purpose, or no longer wants watching: the watcher ends, and the
    /// app's end is never started again. Idempotent; any thread.
    /// </summary>
    public void Stop()
    {
        lock (gate)
        {
            if (disposed || stopped)
            {
                return;
            }

            stopped = true;
            stop.Set();
            UnfollowLocked();
        }
    }

    /// <summary>
    /// Lets go of the events and the watcher's process. The events stay while the watcher holds them, so a <see cref="Stop"/>
    /// right before still reaches it. Without <see cref="Stop"/> the watcher goes on watching this process (and starts it
    /// again after a crash).
    /// </summary>
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            UnfollowLocked();
            stop.Dispose();
            beat.Dispose();
            panel?.Dispose();
        }
    }

    /// <summary>Opens an event the watcher made, for <see cref="Adopt(CrashWatchLaunch, CrashWatchHandOver)"/>; any failure means "not reachable".</summary>
    /// <param name="name">The event's name.</param>
    /// <param name="opened">The event, when this returns <see langword="true"/>.</param>
    /// <returns>Whether the event exists and this process may wait on it and set it.</returns>
    private static bool TryOpenEvent(string name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out EventWaitHandle? opened)
    {
        try
        {
            return EventWaitHandle.TryOpenExisting(name, out opened);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // An event of that name this process may not use is no watcher of its own: the caller starts one.
            opened = null;
            return false;
        }
    }

    /// <summary>Starts a watcher process for this process and follows it. Under <see cref="gate"/>.</summary>
    /// <exception cref="Win32Exception">Windows refused to start it.</exception>
    private void StartWatcherLocked()
    {
        var arguments = new CrashWatchArguments(
            Environment.ProcessId,
            WatchedProcess.CurrentStartTicks(),
            Token,
            launch.LogDirectory,
            launch.InstanceName,
            launch.Language,
            launch.UiAccess,
            launch.ReportsDirectory,
            launch.ReportEdition);
        FollowLocked(startWatcher(launch, arguments));
    }

    /// <summary>Starts the real watcher: this program in its watcher mode (<c>--watch-crashes</c>).</summary>
    /// <param name="launch">The app's program and what the watcher gets.</param>
    /// <param name="arguments">The watcher's command line.</param>
    /// <returns>The watcher's process.</returns>
    /// <exception cref="Win32Exception">Windows refused to start it.</exception>
    private static WatchedProcess StartWatcherProcess(CrashWatchLaunch launch, CrashWatchArguments arguments)
    {
        // A copy with UI access: CreateProcess refuses a program whose manifest asks for it (740), and the watcher needs none.
        // The compatibility layer makes Windows ignore the request (the Cmd tab's helper does the same, CLAUDE.md §2.63).
        var environment = launch.UiAccess
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [CompatibilityLayerVariable] = "RunAsInvoker" }
            : null;

        // System32 as its working folder: the watcher holds no folder of the app's open, so an update can rename the
        // install folder while it runs (the loaded program itself does not keep a folder from being renamed).
        using var started = QuietProcess.Start(
            launch.ProgramPath,
            ScriptUpdateInstaller.JoinArguments(arguments.ToArguments()),
            Environment.SystemDirectory,
            environment: environment);
        int id = started.Id;
        return WatchedProcess.Adopt(started.DetachHandle(), id);
    }

    /// <summary>Follows <paramref name="process"/>: its end is reported to <see cref="OnWatcherEnded"/>. Under <see cref="gate"/>.</summary>
    /// <param name="process">The watcher (owned from now on).</param>
    private void FollowLocked(WatchedProcess process)
    {
        watcher = process;

        // A handle of the wait's own, owned by its SafeWaitHandle: the pool closes it only once it let go of the wait, so
        // nothing here can close a handle the pool still waits on (Windows leaves such a wait undefined). The watcher's
        // handle keeps the process object, and so its id, alive while this one is opened: the id names this very watcher,
        // ended or not.
        nint synchronize = OpenProcess(SYNCHRONIZE, bInheritHandle: false, (uint)process.Id);
        if (synchronize == 0)
        {
            // Read before anything else can overwrite it.
            int error = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();

            // Practically never (the watcher's own handle shows that this process may wait on it): the watcher still watches,
            // and only its own crash would go unnoticed for this run.
            AppLog.Warn($"Crash watcher (process {process.Id}): its end cannot be followed (error {error}); a crash of the watcher itself would go unnoticed.");
            return;
        }

        watcherEnd = new OwnedWaitHandle(synchronize);
        watcherWait = ThreadPool.RegisterWaitForSingleObject(watcherEnd, OnWatcherEnded, process, Timeout.Infinite, executeOnlyOnce: true);
    }

    /// <summary>Stops following the watcher and lets go of its process. Under <see cref="gate"/>.</summary>
    private void UnfollowLocked()
    {
        // Without waiting for a callback under way: it takes the lock, and finds the watcher gone.
        watcherWait?.Unregister(null);
        watcherWait = null;
        watcherEnd?.Dispose();
        watcherEnd = null;
        watcher?.Dispose();
        watcher = null;
    }

    /// <summary>
    /// The watcher ended while the app runs (see the class remarks). On a thread-pool thread; never throws into the pool.
    /// </summary>
    /// <param name="state">The <see cref="WatchedProcess"/> the wait was for (a callback for an earlier one is ignored).</param>
    /// <param name="timedOut">Never <see langword="true"/>: the wait has no timeout.</param>
    private void OnWatcherEnded(object? state, bool timedOut)
    {
        try
        {
            lock (gate)
            {
                if (disposed || stopped || !ReferenceEquals(state, watcher) || watcher is null)
                {
                    return;
                }

                int id = watcher.Id;
                uint? code = watcher.ExitCode();
                UnfollowLocked();
                var exit = code is { } known ? CrashWatch.Classify(known) : CrashWatchExit.Ended;
                string described = code is { } c ? CrashWatch.Describe(exit, c) : "ended (its exit code is unknown)";
                if (exit == CrashWatchExit.Crashed && !replaced)
                {
                    replaced = true;
                    try
                    {
                        StartWatcherLocked();
                        AppLog.Warn($"Crash watcher (process {id}) {described}: a new one was started (process {watcher?.Id ?? 0}); it is replaced once per run of BetterClipboard.");
                    }
                    catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
                    {
                        AppLog.Warn($"Crash watcher (process {id}) {described}, and a new one did not start ({ex.Message}): crash recovery is off until BetterClipboard starts again.");
                    }

                    return;
                }

                string what = code switch
                {
                    (uint)CrashWatchCommand.Done => "ended (Windows asked it to close)",
                    (uint)CrashWatchCommand.BadArguments => "refused its command line",
                    (uint)CrashWatchCommand.Failed => "could not watch BetterClipboard",
                    _ => described,
                };
                string message = $"Crash watcher (process {id}) {what}: crash recovery is off until BetterClipboard starts again.";
                if (code == CrashWatchCommand.Done || exit == CrashWatchExit.Ended)
                {
                    AppLog.Info(message);
                }
                else
                {
                    AppLog.Warn(message);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A pool thread's exception would end the app: the one thing crash recovery is there to prevent.
            AppLog.Error("Following the crash watcher failed.", ex);
        }
    }

    /// <summary>A wait handle over a process handle it owns (closed when the last user lets go of it).</summary>
    private sealed class OwnedWaitHandle : WaitHandle
    {
        /// <summary>Wraps <paramref name="handle"/>.</summary>
        /// <param name="handle">A process handle with <c>SYNCHRONIZE</c> (owned from now on).</param>
        public OwnedWaitHandle(nint handle) => SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true);
    }
}
