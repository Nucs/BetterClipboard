using System.Collections.Concurrent;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Shell;

namespace BetterClipboard.App;

/// <summary>
/// What a drag of cards holds for other programs (CLAUDE.md §2.94): its formats are named when the drag begins, the cards
/// themselves are read the first time a program really takes one of the formats, and never twice.
/// </summary>
/// <remarks>
/// <para>
/// <b>Read late</b>, because a drag that ends nowhere must cost nothing: reading the cards writes a file for every picture that
/// has none of its own. Many programs take the data while the pointer is still over them, Explorer and browsers among them;
/// the cards are read then, and the drop finds them ready.
/// </para>
/// <para>
/// <b>On the thread pool.</b> A program asks on a thread of COM's, which waits here for the answer (<see cref="DragData"/>).
/// Nothing the answer needs may therefore wait for the UI thread, and the UI thread itself must never ask for a format's bytes.
/// </para>
/// </remarks>
internal sealed class CardDragContent
{
    /// <summary>What the cards are made of, read by the first who asks.</summary>
    private readonly Lazy<Task<CardContents>> contents;

    /// <summary>
    /// The formats one text card was copied with, read by the first who asks; <see langword="null"/> for every other drag, whose
    /// formats are made of <see cref="contents"/>.
    /// </summary>
    private readonly Lazy<Task<IReadOnlyList<ClipFormatData>>>? own;

    /// <summary>The names of the formats some program took, from whichever thread it asked on.</summary>
    private readonly ConcurrentDictionary<string, bool> taken = new(StringComparer.Ordinal);

    /// <summary>How often a program asked for a format, also for one it had asked for before.</summary>
    private int asks;

    /// <summary>Names the formats of a drag; reads nothing yet.</summary>
    /// <param name="controller">Reads the cards when a program wants them.</param>
    /// <param name="cards">The dragged cards, in the order they are to arrive in.</param>
    public CardDragContent(AppController controller, IReadOnlyList<ChosenCard> cards)
    {
        contents = new Lazy<Task<CardContents>>(() => Task.Run(() => controller.ReadCardsAsync(cards)));
        if (CardDrag.BringsItsFormats(cards))
        {
            long id = cards[0].Entry.Id;
            var formats = new Lazy<Task<IReadOnlyList<ClipFormatData>>>(
                () => Task.Run(async () => ReplayFormats.Prepare(await controller.History.GetFormatsAsync(id), plainTextOnly: false)));
            own = formats;
            Formats = [.. CardDrag.Formats(cards).Select(name => new DragFormat(
                name, () => formats.Value.GetAwaiter().GetResult().FirstOrDefault(format => format.Name == name)?.Data))];
        }
        else
        {
            Formats = [.. CardDrag.Formats(cards).Select(name => new DragFormat(
                name, () => CardDrag.Data(name, () => contents.Value.GetAwaiter().GetResult())))];
        }
    }

    /// <summary>
    /// What other programs are offered, the preferred formats first; empty when the cards have nothing to give, and then there
    /// is nothing to drag.
    /// </summary>
    public IReadOnlyList<DragFormat> Formats { get; }

    /// <summary>
    /// Whether a program asked for the cards themselves, so that by now it is known which of them have nothing left. A question
    /// after what a drop would do reads nothing.
    /// </summary>
    public bool WasRead => contents.IsValueCreated || own is { IsValueCreated: true };

    /// <summary>
    /// How often anybody has asked for anything the cards hold, however little. Many programs ask while the pointer is still over them;
    /// one that asks after the button came up is taking the cards, and the drag is not to be ended from under it.
    /// </summary>
    public int Asks => Volatile.Read(ref asks);

    /// <summary>What the cards are made of: what a program was given, or read now when none asked for them yet.</summary>
    /// <returns>The contents, one per card. A card that cannot be read has none and does not fail the others.</returns>
    public Task<CardContents> ReadAsync() => contents.Value;

    /// <summary>Notes that a program takes a format, for the log; any thread, and cheap: the program waits.</summary>
    /// <param name="format">The format's name.</param>
    public void NoteTaken(string format)
    {
        taken[format] = true;
        Interlocked.Increment(ref asks);
    }

    /// <summary>Names the formats that were taken, for the log: what a program did with a drop starts with what it asked for.</summary>
    /// <returns>Their names, or "nothing".</returns>
    public string DescribeTaken() => taken.IsEmpty ? "nothing" : string.Join(", ", taken.Keys.Order(StringComparer.Ordinal));
}
