using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Search;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// FUZZ through the store (CLAUDE.md §2.78): the history's and the prompt archive's queries find what the trigram index
/// cannot, order the page by how well each row matched (both of the owner's orders), carry each row's quality, keep the
/// query's slice, and agree across pages.
/// </summary>
public sealed class FuzzyStoreTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();
    private readonly ClipStore store;

    /// <summary>Creates a fresh store per test.</summary>
    public FuzzyStoreTests()
    {
        store = new ClipStore(temp.DatabasePath);
        store.Initialize();
    }

    /// <summary>Deletes the temp database.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// Accents, a British spelling, a camel-hump abbreviation and a joined word are found with their qualities, where the
    /// classic search (the trigram index) finds nothing.
    /// </summary>
    [Fact]
    public void Query_FindsWhatTheIndexCannot()
    {
        long munich = Add("BC-TEST Grüße aus München", TimeSpan.FromMinutes(-5));
        long colour = Add("BC-TEST colour palette", TimeSpan.FromMinutes(-4));
        long user = Add("BC-TEST GetUserById(id)", TimeSpan.FromMinutes(-3));
        long foo = Add("BC-TEST foo_bar baz", TimeSpan.FromMinutes(-2));
        Add("BC-TEST unrelated words", TimeSpan.FromMinutes(-1));

        Assert.Empty(store.Query(new ClipQuery { SearchText = "munchen" }, TestContext.Current.CancellationToken));
        Assert.Empty(store.Query(new ClipQuery { SearchText = "color" }, TestContext.Current.CancellationToken));

        const string Munich = "BC-TEST Grüße aus München";
        AssertSingle(munich, FuzzyExpect.Text("munchen", Munich, FuzzyMatcher.WholeWordQuality), Fuzzy("munchen"));
        AssertSingle(munich, FuzzyExpect.Text("grusse", Munich, FuzzyMatcher.WholeWordQuality), Fuzzy("grusse"));
        AssertSingle(colour, FuzzyExpect.Of(FuzzyMatcher.OneTypoQuality, "color", "BC-TEST colour palette", "colour"), Fuzzy("color"));
        AssertSingle(user, FuzzyExpect.Of(FuzzyMatcher.HumpsQuality, "gubi", "BC-TEST GetUserById(id)", "GetUserById"), Fuzzy("gubi"));
        AssertSingle(foo, FuzzyExpect.Of(FuzzyMatcher.JoinedQuality, "foobar", "BC-TEST foo_bar baz", "foo_bar"), Fuzzy("foobar"));
    }

    /// <summary>
    /// Best matches first: found as typed, then close spellings; within each part the pinned first (when asked), then the
    /// better step of quality (the card closest in length to the search: here the shortest, although the oldest), then the
    /// newest.
    /// </summary>
    [Fact]
    public void Query_BestMatchesFirst_ThenPins_ThenNewest()
    {
        long exactShortOldest = Add("BC-TEST invoice", TimeSpan.FromMinutes(-200));
        long exactOld = Add("BC-TEST invoice March", TimeSpan.FromMinutes(-60));
        long prefixNew = Add("BC-TEST invoices April", TimeSpan.FromMinutes(-10));
        long typoNew = Add("BC-TEST invoce sent", TimeSpan.FromMinutes(-1));
        long typoPinned = Add("BC-TEST invoce pinned", TimeSpan.FromMinutes(-100));
        Add("BC-TEST nothing here", TimeSpan.Zero);
        store.SetPinned(typoPinned, true, TestData.Now);

        Assert.Equal([exactShortOldest, prefixNew, exactOld, typoPinned, typoNew], Ids(Fuzzy("invoice", pinnedFirst: true)));
        Assert.Equal([exactShortOldest, prefixNew, exactOld, typoNew, typoPinned], Ids(Fuzzy("invoice", pinnedFirst: false)));

        var qualities = Fuzzy("invoice").ToDictionary(e => e.Id, e => e.SearchQuality);
        Assert.Equal(FuzzyExpect.Text("invoice", "BC-TEST invoice", FuzzyMatcher.WholeWordQuality), qualities[exactShortOldest]);
        Assert.Equal(FuzzyExpect.Text("invoice", "BC-TEST invoice March", FuzzyMatcher.WholeWordQuality), qualities[exactOld]);
        Assert.Equal(FuzzyExpect.Of(FuzzyMatcher.WordStartQuality, "invoice", "BC-TEST invoices April", "invoices"), qualities[prefixNew]);
        Assert.Equal(FuzzyExpect.Of(FuzzyMatcher.OneTypoQuality, "invoice", "BC-TEST invoce sent", "invoce"), qualities[typoNew]);
    }

    /// <summary>
    /// One score from both (FUZZ's ↑): a close spelling from today comes before an exact hit from last month, never before an
    /// exact hit from today; the parts' order keeps every exact hit first.
    /// </summary>
    [Fact]
    public void Query_OneScoreFromBoth()
    {
        long exactLastMonth = Add("BC-TEST invoice old", TimeSpan.FromDays(-30));
        long typoNow = Add("BC-TEST invoce new", TimeSpan.FromHours(-1));
        long exactToday = Add("BC-TEST invoice today", TimeSpan.FromHours(-2));

        Assert.Equal([exactToday, typoNow, exactLastMonth], Ids(Fuzzy("invoice", blend: true)));
        Assert.Equal([exactToday, exactLastMonth, typoNow], Ids(Fuzzy("invoice")));
    }

    /// <summary>
    /// A card is found by its title too, and a card retitled between two queries of the same search is matched again (the
    /// remembered quality belongs to its old title).
    /// </summary>
    [Fact]
    public void Query_FindsByTitle_AndSeesARetitledCard()
    {
        long zebra = Add("BC-TEST zebra", TimeSpan.FromMinutes(-1));
        long invoice = Add("BC-TEST invoice", TimeSpan.FromMinutes(-2));
        Assert.Equal([invoice], Ids(Fuzzy("invoce")));

        store.SetTitle(zebra, new CardTitle("Invoice for ACME", TitlePlace.Start, HidesSource: false));
        var found = Fuzzy("invoce");
        Assert.Equal([zebra, invoice], Ids(found));
        Assert.Equal(
            [
                FuzzyExpect.Of(FuzzyMatcher.OneTypoQuality, "invoce", "Invoice for ACME", "Invoice"),
                FuzzyExpect.Of(FuzzyMatcher.OneTypoQuality, "invoce", "BC-TEST invoice", "invoice"),
            ],
            found.Select(e => e.SearchQuality));

        store.SetTitle(zebra, null);
        Assert.Equal([invoice], Ids(Fuzzy("invoce")));
    }

    /// <summary>
    /// The panel's rule under FUZZ (<see cref="ClipQuery.TitleMatchesOnly"/>, CLAUDE.md §2.73): while a title matches, only
    /// the cards whose titles match are listed, weighed and ranked by their titles alone and marked as found by their title;
    /// once no title matches, the cards found by their text come back, unmarked. The two kinds of query keep their qualities
    /// apart in either order: the history's memo of a search never holds a title's quality for a card whose text matched
    /// better, nor the other way round.
    /// </summary>
    [Fact]
    public void Query_TitlesOnly_RanksByTheTitleAlone()
    {
        // Its text matches as typed, its long title only by a close spelling.
        long both = Add("BC-TEST invoce", TimeSpan.FromMinutes(-1));
        long untitled = Add("BC-TEST invoice", TimeSpan.FromMinutes(-2));
        // Its text matches nothing, its short title by a close spelling closer in length.
        long titled = Add("BC-TEST zebra", TimeSpan.FromMinutes(-3));
        store.SetTitle(both, new CardTitle("Invoices due and overdue soon", TitlePlace.Start, HidesSource: false));
        store.SetTitle(titled, new CardTitle("Invoice", TitlePlace.Start, HidesSource: false));

        var matcher = SearchMatcher.Create("invoce", SearchOptions.Fuzzy)!;
        double bothText = matcher.Quality("BC-TEST invoce");
        double bothTitle = matcher.Quality("Invoices due and overdue soon");
        double titledTitle = matcher.Quality("Invoice");
        Assert.True(bothText > titledTitle && titledTitle > bothTitle && bothTitle > 0);

        // Titles first, then the whole history, then titles first again: each sees its own qualities.
        for (int round = 0; round < 2; round++)
        {
            var byTitle = store.Query(FuzzyQuery("invoce") with { TitleMatchesOnly = true }, TestContext.Current.CancellationToken);
            Assert.Equal([titled, both], Ids(byTitle));
            Assert.Equal([titledTitle, bothTitle], byTitle.Select(e => e.SearchQuality));
            Assert.All(byTitle, e => Assert.True(e.FoundByTitle));

            if (round == 0)
            {
                var everything = Fuzzy("invoce");
                Assert.Equal(both, everything[0].Id);
                Assert.Equal(new[] { both, titled, untitled }.Order(), Ids(everything).Order());
                Assert.Equal(bothText, everything[0].SearchQuality);
                Assert.All(everything, e => Assert.False(e.FoundByTitle));
            }
        }

        // No title holds the word: the card found by its text, unmarked, weighed as always.
        var byText = Assert.Single(store.Query(FuzzyQuery("zebra") with { TitleMatchesOnly = true }, TestContext.Current.CancellationToken));
        Assert.Equal(titled, byText.Id);
        Assert.False(byText.FoundByTitle);
        Assert.Equal(SearchMatcher.Create("zebra", SearchOptions.Fuzzy)!.Quality("BC-TEST zebra"), byText.SearchQuality);

        // A cancelled search stops in the look at the titles, as a cancellation (SQLite carries only a message back).
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            store.Query(FuzzyQuery("invoce") with { TitleMatchesOnly = true }, cancelled.Token));
    }

    /// <summary>The pages of one search, read with the same ranking moment, add up to the whole list in the same order.</summary>
    [Fact]
    public void Query_PagesAgree()
    {
        for (int i = 0; i < 12; i++)
        {
            Add((i % 3) switch { 0 => $"BC-TEST invoice {i}", 1 => $"BC-TEST invoce {i}", _ => $"BC-TEST other {i}" }, TimeSpan.FromMinutes(-i));
        }

        var whole = Ids(Fuzzy("invoice"));
        Assert.Equal(8, whole.Length);
        var paged = new List<long>();
        for (int offset = 0; offset < 12; offset += 3)
        {
            paged.AddRange(store.Query(FuzzyQuery("invoice") with { Offset = offset, Limit = 3 }, TestContext.Current.CancellationToken).Select(e => e.Id));
        }

        Assert.Equal(whole, paged);
    }

    /// <summary>
    /// The query's slice still applies (tab, groups), whole word ("W") still applies at every level, and the largest-first
    /// order of the command line is kept.
    /// </summary>
    [Fact]
    public void Query_KeepsTheSlice_WholeWord_AndLargestFirst()
    {
        long file = Add("BC-TEST log file", TimeSpan.FromMinutes(-3));
        long login = Add("BC-TEST login form with a much longer text", TimeSpan.FromMinutes(-2));
        long snake = Add("BC-TEST my_log entry", TimeSpan.FromMinutes(-1));

        Assert.Equal([snake, login, file], Ids(Fuzzy("log")).OrderByDescending(id => id).ToArray());
        Assert.Equal([file], Ids(store.Query(FuzzyQuery("log") with { SearchOptions = SearchOptions.Fuzzy | SearchOptions.WholeWord }, TestContext.Current.CancellationToken)));
        Assert.Empty(store.Query(FuzzyQuery("log") with { Filter = ClipFilter.Images }, TestContext.Current.CancellationToken));

        var group = store.CreateGroup("Work", Presentation.GroupIconCatalog.All[0].Glyph, TestData.Now);
        store.AddToGroup(login, group.Id, TestData.Now);
        Assert.Equal([login], Ids(store.Query(FuzzyQuery("log") with { GroupIds = [group.Id] }, TestContext.Current.CancellationToken)));

        Assert.Equal(login, store.Query(FuzzyQuery("log") with { LargestFirst = true }, TestContext.Current.CancellationToken)[0].Id);

        // A query without FUZZ afterwards, on a pooled connection, is unaffected by FUZZ's functions.
        Assert.Equal(3, store.Query(new ClipQuery(), TestContext.Current.CancellationToken).Count);
    }

    /// <summary>A cancelled FUZZ scan comes back as a cancellation, not as SQLite's generic error.</summary>
    [Fact]
    public void Query_Cancelled_KeepsItsType()
    {
        Add("BC-TEST invoice", TimeSpan.Zero);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => store.Query(FuzzyQuery("invoice"), cancelled.Token));
    }

    /// <summary>
    /// The prompt archive: each text once, ordered best match first (by its newest send), with its quality; every send
    /// (the command line's <c>--all</c>) in the same order.
    /// </summary>
    [Fact]
    public void QueryPrompts_RanksAndCarriesTheQuality()
    {
        store.IngestPrompts(Batch(
            Claude("BC-TEST fix the invoice export", TestData.Now.AddMinutes(-60), "k1"),
            Claude("BC-TEST fix the invoce typo", TestData.Now.AddMinutes(-1), "k2"),
            Claude("BC-TEST fix the invoice export", TestData.Now.AddMinutes(-30), "k3"),
            Claude("BC-TEST unrelated", TestData.Now, "k4")), long.MaxValue, writeCheckpoint: true, TestData.Now);

        var query = new PromptQuery { SearchText = "invoice", SearchOptions = SearchOptions.Fuzzy, RankedAt = TestData.Now };
        var distinct = store.QueryPrompts(query, includeText: false, CancellationToken.None);
        Assert.Equal(["BC-TEST fix the invoice export", "BC-TEST fix the invoce typo"], distinct.Select(p => p.Preview));
        Assert.Equal(
            [
                FuzzyExpect.Text("invoice", "BC-TEST fix the invoice export", FuzzyMatcher.WholeWordQuality),
                FuzzyExpect.Of(FuzzyMatcher.OneTypoQuality, "invoice", "BC-TEST fix the invoce typo", "invoce"),
            ],
            distinct.Select(p => p.SearchQuality));
        Assert.Equal(2, distinct[0].Sends);

        var every = store.QueryPrompts(query with { Distinct = false }, includeText: false, CancellationToken.None);
        Assert.Equal(
            ["BC-TEST fix the invoice export", "BC-TEST fix the invoice export", "BC-TEST fix the invoce typo"],
            every.Select(p => p.Preview));

        // Without FUZZ the archive keeps its order and carries no quality.
        var plain = store.QueryPrompts(query with { SearchOptions = SearchOptions.None }, includeText: false, CancellationToken.None);
        Assert.Equal(["BC-TEST fix the invoice export"], plain.Select(p => p.Preview));
        Assert.Null(plain[0].SearchQuality);
    }

    /// <summary>
    /// The memo: a remembered quality is used while the stamp holds and computed again when it changes; keys from hashes are
    /// their first 16 hex digits; stamps tell a missing text from an empty one.
    /// </summary>
    [Fact]
    public void Memo_RemembersByStamp()
    {
        var memo = new FuzzyMemo("search");
        int computed = 0;
        Assert.Equal(0.5, memo.Get(1, 7, () => { computed++; return 0.5; }));
        Assert.Equal(0.5, memo.Get(1, 7, () => { computed++; return 0.9; }));
        Assert.Equal(1, computed);
        Assert.Equal(0.9, memo.Get(1, 8, () => { computed++; return 0.9; }));
        Assert.Equal(2, computed);
        Assert.Equal(0.9, memo.QualityOf(1));
        Assert.Null(memo.QualityOf(2));

        var hash = ContentHasher.ForText("BC-TEST");
        Assert.Equal(Convert.ToInt64(hash[..16], 16), FuzzyMemo.KeyOf(hash));
        Assert.Equal(FuzzyMemo.KeyOf("not a hex hash!"), FuzzyMemo.KeyOf("not a hex hash!"));
        Assert.NotEqual(FuzzyMemo.StampOf("a", null), FuzzyMemo.StampOf("a", string.Empty));
        Assert.NotEqual(FuzzyMemo.StampOf("a", "x"), FuzzyMemo.StampOf("a", "y"));
        Assert.Equal(FuzzyMemo.StampOf("a", "x"), FuzzyMemo.StampOf("a", "x"));
    }

    /// <summary>
    /// The toggle's two members: off by default, also for a settings file from before FUZZ; each of its states written by
    /// name and read back; normalizing keeps them (the panel, not the settings, turns ".*" off when both are on).
    /// </summary>
    [Fact]
    public void Settings_OffByDefault_AndPersist()
    {
        var defaults = new Settings.AppSettings();
        Assert.False(defaults.SearchFuzzy);
        Assert.False(defaults.SearchFuzzyBlend);

        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"SearchUseRegex\": true, \"MaxItems\": 50 }");
        var settings = new Settings.SettingsStore(path);
        var loaded = settings.Load();
        Assert.False(loaded.SearchFuzzy);
        Assert.False(loaded.SearchFuzzyBlend);
        Assert.True(loaded.SearchUseRegex);

        settings.Update(s => s with { SearchFuzzy = true, SearchFuzzyBlend = true, SearchUseRegex = false });
        var text = File.ReadAllText(path);
        Assert.Contains("\"SearchFuzzy\": true", text);
        Assert.Contains("\"SearchFuzzyBlend\": true", text);

        var reloaded = new Settings.SettingsStore(path).Load().Normalize();
        Assert.True(reloaded.SearchFuzzy);
        Assert.True(reloaded.SearchFuzzyBlend);
        Assert.False(reloaded.SearchUseRegex);

        var both = new Settings.AppSettings { SearchFuzzy = true, SearchUseRegex = true }.Normalize();
        Assert.True(both.SearchFuzzy);
        Assert.True(both.SearchUseRegex);
    }

    /// <summary>Stores a live text copy at <see cref="TestData.Now"/> plus <paramref name="offset"/>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="offset">Offset from <see cref="TestData.Now"/> (negative = older).</param>
    /// <returns>The entry id.</returns>
    private long Add(string text, TimeSpan offset)
    {
        var capture = TestData.Text(text, TestData.Now + offset);
        return store.Upsert(capture, ContentClassifier.Classify(capture)!, null, bumpIfExists: true)!.Entry.Id;
    }

    /// <summary>A FUZZ query ranked at <see cref="TestData.Now"/>.</summary>
    /// <param name="search">The search.</param>
    /// <param name="blend">FUZZ's ↑ (one score from both).</param>
    /// <param name="pinnedFirst">Pinned entries first within each part.</param>
    /// <returns>The query.</returns>
    private static ClipQuery FuzzyQuery(string search, bool blend = false, bool pinnedFirst = true) => new()
    {
        SearchText = search,
        SearchOptions = SearchOptions.Fuzzy | (blend ? SearchOptions.FuzzyBlend : SearchOptions.None),
        PinnedFirst = pinnedFirst,
        RankedAt = TestData.Now,
    };

    /// <summary>Runs a FUZZ query over the whole history.</summary>
    /// <param name="search">The search.</param>
    /// <param name="blend">FUZZ's ↑.</param>
    /// <param name="pinnedFirst">Pinned entries first within each part.</param>
    /// <returns>The entries in the query's order.</returns>
    private IReadOnlyList<ClipEntry> Fuzzy(string search, bool blend = false, bool pinnedFirst = true) =>
        store.Query(FuzzyQuery(search, blend, pinnedFirst));

    /// <summary>Asserts that a search found exactly one entry, with a quality.</summary>
    /// <param name="id">The entry expected.</param>
    /// <param name="quality">Its quality.</param>
    /// <param name="found">What the search found.</param>
    private static void AssertSingle(long id, double quality, IReadOnlyList<ClipEntry> found)
    {
        var entry = Assert.Single(found);
        Assert.Equal(id, entry.Id);
        Assert.Equal(quality, entry.SearchQuality);
    }

    /// <summary>The entries' ids, in order.</summary>
    /// <param name="entries">Entries.</param>
    /// <returns>Their ids.</returns>
    private static long[] Ids(IReadOnlyList<ClipEntry> entries) => entries.Select(e => e.Id).ToArray();

    /// <summary>A batch of Claude Code prompts from one file.</summary>
    /// <param name="prompts">The prompts.</param>
    /// <returns>The batch.</returns>
    private static PromptBatch Batch(params AgentPrompt[] prompts) => new()
    {
        Agent = PromptAgent.ClaudeCode,
        Kind = PromptSourceKind.ClaudeHistory,
        FileKey = "claude",
        Path = "BC-TEST",
        Checkpoint = new TailCheckpoint { Offset = 1, Length = 1 },
        Prompts = prompts,
    };

    /// <summary>A Claude Code prompt.</summary>
    /// <param name="text">Text.</param>
    /// <param name="at">Send time.</param>
    /// <param name="key">Key.</param>
    /// <returns>The prompt.</returns>
    private static AgentPrompt Claude(string text, DateTimeOffset at, string key) =>
        new(PromptSourceKind.ClaudeHistory, key, "s-1", null, at, text);
}
