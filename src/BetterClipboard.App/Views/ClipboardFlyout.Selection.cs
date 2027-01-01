using System.Diagnostics;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Services;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Shell;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace BetterClipboard.App.Views;

/// <summary>
/// Selecting several cards, to paste, copy, drag, pin, group or delete them together (CLAUDE.md §2.94; asked for in issue #19).
/// Explorer's keys: Ctrl+click selects a card or takes it out, Shift+click selects the run from the last one. Every card has a box
/// beside it then, and the boxes of the selected ones number the order they will be pasted in. The rules are
/// <see cref="CardSelection"/>'s and <see cref="CardClick"/>'s; here they meet the list.
/// </summary>
/// <remarks>
/// <para>
/// <b>The seam of the feature.</b> <see cref="SelectedCards"/>, <see cref="CardsFor"/> and <see cref="ClearCardSelection"/> are
/// what the paste, the menu and the drag ask; none of them keeps a list of its own.
/// </para>
/// <para>
/// <b>Not the list's own selection.</b> <c>ItemsList.SelectedItem</c> stays what it always was, the current card: the row the
/// mouse and the arrow keys are on. It moves with the mouse, so it could never hold a choice; and the list in WinUI's multiple
/// mode would forget cards the list stops showing, and its check boxes know no order.
/// </para>
/// <para>
/// <b>How long it lives.</b> Through reloads, new copies, tabs, groups and searches, for one use of the panel: it ends when it was
/// used, when the user gives it up (Esc, the bar's ×), and at every summon. A card that is deleted leaves it.
/// </para>
/// <para>UI thread only, like the panel.</para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>The selected cards. Replaced only by <see cref="SetCardSelection"/>, which shows on the cards what changed.</summary>
    private CardSelection cardSelection = CardSelection.None;

    /// <summary>
    /// The selection that was pasted or copied last (<see cref="PasteSelectedCardsAsync"/>): for a moment it is still shown while its
    /// paste begins.
    /// </summary>
    private CardSelection usedSelection = CardSelection.None;

    /// <summary>
    /// Whether a row may carry the words a screen reader hears of a selected card (<see cref="SayOnRow"/>). Rows are reused for
    /// other cards, so from the first selection on every row that is shown is told what it is; before it no row costs anything.
    /// </summary>
    private bool rowsSaySelected;

    /// <summary>
    /// When Ctrl and Shift went down and up: noted by the hook while the app has the keyboard, by the panel itself while it has it
    /// (<see cref="FollowPresses"/>).
    /// </summary>
    private readonly ClickKeyChanges clickKeyChanges = new();

    /// <summary>
    /// The press on the panel that a click may come of, with the keys held at it (<see cref="KeysOfClick"/>); <see langword="null"/>
    /// while no button, finger or pen is down.
    /// </summary>
    private PressWithKeys? pressWithKeys;

    /// <summary>
    /// When the button of the last click the panel has dealt with came up, on the clock of <see cref="ClickKeyChanges.Now"/>: a key
    /// the hook took behind a later click waits for that one (<see cref="HandleNextFocuslessKey"/>).
    /// </summary>
    private long clickDoneAt;

    /// <summary>
    /// The card a click has just taken out of the selection as the last one, and when: the second click of a double click still
    /// selects (<see cref="CardClick.GoesOnSelecting"/>). <see langword="null"/> after any other click.
    /// </summary>
    private (CardKey Card, long At)? takenOutLast;

    /// <summary>
    /// The selected cards in the order they were selected, which is the order they are pasted in; empty while nothing is
    /// selected. A card stays here when the list stops showing it (another tab, a search).
    /// </summary>
    private IReadOnlyList<ChosenCard> SelectedCards => cardSelection.Cards;

    /// <summary>Whether cards are selected that no paste or copy has taken yet: the user is not done with the panel.</summary>
    private bool SelectsMore => !cardSelection.IsEmpty && !ReferenceEquals(cardSelection, usedSelection);

    /// <summary>
    /// What an action started on a card takes: every selected card when that card is one of them, as in Explorer, otherwise
    /// the card alone.
    /// </summary>
    /// <param name="item">The card the action started on.</param>
    /// <returns>At least one card, in the order to paste or drop them.</returns>
    private IReadOnlyList<ChosenCard> CardsFor(ClipItemViewModel item) =>
        cardSelection.Contains(item.Key) ? cardSelection.Cards : [item.Chosen];

    /// <summary>
    /// Selects nothing any more: the selected cards were used (pasted, copied, dropped into another program), or the user
    /// gave them up. Does nothing while nothing is selected.
    /// </summary>
    private void ClearCardSelection() => SetCardSelection(CardSelection.None);

    /// <summary>
    /// The user gives the selection up: Esc, the bar's ×, the menu's <em>Clear selection</em>. Like
    /// <see cref="ClearCardSelection"/>, but a screen reader says so, and the boxes go at once, wherever the mouse is and whatever is
    /// still being pasted: the user has just said that they are done.
    /// </summary>
    private void GiveUpSelection()
    {
        SelectByUser(CardSelection.None);
        ApplyBoxRoom(atOnce: true);
    }

    /// <summary>
    /// Wires what the selection follows (constructor, once): every load of the list brings its cards as they are now.
    /// </summary>
    private void InitializeCardSelection()
    {
        InitializeSelectionBar();
        FollowPresses();
        ViewModel.Reloaded += (_, _) =>
        {
            // The rows a load kept or made show their numbers when they come into view (ItemsList_ContainerContentChanging); here
            // the selection learns what became of its cards, a pin or a group, for what is done with all of them later. Before the
            // keys that waited for this load select among its cards (ReplayMovesForSearch: wired last in the constructor).
            if (!cardSelection.IsEmpty)
            {
                var shown = ShownCards();
                SetCardSelection(cardSelection.FollowKept(shown, IsLiveInShownTab).Refresh(shown));
            }
        };
    }

    /// <summary>
    /// Whether a live card comes from the tab that is shown. Only there an entry with its content stands in its place: elsewhere it
    /// is a copy that has nothing to do with it.
    /// </summary>
    /// <param name="card">A card that is not stored.</param>
    /// <returns><see langword="true"/> for a file opened in Everything in its tab, a shell's command and an agent's prompt in theirs.</returns>
    private bool IsLiveInShownTab(ChosenCard card) =>
        card.Pick is not null ? ViewModel.IsEverythingView
        : card.Command is { } command ? ViewModel.IsShellView && ViewModel.CurrentShell == command.Shell
        : card.Prompt is { } prompt && ViewModel.IsPromptView && ViewModel.CurrentAgent == prompt.Agent;

    /// <summary>
    /// Changes the selection for the user, who did it by hand: shown like every change, and said to screen readers. What the
    /// selection does by itself (it was used, a card was deleted elsewhere, a summon) is not worth a word. The panel's keys are for
    /// the selected cards from here on, also in a pinned panel that had left them to the app (<see cref="TakeKeysAgain"/>).
    /// </summary>
    /// <param name="next">The new selection; the present one again changes nothing.</param>
    private void SelectByUser(CardSelection next)
    {
        if (!ReferenceEquals(next, cardSelection))
        {
            SetCardSelection(next);
            AnnounceSelection();
            if (!next.IsEmpty)
            {
                TakeKeysAgain();
            }
        }
    }

    /// <summary>
    /// Makes a selection the panel's and shows it: the boxes beside the cards and the numbers in them, the words on the rows, the bar
    /// that counts them. The only place that changes it.
    /// </summary>
    /// <param name="next">The new selection; the present one again changes nothing and costs a comparison.</param>
    private void SetCardSelection(CardSelection next)
    {
        if (ReferenceEquals(next, cardSelection))
        {
            return;
        }

        cardSelection = next;
        ShowSelectionInBar();

        // Every card the list holds, not only those in view: a row scrolled away keeps its card, and comes back as it was.
        foreach (var item in ViewModel.Items)
        {
            item.SelectionNumber = NumberOf(item);
        }

        // The room first: the boxes stand in it.
        ApplyBoxRoom();
        ShowBoxes();
        rowsSaySelected = true;
        foreach (var row in RowsInView())
        {
            if (ItemsList.ItemFromContainer(row) is ClipItemViewModel item)
            {
                SayOnRow(row, item.SelectionNumber);
            }
        }
    }

    /// <summary>
    /// A row is about to show a card: the card gets its number, and the row its words. Loads make cards anew, live ones every
    /// time, and a row is reused for another card; a row being shown is the one moment all of them pass.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="item">The card it shows.</param>
    private void MarkSelected(SelectorItem row, ClipItemViewModel item)
    {
        item.SelectionNumber = NumberOf(item);
        if (rowsSaySelected)
        {
            SayOnRow(row, item.SelectionNumber);
        }
    }

    /// <summary>A card's number among the selected cards.</summary>
    /// <param name="item">The card.</param>
    /// <returns>1 for the card selected first; 0 when it is not selected, found out at no cost while nothing is.</returns>
    private int NumberOf(ClipItemViewModel item) => cardSelection.IsEmpty ? 0 : cardSelection.NumberOf(item.Key);

    /// <summary>
    /// Says on a row what its card's box shows as a number, for screen readers and for UI tests, which see neither the box nor the
    /// tint. The list's own "selected" is the current card's.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="number">The card's number; 0 takes the words away.</param>
    private void SayOnRow(SelectorItem row, int number) => AutomationProperties.SetItemStatus(
        row, number == 0 ? string.Empty : UiText.Format($"Selected, {number:N0} of {cardSelection.Count:N0}"));

    /// <summary>The rows the list has made, the few in view and those it keeps ready around them.</summary>
    /// <returns>The rows; one on its way to another card is among them and shows none (<c>ItemFromContainer</c> says so).</returns>
    private IEnumerable<SelectorItem> RowsInView() => ItemsList.ItemsPanelRoot is { } panel ? panel.Children.OfType<SelectorItem>() : [];

    /// <summary>The cards the list shows, from top to bottom, as a selection holds them.</summary>
    /// <returns>One per row that is loaded.</returns>
    private ChosenCard[] ShownCards() => [.. ViewModel.Items.Select(item => item.Chosen)];

    /// <summary>
    /// Remembers the keys of every press on the panel for as long as it lasts (wired once). The presses and releases of rows and
    /// buttons too, which deal with theirs themselves.
    /// </summary>
    private void FollowPresses()
    {
        Root.AddHandler(
            UIElement.PointerPressedEvent,
            new PointerEventHandler((_, e) =>
            {
                var press = KeysAt(MomentOf(e), e.GetCurrentPoint(null).Position);
                press.IsMouse = e.Pointer.PointerDeviceType == PointerDeviceType.Mouse;
                press.IsOnBox = boxes?.RowOf(e.OriginalSource) is not null;
                pressWithKeys = press;
            }),
            handledEventsToo: true);
        Root.AddHandler(
            UIElement.PointerMovedEvent,
            new PointerEventHandler((_, e) =>
            {
                LetBarTakeClicks();
                LeaveBoxes(e);
                if (pressWithKeys is { } press)
                {
                    press.NoteMove(e.GetCurrentPoint(null).Position);
                }
            }),
            handledEventsToo: true);
        Root.PointerExited += (_, _) => LeaveBoxes();
        var ended = new PointerEventHandler((_, e) => EndPress(e, released: false));
        Root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) => EndPress(e, released: true)), handledEventsToo: true);
        Root.AddHandler(UIElement.PointerCanceledEvent, ended, handledEventsToo: true);
        Root.AddHandler(UIElement.PointerCaptureLostEvent, ended, handledEventsToo: true);

        // The panel's own keys, while it has the keyboard. From the island below XAML: its key events come without their time.
        Root.Loaded += FollowKeysOnce;

        void FollowKeysOnce(object sender, RoutedEventArgs e)
        {
            Root.Loaded -= FollowKeysOnce;
            var keys = InputKeyboardSource.GetForIsland(Root.XamlRoot.ContentIsland);
            keys.KeyDown += (_, key) => UiCallbacks.Run(() => NoteClickKey(key, down: true));
            keys.KeyUp += (_, key) => UiCallbacks.Run(() => NoteClickKey(key, down: false));
        }
    }

    /// <summary>
    /// A press on the panel is over. The click is raised with the release, before or after this: the press is forgotten when both are
    /// done, unless the next one is there by then. Only then a key that was pressed behind the click may act
    /// (<see cref="KeyAfterClick"/>), and a click that the list did not make is made up for.
    /// </summary>
    /// <param name="e">Its end.</param>
    /// <param name="released">Whether the button came up, rather than the press being canceled or taken over.</param>
    private void EndPress(PointerRoutedEventArgs e, bool released)
    {
        var press = pressWithKeys;
        long at = MomentOf(e);
        DispatcherQueue.TryEnqueueGuarded(() =>
        {
            if (released && press is not null)
            {
                FinishLostClick(press);
            }

            clickDoneAt = Math.Max(clickDoneAt, at);
            if (ReferenceEquals(pressWithKeys, press))
            {
                pressWithKeys = null;
            }
        });
    }

    /// <summary>When a press was made, on the panel or on a peek over it.</summary>
    /// <param name="e">Its event, however late it comes.</param>
    /// <returns>The moment, on the clock of <see cref="ClickKeyChanges.Now"/>.</returns>
    private static long MomentOf(PointerRoutedEventArgs e) => (long)e.GetCurrentPoint(null).Timestamp;

    /// <summary>
    /// The keys the user held at a moment that has passed (<see cref="ClickKeyChanges"/>); the Ctrl a paste held then is not theirs
    /// (<see cref="KeyboardInput.HeldCtrlAt"/>).
    /// </summary>
    /// <remarks>
    /// While a paste holds their keys back, only its guard knows of them (<see cref="PasteKeyGuard.ClickKeysAt"/>): in a pinned panel
    /// the user picks the next cards while the last ones still go in, which takes seconds when they are several.
    /// </remarks>
    /// <param name="at">The moment, on the clock of <see cref="ClickKeyChanges.Now"/>.</param>
    /// <param name="place">Where the press was made in the panel; <see langword="null"/> for one that was made on a peek.</param>
    /// <returns>The keys.</returns>
    private PressWithKeys KeysAt(long at, Point? place = null)
    {
        var held = PasteKeyGuard.ClickKeysAt(at);
        return new(
            held?.Ctrl ?? (clickKeyChanges.WasHeld(ClickKey.Ctrl, at, IsKeyDown(VirtualKey.Control)) && !KeyboardInput.HeldCtrlAt(at)),
            held?.Shift ?? clickKeyChanges.WasHeld(ClickKey.Shift, at, IsKeyDown(VirtualKey.Shift)),
            at,
            place);
    }

    /// <summary>Notes Ctrl or Shift going down or up while the panel has the keyboard (<see cref="clickKeyChanges"/>).</summary>
    /// <param name="key">The key event of the panel's island; other keys and the repeats of a held one are nothing to note.</param>
    /// <param name="down">Whether the key went down.</param>
    private void NoteClickKey(Microsoft.UI.Input.KeyEventArgs key, bool down)
    {
        if (ClickKeyOf(key.VirtualKey) is { } which && !(down && key.KeyStatus.WasKeyDown))
        {
            clickKeyChanges.Note(which, down, ClickKeyChanges.MomentOfKey(key.Timestamp, Environment.TickCount64, ClickKeyChanges.Now));
        }
    }

    /// <summary>Which of the two keys that change what a click does a key is, on either side of the keyboard.</summary>
    /// <param name="key">The key.</param>
    /// <returns>Ctrl or Shift; <see langword="null"/> for every other key.</returns>
    private static ClickKey? ClickKeyOf(VirtualKey key) => key switch
    {
        VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl => ClickKey.Ctrl,
        VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift => ClickKey.Shift,
        _ => null,
    };

    /// <summary>
    /// Whether Ctrl and Shift belong to the click being handled: as they were when the button went down, however late the panel
    /// gets to it (<see cref="ClickKeyChanges"/> says why that matters). A key pressed has no such trouble: it comes with its
    /// modifiers, from the hook, or behind them, from Windows.
    /// </summary>
    /// <returns>Both keys; as they are now for a click nobody pressed for, a screen reader's.</returns>
    private (bool Ctrl, bool Shift) KeysOfClick() =>
        pressWithKeys is { } press ? (press.Ctrl, press.Shift) : (IsKeyDown(VirtualKey.Control), IsKeyDown(VirtualKey.Shift));

    /// <summary>
    /// A click on a card or its box, by the keys held and by whether cards are selected (<see cref="CardClick.ActionFor"/>): it
    /// pastes, or it changes the selection and leaves the panel as it is. The click that takes the last card out gives a pinned
    /// panel's keys back (<see cref="LeaveKeysAgain"/>).
    /// </summary>
    /// <param name="item">The clicked card.</param>
    /// <param name="press">
    /// The keys of a press the panel itself knows no more, or never saw: of a drag that was a click after all, of a press on the
    /// peek. <see langword="null"/> for the click being handled.
    /// </param>
    private void ClickCard(ClipItemViewModel item, PressWithKeys? press = null)
    {
        var (ctrl, shift) = press is { } made ? (made.Ctrl, made.Shift) : KeysOfClick();

        // Set before the selection changes: the boxes stay where they are for a mouse that is on them (ApplyBoxRoom).
        boxesForMouse = (press ?? pressWithKeys) is { IsOnBox: true, IsMouse: true };

        // A box is there to select with, also when no card is selected any more (ApplyBoxRoom).
        bool selecting = !cardSelection.IsEmpty
            || (press ?? pressWithKeys) is { IsOnBox: true }
            || (takenOutLast is { } last && CardClick.GoesOnSelecting(last.Card == item.Key, Stopwatch.GetElapsedTime(last.At), MouseState.DoubleClickTime));
        takenOutLast = null;
        switch (CardClick.ActionFor(ctrl, shift, selecting, isPicture: item.Kind == ClipKind.Image))
        {
            case CardClickAction.Paste:
                _ = PasteItemAsync(item, plainText: false);
                return;
            case CardClickAction.PasteAsText:
                _ = PasteItemAsync(item, plainText: true);
                return;
            case CardClickAction.Toggle:
                SelectByUser(cardSelection.Toggle(item.Chosen));
                takenOutLast = cardSelection.IsEmpty ? (item.Key, Stopwatch.GetTimestamp()) : null;
                break;
            case CardClickAction.SelectRun:
                SelectByUser(cardSelection.SelectRun(ShownCards(), item.Key));
                break;
            case CardClickAction.AddRun:
                SelectByUser(cardSelection.SelectRun(ShownCards(), item.Key, add: true));
                break;
        }

        LeaveKeysAgain();
        StayOnCard(item);
    }

    /// <summary>
    /// Runs the click of a press that WinUI lost: the list changed before the button came up, because the card pasted just before moved to
    /// the top or a new copy came. WinUI makes no click then, on this card or the one that is there now (0 of 18 in the QA of
    /// 2026-12-25); but the user clicked the card they saw. And of a press on the box beside a card, which is no part of the row for WinUI
    /// (<see cref="Controls.CardBoxes"/>).
    /// </summary>
    /// <remarks>
    /// WinUI's own click comes before the release reaches the panel's root (180 of 180), so by now it has been made, or never will be.
    /// </remarks>
    /// <param name="press">The press, whose release the list has dealt with by now.</param>
    private void FinishLostClick(PressWithKeys press)
    {
        // Still there: no click came of it (ItemsList_ItemClick), and no drag has begun. A card that has left the list, deleted from
        // elsewhere, cannot be clicked any more.
        if (cardPress is { RunsClick: false } lost && cardDrag is null && presented && press.IsMouse
            && CardDrag.IsClick(press.Farthest, quick: false) && ViewModel.Items.Contains(lost.Card))
        {
            cardPress = null;
            ClickCard(lost.Card, press);
        }
    }

    /// <summary>Ctrl+Space: selects the current card, or takes it out. Nothing happens in an empty list.</summary>
    private void ToggleCurrentCard()
    {
        if (Selected is { } item)
        {
            SelectByUser(cardSelection.Toggle(item.Chosen));
        }
    }

    /// <summary>
    /// Shift with a key that moved the current card: selects the run from the anchor to the row it reached. Without an anchor in
    /// the list the run starts at the row it left, so with nothing selected the card the user was on is the first.
    /// </summary>
    /// <param name="from">The row the key left; -1 when there was none.</param>
    /// <param name="to">The row it reached, the same one at the list's end.</param>
    /// <param name="adds">Whether the run is added to what is selected (Ctrl held as well).</param>
    private void SelectRunByKeys(int from, int to, bool adds)
    {
        var shown = ShownCards();
        SelectByUser(cardSelection.SelectRun(shown, shown[to].Key, adds, from >= 0 && from < shown.Length ? shown[from].Key : null));
    }

    /// <summary>
    /// Keeps a card that was clicked the current one. The list answers a Ctrl+click on its current row by having none any more:
    /// Enter, Del and the arrow keys would then start from nowhere, although the mouse has not moved.
    /// </summary>
    /// <param name="item">The clicked card.</param>
    private void StayOnCard(ClipItemViewModel item)
    {
        var held = HeldNow();
        ItemsList.SelectedItem = item;
        HoldAgain(held, item);

        // The list tells of the click before it changes its row or after it; looked at once more when it is done.
        DispatcherQueue.TryEnqueueGuarded(() =>
        {
            if (ItemsList.SelectedItem is null && ViewModel.Items.Contains(item))
            {
                ItemsList.SelectedItem = item;
                HoldAgain(held, item);
            }
        });
    }

    /// <summary>
    /// Pastes all selected cards in the order they were selected, or only copies them, and lets them go: they were used. A panel
    /// that stays open starts over with nothing selected.
    /// </summary>
    /// <param name="plainText">Everything as text: files and pictures as their paths.</param>
    /// <param name="paste">Whether to paste into the window the user came from; otherwise they are only put on the clipboard.</param>
    /// <param name="timeline">The paste's timeline, started at the key that asked for it; <see langword="null"/> starts one now.</param>
    /// <returns>A task completing when pasted or copied; the controller logs failures and never throws them.</returns>
    private async Task PasteSelectedCardsAsync(bool plainText, bool paste = true, PasteTimeline? timeline = null)
    {
        // Under way before the cards lose their numbers, so that nothing stands between the key and the paste; and let go before
        // it is done, so that cards the user selects meanwhile on a panel that stays open are theirs to keep. The boxes go last.
        usedSelection = cardSelection;
        var used = controller.PasteCardsAsync(SelectedCards, plainText, paste, timeline);
        pastesUnderWay++;
        try
        {
            ClearCardSelection();
            await used;
        }
        finally
        {
            pastesUnderWay--;
        }

        if (!closingForExit)
        {
            ApplyBoxRoom();
        }
    }

    /// <summary>
    /// The history changed: a selected entry that was deleted leaves the selection, one that was pinned, grouped or edited is taken
    /// over as it is now.
    /// </summary>
    /// <param name="change">What changed.</param>
    private void NoteSelectionHistoryChange(ClipChangedEventArgs change)
    {
        if (cardSelection.IsEmpty)
        {
            return;
        }

        if (change.Kind == ClipChangeKind.Reset)
        {
            // Many entries at once (Clear history, an import, a group deleted), and nobody says which.
            _ = ReadSelectedCardsAgainAsync();
        }
        else if (change.Kind == ClipChangeKind.Removed && change.EntryId is { } gone)
        {
            SetCardSelection(cardSelection.Without([new CardKey(gone, null)]));
        }
        else if (change.Entry is { } entry)
        {
            SetCardSelection(cardSelection.Refresh([new ChosenCard(entry)]));
        }
    }

    /// <summary>
    /// Asks the history which selected entries are still there, and lets go of the others. Cards that are not stored stay: the
    /// history does not know them.
    /// </summary>
    /// <returns>A task completing when done; a failure is logged and leaves the selection as it is.</returns>
    private async Task ReadSelectedCardsAgainAsync()
    {
        try
        {
            long[] asked = [.. SelectedCards.Where(card => card.IsStored).Select(card => card.Entry.Id)];
            if (asked.Length == 0)
            {
                return;
            }

            var found = await controller.History.GetEntriesAsync(asked);

            // On the selection as it is by now: the user may have gone on selecting while the history was read.
            var left = found.Select(entry => entry.Id).ToHashSet();
            SetCardSelection(cardSelection
                .Without(asked.Where(id => !left.Contains(id)).Select(id => new CardKey(id, null)))
                .Refresh(found.Select(entry => new ChosenCard(entry))));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Reading the selected cards again failed ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>
    /// Takes a card that is not stored out of the list and out of the selection: it was hidden or forgotten, and unlike for an
    /// entry no change of the history says so.
    /// </summary>
    /// <param name="item">The card.</param>
    private void RemoveLiveCard(ClipItemViewModel item)
    {
        ViewModel.RemoveItem(item);
        SetCardSelection(cardSelection.Without([item.Key]));
    }

    /// <summary>One press on the panel: an object of its own, so that its end cannot be taken for the next one's.</summary>
    /// <param name="ctrl">Whether Ctrl was held when it was made.</param>
    /// <param name="shift">Whether Shift was.</param>
    /// <param name="at">When it was made, on the clock of <see cref="ClickKeyChanges.Now"/>.</param>
    /// <param name="place">Where it was made in the panel, or <see langword="null"/> when that does not matter.</param>
    private sealed class PressWithKeys(bool ctrl, bool shift, long at, Point? place = null)
    {
        /// <summary>
        /// Whether it is no older than a click may last (<see cref="CardDrag.IsClick"/>), asked while its click is handled: a panel
        /// that comes to it late counts it as slow, and then the way the hand slipped decides.
        /// </summary>
        public bool IsQuick => ClickKeyChanges.Now - at <= MouseState.DoubleClickTime.TotalMicroseconds;

        /// <summary>Whether the mouse made it, rather than a finger or a pen.</summary>
        public bool IsMouse { get; set; }

        /// <summary>Whether it was made on the box beside a card (<see cref="Controls.CardBoxes.RowOf"/>): a click that comes of it never pastes.</summary>
        public bool IsOnBox { get; set; }

        /// <summary>
        /// The farthest the pointer went from the press on either axis, in DIPs (<see cref="CardDrag.IsClick"/>). By the pointer's
        /// own events: they wait for a busy thread in their order, so a quick flick shows, which a look at the mouse can miss.
        /// </summary>
        public double Farthest { get; private set; }

        /// <summary>The pointer moved while the button was down.</summary>
        /// <param name="to">Where to, in the panel.</param>
        public void NoteMove(Point to)
        {
            if (place is { } from)
            {
                Farthest = Math.Max(Farthest, Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)));
            }
        }

        /// <summary>Whether it was made with Ctrl.</summary>
        public bool Ctrl { get; } = ctrl;

        /// <summary>Whether it was made with Shift.</summary>
        public bool Shift { get; } = shift;
    }
}
