namespace BetterClipboard.Core.WhatsNew;

/// <summary>What of a version's page is in view (CLAUDE.md §2.96): what the list of versions marks, and which pictures play.</summary>
/// <param name="Story">The story the page is at; <see cref="Top"/> while its tiles are.</param>
/// <param name="AtFixes">Whether the list marks the last part, the smaller news and the fixes, instead of a story.</param>
/// <param name="PlayingStory">The story whose pictures play; <see cref="Top"/> for none, also when the one the page is at has gone out of sight.</param>
/// <param name="BigTilePlays">Whether the big tile plays: only at the top, so that never two large pictures move at once.</param>
/// <param name="TilesInSight">Whether a small tile may play under the mouse.</param>
public readonly record struct WhatsNewPlace(int Story, bool AtFixes, int PlayingStory, bool BigTilePlays, bool TilesInSight)
{
    /// <summary>The value of <see cref="Story"/> at the top of the page.</summary>
    public const int Top = -1;

    /// <summary>A little scrolling at the top still counts as the top.</summary>
    private const double NearTop = 90;

    /// <summary>How much of the big tile's row must still show for a tile to play: less than this above the first story and it is as good as gone.</summary>
    private const double TilesGone = 120;

    /// <summary>How close to its end a page counts as scrolled to it: the scroller's own rounding.</summary>
    private const double EndSlack = 6;

    /// <summary>Finds the place for a scroll position.</summary>
    /// <param name="offset">How far the page is scrolled.</param>
    /// <param name="viewport">How much of it the window shows.</param>
    /// <param name="extent">How long it is.</param>
    /// <param name="stories">Where each story begins, in order; may be empty.</param>
    /// <param name="last">Where the part after the stories begins (the smaller news and the fixes).</param>
    /// <returns>The place.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stories"/> is <see langword="null"/>.</exception>
    public static WhatsNewPlace Find(double offset, double viewport, double extent, IReadOnlyList<double> stories, double last)
    {
        ArgumentNullException.ThrowIfNull(stories);
        int story = Top;
        if (offset >= NearTop)
        {
            // The one that reached the middle of the window: the eye is there, not at the window's upper edge.
            double middle = offset + (viewport / 2);
            for (int i = 0; i < stories.Count && stories[i] < middle; i++)
            {
                story = i;
            }
        }

        bool scrolledDown = offset > NearTop && offset + viewport > extent - EndSlack;
        bool atFixes = last - offset < viewport * 0.55 || scrolledDown;

        // A story ends where the next one (or the last part) begins: once that point is above the window, nothing of it shows.
        double end = story == Top ? 0 : story + 1 < stories.Count ? stories[story + 1] : last;
        int playing = story != Top && end - offset > TilesGone ? story : Top;
        double firstStory = stories.Count > 0 ? stories[0] : last;
        bool tiles = offset < firstStory - TilesGone;
        return new WhatsNewPlace(story, atFixes, playing, tiles && story == Top, tiles);
    }

    /// <summary>
    /// The place when the user went to a stop by a tile, the list or a key: what they chose is marked and plays, on the way there
    /// as well as after it, whatever the scroll position alone would say. The last story of a short page never gets to the middle of
    /// the window, and the list would mark the fixes under it instead of what was clicked.
    /// </summary>
    /// <param name="stop"><see cref="Top"/>, a story's number, or <paramref name="stories"/> for the last part.</param>
    /// <param name="stories">How many stories the page has.</param>
    /// <returns>The place to show.</returns>
    public WhatsNewPlace Chosen(int stop, int stories) => stop >= stories
        ? this with { AtFixes = true }
        : this with { Story = stop, AtFixes = false, PlayingStory = stop, BigTilePlays = stop == Top };

    /// <summary>
    /// The next stop of the arrow keys: the top, each story, and the last part. At the last part there is none downward: the page
    /// itself scrolls on from there, since the fixes may be longer than the window.
    /// </summary>
    /// <param name="direction">Positive down, negative up.</param>
    /// <param name="stories">How many stories the page has.</param>
    /// <returns>The story to go to, <see cref="Top"/> for the top, <paramref name="stories"/> for the last part; <see langword="null"/> for none.</returns>
    public int? Next(int direction, int stories)
    {
        int here = AtFixes ? stories : Story;
        int next = here + Math.Sign(direction);
        return next < Top || next > stories ? null : next;
    }
}
