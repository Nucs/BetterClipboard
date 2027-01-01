using BetterClipboard.Core.WhatsNew;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// What is being read on a version's page of the What's new window stays where it is when the window gets another width
/// (<see cref="WhatsNewSpot"/>, CLAUDE.md §2.96). The page of the tests has four stories, in a wide layout and in a narrow one,
/// where its tiles need half as much room again, its stories a little less, and its list of fixes twice the lines.
/// </summary>
public sealed class WhatsNewSpotTests
{
    /// <summary>How much of the page the window shows.</summary>
    private const double Viewport = 748;

    /// <summary>The wide layout: where the stories begin, where the last part does, and the page's length.</summary>
    private static readonly (double[] Stories, double Last, double Extent) Wide = ([620, 1126, 1632, 2138], 2644, 4000);

    /// <summary>The narrow layout of the same page.</summary>
    private static readonly (double[] Stories, double Last, double Extent) Narrow = ([930, 1392, 1854, 2316], 2778, 5490);

    /// <summary>
    /// A story the user went to stands 24 below the window's upper edge, and stands there at the other width too. It slid down half a
    /// window when the window got narrower, for as long as the place was measured after the new layout.
    /// </summary>
    /// <param name="story">The story.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AStoryGoneTo_StaysUnderTheUpperEdge(int story)
    {
        var spot = Find(Wide.Stories[story] - 24, Wide);
        Assert.Equal(story + 1, spot.Part);
        Assert.Equal(Narrow.Stories[story] - 24, OffsetIn(spot, Narrow), 6);

        // The other way round as well.
        Assert.Equal(Wide.Stories[story] - 24, OffsetIn(Find(Narrow.Stories[story] - 24, Narrow), Wide), 6);
    }

    /// <summary>In the middle of a long list of fixes the same fixes stay in view, though the narrow list has twice the lines.</summary>
    [Fact]
    public void InTheMiddleOfTheFixes_TheSameOnesStay()
    {
        // 400 of 1,356 into the part: as far into 2,712.
        var spot = Find(Wide.Last + 400, Wide);
        Assert.Equal(5, spot.Part);
        Assert.Equal(Narrow.Last + 800, OffsetIn(spot, Narrow), 6);
    }

    /// <summary>The top stays the top and the end stays the end, whatever the page's length.</summary>
    [Fact]
    public void BothEndsStay()
    {
        Assert.Equal(default, Find(0, Wide));
        Assert.Equal(0, OffsetIn(Find(0, Wide), Narrow));
        Assert.Equal(0, OffsetIn(Find(0.4, Wide), Narrow));

        var end = Find(Wide.Extent - Viewport, Wide);
        Assert.True(end.AtEnd);
        Assert.Equal(Narrow.Extent - Viewport, OffsetIn(end, Narrow));
        Assert.True(Find(Wide.Extent - Viewport - 0.6, Wide).AtEnd);
        Assert.False(Find(Wide.Extent - Viewport - 1.5, Wide).AtEnd);
    }

    /// <summary>
    /// Wherever the page is, another width and back again leads to the very same place, and at the other width the part that is read
    /// has not left the upper third of the window.
    /// </summary>
    [Fact]
    public void ThereAndBack_IsTheSamePlace()
    {
        for (double offset = 0; offset <= Wide.Extent - Viewport; offset += 7)
        {
            var spot = Find(offset, Wide);
            double narrow = OffsetIn(spot, Narrow);
            Assert.InRange(narrow, 0, Narrow.Extent - Viewport);
            Assert.Equal(offset, OffsetIn(spot, Wide), 6);
            double begin = spot.Part == 0 ? 0 : spot.Part <= 4 ? Narrow.Stories[spot.Part - 1] : Narrow.Last;
            Assert.True(begin - narrow <= (Viewport / 3) + 0.001, $"The part read at {offset} begins {begin - narrow} below the window's edge.");
        }
    }

    /// <summary>A page that fits into the window whole has one place: its top. One without stories has its tiles and its fixes.</summary>
    [Fact]
    public void AShortPage_HasItsTop()
    {
        var spot = Find(600, Wide);
        Assert.Equal(0, spot.OffsetIn(5000, 3000, Narrow.Stories, Narrow.Last));

        var fixes = WhatsNewSpot.Find(900, Viewport, 2000, [], 60);
        Assert.Equal(new WhatsNewSpot(1, 840, 1940, false), fixes);
        Assert.Equal(60 + (840 * 2), fixes.OffsetIn(Viewport, 60 + (1940 * 2), [], 60), 6);
    }

    /// <summary>A list of stories is needed, also an empty one.</summary>
    [Fact]
    public void Null_IsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => WhatsNewSpot.Find(0, Viewport, 3000, null!, 60));
        Assert.Throws<ArgumentNullException>(() => default(WhatsNewSpot).OffsetIn(Viewport, 3000, null!, 60));
    }

    /// <summary>The place at a scroll position.</summary>
    /// <param name="offset">How far the page is scrolled.</param>
    /// <param name="page">The page's layout.</param>
    /// <returns>The place.</returns>
    private static WhatsNewSpot Find(double offset, (double[] Stories, double Last, double Extent) page) =>
        WhatsNewSpot.Find(offset, Viewport, page.Extent, page.Stories, page.Last);

    /// <summary>Where a place is in a layout.</summary>
    /// <param name="spot">The place.</param>
    /// <param name="page">The page's layout.</param>
    /// <returns>The scroll position.</returns>
    private static double OffsetIn(WhatsNewSpot spot, (double[] Stories, double Last, double Extent) page) =>
        spot.OffsetIn(Viewport, page.Extent, page.Stories, page.Last);
}
