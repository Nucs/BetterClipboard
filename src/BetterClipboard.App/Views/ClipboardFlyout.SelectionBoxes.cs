using BetterClipboard.App.Controls;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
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
/// was scrolled meanwhile.
/// </para>
/// <para>
/// <b>The room closes behind a paste, not during it</b> (<see cref="pastesUnderWay"/>): laying out the list keeps the panel's thread
/// busy, which has to give the front away just then. In a pinned panel the boxes stay for that moment, and a click on one begins the
/// next selection; a panel on its way off the screen closes the room once nobody sees it (<see cref="ResetViewForShow"/>).
/// </para>
/// <para>UI thread only, like the panel.</para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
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
    /// Where the list stood before the boxes came: the first card in view, its row, and how far below the view's upper edge it began;
    /// and how far the list was scrolled right after they came, by which <see cref="PlaceWithoutBoxes"/> knows that it has not been
    /// scrolled since. <see langword="null"/> while there are no boxes, and when nobody saw them come.
    /// </summary>
    private (CardKey Card, int Index, double FromTop, double Offset)? placeBeforeBoxes;

    /// <summary>
    /// Makes the room for the boxes and shows them once a card is selected, and takes both away when none is any more. Does nothing
    /// while the room is as it should be, so it is called after every change that may have been one.
    /// </summary>
    /// <param name="atOnce">
    /// Whether the room also closes while a paste is under way or the panel is off the screen: for whoever prepares the panel for its
    /// next use.
    /// </param>
    private void ApplyBoxRoom(bool atOnce = false)
    {
        bool open = !cardSelection.IsEmpty;
        if (open == boxRoomOpen || (!open && !atOnce && (!presented || pastesUnderWay > 0)))
        {
            return;
        }

        // Read before anything moves. A panel that nobody sees keeps no place: its next summon starts at the newest copy.
        var held = !presented ? null : open ? PlaceOfCurrentCard() : PlaceWithoutBoxes();
        var first = presented && open ? PlaceOfRow(FirstRowInView()) : null;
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
        if (held is not { } place)
        {
            return;
        }

        ItemsList.UpdateLayout();

        // No room is added below the last card when the boxes come: a short list would lose its first card at the top for good, where a
        // line's height under the mouse is all there is to win.
        PutRowAt(place.Index, place.FromTop, addsRoom: !open);
        if (first is { } start && scrollViewer is { } viewer)
        {
            placeBeforeBoxes = (ViewModel.Items[start.Index].Key, start.Index, start.FromTop, viewer.VerticalOffset);
        }
    }

    /// <summary>
    /// Gives every row the list has made its box, with the number of its card; nothing while there is no room for them. Nothing here may
    /// ask for a layout (<see cref="CardBoxes"/>): it is called after each.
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
    /// <returns>The row and where it is to begin; <see langword="null"/> when the list shows none.</returns>
    private (int Index, double FromTop)? PlaceWithoutBoxes()
    {
        if (placeBeforeBoxes is { } before && scrollViewer is { } viewer && Math.Abs(viewer.VerticalOffset - before.Offset) <= 1
            && before.Index < ViewModel.Items.Count && ViewModel.Items[before.Index].Key == before.Card && PlaceOfRow(before.Index) is not null)
        {
            return (before.Index, before.FromTop);
        }

        return PlaceOfRow(FirstRowInView());
    }
}
