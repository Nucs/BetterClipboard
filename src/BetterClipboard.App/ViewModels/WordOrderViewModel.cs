using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// The order of the words on a card's lines in Settings (<see cref="Controls.WordOrderChips"/> draws it, CLAUDE.md §2.87): what
/// applies, and the way a move of the user's is saved.
/// </summary>
/// <param name="move">Called when the user moves a word: the word, and whether one place later.</param>
/// <remarks>UI thread only.</remarks>
public sealed class WordOrderViewModel(Action<CardPart, bool> move) : ISearchableItem
{
    /// <summary>Raised after <see cref="Show"/> changed the order.</summary>
    public event EventHandler? Changed;

    /// <summary>The order that applies.</summary>
    public CardWordOrder Order { get; private set; } = CardWordOrder.AsShipped;

    /// <inheritdoc />
    public IEnumerable<string> SearchTexts => CardWordOrder.Words.Select(WordOf);

    /// <summary>
    /// A word's name on its chip: a single one, where a table's row has room for "App it came from".
    /// </summary>
    /// <param name="part">The word.</param>
    /// <returns>The name, in the interface language.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="part"/> is no word of a line: a new one needs its name here.</exception>
    public static string WordOf(CardPart part) => part switch
    {
        CardPart.App => UiText.Translate("App"),
        CardPart.Document => UiText.Translate("Document"),
        CardPart.Time => UiText.Translate("Time"),
        CardPart.Edited => UiText.Translate("Edited"),
        CardPart.Details => UiText.Translate("Details"),
        _ => throw new ArgumentOutOfRangeException(nameof(part), part, "No word for it."),
    };

    /// <summary>What an arrow does, for its tooltip and screen readers.</summary>
    /// <param name="part">The word it moves.</param>
    /// <param name="later">Whether it moves it later.</param>
    /// <returns>The name, in the interface language.</returns>
    public static string MoveNameOf(CardPart part, bool later) =>
        later ? UiText.Format($"{WordOf(part)}: one place later") : UiText.Format($"{WordOf(part)}: one place earlier");

    /// <summary>The user pressed an arrow.</summary>
    /// <param name="part">The word.</param>
    /// <param name="later">Whether it goes one place later.</param>
    public void Move(CardPart part, bool later) => move(part, later);

    /// <summary>Shows the order that applies now; the same order raises nothing.</summary>
    /// <param name="order">The order.</param>
    public void Show(CardWordOrder order)
    {
        if (!Order.Equals(order))
        {
            Order = order;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
