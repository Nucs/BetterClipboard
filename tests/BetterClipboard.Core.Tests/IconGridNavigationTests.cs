using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for <see cref="IconGridNavigation"/>, Up and Down in the group icon picker (CLAUDE.md §2.81): the same column a row
/// over or under, a shorter row's last icon, across sections, past empty grids, and out at the top; and the whole walk over
/// the catalog's real sections, the walk WinUI's own navigation cut short live.
/// </summary>
public sealed class IconGridNavigationTests
{
    /// <summary>
    /// The cases of <see cref="Step_MovesByRowsAndColumns"/>: the grids' sizes (comma-separated), the grid and index of the
    /// icon the keyboard is on, Down or Up, and where it goes ("grid:index", "above" or "stay"). Kept here, not in
    /// <c>InlineData</c> rows, so each case can say what it shows (CLAUDE.md §4).
    /// </summary>
    public static TheoryData<string, int, int, bool, string> StepCases => new()
    {
        { "25,16", 0, 2, true, "0:11" },   // the next row, same column
        { "25,16", 0, 16, true, "0:24" },  // into a shorter last row: its last icon
        { "25,16", 0, 20, true, "1:2" },   // from the last row into the next grid, same column
        { "25,3", 0, 24, true, "1:2" },    // into a short first row: its last icon
        { "25,16", 1, 15, true, "stay" },  // the last row of the last grid
        { "25,16", 0, 11, false, "0:2" },  // the row over it
        { "25,16", 1, 2, false, "0:20" },  // into the previous grid's last row, same column
        { "25,16", 1, 8, false, "0:24" },  // that row is shorter: its last icon
        { "25,16", 0, 4, false, "above" }, // the first row of the first grid: out to the search box
        { "5,0,5", 0, 1, true, "2:1" },    // an empty grid is passed over, going down
        { "5,0,5", 2, 1, false, "0:1" },   // and going up
        { "0,5", 1, 3, false, "above" },   // only empty grids above: out to the search box
        { "1", 0, 0, true, "stay" },       // one icon: nowhere to go
        { "1", 0, 0, false, "above" },     // one icon: Up leaves for the search box
    };

    /// <summary>Up and Down from one icon of grids sized like a small picker (nine to a row).</summary>
    /// <param name="sizes">The grids' sizes, comma-separated.</param>
    /// <param name="grid">The grid of the icon the keyboard is on.</param>
    /// <param name="index">Its index in that grid.</param>
    /// <param name="down">Down, or Up.</param>
    /// <param name="expected">"grid:index", "above" or "stay".</param>
    [Theory]
    [MemberData(nameof(StepCases))]
    public void Step_MovesByRowsAndColumns(string sizes, int grid, int index, bool down, string expected)
    {
        int[] gridSizes = sizes.Split(',').Select(int.Parse).ToArray();
        var move = IconGridNavigation.Step(gridSizes, 9, grid, index, down);
        string actual = move.Kind switch
        {
            IconGridMoveKind.To => $"{move.Grid}:{move.Index}",
            IconGridMoveKind.Above => "above",
            _ => "stay",
        };
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// The catalog's sections walked from the first icon: Down visits every row of every section once (the picker's 24
    /// rows), then stays; Up walks back through the same rows to the first icon, then leaves for the search box. Live, WinUI's
    /// own Up went from the first row of "Work &amp; study" straight to the search box.
    /// </summary>
    [Fact]
    public void CatalogSections_WalkDownAndBackUp()
    {
        int[] sizes = GroupIconCatalog.Sections.Select(section => GroupIconCatalog.All.Count(icon => icon.Section == section)).ToArray();
        int rows = sizes.Sum(size => (size + 8) / 9);
        Assert.Equal(24, rows);

        var path = new List<(int Grid, int Index)> { (0, 0) };
        while (true)
        {
            var (grid, index) = path[^1];
            var move = IconGridNavigation.Step(sizes, 9, grid, index, down: true);
            if (move.Kind == IconGridMoveKind.Stay)
            {
                break;
            }

            Assert.Equal(IconGridMoveKind.To, move.Kind);
            Assert.Equal(0, move.Index % 9); // the first column all the way down
            path.Add((move.Grid, move.Index));
        }

        Assert.Equal(rows, path.Count);
        for (int step = path.Count - 1; step > 0; step--)
        {
            var move = IconGridNavigation.Step(sizes, 9, path[step].Grid, path[step].Index, down: false);
            Assert.Equal(IconGridMove.To(path[step - 1].Grid, path[step - 1].Index), move);
        }

        Assert.Equal(IconGridMove.Above, IconGridNavigation.Step(sizes, 9, 0, 0, down: false));
    }

    /// <summary>
    /// Down then Up from any icon of grids of every size from 0 to 20 comes back to the same row, and to the same icon unless
    /// Down clamped to a shorter row.
    /// </summary>
    [Fact]
    public void DownThenUp_ComesBackToTheSameRow()
    {
        var random = new Random(7);
        for (int round = 0; round < 2000; round++)
        {
            int[] sizes = Enumerable.Range(0, random.Next(1, 6)).Select(_ => random.Next(0, 21)).ToArray();
            if (sizes.All(size => size == 0))
            {
                continue;
            }

            int grid = Array.FindIndex(sizes, size => size > 0);
            int index = random.Next(sizes[grid]);
            var down = IconGridNavigation.Step(sizes, 4, grid, index, down: true);
            if (down.Kind != IconGridMoveKind.To)
            {
                continue;
            }

            var back = IconGridNavigation.Step(sizes, 4, down.Grid, down.Index, down: false);
            Assert.Equal(IconGridMoveKind.To, back.Kind);
            Assert.Equal(grid, back.Grid);
            Assert.Equal(index / 4, back.Index / 4);
            if (down.Index % 4 == index % 4)
            {
                Assert.Equal(index, back.Index);
            }
        }
    }

    /// <summary>Arguments that name no icon are refused.</summary>
    [Fact]
    public void Step_RefusesWhatNamesNoIcon()
    {
        Assert.Throws<ArgumentNullException>(() => IconGridNavigation.Step(null!, 9, 0, 0, down: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => IconGridNavigation.Step([5], 0, 0, 0, down: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => IconGridNavigation.Step([5, -1], 9, 0, 0, down: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => IconGridNavigation.Step([5], 9, 1, 0, down: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => IconGridNavigation.Step([5], 9, -1, 0, down: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => IconGridNavigation.Step([5], 9, 0, 5, down: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => IconGridNavigation.Step([0, 5], 9, 0, 0, down: true));
    }
}
