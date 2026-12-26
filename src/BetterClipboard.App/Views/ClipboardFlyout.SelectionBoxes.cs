using BetterClipboard.App.Controls;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace BetterClipboard.App.Views;

/// <summary>
/// The room for the boxes beside the cards (CLAUDE.md §2.94): it opens with the first selected card, and closes when none is
/// selected any more. The boxes are a layer of their own in the list (<see cref="CardBoxes"/>), their measures
/// <see cref="CardBox"/>'s, and what is selected is the selection's (<see cref="cardSelection"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>The list's own padding makes the room</b>, as it makes the one below the last card (<see cref="SetListRoom"/>): one value moves
/// every row, also those that come into view later, and at rest nothing of it is there.
/// </para>
/// <para>
/// <b>The list keeps its place.</b> A narrower card can need one more line, and every card below it moves then. So the card the user
/// has just clicked is held where the mouse is, and when the boxes go the list returns to exactly where it was before them, unless it
/// was scrolled meanwhile. For both, every card has to have its final height first (<see cref="SettleCards"/>).
/// </para>
/// <para>
/// <b>The room closes behind a paste, not during it</b> (<see cref="pastesUnderWay"/>): laying out the list keeps the panel's thread
/// busy, which has to give the front away just then. In a pinned panel the boxes stay for that moment, and a click on one begins the
/// next selection; a panel on its way off the screen closes the room once nobody sees it (<see cref="ResetViewForShow"/>), and does not
/// show again before that is drawn (<see cref="DrawWithoutBoxesAsync"/>).
/// </para>
/// <para>
/// <b>Nor under the mouse</b> (<see cref="boxesForMouse"/>): who has taken a wrong card out by its box goes on to the right one's, and a
/// click there would paste that card if the boxes were gone.
/// </para>
/// <para>UI thread only, like the panel.</para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// How far a row may have moved in the view, in DIPs, and the list still counts as not scrolled: less than a turn of the wheel moves
    /// it, more than a line of dots that has come to a card above it.
    /// </summary>
    private const double UnscrolledWithin = 20;

    /// <summary>Whether the cards stand aside and every one of them has a box. Changed by <see cref="ApplyBoxRoom"/> alone.</summary>
    private bool boxRoomOpen;

    /// <summary>The boxes; made with the first selection, and from then on the list's header, which has no size.</summary>
    private CardBoxes? boxes;

    /// <summary>
    /// Shows the boxes after every layout while there is room for them (<see cref="ShowBoxes"/>): rows come, go and change their
    /// height with every scroll and every load. Kept, so that the list stops with the same handler it started with.
    /// </summary>
    private EventHandler<object>? boxesFollow;

    /// <summary>How many pastes or copies of the selected cards have not come to their end yet (<see cref="PasteSelectedCardsAsync"/>).</summary>
    private int pastesUnderWay;

    /// <summary>
    /// Whether the mouse has clicked a box and is still among them: then they stay although no card is selected any more, until it has left
    /// (<see cref="LeaveBoxes"/>), Esc or × ends the selection, or the panel goes away.
    /// </summary>
    private bool boxesForMouse;

    /// <summary>
    /// Whether the concealed window still holds a picture with the cards aside: the room closed a moment ago, and that is not drawn yet. A
    /// summon waits for it (<see cref="PresentAsync"/>).
    /// </summary>
    private bool pictureHasBoxes;

    /// <summary>
    /// Where the list stood before the boxes came: the first card in view, its row, and how far below the view's upper edge it began;
    /// and the row that was held while they came, and where it stood right after it, by which <see cref="PlaceWithoutBoxes"/> knows that
    /// the list has not been scrolled since. <see langword="null"/> while there are no boxes, and when nobody saw them come.
    /// </summary>
    private (CardKey Card, int Index, double FromTop, (int Index, double FromTop) Held)? placeBeforeBoxes;

    /// <summary>
    /// Makes the room for the boxes and shows them once a card is selected, and takes both away when none is any more. Does nothing
    /// while the room is as it should be, so it is called after every change that may have been one.
    /// </summary>
    /// <param name="atOnce">
    /// Whether the room also closes while a paste is under way, the panel is off the screen or the mouse is on a box: for whoever prepares
    /// the panel for its next use, and for the user who ends the selection.
    /// </param>
    private void ApplyBoxRoom(bool atOnce = false)
    {
        boxesForMouse &= !atOnce;
        bool open = !cardSelection.IsEmpty;
        if (open == boxRoomOpen || (!open && !atOnce && (!presented || pastesUnderWay > 0 || boxesForMouse)))
        {
            return;
        }

        // Read before anything moves. A panel that nobody sees keeps no place: its next summon starts at the newest copy.
        var held = !presented ? null : open ? PlaceOfCurrentCard() : PlaceWithoutBoxes();
        var first = presented && open ? PlaceOfRow(FirstRowInView()) : null;
        double viewBefore = scrollViewer?.ViewportHeight ?? 0;
        boxRoomOpen = open;
        if (open)
        {
            boxes ??= MakeBoxes();
            boxesFollow ??= (_, _) => ShowBoxes();
            ItemsList.LayoutUpdated += boxesFollow;
        }
        else
        {
            ItemsList.LayoutUpdated -= boxesFollow;
            boxes?.Clear();
        }

        var padding = ItemsList.Padding;
        ItemsList.Padding = new Thickness(padding.Left + (open ? CardBox.Step : -CardBox.Step), padding.Top, padding.Right, padding.Bottom);
        placeBeforeBoxes = null;
        if (!presented)
        {
            _ = DrawWithoutBoxesAsync();
        }

        if (held is not { } place)
        {
            return;
        }

        SettleCards();

        // With Bottom bar off the bar that counts the cards has come up just now, over the end of the list.
        double fromTop = open && scrollViewer is { } viewer && ItemsList.ContainerFromIndex(place.Index) is FrameworkElement row
            ? PanelNavigation.StaysInView(place.FromTop, row.ActualHeight, viewBefore, viewer.ViewportHeight)
            : place.FromTop;

        // No room is added below the last card when the boxes come: a short list would lose its first card at the top for good, where a
        // line's height under the mouse is all there is to win.
        PutRowAt(place.Index, fromTop, addsRoom: !open);
        if (first is { } start && PlaceOfRow(place.Index) is { } settled)
        {
            placeBeforeBoxes = (ViewModel.Items[start.Index].Key, start.Index, start.FromTop, settled);
        }
    }

    /// <summary>
    /// Has the concealed panel drawn once without the boxes, and holds a summon that comes before that back for the few frames it takes
    /// (<see cref="pictureHasBoxes"/>): a window is revealed with the picture it has, and a Win+V while the last cards still went in showed
    /// the cards aside for a moment.
    /// </summary>
    /// <returns>A task completing when it is drawn, or after <see cref="FirstPictureTimeout"/>; it never throws.</returns>
    private async Task DrawWithoutBoxesAsync()
    {
        pictureHasBoxes = true;
        await RenderedFramesAsync(3, FirstPictureTimeout);
        pictureHasBoxes = false;
    }

    /// <summary>
    /// The mouse has moved: boxes that were only there for it go once it is among them no more (<see cref="boxesForMouse"/>). Costs a
    /// comparison while there are none, which is nearly always.
    /// </summary>
    /// <param name="e">The move; <see langword="null"/> when something in the panel, or the panel itself, was left.</param>
    private void LeaveBoxes(PointerRoutedEventArgs? e = null)
    {
        // Not while a button is down: the click that comes of it may be on a box.
        if (!boxesForMouse || pressWithKeys is not null || (e is null ? CursorIsOver(Root) : IsAmongBoxes(e.GetCurrentPoint(ItemsList).Position)))
        {
            return;
        }

        boxesForMouse = false;
        ApplyBoxRoom();

        // A hand going down the boxes strays a little to their left, off the list. On their right are the cards.
        bool IsAmongBoxes(Point at) => at.X > -CardBox.Step && at.X < CardBox.Room && at.Y >= 0 && at.Y < ItemsList.ActualHeight;
    }

    /// <summary>
    /// Lays the list out and tells every card at once whether it cuts its text off now. WinUI says so only behind the layout
    /// (<see cref="CardText_IsTextTrimmedChanged"/>), and a card that gets its line of dots then, or loses it, moves all cards below it
    /// after their places have been set.
    /// </summary>
    private void SettleCards()
    {
        ItemsList.UpdateLayout();
        bool changed = false;
        foreach (var row in RowsInView())
        {
            if (row.ContentTemplateRoot is CardPanel panel && ItemsList.ItemFromContainer(row) is ClipItemViewModel card && TextOf(panel) is { } text)
            {
                bool wasCut = card.IsCutOff;
                card.ReportTextTrimmed(text.IsTextTrimmed);
                changed |= card.IsCutOff != wasCut;
            }
        }

        // Once more is enough: the line of dots takes no width, so no text is cut off by it that was not before.
        if (changed)
        {
            ItemsList.UpdateLayout();
        }

        // The text of the template: the first one in the only grid that shows a content (a picture stands in a border, a color in a row).
        static TextBlock? TextOf(CardPanel panel) => panel.Children.OfType<Grid>()
            .FirstOrDefault(part => CardPanel.GetRole(part) == CardRole.Content)?.Children.OfType<TextBlock>().FirstOrDefault();
    }

    /// <summary>
    /// Gives every row the list has made its box, with the number of its card; nothing while there is no room for them. Called after each
    /// layout, so nothing here may ask for another one every time (<see cref="CardBoxes"/>).
    /// </summary>
    private void ShowBoxes()
    {
        if (boxRoomOpen)
        {
            boxes?.Show(RowsWithCards());
        }

        IEnumerable<(SelectorItem Row, ClipItemViewModel Card, int Number)> RowsWithCards()
        {
            foreach (var row in RowsInView())
            {
                // One without a card is on its way to another, or kept in reserve.
                if (ItemsList.ItemFromContainer(row) is ClipItemViewModel card)
                {
                    yield return (row, card, NumberOf(card));
                }
            }
        }
    }

    /// <summary>Makes the boxes and puts them into the list. What the mouse does beside a row is done to that row.</summary>
    /// <returns>The boxes, none of them shown yet.</returns>
    private CardBoxes MakeBoxes()
    {
        var made = new CardBoxes();
        made.RowEntered += Card_PointerEntered;
        made.RowReleased += ReleaseBox;
        made.RowTapped += TapBox;
        ItemsList.Header = made;
        return made;
    }

    /// <summary>
    /// The mouse's button came up after a press on a box: that is a click on its card, which the list makes only on its rows. At once, as
    /// the list does: a key pressed right behind it, the Enter that pastes, has to find the card selected.
    /// </summary>
    /// <param name="row">The row beside the box; the press knows its card.</param>
    /// <param name="e">The release.</param>
    private void ReleaseBox(SelectorItem row, PointerRoutedEventArgs e)
    {
        if (pressWithKeys is { IsOnBox: true } press)
        {
            FinishLostClick(press);
        }
    }

    /// <summary>
    /// A finger or a pen tapped a box: a click on its card. The list makes a click only of what is tapped on its rows. The mouse's was
    /// made when its button came up (<see cref="ReleaseBox"/>), by how far the hand had slipped.
    /// </summary>
    /// <param name="row">The row beside the box.</param>
    /// <param name="e">The tap.</param>
    private void TapBox(SelectorItem row, TappedRoutedEventArgs e)
    {
        if (e.PointerDeviceType != PointerDeviceType.Mouse && cardDrag is null && ItemsList.ItemFromContainer(row) is ClipItemViewModel card)
        {
            ClickCard(card, new PressWithKeys(IsKeyDown(VirtualKey.Control), IsKeyDown(VirtualKey.Shift), ClickKeyChanges.Now) { IsOnBox = true });
        }
    }

    /// <summary>
    /// The row to hold when the boxes come: the current card's, which the user has just clicked or reached with the keys, or the
    /// first in view when that one is not in view (a card selected from its menu may be scrolled away by then).
    /// </summary>
    /// <returns>The row and where it begins; <see langword="null"/> when the list shows none.</returns>
    private (int Index, double FromTop)? PlaceOfCurrentCard() =>
        PlaceOfRow(ItemsList.SelectedIndex) is { } current && scrollViewer is { } viewer && current.FromTop < viewer.ViewportHeight
            && ItemsList.ContainerFromIndex(current.Index) is FrameworkElement row && current.FromTop + row.ActualHeight > 0
            ? current
            : PlaceOfRow(FirstRowInView());

    /// <summary>
    /// The row to hold when the boxes go: the one that was the first in view before they came, where it was then, as long as the list
    /// has not been scrolled since and that card still stands in that row; otherwise the one that is the first now, where it is. A
    /// card that has another row by now has cards above it that were not there before, a new copy or the ones just pasted, and those
    /// must not end up out of view.
    /// </summary>
    /// <remarks>
    /// Scrolled or not is told by the row that was held when they came, which the user sees move. The list's own offset does not tell: it
    /// changes without anybody scrolling, when a card above the view gets another height, and Esc left the list 16 DIPs off then.
    /// </remarks>
    /// <returns>The row and where it is to begin; <see langword="null"/> when the list shows none.</returns>
    private (int Index, double FromTop)? PlaceWithoutBoxes()
    {
        if (placeBeforeBoxes is { } before && PlaceOfRow(before.Held.Index) is { } now && Math.Abs(now.FromTop - before.Held.FromTop) < UnscrolledWithin
            && before.Index < ViewModel.Items.Count && ViewModel.Items[before.Index].Key == before.Card && PlaceOfRow(before.Index) is not null)
        {
            return (before.Index, before.FromTop);
        }

        return PlaceOfRow(FirstRowInView());
    }
}
