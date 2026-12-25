using BetterClipboard.Core.Integrations;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// What is dealt with and what is not (<see cref="FileLedger"/>): whenever BetterClipboard ends, the page kept then leads the
/// next start to every file that is left, and to no other.
/// </summary>
public sealed class FileLedgerTests
{
    /// <summary>When the ledgers of these tests begin; the clock is an hour later.</summary>
    private static readonly DateTimeOffset Begin = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    /// <summary>With one file after the other, the mark is the last file's time, and nothing else is kept: what it always was.</summary>
    [Fact]
    public void OneAfterTheOther_TheMarkFollows()
    {
        var ledger = Create();
        Assert.Equal(Begin, ledger.Since);
        AssertPage(ledger, Begin);
        for (int i = 1; i <= 3; i++)
        {
            long hold = ledger.Hold();
            Assert.Equal(LedgerAnswer.New, ledger.Ask(At(i)));
            ledger.Place(hold, At(i).WrittenUtc);
            AssertPage(ledger, At(i - 1).WrittenUtc);
            ledger.DealtWith(hold, At(i));
            AssertPage(ledger, At(i).WrittenUtc);
            ledger.Release(hold);
            AssertPage(ledger, At(i).WrittenUtc);
            Assert.Equal(LedgerAnswer.DealtWith, ledger.Ask(At(i)));
        }

        Assert.Equal(0, ledger.HoldCount);
    }

    /// <summary>
    /// The findings: a newer file is dealt with while an older one is under way (in a catch-up, locked, not stored). The mark
    /// stays before the older one, the newer one is kept by name, and both are over once the older one is.
    /// </summary>
    [Fact]
    public void AnOlderFileUnderWay_HoldsTheMarkBack()
    {
        var ledger = Create();
        long slow = ledger.Hold();
        ledger.Place(slow, At(1).WrittenUtc);
        foreach (int i in (int[])[3, 2, 4])
        {
            Deal(ledger, i);
        }

        AssertPage(ledger, Begin, At(2), At(3), At(4));

        // An end now: the next start knows the three and finds the one.
        var next = Reopen(ledger);
        Assert.Equal([LedgerAnswer.New, LedgerAnswer.DealtWith, LedgerAnswer.DealtWith, LedgerAnswer.DealtWith], Enumerable.Range(1, 4).Select(i => next.Ask(At(i))));
        AssertPage(next, At(4).WrittenUtc);

        // Its hold stays until it is released: the same file may have been saved again meanwhile.
        ledger.DealtWith(slow, At(1));
        AssertPage(ledger, At(1).WrittenUtc, At(2), At(3), At(4));
        ledger.Release(slow);
        AssertPage(ledger, At(4).WrittenUtc);
    }

    /// <summary>
    /// A file whose time nobody knows yet (it changed a moment ago) keeps the mark where it is, and what moved the mark
    /// before stays: one file after the other must not leave a list behind.
    /// </summary>
    [Fact]
    public void AFileJustChanged_KeepsTheMarkWhereItIs()
    {
        var ledger = Create();
        Deal(ledger, 1);
        long changed = ledger.Hold();
        AssertPage(ledger, At(1).WrittenUtc);
        Deal(ledger, 3);
        AssertPage(ledger, At(1).WrittenUtc, At(3));

        // It was nothing: gone, or dealt with already.
        ledger.Release(changed);
        AssertPage(ledger, At(3).WrittenUtc);
    }

    /// <summary>
    /// A file that turns out to be older than the mark takes it back: with two folders, or a slow drive, the newer one's event
    /// can be first.
    /// </summary>
    [Fact]
    public void AnOlderFileThatTurnsUp_TakesTheMarkBack()
    {
        var ledger = Create();
        Deal(ledger, 1);
        Deal(ledger, 3);
        Deal(ledger, 5);
        AssertPage(ledger, At(5).WrittenUtc);
        long late = ledger.Hold();
        ledger.Place(late, At(2).WrittenUtc);
        AssertPage(ledger, At(1).WrittenUtc, At(3), At(5));

        ledger.Release(late);
        AssertPage(ledger, At(5).WrittenUtc);

        // An old file that somebody copied in is no reason to go back: no later start would look for it. Its hold still
        // stands for a newer version of it.
        long old = ledger.Hold();
        ledger.Place(old, Begin.AddDays(-1));
        ledger.Place(old, Begin);
        AssertPage(ledger, At(5).WrittenUtc);
        Deal(ledger, 7);
        AssertPage(ledger, At(5).WrittenUtc, At(7));
        ledger.Release(old);
        AssertPage(ledger, At(7).WrittenUtc);
    }

    /// <summary>
    /// A file is saved again while its first version is stored: its hold stays for the newer version, which must not be
    /// passed either.
    /// </summary>
    [Fact]
    public void ANewerVersion_IsStillHeld()
    {
        var ledger = Create();
        long hold = ledger.Hold();
        ledger.Place(hold, At(1).WrittenUtc);
        ledger.DealtWith(hold, At(1));
        Deal(ledger, 3);
        AssertPage(ledger, At(1).WrittenUtc, At(3));
        ledger.Place(hold, At(2).WrittenUtc);
        ledger.DealtWith(hold, At(2));
        ledger.Release(hold);
        AssertPage(ledger, At(3).WrittenUtc);
    }

    /// <summary>Two files of the same instant (a drive that keeps whole seconds) are two files: the mark does not pass the second.</summary>
    [Fact]
    public void TwoFilesOfOneInstant_AreTwo()
    {
        var ledger = Create();
        var (one, other) = (new FileStamp(At(1).WrittenTicks, 10), new FileStamp(At(1).WrittenTicks, 20));
        long hold = ledger.Hold();
        ledger.Place(hold, other.WrittenUtc);
        long first = ledger.Hold();
        ledger.DealtWith(first, one);
        ledger.Release(first);
        AssertPage(ledger, Begin, one);
        Assert.Equal(LedgerAnswer.New, ledger.Ask(other));
        ledger.DealtWith(hold, other);
        ledger.Release(hold);
        AssertPage(ledger, At(1).WrittenUtc);
    }

    /// <summary>
    /// Two files of the same instant and the same size are told apart by what is in them, also by the next start. One that was
    /// left out unread is known by time and size alone.
    /// </summary>
    [Fact]
    public void Twins_AreToldApartByTheirContent()
    {
        var ledger = Create();
        var unread = new FileStamp(At(1).WrittenTicks, 10);
        FileStamp one = unread.WithContent([1, 2, 3]), twin = unread.WithContent([3, 2, 1]);
        Assert.Equal(one, unread.WithContent([1, 2, 3]));
        Assert.NotEqual(0, one.Content);
        Assert.NotEqual(one, twin);
        Assert.True(one.HasTimeAndSizeOf(twin));

        long under = ledger.Hold();
        long hold = ledger.Hold();
        ledger.DealtWith(hold, one);
        ledger.Release(hold);
        foreach (var asked in (FileLedger[])[ledger, Reopen(ledger)])
        {
            Assert.Equal(LedgerAnswer.ReadIt, asked.Ask(unread));
            Assert.Equal(LedgerAnswer.DealtWith, asked.Ask(one));
            Assert.Equal(LedgerAnswer.New, asked.Ask(twin));
            Assert.Equal(LedgerAnswer.New, asked.Ask(unread with { Length = 11 }));
            Assert.Equal(LedgerAnswer.New, asked.Ask(unread with { WrittenTicks = unread.WrittenTicks + 1 }));
        }

        ledger.LeaveOut([unread]);
        Assert.Equal(LedgerAnswer.DealtWith, ledger.Ask(unread));
        Assert.Equal(LedgerAnswer.DealtWith, ledger.Ask(twin));
        ledger.Release(under);
    }

    /// <summary>The older files of a long absence that a limit leaves out are known from then on, and the mark passes them.</summary>
    [Fact]
    public void LeftOut_IsDealtWith()
    {
        var ledger = Create();
        long look = ledger.Hold();
        ledger.LeaveOut([At(1), At(2)]);
        ledger.LeaveOut([]);
        ledger.Place(look, At(3).WrittenUtc);
        AssertPage(ledger, At(2).WrittenUtc);
        Assert.Equal(LedgerAnswer.DealtWith, ledger.Ask(At(2)));
        ledger.Release(look);
    }

    /// <summary>
    /// The PC's clock was wrong for a moment: a file from tomorrow does not move the mark, or the next start would look at
    /// nothing until tomorrow. It is known by name instead. A mark from tomorrow, kept by an older version, counts as now.
    /// </summary>
    [Fact]
    public void AFileFromTomorrow_DoesNotMoveTheMark()
    {
        var clock = new Clock(Begin.AddHours(1));
        var ledger = Create(clock);
        var tomorrow = new FileStamp(Begin.AddDays(1).UtcTicks, 1);
        long hold = ledger.Hold();
        ledger.DealtWith(hold, tomorrow);
        ledger.Release(hold);
        AssertPage(ledger, Begin, tomorrow);
        Deal(ledger, 1);
        AssertPage(ledger, At(1).WrittenUtc, tomorrow);

        // Something is under way meanwhile: it is held by today's mark, not by tomorrow's file.
        long under = ledger.Hold();
        Deal(ledger, 3);
        AssertPage(ledger, At(1).WrittenUtc, At(3), tomorrow);
        ledger.Release(under);

        // The next day it is a file like any other.
        clock.Now = Begin.AddDays(2);
        AssertPage(ledger, tomorrow.WrittenUtc);

        // A network drive's clock is a few seconds ahead: no reason to keep a list.
        clock.Now = Begin.AddDays(3);
        var ahead = new FileStamp(clock.Now.AddSeconds(20).UtcTicks, 1);
        hold = ledger.Hold();
        ledger.DealtWith(hold, ahead);
        ledger.Release(hold);
        AssertPage(ledger, ahead.WrittenUtc);

        var fromTomorrow = new FileLedger(Begin.AddDays(9), null, clock);
        Assert.Equal(clock.Now + FileLedger.ClockTolerance, fromTomorrow.Since);

        // The clock was wrong when the ledger began, and is put right: what is kept then is today's, and so is the next look.
        clock.Now = Begin.AddHours(1);
        Assert.Equal(clock.Now + FileLedger.ClockTolerance, fromTomorrow.Read().Mark);
        Assert.InRange(fromTomorrow.MissedSince(clock.Now), Begin, clock.Now + FileLedger.ClockTolerance);
    }

    /// <summary>
    /// Where a look begins after nobody watched for a while: at the mark; earlier when another folder's files moved it on
    /// meanwhile; never before the ledger began.
    /// </summary>
    [Fact]
    public void ALookForMissedFiles_BeginsEarlyEnough()
    {
        var ledger = Create();
        Assert.Equal(Begin, ledger.MissedSince(Begin.AddMinutes(30)));
        Deal(ledger, 10);
        Assert.Equal(At(10).WrittenUtc, ledger.MissedSince(Begin.AddMinutes(30)));
        Deal(ledger, 40);
        Assert.Equal(Begin.AddMinutes(30) - FileLedger.ClockTolerance, ledger.MissedSince(Begin.AddMinutes(30)));
        Assert.Equal(Begin, ledger.MissedSince(Begin.AddMinutes(-30)));
    }

    /// <summary>What is kept as text comes back the same; what somebody damaged is left out and costs nothing else.</summary>
    [Fact]
    public void ThePage_ComesBackFromText()
    {
        var ledger = Create();
        long hold = ledger.Hold();
        foreach (int i in (int[])[3, 1, 2])
        {
            Deal(ledger, i);
        }

        var page = ledger.Read();
        Assert.Equal([At(1), At(2), At(3)], LedgerPage.ParseBeyond(page.FormatBeyond()));
        ledger.Release(hold);
        Assert.Equal(string.Empty, ledger.Read().FormatBeyond());

        Assert.Empty(LedgerPage.ParseBeyond(null));
        Assert.Empty(LedgerPage.ParseBeyond(string.Empty));
        string good = $"{At(7).WrittenTicks}:{At(7).Length}:{At(7).Content:x}";
        Assert.Equal([At(7)], LedgerPage.ParseBeyond($"x {good}  :5:1 5::1 5:5: 1:2 1:2:3:4 -1:4:1 1:4:-1 1:4:g 99999999999999999999:1:1 {long.MaxValue}:1:1"));
    }

    /// <summary>A hold that is gone (released twice, or never made) changes nothing, and is not made again by what comes after.</summary>
    [Fact]
    public void AReleasedHold_StaysReleased()
    {
        var ledger = Create();
        long hold = ledger.Hold();
        ledger.Release(hold);
        ledger.Release(hold);
        ledger.Release(12_345);
        ledger.Place(hold, At(1).WrittenUtc);
        ledger.DealtWith(hold, At(2));
        Assert.Equal(0, ledger.HoldCount);
        AssertPage(ledger, At(2).WrittenUtc);
        Assert.Throws<ArgumentNullException>(() => ledger.LeaveOut(null!));
    }

    /// <summary>Every change is told, so whoever keeps the pages misses none.</summary>
    [Fact]
    public void EveryChange_IsTold()
    {
        var ledger = Create();
        int told = 0;
        ledger.Changed += () => told++;
        long hold = ledger.Hold();
        ledger.Place(hold, At(1).WrittenUtc);
        ledger.DealtWith(hold, At(1));
        ledger.Release(hold);
        ledger.LeaveOut([At(2)]);
        Assert.Equal(5, told);
    }

    /// <summary>
    /// Eight threads deal with files at once, in any order and at any speed, while another one keeps asking for the page, as
    /// if BetterClipboard ended right then. No page ever claims a file that is still under way, or misses one that was dealt
    /// with before the page was asked for. A state that is changed in two steps, or a change that is lost to another one, shows
    /// here at once.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AnyPage_AtAnyMoment_IsRight()
    {
        const int files = 6_000;
        const int placed = 1, dealing = 2, dealt = 3;
        var ledger = new FileLedger(Begin, null, new Clock(Begin.AddDays(1)));
        var states = new int[files];
        int next = -1, pages = 0;
        bool done = false;
        string? wrong = null;
        var reader = Task.Run(() =>
        {
            var before = new int[files];
            while (!Volatile.Read(ref done) && wrong is null)
            {
                Copy(states, before);
                var page = ledger.Read();
                var kept = page.Beyond.ToHashSet();
                for (int i = 0; i < files; i++)
                {
                    bool claimed = File(i).WrittenUtc <= page.Mark || kept.Contains(File(i));
                    if (before[i] == dealt && !claimed)
                    {
                        wrong = $"file {i} was dealt with and is missing";
                    }
                    else if (before[i] == placed && Volatile.Read(ref states[i]) == placed && claimed)
                    {
                        wrong = $"file {i} is under way and is claimed";
                    }
                }

                pages++;
            }
        }, TestContext.Current.CancellationToken);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(thread => Task.Run(() =>
        {
            var random = new Random(thread);
            for (int i = Interlocked.Increment(ref next); i < files; i = Interlocked.Increment(ref next))
            {
                long hold = ledger.Hold();
                ledger.Place(hold, File(i).WrittenUtc);
                Volatile.Write(ref states[i], placed);
                Thread.SpinWait(random.Next(i % 50 == 0 ? 200_000 : 2_000));
                Volatile.Write(ref states[i], dealing);
                ledger.DealtWith(hold, File(i));
                Volatile.Write(ref states[i], dealt);
                ledger.Release(hold);
            }
        }, TestContext.Current.CancellationToken)));
        Volatile.Write(ref done, true);
        await reader;

        Assert.Null(wrong);
        Assert.True(pages > 10, $"Only {pages} pages.");
        Assert.Equal(0, ledger.HoldCount);
        Assert.Equal(File(files - 1).WrittenUtc, ledger.Read().Mark);
        Assert.Empty(ledger.Read().Beyond);

        static FileStamp File(int i) => new(Begin.UtcTicks + 1 + i, i % 3);

        static void Copy(int[] from, int[] to)
        {
            for (int i = 0; i < from.Length; i++)
            {
                to[i] = Volatile.Read(ref from[i]);
            }
        }
    }

    /// <summary>A ledger that began an hour ago.</summary>
    /// <param name="clock">The clock; <see langword="null"/> for one that stands an hour after <see cref="Begin"/>.</param>
    /// <returns>The ledger.</returns>
    private static FileLedger Create(Clock? clock = null) => new(Begin, null, clock ?? new Clock(Begin.AddHours(1)));

    /// <summary>The ledger of the next start, from what is kept of this one.</summary>
    /// <param name="ledger">This one.</param>
    /// <returns>The next one.</returns>
    private static FileLedger Reopen(FileLedger ledger)
    {
        var page = ledger.Read();
        return new FileLedger(page.Mark, LedgerPage.ParseBeyond(page.FormatBeyond()), new Clock(Begin.AddHours(1)));
    }

    /// <summary>A file written so many minutes after the beginning.</summary>
    /// <param name="minute">The minute.</param>
    /// <returns>Its stamp.</returns>
    private static FileStamp At(int minute) => new(Begin.AddMinutes(minute).UtcTicks, 1_000 + minute, long.MaxValue - minute);

    /// <summary>Deals with a file from its first event to its end.</summary>
    /// <param name="ledger">The ledger.</param>
    /// <param name="minute">The file (<see cref="At"/>).</param>
    private static void Deal(FileLedger ledger, int minute)
    {
        long hold = ledger.Hold();
        ledger.Place(hold, At(minute).WrittenUtc);
        ledger.DealtWith(hold, At(minute));
        ledger.Release(hold);
    }

    /// <summary>Checks what the ledger would keep now.</summary>
    /// <param name="ledger">The ledger.</param>
    /// <param name="mark">The mark.</param>
    /// <param name="beyond">The files beyond it.</param>
    private static void AssertPage(FileLedger ledger, DateTimeOffset mark, params FileStamp[] beyond)
    {
        var page = ledger.Read();
        Assert.Equal(mark, page.Mark);
        Assert.Equal(beyond, page.Beyond);
    }

    /// <summary>A clock that a test sets.</summary>
    /// <param name="now">What it shows first.</param>
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        /// <summary>What it shows.</summary>
        public DateTimeOffset Now { get; set; } = now;

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
