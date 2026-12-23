using System.Collections.Concurrent;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Services;
using BetterClipboard.Windows.Clipboard;
using BetterClipboard.Windows.Imaging;
using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The capture guarantees, proven against the real Win32 clipboard inside a private window station (so
/// they run by default without touching the user's clipboard): copies a human or a script makes in quick
/// succession are all captured, a zero-delay burst is fully accounted for (nothing disappears silently),
/// the watchdog heals a deaf listener, our own writes are not re-captured, and delayed rendering works.
/// </summary>
[Collection(IsolatedClipboardCollection.Name)]
public sealed class ClipboardCaptureTests : IDisposable
{
    private readonly IsolatedClipboard isolation = new();
    private readonly ConcurrentQueue<string> captured = new();

    /// <summary>Restores the process window station.</summary>
    public void Dispose() => isolation.Dispose();

    /// <summary>Only a second message from the same OLE publication can skip the delayed-render grace period.</summary>
    /// <param name="before">Initial owner.</param>
    /// <param name="first">Sequence at the first notification.</param>
    /// <param name="after">Owner at the next notification.</param>
    /// <param name="second">Sequence at the next notification.</param>
    /// <param name="flush">Whether the notification can complete a flush.</param>
    [Theory]
    [InlineData(0, 0u, 10, 2u, false)]
    [InlineData(1, 12u, 2, 14u, false)]
    [InlineData(1, 12u, 1, 12u, true)]
    [InlineData(1, 12u, 1, 14u, true)]
    [InlineData(1, 189694u, 1, 189695u, true)]
    [InlineData(1, uint.MaxValue, 1, 0u, true)]
    [InlineData(1, 12u, 2, 13u, false)]
    [InlineData(1, 12u, 1, 15u, false)]
    [InlineData(1, 12u, 1, 20u, false)]
    [InlineData(1, uint.MaxValue, 1, 1u, true)]
    public void FlushHasToBelongToThePendingOleCopy(int before, uint first, int after, uint second, bool flush) =>
        Assert.Equal(flush, ClipboardMonitor.ObserveOlePublication((before, first), after, second, announced: true).Owner == 0);

    /// <summary>A timer can see the middle of a flush before the final update arrives on the same thread.</summary>
    /// <param name="first">Initial sequence, including the wraparound case.</param>
    [Theory]
    [InlineData(58033u)]
    [InlineData(uint.MaxValue)]
    public void RetryDuringOleFlush_PreservesFirstNotification(uint first)
    {
        var pending = ClipboardMonitor.ObserveOlePublication(default, 1, first, announced: true);
        var retry = ClipboardMonitor.ObserveOlePublication(pending, 1, unchecked(first + 1), announced: false);
        Assert.Equal(pending, retry);
        var complete = ClipboardMonitor.ObserveOlePublication(retry, 1, unchecked(first + 2), announced: true);
        Assert.Equal(0, complete.Owner);
    }

    /// <summary>The first update can be processed after the first of the flush's two sequence changes.</summary>
    [Fact]
    public void FirstUpdateDuringOleFlush_OnlyTheSecondUpdateAllowsARead()
    {
        var pending = ClipboardMonitor.ObserveOlePublication(default, 1, 189694, announced: true);
        var retry = ClipboardMonitor.ObserveOlePublication(pending, 1, 189695, announced: false);
        Assert.Equal(pending, retry);
        var complete = ClipboardMonitor.ObserveOlePublication(retry, 1, 189695, announced: true);
        Assert.Equal(0, complete.Owner);
    }

    /// <summary>A retry that sees another publication cannot count as either of its notifications.</summary>
    /// <param name="nextOwner">Same or different producer.</param>
    /// <param name="nextSequence">Sequence seen while the next copy is being written.</param>
    [Theory]
    [InlineData(2, 14u)]
    [InlineData(1, 21u)]
    public void RetrySeeingAnotherOleCopy_StillRequiresTwoNotifications(int nextOwner, uint nextSequence)
    {
        var pending = ClipboardMonitor.ObserveOlePublication(default, 1, 12, announced: true);
        var retry = ClipboardMonitor.ObserveOlePublication(pending, nextOwner, nextSequence, announced: false);
        Assert.Equal(nextOwner, retry.Owner);
        Assert.Null(retry.Sequence);
        var first = ClipboardMonitor.ObserveOlePublication(retry, nextOwner, nextSequence, announced: true);
        Assert.Equal(nextOwner, first.Owner);
        var complete = ClipboardMonitor.ObserveOlePublication(first, nextOwner, nextSequence + 2, announced: true);
        Assert.Equal(0, complete.Owner);
    }

    /// <summary>Pause and app exclusions must prevent even a request for delayed data. A later copy is eligible again.</summary>
    /// <param name="pause">Use Pause or the producer's ignored process name.</param>
    /// <returns>A task completing once the next allowed state is read.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrivateSource_NeverAsksTheProducerToRender(bool pause)
    {
        var rules = new CaptureRules
        {
            IsPaused = pause,
            IgnoredProcessNames = pause ? new HashSet<string>() :
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFileNameWithoutExtension(Environment.ProcessPath!) },
        };
        using var monitor = new ClipboardMonitor(() => new CaptureOptions { Rules = Volatile.Read(ref rules) }, new SourceAppResolver())
        {
            IsolatedDesktop = isolation.Desktop,
        };
        monitor.Start();
        using var producer = new ClipboardProducer(isolation);
        await producer.PromiseAsync("BC-TEST private");
        await WaitUntil(monitor, () => monitor.Statistics.Read == 1);
        Assert.Equal(0, producer.RendersServed);
        Assert.Equal(0, monitor.Statistics.Captured);
        Assert.Equal(NativeMethods.GetClipboardSequenceNumber(), monitor.LastHandledSequence);

        monitor.SkipCurrentOnResume();
        Volatile.Write(ref rules, new CaptureRules());
        await producer.PromiseAsync("BC-TEST permitted");
        await WaitUntil(monitor, () => monitor.Statistics.Captured == 1);
        Assert.Equal(1, producer.RendersServed);
        Assert.True(Balanced(monitor.Statistics));
    }

    /// <summary>A late watchdog recovery after Resume must not read a copy from the paused interval.</summary>
    /// <returns>A task completing once the listener is restored and the following live write arrives.</returns>
    [Fact]
    public async Task Resuming_SkipsTheCurrentStateEvenAfterAListenerOutage()
    {
        using var monitor = StartMonitor(watchdogMilliseconds: 100);
        using var producer = new ClipboardProducer(isolation);
        await monitor.SimulateListenerLossAsync();
        await producer.PromiseAsync("BC-TEST paused");
        monitor.SkipCurrentOnResume();
        await WaitUntil(monitor, () => monitor.Statistics.Recovered == 1 && Balanced(monitor.Statistics));
        Assert.Equal(0, producer.RendersServed);
        await producer.WriteBurstAsync(["BC-TEST after"]);
        await WaitUntil(monitor, () => captured.Count == 1);
        Assert.Equal("BC-TEST after", captured.Single());
    }

    /// <summary>After many rapid overwrites, a final copy is kept, each read belongs to the burst and counters balance.</summary>
    /// <param name="milliseconds">Requested gap for the test producer.</param>
    /// <returns>A task completing after the final notification.</returns>
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public async Task MaterializedTextBurst_PreservesOrderAndTheFinalState(int milliseconds)
    {
        using var monitor = StartMonitor();
        using var producer = new ClipboardProducer(isolation);
        var texts = Enumerable.Range(0, 100).Select(i => $"BC-TEST burst {i}").ToArray();
        await producer.WriteBurstAsync(texts, TimeSpan.FromMilliseconds(milliseconds));
        await WaitUntil(monitor, () => monitor.Statistics.Notifications == texts.Length && Balanced(monitor.Statistics)
            && captured.LastOrDefault() == texts[^1]);
        var seen = captured.ToArray();
        Assert.Equal(texts[^1], seen.Last());
        Assert.Equal(texts.Where(seen.Contains), seen);
        Assert.Equal(texts.Length, monitor.Statistics.Superseded + seen.Length);
    }

    /// <summary>
    /// 25 copies 20 ms apart — three times faster than the old 60 ms debounce, which merged them into
    /// one — are all captured, in order, with nothing superseded.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task QuickSuccessiveCopies_AreAllCaptured()
    {
        using var monitor = StartMonitor();
        using var producer = new ClipboardProducer(isolation);
        var copies = Enumerable.Range(1, 25).Select(i => $"quick copy {i}").ToArray();

        await producer.WriteBurstAsync(copies, TimeSpan.FromMilliseconds(20));
        await WaitUntil(monitor, () => captured.Count >= copies.Length);

        Assert.Equal(copies, captured.ToArray());
        Assert.Equal(0, monitor.Statistics.Superseded);
        Assert.Equal(copies.Length, monitor.Statistics.Notifications);
    }

    /// <summary>
    /// 40 copies with no pause at all (faster than any consumer can read) are fully accounted for: every
    /// notification is either read or reported as superseded, what was read is an in-order subsequence,
    /// and the final state is never lost.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ZeroDelayBurst_IsFullyAccountedFor()
    {
        using var monitor = StartMonitor();
        using var producer = new ClipboardProducer(isolation);
        var burst = Enumerable.Range(1, 40).Select(i => $"burst {i}").ToArray();

        await producer.WriteBurstAsync(burst);
        await WaitUntil(monitor, () => monitor.Statistics.Notifications == burst.Length && Balanced(monitor.Statistics));

        var stats = monitor.Statistics;
        TestContext.Current.TestOutputHelper?.WriteLine($"zero-delay burst of {burst.Length}: {stats}");
        Assert.Equal(burst[^1], captured.Last());
        Assert.Equal(stats.Captured, captured.Count);
        Assert.Equal(burst.Length, stats.Read + stats.Superseded);

        // Captured texts appear in the order they were copied (a subsequence of the burst).
        var indexes = captured.Select(text => Array.IndexOf(burst, text)).ToArray();
        Assert.DoesNotContain(-1, indexes);
        Assert.Equal(indexes.Order(), indexes);
        Assert.Equal(indexes.Distinct().Count(), indexes.Length);
    }

    /// <summary>
    /// Measurement, not a default test (run with <c>-explicit only</c>): how many of 100 programmatic copies
    /// are captured at each gap between copies, three rounds per gap. Prints the table behind CLAUDE.md
    /// §1.9. It asserts only the invariants that hold at every speed — every notification is either read or
    /// counted as overwritten, and the final copy is always captured — because the capture rate itself
    /// depends on the machine and its load.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact(Explicit = true)]
    public async Task CaptureRate_BySpeedOfCopying()
    {
        double[] gapsMs = [0, 0.05, 0.1, 0.25, 0.5, 0.75, 1, 2, 5];
        var output = TestContext.Current.TestOutputHelper;
        output?.WriteLine("gap (ms) | captured of 100, per round | overwritten before read | locked out");
        foreach (var gapMs in gapsMs)
        {
            var rounds = new List<ClipboardMonitorStatistics>();
            for (int round = 0; round < 3; round++)
            {
                captured.Clear();
                using var monitor = StartMonitor();
                using var producer = new ClipboardProducer(isolation);
                var copies = Enumerable.Range(1, 100).Select(i => $"rate {gapMs} {round} {i}").ToArray();

                await producer.WriteBurstAsync(copies, TimeSpan.FromMilliseconds(gapMs));
                await WaitUntil(monitor, () => monitor.Statistics.Notifications == copies.Length && Balanced(monitor.Statistics));

                var stats = monitor.Statistics;
                Assert.Equal(copies.Length, stats.Read + stats.Superseded + stats.LockedOut);
                Assert.Equal(copies[^1], captured.Last());
                rounds.Add(stats);
            }

            output?.WriteLine($"{gapMs,8} | {string.Join(", ", rounds.Select(r => r.Captured)),-26} | {string.Join(", ", rounds.Select(r => r.Superseded)),-22} | {string.Join(", ", rounds.Select(r => r.LockedOut))}");
        }
    }

    /// <summary>
    /// When the listener silently stops delivering, the watchdog finds the change, captures it and
    /// re-registers — the next copy arrives through a normal notification again.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Watchdog_RecoversAndReRegistersADeafListener()
    {
        using var monitor = StartMonitor(watchdogMilliseconds: 100);
        using var producer = new ClipboardProducer(isolation);
        await monitor.SimulateListenerLossAsync();

        await producer.WriteBurstAsync(["copied while the listener was deaf"]);
        await WaitUntil(monitor, () => captured.Contains("copied while the listener was deaf"));
        Assert.Equal(1, monitor.Statistics.Recovered);
        Assert.Equal(0, monitor.Statistics.Notifications);

        await producer.WriteBurstAsync(["heard normally again"]);
        await WaitUntil(monitor, () => captured.Contains("heard normally again"));
        Assert.Equal(1, monitor.Statistics.Notifications);
        Assert.Equal(1, monitor.Statistics.Recovered);
    }

    /// <summary>Pasting from history (our own write) is not re-captured; the next foreign copy is.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task OwnWrite_IsIgnoredButForeignCopyIsCaptured()
    {
        using var monitor = StartMonitor();
        using var producer = new ClipboardProducer(isolation);

        await monitor.WriteAsync([new ClipFormatData(ClipFormatNames.UnicodeText, UnicodeTextCodec.Encode("pasted from history"))]);
        await WaitUntil(monitor, () => monitor.Statistics.SelfWrites == 1);
        await producer.WriteBurstAsync(["copied by another app"]);
        await WaitUntil(monitor, () => captured.Count == 1);

        Assert.Equal(["copied by another app"], captured.ToArray());
    }

    /// <summary>
    /// A picture kept as its PNG alone (its bitmap was too large) goes onto the clipboard with the bitmap made again, so
    /// programs that know no PNG paste it too, and it is still our own write. A copy that has a text is left as it was: its
    /// picture is an extra of the program it came from.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task OwnWrite_OfAPngAlone_CarriesItsBitmap()
    {
        using var monitor = StartMonitor();

        // "Another application": a second listener of its own, which reads what the first one wrote.
        var seen = new ConcurrentQueue<ClipCapture>();
        using var reader = new ClipboardMonitor(() => new CaptureOptions(), new SourceAppResolver()) { IsolatedDesktop = isolation.Desktop };
        reader.Captured += (_, capture) => seen.Enqueue(capture);
        reader.Start();
        var dib = DibImage.CreateDibV5([.. Enumerable.Range(0, 30 * 20 * 4).Select(i => i % 4 == 3 ? (byte)255 : (byte)i)], 30, 20);
        var png = await ImageCodec.ToPngAsync(DibImage.ToBmpFile(dib), TestContext.Current.CancellationToken);

        await monitor.WriteAsync([new ClipFormatData(ClipFormatNames.Png, png)]);
        await WaitUntil(monitor, () => monitor.Statistics.SelfWrites == 1 && seen.Count == 1);
        Assert.True(seen.TryDequeue(out var picture));
        Assert.Equal([ClipFormatNames.Png, ClipFormatNames.DibV5], picture.Formats.Select(f => f.Name));
        Assert.Equal(png, picture.Formats[0].Data.Take(png.Length));
        Assert.Equal(dib, picture.Formats[1].Data.Take(dib.Length));

        await monitor.WriteAsync([new ClipFormatData(ClipFormatNames.UnicodeText, UnicodeTextCodec.Encode("BC-TEST")), new ClipFormatData(ClipFormatNames.Png, png)]);
        await WaitUntil(monitor, () => monitor.Statistics.SelfWrites == 2 && seen.Count == 1);
        Assert.True(seen.TryDequeue(out var mixed));
        Assert.Equal([ClipFormatNames.UnicodeText, ClipFormatNames.Png], mixed.Formats.Select(f => f.Name));
        Assert.Empty(captured);
    }

    /// <summary>
    /// Another program changing our own write without emptying the clipboard — File Explorer's rename box does it at every
    /// paste into it (CLAUDE.md §2.59) — leaves BetterClipboard's window the owner: the content is still ours, so nothing is
    /// recorded (no copy "by BetterClipboard", no second use), and the next real copy is captured.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task OwnWrite_ChangedWithoutEmptying_IsStillOwn()
    {
        using var monitor = StartMonitor();
        using var producer = new ClipboardProducer(isolation);

        await monitor.WriteAsync([new ClipFormatData(ClipFormatNames.UnicodeText, UnicodeTextCodec.Encode("pasted from history"))]);
        await WaitUntil(monitor, () => monitor.Statistics.SelfWrites == 1);
        Assert.True(await producer.ChangeWithoutEmptyingAsync("touched by the paste target"), "SetClipboardData without EmptyClipboard was refused.");
        Assert.Equal("touched by the paste target", await producer.ReadTextAsync());
        await WaitUntil(monitor, () => monitor.Statistics.SelfWrites == 2);
        await producer.WriteBurstAsync(["copied by another app"]);
        await WaitUntil(monitor, () => captured.Count == 1);

        Assert.Equal(["copied by another app"], captured.ToArray());
        await WaitUntil(monitor, () => Balanced(monitor.Statistics));
    }

    /// <summary>
    /// A delay-rendered copy (data promised, produced on demand) is rendered by the producer while we read
    /// it immediately after the notification.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task DelayedRendering_IsRenderedOnDemandAndCaptured()
    {
        using var monitor = StartMonitor();
        using var producer = new ClipboardProducer(isolation);

        await producer.PromiseAsync("rendered only when asked");
        await WaitUntil(monitor, () => captured.Count == 1);

        Assert.Equal("rendered only when asked", captured.Single());
        Assert.Equal(1, producer.RendersServed);
    }

    /// <summary>
    /// A silent restart's new process (CLAUDE.md §2.46) reads a copy made while neither process listened: started with the
    /// old process's last handled sequence number, the monitor reads the newer state at once, as if notified, and its
    /// accounting stays balanced.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TakingOver_ReadsACopyMadeInBetween()
    {
        using var producer = new ClipboardProducer(isolation);
        await producer.WriteBurstAsync(["handled by the old process"]);
        uint handedOver = NativeMethods.GetClipboardSequenceNumber();
        await producer.WriteBurstAsync(["copied while nobody listened"]);

        using var monitor = StartMonitor(previousSequence: handedOver);
        await WaitUntil(monitor, () => captured.Count == 1 && Balanced(monitor.Statistics));

        Assert.Equal("copied while nobody listened", captured.Single());
        Assert.Equal(NativeMethods.GetClipboardSequenceNumber(), monitor.LastHandledSequence);
    }

    /// <summary>
    /// The same take-over with nothing new on the clipboard reads nothing: the old process already recorded what is there,
    /// and an unchanged sequence number is not a copy.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TakingOver_WithNothingNew_ReadsNothing()
    {
        using var producer = new ClipboardProducer(isolation);
        await producer.WriteBurstAsync(["handled by the old process"]);
        uint handedOver = NativeMethods.GetClipboardSequenceNumber();

        using var monitor = StartMonitor(previousSequence: handedOver);

        // Long enough for a posted notification to be read (milliseconds); a later copy proves the monitor listens.
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Empty(captured);
        await producer.WriteBurstAsync(["a live copy afterwards"]);
        await WaitUntil(monitor, () => captured.Count == 1);
        Assert.Equal("a live copy afterwards", captured.Single());
        Assert.Equal(1, monitor.Statistics.Notifications);
    }

    /// <summary>
    /// A copy that another application keeps the clipboard open on for 1.5 s — Windows' own clipboard history service did so
    /// for longer than half a second on the owner's PC, and 7 copies were lost in 16 days — is read once the clipboard is
    /// let go, and nothing is locked out.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ACopyHeldOpenForSeconds_IsReadOnceLetGo()
    {
        using var monitor = StartMonitor();
        using var producer = new ClipboardProducer(isolation);

        // Each round re-opens right after its copy; a round whose consumer read first proves nothing, so the next one tries
        // again (CLAUDE.md §4: no test may depend on winning a race once).
        for (int round = 1; round <= 3 && monitor.LateReads == 0; round++)
        {
            await producer.WriteThenHoldAsync($"held copy {round}", TimeSpan.FromMilliseconds(1500));
            await WaitUntil(monitor, () => captured.Count == round && Balanced(monitor.Statistics));
        }

        Assert.True(monitor.LateReads >= 1, $"The holder never held first in 3 rounds; {monitor.Statistics}.");
        Assert.Equal(0, monitor.Statistics.LockedOut);
        Assert.Equal(captured.Count, monitor.Statistics.Captured);
        Assert.All(captured, text => Assert.StartsWith("held copy", text, StringComparison.Ordinal));
    }

    /// <summary>
    /// A holder that keeps the clipboard open past the wait (shortened here to 0.4 s) loses that one change, which is counted
    /// as locked out, never silently; the next copy is read as usual.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ACopyHeldPastTheWait_IsCountedAsLockedOut()
    {
        using var monitor = StartMonitor(maxLockWait: TimeSpan.FromMilliseconds(400));
        using var producer = new ClipboardProducer(isolation);

        for (int round = 1; round <= 3 && monitor.Statistics.LockedOut == 0; round++)
        {
            await producer.WriteThenHoldAsync($"held too long {round}", TimeSpan.FromMilliseconds(1200));
            await WaitUntil(monitor, () => monitor.Statistics.Notifications == round && Balanced(monitor.Statistics));
        }

        Assert.Equal(1, monitor.Statistics.LockedOut);
        await producer.WriteBurstAsync(["after the holder"]);
        await WaitUntil(monitor, () => captured.Contains("after the holder") && Balanced(monitor.Statistics));
    }

    /// <summary>Starts a monitor on the isolated desktop that records captured text.</summary>
    /// <param name="watchdogMilliseconds">Watchdog period.</param>
    /// <param name="previousSequence">For a take-over (<see cref="ClipboardMonitor.Start(uint?)"/>): the last sequence number a previous process handled.</param>
    /// <param name="maxLockWait">How long a held clipboard is waited for (<see cref="ClipboardMonitor.MaxLockWait"/>); production's when omitted.</param>
    /// <returns>The running monitor.</returns>
    private ClipboardMonitor StartMonitor(uint watchdogMilliseconds = 2000, uint? previousSequence = null, TimeSpan? maxLockWait = null)
    {
        var monitor = new ClipboardMonitor(() => new CaptureOptions(), new SourceAppResolver())
        {
            IsolatedDesktop = isolation.Desktop,
            WatchdogMilliseconds = watchdogMilliseconds,
            MaxLockWait = maxLockWait ?? TimeSpan.FromSeconds(10),
        };
        monitor.Captured += (_, capture) => captured.Enqueue(UnicodeTextCodec.Decode(capture.Find(ClipFormatNames.UnicodeText)!.Data));
        monitor.Start(previousSequence);
        return monitor;
    }

    /// <summary>The accounting identity from <see cref="ClipboardMonitorStatistics"/> (true once nothing is pending).</summary>
    /// <param name="s">Statistics.</param>
    /// <returns>Whether every notification is accounted for.</returns>
    private static bool Balanced(ClipboardMonitorStatistics s) =>
        s.Notifications == s.Read + s.SelfWrites + s.LockedOut - s.Recovered + s.Superseded;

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
