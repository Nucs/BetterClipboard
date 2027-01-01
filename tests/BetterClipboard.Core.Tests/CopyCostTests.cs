using BetterClipboard.Core.Content;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Storage;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// What one copy costs does not grow with the history: every step that runs after a copy - storing it, the limits, the list
/// of the tab the panel was left on, its footer - looks at about as many pages of the database with ten times the entries.
/// And what those steps find that way is what a plain look at every entry finds.
/// </summary>
/// <remarks>
/// Counted in pages SQLite asks for, not in time: the same on every machine. With an age limit, a copy into 100,000 entries
/// read all of them, over 2 s each time; with the panel left on the Text tab 0.7 s (2026-12-23).
/// </remarks>
public sealed class CopyCostTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp stores.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>Everything that runs after a copy, for every limit, tab, order and hidden tab: with ten times the entries, about the same pages.</summary>
    [Fact]
    public void WhatRunsAfterACopy_DoesNotGrowWithTheHistory()
    {
        const int few = 400, many = 4_000;
        using var small = new Meter(Path.Combine(temp.Path, "small.db"), few);
        using var large = new Meter(Path.Combine(temp.Path, "large.db"), many);
        var tooMuch = new List<string>();
        foreach (var (what, step, hidden) in Steps())
        {
            // Once before: the schema is read at a connection's first statement.
            small.Pages(step);
            large.Pages(step);
            long before = small.Pages(step), after = large.Pages(step);

            // Room for a tree that is one level deeper here and there, and for the one count that goes page by page
            // (300 entries to a page). Reading the entries would be a page each, and more with their texts. Only the hidden
            // rows cost what there is of them: each is looked up in the groups, whose entries are never hidden.
            long rows = hidden.Length == 0 ? 0 : large.HiddenRows(hidden) - small.HiddenRows(hidden);
            if (after > before + 60 + (2 * rows))
            {
                tooMuch.Add($"{what}: {before} pages with {few:N0} entries, {after} with {many:N0}");
            }
        }

        Assert.True(tooMuch.Count == 0, string.Join(Environment.NewLine, tooMuch));
    }

    /// <summary>The steps, by name. The limits are set and nothing is due, as after nearly every copy.</summary>
    /// <returns>The steps, and for the ones that count hidden rows the hidden tabs.</returns>
    private static IEnumerable<(string What, Action<ClipStore> Step, ClipFilter[] Hidden)> Steps()
    {
        var never = TimeSpan.FromDays(9_000);
        yield return ("a new text", store => Store(store, TestData.Text($"BC-TEST {Guid.NewGuid()}", TestData.Now.AddDays(1))), []);
        yield return ("the same text again", store => Store(store, TestData.Text("BC-TEST again", TestData.Now.AddDays(1))), []);

        // Not after a copy, but after every paste of several cards, while the user goes on working.
        yield return ("several entries used", store => Assert.Equal(20, store.Touch([.. Enumerable.Range(1, 20).Select(id => (long)id)], TestData.Now.AddDays(1)).Count), []);
        foreach (var (what, policy) in new (string, RetentionPolicy)[]
        {
            ("no limit", new(0, null, 0)),
            ("the default budget", new(0, null, 16L << 30)),
            ("an age limit", new(0, never, 0)),
            ("an item limit", new(1_000_000, null, 0)),
            ("all limits", new(1_000_000, never, 16L << 30)),
        })
        {
            yield return (what, store => Assert.Equal(0, store.PruneAndMeasure(policy, TestData.Now).Removed), []);
        }

        foreach (var filter in Enum.GetValues<ClipFilter>())
        {
            foreach (bool pinnedFirst in (bool[])[true, false])
            {
                // A tab that is hidden is not shown either.
                foreach (var hidden in ((ClipFilter[][])[[], [ClipFilter.Snipping], [ClipFilter.ShareX, ClipFilter.Files]]).Where(tabs => !tabs.Contains(filter)))
                {
                    yield return ($"the list {filter}, pins {(pinnedFirst ? "first" : "among the rest")}, hidden: {string.Join('+', hidden)}",
                        store => store.Query(new ClipQuery { Filter = filter, PinnedFirst = pinnedFirst, HiddenRows = hidden, Limit = 20 }), []);
                }
            }
        }

        foreach (var hidden in (ClipFilter[][])[[], [ClipFilter.Snipping], [ClipFilter.ShareX, ClipFilter.Files, ClipFilter.Images, ClipFilter.Pinned]])
        {
            yield return ($"the footer, hidden: {string.Join('+', hidden)}", store => store.GetStats(hidden, withBytes: false), hidden);
        }

        // Not after a copy, but at every start, and whatever they look for is not there: entries nobody decided on yet, and
        // titles whose place nobody decided about (one entry in twenty has a title).
        yield return ("a start", store => store.Initialize(), []);
        yield return ("the titles at a start", store => Assert.Equal(0, store.SortTitlePlaces(TitlePlace.Start)), []);
    }

    /// <summary>
    /// Every list is right however it is found: any tab, any set of hidden tabs, a group, a time, pins first or among the
    /// rest, any page of it - compared with a plain look at every entry. Also while the indexes are missing (a drive without
    /// room), and with the ones of a development build.
    /// </summary>
    [Fact]
    public void EveryList_IsWhatAPlainLookFinds()
    {
        var store = NewStore(temp.DatabasePath);
        var random = new Random(20261223);
        long[] groups = [store.CreateGroup("BC-TEST one", GroupIconCatalog.All[0].Glyph, TestData.Now).Id, store.CreateGroup("BC-TEST two", GroupIconCatalog.All[1].Glyph, TestData.Now).Id];
        for (int i = 0; i < 260; i++)
        {
            // Few different times, so that many entries share one and only their ids put them in order.
            long id = Store(store, AnyCapture(random, i, TestData.Now.AddMinutes(random.Next(90)))).Id;
            if (random.Next(7) == 0)
            {
                store.SetPinned(id, true, TestData.Now);
            }

            if (random.Next(6) == 0)
            {
                store.AddToGroup(id, groups[random.Next(2)], TestData.Now);
            }
        }

        AssertLists(120);
        Raw(string.Concat(ClipStore.CountIndexes.Select(index => $"DROP INDEX {index.Name};"))
            + "CREATE INDEX ix_clips_tabs ON clips (kind, origin, is_pinned, path_count, run_last_utc, source_app_name, source_app_path);"
            + "CREATE INDEX ix_clips_apps ON clips (last_used_utc DESC) WHERE origin = 77;");
        AssertLists(60);
        store.Initialize();
        AssertLists(60);

        // The store's own again, and nothing of the others.
        using (var connection = new SqliteConnection($"Data Source={temp.DatabasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT name, sql FROM sqlite_master WHERE type = 'index' AND (name IN ('ix_clips_tabs', 'ix_clips_size', 'ix_clips_retention', 'ix_clips_files', 'ix_clips_apps', 'ix_clips_undecided', 'ix_clips_title_places')) ORDER BY name;";
            using var reader = command.ExecuteReader();
            var there = new List<string>();
            while (reader.Read())
            {
                there.Add(reader.GetString(1));
            }

            Assert.Equal(ClipStore.CountIndexes.OrderBy(index => index.Name, StringComparer.Ordinal).Select(index => $"CREATE INDEX {index.Name} ON clips {index.Definition}"), there);
        }

        void AssertLists(int rounds)
        {
            var all = Ids().Select(id => store.GetEntry(id)!).ToList();
            var tabs = Enum.GetValues<ClipFilter>();
            for (int round = 0; round < rounds; round++)
            {
                var query = new ClipQuery
                {
                    Filter = tabs[round % tabs.Length],
                    PinnedFirst = random.Next(2) == 0,
                    HiddenRows = random.Next(2) == 0 ? [] : [.. tabs.Where(_ => random.Next(5) == 0)],
                    GroupIds = random.Next(4) == 0 ? [.. groups.Where(_ => random.Next(2) == 0)] : [],
                    UsedSince = random.Next(4) == 0 ? TestData.Now.AddMinutes(random.Next(90)) : null,
                    Offset = random.Next(3) == 0 ? random.Next(60) : 0,
                    Limit = random.Next(1, 90),
                };
                var plain = all.Where(entry => store.IsInFilter(entry.Id, query.Filter))
                    .Where(entry => query.UsedSince is not { } since || entry.LastUsedUtc >= since)
                    .Where(entry => query.GroupIds.Count == 0 || entry.GroupIds.Intersect(query.GroupIds).Any())
                    .Where(entry => entry.IsGrouped || !query.HiddenRows.Any(tab => tab != ClipFilter.All && store.IsInFilter(entry.Id, tab)))
                    .OrderByDescending(entry => query.PinnedFirst && entry.IsPinned).ThenByDescending(entry => entry.LastUsedUtc).ThenByDescending(entry => entry.Id)
                    .Skip(query.Offset).Take(query.Limit)
                    .Select(entry => entry.Id);
                Assert.Equal(plain, store.Query(query, TestContext.Current.CancellationToken).Select(entry => entry.Id));
            }
        }
    }

    /// <summary>
    /// A start finds the indexes the last one made and leaves them alone: making them reads every entry, which a large
    /// history can take a second for. Only one that is missing, or defined differently, is made.
    /// </summary>
    [Fact]
    public void ASecondStart_MakesNoIndexAgain()
    {
        var store = NewStore(temp.DatabasePath);
        Store(store, TestData.Text("BC-TEST", TestData.Now));
        long made = Schema();
        store.Initialize();
        new ClipStore(temp.DatabasePath).Initialize();
        Assert.Equal(made, Schema());

        Raw("DROP INDEX ix_clips_files;");
        store.Initialize();
        long again = Schema();
        Assert.NotEqual(made, again);
        store.Initialize();
        Assert.Equal(again, Schema());

        // SQLite counts every change of the tables and indexes themselves.
        long Schema()
        {
            using var connection = new SqliteConnection($"Data Source={temp.DatabasePath};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA schema_version;";
            return (long)command.ExecuteScalar()!;
        }
    }

    /// <summary>
    /// The start that makes the indexes, once per history, fetches every entry from the drive a single time, however many
    /// indexes there are: five times, it held the first start after an update up for seconds on a slow machine (2026-12-23).
    /// The memory it takes for that is given back.
    /// </summary>
    [Fact]
    public void TheStartThatMakesTheIndexes_FetchesTheEntriesOnce()
    {
        const int entries = 3_000;
        using var large = new Meter(Path.Combine(temp.Path, "made.db"), entries);
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(temp.Path, "made.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = string.Concat(ClipStore.CountIndexes.Select(index => $"DROP INDEX {index.Name};"));
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        long fetched = large.Pages(store => store.Initialize(), onlyFetched: true);

        // A page for every entry (what it holds behind that is stepped over), and what a start reads and writes besides. With
        // SQLite's usual memory it was a page for every entry and every index: 16,700.
        Assert.InRange(fetched, entries, entries * 2);
        var (size, used) = large.PageMemory();
        Assert.Equal(-2_000, size);
        Assert.InRange(used, 0, 3 << 20);
        Assert.InRange(large.Pages(store => store.Initialize(), onlyFetched: true), 0, 300);
    }

    /// <summary>
    /// The panel's question after every copy leaves the sizes out, the one number that takes longer the more there is;
    /// Settings and <c>bclip status</c> ask for all of them.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ThePanelsQuestion_IsWithoutTheSizes()
    {
        var store = NewStore(temp.DatabasePath);
        long size = Store(store, TestData.Text("BC-TEST", TestData.Now)).SizeBytes;
        await using var service = new ClipHistoryService(store, null, () => new CaptureRules { Retention = RetentionPolicy.Unlimited });
        Assert.Equal((1, 0), ((await service.GetStatsAsync([ClipFilter.ShareX])).Count, (await service.GetStatsAsync([ClipFilter.ShareX])).TotalBytes));
        Assert.Equal((1, size), ((await service.GetStatsAsync()).Count, (await service.GetStatsAsync()).TotalBytes));
    }

    /// <summary>
    /// Every limit deletes what it should however it finds it, and what is measured afterwards is right: age, number and size,
    /// alone and together, with pins, groups, and entries whose clock started over, compared with a plain look at every entry.
    /// </summary>
    [Fact]
    public void EveryPrune_DeletesWhatAPlainLookWould()
    {
        var random = new Random(20261224);
        for (int round = 0; round < 40; round++)
        {
            var store = NewStore(Path.Combine(temp.Path, $"prune{round}.db"));
            long group = store.CreateGroup("BC-TEST", GroupIconCatalog.All[0].Glyph, TestData.Now).Id;
            long other = store.CreateGroup("BC-TEST other", GroupIconCatalog.All[1].Glyph, TestData.Now).Id;
            var clocks = new Dictionary<long, DateTimeOffset>();
            for (int i = 0; i < 45; i++)
            {
                var used = TestData.Now.AddDays(-random.Next(12));
                var entry = Store(store, TestData.Text($"BC-TEST {i} {new string('x', random.Next(400))}", used));
                clocks[entry.Id] = used;
                switch (random.Next(8))
                {
                    case 0:
                        store.SetPinned(entry.Id, true, TestData.Now);
                        break;
                    case 1:
                        store.AddToGroup(entry.Id, group, TestData.Now);
                        break;
                    case 3:
                        // Protected twice or three times, and still one entry.
                        store.SetPinned(entry.Id, random.Next(2) == 0, TestData.Now);
                        store.AddToGroup(entry.Id, group, TestData.Now);
                        store.AddToGroup(entry.Id, other, TestData.Now);
                        break;
                    case 2:
                        // Out of its last group again: old, and yet its clock starts now.
                        var left = TestData.Now.AddDays(-random.Next(12));
                        store.AddToGroup(entry.Id, group, left);
                        store.RemoveFromGroup(entry.Id, group, left);
                        clocks[entry.Id] = left > used ? left : used;
                        break;
                }
            }

            var entries = clocks.Keys.Select(id => store.GetEntry(id)!).ToList();
            var kept = entries.Where(entry => !entry.IsPinned && !entry.IsGrouped).OrderByDescending(entry => clocks[entry.Id]).ThenByDescending(entry => entry.Id).ToList();
            int free = kept.Count;
            var policy = new RetentionPolicy(
                random.Next(2) == 0 ? 0 : random.Next(1, 50),
                random.Next(2) == 0 ? null : TimeSpan.FromDays(random.Next(1, 13)),
                random.Next(3) == 0 ? 0 : random.Next(2_000, 40_000));
            if (policy.MaxAge is { } age)
            {
                kept = [.. kept.Where(entry => clocks[entry.Id] >= TestData.Now - age)];
            }

            kept = policy.MaxItems > 0 ? [.. kept.Take(policy.MaxItems)] : kept;
            int beforeSize = kept.Count;
            while (policy.MaxTotalBytes > 0 && kept.Sum(entry => entry.SizeBytes) > policy.MaxTotalBytes)
            {
                kept.RemoveAt(kept.Count - 1);
            }

            var result = store.PruneAndMeasure(policy, TestData.Now);
            var left2 = store.Query(new ClipQuery { Limit = 1_000 }, TestContext.Current.CancellationToken);
            Assert.Equal(entries.Where(entry => entry.IsPinned || entry.IsGrouped).Concat(kept).Select(entry => entry.Id).Order(), left2.Select(entry => entry.Id).Order());
            Assert.Equal((free - kept.Count, beforeSize - kept.Count), (result.Removed, result.RemovedForSize));
            Assert.Equal(policy.MaxTotalBytes > 0 ? kept.Sum(entry => entry.SizeBytes) : null, result.CountedBytes);
            var stats = store.GetRetentionStats();
            Assert.Equal((kept.Count, kept.Sum(entry => entry.SizeBytes)), (stats.CountedItems, stats.CountedBytes));
            Assert.Equal(kept.Count == 0 ? null : kept.Min(entry => clocks[entry.Id]), stats.OldestCountedUseUtc);
        }
    }

    /// <summary>
    /// A new history that does not wait for the drive at every write: these tests are about what is found, not about what
    /// survives a power cut.
    /// </summary>
    /// <param name="path">The database.</param>
    /// <returns>The store, initialized.</returns>
    private static ClipStore NewStore(string path)
    {
        var store = new ClipStore(path)
        {
            ConnectionOpened = connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA synchronous = OFF;";
                command.ExecuteNonQuery();
            },
        };
        store.Initialize();
        return store;
    }

    /// <summary>One of everything a tab lists: texts, links, paths, files, pictures, runs, and copies from every app with a tab.</summary>
    /// <param name="random">Decides what.</param>
    /// <param name="number">Makes its content its own.</param>
    /// <param name="at">When it came.</param>
    /// <returns>The capture.</returns>
    private static ClipCapture AnyCapture(Random random, int number, DateTimeOffset at)
    {
        // One without a path and one without a name: a history has both (an app that ran as administrator, a name nobody knew).
        SourceAppInfo[] apps = [new("ShareX", @"C:\BC-TEST\ShareX.exe", "BC-TEST"), new("SnippingTool", @"C:\BC-TEST\SnippingTool.exe", "Snipping Tool"), new("notepad++", @"C:\BC-TEST\notepad++.exe", null!), new("Everything", null, "Everything"), TestData.Notepad];
        ClipOrigin[] origins = [ClipOrigin.Captured, ClipOrigin.ShareX, ClipOrigin.WindowsScreenshot, ClipOrigin.Everything, ClipOrigin.PowerShell, ClipOrigin.Cmd, ClipOrigin.ClaudeCode, ClipOrigin.Codex, ClipOrigin.NotepadPlusPlusTab];
        var origin = random.Next(3) == 0 ? origins[random.Next(origins.Length)] : ClipOrigin.Captured;
        var source = apps[random.Next(3) == 0 ? random.Next(apps.Length) : ^1];
        return random.Next(6) switch
        {
            0 => RunMru.CreateCapture($"BC-TEST run {number}", at, observedRun: true),
            1 => new ClipCapture { Formats = TestData.Files($@"C:\BC-TEST\{number}.txt").Formats, CapturedAtUtc = at, Origin = origin, Source = source },
            2 => TestData.Text($@"C:\BC-TEST\path {number}.txt", at, origin, source: source),
            3 => TestData.Text($"https://example.com/BC-TEST/{number}", at, origin, source: source),
            4 => new ClipCapture { Formats = [new ClipFormatData(ClipFormatNames.Png, BitConverter.GetBytes(number + 1_000_000))], CapturedAtUtc = at, Origin = origin, Source = source },
            _ => TestData.Text($"BC-TEST {number}", at, origin, source: source),
        };
    }

    /// <summary>Stores a capture as a live copy.</summary>
    /// <param name="store">The store.</param>
    /// <param name="capture">The capture.</param>
    /// <returns>The entry.</returns>
    private static ClipEntry Store(ClipStore store, ClipCapture capture) =>
        store.Upsert(capture, ContentClassifier.Classify(capture)!, null, bumpIfExists: true)!.Entry;

    /// <summary>The ids of every entry, read from the table itself.</summary>
    /// <returns>The ids.</returns>
    private List<long> Ids()
    {
        using var connection = new SqliteConnection($"Data Source={temp.DatabasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM clips NOT INDEXED;";
        using var reader = command.ExecuteReader();
        var ids = new List<long>();
        while (reader.Read())
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    /// <summary>Runs SQL on the test's database.</summary>
    /// <param name="sql">The SQL.</param>
    private void Raw(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={temp.DatabasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>A history of a number of entries, and a count of the pages a step looks at.</summary>
    private sealed class Meter : IDisposable
    {
        private readonly ClipStore store;

        /// <summary>The connections a step used, with their count when they were opened.</summary>
        private readonly Dictionary<sqlite3, long> used = [];

        /// <summary>Whether only pages count that were not in memory yet.</summary>
        private bool onlyFetched;

        /// <summary>How much memory for pages the connection opened last has (SQLite's own notation: minus KiB).</summary>
        private long cacheSize;

        /// <summary>
        /// Makes the history: one entry in twenty of ShareX's, one of Snipping Tool's, one a path, one with a title, a fifth
        /// pictures. Each is as long as a page and more before the columns the tabs and limits look at, so whoever reads an
        /// entry pays for it.
        /// </summary>
        /// <param name="path">The database.</param>
        /// <param name="entries">How many.</param>
        public Meter(string path, int entries)
        {
            store = new ClipStore(path)
            {
                ConnectionOpened = connection =>
                {
                    using (var command = connection.CreateCommand())
                    {
                        command.CommandText = "PRAGMA cache_size;";
                        cacheSize = (long)command.ExecuteScalar()!;
                    }

                    used.TryAdd(connection.Handle!, Count(connection.Handle!));
                },
            };
            store.Initialize();
            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            using var transaction = connection.BeginTransaction();
            using var insert = connection.CreateCommand();
            insert.CommandText =
                """
                WITH RECURSIVE n(i) AS (SELECT 0 UNION ALL SELECT i + 1 FROM n WHERE i + 1 < $count)
                INSERT INTO clips (kind, preview, search_text, content_hash, created_utc, last_used_utc, size_bytes, is_pinned, origin, path_count, source_app_name, source_app_path, title, title_place, title_own_place)
                SELECT CASE WHEN i % 5 = 1 THEN $image ELSE $text END, 'BC-TEST ' || i || replace(hex(zeroblob(3000)), '00', 'x '), 'BC-TEST ' || i, 'h' || i, i, $now + i * 60000, 100 + i % 900,
                       i < 12, CASE WHEN i % 20 = 2 THEN $shareX ELSE 0 END, i % 20 = 4,
                       CASE WHEN i % 20 = 3 THEN 'Snipping Tool' ELSE 'BC-TEST' END, CASE WHEN i % 20 = 3 THEN 'C:\BC-TEST\SnippingTool.exe' ELSE 'C:\BC-TEST\app.exe' END,
                       CASE WHEN i % 20 = 5 THEN 'BC-TEST title' END, CASE WHEN i % 40 = 5 THEN 1 END, CASE WHEN i % 40 = 5 THEN 1 END
                FROM n;
                INSERT INTO clip_groups (clip_id, group_id, added_utc) SELECT id, $group, 0 FROM clips ORDER BY id LIMIT 15;
                """;
            insert.Parameters.AddWithValue("$group", CreateGroup(connection));
            insert.Parameters.AddWithValue("$count", entries);
            insert.Parameters.AddWithValue("$now", TestData.Now.AddDays(-3).ToUnixTimeMilliseconds());
            insert.Parameters.AddWithValue("$text", (int)ClipKind.Text);
            insert.Parameters.AddWithValue("$image", (int)ClipKind.Image);
            insert.Parameters.AddWithValue("$shareX", (int)ClipOrigin.ShareX);
            insert.ExecuteNonQuery();
            transaction.Commit();
        }

        /// <summary>How many rows are hidden with their tabs.</summary>
        /// <param name="tabs">The tabs.</param>
        /// <returns>The number.</returns>
        public long HiddenRows(ClipFilter[] tabs) => store.GetStats(tabs).HiddenCount;

        /// <summary>How many pages a step looks at, in the cache or not.</summary>
        /// <param name="step">The step.</param>
        /// <param name="onlyFetched">Whether only those count that had to be fetched from the file.</param>
        /// <returns>The pages.</returns>
        public long Pages(Action<ClipStore> step, bool onlyFetched = false)
        {
            this.onlyFetched = onlyFetched;
            used.Clear();
            step(store);
            return used.Sum(connection => Count(connection.Key) - connection.Value);
        }

        /// <summary>The memory for pages of the connection the next step gets, which is the one the last step gave back.</summary>
        /// <returns>How much it may take, as SQLite says it, and how many bytes it has.</returns>
        public (long Size, long Used) PageMemory()
        {
            Pages(store => store.GetStats());
            Assert.Equal(raw.SQLITE_OK, raw.sqlite3_db_status(Assert.Single(used).Key, raw.SQLITE_DBSTATUS_CACHE_USED, out int bytes, out _, 0));
            return (cacheSize, bytes);
        }

        /// <summary>Lets go of the file.</summary>
        public void Dispose() => SqliteConnection.ClearAllPools();

        /// <summary>The pages a connection asked for so far.</summary>
        /// <param name="handle">The connection.</param>
        /// <returns>The number.</returns>
        private long Count(sqlite3 handle)
        {
            long total = 0;
            foreach (int kind in onlyFetched ? [raw.SQLITE_DBSTATUS_CACHE_MISS] : (int[])[raw.SQLITE_DBSTATUS_CACHE_HIT, raw.SQLITE_DBSTATUS_CACHE_MISS])
            {
                Assert.Equal(raw.SQLITE_OK, raw.sqlite3_db_status(handle, kind, out int now, out _, 0));
                total += now;
            }

            return total;
        }

        /// <summary>Makes a group.</summary>
        /// <param name="connection">The connection.</param>
        /// <returns>Its id.</returns>
        private static long CreateGroup(SqliteConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO groups (name, glyph, sort_order, created_utc) VALUES ('BC-TEST', '', 1, 0) RETURNING id;";
            return (long)command.ExecuteScalar()!;
        }
    }
}
