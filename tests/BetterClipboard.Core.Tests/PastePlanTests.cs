using BetterClipboard.Core.Content;
using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// How a choice of cards is cut into pastes (<see cref="PastePlan"/>), what each of them holds, and the file names the
/// pictures of one paste get (<see cref="PasteFileNames"/>).
/// </summary>
public sealed class PastePlanTests : IDisposable
{
    /// <summary>What the reader finds for a card, by the entry's id; a card that is missing here has nothing left.</summary>
    private readonly Dictionary<long, CardContent> found = [];

    /// <summary>The ids in the order they were read, with a "*" for a card that may go as a whole.</summary>
    private readonly List<string> reads = [];

    /// <summary>A folder for the tests that write pictures.</summary>
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the folder.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// A text, a picture and a text are three pastes, and each card, alone in its paste, goes with all its formats: no
    /// picture is written to the disk for it.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task MixedChoice_IsPastedInOrder_EachCardWhole()
    {
        var plan = await PlanAsync(PasteManner.InOrder, Text(1, "BC-TEST a"), Picture(2, @"C:\BC-TEST\p.png"), Text(3, "BC-TEST b"));

        Assert.Equal([1, 2, 3], plan.Steps.Select(step => step.StoredCard!.Id));
        Assert.Equal([PasteOffer.Text, PasteOffer.Picture, PasteOffer.Text], plan.Steps.Select(step => step.Offer));
        Assert.Throws<InvalidOperationException>(() => plan.Steps[1].Formats());
        Assert.Equal(["1*", "3*", "2*"], reads);
        Assert.Equal(0, plan.Contents.Missing);
    }

    /// <summary>Neighbors of one class are one paste: files as one list to be copied, texts as one text.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Neighbors_ShareAPaste()
    {
        var plan = await PlanAsync(
            PasteManner.InOrder,
            Picture(1, @"C:\BC-TEST\p1.png"),
            FileCard(2, @"C:\BC-TEST\a.txt", @"C:\BC-TEST\folder"),
            PickCard(-1, @"C:\BC-TEST\found.txt"),
            Text(4, "BC-TEST a"),
            CommandCard(-2),
            PromptCard(-3),
            Picture(7, @"C:\BC-TEST\p7.png"));

        Assert.Equal([PasteOffer.Files, PasteOffer.Text, PasteOffer.Picture], plan.Steps.Select(step => step.Offer));
        Assert.Equal(
            [@"C:\BC-TEST\p1.png", @"C:\BC-TEST\a.txt", @"C:\BC-TEST\folder", @"C:\BC-TEST\found.txt"],
            FilesOf(plan.Steps[0].Formats()));
        Assert.Equal([1, 0, 0, 0], plan.Steps[0].Formats().Single(f => f.Name == ClipFormatNames.PreferredDropEffect).Data);
        Assert.Null(ReplayFormats.TextOf(plan.Steps[0].Formats()));
        Assert.Equal("BC-TEST a\r\nBC-TEST dir\r\nBC-TEST prompt", ReplayFormats.TextOf(plan.Steps[1].Formats()));
        Assert.Equal(7, plan.Steps[2].StoredCard!.Id);
    }

    /// <summary>
    /// A clipboard the user pastes from holds everything at once, files beside text, and only the text when there is no
    /// file.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Together_IsOnePayload()
    {
        var mixed = Assert.Single((await PlanAsync(PasteManner.Together, Text(1, "BC-TEST a"), Picture(2, @"C:\BC-TEST\p.png"), Text(3, "BC-TEST b"))).Steps).Formats();
        Assert.Equal([ClipFormatNames.HDrop, ClipFormatNames.PreferredDropEffect, ClipFormatNames.UnicodeText], mixed.Select(f => f.Name));
        Assert.Equal([@"C:\BC-TEST\p.png"], FilesOf(mixed));
        Assert.Equal("BC-TEST a\r\nBC-TEST b", ReplayFormats.TextOf(mixed));

        var texts = Assert.Single((await PlanAsync(PasteManner.Together, Text(1, "BC-TEST a"), Text(3, "BC-TEST b"))).Steps).Formats();
        Assert.Equal(ClipFormatNames.UnicodeText, Assert.Single(texts).Name);

        var files = Assert.Single((await PlanAsync(PasteManner.Together, Picture(2, @"C:\BC-TEST\p.png"), Picture(3, @"C:\BC-TEST\q.png"))).Steps).Formats();
        Assert.Null(ReplayFormats.TextOf(files));
    }

    /// <summary>As text, everything is one text: files and pictures are there by their paths, one per line.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AsText_IsOneTextWithThePaths()
    {
        var plan = await PlanAsync(
            PasteManner.AsText,
            Text(1, "BC-TEST a"),
            Picture(2, @"C:\BC-TEST\p.png"),
            FileCard(3, @"C:\BC-TEST\a.txt", @"C:\BC-TEST\b.txt"),
            Text(4, "BC-TEST b"));

        var step = Assert.Single(plan.Steps);
        Assert.Equal(PasteOffer.Text, step.Offer);
        Assert.Equal("BC-TEST a\r\nC:\\BC-TEST\\p.png\r\nC:\\BC-TEST\\a.txt\r\nC:\\BC-TEST\\b.txt\r\nBC-TEST b", ReplayFormats.TextOf(step.Formats()));
        Assert.DoesNotContain(reads, read => read.EndsWith('*'));
    }

    /// <summary>
    /// A terminal gets the pastes every window gets, cut in the same places, and each as a plain text: files and pictures as their paths
    /// on one line. A paste of paths holds no text, or an AI agent would take all of it for text; every paste but the first begins with the
    /// space that keeps it apart from the one before. None of it is a card that a clipboard history should keep.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATerminal_GetsPathsInPlaceOfFiles()
    {
        ChosenCard[] cards =
        [
            Text(1, "BC-TEST a"),
            Picture(2, @"C:\BC-TEST\p.png"),
            FileCard(3, @"C:\BC TEST\a.txt", @"C:\BC-TEST\folder"),
            PickCard(-1, @"\\bc-test\share\found.txt"),
            Text(4, "BC-TEST b"),
            CommandCard(-2),
            Picture(5, @"C:\BC-TEST\q.png"),
        ];
        var other = await PlanAsync(PasteManner.InOrder, cards);
        reads.Clear();
        var plan = await PlanAsync(PasteManner.AsCommandLine, cards);

        Assert.Equal(PasteManner.AsCommandLine, plan.Manner);
        Assert.Equal(other.Steps.Select(CardsOf), plan.Steps.Select(CardsOf));
        Assert.Equal(
            [
                "BC-TEST a",
                " \"C:\\BC-TEST\\p.png\" \"C:\\BC TEST\\a.txt\" \"C:\\BC-TEST\\folder\" \"\\\\bc-test\\share\\found.txt\"",
                " BC-TEST b\r\nBC-TEST dir",
                " \"C:\\BC-TEST\\q.png\"",
            ],
            plan.Steps.Select(step => ReplayFormats.TextOf(step.Formats())));
        Assert.All(plan.Steps, step => Assert.Equal((PasteOffer.Text, false), (step.Offer, step.IsACard)));
        Assert.All(plan.Steps, step => Assert.Equal(ClipFormatNames.UnicodeText, Assert.Single(step.Formats()).Name));
        Assert.DoesNotContain(reads, read => read.EndsWith('*'));
        Assert.Equal(0, plan.Contents.Missing);

        static string CardsOf(PasteStep step) => string.Join(' ', step.Cards.Select(content => content.Card.Entry.Id));
    }

    /// <summary>
    /// Texts alone go into a terminal as into any other window, to the last format: the cut, the cards that go as a whole, what stays
    /// on the clipboard. Also when they are what is left of a choice whose files are gone.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATerminal_GetsTextsAloneAsEveryOtherWindow()
    {
        var formatted = Formatted(2);
        var gone = new ChosenCard(new ClipEntry { Id = 9, Kind = ClipKind.Files });
        ChosenCard[][] choices =
        [
            [Text(1, "BC-TEST a"), Text(3, "BC-TEST b\r\n"), CommandCard(-1), PromptCard(-2)],
            [Text(1, "BC-TEST a"), formatted, Text(3, "BC-TEST b"), Text(4, "BC-TEST c")],
            [Text(1, "BC-TEST a"), gone],
            [gone, Text(1, "BC-TEST a"), Text(3, "BC-TEST b")],
        ];
        foreach (var cards in choices)
        {
            var other = await PlanAsync(PasteManner.InOrder, cards);
            var terminal = await PlanAsync(PasteManner.AsCommandLine, cards);

            Assert.Equal(PasteManner.InOrder, terminal.Manner);
            Assert.Equal(other.Steps.Select(Describe), terminal.Steps.Select(Describe));
            Assert.Equal(other.Contents.Missing, terminal.Contents.Missing);
        }

        static string Describe(PasteStep step) =>
            $"{step.Offer}, {step.IsACard}, {step.StoredCard?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ReplayFormats.TextOf(step.Formats())}";
    }

    /// <summary>
    /// What has nothing left, and what has no plain text, cannot go into a terminal: it is left out and counted, so the user hears of
    /// it, and the others go. The path of the only card that is left is no card of its own either, wherever it comes from.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATerminal_GetsWhatIsLeft()
    {
        var gone = new ChosenCard(new ClipEntry { Id = 9, Kind = ClipKind.Files });
        var picture = await PlanAsync(PasteManner.AsCommandLine, gone, Picture(2, @"C:\BC-TEST\p.png"));
        Assert.Equal("\"C:\\BC-TEST\\p.png\"", ReplayFormats.TextOf(Assert.Single(picture.Steps).Formats()));
        Assert.Equal((1, false), (picture.Contents.Missing, picture.Steps[0].IsACard));

        var pick = await PlanAsync(PasteManner.AsCommandLine, PickCard(-1, @"C:\BC TEST\found.txt"), gone);
        Assert.Equal("\"C:\\BC TEST\\found.txt\"", ReplayFormats.TextOf(Assert.Single(pick.Steps).Formats()));
        Assert.False(pick.Steps[0].IsACard);

        // Without the formatted card the two texts are neighbors, and one paste.
        var formatted = await PlanAsync(PasteManner.AsCommandLine, Text(1, "BC-TEST a"), Formatted(3), Text(4, "BC-TEST b"), Picture(2, @"C:\BC-TEST\p.png"));
        Assert.Equal(["BC-TEST a\r\nBC-TEST b", " \"C:\\BC-TEST\\p.png\""], formatted.Steps.Select(step => ReplayFormats.TextOf(step.Formats())));
        Assert.Equal([true, false, true, true], formatted.Contents.Cards.Select(card => card.HasContent));

        var nothing = await PlanAsync(PasteManner.AsCommandLine, gone, new ChosenCard(new ClipEntry { Id = 8, Kind = ClipKind.Image }));
        Assert.Empty(nothing.Steps);
        Assert.Equal(2, nothing.Contents.Missing);
    }

    /// <summary>
    /// A card with nothing left leaves no gap: its neighbors come together as if it had not been chosen, and it is counted.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ACardWithNothingLeft_IsLeftOutAndCounted()
    {
        var gone = new ChosenCard(new ClipEntry { Id = 2, Kind = ClipKind.Image });
        var plan = await PlanAsync(PasteManner.InOrder, Text(1, "BC-TEST a"), gone, Text(3, "BC-TEST b"));

        Assert.Equal("BC-TEST a\r\nBC-TEST b", ReplayFormats.TextOf(Assert.Single(plan.Steps).Formats()));
        Assert.Equal(1, plan.Contents.Missing);
        Assert.Equal([true, false, true], plan.Contents.Cards.Select(card => card.HasContent));
        Assert.Same(gone, plan.Contents.Cards[1].Card);
    }

    /// <summary>The only card that is left goes with all its formats, whatever was chosen beside it.</summary>
    /// <param name="manner">How the choice goes.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(PasteManner.InOrder)]
    [InlineData(PasteManner.Together)]
    public async Task TheOnlyCardLeft_GoesWhole(PasteManner manner)
    {
        var plan = await PlanAsync(manner, new ChosenCard(new ClipEntry { Id = 8, Kind = ClipKind.Files }), Text(1, "BC-TEST a"));

        Assert.Equal(1, Assert.Single(plan.Steps).StoredCard!.Id);
        Assert.Equal(1, plan.Contents.Missing);
    }

    /// <summary>With nothing left at all there is nothing to paste, and every card is counted.</summary>
    /// <param name="manner">How the choice goes.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(PasteManner.InOrder)]
    [InlineData(PasteManner.Together)]
    [InlineData(PasteManner.AsText)]
    public async Task NothingLeft_IsNoPaste(PasteManner manner)
    {
        var plan = await PlanAsync(manner, new ChosenCard(new ClipEntry { Id = 8, Kind = ClipKind.Files }), new ChosenCard(new ClipEntry { Id = 9 }));

        Assert.Empty(plan.Steps);
        Assert.Equal(2, plan.Contents.Missing);
        Assert.Empty((await PastePlan.MakeAsync([], manner, ReadAsync)).Steps);
    }

    /// <summary>A card that cannot be read counts as one with nothing left; the others still go.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AReaderThatFails_CostsOnlyItsCard()
    {
        var plan = await PastePlan.MakeAsync(
            [Picture(1, @"C:\BC-TEST\p.png"), Text(3, "BC-TEST a")],
            PasteManner.InOrder,
            (card, whole, names) => card.Entry.Id == 1 ? throw new IOException("BC-TEST") : ReadAsync(card, whole, names));

        Assert.Equal(3, Assert.Single(plan.Steps).StoredCard!.Id);
        Assert.Equal(1, plan.Contents.Missing);
    }

    /// <summary>
    /// A card copied with formatting alone, without a plain text, has no text to join: in order it keeps a paste of its own,
    /// so nothing of it is lost.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task FormattedTextWithoutPlainText_KeepsItsOwnPaste()
    {
        var formatted = new ChosenCard(new ClipEntry { Id = 2, Kind = ClipKind.RichText, FormatNames = [ClipFormatNames.Rtf] });
        found[2] = new CardContent(formatted, [], null) { IsWhole = true };
        var plan = await PlanAsync(PasteManner.InOrder, Text(1, "BC-TEST a"), formatted, Text(3, "BC-TEST b"), Text(4, "BC-TEST c"));

        Assert.Equal(3, plan.Steps.Count);
        Assert.Equal(2, plan.Steps[1].StoredCard!.Id);
        Assert.Equal("BC-TEST b\r\nBC-TEST c", ReplayFormats.TextOf(plan.Steps[2].Formats()));
    }

    /// <summary>A card that is not stored has no stored formats: alone in its paste it goes as what it is made of.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task LiveCards_AreNeverWhole()
    {
        var plan = await PlanAsync(PasteManner.InOrder, PickCard(-1, @"C:\BC-TEST\found.txt"), CommandCard(-2), PickCard(-3, @"C:\BC-TEST\other.txt"));

        Assert.All(plan.Steps, step => Assert.Null(step.StoredCard));
        Assert.Equal([@"C:\BC-TEST\found.txt"], FilesOf(plan.Steps[0].Formats()));
        Assert.Equal("BC-TEST dir", ReplayFormats.TextOf(plan.Steps[1].Formats()));
    }

    /// <summary>
    /// The texts of one paste stand on lines of their own, without a blank line where one ends with a line break, and an
    /// empty one leaves no trace.
    /// </summary>
    /// <param name="expected">The joined text.</param>
    /// <param name="texts">The parts.</param>
    [Theory]
    [InlineData("a\r\nb", "a", "b")]
    [InlineData("a\r\nb\r\nc", "a\r\n", "b\r\n", "c")]
    [InlineData("a\nb", "a\n", "b")]
    [InlineData("a\r\n\r\nb", "a\r\n\r\n", "b")]
    [InlineData("a\r\n\r\nb", "a", "\r\nb")]
    [InlineData("a\r\nb", "", "a", "", "b", "")]
    [InlineData("a", "a")]
    [InlineData("")]
    public void JoinLines_StartsEveryTextOnALine(string expected, params string[] texts) => Assert.Equal(expected, PastePlan.JoinLines(texts));

    /// <summary>
    /// As text whenever that was asked for; in order only with a window BetterClipboard can paste into; otherwise one payload. A
    /// terminal makes a difference only where it gets the Ctrl+V: what is copied is for any program.
    /// </summary>
    [Fact]
    public void Manner_FollowsTheKeyAndTheTarget()
    {
        Assert.Equal(PasteManner.InOrder, PastePlan.MannerFor(plainText: false, canPaste: true));
        Assert.Equal(PasteManner.Together, PastePlan.MannerFor(plainText: false, canPaste: false));
        Assert.Equal(PasteManner.AsText, PastePlan.MannerFor(plainText: true, canPaste: true));
        Assert.Equal(PasteManner.AsText, PastePlan.MannerFor(plainText: true, canPaste: false));

        Assert.Equal(PasteManner.AsCommandLine, PastePlan.MannerFor(plainText: false, canPaste: true, intoATerminal: true));
        Assert.Equal(PasteManner.Together, PastePlan.MannerFor(plainText: false, canPaste: false, intoATerminal: true));
        Assert.Equal(PasteManner.AsText, PastePlan.MannerFor(plainText: true, canPaste: true, intoATerminal: true));
        Assert.Equal(PasteManner.AsText, PastePlan.MannerFor(plainText: true, canPaste: false, intoATerminal: true));
    }

    /// <summary>
    /// The pictures are read after the other cards, whose file names they must not take, and at the same time: the first one
    /// here ends only once the second has begun.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Pictures_AreReadLastAndTogether()
    {
        var secondBegan = new TaskCompletionSource();
        var plan = await PastePlan.MakeAsync(
            [Picture(1, @"C:\BC-TEST\p1.png"), Picture(2, @"C:\BC-TEST\p2.png"), FileCard(3, @"C:\BC-TEST\a.txt")],
            PasteManner.InOrder,
            async (card, whole, names) =>
            {
                if (card.Entry.Id == 1)
                {
                    Assert.False(names.TryClaim("A.TXT"));
                    await secondBegan.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                }
                else if (card.Entry.Id == 2)
                {
                    secondBegan.SetResult();
                }

                return await ReadAsync(card, whole, names);
            });

        Assert.Equal([@"C:\BC-TEST\p1.png", @"C:\BC-TEST\p2.png", @"C:\BC-TEST\a.txt"], FilesOf(Assert.Single(plan.Steps).Formats()));
    }

    /// <summary>A drag asks for files and texts of every card, none as a whole, and a file two cards stand for is there once.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ReadForADrag_IsFilesAndTexts()
    {
        var contents = await CardContents.ReadAsync(
            [Picture(1, @"C:\BC-TEST\p.png"), FileCard(2, @"C:\bc-test\P.png", @"C:\BC-TEST\a.txt"), Text(3, "BC-TEST a")],
            ReadAsync);

        Assert.Equal([@"C:\BC-TEST\p.png", @"C:\BC-TEST\a.txt"], contents.Files);
        Assert.Equal("BC-TEST a", contents.Cards[2].Text);
        Assert.Equal(["2", "3", "1"], reads);
    }

    /// <summary>
    /// The names of one paste: compared without case, taken by the first; a file keeps its own name for itself, whichever
    /// card brings it; a picture that is still to be written gets the next free number.
    /// </summary>
    [Fact]
    public void Names_AreGivenOnce()
    {
        var names = new PasteFileNames();
        names.Reserve([@"C:\BC-TEST\one\shot.png", @"C:\BC-TEST\two\Shot.PNG", @"C:\BC-TEST\folder.png\"]);

        Assert.True(names.TryTake(@"C:\bc-test\ONE\shot.png"));
        Assert.False(names.TryTake(@"C:\BC-TEST\three\shot.png"));
        Assert.True(names.TryTake(@"C:\BC-TEST\three\other.png"));
        Assert.Equal("shot (2).png", names.Claim("shot.png"));
        Assert.Equal("SHOT (3).png", names.Claim("SHOT.png"));
        Assert.Equal("folder (2).png", names.Claim("folder.png"));
        Assert.Equal("new.png", names.Claim("new.png"));

        // A claimed name is no file's yet: not even a second claim of the same name gets it.
        Assert.False(names.TryClaim("New.png"));
        Assert.False(names.TryTake(@"C:\BC-TEST\new.png"));
    }

    /// <summary>
    /// Two pictures copied in the same second are written under two names, also when one of them was edited since its first
    /// paste and the number that gets it belongs to the other already.
    /// </summary>
    [Fact]
    public void PicturesOfTheSameSecond_AreWrittenUnderTwoNames()
    {
        string root = System.IO.Path.Combine(temp.Path, "Images");
        byte[] png = [1, 2, 3];
        string earlier = TempImageFiles.Save(root, "00000000000a", "Image.png", png, TestData.Now);
        File.WriteAllBytes(earlier, [9]);

        var names = new PasteFileNames();
        string first = names.Claim("Image.png");
        string second = names.Claim("Image.png");
        string[] saved =
        [
            TempImageFiles.Save(root, "00000000000a", first, png, TestData.Now, names.TryClaim),
            TempImageFiles.Save(root, "00000000000b", second, [4, 5, 6], TestData.Now, names.TryClaim),
        ];

        Assert.Equal(["Image (3).png", "Image (2).png"], saved.Select(System.IO.Path.GetFileName));
        Assert.Equal(png, File.ReadAllBytes(saved[0]));
        Assert.Equal([9], File.ReadAllBytes(earlier));
    }

    /// <summary>Plans the paste of some cards with <see cref="ReadAsync"/>.</summary>
    /// <param name="manner">How they go.</param>
    /// <param name="cards">The cards.</param>
    /// <returns>The plan.</returns>
    private Task<PastePlan> PlanAsync(PasteManner manner, params ChosenCard[] cards) => PastePlan.MakeAsync(cards, manner, ReadAsync);

    /// <summary>The reader of these tests: what <see cref="found"/> has, as a whole where that is allowed.</summary>
    /// <param name="card">The card.</param>
    /// <param name="whole">Whether it may go as a whole.</param>
    /// <param name="names">Not used: the paths of these tests are made up.</param>
    /// <returns>The content.</returns>
    private Task<CardContent> ReadAsync(ChosenCard card, bool whole, PasteFileNames names)
    {
        // Locked: the pictures of one test are read on two threads.
        lock (reads)
        {
            reads.Add(card.Entry.Id + (whole ? "*" : string.Empty));
        }

        var content = found.GetValueOrDefault(card.Entry.Id) ?? new CardContent(card, [], null);
        return Task.FromResult(content with { IsWhole = whole && content.HasContent });
    }

    /// <summary>A stored text.</summary>
    /// <param name="id">Its id.</param>
    /// <param name="text">The text.</param>
    /// <returns>The card.</returns>
    private ChosenCard Text(long id, string text) =>
        Known(new ChosenCard(new ClipEntry { Id = id, FormatNames = [ClipFormatNames.UnicodeText] }), [], text);

    /// <summary>
    /// A stored text that was copied with formatting alone, without a plain text. Like the app's reader, these tests find it only as a
    /// whole: there is no text in it to join.
    /// </summary>
    /// <param name="id">Its id.</param>
    /// <returns>The card.</returns>
    private ChosenCard Formatted(long id)
    {
        var card = new ChosenCard(new ClipEntry { Id = id, Kind = ClipKind.RichText, FormatNames = [ClipFormatNames.Rtf] });
        found[id] = new CardContent(card, [], null) { IsWhole = true };
        return card;
    }

    /// <summary>A stored picture that is a file on the disk, or will be written as one.</summary>
    /// <param name="id">Its id.</param>
    /// <param name="path">The file.</param>
    /// <returns>The card.</returns>
    private ChosenCard Picture(long id, string path) => Known(new ChosenCard(new ClipEntry { Id = id, Kind = ClipKind.Image }), [path], null);

    /// <summary>A stored list of files.</summary>
    /// <param name="id">Its id.</param>
    /// <param name="paths">The files.</param>
    /// <returns>The card.</returns>
    private ChosenCard FileCard(long id, params string[] paths) => Known(new ChosenCard(new ClipEntry { Id = id, Kind = ClipKind.Files }), paths, null);

    /// <summary>A file opened in Everything.</summary>
    /// <param name="id">The id of its live card.</param>
    /// <param name="path">The file.</param>
    /// <returns>The card.</returns>
    private ChosenCard PickCard(long id, string path) =>
        Known(new ChosenCard(new ClipEntry { Id = id, Kind = ClipKind.Files }, Pick: new EverythingPick(path, false, null, null, 1, null)), [path], null);

    /// <summary>A command as its shell remembers it.</summary>
    /// <param name="id">The id of its live card.</param>
    /// <returns>The card.</returns>
    private ChosenCard CommandCard(long id)
    {
        var command = new ShellCommand(ShellKind.PowerShell, "BC-TEST dir", 1, null, "BC-TEST");
        return Known(new ChosenCard(new ClipEntry { Id = id }, Command: command), [], command.ClipboardText);
    }

    /// <summary>A prompt sent to an agent.</summary>
    /// <param name="id">The id of its live card.</param>
    /// <returns>The card.</returns>
    private ChosenCard PromptCard(long id)
    {
        var prompt = new PromptSummary
        {
            Id = 1,
            Agent = PromptAgent.ClaudeCode,
            TextHash = "BC-TEST-hash",
            Preview = "BC-TEST",
            LastSentUtc = DateTimeOffset.UnixEpoch,
            FirstSentUtc = DateTimeOffset.UnixEpoch,
            Sends = 1,
        };
        return Known(new ChosenCard(new ClipEntry { Id = id }, Prompt: prompt), [], "BC-TEST prompt");
    }

    /// <summary>Makes a card known to <see cref="ReadAsync"/>.</summary>
    /// <param name="card">The card.</param>
    /// <param name="files">Its files.</param>
    /// <param name="text">Its text.</param>
    /// <returns>The card itself.</returns>
    private ChosenCard Known(ChosenCard card, IReadOnlyList<string> files, string? text)
    {
        found[card.Entry.Id] = new CardContent(card, files, text);
        return card;
    }

    /// <summary>The paths of a payload's file list.</summary>
    /// <param name="formats">The payload.</param>
    /// <returns>The paths, in order.</returns>
    private static IReadOnlyList<string> FilesOf(IReadOnlyList<ClipFormatData> formats) =>
        DropFilesCodec.Decode(formats.Single(f => f.Name == ClipFormatNames.HDrop).Data);
}
