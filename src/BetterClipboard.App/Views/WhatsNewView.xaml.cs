using System.Diagnostics;
using System.Numerics;
using BetterClipboard.App.Controls;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Updates;
using BetterClipboard.Core.WhatsNew;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using CoreVirtualKeyStates = Windows.UI.Core.CoreVirtualKeyStates;
using Point = Windows.Foundation.Point;
using Size = Windows.Foundation.Size;
using VirtualKey = Windows.System.VirtualKey;

namespace BetterClipboard.App.Views;

/// <summary>
/// The content of the What's new window (CLAUDE.md §2.96): the list of versions, the page of the one that shows, and everything
/// that happens between them: scrolling, the keys, the soft change past the end of a page, and the one clock of all pictures.
/// </summary>
/// <remarks>
/// <para>
/// <b>Keys.</b> ← and → go through the pictures of the story in view, ↑ and ↓ through the stories, the digits go to one, Page Up and
/// Page Down, Home and End scroll, Esc closes. In the list of versions the arrow keys go through its rows. Pressed on past an end of
/// a page, a key turns to the next version like the wheel; held down, it stops at the end.
/// </para>
/// <para>
/// <b>The next page is there before it is needed.</b> A version's page takes a quarter of a second to make, on a slow PC several
/// times that, and the window would stand empty between two versions. So the older one's is made in a free moment once the reader
/// comes near the end of the page (<see cref="PlanSpare"/>), and the one just left is kept for the way back.
/// </para>
/// <para>
/// <b>One clock, and only while something moves.</b> XAML draws frame after frame for as long as anybody listens to
/// <see cref="CompositionTarget.Rendering"/>. So the handler goes as soon as nothing moves, while the window is minimized, and
/// after <see cref="RestAfter"/> without a sign of the user: a window left open on a second screen costs nothing. The event is
/// static: forgotten there, it would keep the closed window in memory (<see cref="Close"/>).
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
public sealed partial class WhatsNewView : UserControl
{
    /// <summary>After this long without a touch of the window its pictures rest; the next move of the mouse over it wakes them.</summary>
    private static readonly TimeSpan RestAfter = TimeSpan.FromSeconds(60);

    /// <summary>How long the window's size must stay before the pictures are decoded for it.</summary>
    private static readonly TimeSpan SharpenAfter = TimeSpan.FromMilliseconds(300);

    /// <summary>How long a page takes to glide out, and the next one to glide in.</summary>
    private static readonly TimeSpan OutTime = TimeSpan.FromMilliseconds(190);

    /// <summary>See <see cref="OutTime"/>.</summary>
    private static readonly TimeSpan InTime = TimeSpan.FromMilliseconds(380);

    /// <summary>How much of the window's height an arrow key scrolls where there is no next stop: as one notch of the wheel.</summary>
    private const double LineShare = 0.15;

    private readonly AppController controller;
    private readonly IReadOnlyList<WhatsNewPage> pages;
    private readonly bool updatedToday;
    private readonly bool animates;
    private readonly List<VersionRow> versions = [];
    private readonly SoftChange soft = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly DispatcherQueueTimer sharpen;
    private WhatsNewPageView? page;
    private int current = -1;
    private WhatsNewLayout layout = WhatsNewLayout.For(WhatsNewLayout.OpenWidth);

    /// <summary>The width <see cref="layout"/> was made for by the window itself; 0 before its first measure.</summary>
    private double appliedWidth;
    private WhatsNewPlace place = new(WhatsNewPlace.Top, false, WhatsNewPlace.Top, false, false);

    /// <summary>
    /// Where the page was sent by a tile, a row or a key, and its scroll position there; the mark stays on it until the user
    /// scrolls. <see langword="null"/> while the page goes by the wheel.
    /// </summary>
    private (int Stop, double Offset)? chosen;

    /// <summary>Whether the page is still on its way to <see cref="chosen"/>.</summary>
    private bool travels;

    /// <summary>What is being read, noted at every scroll: a window of another width puts it back where it stood (<see cref="Root_SizeChanged"/>).</summary>
    private WhatsNewSpot spot;

    /// <summary>
    /// Where a new width put the page. The scroller's word of it is not the user's and leaves <see cref="spot"/> as it is, or every
    /// step of a dragged window edge would add its rounding. <see langword="null"/> once the page is elsewhere.
    /// </summary>
    private double? putByWidth;

    /// <summary>Whether one version glides out or the next one in: nothing else changes the page meanwhile.</summary>
    private bool glides;

    /// <summary>
    /// A page that is ready although it does not show, with its version's number in the list: the next older one, or the one just
    /// left (class remarks). One at most, since each holds its decoded pictures.
    /// </summary>
    private (int Index, WhatsNewPageView Page)? spare;

    /// <summary>Whether a page is about to be made ahead (<see cref="PlanSpare"/>).</summary>
    private bool sparePlanned;

    /// <summary>How far the wheel has pulled, and how far the page shows it: the page follows softly, not by a jump per notch.</summary>
    private double pullTarget;

    /// <summary>See <see cref="pullTarget"/>.</summary>
    private double pullShown;

    /// <summary>Whether the clock runs (its handler is on).</summary>
    private bool ticking;

    /// <summary>When the last frame was.</summary>
    private TimeSpan lastFrame;

    /// <summary>When the user last touched the window.</summary>
    private TimeSpan lastUse;

    /// <summary>Where the mouse was last seen: WinUI tells of a move also when only the picture under a still mouse moved.</summary>
    private Point? mouse;

    /// <summary>Whether the window is on a screen (not minimized).</summary>
    private bool seen = true;

    /// <summary>Whether the user has touched the window lately, so that the pictures may move.</summary>
    private bool awake = true;

    /// <summary>Whether the keyboard has been in the window before (<see cref="Root_GettingFocus"/>).</summary>
    private bool hadKeyboard;

    /// <summary>Set by <see cref="Close"/>: no handler does anything after it.</summary>
    private bool closed;

    /// <summary>A stroke of a finger that began with the page at its end (<see langword="true"/>) or its top; <see langword="null"/> for any other.</summary>
    private bool? strokePastEnd;

    /// <summary>Completes when the content is in its window for the first time (<see cref="DrawnAsync"/>).</summary>
    private readonly TaskCompletionSource loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The scaling the pictures were decoded for.</summary>
    private double pixelScale = 1;

    /// <summary>The content's width the pictures were decoded for; 0 before the first are asked for.</summary>
    private double sharpWidth;

    /// <summary>Makes the content with the newest version's page.</summary>
    /// <param name="controller">The app: its settings, and what the buttons open.</param>
    /// <param name="pages">The versions, the newest first; at least one.</param>
    /// <param name="seenBefore">What the user had seen before this window (<c>AppSettings.WhatsNewSeen</c>), for the word "New".</param>
    /// <param name="updatedToday">Whether this PC got the newest version today.</param>
    /// <param name="animates">Whether Windows' animations are on.</param>
    /// <param name="pixelScale">The pixels per DIP of the screen the window opens on.</param>
    /// <exception cref="ArgumentNullException"><paramref name="controller"/> or <paramref name="pages"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">There is no version.</exception>
    internal WhatsNewView(AppController controller, IReadOnlyList<WhatsNewPage> pages, string? seenBefore, bool updatedToday, bool animates, double pixelScale)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentOutOfRangeException.ThrowIfZero(pages.Count);
        this.controller = controller;
        this.pages = pages;
        this.updatedToday = updatedToday;
        this.animates = animates;
        this.pixelScale = pixelScale;
        InitializeComponent();
        for (int i = 0; i < pages.Count; i++)
        {
            versions.Add(MakeVersion(i, seenBefore));
            Rail.Children.Add(versions[i].Row);
            Rail.Children.Add(versions[i].Contents);
        }

        ShowAfterUpdates.IsChecked = controller.Settings.Current.ShowWhatsNew;
        controller.Settings.Changed += Settings_Changed;
        sharpen = DispatcherQueue.CreateTimer();
        sharpen.Interval = SharpenAfter;
        sharpen.IsRepeating = false;
        sharpen.Tick += Sharpen_Tick;

        // Also when the scroller has dealt with the wheel already: it takes every turn, at an end of the page as well.
        Scroller.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(Scroller_PointerWheelChanged), handledEventsToo: true);
        Root.AddHandler(PointerMovedEvent, new PointerEventHandler(Root_PointerMoved), handledEventsToo: true);
        Root.AddHandler(PointerPressedEvent, new PointerEventHandler(Root_PointerPressed), handledEventsToo: true);
        Root.Loaded += Root_Loaded;
        Put(0, MakePage(0), WhatsNewPlace.Top);
    }

    /// <summary>Esc was pressed.</summary>
    internal event EventHandler? CloseRequested;

    /// <summary>
    /// What the theme and the text's language are set on: the view itself, the window's outermost element. Mica takes its theme from
    /// there, so a theme on the element inside would put a dark page's white words on light ground.
    /// </summary>
    internal FrameworkElement ThemeRoot => this;

    /// <summary>
    /// Waits until the window, shown to Windows but cloaked, has drawn its first screen, pictures included: revealed before that it
    /// is an empty white sheet for a moment, and then a page with holes (<see cref="WhatsNewWindow"/>). Never faults.
    /// </summary>
    /// <param name="content">The longest to wait for the content, and again for its frames.</param>
    /// <param name="files">The longest to wait for the pictures: a slow disk must not keep back the words.</param>
    /// <returns>A task that completes then.</returns>
    internal async Task DrawnAsync(TimeSpan content, TimeSpan files)
    {
        if (!Root.IsLoaded)
        {
            await Task.WhenAny(loaded.Task, Task.Delay(content)).ConfigureAwait(true);
        }

        // The pictures are asked for once the page is laid out (Follow), which the first frame is proof of.
        await ClipboardFlyout.RenderedFramesAsync(1, content).ConfigureAwait(true);
        await Task.WhenAny(page?.FirstScreenReady ?? Task.CompletedTask, Task.Delay(files)).ConfigureAwait(true);

        // Three, as for the panel's first picture: DWM has the first one only a moment after WinUI hands it over.
        await ClipboardFlyout.RenderedFramesAsync(3, content).ConfigureAwait(true);
    }

    /// <summary>
    /// Gives the keyboard to the page itself, never to a button: the keys that scroll work at once, and a space or an Enter typed
    /// for another window presses nothing.
    /// </summary>
    /// <remarks>
    /// As if by a click. Whatever a program gives the focus to, WinUI marks when a key was the last it heard of the user: after an update
    /// confirmed with Enter, a click on the title bar of the window that comes put a white frame around the whole page (2026-12-30).
    /// Whoever comes back to the page with the Tab key does get the mark.
    /// </remarks>
    internal void FocusPage() => Scroller.Focus(FocusState.Pointer);

    /// <summary>The window came onto a screen, or left it (minimized): nothing moves that nobody can see.</summary>
    /// <param name="visible">Whether it can be seen.</param>
    internal void SetSeen(bool visible)
    {
        if (closed || seen == visible)
        {
            return;
        }

        seen = visible;
        if (visible)
        {
            Use();
        }

        page?.SetAwake(awake && seen);
        StartClock();
    }

    /// <summary>
    /// The window closes: every handler outside this tree comes off, or it would keep the closed window in memory (the clock's
    /// event is static, the settings live as long as the app, and a timer is a plain WinRT object).
    /// </summary>
    internal void Close()
    {
        if (closed)
        {
            return;
        }

        closed = true;
        StopClock();
        controller.Settings.Changed -= Settings_Changed;
        sharpen.Stop();
        sharpen.Tick -= Sharpen_Tick;
        Root.Loaded -= Root_Loaded;
        if (XamlRoot is { } root)
        {
            root.Changed -= XamlRoot_Changed;
        }

        page?.GiveUp();
        spare?.Page.GiveUp();
        Stage.Children.Clear();
        page = null;
        spare = null;
    }

    /// <summary>Makes a version's row in the list, and under it the rows of what it has.</summary>
    /// <param name="index">Which version.</param>
    /// <param name="seenBefore">What the user had seen before.</param>
    /// <returns>The rows.</returns>
    private VersionRow MakeVersion(int index, string? seenBefore)
    {
        var release = pages[index].Release;
        bool isNew = WhatsNewRules.IsNew(release.Version, pages[0].Release.Version, seenBefore);
        var number = new TextBlock { Text = release.Version.ToString(), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var pill = new Border
        {
            Style = (Style)Resources["NewPillStyle"],
            Child = new TextBlock { Text = UiText.Translate("New"), Style = (Style)Resources["NewPillTextStyle"] },
            Visibility = isNew ? Visibility.Visible : Visibility.Collapsed,
        };
        var date = new TextBlock
        {
            Text = WhatsNewText.RowDate(release.Date, updatedToday && index == 0, DateOnly.FromDateTime(DateTime.Now)),
            Style = (Style)Resources["VersionDateStyle"],
        };
        var face = new Grid { ColumnSpacing = 9, Margin = new Thickness(16, 0, 12, 0) };
        face.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        face.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        face.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        face.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(pill, 1);
        Grid.SetColumn(date, 3);
        face.Children.Add(number);
        face.Children.Add(pill);
        face.Children.Add(date);

        var row = new SettingsMenuRow { Style = (Style)Application.Current.Resources["MenuRowStyle"], Height = 38, Margin = new Thickness(0, 0, 0, 3), Content = face };
        AutomationProperties.SetName(row, release.Version.ToString());
        AutomationProperties.SetLevel(row, 1);
        AutomationProperties.SetHelpText(row, WhatsNewText.Info(release, updatedToday && index == 0));
        row.Click += (_, _) => GoToVersion(index);

        // What the version has, listed while it shows: a stop of the page for each line.
        var contents = new StackPanel { Margin = new Thickness(21, 2, 0, 9), Visibility = Visibility.Collapsed };
        var stops = new List<SettingsMenuRow>();
        for (int i = 0; i < release.Features.Count; i++)
        {
            stops.Add(MakeStop(release.Features[i].Title, i, i < 9 ? $"{i + 1}" : null));
        }

        if (WhatsNewText.LastRow(release) is { Length: > 0 } last)
        {
            stops.Add(MakeStop(last, release.Features.Count, null));
        }

        foreach (var stop in stops)
        {
            contents.Children.Add(stop);
        }

        return new VersionRow(row, face, pill, date, contents, stops, isNew);
    }

    /// <summary>Makes the row of a feature, or of the last part.</summary>
    /// <param name="title">What it says.</param>
    /// <param name="stop">Where it goes to: a feature's number, or the number of features.</param>
    /// <param name="digit">The digit that goes there; <see langword="null"/> for none.</param>
    /// <returns>The row.</returns>
    private SettingsMenuRow MakeStop(string title, int stop, string? digit)
    {
        var face = new Grid();
        face.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        face.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        face.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, LineHeight = 17, VerticalAlignment = VerticalAlignment.Center });
        if (digit is not null)
        {
            var key = new TextBlock { Text = digit, Style = (Style)Resources["DigitTextStyle"] };
            AutomationProperties.SetAccessibilityView(key, AccessibilityView.Raw);
            var cap = new Border { Style = (Style)Resources["DigitKeyStyle"], Child = key };
            Grid.SetColumn(cap, 1);
            face.Children.Add(cap);
        }

        var row = new SettingsMenuRow { Style = (Style)Application.Current.Resources["MenuSubRowStyle"], FontSize = 12.5, MinHeight = 28, Content = face };
        AutomationProperties.SetName(row, title);
        AutomationProperties.SetLevel(row, 2);
        if (digit is not null)
        {
            AutomationProperties.SetAcceleratorKey(row, digit);
        }

        row.Click += (_, _) => GoTo(stop);
        return row;
    }

    /// <summary>Makes a version's page so that it can come up whole: laid out for the window, and its first pictures asked for.</summary>
    /// <param name="index">Which version.</param>
    /// <returns>The page, in no window.</returns>
    private WhatsNewPageView MakePage(int index)
    {
        var made = new WhatsNewPageView(pages[index], index + 1 < pages.Count ? pages[index + 1].Release : null, updatedToday && index == 0, animates, pixelScale);
        made.Apply(layout);
        if (Scroller.ViewportWidth > 0)
        {
            // Outside a window nothing has a size, and without one nobody knows how large a picture is needed. So the page is in the
            // window for a moment: in and out within one turn of the dispatcher, where neither a frame nor the Tab key nor a screen
            // reader can meet it.
            made.Width = Scroller.ViewportWidth;
            Backstage.Children.Add(made);
            Backstage.UpdateLayout();
            made.PrepareNear(0, Scroller.ViewportHeight);
            Backstage.Children.Remove(made);
            made.Width = double.NaN;
        }

        return made;
    }

    /// <summary>A version's page: the one that is ready, or a new one.</summary>
    /// <param name="index">Which version.</param>
    /// <returns>The page; it is no longer in reserve.</returns>
    private WhatsNewPageView PageFor(int index)
    {
        if (spare is { } ready && ready.Index == index)
        {
            spare = null;
            return ready.Page;
        }

        return MakePage(index);
    }

    /// <summary>
    /// Has the next older version's page made in a free moment, once the end of this one is less than a window's height away. Asked at
    /// every sign of the user, so it decides quickly; never before the first one, or it would delay the window's own coming up.
    /// </summary>
    private void PlanSpare()
    {
        int next = current + 1;
        if (sparePlanned || glides || next >= pages.Count || spare?.Index == next || Scroller.ViewportHeight <= 0
            || Scroller.VerticalOffset + (2 * Scroller.ViewportHeight) < Scroller.ExtentHeight)
        {
            return;
        }

        sparePlanned = true;
        DispatcherQueue.TryEnqueueGuarded(DispatcherQueuePriority.Low, () =>
        {
            sparePlanned = false;
            if (!closed && !glides && current + 1 == next && spare?.Index != next)
            {
                spare = (next, MakePage(next));
            }
        });
    }

    /// <summary>Shows a version's page, at a stop of it or at its end. The page that showed until now is kept in reserve.</summary>
    /// <param name="index">Which version.</param>
    /// <param name="next">Its page.</param>
    /// <param name="stop">Where on it (<see cref="WhatsNewPlace.Top"/>, a feature's number…); <see langword="null"/> for its end.</param>
    private void Put(int index, WhatsNewPageView next, int? stop)
    {
        if (page is { } left)
        {
            left.TileChosen -= Page_TileChosen;
            left.EndChosen -= Page_EndChosen;
            left.ActionChosen -= Page_ActionChosen;
            left.LinkChosen -= Page_LinkChosen;
            left.Used -= Page_Used;
            left.ClockNeeded -= Page_ClockNeeded;
            left.SetAwake(false);
            left.Pull(0);
            if (!ReferenceEquals(left, next))
            {
                spare = (current, left);
            }
        }

        current = index;
        page = next;
        page.TileChosen += Page_TileChosen;
        page.EndChosen += Page_EndChosen;
        page.ActionChosen += Page_ActionChosen;
        page.LinkChosen += Page_LinkChosen;
        page.Used += Page_Used;
        page.ClockNeeded += Page_ClockNeeded;
        page.Apply(layout);
        page.SetAwake(awake && seen);
        soft.Reset();
        pullTarget = pullShown = 0;
        chosen = null;
        travels = false;
        putByWidth = null;
        for (int i = 0; i < versions.Count; i++)
        {
            versions[i].Contents.Visibility = i == index && layout.RailIsFull ? Visibility.Visible : Visibility.Collapsed;
        }

        Stage.Children.Clear();
        Stage.Children.Add(page);

        // Laid out now, since a place on it is asked for: before the window is there (the first page) this does nothing, and the
        // page begins at its top anyway.
        Scroller.UpdateLayout();
        double offset = stop is { } at ? Math.Min(page.OffsetOf(at), Scroller.ScrollableHeight) : Scroller.ScrollableHeight;
        Scroller.ChangeView(null, offset, null, disableAnimation: true);
        Follow(offset);
    }

    /// <summary>Goes to another version: the page that shows glides out, the other one in, from below for an older one.</summary>
    /// <param name="index">Which version.</param>
    /// <param name="stop">Where on it, as in <see cref="Put"/>.</param>
    private void Change(int index, int? stop)
    {
        if (closed || glides || page is not { } leaving || index < 0 || index >= pages.Count)
        {
            return;
        }

        int direction = index > current ? 1 : -1;
        if (!animates)
        {
            Put(index, PageFor(index), stop);
            return;
        }

        glides = true;

        // The list answers a click at once, however long the page takes.
        MarkVersion(index);
        bool isGone = false;
        WhatsNewPageView? coming = null;
        Glide(leaving, 0, -direction * 120, 1, 0, OutTime, new Vector2(0.7f, 0f), new Vector2(1f, 0.5f), () =>
        {
            isGone = true;
            Arrive();
        });

        // Not in this turn of the dispatcher: the glide goes on by itself while a page is made, but only once Windows has it.
        DispatcherQueue.TryEnqueueGuarded(DispatcherQueuePriority.Low, () =>
        {
            if (closed)
            {
                return;
            }

            try
            {
                coming = PageFor(index);
            }
            catch (Exception ex)
            {
                // Back to the page that was just left: an empty window that takes no turn of the wheel any more would be worse.
                AppLog.Error($"What's new: the page of {pages[index].Release.Version} could not be made.", ex);
                index = current;
                stop = WhatsNewPlace.Top;
                coming = leaving;
            }

            Arrive();
        });

        void Arrive()
        {
            if (closed || !isGone || coming is null)
            {
                return;
            }

            Put(index, coming, stop);
            Glide(coming, direction * 110, 0, 0, 1, InTime, new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f), () => glides = false);
        }
    }

    /// <summary>Moves and fades a page on Windows' own animation clock, which runs evenly while the next page is made.</summary>
    /// <param name="element">The page.</param>
    /// <param name="fromY">Where it begins, in DIPs below its place.</param>
    /// <param name="toY">Where it ends.</param>
    /// <param name="fromOpacity">Its opacity at the beginning.</param>
    /// <param name="toOpacity">Its opacity at the end.</param>
    /// <param name="length">How long it takes.</param>
    /// <param name="first">The first point of the curve it goes by.</param>
    /// <param name="second">The curve's second point.</param>
    /// <param name="after">What happens then.</param>
    private static void Glide(UIElement element, double fromY, double toY, double fromOpacity, double toOpacity, TimeSpan length, Vector2 first, Vector2 second, Action after)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(first, second);
        var move = compositor.CreateVector3KeyFrameAnimation();
        move.InsertKeyFrame(0, new Vector3(0, (float)fromY, 0));
        move.InsertKeyFrame(1, new Vector3(0, (float)toY, 0), easing);
        move.Duration = length;
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, (float)fromOpacity);
        fade.InsertKeyFrame(1, (float)toOpacity, easing);
        fade.Duration = length;
        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        batch.Completed += (_, _) => UiCallbacks.Run(after);
        visual.StartAnimation("Translation", move);
        visual.StartAnimation("Opacity", fade);
        batch.End();
    }

    /// <summary>A version in the list was pressed: its page, or the top of it when it shows already.</summary>
    /// <param name="index">Which version.</param>
    private void GoToVersion(int index)
    {
        Use();
        if (index == current)
        {
            GoTo(WhatsNewPlace.Top);
        }
        else
        {
            Change(index, WhatsNewPlace.Top);
        }
    }

    /// <summary>Glides to a stop of the page and marks it.</summary>
    /// <param name="stop"><see cref="WhatsNewPlace.Top"/>, a story's number, or the number of stories for the last part.</param>
    private void GoTo(int stop)
    {
        Use();
        if (page is null || glides)
        {
            return;
        }

        double offset = Math.Min(page.OffsetOf(stop), Scroller.ScrollableHeight);
        chosen = (stop, offset);
        travels = Math.Abs(offset - Scroller.VerticalOffset) > 0.5 && Scroller.ChangeView(null, offset, null, disableAnimation: !animates);
        Forget();
        Follow(Scroller.VerticalOffset);
    }

    /// <summary>Finds what the page shows at a scroll position, marks it in the list, and lets its pictures play.</summary>
    /// <param name="offset">The scroll position.</param>
    private void Follow(double offset)
    {
        if (page is null)
        {
            return;
        }

        var (tops, last) = page.Tops();
        int stories = page.Release.Features.Count;
        place = WhatsNewPlace.Find(offset, Scroller.ViewportHeight, Scroller.ExtentHeight, tops, last);
        if (putByWidth is not { } put || Math.Abs(offset - put) >= 1)
        {
            putByWidth = null;
            spot = WhatsNewSpot.Find(offset, Scroller.ViewportHeight, Scroller.ExtentHeight, tops, last);
        }

        if (chosen is { } goal && (travels || Math.Abs(offset - goal.Offset) < 2))
        {
            place = place.Chosen(goal.Stop, stories);
        }
        else
        {
            chosen = null;
        }

        page.Follow(place, offset);
        page.PrepareNear(offset, Scroller.ViewportHeight);
        Mark();
    }

    /// <summary>Marks a version alone, while its page is on its way.</summary>
    /// <param name="index">Which version.</param>
    private void MarkVersion(int index)
    {
        for (int i = 0; i < versions.Count; i++)
        {
            versions[i].Row.IsCurrent = i == index;
            foreach (var stop in versions[i].Stops)
            {
                stop.IsCurrent = false;
            }
        }
    }

    /// <summary>Marks the version that shows, and the part of it that is in view.</summary>
    private void Mark()
    {
        for (int i = 0; i < versions.Count; i++)
        {
            versions[i].Row.IsCurrent = i == current;
            int stories = pages[i].Release.Features.Count;
            for (int stop = 0; stop < versions[i].Stops.Count; stop++)
            {
                versions[i].Stops[stop].IsCurrent = i == current && (stop == stories ? place.AtFixes : !place.AtFixes && stop == place.Story);
            }
        }
    }

    /// <summary>A turn of the wheel or a key at an end of the page: it may turn to the next version (<see cref="SoftChange"/>).</summary>
    /// <param name="delta">The turn as Windows counts it: 120 a notch, negative down.</param>
    /// <returns>Whether it was spent on that.</returns>
    private bool Turn(double delta)
    {
        bool atTop = Scroller.VerticalOffset <= 0.5;
        bool atEnd = Scroller.VerticalOffset >= Scroller.ScrollableHeight - 2;
        return Take(soft.Turn(delta, atTop, atEnd, current > 0, current + 1 < pages.Count, clock.Elapsed));
    }

    /// <summary>Shows what a turn or a stroke did, and changes the version when it was the last one needed.</summary>
    /// <param name="turn">What it did.</param>
    /// <returns>Whether it was spent.</returns>
    private bool Take(SoftChangeTurn turn)
    {
        pullTarget = turn.Pull;
        StartClock();
        if (turn.Change != 0)
        {
            // Upward one comes to the end of the newer version, where the wheel left it: the two pages read as one long one.
            Change(current + turn.Change, turn.Change > 0 ? WhatsNewPlace.Top : null);
        }

        return turn.IsTaken;
    }

    /// <summary>Lets the page spring back: the wheel's pull is not what goes on now.</summary>
    private void Forget()
    {
        soft.Reset();
        pullTarget = 0;
        StartClock();
    }

    /// <summary>The user touched the window: its pictures may move for a while.</summary>
    private void Use()
    {
        lastUse = clock.Elapsed;
        if (!awake)
        {
            awake = true;
            page?.SetAwake(seen);
            StartClock();
        }

        PlanSpare();
    }

    /// <summary>Starts the clock when something moves and it does not run.</summary>
    private void StartClock()
    {
        if (ticking || closed || !NeedsClock())
        {
            return;
        }

        ticking = true;
        lastFrame = clock.Elapsed;
        CompositionTarget.Rendering += Clock_Rendering;
    }

    /// <summary>Stops the clock.</summary>
    private void StopClock()
    {
        if (ticking)
        {
            ticking = false;
            CompositionTarget.Rendering -= Clock_Rendering;
        }
    }

    /// <summary>Whether anything moves: the page's pictures and arrow, or the page under the wheel's pull.</summary>
    /// <returns><see langword="true"/> while a frame has something to do.</returns>
    private bool NeedsClock() => seen && (page?.NeedsClock == true || pullTarget != 0 || pullShown != 0);

    /// <summary>A frame begins.</summary>
    /// <param name="sender">Nothing.</param>
    /// <param name="e">The frame's time.</param>
    private void Clock_Rendering(object? sender, object e) => UiCallbacks.Run(() =>
    {
        var now = clock.Elapsed;
        double passed = (now - lastFrame).TotalMilliseconds;
        lastFrame = now;
        if (closed || !NeedsClock())
        {
            StopClock();
            return;
        }

        if (soft.ForgetIfIdle(now))
        {
            pullTarget = 0;
        }

        if (pullShown != pullTarget)
        {
            // Most of the way within a tenth of a second; the last bit at once, or it would never end.
            pullShown += (pullTarget - pullShown) * (1 - Math.Exp(-passed / 45));
            if (Math.Abs(pullTarget - pullShown) < 0.004)
            {
                pullShown = pullTarget;
            }

            page?.Pull(pullShown);
        }

        if (awake && now - lastUse > RestAfter)
        {
            awake = false;
            page?.SetAwake(false);
        }

        page?.Advance(passed);
    });

    /// <summary>Sets every size for the window's width before anything is measured with it.</summary>
    /// <remarks>
    /// <b>Not in <see cref="Root_SizeChanged"/>.</b> WinUI has laid the page out by then with the sizes of the old width, its words
    /// squeezed into what was left of it: 24,547 DIPs of page instead of 2,728 on the test desktop (2026-12-29). A second layout asked
    /// for in that handler is not made before it returns, so nothing could be put back to its place there.
    /// </remarks>
    /// <param name="availableSize">What the window has for its content.</param>
    /// <returns>What the content wants of it.</returns>
    protected override Size MeasureOverride(Size availableSize)
    {
        // An exception out of a layout ends the app; a page in the sizes of the old width is only ugly.
        UiCallbacks.Run(() => ApplyWidth(availableSize.Width));
        return base.MeasureOverride(availableSize);
    }

    /// <summary>Gives the list and the page the sizes that belong to a width. Does nothing for the width they have.</summary>
    /// <param name="width">The width of the window's content. Anything else (none yet, or no limit) is left alone.</param>
    private void ApplyWidth(double width)
    {
        if (closed || page is null || !double.IsFinite(width) || width <= 0 || width == appliedWidth)
        {
            return;
        }

        appliedWidth = width;

        // The page in reserve is laid out for the old width: a new one is made when it is needed.
        spare = null;
        layout = WhatsNewLayout.For(width);
        RailColumn.Width = new GridLength(layout.RailWidth);
        RailFoot.Visibility = layout.RailIsFull ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < versions.Count; i++)
        {
            versions[i].Contents.Visibility = i == current && layout.RailIsFull ? Visibility.Visible : Visibility.Collapsed;
            versions[i].Pill.Visibility = versions[i].IsNew && layout.RailIsFull ? Visibility.Visible : Visibility.Collapsed;
            versions[i].Date.Visibility = layout.RailIsFull ? Visibility.Visible : Visibility.Collapsed;
            versions[i].Face.Margin = layout.RailIsFull ? new Thickness(16, 0, 12, 0) : new Thickness(12, 0, 4, 0);
        }

        page.Apply(layout);
    }

    /// <summary>
    /// The window has another size, and the page is laid out for it (<see cref="ApplyWidth"/>): with another width it keeps what it
    /// showed at the same place of the window, before the new layout is drawn. The pictures are decoded for their new size once the
    /// user lets go of the edge.
    /// </summary>
    /// <param name="sender">The root.</param>
    /// <param name="e">The sizes.</param>
    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (closed || page is null)
        {
            return;
        }

        if (e.NewSize.Width != e.PreviousSize.Width)
        {
            KeepSpot(page);
        }
        else
        {
            Follow(Scroller.VerticalOffset);
        }

        // The first width is the one the pictures were just asked for in: once more for it, and each would be made twice while the
        // window comes up. Nor does a height change them.
        if (sharpWidth == 0)
        {
            sharpWidth = e.NewSize.Width;
        }
        else if (e.NewSize.Width != sharpWidth)
        {
            SharpenSoon();
        }
    }

    /// <summary>Has the pictures decoded for their new size once nothing has changed it for a moment (<see cref="SharpenAfter"/>).</summary>
    private void SharpenSoon()
    {
        // Starting a one-shot timer that runs begins its time anew.
        sharpen.Stop();
        sharpen.Start();
    }

    /// <summary>
    /// Puts back what is being read, in the page's new layout: the stop the user went to, also when the page was still on its way
    /// there, or else the place noted last (<see cref="spot"/>).
    /// </summary>
    /// <param name="page">The page that shows, laid out anew.</param>
    private void KeepSpot(WhatsNewPageView page)
    {
        var (tops, last) = page.Tops();
        double offset = chosen is { } goal
            ? Math.Min(page.OffsetOf(goal.Stop), Scroller.ScrollableHeight)
            : spot.OffsetIn(Scroller.ViewportHeight, Scroller.ExtentHeight, tops, last);
        if (chosen is { } stop)
        {
            chosen = (stop.Stop, offset);
        }

        // A glide under way gets a new goal instead of being cut short: WinUI can add what is left of it to the new place, and the
        // page would end at its bottom (Settings did, SettingsPageMoves.IsGlidingTo).
        travels = travels && Math.Abs(offset - Scroller.VerticalOffset) > 0.5 && Scroller.ChangeView(null, offset, null, disableAnimation: !animates);
        if (!travels)
        {
            Scroller.ChangeView(null, offset, null, disableAnimation: true);
        }

        putByWidth = offset;
        Follow(offset);
    }

    /// <summary>The window's size has come to rest, or its screen has another scaling: the pictures are decoded for it.</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Nothing.</param>
    private void Sharpen_Tick(DispatcherQueueTimer sender, object args) => UiCallbacks.Run(() =>
    {
        if (!closed && page is not null)
        {
            pixelScale = XamlRoot?.RasterizationScale ?? pixelScale;
            sharpWidth = Root.ActualWidth;
            spare = null;
            page.Sharpen(pixelScale);
        }
    });

    /// <summary>The content is in its window: from now on another scaling of the screen is heard of.</summary>
    /// <param name="sender">The root.</param>
    /// <param name="e">Nothing.</param>
    private void Root_Loaded(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= Root_Loaded;
        XamlRoot.Changed += XamlRoot_Changed;

        // Windows may have put the window on another screen than the one its pictures were asked for.
        SharpenForScreen();
        loaded.TrySetResult();
    }

    /// <summary>Something about the window's content area changed: only another scaling concerns the pictures.</summary>
    /// <param name="sender">The XAML root.</param>
    /// <param name="args">Nothing.</param>
    private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args) => UiCallbacks.Run(SharpenForScreen);

    /// <summary>Has the pictures decoded anew when the screen's scaling is not the one they were decoded for.</summary>
    private void SharpenForScreen()
    {
        if (!closed && XamlRoot is { } root && Math.Abs(root.RasterizationScale - pixelScale) > 0.001)
        {
            SharpenSoon();
        }
    }

    /// <summary>The page scrolled: by the user, or on its way to a stop.</summary>
    /// <param name="sender">The scroller.</param>
    /// <param name="e">Whether it still moves.</param>
    private void Scroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (closed)
        {
            return;
        }

        if (!e.IsIntermediate)
        {
            travels = false;
        }

        Follow(Scroller.VerticalOffset);
        if (lastUse > TimeSpan.Zero)
        {
            PlanSpare();
        }
    }

    /// <summary>
    /// A turn of the wheel on its way to the scroller. While one version gives way to the next it is lost here: whoever turns on
    /// would otherwise find the next page scrolled away from its beginning, its number and its first tiles out of sight.
    /// </summary>
    /// <param name="sender">The stage.</param>
    /// <param name="e">The turn; <see cref="Scroller_PointerWheelChanged"/> hears of it all the same.</param>
    private void Stage_PointerWheelChanged(object sender, PointerRoutedEventArgs e) => e.Handled = glides;

    /// <summary>
    /// A turn of the wheel over the page. The scroller has scrolled already where it could; at an end of the page the turn may pull
    /// at the next version.
    /// </summary>
    /// <param name="sender">The scroller.</param>
    /// <param name="e">The turn.</param>
    private void Scroller_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var wheel = e.GetCurrentPoint(null).Properties;
        if (closed || wheel.IsHorizontalMouseWheel || (e.KeyModifiers & (global::Windows.System.VirtualKeyModifiers.Control | global::Windows.System.VirtualKeyModifiers.Shift)) != 0)
        {
            return;
        }

        Use();
        travels = false;
        chosen = null;
        if (glides)
        {
            // The same spin goes on while the next page comes in: it must not turn that one too.
            soft.Ignore(clock.Elapsed);
            e.Handled = true;
        }
        else if (Turn(wheel.MouseWheelDelta))
        {
            e.Handled = true;
        }
    }

    /// <summary>A finger (or a touchpad that scrolls like one) takes the page: only a stroke that begins at an end can go past it.</summary>
    /// <param name="sender">The scroller.</param>
    /// <param name="e">Nothing.</param>
    private void Scroller_DirectManipulationStarted(object? sender, object e)
    {
        Use();
        travels = false;
        chosen = null;
        bool atTop = Scroller.VerticalOffset <= 0.5;
        bool atEnd = Scroller.VerticalOffset >= Scroller.ScrollableHeight - 2;

        // A page that fits the window is at both ends: which way the stroke went is not told, so it counts for neither.
        strokePastEnd = atTop == atEnd ? null : atEnd;
    }

    /// <summary>The stroke is over: one that moved nothing went on past the end.</summary>
    /// <param name="sender">The scroller.</param>
    /// <param name="e">Nothing.</param>
    private void Scroller_DirectManipulationCompleted(object? sender, object e)
    {
        if (closed || glides || strokePastEnd is not { } down)
        {
            return;
        }

        strokePastEnd = null;
        bool stayed = down ? Scroller.VerticalOffset >= Scroller.ScrollableHeight - 2 : Scroller.VerticalOffset <= 0.5;
        if (stayed)
        {
            Take(soft.Stroke(down, current > 0, current + 1 < pages.Count, clock.Elapsed));
        }
    }

    /// <summary>The mouse moved over the window: somebody is there.</summary>
    /// <param name="sender">The root.</param>
    /// <param name="e">Where it is.</param>
    private void Root_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var at = e.GetCurrentPoint(null).Position;
        if (mouse is not { } before || before != at)
        {
            mouse = at;
            Use();
        }
    }

    /// <summary>A button of the mouse, a finger or a pen came down: somebody is there.</summary>
    /// <param name="sender">The root.</param>
    /// <param name="e">The press.</param>
    private void Root_PointerPressed(object sender, PointerRoutedEventArgs e) => Use();

    /// <summary>The window's keys (class remarks), before the scroller or a button sees them.</summary>
    /// <param name="sender">The root.</param>
    /// <param name="e">The key.</param>
    private void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        Use();
        if (closed || page is null || IsDown(VirtualKey.Control) || IsDown(VirtualKey.Menu) || IsDown(VirtualKey.Shift) || IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows))
        {
            return;
        }

        int digit = e.Key switch
        {
            >= VirtualKey.Number1 and <= VirtualKey.Number9 => e.Key - VirtualKey.Number1,
            >= VirtualKey.NumberPad1 and <= VirtualKey.NumberPad9 => e.Key - VirtualKey.NumberPad1,
            _ => -1,
        };
        bool inRail = IsInRail(e.OriginalSource as DependencyObject);
        if (glides && !inRail && e.Key is VirtualKey.Up or VirtualKey.Down or VirtualKey.PageUp or VirtualKey.PageDown or VirtualKey.Home or VirtualKey.End)
        {
            // Lost as a turn of the wheel is then (Stage_PointerWheelChanged), and noted like one.
            soft.Ignore(clock.Elapsed);
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case VirtualKey.Escape:
                e.Handled = true;
                CloseRequested?.Invoke(this, EventArgs.Empty);
                return;
            case VirtualKey.Left or VirtualKey.Right:
                page.Step(e.Key == VirtualKey.Left ? -1 : 1);
                e.Handled = true;
                return;
            case VirtualKey.Up or VirtualKey.Down when !inRail:
                Walk(e.Key == VirtualKey.Down ? 1 : -1, e.KeyStatus.WasKeyDown);
                e.Handled = true;
                return;
            case VirtualKey.PageUp or VirtualKey.PageDown when !inRail:
                // Held down it means "to the end", and would leaf through all versions from there.
                e.Handled = !e.KeyStatus.WasKeyDown && Turn(e.Key == VirtualKey.PageDown ? -120 : 120);
                return;
            default:
                if (digit >= 0 && digit < page.Release.Features.Count)
                {
                    GoTo(digit);
                    e.Handled = true;
                }

                return;
        }
    }

    /// <summary>↑ or ↓: to the next stop of the page; where there is none the page scrolls, and past its end the version changes.</summary>
    /// <param name="direction">Positive down, negative up.</param>
    /// <param name="held">Whether the key repeats because it is held down: then it goes on through the page, never past its end.</param>
    private void Walk(int direction, bool held)
    {
        if (page is null || glides)
        {
            return;
        }

        int stories = page.Release.Features.Count;

        // Up out of the middle of a long list of fixes: a little, not past everything just read to the last story.
        bool insideLast = place.AtFixes && Scroller.VerticalOffset > page.OffsetOf(stories) + 40;
        if (place.Next(direction, stories) is { } next && !(direction < 0 && insideLast))
        {
            GoTo(next);
            return;
        }

        if (held || !Turn(-120 * direction))
        {
            chosen = null;
            travels = false;
            Scroller.ChangeView(null, Scroller.VerticalOffset + (direction * LineShare * Scroller.ViewportHeight), null, disableAnimation: !animates);
        }
    }

    /// <summary>Whether a key is held down now.</summary>
    /// <param name="key">The key.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    private static bool IsDown(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    /// <summary>Whether an element is one of the list's rows, or stands in one.</summary>
    /// <param name="element">The element.</param>
    /// <returns><see langword="true"/> for a row.</returns>
    private bool IsInRail(DependencyObject? element)
    {
        for (; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, Rail))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The rows of the list that show, from top to bottom.</summary>
    /// <returns>The rows.</returns>
    private List<SettingsMenuRow> Rows() =>
        [.. versions.SelectMany(version => version.Contents.Visibility == Visibility.Visible ? version.Stops.Prepend(version.Row) : [version.Row])];

    /// <summary>The arrow keys, Home and End go through the rows of the list; Enter and Space press one, as every button.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">The key.</param>
    private void Rail_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var rows = Rows();
        int here = rows.FindIndex(row => row.FocusState != FocusState.Unfocused);
        int next = e.Key switch
        {
            VirtualKey.Down => here + 1,
            VirtualKey.Up => here - 1,
            VirtualKey.Home => 0,
            VirtualKey.End => rows.Count - 1,
            _ => int.MinValue,
        };
        if (here < 0 || next == int.MinValue)
        {
            return;
        }

        // Taken also at the ends of the list: an arrow that went on to the scroller would move the list under the focus.
        e.Handled = true;
        if (next >= 0 && next < rows.Count)
        {
            rows[next].Focus(FocusState.Keyboard);
        }
    }

    /// <summary>
    /// The keyboard comes into the window for the first time. One that opened beside the user's work gets it later, by a click on its
    /// title bar or by Alt+Tab, and WinUI hands it to the first control there is, a row of the list: Page Down and End would then
    /// do nothing to the page the user looks at. A click into the window, or the Tab key, goes where it went.
    /// </summary>
    /// <param name="sender">The root.</param>
    /// <param name="args">Where focus goes, and how.</param>
    private void Root_GettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (hadKeyboard)
        {
            return;
        }

        hadKeyboard = true;
        if (args.FocusState == FocusState.Pointer || args.Direction != FocusNavigationDirection.None || ReferenceEquals(args.NewFocusedElement, Scroller))
        {
            return;
        }

        // On its way already where that is possible, so that no control has it even for a moment. Focus that is handed to the window anew
        // cannot be sent elsewhere (Rail_GettingFocus), and what is sent counts as the program's doing: the page takes it once more.
        args.TrySetNewFocusedElement(Scroller);
        DispatcherQueue.TryEnqueueGuarded(FocusPage);
    }

    /// <summary>The keyboard comes into the list by Tab: at the row of what the page shows, not at the first or last one.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="args">Where focus comes from and goes.</param>
    private void Rail_GettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (args.Direction is not (FocusNavigationDirection.Next or FocusNavigationDirection.Previous) || IsInRail(args.OldFocusedElement))
        {
            return;
        }

        // The innermost mark: the feature in view, or the version itself at the top of its page.
        var row = Rows().LastOrDefault(row => row.IsCurrent);
        if (row is null || ReferenceEquals(row, args.NewFocusedElement))
        {
            return;
        }

        if (!args.TrySetNewFocusedElement(row))
        {
            // Focus that is handed to the window anew cannot be sent elsewhere on its way (SettingsMenuView): the row takes it as
            // soon as it is here.
            DispatcherQueue.TryEnqueueGuarded(() => row.Focus(FocusState.Keyboard));
        }
    }

    /// <summary>A setting changed, here or in Settings: the check box shows it, and the window takes a new theme.</summary>
    /// <param name="sender">The settings, on any thread.</param>
    /// <param name="settings">What is in force now.</param>
    private void Settings_Changed(object? sender, AppSettings settings) => DispatcherQueue.TryEnqueueGuarded(() =>
    {
        if (!closed)
        {
            ShowAfterUpdates.IsChecked = settings.ShowWhatsNew;
            controller.ApplyTheme(ThemeRoot);
        }
    });

    /// <summary>"Show after updates" was switched.</summary>
    /// <param name="sender">The check box.</param>
    /// <param name="e">Nothing.</param>
    private void ShowAfterUpdates_Click(object sender, RoutedEventArgs e)
    {
        bool wanted = ShowAfterUpdates.IsChecked == true;
        controller.Settings.Update(settings => settings with { ShowWhatsNew = wanted });
    }

    /// <summary>"All versions on GitHub" was pressed.</summary>
    /// <param name="sender">The link.</param>
    /// <param name="e">Nothing.</param>
    private void AllVersions_Click(object sender, RoutedEventArgs e) => controller.OpenWebLink(controller.ReleasesPage);

    /// <summary>A tile was pressed: down to its story.</summary>
    /// <param name="sender">The page.</param>
    /// <param name="feature">The feature's number.</param>
    private void Page_TileChosen(object? sender, int feature) => GoTo(feature);

    /// <summary>The page's end was pressed: the older version, or all of them on GitHub.</summary>
    /// <param name="sender">The page.</param>
    /// <param name="e">Nothing.</param>
    private void Page_EndChosen(object? sender, EventArgs e)
    {
        Use();
        if (current + 1 < pages.Count)
        {
            Change(current + 1, WhatsNewPlace.Top);
        }
        else
        {
            controller.OpenWebLink(controller.ReleasesPage);
        }
    }

    /// <summary>The button beside a story was pressed.</summary>
    /// <param name="sender">The page.</param>
    /// <param name="feature">The story's feature.</param>
    private void Page_ActionChosen(object? sender, WhatsNewFeature feature)
    {
        if (feature.Action == WhatsNewAction.Panel)
        {
            controller.ShowPanelFromWhatsNew();
        }
        else
        {
            controller.ShowSettingsCard(feature.Card);
        }
    }

    /// <summary>A link in a text was pressed: a card of Settings, or a page on the web.</summary>
    /// <param name="sender">The page.</param>
    /// <param name="link">The link.</param>
    private void Page_LinkChosen(object? sender, Uri link)
    {
        if (WhatsNewCatalog.SettingsCard(link) is { } card)
        {
            controller.ShowSettingsCard(card);
        }
        else
        {
            controller.OpenWebLink(link);
        }
    }

    /// <summary>A button of a player was pressed.</summary>
    /// <param name="sender">The page.</param>
    /// <param name="e">Nothing.</param>
    private void Page_Used(object? sender, EventArgs e)
    {
        Use();
        StartClock();
    }

    /// <summary>Something on the page began to move.</summary>
    /// <param name="sender">The page.</param>
    /// <param name="e">Nothing.</param>
    private void Page_ClockNeeded(object? sender, EventArgs e) => StartClock();

    /// <summary>A version's rows in the list.</summary>
    /// <param name="Row">The version itself.</param>
    /// <param name="Face">What stands in it.</param>
    /// <param name="Pill">The word "New".</param>
    /// <param name="Date">Its date.</param>
    /// <param name="Contents">What it has, listed while it shows.</param>
    /// <param name="Stops">The rows of <paramref name="Contents"/>: one per feature, then the last part's.</param>
    /// <param name="IsNew">Whether it carries the word "New".</param>
    private sealed record VersionRow(SettingsMenuRow Row, Grid Face, Border Pill, TextBlock Date, StackPanel Contents, IReadOnlyList<SettingsMenuRow> Stops, bool IsNew);
}
