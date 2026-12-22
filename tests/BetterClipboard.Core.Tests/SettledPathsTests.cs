using System.Collections.Concurrent;
using BetterClipboard.Core.Integrations;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The wait for a file's events to stop (<see cref="SettledPaths"/>): once per save, whatever the events' timing, and never an
/// exception into the folder watch that raised them, which would end the process.
/// </summary>
public sealed class SettledPathsTests
{
    /// <summary>How long a test waits for what must happen by itself before it fails.</summary>
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private readonly ConcurrentQueue<string> acted = new();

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
        using var paths = new SettledPaths(TimeSpan.Zero, _ =>
        {
            Interlocked.Increment(ref turns);
            return Task.CompletedTask;
        });
        var stop = DateTime.UtcNow.AddSeconds(1);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (int i = 0; DateTime.UtcNow < stop; i++)
            {
                paths.Touch($"BC-TEST {i % 3}");
            }
        }, TestContext.Current.CancellationToken)));

        Assert.True(turns > 0);
    }

    /// <summary>A stop in the instant waits end does not throw either, and nothing begins after it.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Stop_AsWaitsEnd_NeverThrows_AndEndsIt()
    {
        for (int round = 0; round < 200; round++)
        {
            var paths = new SettledPaths(TimeSpan.FromMilliseconds(1), Act);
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
        using var paths = new SettledPaths(quiet, Act);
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
        using var paths = new SettledPaths(TimeSpan.FromMilliseconds(30), Act);
        paths.Touch("BC-TEST a");
        paths.Touch("BC-TEST b");
        await UntilAsync(() => acted.Count == 2);

        paths.Touch("BC-TEST a");
        await UntilAsync(() => acted.Count == 3);
        Assert.Equal(["BC-TEST a", "BC-TEST a", "BC-TEST b"], acted.Order());
    }

    /// <summary>A turn that fails, at once or later, costs only itself.</summary>
    /// <returns>A task completing when done.</returns>
    /// <exception cref="InvalidOperationException">Never out of the test: the failure under test.</exception>
    [Fact]
    public async Task AFailingTurn_StopsNothing()
    {
        using var paths = new SettledPaths(TimeSpan.FromMilliseconds(10), async path =>
        {
            acted.Enqueue(path);
            if (path == "BC-TEST later")
            {
                await Task.Yield();
            }

            throw new InvalidOperationException("BC-TEST");
        });
        paths.Touch("BC-TEST at once");
        paths.Touch("BC-TEST later");
        await UntilAsync(() => acted.Count == 2);
        paths.Touch("BC-TEST at once");
        await UntilAsync(() => acted.Count == 3);
    }

    /// <summary>What is no path or no wait is refused or ignored.</summary>
    [Fact]
    public void Arguments_AreChecked()
    {
        Assert.Throws<ArgumentNullException>(() => new SettledPaths(TimeSpan.Zero, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SettledPaths(TimeSpan.FromMilliseconds(-1), Act));
        using var paths = new SettledPaths(TimeSpan.Zero, Act);
        paths.Touch(string.Empty);
        paths.Touch(null!);
        paths.Dispose();
        paths.Dispose();
    }

    /// <summary>Notes a turn.</summary>
    /// <param name="path">The path.</param>
    /// <returns>A completed task.</returns>
    private Task Act(string path)
    {
        acted.Enqueue(path);
        return Task.CompletedTask;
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
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}
