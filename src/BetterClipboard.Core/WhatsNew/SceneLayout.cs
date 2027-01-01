namespace BetterClipboard.Core.WhatsNew;

/// <summary>Where the pictures of a <see cref="LooksScene"/> stand in a box.</summary>
/// <param name="Left">Their left edge in the box.</param>
/// <param name="Top">Their top edge in the box; they may reach beyond its lower edge, which cuts them off.</param>
/// <param name="Scale">Their size as drawn, a multiple of their own.</param>
/// <param name="Visible">How much of their height the box shows, in the pictures' own pixels.</param>
/// <param name="IsSmall">Whether the box is a close-up (<see cref="SceneMotion.IsCloseUp"/>): no names, and only one part of the picture.</param>
/// <param name="NamesWidth">The room for the looks' names left of the pictures; 0 where they do not stand there.</param>
public readonly record struct LooksPlace(double Left, double Top, double Scale, double Visible, bool IsSmall, double NamesWidth)
{
    /// <summary>Whether the looks' names stand beside the pictures, so that the line under the box need not name them.</summary>
    public bool NamesBesidePicture => NamesWidth > 0;
}

/// <summary>Where the picture of a <see cref="WindowScene"/> stands in a box that is no close-up.</summary>
/// <param name="Left">Its left edge in the box.</param>
/// <param name="Top">Its top edge when the scene begins.</param>
/// <param name="Scale">Its size as drawn, a multiple of its own.</param>
/// <param name="Roll">How far it rolls up while the scene shows, in the box's pixels; 0 when all of it fits.</param>
public readonly record struct WindowPlace(double Left, double Top, double Scale, double Roll);

/// <summary>Where the cells of a <see cref="GridScene"/> stand in a box.</summary>
/// <param name="Left">The left edge of all of them together.</param>
/// <param name="Top">The top edge of all of them together.</param>
/// <param name="Scale">Their size as drawn, a multiple of their own.</param>
/// <param name="IsSmall">Whether the box is a close-up: the cells stand still, all at once.</param>
public readonly record struct GridPlace(double Left, double Top, double Scale, bool IsSmall);

/// <summary>
/// Where the pictures of the scenes that have no camera of their own stand in a box of any size, and what they do at a moment
/// (CLAUDE.md §2.96): the looks of a window, one window's picture, cards side by side. A clip's camera is
/// <see cref="SceneMotion.Look(ClipScene, double, double, double)"/>.
/// </summary>
/// <remarks>
/// Pure, as <see cref="SceneMotion"/>: the numbers are the mockup's the owner approved on 2026-12-29. No picture is drawn larger
/// than it is, except where its scene allows it (<see cref="WindowScene.Largest"/>).
/// </remarks>
public static class SceneLayout
{
    /// <summary>The room over a cell of a grid for its name, in the cells' pixels.</summary>
    public const double CellNameHeight = 24;

    /// <summary>The gap between two cells of a grid, in the cells' pixels.</summary>
    public const double CellGap = 22;

    /// <summary>How much closer two rows of cells stand than two columns: the name of the lower one is air already.</summary>
    private const double CloserRows = 6;

    /// <summary>The left edge of the looks' names in the box: clear of the ‹ button, which lies on the picture's left edge.</summary>
    public const double NamesLeft = 58;

    /// <summary>The gap between the names and the pictures.</summary>
    private const double NamesGap = 24;

    /// <summary>
    /// The narrowest column for the names. In less a long word parts in the middle ("содержимым" in Russian), so there the look's
    /// name is the line under the box.
    /// </summary>
    private const double NarrowestNames = 150;

    /// <summary>The room right of the pictures while the names stand left of them.</summary>
    private const double RightOfLooks = 44;

    /// <summary>When a picture too tall for its box begins to roll, in milliseconds: long enough to see where it starts.</summary>
    private const double RollFrom = 1500;

    /// <summary>How long it rolls, in milliseconds.</summary>
    private const double RollTime = 2600;

    /// <summary>
    /// How much smaller than its box asks for, or than it is, a window may be drawn to show all of it: beyond that its words get too
    /// small to read beside the pictures around it, and it rolls instead.
    /// </summary>
    private const double SmallestWhole = 0.8;

    /// <summary>How long a second picture takes to fade over the first (<see cref="WindowScene.Then"/>), in milliseconds.</summary>
    private const double ThenFade = 300;

    /// <summary>Places the pictures of a scene of looks.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="pictureWidth">Its pictures' width.</param>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    /// <returns>The place; a box or picture without a size gives scale 1 at the corner.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> is <see langword="null"/>.</exception>
    public static LooksPlace Looks(LooksScene scene, double pictureWidth, double boxWidth, double boxHeight)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (pictureWidth <= 0 || boxWidth <= 0 || boxHeight <= 0)
        {
            return new LooksPlace(0, 0, 1, Math.Max(0, boxHeight), true, 0);
        }

        if (SceneMotion.IsCloseUp(boxWidth, boxHeight))
        {
            // A tile shows the upper left of the window nearly at its size: words can be read there, a whole window cannot.
            double close = Math.Clamp(boxWidth / 390, 0.62, 1);
            return new LooksPlace(14, 12, close, (boxHeight - 12) / close, true, 0);
        }

        double scale = Math.Min(1, (boxWidth - 28) / pictureWidth);
        double width = pictureWidth * scale;
        double top = Math.Clamp(boxHeight * 0.07, 14, 30);

        // Names beside the pictures need room for whole words and more than one look; else the look's name is the line under the box.
        double beside = boxWidth - width - RightOfLooks;
        double room = beside - NamesLeft - NamesGap;
        bool names = scene.Looks.Count > 1 && room >= NarrowestNames && boxWidth / boxHeight > 1.45;
        return new LooksPlace(names ? beside : (boxWidth - width) / 2, top, scale, (boxHeight - top) / scale, false, names ? room : 0);
    }

    /// <summary>
    /// How far the pictures of a scene of looks are rolled up at a moment, in their own pixels: a look whose lower part matters
    /// (<see cref="SceneLook.Top"/>) rolls there as it comes, and one with a mouse on it (<see cref="SceneLook.Pointer"/>) at least as far
    /// as it takes to have the mouse in sight; neither further than its end.
    /// </summary>
    /// <remarks>
    /// The mouse is what such a look is about: until 2026-12-30 a window narrower than some 1,230 DIPs cut the panel off above it, and the
    /// card that shows its details "only under the mouse" stood there without one. In a close-up the clip's author decides
    /// (<see cref="LooksScene.CloseUpTop"/>).
    /// </remarks>
    /// <param name="scene">The scene.</param>
    /// <param name="place">Its place in the box.</param>
    /// <param name="heights">The heights of its pictures, one per look.</param>
    /// <param name="time">The moment.</param>
    /// <returns>The distance, 0 or more.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> or <paramref name="heights"/> is <see langword="null"/>.</exception>
    public static double LooksRollAt(LooksScene scene, LooksPlace place, IReadOnlyList<double> heights, double time)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(heights);
        if (place.IsSmall)
        {
            return scene.CloseUpTop;
        }

        int look = SceneMotion.LookAt(scene, time);
        double Of(int index)
        {
            var own = scene.Looks[index];
            double wanted = own.Pointer is { } mouse ? Math.Max(own.Top, mouse[1] + SceneMotion.RoomBelow - place.Visible) : own.Top;
            return Math.Clamp(wanted, 0, Math.Max(0, heights[index] - place.Visible));
        }

        double before = look > 0 ? Of(look - 1) : 0;
        double since = time - (look * LooksScene.EachLook);
        return before + ((Of(look) - before) * SceneMotion.Ease(SceneMotion.Progress(since, 0, 500)));
    }

    /// <summary>
    /// How opaque one look is at a moment. The look before stays whole under the one that fades in, so the window never turns
    /// see-through between two of them.
    /// </summary>
    /// <param name="scene">The scene.</param>
    /// <param name="index">Which look.</param>
    /// <param name="time">The moment.</param>
    /// <returns>0 to 1. A later look lies over an earlier one.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> is <see langword="null"/>.</exception>
    public static double LookOpacityAt(LooksScene scene, int index, double time)
    {
        ArgumentNullException.ThrowIfNull(scene);
        int look = SceneMotion.LookAt(scene, time);
        double since = time - (look * LooksScene.EachLook);
        return index == look ? (look == 0 ? 1 : SceneMotion.Progress(since, 0, LooksScene.LookFade))
            : index == look - 1 && since < LooksScene.LookFade ? 1
            : 0;
    }

    /// <summary>How opaque the mouse pointer of a look is at a moment: it comes a little after the look itself.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="index">Which look.</param>
    /// <param name="time">The moment.</param>
    /// <returns>0 to 1.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> is <see langword="null"/>.</exception>
    public static double LookPointerOpacityAt(LooksScene scene, int index, double time)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return SceneMotion.LookAt(scene, time) == index
            ? SceneMotion.Progress(time - (index * LooksScene.EachLook), 100, 200)
            : 0;
    }

    /// <summary>Places the picture of a window in a box that is no close-up.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="pictureWidth">The picture's width.</param>
    /// <param name="pictureHeight">The picture's height; with a second picture, the taller of both.</param>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    /// <returns>The place; a box or picture without a size gives scale 1 at the corner.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> is <see langword="null"/>.</exception>
    public static WindowPlace Window(WindowScene scene, double pictureWidth, double pictureHeight, double boxWidth, double boxHeight)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (pictureWidth <= 0 || pictureHeight <= 0 || boxWidth <= 0 || boxHeight <= 0)
        {
            return new WindowPlace(0, 0, 1, 0);
        }

        double scale = Math.Min(scene.Largest, (boxWidth - 44) / pictureWidth);

        // A dialog a little taller than its box is drawn a little smaller: seen whole it says more than cut off at an edge. A small one
        // that is enlarged gives up all of that first: a notification at 1.35 times its size rolled through a tile it fits into.
        double whole = Math.Max(0, boxHeight - 40) / pictureHeight;
        if (whole < scale && whole >= SmallestWhole * Math.Min(scale, 1))
        {
            scale = whole;
        }

        double height = pictureHeight * scale;

        // Whole and in the middle where it fits with some air (a hundredth of a pixel over is rounding, not height); else from its
        // top on, and rolling.
        bool fits = height <= boxHeight - 39.99;
        double top = fits ? (boxHeight - height) / 2 : 22;

        // Never more than three quarters of the box: a very tall window would race by, and what matters stands at its top.
        double roll = fits ? 0 : Math.Min(height + top + 22 - boxHeight, boxHeight * 0.75);
        return new WindowPlace((boxWidth - (pictureWidth * scale)) / 2, top, scale, roll);
    }

    /// <summary>Where the top edge of a window's picture is at a moment, in the box's pixels.</summary>
    /// <param name="place">Its place.</param>
    /// <param name="time">The moment.</param>
    /// <returns>The edge; negative once the picture has rolled past the box's.</returns>
    public static double WindowTopAt(WindowPlace place, double time) =>
        place.Top - (place.Roll * SceneMotion.Ease(SceneMotion.Progress(time, RollFrom, RollTime)));

    /// <summary>How opaque the second picture of a window is at a moment.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="time">The moment.</param>
    /// <returns>0 to 1; 0 for a scene without one.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> is <see langword="null"/>.</exception>
    public static double ThenOpacityAt(WindowScene scene, double time)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return scene.Then is null ? 0 : SceneMotion.Progress(time, scene.ThenFrom, ThenFade);
    }

    /// <summary>Places the cells of a grid, two in a row, as one group in the middle of the box.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    /// <returns>The place; a box without a size gives scale 1 at the corner.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> is <see langword="null"/>.</exception>
    public static GridPlace Grid(GridScene scene, double boxWidth, double boxHeight)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (boxWidth <= 0 || boxHeight <= 0)
        {
            return new GridPlace(0, 0, 1, true);
        }

        int rows = (scene.Cells.Count + 1) / 2;
        double width = (scene.CellSize[0] * 2) + CellGap;
        double height = ((scene.CellSize[1] + CellNameHeight) * rows) + ((CellGap - CloserRows) * (rows - 1));
        double scale = Math.Max(0.05, Math.Min(1, Math.Min((boxWidth - 40) / width, (boxHeight - 36) / height)));
        return new GridPlace((boxWidth - (width * scale)) / 2, (boxHeight - (height * scale)) / 2, scale, SceneMotion.IsCloseUp(boxWidth, boxHeight));
    }

    /// <summary>Where one cell stands in its grid, its name on top, in the cells' pixels.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="index">Which cell.</param>
    /// <returns>The corner of the cell's name; its picture begins <see cref="CellNameHeight"/> below.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> is <see langword="null"/>.</exception>
    public static (double Left, double Top) Cell(GridScene scene, int index)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return (index % 2 * (scene.CellSize[0] + CellGap), index / 2 * (scene.CellSize[1] + CellNameHeight + CellGap - CloserRows));
    }

    /// <summary>How far a cell has come at a moment: they appear one after the other, so the eye goes over all of them.</summary>
    /// <param name="place">The grid's place.</param>
    /// <param name="index">Which cell.</param>
    /// <param name="time">The moment.</param>
    /// <returns>Its opacity, and how far below its place it still is, in the cells' pixels.</returns>
    public static (double Opacity, double Below) CellAt(GridPlace place, int index, double time)
    {
        if (place.IsSmall)
        {
            return (1, 0);
        }

        double come = SceneMotion.Progress(time, index * 220, 320);
        return (0.15 + (0.85 * come), (1 - SceneMotion.Ease(come)) * 12);
    }

    /// <summary>The size of a sign's innermost circle for a box; the outer two are 1.55 and 2.1 times as wide, the glyph half as high.</summary>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    /// <returns>The circle's diameter, 0 or more.</returns>
    public static double SignCircle(double boxWidth, double boxHeight) => Math.Max(0, Math.Min(boxWidth, boxHeight) * 0.5);

    /// <summary>How large a sign's glyph is drawn at a moment: it breathes, so a feature without a picture is not a still among moving ones.</summary>
    /// <param name="time">The moment.</param>
    /// <returns>A multiple of its size, 0.96 to 1.04.</returns>
    public static double SignScaleAt(double time) => 1 + (0.04 * Math.Sin(time / 700));
}
