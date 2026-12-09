// ─────────────────────────────────────────────────────────────────────────────────────────────────────
// Callback exception lab: what WinUI 3 does with an exception that leaves one of an app's callbacks, and what
// BetterClipboard's guard (src/BetterClipboard.App/UiCallbacks.cs, src/BetterClipboard.Core/Diagnostics/CallbackGuard.cs;
// CLAUDE.md §2.84) makes of it.
//
//   CallbackExceptionLab.exe <folder>           every case, each in a process of its own; writes <folder>\summary.txt
//   CallbackExceptionLab.exe <folder> <case>    one case, logging into <folder> (what the runner starts)
//
// Each case throws an InvalidOperationException from one kind of callback: a DispatcherQueue.TryEnqueue callback, a
// DispatcherQueueTimer or DispatcherTimer tick, an AppWindow.Changed or AppWindow.Closing handler, an async void method
// after its first await, CompositionTarget.Rendering, Window.Closed, a SystemBackdrop's OnTargetConnected or
// OnDefaultSystemBackdropConfigurationChanged. Application.UnhandledException is handled as the app's App class handles
// it (logged, marked handled). The guarded cases run the same throw through the app's own UiCallbacks and CallbackGuard,
// compiled in from src. The summary says per case whether the process survived (or its exit code), whether the exception
// reached Application.UnhandledException, how many reports the guard wrote, and whether that is what was measured on
// 2026-12-09 (Windows 11 26200, the Windows App SDK packages of Directory.Packages.props). The runner's exit code is 0
// when every case behaved as measured, 1 when one did not. Re-run it after every Windows App SDK update: a case that
// changed tells which of the guard's reasons changed. The guard stays harmless where WinUI routes an exception itself.
//
// Nothing is shown: the cases' window is never activated, and the backdrop cases show theirs cloaked and off screen,
// without activation; nothing takes the keyboard. The crash cases end their process on purpose. Windows' crash dialog
// is switched off for them, but Windows still records each one: an Application Error event for CallbackExceptionLab.exe,
// a WER report, and, where local dumps are configured, a dump in %LOCALAPPDATA%\CrashDumps, which the runner deletes for
// its own children. Run it with no secrets in its environment all the same: a dump holds the process's environment.
//
// Build: dotnet build tools/probes/callback_exception_lab -c Release (self-contained). Not part of BetterClipboard.sln.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using BetterClipboard.App;
using BetterClipboard.Core.Diagnostics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;

namespace CallbackExceptionLab;

/// <summary>Entry point: the runner for a folder alone, one case with WinUI's start-up for a folder and a case.</summary>
public static class Program
{
    /// <summary>SEM_FAILCRITICALERRORS: Windows shows no dialog for a critical error of this process.</summary>
    private const uint SemFailCriticalErrors = 0x0001;

    /// <summary>SEM_NOGPFAULTERRORBOX: Windows shows no dialog when this process faults.</summary>
    private const uint SemNoGpFaultErrorBox = 0x0002;

    /// <summary>WER_FAULT_REPORTING_NO_UI: Windows Error Reporting shows nothing for this process's crash.</summary>
    private const uint WerFaultReportingNoUi = 0x20;

    /// <summary>Runs every case, or one.</summary>
    /// <param name="args">The folder, then optionally a case's name (the file's header).</param>
    /// <returns>
    /// The runner: 0 when every case behaved as measured, 1 when one did not, 4 when the runner itself failed (its reason in
    /// <c>runner-error.txt</c> in the folder). A case: 0 when the lab ended itself; a case that crashes never returns. 2 for
    /// a command line the lab does not know (a WinExe has no console to print the usage to; the file's header has it).
    /// </returns>
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 1)
        {
            try
            {
                return Runner.Run(args[0]);
            }
            catch (Exception exception)
            {
                // The runner has no console either: its failure goes into the folder it was given, when it can.
                try
                {
                    Directory.CreateDirectory(args[0]);
                    File.WriteAllText(Path.Combine(args[0], "runner-error.txt"), exception.ToString());
                }
                catch (Exception)
                {
                    // Nowhere to write it: the exit code still says the runner failed.
                }

                return 4;
            }
        }

        if (args.Length == 2 && LabCase.Find(args[1]) is { } labCase)
        {
            return RunCase(args[0], labCase);
        }

        return 2;
    }

    /// <summary>Runs one case in this process, with WinUI's start-up as BetterClipboard.App's Program does it.</summary>
    /// <param name="folder">The case's folder: its <c>lab.log</c> and the guard's <c>betterclipboard-*.log</c>.</param>
    /// <param name="labCase">The case.</param>
    /// <returns>0 once the lab ended itself; a crash case does not return.</returns>
    /// <exception cref="IOException">The folder cannot be created.</exception>
    private static int RunCase(string folder, LabCase labCase)
    {
        Directory.CreateDirectory(folder);

        // The crash cases end this process on purpose: no Windows dialog for them, and no WER window either.
        _ = SetErrorMode(SemFailCriticalErrors | SemNoGpFaultErrorBox);
        _ = WerSetFlags(WerFaultReportingNoUi);

        var log = new LabLog(Path.Combine(folder, LabLog.FileName));

        // The guard's reports land where the app's would: betterclipboard-yyyyMMdd.log, here in the case's folder.
        AppLog.Initialize(folder);
        WinRT.ComWrappersSupport.InitializeComWrappers();
        // A named parameter, not "_": a lambda's only parameter called "_" is a parameter, and "_ = new LabApp" below
        // would assign to it instead of discarding.
        Application.Start(initialization =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new LabApp(labCase, log);
        });
        log.Write("Application.Start returned");
        AppLog.Shutdown();
        return 0;
    }

    /// <summary>Sets which errors Windows shows a dialog for (kernel32 <c>SetErrorMode</c>).</summary>
    /// <param name="mode">The SEM_ flags.</param>
    /// <returns>The previous mode.</returns>
    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);

    /// <summary>Sets how Windows Error Reporting handles this process's crash (kernel32 <c>WerSetFlags</c>).</summary>
    /// <param name="flags">The WER_FAULT_REPORTING_ flags.</param>
    /// <returns>An HRESULT; the lab goes on whatever it says (a dialog-free crash is a convenience, not a need).</returns>
    [DllImport("kernel32.dll")]
    private static extern int WerSetFlags(uint flags);
}

/// <summary>The lab's own log: one line per event, appended and closed at once, so a crash right after a line keeps it.</summary>
public sealed class LabLog
{
    /// <summary>The log's file name in a case's folder.</summary>
    public const string FileName = "lab.log";

    /// <summary>Starts the line the lab writes when it ends itself: the case survived its throw.</summary>
    public const string SurvivedMarker = "survived:";

    /// <summary>Starts the line written when the exception reached <c>Application.UnhandledException</c>.</summary>
    public const string ApplicationHandlerMarker = "Application.UnhandledException:";

    /// <summary>Starts the line written when the exception reached <c>AppDomain.UnhandledException</c>.</summary>
    public const string AppDomainHandlerMarker = "AppDomain.UnhandledException:";

    /// <summary>The log file.</summary>
    private readonly string path;

    /// <summary>Keeps lines whole when a pool thread and the UI thread write at once.</summary>
    private readonly Lock gate = new();

    /// <summary>Creates the log for one file.</summary>
    /// <param name="path">The log file; created at the first line.</param>
    public LabLog(string path) => this.path = path;

    /// <summary>Appends one line with the local time.</summary>
    /// <param name="text">The line's text.</param>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public void Write(string text)
    {
        string line = string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:HH:mm:ss.fff} {text}{Environment.NewLine}");
        lock (gate)
        {
            File.AppendAllText(path, line);
        }
    }
}

/// <summary>What a case did when it was measured on 2026-12-09, and what the runner compares each run with.</summary>
/// <param name="Survives">The process ran on after the throw and ended itself.</param>
/// <param name="ReachesApplicationHandler">The exception reached <c>Application.UnhandledException</c>.</param>
/// <param name="GuardReports">How many full reports the guard writes at least; 0 means none at all. Never more than
/// <see cref="CallbackGuard.FullReportsPerSite"/>.</param>
/// <param name="GuardSummaries">The guard also writes count lines (a site that failed a hundred times or more).</param>
public sealed record Expectation(bool Survives, bool ReachesApplicationHandler, int GuardReports, bool GuardSummaries)
{
    /// <summary>The process ends, and nothing in it hears of the exception.</summary>
    public static Expectation Crashes { get; } = new(false, false, 0, false);

    /// <summary>WinUI routes the exception to <c>Application.UnhandledException</c>, and the process survives.</summary>
    public static Expectation Routed { get; } = new(true, true, 0, false);

    /// <summary>The guard catches the exception and reports it once; the process survives, and WinUI never sees it.</summary>
    public static Expectation Guarded { get; } = new(true, false, 1, false);
}

/// <summary>One case: the kind of callback that throws, guarded or not, and what was measured for it.</summary>
/// <param name="Name">The case's name on the command line and in the summary.</param>
/// <param name="Throws">What throws, for the summary.</param>
/// <param name="Wait">How long the lab waits before it ends itself when the throw did not end it.</param>
/// <param name="Expected">What was measured (<see cref="Expectation"/>).</param>
public sealed record LabCase(string Name, string Throws, TimeSpan Wait, Expectation Expected)
{
    /// <summary>The wait of most cases: their throw comes within half a second.</summary>
    private static readonly TimeSpan Usual = TimeSpan.FromSeconds(1.5);

    /// <summary>Every case, in the summary's order: the control, the bare callbacks, then the guarded ones.</summary>
    public static IReadOnlyList<LabCase> All { get; } =
    [
        new("none", "nothing (the control: the lab ends itself cleanly)", Usual, new Expectation(true, false, 0, false)),
        new("enqueue", "a DispatcherQueue.TryEnqueue callback", Usual, Expectation.Crashes),
        new("enqueue-pool", "a TryEnqueue callback queued from a pool thread", Usual, Expectation.Crashes),
        new("queue-timer", "a DispatcherQueueTimer.Tick handler", Usual, Expectation.Crashes),
        new("xaml-timer", "a DispatcherTimer.Tick handler (XAML's timer)", Usual, Expectation.Routed),
        new("appwindow-changed", "an AppWindow.Changed handler (a resize)", Usual, Expectation.Crashes),
        new("appwindow-closing", "an AppWindow.Closing handler (WM_CLOSE)", Usual, Expectation.Crashes),
        new("async-void", "an async void method after its first await", Usual, Expectation.Routed),
        new("rendering", "a CompositionTarget.Rendering handler", Usual, Expectation.Routed),
        new("window-closed", "a Window.Closed handler", Usual, Expectation.Routed),
        new("backdrop-connected", "SystemBackdrop.OnTargetConnected", Usual, new Expectation(false, true, 0, false)),
        new("backdrop-config", "SystemBackdrop.OnDefaultSystemBackdropConfigurationChanged (a theme switch)", Usual, Expectation.Routed),
        new("guarded-enqueue", "a TryEnqueueGuarded callback", Usual, Expectation.Guarded),
        new("guarded-enqueue-pool", "a TryEnqueueGuarded callback queued from a pool thread", Usual, Expectation.Guarded),
        new("guarded-queue-timer", "a DispatcherQueueTimer.Tick handler run through UiCallbacks.Run", Usual, Expectation.Guarded),
        new("guarded-queue-timer-repeat", "the same on a repeating timer, failing at every tick for 4 s", TimeSpan.FromSeconds(4),
            new Expectation(true, false, CallbackGuard.FullReportsPerSite, true)),
        new("guarded-xaml-timer", "a DispatcherTimer.Tick handler run through UiCallbacks.Run", Usual, Expectation.Guarded),
        new("guarded-appwindow-changed", "an AppWindow.Changed handler run through UiCallbacks.Run", Usual, Expectation.Guarded),
        new("guarded-appwindow-closing", "an AppWindow.Closing handler run through UiCallbacks.Run", Usual, Expectation.Guarded),
        new("guarded-backdrop-connected", "OnTargetConnected catching its failure and reporting it (UiCallbacks.Report)", Usual,
            Expectation.Guarded),
    ];

    /// <summary>Finds a case by its exact name.</summary>
    /// <param name="name">The name from the command line.</param>
    /// <returns>The case, or <see langword="null"/> for a name the lab does not know.</returns>
    public static LabCase? Find(string name) =>
        All.FirstOrDefault(labCase => string.Equals(labCase.Name, name, StringComparison.Ordinal));
}

/// <summary>
/// The lab's application: starts one case at launch, logs what reaches the process-wide handlers the way
/// BetterClipboard's App class handles them, and ends itself after the case's wait when the throw did not end it.
/// </summary>
public sealed partial class LabApp : Application
{
    /// <summary>WM_CLOSE: what Alt+F4 and a plain <c>taskkill</c> send a window.</summary>
    private const uint WmClose = 0x0010;

    /// <summary>DWMWA_CLOAK: hides a shown window from the screen without hiding it from the window manager.</summary>
    private const int DwmwaCloak = 13;

    /// <summary>The case this process runs.</summary>
    private readonly LabCase labCase;

    /// <summary>The case's log.</summary>
    private readonly LabLog log;

    /// <summary>The case's window: never activated, so it never shows (the backdrop cases show it cloaked).</summary>
    private Window? window;

    /// <summary>A queue timer a case runs, kept here so it lives until the lab ends.</summary>
    private DispatcherQueueTimer? caseTimer;

    /// <summary>A XAML timer a case runs, kept here so it lives until the lab ends.</summary>
    private DispatcherTimer? xamlTimer;

    /// <summary>Ends the lab after the case's wait.</summary>
    private DispatcherQueueTimer? endTimer;

    /// <summary>How often the repeating case's tick threw, for the log.</summary>
    private int repeatedThrows;

    /// <summary>Creates the lab's application for one case.</summary>
    /// <param name="labCase">The case.</param>
    /// <param name="log">The case's log.</param>
    public LabApp(LabCase labCase, LabLog log)
    {
        this.labCase = labCase;
        this.log = log;
        UnhandledException += OnApplicationUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
    }

    /// <summary>Starts the case and the timer that ends the lab.</summary>
    /// <param name="args">Launch arguments (unused).</param>
    /// <remarks>
    /// Nothing here catches: an exception that leaves the case's start (the resize that raises <c>AppWindow.Changed</c>
    /// does so within this call) must meet WinUI exactly as it would meet it in the app, or the lab would measure its own
    /// catch.
    /// </remarks>
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // The lab ends itself after the case's wait: a window that closes (Window.Closed, WM_CLOSE) must not end it first.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        window = new Window();
        log.Write($"case {labCase.Name}: throws from {labCase.Throws}");

        DispatcherQueue queue = DispatcherQueue.GetForCurrentThread();
        endTimer = queue.CreateTimer();
        endTimer.Interval = labCase.Wait;
        endTimer.IsRepeating = false;
        endTimer.Tick += End;
        endTimer.Start();

        StartCase(queue, window);
    }

    /// <summary>Sets up the case's throw.</summary>
    /// <param name="queue">The UI thread's queue.</param>
    /// <param name="caseWindow">The case's window.</param>
    private void StartCase(DispatcherQueue queue, Window caseWindow)
    {
        switch (labCase.Name)
        {
            case "none":
                break;
            case "enqueue":
                _ = queue.TryEnqueue(() => Throw("a TryEnqueue callback"));
                break;
            case "enqueue-pool":
                _ = Task.Run(() => queue.TryEnqueue(() => Throw("a TryEnqueue callback queued from a pool thread")));
                break;
            case "queue-timer":
                caseTimer = StartQueueTimer(queue, repeating: false, (_, _) => Throw("a DispatcherQueueTimer tick"));
                break;
            case "xaml-timer":
                xamlTimer = StartXamlTimer((_, _) => Throw("a DispatcherTimer tick"));
                break;
            case "appwindow-changed":
                caseWindow.AppWindow.Changed += (_, _) => Throw("an AppWindow.Changed handler");
                caseWindow.AppWindow.Resize(new SizeInt32(333, 222));
                break;
            case "appwindow-closing":
                caseWindow.AppWindow.Closing += (_, _) => Throw("an AppWindow.Closing handler");
                PostClose(caseWindow);
                break;
            case "async-void":
                ThrowAfterAnAwait();
                break;
            case "rendering":
                CompositionTarget.Rendering += ThrowOnFirstFrame;
                break;
            case "window-closed":
                var closing = new Window();
                closing.Closed += (_, _) => Throw("a Window.Closed handler");
                closing.Close();
                break;
            case "backdrop-connected":
                _ = ShowCloaked(caseWindow, new ThrowingBackdrop(ThrowingBackdrop.Moment.Connected, Throw));
                break;
            case "backdrop-config":
                Grid content = ShowCloaked(caseWindow, new ThrowingBackdrop(ThrowingBackdrop.Moment.ConfigurationChanged, Throw));

                // The backdrop's configuration follows the content's theme; the switch comes once the window drew.
                caseTimer = StartQueueTimer(queue, repeating: false, (_, _) => SwitchTheme(content), TimeSpan.FromMilliseconds(400));
                break;
            case "guarded-enqueue":
                _ = queue.TryEnqueueGuarded(() => Throw("a TryEnqueueGuarded callback"));
                break;
            case "guarded-enqueue-pool":
                _ = Task.Run(() => queue.TryEnqueueGuarded(() => Throw("a TryEnqueueGuarded callback queued from a pool thread")));
                break;
            case "guarded-queue-timer":
                caseTimer = StartQueueTimer(queue, repeating: false,
                    (_, _) => UiCallbacks.Run(() => Throw("a guarded DispatcherQueueTimer tick")));
                break;
            case "guarded-queue-timer-repeat":
                caseTimer = StartQueueTimer(queue, repeating: true, (_, _) => UiCallbacks.Run(ThrowAgain), TimeSpan.FromMilliseconds(1));
                break;
            case "guarded-xaml-timer":
                xamlTimer = StartXamlTimer((_, _) => UiCallbacks.Run(() => Throw("a guarded DispatcherTimer tick")));
                break;
            case "guarded-appwindow-changed":
                caseWindow.AppWindow.Changed += (_, _) => UiCallbacks.Run(() => Throw("a guarded AppWindow.Changed handler"));
                caseWindow.AppWindow.Resize(new SizeInt32(333, 222));
                break;
            case "guarded-appwindow-closing":
                caseWindow.AppWindow.Closing += (_, _) => UiCallbacks.Run(() => Throw("a guarded AppWindow.Closing handler"));
                PostClose(caseWindow);
                break;
            case "guarded-backdrop-connected":
                _ = ShowCloaked(caseWindow, new GuardedBackdrop(Throw));
                break;
            default:
                log.Write($"no such case: {labCase.Name}");
                break;
        }
    }

    /// <summary>Logs where the throw comes from, then throws.</summary>
    /// <param name="where">The callback that throws.</param>
    /// <exception cref="InvalidOperationException">Always: the case's exception.</exception>
    private void Throw(string where)
    {
        log.Write($"{where}: throwing");
        throw new InvalidOperationException($"Lab exception from {where}.");
    }

    /// <summary>The repeating case's throw: counted, and logged only the first time (it comes every tick).</summary>
    /// <exception cref="InvalidOperationException">Always: the case's exception.</exception>
    private void ThrowAgain()
    {
        if (Interlocked.Increment(ref repeatedThrows) == 1)
        {
            log.Write("a guarded repeating DispatcherQueueTimer tick: throwing at every tick");
        }

        throw new InvalidOperationException("Lab exception from a repeating tick.");
    }

    /// <summary>Throws after its first await, from the code the synchronization context resumes.</summary>
    private async void ThrowAfterAnAwait()
    {
        await Task.Delay(50);
        Throw("an async void method after its first await");
    }

    /// <summary>Throws from the first frame's <c>CompositionTarget.Rendering</c>, once.</summary>
    /// <param name="sender">Unused.</param>
    /// <param name="args">Unused.</param>
    private void ThrowOnFirstFrame(object? sender, object args)
    {
        // Once: XAML calls a Rendering handler at every frame.
        CompositionTarget.Rendering -= ThrowOnFirstFrame;
        Throw("a CompositionTarget.Rendering handler");
    }

    /// <summary>Starts a queue timer with one handler.</summary>
    /// <param name="queue">The UI thread's queue.</param>
    /// <param name="repeating">Whether it ticks again and again.</param>
    /// <param name="tick">The handler.</param>
    /// <param name="interval">The interval; 100 ms when not given.</param>
    /// <returns>The running timer.</returns>
    private static DispatcherQueueTimer StartQueueTimer(
        DispatcherQueue queue,
        bool repeating,
        TypedEventHandler<DispatcherQueueTimer, object> tick,
        TimeSpan? interval = null)
    {
        DispatcherQueueTimer timer = queue.CreateTimer();
        timer.Interval = interval ?? TimeSpan.FromMilliseconds(100);
        timer.IsRepeating = repeating;
        timer.Tick += tick;
        timer.Start();
        return timer;
    }

    /// <summary>Starts a XAML timer that ticks once (it is stopped before the case's handler runs).</summary>
    /// <param name="tick">The case's handler.</param>
    /// <returns>The running timer.</returns>
    private static DispatcherTimer StartXamlTimer(EventHandler<object> tick)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };

        // A DispatcherTimer always repeats: the first handler stops it, so the case's handler runs once.
        timer.Tick += (_, _) => timer.Stop();
        timer.Tick += tick;
        timer.Start();
        return timer;
    }

    /// <summary>Gives a window a backdrop and shows it cloaked and off screen, without activation: nothing appears.</summary>
    /// <param name="caseWindow">The window.</param>
    /// <param name="backdrop">The backdrop under test.</param>
    /// <returns>The window's content, whose theme the configuration case switches.</returns>
    private static Grid ShowCloaked(Window caseWindow, SystemBackdrop backdrop)
    {
        var content = new Grid();
        caseWindow.Content = content;
        caseWindow.SystemBackdrop = backdrop;
        nint handle = Win32Interop.GetWindowFromWindowId(caseWindow.AppWindow.Id);
        int cloak = 1;
        _ = DwmSetWindowAttribute(handle, DwmwaCloak, ref cloak, sizeof(int));
        caseWindow.AppWindow.Move(new PointInt32(-32000, -32000));
        caseWindow.AppWindow.Show(false);
        return content;
    }

    /// <summary>Switches the content's theme, which changes the backdrop's configuration.</summary>
    /// <param name="content">The window's content.</param>
    private void SwitchTheme(Grid content)
    {
        log.Write("switching the content's theme");
        content.RequestedTheme = content.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
    }

    /// <summary>Posts WM_CLOSE to a window, as Alt+F4 does.</summary>
    /// <param name="caseWindow">The window.</param>
    private static void PostClose(Window caseWindow) =>
        _ = PostMessage(Win32Interop.GetWindowFromWindowId(caseWindow.AppWindow.Id), WmClose, 0, 0);

    /// <summary>Ends the lab after the case's wait: the throw did not end the process.</summary>
    /// <param name="sender">The end timer.</param>
    /// <param name="args">Unused.</param>
    private void End(DispatcherQueueTimer sender, object args)
    {
        // A tick of its own: an exception leaving it would end the lab the way the crash cases do, so nothing leaves it.
        try
        {
            caseTimer?.Stop();
            xamlTimer?.Stop();
            int throws = Volatile.Read(ref repeatedThrows);
            if (throws > 0)
            {
                log.Write($"the repeating tick threw {throws} times");
            }

            log.Write($"{LabLog.SurvivedMarker} ending the lab");
            try
            {
                window?.Close();
            }
            catch (Exception exception)
            {
                // WM_CLOSE closed it already in the closing cases.
                log.Write($"closing the window failed ({exception.GetType().Name}): it was closed already");
            }

            Exit();
        }
        catch (Exception exception)
        {
            log.Write($"ending failed ({exception.GetType().Name}); ending the process");
            Environment.Exit(3);
        }
    }

    /// <summary>Logs what reached <c>Application.UnhandledException</c> and marks it handled, as the app's App does.</summary>
    /// <param name="sender">The application.</param>
    /// <param name="e">The exception.</param>
    private void OnApplicationUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        log.Write($"{LabLog.ApplicationHandlerMarker} {e.Exception?.GetType().Name}; marked handled, as BetterClipboard's App does");
        e.Handled = true;
    }

    /// <summary>Logs what reached <c>AppDomain.UnhandledException</c> (the process ends after it).</summary>
    /// <param name="sender">The domain.</param>
    /// <param name="e">The exception.</param>
    private void OnAppDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e) =>
        log.Write($"{LabLog.AppDomainHandlerMarker} {(e.ExceptionObject as Exception)?.GetType().Name} (terminating: {e.IsTerminating})");

    /// <summary>Posts a message to a window's queue (user32 <c>PostMessageW</c>).</summary>
    /// <param name="window">The window.</param>
    /// <param name="message">The message.</param>
    /// <param name="wParam">Its first value.</param>
    /// <param name="lParam">Its second value.</param>
    /// <returns><see langword="true"/> when it was posted.</returns>
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    /// <summary>Sets a window attribute of the desktop window manager (dwmapi <c>DwmSetWindowAttribute</c>).</summary>
    /// <param name="window">The window.</param>
    /// <param name="attribute">The DWMWA_ attribute.</param>
    /// <param name="value">The value.</param>
    /// <param name="size">The value's size in bytes.</param>
    /// <returns>An HRESULT; a window that cannot be cloaked is still off screen.</returns>
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}

/// <summary>A backdrop whose XAML callbacks throw at the case's moment (the bare backdrop cases).</summary>
public sealed partial class ThrowingBackdrop : SystemBackdrop
{
    /// <summary>When the backdrop throws.</summary>
    public enum Moment
    {
        /// <summary>In <c>OnTargetConnected</c>, when the window first draws.</summary>
        Connected,

        /// <summary>In <c>OnDefaultSystemBackdropConfigurationChanged</c>, when the theme changes.</summary>
        ConfigurationChanged,
    }

    /// <summary>When this backdrop throws.</summary>
    private readonly Moment moment;

    /// <summary>The lab's throw (it logs first).</summary>
    private readonly Action<string> thrower;

    /// <summary>Creates a backdrop that throws at <paramref name="moment"/>.</summary>
    /// <param name="moment">When to throw.</param>
    /// <param name="thrower">The lab's throw.</param>
    public ThrowingBackdrop(Moment moment, Action<string> thrower)
    {
        this.moment = moment;
        this.thrower = thrower;
    }

    /// <summary>Connects as every backdrop does, then throws in the connection case.</summary>
    /// <param name="connectedTarget">The window's backdrop target.</param>
    /// <param name="xamlRoot">The window's XAML root.</param>
    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        if (moment == Moment.Connected)
        {
            thrower("SystemBackdrop.OnTargetConnected");
        }
    }

    /// <summary>Follows the configuration as every backdrop does, then throws in the configuration case.</summary>
    /// <param name="target">The window's backdrop target.</param>
    /// <param name="xamlRoot">The window's XAML root.</param>
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnDefaultSystemBackdropConfigurationChanged(target, xamlRoot);
        if (moment == Moment.ConfigurationChanged)
        {
            thrower("SystemBackdrop.OnDefaultSystemBackdropConfigurationChanged");
        }
    }
}

/// <summary>
/// A backdrop whose connection catches its own failure and reports it through the guard, as the panel's backdrop does
/// (<c>AdjustableAcrylicBackdrop</c>, CLAUDE.md §2.84).
/// </summary>
public sealed partial class GuardedBackdrop : SystemBackdrop
{
    /// <summary>The lab's throw (it logs first).</summary>
    private readonly Action<string> thrower;

    /// <summary>Creates the backdrop.</summary>
    /// <param name="thrower">The lab's throw.</param>
    public GuardedBackdrop(Action<string> thrower) => this.thrower = thrower;

    /// <summary>Connects, throws, and reports the exception instead of letting it reach WinUI.</summary>
    /// <param name="connectedTarget">The window's backdrop target.</param>
    /// <param name="xamlRoot">The window's XAML root.</param>
    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        try
        {
            base.OnTargetConnected(connectedTarget, xamlRoot);
            thrower("a guarded SystemBackdrop.OnTargetConnected");
        }
        catch (Exception exception)
        {
            UiCallbacks.Report(exception);
        }
    }
}

/// <summary>What one case did in its process.</summary>
/// <param name="Case">The case.</param>
/// <param name="ExitCode">The process's exit code (an NTSTATUS for a crash).</param>
/// <param name="TimedOut">The process did not end in time and was ended by the runner.</param>
/// <param name="Survived">The lab ended itself after the throw.</param>
/// <param name="ReachedApplicationHandler">The exception reached <c>Application.UnhandledException</c>.</param>
/// <param name="ReachedAppDomainHandler">An exception reached <c>AppDomain.UnhandledException</c>.</param>
/// <param name="GuardReports">The guard's full reports in the case's app log.</param>
/// <param name="GuardSummaries">The guard's count lines in the case's app log.</param>
/// <param name="DumpDeleted">A crash dump of the process was found in the user's CrashDumps folder and deleted.</param>
public sealed record CaseResult(
    LabCase Case,
    int ExitCode,
    bool TimedOut,
    bool Survived,
    bool ReachedApplicationHandler,
    bool ReachedAppDomainHandler,
    int GuardReports,
    int GuardSummaries,
    bool DumpDeleted)
{
    /// <summary>The case did what was measured (<see cref="Expectation"/>): a hang never counts as either outcome.</summary>
    public bool AsMeasured
    {
        get
        {
            Expectation expected = Case.Expected;
            bool reports = expected.GuardReports == 0
                ? GuardReports == 0
                : GuardReports >= expected.GuardReports && GuardReports <= CallbackGuard.FullReportsPerSite;
            return !TimedOut
                && Survived == expected.Survives
                && ReachedApplicationHandler == expected.ReachesApplicationHandler
                && reports
                && (expected.GuardSummaries ? GuardSummaries > 0 : GuardSummaries == 0);
        }
    }

    /// <summary>The outcome in words: survived, ended with its exit code, or hung.</summary>
    public string Outcome => TimedOut
        ? "hung (ended by the runner)"
        : Survived
            ? "survived"
            : string.Create(CultureInfo.InvariantCulture, $"ended 0x{unchecked((uint)ExitCode):X8}");
}

/// <summary>Runs every case in a process of its own and writes the summary.</summary>
internal static class Runner
{
    /// <summary>How long past its wait a case may take before the runner ends it (a crash's report takes a moment).</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(20);

    /// <summary>Runs every case and writes <c>summary.txt</c> into <paramref name="folder"/>.</summary>
    /// <param name="folder">The run's folder; each case gets a folder of its own in it.</param>
    /// <returns>0 when every case behaved as measured, 1 when one did not.</returns>
    /// <exception cref="InvalidOperationException">The lab cannot tell where its program is, or a case did not start.</exception>
    /// <exception cref="IOException">A folder or a file cannot be written.</exception>
    public static int Run(string folder)
    {
        string root = Path.GetFullPath(folder);
        Directory.CreateDirectory(root);
        string program = Environment.ProcessPath ?? throw new InvalidOperationException("The lab cannot tell where its program is.");

        var results = new List<CaseResult>();
        foreach (LabCase labCase in LabCase.All)
        {
            string caseFolder = Path.Combine(root, labCase.Name);
            Directory.CreateDirectory(caseFolder);
            ClearLogs(caseFolder);
            results.Add(RunCase(program, labCase, caseFolder));
        }

        File.WriteAllText(Path.Combine(root, "summary.txt"), Summarize(results), new UTF8Encoding(false));
        return results.TrueForAll(result => result.AsMeasured) ? 0 : 1;
    }

    /// <summary>Deletes the logs an earlier run left in a case's folder (only the lab's own files).</summary>
    /// <param name="caseFolder">The case's folder.</param>
    /// <exception cref="IOException">A log is in use.</exception>
    private static void ClearLogs(string caseFolder)
    {
        File.Delete(Path.Combine(caseFolder, LabLog.FileName));
        foreach (string appLog in Directory.EnumerateFiles(caseFolder, "betterclipboard-*.log"))
        {
            File.Delete(appLog);
        }
    }

    /// <summary>Runs one case in a process of its own and reads what it did.</summary>
    /// <param name="program">The lab's program.</param>
    /// <param name="labCase">The case.</param>
    /// <param name="caseFolder">The case's folder.</param>
    /// <returns>What the case did.</returns>
    /// <exception cref="InvalidOperationException">The case's process did not start.</exception>
    private static CaseResult RunCase(string program, LabCase labCase, string caseFolder)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false };
        start.ArgumentList.Add(caseFolder);
        start.ArgumentList.Add(labCase.Name);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException($"The case {labCase.Name} did not start.");
        int processId = process.Id;
        bool timedOut = !process.WaitForExit(labCase.Wait + Grace);
        if (timedOut)
        {
            process.Kill();
            process.WaitForExit();
        }

        int exitCode = process.ExitCode;
        bool dumpDeleted = exitCode != 0 && DeleteDump(program, processId);
        string[] lab = ReadLines(Path.Combine(caseFolder, LabLog.FileName));
        string[] app = Directory.EnumerateFiles(caseFolder, "betterclipboard-*.log").SelectMany(ReadLines).ToArray();
        return new CaseResult(
            labCase,
            exitCode,
            timedOut,
            Survived: !timedOut && exitCode == 0 && lab.Any(line => line.Contains(LabLog.SurvivedMarker, StringComparison.Ordinal)),
            ReachedApplicationHandler: lab.Any(line => line.Contains(LabLog.ApplicationHandlerMarker, StringComparison.Ordinal)),
            ReachedAppDomainHandler: lab.Any(line => line.Contains(LabLog.AppDomainHandlerMarker, StringComparison.Ordinal)),
            GuardReports: app.Count(line => line.Contains("[ERR]", StringComparison.Ordinal)
                && line.Contains("A callback failed", StringComparison.Ordinal)),
            GuardSummaries: app.Count(line => line.Contains("[ERR]", StringComparison.Ordinal)
                && line.Contains("A callback in ", StringComparison.Ordinal)),
            DumpDeleted: dumpDeleted);
    }

    /// <summary>Reads a log's lines, or none when it does not exist (a case that crashed before its first line).</summary>
    /// <param name="path">The log.</param>
    /// <returns>Its lines.</returns>
    /// <exception cref="IOException">The log cannot be read.</exception>
    private static string[] ReadLines(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        // Shared, like the app's own log: a writer of another process may still hold it a moment after its exit.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// Deletes the crash dump Windows wrote for one of the runner's own children into the user's CrashDumps folder, where
    /// local dumps are configured. Only that one file: its name holds the child's process id.
    /// </summary>
    /// <param name="program">The lab's program (its name starts the dump's name).</param>
    /// <param name="processId">The child's process id.</param>
    /// <returns><see langword="true"/> when a dump was found and deleted.</returns>
    private static bool DeleteDump(string program, int processId)
    {
        string dump = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CrashDumps",
            string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(program)}.{processId}.dmp"));

        // WER writes the dump before it ends the process; one more look a second later covers a slow disk.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (File.Exists(dump))
            {
                try
                {
                    File.Delete(dump);
                    return true;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Still being written: the next look tries again.
                }
            }

            Thread.Sleep(1000);
        }

        return false;
    }

    /// <summary>The summary: what ran it, one row per case, the cases' throws, and the verdict.</summary>
    /// <param name="results">Every case's result.</param>
    /// <returns>The summary's text.</returns>
    private static string Summarize(List<CaseResult> results)
    {
        var text = new StringBuilder();
        text.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"Callback exception lab, {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z, Windows {Environment.OSVersion.Version}"));
        text.AppendLine($"Microsoft.UI.Xaml.dll {VersionOf("Microsoft.UI.Xaml.dll")}, Microsoft.WindowsAppRuntime.dll {VersionOf("Microsoft.WindowsAppRuntime.dll")}");
        text.AppendLine();
        text.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"{"case",-28} {"outcome",-33} {"app handler",-12} {"guard",-14} {"as measured"}"));
        foreach (CaseResult result in results)
        {
            string guard = result.GuardSummaries > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{result.GuardReports} + {result.GuardSummaries} counts")
                : result.GuardReports.ToString(CultureInfo.InvariantCulture);
            string outcome = result.DumpDeleted ? result.Outcome + " (dump deleted)" : result.Outcome;
            string handler = result.ReachedApplicationHandler ? "yes" : "no";
            if (result.ReachedAppDomainHandler)
            {
                handler += " (+AppDomain)";
            }

            text.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{result.Case.Name,-28} {outcome,-33} {handler,-12} {guard,-14} {(result.AsMeasured ? "yes" : "CHANGED")}"));
        }

        text.AppendLine();
        text.AppendLine("What each case throws from:");
        foreach (CaseResult result in results)
        {
            text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  {result.Case.Name,-28} {result.Case.Throws}"));
        }

        int changed = results.Count(result => !result.AsMeasured);
        text.AppendLine();
        text.AppendLine(changed == 0
            ? string.Create(CultureInfo.InvariantCulture, $"All {results.Count} cases behaved as measured on 2026-12-09.")
            : string.Create(CultureInfo.InvariantCulture,
                $"{changed} of {results.Count} cases behaved differently from 2026-12-09's measurement (CHANGED above)."));
        return text.ToString();
    }

    /// <summary>The file version of a DLL next to the lab's program, for the summary's header.</summary>
    /// <param name="fileName">The DLL's file name.</param>
    /// <returns>Its file version, or "missing".</returns>
    private static string VersionOf(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, fileName);
        return File.Exists(path) ? FileVersionInfo.GetVersionInfo(path).FileVersion ?? "unknown" : "missing";
    }
}
