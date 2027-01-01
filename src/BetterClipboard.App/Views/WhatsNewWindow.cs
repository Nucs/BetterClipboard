using BetterClipboard.App.Interop;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.WhatsNew;
using BetterClipboard.Windows.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI.ViewManagement;
using WinRT.Interop;

namespace BetterClipboard.App.Views;

/// <summary>
/// The What's new window (CLAUDE.md §2.96): what every version brought, with pictures. It opens by itself once after each update
/// (<c>AppController.WhatsNew.cs</c>), and at any time from the tray icon's menu and from Settings.
/// </summary>
/// <remarks>
/// <para>
/// <b>It asks nothing, so it takes nothing.</b> When it opens by itself its user is at work in another program: it comes up in
/// front of that program without the keyboard (<see cref="ShowBesideWorkAsync"/>), and what they type goes on where it went. Opened
/// by hand it takes the keyboard as any window does (<see cref="PresentAsync"/>).
/// </para>
/// <para>
/// <b>It comes up whole.</b> WinUI shows an empty sheet until it has drawn, a white flash in the dark theme, and then a page
/// without its pictures. So the window is shown cloaked first (DWM keeps it off the screen, as it does the panel) and revealed
/// once its first screen is drawn. Only for that moment: Windows puts a button on the taskbar for a cloaked window too (seen on
/// 2026-12-29), so it is never kept that way for a pause that may be minutes away.
/// </para>
/// <para>
/// Made in code around a <see cref="WhatsNewView"/>, with Windows' own title bar, for the reasons of the Microsoft Store edition's
/// setup window: a window's compiled bindings keep the closed window in memory, and an extended title bar leaks GDI handles
/// (CLAUDE.md §2.45). It never refuses a close, whoever asks for it (§2.82).
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
public sealed class WhatsNewWindow : Window
{
    /// <summary>
    /// The longest the window waits for its content, and then for its first frames, before it comes on screen all the same: past it
    /// Windows draws nothing at all (a locked session), and an empty window for a moment is better than none.
    /// </summary>
    private static readonly TimeSpan ContentTimeout = TimeSpan.FromSeconds(1);

    /// <summary>The longest it waits for the pictures of its first screen when it opens by itself: nobody waits for it.</summary>
    private static readonly TimeSpan PicturesTimeout = TimeSpan.FromSeconds(1.5);

    /// <summary>The same after a click that asked for it: a click without an answer looks broken sooner than an empty place does.</summary>
    private static readonly TimeSpan PicturesTimeoutOnRequest = TimeSpan.FromSeconds(0.6);

    private readonly WhatsNewView view;
    private readonly nint hwnd;
    private bool closed;

    /// <summary>Makes the window, not shown yet: <see cref="ShowBesideWorkAsync"/> or <see cref="PresentAsync"/>.</summary>
    /// <param name="controller">The app.</param>
    /// <param name="pages">The versions in the interface's language, the newest first; at least one.</param>
    /// <param name="ownLanguage">The interface's language: the window begins in it, and has a button into English and back in any other.</param>
    /// <param name="seenBefore">The newest version whose news the user had seen before (<c>AppSettings.WhatsNewSeen</c>).</param>
    /// <param name="updatedToday">Whether this PC got the newest version today.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="controller"/>, <paramref name="pages"/> or <paramref name="ownLanguage"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">There is no version.</exception>
    internal WhatsNewWindow(AppController controller, IReadOnlyList<WhatsNewPage> pages, UiLanguage ownLanguage, string? seenBefore, bool updatedToday)
    {
        ArgumentNullException.ThrowIfNull(controller);
        hwnd = WindowNative.GetWindowHandle(this);
        AppWindow.SetIcon(AppController.IconPath);
        SystemBackdrop = new MicaBackdrop();

        // Placed first: the pictures are decoded for the scaling of the screen it opens on.
        SizeAndCenter();
        view = new WhatsNewView(controller, pages, ownLanguage, seenBefore, updatedToday, new UISettings().AnimationsEnabled, WindowInterop.GetScale(hwnd));
        Content = view;
        FollowLanguage();
        controller.ApplyTheme(view.ThemeRoot);
        ApplyCaptionTheme();
        view.ThemeRoot.ActualThemeChanged += OnThemeChanged;
        view.LanguageTurned += OnLanguageTurned;
        view.CloseRequested += OnCloseRequested;
        AppWindow.Changed += OnAppWindowChanged;
        Closed += OnClosed;
    }

    /// <summary>
    /// Whether it is or was on screen. One that is only made, waiting for a quiet moment, has nobody who reads it: it stands in
    /// the way of no restart.
    /// </summary>
    internal bool IsShown { get; private set; }

    /// <summary>
    /// Shows it in front of everything without taking the keyboard: the way it opens by itself. The user's program keeps the focus,
    /// its caret and an open rename box; a click on the window activates it as usual.
    /// </summary>
    /// <param name="stillFits">
    /// Asked again when it is drawn, some tenths of a second later: whether it may come up now. Someone who has begun to type
    /// meanwhile is not interrupted; the window goes back into hiding until the next pause.
    /// </param>
    /// <returns>Whether it is on screen now.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stillFits"/> is <see langword="null"/>.</exception>
    internal async Task<bool> ShowBesideWorkAsync(Func<bool> stillFits)
    {
        ArgumentNullException.ThrowIfNull(stillFits);
        await DrawUnseenAsync(PicturesTimeout);
        if (closed)
        {
            return false;
        }

        if (!IsShown)
        {
            if (!stillFits())
            {
                AppWindow.Hide();
                WindowInterop.SetCloaked(hwnd, false);
                return false;
            }

            // Windows puts a window shown by a program in the background behind the one in front. Raised before it can be seen.
            IsShown = true;
            WindowInterop.RaiseWithoutActivating(hwnd);
            WindowInterop.SetCloaked(hwnd, false);
        }

        return true;
    }

    /// <summary>Shows it in front, or brings it back there, with the keyboard on its page: the way it opens when the user asks for it.</summary>
    /// <returns>A task completing when it is on screen.</returns>
    internal async Task PresentAsync()
    {
        await DrawUnseenAsync(PicturesTimeoutOnRequest);
        if (closed)
        {
            return;
        }

        IsShown = true;
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } minimized)
        {
            minimized.Restore();
        }

        // On screen first: Windows may refuse the keyboard to a cloaked window.
        WindowInterop.SetCloaked(hwnd, false);
        AppWindow.Show(activateWindow: true);
        Activate();
        ForegroundHelper.Activate(hwnd);
        DispatcherQueue.TryEnqueueGuarded(view.FocusPage);
    }

    /// <summary>
    /// Has the window draw its first screen while DWM keeps it off the user's screen. Nothing for a window that is on screen
    /// already, or where DWM refuses to cloak: that one comes up empty for a moment, as any WinUI window does.
    /// </summary>
    /// <param name="pictures">The longest to wait for its pictures.</param>
    /// <returns>A task completing when it is drawn, or took too long.</returns>
    private async Task DrawUnseenAsync(TimeSpan pictures)
    {
        if (closed || IsShown)
        {
            return;
        }

        bool cloaked = WindowInterop.SetCloaked(hwnd, true);
        AppWindow.Show(activateWindow: false);
        if (cloaked)
        {
            await view.DrawnAsync(ContentTimeout, pictures);
        }
    }

    /// <summary>The window is gone: every handler comes off, or it would stay in memory (<c>SettingsWindow.OnClosed</c> says why).</summary>
    /// <param name="sender">This window.</param>
    /// <param name="args">Close data.</param>
    private void OnClosed(object sender, WindowEventArgs args)
    {
        closed = true;
        Closed -= OnClosed;
        AppWindow.Changed -= OnAppWindowChanged;
        view.ThemeRoot.ActualThemeChanged -= OnThemeChanged;
        view.LanguageTurned -= OnLanguageTurned;
        view.CloseRequested -= OnCloseRequested;
        view.Close();
    }

    /// <summary>The window's language button was pressed, and its content is in the other language now.</summary>
    /// <param name="sender">The view.</param>
    /// <param name="e">Nothing.</param>
    private void OnLanguageTurned(object? sender, EventArgs e) => FollowLanguage();

    /// <summary>Gives the title bar and the taskbar their words in the language of the content, and names that language for its text.</summary>
    private void FollowLanguage()
    {
        Title = UiText.Translate("What's new in BetterClipboard", view.ShownLanguage);
        AppController.ApplyTextLanguage(view.ThemeRoot, view.ShownLanguage);
    }

    /// <summary>Esc was pressed.</summary>
    /// <param name="sender">The view.</param>
    /// <param name="e">Nothing.</param>
    private void OnCloseRequested(object? sender, EventArgs e)
    {
        // Queued: closed from inside the key's own event, the window would be gone under WinUI's feet.
        DispatcherQueue.TryEnqueueGuarded(() =>
        {
            if (!closed)
            {
                Close();
            }
        });
    }

    /// <summary>The window was moved, resized, minimized or restored: its pictures move only while it can be seen.</summary>
    /// <param name="sender">The window's AppWindow.</param>
    /// <param name="args">What changed.</param>
    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args) => UiCallbacks.Run(() =>
    {
        if (!closed)
        {
            view.SetSeen(sender.IsVisible && sender.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized });
        }
    });

    /// <summary>The content's theme resolved or changed: the title bar Windows draws follows it.</summary>
    /// <param name="sender">The view's root.</param>
    /// <param name="args">Nothing.</param>
    private void OnThemeChanged(FrameworkElement sender, object args) => ApplyCaptionTheme();

    /// <summary>Makes Windows' title bar dark when the content is: it does not follow an app's theme by itself.</summary>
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
    /// Gives the window its size on the screen the mouse is on, where its user looks, and centers it there. A screen with less room
    /// gets what it has: <see cref="WhatsNewLayout"/> lays the page out for every width.
    /// </summary>
    private void SizeAndCenter()
    {
        var cursor = ScreenPointer.Cursor();
        var area = (cursor is { } point
            ? DisplayArea.GetFromPoint(new PointInt32(point.X, point.Y), DisplayAreaFallback.Primary)
            : DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)).WorkArea;

        // Twice, as the setup window: before the first move the window has the scaling of whichever screen Windows chose.
        for (int pass = 0; pass < 2; pass++)
        {
            double scale = WindowInterop.GetScale(hwnd);
            int width = Math.Min((int)(WhatsNewLayout.OpenWidth * scale), area.Width);
            int height = Math.Min((int)(WhatsNewLayout.OpenHeight * scale), area.Height);
            AppWindow.MoveAndResize(new RectInt32(area.X + ((area.Width - width) / 2), area.Y + ((area.Height - height) / 2), width, height));
        }
    }
}
