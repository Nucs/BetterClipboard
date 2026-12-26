using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for the SQLite store: schema, dedupe/merge semantics, import suppression, search, filters,
/// ordering and retention — the guarantees that make history "not forget".
/// </summary>
public sealed class ClipStoreTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();
    private readonly ClipStore store;

    /// <summary>Creates a fresh store per test.</summary>
    public ClipStoreTests()
    {
        store = new ClipStore(temp.DatabasePath);
        store.Initialize();
    }

    /// <summary>Deletes the temp database.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>Initialization is idempotent and survives reopening (persistence across restarts).</summary>
    [Fact]
    public void Initialize_IsIdempotentAndPersistent()
    {
        Add(TestData.Text("persist me"));
        store.Initialize();
        var reopened = new ClipStore(temp.DatabasePath);
        reopened.Initialize();
        Assert.Equal("persist me", reopened.Query(new ClipQuery()).Single().Preview);
    }

    /// <summary>A live copy of existing content bumps it instead of duplicating, and replaces its formats.</summary>
    [Fact]
    public void Upsert_LiveDuplicate_BumpsAndReplacesFormats()
    {
        var first = Add(TestData.Text("same", TestData.Now.AddMinutes(-10)))!;
        Add(TestData.Text("other", TestData.Now.AddMinutes(-5)));
        var again = store.Upsert(TestData.Rich("same", "<b>same</b>"), ContentClassifier.Classify(TestData.Rich("same", "<b>same</b>"))!, null, bumpIfExists: true)!;

        Assert.False(again.IsNew);
        Assert.True(again.Changed);
        Assert.Equal(first.Entry.Id, again.Entry.Id);
        Assert.Equal(2, again.Entry.UseCount);
        Assert.Equal(ClipKind.RichText, again.Entry.Kind);
        Assert.Equal([ClipFormatNames.UnicodeText, ClipFormatNames.Html], store.GetFormats(first.Entry.Id).Select(f => f.Name));
        Assert.Equal(2, store.GetStats().Count);
    }

    /// <summary>Imports never reorder existing entries, but can add a pin.</summary>
    [Fact]
    public void Upsert_ImportOfExisting_OnlyAddsPin()
    {
        var live = Add(TestData.Text("pinned in win+v", TestData.Now))!;
        var import = TestData.Text("pinned in win+v", TestData.Now.AddDays(-3), ClipOrigin.WindowsHistory, pin: true);
        var result = store.Upsert(import, ContentClassifier.Classify(import)!, null, bumpIfExists: false)!;

        Assert.False(result.IsNew);
        Assert.True(result.Changed);
        Assert.True(result.Entry.IsPinned);
        Assert.Equal(live.Entry.LastUsedUtc, result.Entry.LastUsedUtc);
        Assert.Equal(1, result.Entry.UseCount);

        var noop = store.Upsert(import, ContentClassifier.Classify(import)!, null, bumpIfExists: false)!;
        Assert.False(noop.Changed);
    }

    /// <summary>Deleted content is tombstoned: re-import is suppressed, but an explicit new copy restores it.</summary>
    [Fact]
    public void Delete_TombstonesAgainstImportOnly()
    {
        var entry = Add(TestData.Text("secret"))!.Entry;
        Assert.True(store.Delete(entry.Id, TestData.Now));
        Assert.Empty(store.GetFormats(entry.Id));

        var import = TestData.Text("secret", TestData.Now.AddMinutes(1), ClipOrigin.WindowsHistory);
        Assert.Null(store.Upsert(import, ContentClassifier.Classify(import)!, null, bumpIfExists: false));

        Assert.NotNull(Add(TestData.Text("secret", TestData.Now.AddMinutes(2))));
        Assert.NotNull(store.Upsert(import, ContentClassifier.Classify(import)!, null, bumpIfExists: false));
    }

    /// <summary>"Clear" keeps pins and suppresses imports of anything copied before the clear.</summary>
    [Fact]
    public void ClearUnpinned_KeepsPinsAndSuppressesOlderImports()
    {
        var pinned = Add(TestData.Text("keep", pin: true))!.Entry;
        Add(TestData.Text("drop"));
        Assert.Equal(1, store.ClearUnpinned(TestData.Now.AddMinutes(1)));
        Assert.Equal(pinned.Id, store.Query(new ClipQuery()).Single().Id);

        var older = TestData.Text("old import", TestData.Now, ClipOrigin.WindowsHistory);
        Assert.Null(store.Upsert(older, ContentClassifier.Classify(older)!, null, bumpIfExists: false));
        var newer = TestData.Text("new import", TestData.Now.AddMinutes(2), ClipOrigin.WindowsHistory);
        Assert.NotNull(store.Upsert(newer, ContentClassifier.Classify(newer)!, null, bumpIfExists: false));
    }

    /// <summary>Pinned entries sort first by default; otherwise pure recency.</summary>
    [Fact]
    public void Query_OrdersPinnedFirstThenRecency()
    {
        var old = Add(TestData.Text("old", TestData.Now.AddHours(-2)))!.Entry;
        Add(TestData.Text("new", TestData.Now));
        store.SetPinned(old.Id, true, TestData.Now);

        Assert.Equal(["old", "new"], store.Query(new ClipQuery()).Select(e => e.Preview));
        Assert.Equal(["new", "old"], store.Query(new ClipQuery { PinnedFirst = false }).Select(e => e.Preview));
    }

    /// <summary>
    /// On a page the store orders pins first, the row the panel selects (<see cref="Presentation.PanelNavigation.ArmedRow{T}"/>)
    /// is the newest copy, right below the pins — also when a pin was pasted after every copy (it then heads the pins), and
    /// for a search that matches pins and copies. In plain recency order it is the top row, whatever that is — also while
    /// the setting already asks for pins first but the page is still in recency order.
    /// </summary>
    [Fact]
    public void ArmedRow_OfAPinnedFirstPage_IsTheNewestCopy_BelowThePins()
    {
        var pinOld = Add(TestData.Text("BC-TEST pin old note", TestData.Now.AddDays(-30)))!.Entry;
        var pinPasted = Add(TestData.Text("BC-TEST pin pasted note", TestData.Now.AddDays(-20)))!.Entry;
        Add(TestData.Text("BC-TEST older copy note", TestData.Now.AddMinutes(-10)));
        var newest = Add(TestData.Text("BC-TEST newest copy note", TestData.Now.AddMinutes(-1)))!.Entry;
        Add(TestData.Text("BC-TEST copy without the word", TestData.Now.AddMinutes(-5)));
        store.SetPinned(pinOld.Id, true, TestData.Now);
        store.SetPinned(pinPasted.Id, true, TestData.Now);
        store.Touch(pinPasted.Id, TestData.Now); // pasted just now: the most recently used item of all

        static int Armed(IReadOnlyList<ClipEntry> page, bool pinnedFirst) =>
            Presentation.PanelNavigation.ArmedRow(page, static entry => entry.IsPinned, pinnedFirst);

        var cancellation = TestContext.Current.CancellationToken;
        var page = store.Query(new ClipQuery(), cancellation);
        Assert.Equal([pinPasted.Id, pinOld.Id], page.Take(2).Select(e => e.Id));
        Assert.Equal(newest.Id, page[Armed(page, pinnedFirst: true)].Id);

        var search = store.Query(new ClipQuery { SearchText = "note" }, cancellation);
        Assert.Equal(4, search.Count);
        Assert.Equal(newest.Id, search[Armed(search, pinnedFirst: true)].Id);

        var recency = store.Query(new ClipQuery { PinnedFirst = false }, cancellation);
        Assert.Equal(0, Armed(recency, pinnedFirst: false));
        Assert.Equal(pinPasted.Id, recency[0].Id);

        // The same page right after the setting was turned on (the panel keeps a list until its next load): its pins are
        // not on top, so it starts on its top row as well, never under a pin of the old order.
        Assert.Equal(0, Armed(recency, pinnedFirst: true));

        var pins = store.Query(new ClipQuery { Filter = ClipFilter.Pinned }, cancellation);
        Assert.Equal(0, Armed(pins, pinnedFirst: true));
    }

    /// <summary>The trigram index gives substring search, case-insensitively, across languages.</summary>
    [Fact]
    public void Query_SearchIsSubstringAndCaseInsensitive()
    {
        Add(TestData.Text("The Windows Clipboard forgets", TestData.Now.AddMinutes(-3)));
        Add(TestData.Text("שלום עולם מהלוח", TestData.Now.AddMinutes(-2)));
        Add(TestData.Text("unrelated", TestData.Now.AddMinutes(-1)));

        Assert.Equal("The Windows Clipboard forgets", store.Query(new ClipQuery { SearchText = "BOARD" }).Single().Preview);
        Assert.Equal("שלום עולם מהלוח", store.Query(new ClipQuery { SearchText = "עולם" }).Single().Preview);
        Assert.Single(store.Query(new ClipQuery { SearchText = "windows forg" }));
        Assert.Empty(store.Query(new ClipQuery { SearchText = "windows nothing" }));
    }

    /// <summary>Terms shorter than a trigram fall back to LIKE, with wildcards matched literally.</summary>
    [Fact]
    public void Query_ShortTermsAndWildcardsAreLiteral()
    {
        Add(TestData.Text("50% off", TestData.Now.AddMinutes(-2)));
        Add(TestData.Text("500 items", TestData.Now.AddMinutes(-1)));

        Assert.Equal("50% off", store.Query(new ClipQuery { SearchText = "0%" }).Single().Preview);
        Assert.Equal(2, store.Query(new ClipQuery { SearchText = "50" }).Count);
    }

    /// <summary>What was copied, what is typed, and whether it is found, for <see cref="Query_ShortTerms_IgnoreCaseInEveryScript"/>.</summary>
    public static TheoryData<string, string, bool> ShortTerms => new()
    {
        { "BC-TEST ЯК 7", "як", true },
        { "BC-TEST як 7", "ЯК", true },
        { "BC-TEST Як 7", "яК", true },
        { "BC-TEST Öl", "ö", true },
        { "BC-TEST öl", "ÖL", true },
        { "BC-TEST CAFÉ", "é", true },
        { "BC-TEST café", "FÉ", true },
        { "BC-TEST ΣΑΣ", "σ", true },
        { "BC-TEST Ñu", "ñu 5", false },
        { "BC-TEST Ñu 5", "ñu 5", true },
        { "BC-TEST ЯК 7", "ян", false },
        { "BC-TEST Яблоко", "test як", false },
        { "BC-TEST Яблоко як", "test ЯК", true },
        { "BC-TEST 100% Ö_l", "% ö_", true },
        { "BC-TEST 100% Öxl", "ö_", false },

        // What worked before: ASCII in either case, scripts without case, a single emoji, and no accent folded away.
        { "BC-TEST AB", "ab", true },
        { "BC-TEST של", "של", true },
        { "BC-TEST 中文", "中文", true },
        { "BC-TEST 😀", "😀", true },
        { "BC-TEST cafe", "é", false },
    };

    /// <summary>
    /// One and two letters are found in either case in every script, as three and more are: SQLite's LIKE, which finds the
    /// short ones, knows the case of ASCII letters only, so "як" did not find "ЯК" nor "ö" an "Öl".
    /// </summary>
    /// <param name="stored">What was copied.</param>
    /// <param name="search">What is typed.</param>
    /// <param name="found">Whether it is found.</param>
    [Theory]
    [MemberData(nameof(ShortTerms))]
    public void Query_ShortTerms_IgnoreCaseInEveryScript(string stored, string search, bool found)
    {
        Add(TestData.Text("BC-TEST something else", TestData.Now.AddMinutes(-1)));
        Add(TestData.Text(stored));

        Assert.Equal(found ? [stored] : [], store.Query(new ClipQuery { SearchText = search }, cancellationToken: TestContext.Current.CancellationToken).Select(e => e.Preview));

        // Match case still tells the two apart.
        Assert.Equal(found && stored.Split(' ').Length > 1 && search.Split(' ').All(word => stored.Contains(word, StringComparison.Ordinal)),
            store.Query(new ClipQuery { SearchText = search, SearchOptions = SearchOptions.MatchCase }, cancellationToken: TestContext.Current.CancellationToken).Count > 0);
    }

    /// <summary>A short word in another script keeps the list's order, pages and filters, and finds titled cards by their title.</summary>
    [Fact]
    public void Query_ShortTermsInOtherScripts_KeepOrderPagesAndTitles()
    {
        for (int i = 0; i < 5; i++)
        {
            Add(TestData.Text($"BC-TEST {(i % 2 == 0 ? "ЯК" : "як")} {i}", TestData.Now.AddMinutes(i)));
        }

        Add(TestData.Files(@"C:\BC-TEST\ЯК.txt"));
        var page = store.Query(new ClipQuery { SearchText = "яК", Filter = ClipFilter.Text, Offset = 1, Limit = 3 }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(["BC-TEST як 3", "BC-TEST ЯК 2", "BC-TEST як 1"], page.Select(e => e.Preview));

        long titled = Add(TestData.Text("BC-TEST nothing of it here", TestData.Now.AddHours(1)))!.Entry.Id;
        store.SetTitle(titled, new CardTitle("Мой ЯК", TitlePlace.Start, HidesSource: false));
        Assert.Equal([titled], store.Query(new ClipQuery { SearchText = "як", TitleMatchesOnly = true }, cancellationToken: TestContext.Current.CancellationToken).Select(e => e.Id));
        Assert.Equal(7, store.Query(new ClipQuery { SearchText = "як" }, cancellationToken: TestContext.Current.CancellationToken).Count);
    }

    /// <summary>FTS operators typed by the user are literal text, never syntax errors.</summary>
    [Fact]
    public void Query_FtsOperatorsAreLiteral()
    {
        Add(TestData.Text("say \"NEAR\" AND mean it"));
        Assert.Single(store.Query(new ClipQuery { SearchText = "\"NEAR\"" }));
        Assert.Empty(store.Query(new ClipQuery { SearchText = "OR* -x:y" }));
    }

    /// <summary>Filter tabs select the right kinds.</summary>
    [Fact]
    public void Query_FiltersByKind()
    {
        Add(TestData.Text("text"));
        Add(TestData.Text("https://example.com"));
        Add(TestData.Text("#ffffff"));
        Add(TestData.Files(@"C:\a.txt"));
        Add(TestData.Image(3));

        Assert.Equal(2, store.Query(new ClipQuery { Filter = ClipFilter.Text }).Count);
        Assert.Single(store.Query(new ClipQuery { Filter = ClipFilter.Links }));
        Assert.Single(store.Query(new ClipQuery { Filter = ClipFilter.Files }));
        Assert.Single(store.Query(new ClipQuery { Filter = ClipFilter.Images }));
        Assert.Empty(store.Query(new ClipQuery { Filter = ClipFilter.Pinned }));
    }

    /// <summary>File-list clips are searchable by path.</summary>
    [Fact]
    public void Query_FindsFilesByPath()
    {
        Add(TestData.Files(@"C:\Reports\quarterly.xlsx"));
        Assert.Single(store.Query(new ClipQuery { SearchText = "quarterly" }));
    }

    /// <summary>Paging returns disjoint, ordered pages.</summary>
    [Fact]
    public void Query_Pages()
    {
        for (int i = 0; i < 10; i++)
        {
            Add(TestData.Text($"item {i}", TestData.Now.AddMinutes(i)));
        }

        var first = store.Query(new ClipQuery { Limit = 4 });
        var second = store.Query(new ClipQuery { Limit = 4, Offset = 4 });
        Assert.Equal(["item 9", "item 8", "item 7", "item 6"], first.Select(e => e.Preview));
        Assert.Equal("item 5", second[0].Preview);
    }

    /// <summary>Retention by count keeps the most recently used unpinned entries and all pins.</summary>
    [Fact]
    public void Prune_ByCount()
    {
        var pin = Add(TestData.Text("pin", TestData.Now.AddDays(-100), pin: true))!.Entry;
        for (int i = 0; i < 5; i++)
        {
            Add(TestData.Text($"n{i}", TestData.Now.AddMinutes(i)));
        }

        Assert.Equal(3, store.Prune(new RetentionPolicy(2, null, 0), TestData.Now));
        var remaining = store.Query(new ClipQuery()).Select(e => e.Preview).ToList();
        Assert.Equal(["pin", "n4", "n3"], remaining);
        Assert.True(store.GetEntry(pin.Id)!.IsPinned);
    }

    /// <summary>Retention by age drops stale unpinned entries only.</summary>
    [Fact]
    public void Prune_ByAge()
    {
        Add(TestData.Text("ancient", TestData.Now.AddDays(-40)));
        Add(TestData.Text("ancient pin", TestData.Now.AddDays(-40), pin: true));
        Add(TestData.Text("fresh", TestData.Now.AddDays(-1)));

        Assert.Equal(1, store.Prune(new RetentionPolicy(0, TimeSpan.FromDays(30), 0), TestData.Now));
        Assert.Equal(["ancient pin", "fresh"], store.Query(new ClipQuery()).Select(e => e.Preview));
    }

    /// <summary>Retention by total size drops the least recently used entries first.</summary>
    [Fact]
    public void Prune_BySize()
    {
        Add(new ClipCapture { Formats = TestData.Image(1, 1000).Formats, CapturedAtUtc = TestData.Now.AddMinutes(-5), Source = TestData.Notepad });
        Add(new ClipCapture { Formats = TestData.Image(2, 1000).Formats, CapturedAtUtc = TestData.Now, Source = TestData.Notepad });

        Assert.Equal(1, store.Prune(new RetentionPolicy(0, null, 1500), TestData.Now));
        var survivor = store.Query(new ClipQuery()).Single();
        Assert.Equal(ContentHasher.ForImage(Enumerable.Repeat((byte)2, 1000).ToArray()), survivor.ContentHash);
    }

    /// <summary>Touch moves an entry to the top and counts the use; it never moves recency backwards.</summary>
    [Fact]
    public void Touch_BumpsRecency()
    {
        var a = Add(TestData.Text("a", TestData.Now.AddMinutes(-5)))!.Entry;
        Add(TestData.Text("b", TestData.Now));
        store.Touch(a.Id, TestData.Now.AddMinutes(1));
        var top = store.Query(new ClipQuery()).First();
        Assert.Equal(a.Id, top.Id);
        Assert.Equal(2, top.UseCount);
    }

    /// <summary>
    /// Several entries used at once move to the top together and keep the order they had, whatever order they were chosen in;
    /// each counts one use, one that is gone or named twice changes nothing.
    /// </summary>
    [Fact]
    public void TouchOfSeveral_KeepsTheirOrder()
    {
        long[] ids = [.. "abcde".Select((name, index) => Add(TestData.Text(name.ToString(), TestData.Now.AddMinutes(index)))!.Entry.Id)];
        var now = TestData.Now.AddMinutes(10);

        Assert.Equal([ids[0], ids[2], ids[3]], store.Touch([ids[3], ids[0], 9_999, ids[2], ids[0]], now));

        var list = store.Query(new ClipQuery());
        Assert.Equal("dcaeb", string.Concat(list.Select(entry => entry.Preview)));
        Assert.Equal([2, 2, 2, 1, 1], list.Select(entry => entry.UseCount));
        Assert.Equal(now, list[0].LastUsedUtc);
        Assert.Empty(store.Touch([9_999], now));
        Assert.Empty(store.Touch([], now));
    }

    /// <summary>
    /// Entries of one and the same moment keep the order of their ids, as the list has them, and pinned ones their place among
    /// the pins.
    /// </summary>
    [Fact]
    public void TouchOfSeveral_KeepsTiesAndPins()
    {
        long[] ids = [.. "abcd".Select(name => Add(TestData.Text(name.ToString(), TestData.Now))!.Entry.Id)];
        store.SetPinned(ids[0], true, TestData.Now);
        store.SetPinned(ids[3], true, TestData.Now);
        Assert.Equal("dacb", string.Concat(store.Query(new ClipQuery()).Select(entry => entry.Preview)));

        store.Touch(ids, TestData.Now.AddMinutes(1));

        Assert.Equal("dacb", string.Concat(store.Query(new ClipQuery()).Select(entry => entry.Preview)));
        Assert.Equal("dcba", string.Concat(store.Query(new ClipQuery { PinnedFirst = false }).Select(entry => entry.Preview)));
    }

    /// <summary>
    /// No other entry ends up among them, not even one recorded in the same millisecond, pinned or not; an entry whose time
    /// lies ahead (the clock was set back) keeps it and pulls nobody along.
    /// </summary>
    [Fact]
    public void TouchOfSeveral_LeavesNoOtherEntryAmongThem()
    {
        long[] ids = [.. "abc".Select((name, index) => Add(TestData.Text(name.ToString(), TestData.Now.AddMinutes(index)))!.Entry.Id)];
        var now = TestData.Now.AddMinutes(10);
        store.SetPinned(Add(TestData.Text("p", now))!.Entry.Id, true, now);
        Add(TestData.Text("x", now.AddMilliseconds(-1)));
        store.Touch(ids, now);
        Assert.Equal("cbapx", string.Concat(store.Query(new ClipQuery { PinnedFirst = false }).Select(entry => entry.Preview)));

        Add(TestData.Text("f", now.AddHours(1)));
        store.Touch([ids[0], ids[1]], now.AddMinutes(1));
        var list = store.Query(new ClipQuery { PinnedFirst = false });
        Assert.Equal("fbacpx", string.Concat(list.Select(entry => entry.Preview)));
        Assert.Equal(now.AddMinutes(1), list[1].LastUsedUtc);
    }

    /// <summary>Thumbnails and image dimensions are stored and the preview carries the size.</summary>
    [Fact]
    public void Upsert_StoresImageAnalysis()
    {
        var capture = TestData.Image(9);
        var result = store.Upsert(capture, ContentClassifier.Classify(capture)!, new ImageAnalysis(1920, 1080, [1, 2, 3]), bumpIfExists: true)!;
        Assert.True(result.Entry.HasThumbnail);
        Assert.Equal("Image · 1920 × 1080", result.Entry.Preview);
        Assert.Equal([1, 2, 3], store.GetThumbnail(result.Entry.Id));
    }

    /// <summary>Stats count entries, pins and payload bytes.</summary>
    [Fact]
    public void Stats_Aggregate()
    {
        Add(TestData.Text("ab", pin: true));
        Add(TestData.Text("cd"));
        var stats = store.GetStats();
        Assert.Equal(2, stats.Count);
        Assert.Equal(1, stats.PinnedCount);
        Assert.Equal(12, stats.TotalBytes); // 2 × ("xx" + NUL) × 2 bytes
    }

    /// <summary>A database from a newer schema is refused rather than corrupted.</summary>
    [Fact]
    public void Initialize_RefusesNewerSchema()
    {
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={temp.DatabasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99;";
            command.ExecuteNonQuery();
        }

        Assert.Throws<InvalidOperationException>(() => new ClipStore(temp.DatabasePath).Initialize());
    }

    /// <summary>
    /// v0.1.0's made-up "Windows clipboard history" source is cleared from imported rows exactly once;
    /// a live copy that really came from an app with that name keeps it.
    /// </summary>
    [Fact]
    public void Initialize_ClearsLegacyImportSourceOnce()
    {
        var legacy = new SourceAppInfo("Windows", null, "Windows clipboard history");
        var imported = Add(TestData.Text("imported", origin: ClipOrigin.WindowsHistory, source: legacy))!.Entry;
        var pinned = Add(TestData.Text("pinned import", origin: ClipOrigin.WindowsPinned, pin: true, source: legacy))!.Entry;
        var live = Add(TestData.Text("live", source: new SourceAppInfo("x", @"C:\x.exe", "Windows clipboard history")))!.Entry;

        // The fix-up already ran when the fixture created this database; forget that to replay an old file.
        ExecuteRaw("DELETE FROM meta WHERE key = 'fixup.import_source.v1';");
        new ClipStore(temp.DatabasePath).Initialize();
        Assert.Null(store.GetEntry(imported.Id)!.SourceAppName);
        Assert.Null(store.GetEntry(pinned.Id)!.SourceAppName);
        Assert.Equal("Windows clipboard history", store.GetEntry(live.Id)!.SourceAppName);

        // Once applied it never runs again (a later row keeps whatever it was given).
        var later = Add(TestData.Text("later import", origin: ClipOrigin.WindowsHistory, source: legacy))!.Entry;
        new ClipStore(temp.DatabasePath).Initialize();
        Assert.Equal("Windows clipboard history", store.GetEntry(later.Id)!.SourceAppName);
    }

    /// <summary>
    /// The whitespace-only copies earlier builds kept are deleted exactly once (CLAUDE.md §2.3): plain and formatted ones go;
    /// a pinned one, a grouped one, one carrying a picture, one whose text was cut at the search cap, a "Formatted content"
    /// row without text, and text with something visible in it stay.
    /// </summary>
    [Fact]
    public void Initialize_DeletesWhitespaceOnlyCopiesOnce()
    {
        var space = Add(TestData.Text(" ", TestData.Now.AddMinutes(-9)))!.Entry;
        var blankLines = Add(TestData.Text("\r\n\t\r\n", TestData.Now.AddMinutes(-8)))!.Entry;
        var formatted = Add(TestData.Rich("\u00A0", "<p>&nbsp;</p>"))!.Entry;
        var pinned = Add(TestData.Text("\t", TestData.Now.AddMinutes(-7)))!.Entry;
        store.SetPinned(pinned.Id, true, TestData.Now);
        var grouped = Add(TestData.Text("  ", TestData.Now.AddMinutes(-6)))!.Entry;
        var group = store.CreateGroup("Keep", GroupIconCatalog.Default.Glyph, TestData.Now);
        store.AddToGroup(grouped.Id, group.Id, TestData.Now);
        var picture = Add(new ClipCapture
        {
            Formats =
            [
                new ClipFormatData(ClipFormatNames.UnicodeText, UnicodeTextCodec.Encode("\r\n")),
                new ClipFormatData(ClipFormatNames.Png, [7, 7, 7, 7]),
            ],
            CapturedAtUtc = TestData.Now.AddMinutes(-5),
            Source = TestData.Notepad,
        })!.Entry;
        var cut = Add(TestData.Text(new string(' ', ContentClassifier.SearchMaxChars) + "x", TestData.Now.AddMinutes(-4)))!.Entry;
        var richOnly = Add(new ClipCapture
        {
            Formats = [new ClipFormatData(ClipFormatNames.Html, System.Text.Encoding.UTF8.GetBytes("<p>table</p>"))],
            CapturedAtUtc = TestData.Now.AddMinutes(-3),
            Source = TestData.Notepad,
        })!.Entry;
        var visible = Add(TestData.Text(" a ", TestData.Now.AddMinutes(-2)))!.Entry;

        // The fix-up already ran when the fixture created this (then empty) database; forget that to replay an old file.
        ExecuteRaw("DELETE FROM meta WHERE key = 'fixup.whitespace_only.v1';");
        new ClipStore(temp.DatabasePath).Initialize();
        Assert.Null(store.GetEntry(space.Id));
        Assert.Null(store.GetEntry(blankLines.Id));
        Assert.Null(store.GetEntry(formatted.Id));
        Assert.Empty(store.GetFormats(space.Id));
        foreach (var kept in new[] { pinned, grouped, picture, cut, richOnly, visible })
        {
            Assert.NotNull(store.GetEntry(kept.Id));
        }

        // Once applied it never runs again: a blank row written afterwards (only a store-level write can make one now)
        // stays.
        var later = Add(TestData.Text(" ", TestData.Now))!.Entry;
        new ClipStore(temp.DatabasePath).Initialize();
        Assert.NotNull(store.GetEntry(later.Id));
    }

    /// <summary>The grep scan returns search text newest first, per filter, skipping text-less images.</summary>
    [Fact]
    public void GetSearchTexts_NewestFirstPerFilter()
    {
        Add(TestData.Text("older", TestData.Now.AddMinutes(-2)));
        Add(TestData.Files(@"C:\f.txt"));
        Add(TestData.Image(9));
        Add(TestData.Text("newer", TestData.Now.AddMinutes(-1)));

        Assert.Equal(["C:\\f.txt", "newer", "older"], store.GetSearchTexts(ClipFilter.All, 10).Select(t => t.Text));
        Assert.Equal(["newer", "older"], store.GetSearchTexts(ClipFilter.Text, 10).Select(t => t.Text));
        Assert.Single(store.GetSearchTexts(ClipFilter.All, 1));
    }

    /// <summary>UsedSince keeps only entries used at or after the instant.</summary>
    [Fact]
    public void Query_UsedSince()
    {
        Add(TestData.Text("two hours ago", TestData.Now.AddHours(-2)));
        Add(TestData.Text("just now", TestData.Now));
        Assert.Equal("just now", store.Query(new ClipQuery { UsedSince = TestData.Now.AddHours(-1) }).Single().Preview);
        Assert.Equal(2, store.Query(new ClipQuery { UsedSince = TestData.Now.AddHours(-2) }).Count);
    }

    /// <summary>
    /// The ShareX tab shows both ways ShareX content arrives — screenshots from its folders and copies whose
    /// source app is ShareX.exe (path, any case, or just the name when the path was unavailable) — and
    /// nothing else, not even an app whose name merely ends in "ShareX".
    /// </summary>
    [Fact]
    public void Query_ShareXFilter_MatchesOriginOrSourceApp()
    {
        Add(TestData.ShareXShot(1, TestData.Now.AddMinutes(-4)));
        Add(TestData.Text("copied from ShareX", TestData.Now.AddMinutes(-3), source: TestData.ShareX));
        Add(TestData.Text("elevated ShareX", TestData.Now.AddMinutes(-2), source: new SourceAppInfo("ShareX", null, "ShareX")));
        Add(TestData.Text("upper case path", TestData.Now.AddMinutes(-1), source: new SourceAppInfo("sharex", @"D:\Tools\SHAREX.EXE", "Portable")));
        Add(TestData.Text("look-alike", TestData.Now, source: new SourceAppInfo("NotShareX", @"C:\Tools\NotShareX.exe", "NotShareX")));
        Add(TestData.Text("notepad", TestData.Now));

        var shareX = store.Query(new ClipQuery { Filter = ClipFilter.ShareX, PinnedFirst = false });
        Assert.Equal(["upper case path", "elevated ShareX", "copied from ShareX", ContentClassifier.DescribeImage(null, null)], shareX.Select(e => e.Preview));
        Assert.Equal(ClipOrigin.ShareX, shareX[^1].Origin);
        Assert.Equal(6, store.Query(new ClipQuery()).Count);
    }

    /// <summary>
    /// A ShareX screenshot bumps an existing duplicate like a live copy (the clipboard copy ShareX made a
    /// moment earlier), but never lifts a tombstone and never survives a clear — unlike a live copy.
    /// </summary>
    [Fact]
    public void Upsert_ShareXShot_BumpsButRespectsTombstonesAndClears()
    {
        var copied = Add(TestData.Image(7))!.Entry;
        var shot = TestData.ShareXShot(7, TestData.Now.AddSeconds(1));
        var merged = store.Upsert(shot, ContentClassifier.Classify(shot)!, null, bumpIfExists: true)!;
        Assert.Equal(copied.Id, merged.Entry.Id);
        Assert.Equal(2, merged.Entry.UseCount);
        Assert.Equal(TestData.Now.AddSeconds(1), merged.Entry.LastUsedUtc);

        Assert.True(store.Delete(copied.Id, TestData.Now.AddMinutes(1)));
        var again = TestData.ShareXShot(7, TestData.Now.AddMinutes(2));
        Assert.Null(store.Upsert(again, ContentClassifier.Classify(again)!, null, bumpIfExists: true));

        store.ClearUnpinned(TestData.Now.AddMinutes(10));
        var beforeClear = TestData.ShareXShot(8, TestData.Now.AddMinutes(9));
        Assert.Null(store.Upsert(beforeClear, ContentClassifier.Classify(beforeClear)!, null, bumpIfExists: true));
        var afterClear = TestData.ShareXShot(8, TestData.Now.AddMinutes(11));
        Assert.NotNull(store.Upsert(afterClear, ContentClassifier.Classify(afterClear)!, null, bumpIfExists: true));
    }

    /// <summary>
    /// Integration state round-trips, persists, and is namespaced: a caller cannot overwrite the store's own
    /// keys (here <c>last_clear_utc</c>, which drives import suppression) or use arbitrary names.
    /// </summary>
    [Fact]
    public void StateValues_RoundTripPersistAndAreNamespaced()
    {
        Assert.Null(store.GetStateValue("sharex.last_seen_utc"));
        store.SetStateValue("sharex.last_seen_utc", "2026-09-25T12:00:00.0000000Z");
        Assert.Equal("2026-09-25T12:00:00.0000000Z", store.GetStateValue("sharex.last_seen_utc"));
        store.SetStateValue("sharex.last_seen_utc", string.Empty);
        Assert.Equal(string.Empty, store.GetStateValue("sharex.last_seen_utc"));

        store.SetStateValue("sharex.last_seen_utc", "kept");
        var reopened = new ClipStore(temp.DatabasePath);
        reopened.Initialize();
        Assert.Equal("kept", reopened.GetStateValue("sharex.last_seen_utc"));

        store.SetStateValue("last_clear_utc", long.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var import = TestData.Text("still importable", TestData.Now, ClipOrigin.WindowsHistory);
        Assert.NotNull(store.Upsert(import, ContentClassifier.Classify(import)!, null, bumpIfExists: false));

        Assert.Throws<ArgumentException>(() => store.SetStateValue(" ", "x"));
        Assert.Throws<ArgumentException>(() => store.SetStateValue("with space", "x"));
        Assert.Throws<ArgumentException>(() => store.GetStateValue("semi;colon"));
        Assert.Throws<ArgumentException>(() => store.SetStateValue(new string('a', 65), "x"));
        Assert.Throws<ArgumentNullException>(() => store.SetStateValue("sharex.x", null!));
    }

    /// <summary>Runs SQL directly against the (plaintext test) database.</summary>
    /// <param name="sql">Statement.</param>
    private void ExecuteRaw(string sql)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={temp.DatabasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>Classifies and stores a capture as a live copy (or import, per its origin).</summary>
    /// <param name="capture">The capture.</param>
    /// <returns>The upsert result.</returns>
    private UpsertResult? Add(ClipCapture capture) =>
        store.Upsert(capture, ContentClassifier.Classify(capture)!, null, bumpIfExists: capture.Origin == ClipOrigin.Captured);
}
