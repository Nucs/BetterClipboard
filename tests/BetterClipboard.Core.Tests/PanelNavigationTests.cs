using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for the panel's arrow-key rules (<see cref="PanelNavigation"/>): the row a load selects (the newest copy, below
/// the pins when they come first) and where the list stands around it (the pins out of view in the plain history, with the
/// room a short list needs for that), Left and Right through the tabs in a circle, Up and Down through the rows, Up from the
/// top row into the groups column — where the keys land there, and whether their steps show groups or only move — Up and
/// Down inside it, when Space and Enter pick a group, and when Left and Right belong to the search box's text instead.
/// </summary>
public sealed class PanelNavigationTests
{
    /// <summary>
    /// Right walks through the tabs and from the last one back to the first; Left the other way, from the first tab to
    /// the last — the circle the tabs are navigated in.
    /// </summary>
    [Fact]
    public void CycleTab_WrapsAroundAtBothEnds()
    {
        int[] forward = [1, 2, 3, 4, 0];
        int tab = 0;
        foreach (int expected in forward)
        {
            tab = PanelNavigation.CycleTab(tab, 5, forward: true, isRepeat: false);
            Assert.Equal(expected, tab);
        }

        int[] backward = [4, 3, 2, 1, 0, 4];
        foreach (int expected in backward)
        {
            tab = PanelNavigation.CycleTab(tab, 5, forward: false, isRepeat: false);
            Assert.Equal(expected, tab);
        }
    }

    /// <summary>
    /// A key that repeats because it is held down moves like a press between the ends but stops at them: holding Right
    /// must not spin through the tabs for as long as it is held. The next new press wraps.
    /// </summary>
    [Fact]
    public void CycleTab_HeldKeyStopsAtTheEnds()
    {
        Assert.Equal(3, PanelNavigation.CycleTab(2, 5, forward: true, isRepeat: true));
        Assert.Equal(4, PanelNavigation.CycleTab(3, 5, forward: true, isRepeat: true));
        Assert.Equal(4, PanelNavigation.CycleTab(4, 5, forward: true, isRepeat: true));
        Assert.Equal(0, PanelNavigation.CycleTab(4, 5, forward: true, isRepeat: false));

        Assert.Equal(0, PanelNavigation.CycleTab(1, 5, forward: false, isRepeat: true));
        Assert.Equal(0, PanelNavigation.CycleTab(0, 5, forward: false, isRepeat: true));
        Assert.Equal(4, PanelNavigation.CycleTab(0, 5, forward: false, isRepeat: false));
    }

    /// <summary>
    /// Without a selected tab among those that show (it was just hidden), Right starts at the first tab and Left at the
    /// last; one tab alone stays selected; no tab at all answers -1.
    /// </summary>
    /// <param name="current">The selected position (outside the tabs: none).</param>
    /// <param name="count">How many tabs show.</param>
    /// <param name="forward">Right (<see langword="true"/>) or Left.</param>
    /// <param name="expected">The position to select.</param>
    [Theory]
    [InlineData(-1, 5, true, 0)]
    [InlineData(-1, 5, false, 4)]
    [InlineData(5, 5, true, 0)]
    [InlineData(99, 5, false, 4)]
    [InlineData(0, 1, true, 0)]
    [InlineData(0, 1, false, 0)]
    [InlineData(0, 0, true, -1)]
    [InlineData(-1, 0, false, -1)]
    [InlineData(2, -3, true, -1)]
    public void CycleTab_WithoutSelectionOrTabs(int current, int count, bool forward, int expected)
    {
        Assert.Equal(expected, PanelNavigation.CycleTab(current, count, forward, isRepeat: false));
        Assert.Equal(expected, PanelNavigation.CycleTab(current, count, forward, isRepeat: true));
    }

    /// <summary>
    /// Left and Right switch tabs with an empty search box, once an arrow key steered the panel, and when a tab or a
    /// button has the keyboard; they are the text's while the box holds text that is being edited, and always with a
    /// modifier key. While the keys walk the groups column, Right leaves it and Left is swallowed.
    /// </summary>
    /// <param name="right">The Right key (<see langword="true"/>) or Left.</param>
    /// <param name="hasModifier">Ctrl, Shift, Alt or Win is held.</param>
    /// <param name="inGroups">The keys walk the groups column.</param>
    /// <param name="inTextBox">The key was typed into the search box.</param>
    /// <param name="hasSearchText">The search box holds text.</param>
    /// <param name="isNavigating">An arrow key steered the panel last.</param>
    /// <param name="expected">What the key does.</param>
    [Theory]
    [InlineData(true, false, false, true, false, false, HorizontalArrowAction.NextTab)]      // empty box: nothing to edit
    [InlineData(false, false, false, true, false, false, HorizontalArrowAction.PreviousTab)]
    [InlineData(true, false, false, true, true, false, HorizontalArrowAction.NotHandled)]    // editing "foo": the caret moves
    [InlineData(false, false, false, true, true, false, HorizontalArrowAction.NotHandled)]
    [InlineData(true, false, false, true, true, true, HorizontalArrowAction.NextTab)]        // "foo", then Down: tabs again
    [InlineData(false, false, false, true, true, true, HorizontalArrowAction.PreviousTab)]
    [InlineData(true, false, false, false, true, false, HorizontalArrowAction.NextTab)]      // a tab has the keyboard
    [InlineData(false, false, false, false, false, false, HorizontalArrowAction.PreviousTab)]
    [InlineData(true, true, false, true, false, true, HorizontalArrowAction.NotHandled)]     // Ctrl+Right, Shift+Right, …
    [InlineData(false, true, false, false, false, true, HorizontalArrowAction.NotHandled)]
    [InlineData(true, true, true, true, true, true, HorizontalArrowAction.NotHandled)]
    [InlineData(true, false, true, true, true, false, HorizontalArrowAction.LeaveGroups)]    // in the column: Right is the way out
    [InlineData(true, false, true, false, false, true, HorizontalArrowAction.LeaveGroups)]
    [InlineData(false, false, true, true, true, false, HorizontalArrowAction.Swallow)]       // nothing lies further left
    [InlineData(false, false, true, true, false, true, HorizontalArrowAction.Swallow)]
    public void HorizontalArrow_BelongsToTabsTextOrGroups(
        bool right, bool hasModifier, bool inGroups, bool inTextBox, bool hasSearchText, bool isNavigating, HorizontalArrowAction expected)
    {
        Assert.Equal(expected, PanelNavigation.HorizontalArrow(right, hasModifier, inGroups, inTextBox, hasSearchText, isNavigating));
    }

    /// <summary>
    /// Up and Down move one row, the page keys <see cref="PanelNavigation.PageStep"/> rows, all clamped to the list; with
    /// no row selected they select the first one (Page Down the fifth), and an empty list has no row to select.
    /// </summary>
    /// <param name="selected">The selected row (negative: none).</param>
    /// <param name="count">Rows in the list.</param>
    /// <param name="delta">The key's movement.</param>
    /// <param name="expected">The row to select, or -1.</param>
    [Theory]
    [InlineData(0, 10, 1, 1)]
    [InlineData(3, 10, -1, 2)]
    [InlineData(9, 10, 1, 9)]
    [InlineData(0, 10, -1, 0)]
    [InlineData(8, 10, 5, 9)]
    [InlineData(2, 10, -5, 0)]
    [InlineData(4, 10, 5, 9)]
    [InlineData(-1, 10, 1, 0)]
    [InlineData(-1, 10, -1, 0)]
    [InlineData(-1, 10, 5, 4)]
    [InlineData(-7, 3, 5, 2)]
    [InlineData(0, 1, 1, 0)]
    [InlineData(0, 0, 1, -1)]
    [InlineData(-1, 0, -1, -1)]
    [InlineData(5, 10, int.MaxValue, 9)]
    [InlineData(5, 10, int.MinValue, 0)]
    public void MoveInList_MovesAndClamps(int selected, int count, int delta, int expected)
    {
        // Without a groups column to walk into, every key stays in the list, new press or held.
        Assert.Equal(new ListMove(expected, false), PanelNavigation.MoveInList(selected, count, delta, isRepeat: false, groupsReachable: false));
        Assert.Equal(new ListMove(expected, false), PanelNavigation.MoveInList(selected, count, delta, isRepeat: true, groupsReachable: false));
    }

    /// <summary>
    /// Several rows leave the list at once: the current card goes to the next one that stays, to the one before when none does,
    /// and nowhere when it stays itself.
    /// </summary>
    /// <param name="current">The current row.</param>
    /// <param name="leaving">The rows that leave a list of six.</param>
    /// <param name="expected">The row to go to.</param>
    [Theory]
    [InlineData(2, new[] { 2 }, 3)]
    [InlineData(2, new[] { 0, 2, 3 }, 4)]
    [InlineData(5, new[] { 5 }, 4)]
    [InlineData(4, new[] { 1, 3, 4, 5 }, 2)]
    [InlineData(1, new[] { 0, 2, 3 }, 1)]
    [InlineData(3, new[] { 0, 1, 2, 3, 4, 5 }, -1)]
    [InlineData(-1, new[] { 0 }, -1)]
    [InlineData(6, new[] { 0 }, -1)]
    public void NearestRowThatStays_GoesOnThenBack(int current, int[] leaving, int expected)
    {
        Assert.Equal(expected, PanelNavigation.NearestRowThatStays(current, 6, leaving.Contains));
        Assert.Throws<ArgumentNullException>(() => PanelNavigation.NearestRowThatStays(current, 6, null!));
    }

    /// <summary>
    /// Only a new press of Up on the top row walks into the groups column — and only while there is a column with groups
    /// to walk. A held Up stops at the top row (holding it to return from far down a list must not run on through the
    /// groups), Page Up never leaves the list, and Up from below the top row or without a selection moves in the list.
    /// </summary>
    [Fact]
    public void MoveInList_EntersTheGroupsColumnOnlyOnANewPressOfUpAtTheTop()
    {
        Assert.Equal(new ListMove(-1, true), PanelNavigation.MoveInList(0, 10, -1, isRepeat: false, groupsReachable: true));

        Assert.Equal(new ListMove(0, false), PanelNavigation.MoveInList(0, 10, -1, isRepeat: true, groupsReachable: true));
        Assert.Equal(new ListMove(0, false), PanelNavigation.MoveInList(0, 10, -1, isRepeat: false, groupsReachable: false));
        Assert.Equal(new ListMove(0, false), PanelNavigation.MoveInList(0, 10, -PanelNavigation.PageStep, isRepeat: false, groupsReachable: true));
        Assert.Equal(new ListMove(0, false), PanelNavigation.MoveInList(1, 10, -1, isRepeat: false, groupsReachable: true));
        Assert.Equal(new ListMove(0, false), PanelNavigation.MoveInList(-1, 10, -1, isRepeat: false, groupsReachable: true));
        Assert.Equal(new ListMove(1, false), PanelNavigation.MoveInList(0, 10, 1, isRepeat: false, groupsReachable: true));

        // An empty list (an empty group, a search without matches) has no row to stand on: Up still reaches the column.
        Assert.Equal(new ListMove(-1, true), PanelNavigation.MoveInList(-1, 0, -1, isRepeat: false, groupsReachable: true));
        Assert.Equal(new ListMove(-1, false), PanelNavigation.MoveInList(-1, 0, -1, isRepeat: true, groupsReachable: true));
        Assert.Equal(new ListMove(-1, false), PanelNavigation.MoveInList(-1, 0, 1, isRepeat: false, groupsReachable: true));
    }

    /// <summary>
    /// The cases of <see cref="ArmedRow_IsTheNewestCopy_BelowThePinsWhenTheyComeFirst"/>: whether each row is pinned (top
    /// to bottom), whether the list puts its pins first, and the row a load must select.
    /// </summary>
    public static TheoryData<bool[], bool, int> ArmedRowCases => new()
    {
        { [true, true, true, false, false], true, 3 },   // three pins on top: the newest copy right below them
        { [true, false], true, 1 },                      // one pin
        { [false, false, false], true, 0 },              // no pins: the top row, as always
        { [false], true, 0 },
        { [true, true], true, 0 },                       // nothing but pins (the Pinned tab): the top pin
        { [true], true, 0 },
        { [], true, -1 },                                // nothing to select
        { [true, true, false], false, 0 },               // recency order: the top row is the newest, pinned or not
        { [false, true, false], false, 0 },
        { [], false, -1 },
        { [false, true, false], true, 0 },               // a copy on top is the newest copy, whatever follows it
        { [true, false, true, false], true, 0 },         // a pin below a copy: still in recency order (the setting just
        { [true, true, false, false, true], true, 0 },   //   turned on, the list not reloaded yet): the top row
    };

    /// <summary>
    /// A load selects the newest copy: the top row, except below the pins of a list that shows them first — not the top
    /// pin, which Win+V and Enter used to paste instead of the copy just made (user report, 2026-11-08). A list in plain
    /// recency order keeps its top row, also one still in that order after the setting was turned on (a pin below a copy),
    /// and a list of nothing but pins its top pin; an empty list selects nothing.
    /// </summary>
    /// <param name="pinned">Whether each row is pinned, top to bottom.</param>
    /// <param name="pinnedFirst">Whether the list puts its pins first.</param>
    /// <param name="expected">The row to select, or -1.</param>
    [Theory]
    [MemberData(nameof(ArmedRowCases))]
    public void ArmedRow_IsTheNewestCopy_BelowThePinsWhenTheyComeFirst(bool[] pinned, bool pinnedFirst, int expected)
    {
        Assert.Equal(expected, PanelNavigation.ArmedRow(pinned, static isPinned => isPinned, pinnedFirst));
    }

    /// <summary>
    /// From the armed row, Up goes to the lowest pin and on through the pins, and only Up on the very top row walks into the
    /// groups column — the order the user asked for ("pressing up after open should go to the lowest pinned row"). Down
    /// goes on to the older copies.
    /// </summary>
    [Fact]
    public void ArmedRow_UpReachesTheLowestPinFirst_ThenTheGroupsColumn()
    {
        bool[] rows = [true, true, false, false];
        int armed = PanelNavigation.ArmedRow(rows, static isPinned => isPinned, pinnedFirst: true);
        Assert.Equal(2, armed);

        var up = PanelNavigation.MoveInList(armed, rows.Length, -1, isRepeat: false, groupsReachable: true);
        Assert.Equal(new ListMove(1, false), up);
        Assert.True(rows[up.Index]);
        up = PanelNavigation.MoveInList(up.Index, rows.Length, -1, isRepeat: false, groupsReachable: true);
        Assert.Equal(new ListMove(0, false), up);
        Assert.Equal(new ListMove(-1, true), PanelNavigation.MoveInList(up.Index, rows.Length, -1, isRepeat: false, groupsReachable: true));

        Assert.Equal(new ListMove(3, false), PanelNavigation.MoveInList(armed, rows.Length, 1, isRepeat: false, groupsReachable: true));
    }

    /// <summary>
    /// With pins first, the rule asks about every row once (no pin may follow a copy: one page, at most 60 calls); in
    /// recency order it asks about none. Null arguments are refused.
    /// </summary>
    [Fact]
    public void ArmedRow_AsksAboutEveryRowOnce_OnlyWithPinsFirst_AndRefusesNulls()
    {
        int asked = 0;
        bool[] rows = [true, false, false, false, false];
        Assert.Equal(1, PanelNavigation.ArmedRow(rows, isPinned => { asked++; return isPinned; }, pinnedFirst: true));
        Assert.Equal(rows.Length, asked);

        asked = 0;
        Assert.Equal(0, PanelNavigation.ArmedRow(rows, isPinned => { asked++; return isPinned; }, pinnedFirst: false));
        Assert.Equal(0, asked);

        Assert.Throws<ArgumentNullException>(() => PanelNavigation.ArmedRow<bool>(null!, static isPinned => isPinned, pinnedFirst: true));
        Assert.Throws<ArgumentNullException>(() => PanelNavigation.ArmedRow(rows, null!, pinnedFirst: true));
    }

    /// <summary>
    /// The pins are scrolled out of view exactly while the list shows the plain history (the owner's choice, 2026-11-15:
    /// Win+V and every tab, "not groups", searches keeping their pinned matches in view, a cleared search or a group view
    /// left "below the pins again"): a search, a group view, or both keep the list at its top.
    /// </summary>
    [Fact]
    public void PinsOutOfView_OnlyInThePlainHistory()
    {
        Assert.True(PanelNavigation.PinsOutOfView(searching: false, groupsShown: false));
        Assert.False(PanelNavigation.PinsOutOfView(searching: true, groupsShown: false));
        Assert.False(PanelNavigation.PinsOutOfView(searching: false, groupsShown: true));
        Assert.False(PanelNavigation.PinsOutOfView(searching: true, groupsShown: true));
    }

    /// <summary>
    /// The cases of <see cref="RoomBelowRows_IsWhatTheRowsBelowLack"/>: the row's top, the content's height (its present
    /// room included), the view's height, the present room, and the room the list must get. Sizes are in DIPs, about the
    /// panel's: a 376-DIP list of 66-DIP cards, three pins above the newest copy.
    /// </summary>
    public static TheoryData<double, double, double, double, double> RoomCases => new()
    {
        { 198, 330, 376, 0, 244 },        // 3 pins + 2 copies: the copies lack 244 of a view below the newest one
        { 198, 574, 376, 244, 244 },      // the same list with that room in place: asked again, the same answer
        { 198, 640, 376, 244, 178 },      // a copy arrived (66 more): it gives back what the new card fills
        { 198, 4000, 376, 0, 0 },         // a long list: the copies fill the view, no room
        { 198, 4244, 376, 244, 0 },       // a long list that still has a short list's room: it is taken back
        { 198, 574, 376, 0, 0 },          // the copies fill the view exactly: no room
        { 198.4, 330, 376, 0, 245 },      // a fraction is rounded up: the row reaches the top, never short of it
        { 198.4, 575, 376, 245, 245 },    // and asked again with that room in place, it holds instead of creeping up
        { 195, 327.2, 376.2, 0, 244 },    // a need of exactly 244 that the sums put at 244.00000000000006: 244, not 245
        { 0, 66, 376, 0, 310 },           // the top row of a one-card list: the arithmetic holds (callers never ask)
        { 198, double.NaN, 376, 0, 0 },   // a list not laid out yet: no room
        { 198, 330, double.PositiveInfinity, 0, 0 },
        { double.NegativeInfinity, 330, 376, 0, 0 },
    };

    /// <summary>
    /// The room a list gets below its last card is what the rows from the newest copy down lack of a view's height, so that
    /// copy can be scrolled to the top with the pins out of view — measured with the present room counted, so asking again
    /// changes nothing, and a list that grew gives its room back. Never negative, never fractional, none for a list that
    /// is not laid out.
    /// </summary>
    /// <param name="rowTop">The newest copy's top in the list's content.</param>
    /// <param name="extent">The content's height, the present room included.</param>
    /// <param name="viewport">The view's height.</param>
    /// <param name="room">The present room.</param>
    /// <param name="expected">The room the list must get.</param>
    [Theory]
    [MemberData(nameof(RoomCases))]
    public void RoomBelowRows_IsWhatTheRowsBelowLack(double rowTop, double extent, double viewport, double room, double expected)
    {
        Assert.Equal(expected, PanelNavigation.RoomBelowRows(rowTop, extent, viewport, room));
    }

    /// <summary>
    /// With <em>Bottom bar</em> off, the first selected card brings the bar that counts it, right over the end of the list: the card
    /// chosen there goes up with the view's lower edge, or the bar would hide the very card it tells of (QA of 2026-12-26: 4 of 4). A card
    /// that is still in view stays under the mouse, one that is higher than the view keeps the part that was seen, and a view that did
    /// not get lower moves nothing, also not a card that was cut off before.
    /// </summary>
    /// <param name="fromTop">Where the row began in the view.</param>
    /// <param name="height">Its height.</param>
    /// <param name="before">The view's height before.</param>
    /// <param name="now">And now.</param>
    /// <param name="expected">Where the row is to begin.</param>
    [Theory]
    [InlineData(462, 60, 530, 500, 440)]
    [InlineData(500, 60, 530, 500, 440)]
    [InlineData(300, 60, 530, 500, 300)]
    [InlineData(440, 60, 530, 500, 440)]
    [InlineData(500, 60, 530, 530, 500)]
    [InlineData(100, 700, 530, 500, 0)]
    [InlineData(-120, 700, 530, 500, -120)]
    [InlineData(-300, 700, 530, 500, -300)]
    public void StaysInView_FollowsTheLowerEdge(double fromTop, double height, double before, double now, double expected) =>
        Assert.Equal(expected, PanelNavigation.StaysInView(fromTop, height, before, now));

    /// <summary>
    /// For any list, the room lets the row reach the top of the view (the scroll range covers its top, to the thousandth of
    /// a unit the rule forgives), and one unit less would not whenever any room is needed; it is a whole number, and asking
    /// again with it in place gives it back unchanged — 2,000 random lists with sizes in hundredths, from a card to a few
    /// screens, with and without a stale room.
    /// </summary>
    [Fact]
    public void RoomBelowRows_LetsTheRowReachTheTop_Minimally_AndHolds()
    {
        var random = new Random(20261115);
        for (int i = 0; i < 2000; i++)
        {
            double rowTop = Math.Round(random.NextDouble() * 2000, 2);
            double rows = Math.Round(1 + (random.NextDouble() * 3000), 2);    // the content from the top down to the last card
            double content = rowTop + rows;
            double viewport = Math.Round(100 + (random.NextDouble() * 1400), 2);
            double stale = random.Next(2) == 0 ? 0 : random.Next(0, 600); // room left by an earlier load

            double room = PanelNavigation.RoomBelowRows(rowTop, content + stale, viewport, stale);

            Assert.True(room >= 0, $"case {i}: negative room {room}");
            Assert.Equal(Math.Floor(room), room);
            Assert.True(content + room - viewport >= rowTop - 0.001, $"case {i}: the row cannot reach the top");
            if (room > 0)
            {
                Assert.True(content + room - 1 - viewport < rowTop, $"case {i}: {room} is more than needed");
            }

            Assert.Equal(room, PanelNavigation.RoomBelowRows(rowTop, content + room, viewport, room));
        }
    }

    /// <summary>A groups column, top to bottom (ids deliberately not 1, 2, 3: positions and ids must not be confused).</summary>
    private static readonly long[] Column = [10, 20, 30];

    /// <summary>
    /// The cases of <see cref="EnterGroups_LandsOnTheFirstGroupShown_OrTheTopGroup"/>, against <see cref="Column"/>: the
    /// ids of the groups shown, the position the keys must land on (0 the clipboard icon, 1 and up the groups), and how
    /// the walk must treat the column.
    /// </summary>
    public static TheoryData<long[], int, GroupWalkMode> EntryCases => new()
    {
        { [], 0, GroupWalkMode.Show },             // nothing shown: the clipboard icon (the whole history), not a group
        { [10], 1, GroupWalkMode.Show },           // the first group only when it is the one shown
        { [20], 2, GroupWalkMode.Show },           // the group shown, wherever it is in the column
        { [30], 3, GroupWalkMode.Show },
        { [20, 30], 2, GroupWalkMode.Pick },       // several: the first of them, and the view stays
        { [30, 20], 2, GroupWalkMode.Pick },       // "first" is the column's order, not the list's
        { [10, 30], 1, GroupWalkMode.Pick },
        { [10, 20, 30], 1, GroupWalkMode.Pick },
        { [99], 0, GroupWalkMode.Show },           // only a deleted group "shown": as if none were
        { [99, 30], 3, GroupWalkMode.Show },       // one real group: a walk that shows, on that group
        { [99, 30, 20], 2, GroupWalkMode.Pick },
        { [20, 20], 2, GroupWalkMode.Show },       // the same group twice is one group
    };

    /// <summary>
    /// The keys walk into the column on what it highlights: the first group the list shows — the topmost one of
    /// several, whatever order the shown ids come in — and the clipboard icon when it shows none. Never on a group that
    /// is not shown: with nothing shown, the first group is one step down from where the keys land. One group shown or
    /// none: the walk shows every group it steps on. Several: it only picks. Ids that are no longer in the column do not
    /// count, neither as "the first" nor towards "several"; an id given twice counts once.
    /// </summary>
    /// <param name="shown">The ids of the groups shown.</param>
    /// <param name="position">The position the keys must land on (0 the clipboard icon, 1.. the groups).</param>
    /// <param name="mode">How the walk must treat the column.</param>
    [Theory]
    [MemberData(nameof(EntryCases))]
    public void EnterGroups_LandsOnTheFirstGroupShown_OrTheTopGroup(long[] shown, int position, GroupWalkMode mode)
    {
        Assert.Equal(new GroupsEntry(position, mode), PanelNavigation.EnterGroups(Column, shown));
    }

    /// <summary>
    /// A column without groups has only the clipboard icon to land on (the panel does not walk into one, the answer is
    /// defined anyway); a column of one group answers like any other — the clipboard icon while that group is not shown,
    /// the group while it is; null lists are refused.
    /// </summary>
    [Fact]
    public void EnterGroups_ColumnsWithoutGroupsOrWithOne_AndNulls()
    {
        Assert.Equal(new GroupsEntry(0, GroupWalkMode.Show), PanelNavigation.EnterGroups([], []));
        Assert.Equal(new GroupsEntry(0, GroupWalkMode.Show), PanelNavigation.EnterGroups([], [10, 20]));
        Assert.Equal(new GroupsEntry(0, GroupWalkMode.Show), PanelNavigation.EnterGroups([10], []));
        Assert.Equal(new GroupsEntry(1, GroupWalkMode.Show), PanelNavigation.EnterGroups([10], [10]));

        // The selection's own list is what the panel passes: in column order, read-only.
        var merged = GroupSelection.None.Click(Column, 30, ctrl: true, shift: false).Click(Column, 20, ctrl: true, shift: false);
        Assert.Equal(new GroupsEntry(2, GroupWalkMode.Pick), PanelNavigation.EnterGroups(Column, merged.Ids));
        Assert.Equal(new GroupsEntry(0, GroupWalkMode.Show), PanelNavigation.EnterGroups(Column, GroupSelection.None.Ids));

        Assert.Throws<ArgumentNullException>(() => PanelNavigation.EnterGroups(null!, []));
        Assert.Throws<ArgumentNullException>(() => PanelNavigation.EnterGroups(Column, null!));
    }

    /// <summary>
    /// The arithmetic of a move through the column, by position — 0 is the clipboard icon (the whole history), then the
    /// groups from the top — stops at both ends. Whether Down leaves the column at its lower end instead is
    /// <see cref="PanelNavigation.StepInGroups"/>'s rule, tested below.
    /// </summary>
    [Fact]
    public void Groups_MoveByPosition_AndStopAtBothEnds()
    {
        // With nothing shown the keys land on the clipboard icon, the top of the column: Up from there stays there.
        int position = PanelNavigation.EnterGroups(Column, []).Position;
        Assert.Equal(0, position);
        int[] up = [0, 0];
        foreach (int expected in up)
        {
            position = PanelNavigation.MoveInGroups(position, 3, -1);
            Assert.Equal(expected, position);
        }

        // Down: the first group is the first step, then on to the lowest group, where the arithmetic stops.
        int[] down = [1, 2, 3, 3];
        foreach (int expected in down)
        {
            position = PanelNavigation.MoveInGroups(position, 3, 1);
            Assert.Equal(expected, position);
        }

        // And up again from the lowest of three groups: the two above, the clipboard icon.
        int[] back = [2, 1, 0];
        foreach (int expected in back)
        {
            position = PanelNavigation.MoveInGroups(position, 3, -1);
            Assert.Equal(expected, position);
        }

        Assert.Equal(4, PanelNavigation.MoveInGroups(9, 12, -PanelNavigation.PageStep));
        Assert.Equal(12, PanelNavigation.MoveInGroups(9, 12, PanelNavigation.PageStep));
        Assert.Equal(0, PanelNavigation.MoveInGroups(2, 12, -PanelNavigation.PageStep));
    }

    /// <summary>
    /// The cases of <see cref="StepInGroups_LeavesOnlyFromTheLowestGroupOfAWalkThatShows"/>: the position before the key,
    /// the groups in the column, the key's movement, the walk's mode and whether the key repeats, followed by the
    /// position to stand on and whether the key leaves the column.
    /// </summary>
    public static TheoryData<int, int, int, GroupWalkMode, bool, int, bool> StepCases => new()
    {
        { 3, 3, 1, GroupWalkMode.Show, false, 3, true },                        // Down on the lowest group: the way back
        { 3, 3, 1, GroupWalkMode.Show, true, 3, false },                        // a held Down stops there
        { 3, 3, PanelNavigation.PageStep, GroupWalkMode.Show, false, 3, false }, // Page Down never leaves
        { 2, 3, 1, GroupWalkMode.Show, false, 3, false },                       // onto the lowest group: a step, not the way out
        { 1, 3, PanelNavigation.PageStep, GroupWalkMode.Show, false, 3, false }, // a page lands on it, and stays in
        { 3, 3, -1, GroupWalkMode.Show, false, 2, false },
        { 0, 3, 1, GroupWalkMode.Show, false, 1, false },                       // from the clipboard icon: the first group
        { 0, 3, -1, GroupWalkMode.Show, false, 0, false },                      // Up on the clipboard icon stays
        { 3, 3, 1, GroupWalkMode.Pick, false, 3, false },                       // a walk that picks keeps Down in the column
        { 3, 3, 1, GroupWalkMode.Pick, true, 3, false },
        { 2, 3, 1, GroupWalkMode.Pick, false, 3, false },
        { 1, 1, 1, GroupWalkMode.Show, false, 1, true },                        // one group is the lowest one
        { 0, 0, 1, GroupWalkMode.Show, false, 0, false },                       // no group: nothing to leave from
        { 99, 3, 1, GroupWalkMode.Show, false, 3, true },                       // a position past the column counts as its end
        { -4, 3, 1, GroupWalkMode.Show, false, 1, false },
        { 2, 3, int.MaxValue, GroupWalkMode.Show, false, 3, false },
        { 3, 3, int.MinValue, GroupWalkMode.Show, false, 0, false },
    };

    /// <summary>
    /// A new press of Down on the lowest group of a walk that shows is the way out of the column. Nothing else is: a held
    /// Down stops there, a page key lands there and stays, a step onto the lowest group is a step, a walk that picks keeps
    /// Down inside, and a column without groups has no lowest group. Every other key moves as the arithmetic says.
    /// </summary>
    /// <param name="position">The position before the key.</param>
    /// <param name="groupCount">Groups in the column.</param>
    /// <param name="delta">The key's movement.</param>
    /// <param name="mode">How the walk treats the column.</param>
    /// <param name="isRepeat">The key repeats because it is held down.</param>
    /// <param name="expectedPosition">The position to stand on.</param>
    /// <param name="leaves">Whether the key leaves the column.</param>
    [Theory]
    [MemberData(nameof(StepCases))]
    public void StepInGroups_LeavesOnlyFromTheLowestGroupOfAWalkThatShows(
        int position, int groupCount, int delta, GroupWalkMode mode, bool isRepeat, int expectedPosition, bool leaves)
    {
        Assert.Equal(new GroupsMove(expectedPosition, leaves), PanelNavigation.StepInGroups(position, groupCount, delta, mode, isRepeat));
    }

    /// <summary>
    /// The cases of <see cref="PickKey_ActsOnlyWhileTheKeysWalkTheGroups"/>, in the order of
    /// <see cref="PanelNavigation.PickKey"/>'s parameters — Enter (or Space), in the groups column, the walk's mode,
    /// Ctrl, Shift, Alt or Win, a repeat, a repeat of a press the groups took — followed by what the key must do.
    /// </summary>
    public static TheoryData<bool, bool, GroupWalkMode, bool, bool, bool, bool, bool, GroupPickAction> PickKeyCases => new()
    {
        // A walk that picks (several groups merged).
        { false, true, GroupWalkMode.Pick, false, false, false, false, false, GroupPickAction.Pick },       // Space
        { true, true, GroupWalkMode.Pick, false, false, false, false, false, GroupPickAction.Pick },        // Enter
        { false, true, GroupWalkMode.Pick, true, false, false, false, false, GroupPickAction.Pick },        // Ctrl+Space, Explorer's key
        { false, true, GroupWalkMode.Pick, false, true, false, false, false, GroupPickAction.Pick },        // Shift+Space
        { false, true, GroupWalkMode.Pick, true, true, false, false, false, GroupPickAction.Pick },
        { true, true, GroupWalkMode.Pick, true, false, false, false, false, GroupPickAction.NotHandled },   // Ctrl+Enter runs
        { true, true, GroupWalkMode.Pick, false, true, false, false, false, GroupPickAction.NotHandled },   // Shift+Enter pastes plain text
        { true, true, GroupWalkMode.Pick, true, true, false, false, false, GroupPickAction.NotHandled },    // Ctrl+Shift+Enter: as administrator
        { false, true, GroupWalkMode.Pick, false, false, true, false, false, GroupPickAction.NotHandled },  // Alt+Space, Win+Space
        { true, true, GroupWalkMode.Pick, false, false, true, false, false, GroupPickAction.NotHandled },
        { false, true, GroupWalkMode.Pick, true, false, true, false, false, GroupPickAction.NotHandled },   // AltGr is Ctrl+Alt
        { false, true, GroupWalkMode.Pick, false, false, false, true, true, GroupPickAction.Swallow },      // held Space: picked once
        { true, true, GroupWalkMode.Pick, false, false, false, true, true, GroupPickAction.Swallow },       // held Enter
        { false, true, GroupWalkMode.Pick, false, false, false, true, false, GroupPickAction.Swallow },     // held since before the walk
        { true, true, GroupWalkMode.Pick, false, true, false, true, false, GroupPickAction.NotHandled },    // a held chord is still the chord

        // A walk that shows (one group or none): keep the group, go back.
        { false, true, GroupWalkMode.Show, false, false, false, false, false, GroupPickAction.SelectAndLeave }, // Space
        { true, true, GroupWalkMode.Show, false, false, false, false, false, GroupPickAction.SelectAndLeave },  // Enter
        { false, true, GroupWalkMode.Show, true, false, false, false, false, GroupPickAction.SelectAndLeave },  // Ctrl+Space
        { false, true, GroupWalkMode.Show, false, true, false, false, false, GroupPickAction.SelectAndLeave },  // Shift+Space
        { true, true, GroupWalkMode.Show, true, false, false, false, false, GroupPickAction.NotHandled },   // Ctrl+Enter still runs
        { true, true, GroupWalkMode.Show, false, true, false, false, false, GroupPickAction.NotHandled },   // Shift+Enter still pastes plain text
        { true, true, GroupWalkMode.Show, false, false, true, false, false, GroupPickAction.NotHandled },   // Alt+Enter
        { false, true, GroupWalkMode.Show, false, false, true, false, false, GroupPickAction.NotHandled },  // Alt+Space, Win+Space
        { true, true, GroupWalkMode.Show, false, false, false, true, false, GroupPickAction.Swallow },      // held since before the walk

        // The walk is over (or never was): only the repeats of a press that the groups took are still theirs.
        { true, false, GroupWalkMode.Show, false, false, false, true, true, GroupPickAction.Swallow },      // held Enter that went back: no paste
        { false, false, GroupWalkMode.Show, false, false, false, true, true, GroupPickAction.Swallow },     // held Space that went back: nothing typed
        { true, false, GroupWalkMode.Show, true, true, true, true, true, GroupPickAction.Swallow },         // … whatever was pressed meanwhile
        { true, false, GroupWalkMode.Show, false, false, false, false, false, GroupPickAction.NotHandled }, // the next Enter pastes
        { false, false, GroupWalkMode.Show, false, false, false, false, false, GroupPickAction.NotHandled }, // the next Space is typed
        { true, false, GroupWalkMode.Show, false, false, false, true, false, GroupPickAction.NotHandled },  // a held Enter of the list's own
        { false, false, GroupWalkMode.Show, false, false, false, true, false, GroupPickAction.NotHandled }, // spaces held into the search box
        { false, false, GroupWalkMode.Pick, false, false, false, false, false, GroupPickAction.NotHandled }, // on the rows the mode means nothing
        { true, false, GroupWalkMode.Pick, false, false, false, false, false, GroupPickAction.NotHandled },
        { true, false, GroupWalkMode.Pick, false, false, false, false, true, GroupPickAction.NotHandled },  // "repeats" without a repeat is not looked at
    };

    /// <summary>
    /// Space and Enter are the groups' keys only while the arrow keys walk the groups column. In a walk that picks they
    /// pick; in a walk that shows they keep the group and go back. In both, Space acts with or without Ctrl and Shift,
    /// Enter only when pressed alone (its chords stay "run" and "paste as plain text"), and neither with Alt or the
    /// Windows key. A key that repeats because it is held down never acts: it is swallowed during a walk, and after a
    /// walk when its first press was the groups' — the held Enter that went back must not paste. Everywhere else both
    /// keys keep their meaning.
    /// </summary>
    /// <param name="enter">Enter (<see langword="true"/>) or Space.</param>
    /// <param name="inGroups">The keys walk the groups column.</param>
    /// <param name="mode">How the walk treats the column.</param>
    /// <param name="ctrl">Ctrl is held.</param>
    /// <param name="shift">Shift is held.</param>
    /// <param name="altOrWin">Alt or the Windows key is held.</param>
    /// <param name="isRepeat">The key repeats because it is held down.</param>
    /// <param name="repeatsGroupKey">The key-down repeats a press that the groups took.</param>
    /// <param name="expected">What the key does.</param>
    [Theory]
    [MemberData(nameof(PickKeyCases))]
    public void PickKey_ActsOnlyWhileTheKeysWalkTheGroups(
        bool enter, bool inGroups, GroupWalkMode mode, bool ctrl, bool shift, bool altOrWin, bool isRepeat, bool repeatsGroupKey,
        GroupPickAction expected)
    {
        Assert.Equal(expected, PanelNavigation.PickKey(enter, inGroups, mode, ctrl, shift, altOrWin, isRepeat, repeatsGroupKey));
    }

    /// <summary>
    /// A whole walk that shows, as the panel runs it: with nothing shown the keys land on the clipboard icon and change
    /// nothing; each Down shows the next group alone; Down on the lowest group goes back to the list with that group
    /// shown. On another walk, Enter goes back from the group the keys are on, the Enter that is still held does not
    /// paste, and the next press of Enter is the list's again.
    /// </summary>
    [Fact]
    public void ShowWalk_GoesBackWithTheGroupFromTheLowestGroupOrFromEnter()
    {
        var shown = GroupSelection.None;
        var entry = PanelNavigation.EnterGroups(Column, shown.Ids);
        Assert.Equal(new GroupsEntry(0, GroupWalkMode.Show), entry);

        // Down, Down, Down: the three groups, each shown alone as the keys land on it.
        int position = entry.Position;
        foreach (long expected in Column)
        {
            var step = PanelNavigation.StepInGroups(position, Column.Length, 1, entry.Mode, isRepeat: false);
            Assert.False(step.LeavesGroups);
            position = step.Position;
            shown = shown.Only(Column, Column[position - 1]);
            Assert.Equal([expected], shown.Ids);
        }

        // Down once more, on the lowest group: back to the list. The group stays shown, the position does not move.
        var last = PanelNavigation.StepInGroups(position, Column.Length, 1, entry.Mode, isRepeat: false);
        Assert.Equal(new GroupsMove(3, true), last);
        Assert.Equal([30L], shown.Ids);

        // A new walk from the list: the keys land on the group shown. Up shows the group above, and Enter goes back with it.
        entry = PanelNavigation.EnterGroups(Column, shown.Ids);
        Assert.Equal(new GroupsEntry(3, GroupWalkMode.Show), entry);
        position = PanelNavigation.StepInGroups(entry.Position, Column.Length, -1, entry.Mode, isRepeat: false).Position;
        shown = shown.Only(Column, Column[position - 1]);
        Assert.Equal(
            GroupPickAction.SelectAndLeave,
            PanelNavigation.PickKey(
                enter: true, inGroups: true, entry.Mode, ctrl: false, shift: false, altOrWin: false, isRepeat: false, repeatsGroupKey: false));
        Assert.Equal([20L], shown.Ids);

        // The walk is over. The Enter that ended it is still down: its repeats do nothing. The next press pastes.
        Assert.Equal(
            GroupPickAction.Swallow,
            PanelNavigation.PickKey(
                enter: true, inGroups: false, GroupWalkMode.Show, ctrl: false, shift: false, altOrWin: false, isRepeat: true, repeatsGroupKey: true));
        Assert.Equal(
            GroupPickAction.NotHandled,
            PanelNavigation.PickKey(
                enter: true, inGroups: false, GroupWalkMode.Show, ctrl: false, shift: false, altOrWin: false, isRepeat: false, repeatsGroupKey: false));
    }

    /// <summary>
    /// A whole walk that picks, as the panel runs it: the keys land on the first of two merged groups and move without
    /// changing what is shown; a pick adds the group they are on, a pick on a shown group takes it out, and the walk goes
    /// on picking when one group or none is left — the mode was decided when the keys walked in. The next walk decides
    /// anew: with one group shown it shows every step.
    /// </summary>
    [Fact]
    public void PickWalk_KeepsTheMergedViewUntilAPickChangesIt()
    {
        var shown = GroupSelection.None.Click(Column, 10, ctrl: true, shift: false).Click(Column, 30, ctrl: true, shift: false);
        var entry = PanelNavigation.EnterGroups(Column, shown.Ids);
        Assert.Equal(new GroupsEntry(1, GroupWalkMode.Pick), entry);

        // Down: onto the group between the two shown. Nothing but the position changed.
        int position = PanelNavigation.MoveInGroups(entry.Position, Column.Length, 1);
        Assert.Equal(2, position);
        Assert.Equal([10L, 30L], shown.Ids);

        // Space there: the group joins the merged view (a Ctrl+click from the keyboard).
        shown = shown.Toggle(Column, Column[position - 1]);
        Assert.Equal([10L, 20L, 30L], shown.Ids);

        // Up and Space: the first group leaves; Down, Down and Space: the last one too. One group is left.
        position = PanelNavigation.MoveInGroups(position, Column.Length, -1);
        shown = shown.Toggle(Column, Column[position - 1]);
        position = PanelNavigation.MoveInGroups(position, Column.Length, 2);
        shown = shown.Toggle(Column, Column[position - 1]);
        Assert.Equal([20L], shown.Ids);
        Assert.Equal(3, position);

        // The walk still picks (its mode is the entry's), so the group the keys are on can be added again at once — and
        // Down on the lowest group, where the keys are, stays in the column.
        Assert.Equal(
            GroupPickAction.Pick,
            PanelNavigation.PickKey(
                enter: false, inGroups: true, entry.Mode, ctrl: false, shift: false, altOrWin: false, isRepeat: false, repeatsGroupKey: false));
        Assert.Equal(new GroupsMove(3, false), PanelNavigation.StepInGroups(position, Column.Length, 1, entry.Mode, isRepeat: false));
        shown = shown.Toggle(Column, Column[position - 1]);
        Assert.Equal([20L, 30L], shown.Ids);

        // Taking both out is the whole history; the keys are still in the column, and a pick shows a group again.
        shown = shown.Toggle(Column, 30).Toggle(Column, 20);
        Assert.Same(GroupSelection.None, shown);
        shown = shown.Toggle(Column, Column[position - 1]);
        Assert.Equal([30L], shown.Ids);

        // A new walk from here: one group shown, so the keys land on it and every step shows its group.
        Assert.Equal(new GroupsEntry(3, GroupWalkMode.Show), PanelNavigation.EnterGroups(Column, shown.Ids));
    }

    /// <summary>
    /// Positions and counts that no longer fit (a group deleted under the keys, a column that emptied) are clamped
    /// instead of trusted, and extreme movements do not overflow.
    /// </summary>
    /// <param name="position">The position before the key.</param>
    /// <param name="groupCount">Groups in the column.</param>
    /// <param name="delta">The key's movement.</param>
    /// <param name="expected">The position after it.</param>
    [Theory]
    [InlineData(99, 3, -1, 2)]
    [InlineData(-4, 3, 1, 1)]
    [InlineData(0, 0, 1, 0)]
    [InlineData(0, 0, -1, 0)]
    [InlineData(2, -1, 1, 0)]
    [InlineData(2, 3, int.MaxValue, 3)]
    [InlineData(2, 3, int.MinValue, 0)]
    public void Groups_ClampWhatNoLongerFits(int position, int groupCount, int delta, int expected)
    {
        Assert.Equal(expected, PanelNavigation.MoveInGroups(position, groupCount, delta));
    }
}

/// <summary>
/// Tests for <see cref="PointerSelectionGate"/>: the mouse selects the row it is over only after the cursor really moved
/// since the keyboard, a reload or a summon set the selection.
/// </summary>
public sealed class PointerSelectionGateTests
{
    /// <summary>The system's drag threshold at 100 %, which the panel uses.</summary>
    private const int Threshold = 4;

    /// <summary>
    /// After the keyboard set the selection, pointer events at the cursor's unchanged spot — or within the threshold of it
    /// — select nothing (a row that scrolled under a mouse lying still, a mouse nudged while typing); past the threshold
    /// on either axis the mouse takes over and keeps the selection wherever it goes, back on the old spot included.
    /// </summary>
    [Fact]
    public void Suspend_IgnoresPointerEventsUntilTheCursorLeavesItsSpot()
    {
        var gate = new PointerSelectionGate();
        gate.Suspend(500, 300, Threshold);
        Assert.False(gate.IsPointerActive);

        Assert.False(gate.Observe(500, 300));
        Assert.False(gate.Observe(504, 300));
        Assert.False(gate.Observe(496, 304));
        Assert.False(gate.Observe(500, 296));
        Assert.False(gate.IsPointerActive);

        Assert.True(gate.Observe(505, 300));
        Assert.True(gate.IsPointerActive);
        Assert.True(gate.Observe(500, 300));
        Assert.True(gate.Observe(-2000, 9000));
    }

    /// <summary>Vertical travel counts like horizontal travel, in both directions.</summary>
    /// <param name="x">The cursor's horizontal position after the move.</param>
    /// <param name="y">Its vertical position.</param>
    /// <param name="moved">Whether that is far enough from (500, 300) to count as moved.</param>
    [Theory]
    [InlineData(500, 305, true)]
    [InlineData(500, 295, true)]
    [InlineData(495, 300, true)]
    [InlineData(503, 303, false)]
    [InlineData(496, 297, false)]
    public void Observe_CountsTravelOnEitherAxis(int x, int y, bool moved)
    {
        var gate = new PointerSelectionGate();
        gate.Suspend(500, 300, Threshold);
        Assert.Equal(moved, gate.Observe(x, y));
    }

    /// <summary>
    /// Every key press or reload hands the selection back: the mouse stops selecting again, and must leave the spot it is
    /// on then — not the one it left earlier.
    /// </summary>
    [Fact]
    public void Suspend_TakesTheSelectionBackEveryTime()
    {
        var gate = new PointerSelectionGate();
        gate.Suspend(100, 100, Threshold);
        Assert.True(gate.Observe(140, 100));

        gate.Suspend(140, 100, Threshold);
        Assert.False(gate.IsPointerActive);
        Assert.False(gate.Observe(140, 100));
        Assert.False(gate.Observe(143, 101));

        // Back near the first spot: far from the new one, so it counts.
        Assert.True(gate.Observe(100, 100));
    }

    /// <summary>
    /// A gate that was never told where the cursor is — a new one, or one suspended while the position could not be read
    /// — takes the first position it sees as the spot to leave: one event is ignored rather than a guess taken for movement.
    /// </summary>
    [Fact]
    public void WithoutAKnownSpot_TheFirstPositionSeenBecomesIt()
    {
        var fresh = new PointerSelectionGate();
        Assert.False(fresh.IsPointerActive);
        Assert.False(fresh.Observe(10, 10));
        Assert.False(fresh.Observe(10, 10));
        Assert.True(fresh.Observe(11, 10)); // a new gate has no threshold yet: any change counts

        var gate = new PointerSelectionGate();
        gate.Suspend(100, 100, Threshold);
        Assert.True(gate.Observe(200, 100));
        gate.Suspend(Threshold);
        Assert.False(gate.IsPointerActive);
        Assert.False(gate.Observe(700, 700));
        Assert.False(gate.Observe(703, 700));
        Assert.True(gate.Observe(706, 700));
    }

    /// <summary>
    /// A turn of the wheel hands the selection to the mouse without any movement; the next key press takes it back.
    /// </summary>
    [Fact]
    public void Activate_HandsTheSelectionToTheMouseWithoutMovement()
    {
        var gate = new PointerSelectionGate();
        gate.Suspend(50, 50, Threshold);
        gate.Activate();
        Assert.True(gate.IsPointerActive);
        Assert.True(gate.Observe(50, 50));

        gate.Suspend(50, 50, Threshold);
        Assert.False(gate.Observe(50, 50));
    }

    /// <summary>
    /// A negative threshold counts as 0 (every change of position is movement, the same position is not), and positions
    /// at the far ends of the coordinate range do not overflow the comparison.
    /// </summary>
    [Fact]
    public void Thresholds_AndExtremeCoordinates()
    {
        var gate = new PointerSelectionGate();
        gate.Suspend(7, 7, -20);
        Assert.False(gate.Observe(7, 7));
        Assert.True(gate.Observe(7, 8));

        gate.Suspend(int.MinValue, int.MaxValue, Threshold);
        Assert.False(gate.Observe(int.MinValue, int.MaxValue));
        Assert.True(gate.Observe(int.MaxValue, int.MaxValue));

        gate.Suspend(0, int.MaxValue, Threshold);
        Assert.True(gate.Observe(0, int.MinValue));
    }

    /// <summary>
    /// <see cref="PointerSelectionGate.HasMoved"/> answers what <see cref="PointerSelectionGate.Observe"/> would, and changes
    /// nothing: a peek's question (CLAUDE.md §2.56) never hands the selection to the mouse, so the selection's own handler,
    /// asking next, still sees the move. Also after the mouse took over, and after a wheel turn.
    /// </summary>
    [Fact]
    public void HasMoved_AnswersLikeObserve_WithoutTakingTheSelection()
    {
        var gate = new PointerSelectionGate();
        gate.Suspend(500, 300, Threshold);
        Assert.False(gate.HasMoved(500, 300));
        Assert.False(gate.HasMoved(504, 296));
        Assert.True(gate.HasMoved(505, 300));
        Assert.True(gate.HasMoved(500, 295));

        // Asked past the threshold, the gate is still closed: Observe at the old spot still says no.
        Assert.False(gate.IsPointerActive);
        Assert.False(gate.Observe(500, 300));

        // Once the mouse owns the selection, every position counts as moved, the old spot included.
        Assert.True(gate.Observe(510, 300));
        Assert.True(gate.HasMoved(500, 300));

        gate.Suspend(500, 300, Threshold);
        Assert.False(gate.HasMoved(500, 300));
        gate.Activate();
        Assert.True(gate.HasMoved(500, 300));
    }

    /// <summary>
    /// Without a known spot (a suspension without a position) nothing counts as moved, and the question does not take the
    /// first position as the spot: only <see cref="PointerSelectionGate.Observe"/> does, so a peek's question cannot
    /// shift where the cursor must go from.
    /// </summary>
    [Fact]
    public void HasMoved_WithoutAKnownSpot_IsNo_AndRecordsNothing()
    {
        var gate = new PointerSelectionGate();
        gate.Suspend(Threshold);
        Assert.False(gate.HasMoved(700, 700));
        Assert.False(gate.HasMoved(9000, -9000));

        // The spot is still the first one Observe sees, not one HasMoved saw.
        Assert.False(gate.Observe(100, 100));
        Assert.False(gate.HasMoved(103, 100));
        Assert.True(gate.HasMoved(105, 100));
    }

    /// <summary>
    /// On a grid of positions around the spot, and at the coordinate range's ends, <see cref="PointerSelectionGate.HasMoved"/>
    /// and a fresh gate's <see cref="PointerSelectionGate.Observe"/> agree.
    /// </summary>
    [Fact]
    public void HasMoved_AgreesWithObserve_EverywhereAroundTheSpot()
    {
        for (int dx = -6; dx <= 6; dx++)
        {
            for (int dy = -6; dy <= 6; dy++)
            {
                var asked = new PointerSelectionGate();
                asked.Suspend(1000, 1000, Threshold);
                var observed = new PointerSelectionGate();
                observed.Suspend(1000, 1000, Threshold);
                Assert.Equal(observed.Observe(1000 + dx, 1000 + dy), asked.HasMoved(1000 + dx, 1000 + dy));
            }
        }

        var extreme = new PointerSelectionGate();
        extreme.Suspend(int.MinValue, int.MaxValue, Threshold);
        Assert.False(extreme.HasMoved(int.MinValue, int.MaxValue));
        Assert.True(extreme.HasMoved(int.MaxValue, int.MinValue));
    }
}

/// <summary>
/// Tests for the remembered tab (<see cref="AppSettings.LastTab"/>): its default, persistence by name, and the lenient
/// reading that keeps a name this version does not know from costing more than the remembered tab.
/// </summary>
public sealed class LastTabSettingsTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// The panel starts in "All" — also with a settings file written before the tab was remembered — and a chosen tab
    /// persists by its name, without the derived filter value reaching the file.
    /// </summary>
    [Fact]
    public void LastTab_DefaultsToAll_AndPersistsByName()
    {
        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"MaxItems\": 50 }");
        var store = new SettingsStore(path);
        Assert.Equal(AppSettings.DefaultTab, store.Load().LastTab);
        Assert.Equal("All", AppSettings.DefaultTab);
        Assert.Equal(ClipFilter.All, store.Current.LastTabFilter);
        Assert.Equal(ClipFilter.All, new AppSettings().LastTabFilter);

        store.Update(s => s with { LastTab = ClipFilter.ClaudeCode.ToString() });

        var reloaded = new SettingsStore(path).Load();
        Assert.Equal("ClaudeCode", reloaded.LastTab);
        Assert.Equal(ClipFilter.ClaudeCode, reloaded.LastTabFilter);
        var json = File.ReadAllText(path);
        Assert.Contains("\"LastTab\": \"ClaudeCode\"", json);
        Assert.DoesNotContain("LastTabFilter", json);
    }

    /// <summary>
    /// A tab name is read ignoring case and surrounding spaces; anything else — blank, unknown, a number, a list of
    /// names — is "All", never an exception and never some other tab.
    /// </summary>
    /// <param name="name">The stored text.</param>
    /// <param name="expected">The tab it stands for.</param>
    [Theory]
    [InlineData("All", ClipFilter.All)]
    [InlineData("Pinned", ClipFilter.Pinned)]
    [InlineData("pinned", ClipFilter.Pinned)]
    [InlineData("  Files ", ClipFilter.Files)]
    [InlineData("CLAUDECODE", ClipFilter.ClaudeCode)]
    [InlineData("PowerShell", ClipFilter.PowerShell)]
    [InlineData("Everything", ClipFilter.Everything)]
    [InlineData(null, ClipFilter.All)]
    [InlineData("", ClipFilter.All)]
    [InlineData("   ", ClipFilter.All)]
    [InlineData("Pwsh", ClipFilter.All)]          // the tab's label, not its filter's name
    [InlineData("Screenshots", ClipFilter.All)]
    [InlineData("3", ClipFilter.All)]             // Enum.TryParse would say Images
    [InlineData("99", ClipFilter.All)]
    [InlineData("-1", ClipFilter.All)]
    [InlineData("Pinned, Text", ClipFilter.All)]  // Enum.TryParse would combine them into Images
    public void ParseTab_ReadsNamesLeniently(string? name, ClipFilter expected)
    {
        Assert.Equal(expected, AppSettings.ParseTab(name));
    }

    /// <summary>Every tab's filter comes back from its own name, so no tab can be chosen that the next start forgets.</summary>
    [Fact]
    public void ParseTab_RoundTripsEveryFilter()
    {
        foreach (var filter in Enum.GetValues<ClipFilter>())
        {
            Assert.Equal(filter, AppSettings.ParseTab(filter.ToString()));
            Assert.Equal(filter, new AppSettings { LastTab = filter.ToString() }.Normalize().LastTabFilter);
        }
    }

    /// <summary>
    /// Loading and saving leave a canonical name in the file: another spelling is corrected, and a name no tab answers to
    /// (a typo, a tab of a newer version) or a JSON null becomes "All" — without setting the file aside as corrupt, which
    /// is what an enum member written by name would cost.
    /// </summary>
    [Fact]
    public void Normalize_KeepsACanonicalName_AndUnknownNamesAreHarmless()
    {
        Assert.Equal("Run", new AppSettings { LastTab = " run " }.Normalize().LastTab);
        Assert.Equal("All", new AppSettings { LastTab = "TabOfTheFuture" }.Normalize().LastTab);
        Assert.Equal("All", new AppSettings { LastTab = null! }.Normalize().LastTab);

        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"LastTab\": \"TabOfTheFuture\", \"MaxItems\": 77 }");
        var loaded = new SettingsStore(path).Load();
        Assert.Equal("All", loaded.LastTab);
        Assert.Equal(77, loaded.MaxItems); // the rest of the file was read
        Assert.Empty(Directory.GetFiles(temp.Path, "settings.json.corrupt-*"));

        File.WriteAllText(path, "{ \"LastTab\": null, \"MaxItems\": 78 }");
        loaded = new SettingsStore(path).Load();
        Assert.Equal(ClipFilter.All, loaded.LastTabFilter);
        Assert.Equal(78, loaded.MaxItems);
    }
}

/// <summary>
/// Tests for Settings › Panel › Always open in All (<see cref="AppSettings.AlwaysOpenInAll"/>, CLAUDE.md §2.70): off by
/// default, also for a settings file written before it existed; its round trip; and the tab the panel remembers once it
/// closed (<see cref="PanelNavigation.TabAfterClose"/>), which must always be a tab the next summon can open in.
/// </summary>
public sealed class AlwaysOpenInAllTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Every tab's filter: the tabs the panel can have been in when it closed.</summary>
    public static TheoryData<ClipFilter> EveryTab
    {
        get
        {
            var data = new TheoryData<ClipFilter>();
            foreach (var filter in Enum.GetValues<ClipFilter>())
            {
                data.Add(filter);
            }

            return data;
        }
    }

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// Off by default — a new install, and a settings file written before the setting existed, keep remembering the tab
    /// the user chose — and once switched on it persists by its name. Switching it on does not touch the remembered tab:
    /// the panel sends that back to All when it closes.
    /// </summary>
    [Fact]
    public void AlwaysOpenInAll_IsOffByDefault_AndPersists()
    {
        Assert.False(new AppSettings().AlwaysOpenInAll);

        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"LastTab\": \"ClaudeCode\", \"MaxItems\": 50 }");
        var store = new SettingsStore(path);
        var loaded = store.Load();
        Assert.False(loaded.AlwaysOpenInAll);
        Assert.Equal(ClipFilter.ClaudeCode, loaded.LastTabFilter);

        store.Update(s => s with { AlwaysOpenInAll = true });
        Assert.Contains("\"AlwaysOpenInAll\": true", File.ReadAllText(path));

        var reloaded = new SettingsStore(path).Load();
        Assert.True(reloaded.AlwaysOpenInAll);
        Assert.True(reloaded.Normalize().AlwaysOpenInAll);
        Assert.Equal(ClipFilter.ClaudeCode, reloaded.LastTabFilter);
    }

    /// <summary>
    /// Once the panel closed, it remembers All while the setting is on — whatever tab it was in — and the tab it
    /// remembered while the setting is off.
    /// </summary>
    /// <param name="remembered">The tab the panel was in when it closed.</param>
    [Theory]
    [MemberData(nameof(EveryTab))]
    public void TabAfterClose_IsAllOnlyWhileTheSettingIsOn(ClipFilter remembered)
    {
        Assert.Equal(ClipFilter.All, PanelNavigation.TabAfterClose(remembered, alwaysOpenInAll: true));
        Assert.Equal(remembered, PanelNavigation.TabAfterClose(remembered, alwaysOpenInAll: false));
    }

    /// <summary>
    /// The tab the setting sends the panel back to always shows: All can be hidden neither from its menu nor by a
    /// hand-edited settings file, so the next summon opens in it instead of falling back to another tab.
    /// </summary>
    [Fact]
    public void TheTabItGoesBackTo_AlwaysShows()
    {
        string all = PanelNavigation.TabAfterClose(ClipFilter.Text, alwaysOpenInAll: true).ToString();
        Assert.False(TabArrangement.CanHide(all));
        Assert.DoesNotContain(all, new AppSettings { HiddenTabs = [all, "Text"] }.Normalize().HiddenTabs);
    }
}
