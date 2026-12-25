using BetterClipboard.Core.Localization;
using System.Diagnostics;
using System.Numerics;
using BetterClipboard.App.Controls;
using BetterClipboard.App.Interop;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;
using BetterClipboard.Windows.Diagnostics;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Shell;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace BetterClipboard.App.Views;

/// <summary>
/// The Win+V replacement window: created once and shown once, then only uncloaked next to the caret for a summon and
/// cloaked again after each use, with its list kept ready in between — so a summon puts an already drawn panel on screen in
/// one frame (ClipboardFlyout.Summon.cs; creating, or even re-showing, a XAML window is not instant).
/// </summary>
/// <remarks>
/// <para>
/// <b>Chrome.</b> Caption-less, always-on-top, hidden from Alt+Tab and the taskbar, with a desktop-acrylic backdrop and
/// DWM rounded corners — the look of a system flyout — but resizable by its borders: width and height are remembered
/// (<see cref="AppSettings.FlyoutWidth"/> / <see cref="AppSettings.FlyoutHeight"/>, ClipboardFlyout.Size.cs) and every
/// summon opens it at that size next to the caret. Wider shows more of the filter tabs, which scroll sideways when they do
/// not fit (ClipboardFlyout.TabStrip.cs). DWM's show/hide animations are off: it appears without any transition.
/// </para>
/// <para>
/// <b>Dismissal.</b> Like a flyout it goes away (is concealed) when it loses activation, except while one of its own
/// popups (context menu, clear confirmation) is open — those take activation briefly.
/// </para>
/// <para>
/// <b>Moving.</b> Having no title bar, it moves by dragging its background: anything that is not a
/// control (header, gaps, footer, the list's empty space; for touch and pen not the list, which they pan).
/// The drag runs on pointer capture + <see cref="WindowDragTracker"/> with Win32 screen coordinates, and
/// Esc during a drag puts the window back — like a title-bar drag. Windows' own move loop is not used:
/// in a WinUI window it never sees the button-up and the window sticks to the cursor (see
/// <see cref="ScreenPointer"/>). The next summon anchors the flyout at the caret again, like Win+V.
/// </para>
/// <para>
/// <b>Groups column.</b> The bookmark button (or Ctrl+G) opens a column of group icons on the left. The window
/// grows <see cref="GroupsPaneDip"/> to the left (<see cref="FlyoutPositioner.ExtendLeft"/>), so the list,
/// search box and buttons keep their screen position. The header's logo and title slide left into the
/// column's top: the logo is its first icon and stands for the regular view. Cards dragged onto an icon join
/// that group. Right-click a group icon to rename it, change its icon or delete it; right-click a card to
/// take it out of a group. The open/closed state is remembered (<see cref="AppSettings.ShowGroupsPane"/>).
/// </para>
/// <para>
/// <b>Several groups at once.</b> Ctrl+click adds a group icon to the view or takes it out, Shift+click shows the run
/// from the last clicked icon, Ctrl+Shift+click adds that run (Explorer's keys, <see cref="GroupSelection"/>); the icon
/// menu's "Add to view" / "Remove from view" does the same without a keyboard. The groups are merged into one list —
/// each card once, in the list's usual order — and the filter tabs and the search apply to all of them. The header
/// names them ("Clipboard › Work + Home"), the footer counts the merged list, and a card's "Remove from …" takes it out
/// of every shown group it is in (<see cref="GroupViewText"/> words all of it).
/// </para>
/// <para>
/// <b>Getting around</b> (ClipboardFlyout.Navigation.cs). A summon opens in the tab the user last chose
/// (<see cref="AppSettings.LastTab"/>), with the newest copy selected — below the pinned cards while they are listed first,
/// so Enter pastes the copy just made and Up goes to the lowest pin. Up and Down move through the rows, Left and Right
/// through the tabs in a circle, and Up from the top row walks into the groups column, onto the first group shown (the
/// clipboard icon when none is), where Up and Down then step through the groups until Right goes back to the list. Each
/// step shows its group, and Space, Enter or Down on the lowest group go back to the list with it — unless several groups
/// are merged: then the keys only move a ring, and Space or Enter adds the group under it to the view or takes it out. The
/// mouse selects the row it is over, once it really moved.
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout : Window
{
    /// <summary>Gap between caret and flyout, in DIPs.</summary>
    private const double GapDip = 8;

    /// <summary>Finger travel before a touch drag moves the window: fingers wobble more than a mouse, and a tap must stay a tap.</summary>
    private const double TouchDragThresholdDip = 10;

    /// <summary>Mouse/pen travel before a drag moves the window — the system's drag threshold (4 px at 100 %), so a click stays a click.</summary>
    private const double DragThresholdDip = 4;

    /// <summary>Width of the groups column in DIPs: a 36-DIP icon plus the 8-DIP gap to the list.</summary>
    private const double GroupsPaneDip = 44;

    /// <summary>
    /// Logo button width with the column closed (the logo's old spot, so the header looks as before) and open
    /// (the column's icon width, so the logo sits exactly above the group icons).
    /// </summary>
    private const double LogoClosedDip = 24, LogoOpenDip = 36;

    /// <summary>
    /// Drag-and-drop format that marks a drag of our own cards (comma-separated entry ids). Only our group
    /// icons accept it; other apps and our own text boxes see nothing they understand and refuse the drop.
    /// </summary>
    private const string ClipIdsFormat = "BetterClipboard.ClipIds";

    /// <summary>
    /// How to show several groups at once: the second line of every group icon's tooltip and its screen-reader help text.
    /// </summary>
    private const string MultiSelectHint = "Ctrl+click or Shift+click to show several groups together";

    /// <summary>
    /// The UI Automation item status of a group icon whose items the list shows (empty otherwise): the highlight in
    /// words, for screen readers and for UI tests checking which groups a click selected.
    /// </summary>
    private const string ShownItemStatus = "Shown";

    /// <summary>
    /// The UI Automation item status of the icon the arrow keys are on while they walk the groups column (the logo
    /// included), when the list does not show its group: the ring in words. The keyboard focus itself stays in the search
    /// box, so no focus event says where the keys are.
    /// </summary>
    private const string KeyboardItemStatus = "Arrow keys here";

    /// <summary>
    /// The item status of a group icon that is both: the list shows its group (<see cref="ShownItemStatus"/>) and the
    /// arrow keys are on it (<see cref="KeyboardItemStatus"/>). It starts with "Shown", so a reader that only looks for
    /// that word still finds every shown group.
    /// </summary>
    private const string ShownAndKeyboardItemStatus = "Shown, arrow keys here";

    /// <summary>Segoe Fluent Icons "Play" (E768): the card menu's Run — the Run dialog has no glyph of its own.</summary>
    private const string RunGlyph = "\uE768";

    /// <summary>
    /// Segoe Fluent Icons E7EF, a window with the administrator shield (checked by rendering): "Run as administrator".
    /// </summary>
    private const string RunAsAdministratorGlyph = "\uE7EF";

    private readonly AppController controller;
    private readonly nint hwnd;

    /// <summary>
    /// Tells who closes the panel's window (<see cref="OnClosing"/>): the person at the PC (Alt+F4, the system menu), whose
    /// close only puts the panel away, or another program (Task Manager's <em>End task</em>, <c>taskkill</c> without
    /// <c>/F</c>, a script's <c>CloseMainWindow</c>), whose close goes through and ends BetterClipboard (CLAUDE.md §2.82).
    /// Windows' own close while it ends the app reads like another program's here; <see cref="endSessionWatch"/> tells it.
    /// <see langword="null"/> when Windows refused the watch (logged): every close then reads as the user's, as it did before.
    /// </summary>
    private readonly WindowCloseWatch? closeWatch;

    /// <summary>
    /// What this window has heard of Windows ending the app or the session (<c>WM_QUERYENDSESSION</c>,
    /// <c>WM_ENDSESSION</c>), noted before WinUI handles them. <see cref="OnClosing"/> weighs it with what the tray icon heard
    /// (<c>AppController.WindowsEndSession</c>): Windows closes this window during a package update, and that close must go
    /// and be counted as Windows' (CLAUDE.md §2.82). <see langword="null"/> when Windows refused the watch (logged): the tray
    /// icon's record then stands alone.
    /// </summary>
    private readonly EndSessionWatch? endSessionWatch;

    private ScrollViewer? scrollViewer;
    private int openPopups;
    private bool closingForExit;

    /// <summary>
    /// Whether <see cref="TearDownForExit"/> ran: it runs once, whether the app's exit closed the window
    /// (<see cref="CloseForExit"/>) or Windows or another program did (<see cref="CloseFromOutside"/>).
    /// </summary>
    private bool tornDown;

    /// <summary>
    /// Whether the window is closing or closed for good: a WinUI window that was closed must not be closed again, and nothing
    /// may be shown in it any more.
    /// </summary>
    private bool windowClosed;

    /// <summary>Whether a close the watch could not place was logged this session (<see cref="OnClosing"/>; once is enough).</summary>
    private bool unknownCloseLogged;
    private bool reloadPending;

    /// <summary>
    /// Set while an Enter's paste runs (<see cref="PasteBestMatchAsync"/>): a second Enter is ignored, so one keystroke never
    /// pastes twice. A summon clears it (<see cref="PresentAsync"/>): the paste keeps running for a moment after its Ctrl+V
    /// (AppController.Paste.cs), and the next use's Enter must not be taken for a repeat.
    /// </summary>
    private bool enterPending;

    /// <summary>
    /// Counts every Enter that starts a paste and every summon (<see cref="PresentAsync"/>), so a paste clears
    /// <see cref="enterPending"/> only while the guard is still its own: after a summon, the guard belongs to the new use.
    /// </summary>
    private int enterSerial;

    /// <summary>
    /// Whether the Enter being waited on (<see cref="enterPending"/>) has had an ignored repeat logged: one line per paste, so
    /// an Enter held down (dozens of key repeats) does not fill the log. Cleared whenever an Enter starts a paste.
    /// </summary>
    private bool enterIgnoredLogged;

    /// <summary>Whether the groups column is showing (mirrors <see cref="AppSettings.ShowGroupsPane"/>).</summary>
    private bool groupsPaneOpen;

    /// <summary>Entry ids of the card drag in progress, or <see langword="null"/>.</summary>
    private long[]? draggedClipIds;

    /// <summary>The background drag in progress, or <see langword="null"/>.</summary>
    private WindowDragTracker? drag;

    /// <summary>Pointer that owns <see cref="drag"/> (a second finger or the mouse must not hijack it).</summary>
    private uint dragPointerId;

    /// <summary>
    /// Creates the (hidden) flyout window.
    /// </summary>
    /// <param name="controller">App controller.</param>
    public ClipboardFlyout(AppController controller)
    {
        this.controller = controller;
        ViewModel = new FlyoutViewModel(controller);
        InitializeComponent();
        hwnd = WindowNative.GetWindowHandle(this);
        ConfigureChrome();
        sizeHook = CreateSizeHook();

        Activated += OnActivated;
        AppWindow.Closing += OnClosing;

        // Who closes the window decides what the close does (OnClosing). Installed after AppWindow, whose hook raises Closing
        // inside the close message: comctl32 calls the newest subclass first, so the watch has counted the message by then.
        closeWatch = WatchCloses();

        // Newest of all, so it notes Windows' end-session messages before WinUI, which closes the window on them: the close
        // that follows then reads as Windows' (OnClosing).
        endSessionWatch = WatchEndSession();
        controller.HistoryChanged += OnHistoryChanged;
        controller.EditDraftsChanged += OnEditDraftsChanged;
        controller.ShareXStatusChanged += OnShareXStatusChanged;
        controller.SnippingStatusChanged += OnSnippingStatusChanged;
        controller.NotepadPlusPlusStatusChanged += OnNotepadPlusPlusStatusChanged;
        controller.EverythingStatusChanged += OnEverythingStatusChanged;
        controller.RunHistoryStatusChanged += OnRunHistoryStatusChanged;
        controller.ShellHistoryStatusChanged += OnShellHistoryStatusChanged;
        controller.PromptsStatusChanged += OnPromptsStatusChanged;
        controller.GroupsChanged += OnGroupsChanged;
        ViewModel.GroupsReloaded += (_, _) =>
        {
            RebuildGroupButtons();

            // The arrow keys cannot walk a column that lost its last group: back to the rows.
            EndGroupsNavigationIfUnreachable();
        };

        // The filter tabs scroll sideways when they do not fit (arrows, wheel, drags): ClipboardFlyout.TabStrip.cs.
        InitializeTabStrip();

        // The tabs in the order the user arranged, without those hidden, and their right-click menu:
        // ClipboardFlyout.TabArrangement.cs. Before the bar loads, so the first frame already shows the user's order.
        InitializeTabArrangement();

        // The update button left of Pause, and the dialog it opens: ClipboardFlyout.Update.cs.
        InitializeUpdateButton();

        // The pin's tip, which points at the pin while the pinned panel shows until the user closes it:
        // ClipboardFlyout.KeepOpenTip.cs. Before the header is applied, which asks whether the tip is due.
        InitializeKeepOpenTip();

        // The search box behind its glass, or where Settings puts it, and the bottom bar: ClipboardFlyout.SearchPlace.cs.
        // Before the header is applied, which counts the glass among its buttons.
        InitializeSearchPlace();

        // The pin left of it, and the buttons Settings hides: ClipboardFlyout.KeepOpen.cs. After the update button, whose
        // visibility it applies too.
        ApplyHeaderButtons();

        // A click on a tooltip must not cost the panel its keyboard: ClipboardFlyout.ToolTipKeyboard.cs.
        InitializeToolTipKeyboardGuard();

        // No element of the panel but the search box takes the keyboard focus; its popups do, and give it back:
        // ClipboardFlyout.SearchFocus.cs.
        InitializeSearchFocusGuard();

        // The panel stays in the tab the user is in: a tab change WinUI makes by itself is undone, so the guard above
        // refusing a focus move cannot come too late for the tab strip (ClipboardFlyout.TabChoice.cs).
        InitializeTabChoice();

        // The selected card's formats are read ahead, so Enter pastes without waiting for the store: ClipboardFlyout.Paste.cs.
        InitializePaste();
        ViewModel.PropertyChanged += (_, e) =>
        {
            // Any route to another view (icon click with or without Ctrl/Shift, the icon menu, reset on show, a deleted
            // group) must move the highlights.
            if (e.PropertyName == nameof(FlyoutViewModel.GroupSelection))
            {
                // A change the keys did not make themselves (a step, a pick) ends their walk through the column: the
                // icon they were on may no longer be the one shown.
                EndGroupsNavigationUnlessOwnChange();
                UpdateGroupSelectionVisuals();
            }

            // The group name column fills and trims only while it has text (see TitlePanel in the XAML).
            if (e.PropertyName == nameof(FlyoutViewModel.GroupTitle))
            {
                GroupTitleColumn.Width = ViewModel.GroupTitle.Length == 0 ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            }
        };

        // The remembered tab, the arrow keys beyond Up and Down, and the mouse selecting rows: ClipboardFlyout.Navigation.cs.
        InitializeNavigation();

        // The card under the mouse, or the one the arrow keys reached, shows what waits for that: ClipboardFlyout.HeldCard.cs.
        InitializeHeldCard();

        // The cards selected with Ctrl+click to be used together: ClipboardFlyout.Selection.cs.
        InitializeCardSelection();

        // The panel that opens without taking the keyboard from the app (Settings › Panel): ClipboardFlyout.Focusless.cs.
        InitializeFocusless();

        // The search box's caret, drawn by the panel while it leaves the keyboard with the app, and its Ctrl+A selection:
        // ClipboardFlyout.SearchCaret.cs.
        InitializeSearchCaret();

        // The list follows the search 0.4 s after the text's last change: the arrow keys pressed meanwhile wait for its
        // results, and Esc and the box's × clear at once (ClipboardFlyout.SearchDelay.cs).
        InitializeSearchDelay();

        // Settings › Panel › Peek on hover: which hover peeks open, after how long a rest, and whether only with Shift
        // (ClipboardFlyout.HoverPeek.cs). Read whenever a hover asks; applied here only to log settings that are not the
        // defaults, as the controller's call after each settings change logs a change.
        ApplyHoverPeekSettings();
        ItemsList.Loaded += (_, _) => HookScrollViewer();

        // The very first summon runs ShowAt and OnActivated before the XAML tree is loaded, when Focus() is a silent no-op,
        // and nothing focused the box later: the first Win+V after a start dropped everything typed (CLAUDE.md §6; seen
        // again 2026-10-09 with UIA reporting the focus on the window's input site, not on any element). So the box takes
        // the keyboard the moment it exists, if the panel is showing.
        SearchBox.Loaded += (_, _) =>
        {
            // Not while the panel shows without the keyboard: the app the user types in keeps it (ClipboardFlyout.Focusless.cs).
            if (IsOpen && openPopups == 0 && !focusless)
            {
                SearchBox.Focus(FocusState.Programmatic);
            }
        };

        // Background drags move the window (see class remarks). handledEventsToo: a control may mark a
        // press on its empty space as handled although that space looks like background, so IsDragSurface
        // decides what is background instead of relying on whoever handled the press.
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Root_PointerPressed), handledEventsToo: true);
        Root.PointerMoved += Root_PointerMoved;
        Root.PointerReleased += Root_PointerEnded;
        Root.PointerCanceled += Root_PointerEnded;
        Root.PointerCaptureLost += Root_PointerEnded;

        // Like Win+V, the newest copy is always "armed": after every (re)load — typing a search, switching a filter — select
        // it so Enter pastes the best match immediately. That is the first card, or the first one below the pinned cards
        // while they are listed first (ArmCard; Up from it reaches the pins). Unconditionally: a reload patches the list
        // (FlyoutViewModel.ApplyEntries) instead of clearing it, so a card that is still listed keeps its selection, which
        // may no longer be the armed one (it used to be lost with the clear), and the list keeps its scroll position (the
        // clear used to reset it): ArmCard also puts the list back where a load starts — the armed card at the top with the
        // pins out of view in the plain history, the list's top in a search or a group view. Callers that keep a card
        // selected across their reload (a history change, a prompt tab) select it again after awaiting the reload.
        ViewModel.Reloaded += (_, _) =>
        {
            // The rows changed under a mouse that may lie on the list: until it really moves, it must not take the
            // selection from the card just armed (WinUI reports "pointer entered" to whichever row is under it now). Nor is
            // the user on a card of the new list yet (ClipboardFlyout.HeldCard.cs).
            SuspendPointerSelection();
            LetGoOfCard();
            if (ViewModel.Items.Count > 0)
            {
                ArmCard();
            }

            // Up, Down, Page Up and Page Down pressed while this search waited act on its results now, from the card just
            // armed (ClipboardFlyout.SearchDelay.cs). Before the load's task completes, so an Enter awaiting it pastes what
            // they selected.
            ReplayMovesForSearch();
        };
    }

    /// <summary>View model bound by the XAML.</summary>
    public FlyoutViewModel ViewModel { get; }

    /// <summary>Window handle (used to detect "shortcut pressed while we are in front").</summary>
    public nint Handle => hwnd;

    /// <summary>
    /// Whether the flyout is currently shown to the user: from a summon until it is concealed again. The window itself stays
    /// shown, cloaked, between uses (ClipboardFlyout.Summon.cs), so <c>AppWindow.IsVisible</c> says nothing about this; nor
    /// does the warm-up, during which a Win+V must open the panel, not "close" it.
    /// </summary>
    public bool IsOpen => presented;

    /// <summary>Whether <see cref="WarmUp"/> is running (a second call returns at once).</summary>
    private bool warmingUp;

    /// <summary>
    /// Builds and renders the panel once without showing it to anyone — shown but cloaked, never activated, not in Alt+Tab
    /// or the taskbar — with its list loaded, so the first real summon is as fast as later ones. Call it once, in idle time
    /// after startup (<c>AppController</c> does).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why: the first summon used to create the window and its XAML tree, lay it out and render it — a few hundred
    /// milliseconds — and keys typed in that time went to the app underneath. Measured 2026-10-09 on a Windows 11 VM after
    /// a <c>--background</c> start: a letter typed 100 or 250 ms after the first Win+V landed in Notepad, one typed after
    /// 500 ms in the search box.
    /// </para>
    /// <para>
    /// The window is shown at the size the next summon will most likely use (the remembered size on the monitor under the
    /// pointer), so that summon only moves it, and it stays shown — cloaked — from then on. Where DWM refuses to cloak it,
    /// it is shown off every screen instead and hidden again at the end, as before. A summon while this waits wins: it
    /// positions the window, uncloaks it as soon as its first picture is drawn, and the end of the warm-up leaves it alone.
    /// </para>
    /// </remarks>
    public async void WarmUp()
    {
        if (AppWindow.IsVisible || warmingUp || presented)
        {
            return;
        }

        warmingUp = true;
        var started = Stopwatch.StartNew();
        try
        {
            if (cloaking)
            {
                // Exactly: the window may land on a monitor with another scale than the one it was created on.
                MoveAndResizeExactly(WarmUpBounds());
            }
            else
            {
                // -32000 is where Windows itself parks windows that must not be seen; no monitor reaches it.
                AppWindow.Move(new PointInt32(-32000, -32000));
            }

            AppWindow.Show(false);
            if (!Root.IsLoaded)
            {
                var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                RoutedEventHandler? onLoaded = null;
                onLoaded = (_, _) =>
                {
                    Root.Loaded -= onLoaded;
                    loaded.TrySetResult();
                };
                Root.Loaded += onLoaded;
                await Task.WhenAny(loaded.Task, Task.Delay(TimeSpan.FromSeconds(5)));
            }

            // x:Bind of a Window starts at its first activation (the generated code subscribes to Activated), and the warm-up
            // never activates: bound now, the picture it prepares shows the panel's real state — no "Paused" chip and no
            // "Start Everything" for a frame at the first summon (CLAUDE.md §6), and none at all while the panel leaves the
            // keyboard with the app (ClipboardFlyout.Focusless.cs). Idempotent: the first activation finds them running.
            Bindings?.Initialize();

            if (!presented)
            {
                // The view and the list the first summon shows, loaded now (the list is otherwise empty until a summon).
                PrepareForNextSummon();
                await RefreshConcealedListAsync();
            }

            // RichEdit's one-time start, for the first text peek (ClipboardFlyout.TextPreview.cs).
            WarmUpTextPreview();

            // A couple of frames more, so the first render (backdrop, swap chain, glyph atlas, the cards) is paid now too.
            await Task.Delay(100);
            pictureDrawn = true;
            if (!presented && !cloaking)
            {
                AppWindow.Hide();
            }

            // Always on top before any summon, which may come while Start is open (ClipboardFlyout.ShellSurface.cs).
            KeepTopmostWhileConcealed();

            AppLog.Info($"Panel prepared for the first Win+V in {started.ElapsedMilliseconds} ms{(cloaking ? string.Empty : " (DWM does not cloak it: hidden between uses)")}.");
        }
        catch (Exception ex)
        {
            // async void: nothing above can catch it. The first summon then simply builds what is missing, as before.
            AppLog.Warn($"Preparing the panel ahead of the first summon failed: {ex.Message}");
            if (!presented && !cloaking)
            {
                AppWindow.Hide();
            }
        }
        finally
        {
            warmingUp = false;
        }
    }

    /// <summary>
    /// Where the warm-up shows the cloaked window: the remembered size (and the groups column, if open) at the scale of the
    /// monitor under the pointer, at that monitor's work-area corner — where a summon on that monitor needs no resize. With
    /// the panel centered on the main screen, exactly where every summon will put it.
    /// </summary>
    /// <returns>The bounds in physical screen pixels.</returns>
    private RectInt32 WarmUpBounds()
    {
        var settings = controller.Settings.Current;

        // Centered on the main screen, the next summon's bounds depend on nothing the shortcut captures: shown there now,
        // the first summon needs neither a move nor a resize — and no monitor change with another scale.
        if (settings.Placement == FlyoutPlacement.CenterScreen && settings.CenterOnMainScreen)
        {
            return SummonBounds(ForegroundContext.CursorOnly(), settings.Placement, centerOnMainScreen: true, settings.ShowGroupsPane);
        }

        var cursor = ForegroundContext.CursorOnly().Cursor;
        var (workArea, scale) = MonitorLookup.FromPoint(cursor);
        // The same arithmetic as ShowAt (the column added in whole pixels after the list's size, the width at least what the
        // header's buttons need), so the sizes match exactly.
        var (width, height) = FlyoutSizing.ToPixels(PanelWidthDip(settings), settings.FlyoutHeight, scale, extraWidthDip: 0);
        if (settings.ShowGroupsPane)
        {
            width += (int)Math.Round(GroupsPaneDip * scale);
        }

        return new RectInt32(workArea.Left, workArea.Top, Math.Min(width, workArea.Width), Math.Min(height, workArea.Height));
    }

    /// <summary>
    /// Shows the flyout for a summon: positions it by the placement setting (next to the caret by default;
    /// ClipboardFlyout.Placement.cs), puts it on screen at once with the list as it was prepared while concealed
    /// (ClipboardFlyout.Summon.cs), and takes focus (search box focused so the user can type immediately) — or, in the mode
    /// that leaves the keyboard with the app the user types in, takes only the keys it acts on (ClipboardFlyout.Focusless.cs).
    /// The list is reloaded afterwards only when it is not current (a change the background refresh has not caught up with).
    /// </summary>
    /// <param name="context">Caret/cursor snapshot.</param>
    /// <param name="placement">Placement preference (<see cref="AppSettings.Placement"/>).</param>
    /// <param name="centerOnMainScreen">With a centered placement, center on the main screen (<see cref="AppSettings.CenterOnMainScreen"/>).</param>
    public async void ShowAt(ForegroundContext context, FlyoutPlacement placement, bool centerOnMainScreen)
    {
        try
        {
            // The summon's stages, timed from the key, for the log line of a slow summon (LogSummon, CLAUDE.md §2.53).
            var timeline = context.CapturedAt != 0 ? new StageTimeline(context.CapturedAt) : null;
            timeline?.Mark("queued");

            // A drag interrupted by hiding normally ends through capture loss; never let one survive into
            // a new summon, where the next pointer move would jump the window.
            EndDrag();

            // An image peek or viewer left over from a previous summon must not linger (each also holds a popup count).
            CloseImageOverlays();

            // Nor may the update dialog: a summon starts with the panel alone (the tray's "Update…" opens it again below).
            CloseUpdateDialog();

            // Nor the update tip of a panel that is summoned again while it shows: the panel is about to move, and the
            // summon asks for the tip again at its end (ClipboardFlyout.UpdateReminder.cs).
            EndUpdateTip();

            // A popup count that no open popup accounts for is stale (a Closed that never came). Left alone it
            // would mute the whole key model (IsPopupKey) and keep deactivation from hiding the panel.
            if (openPopups > 0 && Root.XamlRoot is { } xamlRoot && VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot).Count == 0)
            {
                AppLog.Warn($"Cleared a stale count of {openPopups} open popup(s).");
                openPopups = 0;
            }

            // The resets of a summon. Concealing did them already (PrepareForNextSummon), so they are no-ops then; they still
            // run for a summon before the warm-up, and for whatever changed meanwhile (theme, tabs, the groups column).
            // The view starts in the tab the user last chose, with the strip placed so that this tab shows, wherever the
            // last use of the panel left it (ResetViewForShow).
            controller.ApplyTheme(Root);
            ResetViewForShow();
            var settings = controller.Settings.Current;
            groupsPaneOpen = settings.ShowGroupsPane;
            ApplyGroupsPaneLayout();

            // The rating banner as the controller says now (ClipboardFlyout.Rating.cs): a paste that made it due came after
            // the last concealment's PrepareForNextSummon. Cheap; before the panel shows, never after.
            ApplyRatingBanner();

            // Show and take focus FIRST, load after (and only if needed): keys typed right after the shortcut must land in
            // our search box. Loading first (even for a few ms, more on a cold start) lets fast typists' keys leak into the
            // document underneath. A list that is not current briefly shows its previous (near-identical) content.
            // Where: the screen and the spot the placement setting asks for, at the remembered size in that screen's pixels,
            // the groups column included (ClipboardFlyout.Placement.cs).
            var rect = SummonBounds(context, placement, centerOnMainScreen, groupsPaneOpen);

            // Relative times ("5 min ago") are recomputed before the panel shows, so its first frame has them right.
            ViewModel.RefreshCaptions();

            // The panel may appear right under the mouse, and Windows then tells it that the pointer "moved": the mouse
            // selects no row until it has really left the spot it is on now, so the armed card stays the selected one.
            SuspendPointerSelection();

            // With the keyboard, or without it — the app the user types in keeps it, and the panel takes the keys it acts on
            // (Settings › Panel, ClipboardFlyout.Focusless.cs). Decided before the panel shows, so a key typed right away
            // is already taken.
            BeginSummonMode(context);

            // On screen in one step: no fade, no slide, no DWM animation (ClipboardFlyout.Summon.cs has the numbers).
            timeline?.Mark("prepared");
            var presentation = PresentAsync(rect, timeline);
            if (!focusless && presented)
            {
                // PresentAsync has activated the panel before it waits for rendering. Deliver the prefix
                // before native keyboard events can append to the search box.
                ApplyEarlySearch(context);
            }

            await presentation;
            if (!presented)
            {
                context.TypeAhead?.Cancel();
                return; // dismissed during activation or while waiting for a frame
            }

            // A pinned panel follows the window the user is in from now on, for its pastes (ClipboardFlyout.KeepOpen.cs);
            // until another window takes the foreground, the target is the one the shortcut captured.
            UpdateForegroundTracking();
            NoteRatingBannerOnScreen();

            // The end of the summon proper, for its log line: the page faults it took and its last stage (LogSummon).
            uint faultsOnScreen = ProcessMemory.PageFaults();
            timeline?.Mark("shown");
            long onScreen = Stopwatch.GetTimestamp();
            if (!focusless)
            {
                SearchBox.Focus(FocusState.Programmatic);
            }

            // The summon "entered" the tab it starts in, although no click selected it: what entering does besides showing
            // the list (the Run tab's rescan, a prompt tab's catch-up) runs now, next to the reload below.
            EnterTab(ViewModel.Filter);

            // Groups are loaded while concealed and on every GroupsChanged; only a summon before the first load reads them
            // here, alongside the list (cards created before they arrive get their badges when LoadGroupsAsync refreshes them).
            var groups = ViewModel.GroupsLoaded ? Task.CompletedTask : ViewModel.LoadGroupsAsync();
            bool reload = !ViewModel.IsListCurrent;
            if (reload)
            {
                await ViewModel.ReloadAsync();
            }

            ResetListPosition();
            LogSummon(context, onScreen, faultsOnScreen, timeline, reload);

            // The armed card was selected while the panel was hidden, when nothing is read ahead: read it now.
            PrefetchSelected();

            // Second line of defence for the first summon: if no element of the panel has the keyboard yet (the box's
            // Loaded came before the window was shown, or a focus call lost a race with activation), give it to the box
            // now — never while a popup of ours is open, which owns the keys then.
            if (IsOpen && openPopups == 0 && !focusless && Root.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is null)
            {
                SearchBox.Focus(FocusState.Programmatic);
            }

            await groups;

            // The tray menu's "Update…" summons the panel for its update dialog: open it now that the panel is on screen.
            OpenPendingUpdateDialog();

            // On a reminder day, while an update waits, the update tip suggests it a moment after the summon
            // (ClipboardFlyout.UpdateReminder.cs). Asked last, after everything a summon owes the user: the tip must never be
            // in the way of the panel appearing or of its list.
            ScheduleUpdateTip();

            // A pinned panel whose tip the user never closed shows it again, a moment after the summon
            // (ClipboardFlyout.KeepOpenTip.cs). After the update tip was asked for: the pin's tip waits while that one waits
            // or shows.
            UpdateKeepOpenTip();
        }
        catch (Exception ex)
        {
            AppLog.Error("Showing the flyout failed.", ex);
        }
    }

    /// <summary>
    /// The panel's job is done — an item was copied, a file opened, a command run, a link followed, a paste failed: takes it
    /// off the screen (<see cref="PutAway"/>: cloaked, its window kept ready for the next summon), unless it stays open after
    /// use (pinned, CLAUDE.md §2.55), when only its overlays close and the keyboard goes back as asked. The user closing the
    /// panel themselves is <see cref="CloseByUser"/>, which puts a pinned panel away too.
    /// </summary>
    /// <param name="restoreFocus">
    /// Re-activate the window the user came from (<i>Copy only</i>, a failed paste); <see langword="false"/> when another
    /// window is about to take the foreground (a link, a file opened, a command run).
    /// </param>
    public void Dismiss(bool restoreFocus)
    {
        if (!IsOpen)
        {
            return;
        }

        if (StaysOpen)
        {
            // Pinned: the panel is there to be used again, also after a copy or an opened file (ClipboardFlyout.KeepOpen.cs).
            KeepOpenAfterUse(restoreFocus);
            return;
        }

        CloseByUser(restoreFocus);
    }

    /// <summary>
    /// Really closes the window during the app's exit (<c>AppController.ExitAsync</c>): the closes the user makes are turned
    /// into a conceal (<see cref="OnClosing"/>), so only this one, and Windows' or another program's
    /// (<see cref="CloseFromOutside"/>), let the window go.
    /// </summary>
    /// <remarks>
    /// Safe to call after Windows or another program closed the window (it then closes nothing) and more than once: the
    /// teardown runs once (<see cref="TearDownForExit"/>), and a closed WinUI window must not be closed again.
    /// </remarks>
    public void CloseForExit()
    {
        closingForExit = true;
        TearDownForExit(insideClose: false);

        // The watches would remove themselves when the window is destroyed; going first means the exit's own close is never
        // even looked at (it is not the user's, nor another program's, and OnClosing lets it through anyway).
        closeWatch?.Dispose();
        endSessionWatch?.Dispose();
        if (windowClosed)
        {
            return;
        }

        windowClosed = true;
        Close();
    }

    /// <summary>
    /// The panel's window was closed from outside: by Windows ending the app or the session (a package update or removal,
    /// an installer, a sign-out), or by another program (Task Manager's <em>End task</em>, <c>taskkill</c> without
    /// <c>/F</c>, a script's <c>CloseMainWindow</c>). The close goes through, and BetterClipboard exits (CLAUDE.md §2.82).
    /// Runs inside the window's close (<see cref="OnClosing"/>), on the UI thread.
    /// </summary>
    /// <param name="source">
    /// Who closed it, as <see cref="WindowCloseWatch.Attribute"/> decided: <see cref="WindowCloseSource.Windows"/> or
    /// <see cref="WindowCloseSource.OtherProgram"/>. Only the log's words and the controller's reason differ.
    /// </param>
    /// <param name="heard">
    /// What the app had heard of Windows' end when the close came (this window's and the tray icon's, merged): which end it is,
    /// for the log.
    /// </param>
    /// <param name="seen">What the close watch made of the close by itself, for the log (it reads Windows' close like another program's).</param>
    /// <remarks>
    /// <para>
    /// <b>Why the close goes through.</b> Until 2026-12-13 every close was cancelled and taken like Alt+F4 (the panel was put
    /// away). Task Manager's <em>End task</em> then waited for windows that never went, logged "Application Hang" (event
    /// 1002) about 0.75 s later, and ended the process: the Microsoft Store counts that as a hang [verified 2026-12-13 on
    /// Windows 11 26200 with the Microsoft Store edition 1.2.15.0]. Letting the window go answers Task Manager in
    /// milliseconds; it ends the process right after (exit code 1), which the crash watcher never starts again, and a close
    /// that ends nothing (<c>taskkill</c> without <c>/F</c>) gets the usual exit. Windows' own close during a package
    /// update went through already (it reads like another program's), but was logged as another program's.
    /// </para>
    /// <para>
    /// <b>Quick.</b> The closer waits for the window inside its own call (Task Manager, and Windows while it ends the app), so
    /// nothing here may wait: an open editor's change is kept (its write is queued; the history drains it if the process lives
    /// that long), the controller is told (it forgets this window and asks for the exit,
    /// <c>AppController.PanelClosedFromOutside</c>), and the window lets go of what refers to it
    /// (<see cref="TearDownForExit"/>, with the one part that can wait sent to the thread pool).
    /// </para>
    /// </remarks>
    private void CloseFromOutside(WindowCloseSource source, EndSessionState heard, WindowCloseSource seen)
    {
        // First: nothing may show in this window or close it again from here on, and the panel's own checks of closingForExit
        // (its timers, hooks and queued work) stop acting on it.
        windowClosed = true;
        closingForExit = true;
        bool byWindows = source == WindowCloseSource.Windows;
        if (byWindows)
        {
            // Which end it is comes from Windows' own flag (ENDSESSION_CLOSEAPP); the close watch's reading is kept for the
            // log, so a way of closing that reads otherwise during an update shows up there.
            string ending = heard.AppAlone
                ? "BetterClipboard (a package update or removal, or an installer)"
                : "the session (a sign-out or a shutdown)";
            AppLog.Info($"Windows closed the panel's window while it ends {ending} (close watch: {seen}): BetterClipboard exits.");
        }
        else
        {
            AppLog.Info("Another program closed the panel's window (Task Manager's End task, taskkill, a script's CloseMainWindow): BetterClipboard exits.");
        }

        // An unsaved edit is kept before anything else can end the process: Task Manager ends it about 50 ms after the window
        // is gone, and Windows about 30 s after its question at the latest. The exit's own keeping (AppController.ExitAsync) no
        // longer reaches this window once the controller forgot it, and asked twice the editor keeps its change once (its edit
        // is marked done).
        try
        {
            KeepUnsavedEditForExit();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Keeping the open editor's change failed while the panel's window was closed from outside: {ex.GetType().Name}: {ex.Message}");
        }

        // The controller forgets this window (a later summon would otherwise show a closed one, and the exit would close it
        // again) and asks for the exit, with its deadline, exactly as Windows' own request to the tray icon does.
        controller.PanelClosedFromOutside(byWindows);
        TearDownForExit(insideClose: true);
    }

    /// <summary>
    /// Lets go of everything that refers to this window or runs for it: the image and text overlays, the pin's tip, the hooks
    /// of a panel shown without the keyboard and of a pinned panel, the update dialog, the focus guards, the timers of the
    /// hover peeks and the drawn caret, and the controller's events. Runs once, whichever close came first.
    /// </summary>
    /// <param name="insideClose">
    /// Called from inside the window's close (Windows' or another program's, <see cref="CloseFromOutside"/>): the part that can
    /// wait (the key hooks' thread, which waits up to 2 s for key-ups) goes to the thread pool, and the size hook is left to
    /// remove itself when the window is destroyed (its procedure is on the stack for this very close).
    /// <see langword="false"/> from the exit's own close (<see cref="CloseForExit"/>), before the window is closed: all of it
    /// runs here, as it always did.
    /// </param>
    private void TearDownForExit(bool insideClose)
    {
        if (tornDown)
        {
            return;
        }

        tornDown = true;
        CloseImageOverlays();

        // The pin's tip is a window of its own, and its timer and window event refer to this window.
        DisposeKeepOpenTip();

        // The key and mouse hooks of a panel shown without the keyboard (ClipboardFlyout.Focusless.cs). Their disposal waits
        // for their own thread, at most 2 s for a key's key-up: never inside a close from outside, which its closer waits for
        // (Task Manager counts a window that is not gone within about 0.75 s as hung). The hooks stop taking keys at once
        // either way (the dispose's first step), and Windows removes them with the process at the latest.
        if (insideClose)
        {
            focusless = false;
            if (focuslessInput is { } input)
            {
                focuslessInput = null;
                _ = Task.Run(() =>
                {
                    try
                    {
                        input.Dispose();
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn($"Removing the panel's key hooks after its window was closed from outside failed: {ex.GetType().Name}: {ex.Message}");
                    }
                });
            }
        }
        else
        {
            DisposeFocusless();
        }

        // The WinEvent hook of a pinned panel goes with the window (Windows would remove it with the thread anyway).
        DisposeForegroundTracking();
        DisposeUpdateButton();
        DisposeToolTipKeyboardGuard();

        // The focus guard listens to a static event, which would keep this window alive and run for every focus move of
        // the app's other windows.
        DisposeSearchFocusGuard();

        // The timers no dispose above stops: a tick of a hover peek, the wait for Shift or the drawn caret would otherwise
        // run on after the window went, touching elements of a closed window.
        StopHoverTimer();
        textHoverTimer?.Stop();
        StopShiftWait();
        caretTimer?.Stop();

        // The size hook's procedure is on the stack for a close from outside; it removes itself at WM_NCDESTROY, which that
        // close sends in a moment (WindowSizeHook).
        if (!insideClose)
        {
            sizeHook?.Dispose();
        }

        controller.HistoryChanged -= OnHistoryChanged;
        controller.EditDraftsChanged -= OnEditDraftsChanged;
        controller.ShareXStatusChanged -= OnShareXStatusChanged;
        controller.SnippingStatusChanged -= OnSnippingStatusChanged;
        controller.NotepadPlusPlusStatusChanged -= OnNotepadPlusPlusStatusChanged;
        controller.EverythingStatusChanged -= OnEverythingStatusChanged;
        controller.RunHistoryStatusChanged -= OnRunHistoryStatusChanged;

        // Missing here until 2026-12-13: the Cmd and Pwsh tabs' status kept reaching a closed window during the exit's drain.
        controller.ShellHistoryStatusChanged -= OnShellHistoryStatusChanged;
        controller.PromptsStatusChanged -= OnPromptsStatusChanged;
        controller.GroupsChanged -= OnGroupsChanged;
    }

    /// <summary>
    /// Starts the watch that tells who closes this window (<see cref="closeWatch"/>, <see cref="OnClosing"/>).
    /// </summary>
    /// <returns>
    /// The watch, or <see langword="null"/> when Windows refused it (logged once): every close then counts as the user's and
    /// puts the panel away, as before 2026-12-13, so another program's close would again wait for a window that never goes.
    /// </returns>
    private WindowCloseWatch? WatchCloses()
    {
        try
        {
            return new WindowCloseWatch(hwnd);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppLog.Warn($"Windows refused the watch on who closes the panel's window ({ex.NativeErrorCode}: {ex.Message}); every close is taken as the user's.");
            return null;
        }
    }

    /// <summary>
    /// Starts the watch that notes Windows' end-session messages to this window (<see cref="endSessionWatch"/>,
    /// <see cref="OnClosing"/>).
    /// </summary>
    /// <returns>
    /// The watch, or <see langword="null"/> when Windows refused it (logged): Windows' own close of the window is then told
    /// only by what the tray icon heard (<c>AppController.WindowsEndSession</c>), which comes first during a package update.
    /// </returns>
    private EndSessionWatch? WatchEndSession()
    {
        try
        {
            return new EndSessionWatch(hwnd);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppLog.Warn($"Windows refused the watch on its end-session messages to the panel's window ({ex.NativeErrorCode}: {ex.Message}); only the tray icon's record of them counts.");
            return null;
        }
    }

    /// <summary>Applies window chrome (see class remarks).</summary>
    private void ConfigureChrome()
    {
        Title = "BetterClipboard";
        AppWindow.SetIcon(AppController.IconPath);
        var presenter = OverlappedPresenter.Create();

        // Resizable by its borders (the size is remembered: ClipboardFlyout.Size.cs); never maximized or minimized, which
        // a flyout cannot be. Its minimum size comes from WM_GETMINMAXINFO (the size hook), per monitor scale.
        presenter.IsResizable = true;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;

        // Windows' acrylic, as the stock DesktopAcrylicBackdrop draws it, with the frost Settings › Background transparency
        // asks for (ClipboardFlyout.Backdrop.cs); it stays glass while a pinned panel waits behind another app.
        backdrop = new AdjustableAcrylicBackdrop(controller.Settings.Current.BackgroundTransparency);
        SystemBackdrop = backdrop;
        WindowInterop.UseRoundedCorners(hwnd);

        // No zoom-and-fade from DWM when the window shows or hides: a panel summoned by a key must appear in one frame.
        WindowInterop.DisableTransitions(hwnd);

        // Cloaked from the start: the window is shown once and afterwards only cloaked and uncloaked, so a summon finds a
        // finished picture (ClipboardFlyout.Summon.cs). Where DWM refuses, the panel hides and shows like any window.
        cloaking = WindowInterop.SetCloaked(hwnd, true);
        if (!cloaking)
        {
            AppLog.Warn("DWM refused to cloak the panel's window; it is hidden and shown like any window, which makes summons slower.");
        }
    }

    /// <summary>
    /// Conceals on deactivation (flyout semantics). While one of the panel's own popups is open, the deactivation could be
    /// that popup taking the keyboard, so the panel first looks who is in front once the switch is done, and conceals itself
    /// (with its viewers) when that is another window (ClipboardFlyout.Leaving.cs). A panel that stays open after use
    /// (pinned) stays up instead, always on top, while the user works in another app, and a click on a card activates it
    /// again for the next paste (ClipboardFlyout.KeepOpen.cs).
    /// </summary>
    /// <param name="sender">The window.</param>
    /// <param name="args">Activation data.</param>
    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        // Without the keyboard (ClipboardFlyout.Focusless.cs) the panel is never the active window: its hooks report where the
        // user goes, and a deactivation tells nothing. An activation that really put its window in front means it has the
        // keyboard after all, the usual way: the usual handling then takes over.
        if (focusless && !KeyboardTakenByActivation(args.WindowActivationState))
        {
            return;
        }

        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            // Windows' Microsoft Store rating dialog, opened by the rating banner's "Rate it", takes the keyboard: its
            // frame is no window of the panel's, and the dialog closes itself once the panel, which owns its modal proxy
            // window, is concealed (measured 2026-12-02). Nothing happens while it shows; once it closed, the panel looks
            // who is in front (ClipboardFlyout.Rating.cs).
            if (ratingDialogOpen)
            {
                return;
            }

            if (openPopups == 0 && IsOpen && !StaysOpen)
            {
                if (activatingForSummon)
                {
                    // The old foreground window can briefly win during Activate. Verify the settled
                    // foreground just as we do for a popup, without delaying ordinary click-away.
                    ConcealIfUserLeft("the panel was taking focus");
                }
                else
                {
                    Conceal();
                }
            }
            else if (IsOpen && openPopups > 0)
            {
                // Until 2026-11-20 nothing happened here, and the panel stayed on top of the window the user went to, for
                // good: it was no longer active, so no later click elsewhere could deactivate it (CLAUDE.md §2.56). The
                // popup's kind is read now: a menu closes by itself during the switch. A pinned panel stays up itself, as
                // after any other deactivation, and the look closes only its viewers and peeks (ClipboardFlyout.KeepOpen.cs).
                ConcealIfUserLeft(DescribeOpenPopups());
            }

            return;
        }

        // (Re)take keyboard focus on every activation: on the very first show the XAML tree is not
        // loaded yet when ShowAt runs, so its Focus() call is a silent no-op — typing would go nowhere.
        if (openPopups == 0)
        {
            SearchBox.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>
    /// Decides what a close of the panel's window does, by who asked (<see cref="WindowCloseWatch"/>, weighed with what the app
    /// heard of Windows' end, <see cref="WindowCloseWatch.Attribute"/>): the user's (Alt+F4, the system menu, UI Automation's
    /// Close) is turned into a conceal, so the drawn window is reused by the next summon, and a pinned panel goes away too
    /// (<see cref="CloseByUser"/>); Windows' while it ends the app or the session (a package update, a sign-out) and another
    /// program's (Task Manager's <em>End task</em>, <c>taskkill</c> without <c>/F</c>) go through, and BetterClipboard exits
    /// (<see cref="CloseFromOutside"/>); the exit's own (<see cref="CloseForExit"/>) goes through.
    /// </summary>
    /// <param name="sender">The app window.</param>
    /// <param name="args">Close data; <c>Cancel</c> keeps the window.</param>
    /// <remarks>
    /// <para>
    /// While Windows ends the app or the session, no close is refused, also one that reads like the user's: a window that stays
    /// is what Windows ends about 30 s later and the Microsoft Store counts as a hang. What the app heard is this window's own
    /// record (<see cref="endSessionWatch"/>) or the tray icon's (<c>AppController.WindowsEndSession</c>), whichever says the
    /// end is under way: during a package update the tray icon is asked first, and Windows closes this window about 2 ms after
    /// it agreed [verified 2026-12-13 on Windows 11 26200].
    /// </para>
    /// <para>
    /// A close the watch cannot place (no close message seen: a way to close a window not met so far, or no watch at all)
    /// counts as the user's, as every close did before 2026-12-13, and is logged once per session with what was seen, so a
    /// new way shows up in the log rather than as a hang.
    /// </para>
    /// </remarks>
    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args) => UiCallbacks.Run(() =>
    {
        if (closingForExit)
        {
            return;
        }

        var seen = closeWatch?.Source ?? WindowCloseSource.Unknown;
        var heard = (endSessionWatch?.State ?? default).Or(controller.WindowsEndSession);
        var source = WindowCloseWatch.Attribute(seen, heard);
        if (WindowCloseWatch.LetsGo(source))
        {
            // Not cancelled: the window goes, which is all such a close waits for (Task Manager's End task logs a hang for a
            // window still there about 0.75 s later; Windows ends the process about 30 s after its question).
            CloseFromOutside(source, heard, seen);
            return;
        }

        if (source == WindowCloseSource.Unknown && !unknownCloseLogged)
        {
            unknownCloseLogged = true;
            AppLog.Info($"The panel's window was asked to close in a way BetterClipboard does not know ({(closeWatch is null ? "no watch" : "no close message seen")}): taken as the user's, the panel is put away.");
        }

        args.Cancel = true;
        CloseByUser(restoreFocus: true);
    });

    /// <summary>
    /// Keeps the list current: in place or by a coalesced reload while visible — the card the user had selected stays
    /// selected and in view — and by a background refresh while concealed (so the next summon finds it ready,
    /// ClipboardFlyout.Summon.cs).
    /// </summary>
    /// <param name="sender">Controller.</param>
    /// <param name="change">What changed.</param>
    private async void OnHistoryChanged(object? sender, ClipChangedEventArgs change)
    {
        // A change of the card being edited is the editor's to notice first: its text is never replaced from outside, a bar
        // asks (ClipboardFlyout.Edit.cs).
        NoteEditorHistoryChange(change);

        // A selected card that was deleted leaves the selection, whatever the list shows (ClipboardFlyout.Selection.cs).
        NoteSelectionHistoryChange(change);

        // Every change may leave the shown list stale, also one applied to a card in place (that card does not move up), so
        // the list counts as not current until a load that starts after it.
        ViewModel.MarkHistoryChanged();
        if (!IsOpen)
        {
            // Only a view of stored history is refreshed for a history change. A remembered tab of another app would ask
            // that app again after every copy (Everything, the shells' histories, the prompt archive), for a list the next
            // summon reloads anyway (FlyoutViewModel.IsStoredHistoryView).
            if (ViewModel.IsStoredHistoryView)
            {
                ScheduleConcealedRefresh();
            }

            return;
        }

        if (!ViewModel.TryApplyInPlace(change) || reloadPending)
        {
            return;
        }

        // Coalesce bursts (e.g. an import) into one reload.
        reloadPending = true;
        try
        {
            await Task.Delay(80);
            if (IsOpen)
            {
                // A card an edit was just saved into is the one to select (the owner's "Save only": back to the list with
                // the edited card selected; ClipboardFlyout.Edit.cs), else the card the user had selected — unless the list
                // did not show the search box's text yet (CLAUDE.md §2.76): a card selected in the old list is no choice
                // among the results this reload brings, which arms its own card and replays the arrow keys pressed meanwhile
                // (ClipboardFlyout.SearchDelay.cs).
                var savedEdit = pendingEditSelection;
                bool searchPending = ViewModel.IsSearchPending;
                var selected = savedEdit ?? (searchPending ? null : (ItemsList.SelectedItem as ClipItemViewModel)?.Id);
                var held = HeldNow();

                // While the user types, the reload waits for the typing to stop like the typed change it replaces: a copy
                // landing mid-word must not search the half-typed text at once.
                await ViewModel.ReloadAsync(debounce: ViewModel.IsWaitingForTyping);
                if (savedEdit is not null && pendingEditSelection == savedEdit)
                {
                    pendingEditSelection = null;
                    if (ViewModel.Items.All(i => i.Id != savedEdit))
                    {
                        // This tab does not list it (an edited Win+R command is no run): All does.
                        _ = ShowSavedCardInAllAsync(savedEdit.Value);
                    }
                }

                if (selected is { } id && ViewModel.Items.FirstOrDefault(i => i.Id == id) is { } again)
                {
                    ItemsList.SelectedItem = again;

                    // The reload brought the list to its own armed card (ArmCard): in the plain history that card stands
                    // at the top with every pin above it out of view, and below many pins it lies a screenful away anyway
                    // from the card selected again here — the copy just pinned with Ctrl+P sits up among the pins. Brought
                    // back into view, so the user's card stays on screen (the list only moves when it is not).
                    HoldAgain(held, again);
                    ItemsList.ScrollIntoView(again);
                }
            }
        }
        finally
        {
            reloadPending = false;
        }
    }

    /// <summary>
    /// Keyboard model: Up and Down move through the rows (Up from the top row walks into the groups column), Left and
    /// Right through the tabs in a circle, Enter pastes, Esc closes, Ctrl+P pins, Del deletes, Ctrl+1..9 quick-paste,
    /// Alt+C / Alt+W / Alt+E toggle the search box's match case / whole word / regular expression. While the arrow keys
    /// walk the groups column, Space and a plain Enter act on the group they are on instead: they keep it and go back to
    /// the list, or — while several groups are merged — add it to the view or take it out. The keys' rules are
    /// <see cref="PanelNavigation"/>'s (ClipboardFlyout.Navigation.cs acts on them). Ctrl+Space, and Shift with Up, Down and
    /// the page keys, select several cards, on which Enter, Ctrl+C, Ctrl+P and Del then act (ClipboardFlyout.SelectionKeys.cs).
    /// </summary>
    /// <param name="sender">Root grid.</param>
    /// <param name="e">Key data.</param>
    /// <remarks>
    /// Keys typed into the text peek's own text, and into its right-click menu, pass through here first, although the peek
    /// is a popup of its own. They belong to the peek (<see cref="IsTextPeekKey"/>) and are left alone before anything else.
    /// </remarks>
    private void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // The peek's text has the keyboard (its menu's Select all, Shift+F10): Ctrl+C, Ctrl+A and the arrows are its own,
        // and Esc and F3 are TextPeek_KeyDown's. Or its menu is open, whose keys are the menu's. The dismissal below closed
        // the peek at each of them, before the text or the menu saw the key: Ctrl+C after Select all copied nothing, and
        // Down on the menu closed it with the peek (QA, 2026-11-14).
        if (IsTextPeekKey(e.OriginalSource))
        {
            return;
        }

        // With Settings › Panel › Peek on hover › Only when Shift is held, Shift is what opens a peek: it must not close the
        // peek it opened, nor end a rest that waits for it. Held, its key-down repeats every few dozen milliseconds, and each
        // repeat came to the dismissal below. Shift alone does nothing else in the panel (NoteKeyLeftToText and
        // TakeClickedTabForKey leave modifiers alone), so nothing is lost by leaving it here (ClipboardFlyout.HoverPeek.cs).
        if (IsPeekShiftKey(e.Key))
        {
            return;
        }

        // A stray hover peek must never swallow a keystroke: dismiss it first (it also frees its popup count, so the
        // IsPopupKey check below is not fooled into treating this key as belonging to the peek).
        HidePeek();

        // Keys typed into a popup tunnel through Root as well: a flyout's popup is parented to its placement
        // target, which lives in this tree. They belong to the popup (Esc closes only the menu, Enter invokes
        // the focused menu item or saves a group name, Delete and the arrows edit the name), never to the
        // card model below. Found in the groups e2e run (2026-09-25): Esc on a card menu closed the whole
        // panel, and Enter or Delete in a group-name box would have pasted or deleted the selected card.
        if (IsPopupKey(e.OriginalSource))
        {
            return;
        }

        bool ctrl = IsKeyDown(VirtualKey.Control);
        bool shift = IsKeyDown(VirtualKey.Shift);

        // Alt alone: AltGr arrives as Ctrl+Alt, and on many layouts AltGr+C/E types a letter (Polish ć, ę, ...).
        bool altOnly = IsKeyDown(VirtualKey.Menu) && !ctrl;

        // A tab clicked last is the one the Menu key opens the menu of, as while a click gave it the focus; any other key
        // but Left and Right ends that (ClipboardFlyout.SearchFocus.cs). Read before the switch, which acts on the key.
        var clickedTabForMenu = TakeClickedTabForKey(e.Key, shift);

        // A key that repeats because it is held down stops at an edge (the top row, the last tab); only a new press
        // crosses it (PanelNavigation).
        bool repeat = e.KeyStatus.WasKeyDown;

        // The selected cards' keys come before the panel's own, which mean the current card (ClipboardFlyout.SelectionKeys.cs).
        if (TakeSelectionKey(e.Key, ctrl, shift, IsAltOrWindowsKeyDown(), repeat))
        {
            e.Handled = true;
            return;
        }

        // With Shift, the keys that move through the rows select them.
        var cards = CardSelectionKeys.ForMove(ctrl, shift);
        switch (e.Key)
        {
            case VirtualKey.Tab when !IsAltOrWindowsKeyDown():
                // The search box keeps the keyboard (ClipboardFlyout.SearchFocus.cs): Tab and Shift+Tab would only try to move
                // it on to the next control, which the focus guard refuses anyway. Taken here, so WinUI does not even try. Tab
                // inside a popup (a menu, a name box) never comes here (IsPopupKey above), and keeps moving between its parts.
                break;
            case VirtualKey.Down:
                MoveVertical(1, repeat, cards);
                break;
            case VirtualKey.Up:
                MoveVertical(-1, repeat, cards);
                break;
            case VirtualKey.PageDown:
                MoveVertical(PanelNavigation.PageStep, repeat, cards);
                break;
            case VirtualKey.PageUp:
                MoveVertical(-PanelNavigation.PageStep, repeat, cards);
                break;
            case VirtualKey.Left:
            case VirtualKey.Right:
                // With Ctrl, Shift, Alt or Win held these are text-editing keys (word jumps, selections) or someone
                // else's shortcut; without, they switch tabs unless the search text is being edited.
                bool modified = ctrl || shift || IsKeyDown(VirtualKey.Menu) || IsKeyDown(VirtualKey.LeftWindows) || IsKeyDown(VirtualKey.RightWindows);
                if (!MoveHorizontal(e.Key == VirtualKey.Right, repeat, modified, typedIntoText: e.OriginalSource is TextBox))
                {
                    NoteKeyLeftToText(e);
                    return; // the search box's: its caret moves
                }

                break;
            case VirtualKey.Enter:
                // While the arrow keys walk the groups column, a plain Enter is the groups': it keeps the group the keys
                // are on and goes back to the list, or — while several groups are merged — adds that group to the view or
                // takes it out (ClipboardFlyout.Navigation.cs). So are the repeats of such a press while the key stays
                // down. Everywhere else, and with Ctrl or Shift, Enter pastes or runs.
                if (!PickGroupByKey(enter: true, ctrl, shift, IsAltOrWindowsKeyDown(), repeat))
                {
                    _ = PasteBestMatchAsync(ctrl, shift, Stopwatch.GetTimestamp());
                }

                break;
            case VirtualKey.Space:
                // The same from Space. Marked handled below, it is not typed into the search box. Everywhere else Space is
                // the search box's: a space is typed.
                if (!PickGroupByKey(enter: false, ctrl, shift, IsAltOrWindowsKeyDown(), repeat))
                {
                    NoteKeyLeftToText(e);
                    return;
                }

                break;
            case VirtualKey.Escape when drag is { IsMoving: true } moving:
                // Mid-drag, Esc cancels the move like it does for a title-bar drag — and only that; the
                // flyout stays open and the search is kept.
                AppWindow.Move(new PointInt32(moving.WindowStart.X, moving.WindowStart.Y));
                EndDrag();
                break;
            case VirtualKey.Escape when UpdateTip.IsOpen:
                // The update tip takes the first Esc, as a viewer does: "Later", like its X; the search and the panel stay
                // (ClipboardFlyout.UpdateReminder.cs).
                LaterUpdateTip("Esc");
                break;
            case VirtualKey.Escape when KeepOpenTip.IsOpen:
                // The pin's tip takes the first Esc, as a viewer does: closed for good, like with its X; the search and the
                // panel stay (ClipboardFlyout.KeepOpenTip.cs).
                DismissKeepOpenTip("Esc");
                break;
            case VirtualKey.Escape when !cardSelection.IsEmpty:
                // The selected cards next: given up, while the search and the panel stay (ClipboardFlyout.Selection.cs).
                GiveUpSelection();
                break;
            case VirtualKey.Escape:
                // The first Esc ends the search and puts the box back behind its glass, the next one closes the panel
                // (ClipboardFlyout.SearchPlace.cs).
                if (!EndSearch())
                {
                    // The user closes the panel: also a pinned one (it opens pinned again at the next summon).
                    CloseByUser(restoreFocus: true);
                }

                break;
            case VirtualKey.Delete when shift || string.IsNullOrEmpty(ViewModel.SearchText):
                if (Selected is { } toDelete)
                {
                    DeleteItem(toDelete);
                }

                break;
            case VirtualKey.P when ctrl:
                if (Selected is { } toPin)
                {
                    _ = TogglePinAsync(toPin);
                }

                break;
            case VirtualKey.F when ctrl:
                OpenSearchBox();
                SearchBox.Focus(FocusState.Keyboard);
                break;
            case VirtualKey.G when ctrl:
                SetGroupsPane(!groupsPaneOpen);
                break;
            case VirtualKey.F3:
                // View: the selected card in the text or image viewer (the card menu's View).
                if (Selected is { } toView)
                {
                    ViewCard(toView);
                }

                break;
            case VirtualKey.F2:
                // Edit: the selected card in the editor (the card menu's Edit; ClipboardFlyout.Edit.cs).
                if (Selected is { } toEdit)
                {
                    EditCard(toEdit);
                }

                break;
            case VirtualKey.T when ctrl:
                // Title: the selected card's title dialog (the card menu's Title…; ClipboardFlyout.Title.cs).
                TitleSelectedCard();
                break;

            // The search box's toggles, with Visual Studio's keys. They never take focus, so this is their keyboard
            // route. Not VS Code's Alt+R for the pattern: GPU overlays (NVIDIA, AMD) own Alt+R globally (see the XAML).
            // Alt+F walks FUZZ's three states like a click (CLAUDE.md §2.78); "Aa" is grayed out under FUZZ, and its key
            // does nothing then, as a click would not (still handled: nothing else should act on it).
            case VirtualKey.C when altOnly:
                if (ViewModel.MatchCaseEnabled)
                {
                    ViewModel.MatchCase = !ViewModel.MatchCase;
                }

                break;
            case VirtualKey.W when altOnly:
                ViewModel.WholeWord = !ViewModel.WholeWord;
                break;
            case VirtualKey.E when altOnly:
                ViewModel.UseRegex = !ViewModel.UseRegex;
                break;
            case VirtualKey.F when altOnly:
                ViewModel.CycleFuzzy();
                break;
            case >= VirtualKey.Number1 and <= VirtualKey.Number9 when ctrl:
                int index = e.Key - VirtualKey.Number1;
                if (index < ViewModel.Items.Count)
                {
                    _ = PasteItemAsync(ViewModel.Items[index], plainText: shift);
                }

                break;
            case VirtualKey.Application:
            case VirtualKey.F10 when shift:
                if ((FindTab(e.OriginalSource as DependencyObject) ?? clickedTabForMenu) is { } focusedTab)
                {
                    // A tab was just clicked (clickedTab; the focus itself stays in the search box since 2026-11-21,
                    // ClipboardFlyout.SearchFocus.cs), or — should one ever get it — a tab has the keyboard: the key is for
                    // the tab's menu, the keyboard's way to the right-click one (ClipboardFlyout.TabArrangement.cs). Opened
                    // below the tab, like a context menu.
                    var tabMenu = ShowTabMenu(focusedTab, focusedTab, new global::Windows.Foundation.Point(8, focusedTab.ActualHeight));

                    // The key came from the search box (it keeps the keyboard), whose text box answers it with its own
                    // Cut/Copy/Paste menu, which would close this one at once: muted until it closes, as for the card menu.
                    if (e.OriginalSource is TextBox tabKeyBox)
                    {
                        MuteContextFlyoutUntilClosed(tabKeyBox, tabMenu);
                    }
                }
                else if (Selected is { } forMenu && ItemsList.ContainerFromItem(forMenu) is FrameworkElement container)
                {
                    var menu = ShowItemMenu(forMenu, container, new global::Windows.Foundation.Point(24, 24));

                    // The same key also becomes a context-menu request for the element it came from. The search
                    // box's text box answers that with its own Cut/Copy/Paste menu, which closed this one at
                    // once (a lone "Paste" menu, found in the groups e2e run, 2026-09-25). The text box handles
                    // the request before it bubbles, so no handler of ours can stop it, and moving the focus to
                    // the card first did not help either. So its menu is taken away until the card menu closes.
                    if (e.OriginalSource is TextBox box)
                    {
                        MuteContextFlyoutUntilClosed(box, menu);
                    }
                }

                break;
            default:
                // Not ours: let the search box handle typing. A key that edits its text also hands Left and Right back to
                // the text (ClipboardFlyout.Navigation.cs).
                NoteKeyLeftToText(e);
                return;
        }

        e.Handled = true;
    }

    /// <summary>
    /// Whether a key event comes from inside a popup rather than from the panel itself, so the panel's key
    /// model (<see cref="Root_PreviewKeyDown"/>) must leave it alone.
    /// </summary>
    /// <param name="source">The event's original source (the focused element).</param>
    /// <returns>
    /// <see langword="true"/> while one of our own menus or flyouts is open (<see cref="openPopups"/>), or when
    /// <paramref name="source"/> sits inside any other open popup of this window, such as the search box's own
    /// Cut/Copy/Paste menu; <see langword="false"/> for keys aimed at the panel.
    /// </returns>
    /// <remarks>
    /// The count is the dependable half: its Opened/Closed pairs are ours, and while one of our light-dismiss
    /// popups is open, the panel itself cannot hold the focus. The walk to an open popup also covers popups
    /// we never see open. Tooltips are popups too, but they never take the focus, so they are never a key's
    /// source. Footgun: a count that never came back to 0 would mute the whole key model, which is why
    /// <see cref="ShowAt"/> clears a count that no open popup accounts for.
    /// </remarks>
    private bool IsPopupKey(object? source)
    {
        if (openPopups > 0)
        {
            return true;
        }

        if (source is not DependencyObject element || Root.XamlRoot is not { } xamlRoot)
        {
            return false;
        }

        var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot);
        if (popups.Count == 0)
        {
            return false;
        }

        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, Root))
            {
                return false; // the panel's own tree
            }

            foreach (var popup in popups)
            {
                if (ReferenceEquals(current, popup) || ReferenceEquals(current, popup.Child))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// A primary-button press (or touch/pen contact) on the background starts a <see cref="drag"/>;
    /// presses on controls are left alone.
    /// </summary>
    /// <param name="sender">Root grid.</param>
    /// <param name="e">Pointer data.</param>
    private void Root_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var device = e.Pointer.PointerDeviceType;
        if (drag is not null || e.OriginalSource is not DependencyObject source || !IsDragSurface(source, device))
        {
            return;
        }

        // Right- and middle-clicks on the background keep doing nothing (XAML reports the logical,
        // swap-aware primary button as "left").
        if (device == PointerDeviceType.Mouse && !e.GetCurrentPoint(Root).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // Capture keeps the moves coming when a fast drag leaves the window, and guarantees the release
        // (or a capture-lost) arrives — so the drag always ends. No screen position (secure desktop,
        // unknown pointer) means no drag rather than a guessed one.
        if (PointerOnScreen(e) is not { } pointer || !Root.CapturePointer(e.Pointer))
        {
            return;
        }

        double threshold = device == PointerDeviceType.Touch ? TouchDragThresholdDip : DragThresholdDip;
        drag = new WindowDragTracker((int)Math.Round(threshold * Scale));
        dragPointerId = e.Pointer.PointerId;
        drag.Begin(pointer, new ScreenPoint(AppWindow.Position.X, AppWindow.Position.Y));
        e.Handled = true;
    }

    /// <summary>Moves the window with the drag once it passed the threshold.</summary>
    /// <param name="sender">Root grid.</param>
    /// <param name="e">Pointer data.</param>
    private void Root_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (drag is null || e.Pointer.PointerId != dragPointerId)
        {
            return;
        }

        if (PointerOnScreen(e) is { } pointer && drag.Update(pointer) is { } next)
        {
            AppWindow.Move(new PointInt32(next.X, next.Y));
        }

        e.Handled = true;
    }

    /// <summary>Ends the drag on release, cancel or capture loss (e.g. the flyout was dismissed mid-drag).</summary>
    /// <param name="sender">Root grid.</param>
    /// <param name="e">Pointer data.</param>
    private void Root_PointerEnded(object sender, PointerRoutedEventArgs e)
    {
        if (drag is not null && e.Pointer.PointerId == dragPointerId)
        {
            EndDrag();
        }
    }

    /// <summary>
    /// Ends the current drag, if any: releases the capture and gives the search box its focus back — a
    /// press on the list's empty space focused the list, and typing must keep filtering.
    /// </summary>
    private void EndDrag()
    {
        if (drag is null)
        {
            return;
        }

        // Clear the field first: releasing the capture raises PointerCaptureLost, which re-enters here.
        drag.End();
        drag = null;
        Root.ReleasePointerCaptures();
        if (IsOpen)
        {
            SearchBox.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>
    /// Whether a press on <paramref name="source"/> is on the flyout's background, which moves the
    /// window, rather than on something that reacts to it.
    /// </summary>
    /// <remarks>
    /// Walks from the pressed element up to <see cref="Root"/>. Any control on the way (buttons, the search
    /// box, filter pills, the tab arrows, cards, scroll bars) means "not background". Plain visuals — the title, icons,
    /// the paused chip, the footer, gaps, the list's empty space — are background. The filter tabs' strip is background
    /// only while every tab fits: once it can scroll, a drag there pulls the tabs sideways (any pointer: the mouse through
    /// ClipboardFlyout.TabStrip.cs, touch and pen natively), never the window. Touch and pen inside the list are not
    /// background either, because a finger drag there must keep scrolling the list. A source outside Root's tree
    /// (popups) is never background.
    /// </remarks>
    /// <param name="source">The element that received the press (<see cref="RoutedEventArgs.OriginalSource"/>).</param>
    /// <param name="device">Pointer type.</param>
    /// <returns><see langword="true"/> when a drag from here should move the window.</returns>
    private bool IsDragSurface(DependencyObject source, PointerDeviceType device)
    {
        for (DependencyObject? current = source; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, Root))
            {
                return true;
            }

            switch (current)
            {
                case ButtonBase or TextBox or AutoSuggestBox or PasswordBox or RichEditBox
                    or SelectorItem or SelectorBarItem or RangeBase or Thumb or ToggleSwitch:
                    return false;
                case ListViewBase when device != PointerDeviceType.Mouse:
                    return false;
                case ScrollViewer tabs when ReferenceEquals(tabs, TabsScroller) && IsTabStripScrollable:
                    return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Screen position of the pointer behind <paramref name="e"/>, independent of the window's own
    /// position (see <see cref="ScreenPointer"/> for why positions inside the moving window won't do).
    /// </summary>
    /// <param name="e">Pointer data.</param>
    /// <returns>The position in physical screen pixels, or <see langword="null"/> when Windows cannot say.</returns>
    private static ScreenPoint? PointerOnScreen(PointerRoutedEventArgs e) =>
        e.Pointer.PointerDeviceType == PointerDeviceType.Mouse
            ? ScreenPointer.Cursor()
            : ScreenPointer.TryGetPointer(e.Pointer.PointerId, out var point) ? point : null;

    /// <summary>Current DIP-to-pixel scale of the flyout's monitor (1.0 before the content is loaded).</summary>
    private double Scale => Root.XamlRoot?.RasterizationScale ?? 1.0;

    /// <summary>
    /// Click on a card pastes it (with Shift as plain text), or selects it: with Ctrl, and while cards are selected
    /// (<see cref="ClickCard"/>). A screen reader's invoke is a click too.
    /// </summary>
    /// <param name="sender">List.</param>
    /// <param name="e">Click data.</param>
    private void ItemsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ClipItemViewModel item)
        {
            ClickCard(item);
        }
    }

    /// <summary>Right-click opens the item menu.</summary>
    /// <param name="sender">List.</param>
    /// <param name="e">Tap data.</param>
    private void ItemsList_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is ClipItemViewModel item)
        {
            ItemsList.SelectedItem = item;
            ShowItemMenu(item, ItemsList, e.GetPosition(ItemsList));
            e.Handled = true;
        }
    }

    /// <summary>
    /// Starts thumbnail loading as cards are realized (virtualization-friendly lazy loading), and makes every row report
    /// the mouse coming over it (<see cref="WatchCardPointer"/>: hovering selects).
    /// </summary>
    /// <param name="sender">List.</param>
    /// <param name="args">Container data.</param>
    private void ItemsList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        // Also for a row on its way into the recycle queue: it is marked once, whichever call comes first.
        WatchCardPointer(args.ItemContainer);
        if (!args.InRecycleQueue && args.Item is ClipItemViewModel item)
        {
            item.EnsureThumbnail();

            // Cards are made in many places (every tab's loader); a row being shown is the one moment they all pass.
            MarkDraft(item);
            MarkSelected(args.ItemContainer, item);
        }
    }

    /// <summary>
    /// Filter pill changed: the list follows. A tab picked while the panel shows is also remembered for the next summon,
    /// and entered (<see cref="EnterTab"/>).
    /// </summary>
    /// <param name="sender">Selector bar.</param>
    /// <param name="args">Change data.</param>
    private void Filters_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (rearrangingTabs || restoringShownTab)
        {
            // The bar's items are being moved (ClipboardFlyout.TabArrangement.cs): a selection lost and found again on
            // the way is no change of tab, and the move selects the shown tab again itself. Likewise the strip going back
            // to the tab shown after a selection nobody asked for (ClipboardFlyout.TabChoice.cs).
            return;
        }

        if (sender.SelectedItem is { Tag: string tag } selected && Enum.TryParse<ClipFilter>(tag, out var filter))
        {
            // A change the panel, a click or UI Automation made stands; one WinUI made by itself while the panel shows —
            // its selection following the keyboard focus between tabs, before the focus guard refuses the move — is
            // undone, and the list never leaves the tab shown (ClipboardFlyout.TabChoice.cs; the owner's report of
            // 2026-11-27: "Unpinning while at All causes you to jump to another tab").
            var cause = ClassifyTabChange(selected);
            if (!TabChange.IsKept(cause))
            {
                UndoTabChange(selected);
                return;
            }

            if (cause == TabChangeCause.Automation)
            {
                NoteAutomationTabChange(selected);
            }

            ViewModel.Filter = filter;
            if (!IsOpen)
            {
                // Selected by a reset while nobody looks (or by the bar itself while it loads): no choice of the user's,
                // and nothing to catch up for — the summon enters its tab when it shows (ShowAt).
                return;
            }

            // A click, a key or a screen reader's select is the user's choice; a selection from code (the fallback when
            // the selected tab disappears) is not, and must not replace the tab the user wants to come back to.
            if (!selectingFilterFromCode)
            {
                RememberTab(filter);

                // A tab picked by a click is scrolled into view here: WinUI brings a clicked tab into view only when the click
                // gives it the focus, which the search box keeps since 2026-11-21 (ClipboardFlyout.SearchFocus.cs). A selection
                // from code reveals its tab itself (SelectFilter).
                RevealClickedTab();
            }

            EnterTab(filter);
        }
    }

    /// <summary>
    /// What entering a tab does besides showing its list: a rescan of Windows' Win+R list for the Run tab, a catch-up of
    /// the agent's archive for a prompt tab. Called for a tab picked while the panel shows, and for the tab a summon starts in.
    /// </summary>
    /// <param name="filter">The tab.</param>
    private void EnterTab(ClipFilter filter)
    {
        // Entering the Run tab rescans Windows' Win+R list: the live watch normally has every run already, and
        // this catches anything it could not see (a watch that failed to start, a list edited by hand).
        if (filter == ClipFilter.Run)
        {
            _ = RescanRunTabAsync();
        }

        // Entering a prompt tab catches its archive up: the poll may not have looked at a Codex thread just written.
        if (filter is ClipFilter.ClaudeCode or ClipFilter.Codex)
        {
            _ = CatchUpPromptTabAsync(filter == ClipFilter.Codex ? Core.Prompts.PromptAgent.Codex : Core.Prompts.PromptAgent.ClaudeCode);
        }
    }

    /// <summary>Pause/resume capture.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="e">Click data.</param>
    private void PauseButton_Click(object sender, RoutedEventArgs e)
    {
        var paused = !controller.Settings.Current.IsCapturePaused;
        ViewModel.IsPaused = controller.Settings.Update(s => s with { IsCapturePaused = paused }).IsCapturePaused;
    }

    /// <summary>Confirmed "clear history" (unpinned only).</summary>
    /// <param name="sender">Button.</param>
    /// <param name="e">Click data.</param>
    private void ConfirmClear_Click(object sender, RoutedEventArgs e)
    {
        ClearFlyout.Hide();
        _ = controller.History.ClearAsync(includePinned: false);
    }

    /// <summary>
    /// Opens settings and hides the flyout, also a pinned one: an always-on-top panel would cover Settings, and the pin
    /// comes back with the next summon.
    /// </summary>
    /// <param name="sender">Button.</param>
    /// <param name="e">Click data.</param>
    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        controller.ShowSettings();
    }

    /// <summary>
    /// Takes <paramref name="element"/>'s own context menu away until <paramref name="menu"/> closes, so a key
    /// that opened <paramref name="menu"/> cannot also open the element's menu over it.
    /// </summary>
    /// <param name="element">
    /// The element the key came from, whose <see cref="UIElement.ContextFlyout"/> would answer the key's
    /// context-menu request (the search box's text box and its Cut/Copy/Paste menu).
    /// </param>
    /// <param name="menu">The menu shown instead. Its <see cref="FlyoutBase.Closed"/> gives the element its menu back.</param>
    /// <remarks>
    /// Restores exactly what was there: a local value is set back, and a style-provided one (a text box's
    /// default menu comes from its style) comes back by clearing the local <see langword="null"/>.
    /// <see cref="FlyoutBase.Closed"/> also fires for a menu closed before it finished opening, so the element
    /// never stays without its menu. A right-click meanwhile is impossible: the open menu holds the input.
    /// </remarks>
    private static void MuteContextFlyoutUntilClosed(UIElement element, FlyoutBase menu)
    {
        if (element.ContextFlyout is not { } own)
        {
            return;
        }

        // Pattern test rather than comparing with DependencyProperty.UnsetValue, whose projected instance
        // need not be the one ReadLocalValue hands back.
        bool wasLocal = element.ReadLocalValue(UIElement.ContextFlyoutProperty) is FlyoutBase;
        element.ContextFlyout = null;
        menu.Closed += (_, _) =>
        {
            if (wasLocal)
            {
                element.ContextFlyout = own;
            }
            else
            {
                element.ClearValue(UIElement.ContextFlyoutProperty);
            }
        };
    }

    /// <summary>
    /// Tracks our own popups so their activation does not dismiss the flyout. While one shows, the keys of a panel without
    /// the keyboard are dropped, so the search box's drawn caret hides (ClipboardFlyout.SearchCaret.cs).
    /// </summary>
    /// <param name="sender">Popup.</param>
    /// <param name="e">Event data.</param>
    private void Popup_Opened(object? sender, object e)
    {
        openPopups++;
        QueueSearchCaretUpdate(restartBlink: false);
    }

    /// <summary>
    /// Tracks our own popups closing. The mouse may now lie over any row (a menu covers several): it selects none until it
    /// really moves again, so the card the menu belonged to stays the selected one. The last popup gone, the panel looks
    /// whether the user went elsewhere meanwhile (ClipboardFlyout.Leaving.cs).
    /// </summary>
    /// <param name="sender">Popup.</param>
    /// <param name="e">Event data.</param>
    private void Popup_Closed(object? sender, object e)
    {
        openPopups = Math.Max(0, openPopups - 1);

        // Typing reaches the search again once the last such popup is gone: its drawn caret comes back
        // (ClipboardFlyout.SearchCaret.cs).
        QueueSearchCaretUpdate(restartBlink: false);

        // A popup going away is not a move of the mouse, but WinUI reports "pointer entered" to the row it uncovers. A mouse
        // that left the list meanwhile told nobody (ClipboardFlyout.HeldCard.cs).
        SuspendPointerSelection();
        LetGoIfMouseLeft();

        // A viewer that stays open keeps the keyboard (FocusOpenViewer's remarks); otherwise it goes back to the search —
        // only while the panel shows and is in front: a menu also closes by itself when the user goes to another window.
        GiveKeyboardBackAfterPopup();

        // A deactivation while this popup showed may have been looked at while Windows named no foreground window yet;
        // the popup closing asks again, so the panel does not stay behind on top of the window the user went to. Not for a
        // pinned panel, which stays up while the user is elsewhere (ClipboardFlyout.KeepOpen.cs).
        if (openPopups == 0 && !StaysOpen)
        {
            ConcealIfUserLeft("a popup showed (asked again as the last one closed)");
        }
    }

    /// <summary>Shows the per-item context menu.</summary>
    /// <param name="item">The card.</param>
    /// <param name="target">Placement target.</param>
    /// <param name="position">Position relative to <paramref name="target"/>.</param>
    /// <param name="leading">
    /// Items shown above the card's own, or <see langword="null"/>: the text peek and the text viewer put Copy and Select
    /// all for their selection there (ClipboardFlyout.TextPreview.cs).
    /// </param>
    /// <returns>The menu, already opening (for callers that must act when it closes).</returns>
    private MenuFlyout ShowItemMenu(ClipItemViewModel item, FrameworkElement target, global::Windows.Foundation.Point position, IReadOnlyList<MenuFlyoutItemBase>? leading = null)
    {
        // One of several selected cards: the menu is for all of them. Not in a viewer (it has leading items), which shows one card.
        if (leading is null && cardSelection.Count > 1 && cardSelection.Contains(item.Key))
        {
            return ShowSelectionMenu(target, position);
        }

        if (item.Pick is { } pick)
        {
            return ShowPickMenu(item, pick, target, position);
        }

        if (item.Command is not null)
        {
            return ShowCommandMenu(item, target, position, leading);
        }

        if (item.Prompt is not null)
        {
            return ShowPromptMenu(item, target, position, leading);
        }

        var menu = new MenuFlyout();
        AddLeadingItems(menu, leading);
        menu.Items.Add(MenuItem(UiText.Translate("Paste"), "\uE77F", "Enter", () => _ = PasteItemAsync(item, plainText: false)));
        if (item.Entry.HasRichFormats || item.Kind == ClipKind.Files)
        {
            menu.Items.Add(MenuItem(item.Kind == ClipKind.Files ? UiText.Translate("Paste paths as text") : UiText.Translate("Paste as plain text"), "\uE8D2", "Shift+Enter",
                () => _ = PasteItemAsync(item, plainText: true)));
        }

        menu.Items.Add(MenuItem(UiText.Translate("Copy only"), "\uE8C8", null, () => _ = PasteItemAsync(item, plainText: false, paste: false)));
        AddSelectItem(menu, item, leading);
        AddViewItem(menu, item);
        AddTitleItem(menu, item);
        AddEditItem(menu, item);
        menu.Items.Add(MenuItem(item.IsPinned ? UiText.Translate("Unpin") : UiText.Translate("Pin"), item.IsPinned ? "\uE77A" : "\uE718", "Ctrl+P",
            () => _ = TogglePinAsync(item)));

        if (item.Kind == ClipKind.Link && LinkDetector.TryGetLink(item.Preview, out var uri))
        {
            menu.Items.Add(MenuItem(UiText.Translate("Open link"), "\uE8A7", null, () => { Dismiss(false); _ = Launcher.LaunchUriAsync(uri!); }));
        }
        else if (item.Kind == ClipKind.Files)
        {
            menu.Items.Add(MenuItem(UiText.Translate("Show in Explorer"), "\uE8B7", null, () => { Dismiss(false); _ = RevealFilesAsync(item); }));
            if (controller.IsEverythingTabAvailable)
            {
                // Where is that file now? Everything finds it even when it moved since it was copied.
                menu.Items.Add(MenuItem(UiText.Translate("Show in Everything"), "\uE721", null, () => _ = ShowStoredInEverythingAsync(item)));
            }
        }

        // A picture: its file's line and actions while the file is on disk, and "Save to temp and" (ClipboardFlyout.ImageFiles.cs).
        AddImageFileItems(menu, item);

        // Only commands run with Win+R before: running arbitrary copied text is one mistaken click from harm.
        if (item.Pick is null && item.Entry.HasRunHistory)
        {
            menu.Items.Add(MenuItem(UiText.Translate("Run"), RunGlyph, "Ctrl+Enter", () => _ = RunItemAsync(item, asAdministrator: false)));
            var runAsAdministrator = MenuItem(UiText.Translate("Run as administrator"), RunAsAdministratorGlyph, "Ctrl+Shift+Enter", () => _ = RunItemAsync(item, asAdministrator: true));
            menu.Items.Add(runAsAdministrator);
            _ = GrayOutWithoutAdministratorModeAsync(item, runAsAdministrator);
        }

        menu.Items.Add(new MenuFlyoutSeparator());

        // In a group view the most likely wish is "not in here anymore": one click, no submenu. In a merged view the
        // card stays while any group shown still holds it, so the one item takes it out of every shown group it is in
        // ("Remove from Work and Home"); the Groups submenu below still takes it out of one at a time.
        var viewed = ViewModel.SelectedGroups.Where(g => item.IsInGroup(g.Id)).ToList();
        if (viewed.Count > 0)
        {
            menu.Items.Add(MenuItem(UiText.Format($"Remove from {GroupViewText.AllOf(viewed)}"), "\uE738", null, () => _ = RemoveFromGroupsAsync(item, viewed)));
        }

        menu.Items.Add(BuildGroupsSubMenu(item));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MenuItem(UiText.Translate("Delete"), "\uE74D", "Del", () => DeleteItem(item)));

        // Queued like the group menu's follow-ups: the confirmation opens after this menu has closed.
        menu.Items.Add(MenuItem(UiText.Translate("Forget forever…"), "\uE733", null, () => DispatcherQueue.TryEnqueueGuarded(() => ShowForgetFlyout(item))));

        menu.Opened += Popup_Opened;
        menu.Closed += Popup_Closed;
        menu.ShowAt(target, new FlyoutShowOptions { Position = position });
        return menu;
    }

    /// <summary>
    /// Grays out a card menu's "Run as administrator" when Windows has no administrator mode for the card's command — a
    /// picture, a document, a folder, a link — the way Explorer's own menu offers the item only for programs (the owner's
    /// choice, 2026-11-21: "Gray out the run as admin when we can't"; CLAUDE.md §2.17).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The item opens enabled and is grayed once the controller has read the command and asked Windows off the UI thread
    /// (milliseconds: one store read and a few registry reads, during the menu's opening animation). Enabled is the safe
    /// start: programs and names Windows looks up when they run keep it, and a click before the answer still does the
    /// right thing — a run asked as administrator opens a target without one normally (RunCommandLauncher.Run), as
    /// Ctrl+Shift+Enter does on a grayed card.
    /// </para>
    /// <para>
    /// A menu that closed meanwhile is graying an item nobody sees: harmless. Never throws (the controller's question logs
    /// its own failures and answers "only running tells", which keeps the item enabled).
    /// </para>
    /// </remarks>
    /// <param name="item">The card, with <see cref="ClipEntry.HasRunHistory"/>.</param>
    /// <param name="runAsAdministrator">Its menu's "Run as administrator" item.</param>
    /// <returns>A task completing once the item is settled.</returns>
    private async Task GrayOutWithoutAdministratorModeAsync(ClipItemViewModel item, MenuFlyoutItem runAsAdministrator)
    {
        // The continuation comes back on the UI thread (this window's dispatcher), where the item may be changed.
        if (await controller.CanRunAsAdministratorAsync(item.Entry) == false)
        {
            runAsAdministrator.IsEnabled = false;
        }
    }

    /// <summary>
    /// Puts items above a card menu's own (the text peek's and viewer's Copy and Select all), when there are any.
    /// </summary>
    /// <param name="menu">The card menu, still empty.</param>
    /// <param name="leading">The items, or <see langword="null"/>.</param>
    private static void AddLeadingItems(MenuFlyout menu, IReadOnlyList<MenuFlyoutItemBase>? leading)
    {
        foreach (var item in leading ?? [])
        {
            menu.Items.Add(item);
        }
    }

    /// <summary>
    /// Adds View (F3) to a card menu: the image viewer for a picture, the text viewer for a card with text
    /// (ClipboardFlyout.TextPreview.cs) — for every card, also one the card already shows whole (the owner's choice,
    /// 2026-11-13). Queued, so the viewer opens after the menu has closed.
    /// </summary>
    /// <param name="menu">The card menu.</param>
    /// <param name="item">The card.</param>
    private void AddViewItem(MenuFlyout menu, ClipItemViewModel item)
    {
        if (item.Kind == ClipKind.Image || item.CanViewText)
        {
            menu.Items.Add(MenuItem(UiText.Translate("View"), ViewGlyph, "F3", () => DispatcherQueue.TryEnqueueGuarded(() => ViewCard(item))));
        }
    }

    /// <summary>Builds a menu item with glyph and accelerator hint.</summary>
    /// <param name="text">Label.</param>
    /// <param name="glyph">Fluent glyph.</param>
    /// <param name="accelerator">Displayed shortcut text (handled by the key model, not the menu).</param>
    /// <param name="action">Click action.</param>
    /// <returns>The item.</returns>
    private static MenuFlyoutItem MenuItem(string text, string glyph, string? accelerator, Action action)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        if (accelerator is not null)
        {
            item.KeyboardAcceleratorTextOverride = accelerator;
        }

        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>
    /// Deletes an item, keeping the selection on its neighbor. A file opened in Everything is hidden instead (until
    /// it is opened there again): it is not in the history, and nothing in Everything is ever changed. An archived prompt
    /// is deleted from the prompt archive until it is sent again (the agent's own history is never changed).
    /// </summary>
    /// <param name="item">The card.</param>
    private void DeleteItem(ClipItemViewModel item)
    {
        int index = ViewModel.Items.IndexOf(item);
        if (index >= 0 && ViewModel.Items.Count > 1)
        {
            var held = HeldNow();
            SelectIndex(Math.Min(index + 1, ViewModel.Items.Count - 1) == index ? index - 1 : index + 1);
            HoldNeighborOf(held, item);
        }

        if (!item.Chosen.IsStored)
        {
            // No history event announces that a pick or a command is hidden, or a prompt deleted: take the card out here, then
            // store it.
            RemoveLiveCard(item);
        }

        if (DeleteApartFromHistory(item.Chosen))
        {
            _ = controller.History.DeleteAsync(item.Id);
        }
    }

    /// <summary>
    /// Everything deleting a card does but take its entry out of the history: a live card is hidden or leaves the prompt archive,
    /// and an entry deleted in a tab that lists something live takes its twin there along. Shared by Delete on one card and on
    /// several selected ones (ClipboardFlyout.SelectionActions.cs).
    /// </summary>
    /// <remarks>
    /// The tab shown now decides about a twin: deleted in All, a kept command leaves the history and its shell tab lists the live
    /// one again. The caller takes a live card out of the list itself.
    /// </remarks>
    /// <param name="card">The card.</param>
    /// <returns>
    /// Whether an entry is left that the caller must delete in the history; <see langword="false"/> for a live card, and when this
    /// already sees to it.
    /// </returns>
    private bool DeleteApartFromHistory(ChosenCard card)
    {
        if (card.Pick is { } pick)
        {
            _ = controller.HidePickAsync(pick);
            return false;
        }

        if (card.Command is { } command)
        {
            // Like a pick: the shell's history is never changed, so Delete hides the command until it is typed again.
            _ = controller.HideCommandAsync(command.Shell, command.ContentHash, command.Count);
            return false;
        }

        if (ViewModel.IsShellView && ViewModel.FindLiveCommand(card.Entry.ContentHash) is { } live)
        {
            // A kept command deleted in its tab: hide the live one too, or it would take the card's place next time.
            _ = controller.HideCommandAsync(live.Shell, live.ContentHash, live.Count);
        }

        if (card.Prompt is { } prompt)
        {
            // An archived prompt: BetterClipboard's own archive, so Delete really deletes (every send of the text, until it
            // is sent again); the agent's history is never changed.
            _ = controller.DeletePromptAsync(prompt.Agent, prompt.TextHash);
            return false;
        }

        if (ViewModel.IsKeptPrompt(card))
        {
            // A kept prompt deleted in its tab: its archived sends go too, or they would take the card's place next time.
            _ = controller.DeletePromptAsync(ViewModel.CurrentAgent, card.Entry.ContentHash);
        }

        if (ViewModel.IsEverythingView && card.Entry.Kind == ClipKind.Files)
        {
            _ = DeleteFromEverythingTabAsync(card.Entry.Id);
            return false;
        }

        return true;
    }

    /// <summary>
    /// Deletes a stored file from the Everything tab, and hides that file's pick too when Everything lists it as
    /// opened: Delete there means "not in this tab", and the pick would otherwise take the deleted card's place at the
    /// next load. The hide lasts until the file is opened in Everything again, like a pick's own Delete.
    /// </summary>
    /// <param name="id">The stored entry (a file list).</param>
    /// <returns>A task completing when deleted; failures are logged, never thrown (fire-and-forget safe).</returns>
    private async Task DeleteFromEverythingTabAsync(long id)
    {
        try
        {
            // Read before deleting: the formats go with the entry. Only a single file can be one pick.
            var drop = (await controller.History.GetFormatsAsync(id)).FirstOrDefault(f => f.Name == ClipFormatNames.HDrop);
            if (drop is not null && DropFilesCodec.Decode(drop.Data) is [var path])
            {
                // No opening date is known for a stored copy: the hide counts from now.
                await controller.HidePickAsync(new EverythingPick(path, false, null, null, 1, null));
            }

            await controller.History.DeleteAsync(id);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Deleting entry {id} from the Everything tab failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Confirms "Forget forever" for one card. Worth a click: unlike Delete, the effect outlives the item —
    /// its content is never recorded again, from any app — and only Settings can undo that.
    /// </summary>
    /// <param name="item">The card.</param>
    private void ShowForgetFlyout(ClipItemViewModel item)
    {
        // At the card when it is on screen; a right-click passed the whole list as the menu's target.
        FrameworkElement anchor = ItemsList.ContainerFromItem(item) as FrameworkElement ?? ItemsList;
        var forget = new Button
        {
            Content = UiText.Translate("Forget forever"),
            HorizontalAlignment = HorizontalAlignment.Right,
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
        };
        var panel = new StackPanel { MaxWidth = 280, Spacing = 12 };
        panel.Children.Add(new TextBlock
        {
            Text = UiText.Translate("Forget this forever?"),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock
        {
            Text = item.Pick is not null
                ? UiText.Translate("It leaves this tab, and BetterClipboard never records this file again, whichever app copies it. ") +
                  UiText.Translate("Everything itself is not changed. To allow it again, use Settings › Forgotten forever.")
                : item.Command is not null
                ? UiText.Translate("It leaves this tab, and BetterClipboard never records this command again, whichever app copies it. ") +
                  UiText.Translate("The shell's own history is not changed. To allow it again, use Settings › Forgotten forever.")
                : item.Prompt is not null
                ? UiText.Translate("It leaves this tab and the prompt archive, and BetterClipboard never records or archives this text again, ") +
                  UiText.Translate("whichever app copies it. The agent's own history is not changed. To allow it again, use Settings › Forgotten forever.")
                : UiText.Translate("It is deleted now, and BetterClipboard never records it again, whichever app copies it. ") +
                  UiText.Translate("Line endings and spaces around it don't matter. To allow it again, use Settings › Forgotten forever."),
            Opacity = 0.8,
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(forget);

        var flyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.Bottom };
        forget.Click += (_, _) =>
        {
            flyout.Hide();
            _ = ForgetItemAsync(item);
        };
        flyout.Opened += Popup_Opened;
        flyout.Closed += Popup_Closed;
        flyout.ShowAt(anchor);
    }

    /// <summary>
    /// Forgets a card forever (it and its look-alikes disappear through the history's Removed events), keeping
    /// the selection on a neighbor like <see cref="DeleteItem"/>.
    /// </summary>
    /// <param name="item">The card.</param>
    /// <returns>A task completing when stored (failures logged: the card then simply stays).</returns>
    private async Task ForgetItemAsync(ClipItemViewModel item)
    {
        int index = ViewModel.Items.IndexOf(item);
        if (index >= 0 && ViewModel.Items.Count > 1)
        {
            var held = HeldNow();
            SelectIndex(Math.Min(index + 1, ViewModel.Items.Count - 1) == index ? index - 1 : index + 1);
            HoldNeighborOf(held, item);
        }

        if (item.Pick is { } pick)
        {
            // A stored copy goes through the Removed events; the pick card itself has none.
            RemoveLiveCard(item);
            await controller.ForgetPickAsync(pick);
            return;
        }

        if (item.Command is { } command)
        {
            // Same for a shell command: its stored copies (if any) leave through the Removed events.
            RemoveLiveCard(item);
            await controller.ForgetCommandAsync(command);
            return;
        }

        if (item.Prompt is { } prompt)
        {
            // An archived prompt: the store deletes its archived sends with the text; stored copies leave through Removed.
            RemoveLiveCard(item);
            await controller.ForgetPromptAsync(prompt);
            return;
        }

        try
        {
            await controller.History.ForgetAsync(item.Id);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Forgetting entry {item.Id} failed: {ex.Message}");
        }
    }

    /// <summary>Opens Explorer with the first file of a file-list entry selected.</summary>
    /// <param name="item">The card.</param>
    /// <returns>A task completing once Explorer's start was queued (<see cref="RevealPath"/>).</returns>
    private async Task RevealFilesAsync(ClipItemViewModel item)
    {
        var formats = await controller.History.GetFormatsAsync(item.Id);
        var drop = formats.FirstOrDefault(f => f.Name == ClipFormatNames.HDrop);
        var first = drop is null ? null : DropFilesCodec.Decode(drop.Data).FirstOrDefault();
        if (first is not null)
        {
            RevealPath(first);
        }
    }

    /// <summary>Opens Explorer with one path selected.</summary>
    /// <param name="path">A file or folder path.</param>
    /// <remarks>
    /// Started from a thread-pool thread and not awaited: a start through the shell runs Windows' own message loop, which
    /// must not run inside the menu's click on the UI thread, where WinUI could re-enter while the menu closes (CLAUDE.md
    /// §4). A failure is logged without the path.
    /// </remarks>
    private static void RevealPath(string path)
    {
        _ = Task.Run(() =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Showing a file in Explorer failed: {DescribeStartFailure(ex)}");
            }
        });
    }

    /// <summary>
    /// Opens a file or folder with its default program (a pick's "Open", what double-clicking it in Everything did).
    /// Failures (gone, no association) are logged without the path.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <remarks>
    /// Started from a thread-pool thread and not awaited, for the reason <see cref="RevealPath"/> gives: a packaged app
    /// (Photos, say) is activated by the shell with just such a message loop, which ended the app inside a click in
    /// CLAUDE.md §2.49.
    /// </remarks>
    private static void OpenPath(string path)
    {
        _ = Task.Run(() =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Opening a file from the Everything tab failed: {DescribeStartFailure(ex)}");
            }
        });
    }

    /// <summary>
    /// Words a failed start of a path for the log without the path: Windows' own reason for a
    /// <see cref="System.ComponentModel.Win32Exception"/> or an <see cref="InvalidOperationException"/> ("The system
    /// cannot find the file specified."), else only the kind of failure, since some exceptions' messages name the file.
    /// </summary>
    /// <param name="ex">The failure.</param>
    /// <returns>A content-free description.</returns>
    private static string DescribeStartFailure(Exception ex) =>
        ex is System.ComponentModel.Win32Exception or InvalidOperationException ? ex.Message : ex.GetType().Name;

    /// <summary>Shows the first file of a stored file list in Everything (it may have moved since it was copied).</summary>
    /// <param name="item">A Files card.</param>
    /// <returns>A task completing when Everything was asked.</returns>
    private async Task ShowStoredInEverythingAsync(ClipItemViewModel item)
    {
        var formats = await controller.History.GetFormatsAsync(item.Id);
        var drop = formats.FirstOrDefault(f => f.Name == ClipFormatNames.HDrop);
        if ((drop is null ? null : DropFilesCodec.Decode(drop.Data).FirstOrDefault()) is { } first)
        {
            await controller.ShowInEverythingAsync(first);
        }
    }

    /// <summary>
    /// Enter: pastes the selected card — the best match of what was typed — or, with Ctrl on a Win+R command, runs it
    /// (Ctrl+Shift: as administrator). While several cards are selected it pastes those, whatever the search shows
    /// (ClipboardFlyout.Selection.cs).
    /// </summary>
    /// <remarks>
    /// The search waits for its debounce first (<see cref="FlyoutViewModel.SettleSearchAsync"/>): typed and Enter at once
    /// used to paste the card selected before the search ran (QA pass 2026-10-09: "delta" + Enter pasted the newest item).
    /// After the wait the armed match is selected — the first one, or the first below the pinned matches while pins are
    /// listed first (<see cref="ArmCard"/>) — unless the user moved the selection meanwhile. A second Enter while this
    /// waits is ignored, so one keystroke never pastes twice.
    /// <para>
    /// Every way it ends without pasting is logged, content-free: an Enter ignored as a repeat (once per paste), the panel
    /// put away while the search settled, no card to paste. Since 2026-11-18: one lost paste in the 0.2.12 QA left no line
    /// and could not be explained (CLAUDE.md §6).
    /// </para>
    /// </remarks>
    /// <param name="ctrl">Ctrl was held (run a Win+R command).</param>
    /// <param name="shift">Shift was held (paste as plain text, or run as administrator).</param>
    /// <param name="pressedAt">
    /// The <see cref="Stopwatch.GetTimestamp"/> at which the Enter arrived: the paste's timeline starts there (its log line
    /// says how long the paste took from the key, AppController.Paste.cs).
    /// </param>
    /// <returns>A task completing when the paste or run started; failures are logged, never thrown.</returns>
    private async Task PasteBestMatchAsync(bool ctrl, bool shift, long pressedAt)
    {
        // Each way an Enter ends without pasting says so in the log, content-free (CLAUDE.md §6: one lost paste in the 0.2.12
        // QA left no line, so it could not be explained afterwards).
        if (enterPending)
        {
            if (!enterIgnoredLogged)
            {
                enterIgnoredLogged = true;
                AppLog.Info("Enter ignored: the previous Enter's paste is still under way.");
            }

            return;
        }

        enterPending = true;
        enterIgnoredLogged = false;
        int serial = ++enterSerial;
        try
        {
            var timeline = new PasteTimeline(pressedAt);

            // Cards the user selected win over the best match of what was typed (CLAUDE.md §2.94): then there is no search to wait
            // for, unless a key that selects one waits for its results itself ("type, Ctrl+Space, Enter").
            if (cardSelection.IsEmpty || movesForSearch.HasMoves)
            {
                await ViewModel.SettleSearchAsync();
                timeline.Mark("search");
                if (!IsOpen)
                {
                    // Dismissed while the search ran: nothing is pasted behind the user's back.
                    AppLog.Info("Not pasted: the panel was put away while its search was settling.");
                    return;
                }
            }

            if (!cardSelection.IsEmpty)
            {
                // Under the same guard as any Enter: held down, it repeats after they were let go, and would paste the current
                // card right behind them.
                await PasteSelectedCardsAsync(plainText: shift, paste: true, timeline);
                return;
            }

            // Fall back to the card a load arms if the selection was lost (e.g. mid-reload): the same card the list would
            // show selected, never a pin above the newest copy.
            int armed = ArmedIndex();
            if ((Selected ?? (armed >= 0 ? ViewModel.Items[armed] : null)) is not { } toPaste)
            {
                AppLog.Info("Not pasted: no card was selected and the list armed none (it was empty).");
            }
            else
            {
                // Ctrl+Enter on a Win+R command runs it like the Run dialog (Ctrl+Shift+Enter as administrator);
                // on any other card it pastes, as it always did.
                if (ctrl && toPaste.Pick is null && toPaste.Entry.HasRunHistory)
                {
                    // The program's window must be able to come to the front (TakeKeyboardBeforeLaunchAsync says why only
                    // the keys need this). A no-op when the panel already has the keyboard.
                    await TakeKeyboardBeforeLaunchAsync(shift ? "Ctrl+Shift+Enter runs a Win+R command" : "Ctrl+Enter runs a Win+R command");
                    if (!IsOpen)
                    {
                        // Only beside Start or Search, whose closing is awaited: the shortcut pressed again meanwhile.
                        AppLog.Info("Not run: the panel was put away while Start or Search closed before the run.");
                    }
                    else
                    {
                        await RunItemAsync(toPaste, asAdministrator: shift);
                    }
                }
                else
                {
                    await PasteItemAsync(toPaste, plainText: shift, timeline);
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Pasting the selected card failed.", ex);
        }
        finally
        {
            // A summon since then cleared the guard for its own use, and may have set it again for its own Enter.
            if (enterSerial == serial)
            {
                enterPending = false;
            }
        }
    }

    /// <summary>
    /// Pastes (or only copies) a card: a stored entry is replayed; a file opened in Everything pastes the file (or its
    /// path) and is recorded like a copy; a shell tab's live command, or a prompt tab's archived prompt, pastes its text
    /// (plain either way) and is recorded too.
    /// </summary>
    /// <param name="item">The card.</param>
    /// <param name="plainText">Plain text / the path as text.</param>
    /// <param name="timeline">
    /// The paste's timeline, started at the key that asked for it (Enter); <see langword="null"/> starts one now (a click, a
    /// menu, Ctrl+1..9).
    /// </param>
    /// <param name="paste">Inject Ctrl+V (otherwise only copy).</param>
    /// <returns>A task completing when done (failures are logged by the controller).</returns>
    private Task PasteItemAsync(ClipItemViewModel item, bool plainText, PasteTimeline? timeline = null, bool paste = true) =>
        item.Pick is { } pick ? controller.PastePickAsync(pick, plainText, paste, timeline)
        : item.Command is { } command ? controller.PasteCommandAsync(command, paste, timeline)
        : item.Prompt is { } prompt ? controller.PastePromptAsync(prompt, paste, timeline)
        : controller.PasteAsync(item.Entry, plainText, paste, timeline);

    /// <summary>
    /// Ctrl+P / "Pin": toggles a stored entry's pin; a file opened in Everything, a shell tab's live command or a prompt
    /// tab's archived prompt is kept in the history as a pinned entry, which then replaces it in the tab.
    /// </summary>
    /// <param name="item">The card.</param>
    /// <returns>A task completing when stored.</returns>
    private Task TogglePinAsync(ClipItemViewModel item) =>
        item.Pick is { } pick ? controller.KeepPickAsync(pick, pin: true)
        : item.Command is { } command ? controller.KeepCommandAsync(command, pin: true)
        : item.Prompt is { } prompt ? controller.KeepPromptAsync(prompt, pin: true)
        : controller.History.SetPinnedAsync(item.Id, !item.IsPinned);

    /// <summary>Keeps a file opened in Everything and adds it to a group (the Groups submenu and drops of a pick).</summary>
    /// <param name="pick">The pick.</param>
    /// <param name="group">The group.</param>
    /// <returns>A task completing when stored (nothing happens when keeping was refused: paused, ignored, forgotten).</returns>
    private async Task KeepAndAddToGroupAsync(EverythingPick pick, ClipGroup group)
    {
        if (await controller.KeepPickAsync(pick, pin: false) is { } entry)
        {
            await AddToGroupAsync([entry.Id], group);
        }
    }

    /// <summary>
    /// The menu of a file opened in Everything: paste it or its path, keep it, open it, show it in Explorer or in
    /// Everything, add it to a group, hide it, or forget it forever.
    /// </summary>
    /// <param name="item">The card.</param>
    /// <param name="pick">Its pick.</param>
    /// <param name="target">Placement target.</param>
    /// <param name="position">Position relative to <paramref name="target"/>.</param>
    /// <returns>The menu, already opening.</returns>
    private MenuFlyout ShowPickMenu(ClipItemViewModel item, EverythingPick pick, FrameworkElement target, global::Windows.Foundation.Point position)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(MenuItem(pick.IsFolder ? UiText.Translate("Paste the folder") : UiText.Translate("Paste the file"), "\uE77F", "Enter", () => _ = PasteItemAsync(item, plainText: false)));
        menu.Items.Add(MenuItem(UiText.Translate("Paste the path as text"), "\uE8D2", "Shift+Enter", () => _ = PasteItemAsync(item, plainText: true)));
        menu.Items.Add(MenuItem(UiText.Translate("Copy only"), "\uE8C8", null, () => _ = PasteItemAsync(item, plainText: false, paste: false)));
        AddSelectItem(menu, item);

        // Its path, edited, becomes a file card of its own: nothing in Everything changes (ClipboardFlyout.Edit.cs).
        AddTitleItem(menu, item);
        AddEditItem(menu, item);
        menu.Items.Add(MenuItem(UiText.Translate("Pin (keep in history)"), "\uE718", "Ctrl+P", () => _ = TogglePinAsync(item)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MenuItem(UiText.Translate("Open"), "\uE8E5", null, () => { Dismiss(false); OpenPath(pick.FullPath); }));
        menu.Items.Add(MenuItem(UiText.Translate("Show in Explorer"), "\uE8B7", null, () => { Dismiss(false); RevealPath(pick.FullPath); }));
        menu.Items.Add(MenuItem(UiText.Translate("Show in Everything"), "\uE721", null, () => _ = controller.ShowInEverythingAsync(pick.FullPath)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(BuildGroupsSubMenu(item));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MenuItem(UiText.Translate("Hide until opened again"), "\uED1A", "Del", () => DeleteItem(item)));
        menu.Items.Add(MenuItem(UiText.Translate("Forget forever…"), "\uE733", null, () => DispatcherQueue.TryEnqueueGuarded(() => ShowForgetFlyout(item))));
        menu.Opened += Popup_Opened;
        menu.Closed += Popup_Closed;
        menu.ShowAt(target, new FlyoutShowOptions { Position = position });
        return menu;
    }

    /// <summary>"Start Everything" in the empty Everything tab: starts it in the background; the tab reloads when it is up.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="e">Click data.</param>
    /// <remarks>
    /// The start runs on a thread-pool thread (<see cref="AppController.StartEverythingAsync"/> says why); the tab's
    /// words change once it was started. A second click meanwhile starts nothing new: Everything runs once per instance.
    /// </remarks>
    private async void StartEverythingButton_Click(object sender, RoutedEventArgs e)
    {
        if (await controller.StartEverythingAsync())
        {
            ViewModel.ShowStartEverything = false;
            ViewModel.EmptyTitle = UiText.Translate("Starting Everything…");
            ViewModel.EmptyMessage = UiText.Translate("The files you open in it show up here as soon as it is ready.");
        }

        SearchBox.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// Everything started, stopped, finished loading, or the tab was switched (UI thread): show or hide the tab (the tab
    /// strip scrolls when the tabs no longer fit), and reload the tab when it is showing.
    /// </summary>
    /// <param name="sender">Controller.</param>
    /// <param name="e">Unused.</param>
    private void OnEverythingStatusChanged(object? sender, EventArgs e)
    {
        UpdateEverythingTab();
        if (IsOpen && ViewModel.IsEverythingView)
        {
            _ = ViewModel.ReloadAsync();
        }

        // The tab the user last chose may just have come (back): the hidden panel is prepared for it.
        ReturnToRememberedTabWhileConcealed();
    }

    /// <summary>
    /// Shows the Everything tab only while the setting is on and Everything is installed or running, and the user did not
    /// hide the tab (ClipboardFlyout.TabArrangement.cs). If it disappears while selected, falls back to "All" so the list
    /// never stays filtered by an invisible tab.
    /// </summary>
    private void UpdateEverythingTab()
    {
        bool available = controller.IsEverythingTabAvailable && !IsTabHidden(ClipFilter.Everything);
        EverythingFilter.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        if (!available && ViewModel.Filter == ClipFilter.Everything)
        {
            SelectFilter(ClipFilter.All);
        }
    }

    /// <summary>The selected card, if any.</summary>
    private ClipItemViewModel? Selected => ItemsList.SelectedItem as ClipItemViewModel;

    /// <summary>Selects a row and scrolls it into view.</summary>
    /// <param name="index">Row index.</param>
    private void SelectIndex(int index)
    {
        if (index < 0 || index >= ViewModel.Items.Count)
        {
            return;
        }

        ItemsList.SelectedIndex = index;
        ItemsList.ScrollIntoView(ViewModel.Items[index]);
    }

    /// <summary>
    /// The "Groups" submenu of a card: one toggle per group (checked = the card is in it), so a card can join
    /// or leave any group without dragging — the keyboard and screen-reader route.
    /// </summary>
    /// <param name="item">The card.</param>
    /// <returns>The submenu.</returns>
    private MenuFlyoutSubItem BuildGroupsSubMenu(ClipItemViewModel item)
    {
        var submenu = new MenuFlyoutSubItem { Text = UiText.Translate("Groups"), Icon = new FontIcon { Glyph = "\uE8EC" } };
        if (ViewModel.Groups.Count == 0)
        {
            submenu.Items.Add(new MenuFlyoutItem { Text = UiText.Translate("No groups yet: open the groups column (Ctrl+G) and press +"), IsEnabled = false });
            return submenu;
        }

        foreach (var group in ViewModel.Groups)
        {
            var toggle = new ToggleMenuFlyoutItem { Text = group.Name, IsChecked = item.IsInGroup(group.Id), Icon = new FontIcon { Glyph = group.Glyph } };

            // IsChecked has already flipped when Click arrives: it is the requested state. A file opened in
            // Everything is in no group yet: checking one keeps it in the history first.
            toggle.Click += (_, _) => _ = item.Pick is { } pick ? KeepAndAddToGroupAsync(pick, group)
                : item.Command is { } command ? KeepCommandAndAddToGroupAsync(command, group)
                : item.Prompt is { } prompt ? KeepPromptAndAddToGroupAsync(prompt, group)
                : toggle.IsChecked ? AddToGroupAsync([item.Id], group) : RemoveFromGroupAsync(item, group);
            submenu.Items.Add(toggle);
        }

        return submenu;
    }

    /// <summary>Groups were created, renamed, re-iconed, deleted or changed membership (UI thread): reload the column.</summary>
    /// <param name="sender">Controller.</param>
    /// <param name="e">Unused.</param>
    private void OnGroupsChanged(object? sender, EventArgs e) => _ = ViewModel.LoadGroupsAsync();

    /// <summary>The bookmark button: open or close the groups column.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="e">Click data.</param>
    private void GroupsToggle_Click(object sender, RoutedEventArgs e) => SetGroupsPane(!groupsPaneOpen);

    /// <summary>The logo (the column's top icon): back to the regular view, whichever groups were shown.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="e">Click data.</param>
    private void LogoButton_Click(object sender, RoutedEventArgs e)
    {
        // The mouse took over: a walk of the arrow keys through the column ends (also when the regular view was shown
        // already, where the selection does not change and no change event would end it).
        LeaveGroupsNavigation();
        ViewModel.ShowAllHistory();
        SearchBox.Focus(FocusState.Programmatic);
    }

    /// <summary>"+" at the bottom of the column: pick an icon for a new group.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="e">Click data.</param>
    private void AddGroupButton_Click(object sender, RoutedEventArgs e) => ShowIconPicker(AddGroupButton, existing: null);

    /// <summary>
    /// Opens or closes the groups column: layout, window size (the window grows or shrinks on its left
    /// side), the header slide, and the remembered setting. Closing it also leaves a group view — a view
    /// whose group icon is hidden would be a trap.
    /// </summary>
    /// <param name="open">Desired state.</param>
    private void SetGroupsPane(bool open)
    {
        if (open == groupsPaneOpen)
        {
            return;
        }

        groupsPaneOpen = open;
        AppLog.Info(open ? "Groups column opened." : "Groups column closed.");
        controller.Settings.Update(s => s with { ShowGroupsPane = open });
        if (!open)
        {
            // The arrow keys cannot walk a column that is not there: Up and Down are the rows' again.
            LeaveGroupsNavigation();
        }

        if (!open && ViewModel.IsGroupView)
        {
            ViewModel.ShowAllHistory();
        }

        int windowShift = 0;
        if (IsOpen)
        {
            var position = AppWindow.Position;
            var size = AppWindow.Size;
            var current = new ScreenRect(position.X, position.Y, position.X + size.Width, position.Y + size.Height);
            int extra = (int)Math.Round(GroupsPaneDip * Scale);
            // Beside Start or Search the column grows away from it, never under it (ClipboardFlyout.ShellSurface.cs).
            var next = open
                ? FlyoutPositioner.ExtendLeft(current, extra, ClearOfSurface(MonitorLookup.FromWindow(hwnd).WorkArea, current))
                : FlyoutPositioner.ShrinkLeft(current, extra);
            AppWindow.MoveAndResize(new RectInt32(next.Left, next.Top, next.Width, next.Height));
            windowShift = next.Left - current.Left;
        }

        ApplyGroupsPaneLayout();
        if (IsOpen)
        {
            PlayGroupsPaneAnimation(open, windowShift / Scale);
        }

        SearchBox.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// Lays the flyout out for the current <see cref="groupsPaneOpen"/> (no window resize): column width, the
    /// logo's width (24 → 36 so it tops the icon column), card dragging, and the toggle's look.
    /// </summary>
    private void ApplyGroupsPaneLayout()
    {
        GroupsColumn.Width = new GridLength(groupsPaneOpen ? GroupsPaneDip : 0);
        GroupsPane.Visibility = groupsPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        LogoButton.Width = groupsPaneOpen ? LogoOpenDip : LogoClosedDip;

        // A search box in the header stands beside the logo (ClipboardFlyout.SearchPlace.cs).
        LayOutSearchBox();

        // Dragging a card only makes sense when there is somewhere to drop it.
        ItemsList.CanDragItems = groupsPaneOpen;
        GroupsToggle.Style = (Style)Application.Current.Resources[groupsPaneOpen ? "IconButtonActiveStyle" : "IconButtonStyle"];
        RibbonOutline.Visibility = groupsPaneOpen ? Visibility.Collapsed : Visibility.Visible;
        RibbonFilled.Visibility = groupsPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(GroupsToggle, groupsPaneOpen ? UiText.Translate("Hide groups") : UiText.Translate("Show groups"));
        UpdateGroupSelectionVisuals();
    }

    /// <summary>
    /// Makes the column change look continuous. The window jumped by <paramref name="windowShiftDip"/>, and
    /// inside it the logo and title moved right by 6 and 12 DIP (the logo cell grew from 24 to 36). Both
    /// start where they were on screen and glide to their new place; the icons fade in.
    /// </summary>
    /// <param name="open">Whether the column just opened.</param>
    /// <param name="windowShiftDip">How far the window's left edge moved, in DIPs (negative = left).</param>
    private void PlayGroupsPaneAnimation(bool open, double windowShiftDip)
    {
        double cellShift = open ? (LogoOpenDip - LogoClosedDip) / 2 : -(LogoOpenDip - LogoClosedDip) / 2;
        double titleShift = open ? LogoOpenDip - LogoClosedDip : -(LogoOpenDip - LogoClosedDip);
        Slide(LogoButton, -(windowShiftDip + cellShift));
        Slide(TitlePanel, -(windowShiftDip + titleShift));
        if (open)
        {
            FadeIn(GroupsPane);
        }

        void Slide(UIElement element, double fromX)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;
            var slide = compositor.CreateVector3KeyFrameAnimation();
            slide.InsertKeyFrame(0f, new Vector3((float)fromX, 0, 0));
            slide.InsertKeyFrame(1f, Vector3.Zero, compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)));
            slide.Duration = TimeSpan.FromMilliseconds(200);
            visual.StartAnimation("Translation", slide);
        }

        static void FadeIn(UIElement element)
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f);
            fade.Duration = TimeSpan.FromMilliseconds(180);
            visual.StartAnimation("Opacity", fade);
        }
    }

    /// <summary>
    /// A click on a group icon (or Space on a focused one): shows that group alone; with Ctrl adds it to the groups shown
    /// or takes it out; with Shift shows the run of groups from the last clicked one, with Ctrl+Shift adds that run —
    /// Explorer's selection keys (<see cref="GroupSelection.Click"/>). Several groups are merged into one list. Typing
    /// goes back to the search box, which then searches the groups shown.
    /// </summary>
    /// <param name="groupId">The clicked group.</param>
    /// <remarks>
    /// The modifiers are read when the click arrives, like a card's Shift+click: a Button's Click carries none. The UI
    /// thread's key state is current because the panel is the foreground window while it is clicked.
    /// </remarks>
    private void ClickGroup(long groupId)
    {
        // A click is the mouse's (or a screen reader's) choice of groups: a walk of the arrow keys through the column
        // ends, also when the click changes nothing that is shown.
        LeaveGroupsNavigation();
        ViewModel.ClickGroup(groupId, ctrl: IsKeyDown(VirtualKey.Control), shift: IsKeyDown(VirtualKey.Shift));
        SearchBox.Focus(FocusState.Programmatic);
    }

    /// <summary>Recreates the column's icons from <see cref="FlyoutViewModel.Groups"/>.</summary>
    private void RebuildGroupButtons()
    {
        GroupButtons.Children.Clear();
        foreach (var group in ViewModel.Groups)
        {
            GroupButtons.Children.Add(CreateGroupButton(group));
        }

        UpdateGroupSelectionVisuals();
    }

    /// <summary>
    /// One group icon: click shows the group (click again: back to everything), Ctrl+click or Shift+click shows it
    /// together with other groups (<see cref="ClickGroup"/>), right-click opens its menu, and it accepts dropped cards.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <returns>The button (its <see cref="FrameworkElement.Tag"/> is the group id).</returns>
    private Button CreateGroupButton(ClipGroup group)
    {
        var button = new Button
        {
            Style = GroupStyle(selected: false),
            Content = group.Glyph,
            Tag = group.Id,
            AllowDrop = true,
        };
        string count = UiText.Plural(group.ItemCount, $"{group.ItemCount:N0} item", $"{group.ItemCount:N0} items");

        // The tooltip is where a mouse user meets the multi-selection; screen readers get it as help text (their
        // route is the icon menu's "Add to view", since an invoke is a plain click).
        var multiSelectHint = UiText.Translate(MultiSelectHint);
        ToolTipService.SetToolTip(button, $"{group.Name} · {count}\n{multiSelectHint}");
        AutomationProperties.SetName(button, UiText.Format($"{group.Name} group, {count}"));
        AutomationProperties.SetHelpText(button, multiSelectHint);
        button.Click += (_, _) => ClickGroup(group.Id);
        button.RightTapped += (_, e) =>
        {
            ShowGroupMenu(group, button, e.GetPosition(button));
            e.Handled = true;
        };
        button.DragEnter += (_, e) => AcceptCardDrag(button, group, e);
        button.DragOver += (_, e) => AcceptCardDrag(button, group, e);
        button.DragLeave += (_, _) => SetDropHighlight(button, on: false);
        button.Drop += (_, e) => _ = DropCardsAsync(button, group, e);
        return button;
    }

    /// <summary>
    /// Highlights the regular-view logo or every group icon shown (one, or several merged), only while the column is
    /// open, and tells screen readers which icons are shown (their item status), since they cannot see the highlight.
    /// While the arrow keys walk the column, the icon they are on also gets its ring
    /// (<see cref="GroupCursorPosition"/>) — on an icon that is shown or, while the keys only pick, on one that is not —
    /// and its item status says so (<see cref="GroupItemStatus"/>).
    /// </summary>
    private void UpdateGroupSelectionVisuals()
    {
        var selection = ViewModel.GroupSelection;

        // Positions as PanelNavigation counts them: 0 is the logo, 1.. the groups in column order (the order of the
        // buttons, which RebuildGroupButtons creates from the same list). -1 while the keys are on the rows.
        int cursor = groupsNavigation ? GroupCursorPosition() : -1;
        int position = 0;
        foreach (var button in GroupButtons.Children.OfType<Button>())
        {
            position++;
            bool shown = button.Tag is long id && selection.Contains(id);
            button.Style = GroupStyle(selected: shown, keyboard: position == cursor);
            AutomationProperties.SetItemStatus(button, GroupItemStatus(shown, keyboard: position == cursor));
        }

        // Style resets Width: set it again right after, the logo's width depends on the column state.
        LogoButton.Style = GroupStyle(selected: groupsPaneOpen && selection.IsEmpty, keyboard: cursor == 0);
        LogoButton.Width = groupsPaneOpen ? LogoOpenDip : LogoClosedDip;
        LogoButton.Height = 32;

        // The logo is no group, so it is never "Shown" (its status was always empty): only the keys' place is said.
        AutomationProperties.SetItemStatus(LogoButton, GroupItemStatus(shown: false, keyboard: cursor == 0));
    }

    /// <summary>
    /// The UI Automation item status of an icon of the groups column: the highlight and the ring in words, for screen
    /// readers and for UI tests, which can see neither.
    /// </summary>
    /// <param name="shown">Whether the list shows the icon's group.</param>
    /// <param name="keyboard">Whether the arrow keys are on the icon.</param>
    /// <returns>
    /// <see cref="ShownItemStatus"/>, <see cref="KeyboardItemStatus"/>, <see cref="ShownAndKeyboardItemStatus"/>, or an
    /// empty text. An icon the keys are not on reads exactly as it did before the keys could walk the column: "Shown"
    /// or empty.
    /// </returns>
    private static string GroupItemStatus(bool shown, bool keyboard) =>
        shown && keyboard ? UiText.Translate(ShownAndKeyboardItemStatus)
        : shown ? UiText.Translate(ShownItemStatus)
        : keyboard ? UiText.Translate(KeyboardItemStatus)
        : string.Empty;

    /// <summary>The group-icon style for a state (see App.xaml: whole styles, so brushes follow the flyout's theme).</summary>
    /// <param name="selected">Selected look: the list shows the icon's group (for the logo: the whole history).</param>
    /// <param name="keyboard">
    /// The arrow keys are on this icon (they walk the groups column): a ring around the look <paramref name="selected"/>
    /// asks for. In a walk that shows, the icon the keys are on is always the one shown; in a walk that only picks, it
    /// may be one that is not, and the plain look under the ring is what says so.
    /// </param>
    /// <returns>The style.</returns>
    private static Style GroupStyle(bool selected, bool keyboard = false) =>
        (Style)Application.Current.Resources[
            keyboard ? (selected ? "GroupButtonKeyboardStyle" : "GroupButtonKeyboardUnselectedStyle")
            : selected ? "GroupButtonSelectedStyle"
            : "GroupButtonStyle"];

    /// <summary>Shows or clears the drop highlight of a group icon.</summary>
    /// <param name="button">The icon.</param>
    /// <param name="on">Highlight on.</param>
    private void SetDropHighlight(Button button, bool on)
    {
        // Back to its own look afterwards: selected while its group is one of those shown.
        bool selected = button.Tag is long id && ViewModel.GroupSelection.Contains(id);
        button.Style = on ? (Style)Application.Current.Resources["GroupButtonDropTargetStyle"] : GroupStyle(selected);
    }

    /// <summary>A card drag starts: remember its entries and mark the data as ours.</summary>
    /// <param name="sender">List.</param>
    /// <param name="e">Drag data.</param>
    private void ItemsList_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        var ids = e.Items.OfType<ClipItemViewModel>().Select(i => i.Id).ToArray();
        if (!groupsPaneOpen || ids.Length == 0)
        {
            e.Cancel = true;
            return;
        }

        draggedClipIds = ids;
        e.Data.SetData(ClipIdsFormat, string.Join(",", ids));
        e.Data.RequestedOperation = DataPackageOperation.Copy;
        AppLog.Info($"Card drag started ({ids.Length} card(s)).");
    }

    /// <summary>The card drag ended (dropped anywhere, or cancelled).</summary>
    /// <param name="sender">List.</param>
    /// <param name="args">Drag result.</param>
    private void ItemsList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args) => draggedClipIds = null;

    /// <summary>A drag hovers a group icon: accept our cards ("Add to Work"), refuse anything else.</summary>
    /// <param name="button">The icon.</param>
    /// <param name="group">Its group.</param>
    /// <param name="e">Drag data.</param>
    private void AcceptCardDrag(Button button, ClipGroup group, DragEventArgs e)
    {
        if (draggedClipIds is { Length: > 0 } && e.DataView.Contains(ClipIdsFormat))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = UiText.Format($"Add to {group.Name}");
            SetDropHighlight(button, on: true);
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
        }

        e.Handled = true;
    }

    /// <summary>Cards were dropped on a group icon: add them to the group.</summary>
    /// <param name="button">The icon.</param>
    /// <param name="group">Its group.</param>
    /// <param name="e">Drop data.</param>
    /// <returns>A task completing when stored (failures logged).</returns>
    private async Task DropCardsAsync(Button button, ClipGroup group, DragEventArgs e)
    {
        // Copy before awaiting: DragItemsCompleted clears the field as soon as this handler yields.
        var ids = draggedClipIds;
        SetDropHighlight(button, on: false);
        e.Handled = true;
        if (ids is { Length: > 0 })
        {
            // Counts only: the log never names cards (their text is clipboard content).
            AppLog.Info($"Dropped {ids.Length} card(s) on group {group.Id}.");

            // Negative ids are files opened in Everything (not stored yet): keep each, then group the stored entries.
            var stored = new List<long>(ids.Length);
            foreach (var id in ids)
            {
                if (id >= 0)
                {
                    stored.Add(id);
                }
                else if (ViewModel.Items.FirstOrDefault(i => i.Id == id)?.Pick is { } pick
                         && await controller.KeepPickAsync(pick, pin: false) is { } entry)
                {
                    stored.Add(entry.Id);
                }
                else if (ViewModel.Items.FirstOrDefault(i => i.Id == id)?.Command is { } command
                         && await controller.KeepCommandAsync(command, pin: false) is { } kept)
                {
                    // A shell tab's live command: kept first, like a pick.
                    stored.Add(kept.Id);
                }
                else if (ViewModel.Items.FirstOrDefault(i => i.Id == id)?.Prompt is { } prompt
                         && await controller.KeepPromptAsync(prompt, pin: false) is { } keptPrompt)
                {
                    // An archived prompt: kept first, like a shell command.
                    stored.Add(keptPrompt.Id);
                }
            }

            if (stored.Count > 0)
            {
                await AddToGroupAsync(stored, group);
            }
        }
    }

    /// <summary>Adds entries to a group (logged on failure; the worker announces the change).</summary>
    /// <param name="clipIds">Entry ids.</param>
    /// <param name="group">The group.</param>
    /// <returns>A task completing when stored.</returns>
    private async Task AddToGroupAsync(IReadOnlyList<long> clipIds, ClipGroup group)
    {
        try
        {
            await controller.History.AddToGroupAsync(clipIds, group.Id);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Adding to group {group.Id} failed: {ex.Message}");
        }
    }

    /// <summary>Takes a card out of a group; it re-enters retention with a fresh clock if that was its last group.</summary>
    /// <param name="item">The card.</param>
    /// <param name="group">The group.</param>
    /// <returns>A task completing when stored.</returns>
    private async Task RemoveFromGroupAsync(ClipItemViewModel item, ClipGroup group)
    {
        try
        {
            await controller.History.RemoveFromGroupAsync(item.Id, group.Id);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Removing entry {item.Id} from group {group.Id} failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Takes a card out of several groups (a merged view's "Remove from Work and Home"), one after the other: the card
    /// leaves the view with the last of them, and only that last removal restarts its retention clock (if it is then in
    /// no group at all).
    /// </summary>
    /// <param name="item">The card.</param>
    /// <param name="groups">The groups to take it out of.</param>
    /// <returns>A task completing when all are stored (each failure is logged and the rest still run).</returns>
    private async Task RemoveFromGroupsAsync(ClipItemViewModel item, IReadOnlyList<ClipGroup> groups)
    {
        foreach (var group in groups)
        {
            await RemoveFromGroupAsync(item, group);
        }
    }

    /// <summary>
    /// The right-click menu of a group icon: add it to the view or take it out (while other groups are shown), rename,
    /// change icon, delete.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="button">Its icon (placement target).</param>
    /// <param name="position">Position relative to <paramref name="button"/>.</param>
    private void ShowGroupMenu(ClipGroup group, Button button, global::Windows.Foundation.Point position)
    {
        var menu = new MenuFlyout();

        // Merging groups without Ctrl or Shift: touch and pen have neither, and a screen reader's invoke is a plain
        // click. Offered only while some group is shown — in the regular view a plain click already shows this one, and
        // when it is the only one shown the logo goes back to everything.
        var selection = ViewModel.GroupSelection;
        if (!selection.IsEmpty && !(selection.Ids is [var only] && only == group.Id))
        {
            bool shown = selection.Contains(group.Id);
            menu.Items.Add(MenuItem(shown ? UiText.Translate("Remove from view") : UiText.Translate("Add to view"), shown ? "\uE738" : "\uE710", UiText.Translate("Ctrl+Click"),
                () => ViewModel.ToggleGroupInView(group.Id)));
            menu.Items.Add(new MenuFlyoutSeparator());
        }

        // The follow-up flyouts open after the menu has closed (queued), never on top of it.
        menu.Items.Add(MenuItem(UiText.Translate("Rename…"), "\uE8AC", null, () => DispatcherQueue.TryEnqueueGuarded(() => ShowRenameFlyout(group, button))));
        menu.Items.Add(MenuItem(UiText.Translate("Change icon…"), "\uE790", null, () => DispatcherQueue.TryEnqueueGuarded(() => ShowIconPicker(button, group))));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MenuItem(UiText.Translate("Delete group"), "\uE74D", null, () => DispatcherQueue.TryEnqueueGuarded(() => ShowDeleteGroupFlyout(group, button))));
        menu.Opened += Popup_Opened;
        menu.Closed += Popup_Closed;
        menu.ShowAt(button, new FlyoutShowOptions { Position = position });
    }

    /// <summary>Small flyout to rename a group (Enter or the button saves; Esc cancels).</summary>
    /// <param name="group">The group.</param>
    /// <param name="anchor">Placement target.</param>
    private void ShowRenameFlyout(ClipGroup group, FrameworkElement anchor)
    {
        var box = new TextBox { Text = group.Name, MaxLength = ClipGroup.MaxNameLength, Width = 220, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
        AutomationProperties.SetName(box, UiText.Translate("Group name"));
        var save = new Button { Content = UiText.Translate("Rename"), HorizontalAlignment = HorizontalAlignment.Right, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = UiText.Translate("Rename group"), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        panel.Children.Add(box);
        panel.Children.Add(save);
        var flyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.RightEdgeAlignedTop };

        void Commit()
        {
            var name = box.Text.Trim();
            flyout.Hide();
            if (name.Length > 0 && name != group.Name)
            {
                _ = RenameGroupAsync(group, name);
            }
        }

        save.Click += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                Commit();
            }
        };
        flyout.Opened += (s, e) =>
        {
            Popup_Opened(s, e);

            // A name is typed: a panel shown without the keyboard takes it now (ClipboardFlyout.Focusless.cs).
            TakeKeyboard("a group's name box");
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        flyout.Closed += Popup_Closed;
        flyout.ShowAt(anchor);
    }

    /// <summary>Stores a new group name (failures logged).</summary>
    /// <param name="group">The group.</param>
    /// <param name="name">New name.</param>
    /// <returns>A task completing when stored.</returns>
    private async Task RenameGroupAsync(ClipGroup group, string name)
    {
        try
        {
            await controller.History.UpdateGroupAsync(group.Id, name, glyph: null);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Renaming group {group.Id} failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Confirms deleting a group. Its items stay in the history, but those in no other group lose their
    /// protection (they re-enter retention from now) — worth one confirmation click.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="anchor">Placement target.</param>
    private void ShowDeleteGroupFlyout(ClipGroup group, FrameworkElement anchor)
    {
        var delete = new Button { Content = UiText.Translate("Delete group"), HorizontalAlignment = HorizontalAlignment.Right, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var panel = new StackPanel { MaxWidth = 260, Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = UiText.Format($"Delete “{group.Name}”?"), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock
        {
            Text = group.ItemCount == 0
                ? UiText.Translate("The group is empty.")
                : UiText.Translate("Its items stay in your history. Those in no other group are no longer kept like pinned items."),
            Opacity = 0.8,
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(delete);
        var flyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.RightEdgeAlignedTop };
        delete.Click += (_, _) =>
        {
            flyout.Hide();
            _ = DeleteGroupAsync(group);
        };
        flyout.Opened += Popup_Opened;
        flyout.Closed += Popup_Closed;
        flyout.ShowAt(anchor);
    }

    /// <summary>
    /// Deletes a group (failures logged). A shown group leaves the view first: the other groups shown stay, and when it
    /// was the only one the list falls back to the regular view.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <returns>A task completing when stored.</returns>
    private async Task DeleteGroupAsync(ClipGroup group)
    {
        try
        {
            ViewModel.RemoveGroupFromView(group.Id);
            await controller.History.DeleteGroupAsync(group.Id);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Deleting group {group.Id} failed: {ex.Message}");
        }
    }

    /// <summary>
    /// ShareX was found or lost (UI thread): show or hide its tab, and prepare the hidden panel for it when it is the tab
    /// the user last chose and has just come (back).
    /// </summary>
    /// <param name="sender">Controller.</param>
    /// <param name="e">Unused.</param>
    private void OnShareXStatusChanged(object? sender, EventArgs e)
    {
        UpdateShareXTab();
        ReturnToRememberedTabWhileConcealed();
    }

    /// <summary>
    /// Shows the ShareX tab only while ShareX is installed and the user did not hide the tab
    /// (ClipboardFlyout.TabArrangement.cs). If it disappears while selected, falls back to "All" so the list never stays
    /// filtered by an invisible tab.
    /// </summary>
    private void UpdateShareXTab()
    {
        bool shown = controller.ShareX.IsInstalled && !IsTabHidden(ClipFilter.ShareX);
        ShareXFilter.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown && ViewModel.Filter == ClipFilter.ShareX)
        {
            SelectFilter(ClipFilter.All);
        }
    }

    /// <summary>
    /// The Win+R history was switched on or off, read, or recorded a run, or the history gained its first Win+R command or
    /// lost its last (UI thread): show or hide the Run tab, and prepare the hidden panel for it when it is the tab the user
    /// last chose and has just come (back).
    /// </summary>
    /// <param name="sender">Controller.</param>
    /// <param name="e">Unused.</param>
    private void OnRunHistoryStatusChanged(object? sender, EventArgs e)
    {
        UpdateRunTab();
        ReturnToRememberedTabWhileConcealed();
    }

    /// <summary>
    /// Shows the Run tab only while Settings › Win+R history is on and the history holds a command run with Win+R
    /// (<see cref="AppController.IsRunTabAvailable"/>). If it disappears while selected — switched off, or its last entry
    /// deleted from the open tab — falls back to "All" so the list never stays filtered by an invisible tab. The tab strip
    /// scrolls when the tabs no longer fit (its arrows follow the strip's new width by themselves). A tab the user hid
    /// (ClipboardFlyout.TabArrangement.cs) stays out, whatever the history holds.
    /// </summary>
    private void UpdateRunTab()
    {
        bool available = controller.IsRunTabAvailable && !IsTabHidden(ClipFilter.Run);
        var visibility = available ? Visibility.Visible : Visibility.Collapsed;
        if (RunFilter.Visibility == visibility)
        {
            return;
        }

        RunFilter.Visibility = visibility;
        if (!available && ViewModel.Filter == ClipFilter.Run)
        {
            SelectFilter(ClipFilter.All);
        }
    }

    /// <summary>
    /// Rescans Windows' Win+R list for the Run tab the user just entered, then reloads it when the rescan stored
    /// anything (the history's change events alone would update bumped cards in place, without moving them up).
    /// </summary>
    /// <returns>A task completing when done (never throws: the rescan logs its own failures).</returns>
    private async Task RescanRunTabAsync()
    {
        int stored = await controller.RescanRunHistoryAsync();
        if (stored > 0 && IsOpen && ViewModel.Filter == ClipFilter.Run)
        {
            await ViewModel.ReloadAsync();
        }
    }

    /// <summary>
    /// Runs a card's Win+R command again (Ctrl+Enter, Ctrl+Shift+Enter, or the card menu). On success the controller
    /// hides the panel and the new window keeps the focus; otherwise the reason shows in the footer, with the panel
    /// still open for another try.
    /// </summary>
    /// <param name="item">A card with <see cref="ClipEntry.HasRunHistory"/>.</param>
    /// <param name="asAdministrator">
    /// Run elevated where Windows can (Windows asks for consent; the panel's window owns the prompt). A target Windows has no
    /// administrator mode for — the cards whose menu item is grayed — opens normally, as Win+R's Ctrl+Shift+Enter does.
    /// </param>
    /// <returns>A task completing when the command started or failed (never throws).</returns>
    private async Task RunItemAsync(ClipItemViewModel item, bool asAdministrator)
    {
        var result = await controller.RunCommandAsync(item.Entry, asAdministrator, hwnd);
        if (IsOpen && result is { Outcome: not RunCommandOutcome.Started } refused)
        {
            ShowInBar(UiText.Format($"Not run: {UiText.TranslateFormatted(refused.Describe(), RunCommandResult.DescriptionTemplates)}"));
        }
    }

    /// <summary>
    /// Selects a filter pill from code (on show, for a Left or Right key, and when the selected tab disappears). While the
    /// panel is open the tab strip then scrolls the pill into view: unlike a click or a key in the strip, a selection from
    /// code brings nothing into view by itself. (On show the strip is placed for the pill right after,
    /// <see cref="PlaceTabStripForShow"/>.)
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not a choice of the user's by itself: <see cref="Filters_SelectionChanged"/> remembers only tabs picked otherwise
    /// (<see cref="selectingFilterFromCode"/>); a caller that acts for the user (the arrow keys) remembers the tab itself.
    /// </para>
    /// <para>
    /// <b>Before the bar has loaded</b> (a summon before the warm-up) the tabs' own <c>IsSelected</c> flags are set too.
    /// The bar's inner <see cref="ItemsView"/> selects every tab it finds flagged when it first prepares its tabs
    /// (<c>ItemsView::OnItemsRepeaterElementPrepared</c> in microsoft-ui-xaml), and the XAML flags "All": without clearing
    /// that flag, loading would put the selection back on "All" whatever was selected here. Once loaded, the bar keeps the
    /// flags in step by itself.
    /// </para>
    /// </remarks>
    /// <param name="filter">The filter.</param>
    private void SelectFilter(ClipFilter filter)
    {
        bool loaded = Filters.IsLoaded;
        selectingFilterFromCode = true;
        try
        {
            foreach (var item in Filters.Items)
            {
                bool wanted = item.Tag is string tag && tag == filter.ToString();
                if (!loaded && item.IsSelected != wanted)
                {
                    item.IsSelected = wanted;
                }

                if (wanted)
                {
                    Filters.SelectedItem = item;
                }
            }
        }
        finally
        {
            selectingFilterFromCode = false;
        }

        if (IsOpen)
        {
            RevealSelectedTab(animate: true);
        }
    }

    /// <summary>Finds the list's scroll viewer and loads more items near the end.</summary>
    private void HookScrollViewer()
    {
        if (scrollViewer is not null)
        {
            return;
        }

        scrollViewer = FindDescendant<ScrollViewer>(ItemsList);
        if (scrollViewer is not null)
        {
            scrollViewer.ViewChanged += (_, _) =>
            {
                if (scrollViewer.VerticalOffset >= scrollViewer.ScrollableHeight - 300)
                {
                    _ = ViewModel.LoadMoreAsync();
                }
            };
        }
    }

    /// <summary>Depth-first search of the visual tree.</summary>
    /// <typeparam name="T">Element type.</typeparam>
    /// <param name="root">Where to start.</param>
    /// <returns>The first descendant of type <typeparamref name="T"/>, or <see langword="null"/>.</returns>
    private static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a key is down: as the UI thread sees it, or — while the panel shows without the keyboard — as the keyboard has
    /// it now (ClipboardFlyout.Focusless.cs).
    /// </summary>
    /// <param name="key">Key.</param>
    /// <returns><see langword="true"/> when down.</returns>
    /// <remarks>
    /// A thread's key state follows the key messages it reads. Without the keyboard the panel's thread reads none — the keys go
    /// to the app the user types in — so Shift held for a Shift+click on a card, or Ctrl for a Ctrl+click on a group, would
    /// read as up. The keyboard's own state is the answer then. Not the Ctrl a paste holds down, though: a click on a card of the
    /// pinned panel, made while the card before it still goes in, is a plain click (<see cref="KeyboardInput.HoldsCtrl"/>).
    /// </remarks>
    private bool IsKeyDown(VirtualKey key) =>
        KeyboardInput.IsDownByTheUser((uint)key, () => focusless
            ? FocuslessPanelInput.IsPhysicallyDown((uint)key)
            : InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down));

    /// <summary>
    /// Whether Alt or a Windows key is down on the UI thread: a key pressed with one of them is Windows' or another
    /// program's shortcut (the window menu, the input language, a launcher), and AltGr arrives as Ctrl+Alt — so such a
    /// key is never a pick of a group (<see cref="PickGroupByKey"/>).
    /// </summary>
    /// <returns><see langword="true"/> when Alt, the left or the right Windows key is down.</returns>
    private bool IsAltOrWindowsKeyDown() =>
        IsKeyDown(VirtualKey.Menu) || IsKeyDown(VirtualKey.LeftWindows) || IsKeyDown(VirtualKey.RightWindows);

    /// <summary>x:Bind helper: paused chip visibility.</summary>
    /// <param name="paused">Paused state.</param>
    /// <returns>Visibility.</returns>
    public Visibility PausedVisibility(bool paused) => paused ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>x:Bind helper: empty-state visibility.</summary>
    /// <param name="empty">Whether the list is empty.</param>
    /// <returns>Visibility.</returns>
    public Visibility EmptyVisibility(bool empty) => empty ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>x:Bind helper: visible while <paramref name="value"/> is true (the "Start Everything" button).</summary>
    /// <param name="value">The flag.</param>
    /// <returns>Visibility.</returns>
    public Visibility BoolVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>x:Bind helper: visible only with text (the header's group name).</summary>
    /// <param name="text">The text.</param>
    /// <returns>Visibility.</returns>
    public Visibility TextVisibility(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>
    /// x:Bind helper: the header's group names as its tooltip, without the "› " in front. A merged view's names trim
    /// early in the header (next to the Paused chip "Work + Home" read "Work +…" in the e2e run), so hovering the title
    /// shows them all.
    /// </summary>
    /// <param name="title">The header's group text (<see cref="FlyoutViewModel.GroupTitle"/>), e.g. "› Work + Home".</param>
    /// <returns>The names, e.g. "Work + Home"; <see langword="null"/> (no tooltip) in the regular view.</returns>
    public string? GroupTitleTooltip(string? title) => string.IsNullOrEmpty(title) ? null : title.TrimStart('›', ' ');

    /// <summary>
    /// x:Bind helper: the ".*" toggle's style — red-outlined while its pattern is why the list is empty
    /// (<see cref="FlyoutViewModel.HasPatternError"/>). A whole style, not a brush looked up here: a brush taken from
    /// <see cref="Application.Resources"/> in code would ignore the flyout's own theme, the style's ThemeResource does not.
    /// </summary>
    /// <param name="hasPatternError">Whether the pattern does not parse or ran out of time.</param>
    /// <returns><c>SearchOptionToggleErrorStyle</c> or <c>SearchOptionToggleStyle</c> from App.xaml.</returns>
    public Style RegexToggleStyle(bool hasPatternError) =>
        (Style)Application.Current.Resources[hasPatternError ? "SearchOptionToggleErrorStyle" : "SearchOptionToggleStyle"];

    /// <summary>x:Bind helper: pause button glyph (Play when paused, Pause otherwise).</summary>
    /// <param name="paused">Paused state.</param>
    /// <returns>The glyph.</returns>
    public string PauseGlyph(bool paused) => paused ? "\uE768" : "\uE769";

    /// <summary>x:Bind helper: pause button tooltip.</summary>
    /// <param name="paused">Paused state.</param>
    /// <returns>The tooltip.</returns>
    public string PauseTooltip(bool paused) => paused ? UiText.Translate("Resume capturing") : UiText.Translate("Pause capturing");
}
