using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// A key waits for the click that was made before it (<see cref="KeyAfterClick"/>): the Enter behind the last Ctrl+click must find its
/// card selected.
/// </summary>
public sealed class KeyAfterClickTests
{
    /// <summary>
    /// The hook saw a click the panel has not dealt with: the key waits, but not for ever. The two moments of one click differ a
    /// little, whichever comes first, and a click from before the last one is long done.
    /// </summary>
    /// <param name="clickAt">When the click came up, in milliseconds.</param>
    /// <param name="doneAt">When the last click the panel dealt with came up.</param>
    /// <param name="waited">How long the key has waited, in milliseconds.</param>
    /// <param name="waits">Whether it goes on waiting.</param>
    [Theory]
    [InlineData(0, 0, 0, false)]
    [InlineData(5_000, 0, 0, true)]
    [InlineData(5_000, 4_880, 0, true)]
    [InlineData(5_000, 4_880, 249, true)]
    [InlineData(5_000, 4_880, 250, false)]
    [InlineData(5_000, 5_000, 0, false)]
    [InlineData(5_000, 4_985, 0, false)]
    [InlineData(5_000, 5_015, 0, false)]
    [InlineData(5_000, 9_000, 0, false)]
    public void AKey_WaitsForTheClickBeforeIt(int clickAt, int doneAt, int waited, bool waits) =>
        Assert.Equal(waits, KeyAfterClick.Waits(clickAt * 1000L, doneAt * 1000L, TimeSpan.FromMilliseconds(waited)));
}
