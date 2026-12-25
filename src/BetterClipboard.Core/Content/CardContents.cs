using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Content;

/// <summary>
/// What one card is made of when it leaves BetterClipboard together with others: files, or text. A picture counts as a
/// file, its own or one written for the occasion, because a clipboard and a drag hold one bitmap at most but any number
/// of files.
/// </summary>
/// <param name="Card">The card.</param>
/// <param name="Files">
/// The absolute paths it stands for, in their order; empty for a text, and for a card whose files are all gone or could
/// not be written.
/// </param>
/// <param name="Text">Its full text; <see langword="null"/> for files and pictures.</param>
public sealed record CardContent(ChosenCard Card, IReadOnlyList<string> Files, string? Text)
{
    /// <summary>Whether there is something of the card to paste or drop at all.</summary>
    public bool HasContent => Files.Count > 0 || !string.IsNullOrEmpty(Text);
}

/// <summary>
/// What a choice of cards is made of, in the order they were chosen: the common ground of pasting, copying and dragging
/// several cards.
/// </summary>
/// <param name="Cards">One element per chosen card, also for a card that has nothing left (<see cref="CardContent.HasContent"/>).</param>
public sealed record CardContents(IReadOnlyList<CardContent> Cards)
{
    /// <summary>Every file of the choice, in order: what a clipboard's or a drag's file list holds.</summary>
    public IReadOnlyList<string> Files => [.. Cards.SelectMany(card => card.Files)];

    /// <summary>
    /// How many cards have nothing to paste or drop: their files are gone, their picture could not be read, their prompt
    /// was deleted meanwhile. The user is told when this is not 0; the others still go.
    /// </summary>
    public int Missing => Cards.Count(card => !card.HasContent);
}
