using System.Globalization;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Storage;
using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// A start on a drive without room (CLAUDE.md §2.88): what a start only adds or corrects waits for a later one, since the
/// history opens and shows without it. The indexes behind the counts were made while the history opened (2026-12-22), so the
/// first start after the update would have waited for room where the version before ran.
/// </summary>
public sealed class FullDriveStartTests : IDisposable
{
    /// <summary>As many entries as make both indexes, and a byte more in every entry, need pages of their own.</summary>
    private const int Entries = 300;

    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>The ids of the entries, oldest first.</summary>
    private readonly List<long> ids = [];

    /// <summary>The whole text of the first entry, longer than an old version's preview.</summary>
    private readonly string longText = string.Join("\n", Enumerable.Range(1, 900).Select(i => $"BC-TEST {i} of a log line"));

    /// <summary>Makes a history as a version from before the indexes and the corrections left it, with no page to spare.</summary>
    public FullDriveStartTests()
    {
        var store = new ClipStore(temp.DatabasePath);
        store.Initialize();
        ids.Add(Add(store, longText, 0));
        for (int i = 1; i < Entries; i++)
        {
            // Two paths each: their count takes a byte the entry did not have while it was undecided.
            ids.Add(Add(store, $"C:\\BC-TEST\\a{i}.txt\nC:\\BC-TEST\\b{i}.txt", i));
        }

        Raw(string.Concat(ClipStore.CountIndexes.Select(index => $"DROP INDEX {index.Name};")) + "DELETE FROM meta WHERE key LIKE 'fixup.%'; UPDATE clips SET path_count = NULL;"
            + $"UPDATE clips SET preview = substr(preview, 1, 1000) || '…' WHERE id = {ids[0]};");

        // Every page packed full, so that whatever grows needs a new one.
        Raw("VACUUM;");
    }

    /// <summary>Deletes the temp database.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// The history opens without room and without anything it can do without: the entries are there, counted right and found,
    /// and new room lets the next start do the whole rest.
    /// </summary>
    [Fact]
    public void TheHistoryOpens_AndTheRestWaitsForALaterStart()
    {
        long limit = Number("PRAGMA page_count;");
        var full = Store(() => limit);
        full.Initialize();

        Assert.Empty(IndexesMade());
        Assert.Equal(Entries, full.GetStats([ClipFilter.Images]).Count);
        Assert.Equal(Entries, full.Query(new ClipQuery { Limit = 1_000 }, TestContext.Current.CancellationToken).Count);
        Assert.Equal([ids[7]], full.Query(new ClipQuery { SearchText = "a7.txt" }, TestContext.Current.CancellationToken).Select(entry => entry.Id));
        Assert.Equal(0, full.RebuiltPreviews);

        // The same start again, still without room: no worse than before.
        full.Initialize();
        Assert.Equal(Entries, full.GetStats().Count);

        // There is room again.
        limit = 1_000_000;
        var roomy = Store(() => limit);
        roomy.Initialize();
        Assert.Equal(ClipStore.CountIndexes.Select(index => index.Name).Order(), IndexesMade());
        Assert.Equal(1, roomy.RebuiltPreviews);
        Assert.Equal(ContentClassifier.BuildTextPreview(longText), roomy.GetEntry(ids[0])!.Preview);
        Assert.Equal(0, Number("SELECT count(*) FROM clips WHERE path_count IS NULL;"));
        Assert.Equal(2, roomy.GetEntry(ids[7])!.PathCount);
        Assert.Equal(Entries, roomy.GetStats([ClipFilter.Images]).Count);
    }

    /// <summary>
    /// What there is room for is made and stays, a page more at a time: every start gets a little further, none fails, and
    /// the history is the same all along.
    /// </summary>
    [Fact]
    public void WhatFitsIsMade()
    {
        long limit = Number("PRAGMA page_count;");
        var made = new List<int>();
        for (; made.Count == 0 || made[^1] < ClipStore.CountIndexes.Count; limit++)
        {
            var store = Store(() => limit);
            store.Initialize();
            made.Add(IndexesMade().Count);
            Assert.Equal(Entries, store.GetStats([ClipFilter.Files]).Count);
            Assert.Equal(Entries - 1, store.Query(new ClipQuery { Filter = ClipFilter.Files, Limit = 1_000 }, TestContext.Current.CancellationToken).Count + Undecided());
            Assert.True(made.Count < 200, "There is room, and they are not made.");
        }

        Assert.Equal(made.Order(), made);
        Assert.True(made.Distinct().Count() > 2, $"All at once: {string.Join(' ', made)}");

        // Undecided entries are in no Files tab yet; the text itself is no path and is decided too.
        int Undecided() => (int)Number($"SELECT count(*) FROM clips WHERE path_count IS NULL AND id <> {ids[0]};");
    }

    /// <summary>
    /// Only a lack of room is passed over. A damaged page, which the look at every entry is the first to meet, still comes out
    /// of the opening: the start repairs the history then (CLAUDE.md §2.89).
    /// </summary>
    [Fact]
    public void DamageStillComesOut()
    {
        SqliteConnection.ClearAllPools();
        long root = Number("SELECT rootpage FROM sqlite_master WHERE name = 'clips';");
        using (var file = new FileStream(temp.DatabasePath, FileMode.Open, FileAccess.Write))
        {
            file.Position = (root - 1) * 4096;
            file.Write(new byte[4096]);
        }

        var failure = Assert.Throws<SqliteException>(() => Store(() => 1_000_000).Initialize());
        Assert.Equal(HistoryFailureKind.Damaged, HistoryFailure.KindOf(failure));
    }

    /// <summary>A new history needs its tables: there a lack of room is told, and the start waits for it.</summary>
    [Fact]
    public void ANewHistoryStillNeedsRoom()
    {
        var store = new ClipStore(Path.Combine(temp.Path, "new.db")) { ConnectionOpened = connection => Limit(connection, 5) };
        var failure = Assert.Throws<SqliteException>(store.Initialize);
        Assert.Equal(HistoryFailureKind.DriveFull, HistoryFailure.KindOf(failure));
    }

    /// <summary>Which of the store's indexes are there.</summary>
    /// <returns>Their names, in order.</returns>
    private List<string> IndexesMade() => ClipStore.CountIndexes.Select(index => index.Name).Where(name => Number($"SELECT count(*) FROM sqlite_master WHERE name = '{name}';") == 1).Order().ToList();

    /// <summary>A store over the test's history whose file may not grow beyond a number of pages, as on a full drive.</summary>
    /// <param name="pages">The most pages, asked for at every connection.</param>
    /// <returns>The store, not initialized.</returns>
    private ClipStore Store(Func<long> pages) => new(temp.DatabasePath) { ConnectionOpened = connection => Limit(connection, pages()) };

    /// <summary>Lets a connection's file grow to a number of pages at most.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="pages">The number.</param>
    private static void Limit(SqliteConnection connection, long pages)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA max_page_count = {pages};";
        command.ExecuteNonQuery();
    }

    /// <summary>Stores a copied text.</summary>
    /// <param name="store">The store.</param>
    /// <param name="text">The text.</param>
    /// <param name="minute">When, in minutes from the test's time.</param>
    /// <returns>The entry's id.</returns>
    private static long Add(ClipStore store, string text, int minute)
    {
        var capture = new ClipCapture
        {
            Formats = TestData.Text(text).Formats,
            CapturedAtUtc = TestData.Now.AddMinutes(minute),
            Source = new SourceAppInfo("BC-TEST", $@"C:\BC-TEST\{new string('x', 200)}\{minute}.exe", "BC-TEST"),
        };
        return store.Upsert(capture, ContentClassifier.Classify(capture)!, null, bumpIfExists: true)!.Entry.Id;
    }

    /// <summary>Runs statements on the file beside the store.</summary>
    /// <param name="sql">The statements.</param>
    private void Raw(string sql)
    {
        SqliteConnection.ClearAllPools();
        using var connection = new SqliteConnection($"Data Source={temp.DatabasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>Asks the file for one number, beside the store.</summary>
    /// <param name="sql">The question.</param>
    /// <returns>The number.</returns>
    private long Number(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={temp.DatabasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }
}
