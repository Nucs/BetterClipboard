using System.Diagnostics;
using BetterClipboard.App.Controls;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;

// Alone: Windows.System has a DispatcherQueueTimer of its own.
using VirtualKey = Windows.System.VirtualKey;

namespace BetterClipboard.App.Views;

/// <summary>
/// Dragging cards out of the panel (CLAUDE.md §2.94, issue #19): into any other program, which gets the files of pictures and
/// copied files and the text of the others, or onto a group's icon, which every dragged card then joins. A selected card takes
/// all selected ones along, another card goes alone.
/// </summary>
/// <remarks>
/// <para>
/// <b>A drag of its own, not the list's.</b> WinUI's list can drag its rows, but it alone decides when, and a hand that slips by
/// five pixels while clicking then pastes nothing. Here a press is followed by looks at the mouse (<see cref="LookAtCardDrag"/>)
/// and becomes a drag beyond <see cref="CardDrag.StartDistance"/>; one that ends on its card after hardly more than that is run
/// as the click it was (<see cref="CardDrag.EndOf"/>). The list's own pointer events would not do: they end at the edge of the
/// window, so a quick hand would leave the panel without a drag. Fingers and pens keep the list's drag onto the groups, which
/// knows how to tell it from scrolling (<see cref="ApplyListDrag"/>).
/// </para>
/// <para>
/// <b>What the target gets</b> is <see cref="CardDragContent"/>'s, handed to Windows as a data object of BetterClipboard's own
/// (<see cref="DragData"/>), so that files are written when a program asks for them and the panel's thread is never held up by
/// it. WinUI runs the drag itself: Windows' own way (<c>DoDragDrop</c>) never ends in a WinUI process, whose mouse comes as
/// pointer messages (<c>tools/probes/drag_out_lab</c>).
/// </para>
/// <para>
/// <b>The panel stays while the cards are in the user's hand</b> (<see cref="IsCarryingCards"/>): whatever window comes to the
/// front, whatever the shortcut or the keys ask for. Esc gives the drag up, also while the app has the keyboard, and does nothing
/// else. As soon as the button is up, leaving the panel counts again: a program that asks a question about the drop must not find
/// the panel over it for good.
/// </para>
/// <para>
/// <b>Onto a group's icon.</b> Windows puts the window of a drop in front, whatever its style says, and an app that lost the
/// front for a hundredth of a second has ended its rename. So the icons say what a drop would do and take none from the mouse:
/// the cards let go on one are noticed by the button that is up as they leave it (<see cref="LeaveGroupIconAsync"/>). A finger's
/// or a pen's drag still drops there, and the front goes back afterwards.
/// </para>
/// <para>
/// <b>Afterwards</b> (<see cref="FinishCardDrag"/>) a drop into another program is a paste's twin: the selection ends, the
/// history learns of the use, and the panel goes unless it is pinned. After any other end everything is as it was before,
/// the keyboard included (<see cref="CardDrag.KeyboardAfter"/>).
/// </para>
/// <para>
/// <b>Once the cards have left the panel</b> it gets out of the way, and where a program takes no drop they are pasted
/// (<c>ClipboardFlyout.DropPaste.cs</c>, CLAUDE.md §2.95).
/// </para>
/// <para>UI thread only; what other programs ask for is answered elsewhere (<see cref="CardDragContent"/>).</para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>How often the mouse is looked at from the press on a card to the end of its drag: about once per frame.</summary>
    private static readonly TimeSpan CardDragLookInterval = TimeSpan.FromMilliseconds(15);

    /// <summary>
    /// How long after a drop inside the panel the front is looked at once more: Windows puts the panel's window there a few dozen
    /// milliseconds after the drop.
    /// </summary>
    private static readonly TimeSpan DropInPanelSettleTime = TimeSpan.FromMilliseconds(80);

    /// <summary>The press on a card that has not become a drag yet, or <see langword="null"/>.</summary>
    private CardPress? cardPress;

    /// <summary>
    /// The drag of cards under way, or <see langword="null"/>: from the move that began it until its end was dealt with, which can
    /// be long after the button came up (a program that takes its time with the drop).
    /// </summary>
    private CardDragRun? cardDrag;

    /// <summary>Looks at the mouse while a press or a drag of cards is under way; made at the first press.</summary>
    private DispatcherQueueTimer? cardDragTimer;

    /// <summary>What follows the pointer, and what the mouse's drags start from; made at the first drag.</summary>
    private DraggedCardsPicture? draggedCards;

    /// <summary>
    /// Whether the last key was the Esc that gave a drag up: held down, it goes on coming, and would clear the search and close
    /// the panel next.
    /// </summary>
    private bool escapeGaveDragUp;

    /// <summary>What the list was last touched with, by which it may use its own drag or not (<see cref="ApplyListDrag"/>).</summary>
    private PointerDeviceType listPointer = PointerDeviceType.Mouse;

    /// <summary>
    /// Whether the user holds cards of the panel in hand right now. The panel stays then, whatever the pointer, the keyboard or
    /// the window in front do; <see langword="false"/> from the moment the button comes up, also while the target still works on
    /// the drop.
    /// </summary>
    public bool IsCarryingCards => cardDrag is { IsHeld: true };

    /// <summary>Wires the presses on cards (constructor, once).</summary>
    private void InitializeCardDrag()
    {
        // Also presses a row has dealt with: it takes them for its click.
        ItemsList.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(ItemsList_PressedForDrag), handledEventsToo: true);
        ItemsList.PointerEntered += (_, e) => ApplyListDrag(e.Pointer.PointerDeviceType);
    }

    /// <summary>
    /// Lets the list drag its rows with WinUI's own drag, for fingers and pens over an open groups column, as it always did: the
    /// list tells such a drag from scrolling by a rest of the finger. Never for the mouse, whose drags are
    /// <see cref="BeginCardDrag"/>'s: both at once would drag twice.
    /// </summary>
    /// <param name="pointer">What the list is being touched with; <see langword="null"/> when only the column changed.</param>
    private void ApplyListDrag(PointerDeviceType? pointer = null)
    {
        listPointer = pointer ?? listPointer;
        bool dragsItself = groupsPaneOpen && listPointer is PointerDeviceType.Touch or PointerDeviceType.Pen;

        // Set only when it changes: the list tells every row, and this is asked for each row the pointer enters.
        if (ItemsList.CanDragItems != dragsItself)
        {
            ItemsList.CanDragItems = dragsItself;
        }
    }

    /// <summary>The left button went down in the list: on a card, that may become a drag.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">Pointer data; its source is the element pressed.</param>
    private void ItemsList_PressedForDrag(object sender, PointerRoutedEventArgs e)
    {
        cardPress = null;

        // A peek is on its way. It does not have the mouse yet, for the list saw this press, but it may still take the release: then
        // the list makes no click, and the press must (LookAtCardDrag).
        var keys = peekPopup is null && textPeekPopup is null ? null : KeysAt(MomentOf(e));
        HidePeek();
        if (boxes?.RowOf(e.OriginalSource) is { } beside)
        {
            // On the box beside a card, which is no part of the row for WinUI: a press on the card all the same, for a click
            // (ReleaseBox) and for a drag.
            if (ItemsList.ItemFromContainer(beside) is ClipItemViewModel its)
            {
                PressCard(its, beside, e);
            }

            return;
        }

        for (var element = e.OriginalSource as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is ButtonBase)
            {
                // The eye: a button is pressed, not the card it stands on.
                return;
            }

            if (element is SelectorItem row)
            {
                if (ItemsList.ItemFromContainer(row) is ClipItemViewModel card)
                {
                    PressCard(card, row, e, keys, runsClick: keys is not null);
                }

                return;
            }
        }
    }

    /// <summary>
    /// A press on a card, or on the peek that shows its picture: from here on the mouse is looked at until the button comes up or
    /// the press becomes a drag.
    /// </summary>
    /// <param name="card">The card.</param>
    /// <param name="row">Its row.</param>
    /// <param name="e">The press; <see langword="null"/> for one that no event told of (<see cref="LookForUntoldPress"/>).</param>
    /// <param name="keys">The keys held at a press the panel itself did not see to its end; <see langword="null"/> for the panel's own.</param>
    /// <param name="runsClick">Whether the press is a click when no drag comes of it and the list makes none.</param>
    /// <param name="through">The peek it was made on, closed by now; <see langword="null"/> for a press on the card itself.</param>
    private void PressCard(
        ClipItemViewModel card, SelectorItem row, PointerRoutedEventArgs? e, PressWithKeys? keys = null, bool runsClick = false, Popup? through = null)
    {
        // One drag at a time; and no drag begins under a menu, a flyout or a viewer, whose press this is then.
        if (e is { Pointer.PointerDeviceType: not PointerDeviceType.Mouse } || cardDrag is not null || openPopups > 0 || !presented)
        {
            return;
        }

        var point = e?.GetCurrentPoint(row);
        if (point is { Properties.IsLeftButtonPressed: false } || ScreenPointer.Cursor() is not { } at)
        {
            return;
        }

        cardPress = new CardPress(card, row, point, new CardDragTrack(at.X, at.Y, Scale, Stopwatch.GetElapsedTime(0)), keys, runsClick)
        {
            At = e is null ? ClickKeyChanges.Now : MomentOf(e),
            Through = through,
        };
        StartLooksAtMouse();
    }

    /// <summary>
    /// The longest a press that is over waits for the panel to hear of its release: on a busy panel the look at the mouse comes
    /// first.
    /// </summary>
    private static readonly TimeSpan ReleaseWait = TimeSpan.FromSeconds(1);

    /// <summary>Starts the looks at the mouse, or lets them go on; they end by themselves (<see cref="LookAtCardDrag"/>).</summary>
    private void StartLooksAtMouse()
    {
        if (cardDragTimer is null)
        {
            cardDragTimer = DispatcherQueue.CreateTimer();
            cardDragTimer.Interval = CardDragLookInterval;
            cardDragTimer.IsRepeating = true;
            cardDragTimer.Tick += CardDragTimer_Tick;
        }

        cardDragTimer.Start();
    }

    /// <summary>The looks at the mouse (<see cref="CardDragLookInterval"/>).</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Unused.</param>
    private void CardDragTimer_Tick(DispatcherQueueTimer sender, object args) => UiCallbacks.Run(LookAtCardDrag);

    /// <summary>
    /// Takes a look at the mouse for the press or the drag under way: the press becomes a drag, or was a click; the drag notes how
    /// far it went and which window lies under it. And for a press on a new peek that no event tells of
    /// (<see cref="LookForUntoldPress"/>). Ends the looks when there is nothing left to follow.
    /// </summary>
    private void LookAtCardDrag()
    {
        bool down = MouseState.IsPrimaryButtonDown();
        var now = Stopwatch.GetElapsedTime(0);
        LookForUntoldPress(down);
        if (ScreenPointer.Cursor() is { } at)
        {
            if (cardPress is { } press)
            {
                if (press.Track.Look(at.X, at.Y, down, now))
                {
                    cardPress = null;
                    BeginCardDrag(press);
                }
                else if (!press.Track.IsHeld && press is { RunsClick: true, WasUp: false })
                {
                    // The list may have got the release after all, and its click be on its way (ItemsList_ItemClick): one more look.
                    press.WasUp = true;
                }
                else if (!press.Track.IsHeld && !press.RunsClick && press.At > clickDoneAt && press.Track.SinceUp(now) < ReleaseWait)
                {
                    // The panel has yet to hear of the release, and may have to make the click itself (FinishLostClick).
                }
                else if (!press.Track.IsHeld)
                {
                    cardPress = null;
                    if (press.RunsClick && CardDrag.IsClick(press.Track.Farthest, press.Track.Lasted <= MouseState.DoubleClickTime && StillOverHoveredCard(press.Row)))
                    {
                        ClickCard(press.Card, press.Keys);
                    }

                    clickDoneAt = ClickKeyChanges.Now;
                }
            }
            else if (cardDrag is { Track: { } track } run)
            {
                track.Look(at.X, at.Y, down, now);
                StandAside(run, at, now);
                if (track.IsHeld)
                {
                    LookUnderCards(run, at);
                }
                else
                {
                    if (run.LetGoAt is null)
                    {
                        LookWhereLetGo(run, at);
                    }

                    LeaveKeysWhileAside();
                    TakeSignDown(track.SinceUp(now));
                    EndIfLeftBehind(run);
                }
            }
        }
        else if (!down)
        {
            // Another desktop has the mouse (a locked PC): a press there is over.
            cardPress = null;
        }

        if (cardPress is null && cardDrag is null && !WatchesForUntoldPress)
        {
            cardDragTimer?.Stop();
        }
    }

    /// <summary>
    /// A press has become a drag: the cards are named to Windows, which carries them from here on. With Ctrl held at the press the
    /// card joins the selected ones first (<see cref="CardDrag.SelectsFirst"/>).
    /// </summary>
    /// <param name="press">The press.</param>
    private void BeginCardDrag(CardPress press)
    {
        if (press.Point is not { } taken || !ReferenceEquals(ItemsList.ItemFromContainer(press.Row), press.Card))
        {
            // WinUI starts a drag only from a press it told of. Or the list was loaded anew under the press, and its row shows another
            // card now: nobody took hold of that one.
            return;
        }

        // Read now, while the press is still the panel's: WinUI ends it for the panel as soon as the drag begins.
        var (ctrl, shift) = press.Keys is { } keys ? (keys.Ctrl, keys.Shift) : KeysOfClick();
        if (CardDrag.SelectsFirst(ctrl, selecting: !cardSelection.IsEmpty, isSelected: cardSelection.Contains(press.Card.Key)))
        {
            SelectByUser(cardSelection.Toggle(press.Card.Chosen));
        }

        var cards = CardsFor(press.Card);
        var content = new CardDragContent(controller, cards);
        if (content.Formats.Count == 0)
        {
            return;
        }

        var run = new CardDragRun(press.Card, press.Row, cards, content, press.Track)
        {
            Keys = new PressWithKeys(ctrl, shift, ClickKeyChanges.Now),
            PanelHasKeyboard = !focusless,
            FrontBefore = ForegroundContext.Capture().TargetWindow,
            Through = press.Through,

            // Before the picture of the cards, which keeps this thread busy: a quick hand has let go by the time it is made.
            Trail = MouseTrail.Follow(),
        };
        cardDrag = run;
        HidePeek();
        var (source, point) = PictureOf(press, taken, cards.Count) ?? (press.Row, taken);
        run.WaitForStart(source, (_, start) =>
        {
            run.StopWaitingForStart();
            OfferCards(run, start);
        });
        try
        {
            var operation = source.StartDragAsync(point);
            run.Operation = operation;
            operation.Completed = (finished, status) => DispatcherQueue.TryEnqueueGuarded(() => FinishCardDrag(run, WasTaken(finished, status)));
            AppLog.Info($"Card drag started ({cards.Count} card(s): {string.Join(", ", content.Formats.Select(format => format.Name))}).");
        }
        catch (Exception ex)
        {
            // Without a drag the press is over, and the next one begins anew.
            run.StopWaitingForStart();
            run.Trail?.Dispose();
            draggedCards?.Clear();
            cardDrag = null;
            AppLog.Warn($"WinUI did not start a card drag ({ex.GetType().Name} 0x{ex.HResult:X8}).");
        }
    }

    /// <summary>What is to follow the pointer, laid out for a drag that starts from it (<see cref="DraggedCardsPicture"/>).</summary>
    /// <param name="press">The press the drag began with.</param>
    /// <param name="taken">Where it took the card, in the row's coordinates (<see cref="CardPress.Point"/>).</param>
    /// <param name="cards">How many cards are dragged.</param>
    /// <returns>
    /// The element to start the drag from and the press as it sees it; <see langword="null"/> when there is none (logged unless
    /// the row merely has no size): the drag then starts from the row, which WinUI shows by itself.
    /// </returns>
    private (UIElement Source, PointerPoint Press)? PictureOf(CardPress press, PointerPoint taken, int cards)
    {
        try
        {
            draggedCards ??= new DraggedCardsPicture(Root, ItemsList.ItemTemplate);
            return draggedCards.Arrange(press.Card, press.Row, taken, cards);
        }
        catch (Exception ex)
        {
            // A drag without its picture is still the drag the user wants.
            draggedCards?.Clear();
            AppLog.Warn($"The picture of a card drag could not be made ({ex.GetType().Name} 0x{ex.HResult:X8}); WinUI shows the row.");
            return null;
        }
    }

    /// <summary>
    /// WinUI asks what is dragged. Answered at once, without a wait of any kind: until the answer the cards have not left the list,
    /// and a button that comes up meanwhile ends the drag before it began.
    /// </summary>
    /// <param name="run">The drag.</param>
    /// <param name="start">WinUI's question.</param>
    private static void OfferCards(CardDragRun run, DragStartingEventArgs start)
    {
        try
        {
            // A copy, always: nothing the user drags out of a history leaves the folder it lies in.
            start.AllowedOperations = DataPackageOperation.Copy;
            DragData.Give(start.Data, run.Content.Formats, run.Content.NoteTaken);
        }
        catch (Exception ex)
        {
            // Without its data the drag would end in a program that gets nothing.
            start.Cancel = true;
            AppLog.Warn($"A card drag could not offer its cards ({ex.GetType().Name} 0x{ex.HResult:X8}).");
        }
    }

    /// <summary>What a drag that ended says about its target.</summary>
    /// <param name="finished">The drag.</param>
    /// <param name="status">How it ended.</param>
    /// <returns>Whether something took the cards; <see langword="false"/> for a drag given up, refused or failed (logged).</returns>
    private static bool WasTaken(IAsyncOperation<DataPackageOperation> finished, AsyncStatus status)
    {
        if (status == AsyncStatus.Error)
        {
            AppLog.Warn($"WinUI ended a card drag with an error (0x{finished.ErrorCode?.HResult ?? 0:X8}).");
        }

        return status == AsyncStatus.Completed && finished.GetResults() != DataPackageOperation.None;
    }

    /// <summary>
    /// The button is up and the drag is not over: usually because the program under it takes its time. When WinUI has only missed
    /// the release (<see cref="CardDrag.IsLeftBehind"/>), the panel ends the drag, or the cards would hang over the desktop.
    /// </summary>
    /// <param name="run">The drag.</param>
    private static void EndIfLeftBehind(CardDragRun run)
    {
        var now = Stopwatch.GetElapsedTime(0);
        if (run.LetGoAt is null)
        {
            run.LetGoAt = now;
            run.AsksBefore = run.Content.Asks;
        }

        // Over already, it may still be looked for a place to paste into (FindPlaceAsync): nothing was left behind then.
        if (run.IsOver || run.IsGivenUp || now - run.LetGoAt < CardDrag.LeftBehindAfter || now < run.AskAgainAt)
        {
            return;
        }

        // Twice a second at most: a window that does not answer holds this thread for as long as it is asked.
        run.AskAgainAt = now + TimeSpan.FromMilliseconds(500);
        if (CardDrag.IsLeftBehind(now - run.LetGoAt.Value, wasAsked: run.Content.Asks > run.AsksBefore, MouseState.Answers(run.Under)))
        {
            AppLog.Info("A card drag went on although the button was up: ended.");
            End(run);
        }
    }

    /// <summary>
    /// A drag of cards is over, wherever it ended: runs the click it was, or lets the panel go as after a paste, or puts
    /// everything back as it was before. Once per drag.
    /// </summary>
    /// <param name="run">The drag.</param>
    /// <param name="taken">Whether something took the cards.</param>
    /// <remarks><c>async void</c>: started by the drag's end, awaited by nobody; it catches everything itself.</remarks>
    private async void FinishCardDrag(CardDragRun run, bool taken)
    {
        if (run.IsOver)
        {
            return;
        }

        // With the button still down nobody let go of the cards: the panel or Windows gave the drag up (Esc, the other button).
        bool givenUp = run.IsGivenUp || (run.Track is not null && run.IsHeld);

        // One more look: the drag may be over before the timer has seen the button come up, and the last look of a panel that was
        // busy may be long past.
        if (run.Track is { IsHeld: true } track && ScreenPointer.Cursor() is { } at)
        {
            track.Look(at.X, at.Y, MouseState.IsPrimaryButtonDown(), Stopwatch.GetElapsedTime(0));
            if (!track.IsHeld)
            {
                LookWhereLetGo(run, at);
            }
        }

        run.IsOver = true;
        run.StopWaitingForStart();
        try
        {
            if (closingForExit)
            {
                // The window is going, and the app with it: nothing here may touch the list any more.
                return;
            }

            if (cardDrag is null || ReferenceEquals(cardDrag, run))
            {
                // Not while the next drag shows it already.
                draggedCards?.Clear();
                dropSign?.Hide();
            }

            // The panel's own window takes nothing but a drop on a group; if something of it ever does, the panel must not go. And once it
            // has stepped aside, there is no card in it for the drag to end on, whatever stood where the pointer is now.
            // A hand that slipped on a card's box is still on its card: the row begins where the list's padding ends.
            bool overItsCard = !run.Aside.HasLeft && CursorIsOver(run.Row, boxRoomOpen ? ItemsList.Padding.Left : 0)
                && ReferenceEquals(ItemsList.ItemFromContainer(run.Row), run.Card);
            run.Place = taken || givenUp || run.OnGroup ? null : await FindPlaceAsync(run);
            var end = CardDrag.EndOf(
                run.OnGroup, taken && run.Under != hwnd, givenUp, overItsCard,
                run.Track?.Farthest ?? double.PositiveInfinity, quick: run.Track?.Lasted <= MouseState.DoubleClickTime,
                onPlace: run.Place is not null);
            string into = end == CardDragEnd.Paste ? $", into a {run.Place!.Kind}{(run.Place.IsToldByPointer ? " told by the pointer" : string.Empty)}" : string.Empty;
            AppLog.Info($"Card drag over: {end} ({run.Cards.Count} card(s), taken: {run.Content.DescribeTaken()}{into}).");

            // Summoned again while a program took its time with the drop, the panel is in another use by now: only the history
            // still has to hear of this one.
            if (ReferenceEquals(cardDrag, run))
            {
                await SettleAfterCardDragAsync(run, end);
            }

            if (end == CardDragEnd.Program || (end == CardDragEnd.GivenUp && !givenUp))
            {
                // Last, as after a paste: nothing of it between the drop and the panel's going.
                _ = controller.NoteCardsDroppedAsync(run.Content, end == CardDragEnd.Program);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("The end of a card drag failed.", ex);
        }
        finally
        {
            if (ReferenceEquals(cardDrag, run))
            {
                cardDrag = null;
            }

            // Whatever went wrong above: a panel that stays invisible looks like one that no longer opens.
            ComeBack(run);
            run.Trail?.Dispose();

            // WinUI ended the press for the panel when the drag began: no release of it will ever be told.
            clickDoneAt = ClickKeyChanges.Now;
        }
    }

    /// <summary>The panel after a drag (<see cref="FinishCardDrag"/>): the click, the going away, the keyboard.</summary>
    /// <param name="run">The drag.</param>
    /// <param name="end">What it was.</param>
    /// <returns>A task completing when the panel is as it should be.</returns>
    private async Task SettleAfterCardDragAsync(CardDragRun run, CardDragEnd end)
    {
        if (end == CardDragEnd.Paste)
        {
            await PasteWhereLetGoAsync(run);
            return;
        }

        var here = ForegroundContext.Capture();
        var front = ForegroundHelper.IsForeground(hwnd) ? (run.PanelHasKeyboard ? CardDragFront.AsBefore : CardDragFront.Panel)
            : here.TargetWindow == run.FrontBefore ? CardDragFront.AsBefore
            : CardDragFront.Other;
        var keyboard = CardDrag.KeyboardAfter(end, StaysOpen, run.PanelHasKeyboard, front);
        if (end == CardDragEnd.Program)
        {
            // Over before the panel goes: what follows it is no longer part of a drag.
            cardDrag = null;
            ClearCardSelection();
            Dismiss(restoreFocus: false);
        }

        // Before anything asks where the panel stands: it is on the screen again, or gone for good.
        ComeBack(run);
        switch (keyboard)
        {
            case CardDragKeyboard.ToDropWindow:
                // While this process still owns the front: the rest of putting the panel away, which gives it up, is queued.
                ForegroundHelper.Activate(run.Under);
                break;
            case CardDragKeyboard.PanelAgain when IsOpen:
                cardDrag = null;
                controller.KeepPanelOver(here);
                break;
            case CardDragKeyboard.LeftToApp when focusless && IsOpen:
                LeaveKeysToApp();
                break;
            case CardDragKeyboard.BackToApp or CardDragKeyboard.AsItIs
                when !run.PanelHasKeyboard && (keyboard == CardDragKeyboard.BackToApp || run is { OnGroup: true, Track: null }):
                // A finger's or a pen's drop on a group makes Windows put the panel's window in front, now or in a moment (the
                // mouse's is none: LeaveGroupIconAsync). The drag counts as under way until then, or that activation would read as
                // the user giving the panel the keyboard (KeyboardTakenByActivation).
                GiveFrontBack(run);
                await Task.Delay(DropInPanelSettleTime);
                if (!ReferenceEquals(cardDrag, run))
                {
                    // Summoned again meanwhile: another use of the panel.
                    return;
                }

                GiveFrontBack(run);
                break;
        }

        cardDrag = null;
        if (!IsOpen)
        {
            return;
        }

        // The mouse is wherever the drag ended: it selects no card, and opens no peek, before it really moves.
        SuspendPointerSelection();
        LetGoIfMouseLeft();
        if (end == CardDragEnd.Click)
        {
            // With the keys of its press, as every click counts (KeysOfClick): by now the user has let go of them.
            ClickCard(run.Card, run.Keys);
        }
    }

    /// <summary>
    /// Puts the app the user types in back in front when a drop inside the panel took it from there: the panel leaves the
    /// keyboard with that app, whose rename or search box must not end because a card joined a group.
    /// </summary>
    /// <param name="run">The drag, which knows the window that was in front when it began.</param>
    private void GiveFrontBack(CardDragRun run)
    {
        if (ForegroundHelper.IsForeground(hwnd))
        {
            ForegroundHelper.Activate(run.FrontBefore);
        }
    }

    /// <summary>
    /// A key while cards are in the user's hand: Esc gives the drag up, and no other key does anything, since typing would change
    /// the list the cards come from. And the Esc of such a drag goes on being taken for as long as it is held.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="repeat">Whether it comes from a key held down.</param>
    /// <returns><see langword="true"/> when the key was the drag's; nothing else may act on it then.</returns>
    private bool TakeKeyOfCardDrag(VirtualKey key, bool repeat)
    {
        if (IsCarryingCards)
        {
            if (key == VirtualKey.Escape)
            {
                escapeGaveDragUp = true;
                GiveUpCardDrag();
            }

            return true;
        }

        escapeGaveDragUp &= repeat && key == VirtualKey.Escape;
        return escapeGaveDragUp;
    }

    /// <summary>Ends the drag under way without a drop: the target under the pointer is told that the cards left it.</summary>
    private void GiveUpCardDrag()
    {
        if (cardDrag is { IsHeld: true, IsGivenUp: false } run)
        {
            End(run);
        }
    }

    /// <summary>Ends a drag without a drop, as the user's own Esc would.</summary>
    /// <param name="run">The drag.</param>
    private static void End(CardDragRun run)
    {
        run.IsGivenUp = true;
        try
        {
            run.Operation?.Cancel();
        }
        catch (Exception ex)
        {
            // It ends with the button then, over whatever lies there, and still counts as given up.
            AppLog.Warn($"A card drag could not be given up ({ex.GetType().Name} 0x{ex.HResult:X8}).");
        }
    }

    /// <summary>
    /// The panel goes away, whatever takes it: a press on a card is over, and cards still in the user's hand go nowhere. A drop
    /// that a program is still taking goes on.
    /// </summary>
    private void LetGoOfCards()
    {
        cardPress = null;
        GiveUpCardDrag();
    }

    /// <summary>
    /// A new summon: whatever became of the last use's drag is not this use's. Its cards still count as used once the program that
    /// takes them is done.
    /// </summary>
    private void ForgetCardDrag()
    {
        LetGoOfCards();
        dropSign?.Hide();
        ComeBack(asideFor);
        cardDrag = null;
        escapeGaveDragUp = false;
    }

    /// <summary>The window closes for good: no look at the mouse may come after it, and the timer must not keep the window alive.</summary>
    private void DisposeCardDrag()
    {
        ForgetCardDrag();
        if (cardDragTimer is not null)
        {
            cardDragTimer.Stop();
            cardDragTimer.Tick -= CardDragTimer_Tick;
            cardDragTimer = null;
        }

        dropSign?.Dispose();
        dropSign = null;
    }

    /// <summary>Shows or clears the drop highlight of a group icon.</summary>
    /// <param name="button">The icon.</param>
    /// <param name="on">Highlight on.</param>
    private void SetDropHighlight(Button button, bool on)
    {
        // Back to its own look afterwards: selected while its group is one of those shown.
        bool selected = button.Tag is long id && ViewModel.GroupSelection.Contains(id);
        button.Style = on ? (Style)Application.Current.Resources["GroupButtonDropTargetStyle"] : GroupStyle(selected);
    }

    /// <summary>
    /// The list's own drag starts, a finger's or a pen's (<see cref="ApplyListDrag"/>): it carries the same cards with the same
    /// content as the mouse's.
    /// </summary>
    /// <param name="sender">List.</param>
    /// <param name="e">Drag data.</param>
    private void ItemsList_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (!groupsPaneOpen || cardDrag is not null || e.Items.OfType<ClipItemViewModel>().FirstOrDefault() is not { } card ||
            ItemsList.ContainerFromItem(card) is not SelectorItem row)
        {
            e.Cancel = true;
            return;
        }

        var cards = CardsFor(card);
        var content = new CardDragContent(controller, cards);
        if (content.Formats.Count == 0)
        {
            e.Cancel = true;
            return;
        }

        try
        {
            DragData.Give(e.Data, content.Formats, content.NoteTaken);
            e.Data.RequestedOperation = DataPackageOperation.Copy;
        }
        catch (Exception ex)
        {
            e.Cancel = true;
            AppLog.Warn($"A card drag by touch or pen could not offer its cards ({ex.GetType().Name} 0x{ex.HResult:X8}).");
            return;
        }

        cardDrag = new CardDragRun(card, row, cards, content, track: null)
        {
            PanelHasKeyboard = !focusless,
            FrontBefore = ForegroundContext.Capture().TargetWindow,
        };
        AppLog.Info($"Card drag by touch or pen started ({cards.Count} card(s)).");
    }

    /// <summary>The list's own drag ended (dropped anywhere, or cancelled).</summary>
    /// <param name="sender">List.</param>
    /// <param name="args">Drag result.</param>
    private void ItemsList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (cardDrag is { Track: null } run)
        {
            FinishCardDrag(run, args.DropResult != DataPackageOperation.None);
        }
    }

    /// <summary>A drag hovers a group icon: say what our cards would do there ("Add to Work"), refuse anything else.</summary>
    /// <param name="button">The icon.</param>
    /// <param name="group">Its group.</param>
    /// <param name="e">Drag data.</param>
    private void AcceptCardDrag(Button button, ClipGroup group, DragEventArgs e)
    {
        // Ours by the drag under way: there is one mouse, so no other can be over the icon then.
        if (cardDrag is { } run)
        {
            // From the mouse no drop is taken (LeaveGroupIconAsync says why); the glyph would say so, and mislead.
            bool byMouse = run.Track is not null;
            e.AcceptedOperation = byMouse ? DataPackageOperation.None : DataPackageOperation.Copy;
            e.DragUIOverride.Caption = UiText.Format($"Add to {group.Name}");
            e.DragUIOverride.IsGlyphVisible = !byMouse;
            SetDropHighlight(button, on: true);
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
        }

        e.Handled = true;
    }

    /// <summary>
    /// The cards left a group's icon: the mouse went on, or let go of them right there, and then every one of them joins the group.
    /// </summary>
    /// <param name="button">The icon.</param>
    /// <param name="group">Its group.</param>
    /// <returns>A task completing when stored, at once when nothing was let go here (failures logged).</returns>
    /// <remarks>
    /// Not a drop, because Windows puts the window that takes one in front, and the app the user types in would lose the keyboard:
    /// a rename in File Explorer ends at that very moment. The end of such a drag is told as "left the icon", with the button up
    /// and the pointer still on it; Esc and the other button end it with the button down.
    /// </remarks>
    private Task LeaveGroupIconAsync(Button button, ClipGroup group)
    {
        SetDropHighlight(button, on: false);
        return cardDrag is { Track: not null, IsGivenUp: false } run && !MouseState.IsPrimaryButtonDown() && CursorIsOver(button)
            ? JoinGroupAsync(run, group)
            : Task.CompletedTask;
    }

    /// <summary>Cards were dropped on a group icon by a finger or a pen: every one of them joins the group.</summary>
    /// <param name="button">The icon.</param>
    /// <param name="group">Its group.</param>
    /// <param name="e">Drop data.</param>
    /// <returns>A task completing when stored (failures logged).</returns>
    private Task DropCardsAsync(Button button, ClipGroup group, DragEventArgs e)
    {
        SetDropHighlight(button, on: false);
        e.Handled = true;
        if (cardDrag is not { } run)
        {
            return Task.CompletedTask;
        }

        e.AcceptedOperation = DataPackageOperation.Copy;
        return JoinGroupAsync(run, group);
    }

    /// <summary>Every card of a drag joins a group, live ones after they were kept.</summary>
    /// <param name="run">The drag.</param>
    /// <param name="group">The group.</param>
    /// <returns>A task completing when stored (failures logged).</returns>
    private async Task JoinGroupAsync(CardDragRun run, ClipGroup group)
    {
        // Noted before anything is awaited: the drag's end comes as soon as this handler yields.
        run.OnGroup = true;

        // Counts only: the log never names cards (their text is clipboard content).
        AppLog.Info($"Dropped {run.Cards.Count} card(s) on group {group.Id}.");
        await AddCardsToGroupAsync(run.Cards, group);
    }

    /// <summary>The button went down on a card and is still down; a drag once the mouse has moved far enough.</summary>
    /// <param name="Card">The card.</param>
    /// <param name="Row">Its row.</param>
    /// <param name="Point">The press, in the row's coordinates; WinUI starts the drag from it. <see langword="null"/> for a press no event told of.</param>
    /// <param name="Track">The looks at the mouse since.</param>
    /// <param name="Keys">The keys held at a press on a peek; <see langword="null"/> for one on the list, whose keys the panel knows (<see cref="KeysOfClick"/>).</param>
    /// <param name="RunsClick">Whether it is a click when no drag comes of it and the list makes none.</param>
    private sealed record CardPress(ClipItemViewModel Card, SelectorItem Row, PointerPoint? Point, CardDragTrack Track, PressWithKeys? Keys, bool RunsClick)
    {
        /// <summary>When it was made, on the clock of <see cref="ClickKeyChanges.Now"/>: whether the panel has dealt with its end shows by that.</summary>
        public long At { get; init; }

        /// <summary>
        /// The peek the press was made on, closed by now, or <see langword="null"/>. Read by nobody and never to be dropped: a drag from
        /// this press hears of the mouse through the peek's window, which goes with the last reference to the popup.
        /// </summary>
        public Popup? Through { get; init; }

        /// <summary>Whether a look has found the button up already.</summary>
        public bool WasUp { get; set; }
    }

    /// <summary>One drag of cards, from the move that began it to its end.</summary>
    /// <param name="card">The card it began on.</param>
    /// <param name="row">Its row; by the end the list may show another card in it.</param>
    /// <param name="cards">Every dragged card.</param>
    /// <param name="content">What other programs get.</param>
    /// <param name="track">The looks at the mouse; <see langword="null"/> for the list's own drag, by a finger or a pen.</param>
    private sealed class CardDragRun(ClipItemViewModel card, SelectorItem row, IReadOnlyList<ChosenCard> cards, CardDragContent content, CardDragTrack? track)
    {
        /// <summary>The card the drag began on.</summary>
        public ClipItemViewModel Card { get; } = card;

        /// <summary>The row it began on.</summary>
        public SelectorItem Row { get; } = row;

        /// <summary>Every dragged card, in the order they arrive in: as they were when the drag began, whatever the list does meanwhile.</summary>
        public IReadOnlyList<ChosenCard> Cards { get; } = cards;

        /// <summary>What other programs get.</summary>
        public CardDragContent Content { get; } = content;

        /// <summary>The looks at the mouse, or <see langword="null"/> for a finger's or a pen's drag.</summary>
        public CardDragTrack? Track { get; } = track;

        /// <summary>
        /// Ctrl and Shift as they were at the press, for the click the drag may turn out to be; <see langword="null"/> for a
        /// finger's or a pen's drag, which is never a click.
        /// </summary>
        public PressWithKeys? Keys { get; init; }

        /// <summary>Whether the panel had the keyboard when the drag began, rather than leaving it with the app.</summary>
        public bool PanelHasKeyboard { get; init; }

        /// <summary>The window in front when the drag began.</summary>
        public nint FrontBefore { get; init; }

        /// <summary>
        /// The peek the drag began on (<see cref="CardPress.Through"/>), held to its end: what waits for the end holds this drag, also
        /// when the panel has long gone on to the next one.
        /// </summary>
        public Popup? Through { get; init; }

        /// <summary>The window under the cards: at the last look while they were held, and then where they were let go (<see cref="Trail"/>).</summary>
        public nint Under { get; set; }

        /// <summary>Where that look was taken, in pixels of the screen.</summary>
        public ScreenPoint At { get; set; }

        /// <summary>Knows where the button came up, however busy the panel was; <see langword="null"/> for a finger's or a pen's drag.</summary>
        public MouseTrail? Trail { get; init; }

        /// <summary>How the panel gets out of the way of these cards.</summary>
        public PanelAside Aside { get; } = new();

        /// <summary>Whether windows may fade on this PC, by the setting of Windows; <see langword="null"/> until it was asked for.</summary>
        public bool? Animates { get; set; }

        /// <summary>
        /// Looks for places under these cards that take a paste but no drop; made at the first look, for one drag: what a window was found to be
        /// need not be true for the next.
        /// </summary>
        public DropPlaceFinder? Finder { get; set; }

        /// <summary>The place the cards were let go over and are pasted into, known at the end of the drag; <see langword="null"/> for every other end.</summary>
        public DropPlace? Place { get; set; }

        /// <summary>WinUI's drag, to give it up; <see langword="null"/> for the list's own.</summary>
        public IAsyncOperation<DataPackageOperation>? Operation { get; set; }

        /// <summary>What answers WinUI's question for the data, for as long as it has not been asked.</summary>
        private TypedEventHandler<UIElement, DragStartingEventArgs>? starting;

        /// <summary>The element WinUI drags, which asks that question.</summary>
        private UIElement? source;

        /// <summary>When the button was first seen up, on the clock of the looks; <see langword="null"/> while it is down.</summary>
        public TimeSpan? LetGoAt { get; set; }

        /// <summary>How often programs had asked for the cards by then (<see cref="CardDragContent.Asks"/>).</summary>
        public int AsksBefore { get; set; }

        /// <summary>When the window under the pointer may be asked again whether it answers (<see cref="EndIfLeftBehind"/>).</summary>
        public TimeSpan AskAgainAt { get; set; }

        /// <summary>Whether the cards were dropped on a group's icon.</summary>
        public bool OnGroup { get; set; }

        /// <summary>Whether the user, or the panel's going, gave the drag up.</summary>
        public bool IsGivenUp { get; set; }

        /// <summary>Whether its end was dealt with, which happens once.</summary>
        public bool IsOver { get; set; }

        /// <summary>
        /// Whether the cards are in the user's hand. Asked of the mouse itself, not of the last look at it: a program that comes
        /// forward with the drop does so within a few milliseconds of the release. A finger's drag counts as held to its end.
        /// </summary>
        public bool IsHeld => !IsOver && (Track is null || (Track.IsHeld && MouseState.IsPrimaryButtonDown()));

        /// <summary>Answers WinUI's question for the data, which it asks the element the drag starts from.</summary>
        /// <param name="element">That element.</param>
        /// <param name="answer">The answer; it takes itself off (<see cref="StopWaitingForStart"/>).</param>
        public void WaitForStart(UIElement element, TypedEventHandler<UIElement, DragStartingEventArgs> answer)
        {
            source = element;
            starting = answer;
            element.DragStarting += answer;
        }

        /// <summary>
        /// Takes the answer off the element: asked once, or never when the drag failed to begin. The next drag starts from the
        /// same element and must not offer these cards.
        /// </summary>
        public void StopWaitingForStart()
        {
            if (source is not null)
            {
                source.DragStarting -= starting;
            }

            source = null;
            starting = null;
        }
    }
}
