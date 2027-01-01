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
        var offer = await monitor.OfferAsync([Text("BC-TEST in passing")], target.Window);
        long sentAt = Stopwatch.GetTimestamp();
        var wait = offer.WaitAsync(
            Processes(target.Window),
            sentAt,
            readings => readings.Reads.Count > 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(30),
            TestContext.Current.CancellationToken);

        Assert.Equal(0, offer.Reads);
        Assert.False(wait.IsCompleted);
        Assert.Equal("BC-TEST in passing", await target.ReadTextAsync());
        var readings = await wait;
        Assert.True(readings.WasTaken);

        var read = Assert.Single(readings.Reads);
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

        var taken = await monitor.OfferAsync([Text("BC-TEST taken")], target.Window);
        long sentAt = Stopwatch.GetTimestamp();
        await target.ReadTextAsync();
        var patience = new TargetHabits(isBrowser: false).PatienceFor(PasteOffer.Text);
        Assert.True((await taken.WaitUntilTakenAsync(target.Window, sentAt, patience, token)).WasTaken);
        Assert.True(Stopwatch.GetElapsedTime(sentAt) >= PasteTakeRule.RestAfterTarget);

        var ignored = await monitor.OfferAsync([Text("BC-TEST ignored")], target.Window);
        sentAt = Stopwatch.GetTimestamp();
        Assert.False((await ignored.WaitUntilTakenAsync(target.Window, sentAt, patience, token)).WasTaken);
        Assert.True(Stopwatch.GetElapsedTime(sentAt) >= PasteTakeRule.Limit);
        Assert.Equal(0, ignored.Reads);

        // A cancelled wait ends as one, not as a payload that was read.
        using var stop = new CancellationTokenSource();
        var cancelled = ignored.WaitUntilTakenAsync(target.Window, Stopwatch.GetTimestamp(), patience, stop.Token);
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
        var offer = await monitor.OfferAsync([Text("BC-TEST told apart"), new ClipFormatData(ClipFormatNames.DibV5, dib)], reader.Window);
        long sentAt = Stopwatch.GetTimestamp();

        // Process 4 is Windows' own: the paste went to somebody else than the reader.
        await reader.ReadTextAsync();
        await reader.ReadAsync(ClipboardFormatRegistry.CF_DIBV5, withoutWindow: true);
        var seen = await offer.WaitAsync(new HashSet<uint> { 4 }, sentAt, _ => TimeSpan.Zero, TestContext.Current.CancellationToken);

        Assert.Equal([PayloadReader.Other, PayloadReader.Unknown], seen.Reads.Select(read => read.Reader));

        // A text may be no more than a browser's look; a picture is not.
        Assert.Equal([true, false], seen.Reads.Select(read => read.IsPlainText));
        Assert.False(seen.AnythingUnread);
    }

    /// <summary>
    /// The shell reads every list of files the moment it is on the clipboard. It gets nothing of a payload in passing, however
    /// often it asks, so the target's own reading still shows; what stays after the paste it reads like anybody.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TheShell_LeavesThePromiseToTheTarget()
    {
        // The reader's window belongs to this process, which stands for the shell. Without a window it is nobody Windows can
        // name, as a browser is.
        using var monitor = StartMonitor(bystander: (uint)Environment.ProcessId);
        using var reader = new ClipboardProducer(isolation);
        var offer = await monitor.OfferAsync([Text("BC-TEST for the target")], target: 0);

        Assert.Null(await reader.ReadAsync(ClipboardFormatRegistry.CF_UNICODETEXT));
        Assert.Null(await reader.ReadAsync(ClipboardFormatRegistry.CF_UNICODETEXT));
        Assert.Equal(0, offer.Reads);
        Assert.Equal("BC-TEST for the target", UnicodeTextCodec.Decode((await reader.ReadAsync(ClipboardFormatRegistry.CF_UNICODETEXT, withoutWindow: true))!));
        Assert.Equal(1, offer.Reads);

        await monitor.WriteAsync([Text("BC-TEST last")]);
        Assert.Equal("BC-TEST last", await reader.ReadTextAsync());
    }

    /// <summary>
    /// Explorer is refused in every one of its processes, a folder's own too, but only as a bystander: a paste into one of its
    /// windows must reach that window. Other programs get what they ask for, and without a shell nobody is refused.
    /// </summary>
    [Fact]
    public void Explorer_GetsOnlyWhatGoesIntoItsOwnWindow()
    {
        using var shell = new ClipboardProducer(isolation);
        uint shellProcess = (uint)Environment.ProcessId;
        const uint folder = 4_000_000_001, other = 4_000_000_002, unknown = 4_000_000_003;
        string? PathOf(uint process) =>
            process == shellProcess ? @"C:\Windows\Explorer.EXE" : process == folder ? @"C:\WINDOWS\explorer.exe" : process == other ? @"C:\BC-TEST\explorer.exe" : null;

        var elsewhere = ClipboardOffer.BystandersOf(target: 0, shell.Window, PathOf);
        Assert.True(elsewhere(shellProcess));
        Assert.True(elsewhere(folder));
        Assert.False(elsewhere(other));
        Assert.False(elsewhere(unknown));

        // Into the shell's own window, the desktop: that process gets it, a folder beside it is still a bystander.
        var intoTheShell = ClipboardOffer.BystandersOf(shell.Window, shell.Window, PathOf);
        Assert.False(intoTheShell(shellProcess));
        Assert.True(intoTheShell(folder));

        // Windows does not name the shell's program: then only its process is known.
        var nameless = ClipboardOffer.BystandersOf(target: 0, shell.Window, _ => null);
        Assert.True(nameless(shellProcess));
        Assert.False(nameless(folder));
        Assert.False(ClipboardOffer.BystandersOf(target: 0, shell: 0, PathOf)(shellProcess));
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
            var offer = await monitor.OfferAsync([Text($"BC-TEST step {step}")], target.Window);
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
    /// What stays on the clipboard but is no card of its own is there for every program that pastes it, and no clipboard manager
    /// records it: Windows' own history goes by the same marker, and so does BetterClipboard at its next start, which stands here
    /// for them. The next copy is recorded like any.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task WhatIsNoCardOfItsOwn_IsPastedButNotRecorded()
    {
        using var monitor = StartMonitor();
        var recorded = new ConcurrentQueue<ClipCapture>();
        using var other = new ClipboardMonitor(() => new CaptureOptions(), new SourceAppResolver()) { IsolatedDesktop = isolation.Desktop };
        other.Captured += (_, capture) => recorded.Enqueue(capture);
        other.Start();
        using var target = new ClipboardProducer(isolation);

        await monitor.WriteOutOfHistoriesAsync([Text("BC-TEST a\r\nBC-TEST b")]);
        await WaitUntil(monitor, () => other.Statistics.Read == 1);
        Assert.Equal("BC-TEST a\r\nBC-TEST b", await target.ReadTextAsync());
        Assert.Equal(new byte[4], (await target.ReadAsync(ClipboardFormatRegistry.GetOrRegisterId(ClipFormatNames.CanIncludeInHistory)))![..4]);
        Assert.Empty(recorded);

        await monitor.WriteAsync([Text("BC-TEST a")]);
        await WaitUntil(monitor, () => recorded.Count == 1 && monitor.Statistics.SelfWrites == 2);
        Assert.Null(await target.ReadAsync(ClipboardFormatRegistry.GetOrRegisterId(ClipFormatNames.CanIncludeInHistory)));
        Assert.Empty(captured);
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
        await monitor.OfferAsync([Text("BC-TEST counted"), new ClipFormatData(ClipFormatNames.Rtf, Encoding.ASCII.GetBytes("{\\rtf1 BC-TEST}"))], target.Window);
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
        var offer = await monitor.OfferAsync([Text("BC-TEST old"), new ClipFormatData(ClipFormatNames.DibV5, dib)], target.Window);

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
            await monitor.OfferAsync([Text("BC-TEST left behind"), new ClipFormatData(ClipFormatNames.Rtf, Encoding.ASCII.GetBytes("{\\rtf1 BC-TEST}"))], target.Window);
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
            await monitor.OfferAsync([Text("BC-TEST old payload"), new ClipFormatData(ClipFormatNames.Rtf, Encoding.ASCII.GetBytes("{\\rtf1 BC-TEST}"))], target.Window);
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
        var offer = await monitor.OfferAsync([Text("BC-TEST overtaken")], other.Window);
        var wait = offer.WaitAsync(
            Processes(other.Window),
            Stopwatch.GetTimestamp(),
            readings => readings.AnythingUnread ? TimeSpan.FromSeconds(30) : TimeSpan.Zero,
            TestContext.Current.CancellationToken);
        Assert.False(wait.IsCompleted);

        await other.WriteBurstAsync(["BC-TEST foreign"]);

        // Nobody can tell whether the target had it: it was not seen, and is gone.
        Assert.Null((await wait).WasTaken);
        Assert.Equal(0, offer.Reads);
        await WaitUntil(monitor, () => captured.Count == 1);
        Assert.Equal(["BC-TEST foreign"], captured);
        await monitor.OfferAsync([Text("BC-TEST next")], other.Window);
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
        await monitor.OfferAsync([Text("BC-TEST first")], target.Window);
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = target.ReadTextLateAsync(opened, after: TimeSpan.FromMilliseconds(150));
        await opened.Task;

        if (last)
        {
            await monitor.WriteAsync([Text("BC-TEST second")]);
        }
        else
        {
            await monitor.OfferAsync([Text("BC-TEST second")], target.Window);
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
        await monitor.OfferAsync([Text("BC-TEST first")], target.Window);
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = target.ReadTextLateAsync(opened, after: TimeSpan.FromMilliseconds(900));
        await opened.Task;

        await monitor.OfferAsync([Text("BC-TEST second")], target.Window);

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
            var offer = await monitor.OfferAsync([Text("BC-TEST in passing")], target.Window);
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
    /// <param name="bystander">The process that stands for the shell, or 0 for a clipboard without one.</param>
    /// <returns>The running monitor.</returns>
    private ClipboardMonitor StartMonitor(uint watchdogMilliseconds = 2000, uint bystander = 0)
    {
        var monitor = new ClipboardMonitor(() => new CaptureOptions(), new SourceAppResolver())
        {
            IsolatedDesktop = isolation.Desktop,
            WatchdogMilliseconds = watchdogMilliseconds,
            BystandersOf = _ => process => process == bystander,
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
