using BetterClipboard.Core.Integrations;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Work that many ask for and one does (<see cref="CoalescedWork"/>): never two runs at once, no asking without a run after it,
/// and nobody who asks ever waits.
/// </summary>
public sealed class CoalescedWorkTests
{
    /// <summary>How long a test waits for what must happen by itself before it fails.</summary>
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The two rules under load: eight threads change something and ask, thousands of times and with every timing, so that
    /// many askings meet the end of a run. No two runs overlap, and in the end the last change was seen: an asking that fell
    /// between two runs would be missing.
    /// </summary>
    /// <param name="yields">Whether the work gives its thread back in the middle, so a run goes on where another thread is.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryAsking_HasARunAfterIt_AndRunsNeverOverlap(bool yields)
    {
        int changes = 0, seen = 0, inside = 0, overlaps = 0, runs = 0;
        int plain = 0; // written by the runs only, without any protection: each must see what the one before it wrote
        var work = new CoalescedWork("BC-TEST", async () =>
        {
            if (Interlocked.Increment(ref inside) != 1)
            {
                Interlocked.Increment(ref overlaps);
            }

            int now = Volatile.Read(ref changes);
            plain++;
            if (yields)
            {
                await Task.Yield();
            }

            Volatile.Write(ref seen, now);
            Interlocked.Increment(ref runs);
            Interlocked.Decrement(ref inside);
        });
        for (int round = 0; round < 200; round++)
        {
            await Task.WhenAll(Enumerable.Range(0, 8).Select(thread => Task.Run(() =>
            {
                for (int i = 0; i < 25; i++)
                {
                    Interlocked.Increment(ref changes);
                    if ((i + thread) % 5 == 0)
                    {
                        _ = work.AskHere();
                    }
                    else
                    {
                        work.Ask();
                    }

                    Thread.SpinWait((thread * i) % 40);
                }
            }, TestContext.Current.CancellationToken)));
            await UntilAsync(() => !work.IsBusy);
            Assert.Equal(Volatile.Read(ref changes), Volatile.Read(ref seen));
        }

        Assert.Equal(0, overlaps);
        Assert.Equal(runs, plain);
    }

    /// <summary>Askings during a run are one more run, not one each.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ManyAskings_DuringARun_AreOneMore()
    {
        using var go = new ManualResetEventSlim();
        int runs = 0;
        var work = new CoalescedWork("BC-TEST", () =>
        {
            if (Interlocked.Increment(ref runs) == 1)
            {
                go.Wait(Soon);
            }

            return Task.CompletedTask;
        });
        work.Ask();
        await UntilAsync(() => Volatile.Read(ref runs) == 1);
        for (int i = 0; i < 1_000; i++)
        {
            // Would hang here if asking waited for the run.
            work.Ask();
            Assert.True(work.AskHere().IsCompletedSuccessfully);
        }

        Assert.Equal(1, Volatile.Read(ref runs));
        go.Set();
        await UntilAsync(() => !work.IsBusy);
        Assert.Equal(2, runs);
    }

    /// <summary>Asked for here with nobody at it, the work is done on this thread and over when the call returns.</summary>
    [Fact]
    public void AskHere_WithNobodyAtIt_RunsOnTheCaller()
    {
        int thread = 0;
        var work = new CoalescedWork("BC-TEST", () =>
        {
            thread = Environment.CurrentManagedThreadId;
            return Task.CompletedTask;
        });
        var done = work.AskHere();
        Assert.True(done.IsCompletedSuccessfully);
        Assert.Equal(Environment.CurrentManagedThreadId, thread);
        Assert.False(work.IsBusy);
    }

    /// <summary>
    /// Asked for from within a run, the work runs again instead of waiting for itself; and whoever does it on its own thread
    /// does it once: what others ask for meanwhile is done elsewhere, or a thread that only wants to stop something would be
    /// kept busy for as long as somebody asks.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AskHere_IsOneRunForTheCaller_HoweverManyFollow()
    {
        int runs = 0, here = Environment.CurrentManagedThreadId;
        var threads = new System.Collections.Concurrent.ConcurrentQueue<int>();
        CoalescedWork work = null!;
        work = new CoalescedWork("BC-TEST", () =>
        {
            threads.Enqueue(Environment.CurrentManagedThreadId);
            return Interlocked.Increment(ref runs) < 5 ? work.AskHere() : Task.CompletedTask;
        });
        var done = work.AskHere();
        int during = threads.Count(thread => thread == here);
        Assert.True(done.IsCompletedSuccessfully);
        Assert.Equal(1, during);
        await UntilAsync(() => !work.IsBusy);
        Assert.Equal(5, runs);
    }

    /// <summary>A failure, at once or later, is over with its run: nothing gets out, and the next asking runs.</summary>
    /// <returns>A task.</returns>
    /// <exception cref="InvalidOperationException">Never out of the test: the failure under test.</exception>
    [Fact]
    public async Task AFailure_CostsOnlyItsRun()
    {
        int runs = 0;
        var work = new CoalescedWork("BC-TEST", async () =>
        {
            if (Interlocked.Increment(ref runs) % 2 == 0)
            {
                await Task.Yield();
            }

            throw new InvalidOperationException("BC-TEST");
        });
        await work.AskHere();
        await work.AskHere();
        work.Ask();
        await UntilAsync(() => !work.IsBusy);
        Assert.Equal(3, runs);
    }

    /// <summary>What is no work is refused.</summary>
    [Fact]
    public void Arguments_AreChecked()
    {
        Assert.Throws<ArgumentNullException>(() => new CoalescedWork("BC-TEST", null!));
        Assert.Throws<ArgumentException>(() => new CoalescedWork(" ", () => Task.CompletedTask));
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
            await Task.Yield();
        }
    }
}
