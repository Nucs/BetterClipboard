using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterClipboard.App.ViewModels;

/// <content>The number a card has while it is one of several selected cards (CLAUDE.md §2.94).</content>
public sealed partial class ClipItemViewModel
{
    /// <summary>
    /// The card's place in the order of selecting, which is the order of pasting: 1 for the card selected first, and 0 while the
    /// card is not selected. Above 0 the card is tinted; the number itself stands in the box beside it.
    /// </summary>
    /// <remarks>
    /// Only what the card draws. The panel writes it when the selection changes and when a row comes into view
    /// (<c>ClipboardFlyout.Selection.cs</c>), so a card a load has just made reads 0 until its row shows: whoever wants to know
    /// which cards are selected asks the panel's selection, never this.
    /// </remarks>
    [ObservableProperty]
    public partial int SelectionNumber { get; set; }
}
