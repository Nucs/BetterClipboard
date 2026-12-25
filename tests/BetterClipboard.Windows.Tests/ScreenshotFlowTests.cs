using System.Collections.Concurrent;
using System.Runtime.InteropServices.WindowsRuntime;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Storage;
using BetterClipboard.Windows.Imaging;
using BetterClipboard.Windows.Integrations;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// No saved screenshot is ever left behind, and none comes twice, whatever interrupts its way into the history: the same tests
/// for ShareX's flow and Windows' own, over real files and a real history (CLAUDE.md §2.10, §2.22).
/// </summary>
/// <remarks>
/// What was dealt with was one time, the newest screenshot's. Whatever was older and still under way then - the rest of a
/// catch-up, a file somebody held, one the history could not store for a moment - was behind that time and never looked at
/// again, also not by the next start (2026-12-23).
/// </remarks>
public sealed class ScreenshotFlowTests : IAsyncLifetime
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "BetterClipboard.Tests", Guid.NewGuid().ToString("N"));
    private string folder = null!;
    private ClipHistoryService history = null!;

    /// <summary>When set, the history fails for everything it is given, as with a full drive.</summary>
    private volatile bool historyFails;

    /// <summary>Which of the two flows a test runs: they are twins, and what holds for one must hold for the other.</summary>
    public enum Flow
    {
        /// <summary>ShareX's screenshots (<see cref="ShareXIntegration"/>).</summary>
        ShareX,

        /// <summary>Snipping Tool's and Win+PrtScn's (<see cref="WindowsScreenshotsIntegration"/>).</summary>
        Windows,
    }

    /// <summary>Creates the folder and a history over a temp store, with the real image analyzer.</summary>
    /// <returns>A completed task.</returns>
    /// <exception cref="IOException">Never out of here: what the history throws while a test has it fail.</exception>
    public ValueTask InitializeAsync()
    {
        folder = Directory.CreateDirectory(Path.Combine(temp, "Above", "Screenshots")).FullName;
        var store = new ClipStore(Path.Combine(temp, "history.db"));
        store.Initialize();
        var rules = new CaptureRules { Retention = RetentionPolicy.Unlimited };
        history = new ClipHistoryService(store, new WinRtImageAnalyzer(), () => historyFails ? throw new IOException("BC-TEST") : rules);
        history.Start();
        return ValueTask.CompletedTask;
    }

    /// <summary>Stops the history and deletes the temp tree.</summary>
    /// <returns>A task.</returns>
    public async ValueTask DisposeAsync()
    {
        await history.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(temp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    /// <summary>
    /// The PC is shut down (or BetterClipboard restarts) while screenshots of the time it was off still come in, and a new one
    /// was taken meanwhile: the rest comes at the next start, and nothing that was there already comes again, not even one the
    /// user has deleted since.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    /// <exception cref="OperationCanceledException">Never out of the test: what makes the flow stand still.</exception>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task ExitInTheMiddleOfACatchUp_LeavesNothingBehind_AndBringsNothingBack(Flow flow)
    {
        const int saved = 12;
        await using (var first = Create(flow))
        {
            await first.StartAsync();
        }

        await Task.Delay(50, TestContext.Current.CancellationToken);
        var absent = DateTime.UtcNow;
        for (int i = 1; i <= saved; i++)
        {
            await SaveAsync(i, absent.AddMilliseconds(i));
        }

        // Each file takes a moment, so the new screenshot comes in between; after it the flow stands still until the exit.
        using var stopHere = new ManualResetEventSlim();
        using var stands = new ManualResetEventSlim();
        long deleted;
        await using (var second = Create(flow, () =>
        {
            Thread.Sleep(60);
            if (stopHere.IsSet)
            {
                stands.Set();
                Thread.Sleep(100);
                throw new OperationCanceledException("BC-TEST");
            }

            return long.MaxValue;
        }))
        {
            await second.StartAsync();
            await UntilAsync(async () => (await StoredAsync(flow)).Count >= 2);
            await SaveAsync(100, DateTime.UtcNow);
            await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(100)));
            stopHere.Set();
            Assert.True(stands.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            Assert.True((await StoredAsync(flow)).Count < saved, "The catch-up was over already.");
            deleted = (await EntriesAsync(flow)).Single(entry => Path.GetFileName(entry.File!.Path) == Name(100)).Id;
            await history.DeleteAsync(deleted);
        }

        await using var third = Create(flow);
        await third.StartAsync();
        await UntilAsync(async () => (await StoredAsync(flow)).Count >= saved);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.Equal(Enumerable.Range(1, saved).Select(Name).Order(), (await StoredAsync(flow)).Order());
    }

    /// <summary>
    /// The history cannot take a screenshot for a moment (a full drive, a repair), and takes the next one: the first one comes
    /// as well, by itself.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task AScreenshotTheHistoryCouldNotTake_ComesLater(Flow flow)
    {
        await using var running = Create(flow);
        await running.StartAsync();
        historyFails = true;
        await SaveAsync(1, DateTime.UtcNow);
        await Task.Delay(1_000, TestContext.Current.CancellationToken);
        historyFails = false;
        await SaveAsync(2, DateTime.UtcNow);
        await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(2)));
        await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(1)), seconds: 20);
    }

    /// <summary>The same with an exit in between: what could not be stored is known to be owed at the next start.</summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task AScreenshotTheHistoryCouldNotTake_ComesAtTheNextStart(Flow flow)
    {
        await using (var running = Create(flow))
        {
            await running.StartAsync();
            using (ShareXScreenshotWatcherTests.SaveHeld(Path.Combine(folder, Name(1)), await ShareXScreenshotWatcherTests.PngAsync(9, 9, 1)))
            {
                await Task.Delay(500, TestContext.Current.CancellationToken);
                await SaveAsync(2, DateTime.UtcNow);
                await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(2)));
                await running.DisposeAsync();
            }
        }

        await using var next = Create(flow);
        await next.StartAsync();
        await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(1)));
        Assert.Equal([Name(1), Name(2)], (await StoredAsync(flow)).Order());
    }

    /// <summary>
    /// Another program holds a screenshot (a scanner, a backup, an editor): the next one is in at once, where it used to wait
    /// ten seconds for the first, and the first comes as soon as it is let go. That it is not forgotten either when that takes
    /// long is tested at the watchers, which can be told to be impatient.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task AHeldScreenshot_HoldsUpNobody_AndComesOnceItIsFree(Flow flow)
    {
        await using var running = Create(flow);
        await running.StartAsync();
        using (ShareXScreenshotWatcherTests.SaveHeld(Path.Combine(folder, Name(1)), await ShareXScreenshotWatcherTests.PngAsync(9, 9, 1)))
        {
            await Task.Delay(500, TestContext.Current.CancellationToken);
            await SaveAsync(2, DateTime.UtcNow);
            await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(2)), seconds: 5);
            Assert.DoesNotContain(Name(1), await StoredAsync(flow));
        }

        await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(1)));
    }

    /// <summary>
    /// The history can store nothing for a while, just when a start brings in what was saved meanwhile: all of it comes once
    /// it can again, by itself, and each only once.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task ACatchUp_TheHistoryCannotTake_IsNotLost(Flow flow)
    {
        await using (var first = Create(flow))
        {
            await first.StartAsync();
        }

        await Task.Delay(50, TestContext.Current.CancellationToken);
        var absent = DateTime.UtcNow;
        for (int i = 1; i <= 15; i++)
        {
            await SaveAsync(i, absent.AddMilliseconds(i));
        }

        historyFails = true;
        await using var second = Create(flow);
        await second.StartAsync();
        await Task.Delay(1_000, TestContext.Current.CancellationToken);
        await SaveAsync(16, DateTime.UtcNow);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.Empty(await StoredAsync(flow));
        historyFails = false;
        await SaveAsync(17, DateTime.UtcNow);
        await UntilAsync(async () => (await StoredAsync(flow)).Count == 17, seconds: 20);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.All(await EntriesAsync(flow), entry => Assert.Equal(1, entry.UseCount));
    }

    /// <summary>
    /// Two different screenshots of the same size, saved in the same instant (Windows' clock stands still for up to 16 ms, an
    /// SD card's for two seconds), are two: live, and at the next start.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task TwinsOfOneInstant_AreTwo(Flow flow)
    {
        await using (var first = Create(flow))
        {
            await first.StartAsync();
            SaveTwins(1, 2, DateTime.UtcNow);
            await UntilAsync(async () => (await StoredAsync(flow)).SetEquals([Twin(1), Twin(2)]));
        }

        SaveTwins(3, 4, DateTime.UtcNow);
        await using var second = Create(flow);
        await second.StartAsync();
        await UntilAsync(async () => (await StoredAsync(flow)).SetEquals([Twin(1), Twin(2), Twin(3), Twin(4)]));

        static string Twin(int number) => $"BC-TEST Twin ({number}).bmp";

        // Bitmaps: pictures of the same width and height are files of the same size.
        void SaveTwins(byte one, byte other, DateTime written)
        {
            foreach (byte number in (byte[])[one, other])
            {
                var pixels = new byte[12 * 12 * 4];
                Array.Fill(pixels, (byte)(number * 40));
                File.WriteAllBytes(Path.Combine(folder, Twin(number)), DibImage.ToBmpFile(DibImage.CreateDibV5(pixels, 12, 12)));
            }

            foreach (byte number in (byte[])[one, other])
            {
                File.SetLastWriteTimeUtc(Path.Combine(folder, Twin(number)), written);
            }
        }
    }

    /// <summary>
    /// The PC's clock was wrong for a moment (another system ran on it, and set the clock its own way): a screenshot from
    /// tomorrow must not hide the ones of today from the next start.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task AScreenshotFromTomorrow_HidesNothing(Flow flow)
    {
        await using (var first = Create(flow))
        {
            await first.StartAsync();
            await SaveAsync(1, DateTime.UtcNow.AddDays(1));
            await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(1)));
        }

        await SaveAsync(2, DateTime.UtcNow);
        await using var second = Create(flow);
        await second.StartAsync();
        await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(2)));
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.All(await EntriesAsync(flow), entry => Assert.Equal(1, entry.UseCount));
    }

    /// <summary>
    /// The user deleted cards and went on tidying up: the folder was moved away, files in it renamed and copied, and it came
    /// back. The look for what was missed meanwhile brings none of the deleted ones back, under no name.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task DeletedCards_StayDeleted_WhateverBecomesOfTheirFiles(Flow flow)
    {
        await using var running = Create(flow);
        await running.StartAsync();
        await SaveAsync(1, DateTime.UtcNow);
        await SaveAsync(2, DateTime.UtcNow.AddMilliseconds(20));
        await UntilAsync(async () => (await StoredAsync(flow)).Count == 2);
        foreach (var entry in await EntriesAsync(flow))
        {
            await history.DeleteAsync(entry.Id);
        }

        string away = Path.Combine(temp, "Away");
        Directory.Move(folder, away);
        await UntilAsync(() => Task.FromResult(!running.IsWatching()));
        File.Move(Path.Combine(away, Name(1)), Path.Combine(away, Name(11)));
        File.Copy(Path.Combine(away, Name(2)), Path.Combine(away, Name(12)));
        Directory.Move(away, folder);
        await UntilAsync(() => Task.FromResult(running.IsWatching()));
        await SaveAsync(3, DateTime.UtcNow);
        await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(3)));
        await Task.Delay(700, TestContext.Current.CancellationToken);
        Assert.Equal([Name(3)], await StoredAsync(flow));
    }

    /// <summary>
    /// A power cut can come at any moment, and nothing is written after it. So whatever the store says at any moment is true:
    /// every screenshot it counts as dealt with is in the history. Read again and again while a catch-up runs and new ones are
    /// saved in between, one of which somebody holds.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task WhatTheStoreSays_IsTrue_AtAnyMoment(Flow flow)
    {
        string mark = flow == Flow.ShareX ? "sharex.last_seen_utc" : "screenshots.last_seen_utc", beyond = flow == Flow.ShareX ? "sharex.dealt_with" : "screenshots.dealt_with";
        await using (var first = Create(flow))
        {
            await first.StartAsync();
        }

        await Task.Delay(50, TestContext.Current.CancellationToken);
        var absent = DateTime.UtcNow;
        for (int i = 1; i <= 40; i++)
        {
            await SaveAsync(i, absent.AddMilliseconds(i));
        }

        await using var second = Create(flow, () =>
        {
            Thread.Sleep(15); // a file takes a moment, so there is something to see
            return long.MaxValue;
        });
        await second.StartAsync();
        int pages = 0, lists = 0;
        bool done = false;
        var reader = Task.Run(async () =>
        {
            while (!Volatile.Read(ref done))
            {
                // The page first, then the history: what was stored in between is no matter.
                var at = DateTimeOffset.Parse((await history.GetStateValueAsync(mark))!, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal);
                var kept = LedgerPage.ParseBeyond(await history.GetStateValueAsync(beyond)).ToHashSet();
                var stored = await StoredAsync(flow);
                foreach (var path in Directory.EnumerateFiles(folder, "*.png"))
                {
                    var stamp = FileStamp.Of(new FileInfo(path));
                    bool claimed = stamp.WrittenTicks > absent.Ticks && (stamp.WrittenUtc <= at || kept.Any(s => s.HasTimeAndSizeOf(stamp)));
                    Assert.True(!claimed || stored.Contains(Path.GetFileName(path)), $"{Path.GetFileName(path)} is not there, and the store says it is dealt with.");
                }

                pages++;
                lists += kept.Count > 0 ? 1 : 0;
                await Task.Delay(5, TestContext.Current.CancellationToken);
            }
        }, TestContext.Current.CancellationToken);

        using (ShareXScreenshotWatcherTests.SaveHeld(Path.Combine(folder, Name(60)), await ShareXScreenshotWatcherTests.PngAsync(9, 9, 60)))
        {
            for (int i = 61; i <= 66; i++)
            {
                await SaveAsync(i, DateTime.UtcNow);
                await Task.Delay(100, TestContext.Current.CancellationToken);
            }

            await UntilAsync(async () => (await StoredAsync(flow)).Count == 46);
            await Task.Delay(300, TestContext.Current.CancellationToken);
        }

        await UntilAsync(async () => (await StoredAsync(flow)).Count == 47);
        await UntilAsync(async () => string.IsNullOrEmpty(await history.GetStateValueAsync(beyond)));
        Volatile.Write(ref done, true);
        await reader;
        Assert.InRange(pages, 10, int.MaxValue);
        Assert.InRange(lists, 1, int.MaxValue);
    }

    /// <summary>
    /// Off means off: what is under way when the user turns the import off does not bring the marker back, or turning it on
    /// again would import what was saved meanwhile.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task TurnedOff_InTheMiddle_IsOff(Flow flow)
    {
        string[] names = flow == Flow.ShareX ? ["sharex.last_seen_utc", "sharex.dealt_with"] : ["screenshots.last_seen_utc", "screenshots.dealt_with"];
        await using var running = Create(flow);
        await running.StartAsync();
        for (int round = 0; round < 5; round++)
        {
            for (int i = 0; i < 4; i++)
            {
                await SaveAsync((round * 10) + i, DateTime.UtcNow);
            }

            await UntilAsync(async () => (await StoredAsync(flow)).Any(name => name.Contains($"({round * 10}", StringComparison.Ordinal)));
            await running.SetAsync(false);
            foreach (var name in names)
            {
                Assert.True(string.IsNullOrEmpty(await history.GetStateValueAsync(name)));
            }

            await Task.Delay(150, TestContext.Current.CancellationToken);
            foreach (var name in names)
            {
                Assert.True(string.IsNullOrEmpty(await history.GetStateValueAsync(name)), "It came back.");
            }

            await running.SetAsync(true);
            Assert.False(string.IsNullOrEmpty(await history.GetStateValueAsync(names[0])));
        }
    }

    /// <summary>
    /// Events are lost again and again (a network folder that comes and goes) while the look for what was missed runs: one more
    /// look follows for all of them, not one each, and never two at a time.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task ManyInterruptions_AreOneMoreLook(Flow flow)
    {
        using var go = new ManualResetEventSlim();
        int looks = 0;
        await using var running = Create(flow, catchUpLimit: () =>
        {
            if (Interlocked.Increment(ref looks) == 2)
            {
                go.Wait(TimeSpan.FromSeconds(20));
            }

            return 0;
        });

        // The first look is the start's own, on a mark that is there already.
        await using (var before = Create(flow))
        {
            await before.StartAsync();
        }

        await running.StartAsync();
        await UntilAsync(() => Task.FromResult(Volatile.Read(ref looks) == 1));
        for (int i = 0; i < 15; i++)
        {
            ShareXScreenshotWatcherTests.DeleteFolder(folder);
            await UntilAsync(() => Task.FromResult(!running.IsWatching()));
            Directory.CreateDirectory(folder);
            await UntilAsync(() => Task.FromResult(running.IsWatching()));
        }

        await SaveAsync(1, DateTime.UtcNow);
        await UntilAsync(() => Task.FromResult(Volatile.Read(ref looks) >= 2));
        int before15 = Volatile.Read(ref looks);
        go.Set();
        await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(1)));
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.Equal(2, before15);
        Assert.InRange(Volatile.Read(ref looks), 2, 3);
    }

    /// <summary>
    /// A picture with something behind its end is a picture: Snipping Tool itself once left the rest of the larger picture it
    /// had saved over, and some programs add notes of their own. Windows' flow used to take it for one that is still being
    /// written, and gave it up.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <param name="extension">The file's kind.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX, ".png")]
    [InlineData(Flow.Windows, ".png")]
    [InlineData(Flow.ShareX, ".jpg")]
    [InlineData(Flow.Windows, ".jpg")]
    [InlineData(Flow.ShareX, ".gif")]
    [InlineData(Flow.Windows, ".gif")]
    public async Task SomethingBehindThePicture_IsNoReasonToGiveItUp(Flow flow, string extension)
    {
        var delivered = new ConcurrentQueue<ClipCapture>();
        using var watcher = Watch(flow, delivered);
        byte[] picture = await ConvertAsync(await ShareXScreenshotWatcherTests.PngAsync(30, 20, 5), extension);
        await File.WriteAllBytesAsync(Path.Combine(folder, "BC-TEST behind" + extension), [.. picture, .. new byte[900]], TestContext.Current.CancellationToken);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => !delivered.IsEmpty);
        await Task.Delay(Patience, TestContext.Current.CancellationToken);
        Assert.Equal((30, 20), SizeOf(Assert.Single(delivered)));
    }

    /// <summary>
    /// A picture in any format that says where it ends is all there with its last byte and not one earlier, wherever it is
    /// cut off, and whatever lies behind it makes no difference.
    /// </summary>
    /// <param name="extension">The format.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(".png")]
    [InlineData(".jpg")]
    [InlineData(".gif")]
    [InlineData(".bmp")]
    public async Task EveryPicture_IsAllThere_WithItsLastByte(string extension)
    {
        byte[] picture = await ConvertAsync(await ShareXScreenshotWatcherTests.PngAsync(37, 23, 8), extension);
        string name = "BC-TEST" + extension;
        for (int length = 0; length < picture.Length; length++)
        {
            Assert.False(WindowsScreenshots.LooksComplete(picture.AsSpan(0, length), name), $"{length:N0} of {picture.Length:N0} bytes");
        }

        Assert.True(WindowsScreenshots.LooksComplete(picture, name));
        foreach (byte behind in (byte[])[0, 0x3B, 0xD9, 0xFF])
        {
            Assert.True(WindowsScreenshots.LooksComplete([.. picture, .. Enumerable.Repeat(behind, 700)], name));
        }
    }

    /// <summary>
    /// A screenshot that is written slowly, with pauses, by a program that keeps it open: longer than a file is waited for
    /// whose end is missing. No half picture ever comes, although a decoder would take it, and the whole one comes once.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <param name="extension">The file's kind: one that says where it ends, and one that does not.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX, ".png")]
    [InlineData(Flow.Windows, ".png")]
    [InlineData(Flow.ShareX, ".tif")]
    [InlineData(Flow.Windows, ".tif")]
    public async Task ASlowWriter_IsWaitedFor_AndNoHalfPictureComes(Flow flow, string extension)
    {
        var delivered = new ConcurrentQueue<ClipCapture>();
        using var watcher = Watch(flow, delivered);

        // Of a TIFF the last bytes are left to the end: a decoder takes the file without them, so only its writer can tell.
        byte[] png = await ShareXScreenshotWatcherTests.PngAsync(300, 200, 6);
        byte[] whole = extension == ".tif" ? [.. await ConvertAsync(png, extension), .. new byte[2_000]] : png;
        int first = extension == ".tif" ? whole.Length - 1_000 : whole.Length / 2;
        await using (var writer = new FileStream(Path.Combine(folder, "BC-TEST slow" + extension), FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite))
        {
            writer.Write(whole, 0, first);
            writer.Flush(flushToDisk: true);
            await Task.Delay(Patience * 2.5, TestContext.Current.CancellationToken);
            Assert.Empty(delivered);
            writer.Write(whole, first, whole.Length - first);
        }

        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => !delivered.IsEmpty);
        await Task.Delay(Patience, TestContext.Current.CancellationToken);
        var capture = Assert.Single(delivered);
        Assert.Equal((300, 200), SizeOf(capture));
        Assert.Equal(whole.Length, capture.File!.SizeBytes);
    }

    /// <summary>
    /// A writer may close its file between two parts (Windows' own StorageFile does). Where the format does not say where it
    /// ends, the file has to hold still for a while, although nobody has it open and a decoder would take it.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task AWriterThatLetsGoInBetween_IsWaitedFor(Flow flow)
    {
        var delivered = new ConcurrentQueue<ClipCapture>();
        using var watcher = Watch(flow, delivered, still: TimeSpan.FromSeconds(2));
        string path = Path.Combine(folder, "BC-TEST parts.tif");
        byte[] whole = [.. await ConvertAsync(await ShareXScreenshotWatcherTests.PngAsync(40, 30, 7), ".tif"), .. new byte[2_000]];
        await File.WriteAllBytesAsync(path, whole[..^1_000], TestContext.Current.CancellationToken);
        await Task.Delay(700, TestContext.Current.CancellationToken);
        Assert.Empty(delivered);
        await File.AppendAllBytesAsync(path, whole[^1_000..], TestContext.Current.CancellationToken);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => !delivered.IsEmpty);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(whole.Length, Assert.Single(delivered).File!.SizeBytes);
    }

    /// <summary>
    /// What the reader hands out is one version, bytes and time together: a file that was saved again since it was looked at
    /// does not count, also when it is as long as before, and neither does one that is gone or empty; one that nobody may
    /// read is held by somebody.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TheReader_TakesNoVersionForAnother()
    {
        string path = Path.Combine(folder, Name(1));
        byte[] first = await ShareXScreenshotWatcherTests.PngAsync(20, 20, 1), second = [.. first[..^30], 0, .. first[^29..]];
        await File.WriteAllBytesAsync(path, first, TestContext.Current.CancellationToken);
        var known = new FileInfo(path);
        Assert.Equal(first.Length, known.Length);

        var (bytes, look) = await ReadAsync(known);
        Assert.Equal(first, bytes);
        Assert.Equal((ScreenshotOutcome.Ready, FileStamp.Of(new FileInfo(path)).WithContent(first)), (look.Outcome, look.Stamp));

        // Saved again with the same length, a moment later.
        File.WriteAllBytes(path, second);
        File.SetLastWriteTimeUtc(path, known.LastWriteTimeUtc.AddMilliseconds(5));
        (bytes, look) = await ReadAsync(Stale(first.Length));
        Assert.Null(bytes);
        Assert.Equal(ScreenshotOutcome.Incomplete, look.Outcome);
        (bytes, look) = await ReadAsync(new FileInfo(path));
        Assert.Equal(second, bytes);

        await using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            (bytes, look) = await ReadAsync(new FileInfo(path));
            Assert.Null(bytes);
            Assert.Equal(ScreenshotOutcome.Locked, look.Outcome);
        }

        File.WriteAllBytes(path, []);
        (bytes, look) = await ReadAsync(new FileInfo(path));
        Assert.Null(bytes);
        Assert.Equal(ScreenshotOutcome.Incomplete, look.Outcome);

        // As it was before it was saved again.
        FileInfo Stale(long length)
        {
            File.SetLastWriteTimeUtc(path, known.LastWriteTimeUtc);
            var info = new FileInfo(path);
            Assert.Equal(length, info.Length);
            File.SetLastWriteTimeUtc(path, known.LastWriteTimeUtc.AddMilliseconds(5));
            return info;
        }

        // A turn like the watchers get it.
        async Task<(byte[]? Bytes, ScreenshotLook Look)> ReadAsync(FileInfo info)
        {
            var read = new TaskCompletionSource<(byte[]?, ScreenshotLook)>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var paths = new SettledPaths(TimeSpan.Zero, new FileLedger(DateTimeOffset.UtcNow), async turn =>
            {
                read.SetResult(await ScreenshotReader.ReadAsync(info, turn, TimeSpan.FromMilliseconds(50), CancellationToken.None));
                return true;
            });
            paths.Touch(path);
            return await read.Task;
        }
    }

    /// <summary>
    /// A file that is saved over and over, always with the same size, arrives as it was saved last, whatever moment it was
    /// read at: a version is never taken for the one that was read just before it.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task SavedOverAndOver_TheLastVersionComes(Flow flow)
    {
        var delivered = new ConcurrentQueue<ClipCapture>();
        using var watcher = Watch(flow, delivered);
        string path = Path.Combine(folder, "BC-TEST again.bmp");
        var random = new Random(9);
        for (int round = 0; round < 25; round++)
        {
            byte color = 0;
            for (int save = random.Next(1, 7); save > 0; save--)
            {
                color = (byte)((round * 8) + save);
                await using (var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                {
                    file.Write(Bmp(color));
                }

                await Task.Delay(random.Next(5, 60), TestContext.Current.CancellationToken);
            }

            await ShareXScreenshotWatcherTests.WaitUntilAsync(() => delivered.LastOrDefault() is { } last && last.Formats.Single(format => format.Name == ClipFormatNames.DibV5).Data[^4] == color);
        }

        // 400 x 300 pixels of one color, 24 bits each: every version is as long as the others.
        static byte[] Bmp(byte color)
        {
            const int width = 400, height = 300, stride = width * 3;
            byte[] bytes = new byte[54 + (stride * height)];
            bytes[0] = (byte)'B';
            bytes[1] = (byte)'M';
            BitConverter.TryWriteBytes(bytes.AsSpan(2), bytes.Length);
            BitConverter.TryWriteBytes(bytes.AsSpan(10), 54);
            BitConverter.TryWriteBytes(bytes.AsSpan(14), 40);
            BitConverter.TryWriteBytes(bytes.AsSpan(18), width);
            BitConverter.TryWriteBytes(bytes.AsSpan(22), height);
            BitConverter.TryWriteBytes(bytes.AsSpan(26), (short)1);
            BitConverter.TryWriteBytes(bytes.AsSpan(28), (short)24);
            bytes.AsSpan(54).Fill(color);
            return bytes;
        }
    }

    /// <summary>
    /// The folder is replaced by one with screenshots in it (moved in as a whole, so nothing tells of them) while the look for
    /// missed files is in the middle of a file and has its list already: there is another look for these, by itself.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task AnInterruption_DuringALook_HasALookOfItsOwn(Flow flow)
    {
        await using (var first = Create(flow))
        {
            await first.StartAsync();
        }

        await Task.Delay(50, TestContext.Current.CancellationToken);
        await SaveAsync(1, DateTime.UtcNow);
        using var inTheMiddle = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        await using var second = Create(flow, () =>
        {
            inTheMiddle.Set();
            go.Wait(TimeSpan.FromSeconds(20));
            return long.MaxValue;
        });
        await second.StartAsync();
        Assert.True(inTheMiddle.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        string made = Directory.CreateDirectory(Path.Combine(temp, "Made")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(made, Name(2)), await ShareXScreenshotWatcherTests.PngAsync(9, 9, 2), TestContext.Current.CancellationToken);
        Directory.Move(folder, Path.Combine(temp, "Away"));
        await UntilAsync(() => Task.FromResult(!second.IsWatching()));
        Directory.Move(made, folder);
        await UntilAsync(() => Task.FromResult(second.IsWatching()));
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(Name(2), await StoredAsync(flow));
        go.Set();
        await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(2)));
    }

    /// <summary>
    /// The exit comes while a screenshot is on its way into the history, which is busy: it waits for that one, and the next
    /// start knows it. It used to be imported a second time, which moved it to the top again, or brought it back when the user
    /// had deleted it.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task ExitWhileOneIsStored_KnowsItAtTheNextStart(Flow flow)
    {
        using var busy = new ManualResetEventSlim();
        using var given = new ManualResetEventSlim();
        var held = Task.FromResult(false);
        await using (var first = Create(flow, () =>
        {
            given.Set();
            return long.MaxValue;
        }))
        {
            await first.StartAsync();
            await Task.Delay(300, TestContext.Current.CancellationToken);
            held = history.UpdateStateValueAsync("test.busy", _ =>
            {
                busy.Wait(TimeSpan.FromSeconds(20));
                return null;
            });
            await SaveAsync(1, DateTime.UtcNow);
            Assert.True(given.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            await Task.Delay(300, TestContext.Current.CancellationToken);
            var leaving = first.DisposeAsync().AsTask();
            await Task.Delay(300, TestContext.Current.CancellationToken);
            Assert.False(leaving.IsCompleted);
            busy.Set();
            await leaving;
        }

        await held;
        Assert.Equal([Name(1)], await StoredAsync(flow));
        await using var second = Create(flow);
        await second.StartAsync();
        await SaveAsync(2, DateTime.UtcNow);
        await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(2)));
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.All(await EntriesAsync(flow), entry => Assert.Equal(1, entry.UseCount));
    }

    /// <summary>
    /// BetterClipboard is closed while the drive of the screenshots does not answer (a network folder that is away): the exit
    /// goes on after a moment, and what the search finds later starts nothing any more.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task ASlowPlace_HoldsUpNoExit(Flow flow)
    {
        using var asked = new ManualResetEventSlim();
        using var answer = new ManualResetEventSlim();
        var running = Create(flow, locating: () =>
        {
            asked.Set();
            answer.Wait(TimeSpan.FromSeconds(30));
        });
        var starting = running.StartAsync();
        Assert.True(asked.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await running.DisposeAsync();
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        answer.Set();
        await starting;
        Assert.False(running.IsWatching());
        await SaveAsync(1, DateTime.UtcNow);
        await Task.Delay(700, TestContext.Current.CancellationToken);
        Assert.Empty(await StoredAsync(flow));
    }

    /// <summary>
    /// The folder goes together with the ones above it, and comes back the same way: it is watched again at once, not with the
    /// look every five minutes, and what was saved there before is fetched.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task TheFoldersAboveGoToo_AndEverythingIsFollowedAtOnce(Flow flow)
    {
        await using var running = Create(flow);
        await running.StartAsync();
        await SaveAsync(1, DateTime.UtcNow);
        await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(1)));

        ShareXScreenshotWatcherTests.DeleteFolder(Path.GetDirectoryName(folder)!);
        await UntilAsync(() => Task.FromResult(!running.IsWatching()));
        await Task.Delay(300, TestContext.Current.CancellationToken);

        // The first file is there before anybody can watch.
        Directory.CreateDirectory(folder);
        await SaveAsync(2, DateTime.UtcNow);
        await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(2)));
        Assert.True(running.IsWatching());
        await SaveAsync(3, DateTime.UtcNow);
        await UntilAsync(async () => (await StoredAsync(flow)).Contains(Name(3)));
    }

    /// <summary>
    /// Everything at once: four writers save, rename and delete screenshots while the folder is swapped for new ones. Every
    /// file that is there in the end is in the history, once, and nothing ends the process.
    /// </summary>
    /// <param name="flow">The flow.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(Flow.ShareX)]
    [InlineData(Flow.Windows)]
    public async Task Everything_AtOnce(Flow flow)
    {
        await using var running = Create(flow);
        await running.StartAsync();
        var pictures = new ConcurrentDictionary<int, byte[]>();
        for (int i = 0; i < 200; i++)
        {
            pictures[i] = await ShareXScreenshotWatcherTests.PngAsync(10 + (i / 250), 11, (byte)i);
        }

        var swaps = Task.Run(async () =>
        {
            for (int i = 0; i < 6; i++)
            {
                await Task.Delay(80, TestContext.Current.CancellationToken);
                ShareXScreenshotWatcherTests.DeleteFolder(i % 2 == 0 ? folder : Path.GetDirectoryName(folder)!);
                Directory.CreateDirectory(folder);
            }
        }, TestContext.Current.CancellationToken);
        int next = 0;
        var writers = Enumerable.Range(0, 4).Select(writer => Task.Run(async () =>
        {
            var random = new Random(writer);
            for (int mine = Interlocked.Increment(ref next); mine < pictures.Count; mine = Interlocked.Increment(ref next))
            {
                if (mine >= pictures.Count * 3 / 4)
                {
                    await swaps; // or a busy machine is done with the files before the last folder is there
                }

                try
                {
                    string path = Path.Combine(folder, Name(mine));
                    await File.WriteAllBytesAsync(path, pictures[mine], TestContext.Current.CancellationToken);
                    if (random.Next(6) == 0)
                    {
                        File.Delete(path);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The folder was away: as for any program, this one was not saved.
                }

                await Task.Delay(random.Next(12), TestContext.Current.CancellationToken);
            }
        }, TestContext.Current.CancellationToken)).ToArray();
        await Task.WhenAll([.. writers, swaps]);

        var there = Directory.EnumerateFiles(folder).Select(path => Path.GetFileName(path)!).ToHashSet();
        Assert.NotEmpty(there);
        await UntilAsync(async () => there.IsSubsetOf(await StoredAsync(flow)), seconds: 30, () =>
        {
            // Which ones, and whether another file has the same size and write time.
            var stored = StoredAsync(flow).GetAwaiter().GetResult();
            var stamps = there.ToDictionary(name => name, name => FileStamp.Of(new FileInfo(Path.Combine(folder, name))));
            var missing = there.Except(stored).Select(name => $"{name} {stamps[name]} shared by {stamps.Values.Count(s => s == stamps[name])}");
            return $"{there.Count} files, missing: {string.Join("; ", missing)}";
        });
        var stored = await EntriesAsync(flow);
        Assert.Equal(stored.Count, stored.Select(entry => Path.GetFileName(entry.File!.Path)).Distinct().Count());
    }

    /// <summary>One of the two integrations behind the few things the tests ask of both.</summary>
    /// <param name="StartAsync">Starts it with its switch on.</param>
    /// <param name="SetAsync">Turns the switch.</param>
    /// <param name="IsWatching">Whether the folder is watched.</param>
    /// <param name="Stop">Ends it, as the app's exit does.</param>
    private sealed record Running(Func<Task> StartAsync, Func<bool, Task> SetAsync, Func<bool> IsWatching, Func<ValueTask> Stop) : IAsyncDisposable
    {
        /// <inheritdoc />
        public ValueTask DisposeAsync() => Stop();
    }

    /// <summary>How long a file is waited for in the tests that use a watcher alone (<see cref="Watch"/>).</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    /// <summary>One flow's watcher alone, without its integration: with little patience, so that a test need not wait long.</summary>
    /// <param name="flow">The flow.</param>
    /// <param name="delivered">Gets what it delivers.</param>
    /// <param name="still">How long a file in a format without an end marker must hold still; its patience is three times that then.</param>
    /// <returns>The watcher, started.</returns>
    private IDisposable Watch(Flow flow, ConcurrentQueue<ClipCapture> delivered, TimeSpan? still = null)
    {
        Task<bool> Deliver(ClipCapture capture)
        {
            delivered.Enqueue(capture);
            return Task.FromResult(true);
        }

        if (flow == Flow.ShareX)
        {
            var shareX = new ShareXScreenshotWatcher(new ShareXInstallation(true, null, temp, [new ShareXFolderRule(folder, string.Empty)], "-thumbnail", "test"), Deliver, () => long.MaxValue)
            {
                SettleDelay = TimeSpan.FromMilliseconds(20),
                ReadTimeout = still * 3 ?? Patience,
                StableDelay = still ?? TimeSpan.FromMilliseconds(300),
            };
            shareX.Start();
            return shareX;
        }

        var windows = new WindowsScreenshotWatcher(new WindowsScreenshotsLocation(folder, "test", WindowsScreenshotWatcherTests.SnippingToolPath, "11.2607.23.0", SnippingToolSettings.Defaults), Deliver, () => long.MaxValue)
        {
            SettleDelay = TimeSpan.FromMilliseconds(20),
            ReadTimeout = still * 3 ?? Patience,
            StableDelay = still ?? TimeSpan.FromMilliseconds(300),
        };
        windows.Start();
        return windows;
    }

    /// <summary>The size of a delivered picture in pixels, from its bitmap's header.</summary>
    /// <param name="capture">The capture.</param>
    /// <returns>Width and height.</returns>
    private static (int Width, int Height) SizeOf(ClipCapture capture)
    {
        byte[] dib = capture.Formats.Single(format => format.Name == ClipFormatNames.DibV5).Data;
        return (BitConverter.ToInt32(dib, 4), Math.Abs(BitConverter.ToInt32(dib, 8)));
    }

    /// <summary>Writes a picture in another format, with Windows' own encoder.</summary>
    /// <param name="png">The picture.</param>
    /// <param name="extension">The format, by its files' extension.</param>
    /// <returns>The file's bytes.</returns>
    private static async Task<byte[]> ConvertAsync(byte[] png, string extension)
    {
        var encoder = extension switch
        {
            ".jpg" => BitmapEncoder.JpegEncoderId,
            ".gif" => BitmapEncoder.GifEncoderId,
            ".bmp" => BitmapEncoder.BmpEncoderId,
            ".tif" => BitmapEncoder.TiffEncoderId,
            _ => BitmapEncoder.PngEncoderId,
        };
        using var source = new InMemoryRandomAccessStream();
        await source.WriteAsync(png.AsBuffer());
        source.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(source);
        using var picture = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
        using var target = new InMemoryRandomAccessStream();
        var writer = await BitmapEncoder.CreateAsync(encoder, target);
        writer.SetSoftwareBitmap(picture);
        await writer.FlushAsync();
        byte[] bytes = new byte[target.Size];
        target.Seek(0);
        await target.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }

    /// <summary>Creates an integration over the test's folder and history.</summary>
    /// <param name="flow">Which.</param>
    /// <param name="maxItemBytes">The largest-item limit, asked for before every file: tests slow the flow down in it.</param>
    /// <param name="catchUpLimit">The catch-up limit, asked for at every look for what was missed: tests count looks in it.</param>
    /// <param name="locating">Runs whenever the integration looks for its folder, before it is told: a test stands in for a slow drive with it.</param>
    /// <returns>The integration, not started.</returns>
    private Running Create(Flow flow, Func<long>? maxItemBytes = null, Func<int>? catchUpLimit = null, Action? locating = null)
    {
        if (flow == Flow.ShareX)
        {
            var shareX = new ShareXInstallation(true, null, temp, [new ShareXFolderRule(folder, string.Empty)], "-thumbnail", "test");
            var integration = new ShareXIntegration(history, maxItemBytes ?? (() => long.MaxValue), () => { locating?.Invoke(); return shareX; }) { CatchUpLimit = catchUpLimit ?? (() => 0) };
            return new Running(() => integration.StartAsync(enable: true), integration.SetEnabledAsync, () => integration.WatchedFolders.Count > 0, integration.DisposeAsync);
        }

        var location = new WindowsScreenshotsLocation(folder, "test", WindowsScreenshotWatcherTests.SnippingToolPath, "11.2607.23.0", SnippingToolSettings.Defaults);
        var windows = new WindowsScreenshotsIntegration(history, maxItemBytes ?? (() => long.MaxValue), () => { locating?.Invoke(); return location; }) { CatchUpLimit = catchUpLimit ?? (() => 0) };
        return new Running(() => windows.StartAsync(enable: true), windows.SetEnabledAsync, () => windows.IsWatching, windows.DisposeAsync);
    }

    /// <summary>A screenshot's file name.</summary>
    /// <param name="number">Its number.</param>
    /// <returns>The name.</returns>
    private static string Name(int number) => $"BC-TEST Screenshot ({number}).png";

    /// <summary>Saves a screenshot with a picture of its own.</summary>
    /// <param name="number">Its number.</param>
    /// <param name="written">Its write time.</param>
    /// <returns>A task.</returns>
    private async Task SaveAsync(int number, DateTime written)
    {
        string path = Path.Combine(folder, Name(number));
        await File.WriteAllBytesAsync(path, await ShareXScreenshotWatcherTests.PngAsync(9, 9, (byte)number), TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(path, written);
    }

    /// <summary>What the history has of a flow.</summary>
    /// <param name="flow">The flow.</param>
    /// <returns>The entries.</returns>
    private Task<IReadOnlyList<ClipEntry>> EntriesAsync(Flow flow) =>
        history.QueryAsync(new ClipQuery { Filter = flow == Flow.ShareX ? ClipFilter.ShareX : ClipFilter.Snipping, Limit = 1_000 }, TestContext.Current.CancellationToken);

    /// <summary>The names of the files the history has of a flow.</summary>
    /// <param name="flow">The flow.</param>
    /// <returns>The names.</returns>
    private async Task<HashSet<string>> StoredAsync(Flow flow) => (await EntriesAsync(flow)).Select(entry => Path.GetFileName(entry.File!.Path)).ToHashSet();

    /// <summary>Polls until something holds.</summary>
    /// <param name="condition">What.</param>
    /// <param name="seconds">For how long at most.</param>
    /// <param name="detail">What to say when it never does.</param>
    /// <returns>A task completing once it holds.</returns>
    /// <exception cref="TimeoutException">It did not hold in time.</exception>
    private static async Task UntilAsync(Func<Task<bool>> condition, int seconds = 10, Func<string>? detail = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"It did not happen within {seconds} s. {detail?.Invoke()}");
            }

            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
    }
}
