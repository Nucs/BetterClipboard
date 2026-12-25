using BetterClipboard.Windows.Integrations;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Tests for <see cref="HistoryRest"/>: how long a history that cannot store is left alone, on a clock the test moves.
/// </summary>
public sealed class HistoryRestTests
{
    private readonly StepClock clock = new();
    private readonly HistoryRest rest;

    /// <summary>Creates a rest nobody needed yet.</summary>
    public HistoryRestTests() => rest = new HistoryRest("BC-TEST texts", clock);

    /// <summary>
    /// The first tries come quickly, the later ones after an eighth of the time it has been going on, and never more than five
    /// minutes apart: a drive that has room again after a second is used within moments, one that is full all day costs little.
    /// </summary>
    [Fact]
    public void ThePauses_GrowWithTheWaiting()
    {
        Assert.False(rest.IsOwed);
        Assert.Equal(TimeSpan.Zero, rest.Left);
        var pauses = new List<TimeSpan>();
        var began = clock.Now;
        while (clock.Now - began < TimeSpan.FromHours(3))
        {
            rest.Refused("BC-TEST");
            Assert.True(rest.IsOwed);
            pauses.Add(rest.Left);
            clock.Now += rest.Left / 2;
            Assert.InRange(rest.Left, TimeSpan.FromMilliseconds(1), pauses[^1]);
            clock.Now += rest.Left;
            Assert.Equal(TimeSpan.Zero, rest.Left);
            Assert.True(rest.IsOwed, "It is owed until it is stored, however long it rests.");
        }

        Assert.Equal(TimeSpan.FromMilliseconds(100), pauses[0]);
        Assert.Equal(TimeSpan.FromMinutes(5), pauses[^1]);
        Assert.Equal(pauses.Order(), pauses);
        Assert.InRange(pauses.Count, 40, 110);
    }

    /// <summary>
    /// Something else could be stored: the rest is over at once, and what is owed stays owed. Once all of it is stored, the
    /// next refusal, hours later, begins with short pauses again.
    /// </summary>
    [Fact]
    public void AStoreThatWorks_EndsIt()
    {
        rest.Refused("BC-TEST");
        clock.Now += TimeSpan.FromHours(1);
        rest.Refused("BC-TEST");
        Assert.Equal(TimeSpan.FromMinutes(5), rest.Left);
        rest.End();
        Assert.Equal(TimeSpan.Zero, rest.Left);
        Assert.True(rest.IsOwed);
        rest.Settled();
        Assert.False(rest.IsOwed);

        clock.Now += TimeSpan.FromHours(1);
        rest.Refused("BC-TEST");
        Assert.Equal(TimeSpan.FromMilliseconds(100), rest.Left);
    }

    /// <summary>A clock that only moves when the test moves it; it counts in ticks.</summary>
    private sealed class StepClock : TimeProvider
    {
        /// <summary>How long it runs.</summary>
        public TimeSpan Now { get; set; } = TimeSpan.FromHours(5);

        /// <inheritdoc/>
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        /// <inheritdoc/>
        public override long GetTimestamp() => Now.Ticks;
    }
}
