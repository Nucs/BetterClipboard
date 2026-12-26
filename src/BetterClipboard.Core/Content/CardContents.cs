using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;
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
    /// <summary>
    /// Whether the card goes as the history keeps it, with every format it was copied with, because it is alone in its paste
    /// (<see cref="PasteStep.StoredCard"/>). Its formats are then loaded when its turn comes, and <see cref="Files"/> and
    /// <see cref="Text"/> need not be filled: a picture alone in its paste costs no file in the temporary folder.
    /// </summary>
    public bool IsWhole { get; init; }

    /// <summary>Whether there is something of the card to paste or drop at all.</summary>
    public bool HasContent => IsWhole || Files.Count > 0 || !string.IsNullOrEmpty(Text);
}

/// <summary>
/// Reads what one card is made of. <see cref="CardContents.ReadAsync(IReadOnlyList{ChosenCard}, CardReader)"/> and
/// <see cref="PastePlan.MakeAsync"/> decide which cards are read, how and in what order; the reader knows the history, the
/// disk and the archives.
/// </summary>
/// <remarks>
/// The pictures come last and are read at the same time, started in their order without waiting for one another: whatever a
/// reader does with <paramref name="names"/> before its first <see langword="await"/> happens in that order, so the same
/// cards get the same names at every paste. A reader that throws gives a card without content; the others still go.
/// </remarks>
/// <param name="card">The card.</param>
/// <param name="whole">
/// Whether the card is alone in its paste and may go as the history keeps it: the reader then only has to make sure that it
/// is still there and to answer with <see cref="CardContent.IsWhole"/>. It may answer with files or text all the same (a
/// file card some of whose files are gone).
/// </param>
/// <param name="names">
/// The file names this paste has given away, those of the user's own files among them: a picture asks for one.
/// </param>
/// <returns>The content; one without files and text when nothing is left of the card.</returns>
public delegate Task<CardContent> CardReader(ChosenCard card, bool whole, PasteFileNames names);

/// <summary>
/// What a choice of cards is made of, in the order they were chosen: the common ground of pasting, copying and dragging
/// several cards.
/// </summary>
/// <param name="Cards">One element per chosen card, also for a card that has nothing left (<see cref="CardContent.HasContent"/>).</param>
public sealed record CardContents(IReadOnlyList<CardContent> Cards)
{
    /// <summary>
    /// Every file of the choice, in order: what a clipboard's or a drag's file list holds. A file that several cards stand
    /// for (a picture's card and a card of its file) is there once, at its first place: a target would copy or attach it twice.
    /// </summary>
    public IReadOnlyList<string> Files => [.. Cards.SelectMany(card => card.Files).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// How many cards have nothing to paste or drop: their files are gone, their picture could not be read, their prompt
    /// was deleted meanwhile. The user is told when this is not 0; the others still go.
    /// </summary>
    public int Missing => Cards.Count(card => !card.HasContent);

    /// <summary>
    /// Reads cards as files and texts, never as a whole: for a drag, whose target takes files and text at once and chooses.
    /// It writes a file for every picture that has none of its own, so it belongs behind the moment the content is really wanted.
    /// </summary>
    /// <param name="cards">The cards, in the order they were chosen.</param>
    /// <param name="read">Reads one card.</param>
    /// <returns>One content per card, in the same order.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static async Task<CardContents> ReadAsync(IReadOnlyList<ChosenCard> cards, CardReader read)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(read);
        return new CardContents(await ReadAsync([.. cards.Select(card => (card, false))], read, new PasteFileNames()).ConfigureAwait(false));
    }

    /// <summary>
    /// Reads several cards, files and texts first: the names of the user's own files are known before the first picture asks
    /// for one.
    /// </summary>
    /// <param name="wanted">The cards, in the order they were chosen, and whether each may go as a whole.</param>
    /// <param name="read">Reads one card.</param>
    /// <param name="names">The names this paste has given away so far.</param>
    /// <returns>One content per wanted card, in the same order; one that could not be read has none.</returns>
    internal static async Task<IReadOnlyList<CardContent>> ReadAsync(IReadOnlyList<(ChosenCard Card, bool Whole)> wanted, CardReader read, PasteFileNames names)
    {
        var contents = new CardContent[wanted.Count];
        for (int index = 0; index < wanted.Count; index++)
        {
            if (!IsPicture(wanted[index].Card))
            {
                contents[index] = await ReadOneAsync(wanted[index].Card, wanted[index].Whole, read, names).ConfigureAwait(false);
                names.Reserve(contents[index].Files);
            }
        }

        // The pictures at the same time: encoding one takes long, and the paste waits for all of them.
        var pictures = new List<(int Index, Task<CardContent> Content)>();
        for (int index = 0; index < wanted.Count; index++)
        {
            if (IsPicture(wanted[index].Card))
            {
                pictures.Add((index, ReadOneAsync(wanted[index].Card, wanted[index].Whole, read, names)));
            }
        }

        foreach (var (index, content) in pictures)
        {
            contents[index] = await content.ConfigureAwait(false);
        }

        return contents;
    }

    /// <summary>Whether a card is a stored picture, the only kind that needs a file name given to it.</summary>
    /// <param name="card">The card.</param>
    /// <returns><see langword="true"/> for a picture of the history.</returns>
    internal static bool IsPicture(ChosenCard card) => card.IsStored && card.Entry.Kind == ClipKind.Image;

    /// <summary>Reads one card and turns a failure into a card without content.</summary>
    /// <param name="card">The card.</param>
    /// <param name="whole">Whether it may go as a whole.</param>
    /// <param name="read">The reader.</param>
    /// <param name="names">The names given away so far.</param>
    /// <returns>Its content; never a faulted task.</returns>
    private static async Task<CardContent> ReadOneAsync(ChosenCard card, bool whole, CardReader read, PasteFileNames names)
    {
        try
        {
            return await read(card, whole, names).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Content-free: one unreadable card must not keep the others from the paste.
            AppLog.Warn($"Reading a chosen card failed ({ex.GetType().Name}); the other cards go without it.");
            return new CardContent(card, [], null);
        }
    }
}
