using System.Collections.Concurrent;
using System.ComponentModel;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Diagnostics;
using BetterClipboard.Windows.Shell;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// A program standing in for BetterClipboard, or for its crash watcher (CLAUDE.md §2.85): <c>PING.EXE</c> started quietly
/// without a window, running for ten minutes unless the test ends it with the exit code it wants to show (a crash's, a
/// freeze's, Task Manager's). Nothing of BetterClipboard runs, and nothing appears on the screen.
/// </summary>
/// <remarks>
/// The test keeps a handle of its own (<see cref="own"/>) to end the program and read how it ended; the code under test gets
/// another (<see cref="Hand"/>), which it owns and closes. <see cref="Dispose"/> ends a program still running.
/// </remarks>
internal sealed class StandIn : IDisposable
{
    /// <summary>The test's own handle to the program.</summary>
    private readonly WatchedProcess own;

    /// <summary>Wraps the test's handle.</summary>
    /// <param name="own">The handle (owned from now on).</param>
    private StandIn(WatchedProcess own) => this.own = own;

    /// <summary>The program's process id.</summary>
    public int Id => own.Id;

    /// <summary>Its start time, as the watcher names processes by (<see cref="WatchedProcess.StartTicksOf"/>).</summary>
    public long StartTicks => WatchedProcess.StartTicksOf(own.Handle);

    /// <summary>Whether it ended.</summary>
    public bool HasExited => own.HasExited;

    /// <summary>Its exit code once it ended; <see langword="null"/> while it runs.</summary>
    public uint? ExitCode => own.ExitCode();

    /// <summary>Starts one: ping, ten minutes long, with no window (it is a console program, started without its console).</summary>
    /// <returns>The running stand-in.</returns>
    /// <exception cref="Win32Exception">Windows refused to start ping.</exception>
    public static StandIn Start()
    {
        string ping = Path.Combine(Environment.SystemDirectory, "PING.EXE");
        using var started = QuietProcess.Start(ping, "-n 600 127.0.0.1", Path.GetTempPath(), noConsoleWindow: true);
        int id = started.Id;
        return new StandIn(WatchedProcess.Adopt(started.DetachHandle(), id));
    }

    /// <summary>A second handle to the program, for the code under test, which owns it from then on.</summary>
    /// <returns>The handle.</returns>
    public WatchedProcess Hand()
    {
        var handle = WatchedProcess.Open(own.Id, StartTicks);
        Assert.NotNull(handle);
        return handle;
    }

    /// <summary>Ends the program with <paramref name="code"/> (a crash's, say) and waits until Windows says it ended.</summary>
    /// <param name="code">The exit code the end leaves.</param>
    public void End(uint code)
    {
        Assert.True(own.TryEnd(code, out int error), $"TerminateProcess refused (error {error})");
        Assert.True(WaitForExit(TimeSpan.FromSeconds(10)), "the stand-in did not end within 10 s");
    }

    /// <summary>Waits until the program ended.</summary>
    /// <param name="timeout">How long at most.</param>
    /// <returns>Whether it ended in time.</returns>
    public bool WaitForExit(TimeSpan timeout) =>
        WaitForSingleObject(own.Handle, (uint)timeout.TotalMilliseconds) == WAIT_OBJECT_0;

    /// <summary>Ends the program if it still runs (code 0), and closes the test's handle.</summary>
    public void Dispose()
    {
        if (!own.HasExited)
        {
            own.TryEnd(0, out _);
        }

        own.Dispose();
    }
}

/// <summary>Waiting helpers for the crash recovery tests: polls with a deadline, never a fixed sleep before an assert (CLAUDE.md §4).</summary>
internal static class CrashTestWait
{
    /// <summary>The longest any condition here is waited for: generous, since CI machines stall.</summary>
    public static readonly TimeSpan Deadline = TimeSpan.FromSeconds(20);

    /// <summary>Polls <paramref name="condition"/> every 10 ms until it holds or <see cref="Deadline"/> passed.</summary>
    /// <param name="condition">What to wait for.</param>
    /// <returns>Whether it held in time.</returns>
    public static async Task<bool> UntilAsync(Func<bool> condition)
    {
        var start = DateTime.UtcNow;
        while (!condition())
        {
            if (DateTime.UtcNow - start > Deadline)
            {
                return false;
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        return true;
    }
}

/// <summary>
/// Tests for the crash watcher's loop (<see cref="CrashWatcher"/>, CLAUDE.md §2.85) against stand-in processes and a stand-in
/// for Windows (<see cref="FakeSystem"/>): what is started again (a crash, a freeze, a failed start), what never is (an end
/// someone meant, an exit after the stop event, a close request), the limit of five within ten minutes, the freeze's rules
/// (armed by a first beat, kept alive by beats, a resume, a crash report, a session that ends), and the panel shown again
/// only where it was (the panel event set at the first crash or freeze within the span).
/// </summary>
/// <remarks>
/// The times are short (<see cref="Quick"/>): a look every 20 ms, a freeze after 400 ms. The tests that must show that
/// something is NOT ended as frozen while it beats use two seconds (<see cref="Patient"/>) and beat from a thread of their
/// own, so a stalled thread pool cannot stand in for a frozen app.
/// </remarks>
public sealed class CrashWatcherTests : IAsyncDisposable
{
    /// <summary>An access violation's exit code: a crash.</summary>
    private const uint AccessViolation = 0xC0000005;

    /// <summary>Short times for tests.</summary>
    private static readonly CrashWatcherTiming Quick = new()
    {
        LookInterval = TimeSpan.FromMilliseconds(20),
        RestartDelay = TimeSpan.FromMilliseconds(10),
        FreezeAfter = TimeSpan.FromMilliseconds(400),
        LoopGap = TimeSpan.FromSeconds(2),
    };

    /// <summary>
    /// Short times with two seconds before a freeze, for the tests that show the app is kept alive: a beating thread that a
    /// busy machine stalls for a moment must not look like a frozen app.
    /// </summary>
    private static readonly CrashWatcherTiming Patient = Quick with { FreezeAfter = TimeSpan.FromSeconds(2), LoopGap = TimeSpan.FromSeconds(5) };

    /// <summary>
    /// Short times under which nothing a test does counts as a freeze: for a test that beats only to have the watcher note
    /// the app's icon window, and then crashes the app itself (ended as frozen first, the app could not be crashed).
    /// </summary>
    private static readonly CrashWatcherTiming NoFreeze = Quick with { FreezeAfter = TimeSpan.FromMinutes(5) };

    /// <summary>Every stand-in a test started, ended at the end.</summary>
    private readonly ConcurrentBag<StandIn> standIns = new();

    /// <summary>Every watch a test ran, awaited at the end (a test that failed half-way leaves its watch running).</summary>
    private readonly ConcurrentBag<Task> watches = new();

    /// <summary>The stop event, as the app makes it.</summary>
    private readonly EventWaitHandle stop = new(false, EventResetMode.ManualReset);

    /// <summary>The beat event, as the app makes it.</summary>
    private readonly EventWaitHandle beat = new(false, EventResetMode.AutoReset);

    /// <summary>
    /// The panel event, as the app makes it (manual reset): a test sets it where the app would, while its panel is on screen.
    /// </summary>
    private readonly EventWaitHandle panel = new(false, EventResetMode.ManualReset);

    /// <summary>The watcher window's close request.</summary>
    private readonly ManualResetEvent closeRequested = new(false);

    /// <summary>What a restarted app is handed.</summary>
    private readonly CrashWatchHandOver handOver = new(CrashWatch.NewToken(), Environment.ProcessId, WatchedProcess.CurrentStartTicks());

    /// <summary>
    /// Ends every watch (the stop event; a watch a failed test left running ends at its next look), then every stand-in, and
    /// closes the events once no watch waits on them (Windows leaves a wait on a handle closed under it undefined).
    /// </summary>
    /// <returns>A task completing when done.</returns>
    public async ValueTask DisposeAsync()
    {
        stop.Set();
        try
        {
            await Task.WhenAll(watches).WaitAsync(CrashTestWait.Deadline);
        }
        catch (Exception)
        {
            // A watch that failed was reported by its test (it awaits its watch); one that did not end in time is left to the
            // test run's end. Either way the stand-ins below must still be ended.
        }

        foreach (var standIn in standIns)
        {
            standIn.Dispose();
        }

        stop.Dispose();
        beat.Dispose();
        panel.Dispose();
        closeRequested.Dispose();
    }

    /// <summary>
    /// A crash is started again, with the hand-over that keeps the new app watched by this watcher; the watch then goes on
    /// over the new process, and ends when that app sets the stop event.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Crash_IsStartedAgain_WithTheHandOver()
    {
        var app = Track(StandIn.Start());
        StandIn? next = null;
        var system = new FakeSystem
        {
            Start = _ =>
            {
                next = Track(StandIn.Start());
                return next.Hand();
            },
        };

        var watch = RunWatch(system, Quick, app.Hand());
        app.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 1), "the crash was not started again");
        Assert.Equal(handOver, Assert.Single(system.HandOvers));

        // The new process is watched now: its stop ends the watch, and it is not started again.
        stop.Set();
        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Single(system.HandOvers);
        Assert.False(next!.HasExited);
        var line = Assert.Single(system.Lines);
        Assert.Equal("WRN", line.Level);
        Assert.Contains($"(process {app.Id}) crashed (exit code 0xC0000005); starting it again (crash or freeze 1 within 10 minutes; the watcher gives up at 5)", line.Message);
    }

    /// <summary>
    /// An end someone meant is never started again: an end on its own (0), Task Manager or <c>taskkill /F</c> (1),
    /// <c>Stop-Process</c> (0xFFFFFFFF), a console's Ctrl+C (0xC000013A), a code only the app chooses (5).
    /// </summary>
    /// <param name="code">The exit code.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(0xFFFFFFFFu)]
    [InlineData(0xC000013Au)]
    [InlineData(5u)]
    public async Task EndSomeoneMeant_IsNotStartedAgain(uint code)
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem();
        var watch = RunWatch(system, Quick, app.Hand());
        app.End(code);

        Assert.Equal(CrashWatchOutcome.Ended, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Empty(system.HandOvers);
        var line = Assert.Single(system.Lines);
        Assert.Equal("INF", line.Level);
        Assert.EndsWith("; it is not started again.", line.Message);
    }

    /// <summary>
    /// The stop event set before the end wins over a crash's exit code: the wait sees the stop first (the lowest index), so
    /// an exit the app meant is never started again, however it ended.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task StopBeforeTheEnd_WinsOverACrashCode()
    {
        var app = Track(StandIn.Start());
        var hand = app.Hand();
        stop.Set();
        app.End(AccessViolation);
        var system = new FakeSystem();

        Assert.Equal(CrashWatchOutcome.Stopped, await RunWatch(system, Quick, hand).WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Empty(system.HandOvers);
        Assert.Empty(system.Lines);
    }

    /// <summary>A close request (a sign-out, a package update, <c>WM_CLOSE</c>) ends the watch; the app is left as it is.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task CloseRequest_EndsTheWatch()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem();
        var watch = RunWatch(system, Quick, app.Hand());
        closeRequested.Set();

        Assert.Equal(CrashWatchOutcome.CloseRequested, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.False(app.HasExited);
        Assert.Empty(system.HandOvers);
    }

    /// <summary>
    /// A crash while the session ends (Windows ends every process then) is no crash: nothing is started, and nothing is said.
    /// </summary>
    /// <remarks>
    /// The empty log is what tells the end's own session check from the restart's: without the first, the end is
    /// classified and recorded ("… starting it again"), and only the restart's check, after its delay, keeps the start
    /// from happening (found by the mutation check of 2026-12-09, which removed the end's check and passed without this).
    /// </remarks>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task CrashWhileTheSessionEnds_IsNotStartedAgain()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Ending = true };
        var watch = RunWatch(system, Quick, app.Hand());
        app.End(AccessViolation);

        Assert.Equal(CrashWatchOutcome.CloseRequested, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Empty(system.HandOvers);
        Assert.Empty(system.Lines);
    }

    /// <summary>
    /// The owner's limit: crashes are started again until the fifth within ten minutes, which gives up with its line (the
    /// first app's crash and four restarted ones that crash at once).
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task FiveCrashesWithinTenMinutes_GiveUp()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Start = _ => CrashedAtOnce() };
        var watch = RunWatch(system, Quick, app.Hand());
        app.End(AccessViolation);

        Assert.Equal(CrashWatchOutcome.GaveUp, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Equal(4, system.HandOvers.Count);
        var lines = system.Lines.ToArray();
        Assert.Equal(5, lines.Length);
        Assert.All(lines[..4], line => Assert.Contains("starting it again", line.Message));
        Assert.Contains("5 crashes or freezes within 10 minutes, so it is not started again. A notification-area icon starts it.", lines[4].Message);
    }

    /// <summary>
    /// Crashes three minutes apart never reach five within ten minutes: each is started again, however many there are.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task CrashesSpreadOverMoreThanTenMinutes_AreAlwaysStartedAgain()
    {
        var app = Track(StandIn.Start());
        StandIn? last = null;
        var system = new FakeSystem();
        system.Start = _ =>
        {
            // Three minutes pass before each start; the ninth app runs on.
            system.Advance(TimeSpan.FromMinutes(3));
            if (system.HandOvers.Count < 9)
            {
                return CrashedAtOnce();
            }

            last = Track(StandIn.Start());
            return last.Hand();
        };

        var watch = RunWatch(system, Quick, app.Hand());
        app.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 9), $"{system.HandOvers.Count} starts");
        stop.Set();

        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.DoesNotContain(system.Lines, line => line.Message.Contains("not started again", StringComparison.Ordinal));
        Assert.Contains("crash or freeze 4 within 10 minutes", system.Lines.Last().Message);
    }

    /// <summary>
    /// A start that fails counts like a crash and is tried again: three failures, then a start that runs.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task FailedStarts_AreTriedAgain()
    {
        var app = Track(StandIn.Start());
        int failures = 0;
        var system = new FakeSystem
        {
            Start = _ =>
            {
                return Interlocked.Increment(ref failures) <= 3 ? FailedStart() : Track(StandIn.Start()).Hand();
            },
        };

        var watch = RunWatch(system, Quick, app.Hand());
        app.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 4), $"{system.HandOvers.Count} starts");
        stop.Set();

        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Equal(3, system.Lines.Count(line => line.Message.Contains("starting BetterClipboard again failed", StringComparison.Ordinal) && line.Message.EndsWith("trying again.", StringComparison.Ordinal)));
    }

    /// <summary>A start that keeps failing ends at the same limit: the crash and four failed starts give up.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task StartsThatKeepFailing_GiveUp()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Start = _ => FailedStart() };
        var watch = RunWatch(system, Quick, app.Hand());
        app.End(AccessViolation);

        Assert.Equal(CrashWatchOutcome.GaveUp, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Equal(4, system.HandOvers.Count);
        Assert.Contains("5 crashes, freezes or failed starts within 10 minutes, so it is not tried again", system.Lines.Last().Message);
    }

    /// <summary>A BetterClipboard started another way meanwhile (its lock exists) is never started a second time.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task AnotherStartMeanwhile_IsNotDoubled()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Running = true };
        var watch = RunWatch(system, Quick, app.Hand());
        app.End(AccessViolation);

        Assert.Equal(CrashWatchOutcome.Ended, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Empty(system.HandOvers);
    }

    /// <summary>A program uninstalled or moved meanwhile is not started (there is nothing to start), and the log says why.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task ProgramGone_IsNotStarted()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { ProgramThere = false };
        var watch = RunWatch(system, Quick, app.Hand());
        app.End(AccessViolation);

        Assert.Equal(CrashWatchOutcome.Ended, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Empty(system.HandOvers);
        Assert.Contains("program is gone", system.Lines.Last().Message);
    }

    /// <summary>
    /// A freeze: after a first beat, no beat for the freeze's time ends the app with the freeze's own exit code, and it is
    /// started again like a crash, with the time it went without an answer in the line.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Freeze_IsEndedAndStartedAgain()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Start = _ => Track(StandIn.Start()).Hand() };
        var watch = RunWatch(system, Quick, app.Hand());
        beat.Set();

        Assert.True(app.WaitForExit(CrashTestWait.Deadline), "the frozen app was not ended");
        Assert.Equal(CrashWatch.FrozenExitCode, app.ExitCode);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 1), "the frozen app was not started again");
        stop.Set();

        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Contains($"(process {app.Id}) stopped responding and was ended (exit code 0xE0BC0002) after ", system.Lines.Single().Message);
        Assert.Contains(" s without an answer; starting it again", system.Lines.Single().Message);
    }

    /// <summary>
    /// An app that never beat is never ended: the minute counts only from a first beat, so a start that takes long is safe.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task NoBeatYet_IsNoFreeze()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem();
        var watch = RunWatch(system, Quick, app.Hand());

        Assert.False(app.WaitForExit(TimeSpan.FromMilliseconds(1600)), "an app that never beat was ended");
        stop.Set();
        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
    }

    /// <summary>An app that beats is never ended, however long it runs.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Beats_KeepTheAppAlive()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem();
        var watch = RunWatch(system, Patient, app.Hand());
        using (Repeat(() => beat.Set()))
        {
            Assert.False(app.WaitForExit(TimeSpan.FromSeconds(3)), "an app that beat was ended");
        }

        stop.Set();
        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// The PC resuming from sleep gives the app a new minute (its beats stopped with it): resumes keep a silent app alive,
    /// and once they stop, the minute runs out.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Resumes_GiveANewMinute()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Start = _ => Track(StandIn.Start()).Hand() };
        var watch = RunWatch(system, Patient, app.Hand());
        beat.Set();
        using (Repeat(system.Resume))
        {
            Assert.False(app.WaitForExit(TimeSpan.FromSeconds(3)), "an app given new minutes by resumes was ended");
        }

        Assert.True(app.WaitForExit(CrashTestWait.Deadline), "the minute did not run out once the resumes stopped");
        Assert.Equal(CrashWatch.FrozenExitCode, app.ExitCode);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 1));
        stop.Set();
        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// While Windows writes a crash report of the app it looks frozen, and is not ended (the report is the Store's failure
    /// data); once the report is done, the freeze is ended.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task CrashReport_KeepsAFrozenAppUntilItIsWritten()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Reporting = true, Start = _ => Track(StandIn.Start()).Hand() };
        var watch = RunWatch(system, Quick, app.Hand());
        beat.Set();

        Assert.False(app.WaitForExit(TimeSpan.FromMilliseconds(1600)), "an app Windows was reporting was ended");
        system.Reporting = false;
        Assert.True(app.WaitForExit(CrashTestWait.Deadline), "the freeze was not ended once the report was written");
        Assert.Equal(CrashWatch.FrozenExitCode, app.ExitCode);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 1));
        stop.Set();
        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
    }

    /// <summary>A session that is ending ends nothing as frozen (Windows is ending the app itself).</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task SessionEnding_EndsNoFreeze()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Ending = true };
        var watch = RunWatch(system, Quick, app.Hand());
        beat.Set();

        Assert.False(app.WaitForExit(TimeSpan.FromMilliseconds(1600)), "an app was ended while the session ended");
        stop.Set();
        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A beat the crashed app set before it ended does not arm the restarted app's minute: the restarted app, which never
    /// beats, is never ended. (Without the reset the stale beat would arm it, and it would be ended as frozen.)
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task StaleBeat_DoesNotArmTheRestartedApp()
    {
        var app = Track(StandIn.Start());
        var hand = app.Hand();
        StandIn? next = null;
        var system = new FakeSystem
        {
            Start = _ =>
            {
                next = Track(StandIn.Start());
                return next.Hand();
            },
        };

        // Ended and beaten before the watch starts: its first wait sees both, and the end (the lower index) wins, leaving
        // the beat set.
        app.End(AccessViolation);
        beat.Set();
        var watch = RunWatch(system, Quick, hand);
        Assert.True(await CrashTestWait.UntilAsync(() => next is not null), "the crash was not started again");

        Assert.False(next!.WaitForExit(TimeSpan.FromMilliseconds(1600)), "the restarted app was ended: a stale beat armed it");
        stop.Set();
        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// The icon a crashed app leaves in the notification area (its window, noted at a beat) is removed before the app is
    /// started again, so the restarted app's icon is the only one.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task CrashedAppsIcon_IsRemovedBeforeTheRestart()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { TrayWindow = 0x1234 };
        system.Start = _ =>
        {
            system.Order.Enqueue("start");
            return Track(StandIn.Start()).Hand();
        };

        var watch = RunWatch(system, NoFreeze, app.Hand());
        beat.Set();
        Assert.True(await CrashTestWait.UntilAsync(() => system.TrayLookups > 0), "the icon's window was never looked for");
        app.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 1));
        stop.Set();

        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { "remove 4660", "start" }, system.Order.ToArray());
    }

    /// <summary>
    /// A crash with the panel on screen (the panel event set, as the app keeps it while its panel shows) is the first within
    /// the span: the start asks for the panel, the line says so, and the event is cleared before the start, so nothing of the
    /// crashed app's panel speaks for the new app.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Crash_WithThePanelOnScreen_ShowsItAgain()
    {
        var app = Track(StandIn.Start());
        var panelAtStart = new ConcurrentQueue<bool>();
        var system = new FakeSystem
        {
            Start = _ =>
            {
                panelAtStart.Enqueue(panel.WaitOne(0));
                return Track(StandIn.Start()).Hand();
            },
        };

        var watch = RunWatch(system, Quick, app.Hand());
        panel.Set();
        app.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 1), "the crash was not started again");
        stop.Set();

        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.True(Assert.Single(system.RestorePanels), "the start did not ask for the panel");
        Assert.False(Assert.Single(panelAtStart), "the crashed app's panel event was still set when the new app started");
        Assert.EndsWith(
            "starting it again (crash or freeze 1 within 10 minutes; the watcher gives up at 5). Its panel was on screen, so it is shown again.",
            Assert.Single(system.Lines).Message);
    }

    /// <summary>
    /// A panel shown and put away before the crash (the event set, then cleared, as the app does) is not shown again: the
    /// start stays in the notification area, and the line says nothing of a panel.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Crash_AfterThePanelWasPutAway_StaysInTheTray()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Start = _ => Track(StandIn.Start()).Hand() };
        var watch = RunWatch(system, Quick, app.Hand());
        panel.Set();
        panel.Reset();
        app.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 1), "the crash was not started again");
        stop.Set();

        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.False(Assert.Single(system.RestorePanels), "the start asked for a panel that was put away");
        string line = Assert.Single(system.Lines).Message;
        Assert.EndsWith("starting it again (crash or freeze 1 within 10 minutes; the watcher gives up at 5).", line);
        Assert.DoesNotContain("panel", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// Only the first crash or freeze within the span shows the panel again: the restarted app shows its panel and crashes
    /// at once (a panel that takes the app down), and the next start stays in the notification area, its line saying why. A
    /// panel that crashes the app therefore cannot come back in a loop until the watcher gives up.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task SecondCrash_WithThePanelOnScreen_KeepsItClosed()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem();
        system.Start = _ =>
        {
            if (system.HandOvers.Count == 1)
            {
                // The restarted app showed its panel again (the event set after the watcher cleared it), then crashed.
                panel.Set();
                return CrashedAtOnce();
            }

            return Track(StandIn.Start()).Hand();
        };

        var watch = RunWatch(system, Quick, app.Hand());
        panel.Set();
        app.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 2), $"{system.HandOvers.Count} starts");
        stop.Set();

        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { true, false }, system.RestorePanels.ToArray());
        var lines = system.Lines.ToArray();
        Assert.Equal(2, lines.Length);
        Assert.EndsWith("(crash or freeze 1 within 10 minutes; the watcher gives up at 5). Its panel was on screen, so it is shown again.", lines[0].Message);
        Assert.EndsWith(
            "(crash or freeze 2 within 10 minutes; the watcher gives up at 5). Its panel was on screen; it stays closed, since only the first crash or freeze within 10 minutes shows it again.",
            lines[1].Message);
    }

    /// <summary>
    /// A restarted app that crashes before its panel showed reads "no panel" at its end: the crashed app's panel event was
    /// cleared before the start, so the second line says nothing of a panel (without the clearing it would say the panel was
    /// on screen).
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task RestartedAppThatCrashesBeforeItsPanel_ReadsNoPanel()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem();
        system.Start = _ => system.HandOvers.Count == 1 ? CrashedAtOnce() : Track(StandIn.Start()).Hand();

        var watch = RunWatch(system, Quick, app.Hand());
        panel.Set();
        app.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 2), $"{system.HandOvers.Count} starts");
        stop.Set();

        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { true, false }, system.RestorePanels.ToArray());
        var lines = system.Lines.ToArray();
        Assert.Equal(2, lines.Length);
        Assert.EndsWith("Its panel was on screen, so it is shown again.", lines[0].Message);
        Assert.EndsWith("(crash or freeze 2 within 10 minutes; the watcher gives up at 5).", lines[1].Message);
    }

    /// <summary>
    /// The span slides: a crash with the panel on screen more than ten minutes after the last one is the first within the
    /// span again, so the panel comes back again.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task CrashAfterTheSpan_ShowsThePanelAgain()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem();
        system.Start = _ =>
        {
            if (system.HandOvers.Count == 1)
            {
                // The restarted app shows its panel, runs eleven minutes, and crashes.
                panel.Set();
                system.Advance(TimeSpan.FromMinutes(11));
                return CrashedAtOnce();
            }

            return Track(StandIn.Start()).Hand();
        };

        var watch = RunWatch(system, Quick, app.Hand());
        panel.Set();
        app.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 2), $"{system.HandOvers.Count} starts");
        stop.Set();

        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { true, true }, system.RestorePanels.ToArray());
        Assert.All(system.Lines, line => Assert.EndsWith(
            "(crash or freeze 1 within 10 minutes; the watcher gives up at 5). Its panel was on screen, so it is shown again.",
            line.Message));
    }

    /// <summary>
    /// A freeze counts like a crash: with the panel on screen when the app stopped answering (the event stays as the app last
    /// left it), the frozen app is ended and started again with its panel.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Freeze_WithThePanelOnScreen_ShowsItAgain()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Start = _ => Track(StandIn.Start()).Hand() };
        var watch = RunWatch(system, Quick, app.Hand());
        panel.Set();
        beat.Set();

        Assert.True(app.WaitForExit(CrashTestWait.Deadline), "the frozen app was not ended");
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 1), "the frozen app was not started again");
        stop.Set();

        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.True(Assert.Single(system.RestorePanels), "the start did not ask for the panel");
        string line = Assert.Single(system.Lines).Message;
        Assert.Contains(" s without an answer; starting it again", line);
        Assert.EndsWith("Its panel was on screen, so it is shown again.", line);
    }

    /// <summary>
    /// Starts that fail keep the decision made at the end (a start Windows refused says nothing about the panel): every try
    /// asks for the panel, and the event is clear at each.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task FailedStarts_KeepThePanelDecision()
    {
        var app = Track(StandIn.Start());
        int failures = 0;
        var panelAtStart = new ConcurrentQueue<bool>();
        var system = new FakeSystem
        {
            Start = _ =>
            {
                panelAtStart.Enqueue(panel.WaitOne(0));
                return Interlocked.Increment(ref failures) <= 2 ? FailedStart() : Track(StandIn.Start()).Hand();
            },
        };

        var watch = RunWatch(system, Quick, app.Hand());
        panel.Set();
        app.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 3), $"{system.HandOvers.Count} starts");
        stop.Set();

        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { true, true, true }, system.RestorePanels.ToArray());
        Assert.Equal(new[] { false, false, false }, panelAtStart.ToArray());
    }

    /// <summary>
    /// A watch without a panel event (a watcher that could not open it) never shows the panel, and says nothing of one: it
    /// reads only the events it was given.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task NoPanelEvent_NeverShowsThePanel()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Start = _ => Track(StandIn.Start()).Hand() };
        var watch = RunWatch(system, Quick, app.Hand(), withPanel: false);

        // The test's event, which this watch does not hold: set, it must change nothing.
        panel.Set();
        app.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 1), "the crash was not started again");
        stop.Set();

        Assert.Equal(CrashWatchOutcome.Stopped, await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken));
        Assert.False(Assert.Single(system.RestorePanels), "a watch without a panel event asked for the panel");
        Assert.DoesNotContain("panel", Assert.Single(system.Lines).Message, StringComparison.Ordinal);
        Assert.True(panel.WaitOne(0), "the watch cleared an event it was not given");
    }

    /// <summary>The watch refuses missing arguments before it watches anything.</summary>
    [Fact]
    public void Watch_RefusesMissingArguments()
    {
        var watcher = new CrashWatcher(new FakeSystem(), Quick);
        using var app = Track(StandIn.Start()).Hand();
        Assert.Throws<ArgumentNullException>(() => watcher.Watch(null!, stop, beat, closeRequested, handOver));
        Assert.Throws<ArgumentNullException>(() => watcher.Watch(app, null!, beat, closeRequested, handOver));
        Assert.Throws<ArgumentNullException>(() => watcher.Watch(app, stop, null!, closeRequested, handOver));
        Assert.Throws<ArgumentNullException>(() => watcher.Watch(app, stop, beat, null!, handOver));
        Assert.Throws<ArgumentNullException>(() => watcher.Watch(app, stop, beat, closeRequested, null!));
        Assert.Throws<ArgumentNullException>(() => new CrashWatcher(null!));
    }

    /// <summary>
    /// A freeze's error report (CLAUDE.md §2.86): the UI thread's stack is read once, before the app is ended (after, there is
    /// nothing left to read), and the freeze is reported with that stack, its time without an answer and its exit code.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Freeze_ReadsTheStackFirst_AndReportsIt()
    {
        var app = Track(StandIn.Start());
        bool endedBeforeTheRead = false;
        var system = new FakeSystem { Start = _ => Track(StandIn.Start()).Hand() };
        system.StackReader = _ =>
        {
            endedBeforeTheRead = app.HasExited;
            return FrozenStack.Of("   at BC.TEST.Frozen.Hold()");
        };
        var watch = RunWatch(system, Quick, app.Hand());
        beat.Set();

        Assert.True(app.WaitForExit(CrashTestWait.Deadline), "the frozen app was not ended");
        Assert.True(await CrashTestWait.UntilAsync(() => !system.Failures.IsEmpty), "the freeze was not reported");
        stop.Set();
        await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken);

        Assert.Equal(app.Id, Assert.Single(system.StackReads));
        Assert.False(endedBeforeTheRead);
        var failure = Assert.Single(system.Failures);
        Assert.Equal(CrashWatchExit.Frozen, failure.Exit);
        Assert.Equal(CrashWatch.FrozenExitCode, failure.ExitCode);
        Assert.Equal(app.Id, failure.ProcessId);
        Assert.Equal(app.StartTicks, failure.StartTicks);
        Assert.Equal("   at BC.TEST.Frozen.Hold()", failure.Stack?.Stack);
        Assert.True(failure.FrozenFor >= Quick.FreezeAfter, $"frozen for {failure.FrozenFor}");
    }

    /// <summary>A crash is reported with its exit code and no stack (the app's own report, when it wrote one, is the system's to find).</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Crash_IsReported_WithItsExitCode()
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Start = _ => Track(StandIn.Start()).Hand() };
        var watch = RunWatch(system, Quick, app.Hand());
        app.End(AccessViolation);

        Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 1), "the crash was not started again");
        stop.Set();
        await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken);

        Assert.Empty(system.StackReads);
        var failure = Assert.Single(system.Failures);
        Assert.Equal(CrashWatchExit.Crashed, failure.Exit);
        Assert.Equal(AccessViolation, failure.ExitCode);
        Assert.Null(failure.Stack);
        Assert.Equal(TimeSpan.Zero, failure.FrozenFor);
    }

    /// <summary>
    /// Ends that are no failure of the app are never reported: an end someone meant (Task Manager, an exit that did not tell
    /// the watcher) and a failed start (no app ran, and Windows counts none).
    /// </summary>
    /// <param name="code">The exit code.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(0xE0BC0001u)]
    public async Task EndsThatAreNoFailure_AreNotReported(uint code)
    {
        var app = Track(StandIn.Start());
        var system = new FakeSystem { Start = _ => Track(StandIn.Start()).Hand() };
        var watch = RunWatch(system, Quick, app.Hand());
        app.End(code);

        if (code == CrashWatch.StartupFailedExitCode)
        {
            // Started again like a crash, so wait for that start before looking.
            Assert.True(await CrashTestWait.UntilAsync(() => system.HandOvers.Count == 1), "the failed start was not tried again");
        }

        stop.Set();
        await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken);
        Assert.Empty(system.Failures);
        Assert.Empty(system.StackReads);
    }

    /// <summary>
    /// An app that answers while its stack is read (a beat during the read) was only slow: it is not ended, and a later freeze
    /// is read and ended anew.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task ABeatDuringTheRead_KeepsTheAppRunning()
    {
        var app = Track(StandIn.Start());
        int reads = 0;
        var system = new FakeSystem { Start = _ => Track(StandIn.Start()).Hand() };
        system.StackReader = _ =>
        {
            // The first read: the app beats meanwhile, as one that answered after a minute does.
            if (Interlocked.Increment(ref reads) == 1)
            {
                beat.Set();
            }

            return FrozenStack.Of($"   at BC.TEST.Read{Volatile.Read(ref reads)}()");
        };
        var watch = RunWatch(system, Quick, app.Hand());
        beat.Set();

        Assert.True(app.WaitForExit(CrashTestWait.Deadline), "the app that froze again was not ended");
        Assert.True(await CrashTestWait.UntilAsync(() => !system.Failures.IsEmpty), "the second freeze was not reported");
        stop.Set();
        await watch.WaitAsync(CrashTestWait.Deadline, TestContext.Current.CancellationToken);

        Assert.Equal(2, system.StackReads.Count);
        Assert.Equal("   at BC.TEST.Read2()", Assert.Single(system.Failures).Stack?.Stack);
    }

    /// <summary>Keeps <paramref name="standIn"/> for the end of the test, when it is ended.</summary>
    /// <param name="standIn">The stand-in.</param>
    /// <returns><paramref name="standIn"/>.</returns>
    private StandIn Track(StandIn standIn)
    {
        standIns.Add(standIn);
        return standIn;
    }

    /// <summary>A restarted app that crashes at once: a stand-in ended with a crash code before the watcher gets it.</summary>
    /// <returns>The watcher's handle to it.</returns>
    private WatchedProcess CrashedAtOnce()
    {
        var crashed = Track(StandIn.Start());
        var hand = crashed.Hand();
        crashed.End(AccessViolation);
        return hand;
    }

    /// <summary>
    /// A start that fails as Windows' own does when the program cannot be found: the stand-in start of the tests that count
    /// failed starts.
    /// </summary>
    /// <returns>Never returns.</returns>
    /// <exception cref="Win32Exception">Always, with error 2 (ERROR_FILE_NOT_FOUND), which the watcher catches and counts.</exception>
    private static WatchedProcess FailedStart() => throw new Win32Exception(2);

    /// <summary>Runs the watch on a thread of its own, as the watcher process does.</summary>
    /// <param name="system">The stand-in for Windows.</param>
    /// <param name="timing">The times.</param>
    /// <param name="app">The app (owned by the watch from now on).</param>
    /// <param name="withPanel">
    /// Whether the watch holds the test's panel event (as a watcher does once it opened the app's); <see langword="false"/>
    /// runs it without one, as a watcher that could not open it.
    /// </param>
    /// <returns>The watch's outcome, once it ends.</returns>
    private Task<CrashWatchOutcome> RunWatch(FakeSystem system, CrashWatcherTiming timing, WatchedProcess app, bool withPanel = true)
    {
        var watcher = new CrashWatcher(system, timing);
        var watch = Task.Factory.StartNew(
            () => watcher.Watch(app, stop, beat, closeRequested, handOver, withPanel ? panel : null),
            TestContext.Current.CancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        watches.Add(watch);
        return watch;
    }

    /// <summary>
    /// Runs <paramref name="action"/> every 50 ms on a thread of its own (not the pool, which CI starves) until disposed.
    /// </summary>
    /// <param name="action">What to repeat.</param>
    /// <returns>Stops the repetition when disposed, and waits for the thread.</returns>
    private static IDisposable Repeat(Action action)
    {
        var done = new ManualResetEvent(false);
        var thread = new Thread(() =>
        {
            do
            {
                action();
            }
            while (!done.WaitOne(50));
        })
        {
            IsBackground = true,
            Name = "BC-TEST repeat",
        };
        thread.Start();
        return new Repeater(done, thread);
    }

    /// <summary>Stops a <see cref="Repeat"/>.</summary>
    /// <param name="done">Set to stop.</param>
    /// <param name="thread">The repeating thread.</param>
    private sealed class Repeater(ManualResetEvent done, Thread thread) : IDisposable
    {
        /// <summary>Stops the thread and waits for it.</summary>
        public void Dispose()
        {
            done.Set();
            thread.Join();
            done.Dispose();
        }
    }

    /// <summary>
    /// A stand-in for Windows and the app's program: clocks (the ten minutes can be moved on), the session's state, resumes,
    /// crash reports, the app's lock, starts (as each test wants them), the tray icon, and the log's lines, all recorded.
    /// Read from the watcher's thread and set from the test's, so every field is safe across threads.
    /// </summary>
    private sealed class FakeSystem : ICrashWatchSystem
    {
        /// <summary>The real time since the fake was made.</summary>
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>How far <see cref="Now"/> was moved on, in ticks.</summary>
        private long advancedTicks;

        /// <summary>The resumes so far.</summary>
        private int resumes;

        /// <summary>The tray window lookups so far.</summary>
        private int trayLookups;

        /// <summary>Whether the session ends.</summary>
        private volatile bool ending;

        /// <summary>Whether Windows writes a crash report.</summary>
        private volatile bool reporting;

        /// <summary>Whether a BetterClipboard runs.</summary>
        private volatile bool running;

        /// <summary>Whether the program is there.</summary>
        private volatile bool programThere = true;

        /// <summary>What a start does: by default it is a failure of the test (a start nobody expected).</summary>
        public Func<CrashWatchHandOver, WatchedProcess> Start { get; set; } =
            _ => throw new NotSupportedException("BC-TEST: no start was expected.");

        /// <summary>Every hand-over a start was given, in order.</summary>
        public ConcurrentQueue<CrashWatchHandOver> HandOvers { get; } = new();

        /// <summary>
        /// Whether each start asked for the panel (the <c>--restore-panel</c> the real start passes), in the order of
        /// <see cref="HandOvers"/>.
        /// </summary>
        public ConcurrentQueue<bool> RestorePanels { get; } = new();

        /// <summary>Every log line, in order.</summary>
        public ConcurrentQueue<(string Level, string Message)> Lines { get; } = new();

        /// <summary>Icon removals ("remove N") and the test's own marks, in order.</summary>
        public ConcurrentQueue<string> Order { get; } = new();

        /// <summary>Whether the session ends.</summary>
        public bool Ending { get => ending; set => ending = value; }

        /// <summary>Whether Windows writes a crash report of the app.</summary>
        public bool Reporting { get => reporting; set => reporting = value; }

        /// <summary>Whether a BetterClipboard runs (its lock exists).</summary>
        public bool Running { get => running; set => running = value; }

        /// <summary>Whether the app's program is there.</summary>
        public bool ProgramThere { get => programThere; set => programThere = value; }

        /// <summary>The icon window the app is said to have.</summary>
        public nint TrayWindow { get; init; }

        /// <summary>How many times the watcher looked for the icon window.</summary>
        public int TrayLookups => Volatile.Read(ref trayLookups);

        /// <inheritdoc/>
        public TimeSpan UnbiasedNow => clock.Elapsed;

        /// <inheritdoc/>
        public TimeSpan Now => clock.Elapsed + TimeSpan.FromTicks(Interlocked.Read(ref advancedTicks));

        /// <inheritdoc/>
        public bool SessionEnding => ending;

        /// <inheritdoc/>
        public int ResumeCount => Volatile.Read(ref resumes);

        /// <summary>Moves <see cref="Now"/> on (the ten minutes are the user's time).</summary>
        /// <param name="by">How far.</param>
        public void Advance(TimeSpan by) => Interlocked.Add(ref advancedTicks, by.Ticks);

        /// <summary>The PC resumed from sleep.</summary>
        public void Resume() => Interlocked.Increment(ref resumes);

        /// <inheritdoc/>
        public bool IsReportingCrash(int processId) => reporting;

        /// <inheritdoc/>
        public bool IsAppRunning() => running;

        /// <inheritdoc/>
        public bool ProgramExists() => programThere;

        /// <inheritdoc/>
        public WatchedProcess StartApp(CrashWatchHandOver handOver, bool restorePanel)
        {
            // The panel's answer first: a test that waits for a count of hand-overs then finds the answer of each start.
            RestorePanels.Enqueue(restorePanel);
            HandOvers.Enqueue(handOver);
            return Start(handOver);
        }

        /// <inheritdoc/>
        public nint FindTrayWindow(int processId)
        {
            Interlocked.Increment(ref trayLookups);
            return TrayWindow;
        }

        /// <inheritdoc/>
        public void RemoveTrayIcon(nint trayWindow) => Order.Enqueue($"remove {trayWindow}");

        /// <inheritdoc/>
        public void Log(string level, string message) => Lines.Enqueue((level, message));

        /// <summary>What a stack read answers (a test may set it): by default a made-up stack.</summary>
        public Func<int, FrozenStack> StackReader { get; set; } = _ => FrozenStack.Of("   at BC.TEST.Frozen.Hold()");

        /// <summary>Every stack read, by process id, in order.</summary>
        public ConcurrentQueue<int> StackReads { get; } = new();

        /// <summary>Every failure reported, in order.</summary>
        public ConcurrentQueue<CrashWatchFailure> Failures { get; } = new();

        /// <inheritdoc/>
        public FrozenStack ReadFrozenStack(int processId, long startTicks)
        {
            StackReads.Enqueue(processId);
            return StackReader(processId);
        }

        /// <inheritdoc/>
        public void ReportFailure(CrashWatchFailure failure) => Failures.Enqueue(failure);
    }
}

/// <summary>
/// Tests for the watcher's window (<see cref="CrashWatchWindow"/>, CLAUDE.md §2.85): what it hears of the session's end, of
/// Windows closing the app, of <c>WM_CLOSE</c> and of the PC resuming, sent as Windows sends them.
/// </summary>
public sealed class CrashWatchWindowTests
{
    /// <summary><c>PBT_APMSUSPEND</c>: the PC is about to sleep, which gives no new minute.</summary>
    private const nint SuspendEvent = 0x0004;

    /// <summary>
    /// A question about the session's end marks it ending (and is answered yes); an end called off clears it; an end that goes
    /// ahead for this app alone asks the watch to close, and the window stays.
    /// </summary>
    [Fact]
    public void Window_HearsTheEndOfTheSessionAndOfTheApp()
    {
        using var window = new CrashWatchWindow();
        Assert.False(window.CloseRequested.WaitOne(0));
        Assert.Null(window.CloseReason);

        Assert.Equal(1, TrayIconTests.Send(window.Handle, WM_QUERYENDSESSION, 0, ENDSESSION_CLOSEAPP));
        Assert.True(window.SessionEnding);
        Assert.False(window.CloseRequested.WaitOne(0));

        TrayIconTests.Send(window.Handle, WM_ENDSESSION, 0, ENDSESSION_CLOSEAPP);
        Assert.False(window.SessionEnding);
        Assert.False(window.CloseRequested.WaitOne(0));

        TrayIconTests.Send(window.Handle, WM_ENDSESSION, 1, ENDSESSION_CLOSEAPP);
        Assert.True(window.SessionEnding);
        Assert.True(window.CloseRequested.WaitOne(0));
        Assert.Contains("for this app alone", window.CloseReason);
        Assert.True(IsWindow(window.Handle));
    }

    /// <summary>A whole session's end, announced without a question, asks the watch to close too.</summary>
    [Fact]
    public void Window_HearsASessionsEnd()
    {
        using var window = new CrashWatchWindow();
        TrayIconTests.Send(window.Handle, WM_ENDSESSION, 1, 0);
        Assert.True(window.SessionEnding);
        Assert.True(window.CloseRequested.WaitOne(0));
        Assert.Equal("the session ends", window.CloseReason);
    }

    /// <summary>
    /// <c>WM_CLOSE</c> (a program that closes every window of the process) asks the watch to close; the window stays, and
    /// the first reason is the one kept.
    /// </summary>
    [Fact]
    public void Window_TakesWmCloseAsARequest()
    {
        using var window = new CrashWatchWindow();
        TrayIconTests.Send(window.Handle, WM_CLOSE, 0, 0);
        Assert.True(window.CloseRequested.WaitOne(0));
        Assert.Equal("WM_CLOSE", window.CloseReason);
        Assert.True(IsWindow(window.Handle));
        Assert.False(window.SessionEnding);

        TrayIconTests.Send(window.Handle, WM_ENDSESSION, 1, 0);
        Assert.Equal("WM_CLOSE", window.CloseReason);
    }

    /// <summary>Each of the two resume notices counts; going to sleep does not.</summary>
    [Fact]
    public void Window_CountsResumes()
    {
        using var window = new CrashWatchWindow();
        Assert.Equal(0, window.ResumeCount);
        TrayIconTests.Send(window.Handle, WM_POWERBROADCAST, PBT_APMRESUMEAUTOMATIC, 0);
        Assert.Equal(1, window.ResumeCount);
        TrayIconTests.Send(window.Handle, WM_POWERBROADCAST, PBT_APMRESUMESUSPEND, 0);
        Assert.Equal(2, window.ResumeCount);
        TrayIconTests.Send(window.Handle, WM_POWERBROADCAST, SuspendEvent, 0);
        Assert.Equal(2, window.ResumeCount);
    }
}

/// <summary>
/// Tests for the app's side of crash recovery (<see cref="CrashWatchLink"/>, CLAUDE.md §2.85), with stand-in programs as the
/// watcher: the command line a watcher gets, the three events (a beat, the stop, the panel), a crashed watcher replaced once
/// with the same token, every other end of the watcher left alone, a failed start that leaves nothing behind, and taking
/// over the watcher that started the app again.
/// </summary>
public sealed class CrashWatchLinkTests
{
    /// <summary>An access violation's exit code: a crash.</summary>
    private const uint AccessViolation = 0xC0000005;

    /// <summary>The instance name the tests hand over: none of a real BetterClipboard.</summary>
    private const string Instance = "BC-TEST.CrashWatchLink";

    /// <summary>What a link's watchers get. The program is never started: the tests' starter starts a stand-in.</summary>
    private static readonly CrashWatchLaunch Launch = new(
        Path.Combine(Path.GetTempPath(), "BC-TEST-not-started.exe"),
        Path.Combine(Path.GetTempPath(), "BC-TEST-logs"),
        Instance,
        "en",
        UiAccess: false);

    /// <summary>
    /// A start hands the watcher this process (id and start time), the link's token and what the launch says; the beat
    /// event takes a beat; the stop event is set by <see cref="CrashWatchLink.Stop"/>, after which nothing beats and an end of
    /// the watcher is not followed.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Start_HandsTheWatcherItsLine_AndStopEndsIt()
    {
        using var starter = new Starter();
        using var link = CrashWatchLink.Start(Launch, starter.Start);

        var arguments = Assert.Single(starter.Calls);
        Assert.Equal(new CrashWatchArguments(Environment.ProcessId, WatchedProcess.CurrentStartTicks(), link.Token, Launch.LogDirectory, Instance, "en", false), arguments);
        var watcher = Assert.Single(starter.StandIns);
        Assert.Equal(watcher.Id, link.WatcherProcessId);

        Assert.True(EventWaitHandle.TryOpenExisting(CrashWatch.StopEventName(link.Token), out var stop));
        Assert.True(EventWaitHandle.TryOpenExisting(CrashWatch.BeatEventName(link.Token), out var beat));
        using (stop)
        using (beat)
        {
            Assert.False(beat.WaitOne(0));
            link.Beat();
            Assert.True(beat.WaitOne(0));
            Assert.False(beat.WaitOne(0));

            Assert.False(stop.WaitOne(0));
            link.Stop();
            Assert.True(stop.WaitOne(0));
            Assert.Equal(0, link.WatcherProcessId);
            link.Stop();

            link.Beat();
            Assert.False(beat.WaitOne(0));

            // The watcher ends after the stop, as it should: nothing follows it any more.
            watcher.End(AccessViolation);
            await Task.Delay(300, TestContext.Current.CancellationToken);
            Assert.Single(starter.Calls);
        }
    }

    /// <summary>
    /// The panel event mirrors the panel: clear at the start, set while <see cref="CrashWatchLink.SetPanelOnScreen"/> says
    /// on screen (and it stays set, a manual-reset event, however often it is read), clear once it says put away. After the
    /// stop the link no longer touches it, and after the disposal a call does nothing.
    /// </summary>
    [Fact]
    public void SetPanelOnScreen_MirrorsThePanel_UntilStopped()
    {
        using var starter = new Starter();

        // Disposed again below on purpose (Dispose is idempotent): the using only covers a failed assertion on the way.
        using var link = CrashWatchLink.Start(Launch, starter.Start);
        Assert.True(EventWaitHandle.TryOpenExisting(CrashWatch.PanelEventName(link.Token), out var panel));
        using (panel)
        {
            Assert.False(panel.WaitOne(0));
            link.SetPanelOnScreen(true);
            Assert.True(panel.WaitOne(0));
            Assert.True(panel.WaitOne(0));
            link.SetPanelOnScreen(true);
            Assert.True(panel.WaitOne(0));
            link.SetPanelOnScreen(false);
            Assert.False(panel.WaitOne(0));

            // Stopped, the app means what comes next: the event keeps the last word the app gave before the stop.
            link.SetPanelOnScreen(true);
            link.Stop();
            link.SetPanelOnScreen(false);
            Assert.True(panel.WaitOne(0));

            link.Dispose();
            link.SetPanelOnScreen(false);
            Assert.True(panel.WaitOne(0));
        }
    }

    /// <summary>
    /// A watcher that crashes is replaced, once per run of the app, with the same token (the events and their state stay); a
    /// second crash leaves crash recovery off.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task CrashedWatcher_IsReplacedOnce_WithTheSameToken()
    {
        using var starter = new Starter();
        using var link = CrashWatchLink.Start(Launch, starter.Start);
        var first = Assert.Single(starter.StandIns);

        first.End(AccessViolation);

        // The stand-ins, not the calls: a call is recorded before its stand-in starts (a few milliseconds later), and the
        // last stand-in read in between would still be the first one.
        Assert.True(await CrashTestWait.UntilAsync(() => starter.StandIns.Count == 2), "the crashed watcher was not replaced");
        Assert.Equal(2, starter.Calls.Count);
        Assert.All(starter.Calls, call => Assert.Equal(link.Token, call.Token));
        var second = starter.StandIns.Last();
        Assert.True(await CrashTestWait.UntilAsync(() => link.WatcherProcessId == second.Id));

        second.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => link.WatcherProcessId == 0), "the second crash was not seen");
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(2, starter.Calls.Count);
    }

    /// <summary>
    /// A watcher that ends any other way (done, refused its command line, could not watch, ended from outside) is not
    /// replaced: crash recovery stays off until the app starts again.
    /// </summary>
    /// <param name="code">The watcher's exit code.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(0u)]
    [InlineData(2u)]
    [InlineData(3u)]
    [InlineData(1u)]
    [InlineData(0xFFFFFFFFu)]
    public async Task WatcherThatEndsOtherwise_IsNotReplaced(uint code)
    {
        using var starter = new Starter();
        using var link = CrashWatchLink.Start(Launch, starter.Start);
        Assert.Single(starter.StandIns).End(code);

        Assert.True(await CrashTestWait.UntilAsync(() => link.WatcherProcessId == 0), "the end was not seen");
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Single(starter.Calls);
    }

    /// <summary>A replacement that cannot start leaves crash recovery off, and nothing escapes into the thread pool.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task ReplacementThatFails_LeavesRecoveryOff()
    {
        using var starter = new Starter();
        using var link = CrashWatchLink.Start(Launch, starter.Start);
        var first = Assert.Single(starter.StandIns);
        starter.Fail = new Win32Exception(5);

        first.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => starter.Calls.Count == 2), "no replacement was tried");
        Assert.True(await CrashTestWait.UntilAsync(() => link.WatcherProcessId == 0));
    }

    /// <summary>A start whose watcher cannot start throws, and leaves no event behind (the next start makes new ones).</summary>
    [Fact]
    public void StartThatFails_LeavesNoEvents()
    {
        using var starter = new Starter { Fail = new Win32Exception(2) };
        Assert.Throws<Win32Exception>(() => CrashWatchLink.Start(Launch, starter.Start));

        string token = Assert.Single(starter.Calls).Token;
        Assert.False(EventWaitHandle.TryOpenExisting(CrashWatch.StopEventName(token), out _));
        Assert.False(EventWaitHandle.TryOpenExisting(CrashWatch.BeatEventName(token), out _));
        Assert.False(EventWaitHandle.TryOpenExisting(CrashWatch.PanelEventName(token), out _));
    }

    /// <summary>
    /// An app the watcher started again takes that watcher over: its events (a beat, the stop and the panel reach the
    /// watcher's) and its process; should that watcher crash, its replacement gets the same token.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Adopt_TakesOverTheWatcher()
    {
        string token = CrashWatch.NewToken();
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, CrashWatch.StopEventName(token));
        using var beat = new EventWaitHandle(false, EventResetMode.AutoReset, CrashWatch.BeatEventName(token));
        using var panel = new EventWaitHandle(false, EventResetMode.ManualReset, CrashWatch.PanelEventName(token));
        using var watcher = StandIn.Start();
        using var starter = new Starter();

        using var link = CrashWatchLink.Adopt(Launch, new CrashWatchHandOver(token, watcher.Id, watcher.StartTicks), starter.Start);
        Assert.NotNull(link);
        Assert.Equal(token, link.Token);
        Assert.Equal(watcher.Id, link.WatcherProcessId);
        Assert.Empty(starter.Calls);

        link.Beat();
        Assert.True(beat.WaitOne(0));
        link.SetPanelOnScreen(true);
        Assert.True(panel.WaitOne(0));
        link.SetPanelOnScreen(false);
        Assert.False(panel.WaitOne(0));

        watcher.End(AccessViolation);
        Assert.True(await CrashTestWait.UntilAsync(() => starter.Calls.Count == 1), "the adopted watcher's crash was not followed");
        Assert.Equal(token, Assert.Single(starter.Calls).Token);

        link.Stop();
        Assert.True(stop.WaitOne(0));
    }

    /// <summary>
    /// The panel event is the one an adoption can do without: missing, the watcher is still adopted (a beat and the stop
    /// reach it), and telling it about the panel does nothing.
    /// </summary>
    [Fact]
    public void Adopt_WithoutThePanelEvent_StillAdopts()
    {
        string token = CrashWatch.NewToken();
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, CrashWatch.StopEventName(token));
        using var beat = new EventWaitHandle(false, EventResetMode.AutoReset, CrashWatch.BeatEventName(token));
        using var watcher = StandIn.Start();
        using var starter = new Starter();

        using var link = CrashWatchLink.Adopt(Launch, new CrashWatchHandOver(token, watcher.Id, watcher.StartTicks), starter.Start);
        Assert.NotNull(link);
        Assert.Equal(watcher.Id, link.WatcherProcessId);

        link.SetPanelOnScreen(true);
        Assert.False(EventWaitHandle.TryOpenExisting(CrashWatch.PanelEventName(token), out _));
        link.Beat();
        Assert.True(beat.WaitOne(0));
        link.Stop();
        Assert.True(stop.WaitOne(0));
    }

    /// <summary>
    /// A watcher that is gone, or cannot be told from a stranger, is not adopted: no events, another start time on the id, an
    /// id whose process ended, while a handle still keeps its process object and once none does. The app then starts a
    /// watcher of its own.
    /// </summary>
    [Fact]
    public void Adopt_RefusesWhatIsGone()
    {
        using var starter = new Starter();
        using var watcher = StandIn.Start();

        Assert.Null(CrashWatchLink.Adopt(Launch, new CrashWatchHandOver(CrashWatch.NewToken(), watcher.Id, watcher.StartTicks), starter.Start));

        string token = CrashWatch.NewToken();
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, CrashWatch.StopEventName(token));
        using var beat = new EventWaitHandle(false, EventResetMode.AutoReset, CrashWatch.BeatEventName(token));
        Assert.Null(CrashWatchLink.Adopt(Launch, new CrashWatchHandOver(token, watcher.Id, watcher.StartTicks + 1), starter.Start));

        var gone = StandIn.Start();
        int goneId = gone.Id;
        long goneTicks = gone.StartTicks;
        try
        {
            // Ended, while the test's own handle still keeps its process object, so its id and start time still name it:
            // what GitHub's runner once did with a handle of its own, when this adoption took the ended watcher.
            gone.End(AccessViolation);
            Assert.Null(CrashWatchLink.Adopt(Launch, new CrashWatchHandOver(token, goneId, goneTicks), starter.Start));
        }
        finally
        {
            gone.Dispose();
        }

        // And once no handle keeps it: the id names nothing, or another process.
        Assert.Null(CrashWatchLink.Adopt(Launch, new CrashWatchHandOver(token, goneId, goneTicks), starter.Start));

        Assert.Empty(starter.Calls);
    }

    /// <summary>A stand-in for starting the watcher: records each start's arguments, and starts a stand-in program.</summary>
    private sealed class Starter : IDisposable
    {
        /// <summary>The arguments of every start, in order.</summary>
        public ConcurrentQueue<CrashWatchArguments> Calls { get; } = new();

        /// <summary>The stand-ins started, in order.</summary>
        public ConcurrentQueue<StandIn> StandIns { get; } = new();

        /// <summary>When set, every start throws it (after recording its arguments).</summary>
        public Exception? Fail { get; set; }

        /// <summary>Starts a stand-in watcher (the link's starter).</summary>
        /// <param name="launch">What the watcher would get.</param>
        /// <param name="arguments">The watcher's command line.</param>
        /// <returns>The link's handle to the stand-in.</returns>
        /// <exception cref="Exception"><see cref="Fail"/>, when set.</exception>
        public WatchedProcess Start(CrashWatchLaunch launch, CrashWatchArguments arguments)
        {
            Calls.Enqueue(arguments);
            if (Fail is { } fail)
            {
                throw fail;
            }

            var standIn = StandIn.Start();
            StandIns.Enqueue(standIn);
            return standIn.Hand();
        }

        /// <summary>Ends every stand-in.</summary>
        public void Dispose()
        {
            foreach (var standIn in StandIns)
            {
                standIn.Dispose();
            }
        }
    }
}

/// <summary>
/// The watcher's own process mode (<see cref="CrashWatchCommand.Run"/>) on paths that start nothing: a command line that is
/// not a watcher's, events or an app that are gone, and a stop set before the watch, which ends it at once with Done. Runs
/// alone: a watch that gets going gives memory back (a collection and a trim of the test process).
/// </summary>
[Collection(ProcessMemoryCollection.Name)]
public sealed class CrashWatchCommandTests
{
    /// <summary>A command line that is not a complete watcher's is refused before anything is opened.</summary>
    [Fact]
    public void Run_RefusesAnIncompleteLine()
    {
        Assert.Equal(CrashWatchCommand.BadArguments, CrashWatchCommand.Run(["--watch-crashes"], _ => false));
        Assert.Equal(CrashWatchCommand.BadArguments, CrashWatchCommand.Run(["--watch-crashes", "--app", "1:2"], _ => false));
        Assert.Throws<ArgumentNullException>(() => CrashWatchCommand.Run(null!, _ => false));
        Assert.Throws<ArgumentNullException>(() => CrashWatchCommand.Run(["--watch-crashes"], null!));
    }

    /// <summary>Without the app's events (the app ended before the watcher opened them) there is nothing to watch.</summary>
    [Fact]
    public void Run_WithoutTheEvents_Fails()
    {
        var arguments = new CrashWatchArguments(Environment.ProcessId, WatchedProcess.CurrentStartTicks(), CrashWatch.NewToken(), Path.GetTempPath(), "BC-TEST.CrashWatchCommand", "en", false);
        Assert.Equal(CrashWatchCommand.Failed, CrashWatchCommand.Run(arguments.ToArguments(), _ => false));
    }

    /// <summary>
    /// An app that ended before the watcher opened it is not watched: while a handle still keeps its process object (its end
    /// could then be read) as once none does, so the outcome never depends on another program's handle.
    /// </summary>
    [Fact]
    public void Run_WithTheAppGone_Fails()
    {
        string token = CrashWatch.NewToken();
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, CrashWatch.StopEventName(token));
        using var beat = new EventWaitHandle(false, EventResetMode.AutoReset, CrashWatch.BeatEventName(token));
        var gone = StandIn.Start();
        int id = gone.Id;
        long ticks = gone.StartTicks;
        var arguments = new CrashWatchArguments(id, ticks, token, Path.GetTempPath(), "BC-TEST.CrashWatchCommand", "en", false);
        try
        {
            // The test's own handle keeps the ended app's object: a watcher that took it would start the app again.
            gone.End(0xC0000005);
            Assert.Equal(CrashWatchCommand.Failed, CrashWatchCommand.Run(arguments.ToArguments(), _ => false));
        }
        finally
        {
            gone.Dispose();
        }

        Assert.Equal(CrashWatchCommand.Failed, CrashWatchCommand.Run(arguments.ToArguments(), _ => false));
    }

    /// <summary>
    /// The whole watcher, for real, watching the test process itself with the stop event already set: it opens the events,
    /// the app and its window, and ends at once with Done, starting nothing. Run with the panel event there (as the app makes
    /// it) and without it (the watch can do without it).
    /// </summary>
    /// <param name="withPanel">Whether the panel event exists.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Run_WithTheStopSet_IsDoneAtOnce(bool withPanel)
    {
        string token = CrashWatch.NewToken();
        using var stop = new EventWaitHandle(true, EventResetMode.ManualReset, CrashWatch.StopEventName(token));
        using var beat = new EventWaitHandle(false, EventResetMode.AutoReset, CrashWatch.BeatEventName(token));
        using var panel = withPanel ? new EventWaitHandle(true, EventResetMode.ManualReset, CrashWatch.PanelEventName(token)) : null;
        var arguments = new CrashWatchArguments(Environment.ProcessId, WatchedProcess.CurrentStartTicks(), token, Path.GetTempPath(), "BC-TEST.CrashWatchCommand", "en", false);

        Assert.Equal(CrashWatchCommand.Done, CrashWatchCommand.Run(arguments.ToArguments(), _ => false));
    }
}

/// <summary>
/// How the crash watcher and the app open each other (<see cref="WatchedProcess.Open"/>, CLAUDE.md §2.85): by id and start
/// time, and only while the process runs.
/// </summary>
public sealed class WatchedProcessTests
{
    /// <summary>An access violation's exit code: a crash.</summary>
    private const uint AccessViolation = 0xC0000005;

    /// <summary>
    /// A running process opens by its id and start time; another start time, an id no process can have, and a process that
    /// ended do not, the last also while a handle still keeps its object, whose id and start time then still name it. GitHub's
    /// runner once kept such an object, and the app adopted an ended watcher (<c>CrashWatchLinkTests.Adopt_RefusesWhatIsGone</c>).
    /// </summary>
    [Fact]
    public void Open_TakesOnlyARunningProcessItsStartTimeNames()
    {
        using var running = StandIn.Start();
        using (var opened = WatchedProcess.Open(running.Id, running.StartTicks))
        {
            Assert.NotNull(opened);
            Assert.Equal(running.Id, opened.Id);
            Assert.False(opened.HasExited);
        }

        Assert.Null(WatchedProcess.Open(running.Id, running.StartTicks + 1));
        Assert.Null(WatchedProcess.Open(0, running.StartTicks));
        Assert.Null(WatchedProcess.Open(-1, running.StartTicks));

        var ended = StandIn.Start();
        int id = ended.Id;
        long ticks = ended.StartTicks;
        try
        {
            ended.End(AccessViolation);

            // The test's own handle keeps the ended process's object: its start time still names it, and Open still refuses it.
            Assert.Equal(ticks, ended.StartTicks);
            Assert.Null(WatchedProcess.Open(id, ticks));
        }
        finally
        {
            ended.Dispose();
        }

        Assert.Null(WatchedProcess.Open(id, ticks));
    }
}

/// <summary>
/// The command line the watcher starts the app again with (<see cref="CrashWatchSystem.AppArguments"/>): the words the app's
/// startup reads, so a change here changes every restart. The real start itself runs in the live check (CLAUDE.md §5).
/// </summary>
public sealed class CrashWatchSystemTests
{
    /// <summary>
    /// Into the notification area with this watcher handed over (the hand-over reads back as itself), and the panel's switch
    /// exactly when the panel is to come back: last, as a word of its own.
    /// </summary>
    [Fact]
    public void AppArguments_AddThePanelsSwitchOnlyWhenAsked()
    {
        var handOver = new CrashWatchHandOver(CrashWatch.NewToken(), 4242, 638_700_000_000_000_000);
        string[] plain = CrashWatchSystem.AppArguments(handOver, restorePanel: false).Split(' ');
        string[] withPanel = CrashWatchSystem.AppArguments(handOver, restorePanel: true).Split(' ');

        Assert.Equal([StartupRegistration.BackgroundSwitch, CrashWatch.TokenSwitch, handOver.ToArgument()], plain);
        Assert.Equal([.. plain, CrashWatch.RestorePanelSwitch], withPanel);
        Assert.Equal(handOver, CrashWatchHandOver.TryParse(plain[2]));
        Assert.Throws<ArgumentNullException>(() => CrashWatchSystem.AppArguments(null!, true));
    }
}
