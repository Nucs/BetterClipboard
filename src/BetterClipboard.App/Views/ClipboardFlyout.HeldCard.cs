using BetterClipboard.App.ViewModels;
using Microsoft.UI.Xaml.Input;

namespace BetterClipboard.App.Views;

/// <summary>
/// The card the user is on: the one under the mouse, or the one the arrow keys reached. What Settings › Panel › What cards show
/// puts on <i>On hover</i> shows inside that card and no other (CLAUDE.md §2.87).
/// </summary>
/// <remarks>
/// <para>
/// <b>Not simply the selected card.</b> A summon and every load select a card too, the one a plain Enter pastes, and nobody has
/// come to it: held, the newest card would show what is meant to stay out of sight at every Win+V. So a card is held where the
/// user picks it (<see cref="SelectByPointer"/>, <see cref="MoveVerticalNow"/>) and let go as soon as another one is selected,
/// the mouse leaves the list, the list is loaded anew or the panel goes away.
/// </para>
/// <para>
/// <b>The mouse stays where it is.</b> A held card grows at its end only (<see cref="Core.Presentation.CardLayout"/>), so the
/// spot the mouse came to is still that card's: going down the list, the card above shrinks as the next one grows, and the mouse
/// is further inside the next one, never back on the one before.
/// </para>
/// <para>While no part waits for the mouse, holding a card changes nothing and costs a comparison.</para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>The card the user is on, or <see langword="null"/>. Always the selected card while it is one.</summary>
    private ClipItemViewModel? heldCard;

    /// <summary>Whether the mouse holds the card: then it lets go when it leaves the list. The arrow keys' card stays.</summary>
    private bool heldByPointer;

    /// <summary>Wires what lets go of the card: another selection, whoever makes it, and the mouse leaving the list (constructor, once).</summary>
    private void InitializeHeldCard()
    {
        ItemsList.SelectionChanged += (_, _) =>
        {
            if (heldCard is not null && !ReferenceEquals(ItemsList.SelectedItem, heldCard))
            {
                LetGoOfCard();
            }
        };
        ItemsList.PointerExited += ItemsList_PointerExited;
    }

    /// <summary>The user came to a card: it shows what waits for that, and the card they were on before lets it go.</summary>
    /// <param name="card">The card; about to be selected, or selected already.</param>
    /// <param name="byPointer">Whether the mouse came to it, rather than the arrow keys.</param>
    private void HoldCard(ClipItemViewModel card, bool byPointer)
    {
        heldByPointer = byPointer;
        if (ReferenceEquals(heldCard, card))
        {
            return;
        }

        heldCard?.SetHeld(false);
        heldCard = card;
        card.SetHeld(true);
    }

    /// <summary>The user is on no card any more. No-op when they were on none.</summary>
    private void LetGoOfCard()
    {
        heldCard?.SetHeld(false);
        heldCard = null;
    }

    /// <summary>Which card the user is on, to come back to after a load that selects its own (<see cref="HoldAgain"/>).</summary>
    /// <returns>The card's id, and whether the mouse holds it; <see langword="null"/> when the user is on none.</returns>
    private (long Id, bool ByPointer)? HeldNow() => heldCard is { } card ? (card.Id, heldByPointer) : null;

    /// <summary>
    /// The list was loaded anew and the user's card selected again: when they were on it, they still are, and nothing may flicker
    /// under their mouse.
    /// </summary>
    /// <param name="before">Who was held before the load (<see cref="HeldNow"/>).</param>
    /// <param name="card">The card selected again.</param>
    private void HoldAgain((long Id, bool ByPointer)? before, ClipItemViewModel card)
    {
        if (before is { } held && held.Id == card.Id)
        {
            HoldCard(card, held.ByPointer);
        }
    }

    /// <summary>
    /// The card the user was on leaves the list (deleted, forgotten) and its neighbor is selected: the user is on that one now.
    /// </summary>
    /// <param name="before">Who was held before the neighbor was selected (<see cref="HeldNow"/>).</param>
    /// <param name="gone">The card that leaves.</param>
    private void HoldNeighborOf((long Id, bool ByPointer)? before, ClipItemViewModel gone)
    {
        if (before is { } held && held.Id == gone.Id && Selected is { } neighbor && !ReferenceEquals(neighbor, gone))
        {
            HoldCard(neighbor, held.ByPointer);
        }
    }

    /// <summary>The mouse left something in the list: it lets go of its card once it is out of the list for good.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">Pointer data; the exit of every element inside the list comes here too, and WinUI's replays of one.</param>
    private void ItemsList_PointerExited(object sender, PointerRoutedEventArgs e) => LetGoIfMouseLeft();

    /// <summary>
    /// Lets go of a card the mouse holds when the mouse is not over the list any more. Not while a popup of the panel shows: the
    /// menu of a card belongs to that card, wherever the mouse goes in it. Asked again when the last popup closes.
    /// </summary>
    private void LetGoIfMouseLeft()
    {
        if (heldByPointer && heldCard is not null && openPopups == 0 && !CursorIsOver(ItemsList))
        {
            LetGoOfCard();
        }
    }
}
