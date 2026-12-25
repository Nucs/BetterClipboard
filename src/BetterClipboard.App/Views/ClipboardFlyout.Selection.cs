using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.App.Views;

/// <content>
/// Selecting several cards (CLAUDE.md §2.94): which cards are selected, and what an action on a card takes. This is the
/// seam between the three parts of the feature: the paste, the menu and the drag ask here and never keep a list of their own.
/// </content>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// The selected cards in the order they were selected, which is the order they are pasted in; empty while nothing is
    /// selected. A card stays here when the list stops showing it (another tab, a search).
    /// </summary>
    private IReadOnlyList<ChosenCard> SelectedCards => [];

    /// <summary>
    /// What an action started on a card takes: every selected card when that card is one of them, as in Explorer, otherwise
    /// the card alone.
    /// </summary>
    /// <param name="item">The card the action started on.</param>
    /// <returns>At least one card, in the order to paste or drop them.</returns>
    private IReadOnlyList<ChosenCard> CardsFor(ClipItemViewModel item) =>
        SelectedCards is { Count: > 0 } selected && selected.Any(card => card.Key == item.Key) ? selected : [item.Chosen];

    /// <summary>
    /// Selects nothing any more: the selected cards were used (pasted, copied, dropped into another program), or the user
    /// gave them up. Does nothing while nothing is selected.
    /// </summary>
    private void ClearCardSelection()
    {
    }
}
