using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Services;
using BetterClipboard.Windows.Clipboard;
using BetterClipboard.Windows.Imaging;
using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The payloads of a paste in several steps (CLAUDE.md §2.94), on the real Win32 clipboard of a private window station: promised
/// formats reach their reader, their being read shows, nobody records them, and neither the end of the app nor another
/// program's copy leaves anybody hanging.
/// </summary>
[Collection(IsolatedClipboardCollection.Name)]
public sealed class ClipboardOfferTests : IDisposable
{
    private readonly IsolatedClipboard isolation = new();
    private readonly ConcurrentQueue<string> captured = new();

    /// <summary>Restores the process window station.</summary>
    public void Dispose() => isolation.Dispose();

    /// <summary>
    /// The target gets the text it asks for, and that ends the wait for it: a rule that would wait for half a minute without a
    /// reading lets go at once with one.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ItsReading_ShowsAndEndsTheWait()
    {
        using var monitor = StartMonitor();
        using var target = new ClipboardProducer(isolation);
        var offer = await monitor.OfferAsync([Text("BC-TEST in passing")]);
        long sentAt = Stopwatch.GetTimestamp();
        IReadOnlyList<PayloadRead> last = [];
        var wait = offer.WaitAsync(
            Processes(target.Window),
            sentAt,
            (reads, _) =>
            {
                last = reads;
                return reads.Count > 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(30);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, offer.Reads);
        Assert.False(wait.IsCompleted);
        Assert.Equal("BC-TEST in passing", await target.ReadTextAsync());
        Assert.True(await wait);

        var read = Assert.Single(last);
        Assert.Equal(PayloadReader.Target, read.Reader);
        Assert.True(read.At >= TimeSpan.Zero);

        // The clipboard keeps what was handed over: a second reading gets it from Windows and shows no more.
        Assert.Equal("BC-TEST in passing", await target.ReadTextAsync());
        Assert.Equal(1, offer.Reads);
    }

    /// <summary>
    /// The wait by the real rule: over as soon as the target has read and rested, and with a target that reads nothing at the
    /// limit, told apart by its result.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATargetThatReadsNothing_IsWaitedForUntilTheLimit()
    {
        using var monitor = StartMonitor();
        using var target = new ClipboardProducer(isolation);
        var token = TestContext.Current.CancellationToken;

        var taken = await monitor.OfferAsync([Text("BC-TEST taken")]);
        long sentAt = Stopwatch.GetTimestamp();
        await target.ReadTextAsync();
        Assert.True(await taken.WaitUntilTakenAsync(target.Window, sentAt, ignoredBefore: false, token));
        Assert.True(Stopwatch.GetElapsedTime(sentAt) >= PasteTakeRule.RestAfterTarget);

        var ignored = await monitor.OfferAsync([Text("BC-TEST ignored")]);
        sentAt = Stopwatch.GetTimestamp();
        Assert.False(await ignored.WaitUntilTakenAsync(target.Window, sentAt, ignoredBefore: false, token));
        Assert.True(Stopwatch.GetElapsedTime(sentAt) >= PasteTakeRule.Limit);
        Assert.Equal(0, ignored.Reads);

        // A cancelled wait ends as one, not as a payload that was read.
        using var stop = new CancellationTokenSource();
        var cancelled = ignored.WaitUntilTakenAsync(target.Window, Stopwatch.GetTimestamp(), ignoredBefore: false, stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
    }

    /// <summary>
    /// Whose reading it was: another program's does not count as the target's, and one that opened the clipboard without a
    /// window is nobody Windows can name.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ReadersAreToldApart()
    {
        using var monitor = StartMonitor();
        using var reader = new ClipboardProducer(isolation);
        var dib = DibImage.CreateDibV5(new byte[4 * 3 * 4], 4, 3);
        var offer = await monitor.OfferAsync([Text("BC-TEST told apart"), new ClipFormatData(ClipFormatNames.DibV5, dib)]);
        long sentAt = Stopwatch.GetTimestamp();

        // Process 4 is Windows' own: the paste went to somebody else than the reader.
        await reader.ReadTextAsync();
        await reader.ReadAsync(ClipboardFormatRegistry.CF_DIBV5, withoutWindow: true);
        IReadOnlyList<PayloadRead> seen = [];
        bool unread = true;
        await offer.WaitAsync(
            new HashSet<uint> { 4 },
            sentAt,
            (reads, anythingUnread) =>
            {
                (seen, unread) = (reads, anythingUnread);
                return TimeSpan.Zero;
            },
            TestContext.Current.CancellationToken);

        Assert.Equal([PayloadReader.Other, PayloadReader.Unknown], seen.Select(read => read.Reader));
        Assert.False(unread);
    }

    /// <summary>
    /// A payload in passing is recorded by nobody: not by BetterClipboard, which knows its own writes, and not by a clipboard
    /// manager that honors the markers, which leaves it without having read a single format, so its look does not pass for the
    /// target's.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task PayloadsInPassing_AreRecordedByNobody()
    {
        using var monitor = StartMonitor(watchdogMilliseconds: 50);
        var recorded = new ConcurrentQueue<ClipCapture>();
        using var other = new ClipboardMonitor(() => new CaptureOptions(), new SourceAppResolver()) { IsolatedDesktop = isolation.Desktop };
        other.Captured += (_, capture) => recorded.Enqueue(capture);
        other.Start();
        using var target = new ClipboardProducer(isolation);

        for (int step = 1; step <= 5; step++)
        {
            var offer = await monitor.OfferAsync([Text($"BC-TEST step {step}")]);
            await WaitUntil(monitor, () => other.Statistics.Read == step);
            Assert.Equal(0, offer.Reads);
            Assert.Equal($"BC-TEST step {step}", await target.ReadTextAsync());
            await WaitUntil(monitor, () => monitor.Statistics.SelfWrites == step);
        }

        // The last payload is an ordinary copy: the other manager records it, BetterClipboard still knows it for its own.
        await monitor.WriteAsync([Text("BC-TEST last")]);
        await WaitUntil(monitor, () => monitor.Statistics.SelfWrites == 6 && recorded.Count == 1);

        // Several ticks of the watchdog: handing a payload over must not look like a copy that nobody announced.
        await Task.Delay(300, TestContext.Current.CancellationToken);
        await target.WriteBurstAsync(["BC-TEST foreign"]);
        await WaitUntil(monitor, () => captured.Count == 1);
        Assert.Equal(["BC-TEST foreign"], captured);
        await WaitUntil(monitor, () => Balanced(monitor.Statistics));
        Assert.Equal(0, monitor.Statistics.Recovered);
    }

    /// <summary>
    /// Handing a promised format over does not change the clipboard's sequence number. A browser compares it between two
    /// readings and throws away what it has when it moved.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task HandingOver_LeavesTheSequenceNumberAlone()
    {
        using var monitor = StartMonitor();
        using var target = new ClipboardProducer(isolation);
        await monitor.OfferAsync([Text("BC-TEST counted"), new ClipFormatData(ClipFormatNames.Rtf, Encoding.ASCII.GetBytes("{\\rtf1 BC-TEST}"))]);
        uint before = NativeMethods.GetClipboardSequenceNumber();

        await target.ReadTextAsync();
        uint afterText = NativeMethods.GetClipboardSequenceNumber();
        await target.ReadAsync(ClipboardFormatRegistry.GetOrRegisterId(ClipFormatNames.Rtf));

        Assert.Equal(before, afterText);
        Assert.Equal(before, NativeMethods.GetClipboardSequenceNumber());
    }

    /// <summary>
    /// Formats Windows makes from others are made from promised ones too: an old program that asks for ANSI text or a GDI
    /// bitmap gets them, and its asking shows.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task FormatsWindowsMakes_ComeFromPromisedOnes()
    {
        using var monitor = StartMonitor();
        using var target = new ClipboardProducer(isolation);
        var dib = DibImage.CreateDibV5([.. Enumerable.Range(0, 30 * 20 * 4).Select(i => (byte)i)], 30, 20);
        var offer = await monitor.OfferAsync([Text("BC-TEST old"), new ClipFormatData(ClipFormatNames.DibV5, dib)]);

        var ansi = await target.ReadAsync(ClipboardFormatRegistry.CF_TEXT);
        Assert.NotNull(ansi);
        Assert.Equal("BC-TEST old", Encoding.ASCII.GetString(ansi).Split('\0')[0]);
        Assert.Equal(1, offer.Reads);
        Assert.True(await target.GivesAsync(ClipboardFormatRegistry.CF_BITMAP));
        Assert.Equal(2, offer.Reads);

        // The bytes of a promised format are those that were promised.
        Assert.Equal(dib, (await target.ReadAsync(ClipboardFormatRegistry.CF_DIBV5))!.Take(dib.Length));
    }

    /// <summary>
    /// The app ends while a payload is still only promised: Windows keeps it, whole, for the Ctrl+V that is on its way.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TheEndOfTheApp_LeavesThePayload()
    {
        using var target = new ClipboardProducer(isolation);
        using (var monitor = StartMonitor())
        {
            await monitor.OfferAsync([Text("BC-TEST left behind"), new ClipFormatData(ClipFormatNames.Rtf, Encoding.ASCII.GetBytes("{\\rtf1 BC-TEST}"))]);
        }

        Assert.Equal("BC-TEST left behind", await target.ReadTextAsync());
        var rtf = await target.ReadAsync(ClipboardFormatRegistry.GetOrRegisterId(ClipFormatNames.Rtf));
        Assert.StartsWith("{\\rtf1 BC-TEST}", Encoding.ASCII.GetString(rtf ?? []), StringComparison.Ordinal);
    }

    /// <summary>
    /// The app ends after another program copied something: that copy stays as it is, and nothing of the old payload comes back.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TheEndOfTheApp_LeavesAnotherProgramsCopyAlone()
    {
        using var target = new ClipboardProducer(isolation);
        using (var monitor = StartMonitor())
        {
            await monitor.OfferAsync([Text("BC-TEST old payload"), new ClipFormatData(ClipFormatNames.Rtf, Encoding.ASCII.GetBytes("{\\rtf1 BC-TEST}"))]);
            await target.WriteBurstAsync(["BC-TEST newer copy"]);
        }

        Assert.Equal("BC-TEST newer copy", await target.ReadTextAsync());
        Assert.False(NativeMethods.IsClipboardFormatAvailable(ClipboardFormatRegistry.GetOrRegisterId(ClipFormatNames.Rtf)));
    }

    /// <summary>
    /// Another program copies something during the paste: the wait does not go on for a reading that can no longer come, the
    /// copy is recorded like any other, and the next payload still goes.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AnotherProgramsCopy_EndsTheOffer()
    {
        using var monitor = StartMonitor();
        using var other = new ClipboardProducer(isolation);
        var offer = await monitor.OfferAsync([Text("BC-TEST overtaken")]);
        var wait = offer.WaitAsync(
            Processes(other.Window),
            Stopwatch.GetTimestamp(),
            (_, unread) => unread ? TimeSpan.FromSeconds(30) : TimeSpan.Zero,
            TestContext.Current.CancellationToken);
        Assert.False(wait.IsCompleted);

        await other.WriteBurstAsync(["BC-TEST foreign"]);

        Assert.True(await wait);
        Assert.Equal(0, offer.Reads);
        await WaitUntil(monitor, () => captured.Count == 1);
        Assert.Equal(["BC-TEST foreign"], captured);
        await monitor.OfferAsync([Text("BC-TEST next")]);
        Assert.Equal("BC-TEST next", await other.ReadTextAsync());
    }

    /// <summary>
    /// The target opens the clipboard, is slow to ask, and the next payload is already waiting for the clipboard: the promise
    /// is kept from inside that wait. Without it both would wait for each other until the write gave up.
    /// </summary>
    /// <param name="last">Whether the next payload is the last one, an ordinary copy.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWriteThatWaitsForTheReader_StillServesIt(bool last)
    {
        using var monitor = StartMonitor();
        using var target = new ClipboardProducer(isolation);
        await monitor.OfferAsync([Text("BC-TEST first")]);
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = target.ReadTextLateAsync(opened, after: TimeSpan.FromMilliseconds(150));
        await opened.Task;

        if (last)
        {
            await monitor.WriteAsync([Text("BC-TEST second")]);
        }
        else
        {
            await monitor.OfferAsync([Text("BC-TEST second")]);
        }

        Assert.Equal("BC-TEST first", await reading);
        Assert.Equal("BC-TEST second", await target.ReadTextAsync());
    }

    /// <summary>
    /// A target that keeps the clipboard open for longer than an ordinary write waits (it copies a big picture) does not end
    /// the paste between two cards.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATargetThatHoldsTheClipboardForLong_IsWaitedFor()
    {
        using var monitor = StartMonitor();
        using var target = new ClipboardProducer(isolation);
        await monitor.OfferAsync([Text("BC-TEST first")]);
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = target.ReadTextLateAsync(opened, after: TimeSpan.FromMilliseconds(900));
        await opened.Task;

        await monitor.OfferAsync([Text("BC-TEST second")]);

        Assert.Equal("BC-TEST first", await reading);
        Assert.Equal("BC-TEST second", await target.ReadTextAsync());
    }

    /// <summary>
    /// What stays on the clipboard after a paste is an ordinary copy: no marker of the payloads before it is left, and it does
    /// not need BetterClipboard any more.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TheLastPayload_IsAnOrdinaryCopy()
    {
        using var target = new ClipboardProducer(isolation);
        string[] markers = [ClipFormatNames.ExcludeFromMonitor, ClipFormatNames.ViewerIgnore, ClipFormatNames.CanIncludeInHistory, ClipFormatNames.CanUploadToCloud];
        using (var monitor = StartMonitor())
        {
            var offer = await monitor.OfferAsync([Text("BC-TEST in passing")]);
            Assert.All(markers, marker => Assert.True(NativeMethods.IsClipboardFormatAvailable(ClipboardFormatRegistry.GetOrRegisterId(marker))));

            // Whoever looks at a marker's value is not a reader of the payload.
            Assert.Equal(new byte[4], (await target.ReadAsync(ClipboardFormatRegistry.GetOrRegisterId(ClipFormatNames.CanIncludeInHistory)))!.Take(4));
            Assert.Equal(0, offer.Reads);

            await monitor.WriteAsync([Text("BC-TEST last")]);
        }

        Assert.All(markers, marker => Assert.False(NativeMethods.IsClipboardFormatAvailable(ClipboardFormatRegistry.GetOrRegisterId(marker))));
        Assert.Equal("BC-TEST last", await target.ReadTextAsync());
    }

    /// <summary>A plain text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The format.</returns>
    private static ClipFormatData Text(string text) => new(ClipFormatNames.UnicodeText, UnicodeTextCodec.Encode(text));

    /// <summary>The process of a window, as the set a wait takes for its target.</summary>
    /// <param name="window">The window.</param>
    /// <returns>The set.</returns>
    private static HashSet<uint> Processes(nint window)
    {
        Assert.NotEqual(0u, NativeMethods.GetWindowThreadProcessId(window, out uint process));
        return [process];
    }

    /// <summary>The accounting identity from <see cref="ClipboardMonitorStatistics"/> (true once nothing is pending).</summary>
    /// <param name="s">Statistics.</param>
    /// <returns>Whether every notification is accounted for.</returns>
    private static bool Balanced(ClipboardMonitorStatistics s) =>
        s.Notifications == s.Read + s.SelfWrites + s.LockedOut - s.Recovered + s.Superseded;

    /// <summary>Starts BetterClipboard's monitor on the private clipboard, collecting captured texts.</summary>
    /// <param name="watchdogMilliseconds">The watchdog's period.</param>
    /// <returns>The running monitor.</returns>
    private ClipboardMonitor StartMonitor(uint watchdogMilliseconds = 2000)
    {
        var monitor = new ClipboardMonitor(() => new CaptureOptions(), new SourceAppResolver())
        {
            IsolatedDesktop = isolation.Desktop,
            WatchdogMilliseconds = watchdogMilliseconds,
        };
        monitor.Captured += (_, capture) => captured.Enqueue(UnicodeTextCodec.Decode(capture.Find(ClipFormatNames.UnicodeText)!.Data));
        monitor.Start();
        return monitor;
    }

    /// <summary>Polls <paramref name="condition"/> every 10 ms for up to 5 s.</summary>
    /// <param name="monitor">Monitor (its statistics go into the failure message).</param>
    /// <param name="condition">Condition to await.</param>
    /// <returns>A task completing when the condition holds.</returns>
    private async Task WaitUntil(ClipboardMonitor monitor, Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, $"Timed out. Captured {captured.Count}; {monitor.Statistics}.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}
