using System.Diagnostics;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;
using BetterClipboard.Windows.Input;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace BetterClipboard.App.Views;

/// <summary>
/// Getting around the panel: the tab a summon starts in (the one the user last chose), the row every load selects (the
/// newest copy, below the pinned rows when they come first), the arrow keys beyond plain Up and Down (Left and Right through
/// the tabs in a circle, Up from the top row into the groups column), and the mouse selecting the row it is over.
/// </summary>
/// <remarks>
/// <para>
/// <b>The remembered tab</b> (<see cref="rememberedTab"/>, saved as <see cref="AppSettings.LastTab"/>). Only a choice of
/// the user's changes it: a click on a tab, a Left or Right key, a screen reader's select. Every summon — and the hidden
/// panel that waits for it — starts there (<see cref="ResetViewForShow"/>); while that tab cannot be shown (ShareX gone,
/// its setting off, another app's tab not ready yet after a start) the summon starts in "All" without forgetting it, and
/// the hidden panel goes back to it when it returns (<see cref="ReturnToRememberedTabWhileConcealed"/>). The groups shown
/// and the search text are not remembered: a summon still starts over the whole history with an empty search box.
/// </para>
/// <para>
/// <b>Always open in All</b> (Settings › Panel, <see cref="AppSettings.AlwaysOpenInAll"/>, off by default; CLAUDE.md
/// §2.70). While it is on, every close of the panel — a paste, a copy, a command run, Esc, the shortcut again, a click
/// elsewhere — sends the remembered tab back to All (<see cref="RememberTabAfterClose"/>), so the next summon starts there
/// whatever tab the panel was in. A pinned panel stays open after a paste and keeps its tab until it closes. Turned on
/// while the panel is closed, the setting applies at once (<see cref="ApplyAlwaysOpenInAll"/>).
/// </para>
/// <para>
/// <b>The armed card</b> (<see cref="ArmCard"/>, rule: <see cref="PanelNavigation.ArmedRow{T}"/>). Every load of the list —
/// a summon, a search, another tab, another group — selects the newest copy, the card a plain Enter pastes. With pinned
/// cards listed first (<see cref="AppSettings.PinnedOnTop"/>, the default) that is the first card below them, not the top
/// pin: Win+V and Enter paste the copy just made, and Up from it goes to the lowest pin (user report, 2026-11-08).
/// </para>
/// <para>
/// <b>Where the list stands then</b> (rule: <see cref="PanelNavigation.PinsOutOfView"/>). While it shows the plain history —
/// Win+V, any tab, a search cleared, a group view left — the armed card stands at the top and the pins above it are out of
/// view: scrolling up or Up shows them (user request, 2026-11-15). A short list gets just enough empty room below its last
/// card for that (<see cref="ScrollPinsOutOfView"/>). A search or a group view stands at its top with the pins in view, and
/// stops just low enough to show the armed card whole when the pins push it out of the top's view
/// (<see cref="ScrollToTopShowing"/>).
/// </para>
/// <para>
/// <b>The arrow keys</b> (rules: <see cref="PanelNavigation"/>). The search box keeps the keyboard focus the whole time, so
/// every key is routed here from <see cref="Root_PreviewKeyDown"/>. Up and Down move through the rows. Left and Right
/// select the previous and the next tab, wrapping around at both ends — unless the search text is being edited, when they
/// move its caret as in any text box. A new press of Up on the top row walks into the groups column (when it is open and
/// has groups), and Right — or the mouse over a row — goes back to the list. While the keys are in the column, the icon
/// they are on wears a ring and the footer says what the keys do and how to get back.
/// </para>
/// <para>
/// <b>Two ways to walk the groups column</b> (<see cref="GroupWalkMode"/>, decided when the keys walk in and kept for
/// that walk). The keys land on what the column highlights — the first group the list shows, or the clipboard icon when
/// it shows none — so walking in changes nothing that is shown. With no group or one group shown, the view then follows
/// the keys: every step shows the group it lands on alone, and Up from the first group shows the whole history again (the
/// clipboard icon). Space or Enter keeps the group the keys are on and goes back to the tabs and the rows
/// (<see cref="SelectGroupAndLeave"/>), and so does a new press of Down on the lowest group. With several
/// groups merged into the list, the keys only move the ring — a step that showed its group alone would throw the merged
/// view away — and Space or Enter adds the group under the ring to the view or takes it out
/// (<see cref="PickGroupAtCursor"/>); there Down stops on the lowest group, and Right is the way back. In both walks
/// Ctrl+P, Del, Shift+Enter and Ctrl+Enter still act on the selected card, and a plain Enter never pastes.
/// </para>
/// <para>
/// <b>The mouse selects the row it is over</b> — once it really moved (<see cref="PointerSelectionGate"/>): rows also come
/// under a mouse that lies still, when the list scrolls or reloads or the panel appears under the cursor, and WinUI reports
/// "pointer entered" for those too. Selecting on them would take the selection from the keyboard, and Enter after a typed
/// search would paste the row under the mouse instead of the best match.
/// </para>
/// <para>
/// <b>Cost.</b> While the mouse owns the selection, nothing of this runs per mouse move: each row reports only the pointer
/// <i>entering</i> it (<see cref="Card_PointerEntered"/>, once per row crossed), which is also the event WinUI's own
/// hover highlight follows, so highlight and selection never disagree. A move handler exists only while the keyboard owns
/// the selection (<see cref="ItemsList_PointerMovedWhileSuspended"/>): it compares the cursor's position with the spot it
/// was on, and takes itself off the list the moment the mouse takes over. Hovering never scrolls the list — a row that
/// peeks in at the bottom would otherwise pull its neighbors under the cursor one after the other.
/// </para>
/// <para>
/// The tabs and the group icons are not selected by hovering, only by a click (or by the keys above).
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// What <see cref="WatchCardPointer"/> stores in a list row's <see cref="FrameworkElement.Tag"/> once the row reports
    /// the pointer entering it. On the row itself rather than in a table here: the mark must belong to the row for as long
    /// as the list keeps it, whatever happens to the managed wrapper that stands for it. Nothing else uses a row's Tag.
    /// </summary>
    private const string CardWatchedTag = "pointer-watched";

    /// <summary>
    /// The tab the user last chose: where a summon starts. Loaded from <see cref="AppSettings.LastTab"/>, written back by
    /// <see cref="SaveRememberedTab"/> when the panel is concealed.
    /// </summary>
    private ClipFilter rememberedTab;

    /// <summary>
    /// Set while <see cref="SelectFilter"/> changes the selected tab, so <see cref="Filters_SelectionChanged"/> can tell a
    /// selection from code (a reset, the fallback when a tab disappears) from a choice of the user's.
    /// </summary>
    private bool selectingFilterFromCode;

    /// <summary>
    /// Whether the arrow keys steer the panel right now rather than text being edited: set by every arrow key the panel
    /// acts on, cleared when the search text changes, a key goes to the search box, or the box is clicked. While it is set,
    /// Left and Right switch tabs even though the box holds text (<see cref="PanelNavigation.HorizontalArrow"/>).
    /// </summary>
    private bool arrowNavigating;

    /// <summary>
    /// Whether Up and Down walk the groups column instead of the rows (<see cref="EnterGroupsNavigation"/> to
    /// <see cref="LeaveGroupsNavigation"/>). How they treat the column is <see cref="groupWalkMode"/>; where they are in
    /// it is <see cref="GroupCursorPosition"/>.
    /// </summary>
    private bool groupsNavigation;

    /// <summary>
    /// How the keys treat the groups column during the walk in progress: every step shows the group it lands on, or the
    /// keys only move and Space or Enter picks. <see cref="PanelNavigation.EnterGroups"/> decides it when the keys walk
    /// in, and it holds until <see cref="LeaveGroupsNavigation"/>, whatever the picks leave shown.
    /// <see cref="GroupWalkMode.Show"/> while the keys are on the rows.
    /// </summary>
    private GroupWalkMode groupWalkMode;

    /// <summary>
    /// The group the keys are on during a walk that picks (<see cref="GroupWalkMode.Pick"/>), or <see langword="null"/>
    /// for the clipboard icon. Stored, because in such a walk the icon the keys are on need not be one of those shown.
    /// By id, not by position: a column reloaded under the keys (a group created, renamed or deleted from an icon's menu)
    /// shifts positions, and the ring must stay on its group. A walk that shows does not use it: there the keys always
    /// stand on the group shown, and deriving the position from that group means the two can never disagree.
    /// </summary>
    private long? pickCursorGroupId;

    /// <summary>
    /// Set while the keys themselves change the groups shown — a step of a walk that shows (<see cref="ShowGroupAt"/>),
    /// a pick (<see cref="PickGroupAtCursor"/>): any other change of the groups shown ends their walk
    /// (<see cref="EndGroupsNavigationUnlessOwnChange"/>).
    /// </summary>
    private bool keysChangingGroups;

    /// <summary>
    /// The key (Space or Enter) whose last press the groups took — a pick, or "keep this group and go back" — or
    /// <see langword="null"/>. While that key stays down, its repeats are the groups' too and do nothing
    /// (<see cref="PickGroupByKey"/>): the press may have ended the walk, and a repeat of Enter that fell through would
    /// paste the selected card, a repeat of Space would type into the search box. A new press of either key decides anew.
    /// </summary>
    private VirtualKey? groupKeyHeld;

    /// <summary>Decides whether the mouse may select the row it is over (it must have really moved since the keyboard or a reload set the selection).</summary>
    private readonly PointerSelectionGate pointerGate = new();

    /// <summary>The one delegate every row's <c>PointerEntered</c> calls (created once: a row is given it once, see <see cref="WatchCardPointer"/>).</summary>
    private PointerEventHandler? cardEnteredHandler;

    /// <summary>
    /// The delegate of the list's move handler, kept so the handler that was added is the one removed
    /// (<see cref="SuspendPointerSelection"/> / <see cref="StopWatchingPointerMoves"/>).
    /// </summary>
    private PointerEventHandler? pointerMovedHandler;

    /// <summary>Whether <see cref="pointerMovedHandler"/> is on the list right now (only while the keyboard owns the selection).</summary>
    private bool watchingPointerMoves;

    /// <summary>
    /// The empty room below the list's last card, in DIPs (<see cref="SetListRoom"/>): what a short list needs for its
    /// newest copy to reach the top with the pins out of view (<see cref="ScrollPinsOutOfView"/>), 0 otherwise. Kept until
    /// the next load or summon positions the list again, which works it out anew.
    /// </summary>
    private double listRoom;

    /// <summary>
    /// The list's bottom padding as the XAML sets it, read the first time <see cref="SetListRoom"/> changes the padding;
    /// <see langword="null"/> until then. The room goes on top of it.
    /// </summary>
    private double? listBottomPadding;

    /// <summary>Whether the groups column can be walked with the arrow keys: it is open and holds at least one group.</summary>
    private bool CanWalkGroups => groupsPaneOpen && ViewModel.Groups.Count > 0;

    /// <summary>
    /// Wires the navigation up (from the constructor, once): reads the remembered tab, and attaches the handlers that tell
    /// when the search text is edited and when the mouse wheel is used over the list. The tab itself is selected by the
    /// first <see cref="ResetViewForShow"/> (the warm-up's, or a summon's).
    /// </summary>
    private void InitializeNavigation()
    {
        // With Always open in All on, the panel starts as if it had just closed: the app may have exited while a tab showed
        // (a pinned panel, or the setting turned on while a tab was open), and LastTab then still names that tab.
        var settings = controller.Settings.Current;
        rememberedTab = PanelNavigation.TabAfterClose(settings.LastTabFilter, settings.AlwaysOpenInAll);

        // handledEventsToo: the list's own scroller handles the wheel (and marks it), and the turn must still count as
        // "the mouse is in use".
        ItemsList.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(ItemsList_PointerWheelChanged), handledEventsToo: true);

        // handledEventsToo: the text box handles the press itself (it places the caret).
        SearchBox.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(SearchBox_PointerPressed), handledEventsToo: true);

        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FlyoutViewModel.SearchText))
            {
                OnSearchTextEdited();
            }
        };

        ViewModel.Reloaded += ViewModel_ReloadedEmpty;
    }

    /// <summary>
    /// Takes back the room below the last card (<see cref="SetListRoom"/>) when a load leaves the list empty: there is no
    /// card to arm then, so <see cref="ArmCard"/> does not run, and the room a short list was given before would stay —
    /// under an empty state in the list's footer, enough to let it scroll.
    /// </summary>
    /// <remarks>
    /// A handler of its own beside the one that arms the card (the constructor's): that one acts only on a list that has
    /// cards, this one only on a list that has none, so their order does not matter.
    /// </remarks>
    /// <param name="sender">The view model.</param>
    /// <param name="e">Unused.</param>
    private void ViewModel_ReloadedEmpty(object? sender, EventArgs e)
    {
        if (ViewModel.Items.Count == 0)
        {
            SetListRoom(0);
        }
    }

    /// <summary>
    /// The tab a summon starts in: the one the user last chose, or "All" while that tab cannot be shown. The remembered
    /// tab itself is left alone, so the panel is back in it once it can be shown again.
    /// </summary>
    /// <returns>The tab to select.</returns>
    private ClipFilter StartFilter() => IsTabAvailable(rememberedTab) ? rememberedTab : ClipFilter.All;

    /// <summary>
    /// Whether a tab shows right now, by the same conditions the <c>Update…Tab</c> methods apply to the tabs of other
    /// apps; the six built-in tabs always show. A tab the user hid (right-click › <i>Hide</i>, every tab but All) does
    /// not, whatever its conditions: a summon then opens in All (ClipboardFlyout.TabArrangement.cs).
    /// </summary>
    /// <param name="filter">The tab's filter.</param>
    /// <returns><see langword="true"/> when the panel has that tab and it is visible (or about to be made visible).</returns>
    private bool IsTabAvailable(ClipFilter filter) => !IsTabHidden(filter) && filter switch
    {
        ClipFilter.ShareX => controller.ShareX.IsInstalled,
        ClipFilter.Snipping => controller.IsSnippingTabAvailable,
        ClipFilter.NotepadPlusPlus => controller.IsNotepadPlusPlusTabAvailable,
        ClipFilter.Run => controller.IsRunTabAvailable,
        ClipFilter.PowerShell => controller.IsPowerShellTabAvailable,
        ClipFilter.Cmd => controller.IsCmdTabAvailable,
        ClipFilter.ClaudeCode => controller.IsPromptTabAvailable(PromptAgent.ClaudeCode),
        ClipFilter.Codex => controller.IsPromptTabAvailable(PromptAgent.Codex),
        ClipFilter.Everything => controller.IsEverythingTabAvailable,

        // All, Pinned, Text, Images, Links, Files. A filter that has no tab at all (a future one) is never available.
        _ => TabOf(filter) is not null,
    };

    /// <summary>The tab that stands for a filter (its <see cref="FrameworkElement.Tag"/> is the filter's name).</summary>
    /// <param name="filter">The filter.</param>
    /// <returns>The tab, or <see langword="null"/> when the strip has none for it.</returns>
    private SelectorBarItem? TabOf(ClipFilter filter)
    {
        string name = filter.ToString();
        foreach (var tab in Filters.Items)
        {
            if (tab.Tag is string tag && tag == name)
            {
                return tab;
            }
        }

        return null;
    }

    /// <summary>
    /// Notes the tab the user chose (a click, a Left or Right key, a screen reader's select): the next summon starts in
    /// it. It reaches the settings file when the panel is concealed (<see cref="SaveRememberedTab"/>).
    /// </summary>
    /// <param name="filter">The chosen tab.</param>
    private void RememberTab(ClipFilter filter) => rememberedTab = filter;

    /// <summary>
    /// The panel closed (<see cref="PutAway"/>, which every way it goes away passes): while Settings › Panel › Always open
    /// in All is on, the remembered tab goes back to All (<see cref="PanelNavigation.TabAfterClose"/>). The rest of the
    /// put-away then saves it and prepares the hidden panel there, and a summon that comes before that rest runs starts
    /// there too.
    /// </summary>
    /// <remarks>
    /// Only a field is set: this runs inside the panel's deactivation and on a paste's way to its Ctrl+V, where nothing may
    /// wait (CLAUDE.md §2.52). The settings file is written later, at low priority (<see cref="SaveRememberedTab"/>).
    /// </remarks>
    private void RememberTabAfterClose() =>
        rememberedTab = PanelNavigation.TabAfterClose(rememberedTab, controller.Settings.Current.AlwaysOpenInAll);

    /// <summary>
    /// Follows Settings › Panel › Always open in All after a settings change (<c>AppController</c>; idempotent). Turned on
    /// while the panel is closed, the remembered tab goes back to All at once, the settings file says so, and the hidden
    /// panel is prepared there: the very next Win+V starts in All, not only the one after the next close.
    /// </summary>
    /// <remarks>
    /// An open panel is left alone: its tab is the user's until it closes, and its close sends it back to All
    /// (<see cref="RememberTabAfterClose"/>), a pinned panel's too. Turned off, nothing changes: the panel stays in All, where
    /// it was left, and remembers the tabs chosen from then on. Saving the tab is a settings change itself, which comes back
    /// here and finds nothing left to do.
    /// </remarks>
    public void ApplyAlwaysOpenInAll()
    {
        if (presented || closingForExit || !controller.Settings.Current.AlwaysOpenInAll || rememberedTab == ClipFilter.All)
        {
            return;
        }

        rememberedTab = ClipFilter.All;

        // A put-away still owes its rest (a paste's, 150 ms after its Ctrl+V): that rest saves the tab and prepares the
        // hidden panel in it. Doing either now would put a layout pass of the list on the paste's way.
        if (finishPending)
        {
            return;
        }

        SaveRememberedTab();
        ReturnToRememberedTabWhileConcealed();
    }

    /// <summary>
    /// Writes the remembered tab to the settings if it changed since it was last saved — once per use of the panel, when it
    /// is concealed, rather than on every tab change (the arrow keys step through a dozen tabs in a second, and every
    /// save writes the file and re-applies the settings).
    /// </summary>
    /// <remarks>
    /// Queued at low priority instead of written here: concealing is on a paste's way to its Ctrl+V, and a file write has
    /// no place there. Limit: a tab chosen in a panel that is still open when the app exits is not saved (the queue no
    /// longer runs). A failed write is logged; the tab is then remembered only until the app closes.
    /// </remarks>
    private void SaveRememberedTab()
    {
        if (controller.Settings.Current.LastTabFilter == rememberedTab)
        {
            return;
        }

        // Spelled out: Windows.System (imported for the key codes) has a DispatcherQueuePriority of its own.
        DispatcherQueue.TryEnqueueGuarded(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            // Read again: a summon in between may have changed the choice, or brought it back to what is saved.
            var tab = rememberedTab;
            if (controller.Settings.Current.LastTabFilter == tab)
            {
                return;
            }

            controller.Settings.Update(s => s with { LastTab = tab.ToString() });
        });
    }

    /// <summary>
    /// Shows or hides the tabs of other apps by what is installed, running and switched on now (each falls back to "All"
    /// when it disappears while selected). Cheap and idempotent: the status events keep the tabs current anyway, this
    /// catches whatever they did not announce before the view is reset.
    /// </summary>
    private void UpdateSourceTabs()
    {
        UpdateShareXTab();
        UpdateSnippingTab();
        UpdateNotepadPlusPlusTab();
        UpdateEverythingTab();
        UpdateRunTab();
        UpdateShellTabs();
        UpdatePromptTabs();
    }

    /// <summary>
    /// Puts the view where a summon starts: the tab the user last chose ("All" while that tab is not there), an empty
    /// search box, the regular view over the whole history, the tab strip showing the selected tab, and the arrow keys
    /// back on the rows. Called when the panel is concealed (so the next summon finds it ready) and again by the summon
    /// itself, where it then changes nothing.
    /// </summary>
    private void ResetViewForShow()
    {
        // The view model first: the tabs' updates below then find a filter whose tab exists, and fall back for nothing.
        var start = StartFilter();
        ViewModel.ResetForShow(start);
        UpdateSourceTabs();
        SelectFilter(start);
        PlaceTabStripForShow();
        arrowNavigating = false;

        // A tab clicked in the last use no longer holds the Menu key (ClipboardFlyout.SearchFocus.cs), nor counts as a press
        // under way that may select it (ClipboardFlyout.TabChoice.cs).
        ForgetClickedTab();
        ForgetSelectingPress();
        LeaveGroupsNavigation();

        // The search is empty and nobody is on a card: the box goes behind its glass (ClipboardFlyout.SearchPlace.cs), and no
        // card shows what waits for the mouse (ClipboardFlyout.HeldCard.cs).
        CloseSearchBox();
        LetGoOfCard();

        // Cards selected in the last use and never pasted are not waiting for this one (ClipboardFlyout.Selection.cs), and the room
        // of the boxes closes before the list is put to its start (ClipboardFlyout.SelectionBoxes.cs).
        ClearCardSelection();
        ApplyBoxRoom(atOnce: true);
    }

    /// <summary>
    /// A tab appeared or disappeared while the panel is hidden: if the tab the user last chose is back (or gone), the
    /// hidden panel is prepared again, so the next summon shows the right tab with its list already loaded instead of
    /// switching tabs in front of the user. An open panel is left alone: its tab is the user's to change.
    /// </summary>
    private void ReturnToRememberedTabWhileConcealed()
    {
        if (!presented && StartFilter() != ViewModel.Filter)
        {
            PrepareForNextSummon();
        }
    }

    /// <summary>
    /// The row a load of the list selects (<see cref="PanelNavigation.ArmedRow{T}"/>): the newest copy — the first card
    /// below the pinned cards while they are listed first, the top card otherwise.
    /// </summary>
    /// <remarks>
    /// The setting (<see cref="AppSettings.PinnedOnTop"/>) is read now, and the rule also checks the cards themselves: a list
    /// keeps the order of the load that made it, so right after the setting is turned on the shown list may still have its
    /// pins among the copies — it then starts on its top card, like any list in recency order, never under a pin of the old
    /// order. The next summon reloads such a list (the order is part of <c>FlyoutViewModel.IsListCurrent</c>).
    /// </remarks>
    /// <returns>The row's index; -1 for an empty list.</returns>
    private int ArmedIndex() =>
        PanelNavigation.ArmedRow(ViewModel.Items, static card => card.IsPinned, controller.Settings.Current.PinnedOnTop);

    /// <summary>
    /// Selects the armed card (<see cref="ArmedIndex"/>) after a load of the list, so a plain Enter pastes the newest copy, and
    /// puts the list where a load starts: below pinned cards in the plain history, with that card at the top and the pins
    /// above it out of view (<see cref="ScrollPinsOutOfView"/>); in a search or a group view, at its top, stopping only low
    /// enough to show the armed card whole when the pins fill the top's view (<see cref="ScrollToTopShowing"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The rule between the two is <see cref="PanelNavigation.PinsOutOfView"/>, asked with what the list shows now: the
    /// search box's text and the groups shown. A load that finishes while the user types on has the newer text in the box;
    /// the load that text starts arms the list again when it finishes.
    /// </para>
    /// <para>
    /// The top card (no pins listed first, or nothing but pins) goes through <see cref="SelectIndex"/>, exactly as every load
    /// selected it before pins were skipped: <c>ScrollIntoView</c> of the top card is the list's top. Only a card below pins
    /// takes a measured path. Every path but the pins-out-of-view one takes back the room a short list was given below its
    /// last card (<see cref="SetListRoom"/>), so a search or a group view never scrolls into empty space.
    /// </para>
    /// </remarks>
    /// <returns>
    /// <see langword="true"/> when the armed card sits below pinned cards and this scrolled the list itself (the pins out of
    /// view, or to its top or just low enough); <see langword="false"/> when it selected the top card the old way, or nothing
    /// in an empty list — a caller that wants the list at its very top (the hidden panel's reset) then scrolls there itself.
    /// </returns>
    private bool ArmCard()
    {
        int index = ArmedIndex();
        if (index <= 0)
        {
            SetListRoom(0);
            SelectIndex(0); // a no-op for an empty list
            return false;
        }

        // Selected without SelectIndex's ScrollIntoView: brought into view from wherever the list stands, the card would end
        // at an edge of the list chosen by where it stood before, not by the rule below.
        ItemsList.SelectedIndex = index;
        if (PanelNavigation.PinsOutOfView(!string.IsNullOrWhiteSpace(ViewModel.SearchText), ViewModel.IsGroupView))
        {
            ScrollPinsOutOfView(index);
        }
        else
        {
            SetListRoom(0);
            ScrollToTopShowing(index);
        }

        return true;
    }

    /// <summary>
    /// Scrolls the list so the row at <paramref name="index"/> (the armed card) stands at the top of the view, every row
    /// above it — the pins — out of view, where scrolling up or Up reaches them. Gives a short list just enough room below
    /// its last card for that (<see cref="PanelNavigation.RoomBelowRows"/>), and takes back room it no longer needs. Without
    /// animation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Measured, not left to <c>ScrollIntoView</c>.</b> <c>ListView.ScrollIntoView</c> with leading alignment would put the
    /// row at the top too, but it can finish on a later layout pass — after the frame that shows the panel — and it stops
    /// where the list ends, short of the top in a short list. The row's top is taken in the coordinates of the scroll
    /// viewer's content, which is what a vertical offset counts in, so the answer does not depend on where the list stood.
    /// </para>
    /// <para>
    /// <b>From the top first,</b> as <see cref="ScrollToTopShowing"/> does: the rows laid out and realized are then the ones
    /// near it, where the armed card sits just below the pins. Rows further down may not be realized yet, and the list
    /// estimates their height; the room computed from such an estimate can be off. So the positioning runs again once the
    /// list stands at the row, where every row down to a short list's end is in view and measured, and stops as soon as
    /// the room holds and the offset is reached — at most three passes.
    /// </para>
    /// <para>
    /// <b>Fallback</b> to <c>ScrollIntoView</c> with leading alignment, which brings the row in by itself: no scroll viewer
    /// or viewport yet (the list's template is not applied: a summon before the warm-up), and a row that has no container
    /// after the layout — many pins above it, or every load before the panel's first time on screen, when the cloaked
    /// window lays out none of the list's rows (<see cref="ScrollToTopShowing"/>'s remarks). The summon positions the list
    /// again once the panel is on screen (<see cref="ResetListPosition"/>).
    /// </para>
    /// </remarks>
    /// <param name="index">The row to put at the top (the armed card); within the list, below at least one row.</param>
    private void ScrollPinsOutOfView(int index)
    {
        var card = ViewModel.Items[index];
        if (scrollViewer is not { } viewer || viewer.Content is not UIElement content)
        {
            ItemsList.ScrollIntoView(card, ScrollIntoViewAlignment.Leading);
            return;
        }

        viewer.ChangeView(null, 0, null, disableAnimation: true);
        ItemsList.UpdateLayout();
        if (viewer.ViewportHeight <= 0)
        {
            ItemsList.ScrollIntoView(card, ScrollIntoViewAlignment.Leading);
            return;
        }

        for (int pass = 0; pass < 3; pass++)
        {
            if (ItemsList.ContainerFromIndex(index) is not FrameworkElement row)
            {
                // Not realized near the top (many pins above it): the list brings it in, then it is measured where it is.
                ItemsList.ScrollIntoView(card, ScrollIntoViewAlignment.Leading);
                ItemsList.UpdateLayout();
                if (ItemsList.ContainerFromIndex(index) is not FrameworkElement brought)
                {
                    return; // ScrollIntoView finishes by itself; the summon positions the list again once it is on screen
                }

                row = brought;
            }

            double top = row.TransformToVisual(content).TransformPoint(default).Y;
            double room = PanelNavigation.RoomBelowRows(top, viewer.ExtentHeight, viewer.ViewportHeight, listRoom);

            // Within a unit of the room in place counts as held: layout rounding to physical pixels can move the extent by a
            // fraction, and a room rounded up from it would otherwise swing between two neighbors on every pass.
            bool roomHolds = Math.Abs(room - listRoom) <= 1;
            if (!roomHolds)
            {
                SetListRoom(room);
                ItemsList.UpdateLayout();
            }

            viewer.ChangeView(null, top, null, disableAnimation: true);
            ItemsList.UpdateLayout();
            if (roomHolds && viewer.VerticalOffset >= top - 0.5)
            {
                return;
            }
        }
    }

    /// <summary>The row at the top of the view, which may have begun above it: the first visible one, ListView's own panel knows it.</summary>
    /// <returns>Its index; -1 while the list shows none.</returns>
    private int FirstRowInView() => ItemsList.ItemsPanelRoot is ItemsStackPanel panel ? panel.FirstVisibleIndex : -1;

    /// <summary>Where a row begins in the view, for <see cref="PutRowAt"/> after the rows have changed.</summary>
    /// <param name="index">The row; -1 is none.</param>
    /// <returns>
    /// The row and how far below the view's upper edge it begins, negative when its top is scrolled past; <see langword="null"/>
    /// when the list has not made that row, or has no scroll viewer yet.
    /// </returns>
    private (int Index, double FromTop)? PlaceOfRow(int index) =>
        index >= 0 && scrollViewer is { Content: UIElement content } viewer && ItemsList.ContainerFromIndex(index) is FrameworkElement row
            ? (index, row.TransformToVisual(content).TransformPoint(default).Y - viewer.VerticalOffset)
            : null;

    /// <summary>
    /// Scrolls the list so that a row begins again where it did (<see cref="PlaceOfRow"/>), after the rows or the view changed their
    /// size. Without animation, in the layout the caller has just asked for.
    /// </summary>
    /// <remarks>
    /// Setting an old offset again after one layout pass does not hold: the list moves by itself in that pass. So the row is measured,
    /// as <see cref="ScrollPinsOutOfView"/> measures the armed card, and the offset that puts it where it was is set in up to three
    /// passes.
    /// </remarks>
    /// <param name="index">The row.</param>
    /// <param name="fromTop">How far below the view's upper edge it is to begin.</param>
    /// <param name="addsRoom">
    /// Whether a list too short to be scrolled that far gets the room it lacks below its last card
    /// (<see cref="PanelNavigation.RoomBelowRows"/>); otherwise the row ends as close to its place as the list allows.
    /// </param>
    private void PutRowAt(int index, double fromTop, bool addsRoom)
    {
        if (scrollViewer is not { } viewer || viewer.Content is not UIElement content)
        {
            return;
        }

        for (int pass = 0; pass < 3; pass++)
        {
            if (ItemsList.ContainerFromIndex(index) is not FrameworkElement row)
            {
                return; // no longer realized: the list stays where the layout put it
            }

            double target = Math.Max(0, row.TransformToVisual(content).TransformPoint(default).Y - fromTop);
            double room = listRoom;
            if (addsRoom)
            {
                room = PanelNavigation.RoomBelowRows(target, viewer.ExtentHeight, viewer.ViewportHeight, listRoom);
            }
            else
            {
                target = Math.Min(target, viewer.ScrollableHeight);
            }

            // As in ScrollPinsOutOfView: within a unit counts as held (layout rounds to physical pixels).
            bool roomHolds = Math.Abs(room - listRoom) <= 1;
            if (!roomHolds)
            {
                SetListRoom(room);
                ItemsList.UpdateLayout();
            }

            viewer.ChangeView(null, target, null, disableAnimation: true);
            ItemsList.UpdateLayout();
            if (roomHolds && Math.Abs(viewer.VerticalOffset - target) <= 0.5)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Sets the empty room below the list's last card (<see cref="listRoom"/>), on top of the bottom padding the list has in
    /// XAML. A no-op when it is the room in place.
    /// </summary>
    /// <remarks>
    /// The list's padding is where the room goes: the ListView template hands <c>Padding</c> to the <c>ItemsPresenter</c>
    /// inside its scroll viewer (WinUI 2.3.9's generic.xaml), so the room scrolls with the cards, below the last one and its
    /// footer, and lengthens the scroll range. Changing it lays the list out again, which the caller does when it needs the
    /// new extent at once.
    /// </remarks>
    /// <param name="room">The room, in DIPs; 0 for none. Negative or non-finite values count as 0.</param>
    private void SetListRoom(double room)
    {
        room = double.IsFinite(room) && room > 0 ? room : 0;
        if (room == listRoom)
        {
            return;
        }

        var padding = ItemsList.Padding;

        // The XAML's own bottom padding, read before any room was added (listRoom is still 0 then) and kept under the room.
        listBottomPadding ??= padding.Bottom;
        listRoom = room;
        ItemsList.Padding = new Thickness(padding.Left, padding.Top, padding.Right, listBottomPadding.Value + room);
    }

    /// <summary>
    /// Scrolls the list to its top or, when the top does not show the row at <paramref name="index"/> whole (many pins, tall
    /// cards), just far enough down that it does: the row then sits on the list's lower edge, with as many rows above it as
    /// fit. Without animation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The list is laid out here (<c>UpdateLayout</c>): a load has just patched its rows, and their places — and the
    /// containers to measure — exist only after the next layout pass. The top is asked for first, so the rows laid out and
    /// realized are the ones near it.
    /// </para>
    /// <para>
    /// The row's lower edge is taken in the coordinates of the scroll viewer's content, which is what a vertical offset counts
    /// in (0 is the top of the list), so the answer does not depend on where the list stood before.
    /// </para>
    /// <para>
    /// <b>The offset is set again after the layout pass, also when it is the top.</b> The pass can scroll the list by
    /// itself: when rows are inserted above the rows on screen, the list keeps those rows where they were. Seen 2026-11-08
    /// with Ctrl+P on the armed copy: the reload moved the newly pinned card to the top, the pass answered the request for
    /// the top with an offset of 32 (the list's whole scroll range), and the card, selected again by the history handler,
    /// showed with its upper part cut off.
    /// </para>
    /// <para>
    /// Fallbacks, both to <c>ListView.ScrollIntoView</c>, which brings the row in by itself: no scroll viewer or viewport yet
    /// (the list's template is not applied: a summon before the warm-up), and a row that has no container after the layout.
    /// The latter is every load before the panel's first time on screen — until then the cloaked window lays out none of
    /// the list's rows (measured 2026-11-08: no container and no scroll range after <c>UpdateLayout</c>, in the warm-up and
    /// in a refresh before the first summon; once it has been shown, a concealed list lays out normally) — and a row far
    /// below the top, beyond the rows the panel keeps ready, which the top cannot show anyway. The summon positions the
    /// list again once the panel is on screen (<see cref="ResetListPosition"/>), so the fallback only has to be harmless:
    /// it asks for a row that the top shows whole, or that must be brought into view anyway.
    /// </para>
    /// </remarks>
    /// <param name="index">The row that must be in view (the armed card); within the list.</param>
    private void ScrollToTopShowing(int index)
    {
        var card = ViewModel.Items[index];
        if (scrollViewer is not { } viewer || viewer.Content is not UIElement content)
        {
            ItemsList.ScrollIntoView(card);
            return;
        }

        viewer.ChangeView(null, 0, null, disableAnimation: true);
        ItemsList.UpdateLayout();
        if (viewer.ViewportHeight <= 0 || ItemsList.ContainerFromIndex(index) is not FrameworkElement row)
        {
            ItemsList.ScrollIntoView(card);
            return;
        }

        double bottom = row.TransformToVisual(content).TransformPoint(new global::Windows.Foundation.Point(0, row.ActualHeight)).Y;

        // Unconditionally (see the remarks): the layout pass above may have moved the list away from the top by itself.
        viewer.ChangeView(null, Math.Max(0, bottom - viewer.ViewportHeight), null, disableAnimation: true);
    }

    /// <summary>
    /// Up, Down, Page Up or Page Down: moves the selection through the rows, walks from the top row into the groups column
    /// (a new press of Up only), or — while the keys are in that column — moves through the groups, and out of it again
    /// at its lower end (a new press of Down on the lowest group, unless the keys pick groups there). While the list does
    /// not show the search box's text yet, a move through the rows waits for that search's results (CLAUDE.md §2.76).
    /// </summary>
    /// <param name="delta">Rows (or groups) to move: negative is up.</param>
    /// <param name="isRepeat">
    /// Whether the key repeats because it is held down: a held Up stops at the top row, and a held Down on the lowest group.
    /// </param>
    /// <param name="cards">
    /// What the move does to the selected cards: with Shift it selects the rows it passes, and never walks into the groups column.
    /// </param>
    private void MoveVertical(int delta, bool isRepeat, MoveSelection cards = MoveSelection.None)
    {
        arrowNavigating = true;

        // A typed change still waits out SearchDelay.AfterTyping, or its search loads, or moves wait already: the move waits
        // behind them for the results of what was typed, or the reload that brings them would undo it by arming its own card
        // (ClipboardFlyout.SearchDelay.cs). Not while the keys walk the groups column, which does not follow the search. A key that
        // selects also waits for the cards of a tab or a group just gone to: it would select among those of the one that was left,
        // and nobody would see it.
        if (!groupsNavigation && (movesForSearch.HasMoves || ViewModel.IsSearchPending || (cards != MoveSelection.None && ViewModel.ShowsAnotherView)))
        {
            WaitForSearchBeforeMove(new SelectionMove(delta, isRepeat, cards));
            return;
        }

        MoveVerticalNow(delta, isRepeat, cards);
    }

    /// <summary>
    /// The move of <see cref="MoveVertical"/> itself, on the list as it is: a key pressed while the list shows the search
    /// box's text, or one replayed by the reload that shows it (<see cref="ReplayMovesForSearch"/>).
    /// </summary>
    /// <param name="delta">Rows (or groups) to move: negative is up.</param>
    /// <param name="isRepeat">
    /// Whether the key repeated because it was held down: a held Up stops at the top row, and a held Down on the lowest group.
    /// </param>
    /// <param name="cards">What the move does to the selected cards.</param>
    private void MoveVerticalNow(int delta, bool isRepeat, MoveSelection cards = MoveSelection.None)
    {
        arrowNavigating = true;
        if (cards == MoveSelection.Toggle)
        {
            // Ctrl+Space, which moves nowhere. Replayed behind an Up that walked into the groups column, it is on no card.
            if (!groupsNavigation)
            {
                ToggleCurrentCard();
            }

            return;
        }

        if (groupsNavigation)
        {
            MoveGroupCursor(delta, isRepeat);
            return;
        }

        int from = ItemsList.SelectedIndex;
        var move = PanelNavigation.MoveInList(from, ViewModel.Items.Count, delta, isRepeat, CanWalkGroups && cards == MoveSelection.None);
        if (move.EntersGroups)
        {
            EnterGroupsNavigation();
        }
        else if (move.Index >= 0)
        {
            // The keyboard owns the selection now: the list may scroll rows under a mouse that lies still. Held before it is
            // scrolled to, so that the list brings all of it into view (ClipboardFlyout.HeldCard.cs).
            SuspendPointerSelection();
            HoldCard(ViewModel.Items[move.Index], byPointer: false);
            SelectIndex(move.Index);
            if (cards != MoveSelection.None)
            {
                SelectRunByKeys(from, move.Index, adds: cards == MoveSelection.AddRun);
            }
        }
    }

    /// <summary>
    /// Left or Right: switches to the neighboring tab (in a circle), leaves the groups column, or does nothing because the
    /// search box needs the key (<see cref="PanelNavigation.HorizontalArrow"/>).
    /// </summary>
    /// <param name="right"><see langword="true"/> for Right.</param>
    /// <param name="isRepeat">Whether the key repeats because it is held down (a held key stops at the first or last tab).</param>
    /// <param name="hasModifier">Whether Ctrl, Shift, Alt or the Windows key is held.</param>
    /// <param name="typedIntoText">Whether the key was typed into a text box (the search box).</param>
    /// <returns><see langword="true"/> when the panel took the key; <see langword="false"/> to leave it to the focused control.</returns>
    private bool MoveHorizontal(bool right, bool isRepeat, bool hasModifier, bool typedIntoText)
    {
        var action = PanelNavigation.HorizontalArrow(
            right, hasModifier, groupsNavigation, typedIntoText, !string.IsNullOrEmpty(ViewModel.SearchText), arrowNavigating);
        switch (action)
        {
            case HorizontalArrowAction.NotHandled:
                return false;
            case HorizontalArrowAction.PreviousTab:
            case HorizontalArrowAction.NextTab:
                CycleTab(forward: action == HorizontalArrowAction.NextTab, isRepeat);
                break;
            case HorizontalArrowAction.LeaveGroups:
                LeaveGroupsNavigation();
                break;
            case HorizontalArrowAction.Swallow:
                break; // taken, so the caret stays where it is
        }

        arrowNavigating = true;
        return true;
    }

    /// <summary>
    /// Selects the tab before or after the selected one among the tabs that show, wrapping around at both ends
    /// (<see cref="PanelNavigation.CycleTab"/>), and remembers it as the user's choice.
    /// </summary>
    /// <param name="forward"><see langword="true"/> towards the last tab.</param>
    /// <param name="isRepeat">Whether the key repeats because it is held down (then it does not wrap).</param>
    private void CycleTab(bool forward, bool isRepeat)
    {
        // By Tag, not by reference: two reads of the same tab need not hand back the same managed object.
        string? selected = Filters.SelectedItem?.Tag as string;
        var visible = new List<SelectorBarItem>(Filters.Items.Count);
        int current = -1;
        foreach (var tab in Filters.Items)
        {
            if (tab.Visibility != Visibility.Visible)
            {
                continue;
            }

            if (selected is not null && tab.Tag is string tag && tag == selected)
            {
                current = visible.Count;
            }

            visible.Add(tab);
        }

        int next = PanelNavigation.CycleTab(current, visible.Count, forward, isRepeat);
        if (next < 0 || next == current || visible[next].Tag is not string name || !Enum.TryParse<ClipFilter>(name, out var filter))
        {
            return;
        }

        // When a tab itself has the keyboard (the user tabbed or clicked into the strip), the focus moves along with the
        // selection: left behind, its focus rectangle would sit on a tab that is no longer the selected one. Since 2026-11-21
        // no tab takes the focus (ClipboardFlyout.SearchFocus.cs), so this stays for one that gets it anyway.
        bool focusInStrip = Root.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is SelectorBarItem;

        // Reloads the list (which arms its newest copy, ArmCard), and glides the strip to the tab while the panel is open.
        SelectFilter(filter);
        RememberTab(filter);
        if (focusInStrip)
        {
            visible[next].Focus(FocusState.Programmatic);
        }

        // A tab clicked just before: the Menu key's hold moves along with the selection, as the clicked tab's focus once did.
        if (clickedTab is not null)
        {
            clickedTab = visible[next];
        }
    }

    /// <summary>
    /// A key went on to the search box instead of being handled here: its text is being edited (or its caret moved), so
    /// Left and Right belong to the text again until the next arrow key the panel acts on. Modifier keys alone change
    /// nothing — holding Shift for a capital letter is not an edit yet.
    /// </summary>
    /// <param name="e">The key the panel did not handle.</param>
    private void NoteKeyLeftToText(KeyRoutedEventArgs e)
    {
        if (e.OriginalSource is TextBox && !IsModifierKey(e.Key))
        {
            arrowNavigating = false;
        }
    }

    /// <summary>Whether a key is Shift, Ctrl, Alt or the Windows key (either side): held for a chord, not an action by itself.</summary>
    /// <param name="key">The key.</param>
    /// <returns><see langword="true"/> for a modifier key.</returns>
    private static bool IsModifierKey(VirtualKey key) => key is
        VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift or
        VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl or
        VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu or
        VirtualKey.LeftWindows or VirtualKey.RightWindows;

    /// <summary>
    /// The search text changed (typed, pasted, cleared with Esc, or reset for a summon): the text is being edited, so Left
    /// and Right move its caret again, and a walk through the groups column ends — after typing, Up and Down are expected
    /// to move through the matches.
    /// </summary>
    private void OnSearchTextEdited()
    {
        arrowNavigating = false;
        LeaveGroupsNavigation();
    }

    /// <summary>A click into the search box: its text is being edited, so Left and Right move its caret again.</summary>
    /// <param name="sender">The search box.</param>
    /// <param name="e">Pointer data.</param>
    private void SearchBox_PointerPressed(object sender, PointerRoutedEventArgs e) => arrowNavigating = false;

    /// <summary>
    /// Where the arrow keys are in the groups column, as <see cref="PanelNavigation"/> counts positions: 0 for the clipboard
    /// icon (the regular view), 1 and up for the groups in column order. In a walk that shows it is derived from the group
    /// shown — the keys always stand on the group they show — so it needs no state of its own. In a walk that picks it is
    /// where <see cref="pickCursorGroupId"/> is in the column now.
    /// </summary>
    /// <returns>
    /// The position; 0 also when the group the keys were on is no longer in the column (deleted under them): the ring
    /// then shows on the clipboard icon, and the next key acts from there.
    /// </returns>
    private int GroupCursorPosition()
    {
        long id;
        if (groupWalkMode == GroupWalkMode.Pick)
        {
            if (pickCursorGroupId is not { } picked)
            {
                return 0;
            }

            id = picked;
        }
        else
        {
            var shown = ViewModel.GroupSelection.Ids;
            if (shown.Count == 0)
            {
                return 0;
            }

            // A walk that shows never has more than one group shown; the lowest of several is only a defined answer for
            // a merged view that some other change left behind before it ended the walk.
            id = shown[^1];
        }

        var groups = ViewModel.Groups;
        for (int i = 0; i < groups.Count; i++)
        {
            if (groups[i].Id == id)
            {
                return i + 1;
            }
        }

        return 0;
    }

    /// <summary>The id of the group at a position of the groups column.</summary>
    /// <param name="position">The position (see <see cref="GroupCursorPosition"/>).</param>
    /// <returns>The group's id; <see langword="null"/> for the clipboard icon (0) and for a position outside the column.</returns>
    private long? GroupIdAt(int position)
    {
        var groups = ViewModel.Groups;
        return position >= 1 && position <= groups.Count ? groups[position - 1].Id : null;
    }

    /// <summary>
    /// Up was pressed on the top row: the keys walk into the groups column, onto the icon it highlights — the first group
    /// the list shows, or the clipboard icon when it shows none (<see cref="PanelNavigation.EnterGroups"/>). Nothing that
    /// is shown changes: only the ring appears, and the footer says what the keys do now. From here Up and Down move
    /// through the groups (<see cref="MoveGroupCursor"/>) until Right, the mouse over a row, typing, or a click on an icon
    /// ends the walk (<see cref="LeaveGroupsNavigation"/>).
    /// </summary>
    /// <remarks>
    /// With several groups merged into the list, nothing that is shown changes at any later step either: the walk only
    /// picks (<see cref="GroupWalkMode.Pick"/>), and the merged view stays until Space or Enter changes it
    /// (<see cref="PickGroupAtCursor"/>).
    /// </remarks>
    private void EnterGroupsNavigation()
    {
        var groups = ViewModel.Groups;
        var column = new long[groups.Count];
        for (int i = 0; i < column.Length; i++)
        {
            column[i] = groups[i].Id;
        }

        var entry = PanelNavigation.EnterGroups(column, ViewModel.GroupSelection.Ids);
        groupsNavigation = true;
        groupWalkMode = entry.Mode;
        pickCursorGroupId = GroupIdAt(entry.Position);
        ViewModel.SetGroupsNavigation(entry.Mode);

        // The keyboard steers now: a mouse that lies on the list must not take the selection back, and with it end the
        // walk, on a "pointer entered" that WinUI replays after the picture changed (the ring, another group's cards).
        SuspendPointerSelection();
        if (entry.Mode == GroupWalkMode.Show)
        {
            // The keys landed on what the list shows (one group, or the whole history on the clipboard icon), so this
            // changes nothing. It is still asked for: a walk that shows derives the keys' place from the group shown, and
            // a selection that names a group the column no longer has would put that place elsewhere than the entry did.
            ShowGroupAt(entry.Position);
        }
        else
        {
            BringGroupIconIntoView(entry.Position);
        }

        // Walking in changes nothing that is shown, so no change event draws the ring: the icons are restyled here.
        UpdateGroupSelectionVisuals();
    }

    /// <summary>
    /// Up, Down or a page key while the keys are in the groups column. In a walk that shows: shows the group (or the whole
    /// history) they land on, and a new press of Down on the lowest group goes back to the list with that group. In a walk
    /// that picks: moves only the ring there, and leaves the groups shown alone (<see cref="PanelNavigation.StepInGroups"/>).
    /// </summary>
    /// <param name="delta">Positions to move: negative is up, towards the clipboard icon.</param>
    /// <param name="isRepeat">Whether the key repeats because it is held down (a held Down stops on the lowest group).</param>
    private void MoveGroupCursor(int delta, bool isRepeat)
    {
        int current = GroupCursorPosition();
        var move = PanelNavigation.StepInGroups(current, ViewModel.Groups.Count, delta, groupWalkMode, isRepeat);
        if (move.LeavesGroups)
        {
            // The lower end of the column is the way back to the list. The group stays shown: the step that landed on it
            // showed it, and its armed card (the newest copy, ArmCard) is the selected one.
            LeaveGroupsNavigation();
            return;
        }

        int next = move.Position;
        if (next == current)
        {
            return;
        }

        SuspendPointerSelection();
        if (groupWalkMode == GroupWalkMode.Pick)
        {
            // No change event comes for a ring that moves by itself: the icons are restyled here.
            pickCursorGroupId = GroupIdAt(next);
            BringGroupIconIntoView(next);
            UpdateGroupSelectionVisuals();
            return;
        }

        ShowGroupAt(next);
    }

    /// <summary>
    /// Shows what a position of the groups column stands for — the whole history (0) or one group alone — as the arrow
    /// keys' own change, and scrolls that icon into view when the column is longer than the panel.
    /// </summary>
    /// <param name="position">The position (see <see cref="GroupCursorPosition"/>); one outside the column counts as 0.</param>
    private void ShowGroupAt(int position)
    {
        var groups = ViewModel.Groups;
        bool regularView = position <= 0 || position > groups.Count;

        // Flagged, so the change event of this selection does not end the walk it belongs to.
        keysChangingGroups = true;
        try
        {
            if (regularView)
            {
                ViewModel.ShowAllHistory();
            }
            else
            {
                ViewModel.ShowOnlyGroup(groups[position - 1].Id);
            }
        }
        finally
        {
            keysChangingGroups = false;
        }

        BringGroupIconIntoView(position);
    }

    /// <summary>
    /// Scrolls the icon at a position of the groups column into view, for a column that is longer than the panel is
    /// high. The clipboard icon (0) is in the header and always in view.
    /// </summary>
    /// <param name="position">The position (see <see cref="GroupCursorPosition"/>); 0 and positions outside the column are ignored.</param>
    private void BringGroupIconIntoView(int position)
    {
        // The buttons are in column order, like the groups (RebuildGroupButtons).
        if (position >= 1 && position <= ViewModel.Groups.Count && position - 1 < GroupButtons.Children.Count)
        {
            GroupButtons.Children[position - 1].StartBringIntoView();
        }
    }

    /// <summary>
    /// Space or Enter: acts on the group the arrow keys are on while they walk the groups column — a pick in a walk that
    /// picks, "keep this group and go back" in a walk that shows (<see cref="PanelNavigation.PickKey"/> decides; the key
    /// state is the caller's, read when the key arrived).
    /// </summary>
    /// <param name="enter"><see langword="true"/> for Enter, <see langword="false"/> for Space.</param>
    /// <param name="ctrl">Whether Ctrl is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="altOrWin">Whether Alt or the Windows key is held.</param>
    /// <param name="isRepeat">Whether the key repeats because it is held down (taken then, but nothing is done again).</param>
    /// <returns>
    /// <see langword="true"/> when the key belongs to the groups (the caller marks it handled, so no space is typed and
    /// nothing is pasted); <see langword="false"/> to leave the key its usual meaning.
    /// </returns>
    private bool PickGroupByKey(bool enter, bool ctrl, bool shift, bool altOrWin, bool isRepeat)
    {
        var key = enter ? VirtualKey.Enter : VirtualKey.Space;

        // A repeat of the press the groups took last: theirs as well, also after that press ended the walk.
        bool repeatsGroupKey = isRepeat && groupKeyHeld == key;
        switch (PanelNavigation.PickKey(enter, groupsNavigation, groupWalkMode, ctrl, shift, altOrWin, isRepeat, repeatsGroupKey))
        {
            case GroupPickAction.Pick:
                groupKeyHeld = key;
                PickGroupAtCursor();
                return true;
            case GroupPickAction.SelectAndLeave:
                groupKeyHeld = key;
                SelectGroupAndLeave();
                return true;
            case GroupPickAction.Swallow:
                return true; // a held key: taken, so it neither types nor pastes, and nothing is done twice
            default:
                // Not the groups' key: a press of it that they took earlier is over (it was released since, or this is
                // another key), so its memory must not swallow a later, unrelated repeat.
                groupKeyHeld = null;
                return false;
        }
    }

    /// <summary>
    /// Space or Enter during a walk that shows: the keys go back to the tabs and the rows, with the group they are on.
    /// Nothing that is shown changes: every step of such a walk showed the group it landed on, so the group under the
    /// keys is the one shown already (on the clipboard icon: the whole history), and its armed card is the selected one.
    /// </summary>
    /// <remarks>
    /// The same end as Right, on the keys a hand rests on after choosing. Left and Right switch tabs at once afterwards,
    /// also over search text: the keys still steer the panel (<see cref="arrowNavigating"/>).
    /// </remarks>
    private void SelectGroupAndLeave()
    {
        arrowNavigating = true;
        LeaveGroupsNavigation();
    }

    /// <summary>
    /// A pick during a walk that picks: adds the group the keys are on to the groups shown, or takes it out when it is
    /// one of them — a Ctrl+click on its icon, from the keyboard. On the clipboard icon: back to the whole history, like
    /// a click on it.
    /// </summary>
    /// <remarks>
    /// The walk goes on, in the same mode, whatever the pick leaves shown — one group, or none — so the next group can be
    /// picked at once. The ring stays where it is: only the icon's highlight says whether its group is shown now.
    /// </remarks>
    private void PickGroupAtCursor()
    {
        long? id = GroupIdAt(GroupCursorPosition());

        // The list is about to show other cards under a mouse that may lie on it.
        SuspendPointerSelection();

        // Flagged, so the change event of this selection does not end the walk it belongs to.
        keysChangingGroups = true;
        try
        {
            if (id is { } group)
            {
                ViewModel.ToggleGroupInView(group);
            }
            else
            {
                ViewModel.ShowAllHistory();
            }
        }
        finally
        {
            keysChangingGroups = false;
        }
    }

    /// <summary>
    /// Ends the arrow keys' walk through the groups column: Up and Down move through the rows again, the ring goes, and
    /// the footer shows the tab's own key hints. The groups shown stay shown. No-op when the keys are not in the column.
    /// </summary>
    private void LeaveGroupsNavigation()
    {
        if (!groupsNavigation)
        {
            return;
        }

        groupsNavigation = false;

        // Back to the values of "not walking", so nothing of this walk decides anything in the next one.
        groupWalkMode = GroupWalkMode.Show;
        pickCursorGroupId = null;
        ViewModel.SetGroupsNavigation(null);
        UpdateGroupSelectionVisuals();
    }

    /// <summary>
    /// The groups shown changed: unless the keys made the change themselves (a step of a walk that shows, a pick), their
    /// walk through the column ends — a click on an icon, the icon menu, a deleted group or the reset for a summon decided
    /// what is shown.
    /// </summary>
    private void EndGroupsNavigationUnlessOwnChange()
    {
        if (!keysChangingGroups)
        {
            LeaveGroupsNavigation();
        }
    }

    /// <summary>The column was reloaded: a walk through it ends when it has no group left to walk (or is closed).</summary>
    private void EndGroupsNavigationIfUnreachable()
    {
        if (!CanWalkGroups)
        {
            LeaveGroupsNavigation();
        }
    }

    /// <summary>
    /// The keyboard or the panel itself set the selection (an arrow key, a reload that armed its card, a summon):
    /// the mouse selects nothing until it has really left the spot it is on now (<see cref="PointerSelectionGate"/>), and
    /// the list's moves are watched for that moment.
    /// </summary>
    private void SuspendPointerSelection()
    {
        // The system's drag threshold (4 px at 100 %): a mouse nudged while typing has not "moved".
        int threshold = (int)Math.Round(DragThresholdDip * Scale);
        if (ScreenPointer.Cursor() is { } cursor)
        {
            pointerGate.Suspend(cursor.X, cursor.Y, threshold);
        }
        else
        {
            pointerGate.Suspend(threshold);
        }

        if (!watchingPointerMoves)
        {
            // The plain event, added and removed with the same delegate: this pair is switched on and off with every
            // change between keyboard and mouse, so the removal must be one that is sure to find what was added.
            pointerMovedHandler ??= ItemsList_PointerMovedWhileSuspended;
            ItemsList.PointerMoved += pointerMovedHandler;
            watchingPointerMoves = true;
        }
    }

    /// <summary>
    /// Takes the move handler off the list: the mouse owns the selection, and from here on each row's own
    /// <c>PointerEntered</c> is all that is needed (nothing runs per mouse move).
    /// </summary>
    private void StopWatchingPointerMoves()
    {
        if (watchingPointerMoves && pointerMovedHandler is { } handler)
        {
            ItemsList.PointerMoved -= handler;
            watchingPointerMoves = false;
        }
    }

    /// <summary>
    /// Whether the mouse owns the selection at this pointer event: it does already, or the cursor has now left the spot
    /// recorded when the keyboard last set the selection — which also ends the watch for that moment.
    /// </summary>
    /// <returns><see langword="true"/> when the row under the pointer may be selected.</returns>
    private bool IsPointerSelecting()
    {
        if (!pointerGate.IsPointerActive
            && (ScreenPointer.Cursor() is not { } cursor || !pointerGate.Observe(cursor.X, cursor.Y)))
        {
            return false; // still on the spot (or the position cannot be read): the event says nothing about movement
        }

        StopWatchingPointerMoves();
        return true;
    }

    /// <summary>
    /// Whether hovering may select rows at all right now: the panel shows, and nothing else has the pointer's attention —
    /// one of our menus or flyouts, the image viewer, a window drag, cards being dragged out of the panel or onto a group.
    /// </summary>
    /// <returns><see langword="true"/> when a row under the mouse may be selected.</returns>
    private bool CanPointerSelect() => presented && openPopups == 0 && drag is null && cardDrag is null;

    /// <summary>
    /// Makes a list row report the pointer entering it (once per row: rows are reused for other cards as the list scrolls,
    /// and <see cref="ItemsList_ContainerContentChanging"/> calls this every time).
    /// </summary>
    /// <param name="row">The row's container; <see langword="null"/> is ignored.</param>
    private void WatchCardPointer(SelectorItem? row)
    {
        if (row is null || row.Tag is not null)
        {
            return;
        }

        row.Tag = CardWatchedTag;
        cardEnteredHandler ??= Card_PointerEntered;
        row.PointerEntered += cardEnteredHandler;
    }

    /// <summary>
    /// The pointer came over a row: the mouse selects it, if it owns the selection (<see cref="IsPointerSelecting"/>).
    /// Raised once per row crossed, and also by WinUI for a row that scrolled under a mouse lying still — which is why
    /// the event alone decides nothing.
    /// </summary>
    /// <param name="sender">The row's container.</param>
    /// <param name="e">Pointer data.</param>
    private void Card_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        // Touch and pen select by tapping; only a mouse (also a touchpad's pointer) hovers.
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || !CanPointerSelect() || !IsPointerSelecting())
        {
            return;
        }

        if (sender is SelectorItem row && ItemsList.ItemFromContainer(row) is ClipItemViewModel card)
        {
            SelectByPointer(card);
        }
    }

    /// <summary>
    /// A mouse move over the list while the keyboard owns the selection: once the cursor has really left its spot, the
    /// mouse takes over and the row it is on is selected — the row it was resting on all along raises no
    /// <c>PointerEntered</c> for that. Attached only until then (<see cref="StopWatchingPointerMoves"/>).
    /// </summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">Pointer data; its original source is the element under the pointer.</param>
    private void ItemsList_PointerMovedWhileSuspended(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || !CanPointerSelect() || !IsPointerSelecting())
        {
            return;
        }

        if (CardUnder(e.OriginalSource as DependencyObject) is { } card)
        {
            SelectByPointer(card);
        }
    }

    /// <summary>
    /// The mouse wheel (or a touchpad's scroll) turned over the list: the mouse is in use on purpose, so it owns the
    /// selection from now on, without having to move first. The rows that scroll under the cursor are then selected as
    /// WinUI reports them (it replays the pointer's position once the scroll has settled).
    /// </summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">Wheel data.</param>
    private void ItemsList_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType is not (PointerDeviceType.Touch or PointerDeviceType.Pen) && CanPointerSelect())
        {
            pointerGate.Activate();
            StopWatchingPointerMoves();
        }

        ScrollWithCtrl(e);
    }

    /// <summary>
    /// The way of one notch of the wheel, as a part of the list's height: what WinUI scrolls without Ctrl (measured on 2026-12-25 at
    /// three heights, 41 of 276 pixels, 74 of 496, 106 of 708).
    /// </summary>
    private const double WheelNotch = 0.15;

    /// <summary>How long a notch after another one goes on from where that one leads to, instead of from where the list is on its way there.</summary>
    private static readonly TimeSpan WheelTurn = TimeSpan.FromMilliseconds(400);

    /// <summary>Where the last notch with Ctrl leads to, and when it was turned.</summary>
    private (double Offset, long At) wheelGoal;

    /// <summary>
    /// Scrolls the list for a turn of the wheel with Ctrl held, as far as one without. WinUI keeps Ctrl and the wheel for zooming, and
    /// does nothing where nothing can be zoomed. But the user holds Ctrl to select cards and turns the wheel on the way to the next
    /// one (CLAUDE.md §2.94): the list stood still, and the next click took the first card out again.
    /// </summary>
    /// <param name="e">Wheel data.</param>
    private void ScrollWithCtrl(PointerRoutedEventArgs e)
    {
        var wheel = e.GetCurrentPoint(ItemsList).Properties;
        if (scrollViewer is not { } viewer || wheel.IsHorizontalMouseWheel || (e.KeyModifiers & VirtualKeyModifiers.Control) == 0)
        {
            return;
        }

        double from = Stopwatch.GetElapsedTime(wheelGoal.At) < WheelTurn ? wheelGoal.Offset : viewer.VerticalOffset;
        double to = Math.Clamp(from - (wheel.MouseWheelDelta / 120.0 * WheelNotch * viewer.ViewportHeight), 0, viewer.ScrollableHeight);
        wheelGoal = (to, Stopwatch.GetTimestamp());
        viewer.ChangeView(null, to, null);
        e.Handled = true;
    }

    /// <summary>
    /// Selects the card the mouse is over, without scrolling to it (it is under the cursor, so it is in view; scrolling
    /// would move other rows under the cursor and select those in turn). The mouse over a row also ends a walk of the
    /// arrow keys through the groups column: Up and Down continue from this row.
    /// </summary>
    /// <param name="card">The card under the mouse.</param>
    private void SelectByPointer(ClipItemViewModel card)
    {
        LeaveGroupsNavigation();
        if (!ReferenceEquals(ItemsList.SelectedItem, card))
        {
            ItemsList.SelectedItem = card;
        }

        HoldCard(card, byPointer: true);
    }

    /// <summary>The card of the list row an element belongs to: itself or an ancestor inside the list, or the box beside it.</summary>
    /// <param name="element">The element under the pointer (an event's original source).</param>
    /// <returns>The card, or <see langword="null"/> for the list's empty space or anything outside it.</returns>
    private ClipItemViewModel? CardUnder(DependencyObject? element)
    {
        if (boxes?.RowOf(element) is { } beside)
        {
            return ItemsList.ItemFromContainer(beside) as ClipItemViewModel;
        }

        for (var current = element; current is not null && !ReferenceEquals(current, ItemsList); current = VisualTreeHelper.GetParent(current))
        {
            if (current is SelectorItem row)
            {
                return ItemsList.ItemFromContainer(row) as ClipItemViewModel;
            }
        }

        return null;
    }
}
