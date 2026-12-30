using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Updates;
using BetterClipboard.Core.WhatsNew;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// When the What's new window opens by itself and how it behaves (CLAUDE.md §2.96): once after every update and never after a
/// first install, only in a pause while the user is there, the sizes for every width, and the soft change from one version to
/// the next.
/// </summary>
public sealed class WhatsNewRulesTests
{
    /// <summary>A moment that lets the window open: the app runs for a while and the user has just paused.</summary>
    private static readonly WhatsNewState Quiet = new()
    {
        SinceStart = TimeSpan.FromMinutes(1),
        SinceInput = TimeSpan.FromSeconds(3),
    };

    /// <summary>The newest version there is content for.</summary>
    private static SemanticVersion Newest => WhatsNewCatalog.AllVersions()[0];

    /// <summary>The version before it.</summary>
    private static SemanticVersion Before => WhatsNewCatalog.AllVersions()[1];

    /// <summary>An update opens the window for the version it brought, also one that came from a version without this window.</summary>
    [Fact]
    public void Find_AfterAnUpdate_ShowsTheNewVersion()
    {
        Assert.Equal(new WhatsNewDue(Newest, null), WhatsNewRules.Find(Newest, Before.ToString(), true, true));
        Assert.Equal(new WhatsNewDue(Newest, null), WhatsNewRules.Find(Newest, null, true, true));
        Assert.Equal(new WhatsNewDue(Newest, null), WhatsNewRules.Find(Newest, "not a version", true, true));
    }

    /// <summary>After a first install everything is new, so nothing is news: only the mark is set, for the next update.</summary>
    [Fact]
    public void Find_AfterAFirstInstall_OnlyMarks() =>
        Assert.Equal(new WhatsNewDue(null, Newest), WhatsNewRules.Find(Newest, null, false, true));

    /// <summary>
    /// Once per version: not at the next start, not for another build of the same version, not for a version without content of
    /// its own, not after going back to an older one.
    /// </summary>
    [Fact]
    public void Find_OncePerVersion()
    {
        Assert.Equal(default, WhatsNewRules.Find(Newest, Newest.ToString(), true, true));
        Assert.Equal(default, WhatsNewRules.Find(new SemanticVersion(Newest.Major, Newest.Minor, Newest.Patch, "dev.99"), Newest.ToString(), true, true));
        Assert.Equal(default, WhatsNewRules.Find(new SemanticVersion(Newest.Major, Newest.Minor, Newest.Patch + 1), Newest.ToString(), true, true));
        Assert.Equal(default, WhatsNewRules.Find(Before, Newest.ToString(), true, true));
        Assert.Equal(default, WhatsNewRules.Find(new SemanticVersion(0, 1, 0), null, true, true));
    }

    /// <summary>A development build of a version shows that version's news.</summary>
    [Fact]
    public void Find_ADevelopmentBuildCountsAsItsVersion() =>
        Assert.Equal(Newest, WhatsNewRules.Find(new SemanticVersion(Newest.Major, Newest.Minor, Newest.Patch, "dev.1"), Before.ToString(), true, true).Show);

    /// <summary>
    /// Switched off, nothing opens and the mark stays where it was: who switches it on again sees the news of the version that
    /// runs then.
    /// </summary>
    [Fact]
    public void Find_SwitchedOff_LeavesTheMark()
    {
        Assert.Equal(default, WhatsNewRules.Find(Newest, Before.ToString(), true, false));

        // A first install is marked all the same, or switching it on later would show news of the version they began with.
        Assert.Equal(new WhatsNewDue(null, Newest), WhatsNewRules.Find(Newest, null, false, false));
    }

    /// <summary>"New" stands at the newest version and at every one that came since the window was last seen.</summary>
    [Fact]
    public void IsNew_CoversSkippedVersions()
    {
        var oldest = WhatsNewCatalog.AllVersions()[^1];
        Assert.True(WhatsNewRules.IsNew(Newest, Newest, Newest.ToString()));
        Assert.True(WhatsNewRules.IsNew(Before, Newest, oldest.ToString()));
        Assert.False(WhatsNewRules.IsNew(oldest, Newest, oldest.ToString()));
        Assert.False(WhatsNewRules.IsNew(Before, Newest, null));
        Assert.False(WhatsNewRules.IsNew(Before, Newest, Before.ToString()));
    }

    /// <summary>
    /// The window is wanted by default, nothing counts as seen, and both survive a save and load; what is no version in a
    /// hand-edited file counts as none.
    /// </summary>
    [Fact]
    public void Settings_KeepTheSwitchAndTheMark()
    {
        var defaults = new AppSettings().Normalize();
        Assert.True(defaults.ShowWhatsNew);
        Assert.Null(defaults.WhatsNewSeen);

        using var temp = TestData.NewTempDirectory();
        string path = Path.Combine(temp.Path, "settings.json");
        var store = new SettingsStore(path);
        store.Load();
        store.Update(s => s with { ShowWhatsNew = false, WhatsNewSeen = " 0.2.17 " });
        var reloaded = new SettingsStore(path).Load();
        Assert.False(reloaded.ShowWhatsNew);
        Assert.Equal("0.2.17", reloaded.WhatsNewSeen);

        Assert.Null((new AppSettings { WhatsNewSeen = "   " }).Normalize().WhatsNewSeen);
        Assert.Null((new AppSettings { WhatsNewSeen = new string('9', 200) }).Normalize().WhatsNewSeen);
    }

    /// <summary>In a pause with the user there the window opens.</summary>
    [Fact]
    public void WaitingFor_NothingInAPause() => Assert.Null(WhatsNewRules.WaitingFor(Quiet));

    /// <summary>What holds the window back, each with the log's words.</summary>
    public static TheoryData<string, string> Blockers => new()
    {
        { "exiting", "the app is exiting" },
        { "update", "an update is being installed" },
        { "window", "another window of BetterClipboard is open" },
        { "panel", "the panel is open" },
        { "paste", "several cards are being pasted" },
        { "full screen", "a full-screen app or a presentation is running" },
        { "just started", "the app has only just started" },
        { "nobody there", "nobody is at the PC" },
        { "key held", "a key or mouse button is held down" },
        { "typing", "keyboard or mouse was used a moment ago" },
    };

    /// <summary>Each of them alone is enough.</summary>
    /// <param name="fact">Which fact is not quiet.</param>
    /// <param name="reason">The reason expected.</param>
    /// <exception cref="ArgumentOutOfRangeException">A row of <see cref="Blockers"/> names a fact this test does not know.</exception>
    [Theory]
    [MemberData(nameof(Blockers))]
    public void WaitingFor_EachBlocker(string fact, string reason) => Assert.Equal(reason, WhatsNewRules.WaitingFor(fact switch
    {
        "exiting" => Quiet with { Exiting = true },
        "update" => Quiet with { UpdateInProgress = true },
        "window" => Quiet with { OtherWindowOpen = true },
        "panel" => Quiet with { PanelOpen = true },
        "paste" => Quiet with { PasteInProgress = true },
        "full screen" => Quiet with { UserBusy = true },
        "just started" => Quiet with { SinceStart = WhatsNewRules.AfterStart - TimeSpan.FromMilliseconds(1) },
        "nobody there" => Quiet with { SinceInput = WhatsNewRules.Presence + TimeSpan.FromMilliseconds(1) },
        "key held" => Quiet with { KeysOrButtonsHeld = true },
        "typing" => Quiet with { SinceInput = WhatsNewRules.Pause - TimeSpan.FromMilliseconds(1) },
        _ => throw new ArgumentOutOfRangeException(nameof(fact)),
    }));

    /// <summary>
    /// After <em>Update and restart</em> the user waits for the app with their hands off, however long it takes: they need not
    /// touch anything first. A full-screen app still comes before it.
    /// </summary>
    [Fact]
    public void WaitingFor_AnUpdateTheyAskedFor_NeedsNoSignOfLife()
    {
        var away = Quiet with { SinceInput = TimeSpan.FromMinutes(20) };
        Assert.Equal("nobody is at the PC", WhatsNewRules.WaitingFor(away));
        Assert.Null(WhatsNewRules.WaitingFor(away with { UpdateWasAskedFor = true }));
        Assert.NotNull(WhatsNewRules.WaitingFor(away with { UpdateWasAskedFor = true, UserBusy = true }));
    }

    /// <summary>At the width it opens with, the window has the sizes the owner approved: a story's picture of about 800 × 440.</summary>
    /// <param name="width">The width of its content: as the design was drawn, and what Windows' invisible edges leave of it.</param>
    [Theory]
    [InlineData(WhatsNewLayout.OpenWidth)]
    [InlineData(WhatsNewLayout.OpenContentWidth)]
    public void Layout_AtItsOwnWidth_IsTheApprovedDesign(double width)
    {
        var layout = WhatsNewLayout.For(width);
        Assert.Equal((true, 240.0, false, false), (layout.RailIsFull, layout.RailWidth, layout.StoriesAreStacked, layout.TilesAreStacked));
        Assert.InRange(layout.PictureWidth, 785, 805);
        Assert.InRange(layout.PictureHeight, 432, 444);
        Assert.InRange(layout.BigTileWidth, 536, 552);
        Assert.Equal(212, layout.TileRowHeight);
    }

    /// <summary>
    /// At every width everything fits beside each other, a story's words have a readable column, and a wider window never makes a
    /// picture smaller while the page keeps its shape.
    /// </summary>
    [Fact]
    public void Layout_FitsAtEveryWidth()
    {
        WhatsNewLayout? before = null;
        for (double width = 320; width <= 3000; width += 1)
        {
            var layout = WhatsNewLayout.For(width);
            Assert.Equal(width, layout.RailWidth + WhatsNewLayout.PageLeft + layout.ContentWidth + WhatsNewLayout.PageRight, 6);
            Assert.InRange(layout.PictureWidth, 100, layout.ContentWidth);
            Assert.InRange(layout.BigTileWidth, 100, layout.ContentWidth);
            if (!layout.StoriesAreStacked)
            {
                Assert.True(layout.ContentWidth - layout.PictureWidth - WhatsNewLayout.StoryGap >= WhatsNewLayout.NarrowestWords, $"The words are too narrow at {width}.");
            }

            if (before is not null && before.RailWidth == layout.RailWidth && before.StoriesAreStacked == layout.StoriesAreStacked)
            {
                Assert.True(layout.PictureWidth >= before.PictureWidth, $"The picture shrinks at {width}.");
            }

            before = layout;
        }

        Assert.Equal(WhatsNewLayout.For(320), WhatsNewLayout.For(-5));
        Assert.Equal(WhatsNewLayout.For(WhatsNewLayout.OpenWidth), WhatsNewLayout.For(double.NaN));
    }

    /// <summary>However many features a version has, its tiles fill the whole block: no hole, nothing on top of another tile.</summary>
    /// <param name="stacked">Whether the small tiles stand under the big one.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tiles_FillTheirBlock(bool stacked)
    {
        Assert.Empty(WhatsNewLayout.Places(0, stacked));
        for (int count = 1; count <= 5; count++)
        {
            var places = WhatsNewLayout.Places(count, stacked);
            Assert.Equal(count, places.Count);
            Assert.Equal(TileShape.Big, places[0].Shape);
            Assert.DoesNotContain(TileShape.Big, places.Skip(1).Select(place => place.Shape));
            var cells = places.SelectMany(place => Enumerable.Range(place.Row, place.Rows).SelectMany(row => Enumerable.Range(place.Column, place.Columns).Select(column => (row, column)))).ToList();
            Assert.Equal(cells.Count, cells.Distinct().Count());
            int rows = cells.Max(cell => cell.row) + 1;
            Assert.Equal(rows * (stacked ? 2 : 3), cells.Count);
        }

        Assert.Equal(5, WhatsNewLayout.TileCount(9));
        Assert.Equal(0, WhatsNewLayout.TileCount(0));
    }

    /// <summary>
    /// The size of a tile's picture: the approved design's at the width the window opens with, and at every width and number of tiles
    /// no wider than its tile, with room for its words.
    /// </summary>
    [Fact]
    public void TilePicture_FitsIntoItsTile()
    {
        // Measured in the window itself on 2026-12-30: 536 by 310 pixels at 100 %, and 264 by 117.
        var open = WhatsNewLayout.For(WhatsNewLayout.OpenContentWidth);
        var five = WhatsNewLayout.Places(5, stacked: false);
        Assert.Equal((536, 310), open.TilePicture(five[0]));
        Assert.All(five.Skip(1), place => Assert.Equal((264, 117), open.TilePicture(place)));

        for (double width = 320; width <= 3000; width += 7)
        {
            var layout = WhatsNewLayout.For(width);
            for (int count = 1; count <= 5; count++)
            {
                var places = WhatsNewLayout.Places(count, layout.TilesAreStacked);
                var pictures = places.Select(layout.TilePicture).ToList();
                Assert.All(pictures, picture => Assert.True(picture is { Width: > 40, Height: >= 117 }, $"{picture} at {width}"));

                // The tiles of the first row stand side by side: their pictures, edges and gaps take the page's width and no more.
                var row = places.Select((place, i) => (Place: place, Picture: pictures[i])).Where(tile => tile.Place.Row == 0).ToList();
                double taken = row.Sum(tile => tile.Picture.Width + WhatsNewLayout.TileEdges) + ((row.Count - 1) * WhatsNewLayout.TileGap);
                Assert.True(row.Any(tile => tile.Place.Shape == TileShape.Wide) ? taken < layout.ContentWidth : Math.Abs(taken - layout.ContentWidth) < 0.001, $"{taken} of {layout.ContentWidth} at {width} with {count}");

                // Under its picture a tile has room for its words, a wide one has it beside.
                for (int i = 0; i < places.Count; i++)
                {
                    double high = places[i].Shape == TileShape.Big && layout.TilesAreStacked ? layout.BigTileAloneHeight : (places[i].Rows * layout.TileRowHeight) + ((places[i].Rows - 1) * WhatsNewLayout.TileGap);
                    Assert.True(places[i].Shape == TileShape.Wide ? pictures[i].Width <= WhatsNewLayout.WidePicture && pictures[i].Height == high - 2 : pictures[i].Height <= high - 2 - 90, $"{places[i]} at {width}: {pictures[i]}");
                }
            }
        }
    }

    /// <summary>At the end of a page three notches turn to the older version, filling the ring by thirds.</summary>
    [Fact]
    public void SoftChange_ThreeNotchesAtTheEnd()
    {
        var change = new SoftChange();
        Assert.Equal(new SoftChangeTurn(true, 120 / SoftChange.Needed, 0), Down(change, 0));
        Assert.Equal(new SoftChangeTurn(true, 240 / SoftChange.Needed, 0), Down(change, 250));
        Assert.Equal(new SoftChangeTurn(true, 1, 1), Down(change, 500));
        Assert.Equal(0, change.Pull);
    }

    /// <summary>A free-spinning wheel reports many notches in one message: still one turn of three, or a single flick would leaf on.</summary>
    [Fact]
    public void SoftChange_OneLargeTurnIsOneTurn()
    {
        var change = new SoftChange();
        Assert.Equal(new SoftChangeTurn(true, 120 / SoftChange.Needed, 0), change.Turn(-1200, false, true, true, true, Milliseconds(0)));
        Assert.Equal(new SoftChangeTurn(true, 240 / SoftChange.Needed, 0), change.Turn(-1200, false, true, true, true, Milliseconds(250)));
        Assert.Equal(1, change.Turn(-1200, false, true, true, true, Milliseconds(500)).Change);
    }

    /// <summary>The same upward from the top of an older page, to the newer one.</summary>
    [Fact]
    public void SoftChange_UpwardFromTheTop()
    {
        var change = new SoftChange();
        Assert.Equal(-120 / SoftChange.Needed, Up(change, 0).Pull);
        Up(change, 250);
        Assert.Equal(-1, Up(change, 500).Change);
    }

    /// <summary>Inside the page, and where there is no other version, a turn scrolls and nothing else.</summary>
    [Fact]
    public void SoftChange_LeavesThePageAlone()
    {
        var change = new SoftChange();
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(default, change.Turn(-120, false, false, true, true, Milliseconds(i * 200)));
            Assert.Equal(default, change.Turn(-120, false, true, true, false, Milliseconds((i * 200) + 50)));
            Assert.Equal(default, change.Turn(120, true, false, false, true, Milliseconds((i * 200) + 100)));
        }
    }

    /// <summary>
    /// A quick spin through the fixes that reaches the end with turns to spare changes nothing; going on after that does.
    /// </summary>
    [Fact]
    public void SoftChange_ASpinRunningOutDoesNotCount()
    {
        var change = new SoftChange();
        double time = 0;
        for (int i = 0; i < 20; i++, time += 25)
        {
            change.Turn(-120, false, false, true, true, Milliseconds(time));
        }

        // The page reached its end: the rest of the spin, a quarter of a second of it.
        for (int i = 0; i < 10; i++, time += 25)
        {
            Assert.Equal(0, Down(change, time).Change);
            Assert.Equal(0, change.Pull);
        }

        // The user rests, then turns on purpose.
        time += 400;
        Assert.True(Down(change, time).Pull > 0);
        Down(change, time + 200);
        Assert.Equal(1, Down(change, time + 400).Change);
    }

    /// <summary>One who simply keeps turning notch after notch without a rest gets there too.</summary>
    [Fact]
    public void SoftChange_AnOrdinaryWheelThatGoesOnCounts()
    {
        var change = new SoftChange();
        change.Turn(-120, false, false, true, true, Milliseconds(0));
        int turns = 0;
        double time = 100;
        while (Down(change, time).Change == 0)
        {
            Assert.InRange(++turns, 0, 12);
            time += 100;
        }

        Assert.InRange(time, 400, 1200);
    }

    /// <summary>
    /// The fine turns of a touchpad run out for a second after the fingers left. They never change the page, however long they
    /// last; the next stroke does.
    /// </summary>
    [Fact]
    public void SoftChange_ATouchpadRunningOutNeverCounts()
    {
        var change = new SoftChange();
        double time = 0;
        change.Turn(-30, false, false, true, true, Milliseconds(time));
        for (int i = 0; i < 200; i++)
        {
            time += 16;
            Assert.Equal(0, change.Turn(-30, false, true, true, true, Milliseconds(time)).Change);
        }

        time += 300;
        int needed = 0;
        while (change.Turn(-30, false, true, true, true, Milliseconds(time)).Change == 0)
        {
            time += 16;
            Assert.InRange(++needed, 0, 12);
        }
    }

    /// <summary>What was collected is forgotten after a while, and at once by a turn the other way; the view is told only once.</summary>
    [Fact]
    public void SoftChange_Forgets()
    {
        var change = new SoftChange();
        Down(change, 0);
        Down(change, 200);
        Assert.False(change.ForgetIfIdle(Milliseconds(1100)));
        Assert.True(change.ForgetIfIdle(Milliseconds(1101)));
        Assert.False(change.ForgetIfIdle(Milliseconds(1102)));
        Assert.Equal(120 / SoftChange.Needed, Down(change, 2000).Pull);

        // Without anybody asking, an old turn does not count either.
        Assert.Equal(120 / SoftChange.Needed, Down(change, 5000).Pull);

        Assert.Equal(default, change.Turn(120, false, true, true, true, Milliseconds(5100)));
        Assert.Equal(0, change.Pull);
    }

    /// <summary>
    /// On a page that fits the window, top and end at once, a spin that goes on while the next version glides in does not leaf on
    /// to the one after it.
    /// </summary>
    [Fact]
    public void SoftChange_ASpinDoesNotLeafThroughAllVersions()
    {
        var change = new SoftChange();
        double time = 0;
        while (change.Turn(-120, true, true, true, true, Milliseconds(time)).Change == 0)
        {
            time += 60;
        }

        for (double end = time + 600; time < end; time += 60)
        {
            change.Ignore(Milliseconds(time));
        }

        for (int i = 0; i < 4; i++, time += 60)
        {
            Assert.Equal(0, change.Turn(-120, true, true, true, true, Milliseconds(time)).Change);
        }
    }

    /// <summary>
    /// A finger's strokes: WinUI tells the wheel nothing of them. The first past the end pulls half the way, the second turns the
    /// page, also after the time a wheel's turns are forgotten in.
    /// </summary>
    [Fact]
    public void SoftChange_TwoStrokesOfAFinger()
    {
        var change = new SoftChange();
        Assert.Equal(new SoftChangeTurn(true, 0.5, 0), change.Stroke(true, true, true, Milliseconds(0)));
        Assert.False(change.ForgetIfIdle(Milliseconds(2000)));
        Assert.Equal(new SoftChangeTurn(true, 1, 1), change.Stroke(true, true, true, Milliseconds(2000)));
        Assert.Equal(0, change.Pull);

        Assert.Equal(-0.5, change.Stroke(false, true, true, Milliseconds(5000)).Pull);
        Assert.Equal(-1, change.Stroke(false, true, true, Milliseconds(6000)).Change);
    }

    /// <summary>One stroke is forgotten after a while, one the other way begins anew, and where no version is there is nothing to pull.</summary>
    [Fact]
    public void SoftChange_AStrokeAloneChangesNothing()
    {
        var change = new SoftChange();
        change.Stroke(true, true, true, Milliseconds(0));
        Assert.True(change.ForgetIfIdle(Milliseconds(2300)));
        Assert.Equal(0, change.Stroke(true, true, true, Milliseconds(2400)).Change);
        Assert.Equal(new SoftChangeTurn(true, -0.5, 0), change.Stroke(false, true, true, Milliseconds(2600)));
        Assert.Equal(default, change.Stroke(true, true, hasOlder: false, Milliseconds(2700)));
        Assert.Equal(default, change.Stroke(false, hasNewer: false, true, Milliseconds(2800)));
        Assert.Equal(0, change.Pull);
    }

    /// <summary>The groups of fixes go down the left column and then the right one, so that both end at about the same height.</summary>
    [Fact]
    public void FirstColumn_SplitsAtTheMiddle()
    {
        Assert.Equal(0, WhatsNewLayout.FirstColumn([]));
        Assert.Equal(1, WhatsNewLayout.FirstColumn([7]));
        Assert.Equal(1, WhatsNewLayout.FirstColumn([5, 5]));
        Assert.Equal(1, WhatsNewLayout.FirstColumn([6, 2, 2, 2]));
        Assert.Equal(3, WhatsNewLayout.FirstColumn([2, 2, 2, 6]));

        // Two equal splits: the longer column is the left one, or the page would begin with a hole.
        Assert.Equal(2, WhatsNewLayout.FirstColumn([2, 2, 2]));
        Assert.Throws<ArgumentNullException>(() => WhatsNewLayout.FirstColumn(null!));
    }

    /// <summary>A notch down at the end of a page.</summary>
    /// <param name="change">The rule.</param>
    /// <param name="time">When, in milliseconds.</param>
    /// <returns>What it did.</returns>
    private static SoftChangeTurn Down(SoftChange change, double time) => change.Turn(-120, false, true, true, true, Milliseconds(time));

    /// <summary>A notch up at the top of a page.</summary>
    /// <param name="change">The rule.</param>
    /// <param name="time">When, in milliseconds.</param>
    /// <returns>What it did.</returns>
    private static SoftChangeTurn Up(SoftChange change, double time) => change.Turn(120, true, false, true, true, Milliseconds(time));

    /// <summary>A moment of the test's clock.</summary>
    /// <param name="milliseconds">The time.</param>
    /// <returns>The moment.</returns>
    private static TimeSpan Milliseconds(double milliseconds) => TimeSpan.FromMilliseconds(milliseconds);
}
