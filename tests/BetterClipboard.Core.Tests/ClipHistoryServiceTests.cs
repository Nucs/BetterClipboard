using BetterClipboard.Core.Content;
using BetterClipboard.Core.Editing;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for the capture pipeline: rules (pause, ignore list, size), image analysis, events, imports.
/// </summary>
public sealed class ClipHistoryServiceTests : IAsyncLifetime
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();
    private readonly List<ClipChangedEventArgs> events = [];
    private CaptureRules rules = new() { Retention = RetentionPolicy.Unlimited };
    private ClipHistoryService service = null!;
    private FakeImageAnalyzer analyzer = null!;

    /// <summary>Creates and starts a service over a temp store.</summary>
    /// <returns>A completed task.</returns>
    public ValueTask InitializeAsync()
    {
        var store = new ClipStore(temp.DatabasePath);
        store.Initialize();
        analyzer = new FakeImageAnalyzer();
        service = new ClipHistoryService(store, analyzer, () => rules);
        service.Changed += (_, e) =>
        {
            lock (events)
            {
                events.Add(e);
            }
        };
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

    /// <summary>A new capture is stored and announced; a repeat is an update, not a second entry.</summary>
    [Fact]
    public async Task Capture_AddsThenUpdates()
    {
        var first = await service.AddAsync(TestData.Text("hello"));
        var second = await service.AddAsync(TestData.Text("hello", TestData.Now.AddMinutes(1)));
        Assert.NotNull(first);
        Assert.Equal(first!.Id, second!.Id);
        Assert.Equal([ClipChangeKind.Added, ClipChangeKind.Updated], Kinds());
    }

    /// <summary>Paused capture drops live copies but still accepts imports.</summary>
    [Fact]
    public async Task Pause_DropsLiveCapturesOnly()
    {
        rules = rules with { IsPaused = true };
        Assert.Null(await service.AddAsync(TestData.Text("live")));
        Assert.NotNull(await service.AddAsync(TestData.Text("import", origin: ClipOrigin.WindowsHistory)));
    }

    /// <summary>
    /// A ShareX screenshot is a new event like a live copy: pause drops it (privacy), the ignore list
    /// applies (the user can add "ShareX"), and a duplicate moves to the top.
    /// </summary>
    [Fact]
    public async Task ShareXShots_ObeyPauseIgnoreAndBump()
    {
        rules = rules with { IsPaused = true };
        Assert.Null(await service.AddAsync(TestData.ShareXShot(1)));

        rules = rules with { IsPaused = false, IgnoredProcessNames = new HashSet<string>(["ShareX"], StringComparer.OrdinalIgnoreCase) };
        Assert.Null(await service.AddAsync(TestData.ShareXShot(1)));

        rules = rules with { IgnoredProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) };
        var shot = await service.AddAsync(TestData.ShareXShot(1, TestData.Now.AddMinutes(-5)));
        await service.AddAsync(TestData.Text("newer text", TestData.Now.AddMinutes(-1)));
        var again = await service.AddAsync(TestData.ShareXShot(1, TestData.Now));
        Assert.Equal(shot!.Id, again!.Id);
        Assert.Equal(shot.Id, (await service.QueryAsync(new ClipQuery { PinnedFirst = false }, TestContext.Current.CancellationToken))[0].Id);
    }

    /// <summary>Integration state goes through the worker and reads back.</summary>
    [Fact]
    public async Task StateValues_RoundTripThroughTheWorker()
    {
        Assert.Null(await service.GetStateValueAsync("sharex.last_seen_utc"));
        await service.SetStateValueAsync("sharex.last_seen_utc", "marker");
        Assert.Equal("marker", await service.GetStateValueAsync("sharex.last_seen_utc"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SetStateValueAsync("bad name", "x"));
    }

    /// <summary>Copies from ignored apps are never recorded (name normalization included).</summary>
    [Fact]
    public async Task IgnoredApps_AreSkipped()
    {
        rules = rules with { IgnoredProcessNames = new HashSet<string>(["keepass"], StringComparer.OrdinalIgnoreCase) };
        var keepass = new SourceAppInfo("KeePass", @"C:\KeePass\KeePass.exe", "KeePass");
        Assert.Null(await service.AddAsync(TestData.Text("hunter2", source: keepass)));
        Assert.NotNull(await service.AddAsync(TestData.Text("fine")));
    }

    /// <summary>
    /// Copies that are only whitespace are not kept from any channel (a live copy, Windows' history, a formatted copy), while
    /// text with something visible in it, and blank text that carries a picture, are kept as before (CLAUDE.md §2.3). The
    /// report behind it: a single space copied by accident sat right under the newest copy and was pasted four times.
    /// </summary>
    [Fact]
    public async Task WhitespaceOnlyCopies_AreNotKept()
    {
        Assert.Null(await service.AddAsync(TestData.Text(" ")));
        Assert.Null(await service.AddAsync(TestData.Text("\r\n\t ")));
        Assert.Null(await service.AddAsync(TestData.Text(" ", origin: ClipOrigin.WindowsHistory)));
        Assert.Null(await service.AddAsync(TestData.Text("\u00A0", origin: ClipOrigin.WindowsPinned, pin: true)));
        Assert.Null(await service.AddAsync(TestData.Rich("\n", "<p></p>")));
        Assert.Empty(Kinds());

        Assert.NotNull(await service.AddAsync(TestData.Text(" kept ")));
        var picture = new ClipCapture
        {
            Formats =
            [
                new ClipFormatData(ClipFormatNames.UnicodeText, UnicodeTextCodec.Encode(" ")),
                new ClipFormatData(ClipFormatNames.Png, [9, 9, 9, 9]),
            ],
            CapturedAtUtc = TestData.Now,
            Source = TestData.Notepad,
        };
        Assert.NotNull(await service.AddAsync(picture));
        Assert.Equal(2, (await service.QueryAsync(new ClipQuery(), TestContext.Current.CancellationToken)).Count);
    }

    /// <summary>Oversized copies are skipped.</summary>
    [Fact]
    public async Task SizeLimit_IsEnforced()
    {
        rules = rules with { MaxItemBytes = 10 };
        Assert.Null(await service.AddAsync(TestData.Text("this is more than ten bytes")));
    }

    /// <summary>
    /// The finding: a picture is offered as its PNG and as the same picture uncompressed, and both together were held against
    /// the largest item allowed. A screenshot of two 4K screens (66 MB uncompressed) was dropped although its file has a few
    /// megabytes. The uncompressed twin goes first now, also beside a text; what is too large without it is still skipped,
    /// and a picture that has no PNG keeps its bitmap or is skipped as a whole.
    /// </summary>
    /// <param name="limit">The largest item in bytes.</param>
    /// <param name="formats">The formats offered, each with its size: "PNG:10 CF_DIBV5:90".</param>
    /// <param name="kept">The names of the formats stored; empty when the copy is skipped.</param>
    [Theory]
    [InlineData(100, "PNG:10 CF_DIBV5:90", "PNG CF_DIBV5")]
    [InlineData(99, "PNG:10 CF_DIBV5:90", "PNG")]
    [InlineData(10, "PNG:10 CF_DIBV5:90", "PNG")]
    [InlineData(9, "PNG:10 CF_DIBV5:90", "")]
    [InlineData(50, "image/png:10 CF_DIB:90", "image/png")]
    [InlineData(50, "CF_DIB:45 CF_DIBV5:45 PNG:10", "PNG")]
    [InlineData(50, "CF_DIBV5:90", "")]
    [InlineData(50, "CF_DIBV5:40", "CF_DIBV5")]
    [InlineData(40, "CF_UNICODETEXT:20 PNG:10 CF_DIBV5:90", "CF_UNICODETEXT PNG")]
    [InlineData(20, "CF_UNICODETEXT:20 PNG:10 CF_DIBV5:90", "")]
    public async Task SizeLimit_DropsAPicturesBitmapFirst(long limit, string formats, string kept)
    {
        rules = rules with { MaxItemBytes = limit };
        var entry = await service.AddAsync(new ClipCapture
        {
            Formats = [.. formats.Split(' ').Select(f => f.Split(':')).Select(f => new ClipFormatData(f[0], f[0] == ClipFormatNames.UnicodeText
                ? UnicodeTextCodec.Encode(new string('x', (int.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture) / 2) - 1))
                : [.. Enumerable.Range(0, int.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture)).Select(i => (byte)(i + 1))]))],
            CapturedAtUtc = TestData.Now,
            Origin = ClipOrigin.ShareX,
            Source = TestData.ShareX,
        });

        Assert.Equal(kept, entry is null ? string.Empty : string.Join(' ', (await service.GetFormatsAsync(entry.Id)).Select(f => f.Name)));
        if (entry is not null)
        {
            Assert.Equal((await service.GetFormatsAsync(entry.Id)).Sum(f => f.Data.LongLength), entry.SizeBytes);
            Assert.True(entry.SizeBytes <= limit);
        }
    }

    /// <summary>
    /// The capture without its bitmap is the same capture otherwise: every member it has, now or one day, is carried over (a
    /// forgotten one would cost a large screenshot its file, or a Windows pin its pin). Without a PNG or without a bitmap
    /// there is no such capture.
    /// </summary>
    [Fact]
    public void WithoutBitmapTwin_KeepsEverythingElse()
    {
        var capture = new ClipCapture
        {
            Formats = [new ClipFormatData(ClipFormatNames.DibV5, [1]), new ClipFormatData(ClipFormatNames.Png, [2]), new ClipFormatData("BC-TEST", [3])],
            CapturedAtUtc = TestData.Now,
            Source = TestData.ShareX,
            Origin = ClipOrigin.ShareX,
            SourceTitle = "BC-TEST title",
            File = new SourceFile(@"C:\BC-TEST\a.png", 5, TestData.Now, TestData.Now, "PNG"),
            Pin = true,
        };
        var smaller = capture.WithoutBitmapTwin()!;
        Assert.Equal([ClipFormatNames.Png, "BC-TEST"], smaller.Formats.Select(f => f.Name));
        var fresh = new ClipCapture { Formats = [] };
        foreach (var member in typeof(ClipCapture).GetProperties().Where(p => p.CanWrite && p.Name != nameof(ClipCapture.Formats)))
        {
            Assert.True(!Equals(member.GetValue(capture), member.GetValue(fresh)), $"Give {member.Name} a value of its own above, so that a lost one shows.");
            Assert.Equal(member.GetValue(capture), member.GetValue(smaller));
        }

        Assert.Null(smaller.WithoutBitmapTwin());
        Assert.Null(new ClipCapture { Formats = [capture.Formats[0]] }.WithoutBitmapTwin());
        Assert.Null(new ClipCapture { Formats = [] }.WithoutBitmapTwin());
    }

    /// <summary>Image and file capture can be switched off independently.</summary>
    [Fact]
    public async Task KindSwitches_AreHonored()
    {
        rules = rules with { CaptureImages = false, CaptureFiles = false };
        Assert.Null(await service.AddAsync(TestData.Image(1)));
        Assert.Null(await service.AddAsync(TestData.Files(@"C:\x.txt")));
    }

    /// <summary>Image captures are analyzed and the thumbnail/dimensions are persisted.</summary>
    [Fact]
    public async Task Images_AreAnalyzed()
    {
        var entry = await service.AddAsync(TestData.Image(5));
        Assert.Equal(1, analyzer.Calls);
        Assert.Equal(640, entry!.ImageWidth);
        Assert.True(entry.HasThumbnail);
    }

    /// <summary>
    /// The same picture in two encodings (e.g. a live DIB copy and a PNG from the Windows-history import)
    /// is one clip: the analyzer's pixel hash replaces the byte hash as the dedupe key.
    /// </summary>
    [Fact]
    public async Task Images_DedupeByPixels()
    {
        analyzer.PixelHash = "same-pixels";
        var first = await service.AddAsync(TestData.Image(1));
        var second = await service.AddAsync(TestData.Image(2));
        Assert.Equal(first!.Id, second!.Id);
        Assert.Equal(2, second.UseCount);
    }

    /// <summary>A failing analyzer costs only the thumbnail, never the clip.</summary>
    [Fact]
    public async Task AnalyzerFailure_StillStoresImage()
    {
        analyzer.Throw = true;
        var entry = await service.AddAsync(TestData.Image(6));
        Assert.NotNull(entry);
        Assert.False(entry!.HasThumbnail);
    }

    /// <summary>Batch imports raise one reset and report how many entries were new.</summary>
    [Fact]
    public async Task Import_RaisesSingleReset()
    {
        await service.AddAsync(TestData.Text("already here"));
        events.Clear();
        int created = await service.ImportAsync(
        [
            TestData.Text("already here", origin: ClipOrigin.WindowsHistory),
            TestData.Text("from windows", origin: ClipOrigin.WindowsHistory),
            TestData.Text("pinned in windows", origin: ClipOrigin.WindowsPinned, pin: true),
        ]);
        Assert.Equal(2, created);
        Assert.Equal([ClipChangeKind.Reset], Kinds());
        var pinned = await service.QueryAsync(new ClipQuery { Filter = ClipFilter.Pinned }, TestContext.Current.CancellationToken);
        Assert.Equal("pinned in windows", pinned.Single().Preview);
    }

    /// <summary>User mutations are applied in order and announced.</summary>
    [Fact]
    public async Task Mutations_AreSerializedAndAnnounced()
    {
        var entry = (await service.AddAsync(TestData.Text("mutate me")))!;
        await service.SetPinnedAsync(entry.Id, true);
        await service.MarkUsedAsync(entry.Id);
        await service.DeleteAsync(entry.Id);
        Assert.Equal([ClipChangeKind.Added, ClipChangeKind.Updated, ClipChangeKind.Updated, ClipChangeKind.Removed], Kinds());
        Assert.Empty(await service.QueryAsync(new ClipQuery(), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// The use of several entries is announced entry by entry, the one used longest ago first and with its new time, never as
    /// a reset: an open panel updates its cards in place. An entry deleted meanwhile is not announced.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task MarkUsed_OfSeveral_AnnouncesEveryEntry()
    {
        var stored = new List<ClipEntry>();
        foreach (string text in (string[])["a", "b", "c", "d"])
        {
            stored.Add((await service.AddAsync(TestData.Text(text, TestData.Now.AddMinutes(stored.Count))))!);
        }

        await service.DeleteAsync(stored[1].Id);
        lock (events)
        {
            events.Clear();
        }

        await service.MarkUsedAsync([stored[3].Id, stored[1].Id, stored[0].Id]);

        lock (events)
        {
            Assert.Equal([(ClipChangeKind.Updated, "a"), (ClipChangeKind.Updated, "d")], events.Select(e => (e.Kind, e.Entry!.Preview)));
            Assert.All(events, e => Assert.True(e.Entry!.LastUsedUtc > stored[3].LastUsedUtc));
        }

        Assert.Equal("dac", string.Concat((await service.QueryAsync(new ClipQuery(), TestContext.Current.CancellationToken)).Select(entry => entry.Preview)));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.MarkUsedAsync(null!));
    }

    /// <summary>
    /// Several entries asked for at once come back in the order asked, without the deleted ones: how the panel finds out which of
    /// its selected cards survived a change that names none.
    /// </summary>
    [Fact]
    public async Task GetEntries_LeavesOutWhatIsGone()
    {
        var first = (await service.AddAsync(TestData.Text("BC-TEST first")))!;
        var second = (await service.AddAsync(TestData.Text("BC-TEST second")))!;
        var third = (await service.AddAsync(TestData.Text("BC-TEST third")))!;
        await service.DeleteAsync(second.Id);
        Assert.Equal([third.Id, first.Id], (await service.GetEntriesAsync([third.Id, second.Id, first.Id])).Select(entry => entry.Id));
        Assert.Empty(await service.GetEntriesAsync([]));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.GetEntriesAsync(null!));
    }

    /// <summary>
    /// Several entries deleted at once are each announced and each kept out of an import, as after deleting one; ids that are
    /// gone or named twice change nothing.
    /// </summary>
    [Fact]
    public async Task DeleteSeveral_IsLikeDeletingEach()
    {
        var first = (await service.AddAsync(TestData.Text("BC-TEST first")))!;
        var kept = (await service.AddAsync(TestData.Text("BC-TEST kept")))!;
        var third = (await service.AddAsync(TestData.Text("BC-TEST third")))!;
        events.Clear();

        Assert.Equal(2, await service.DeleteEachAsync([third.Id, first.Id, third.Id, 99_999]));
        Assert.Equal([ClipChangeKind.Removed, ClipChangeKind.Removed], Kinds());
        Assert.Equal([third.Id, first.Id], events.Select(e => e.EntryId!.Value));
        Assert.Equal([kept.Id], (await service.QueryAsync(new ClipQuery(), TestContext.Current.CancellationToken)).Select(entry => entry.Id));

        // Windows' own history still has them: the tombstones keep them from coming back.
        Assert.Equal(0, await service.ImportAsync([TestData.Text("BC-TEST first", origin: ClipOrigin.WindowsHistory), TestData.Text("BC-TEST third", origin: ClipOrigin.WindowsHistory)]));
        Assert.Equal(0, await service.DeleteEachAsync([]));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.DeleteEachAsync(null!));
    }

    /// <summary>
    /// Several entries pinned at once are each announced as they are now, those that were pinned already keep the time of their
    /// pin, and unpinning them all works the same way.
    /// </summary>
    [Fact]
    public async Task PinSeveral_IsLikePinningEach()
    {
        var first = (await service.AddAsync(TestData.Text("BC-TEST first")))!;
        var second = (await service.AddAsync(TestData.Text("BC-TEST second")))!;
        await service.SetPinnedAsync(second.Id, true);
        events.Clear();

        Assert.Equal(2, await service.SetPinnedEachAsync([first.Id, second.Id, 99_999], true));
        Assert.Equal([ClipChangeKind.Updated, ClipChangeKind.Updated], Kinds());
        Assert.All(events, e => Assert.True(e.Entry!.IsPinned));

        Assert.Equal(2, await service.SetPinnedEachAsync([first.Id, second.Id], false));
        Assert.All(await service.GetEntriesAsync([first.Id, second.Id]), entry => Assert.False(entry.IsPinned));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.SetPinnedEachAsync(null!, true));
    }

    /// <summary>Retention runs after every new entry.</summary>
    [Fact]
    public async Task Retention_AppliesOnCapture()
    {
        rules = rules with { Retention = new RetentionPolicy(2, null, 0) };
        for (int i = 0; i < 4; i++)
        {
            await service.AddAsync(TestData.Text($"t{i}", TestData.Now.AddMinutes(i)));
        }

        Assert.Equal(["t3", "t2"], (await service.QueryAsync(new ClipQuery(), TestContext.Current.CancellationToken)).Select(e => e.Preview));
    }

    /// <summary>
    /// A state write queued before the service stops is written, because the history drains its queue when it is disposed;
    /// one asked for after is refused at once. The app's exit relies on the first half to keep an open editor's unsaved change
    /// (it queues the draft before anything stops, CLAUDE.md §2.71), and the second half is what lost it before: the editor
    /// closed after the history had stopped.
    /// </summary>
    [Fact]
    public async Task StateWrite_QueuedBeforeDispose_IsWritten_OneAfterIsRefused()
    {
        // Not awaited before the dispose: the exit queues the draft and goes on stopping the app.
        var queued = service.SetStateValueAsync(EditDrafts.StateName, "BC-TEST draft");
        await service.DisposeAsync();
        await queued;

        var late = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SetStateValueAsync(EditDrafts.StateName, "BC-TEST late"));
        Assert.Contains("shutting down", late.Message, StringComparison.Ordinal);

        var reopened = new ClipStore(temp.DatabasePath);
        reopened.Initialize();
        Assert.Equal("BC-TEST draft", reopened.GetStateValue(EditDrafts.StateName));
    }

    /// <summary>Queued work fails fast after shutdown instead of hanging.</summary>
    [Fact]
    public async Task AfterDispose_OperationsFail()
    {
        await service.DisposeAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.AddAsync(TestData.Text("late")));
        Assert.False(service.TryEnqueueCapture(TestData.Text("late")));
    }

    /// <summary>Snapshot of the recorded event kinds.</summary>
    /// <returns>The kinds in order.</returns>
    private List<ClipChangeKind> Kinds()
    {
        lock (events)
        {
            return events.Select(e => e.Kind).ToList();
        }
    }

    /// <summary>Deterministic analyzer: 640×480 with a tiny thumbnail, or throws on demand.</summary>
    private sealed class FakeImageAnalyzer : IImageAnalyzer
    {
        /// <summary>Number of analyze calls.</summary>
        public int Calls { get; private set; }

        /// <summary>When set, analysis throws.</summary>
        public bool Throw { get; set; }

        /// <summary>Pixel hash to report (simulates "same pixels, different encoding").</summary>
        public string? PixelHash { get; set; }

        /// <inheritdoc />
        public Task<ImageAnalysis?> AnalyzeAsync(ClipCapture capture, CancellationToken cancellationToken)
        {
            Calls++;
            if (Throw)
            {
                throw new InvalidDataException("corrupt bitmap");
            }

            return Task.FromResult<ImageAnalysis?>(new ImageAnalysis(640, 480, [0x89, 0x50], PixelHash));
        }
    }
}
