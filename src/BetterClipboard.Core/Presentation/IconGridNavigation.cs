namespace BetterClipboard.Core.Presentation;

/// <summary>
/// Where Up and Down move the keyboard in the group icon picker (CLAUDE.md §2.81): grids of icons in rows of the same
/// width, one under another (the sections, or one grid of search results). A row's neighbor is the row under or over it,
/// across the grids, in the same column, or the row's last icon when that row is shorter.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not WinUI's own arrow-key navigation:</b> it only considers elements in view. Measured live in the picker: Up from
/// the first row of a section whose rows above were scrolled out of view went straight to the search box, past four
/// sections' rows. Down happened to work, because the row under the focused one is usually in view. This arithmetic does
/// not depend on what is in view; the picker scrolls the icon it moves to into view itself.
/// </para>
/// <para>
/// Empty grids are passed over. Up from the first row of the first grid leaves the grids (<see cref="IconGridMoveKind.Above"/>:
/// the picker's search box); Down from the last row of the last grid stays (<see cref="IconGridMoveKind.Stay"/>).
/// </para>
/// </remarks>
public static class IconGridNavigation
{
    /// <summary>The move of Up or Down from an icon.</summary>
    /// <param name="gridSizes">How many icons each grid holds, top to bottom.</param>
    /// <param name="columns">Icons per row (every grid's rows are this wide, its last row maybe shorter).</param>
    /// <param name="grid">The grid of the icon the keyboard is on.</param>
    /// <param name="index">The icon's index in its grid.</param>
    /// <param name="down"><see langword="true"/> for Down, <see langword="false"/> for Up.</param>
    /// <returns>The icon to move to, or that the move leaves the grids upward, or stays.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gridSizes"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="columns"/> is less than 1, a grid size is negative, <paramref name="grid"/> names no grid, or
    /// <paramref name="index"/> names no icon of it.
    /// </exception>
    public static IconGridMove Step(IReadOnlyList<int> gridSizes, int columns, int grid, int index, bool down)
    {
        ArgumentNullException.ThrowIfNull(gridSizes);
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        foreach (int size in gridSizes)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(size, nameof(gridSizes));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(grid);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(grid, gridSizes.Count);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, gridSizes[grid]);

        int row = index / columns;
        int column = index % columns;
        if (down)
        {
            // The next row of the same grid, or the first row of the next grid that has icons.
            int nextRowStart = (row + 1) * columns;
            if (nextRowStart < gridSizes[grid])
            {
                return IconGridMove.To(grid, Math.Min(nextRowStart + column, gridSizes[grid] - 1));
            }

            for (int next = grid + 1; next < gridSizes.Count; next++)
            {
                if (gridSizes[next] > 0)
                {
                    return IconGridMove.To(next, Math.Min(column, gridSizes[next] - 1));
                }
            }

            return IconGridMove.Stay;
        }

        // Up: the row over it in the same grid (always full), or the last row of the previous grid that has icons.
        if (row > 0)
        {
            return IconGridMove.To(grid, ((row - 1) * columns) + column);
        }

        for (int previous = grid - 1; previous >= 0; previous--)
        {
            int size = gridSizes[previous];
            if (size > 0)
            {
                int lastRowStart = (size - 1) / columns * columns;
                return IconGridMove.To(previous, Math.Min(lastRowStart + column, size - 1));
            }
        }

        return IconGridMove.Above;
    }
}

/// <summary>What a move of <see cref="IconGridNavigation.Step"/> does.</summary>
public enum IconGridMoveKind
{
    /// <summary>The keyboard moves to another icon (<see cref="IconGridMove.Grid"/>, <see cref="IconGridMove.Index"/>).</summary>
    To,

    /// <summary>Up from the first row of the first grid: the keyboard leaves the icons for what is over them.</summary>
    Above,

    /// <summary>Down from the last row of the last grid: nothing is under it, the keyboard stays.</summary>
    Stay,
}

/// <summary>A move of the keyboard among the picker's icons.</summary>
/// <param name="Kind">What the move does.</param>
/// <param name="Grid">The grid of the icon moved to (for <see cref="IconGridMoveKind.To"/>; otherwise -1).</param>
/// <param name="Index">The index in that grid of the icon moved to (for <see cref="IconGridMoveKind.To"/>; otherwise -1).</param>
public readonly record struct IconGridMove(IconGridMoveKind Kind, int Grid, int Index)
{
    /// <summary>Leaving the icons upward.</summary>
    public static IconGridMove Above => new(IconGridMoveKind.Above, -1, -1);

    /// <summary>Staying where the keyboard is.</summary>
    public static IconGridMove Stay => new(IconGridMoveKind.Stay, -1, -1);

    /// <summary>Moving to an icon.</summary>
    /// <param name="grid">Its grid.</param>
    /// <param name="index">Its index in that grid.</param>
    /// <returns>The move.</returns>
    public static IconGridMove To(int grid, int index) => new(IconGridMoveKind.To, grid, index);
}
