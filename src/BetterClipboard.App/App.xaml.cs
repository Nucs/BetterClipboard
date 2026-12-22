using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App;

/// <summary>
/// The WinUI application object: hosts <see cref="AppController"/> and keeps the process alive as a
/// tray app even when no window is open.
/// </summary>
public partial class App : Application
{
    private readonly StartupOptions options;
    private readonly SingleInstance instance;

    /// <summary>What a silent restart's process held before the old one let go (CLAUDE.md §2.46); handed to the controller.</summary>
    private readonly RestartBridge? bridge;
    private AppController? controller;

    /// <summary>
    /// Whether the controller's start failed and the app quit for it: <c>Program.Main</c> then ends the process with
    /// <see cref="Core.Diagnostics.CrashWatch.StartupFailedExitCode"/> instead of 0.
    /// </summary>
    /// <remarks>
    /// Why: a crash watcher that started this process again after a crash (CLAUDE.md §2.85) reads its exit code. Exit code 0
    /// means "it ended on its own", which is never started again, while a start that failed right after a crash (a file
    /// the crashed process held, held a moment longer) is worth another try, counted like a crash so that a lasting failure
    /// still ends at the same limit. A start nobody watches ends the same way; nothing else reads the code.
    /// </remarks>
    internal static bool StartupFailed { get; private set; }

    /// <summary>
    /// Creates the application.
    /// </summary>
    /// <param name="options">Parsed command line.</param>
    /// <param name="instance">
    /// The single-instance guard, used to receive activation requests. It holds the lock, except in a Microsoft Store
    /// edition that was started while another edition runs: that one takes the lock in its setup (CLAUDE.md §2.47).
    /// </param>
    /// <param name="bridge">
    /// For a silent restart (CLAUDE.md §2.46): the shortcuts and the tray icon this process held before the old one let go;
    /// <see langword="null"/> for any other start.
    /// </param>
    public App(StartupOptions options, SingleInstance instance, RestartBridge? bridge = null)
    {
        this.options = options;
        this.instance = instance;
        this.bridge = bridge;
        InitializeComponent();

        // A tray utility must survive closing its last window; only "Exit" ends the process.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            AppLog.Error("Unhandled exception (process terminating).", e.ExceptionObject as Exception);

            // The crash's error report (CLAUDE.md §2.86), kept for the next start to offer or send; nothing when reports
            // are off. After the log line: should writing the report fail too, the log still says what happened.
            ErrorReportCapture.SaveUnhandled(e.ExceptionObject as Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Error("Unobserved task exception.", e.Exception);
            e.SetObserved();
        };
    }

    /// <summary>Creates the controller and starts capturing.</summary>
    /// <param name="args">Launch arguments (unused; see <see cref="StartupOptions"/>).</param>
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        controller = new AppController(dispatcher, options, instance)
        {
            RestartBridge = bridge,

            // A silent restart hands the commands sent from then on to the next process (CLAUDE.md §2.46).
            StopListeningForCommands = instance.StopListening,

            // A start that waited for its files (CLAUDE.md §2.88) fails long after Start returned.
            StartFailed = FailStart,
        };
        try
        {
            controller.Start();
        }
        catch (Exception ex)
        {
            FailStart(ex);
            return;
        }

        // A Microsoft Store edition that starts while another edition runs has no lock yet (CLAUDE.md §2.47): it listens
        // once its setup closed that copy and took the lock (AppController.Store.cs).
        if (instance.IsPrimary)
        {
            Listen(dispatcher);
        }
        else
        {
            controller.BecamePrimary += (_, _) => Listen(dispatcher);
        }
    }

    /// <summary>
    /// Ends the app after a start that failed for good. Without storage or the clipboard listener the app is useless: it logs
    /// the reason and quits cleanly rather than lingering as a tray icon that silently records nothing. A start by hand also
    /// says it in a message box, because its user is looking at the screen and would otherwise see nothing at all.
    /// </summary>
    /// <param name="ex">Why the start failed.</param>
    private void FailStart(Exception ex)
    {
        AppLog.Error("Startup failed.", ex);

        // A silent restart's bridge would hold the shortcuts until its timer let go: give them back now.
        bridge?.Dispose();
        StartupFailed = true;
        if (!options.Background)
        {
            // The innermost reason: what wraps it says only that the start failed, which the title says already.
            var (title, text) = HistorySafetyText.StartFailed(ex.GetBaseException().Message, controller?.Paths.LogDirectory ?? string.Empty);
            NativeMessageBox.ShowError(title, text);
        }

        AppLog.Shutdown();
        Exit();
    }

    /// <summary>
    /// Starts answering what later launches ask of this instance (<c>--show-flyout</c>, <c>--exit</c>, a plain launch).
    /// </summary>
    /// <param name="dispatcher">The UI thread's dispatcher, where every command is carried out.</param>
    private void Listen(DispatcherQueue dispatcher)
    {
        instance.Listen(command => dispatcher.TryEnqueueGuarded(() =>
        {
            switch (command)
            {
                case InstanceCommand.ShowFlyout:
                    // Captured on the UI thread right after the signal: the foreground window is still
                    // whatever the user was working in, so pasting goes back there.
                    controller!.ShowFlyout(ForegroundContext.Capture());
                    break;
                case InstanceCommand.Exit:
                    controller!.ExitOnRequest();
                    break;
                default:
                    // A plain second launch: Settings, or the error reports that wait for the user's answer. The Microsoft
                    // Store edition's failure notification arrives here too: Windows turns its click into a launch of the
                    // packaged app, which hands it over to this copy (CLAUDE.md §2.86).
                    controller!.ShowForLaunch();
                    break;
            }
        }));
    }

    /// <summary>
    /// Logs UI exceptions and keeps running: a glitch in a view must not stop clipboard capture.
    /// </summary>
    /// <param name="sender">The application.</param>
    /// <param name="e">Exception data.</param>
    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        AppLog.Error("Unhandled UI exception.", e.Exception);
        e.Handled = true;
    }
}
