using System.Text;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Content;

/// <summary>How the cards of one paste reach the target.</summary>
public enum PasteManner
{
    /// <summary>
    /// One paste after the other, in the order the cards were chosen, neighbors of one class in one paste: everything arrives,
    /// where it was meant to be. Only with a window that BetterClipboard can type into.
    /// </summary>
    InOrder,

    /// <summary>
    /// Everything at once, files beside text, on a clipboard the user pastes from: the target takes what it can, usually one
    /// of the two. For a copy without a paste, where a second payload would only replace the first.
    /// </summary>
    Together,

    /// <summary>
    /// One text, files and pictures as their paths: for a terminal or an agent's prompt, and what "paste as plain text"
    /// means for one file card today.
    /// </summary>
    AsText,
}

/// <summary>
/// The classes of content a step puts in front of the target. A target that let one pass is not expected to take the next of
/// the same class, so the paste waits less for it (<see cref="PasteSequence"/>).
/// </summary>
[Flags]
public enum PasteOffer
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>Text, with or without formatting.</summary>
    Text = 1,

    /// <summary>A list of files, as Explorer copies them.</summary>
    Files = 2,

    /// <summary>One picture as a bitmap: a target that ignores files (Paint, a word processor) may still take it.</summary>
    Picture = 4,
}

/// <summary>One Ctrl+V of a paste of several cards.</summary>
/// <param name="Cards">The cards it delivers, in order; each has content.</param>
/// <param name="Offer">The classes of content it holds.</param>
public sealed record PasteStep(IReadOnlyList<CardContent> Cards, PasteOffer Offer)
{
    /// <summary>
    /// The entry whose stored formats this step pastes, all of them, as a paste of that card alone would; otherwise
    /// <see langword="null"/>, and <see cref="Formats"/> makes the payload. The formats are loaded when the step's turn
    /// comes, so a long paste of big pictures never holds all of them in memory.
    /// </summary>
    public ClipEntry? StoredCard => Cards is [{ IsWhole: true } only] ? only.Card.Entry : null;

    /// <summary>
    /// Makes the payload of a step that joins cards or holds one that is not stored: a file list as Explorer copies it, one
    /// text, or both.
    /// </summary>
    /// <returns>The formats, files first, in the order they go on the clipboard.</returns>
    /// <exception cref="InvalidOperationException">The step pastes a stored card (<see cref="StoredCard"/>).</exception>
    public IReadOnlyList<ClipFormatData> Formats()
    {
        if (StoredCard is not null)
        {
            throw new InvalidOperationException("The formats of a card that goes as a whole come from the history.");
        }

        var formats = new List<ClipFormatData>(3);
        bool files = Offer.HasFlag(PasteOffer.Files);
        if (files)
        {
            formats.AddRange(ReplayFormats.ForFiles(new CardContents(Cards).Files, plainTextOnly: false));
        }

        if (Offer.HasFlag(PasteOffer.Text))
        {
            // Beside a file list the text holds the texts alone. Without one it is all the target gets, so the files are
            // there by their paths.
            formats.Add(ReplayFormats.ForText(PastePlan.JoinLines(
                Cards.SelectMany(card => card.Text is { Length: > 0 } text ? [text] : files ? [] : card.Files))));
        }

        return formats;
    }
}

/// <summary>
/// How a choice of cards is pasted: what every card is made of and the pastes that deliver them, in the order the user chose
/// the cards (CLAUDE.md §2.94).
/// </summary>
/// <remarks>
/// <para>
/// A clipboard holds one text, one picture and one list of files at a time. So neighbors of one class share a paste, files as
/// one list (what "attach several files" in a browser or a chat needs) and texts as one text, and a mixed choice takes several
/// pastes. A card that is alone in its paste goes with everything it was copied with: bold text stays bold.
/// </para>
/// <para>
/// A card with nothing left is dropped before the pastes are cut, so its neighbors come together as if it had never been
/// chosen.
/// </para>
/// </remarks>
/// <param name="Manner">How the cards go.</param>
/// <param name="Contents">Every chosen card with its content, also those with nothing left: what the user is told, and what the history learns.</param>
/// <param name="Steps">The pastes, in order; none when nothing is left of any card.</param>
public sealed record PastePlan(PasteManner Manner, CardContents Contents, IReadOnlyList<PasteStep> Steps)
{
    /// <summary>
    /// The file names the plan has given away. What is planned anew for the rest of the same paste takes others, so the user can
    /// paste the rest beside the files that arrived before.
    /// </summary>
    internal PasteFileNames Names { get; init; } = new();

    /// <summary>The manner of a paste.</summary>
    /// <param name="plainText">Everything as text (Shift+Enter).</param>
    /// <param name="canPaste">
    /// Whether BetterClipboard sends the Ctrl+V itself: not for "Copy only", with *Paste after choosing an item* off, without
    /// a window to paste into, or into one that runs as administrator.
    /// </param>
    /// <returns>The manner.</returns>
    public static PasteManner MannerFor(bool plainText, bool canPaste) =>
        plainText ? PasteManner.AsText : canPaste ? PasteManner.InOrder : PasteManner.Together;

    /// <summary>
    /// Reads the cards and cuts the pastes. Reading writes a file for every picture that shares its paste and has no file of
    /// its own, so this belongs to the moment of the paste, off the UI thread.
    /// </summary>
    /// <param name="cards">The cards, in the order they were chosen.</param>
    /// <param name="manner">How they go.</param>
    /// <param name="read">Reads one card; may be asked twice for a card whose neighbors turn out to be gone.</param>
    /// <param name="names">
    /// The names the paste has given away so far, for the rest of one that has begun (<see cref="Names"/>); the plan adds its own.
    /// <see langword="null"/> for a new paste.
    /// </param>
    /// <returns>The plan.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="cards"/> or <paramref name="read"/> is <see langword="null"/>.</exception>
    public static async Task<PastePlan> MakeAsync(IReadOnlyList<ChosenCard> cards, PasteManner manner, CardReader read, PasteFileNames? names = null)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(read);
        names ??= new PasteFileNames();
        var known = new Dictionary<(int Index, bool Whole), CardContent>();
        var gone = new HashSet<int>();

        // Whether a card is alone in its paste depends on its neighbors, and whether those have anything left shows only once
        // they are read. So: cut, read what this cut needs, drop the cards with nothing left, and cut again if there were any.
        // Every further round has fewer cards.
        while (true)
        {
            var runs = CutRuns(cards, gone, manner);
            var needs = runs.SelectMany(run => run.Select(index => (Index: index, Whole: run.Count == 1 && manner != PasteManner.AsText && cards[index].IsStored))).ToList();
            var unread = needs.Where(need => !known.ContainsKey(need)).ToList();
            var contents = await CardContents.ReadAsync([.. unread.Select(need => (cards[need.Index], need.Whole))], read, names).ConfigureAwait(false);
            for (int i = 0; i < unread.Count; i++)
            {
                known[unread[i]] = contents[i];
            }

            var empty = needs.Where(need => !known[need].HasContent).ToList();
            if (empty.Count == 0)
            {
                var chosen = needs.ToDictionary(need => need.Index, need => known[need]);
                return new PastePlan(
                    manner,
                    new CardContents([.. cards.Select((card, index) => chosen.GetValueOrDefault(index) ?? new CardContent(card, [], null))]),
                    [.. runs.Select(run => StepOf([.. run.Select(index => chosen[index])], manner))]) { Names = names };
            }

            gone.UnionWith(empty.Select(need => need.Index));
        }
    }

    /// <summary>
    /// Joins texts so that each begins on a line of its own, without a blank line where one ends with a line break already.
    /// </summary>
    /// <param name="texts">The texts, in order; empty ones leave no trace.</param>
    /// <returns>The joined text, CRLF between the parts.</returns>
    internal static string JoinLines(IEnumerable<string> texts)
    {
        var joined = new StringBuilder();
        foreach (string text in texts)
        {
            if (text.Length > 0 && joined.Length > 0 && !EndsLine(joined[^1]))
            {
                joined.Append("\r\n");
            }

            joined.Append(text);
        }

        return joined.ToString();
    }

    /// <summary>Whether a text that ends with this character has ended its line, so that what follows begins a new one.</summary>
    /// <param name="last">The text's last character.</param>
    /// <returns><see langword="true"/> for a line break.</returns>
    internal static bool EndsLine(char last) => last is '\r' or '\n';

    /// <summary>Cuts the cards that are left into the runs that share a paste.</summary>
    /// <param name="cards">All chosen cards.</param>
    /// <param name="gone">The indexes of those with nothing left.</param>
    /// <param name="manner">How they go: only in order are there several runs.</param>
    /// <returns>The runs, each a list of indexes, in order.</returns>
    private static List<List<int>> CutRuns(IReadOnlyList<ChosenCard> cards, HashSet<int> gone, PasteManner manner)
    {
        var runs = new List<List<int>>();
        for (int index = 0; index < cards.Count; index++)
        {
            if (gone.Contains(index))
            {
                continue;
            }

            if (runs.Count > 0 && (manner != PasteManner.InOrder || SharePaste(cards[runs[^1][^1]], cards[index])))
            {
                runs[^1].Add(index);
            }
            else
            {
                runs.Add([index]);
            }
        }

        return runs;
    }

    /// <summary>Whether two neighbors can be one paste: both files, or both texts.</summary>
    /// <param name="first">A card.</param>
    /// <param name="second">The card after it.</param>
    /// <returns><see langword="true"/> when they join.</returns>
    private static bool SharePaste(ChosenCard first, ChosenCard second) =>
        !HasOnlyFormattedText(first) && !HasOnlyFormattedText(second) && IsFile(first) == IsFile(second);

    /// <summary>Whether a card is a file for a paste of several: a picture, a file card, a file opened in Everything.</summary>
    /// <param name="card">The card.</param>
    /// <returns><see langword="true"/> for a file, <see langword="false"/> for a text.</returns>
    private static bool IsFile(ChosenCard card) => card.Pick is not null || (card.IsStored && card.Entry.Kind is ClipKind.Image or ClipKind.Files);

    /// <summary>
    /// Whether a card was copied from a program that offered formatted text without a plain one: there is no text to join with
    /// others, so in order it takes a paste of its own and loses nothing.
    /// </summary>
    /// <param name="card">The card.</param>
    /// <returns><see langword="true"/> for such a card.</returns>
    private static bool HasOnlyFormattedText(ChosenCard card) =>
        card.IsStored && card.Entry.Kind == ClipKind.RichText && !card.Entry.FormatNames.Contains(ClipFormatNames.UnicodeText);

    /// <summary>Makes the step that delivers one run.</summary>
    /// <param name="cards">The run's cards, each with content.</param>
    /// <param name="manner">How they go.</param>
    /// <returns>The step.</returns>
    private static PasteStep StepOf(IReadOnlyList<CardContent> cards, PasteManner manner)
    {
        if (cards is [{ IsWhole: true } only])
        {
            return new PasteStep(cards, only.Card.Entry.Kind switch
            {
                ClipKind.Image => PasteOffer.Picture,
                ClipKind.Files => PasteOffer.Files,
                _ => PasteOffer.Text,
            });
        }

        if (manner == PasteManner.AsText)
        {
            return new PasteStep(cards, PasteOffer.Text);
        }

        return new PasteStep(
            cards,
            (cards.Any(card => card.Files.Count > 0) ? PasteOffer.Files : PasteOffer.None) |
            (cards.Any(card => !string.IsNullOrEmpty(card.Text)) ? PasteOffer.Text : PasteOffer.None));
    }
}
