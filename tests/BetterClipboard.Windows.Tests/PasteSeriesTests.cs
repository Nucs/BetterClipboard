using BetterClipboard.Windows.Input;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Where the pastes after the first go when several cards are pasted (<see cref="PasteSeries"/>, CLAUDE.md §2.94): into the same
/// window or nowhere, and it is brought back only from behind BetterClipboard itself.
/// </summary>
public sealed class PasteSeriesTests
{
    /// <summary>The window the paste goes to.</summary>
    private const nint Target = 1;

    /// <summary>A window of BetterClipboard: the pinned panel.</summary>
    private const nint Ours = 2;

    /// <summary>Another program's window, or a dialog of the target.</summary>
    private const nint Other = 3;

    /// <summary>What is in front, one window per look; the last one stays.</summary>
    private readonly Queue<nint> front = new();

    /// <summary>How often the target was brought to the front.</summary>
    private int activations;

    /// <summary>A window that is still in front gets the next Ctrl+V at once.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TheSameWindow_IsReadyAtOnce()
    {
        Assert.True(await WaitAsync(TimeSpan.Zero, Target));
        Assert.Equal(0, activations);
    }

    /// <summary>Windows names no window during a switch, and a window can flash up for a moment: neither ends the paste.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AMomentWithoutIt_IsWaitedOut()
    {
        Assert.True(await WaitAsync(TimeSpan.FromMinutes(1), 0, 0, Other, 0, Target));
        Assert.Equal(0, activations);
    }

    /// <summary>
    /// Another program's window that stays in front ends it, and so does a dialog of the target: the window behind is not
    /// brought back, for the user or the target itself moved on.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AnotherWindow_EndsIt()
    {
        Assert.False(await WaitAsync(TimeSpan.FromMilliseconds(50), Other));
        Assert.False(await WaitAsync(TimeSpan.FromMilliseconds(50), 0));
        Assert.Equal(0, activations);
    }

    /// <summary>
    /// The pinned panel, clicked while the cards go in, gives the keyboard back, once: a target that does not take it is not
    /// fought for.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task OurOwnWindow_GivesTheKeyboardBackOnce()
    {
        Assert.True(await WaitAsync(TimeSpan.FromMinutes(1), Ours, 0, Target));
        Assert.Equal(1, activations);

        activations = 0;
        Assert.False(await WaitAsync(TimeSpan.FromMilliseconds(50), Ours));
        Assert.Equal(1, activations);
    }

    /// <summary>Runs the wait over a made-up order of windows.</summary>
    /// <param name="patience">How long something else may be in front.</param>
    /// <param name="windows">What is in front at each look; the last one stays.</param>
    /// <returns>Whether the target has the keyboard.</returns>
    private Task<bool> WaitAsync(TimeSpan patience, params nint[] windows)
    {
        front.Clear();
        foreach (nint window in windows)
        {
            front.Enqueue(window);
        }

        return PasteSeries.WaitForWindowAsync(
            () => front.Count > 1 ? front.Dequeue() : front.Peek(),
            window => window == Target,
            window => window == Ours,
            () => activations++,
            patience,
            TestContext.Current.CancellationToken);
    }
}
