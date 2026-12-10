using System.ComponentModel;
using System.Globalization;
using System.Runtime.ExceptionServices;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Shell;

namespace BetterClipboard.Windows.Diagnostics;

/// <summary>
/// The crash watcher's process (CLAUDE.md §2.85): <c>BetterClipboard.exe --watch-crashes …</c>, which the app starts for
/// itself. Follows the app, starts it again after a crash or a freeze, and gives up at the fifth within ten minutes with an
/// icon and a notification that start it on a click.
/// </summary>
/// <remarks>
/// <para>
/// <b>A mode of the app's own program,</b> run by <c>Program.Main</c> before anything else, like the other helper modes: no
/// single-instance lock, no XAML, no settings, no history. What it needs comes on its command line
/// (<see cref="CrashWatchArguments"/>) and through the three named events the app made (<see cref="CrashWatch.StopEventName"/>,
/// <see cref="CrashWatch.BeatEventName"/>, <see cref="CrashWatch.PanelEventName"/>). The watcher holds all three until it
/// ends: a named event lives only while a handle to it is open, and the app's handles die with it.
/// </para>
/// <para>
/// <b>Exit codes</b> (the app reads them, CLAUDE.md §2.85): <see cref="Done"/> when the watch ended as it should (the app
/// meant to exit, Windows closed it, someone else started BetterClipboard, the user chose at the icon), <see cref="BadArguments"/>
/// for a command line that is not a complete watcher's, and <see cref="Failed"/> when the watch could not start or go on
/// (the app was already gone, its events were missing, a wait failed, an error). The watcher's own failures are never
/// written to the log while the app runs (two writers in one file write over each other, CLAUDE.md §6): the app reads the
/// exit code and says it.
/// </para>
/// <para>
/// <b>Threads.</b> The work runs on a multi-threaded apartment of its own (the waits there pump nothing, which they need
/// not), while the main thread, a single-threaded one for WinUI's sake, only waits for it. The window and the give-up icon
/// have message loops of their own.
/// </para>
/// </remarks>
public static class CrashWatchCommand
{
    /// <summary>The watch ended as it should.</summary>
    public const int Done = 0;

    /// <summary>The command line is not a complete, valid watcher's.</summary>
    public const int BadArguments = 2;

    /// <summary>The watch could not start or go on.</summary>
    public const int Failed = 3;

    /// <summary>The give-up notification's tag: a click on it starts BetterClipboard.</summary>
    private const string GiveUpTag = "crash-watch-give-up";

    /// <summary>How often the give-up icon looks whether BetterClipboard was started another way, or the session ends.</summary>
    private static readonly TimeSpan GiveUpLookInterval = TimeSpan.FromSeconds(2);

    /// <summary>Whether a command line is a watcher's (<see cref="CrashWatchArguments.Switch"/> first).</summary>
    /// <param name="args">The process's arguments.</param>
    /// <returns>Whether it is.</returns>
    public static bool Matches(IReadOnlyList<string> args) => CrashWatchArguments.Matches(args);

    /// <summary>
    /// Runs the watcher until its watch ends, and after giving up, its icon until the user chooses (see the class remarks).
    /// </summary>
    /// <param name="args">The process's arguments (<see cref="CrashWatchArguments.Switch"/> first).</param>
    /// <param name="isInstanceRunning">
    /// Whether an instance with a name holds its lock (<c>SingleInstance.IsRunning</c>, which lives in the app's assembly):
    /// a BetterClipboard started another way meanwhile is never started twice.
    /// </param>
    /// <returns><see cref="Done"/>, <see cref="BadArguments"/> or <see cref="Failed"/>.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static int Run(IReadOnlyList<string> args, Func<string, bool> isInstanceRunning)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(isInstanceRunning);
        if (CrashWatchArguments.TryParse(args) is not { } arguments)
        {
            return BadArguments;
        }

        // A copy with UI access starts the watcher through the compatibility layer's RunAsInvoker (the watcher must not get UI
        // access, CLAUDE.md §2.63); a program the watcher starts would inherit the variable and come back without it.
        if (arguments.UiAccess)
        {
            Environment.SetEnvironmentVariable("__COMPAT_LAYER", null);
        }

        // The give-up notification and icon speak the app's language.
        UiText.Language = arguments.Language;
        try
        {
            return OnMtaThread(() => Watch(arguments, isInstanceRunning));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A fault of the watcher itself: nothing is started, and the app reads the code (see the class remarks).
            System.Diagnostics.Debug.WriteLine($"[BetterClipboard] crash watcher failed: {ex}");
            return Failed;
        }
    }

    /// <summary>Opens what the app handed over, watches, and after giving up, shows the icon.</summary>
    /// <param name="arguments">What the app handed the watcher.</param>
    /// <param name="isInstanceRunning">Whether an instance with a name holds its lock.</param>
    /// <returns>The exit code.</returns>
    private static int Watch(CrashWatchArguments arguments, Func<string, bool> isInstanceRunning)
    {
        // The app made the stop and beat events before it started the watcher and holds them; missing, the app is gone already
        // (it ended in the moment between), and there is nothing left to watch.
        if (!EventWaitHandle.TryOpenExisting(CrashWatch.StopEventName(arguments.Token), out var stop))
        {
            return Failed;
        }

        using (stop)
        {
            if (!EventWaitHandle.TryOpenExisting(CrashWatch.BeatEventName(arguments.Token), out var beat))
            {
                return Failed;
            }

            using (beat)
            {
                // The panel event is the one the watch can do without: missing, crashes are still started again, only never
                // with the panel. Held, like the other two, until the watcher ends: after a crash this handle is what keeps
                // the crashed app's last word on its panel alive.
                using var panel = TryOpenOptionalEvent(CrashWatch.PanelEventName(arguments.Token));

                // By id and start time, and only while it runs (WatchedProcess.Open): an app that ended before the watcher
                // opened it is never started again, whether or not another program's handle still lets its end be read, and
                // a stranger that got its id is left alone.
                if (WatchedProcess.Open(arguments.ProcessId, arguments.StartTicks) is not { } app)
                {
                    return Failed;
                }

                CrashWatchWindow window;
                try
                {
                    window = new CrashWatchWindow();
                }
                catch (Win32Exception)
                {
                    app.Dispose();
                    return Failed;
                }

                using (window)
                {
                    string program = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "BetterClipboard.exe");
                    var system = new CrashWatchSystem(arguments, window, isInstanceRunning, program);
                    var handOver = new CrashWatchHandOver(arguments.Token, Environment.ProcessId, WatchedProcess.CurrentStartTicks());

                    // The watcher sits waiting for hours: what its start touched goes back to Windows now (Task Manager's
                    // "Memory", the private working set, then showed about 4 MB in the test desktop, CLAUDE.md §2.85).
                    ProcessMemory.Reclaim(trimWorkingSet: true);

                    // The watcher owns the app from here (it disposes every process it followed).
                    var outcome = new CrashWatcher(system).Watch(app, stop, beat, window.CloseRequested, handOver, panel);
                    return outcome switch
                    {
                        CrashWatchOutcome.GaveUp => GiveUp(arguments, system, window),
                        CrashWatchOutcome.Failed => Failed,
                        _ => Done,
                    };
                }
            }
        }
    }

    /// <summary>
    /// Opens an event the watch can do without (the panel event, <see cref="CrashWatch.PanelEventName"/>).
    /// </summary>
    /// <param name="name">The event's name.</param>
    /// <returns>The event, or <see langword="null"/> when it does not exist or this process may not use it.</returns>
    private static EventWaitHandle? TryOpenOptionalEvent(string name)
    {
        try
        {
            return EventWaitHandle.TryOpenExisting(name, out var opened) ? opened : null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // An event of that name this process may not use was not made by the app: the watch goes on without it.
            return null;
        }
    }

    /// <summary>
    /// After the watcher gave up: an icon in the notification area and one notification, both of which start BetterClipboard
    /// on a click, until the user chooses, BetterClipboard is started another way, the session ends, or
    /// <see cref="CrashWatch.GiveUpIconLifetime"/> passed.
    /// </summary>
    /// <param name="arguments">What the app handed the watcher.</param>
    /// <param name="system">What the watcher needs of Windows (the log, the lock, the session).</param>
    /// <param name="window">The watcher's window (a close request ends the icon too).</param>
    /// <returns>The exit code.</returns>
    private static int GiveUp(CrashWatchArguments arguments, CrashWatchSystem system, CrashWatchWindow window)
    {
        using var chosen = new ManualResetEvent(initialState: false);
        string? choice = null;
        void Choose(string what)
        {
            // The first choice wins: a click on the notification and on the icon at once start one BetterClipboard.
            if (Interlocked.CompareExchange(ref choice, what, null) is null)
            {
                chosen.Set();
            }
        }

        const string Start = "start", Remove = "remove", Close = "close";
        TrayIcon icon;
        try
        {
            icon = new TrayIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "BetterClipboard.ico"), Truncate(CrashRecoveryText.IconTooltip, CrashRecoveryText.MaxTooltip));
        }
        catch (Win32Exception ex)
        {
            system.Log("WRN", $"Crash watcher: its notification-area icon could not be made ({ex.Message}); BetterClipboard stays closed until it is started again.");
            return Failed;
        }

        using (icon)
        {
            icon.MenuProvider = () => [new TrayMenuItem(CrashRecoveryText.StartItem, () => Choose(Start)), new TrayMenuItem(CrashRecoveryText.RemoveIconItem, () => Choose(Remove))];
            icon.Invoked += (_, _) => Choose(Start);
            icon.NotificationClicked += (_, tag) =>
            {
                if (tag == GiveUpTag)
                {
                    Choose(Start);
                }
            };
            icon.CloseRequested += (_, _) => Choose(Close);
            if (icon.CloseRequest is not null)
            {
                Choose(Close);
            }

            icon.ShowNotification(CrashRecoveryText.GiveUpTitle, CrashRecoveryText.GiveUpText, GiveUpTag);

            // Measured on the clock that runs while the PC sleeps: a day is the user's day.
            var until = system.Now + CrashWatch.GiveUpIconLifetime;
            WaitHandle[] waits = [chosen, window.CloseRequested];
            while (true)
            {
                int index = WaitHandle.WaitAny(waits, GiveUpLookInterval);
                if (index == 0)
                {
                    break;
                }

                if (index == 1 || system.SessionEnding)
                {
                    Choose(Close);
                    break;
                }

                if (system.IsAppRunning())
                {
                    // Started another way (the Start menu, a sign-in): the icon has nothing left to offer. No line: that app
                    // writes its log now.
                    return Done;
                }

                if (system.Now >= until)
                {
                    system.Log("INF", string.Create(CultureInfo.InvariantCulture,
                        $"Crash watcher: its notification-area icon was removed after {CrashWatch.GiveUpIconLifetime.TotalHours:0} hours; BetterClipboard stays closed until it is started again."));
                    return Done;
                }
            }
        }

        switch (choice)
        {
            case Start:
                // A click in the same moment as a sign-out, or as another start (the Start menu), starts nothing more.
                if (system.SessionEnding || system.IsAppRunning())
                {
                    return Done;
                }

                // Written before the start: from then on, the app writes the log.
                system.Log("INF", "Crash watcher: BetterClipboard was started again from the notification-area icon.");
                try
                {
                    // No hand-over: the app starts a watcher of its own, which counts its crashes anew.
                    using var started = arguments.UiAccess
                        ? StartThroughShellOnSta()
                        : QuietProcess.Start(ProgramPath(), StartupRegistration.BackgroundSwitch, AppContext.BaseDirectory);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    system.Log("WRN", $"Crash watcher: starting BetterClipboard from the notification-area icon failed ({ex.Message}).");
                    return Failed;
                }

                return Done;
            case Remove:
                system.Log("INF", "Crash watcher: its notification-area icon was removed; BetterClipboard stays closed until it is started again.");
                return Done;
            default:
                // Closed by Windows (a sign-out, a package update): nothing to say, and the app may write its log by now.
                return Done;
        }
    }

    /// <summary>The app's program: this program, the watcher being a mode of it.</summary>
    /// <returns>Its full path.</returns>
    private static string ProgramPath() => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "BetterClipboard.exe");

    /// <summary>
    /// Starts BetterClipboard into the notification area through the shell, on a single-threaded apartment: the only start
    /// that gives a copy with Windows' UI access its UI access again (CLAUDE.md §2.63).
    /// </summary>
    /// <returns>The started process.</returns>
    /// <exception cref="Win32Exception">The shell refused the start.</exception>
    /// <exception cref="InvalidOperationException">The shell handed back no process.</exception>
    private static QuietProcess StartThroughShellOnSta() =>
        CrashWatchSystem.OnStaThread(() => QuietProcess.StartThroughShell(ProgramPath(), StartupRegistration.BackgroundSwitch, AppContext.BaseDirectory));

    /// <summary>Cuts a text at <paramref name="max"/> characters, never inside a surrogate pair.</summary>
    /// <param name="text">The text.</param>
    /// <param name="max">The most characters.</param>
    /// <returns>The text, or its start.</returns>
    private static string Truncate(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        int length = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
        return text[..length];
    }

    /// <summary>
    /// Runs <paramref name="work"/> on a multi-threaded apartment of its own and waits for it (see the class remarks).
    /// </summary>
    /// <typeparam name="T">What it returns.</typeparam>
    /// <param name="work">The work.</param>
    /// <returns>What it returned.</returns>
    /// <exception cref="Exception">Whatever the work threw, thrown again here with its original stack.</exception>
    private static T OnMtaThread<T>(Func<T> work)
    {
        T result = default!;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = work();
            }
            catch (Exception ex)
            {
                // Carried to the main thread, whose catch turns it into the exit code.
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        })
        {
            Name = "BetterClipboard.Crash Watcher",
        };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        thread.Join();
        failure?.Throw();
        return result;
    }
}
