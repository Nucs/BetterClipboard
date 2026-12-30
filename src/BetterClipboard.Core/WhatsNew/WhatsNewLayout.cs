namespace BetterClipboard.Core.WhatsNew;

/// <summary>Where a tile stands in the grid of tiles.</summary>
/// <param name="Row">Its first row.</param>
/// <param name="Column">Its first column.</param>
/// <param name="Rows">How many rows it takes.</param>
/// <param name="Columns">How many columns it takes.</param>
/// <param name="Shape">How its picture and its words stand to each other.</param>
public readonly record struct TilePlace(int Row, int Column, int Rows, int Columns, TileShape Shape);

/// <summary>How a tile is laid out.</summary>
public enum TileShape
{
    /// <summary>The main feature: a large picture with ‹ and ›, a large title under it.</summary>
    Big,

    /// <summary>A small picture over a title and a line.</summary>
    Small,

    /// <summary>A small picture beside the words: a tile that takes the room of two small ones.</summary>
    Wide,
}

/// <summary>
/// The sizes of the What's new window's parts for the width it has (CLAUDE.md §2.96), in DIPs. At the width it opens with
/// (<see cref="OpenWidth"/>) they are the design the owner approved on 2026-12-29: the big tile first, stories with a picture of
/// 800 × 440 beside their words.
/// </summary>
/// <remarks>
/// A small laptop's screen is narrower than the window wants to be, and a window can be dragged to any size: first the pictures
/// shrink, then the list of versions keeps only its numbers, then words go under their pictures and the small tiles under the big
/// one. Nothing scrolls sideways at any width.
/// </remarks>
public sealed record WhatsNewLayout
{
    /// <summary>The width the window opens with: 40 % more than the first mockup's, for larger pictures (the owner's words).</summary>
    public const double OpenWidth = 1400;

    /// <summary>
    /// The width of its content then, which is what everything here is laid out for: Windows keeps eight pixels at each side for the edge
    /// one pulls a window by, and nobody sees them. On a screen with another scaling it is one or two more.
    /// </summary>
    public const double OpenContentWidth = 1384;

    /// <summary>The height it opens with.</summary>
    public const double OpenHeight = 780;

    /// <summary>The width below which the list of versions shows only their numbers.</summary>
    public const double FullRailFrom = 1000;

    /// <summary>The gap between tiles.</summary>
    public const double TileGap = 12;

    /// <summary>The edges of a tile, left and right of its face or above and below it.</summary>
    public const double TileEdges = 2;

    /// <summary>The height of a small tile's picture. Its words have the rest of the row, and make the row higher if they need more.</summary>
    public const double SmallPicture = 117;

    /// <summary>The least the words of the big tile take, their margins included: a title and two lines.</summary>
    public const double BigWords = 94;

    /// <summary>
    /// The height of the line under the picture of the big tile and of a story: its caption, the bars and the pause button. Higher with a
    /// larger text size in Windows' settings.
    /// </summary>
    public const double PictureLine = 30;

    /// <summary>The widest a picture gets that stands beside its tile's words.</summary>
    public const double WidePicture = 272;

    /// <summary>The gap between a story's picture and its words.</summary>
    public const double StoryGap = 26;

    /// <summary>The widest a story's picture gets: beyond it a larger window gains air, not a blurred picture.</summary>
    public const double WidestPicture = 1000;

    /// <summary>The narrowest column for a story's words: below it a Russian word no longer fits a line, so the picture gives way.</summary>
    public const double NarrowestWords = 240;

    /// <summary>The narrowest content that still has the words beside the picture instead of under it.</summary>
    private const double BesideFrom = 760;

    /// <summary>The page's space left of its content; its right side has <see cref="PageRight"/>, the scroll bar's room included.</summary>
    public const double PageLeft = 24;

    /// <summary>See <see cref="PageLeft"/>.</summary>
    public const double PageRight = 26;

    /// <summary>Whether the list of versions also names the open version's features.</summary>
    public required bool RailIsFull { get; init; }

    /// <summary>The width of the list of versions.</summary>
    public required double RailWidth { get; init; }

    /// <summary>The width of the page's content.</summary>
    public required double ContentWidth { get; init; }

    /// <summary>The width of a story's picture.</summary>
    public required double PictureWidth { get; init; }

    /// <summary>The height of a story's picture, without the line under it.</summary>
    public required double PictureHeight { get; init; }

    /// <summary>Whether a story's words stand under its picture instead of beside it.</summary>
    public required bool StoriesAreStacked { get; init; }

    /// <summary>Whether the small tiles stand under the big one, two in a row.</summary>
    public required bool TilesAreStacked { get; init; }

    /// <summary>The width of the big tile.</summary>
    public required double BigTileWidth { get; init; }

    /// <summary>The height of one row of small tiles.</summary>
    public required double TileRowHeight { get; init; }

    /// <summary>The height of the big tile where it stands alone in its row.</summary>
    public required double BigTileAloneHeight { get; init; }

    /// <summary>The sizes for a window's width.</summary>
    /// <param name="width">The width of the window's content; anything below 320 counts as 320.</param>
    /// <returns>The sizes.</returns>
    public static WhatsNewLayout For(double width)
    {
        double window = double.IsFinite(width) ? Math.Max(320, width) : OpenWidth;
        bool full = window >= FullRailFrom;
        double rail = full ? 240 : window >= 640 ? 92 : 78;
        double content = window - rail - PageLeft - PageRight;
        bool stackedStories = content < BesideFrom;
        bool stackedTiles = content < 840;
        double picture = stackedStories
            ? Math.Min(WidestPicture, content)
            : Math.Min(WidestPicture, Math.Min(Math.Round(content * 0.72), content - StoryGap - NarrowestWords));
        return new WhatsNewLayout
        {
            RailIsFull = full,
            RailWidth = rail,
            ContentWidth = content,
            PictureWidth = picture,
            PictureHeight = Math.Round(picture * 0.55),
            StoriesAreStacked = stackedStories,
            TilesAreStacked = stackedTiles,
            BigTileWidth = stackedTiles ? content : Math.Round(content * 0.492),
            TileRowHeight = 212,
            BigTileAloneHeight = Math.Round(Math.Clamp(content * 0.62, 300, 436)),
        };
    }

    /// <summary>
    /// The size of a tile's picture: how much of a scene somebody sees there. A clip's camera has every click in sight at all of these
    /// sizes, from the narrowest window to the widest.
    /// </summary>
    /// <param name="place">The tile's place (<see cref="Places"/>, stacked as <see cref="TilesAreStacked"/> says).</param>
    /// <returns>
    /// The picture's width and height, the big tile's without the line under it (<see cref="PictureLine"/>). A small tile's height is exact;
    /// the others grow with a row that needs more room for its words, and then show more of the scene, not less.
    /// </returns>
    public (double Width, double Height) TilePicture(TilePlace place)
    {
        // The small tiles' room: two columns with a gap between them, beside the big tile or under it.
        double room = TilesAreStacked ? ContentWidth : ContentWidth - BigTileWidth - TileGap;
        if (place.Shape == TileShape.Wide)
        {
            // Beside the words, and never more than half of a narrow window's tile.
            return (Math.Round(Math.Min(WidePicture, room / 2)), TileRowHeight - TileEdges);
        }

        bool big = place.Shape == TileShape.Big;
        double width = big ? (TilesAreStacked || place.Columns > 1 ? ContentWidth : BigTileWidth) : place.Columns > 1 ? room : (room - TileGap) / 2;
        if (!big && place.Rows == 1)
        {
            return (width - TileEdges, SmallPicture);
        }

        double all = big && TilesAreStacked ? BigTileAloneHeight : (place.Rows * TileRowHeight) + ((place.Rows - 1) * TileGap);
        return (width - TileEdges, all - TileEdges - BigWords - (big ? PictureLine : 0));
    }

    /// <summary>
    /// How many of the groups of fixes stand in the left one of two columns, so that both end at about the same height. The groups
    /// keep their order: down the left column, then down the right one.
    /// </summary>
    /// <param name="heights">About how high each group is, in any unit.</param>
    /// <returns>The number for the left column: at least 1 when there is a group, and all of them when there is only one.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="heights"/> is <see langword="null"/>.</exception>
    public static int FirstColumn(IReadOnlyList<double> heights)
    {
        ArgumentNullException.ThrowIfNull(heights);
        double all = heights.Sum();
        double left = 0;
        int best = heights.Count;
        double lowest = all;
        for (int count = 1; count <= heights.Count; count++)
        {
            left += heights[count - 1];
            double higher = Math.Max(left, all - left);

            // The later of two equal splits: a longer left column reads as the beginning, a longer right one as a hole.
            if (higher <= lowest)
            {
                lowest = higher;
                best = count;
            }
        }

        return best;
    }

    /// <summary>How many of a version's features get a tile: the big one and up to four beside it; the others are in the list and the stories.</summary>
    /// <param name="features">How many features there are.</param>
    /// <returns>1 to 5, or 0.</returns>
    public static int TileCount(int features) => Math.Clamp(features, 0, 5);

    /// <summary>
    /// Where the tiles stand. Beside the big tile is a square of two by two: four tiles fill it, three leave the last one wide,
    /// two are both wide, and a single one takes it all, its picture over its words. So no version has a hole beside its big tile.
    /// </summary>
    /// <param name="count">How many tiles (<see cref="TileCount"/>).</param>
    /// <param name="stacked">Whether the small ones stand under the big one (<see cref="TilesAreStacked"/>), in columns 0 and 1.</param>
    /// <returns>A place for each tile, the big one first.</returns>
    public static IReadOnlyList<TilePlace> Places(int count, bool stacked)
    {
        if (count <= 0)
        {
            return [];
        }

        var places = new List<TilePlace>(count)
        {
            stacked ? new TilePlace(0, 0, 1, 2, TileShape.Big) : new TilePlace(0, 0, 2, count == 1 ? 3 : 1, TileShape.Big),
        };
        int small = count - 1;
        for (int i = 0; i < small; i++)
        {
            // Two small tiles, or the last of an odd number, take the room of two.
            bool wide = small <= 2 || (i == small - 1 && small % 2 == 1);
            int row = small <= 2 ? i : i / 2;
            int column = wide ? 0 : i % 2;
            if (small == 1 && !stacked)
            {
                // The whole square is as high as the big tile: beside words its picture would be a tall strip.
                places.Add(new TilePlace(0, 1, 2, 2, TileShape.Small));
                break;
            }

            places.Add(new TilePlace(stacked ? row + 1 : row, stacked ? column : column + 1, 1, wide ? 2 : 1, wide ? TileShape.Wide : TileShape.Small));
        }

        return places;
    }
}
