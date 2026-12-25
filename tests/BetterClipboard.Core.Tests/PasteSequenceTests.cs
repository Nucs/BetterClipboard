using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The order in which the steps of one paste reach the clipboard and the target (<see cref="PasteSequence"/>), and what
/// becomes of the rest when the target goes away.
/// </summary>
public sealed class PasteSequenceTests
{
    /// <summary>
    /// Write, Ctrl+V, wait until the target has read it, next. The next card is loaded while the target reads, and only the
    /// last payload is an ordinary copy; nobody waits after it.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Steps_FollowOneAnother()
    {
        var hands = new Hands { [1] = Text("BC-TEST a\n"), [2] = Picture(), [3] = Text("BC-TEST b") };
        var result = await PasteSequence.RunAsync(hands.Steps(1, 2, 3), hands);

        Assert.Equal(
            [
                "load 1", "write BC-TEST a\n, passing", "paste", "load 2", "wait",
                "write PNG, passing", "paste", "load 3", "wait",
                "write BC-TEST b, last", "paste",
            ],
            hands.Log);
        Assert.Equal((3, 0, 0), (result.Pasted, result.Missing, result.Left.Count));
    }

    /// <summary>One step is one ordinary write and one Ctrl+V, as a paste of one card is.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task OneStep_IsAnOrdinaryPaste()
    {
        var hands = new Hands();
        var command = new CardContent(new ChosenCard(new ClipEntry { Id = -1 }), [], "BC-TEST a");
        await PasteSequence.RunAsync([new PasteStep([command, command], PasteOffer.Text)], hands);

        Assert.Equal(["write BC-TEST a\r\nBC-TEST a, last", "paste"], hands.Log);
    }

    /// <summary>
    /// Once the target lost the keyboard nothing more is written or sent: the step that did not arrive and those after it are
    /// handed back.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATargetThatIsGone_EndsIt()
    {
        var hands = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), [3] = Text("BC-TEST b"), TargetLeavesBeforePaste = 2 };
        var result = await PasteSequence.RunAsync(hands.Steps(1, 2, 3), hands);

        Assert.Equal((1, 0), (result.Pasted, result.Missing));
        Assert.Equal([2, 3], result.Left.Select(step => step.StoredCard!.Id));
        Assert.Equal("paste", hands.Log[^1]);
        Assert.DoesNotContain("load 3", hands.Log);
    }

    /// <summary>A card deleted while the others were pasted is passed over and counted, and so is one that cannot be read.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ACardGoneMeanwhile_IsPassedOver()
    {
        var hands = new Hands { [1] = Text("BC-TEST a"), [3] = Text("BC-TEST b"), Unreadable = 4, [5] = Picture() };
        var result = await PasteSequence.RunAsync(hands.Steps(1, 2, 3, 4, 5), hands);

        Assert.Equal((3, 2, 0), (result.Pasted, result.Missing, result.Left.Count));
        Assert.Equal(["write BC-TEST a, passing", "write \r\nBC-TEST b, passing", "write PNG, last"], hands.Writes);
    }

    /// <summary>
    /// When the cards after a passing payload turn out to be gone, that payload is written once more as an ordinary copy: the
    /// clipboard keeps what was pasted last, for the user and for Windows' history.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ThePayloadThatStays_IsAnOrdinaryCopy()
    {
        var hands = new Hands { [1] = Text("BC-TEST a") };
        var result = await PasteSequence.RunAsync(hands.Steps(1, 2), hands);

        Assert.Equal((1, 1), (result.Pasted, result.Missing));
        Assert.Equal(["write BC-TEST a, passing", "write BC-TEST a, last"], hands.Writes);
        Assert.Equal("write BC-TEST a, last", hands.Log[^1]);
    }

    /// <summary>
    /// A text after another text begins on a new line, plain and in HTML, whatever was pasted between them; not when the one
    /// before ended its line, and never the first.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ALaterText_BeginsOnANewLine()
    {
        var html = HtmlClipboardFormatTests.Build("<b>BC-TEST b</b>");
        var hands = new Hands
        {
            [1] = Text("BC-TEST a"),
            [2] = Picture(),
            [3] = [.. Text("BC-TEST b\r\n"), new ClipFormatData(ClipFormatNames.Html, html), new ClipFormatData(ClipFormatNames.Rtf, [1, 2])],
            [4] = Picture(),
            [5] = Text("BC-TEST c"),
        };
        await PasteSequence.RunAsync(hands.Steps(1, 2, 3, 4, 5), hands);

        Assert.Equal(
            ["write BC-TEST a, passing", "write PNG, passing", "write \r\nBC-TEST b\r\n, passing", "write PNG, passing", "write BC-TEST c, last"],
            hands.Writes);
        var rich = hands.Written[2];
        Assert.Equal([ClipFormatNames.UnicodeText, ClipFormatNames.Html, ClipFormatNames.Rtf], rich.Select(f => f.Name));
        Assert.Equal("<br><b>BC-TEST b</b>", HtmlClipboardFormat.ExtractFragment(rich[1].Data));
        Assert.Equal([1, 2], rich[2].Data);
    }

    /// <summary>
    /// A target that let a picture pass is not waited for as long at the next picture, but still at the next text: every
    /// class of content is judged on its own.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AClassTheTargetIgnores_IsWaitedForLessNextTime()
    {
        var hands = new Hands { [1] = Picture(), [2] = Text("BC-TEST a"), [3] = Picture(), [4] = Text("BC-TEST b"), [5] = Picture(), IgnoresPictures = true };
        await PasteSequence.RunAsync(hands.Steps(1, 2, 3, 4, 5), hands);

        Assert.Equal([false, false, true, false], hands.Waits);
    }

    /// <summary>The formats of a text card.</summary>
    /// <param name="text">The text.</param>
    /// <returns>One format.</returns>
    private static ClipFormatData[] Text(string text) => [ReplayFormats.ForText(text)];

    /// <summary>The formats of a picture card.</summary>
    /// <returns>One format.</returns>
    private static ClipFormatData[] Picture() => [new ClipFormatData(ClipFormatNames.Png, [1])];

    /// <summary>A history, a clipboard and a target that write down what is done to them.</summary>
    private sealed class Hands : IPasteHands
    {
        /// <summary>The formats of the entries that are there.</summary>
        private readonly Dictionary<long, IReadOnlyList<ClipFormatData>> entries = [];

        /// <summary>How many times Ctrl+V was sent.</summary>
        private int pastes;

        /// <summary>Everything that happened, in order.</summary>
        public List<string> Log { get; } = [];

        /// <summary>The payloads, in order.</summary>
        public List<IReadOnlyList<ClipFormatData>> Written { get; } = [];

        /// <summary>What every wait was told about the class of what it waits for.</summary>
        public List<bool> Waits { get; } = [];

        /// <summary>The writes of <see cref="Log"/>.</summary>
        public IEnumerable<string> Writes => Log.Where(line => line.StartsWith("write", StringComparison.Ordinal));

        /// <summary>The paste (from 1) before which the target loses the keyboard; 0 for never.</summary>
        public int TargetLeavesBeforePaste { get; init; }

        /// <summary>The entry whose loading fails; 0 for none.</summary>
        public long Unreadable { get; init; }

        /// <summary>Whether the target reads texts only.</summary>
        public bool IgnoresPictures { get; init; }

        /// <summary>Puts an entry into the history.</summary>
        /// <param name="id">Its id.</param>
        /// <returns>Never read by the tests.</returns>
        public IReadOnlyList<ClipFormatData> this[long id]
        {
            get => entries[id];
            init => entries[id] = value;
        }

        /// <summary>One step per entry, each pasting its card as a whole.</summary>
        /// <param name="ids">The entries' ids, also of entries that are gone.</param>
        /// <returns>The steps; a picture's for the entries that are one, a text's for the others.</returns>
        public IReadOnlyList<PasteStep> Steps(params long[] ids) =>
            [.. ids.Select(id => new PasteStep(
                [new CardContent(new ChosenCard(new ClipEntry { Id = id }), [], null) { IsWhole = true }],
                entries.TryGetValue(id, out var formats) && formats[0].Name == ClipFormatNames.Png ? PasteOffer.Picture : PasteOffer.Text))];

        /// <inheritdoc/>
        public Task<IReadOnlyList<ClipFormatData>> LoadAsync(ClipEntry entry)
        {
            Log.Add($"load {entry.Id}");
            return entry.Id == Unreadable ? throw new IOException("BC-TEST") : Task.FromResult(entries.GetValueOrDefault(entry.Id) ?? []);
        }

        /// <inheritdoc/>
        public Task WriteAsync(IReadOnlyList<ClipFormatData> formats, bool last)
        {
            Written.Add(formats);
            Log.Add($"write {ReplayFormats.TextOf(formats) ?? formats[0].Name}, {(last ? "last" : "passing")}");
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task<bool> PasteAsync()
        {
            Log.Add("paste");
            return Task.FromResult(++pastes != TargetLeavesBeforePaste);
        }

        /// <inheritdoc/>
        public Task<bool> WaitUntilTakenAsync(bool ignoredBefore)
        {
            Log.Add("wait");
            Waits.Add(ignoredBefore);
            return Task.FromResult(!IgnoresPictures || ReplayFormats.TextOf(Written[^1]) is not null);
        }
    }
}
