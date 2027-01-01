namespace BetterClipboard.Core.WhatsNew;

/// <summary>
/// Which of the screen's pixels a picture covers that lies on a scene's surface among others, and which part of its file falls on each
/// (CLAUDE.md §2.96): what <see cref="PictureSampler"/> makes it from, and where it is drawn.
/// </summary>
/// <remarks>
/// <b>Why a patch is not scaled by itself.</b> A patch (a card that is chosen now, the notes unfolded in a tip) lies where it was cut out.
/// At 61 % of its size, or on a screen at 150 %, that place is between two of the screen's pixels, and Windows mixes every pixel of the
/// patch from its neighbors: until 2026-12-30 its letters were blurred beside the sharp ones around it. Moved to the nearest whole pixel
/// they would be sharp, but every line that goes on from the ground into the patch would have a step. So each picture is made for the
/// very pixels it falls on, as if the whole surface were one picture scaled once: where a patch is like its ground, the two come out the
/// same.
/// </remarks>
/// <param name="Left">The first column of the screen's pixels it covers, counted from the surface's left edge.</param>
/// <param name="Top">The first row, counted from the surface's upper edge.</param>
/// <param name="Width">How many columns it covers. One that is covered in part counts whole, so no gap shows at an edge.</param>
/// <param name="Height">How many rows, counted the same way.</param>
/// <param name="FromX">Where the first column begins, in the file's pixels: up to a column before the picture, then less than 0.</param>
/// <param name="FromY">Where the first row begins, in the file's pixels.</param>
/// <param name="StepX">How many of the file's pixels one column takes: more than 1.</param>
/// <param name="StepY">How many one row takes: more than 1.</param>
public readonly record struct PixelPlace(int Left, int Top, int Width, int Height, double FromX, double FromY, double StepX, double StepY);
