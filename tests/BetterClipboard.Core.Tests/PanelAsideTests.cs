using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// How the panel gets out of the way of cards dragged out of it (<see cref="PanelAside"/>, CLAUDE.md §2.95): when there is no way back, that
/// it shows it, and that it is gone soon after.
/// </summary>
public sealed class PanelAsideTests
{
    /// <summary>A panel's place in the tests: 400 by 600 pixels.</summary>
    private const int Left = 100, Top = 200, Right = 500, Bottom = 800;

    /// <summary>How far outside a place is, on the axis on which it is farther, in the user's pixels and not the screen's.</summary>
    /// <param name="x">The place.</param>
    /// <param name="y">The place.</param>
    /// <param name="scale">The screen's scale.</param>
    /// <param name="expected">The way.</param>
    [Theory]
    [InlineData(300, 400, 1, 0)]
    [InlineData(100, 200, 1, 0)]
    [InlineData(500, 800, 1, 0)]
    [InlineData(70, 400, 1, 30)]
    [InlineData(530, 400, 1, 30)]
    [InlineData(300, 170, 1, 30)]
    [InlineData(300, 830, 1, 30)]
    [InlineData(70, 860, 1, 60)]
    [InlineData(560, 830, 1.5, 40)]
    [InlineData(530, 400, 0, 30)]
    public void HowFarOutside(int x, int y, double scale, double expected) =>
        Assert.Equal(expected, PanelAside.Outside(Left, Top, Right, Bottom, x, y, scale), precision: 9);

    /// <summary>A place at the far end of a desktop of several screens is far outside, not wrapped around to the inside.</summary>
    [Fact]
    public void FarOutside_StaysOutside() =>
        Assert.True(PanelAside.Outside(int.MinValue, 0, int.MinValue + 10, 10, int.MaxValue, 5, 1) > 4_000_000_000);

    /// <summary>
    /// While the cards are inside, or outside by less than a hand on its way to a group's icon overshoots, nothing happens, for however long.
    /// </summary>
    /// <param name="outside">How far outside they are.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(23.9)]
    [InlineData(24)]
    public void NearThePanel_ItStays(double outside)
    {
        var aside = new PanelAside();
        for (int ms = 0; ms < 5000; ms += 15)
        {
            Assert.Equal(1, aside.Look(outside, At(ms), animates: true));
        }

        Assert.False(aside.HasLeft);
    }

    /// <summary>A quick overshoot that comes back in time costs nothing, and the next one is timed from its own beginning.</summary>
    [Fact]
    public void AnOvershoot_IsForgiven()
    {
        var aside = new PanelAside();
        for (int round = 0; round < 5; round++)
        {
            for (int ms = 0; ms < 120; ms += 15)
            {
                Assert.Equal(1, aside.Look(80, At((round * 1000) + ms), animates: true));
            }

            Assert.Equal(1, aside.Look(10, At((round * 1000) + 120), animates: true));
        }

        Assert.False(aside.HasLeft);
    }

    /// <summary>
    /// Once the cards are gone for good the panel turns see-through quickly, then goes, and never comes back in the same drag, also when the
    /// pointer comes over its place again.
    /// </summary>
    [Fact]
    public void OnceLeft_ItTurnsSeeThroughAndGoes()
    {
        var aside = new PanelAside();
        aside.Look(25, At(0), animates: true);
        Assert.Equal(1, aside.Look(25, At(119), animates: true));
        Assert.False(aside.HasLeft);
        Assert.Equal(1, aside.Look(25, At(120), animates: true));
        Assert.True(aside.HasLeft);

        // Over its place again: too late, it goes on going.
        double before = 1;
        for (int ms = 135; ms < 220; ms += 15)
        {
            double shows = aside.Look(0, At(ms), animates: true);
            Assert.InRange(shows, PanelAside.SeeThrough, before - 0.01);
            before = shows;
        }

        Assert.Equal(PanelAside.SeeThrough, aside.Look(0, At(220), animates: true), precision: 9);
        Assert.InRange(aside.Look(0, At(400), animates: true), 0.01, PanelAside.SeeThrough - 0.01);
        Assert.Equal(PanelAside.AtRest, aside.Look(0, At(570), animates: true));
        Assert.Equal(PanelAside.AtRest, aside.Look(0, At(60_000), animates: true));
        Assert.True(aside.HasLeft);
    }

    /// <summary>
    /// With animations off in Windows it does not fade: see-through at once, then gone. It still says that there is no way back.
    /// </summary>
    [Fact]
    public void WithoutAnimations_ItTakesTwoSteps()
    {
        var aside = new PanelAside();
        aside.Look(40, At(0), animates: false);
        Assert.Equal(PanelAside.SeeThrough, aside.Look(40, At(120), animates: false));
        Assert.Equal(PanelAside.SeeThrough, aside.Look(40, At(500), animates: false));
        Assert.Equal(PanelAside.AtRest, aside.Look(40, At(570), animates: false));
    }

    /// <summary>
    /// A look that comes late, from a panel that was busy, finds the panel where it belongs by then: the way is the clock's, not the number
    /// of looks.
    /// </summary>
    [Fact]
    public void LateLooks_CatchUp()
    {
        var aside = new PanelAside();
        aside.Look(300, At(0), animates: true);
        Assert.Equal(1, aside.Look(300, At(700), animates: true));
        Assert.True(aside.HasLeft);
        Assert.Equal(PanelAside.AtRest, aside.Look(300, At(1400), animates: true));
    }

    /// <summary>A moment on the looks' clock.</summary>
    /// <param name="milliseconds">Milliseconds since the first look.</param>
    /// <returns>The moment.</returns>
    private static TimeSpan At(int milliseconds) => TimeSpan.FromSeconds(1234) + TimeSpan.FromMilliseconds(milliseconds);
}
