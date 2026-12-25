using System.Collections.Concurrent;
using BetterClipboard.Core.Integrations;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The wait for a file's events to stop, and the turns that follow (<see cref="SettledPaths"/>): once per save, whatever the
/// events' timing, again until it is done, never two at a time for one file, and never an exception into the folder watch that
/// raised the event, which would end the process.
/// </summary>
public sealed class SettledPathsTests
{
    /// <summary>How long a test waits for what must happen by itself before it fails.</summary>
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private readonly ConcurrentQueue<string> acted = new();
    private readonly FileLedger ledger = new(DateTimeOffset.UtcNow);

    /// <summary>
    /// The finding: an event that arrives in the instant the wait of an earlier one ends. Four threads raise events for the
    /// same few paths without any wait, so every event meets the end of another; none of it may throw. With the watchers' old
    /// code it does within a second.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Events_AsWaitsEnd_NeverThrow()
    {
        int turns = 0;
        using var paths = new SettledPaths(TimeSpan.Zero, ledger, _ =>
        {
            Interlocked.Increment(ref turns);
            return Task.FromResult(true);
        });
        var stop = DateTime.UtcNow.AddSeconds(1);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (int i = 0; DateTime.UtcNow < stop; i++)
            {
                paths.Touch($"BC-TEST {i % 3}");
            }
        }, TestContext.Current.CancellationToken)));

        // Every path had its turn in the end: a flow of turns that got lost would leave its path here for good.
        await UntilAsync(() => Volatile.Read(ref turns) > 0 && paths.Count == 0 && ledger.HoldCount == 0);
    }

    /// <summary>
    /// The rules under load, with every timing: eight threads save files (raise a file's version, then its event) while turns
    /// read them, some of which need several tries, and looks for missed files take the same ones at the same time. No file
    /// ever has two turns at once, and in the end the last version of every file was read by a turn that said it was done.
    /// Nothing is left behind.
    /// </summary>
    /// <param name="quietMs">The quiet time: none, so that every event meets the end of a turn, or a little.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task EveryEvent_HasATurnAfterIt_AndNoFileHasTwoAtOnce(int quietMs)
    {
        const int files = 12;
        int[] version = new int[files], read = new int[files], inside = new int[files];
        int overlaps = 0, tries = 0;
        using var paths = new SettledPaths(TimeSpan.FromMilliseconds(quietMs), ledger, async turn =>
        {
            int file = int.Parse(turn.Path);
            if (Interlocked.Increment(ref inside[file]) != 1)
            {
                Interlocked.Increment(ref overlaps);
            }

            int seen = Volatile.Read(ref version[file]);
            if (seen % 3 == 0)
            {
                await Task.Yield();
            }

            // Every fifth try finds the file locked: it has to come again by itself.
            bool done = Interlocked.Increment(ref tries) % 5 != 0;
            if (done)
            {
                Volatile.Write(ref read[file], seen);
            }

            Interlocked.Decrement(ref inside[file]);
            return done;
        })
        {
            Pause = _ => TimeSpan.FromMilliseconds(1),
        };
        for (int round = 0; round < 40; round++)
        {
            await Task.WhenAll(Enumerable.Range(0, 8).Select(thread => Task.Run(async () =>
            {
                var random = new Random((round * 8) + thread);
                for (int i = 0; i < 60; i++)
                {
                    int file = random.Next(files);
                    Interlocked.Increment(ref version[file]);
                    if (random.Next(8) == 0)
                    {
                        await paths.TakeAsync($"{file}");
                    }
                    else
                    {
                        paths.Touch($"{file}");
                    }

                    Thread.SpinWait(random.Next(300));
                }
            }, TestContext.Current.CancellationToken)));
            await UntilAsync(() => paths.Count == 0);
            Assert.Equal(version, read);
        }

        Assert.Equal(0, overlaps);
        await UntilAsync(() => ledger.HoldCount == 0);
    }

    /// <summary>
    /// One file, changed by every thread there is, without a pause: over and over its object closes in the same moment another
    /// thread needs a new one. The one that leaves must not take the new one with it, or the next event would start a second
    /// flow of turns beside the first.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task OneFile_ChangedWithoutAPause_NeverHasTwoTurnsAtOnce()
    {
        int inside = 0, overlaps = 0, turns = 0;
        using var paths = new SettledPaths(TimeSpan.Zero, ledger, async _ =>
        {
            if (Interlocked.Increment(ref inside) != 1)
            {
                Interlocked.Increment(ref overlaps);
            }

            // Now and then long enough for a second flow, if there is one, to be seen.
            if (Interlocked.Increment(ref turns) % 16 == 0)
            {
                await Task.Yield();
                Thread.SpinWait(200);
            }

            Interlocked.Decrement(ref inside);
            return true;
        });
        // For two seconds, and until it happened often enough: a busy machine takes longer.
        var began = DateTime.UtcNow;
        await Task.WhenAll(Enumerable.Range(0, Math.Max(4, Environment.ProcessorCount / 2)).Select(thread => Task.Run(() =>
        {
            for (int i = 0; DateTime.UtcNow - began < TimeSpan.FromSeconds(Volatile.Read(ref turns) > 1_000 ? 2 : 30); i++)
            {
                paths.Touch("BC-TEST");
                Thread.SpinWait((i * 7 % 60) + thread);
            }
        }, TestContext.Current.CancellationToken)));
        await UntilAsync(() => paths.Count == 0 && ledger.HoldCount == 0);
        Assert.Equal(0, overlaps);
        Assert.True(turns > 1_000, $"Only {turns} turns.");
    }

    /// <summary>A stop in the instant waits end does not throw either, and nothing begins after it.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Stop_AsWaitsEnd_NeverThrows_AndEndsIt()
    {
        for (int round = 0; round < 200; round++)
        {
            var paths = new SettledPaths(TimeSpan.FromMilliseconds(1), ledger, Act);
            for (int i = 0; i < 20; i++)
            {
                paths.Touch($"BC-TEST {i}");
            }

            Thread.SpinWait(round * 1_000);
            paths.Dispose();
            paths.Touch("BC-TEST after");
        }

        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.DoesNotContain("BC-TEST after", acted);
    }

    /// <summary>The several events of one save are one turn, after the last of them, whatever the case of the name.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task ABurst_IsOneTurn_AfterItsLastEvent()
    {
        var quiet = TimeSpan.FromMilliseconds(300);
        using var paths = new SettledPaths(quiet, ledger, Act);
        for (int i = 0; i < 8; i++)
        {
            paths.Touch(i % 2 == 0 ? @"C:\BC-TEST\a.png" : @"c:\bc-test\A.PNG");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.Empty(acted);
        await UntilAsync(() => !acted.IsEmpty);
        await Task.Delay(quiet * 2, TestContext.Current.CancellationToken);
        Assert.Single(acted);
    }

    /// <summary>Different files do not wait for each other, and a file saved again later gets another turn.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task EachFile_HasItsOwnWait()
    {
        using var paths = new SettledPaths(TimeSpan.FromMilliseconds(30), ledger, Act);
        paths.Touch("BC-TEST a");
        paths.Touch("BC-TEST b");
        await UntilAsync(() => acted.Count == 2);

        paths.Touch("BC-TEST a");
        await UntilAsync(() => acted.Count == 3);
        Assert.Equal(["BC-TEST a", "BC-TEST a", "BC-TEST b"], acted.Order());
    }

    /// <summary>
    /// A file whose turn takes long (a slow drive) holds up no other, and an event that comes for it meanwhile neither waits
    /// nor starts a second turn beside the first: it gets one after it.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task ALongTurn_HoldsUpNobody()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var paths = new SettledPaths(TimeSpan.Zero, ledger, async turn =>
        {
            acted.Enqueue(turn.Path);
            if (turn.Path == "BC-TEST slow")
            {
                await gate.Task;
            }

            return true;
        });
        paths.Touch("BC-TEST slow");
        await UntilAsync(() => acted.Count == 1);
        paths.Touch("BC-TEST quick");
        await UntilAsync(() => acted.Count == 2 && paths.Count == 1);
        paths.Touch("BC-TEST slow");
        paths.Touch("BC-TEST slow");
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(2, acted.Count);
        Assert.Equal(1, ledger.HoldCount);
        gate.SetResult();
        await UntilAsync(() => acted.Count == 3 && paths.Count == 0 && ledger.HoldCount == 0);
    }

    /// <summary>
    /// A file that is not done is asked for again by itself until it is, with its notes from the try before. All that time
    /// the ledger holds its mark back.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task NotDone_IsTriedAgain_UntilItIs()
    {
        var waits = new ConcurrentQueue<TimeSpan>();
        using var paths = new SettledPaths(TimeSpan.Zero, ledger, turn =>
        {
            int tries = (int)(turn.Memo ?? 0) + 1;
            turn.Memo = tries;
            waits.Enqueue(turn.Waited);
            acted.Enqueue(turn.Path);
            return Task.FromResult(tries == 4);
        })
        {
            Pause = _ => TimeSpan.FromMilliseconds(50),
        };
        paths.Touch("BC-TEST");
        await UntilAsync(() => acted.Count == 2);
        Assert.Equal(1, ledger.HoldCount);
        await UntilAsync(() => paths.Count == 0 && ledger.HoldCount == 0);
        Assert.Equal(4, acted.Count);
        Assert.Equal(waits.Order(), waits);
        Assert.InRange(waits.Last(), TimeSpan.FromMilliseconds(140), Soon);
    }

    /// <summary>
    /// An event during the pause between two tries ends the pause, however long it is, and starts over: the notes and the
    /// waiting so far belonged to what the file was before. Repeated with every timing: an event in the very instant the pause
    /// begins must not be slept through.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task AnEvent_EndsThePause()
    {
        for (int round = 0; round < 300; round++)
        {
            int tries = 0;
            object? memo = "none";
            var waited = TimeSpan.MaxValue;
            using var paths = new SettledPaths(TimeSpan.Zero, ledger, turn =>
            {
                if (Interlocked.Increment(ref tries) == 1)
                {
                    turn.Memo = "BC-TEST";
                    return Task.FromResult(false);
                }

                (memo, waited) = (turn.Memo, turn.Waited);
                return Task.FromResult(true);
            })
            {
                Pause = _ => TimeSpan.FromHours(1),
            };
            paths.Touch("BC-TEST");
            while (Volatile.Read(ref tries) == 0)
            {
                Thread.Yield();
            }

            Thread.SpinWait(round * 20);
            paths.Touch("BC-TEST");
            await UntilAsync(() => paths.Count == 0);
            Assert.Null(memo);
            Assert.InRange(waited, TimeSpan.Zero, Soon);
        }
    }

    /// <summary>What a look for missed files finds is dealt with at once, and the look can read what became of it.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task ATakenFile_IsDealtWithAtOnce()
    {
        bool owed = false;
        using var paths = new SettledPaths(TimeSpan.FromHours(1), ledger, turn =>
        {
            owed = turn.IsOwed;
            turn.Memo = "BC-TEST done";
            return Task.FromResult(true);
        });
        var turn = await paths.TakeAsync("BC-TEST");
        Assert.Equal("BC-TEST done", turn!.Memo);
        Assert.True(owed);
        Assert.Equal(0, paths.Count);
        Assert.Equal(0, ledger.HoldCount);
    }

    /// <summary>
    /// What cannot be dealt with at the first try goes on by itself, so the look goes on too; and a file somebody is at
    /// already is not taken a second time, but its next turn knows that it is owed.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task ATakenFile_ThatIsNotDone_GoesOnByItself()
    {
        var locked = true;
        var owed = new ConcurrentQueue<bool>();
        using var paths = new SettledPaths(TimeSpan.FromMilliseconds(1), ledger, turn =>
        {
            owed.Enqueue(turn.IsOwed);
            return Task.FromResult(!Volatile.Read(ref locked));
        })
        {
            Pause = _ => TimeSpan.FromMilliseconds(20),
        };
        paths.Touch("BC-TEST");
        await UntilAsync(() => owed.Count >= 2);
        Assert.DoesNotContain(true, owed);
        Assert.Null(await paths.TakeAsync("BC-TEST"));
        await UntilAsync(() => owed.Contains(true));
        Assert.NotNull(await paths.TakeAsync("BC-TEST other"));
        Assert.Equal(2, paths.Count);
        Assert.Equal(2, ledger.HoldCount);
        Volatile.Write(ref locked, false);
        await UntilAsync(() => paths.Count == 0 && ledger.HoldCount == 0);
    }

    /// <summary>
    /// A stop ends a pause of an hour at once, begins nothing more, and leaves the holds of what is not done in the ledger:
    /// that is what the next start still has to do.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Stop_LeavesWhatIsOwed()
    {
        var paths = new SettledPaths(TimeSpan.Zero, ledger, turn =>
        {
            acted.Enqueue(turn.Path);
            return Task.FromResult(turn.Path == "BC-TEST done");
        })
        {
            Pause = _ => TimeSpan.FromHours(1),
        };
        paths.Touch("BC-TEST done");
        paths.Touch("BC-TEST locked");
        await UntilAsync(() => acted.Count == 2 && paths.Count == 1 && ledger.HoldCount == 1);
        paths.Dispose();
        paths.Dispose();
        paths.Touch("BC-TEST late");
        Assert.Null(await paths.TakeAsync("BC-TEST late"));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(2, acted.Count);
        Assert.Equal(1, ledger.HoldCount);
    }

    /// <summary>The pauses: short while a file may only be a moment late, never longer than five minutes.</summary>
    /// <param name="waitedMs">How long it has been tried.</param>
    /// <param name="pauseMs">The pause that follows.</param>
    [Theory]
    [InlineData(0, 100)]
    [InlineData(800, 100)]
    [InlineData(8_000, 1_000)]
    [InlineData(2_400_000, 300_000)]
    [InlineData(86_400_000, 300_000)]
    public void Pauses_GrowWithTheWaiting(int waitedMs, int pauseMs) =>
        Assert.Equal(TimeSpan.FromMilliseconds(pauseMs), SettledPaths.PauseAfter(TimeSpan.FromMilliseconds(waitedMs)));

    /// <summary>A turn that fails, at once or later, costs only itself.</summary>
    /// <returns>A task completing when done.</returns>
    /// <exception cref="InvalidOperationException">Never out of the test: the failure under test.</exception>
    [Fact]
    public async Task AFailingTurn_StopsNothing()
    {
        using var paths = new SettledPaths(TimeSpan.FromMilliseconds(10), ledger, async turn =>
        {
            acted.Enqueue(turn.Path);
            if (turn.Path == "BC-TEST later")
            {
                await Task.Yield();
            }

            throw new InvalidOperationException("BC-TEST");
        });
        paths.Touch("BC-TEST at once");
        paths.Touch("BC-TEST later");
        await UntilAsync(() => acted.Count == 2);
        paths.Touch("BC-TEST at once");
        await UntilAsync(() => acted.Count == 3 && paths.Count == 0);
    }

    /// <summary>What is no path or no wait is refused or ignored.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Arguments_AreChecked()
    {
        Assert.Throws<ArgumentNullException>(() => new SettledPaths(TimeSpan.Zero, ledger, null!));
        Assert.Throws<ArgumentNullException>(() => new SettledPaths(TimeSpan.Zero, null!, Act));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SettledPaths(TimeSpan.FromMilliseconds(-1), ledger, Act));
        using var paths = new SettledPaths(TimeSpan.Zero, ledger, Act);
        paths.Touch(string.Empty);
        paths.Touch(null!);
        Assert.Null(await paths.TakeAsync(string.Empty));
        Assert.Equal(0, ledger.HoldCount);
        paths.Dispose();
        paths.Dispose();
    }

    /// <summary>Notes a turn.</summary>
    /// <param name="turn">The turn.</param>
    /// <returns>Done.</returns>
    private Task<bool> Act(PathTurn turn)
    {
        acted.Enqueue(turn.Path);
        return Task.FromResult(true);
    }

    /// <summary>Polls until something holds.</summary>
    /// <param name="condition">What.</param>
    /// <returns>A task completing once it holds.</returns>
    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Soon;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "It did not happen in time.");
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }
}
