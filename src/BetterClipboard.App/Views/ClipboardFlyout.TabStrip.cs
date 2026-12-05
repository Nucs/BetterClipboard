using BetterClipboard.Core.Presentation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace BetterClipboard.App.Views;

/// <summary>
/// The filter tabs' carousel (All, Pinned, Text, …): the tabs scroll sideways when they do not fit the panel's width, so the
/// panel no longer has to grow for them, and resizing it wider shows more of them.
/// </summary>
/// <remarks>
/// <para>
/// <b>Layout</b> (<c>TabStrip</c> in the XAML): the <see cref="SelectorBar"/> sits in <see cref="TabsScroller"/>, a
/// horizontal <see cref="ScrollViewer"/> that gives it all the width it wants. "&lt;" and "&gt;" (<see cref="TabsBackButton"/>,
/// <see cref="TabsForwardButton"/>) lie over the strip's edges and show only while there is more to that side
/// (<see cref="TabStripScroll.CanScrollBack"/> / <see cref="TabStripScroll.CanScrollForward"/>); the strip is clipped under a
/// shown arrow, so a label never runs beneath one. Where to scroll for each gesture is <see cref="TabStripScroll"/>'s
/// arithmetic.
/// </para>
/// <para>
/// <b>Gestures:</b> an arrow reveals the next tab (held, it keeps going); the mouse wheel scrolls the strip, the usual
/// wheel as well as a tilt wheel; dragging with the left or middle button grabs and pulls it (past a small threshold, so a
/// click still picks a tab); touch pans it natively. A drag on the strip never moves the window while the strip can
/// scroll (<see cref="IsDragSurface"/>); while every tab fits, its empty space still does, as before.
/// </para>
/// <para>
/// <b>A press that leaves its tab is forgotten</b> (<see cref="Tab_PointerExited"/>). A tab is a WinUI <c>ItemContainer</c>,
/// which draws a press as "pressed" (dimmed: <c>UnselectedPressed</c>) until the button comes up over it; the WinUI we ship
/// (2.3.9) never forgets a mouse press when the pointer leaves the tab. So a tab dragged anywhere but sideways along a
/// scrollable strip — down into the list, along a strip where every tab fits, out of the window — stayed grayed out after
/// the drag, and after a right-button drag it also refused every later click: it invokes only once no button is flagged
/// pressed, and its right-button flag never cleared (reproduced on a Windows 11 test desktop, 2026-11-08). WinUI fixed the
/// same thing later (microsoft-ui-xaml PR 16243757, 2026-07-25: <c>ItemContainer</c> resets the press on exit); this
/// does the same for the WinUI we ship, and stays harmless once a WinUI with that fix arrives.
/// </para>
/// <para>
/// <b>A summon</b> starts in the tab the user last chose (ClipboardFlyout.Navigation.cs), so the strip is placed for that
/// tab — at its start when the tab lies in the first screenful, otherwise just far enough to show it
/// (<see cref="PlaceTabStripForShow"/>) — and keeps it in view until the user scrolls the strip.
/// </para>
/// <para>
/// <b>The SelectorBar's template is adjusted twice</b> (<see cref="PrepareTabBarTemplate"/>). It wraps the tabs in an
/// <see cref="ItemsView"/> whose <see cref="ScrollView"/> would claim touch and wheel input at the compositor (it redirects
/// them to its interaction tracker) although it never has anything to scroll here — the outer viewer gives it its full
/// width — so it is silenced. And that ItemsView's <see cref="ItemsRepeater"/> virtualizes (its template sets
/// <c>HorizontalCacheLength="0"</c>): inside a scrolling viewer it realizes only the tabs in view and estimates the rest, so
/// the strip's width changed while scrolling, hidden tabs could not be measured for a step, and screen readers could not
/// reach them (measured 2026-10-01: 9 of 11 tabs realized, steps of a few DIPs, 15 presses to reach the end). It now
/// realizes every tab.
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// The width each arrow covers when its style sets none (<c>TabScrollButtonStyle</c> in App.xaml sets 24): the strip is
    /// clipped by the arrows' own <see cref="FrameworkElement.Width"/>, this only stands in if that is ever unset.
    /// </summary>
    private const double DefaultTabArrowDip = 24;

    /// <summary>
    /// How many viewports' width the tab bar's <see cref="ItemsRepeater"/> keeps realized around the visible part (its
    /// <see cref="ItemsRepeater.HorizontalCacheLength"/>): far more than a dozen short tabs can ever span, so every tab is
    /// laid out — measurable, focusable and visible to screen readers — however far the strip is scrolled. A handful of
    /// tab elements costs nothing to keep.
    /// </summary>
    private const double TabRealizationViewports = 64;

    /// <summary>
    /// Where the last animated scroll of the strip is heading, or <see langword="null"/> when none is running. Arrow
    /// repeats and quick wheel notches step from here instead of from the offset an animation has reached so far, so they
    /// add up instead of repeating the same step.
    /// </summary>
    private double? tabsScrollTarget;

    /// <summary>The pointer of the strip drag in progress (pressed, maybe not moving yet), or <see langword="null"/>.</summary>
    private uint? tabPanPointerId;

    /// <summary>The pointer's position in <see cref="TabsScroller"/> at the press, in DIPs (the viewer itself never moves).</summary>
    private double tabPanStartX;

    /// <summary>The strip's offset at the press.</summary>
    private double tabPanStartOffset;

    /// <summary>Whether the press passed the threshold and now pulls the strip (the pointer is captured).</summary>
    private bool tabPanning;

    /// <summary>
    /// The tab the drag's press landed on, or <see langword="null"/> (the strip's empty space): it has taken the press as
    /// the start of a click, and must be told to forget it when the drag takes over (<see cref="TakeOverTabPress"/>).
    /// </summary>
    private SelectorBarItem? tabPanPressedTab;

    /// <summary>
    /// The tab the mouse's left or right button was last pressed on, while that press may still be the start of a click
    /// there; <see langword="null"/> once the press ended — released or cancelled inside the strip
    /// (<see cref="TabsScroller_PointerEnded"/>), or forgotten because the pointer left the tab
    /// (<see cref="Tab_PointerExited"/>).
    /// </summary>
    /// <remarks>
    /// Why it is kept: only this tab can be holding a press, so only its exit needs the reset (<see cref="ForgetTabPress"/>);
    /// a drag that merely crosses other tabs on its way leaves them alone. The middle button never counts: a tab ignores it.
    /// </remarks>
    private SelectorBarItem? heldTab;

    /// <summary>
    /// The clip last given to <see cref="TabsScroller"/> (left inset, right inset, width, height), or <see langword="null"/>
    /// for none: <see cref="UpdateTabArrows"/> runs on every frame of a scroll, and an unchanged clip is not set again.
    /// </summary>
    private (double Left, double Right, double Width, double Height)? appliedTabClip;

    /// <summary>
    /// Whether the strip is still where the last summon put it (<see cref="PlaceTabStripForShow"/>). While it is, the strip
    /// keeps the selected tab in view by itself whenever its width or the tabs' width changes (<see cref="OnTabStripLayoutChanged"/>);
    /// the first scroll of the strip — an arrow, the wheel, a drag, the glide to a newly selected tab — ends that
    /// (<see cref="ScrollTabsTo"/>), because from then on the strip is where the user wants it.
    /// </summary>
    /// <remarks>
    /// Why it is needed: a summon may start in any tab (the one last chosen), and the strip is placed for it while the
    /// panel is hidden, sometimes before the tabs are laid out (a summon before the warm-up) or before the panel has its
    /// final width (another monitor's scale, a tab that appears a moment later). Placing it once would leave the selected
    /// tab half under an arrow in those cases.
    /// </remarks>
    private bool tabStripFollowsSelection;

    /// <summary>Whether the tabs are wider than the strip, so anything can scroll at all.</summary>
    private bool IsTabStripScrollable => TabsScroller.ScrollableWidth > TabStripScroll.EdgeTolerance;

    /// <summary>
    /// The offset the strip is at or heading to (<see cref="tabsScrollTarget"/>), the base of the next arrow step or wheel
    /// notch.
    /// </summary>
    private double TabsBaseOffset => tabsScrollTarget ?? TabsScroller.HorizontalOffset;

    /// <summary>The strip width each arrow covers while it shows: its own width (<c>TabScrollButtonStyle</c>).</summary>
    private double TabArrowWidth => double.IsFinite(TabsBackButton.Width) && TabsBackButton.Width > 0 ? TabsBackButton.Width : DefaultTabArrowDip;

    /// <summary>
    /// Wires the carousel up (from the constructor, once): arrows follow every change of offset, extent or viewport; the
    /// wheel, drags and bring-into-view requests get their handlers, and every tab's exit is watched for a press it must
    /// forget (<see cref="Tab_PointerExited"/>).
    /// </summary>
    /// <remarks>
    /// Several triggers because no single one covers everything: <see cref="ScrollViewer.ViewChanged"/> fires for scrolling
    /// but not for a tab appearing or the panel being resized (the extent or viewport changes, the offset may not), and the
    /// <see cref="ScrollViewer.ScrollableWidthProperty"/> callback fires for those but not for scrolling. The two
    /// <see cref="FrameworkElement.SizeChanged"/> events back the callback up (the viewer's own one also re-cuts the clip,
    /// which follows its size, and the bar's follows a tab appearing): they come after the layout pass, when
    /// <see cref="ScrollViewer.ScrollableWidth"/> is already current. <see cref="UpdateTabArrows"/> is cheap and idempotent,
    /// so a change reported twice costs nothing. The size events (and the bar's load) also re-place a strip that still
    /// follows its selected tab (<see cref="OnTabStripLayoutChanged"/>); the property callback does not, since it runs in
    /// the middle of a layout pass, where a scroll request has no place.
    /// </remarks>
    private void InitializeTabStrip()
    {
        TabsScroller.ViewChanged += TabsScroller_ViewChanged;
        TabsScroller.RegisterPropertyChangedCallback(ScrollViewer.ScrollableWidthProperty, (_, _) => UpdateTabArrows());
        TabsScroller.SizeChanged += (_, _) => OnTabStripLayoutChanged();
        Filters.SizeChanged += (_, _) => OnTabStripLayoutChanged();
        Filters.Loaded += (_, _) =>
        {
            PrepareTabBarTemplate();
            OnTabStripLayoutChanged();
        };

        // handledEventsToo: the SelectorBar's item containers may mark a wheel turn handled although nothing scrolled.
        // On the bar, not on the viewer: the bar comes first on the route, so marking the turn handled here keeps the
        // viewer's own wheel handling from scrolling a second time (it skips handled turns). The arrows lie beside the
        // viewer, not inside it, so they forward their turns themselves.
        Filters.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(TabStrip_PointerWheelChanged), handledEventsToo: true);
        TabsBackButton.PointerWheelChanged += TabStrip_PointerWheelChanged;
        TabsForwardButton.PointerWheelChanged += TabStrip_PointerWheelChanged;
        Filters.BringIntoViewRequested += Filters_BringIntoViewRequested;

        // handledEventsToo: a press on a tab may be marked handled by its container, and the drag must still start there.
        TabsScroller.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(TabsScroller_PointerPressed), handledEventsToo: true);
        TabsScroller.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(TabsScroller_PointerMoved), handledEventsToo: true);
        TabsScroller.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(TabsScroller_PointerEnded), handledEventsToo: true);
        TabsScroller.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(TabsScroller_PointerEnded), handledEventsToo: true);
        TabsScroller.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(TabsScroller_PointerCaptureLost), handledEventsToo: true);

        // On each tab, not once on the bar: WinUI raises PointerExited on every element the pointer leaves, one by one (the
        // test desktop's log showed one exit per tab crossed), and the tab itself is the element that must forget the press.
        // The tabs are the XAML's fixed set — the ones not wanted right now are only collapsed — so wiring them here, once,
        // covers every tab that can ever show.
        foreach (var tab in Filters.Items)
        {
            tab.PointerExited += Tab_PointerExited;
        }
    }

    /// <summary>
    /// Puts the strip where a summon shows it, without animating: at its start, or — when the tab the summon starts in
    /// lies beyond the first screenful — scrolled just far enough that this tab is wholly visible. Forgets any scroll still
    /// heading elsewhere and any drag, and makes the strip follow its selected tab until the user scrolls it
    /// (<see cref="tabStripFollowsSelection"/>).
    /// </summary>
    private void PlaceTabStripForShow()
    {
        tabsScrollTarget = null;
        EndTabPan(focusSearch: false);
        tabStripFollowsSelection = true;
        PlaceTabStrip();
        UpdateTabArrows();
    }

    /// <summary>
    /// Scrolls the strip, without animating, to where the selected tab is wholly between the arrows, measured from the
    /// strip's start rather than from where it is now — so the same tab always ends up at the same place, whatever the
    /// strip did during the last use of the panel. Before the tabs are laid out it goes to the start;
    /// <see cref="OnTabStripLayoutChanged"/> calls again once they are.
    /// </summary>
    private void PlaceTabStrip()
    {
        double target = 0;
        if (Filters.SelectedItem is { } selected && selected.ActualWidth > 0 && IsTabStripScrollable)
        {
            double left = selected.TransformToVisual(Filters).TransformPoint(default).X;
            var extent = new TabExtent(left, left + selected.ActualWidth);
            target = TabStripScroll.Reveal(extent, 0, TabsScroller.ViewportWidth, TabsScroller.ScrollableWidth, TabArrowWidth);
        }

        TabsScroller.ChangeView(target, null, null, disableAnimation: true);
    }

    /// <summary>
    /// The strip's width or the tabs' total width changed (the panel was resized, a tab appeared or disappeared, the tabs
    /// were laid out for the first time): a strip that still follows its selected tab is placed again, and the arrows
    /// follow.
    /// </summary>
    private void OnTabStripLayoutChanged()
    {
        if (tabStripFollowsSelection)
        {
            PlaceTabStrip();
        }

        UpdateTabArrows();
    }

    /// <summary>
    /// Shows or hides each arrow by whether there is more to its side, and clips the strip under the arrows that show (so
    /// no tab label runs beneath one, and nothing under an arrow can be clicked by mistake).
    /// </summary>
    private void UpdateTabArrows()
    {
        double offset = TabsScroller.HorizontalOffset;
        bool back = TabStripScroll.CanScrollBack(offset);
        bool forward = TabStripScroll.CanScrollForward(offset, TabsScroller.ScrollableWidth);
        TabsBackButton.Visibility = back ? Visibility.Visible : Visibility.Collapsed;
        TabsForwardButton.Visibility = forward ? Visibility.Visible : Visibility.Collapsed;

        double width = TabsScroller.ActualWidth, height = TabsScroller.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return; // not laid out yet: SizeChanged comes back here
        }

        (double Left, double Right, double Width, double Height)? clip = back || forward
            ? (back ? TabArrowWidth : 0, forward ? TabArrowWidth : 0, width, height)
            : null;
        if (clip == appliedTabClip)
        {
            return; // the same arrows at the same size: nothing to re-cut (this runs on every frame of a scroll)
        }

        appliedTabClip = clip;
        TabsScroller.Clip = clip is { } cut
            ? new RectangleGeometry { Rect = new Rect(cut.Left, 0, Math.Max(0, cut.Width - cut.Left - cut.Right), cut.Height) }
            : null;
    }

    /// <summary>The strip scrolled (by any gesture, or an animation step): arrows follow, a finished animation is forgotten.</summary>
    /// <param name="sender">The viewer.</param>
    /// <param name="e">Whether more of this scroll is coming.</param>
    private void TabsScroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (!e.IsIntermediate)
        {
            tabsScrollTarget = null;
        }

        UpdateTabArrows();
    }

    /// <summary>"&lt;": reveal the previous tab hidden on the left (repeats while held).</summary>
    /// <param name="sender">The arrow.</param>
    /// <param name="e">Click data.</param>
    private void TabsBackButton_Click(object sender, RoutedEventArgs e) => StepTabs(forward: false);

    /// <summary>"&gt;": reveal the next tab hidden on the right (repeats while held).</summary>
    /// <param name="sender">The arrow.</param>
    /// <param name="e">Click data.</param>
    private void TabsForwardButton_Click(object sender, RoutedEventArgs e) => StepTabs(forward: true);

    /// <summary>Scrolls the strip by one tab (<see cref="TabStripScroll.Step"/>), animated.</summary>
    /// <param name="forward"><see langword="true"/> towards the last tab.</param>
    private void StepTabs(bool forward)
    {
        double target = TabStripScroll.Step(MeasureTabExtents(), TabsBaseOffset, TabsScroller.ViewportWidth, TabsScroller.ScrollableWidth, TabArrowWidth, forward);
        ScrollTabsTo(target, animate: true);
    }

    /// <summary>
    /// Scrolls the strip so the selected tab lies wholly between the arrows (<see cref="TabStripScroll.Reveal"/>): for a
    /// selection made from code, which unlike a click or a key brings nothing into view by itself.
    /// </summary>
    /// <param name="animate">Glide there (the panel is open) or jump (it is being prepared for showing).</param>
    private void RevealSelectedTab(bool animate)
    {
        if (Filters.SelectedItem is not { } selected || selected.ActualWidth <= 0 || !IsTabStripScrollable)
        {
            return; // not laid out yet, or nothing to scroll
        }

        double left = selected.TransformToVisual(Filters).TransformPoint(default).X;
        var extent = new TabExtent(left, left + selected.ActualWidth);
        ScrollTabsTo(TabStripScroll.Reveal(extent, TabsBaseOffset, TabsScroller.ViewportWidth, TabsScroller.ScrollableWidth, TabArrowWidth), animate);
    }

    /// <summary>
    /// A tab the user picked with a click: glides the strip until the tab lies wholly between the arrows, as WinUI's own
    /// bring-into-view did while the click gave the tab the focus (an ItemsView brings a clicked item into view only when it
    /// took the focus, microsoft-ui-xaml <c>ItemsView::SetFocusElementIndex</c>; the search box keeps it since 2026-11-21,
    /// ClipboardFlyout.SearchFocus.cs).
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="RevealSelectedTab"/>, it leaves a strip alone when the tab shows whole already: going through
    /// <see cref="ScrollTabsTo"/> would end <see cref="tabStripFollowsSelection"/> at every click on a tab in view, where
    /// WinUI's bring-into-view did nothing.
    /// </remarks>
    private void RevealClickedTab()
    {
        if (Filters.SelectedItem is not { } selected || selected.ActualWidth <= 0 || !IsTabStripScrollable)
        {
            return; // not laid out yet, or nothing to scroll
        }

        double left = selected.TransformToVisual(Filters).TransformPoint(default).X;
        var extent = new TabExtent(left, left + selected.ActualWidth);
        double target = TabStripScroll.Reveal(extent, TabsBaseOffset, TabsScroller.ViewportWidth, TabsScroller.ScrollableWidth, TabArrowWidth);
        if (Math.Abs(TabStripScroll.Clamp(target, TabsScroller.ScrollableWidth) - TabsBaseOffset) > TabStripScroll.EdgeTolerance)
        {
            ScrollTabsTo(target, animate: true);
        }
    }

    /// <summary>
    /// The visible tabs' extents in the strip's content (<see cref="Filters"/>' own coordinates, which do not move while the
    /// strip scrolls). Collapsed tabs and tabs not laid out yet are left out.
    /// </summary>
    /// <returns>The extents, in tab order.</returns>
    private List<TabExtent> MeasureTabExtents()
    {
        var extents = new List<TabExtent>(Filters.Items.Count);
        foreach (var tab in Filters.Items)
        {
            if (tab.Visibility != Visibility.Visible || tab.ActualWidth <= 0)
            {
                continue;
            }

            double left = tab.TransformToVisual(Filters).TransformPoint(default).X;
            extents.Add(new TabExtent(left, left + tab.ActualWidth));
        }

        return extents;
    }

    /// <summary>
    /// Scrolls the strip to <paramref name="offset"/> (clamped). Animated scrolls remember their target
    /// (<see cref="tabsScrollTarget"/>) until they finish; a target the strip is at or heading to already is left alone.
    /// </summary>
    /// <param name="offset">The wanted offset.</param>
    /// <param name="animate">Glide (arrows, wheel) or jump (a drag follows the pointer directly).</param>
    private void ScrollTabsTo(double offset, bool animate)
    {
        // Every scroll that comes through here is a gesture or the glide to a tab just selected: from now on the strip is
        // where the user put it, and a later change of its width must not pull it back to where the summon placed it.
        tabStripFollowsSelection = false;
        double target = TabStripScroll.Clamp(offset, TabsScroller.ScrollableWidth);
        if (Math.Abs(target - TabsBaseOffset) <= TabStripScroll.EdgeTolerance)
        {
            return;
        }

        tabsScrollTarget = animate ? target : null;
        TabsScroller.ChangeView(target, null, null, disableAnimation: !animate);
    }

    /// <summary>
    /// A wheel turn over the strip or its arrows scrolls it (<see cref="TabStripScroll.Wheel"/>); quick notches add up.
    /// While every tab fits, the turn is left alone: there is nothing to scroll.
    /// </summary>
    /// <param name="sender">The SelectorBar or an arrow.</param>
    /// <param name="e">Wheel data.</param>
    private void TabStrip_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!IsTabStripScrollable)
        {
            return;
        }

        var properties = e.GetCurrentPoint(TabsScroller).Properties;
        if (properties.MouseWheelDelta != 0)
        {
            ScrollTabsTo(TabStripScroll.Wheel(TabsBaseOffset, properties.MouseWheelDelta, properties.IsHorizontalMouseWheel, TabsScroller.ScrollableWidth), animate: true);
        }

        // Handled even at an end: a turn over the strip is the strip's, nothing else in the panel should act on it.
        e.Handled = true;
    }

    /// <summary>
    /// A tab asked to be brought into view (it was clicked, or got the focus): widen the request by an arrow's width on each
    /// side before the viewer acts on it, so the tab ends up clear of the arrows instead of half under one.
    /// </summary>
    /// <param name="sender">The SelectorBar (between the bar's own scroller, which passes the request on, and <see cref="TabsScroller"/>).</param>
    /// <param name="args">The request; its rect is in its target element's coordinates, so it is widened there.</param>
    private void Filters_BringIntoViewRequested(UIElement sender, BringIntoViewRequestedEventArgs args)
    {
        var rect = args.TargetRect;
        if (args.Handled || rect.Width <= 0 || !IsTabStripScrollable)
        {
            return;
        }

        double arrow = TabArrowWidth;
        args.TargetRect = new Rect(rect.X - arrow, rect.Y, rect.Width + (2 * arrow), rect.Height);
    }

    /// <summary>
    /// A mouse press on the strip: a left or right press on a tab is remembered (<see cref="heldTab"/>), whatever the strip
    /// can do, so the tab forgets it if the pointer leaves before the release (<see cref="Tab_PointerExited"/>). A left or
    /// middle press on the scrollable strip may also start a drag that pulls it; nothing is captured yet, so a click without
    /// travel still reaches the tab and picks it.
    /// </summary>
    /// <param name="sender">The viewer.</param>
    /// <param name="e">Pointer data.</param>
    private void TabsScroller_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        // A press that may become a click on a tab: while it is under way, the selection its release makes is the user's
        // (ClipboardFlyout.TabChoice.cs). Recorded before the release, which selects inside the tab's own handling.
        NoteSelectingPress(e);

        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse)
        {
            // Before the drag's checks below, which leave out the right button and a strip where every tab fits: both can
            // leave a tab holding a press. Left and right only, like the tab itself, which ignores the other buttons.
            var buttons = e.GetCurrentPoint(TabsScroller).Properties;
            heldTab = buttons.IsLeftButtonPressed || buttons.IsRightButtonPressed ? FindTab(e.OriginalSource as DependencyObject) : null;
        }

        // A press on a tab leaves the keyboard focus in the search box (ClipboardFlyout.SearchFocus.cs), and the tab is
        // remembered instead: the Menu key opens its menu, and Left and Right switch tabs, as while the tab had the focus.
        // Not for the middle button, which a tab ignores (it only pulls the strip).
        if (!e.GetCurrentPoint(TabsScroller).Properties.IsMiddleButtonPressed && FindTab(e.OriginalSource as DependencyObject) is { } pressedTab)
        {
            NoteTabPressed(pressedTab);
        }

        if (tabPanPointerId is not null || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || !IsTabStripScrollable)
        {
            return; // touch and pen pan natively; with every tab in view there is nothing to pull
        }

        var point = e.GetCurrentPoint(TabsScroller);
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed)
        {
            return; // the right button opens menus
        }

        tabPanPointerId = e.Pointer.PointerId;
        tabPanStartX = point.Position.X;
        tabPanStartOffset = TabsScroller.HorizontalOffset;
        tabPanning = false;
        tabPanPressedTab = FindTab(e.OriginalSource as DependencyObject);
    }

    /// <summary>
    /// Past the threshold the drag takes the press over (<see cref="TakeOverTabPress"/>) and pulls the strip with the
    /// pointer (<see cref="TabStripScroll.Drag"/>).
    /// </summary>
    /// <param name="sender">The viewer.</param>
    /// <param name="e">Pointer data.</param>
    private void TabsScroller_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (tabPanPointerId != e.Pointer.PointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(TabsScroller);
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed)
        {
            // The release went somewhere else (a menu opened, the window lost the pointer): this drag is over.
            EndTabPan(focusSearch: tabPanning);
            return;
        }

        double travel = point.Position.X - tabPanStartX;
        if (!tabPanning)
        {
            // The system's drag threshold, like the window drag: a click stays a click.
            if (Math.Abs(travel) <= DragThresholdDip)
            {
                return;
            }

            if (!TakeOverTabPress(e.Pointer))
            {
                // No capture, no drag: the press stays the tab's (its release may still pick it, like any click).
                tabPanPointerId = null;
                tabPanPressedTab = null;
                return;
            }

            tabPanning = true;
            tabsScrollTarget = null;
        }

        ScrollTabsTo(TabStripScroll.Drag(tabPanStartOffset, travel, TabsScroller.ScrollableWidth), animate: false);
        e.Handled = true;
    }

    /// <summary>
    /// Moves the drag's pointer capture to <see cref="TabsScroller"/>, making the pressed tab forget the press on the way.
    /// </summary>
    /// <param name="pointer">The dragging pointer (pressed).</param>
    /// <returns><see langword="true"/> when the viewer holds the capture.</returns>
    /// <remarks>
    /// <para>
    /// The capture is what keeps the press from picking a tab: tabs select on the button's release (WinUI's ItemsView acts
    /// on <c>PointerReleased</c>, microsoft-ui-xaml <c>ItemsViewInteractions.cpp</c>), and with the viewer holding the
    /// capture the release never reaches the tab.
    /// </para>
    /// <para>
    /// The hand-over goes through the tab, because <c>PointerCaptureLost</c> is where a tab (an <c>ItemContainer</c>)
    /// forgets a press, resetting its pressed and pointer-over state (<see cref="ForgetTabPress"/> uses the same event).
    /// Capturing on the viewer alone left the tab without any event: it stayed drawn pressed after the drag (seen in the
    /// live test's captures, 2026-10-01), and a later release over it, from a press elsewhere, would still have picked it.
    /// </para>
    /// <para>
    /// What runs in practice is the second half: WinUI never moves a capture from one element to another
    /// (microsoft-ui-xaml <c>PointerInputProcessor::SetPointerCapture</c> refuses while another element holds the pointer),
    /// so the viewer's first attempt fails while the tab holds the capture; the tab gives it back — which raises
    /// <c>PointerCaptureLost</c> on it — and the viewer captures alone. The test desktop's log showed exactly that order,
    /// with the tab back in its normal look before the strip moved (2026-11-08). The first attempt stays for a WinUI that
    /// would let a capture be taken over: the tab then loses it to the viewer, with the same event, so the hand-over can
    /// never cost the drag itself.
    /// </para>
    /// </remarks>
    private bool TakeOverTabPress(Pointer pointer)
    {
        bool tabCaptured = tabPanPressedTab?.CapturePointer(pointer) ?? false;
        if (TabsScroller.CapturePointer(pointer))
        {
            return true;
        }

        if (!tabCaptured)
        {
            return false;
        }

        tabPanPressedTab!.ReleasePointerCapture(pointer);
        return TabsScroller.CapturePointer(pointer);
    }

    /// <summary>
    /// Release or cancel ends the drag; a drag that pulled the strip hands the keyboard back to the search box. A press that
    /// ends inside the strip also ends the tab's hold on it (<see cref="heldTab"/>), once neither the left nor the right
    /// button is still down.
    /// </summary>
    /// <param name="sender">The viewer.</param>
    /// <param name="e">Pointer data.</param>
    private void TabsScroller_PointerEnded(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse)
        {
            // Released over its tab, the press was the tab's to finish (it picked the tab or, for the right button, did
            // nothing); released over another tab or cancelled, the tab already forgot it on the way out or in its own
            // cancel. Either way nothing is left to forget — unless the other button is still held: a left press with a
            // right click in between is still the left button's.
            var buttons = e.GetCurrentPoint(TabsScroller).Properties;
            if (!buttons.IsLeftButtonPressed && !buttons.IsRightButtonPressed)
            {
                heldTab = null;
            }
        }

        if (tabPanPointerId != e.Pointer.PointerId)
        {
            return;
        }

        bool pulled = tabPanning;
        EndTabPan(focusSearch: pulled);
        if (pulled)
        {
            // The release belongs to the drag: no tab under the pointer acts on it.
            e.Handled = true;
        }
    }

    /// <summary>
    /// The viewer lost the drag's capture (Windows took it, or the panel hid): the drag ends. A tab losing its capture to
    /// the viewer — the hand-over at the drag's start (<see cref="TakeOverTabPress"/>) — bubbles here too and is ignored.
    /// </summary>
    /// <param name="sender">The viewer.</param>
    /// <param name="e">Pointer data; its original source is the element that lost the capture.</param>
    private void TabsScroller_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, TabsScroller))
        {
            TabsScroller_PointerEnded(sender, e);
        }
    }

    /// <summary>
    /// The pointer left a tab: when that tab holds the mouse's press (<see cref="heldTab"/>), it forgets it now
    /// (<see cref="ForgetTabPress"/>), as a newer WinUI's own tab does on its exit. The release then comes elsewhere — over
    /// the list, another tab, outside the window — and no longer leaves this tab drawn pressed (grayed out) or, after a
    /// right-button drag, deaf to every later click.
    /// </summary>
    /// <param name="sender">The tab the pointer left.</param>
    /// <param name="e">Pointer data.</param>
    /// <remarks>
    /// Consequence for the gesture: a press that leaves its tab and comes back is no click any more — releasing it over the
    /// tab picks nothing, as with WinUI's fixed tab (microsoft-ui-xaml PR 16243757), where the same exit ends the press.
    /// During a drag that pulls the strip no tab gets an exit (the viewer holds the capture, and WinUI then raises exits on
    /// the capturing element's chain only); the drag's own hand-over already made the tab forget (<see cref="TakeOverTabPress"/>).
    /// Touch and pen are left alone: the tab forgets those on its own exit already.
    /// </remarks>
    private void Tab_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (heldTab is not { } tab || !ReferenceEquals(sender, tab) || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse)
        {
            return; // a hover leaving a tab, a tab that holds no press, or touch and pen
        }

        // Cleared first: forgetting raises PointerCaptureLost, which bubbles through the strip's own handlers.
        heldTab = null;
        ForgetTabPress(tab, e.Pointer);
    }

    /// <summary>
    /// Makes a tab forget a mouse press it took as the start of a click: the tab captures the pointer and gives the capture
    /// straight back, and the <c>PointerCaptureLost</c> that this raises on the tab is where WinUI's <c>ItemContainer</c>
    /// resets its pressed and pointer-over state (<c>OnPointerCaptureLost</c> → <c>ProcessPointerCanceled</c>,
    /// microsoft-ui-xaml <c>ItemContainer.cpp</c>) — the only public way in: the state itself is private.
    /// </summary>
    /// <param name="tab">The tab holding the press.</param>
    /// <param name="pointer">The pointer that pressed it (still down: a press ends when the button comes up).</param>
    /// <remarks>
    /// <para>
    /// The capture is given back at once, so nothing that follows changes: the release still goes wherever the pointer is
    /// (no element holds the capture). The event bubbles through the strip's handlers on its way, which ignore it
    /// (<see cref="TabsScroller_PointerCaptureLost"/> acts only on the viewer's own loss).
    /// </para>
    /// <para>
    /// The capture fails — and nothing is reset, nor needs to be — when WinUI has already seen the button come up (the
    /// release reached the element under the pointer, so the tab held no press any more) or another element holds the
    /// pointer (then no exit reaches a tab at all). It throws for a tab that cannot be hit, one collapsed while pressed
    /// (WinUI's <c>CUIElement::CapturePointer</c> returns E_INVALIDARG for an element that is not hit-test visible); such a
    /// tab shows nothing, and a click on it with the same button, once it shows again, ends the press it kept.
    /// </para>
    /// </remarks>
    private static void ForgetTabPress(SelectorBarItem tab, Pointer pointer)
    {
        try
        {
            if (tab.CapturePointer(pointer))
            {
                tab.ReleasePointerCapture(pointer);
            }
        }
        catch (ArgumentException)
        {
            // Not hit-test visible (collapsed while pressed): see the remarks. Never let a pointer event handler throw.
        }
    }

    /// <summary>Ends the strip drag, if any, releasing the capture.</summary>
    /// <param name="focusSearch">Give the search box the keyboard back (typing must keep filtering after a drag).</param>
    private void EndTabPan(bool focusSearch)
    {
        if (tabPanPointerId is null)
        {
            return;
        }

        // Clear first: releasing the capture raises PointerCaptureLost, which comes back here.
        bool captured = tabPanning;
        tabPanPointerId = null;
        tabPanning = false;
        tabPanPressedTab = null;
        if (captured)
        {
            TabsScroller.ReleasePointerCaptures();
        }

        if (focusSearch && IsOpen)
        {
            SearchBox.Focus(FocusState.Programmatic);

            // The press that started the drag was no click on its tab: the Menu key goes back to the selected card.
            ForgetClickedTab();
        }
    }

    /// <summary>The filter tab an element belongs to (itself or an ancestor inside the strip), or <see langword="null"/>.</summary>
    /// <param name="element">The pressed element (an event's original source).</param>
    /// <returns>The tab, or <see langword="null"/> for the strip's empty space or anything outside it.</returns>
    private SelectorBarItem? FindTab(DependencyObject? element)
    {
        for (var current = element; current is not null && !ReferenceEquals(current, TabsScroller); current = VisualTreeHelper.GetParent(current))
        {
            if (current is SelectorBarItem tab)
            {
                return tab;
            }
        }

        return null;
    }

    /// <summary>
    /// Adjusts the SelectorBar's template for life inside <see cref="TabsScroller"/> (once its template exists, on
    /// <see cref="FrameworkElement.Loaded"/>):
    /// <list type="bullet">
    /// <item>its own scroller (<see cref="ItemsView.ScrollView"/>) gives up the input it would otherwise claim — touch, pen
    /// and the wheel, which it redirects to its compositor-side interaction tracker — and scrolls in no direction. It never
    /// has anything to scroll here (the outer viewer gives the bar its full width), so nothing is lost; left alone it would
    /// swallow the gestures meant for <see cref="TabsScroller"/>;</item>
    /// <item>its <see cref="ItemsRepeater"/> realizes every tab (<see cref="TabRealizationViewports"/>) instead of only those
    /// in view, so the strip's width is exact and every tab can be measured, focused and read out.</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// Keyboard input is left to the inner scroller: the bar's arrow-key navigation between tabs is the ItemsView's own. A
    /// template without these parts (a future WinUI) is left as it is: the carousel then still scrolls, with the old
    /// template's flaws (estimated width while scrolling, gestures possibly taken by the inner scroller).
    /// </remarks>
    private void PrepareTabBarTemplate()
    {
        if (FindDescendant<ItemsView>(Filters) is not { } items)
        {
            return;
        }

        if (items.ScrollView is { } inner)
        {
            inner.HorizontalScrollMode = ScrollingScrollMode.Disabled;
            inner.VerticalScrollMode = ScrollingScrollMode.Disabled;
            inner.ZoomMode = ScrollingZoomMode.Disabled;
            inner.IgnoredInputKinds = ScrollingInputKinds.Touch | ScrollingInputKinds.Pen | ScrollingInputKinds.MouseWheel;
        }

        if (FindDescendant<ItemsRepeater>(items) is { } repeater)
        {
            repeater.HorizontalCacheLength = TabRealizationViewports;
        }
    }
}
