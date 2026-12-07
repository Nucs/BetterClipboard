using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using BetterClipboard.Core.Cli;
using BetterClipboard.Core.Editing;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;
using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Titles users give cards (CLAUDE.md §2.73): what a title may hold, where it goes in the card's first row (its start, its
/// end, or a line of its own) and whether it shows instead of the app the content came from, including right-to-left lines;
/// the store's columns, what keeps a title (a copy made again, an edit in place, a merge, an edited copy), an older store
/// gaining the columns; the search that finds a card by its title, with and without the search toggles, and the panel's rule
/// that lists the cards found by their title alone while any title of the slice matches; the history service's update; the
/// settings and bclip's JSON.
/// </summary>
public sealed class CardTitleTests : IAsyncLifetime
{
    /// <summary>Right-to-left embedding: opens a Hebrew line (UiText.JoinLine).</summary>
    private const char Rle = '\u202B';

    /// <summary>Pop directional formatting: closes it.</summary>
    private const char Pdf = '\u202C';

    /// <summary>First strong isolate: opens a title inside its row.</summary>
    private const char Fsi = '\u2068';

    /// <summary>Pop directional isolate: closes it.</summary>
    private const char Pdi = '\u2069';

    /// <summary>The slot CardCaption marks the title's place with; never left in a row.</summary>
    private const char Slot = '\uE000';

    /// <summary>When the test's edits are saved: an hour after <see cref="TestData.Now"/>, later than every capture.</summary>
    private static readonly DateTimeOffset EditTime = TestData.Now.AddHours(1);

    private readonly TempDirectory temp = TestData.NewTempDirectory();
    private readonly ConcurrentQueue<ClipChangedEventArgs> events = new();
    private ClipStore store = null!;
    private ClipHistoryService service = null!;

    /// <summary>The Hebrew catalog's language: right to left.</summary>
    private static UiLanguage Hebrew => UiText.AllShipped.Single(language => language.Tag == "he");

    /// <summary>Texts a title is normalized from, and what it becomes.</summary>
    public static TheoryData<string, string> Normalizations => new()
    {
        { "Work", "Work" },
        { "  Weekly   report  ", "Weekly report" },
        { "line one\r\nline two\tthree", "line one line two three" },
        { "a\u0007b", "a b" },
        { "\u202Bשלום\u202C", "שלום" },
        { "a\u2066b\u2069c", "abc" },
        { "naïve café \U0001F642", "naïve café \U0001F642" },
        { "a\uD800b", "a\uFFFDb" },
        { "Notepad++ notes", "Notepad++ notes" },
    };

    /// <summary>Texts that are no title.</summary>
    public static TheoryData<string> Blanks => new() { string.Empty, "   ", "\r\n\t", "\u202B\u202C", "\u0007", "\u2066\u2069 " };

    /// <summary>Creates a store over a temp database and starts the history service on it.</summary>
    /// <returns>A completed task.</returns>
    public ValueTask InitializeAsync()
    {
        store = new ClipStore(temp.DatabasePath);
        store.Initialize();
        service = new ClipHistoryService(store, null, () => new CaptureRules { Retention = RetentionPolicy.Unlimited });
        service.Changed += (_, e) => events.Enqueue(e);
        service.Start();
        return ValueTask.CompletedTask;
    }

    /// <summary>Stops the service and deletes the temp store.</summary>
    /// <returns>A task completing after shutdown.</returns>
    public async ValueTask DisposeAsync()
    {
        await service.DisposeAsync();
        temp.Dispose();
    }

    // ---- What a title may hold ----

    /// <summary>
    /// A title is one line of visible text: runs of white space and control characters become one space, the ends are
    /// trimmed, direction controls go (the card isolates the title itself), everything else stays — accents, emoji, signs.
    /// A lone surrogate becomes the replacement character rather than half a pair.
    /// </summary>
    /// <param name="text">What the user typed.</param>
    /// <param name="expected">The title kept.</param>
    [Theory]
    [MemberData(nameof(Normalizations))]
    public void Normalize_KeepsOneLineOfVisibleText(string text, string expected) => Assert.Equal(expected, CardTitles.Normalize(text));

    /// <summary>A text with nothing visible in it is no title: the dialog's save then takes a card's title away.</summary>
    /// <param name="text">What the user typed.</param>
    [Theory]
    [MemberData(nameof(Blanks))]
    public void Normalize_NothingVisible_IsNoTitle(string text) => Assert.Null(CardTitles.Normalize(text));

    /// <summary>
    /// A title is cut at <see cref="CardTitles.MaxLength"/> text elements — never inside an emoji made of several code points
    /// — and a cut that ends on a space drops it.
    /// </summary>
    [Fact]
    public void Normalize_CutsAtTheLengthInTextElements()
    {
        Assert.Equal(new string('x', CardTitles.MaxLength), CardTitles.Normalize(new string('x', 150)));

        const string family = "\U0001F468\u200D\U0001F469\u200D\U0001F467";
        var families = CardTitles.Normalize(string.Concat(Enumerable.Repeat(family, 120)))!;
        Assert.Equal(CardTitles.MaxLength, new StringInfo(families).LengthInTextElements);
        Assert.Equal(string.Concat(Enumerable.Repeat(family, CardTitles.MaxLength)), families);

        Assert.Equal(new string('a', 99), CardTitles.Normalize(new string('a', 99) + " " + new string('b', 10)));
        Assert.Equal(new string('a', CardTitles.MaxLength), CardTitles.Normalize(new string('a', CardTitles.MaxLength)));
    }

    /// <summary>
    /// A place is stored by its number and kept in the settings by its name: names read leniently (any letter case, spaces
    /// around), and anything unknown — a later version's place, a number, a typo — reads as the default, the start of the
    /// row (the owner: "start of the row is default").
    /// </summary>
    [Fact]
    public void Places_ReadLeniently_DefaultToTheStart()
    {
        Assert.Equal(TitlePlace.Start, CardTitles.DefaultPlace);
        Assert.Equal("Start", CardTitles.PlaceName(TitlePlace.Start));
        Assert.Equal("End", CardTitles.PlaceName(TitlePlace.End));
        Assert.Equal("SecondLine", CardTitles.PlaceName(TitlePlace.SecondLine));
        Assert.Equal("Start", CardTitles.PlaceName((TitlePlace)7));

        Assert.Equal(TitlePlace.End, CardTitles.ParsePlace("end"));
        Assert.Equal(TitlePlace.SecondLine, CardTitles.ParsePlace(" secondline "));
        Assert.Equal(TitlePlace.Start, CardTitles.ParsePlace("START"));
        foreach (var unknown in new[] { null, string.Empty, "middle", "1", "Second line" })
        {
            Assert.Equal(TitlePlace.Start, CardTitles.ParsePlace(unknown));
        }

        Assert.Equal(TitlePlace.Start, CardTitles.PlaceOf(0));
        Assert.Equal(TitlePlace.End, CardTitles.PlaceOf(1));
        Assert.Equal(TitlePlace.SecondLine, CardTitles.PlaceOf(2));
        Assert.Equal(TitlePlace.Start, CardTitles.PlaceOf(null));
        Assert.Equal(TitlePlace.Start, CardTitles.PlaceOf(5));
        Assert.Equal(TitlePlace.Start, CardTitles.PlaceOf(-1));
    }

    /// <summary>
    /// What the store keeps reads back as the title the dialog would have saved: normalized again (a hand-edited value never
    /// reaches a card as something else), a blank one as none, any non-zero flag as "instead of the source".
    /// </summary>
    [Fact]
    public void FromStore_ReadsWhatTheStoreKeeps()
    {
        Assert.Null(CardTitles.Normalize(null));
        Assert.Null(CardTitles.FromStore(null, 1, 1));
        Assert.Null(CardTitles.FromStore("   ", 1, 1));
        Assert.Equal(new CardTitle("Work", TitlePlace.Start, false), CardTitles.FromStore("  Work  ", null, null));
        Assert.Equal(new CardTitle("Work", TitlePlace.End, true), CardTitles.FromStore("Work", 1, 1));
        Assert.Equal(new CardTitle("Work", TitlePlace.SecondLine, false), CardTitles.FromStore("Work", 2, 0));
        Assert.Equal(new CardTitle("a b", TitlePlace.Start, true), CardTitles.FromStore("a\r\nb", 9, 2));
    }

    // ---- Where it goes in the row ----

    /// <summary>Without a title — or with one that holds nothing visible — the row is the joined pieces, the source included.</summary>
    [Fact]
    public void Compose_WithoutATitle_IsTheJoinedRow()
    {
        var plain = CardCaption.Compose(null, ["Notepad"], ["5 min ago"], UiText.English);
        Assert.Equal(CaptionLine.Plain("Notepad · 5 min ago"), plain);
        Assert.Equal("Notepad · 5 min ago", plain.Text);

        var blank = CardCaption.Compose(new CardTitle("   ", TitlePlace.Start, true), ["Notepad"], ["5 min ago"], UiText.English);
        Assert.Equal(plain, blank);

        Assert.Equal(CaptionLine.Empty, CardCaption.Compose(null, [], [], UiText.English));
        Assert.Equal(string.Empty, CaptionLine.Plain(null!).Text);
    }

    /// <summary>
    /// At the start the title leads the row, at the end it follows the rest (the owner's "End follows the caption"), on a
    /// second line it leaves the row as it was; the title is isolated in the row so its own direction never reorders it.
    /// </summary>
    [Fact]
    public void Compose_PutsTheTitleWhereItBelongs()
    {
        string isolated = $"{Fsi}Work{Pdi}";

        var start = CardCaption.Compose(new CardTitle("Work", TitlePlace.Start, false), ["Notepad"], ["5 min ago"], UiText.English);
        Assert.Equal(new CaptionLine(string.Empty, isolated, " · Notepad · 5 min ago", string.Empty), start);
        Assert.Equal($"{isolated} · Notepad · 5 min ago", start.Text);

        var end = CardCaption.Compose(new CardTitle("Work", TitlePlace.End, false), ["Notepad"], ["5 min ago"], UiText.English);
        Assert.Equal(new CaptionLine("Notepad · 5 min ago · ", isolated, string.Empty, string.Empty), end);

        var second = CardCaption.Compose(new CardTitle("Work", TitlePlace.SecondLine, false), ["Notepad"], ["5 min ago"], UiText.English);
        Assert.Equal(new CaptionLine("Notepad · 5 min ago", string.Empty, string.Empty, "Work"), second);

        // The title shown is the normalized one, whatever the caller passed.
        var messy = CardCaption.Compose(new CardTitle("  Work \r\n", TitlePlace.Start, false), ["Notepad"], ["5 min ago"], UiText.English);
        Assert.Equal(start, messy);
    }

    /// <summary>
    /// "Instead of the app it came from" leaves the source pieces (the app and its window or tab) out of the row, in every
    /// place; the time and the details stay.
    /// </summary>
    [Fact]
    public void Compose_InsteadOfTheSource_LeavesTheSourceOut()
    {
        string[] source = ["Notepad++", "new 3"];
        string[] rest = ["5 min ago", "edited 2 min ago"];
        string isolated = $"{Fsi}Work{Pdi}";

        Assert.Equal($"{isolated} · 5 min ago · edited 2 min ago",
            CardCaption.Compose(new CardTitle("Work", TitlePlace.Start, true), source, rest, UiText.English).Text);
        Assert.Equal($"5 min ago · edited 2 min ago · {isolated}",
            CardCaption.Compose(new CardTitle("Work", TitlePlace.End, true), source, rest, UiText.English).Text);
        Assert.Equal(new CaptionLine("5 min ago · edited 2 min ago", string.Empty, string.Empty, "Work"),
            CardCaption.Compose(new CardTitle("Work", TitlePlace.SecondLine, true), source, rest, UiText.English));

        // A row of nothing but the source: the title alone.
        Assert.Equal(new CaptionLine(string.Empty, isolated, string.Empty, string.Empty),
            CardCaption.Compose(new CardTitle("Work", TitlePlace.End, true), ["Notepad"], [], UiText.English));
        Assert.Equal(new CaptionLine(string.Empty, string.Empty, string.Empty, "Work"),
            CardCaption.Compose(new CardTitle("Work", TitlePlace.SecondLine, true), ["Notepad"], [], UiText.English));
    }

    /// <summary>Empty pieces never leave a doubled separator.</summary>
    [Fact]
    public void Compose_SkipsEmptyPieces() =>
        Assert.Equal($"{Fsi}Work{Pdi} · Notepad · 5 min ago",
            CardCaption.Compose(new CardTitle("Work", TitlePlace.Start, false), [string.Empty, "Notepad"], [string.Empty, "5 min ago"], UiText.English).Text);

    /// <summary>
    /// In Hebrew the row is one right-to-left embedding and the title sits inside it, isolated: at the start right after the
    /// embedding opens (the right end on screen), at the end right before it closes; a Latin name's trailing signs keep their
    /// direction mark (UiText's rule), and the slot never shows.
    /// </summary>
    [Fact]
    public void Compose_RightToLeft_KeepsTheTitleInsideTheEmbedding()
    {
        const string ago = "לפני 5 דקות";
        const string title = "כותרת";
        string isolated = $"{Fsi}{title}{Pdi}";

        var start = CardCaption.Compose(new CardTitle(title, TitlePlace.Start, false), ["Notepad"], [ago], Hebrew);
        Assert.Equal(new CaptionLine(Rle.ToString(), isolated, $" · Notepad · {ago}{Pdf}", string.Empty), start);

        var end = CardCaption.Compose(new CardTitle(title, TitlePlace.End, false), ["Notepad++"], [ago], Hebrew);
        Assert.Equal($"{Rle}Notepad++\u200E · {ago} · ", end.Before);
        Assert.Equal(isolated, end.Title);
        Assert.Equal(Pdf.ToString(), end.After);

        var second = CardCaption.Compose(new CardTitle(title, TitlePlace.SecondLine, false), ["Notepad"], [ago], Hebrew);
        Assert.Equal(new CaptionLine($"{Rle}Notepad · {ago}{Pdf}", string.Empty, string.Empty, title), second);

        // A Latin title in a Hebrew row, alone: still isolated, still inside the embedding.
        var alone = CardCaption.Compose(new CardTitle("Work", TitlePlace.End, true), ["Notepad"], [], Hebrew);
        Assert.Equal($"{Rle}{Fsi}Work{Pdi}{Pdf}", alone.Text);
    }

    /// <summary>The pieces and the language are required; the title is not.</summary>
    [Fact]
    public void Compose_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => CardCaption.Compose(null, null!, [], UiText.English));
        Assert.Throws<ArgumentNullException>(() => CardCaption.Compose(null, [], null!, UiText.English));
        Assert.Throws<ArgumentNullException>(() => CardCaption.Compose(null, [], [], null!));
    }

    /// <summary>
    /// 2,000 random rows in English and in Hebrew: every piece is kept in order, the source only without "instead", the title
    /// once at its place (isolated in the row, alone on the second line), and the slot never shows.
    /// </summary>
    [Fact]
    public void Compose_RandomRows_KeepEveryPiece()
    {
        string[] pool = ["Notepad", "Notepad++", "C#", "new 3", "5 min ago", "לפני 5 דקות",
            "记事本", "edited just now", "\U0001F642 emoji", "path", "1920 × 1080", "x"];
        string[] titles = ["Work", "Quarterly numbers", "כותרת", "标题", "C#", "Notepad++ tips",
            "a", "\U0001F680 launch"];
        var random = new Random(2073);
        for (int run = 0; run < 2000; run++)
        {
            var language = random.Next(2) == 0 ? UiText.English : Hebrew;
            var source = Pick(random, pool, random.Next(0, 3));
            var rest = Pick(random, pool, random.Next(0, 4));
            CardTitle? title = random.Next(5) == 0 ? null
                : new CardTitle(titles[random.Next(titles.Length)], (TitlePlace)random.Next(3), random.Next(2) == 0);

            var line = CardCaption.Compose(title, source, rest, language);
            Assert.DoesNotContain(Slot, line.Text);
            Assert.DoesNotContain(Slot, line.SecondLine);

            var expected = new List<string>();
            if (title is null || !title.HidesSource)
            {
                expected.AddRange(source);
            }

            expected.AddRange(rest);
            if (title is { Place: TitlePlace.Start })
            {
                expected.Insert(0, title.Text);
            }
            else if (title is { Place: TitlePlace.End })
            {
                expected.Add(title.Text);
            }

            Assert.Equal(string.Join(" · ", expected), WithoutFormatting(line.Text));
            if (title is { Place: TitlePlace.SecondLine })
            {
                Assert.Equal(title.Text, line.SecondLine);
                Assert.Equal(string.Empty, line.Title);
            }
            else
            {
                Assert.Equal(string.Empty, line.SecondLine);
                Assert.Equal(title is null ? string.Empty : $"{Fsi}{title.Text}{Pdi}", line.Title);
            }
        }
    }

    // ---- The store ----

    /// <summary>
    /// A title is stored normalized with its place and choice, read back by every route (the entry, the list, bclip's JSON),
    /// and leaves the card's own content alone.
    /// </summary>
    [Fact]
    public async Task SetTitle_StoresAndReadsBack()
    {
        var card = await AddAsync("BC-TEST minutes of the meeting", TestData.Now);
        var titled = store.SetTitle(card.Id, new CardTitle("  Weekly   report ", TitlePlace.End, true));

        var expected = new CardTitle("Weekly report", TitlePlace.End, true);
        Assert.Equal(expected, titled!.Title);
        Assert.Equal(expected, store.GetEntry(card.Id)!.Title);
        Assert.Equal(expected, Assert.Single(store.Query(new ClipQuery(), TestContext.Current.CancellationToken)).Title);
        Assert.Equal(card.ContentHash, titled.ContentHash);
        Assert.Equal(card.Preview, titled.Preview);
        Assert.Equal(card.LastUsedUtc, titled.LastUsedUtc);

        using var json = JsonDocument.Parse(CliJson.Serialize(new CliResponse { Ok = true, Item = CliCommandProcessor.ToItem(titled) }));
        Assert.Equal("Weekly report", json.RootElement.GetProperty("item").GetProperty("title").GetString());
        using var bare = JsonDocument.Parse(CliJson.Serialize(new CliResponse { Ok = true, Item = CliCommandProcessor.ToItem(card) }));
        Assert.False(bare.RootElement.GetProperty("item").TryGetProperty("title", out _));
    }

    /// <summary>No title, or a title with nothing visible in it, takes a card's title away; a card that is gone answers null.</summary>
    [Fact]
    public async Task SetTitle_NoneOrBlank_TakesItAway_AndAMissingCardIsNull()
    {
        var card = await AddAsync("BC-TEST a card", TestData.Now);
        Assert.NotNull(store.SetTitle(card.Id, new CardTitle("Work", TitlePlace.Start, false))!.Title);
        Assert.Null(store.SetTitle(card.Id, null)!.Title);

        Assert.NotNull(store.SetTitle(card.Id, new CardTitle("Work", TitlePlace.SecondLine, true))!.Title);
        Assert.Null(store.SetTitle(card.Id, new CardTitle(" \r\n ", TitlePlace.SecondLine, true))!.Title);
        Assert.Null(store.GetEntry(card.Id)!.Title);

        // Nothing is left in the row: a blank title stored would still count as one where the store asks "has a title?"
        // (a merge adopting it, the search's titled cards).
        using (var connection = new SqliteConnection($"Data Source={temp.DatabasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT title IS NULL AND title_place IS NULL AND title_hides_source IS NULL FROM clips WHERE id = $id;";
            command.Parameters.AddWithValue("$id", card.Id);
            Assert.Equal(1L, command.ExecuteScalar());
        }

        Assert.Null(store.SetTitle(card.Id + 1000, new CardTitle("Work", TitlePlace.Start, false)));
    }

    /// <summary>
    /// A title is the card's, not its text's: copying the same text again (the card moves up) and editing it in place keep it.
    /// </summary>
    [Fact]
    public async Task Title_SurvivesACopyAgainAndAnEditInPlace()
    {
        var card = await AddAsync("BC-TEST draft of an email", TestData.Now);
        var title = new CardTitle("Email to Dana", TitlePlace.Start, false);
        store.SetTitle(card.Id, title);

        var again = await AddAsync("BC-TEST draft of an email", TestData.Now.AddMinutes(10));
        Assert.Equal(card.Id, again.Id);
        Assert.Equal(title, store.GetEntry(card.Id)!.Title);

        var outcome = await service.SaveEditAsync(Edit(card.Id, "BC-TEST final version of an email"));
        Assert.Equal(ClipEditOutcomeKind.InPlace, outcome.Kind);
        Assert.Equal(title, outcome.Entry!.Title);
        Assert.Equal(title, store.GetEntry(card.Id)!.Title);
    }

    /// <summary>
    /// An edit into another card's text merges the edited card into that one: the title goes with it, unless that card has
    /// a title of its own, which the user gave it on purpose.
    /// </summary>
    [Fact]
    public async Task Title_GoesWithTheCardAnEditMergesInto()
    {
        var holder = await AddAsync("BC-TEST the same words", TestData.Now);
        var edited = await AddAsync("BC-TEST almost the same words", TestData.Now.AddMinutes(10));
        store.SetTitle(edited.Id, new CardTitle("Keep this", TitlePlace.End, true));

        var merged = await service.SaveEditAsync(Edit(edited.Id, "BC-TEST the same words"));
        Assert.Equal(ClipEditOutcomeKind.Merged, merged.Kind);
        Assert.Null(store.GetEntry(edited.Id));
        Assert.Equal(new CardTitle("Keep this", TitlePlace.End, true), store.GetEntry(holder.Id)!.Title);

        var second = await AddAsync("BC-TEST nearly the same words", TestData.Now.AddMinutes(20));
        store.SetTitle(second.Id, new CardTitle("Another name", TitlePlace.Start, false));
        await service.SaveEditAsync(Edit(second.Id, "BC-TEST the same words"));
        Assert.Equal(new CardTitle("Keep this", TitlePlace.End, true), store.GetEntry(holder.Id)!.Title);
    }

    /// <summary>
    /// A card saved as a copy is named like the card it was edited from; when the copy's text was a card already, that card
    /// keeps its own title.
    /// </summary>
    [Fact]
    public async Task Title_EditedCopy_IsNamedLikeTheOriginal()
    {
        var original = await AddAsync("BC-TEST template v1", TestData.Now);
        var title = new CardTitle("Template", TitlePlace.SecondLine, false);
        store.SetTitle(original.Id, title);

        var copy = await service.SaveEditAsync(Edit(original.Id, "BC-TEST template v2", asCopy: true));
        Assert.Equal(ClipEditOutcomeKind.Copied, copy.Kind);
        Assert.NotEqual(original.Id, copy.Entry!.Id);
        Assert.Equal(title, copy.Entry.Title);
        Assert.Equal(title, store.GetEntry(original.Id)!.Title);

        var existing = await AddAsync("BC-TEST template v3", TestData.Now.AddMinutes(5));
        store.SetTitle(existing.Id, new CardTitle("Its own", TitlePlace.Start, false));
        var onto = await service.SaveEditAsync(Edit(original.Id, "BC-TEST template v3", asCopy: true));
        Assert.Equal(existing.Id, onto.Entry!.Id);
        Assert.Equal(new CardTitle("Its own", TitlePlace.Start, false), store.GetEntry(existing.Id)!.Title);
    }

    /// <summary>
    /// A store from before the columns gets them (and their index) at the next start: its cards read without a title and
    /// can be given one.
    /// </summary>
    [Fact]
    public async Task Columns_AddedToAnOlderStore()
    {
        var card = await AddAsync("BC-TEST from an older version", TestData.Now);
        await service.DisposeAsync();
        using (var connection = new SqliteConnection($"Data Source={temp.DatabasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "DROP INDEX ix_clips_title; ALTER TABLE clips DROP COLUMN title; ALTER TABLE clips DROP COLUMN title_place; " +
                "ALTER TABLE clips DROP COLUMN title_hides_source;";
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        store = new ClipStore(temp.DatabasePath);
        store.Initialize();
        service = new ClipHistoryService(store, null, () => new CaptureRules { Retention = RetentionPolicy.Unlimited });
        service.Start();

        Assert.Null(store.GetEntry(card.Id)!.Title);
        Assert.Equal("Old card", store.SetTitle(card.Id, new CardTitle("Old card", TitlePlace.Start, false))!.Title!.Text);
        Assert.Single(store.Query(new ClipQuery { SearchText = "old card" }, TestContext.Current.CancellationToken));
    }

    // ---- The search ----

    /// <summary>
    /// A search finds a card by every word in its text or by every word in its title — long words through the index, short
    /// ones too — while words split between the two find nothing, and the tab's filter still applies.
    /// </summary>
    [Fact]
    public async Task Search_FindsACardByItsTitle()
    {
        var titled = await AddAsync("BC-TEST alpha text", TestData.Now);
        var other = await AddAsync("BC-TEST beta text", TestData.Now.AddMinutes(1));
        store.SetTitle(titled.Id, new CardTitle("Quarterly numbers", TitlePlace.Start, false));

        Assert.Equal([titled.Id], Ids("quarterly"));        // the title alone
        Assert.Equal([titled.Id], Ids("NUMBERS quarterly")); // every word in the title, any case and order
        Assert.Equal([titled.Id], Ids("alpha"));            // the text, as always
        Assert.Equal([titled.Id], Ids("Qu"));               // a short word, through the title
        Assert.Equal([titled.Id], Ids("qu numbers"));       // short and long words, both in the title
        Assert.Empty(Ids("quarterly alpha"));               // one word in each: neither has every word
        Assert.Equal([other.Id, titled.Id], Ids("text"));   // both texts, newest first
        Assert.Empty(Ids("quarterly", ClipFilter.Images));  // the tab still filters
        Assert.Empty(Ids("quarterly", ClipFilter.Pinned));

        store.SetPinned(titled.Id, true, TestData.Now.AddMinutes(2));
        Assert.Equal([titled.Id], Ids("quarterly", ClipFilter.Pinned));

        // Taken away, the title finds nothing any more.
        store.SetTitle(titled.Id, null);
        Assert.Empty(Ids("quarterly"));
        Assert.Empty(Ids("Qu"));
    }

    /// <summary>
    /// The title is searched with the search box's toggles, as the text is: match case, whole word and a regular expression.
    /// </summary>
    [Fact]
    public async Task Search_TheTitleFollowsTheToggles()
    {
        var titled = await AddAsync("BC-TEST alpha text", TestData.Now);
        store.SetTitle(titled.Id, new CardTitle("Quarterly numbers", TitlePlace.Start, false));

        Assert.Empty(Ids("quarterly", options: SearchOptions.MatchCase));
        Assert.Equal([titled.Id], Ids("Quarterly", options: SearchOptions.MatchCase));
        Assert.Empty(Ids("Quarter", options: SearchOptions.WholeWord));
        Assert.Equal([titled.Id], Ids("Quarterly", options: SearchOptions.WholeWord));
        Assert.Equal([titled.Id], Ids("^Quart", options: SearchOptions.Regex));
        Assert.Equal([titled.Id], Ids("numbers$", options: SearchOptions.Regex));
        Assert.Empty(Ids("^numbers", options: SearchOptions.Regex));
        Assert.Equal([titled.Id], Ids("alpha", options: SearchOptions.Regex | SearchOptions.WholeWord));
        Assert.Throws<SearchPatternException>(() => Ids("Quart(", options: SearchOptions.Regex));
    }

    // ---- Titles first, in the panel ----

    /// <summary>
    /// The panel's rule (<see cref="ClipQuery.TitleMatchesOnly"/>, the owner's choice of 2026-12-07): when the search's words
    /// are in the title of some card, only the cards whose titles match are listed, newest first and each marked as found by
    /// its title, also for two letters that texts hold too; once no title matches, the cards found by their text come back,
    /// unmarked. Without the rule (bclip, and the default) both are listed together and nothing is marked.
    /// </summary>
    [Fact]
    public async Task TitlesOnly_ListsTheTitledCardsAlone()
    {
        var quarterly = await AddAsync("BC-TEST alpha text", TestData.Now);
        var quiet = await AddAsync("BC-TEST quiet text", TestData.Now.AddMinutes(1));
        var quarter = await AddAsync("BC-TEST gamma", TestData.Now.AddMinutes(2));
        var report = await AddAsync("BC-TEST quarterly report", TestData.Now.AddMinutes(3));
        store.SetTitle(quarterly.Id, new CardTitle("Quarterly numbers", TitlePlace.Start, false));
        store.SetTitle(quarter.Id, new CardTitle("Quarter end", TitlePlace.End, false));

        // Two letters, in both titles and in two texts besides: the titled cards alone, each marked.
        var found = TitlesFirst("qu");
        Assert.Equal([quarter.Id, quarterly.Id], found.Select(entry => entry.Id));
        Assert.All(found, entry => Assert.True(entry.FoundByTitle));

        // Without the rule: everything that holds them, the titled cards unmarked although found by their title.
        Assert.Equal([report.Id, quarter.Id, quiet.Id, quarterly.Id], Ids("qu"));
        Assert.All(store.Query(new ClipQuery { SearchText = "qu" }), entry => Assert.False(entry.FoundByTitle));

        // A long word: the titled card alone, not the text that holds the same word.
        Assert.Equal([quarterly.Id], TitlesFirst("quarterly").Select(entry => entry.Id));
        Assert.Equal([report.Id, quarterly.Id], Ids("quarterly"));

        // No title holds the word: the cards found by their text, unmarked.
        var byText = TitlesFirst("text");
        Assert.Equal([quiet.Id, quarterly.Id], byText.Select(entry => entry.Id));
        Assert.All(byText, entry => Assert.False(entry.FoundByTitle));

        // Words split between a title and a text still find nothing, by either way.
        Assert.Empty(TitlesFirst("quarterly alpha"));

        // A title taken away no longer takes the list over.
        store.SetTitle(quarter.Id, null);
        store.SetTitle(quarterly.Id, null);
        Assert.Equal([report.Id, quiet.Id], TitlesFirst("qu").Select(entry => entry.Id));
    }

    /// <summary>
    /// Only a title of the query's own slice counts: a title in another tab, in hidden rows, outside the groups shown, or of a
    /// card last used before the time asked for does not take the list over, and the slice's cards found by their text are
    /// listed instead.
    /// </summary>
    [Fact]
    public async Task TitlesOnly_TheSliceDecides()
    {
        var site = await AddAsync("https://example.com/bc-test", TestData.Now);
        var plan = await AddAsync("BC-TEST work plan", TestData.Now.AddMinutes(1));
        store.SetTitle(site.Id, new CardTitle("Work site", TitlePlace.Start, false));
        Assert.Equal(ClipKind.Link, site.Kind);

        // All and the Links tab hold the titled link: it alone. The Text tab holds no title: its text found by its text.
        Assert.Equal([site.Id], TitlesFirst("work").Select(entry => entry.Id));
        Assert.Equal([site.Id], TitlesFirst("work", ClipFilter.Links).Select(entry => entry.Id));
        var inText = Assert.Single(TitlesFirst("work", ClipFilter.Text));
        Assert.Equal(plan.Id, inText.Id);
        Assert.False(inText.FoundByTitle);

        // The Links tab hidden with its rows: the hidden card's title counts no more.
        Assert.Equal([plan.Id], Search("work", new ClipQuery { HiddenRows = [ClipFilter.Links] }).Select(entry => entry.Id));

        // A group view: only its cards' titles count, and a group of the titled card lists it alone.
        var plans = store.CreateGroup("Plans", "\uE8EC", TestData.Now);
        Assert.True(store.AddToGroup(plan.Id, plans.Id, TestData.Now));
        Assert.Equal([plan.Id], Search("work", new ClipQuery { GroupIds = [plans.Id] }).Select(entry => entry.Id));
        Assert.True(store.AddToGroup(site.Id, plans.Id, TestData.Now));
        Assert.Equal([site.Id], Search("work", new ClipQuery { GroupIds = [plans.Id] }).Select(entry => entry.Id));

        // A time asked for: the link was last used before it.
        var since = Search("work", new ClipQuery { UsedSince = TestData.Now.AddSeconds(30) });
        Assert.Equal([plan.Id], since.Select(entry => entry.Id));
        Assert.False(Assert.Single(since).FoundByTitle);
    }

    /// <summary>
    /// The titles are asked with the search box's toggles, so a title the toggles do not match leaves the list to the texts
    /// they do match: match case, whole word, a regular expression.
    /// </summary>
    [Fact]
    public async Task TitlesOnly_FollowTheToggles()
    {
        var titled = await AddAsync("BC-TEST alpha", TestData.Now);
        var report = await AddAsync("BC-TEST quarterly Quarter report", TestData.Now.AddMinutes(1));
        store.SetTitle(titled.Id, new CardTitle("Quarterly numbers", TitlePlace.Start, false));

        Assert.Equal([titled.Id], TitlesFirst("Quarterly", options: SearchOptions.MatchCase).Select(entry => entry.Id));
        Assert.Equal([report.Id], TitlesFirst("quarterly", options: SearchOptions.MatchCase).Select(entry => entry.Id));
        Assert.Equal([titled.Id], TitlesFirst("Quarterly", options: SearchOptions.WholeWord).Select(entry => entry.Id));
        Assert.Equal([report.Id], TitlesFirst("Quarter", options: SearchOptions.WholeWord).Select(entry => entry.Id));
        Assert.Equal([titled.Id], TitlesFirst("^Quart", options: SearchOptions.Regex).Select(entry => entry.Id));
        Assert.Equal([report.Id], TitlesFirst("report$", options: SearchOptions.Regex).Select(entry => entry.Id));
        Assert.Throws<SearchPatternException>(() => TitlesFirst("Quart(", options: SearchOptions.Regex));
    }

    /// <summary>Without a search there is nothing to find by a title: the rule lists the whole slice, unmarked.</summary>
    [Fact]
    public async Task TitlesOnly_WithoutASearch_ListsEverything()
    {
        var titled = await AddAsync("BC-TEST alpha", TestData.Now);
        var other = await AddAsync("BC-TEST beta", TestData.Now.AddMinutes(1));
        store.SetTitle(titled.Id, new CardTitle("Work", TitlePlace.Start, false));

        foreach (string? blank in new[] { null, string.Empty, "   " })
        {
            var all = TitlesFirst(blank);
            Assert.Equal([other.Id, titled.Id], all.Select(entry => entry.Id));
            Assert.All(all, entry => Assert.False(entry.FoundByTitle));
        }
    }

    /// <summary>
    /// A failure in the look at the titles keeps its own type, as a failure in the scan does (SQLite carries only a message
    /// back): a pattern that runs out of time on a title, and a cancelled search.
    /// </summary>
    [Fact]
    public async Task TitlesOnly_FailuresKeepTheirType()
    {
        var titled = await AddAsync("BC-TEST alpha", TestData.Now);
        store.SetTitle(titled.Id, new CardTitle(new string('a', 40) + "!", TitlePlace.Start, false));

        Assert.Throws<SearchTooSlowException>(() => TitlesFirst("(?=a)(a+)+b", options: SearchOptions.Regex));

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        Assert.Throws<OperationCanceledException>(() =>
            store.Query(new ClipQuery { SearchText = "aaa", TitleMatchesOnly = true }, cancelled.Token));
    }

    /// <summary>
    /// The history service saves a title through its worker and raises the card's update with the new entry, also when the
    /// title is taken away; a card that is gone answers null and raises nothing.
    /// </summary>
    [Fact]
    public async Task Service_SetTitleAsync_RaisesTheCardsUpdate()
    {
        var card = await AddAsync("BC-TEST a card", TestData.Now);
        events.Clear();

        var titled = await service.SetTitleAsync(card.Id, new CardTitle("Work", TitlePlace.SecondLine, false));
        Assert.Equal("Work", titled!.Title!.Text);
        var update = Assert.Single(events);
        Assert.Equal(ClipChangeKind.Updated, update.Kind);
        Assert.Equal("Work", update.Entry!.Title!.Text);

        events.Clear();
        Assert.Null((await service.SetTitleAsync(card.Id, null))!.Title);
        Assert.Null(Assert.Single(events).Entry!.Title);

        events.Clear();
        Assert.Null(await service.SetTitleAsync(card.Id + 1000, new CardTitle("Work", TitlePlace.Start, false)));
        Assert.Empty(events);
    }

    // ---- Settings ----

    /// <summary>
    /// Titles are bold by default, a new title starts at the start of the row and next to the app; a settings file from
    /// before reads so, the place is kept by its name and read leniently, and every choice persists.
    /// </summary>
    [Fact]
    public void Settings_DefaultAndPersist()
    {
        var defaults = new AppSettings();
        Assert.True(defaults.BoldCardTitles);
        Assert.Equal("Start", defaults.CardTitlePlace);
        Assert.Equal(TitlePlace.Start, defaults.CardTitlePlaceValue);
        Assert.False(defaults.CardTitleHidesSource);

        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"MaxItems\": 50 }");
        var settings = new SettingsStore(path);
        var loaded = settings.Load();
        Assert.True(loaded.BoldCardTitles);
        Assert.Equal(TitlePlace.Start, loaded.CardTitlePlaceValue);
        Assert.False(loaded.CardTitleHidesSource);

        settings.Update(s => s with { BoldCardTitles = false, CardTitlePlace = CardTitles.PlaceName(TitlePlace.SecondLine), CardTitleHidesSource = true });
        var text = File.ReadAllText(path);
        Assert.Contains("\"BoldCardTitles\": false", text);
        Assert.Contains("\"CardTitlePlace\": \"SecondLine\"", text);
        Assert.Contains("\"CardTitleHidesSource\": true", text);
        Assert.DoesNotContain("CardTitlePlaceValue", text);

        var reloaded = new SettingsStore(path).Load();
        Assert.False(reloaded.BoldCardTitles);
        Assert.Equal(TitlePlace.SecondLine, reloaded.CardTitlePlaceValue);
        Assert.True(reloaded.CardTitleHidesSource);

        Assert.Equal("End", new AppSettings { CardTitlePlace = " end " }.Normalize().CardTitlePlace);
        Assert.Equal("Start", new AppSettings { CardTitlePlace = "middle" }.Normalize().CardTitlePlace);
    }

    /// <summary>The ids a search lists, in the list's order.</summary>
    /// <param name="search">The search text.</param>
    /// <param name="filter">The tab.</param>
    /// <param name="options">The search toggles.</param>
    /// <returns>The ids.</returns>
    private long[] Ids(string search, ClipFilter filter = ClipFilter.All, SearchOptions options = SearchOptions.None) =>
        [.. store.Query(new ClipQuery { SearchText = search, Filter = filter, SearchOptions = options }).Select(entry => entry.Id)];

    /// <summary>A search the way the panel asks it: the cards found by their title alone while any title matches.</summary>
    /// <param name="search">The search text (<see langword="null"/> or blank: no search).</param>
    /// <param name="filter">The tab.</param>
    /// <param name="options">The search toggles.</param>
    /// <returns>The entries, in the list's order.</returns>
    /// <exception cref="SearchPatternException">The toggles ask for a regular expression that does not parse.</exception>
    /// <exception cref="SearchTooSlowException">The regular expression ran out of time on a title or a text.</exception>
    private IReadOnlyList<ClipEntry> TitlesFirst(string? search, ClipFilter filter = ClipFilter.All, SearchOptions options = SearchOptions.None) =>
        Search(search, new ClipQuery { Filter = filter, SearchOptions = options });

    /// <summary>A search the way the panel asks it, over the slice a query describes (its groups, time or hidden rows).</summary>
    /// <param name="search">The search text.</param>
    /// <param name="slice">The query whose slice is searched; its search and the rule are set here.</param>
    /// <returns>The entries, in the list's order.</returns>
    /// <exception cref="SearchPatternException">The toggles ask for a regular expression that does not parse.</exception>
    /// <exception cref="SearchTooSlowException">The regular expression ran out of time on a title or a text.</exception>
    private IReadOnlyList<ClipEntry> Search(string? search, ClipQuery slice) =>
        store.Query(slice with { SearchText = search, TitleMatchesOnly = true }, TestContext.Current.CancellationToken);

    /// <summary>Stores a live copy of a text through the history service.</summary>
    /// <param name="text">The text.</param>
    /// <param name="at">When it was copied.</param>
    /// <returns>The stored entry.</returns>
    private async Task<ClipEntry> AddAsync(string text, DateTimeOffset at) => (await service.AddAsync(TestData.Text(text, at)))!;

    /// <summary>An edit of a text, saved at <see cref="EditTime"/>, as the panel's editor sends it.</summary>
    /// <param name="id">The edited card.</param>
    /// <param name="text">The edited text.</param>
    /// <param name="asCopy">Save as copy.</param>
    /// <returns>The request.</returns>
    private static ClipEditRequest Edit(long id, string text, bool asCopy = false) =>
        new(new ClipCapture
        {
            Formats = ClipEdits.TextFormats(text),
            CapturedAtUtc = EditTime,
            Origin = ClipOrigin.Edited,
            Source = TestData.Notepad,
        }, id, asCopy);

    /// <summary>Some pieces of a row, picked at random from a pool (repeats allowed, as a row may repeat a word).</summary>
    /// <param name="random">The seeded generator.</param>
    /// <param name="pool">The pieces to pick from.</param>
    /// <param name="count">How many.</param>
    /// <returns>The pieces.</returns>
    private static string[] Pick(Random random, string[] pool, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => pool[random.Next(pool.Length)])];

    /// <summary>A row without its direction controls: the embedding, the isolates and the marks UiText adds after signs.</summary>
    /// <param name="text">The row.</param>
    /// <returns>Its visible text.</returns>
    private static string WithoutFormatting(string text)
    {
        var visible = new StringBuilder(text.Length);
        foreach (char ch in text)
        {
            if (ch is not (Rle or Pdf or Fsi or Pdi or '\u200E' or '\u200F'))
            {
                visible.Append(ch);
            }
        }

        return visible.ToString();
    }
}
