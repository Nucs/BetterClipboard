using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The rules of Settings' side menu (CLAUDE.md §2.93; the owner's choices of 2026-12-24): how it stands by the window's width,
/// which section lists its settings, what the arrows overrule, what a search leaves, which place is in view while the page
/// scrolls, where a click takes the page, and the digit keys.
/// </summary>
public sealed class SettingsMenuTests
{
    /// <summary>
    /// The full menu from 1040 DIPs, the icons from 640, and nothing beside the page below that. 1052 is what a screen of 1,600
    /// pixels leaves the window at 150 %: as long as the full menu began at 1060, Settings opened there with icons alone.
    /// </summary>
    /// <param name="width">The window's content width.</param>
    /// <param name="layout">What shows.</param>
    /// <param name="column">The menu's column.</param>
    [Theory]
    [InlineData(1206, SettingsMenuLayout.Full, 280)]
    [InlineData(1052, SettingsMenuLayout.Full, 280)]
    [InlineData(1040, SettingsMenuLayout.Full, 280)]
    [InlineData(1039.5, SettingsMenuLayout.Icons, 56)]
    [InlineData(640, SettingsMenuLayout.Icons, 56)]
    [InlineData(639, SettingsMenuLayout.Hidden, 0)]
    [InlineData(double.NaN, SettingsMenuLayout.Full, 280)]
    public void LayoutFor_FollowsTheWidth(double width, SettingsMenuLayout layout, double column)
    {
        Assert.Equal(layout, SettingsMenu.LayoutFor(width));
        Assert.Equal(column, SettingsMenu.WidthOf(layout));
    }

    /// <summary>
    /// With the menu shown in full, the settings are never narrower than they are beside a strip of icons in a window just too
    /// narrow for it, less what the titles need: widening the window by a pixel must not squeeze the page to a column.
    /// </summary>
    [Fact]
    public void LayoutFor_LeavesThePageARoomyColumn() =>
        Assert.True(SettingsMenu.FullFrom - SettingsMenu.FullWidth >= 760, "The full menu may not leave the page less than 760 DIPs.");

    /// <summary>
    /// At the start the first section is in view and open, alone, with its first setting marked: the same as after scrolling back
    /// to the top.
    /// </summary>
    [Fact]
    public void Start_FirstSectionIsOpen()
    {
        var menu = Menu();
        Assert.Equal(new SettingsPlace(0, 0), menu.Current);
        Assert.Equal(SettingsPlace.Of(0), new SettingsMenu([0, 2]).Current); // nothing under the title to mark
        Assert.Equal([0], Open(menu));
        Assert.False(menu.IsFiltered);
    }

    /// <summary>The section in view opens and the one left behind folds, whether the user clicked or scrolled.</summary>
    [Fact]
    public void OpenSection_FollowsWhatIsInView()
    {
        var menu = Menu();
        menu.GoTo(SettingsPlace.Of(2));
        Assert.Equal([2], Open(menu));

        Assert.True(menu.Follow(new SettingsPlace(1, 0)));
        Assert.Equal([1], Open(menu));
        Assert.Equal(new SettingsPlace(1, 0), menu.Current);

        // The same place again: nothing to draw.
        Assert.False(menu.Follow(new SettingsPlace(1, 0)));
    }

    /// <summary>
    /// A clicked title marks the setting right under it, as scrolling there does; in a search, the first one that is left. A
    /// clicked setting marks itself.
    /// </summary>
    [Fact]
    public void GoTo_ATitle_MarksItsFirstSetting()
    {
        var menu = Menu();
        menu.GoTo(SettingsPlace.Of(1));
        Assert.Equal(new SettingsPlace(1, 0), menu.Current);
        menu.GoTo(new SettingsPlace(1, 2));
        Assert.Equal(new SettingsPlace(1, 2), menu.Current);

        menu.Filter([new(1, 1), new(3, 1)]);
        menu.GoTo(SettingsPlace.Of(3));
        Assert.Equal(new SettingsPlace(3, 1), menu.Current);

        // A section without settings has only its title.
        var bare = new SettingsMenu([1, 0]);
        bare.GoTo(SettingsPlace.Of(1));
        Assert.Equal(SettingsPlace.Of(1), bare.Current);
    }

    /// <summary>An arrow opens a section beside the one in view, and it stays open while the page moves elsewhere.</summary>
    [Fact]
    public void Arrow_OpensAnotherSection_AndItStays()
    {
        var menu = Menu();
        menu.SetOpen(3, true);
        Assert.Equal([0, 3], Open(menu));
        Assert.Equal(new SettingsPlace(0, 0), menu.Current);

        menu.Follow(SettingsPlace.Of(1));
        Assert.Equal([1, 3], Open(menu));

        menu.SetOpen(3, false);
        Assert.Equal([1], Open(menu));
    }

    /// <summary>
    /// An arrow folds the section in view. It stays folded while the page moves within the section, and opens again once the
    /// page comes back to it, or its title is clicked: folded there it would hide where the user is.
    /// </summary>
    [Fact]
    public void Arrow_FoldsTheSectionInView_UntilThePageComesBack()
    {
        var menu = Menu();
        menu.GoTo(SettingsPlace.Of(1));
        menu.SetOpen(1, false);
        Assert.Empty(Open(menu));

        menu.Follow(new SettingsPlace(1, 2));
        Assert.Empty(Open(menu));

        menu.Follow(new SettingsPlace(2, 0));
        menu.Follow(new SettingsPlace(1, 0));
        Assert.Equal([1], Open(menu));

        menu.SetOpen(1, false);
        menu.GoTo(SettingsPlace.Of(1));
        Assert.Equal([1], Open(menu));
    }

    /// <summary>
    /// Telling the menu the state it already has is no choice of the user's: the arrow is drawn from the state, and reports what
    /// was drawn. A section that opened by itself must fold by itself again.
    /// </summary>
    [Fact]
    public void Arrow_DrawnState_IsNoChoice()
    {
        var menu = Menu();
        menu.SetOpen(0, true);
        menu.SetOpen(1, false);
        menu.GoTo(SettingsPlace.Of(1));
        Assert.Equal([1], Open(menu));
    }

    /// <summary>A search leaves the sections with a match, each open with only the settings that match.</summary>
    [Fact]
    public void Search_LeavesWhatItFound_AllOpen()
    {
        var menu = Menu();
        menu.Filter([new(1, 0), new(1, 2), new(3, 1)]);

        Assert.True(menu.IsFiltered);
        Assert.Equal([1, 3], Shown(menu));
        Assert.Equal([1, 3], Open(menu));
        Assert.True(menu.Shows(new(1, 2)));
        Assert.False(menu.Shows(new(1, 1)));
        Assert.False(menu.Shows(new(0, 0)));
    }

    /// <summary>An arrow folds a section among the results; the next result opens it again, and the end of the search brings back what was open before.</summary>
    [Fact]
    public void Search_ArrowsAreForgottenWithIt()
    {
        var menu = Menu();
        menu.SetOpen(3, true);
        menu.Filter([new(1, 0), new(3, 1)]);
        menu.SetOpen(3, false);
        Assert.Equal([1], Open(menu));

        menu.Filter([new(1, 0), new(3, 0)]);
        Assert.Equal([1, 3], Open(menu));

        menu.SetOpen(1, false);
        menu.Filter(null);
        Assert.False(menu.IsFiltered);
        Assert.Equal([0, 3], Open(menu));
        Assert.Equal([0, 1, 2, 3], Shown(menu));
    }

    /// <summary>A search that found nothing leaves an empty menu.</summary>
    [Fact]
    public void Search_NothingFound_LeavesNothing()
    {
        var menu = Menu();
        menu.Filter([]);
        Assert.Empty(Shown(menu));
        Assert.Empty(Open(menu));
        Assert.Null(menu.SectionOf(1));
    }

    /// <summary>The menu prints 1 to 9 and 0 beside the first ten titles, and those keys go there; the eleventh has none.</summary>
    [Fact]
    public void Digits_GoToTheFirstTenSections()
    {
        var menu = new SettingsMenu(Enumerable.Repeat(1, 11).ToArray());
        Assert.Equal(["1", "2", "3", "4", "5", "6", "7", "8", "9", "0", ""], Enumerable.Range(0, 11).Select(SettingsMenu.KeyOf));
        for (int section = 0; section < 10; section++)
        {
            Assert.Equal(section, menu.SectionOf(int.Parse(SettingsMenu.KeyOf(section), System.Globalization.CultureInfo.InvariantCulture)));
        }

        Assert.Equal(string.Empty, SettingsMenu.KeyOf(-1));
    }

    /// <summary>A digit without a section does nothing, and in a search only those of the sections it left work.</summary>
    [Fact]
    public void Digits_WithoutTheirSection_DoNothing()
    {
        var menu = Menu();
        Assert.Null(menu.SectionOf(5));
        Assert.Null(menu.SectionOf(0));
        Assert.Null(menu.SectionOf(12));

        menu.Filter([new(2, 0)]);
        Assert.Equal(2, menu.SectionOf(3));
        Assert.Null(menu.SectionOf(1));
    }

    /// <summary>
    /// What is in view, from the top of the page to its end: a title counts from 120 below the top of the view, a card from 60.
    /// The first card counts with its title, and the last section at the very end, though its title never got up there.
    /// </summary>
    /// <param name="offset">How far the page is scrolled.</param>
    /// <param name="section">The section in view.</param>
    /// <param name="setting">The setting in view.</param>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(339, 0, 0)]
    [InlineData(340, 0, 1)]
    [InlineData(519, 0, 1)]
    [InlineData(520, 1, 0)]
    [InlineData(1039, 1, 0)]
    [InlineData(1040, 1, 1)]
    [InlineData(1598, 1, 1)]
    [InlineData(1600, 2, 0)]
    public void InView_IsWhatStandsNearTheTop(double offset, int section, int setting)
    {
        // A view of 600 on a page of 2,200, which is at its end at 1,600.
        SettingsStop[] page =
        [
            new(SettingsPlace.Of(0), 160), new(new(0, 0), 190), new(new(0, 1), 400),
            new(SettingsPlace.Of(1), 640), new(new(1, 0), 670), new(new(1, 1), 1100),
            new(SettingsPlace.Of(2), 1900), new(new(2, 0), 1930),
        ];
        Assert.Equal(new SettingsPlace(section, setting), SettingsMenu.InView(page, offset, 600, 2200));
    }

    /// <summary>In a low window the line is a share of the view: 120 would be past its middle.</summary>
    [Fact]
    public void InView_LowWindow_ReadsNearItsTop()
    {
        SettingsStop[] page = [new(SettingsPlace.Of(0), 0), new(new(0, 0), 30), new(SettingsPlace.Of(1), 110), new(new(1, 0), 140)];
        Assert.Equal(new SettingsPlace(0, 0), SettingsMenu.InView(page, 0, 200, 2000));
        Assert.Equal(new SettingsPlace(1, 0), SettingsMenu.InView(page, 0, 600, 2000));
    }

    /// <summary>
    /// A clicked card stays the one in view, also when it is as low as a card can be, and also as the last of its section: with
    /// one line for titles and cards, 150 below the top, the first small scroll after the click marked the card after it, or
    /// the next section.
    /// </summary>
    [Fact]
    public void InView_AClickedShortCard_StaysInView()
    {
        // Cards 68 high with 4 between them; 28 above a title, and its line of 20 with 8 below it.
        SettingsStop[] page =
        [
            new(SettingsPlace.Of(0), 160), new(new(0, 0), 188), new(new(0, 1), 260), new(new(0, 2), 332),
            new(SettingsPlace.Of(1), 432), new(new(1, 0), 460), new(new(1, 1), 532),
            new(SettingsPlace.Of(2), 632), new(new(2, 0), 660),
        ];
        foreach (var stop in page)
        {
            double offset = SettingsMenu.OffsetFor(stop, isFirst: false, 4000);
            var expected = stop.Place.IsTitle ? stop.Place with { Setting = 0 } : stop.Place;
            foreach (double nudge in new[] { -10.0, 0, 10 })
            {
                Assert.Equal(expected, SettingsMenu.InView(page, Math.Max(0, offset + nudge), 700, 4700));
            }
        }
    }

    /// <summary>
    /// Results that fit into the view have their first section in view, not the last one: the page is not at its end when there
    /// was nothing to scroll.
    /// </summary>
    [Fact]
    public void InView_ShortPage_IsItsFirstSection()
    {
        SettingsStop[] page = [new(SettingsPlace.Of(4), 300), new(new(4, 2), 330), new(SettingsPlace.Of(7), 420), new(new(7, 1), 450)];
        Assert.Equal(new SettingsPlace(4, 2), SettingsMenu.InView(page, 0, 600, 560));
    }

    /// <summary>A page without any setting has none in view, and a section without settings is in view by its title.</summary>
    [Fact]
    public void InView_NothingToName()
    {
        Assert.Null(SettingsMenu.InView([], 0, 600, 100));
        Assert.Equal(SettingsPlace.Of(3), SettingsMenu.InView([new(SettingsPlace.Of(3), 10)], 0, 600, 100));
    }

    /// <summary>
    /// Where a click takes the page: a title a little below the top, a setting lower, so that its section's title or the end of
    /// the card before shows; the first title to the very top; and never past what the page can scroll.
    /// </summary>
    [Fact]
    public void OffsetFor_ShowsThePlaceNearTheTop()
    {
        Assert.Equal(630, SettingsMenu.OffsetFor(new(SettingsPlace.Of(1), 640), isFirst: false, 5000));
        Assert.Equal(622, SettingsMenu.OffsetFor(new(new(1, 0), 670), isFirst: false, 5000));
        Assert.Equal(0, SettingsMenu.OffsetFor(new(SettingsPlace.Of(0), 160), isFirst: true, 5000));
        Assert.Equal(400, SettingsMenu.OffsetFor(new(SettingsPlace.Of(2), 1900), isFirst: false, 400));
        Assert.Equal(0, SettingsMenu.OffsetFor(new(new(0, 0), 20), isFirst: false, 5000));
        Assert.Equal(0, SettingsMenu.OffsetFor(new(new(2, 0), 900), isFirst: false, -3));
    }

    /// <summary>
    /// A click ends where the page then says it is: what <see cref="SettingsMenu.OffsetFor"/> shows is what
    /// <see cref="SettingsMenu.InView"/> finds, or the mark would jump away from the clicked title at the first small scroll.
    /// </summary>
    [Fact]
    public void OffsetFor_And_InView_Agree()
    {
        SettingsStop[] page =
        [
            new(SettingsPlace.Of(0), 160), new(new(0, 0), 190), new(new(0, 1), 400),
            new(SettingsPlace.Of(1), 640), new(new(1, 0), 670), new(new(1, 1), 1100),
        ];
        foreach (var stop in page.Where(stop => !stop.Place.IsTitle))
        {
            double offset = SettingsMenu.OffsetFor(stop, isFirst: false, 4000);
            Assert.Equal(stop.Place, SettingsMenu.InView(page, offset, 700, 4700));
        }

        Assert.Equal(new SettingsPlace(1, 0), SettingsMenu.InView(page, SettingsMenu.OffsetFor(page[3], isFirst: false, 4000), 700, 4700));
    }

    /// <summary>
    /// Places before and after a new width: how far below the top of the view the top edge stood, the height then, the height now
    /// (its top edge is at 9,000 of a page that scrolls 9,600 far), and where the page goes.
    /// </summary>
    public static TheoryData<double, double, double, double> KeptPlaces => new()
    {
        { 46, 300, 500, 8954 },
        { 0, 300, 500, 9000 },

        // Its top edge above the view: the same share of it stays there.
        { -200, 2000, 3000, 9300 },
        { -300, 3000, 2000, 9200 },

        // 9,900 would be past the page's end.
        { -600, 2000, 3000, 9600 },

        // It had no height yet: the distance alone.
        { -40, 0, 20, 9040 },
    };

    /// <summary>
    /// After a new width a place stands where it stood: as far below the top of the view, and with its top edge above that, as far
    /// down in its new height; at the page's end as near to it as the page goes.
    /// </summary>
    /// <param name="was">How far below the top of the view its top edge stood.</param>
    /// <param name="height">Its height then.</param>
    /// <param name="newHeight">Its height now.</param>
    /// <param name="offset">Where the page goes.</param>
    [Theory]
    [MemberData(nameof(KeptPlaces))]
    public void OffsetKeeping_PutsThePlaceBack(double was, double height, double newHeight, double offset) =>
        Assert.Equal(offset, SettingsMenu.OffsetKeeping(new SettingsSpot(was, height), 9000, newHeight, 9600), 6);

    /// <summary>A page that got shorter than its window has nothing to scroll.</summary>
    [Fact]
    public void OffsetKeeping_NothingToScroll() =>
        Assert.Equal(0, SettingsMenu.OffsetKeeping(new SettingsSpot(46, 300), 400, 300, -3));

    /// <summary>A page without a section has no menu.</summary>
    [Fact]
    public void Constructor_RefusesAnEmptyPage()
    {
        Assert.Throws<ArgumentException>(() => new SettingsMenu([]));
        Assert.Throws<ArgumentException>(() => new SettingsMenu([1, -1]));
        Assert.Throws<ArgumentNullException>(() => new SettingsMenu(null!));
        Assert.Throws<ArgumentNullException>(() => SettingsMenu.InView(null!, 0, 1, 1));
    }

    /// <summary>A page of four sections with two, three, one and two settings.</summary>
    /// <returns>Its menu.</returns>
    private static SettingsMenu Menu() => new([2, 3, 1, 2]);

    /// <summary>The sections that list their settings.</summary>
    /// <param name="menu">The menu of <see cref="Menu"/>.</param>
    /// <returns>Their numbers, in page order.</returns>
    private static int[] Open(SettingsMenu menu) => [.. Enumerable.Range(0, 4).Where(menu.IsOpen)];

    /// <summary>The sections the menu lists.</summary>
    /// <param name="menu">The menu of <see cref="Menu"/>.</param>
    /// <returns>Their numbers, in page order.</returns>
    private static int[] Shown(SettingsMenu menu) => [.. Enumerable.Range(0, 4).Where(section => menu.Shows(SettingsPlace.Of(section)))];
}
