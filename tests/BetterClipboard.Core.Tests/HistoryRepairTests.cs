using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Security;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Storage;
using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Repairing a damaged history (CLAUDE.md §2.89): what can be read is kept exactly as it was, nothing altered or deleted ever
/// comes back, the files change places in one step, and the app goes on storing.
/// </summary>
public sealed class HistoryRepairTests : IDisposable
{
    /// <summary>SQLite's page size, which every history uses.</summary>
    private const int PageSize = 4096;

    private readonly TempDirectory temp = TestData.NewTempDirectory();
    private readonly byte[] key = SHA256.HashData("BC-TEST key"u8);

    /// <summary>The database under test.</summary>
    private string DatabasePath => Path.Combine(temp.Path, "history.db");

    /// <summary>Empties the pools and deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>Every entry of a store, newest first.</summary>
    /// <param name="store">The store.</param>
    /// <returns>The entries.</returns>
    private static IReadOnlyList<ClipEntry> All(ClipStore store) => store.Query(new ClipQuery(), TestContext.Current.CancellationToken);

    /// <summary>Repairs a store as the app does, without anyone who watches the progress; a test run that is cancelled stops it.</summary>
    /// <param name="store">The store.</param>
    /// <returns>What was saved.</returns>
    private static HistoryRepairResult Repair(ClipStore store) => store.Repair(TestData.Now, progress: null, TestContext.Current.CancellationToken);

    /// <summary>
    /// Pages all over an encrypted history of every kind of content, one at a time, zeroed or with one bit changed: every
    /// entry that comes back is the entry that was there, every one that does not is counted, and the result is sound.
    /// </summary>
    /// <param name="zeroed">Whether the page is filled with zeros (a power cut) or one byte of it changes (a faulty drive).</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Repair_AnyPage_KeepsWhatCanBeReadAndNothingElse(bool zeroed)
    {
        var store = NewStore(key);
        FillWithEveryKind(store);
        Assert.True(store.KeepFirstPage());
        var original = Snapshot(store);
        var prompts = Prompts(store);
        SqliteConnection.ClearAllPools();
        byte[] sound = File.ReadAllBytes(DatabasePath);
        byte[] firstPage = File.ReadAllBytes(DatabasePath + ".first-page");
        int pages = sound.Length / PageSize;
        long lost = 0;

        // The first pages hold the roots of all tables, where one page can cost the most: the first page, the entries, their
        // formats and an index. The rest is sampled; every page was tried once by hand, with other kinds of damage too.
        foreach (int page in ((int[])[1, 5, 6, 10]).Concat(Enumerable.Range(0, 7).Select(i => 13 + (i * (pages - 13) / 7))))
        {
            string folder = Path.Combine(temp.Path, $"page-{page}");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "history.db");
            byte[] damaged = (byte[])sound.Clone();
            if (zeroed)
            {
                Array.Clear(damaged, (page - 1) * PageSize, PageSize);
            }
            else
            {
                damaged[((page - 1) * PageSize) + (page * 131 % PageSize)] ^= 0x10;
            }

            File.WriteAllBytes(path, damaged);
            File.WriteAllBytes(path + ".first-page", firstPage);
            var repaired = new ClipStore(path, key);
            var result = Repair(repaired);

            repaired.Initialize();
            Assert.Equal("ok", repaired.QuickCheck());
            var after = Snapshot(repaired);
            Assert.Equal(result.Saved, after.Count);
            Assert.Empty(after.Keys.Except(original.Keys));
            Assert.All(after, entry => AssertSameContent(original[entry.Key], entry.Value));
            Assert.All(Prompts(repaired), prompt => Assert.Equal(prompts[prompt.Key], prompt.Value));
            if (!result.LostIsMinimum)
            {
                Assert.Equal(original.Count, result.Saved + result.Lost);
                Assert.Equal(result.Whole, after.Count(entry => entry.Value.Everything == original[entry.Key].Everything));
            }

            // The damaged one is all there, and no working file is.
            Assert.True(File.Exists(result.DamagedPath));
            Assert.DoesNotContain(Directory.GetFiles(folder), file => file.Contains(".repair", StringComparison.Ordinal));
            lost += result.Lost;
        }

        // Far less than one entry per page, or the sampling found something this test should look at more closely.
        Assert.InRange(lost, 0, original.Count);
    }

    /// <summary>
    /// The first page is the one nothing can be read without: it comes back from its second copy, and without that copy the
    /// repair says that there is nothing to save and touches nothing.
    /// </summary>
    [Fact]
    public void Repair_FirstPageLost_ComesBackFromItsCopy()
    {
        var store = NewStore(key);
        Add(store, TestData.Text("BC-TEST one"));
        Assert.True(store.KeepFirstPage());
        SqliteConnection.ClearAllPools();
        ZeroPage(1);
        byte[] damaged = File.ReadAllBytes(DatabasePath);

        var broken = new ClipStore(DatabasePath, key);
        Assert.Throws<HistoryUnreadableException>(broken.Initialize);
        Assert.True(broken.CanRestoreFirstPage());
        Assert.False(new ClipStore(DatabasePath, SHA256.HashData("another key"u8)).CanRestoreFirstPage());

        string copy = File.ReadAllText(DatabasePath + ".first-page", Encoding.Latin1);
        File.Delete(DatabasePath + ".first-page");
        Assert.False(broken.CanRestoreFirstPage());
        Assert.Throws<HistoryUnreadableException>(() => Repair(broken));
        Assert.Equal(damaged, File.ReadAllBytes(DatabasePath));
        Assert.Equal([DatabasePath], Directory.GetFiles(temp.Path));

        File.WriteAllText(DatabasePath + ".first-page", copy, Encoding.Latin1);
        var result = Repair(broken);
        Assert.Equal((1, 0, 0), (result.Whole, result.Reduced, result.Lost));
        Assert.Equal("BC-TEST one", Assert.Single(All(broken)).Preview);

        // The copy belongs to the file that was set aside; the page that was there first is kept as well.
        Assert.False(File.Exists(DatabasePath + ".first-page"));
        Assert.Equal(damaged[..PageSize], File.ReadAllBytes(result.DamagedPath + ".first-page.damaged"));
    }

    /// <summary>The copy of the first page is the page in the file, follows it, and a plaintext store (tests only) has none.</summary>
    [Fact]
    public void KeepFirstPage_FollowsThePage()
    {
        var store = NewStore(key);
        string copy = DatabasePath + ".first-page";
        Assert.True(store.KeepFirstPage());
        byte[] first = File.ReadAllBytes(copy);
        for (int i = 0; i < 40; i++)
        {
            Add(store, TestData.Text($"BC-TEST {i} {new string('x', 3000)}"));
        }

        Assert.True(store.KeepFirstPage());
        byte[] second = File.ReadAllBytes(copy);
        Assert.NotEqual(first, second);
        SqliteConnection.ClearAllPools();
        Assert.Equal(File.ReadAllBytes(DatabasePath)[..PageSize], second);

        var plaintext = new ClipStore(Path.Combine(temp.Path, "plain.db"));
        plaintext.Initialize();
        Assert.False(plaintext.KeepFirstPage());
    }

    /// <summary>
    /// The page can be damaged on the drive while SQLite still has it in memory and everything works: the copy that is needed
    /// a moment later must not be replaced by the damaged page.
    /// </summary>
    [Fact]
    public void KeepFirstPage_PageDamagedMeanwhile_KeepsTheGoodCopy()
    {
        var store = NewStore(key);
        Add(store, TestData.Text("BC-TEST one"));
        Assert.True(store.KeepFirstPage());
        byte[] good = File.ReadAllBytes(DatabasePath + ".first-page");

        // Beside the open connections, as a faulty drive would.
        using (var file = new FileStream(DatabasePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
        {
            file.Position = 1000;
            file.Write(new byte[100]);
        }

        Assert.False(store.KeepFirstPage());
        Assert.Equal(good, File.ReadAllBytes(DatabasePath + ".first-page"));
        Assert.Equal(1, Repair(store).Whole);
    }

    /// <summary>
    /// While the first page is on loan from its copy, the database may only be read: the copy can be older than the rest, and
    /// writing would then go over pages in use. So a repair that is stopped, and one a crash cut off, leave the damaged page
    /// where it was, and the next one starts over and works.
    /// </summary>
    [Fact]
    public void Repair_StoppedAfterTheFirstPageWasPutBack_TakesItBack()
    {
        var store = NewStore(key);
        FillAround(store);
        Assert.True(store.KeepFirstPage());
        int entries = All(store).Count;
        SqliteConnection.ClearAllPools();
        ZeroPage(1);
        byte[] damaged = File.ReadAllBytes(DatabasePath);
        byte[] copy = File.ReadAllBytes(DatabasePath + ".first-page");

        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => store.Repair(TestData.Now, new SyncProgress(_ => cancel.Cancel()), cancel.Token));
        SqliteConnection.ClearAllPools();
        Assert.Equal(damaged, File.ReadAllBytes(DatabasePath));
        Assert.False(File.Exists(DatabasePath + ".first-page.damaged"));

        // Cut off by a crash or a power cut: the page is on loan, and only the file beside it says so.
        File.WriteAllBytes(DatabasePath + ".first-page.damaged", damaged[..PageSize]);
        File.WriteAllBytes(DatabasePath, [.. copy, .. damaged[PageSize..]]);
        Assert.False(ClipStore.FinishInterruptedRepair(DatabasePath));
        Assert.Equal(damaged, File.ReadAllBytes(DatabasePath));
        Assert.False(File.Exists(DatabasePath + ".first-page.damaged"));

        Assert.Equal(entries, Repair(store).Whole);
    }

    /// <summary>
    /// An entry whose own row is gone is made again from its formats, with the time, the pin and the group the rest of the
    /// file still knows, and its number, so that whatever points at it still does.
    /// </summary>
    [Fact]
    public void Repair_RowLost_MakesTheEntryAgainFromItsFormats()
    {
        var store = NewStore(null);
        var group = store.CreateGroup("BC-TEST group", "\uE8EC", TestData.Now);
        var entry = Add(store, TestData.Rich("BC-TEST row " + new string('r', 1500), "<b>BC-TEST</b>"));
        store.SetPinned(entry.Id, true, TestData.Now);
        store.AddToGroup(entry.Id, group.Id, TestData.Now);
        store.SetTitle(entry.Id, new CardTitle("BC-TEST title", TitlePlace.Start, false));
        FillAround(store);
        SqliteConnection.ClearAllPools();
        ZeroPagesWith(Encoding.UTF8.GetBytes("BC-TEST row"));

        var result = store.Repair(TestData.Now.AddDays(1), progress: null, TestContext.Current.CancellationToken);

        Assert.InRange(result.Reduced, 1, 3);
        Assert.Equal(0, result.Lost);
        var again = store.GetEntry(entry.Id)!;
        Assert.Equal((entry.ContentHash, entry.LastUsedUtc, true), (again.ContentHash, again.LastUsedUtc, again.IsPinned));
        Assert.Equal([group.Id], again.GroupIds);
        Assert.Null(again.Title);
        Assert.Equal([ClipFormatNames.UnicodeText, ClipFormatNames.Html], store.GetFormats(entry.Id).Select(f => f.Name));
        Assert.Contains(again.Id, store.Query(new ClipQuery { SearchText = "BC-TEST row" }, TestContext.Current.CancellationToken).Select(e => e.Id));
    }

    /// <summary>
    /// An entry whose formats are gone gets its text or its files back from its row, when the hash proves that this is all of
    /// it; a picture does not, and neither does a text longer than what the row holds.
    /// </summary>
    [Fact]
    public void Repair_FormatsLost_TakesProvenTextsAndFilesFromTheRow()
    {
        var store = NewStore(null);
        var text = Add(store, TestData.Text("BC-TEST text"));
        var files = Add(store, TestData.Files(@"C:\BC-TEST\a.txt", @"C:\BC-TEST\b.txt"));
        var picture = Add(store, TestData.Image(7, 900));
        var longText = Add(store, TestData.Text("BC-TEST long " + new string('l', ContentClassifier.SearchMaxChars + 10)));
        SqliteConnection.ClearAllPools();
        ZeroPagesWith(Encoding.Unicode.GetBytes("BC-TEST text"));

        var result = Repair(store);

        Assert.Equal((2, 0, 2), (result.Whole, result.Reduced, result.Lost));
        Assert.Equal("BC-TEST text", UnicodeTextCodec.Decode(Assert.Single(store.GetFormats(text.Id)).Data));
        Assert.Equal([@"C:\BC-TEST\a.txt", @"C:\BC-TEST\b.txt"], DropFilesCodec.Decode(Assert.Single(store.GetFormats(files.Id)).Data));
        Assert.Null(store.GetEntry(picture.Id));
        Assert.Null(store.GetEntry(longText.Id));
    }

    /// <summary>
    /// What the user deleted never comes back: not from a payload left behind in the damaged file, and not from an import
    /// after the list that keeps deleted items out lost rows.
    /// </summary>
    [Fact]
    public void Repair_DeletedItems_StayDeleted()
    {
        var store = NewStore(null);
        for (int i = 0; i < 300; i++)
        {
            var entry = Add(store, TestData.Text($"BC-TEST deleted {i}"));
            store.Delete(entry.Id, TestData.Now);
        }

        var row = Add(store, TestData.Text("BC-TEST row " + new string('r', 1500)));
        FillAround(store);
        SqliteConnection.ClearAllPools();

        // A payload without its entry, which no version of the app leaves behind.
        Raw("INSERT INTO clip_formats (clip_id, ordinal, name, data) SELECT 77, 0, name, data FROM clip_formats LIMIT 1;");
        ZeroPagesWith(Encoding.UTF8.GetBytes("BC-TEST row"));
        ZeroPagesWith(Encoding.UTF8.GetBytes(ContentHasher.ForText("BC-TEST deleted 9")));

        var result = Repair(store);

        Assert.True(result.ListsIncomplete);
        Assert.Null(store.GetEntry(77));
        Assert.NotNull(store.GetEntry(row.Id));
        var old = TestData.Text("BC-TEST deleted 9", TestData.Now.AddMinutes(-5), ClipOrigin.WindowsHistory);
        Assert.Null(store.Upsert(old, ContentClassifier.Classify(old)!, null, bumpIfExists: false));
        var later = TestData.Text("BC-TEST copied later", TestData.Now.AddMinutes(5), ClipOrigin.WindowsHistory);
        Assert.NotNull(store.Upsert(later, ContentClassifier.Classify(later)!, null, bumpIfExists: false));
    }

    /// <summary>
    /// A group whose own row is gone comes back under a plain name with its members, which would otherwise be open to the
    /// limits; and numbers go on where they were, so that none is given out twice.
    /// </summary>
    [Fact]
    public void Repair_GroupLost_KeepsItsMembersTogether()
    {
        var store = NewStore(null);
        var group = store.CreateGroup("BC-TEST lost group", "\uE8EC", TestData.Now);
        var member = Add(store, TestData.Text("BC-TEST member"));
        store.AddToGroup(member.Id, group.Id, TestData.Now);
        var deleted = Add(store, TestData.Text("BC-TEST the highest number"));
        store.Delete(deleted.Id, TestData.Now);
        SqliteConnection.ClearAllPools();
        ZeroPagesWith(Encoding.UTF8.GetBytes("BC-TEST lost group"));

        var result = Repair(store);

        Assert.True(result.ListsIncomplete);
        var recovered = Assert.Single(store.GetGroups());
        Assert.Equal((group.Id, 1L), (recovered.Id, recovered.ItemCount));
        Assert.True(ClipGroup.IsValidGlyph(recovered.Glyph));
        Assert.Equal([group.Id], store.GetEntry(member.Id)!.GroupIds);
        Assert.True(Add(store, TestData.Text("BC-TEST next")).Id > deleted.Id);
    }

    /// <summary>
    /// A crash or a power cut at any step of the exchange: the next start finds exactly one complete history. A half-built
    /// copy goes; a complete one takes its place, whatever was moved already.
    /// </summary>
    [Fact]
    public void FinishInterruptedRepair_FromEveryStep()
    {
        var damaged = NewStore(key);
        Add(damaged, TestData.Text("BC-TEST damaged"));
        SqliteConnection.ClearAllPools();
        byte[] old = File.ReadAllBytes(DatabasePath);
        var fresh = new ClipStore(Path.Combine(temp.Path, "fresh.db"), key);
        fresh.Initialize();
        Add(fresh, TestData.Text("BC-TEST repaired"));
        SqliteConnection.ClearAllPools();
        byte[] complete = File.ReadAllBytes(fresh.DatabasePath);

        // Stopped while building: the damaged one stays, the rest is gone.
        File.WriteAllBytes(DatabasePath + ".repairing", complete[..PageSize]);
        File.WriteAllText(DatabasePath + ".repairing-wal", "x");
        Assert.False(ClipStore.FinishInterruptedRepair(DatabasePath));
        Assert.Equal(old, File.ReadAllBytes(DatabasePath));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.repairing*"));

        // Stopped right after the copy was complete, with the damaged one's log beside it.
        File.WriteAllBytes(DatabasePath + ".repaired", complete);
        File.WriteAllText(DatabasePath + "-wal", "the damaged one's log");
        Assert.True(ClipStore.FinishInterruptedRepair(DatabasePath));
        AssertInPlace(1);

        // Stopped after the damaged one was set aside, its log still there: that log must not be applied to the repaired one.
        File.Delete(Directory.GetFiles(temp.Path, "*.damaged-*").Single(f => !f.EndsWith("-wal", StringComparison.Ordinal)));
        File.Move(DatabasePath, DatabasePath + ".repaired");
        File.WriteAllText(DatabasePath + "-wal", "the damaged one's log");
        Assert.True(ClipStore.FinishInterruptedRepair(DatabasePath));
        AssertInPlace(0);

        // Nothing to do.
        Assert.False(ClipStore.FinishInterruptedRepair(DatabasePath));

        // A complete copy that could not take its place while the app went on and stored more: out of date, so it goes.
        File.WriteAllBytes(DatabasePath + ".repaired", old);
        File.SetLastWriteTimeUtc(DatabasePath + ".repaired", DateTime.UtcNow.AddMinutes(-10));
        File.SetLastWriteTimeUtc(DatabasePath, DateTime.UtcNow);
        Assert.False(ClipStore.FinishInterruptedRepair(DatabasePath));
        AssertInPlace(0);

        void AssertInPlace(int setAside)
        {
            var store = new ClipStore(DatabasePath, key);
            store.Initialize();
            Assert.Equal("BC-TEST repaired", Assert.Single(All(store)).Preview);
            SqliteConnection.ClearAllPools();
            Assert.Empty(Directory.GetFiles(temp.Path, "*.repaired"));
            Assert.Equal(setAside, Directory.GetFiles(temp.Path, "*.damaged-*").Count(f => !f.EndsWith("-wal", StringComparison.Ordinal)));
        }
    }

    /// <summary>
    /// The exchange waits for a read of the old file that is still under way, a read that starts meanwhile waits for the
    /// exchange, and both see a whole history.
    /// </summary>
    [Fact]
    public async Task Repair_WhileReading_WaitsForTheReader()
    {
        var store = NewStore(key);
        FillAround(store);
        int entries = All(store).Count;
        SqliteConnection.ClearAllPools();
        var cancel = TestContext.Current.CancellationToken;

        // As another connection of the app would have it open, in the middle of a statement.
        var reader = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Password = Convert.ToHexStringLower(key), Pooling = false }.ToString());
        await reader.OpenAsync(cancel);
        var command = reader.CreateCommand();
        command.CommandText = "SELECT id FROM clips;";
        var rows = await command.ExecuteReaderAsync(cancel);
        Assert.True(await rows.ReadAsync(cancel));

        var repair = Task.Run(() => Repair(store), cancel);
        while (!File.Exists(DatabasePath + ".repaired"))
        {
            Assert.False(repair.IsCompleted, "The repair ended while the file was in use.");
            await Task.Delay(5, cancel);
        }

        var meanwhile = Task.Run(() => All(store).Count, cancel);
        Assert.True(await rows.ReadAsync(cancel));
        await rows.DisposeAsync();
        await command.DisposeAsync();
        await reader.DisposeAsync();

        Assert.Equal(entries, (await repair).Whole);
        Assert.Equal(entries, await meanwhile);
    }

    /// <summary>
    /// Reads that start at every moment of the exchange: each one gets the whole history, never the instant in which neither
    /// file has the name. A connection opened then made an empty database there, and the next attempt set that one aside over
    /// the damaged history.
    /// </summary>
    [Fact]
    public async Task Repair_WhileReadsKeepComing_EachSeesTheWholeHistory()
    {
        var store = NewStore(key);
        FillAround(store);
        int entries = All(store).Count;
        var cancel = TestContext.Current.CancellationToken;
        using var done = new CancellationTokenSource();
        var readers = Enumerable.Range(0, 6).Select(_ => Task.Run(
            () =>
            {
                long reads = 0;
                for (; !done.IsCancellationRequested; reads++)
                {
                    Assert.Equal(entries, All(store).Count);

                    // Without idle connections every read opens the file anew, which is what meets the exchange.
                    store.CloseIdleConnections();
                }

                return reads;
            },
            cancel)).ToArray();

        // Several within a second, so they also share the time in the name of the file set aside.
        const int Repairs = 6;
        for (int i = 0; i < Repairs && !readers.Any(r => r.IsFaulted); i++)
        {
            Assert.Equal(entries, Repair(store).Whole);
        }

        await done.CancelAsync();
        Assert.All(await Task.WhenAll(readers), reads => Assert.True(reads > 0));

        // Every file that was set aside is still there, and each is a whole history.
        SqliteConnection.ClearAllPools();
        var aside = Directory.GetFiles(temp.Path, "history.db.damaged-*").Where(f => !f.EndsWith("-wal", StringComparison.Ordinal) && !f.EndsWith("-shm", StringComparison.Ordinal)).ToList();
        Assert.Equal(Repairs, aside.Count);
        Assert.All(aside, file => Assert.Equal(entries, All(new ClipStore(file, key)).Count));
    }

    /// <summary>
    /// The exchange was cut short after the damaged history was set aside, and something made a new history before this version
    /// started again (an older version of the app): the new one is set aside as well, beside the damaged one and not over it.
    /// </summary>
    [Fact]
    public void FinishInterruptedRepair_AnotherHistoryMeanwhile_KeepsAllThree()
    {
        var store = NewStore(key);
        Add(store, TestData.Text("BC-TEST damaged"));
        string first = Repair(store).DamagedPath;
        SqliteConnection.ClearAllPools();
        byte[] damaged = File.ReadAllBytes(first);

        // Back to the moment between the two renames, and another history in the place that was in use for a while. The
        // repaired one is older than it then, and is the only complete history all the same.
        File.Move(DatabasePath, DatabasePath + ".repaired");
        var another = NewStore(key);
        Add(another, TestData.Text("BC-TEST another"));
        SqliteConnection.ClearAllPools();
        File.SetLastWriteTimeUtc(DatabasePath, DateTime.UtcNow.AddMinutes(10));

        Assert.True(ClipStore.FinishInterruptedRepair(DatabasePath));
        Assert.Equal("BC-TEST damaged", Assert.Single(All(store)).Preview);
        Assert.Equal(damaged, File.ReadAllBytes(first));
        Assert.Equal("BC-TEST another", Assert.Single(All(new ClipStore(first + "-2", key))).Preview);
    }

    /// <summary>
    /// A history that is not in its place (its drive is gone, a program moved it for a moment) makes a statement fail as a held
    /// one does, and is itself again once it is back. The app must not make an empty one there, which would then win.
    /// </summary>
    [Fact]
    public void Query_DatabaseNotInItsPlace_FailsAndMakesNoEmptyOne()
    {
        var store = NewStore(key);
        Add(store, TestData.Text("BC-TEST one"));
        SqliteConnection.ClearAllPools();
        File.Move(DatabasePath, DatabasePath + ".elsewhere");

        var failure = Assert.ThrowsAny<Exception>(() => All(store));
        Assert.Equal(HistoryFailureKind.Held, HistoryFailure.KindOf(failure));
        Assert.False(File.Exists(DatabasePath));

        File.Move(DatabasePath + ".elsewhere", DatabasePath);
        Assert.Equal("BC-TEST one", Assert.Single(All(store)).Preview);
    }

    /// <summary>
    /// What trouble left behind is named for as long as it is there: the newest damaged file with its size, without the files
    /// that belong to it, and the newest folder of this very store.
    /// </summary>
    [Fact]
    public void FindLeftovers_NamesTheNewestOfEach()
    {
        string stores = Path.Combine(temp.Path, "stores");
        string folder = Path.Combine(stores, "store");
        Assert.Equal(StoreLeftovers.None, MachineBoundHistory.FindLeftovers(folder));
        Directory.CreateDirectory(folder);
        Assert.Equal(StoreLeftovers.None, MachineBoundHistory.FindLeftovers(folder));

        foreach (string name in (string[])["history.db", "history.db.damaged-20261221-101010", "history.db.damaged-20261222-101010-wal", "history.db.damaged-20261222-101010.first-page"])
        {
            File.WriteAllText(Path.Combine(folder, name), "x");
        }

        File.WriteAllText(Path.Combine(folder, "history.db.damaged-20261222-101010"), "damaged");
        foreach (string name in (string[])["store.unreadable-20261220-080000", "store.unreadable-20261222-080000", "another.unreadable-20261223-080000"])
        {
            Directory.CreateDirectory(Path.Combine(stores, name));
        }

        Assert.Equal(new StoreLeftovers("store.unreadable-20261222-080000", "history.db.damaged-20261222-101010", 7), MachineBoundHistory.FindLeftovers(folder));

        // What a real repair leaves is found under the same name.
        var store = new ClipStore(Path.Combine(folder, "history.db"), key);
        File.Delete(store.DatabasePath);
        store.Initialize();
        Add(store, TestData.Text("BC-TEST one"));
        string aside = Repair(store).DamagedPath;
        Assert.Equal(Path.GetFileName(aside), MachineBoundHistory.FindLeftovers(folder).DamagedFile);
    }

    /// <summary>A repair that is stopped (the app closes) leaves the damaged history in place and nothing else.</summary>
    [Fact]
    public void Repair_Cancelled_LeavesEverythingAsItWas()
    {
        var store = NewStore(key);
        FillAround(store);
        SqliteConnection.ClearAllPools();
        byte[] before = File.ReadAllBytes(DatabasePath);
        using var cancel = new CancellationTokenSource();
        var seen = new List<double>();
        var progress = new SyncProgress(value =>
        {
            seen.Add(value);
            cancel.Cancel();
        });

        Assert.Throws<OperationCanceledException>(() => store.Repair(TestData.Now, progress, cancel.Token));

        SqliteConnection.ClearAllPools();
        Assert.InRange(Assert.Single(seen), 0.01, 0.99);
        Assert.Equal(before, File.ReadAllBytes(DatabasePath));

        // Reading leaves SQLite's own working files behind, which the next connection that may write removes.
        Assert.All(Directory.GetFiles(temp.Path), file => Assert.Contains(Path.GetFileName(file), (string[])["history.db", "history.db-wal", "history.db-shm"]));
    }

    /// <summary>
    /// The start's way: a damaged page of the table list used to end every start. Now the open says "damaged", the repair opens
    /// the history again, and the next start knows nothing of it.
    /// </summary>
    [Fact]
    public void MachineBound_DamagedDatabase_IsRepairedAndOpened()
    {
        var (paths, binding, protector) = NewMachineBound(out string database, out int entries);
        ZeroPage(3, database);

        var damaged = Assert.Throws<HistoryDamagedException>(() => MachineBoundHistory.Open(paths, protector, binding, TestData.Now));
        var opened = MachineBoundHistory.RepairAndOpen(damaged, paths, protector, binding, TestData.Now, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(opened.QuarantinedDirectory);
        Assert.Equal((long)entries, opened.Repair!.Saved);
        Assert.Equal(entries, All(opened.Store).Count);
        Assert.False(opened.CreatedKey);
        SqliteConnection.ClearAllPools();
        var next = MachineBoundHistory.Open(paths, protector, binding, TestData.Now);
        Assert.Null(next.Repair);
        Assert.Equal(entries, All(next.Store).Count);
    }

    /// <summary>
    /// A history of which nothing is left (its first page and the copy of it) is set aside whole, as an unreadable one always
    /// was, and a new one starts. Without the copy of the page the open does so itself; a wrong key looks the same.
    /// </summary>
    [Fact]
    public void MachineBound_NothingLeft_IsSetAside()
    {
        var (paths, binding, protector) = NewMachineBound(out string database, out _);
        byte[] all = File.ReadAllBytes(database);
        Array.Clear(all, 0, all.Length);
        File.WriteAllBytes(database, all);

        // The page comes back from its copy, but every table behind it is gone.
        var damaged = Assert.Throws<HistoryDamagedException>(() => MachineBoundHistory.Open(paths, protector, binding, TestData.Now));
        var opened = MachineBoundHistory.RepairAndOpen(damaged, paths, protector, binding, TestData.Now, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(opened.QuarantinedDirectory);
        Assert.True(File.Exists(Path.Combine(opened.QuarantinedDirectory, "history.db")));
        Assert.Null(opened.Repair);
        Assert.Empty(All(opened.Store));
    }

    /// <summary>
    /// A key file that vanished or was damaged comes back from its copy, and the history opens as if nothing had happened; one
    /// that is only held says so, and the history is not set aside for it.
    /// </summary>
    [Fact]
    public void MachineBound_KeyFile_ComesBackFromItsCopyAndAHeldOneIsWaitedFor()
    {
        var (paths, binding, protector) = NewMachineBound(out string database, out int entries);
        string keyFile = Path.Combine(Path.GetDirectoryName(database)!, "history.key");
        byte[] sealedKey = File.ReadAllBytes(keyFile);
        Assert.Equal(sealedKey, File.ReadAllBytes(keyFile + ".copy"));

        File.Delete(keyFile);
        AssertOpens(keyRestored: true);
        File.WriteAllBytes(keyFile, new byte[sealedKey.Length]);
        AssertOpens(keyRestored: true);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(database)!, "history.key.damaged-*"));

        File.Delete(keyFile + ".copy");
        AssertOpens(keyRestored: false);
        Assert.Equal(sealedKey, File.ReadAllBytes(keyFile + ".copy"));

        using (new FileStream(keyFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var held = Assert.ThrowsAny<IOException>(() => MachineBoundHistory.Open(paths, protector, binding, TestData.Now));
            Assert.Equal(HistoryFailureKind.Held, HistoryFailure.KindOf(held));
        }

        AssertOpens(keyRestored: false);

        void AssertOpens(bool keyRestored)
        {
            var opened = MachineBoundHistory.Open(paths, protector, binding, TestData.Now);
            Assert.Null(opened.QuarantinedDirectory);
            Assert.Equal(keyRestored, opened.KeyRestored);
            Assert.Equal(entries, All(opened.Store).Count);
            SqliteConnection.ClearAllPools();
            Assert.Equal(sealedKey, File.ReadAllBytes(keyFile));
        }
    }

    /// <summary>A database another program holds is not damaged and not unreadable: the same open works once it is free.</summary>
    [Fact]
    public void MachineBound_HeldDatabase_OpensOnceItIsFree()
    {
        var (paths, binding, protector) = NewMachineBound(out string database, out int entries);
        using (new FileStream(database, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var held = Assert.ThrowsAny<Exception>(() => MachineBoundHistory.Open(paths, protector, binding, TestData.Now));
            Assert.Equal(HistoryFailureKind.Held, HistoryFailure.KindOf(held));
        }

        Assert.Equal(entries, All(MachineBoundHistory.Open(paths, protector, binding, TestData.Now).Store).Count);
    }

    /// <summary>
    /// While the app runs: a copy whose write meets a damaged page is stored after all, right after the repair, and everyone is
    /// told what was saved. The finding: such a copy was logged and dropped, and so was every one after it.
    /// </summary>
    [Fact]
    public async Task Service_CopyMeetsDamage_IsStoredAfterTheRepair()
    {
        var store = NewStore(key);
        FillAround(store);
        int entries = All(store).Count;
        store.KeepFirstPage();
        SqliteConnection.ClearAllPools();

        // The roots of the tables a write must go through.
        foreach (int page in (int[])[6, 7, 8])
        {
            ZeroPage(page);
        }

        await using var service = new ClipHistoryService(store, null, () => new CaptureRules());
        var repaired = new TaskCompletionSource<HistoryRepairResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Repaired += (_, result) => repaired.TrySetResult(result);
        service.Start();
        Assert.True(service.TryEnqueueCapture(TestData.Text("BC-TEST copied while damaged")));

        var result = await repaired.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.NotNull(await service.AddAsync(TestData.Text("BC-TEST copied afterwards")));
        Assert.Equal(entries, result.Saved);
        var found = await service.QueryAsync(new ClipQuery { SearchText = "copied" }, TestContext.Current.CancellationToken);
        Assert.Equal(2, found.Count);
    }

    /// <summary>A read that meets damage fails like before and asks for the repair, after which the same read works.</summary>
    [Fact]
    public async Task Service_ReadMeetsDamage_AsksForTheRepair()
    {
        var store = NewStore(null);
        var entry = Add(store, TestData.Text("BC-TEST payload"));
        SqliteConnection.ClearAllPools();
        ZeroPagesWith(Encoding.Unicode.GetBytes("BC-TEST payload"));
        await using var service = new ClipHistoryService(store, null, () => new CaptureRules());
        var repaired = new TaskCompletionSource<HistoryRepairResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        int resets = 0;
        service.Repaired += (_, result) => repaired.TrySetResult(result);
        service.Changed += (_, change) => resets += change.Kind == ClipChangeKind.Reset ? 1 : 0;
        service.Start();

        await Assert.ThrowsAsync<SqliteException>(() => service.GetFormatsAsync(entry.Id));
        await repaired.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal("BC-TEST payload", UnicodeTextCodec.Decode(Assert.Single(await service.GetFormatsAsync(entry.Id)).Data));
        Assert.Equal(1, resets);
    }

    /// <summary>
    /// A copy that meets a file held for a moment is tried again and kept; one that cannot be kept is told, once for each,
    /// with a reason the user can do something about.
    /// </summary>
    [Fact]
    public async Task Service_FileHeldForAMoment_KeepsTheCopy()
    {
        var store = NewStore(null);
        SqliteConnection.ClearAllPools();
        await using var service = new ClipHistoryService(store, null, () => new CaptureRules());
        var troubles = new List<HistoryTrouble>();
        service.Trouble += (_, trouble) => troubles.Add(trouble);

        var hold = new FileStream(DatabasePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.True(service.TryEnqueueCapture(TestData.Text("BC-TEST held")));
        service.Start();
        await Task.Delay(400, TestContext.Current.CancellationToken);
        hold.Dispose();

        // Queued behind the copy, so it runs once the copy was stored or given up.
        Assert.NotNull(await service.AddAsync(TestData.Text("BC-TEST next")));
        Assert.Equal(["BC-TEST held", "BC-TEST next"], All(store).Select(e => e.Preview).Order());
        Assert.Empty(troubles);
    }

    /// <summary>
    /// The failures the app acts on, by what helps: waiting, repairing, making room, or nothing. An unknown one is never taken
    /// for damage, because a repair replaces the file.
    /// </summary>
    [Fact]
    public void KindOf_SortsFailures()
    {
        Assert.Equal(HistoryFailureKind.Damaged, HistoryFailure.KindOf(new SqliteException("x", 11)));
        Assert.Equal(HistoryFailureKind.Damaged, HistoryFailure.KindOf(new SqliteException("x", 11, 267)));
        Assert.Equal(HistoryFailureKind.Damaged, HistoryFailure.KindOf(new SqliteException("x", 26)));
        Assert.All((int[])[3, 5, 6, 8, 10, 14], code => Assert.Equal(HistoryFailureKind.Held, HistoryFailure.KindOf(new SqliteException("x", code))));
        Assert.Equal(HistoryFailureKind.DriveFull, HistoryFailure.KindOf(new SqliteException("x", 13)));
        Assert.Equal(HistoryFailureKind.DriveFull, HistoryFailure.KindOf(new IOException("x", unchecked((int)0x80070070))));
        Assert.Equal(HistoryFailureKind.Held, HistoryFailure.KindOf(new IOException("x", unchecked((int)0x80070020))));
        Assert.Equal(HistoryFailureKind.Held, HistoryFailure.KindOf(new UnauthorizedAccessException()));
        Assert.All((int[])[1, 19, 21], code => Assert.Equal(HistoryFailureKind.Other, HistoryFailure.KindOf(new SqliteException("x", code))));
        Assert.All((Exception[])[new FileNotFoundException(), new InvalidOperationException(), new HistoryUnreadableException("x"), new HistoryKeyUnavailableException("x")],
            ex => Assert.Equal(HistoryFailureKind.Other, HistoryFailure.KindOf(ex)));
    }

    /// <summary>One entry as these tests compare it: its content alone, and everything a card shows of it.</summary>
    /// <param name="Hash">The content hash.</param>
    /// <param name="Formats">Each format's bytes as a hash, by name.</param>
    /// <param name="Everything">The whole entry with its formats, as text.</param>
    private sealed record EntrySnapshot(string Hash, IReadOnlyDictionary<string, string> Formats, string Everything);

    /// <summary>Progress that reports on the calling thread (the framework's own posts to another one).</summary>
    /// <param name="report">Takes each value.</param>
    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        /// <inheritdoc />
        public void Report(double value) => report(value);
    }

    /// <summary>Asserts that an entry came back with its own content: the hash, and every format it still has byte for byte.</summary>
    /// <param name="was">The entry before the damage.</param>
    /// <param name="now">The entry after the repair.</param>
    private static void AssertSameContent(EntrySnapshot was, EntrySnapshot now)
    {
        Assert.Equal(was.Hash, now.Hash);
        Assert.NotEmpty(now.Formats);
        Assert.All(now.Formats, format => Assert.Equal(was.Formats[format.Key], format.Value));
    }

    /// <summary>Every entry of a store, by id.</summary>
    /// <param name="store">The store.</param>
    /// <returns>The entries.</returns>
    private static Dictionary<long, EntrySnapshot> Snapshot(ClipStore store) => store.Query(new ClipQuery { Limit = 10_000 }).ToDictionary(e => e.Id, e =>
    {
        var formats = store.GetFormats(e.Id).ToDictionary(f => f.Name, f => Convert.ToHexString(SHA256.HashData(f.Data)));
        return new EntrySnapshot(e.ContentHash, formats, JsonSerializer.Serialize(e) + JsonSerializer.Serialize(formats));
    });

    /// <summary>The archived prompts of a store, by id.</summary>
    /// <param name="store">The store.</param>
    /// <returns>Their texts.</returns>
    private static Dictionary<long, string?> Prompts(ClipStore store) =>
        store.QueryPrompts(new PromptQuery { Limit = 10_000 }, includeText: true, CancellationToken.None).ToDictionary(p => p.Id, p => p.Text);

    /// <summary>Creates an initialized store over <see cref="DatabasePath"/>.</summary>
    /// <param name="encryptionKey">The key, or <see langword="null"/> for a plaintext one, whose pages can be found by what they hold.</param>
    /// <returns>The store.</returns>
    private ClipStore NewStore(byte[]? encryptionKey)
    {
        var store = new ClipStore(DatabasePath, encryptionKey);
        store.Initialize();
        return store;
    }

    /// <summary>Creates a history with its key file as the app does, with a few entries and the copy of its first page, closed.</summary>
    /// <param name="database">The database file.</param>
    /// <param name="entries">How many entries it holds.</param>
    /// <returns>What opens it again.</returns>
    private (AppPaths Paths, byte[] Binding, FakeKeyProtector Protector) NewMachineBound(out string database, out int entries)
    {
        var paths = new AppPaths(temp.Path);
        byte[] binding = MachineBinding.Derive("7c9e6679-7425-40de-944b-e07fc1f90ae7", "S-1-5-21-1-2-3-1001");
        var protector = new FakeKeyProtector();
        var store = MachineBoundHistory.Open(paths, protector, binding, TestData.Now).Store;
        FillAround(store);
        Assert.True(store.KeepFirstPage());
        database = store.DatabasePath;
        entries = All(store).Count;
        SqliteConnection.ClearAllPools();
        return (paths, binding, protector);
    }

    /// <summary>Stores a capture as a live copy.</summary>
    /// <param name="store">The store.</param>
    /// <param name="capture">The capture.</param>
    /// <returns>The entry.</returns>
    private static ClipEntry Add(ClipStore store, ClipCapture capture) =>
        store.Upsert(capture, ContentClassifier.Classify(capture)!, null, bumpIfExists: true)!.Entry;

    /// <summary>Adds forty texts of about a page, so that the pages around a damaged one belong to other entries.</summary>
    /// <param name="store">The store.</param>
    private static void FillAround(ClipStore store)
    {
        for (int i = 0; i < 40; i++)
        {
            Add(store, TestData.Text($"BC-TEST around {i} {new string((char)('a' + (i % 26)), 1500)}", TestData.Now.AddSeconds(i)));
        }
    }

    /// <summary>Fills a store with every kind of content, pins, groups, titles, deleted and forgotten items, state and prompts.</summary>
    /// <param name="store">The store.</param>
    private static void FillWithEveryKind(ClipStore store)
    {
        var random = new Random(5);
        string Words(int length) => "BC-TEST " + string.Concat(Enumerable.Range(0, length).Select(_ => random.Next(7) == 0 ? ' ' : (char)('a' + random.Next(26))));
        var group = store.CreateGroup("BC-TEST group", "\uE8EC", TestData.Now);
        for (int i = 0; i < 60; i++)
        {
            var bytes = new byte[2000 + random.Next(9000)];
            random.NextBytes(bytes);
            var capture = (i % 5) switch
            {
                0 or 1 => TestData.Text(Words(20 + random.Next(1500)), TestData.Now.AddMinutes(i)),
                2 => TestData.Rich(Words(200), "<b>" + Words(3000) + "</b>"),
                3 => TestData.Files($@"C:\BC-TEST\{i}.txt", $@"C:\BC-TEST\{i}b.txt"),
                _ => new ClipCapture { Formats = [new ClipFormatData(ClipFormatNames.Png, bytes)], CapturedAtUtc = TestData.Now.AddMinutes(i), Source = TestData.Notepad },
            };
            var entry = Add(store, capture);
            store.SetStateValue($"bc-test.{i % 9}", Words(50));
            _ = (i % 12) switch
            {
                1 => store.SetPinned(entry.Id, true, TestData.Now),
                2 => store.AddToGroup(entry.Id, group.Id, TestData.Now),
                3 => store.SetTitle(entry.Id, new CardTitle($"BC-TEST title {i}", TitlePlace.Start, false)) is not null,
                5 => store.Delete(entry.Id, TestData.Now),
                7 => store.Forget(entry.Id, TestData.Now) is not null,
                _ => false,
            };
        }

        Add(store, TestData.Text(Words(ContentClassifier.SearchMaxChars + 100)));
        store.IngestPrompts(
            new PromptBatch
            {
                Agent = PromptAgent.ClaudeCode,
                Kind = PromptSourceKind.ClaudeHistory,
                FileKey = "BC-TEST",
                Path = "BC-TEST",
                Checkpoint = new TailCheckpoint { Offset = 1, Length = 1 },
                Prompts = [.. Enumerable.Range(0, 20).Select(i => new AgentPrompt(PromptSourceKind.ClaudeHistory, $"k{i}", "s", "p", TestData.Now.AddMinutes(i), Words(300)))],
            },
            long.MaxValue,
            writeCheckpoint: true,
            TestData.Now);
    }

    /// <summary>Fills one page of a closed database with zeros.</summary>
    /// <param name="page">The page, from 1.</param>
    /// <param name="path">The database; <see langword="null"/> for <see cref="DatabasePath"/>.</param>
    private void ZeroPage(int page, string? path = null)
    {
        using var file = new FileStream(path ?? DatabasePath, FileMode.Open, FileAccess.Write, FileShare.None);
        file.Position = (long)(page - 1) * PageSize;
        file.Write(new byte[PageSize]);
    }

    /// <summary>Fills every page of a closed plaintext database that holds <paramref name="content"/> with zeros.</summary>
    /// <param name="content">What to look for.</param>
    private void ZeroPagesWith(byte[] content)
    {
        byte[] all = File.ReadAllBytes(DatabasePath);
        int found = 0;
        for (int page = 1; page <= all.Length / PageSize; page++)
        {
            if (all.AsSpan((page - 1) * PageSize, PageSize).IndexOf(content) >= 0)
            {
                ZeroPage(page);
                found++;
            }
        }

        Assert.True(found > 0, "No page holds the content to damage.");
    }

    /// <summary>Runs a statement on the closed plaintext database with foreign keys off, as no version of the app would.</summary>
    /// <param name="sql">The statement.</param>
    private void Raw(string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys = OFF; " + sql;
        command.ExecuteNonQuery();
    }
}
