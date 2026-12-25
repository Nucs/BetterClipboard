using System.ComponentModel;
using BetterClipboard.App.Interop;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Shell;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace BetterClipboard.App.Views;

/// <summary>
/// The Microsoft Store edition's setup window (CLAUDE.md §2.47): what it does about another copy of BetterClipboard on
/// the PC (checks, the move, or how to remove it), and the welcome whose <em>Start</em> is the user's yes.
/// <c>AppController.Store.cs</c> fills its <see cref="ViewModel"/> page by page and waits for a button with
/// <see cref="NextChoiceAsync"/>.
/// </summary>
/// <remarks>
/// <para>
/// Made in code, around a <see cref="StoreSetupView"/>: a window's own compiled bindings would keep the closed window
/// in memory (CLAUDE.md §2.45); a UserControl's do not. Windows draws its title bar, for the same section's other
/// reason (an extended title bar leaks GDI handles per window lifetime).
/// </para>
/// <para>
/// Closing the window is the way out, like its Quit link: every pending and later <see cref="NextChoiceAsync"/> then
/// answers <see cref="SetupChoice.Quit"/>, and the controller ends the app. Nothing is recorded before the welcome's
/// <em>Start</em>, so quitting here leaves no trace but the log.
/// </para>
/// <para>
/// <b>Closed from outside</b> (since 2026-12-13). Windows ending the app or the session (an update or removal of this
/// edition, a sign-out: WinUI closes the window on it) and another program (Task Manager's <em>End task</em>,
/// <c>taskkill</c> without <c>/F</c>, a script's <c>CloseMainWindow</c>) are never refused, not even while a check or
/// the move runs: Windows ends a process that does not answer about 30 s later, Task Manager about 0.75 s later, and
/// both count that as a hang (CLAUDE.md §2.82). Until then the window refused every close while busy. Such a close
/// also asks the controller for the exit (<see cref="AppController.SetupClosedFromOutside"/>): no tray icon exists
/// yet to hear Windows, and a move under way would otherwise keep the process past the window. A move cut short that
/// way is as safe as one a power loss cuts: its copy stays marked unfinished and the next start settles it (CLAUDE.md
/// §2.47), and an uninstall already started finishes in its own process. The window tells those closes apart from the
/// user's through an <see cref="EndSessionWatch"/> and a <see cref="WindowCloseWatch"/>; the user's own close (its
/// close button, Alt+F4) is still refused while busy.
/// </para>
/// </remarks>
public sealed class StoreSetupWindow : Window
{
    /// <summary>
    /// The window's size in DIPs: room for the lead, four lines with two-line details and an error bar under them
    /// (measured on the test desktop: at 640 DIPs the fourth line was cut off by the error bar). On a smaller screen
    /// the window is as tall as the work area (<see cref="SizeAndCenter"/>) and the lines scroll.
    /// </summary>
    private const double WidthDip = 600;

    /// <summary>See <see cref="WidthDip"/>.</summary>
    private const double HeightDip = 720;

    private readonly StoreSetupView view;
    private readonly nint hwnd;

    /// <summary>The app controller, told when the window is closed from outside (<see cref="OnClosed"/>).</summary>
    private readonly AppController controller;

    /// <summary>
    /// Notes Windows' question before it ends the app or the session, so its close is never refused while busy and
    /// counts as Windows' (<see cref="OnClosing"/>, <see cref="OnClosed"/>); <see langword="null"/> when the window
    /// could not be watched (such a close then counts as the user's, refused while busy as before 2026-12-13).
    /// </summary>
    private readonly EndSessionWatch? endSession;

    /// <summary>
    /// Tells another program's close of the window (Task Manager's <em>End task</em>, <c>taskkill</c> without <c>/F</c>, a
    /// script's <c>CloseMainWindow</c>) from the user's; <see langword="null"/> when the window could not be watched
    /// (such a close then counts as the user's).
    /// </summary>
    private readonly WindowCloseWatch? closeWatch;

    /// <summary>The button press the controller waits for; replaced after each press.</summary>
    private TaskCompletionSource<SetupChoice> choice = NewChoice();

    /// <summary>
    /// Set once the window closed: nothing is waited for any more. <see cref="CloseWhenDone"/> sets it before it closes
    /// the window itself, so that close is never read as one from outside: whether WinUI's <see cref="Window.Close"/>
    /// goes through a <c>WM_CLOSE</c> (which the close watch would read as another program's) is WinUI's own business.
    /// </summary>
    private bool closed;

    /// <summary>
    /// Creates the window (not yet shown; call <see cref="Present"/>).
    /// </summary>
    /// <param name="controller">App controller (theme, icon, opening the privacy page, and the exit when the window is closed from outside).</param>
    /// <param name="viewModel">What the window shows.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public StoreSetupWindow(AppController controller, StoreSetupViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(viewModel);
        this.controller = controller;
        ViewModel = viewModel;
        view = new StoreSetupView(viewModel);
        Content = view;
        hwnd = WindowNative.GetWindowHandle(this);

        // Before anything can show it: Windows may ask its question the moment the window exists (a Store update during
        // the setup). The constructor runs on the window's own thread, which subclassing needs, and after WinUI's own
        // window procedure exists, so both watches stand in front of it (WindowCloseWatch's remarks: Order). A failure
        // costs only the telling: such a close then counts as the user's, as it did before 2026-12-13.
        try
        {
            endSession = new EndSessionWatch(hwnd);
        }
        catch (Win32Exception ex)
        {
            AppLog.Warn($"The Microsoft Store edition's setup window cannot tell Windows' close from the user's (error {ex.NativeErrorCode}); such a close counts as the user's.");
        }

        try
        {
            closeWatch = new WindowCloseWatch(hwnd);
        }
        catch (Win32Exception ex)
        {
            AppLog.Warn($"The Microsoft Store edition's setup window cannot tell another program's close from the user's (error {ex.NativeErrorCode}); such a close counts as the user's.");
        }

        Title = "BetterClipboard";
        AppWindow.SetIcon(AppController.IconPath);
        SystemBackdrop = new MicaBackdrop();
        AppController.ApplyTextLanguage(view.ThemeRoot);
        controller.ApplyTheme(view.ThemeRoot);
        ApplyCaptionTheme();
        view.ThemeRoot.ActualThemeChanged += OnThemeChanged;

        // A fixed dialog: not resizable or maximizable; minimized, a first start would seem to have done nothing.
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        SizeAndCenter();
        view.ChoiceMade += OnChoiceMade;
        view.PrivacyRequested += (_, _) => controller.OpenPrivacyPage();
        AppWindow.Closing += OnClosing;
        Closed += OnClosed;
    }

    /// <summary>What the window shows.</summary>
    public StoreSetupViewModel ViewModel { get; }

    /// <summary>The view, for the welcome's wording (<see cref="StoreSetupView.WordWelcome"/>).</summary>
    public StoreSetupView View => view;

    /// <summary>Shows the window in front, with the keyboard on its accent button.</summary>
    public void Present()
    {
        if (closed)
        {
            return;
        }

        AppWindow.Show(true);
        Activate();
        ForegroundHelper.Activate(hwnd);
        DispatcherQueue.TryEnqueueGuarded(view.FocusPrimary);
    }

    /// <summary>Hides the window without closing it (while the language picker shows in between).</summary>
    public void Conceal()
    {
        if (!closed)
        {
            AppWindow.Hide();
        }
    }

    /// <summary>
    /// Waits for the next button press.
    /// </summary>
    /// <returns>The button; <see cref="SetupChoice.Quit"/> at once when the window was closed. Never faults.</returns>
    public Task<SetupChoice> NextChoiceAsync()
    {
        if (closed)
        {
            return Task.FromResult(SetupChoice.Quit);
        }

        if (choice.Task.IsCompleted)
        {
            choice = NewChoice();
        }

        return choice.Task;
    }

    /// <summary>
    /// Closes the window because the setup is over (or the app exits); unlike the user's close, this is no request to
    /// quit, and never one from outside (<see cref="closed"/> is set first). A closed window ignores it.
    /// </summary>
    public void CloseWhenDone()
    {
        closed = true;
        Close();
    }

    /// <summary>Makes a pending press; continuations run off the button's call stack.</summary>
    /// <returns>The source.</returns>
    private static TaskCompletionSource<SetupChoice> NewChoice() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>A button of the view was pressed.</summary>
    /// <param name="sender">The view.</param>
    /// <param name="pressed">Which one.</param>
    private void OnChoiceMade(object? sender, SetupChoice pressed) => choice.TrySetResult(pressed);

    /// <summary>
    /// The window is asked to close. The user's close (its close button, Alt+F4) is refused while a check or the move
    /// runs: its steps go on whether the window shows or not, and someone who closed it would not see how it ended. A
    /// close from outside (Windows ending the app or the session, another program) always passes, as does the
    /// controller's own (<see cref="CloseWhenDone"/>).
    /// </summary>
    /// <param name="sender">The window's AppWindow.</param>
    /// <param name="args">Close request; cancelled only for the user's close while busy.</param>
    /// <remarks>
    /// A close from outside that waited here would be a hang: Windows ends the process about 30 s after its question, and
    /// Task Manager about 0.75 s after its close, and both count it (CLAUDE.md §2.82). Letting it pass is safe because a
    /// move is all or nothing (the class remarks), and <see cref="OnClosed"/> then asks for the exit. The close watch
    /// answers only inside the close message, which WinUI raises this event within: read here, never later.
    /// </remarks>
    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args) => UiCallbacks.Run(() =>
    {
        if (!ViewModel.IsBusy || closed)
        {
            return;
        }

        if (endSession?.IsEnding == true || closeWatch?.Source == WindowCloseSource.OtherProgram)
        {
            return;
        }

        args.Cancel = true;
    });

    /// <summary>
    /// The window closed. By the user: the way out. From outside (Windows ending the app or the session, another
    /// program): the way out too, and the controller is asked for the exit at once
    /// (<see cref="AppController.SetupClosedFromOutside"/>), because a check or a move under way would otherwise keep the
    /// process past its window. The handlers and the watches come off, so the closed window is not kept alive by them (a
    /// <see cref="Window"/> is outside WinUI's reference tracking, CLAUDE.md §2.45).
    /// </summary>
    /// <param name="sender">This window.</param>
    /// <param name="args">Close data.</param>
    private void OnClosed(object sender, WindowEventArgs args)
    {
        // Read first, before closed is set: the controller's own close (CloseWhenDone) set it already and is never one from
        // outside. The end-session watch heard Windows' question before WinUI closed the window; the close watch answers
        // only inside the close message, which WinUI raises Closed within.
        bool byWindows = !closed && endSession?.IsEnding == true;
        bool byAnotherProgram = !closed && !byWindows && closeWatch?.Source == WindowCloseSource.OtherProgram;
        Closed -= OnClosed;
        AppWindow.Closing -= OnClosing;
        view.ChoiceMade -= OnChoiceMade;
        view.ThemeRoot.ActualThemeChanged -= OnThemeChanged;
        endSession?.Dispose();
        closeWatch?.Dispose();
        closed = true;
        choice.TrySetResult(SetupChoice.Quit);

        // After the Quit answer: whoever waits for a button goes its way out, and the exit the controller queues (high
        // priority) ends the app whatever step is under way. Never waits: the close's sender may be waiting for it.
        if (byWindows || byAnotherProgram)
        {
            controller.SetupClosedFromOutside(byAnotherProgram);
        }
    }

    /// <summary>The content's theme resolved or changed: the title bar Windows draws follows it.</summary>
    /// <param name="sender">The view's root.</param>
    /// <param name="args">Nothing.</param>
    private void OnThemeChanged(FrameworkElement sender, object args) => ApplyCaptionTheme();

    /// <summary>Makes Windows' title bar dark when the content is (it does not follow an app's theme by itself).</summary>
    private void ApplyCaptionTheme()
    {
        var root = view.ThemeRoot;
        bool dark = root.RequestedTheme switch
        {
            ElementTheme.Dark => true,
            ElementTheme.Light => false,
            _ => root.IsLoaded ? root.ActualTheme == ElementTheme.Dark : Application.Current.RequestedTheme == ApplicationTheme.Dark,
        };
        WindowInterop.SetDarkTitleBar(hwnd, dark);
    }

    /// <summary>
    /// Sizes the window at the scale of the monitor under the mouse (where the person looks right after starting the
    /// app) and centers it in that monitor's work area.
    /// </summary>
    private void SizeAndCenter()
    {
        var cursor = ScreenPointer.Cursor();
        var area = (cursor is { } point
            ? DisplayArea.GetFromPoint(new PointInt32(point.X, point.Y), DisplayAreaFallback.Primary)
            : DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)).WorkArea;

        // Twice: the window's scale is its monitor's, and before the first move it is on whichever monitor Windows
        // chose. Placed on the target monitor first, the second pass sizes it with that monitor's scale.
        for (int pass = 0; pass < 2; pass++)
        {
            double scale = WindowInterop.GetScale(hwnd);
            int width = Math.Min((int)(WidthDip * scale), area.Width);
            int height = Math.Min((int)(HeightDip * scale), area.Height);
            AppWindow.MoveAndResize(new RectInt32(area.X + ((area.Width - width) / 2), area.Y + ((area.Height - height) / 2), width, height));
        }
    }
}
