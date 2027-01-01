namespace BetterClipboard.Core.WhatsNew;

/// <summary>
/// What of a version's page the user is reading, said by the page's own parts instead of a scroll position (CLAUDE.md §2.96): a
/// window of another width lays the page out anew, and the same part goes back to where it stood in the window.
/// </summary>
/// <param name="Part">Which part: 0 for the tiles, 1 for the first story and so on; the one after the last story is the smaller news and the fixes.</param>
/// <param name="Past">
/// How far the page is scrolled past the part's beginning, in DIPs; negative while that stands below the window's upper edge, as
/// after a click on the story's name.
/// </param>
/// <param name="Length">How long the part is, up to the next one: what <paramref name="Past"/> is a share of.</param>
/// <param name="AtEnd">Whether the page is scrolled to its end. It stays there, however long it gets.</param>
/// <remarks>
/// <b>To be noted while the user reads, never when a new width is told of.</b> By then WinUI has laid the page out for that width
/// already, with the sizes of the old one, and nothing on it is where the user saw it: a story slid down half a window that way
/// each time the window got narrower (the test desktop, 2026-12-29).
/// </remarks>
public readonly record struct WhatsNewSpot(int Part, double Past, double Length, bool AtEnd)
{
    /// <summary>Offsets closer than this are the same place: the scroller rounds to the screen's pixels.</summary>
    private const double Same = 1;

    /// <summary>
    /// Notes what is being read: the last part that begins above the upper third of the window. The eye is there, not at the
    /// window's upper edge, where the part before may still show its last lines.
    /// </summary>
    /// <param name="offset">How far the page is scrolled.</param>
    /// <param name="viewport">How much of it the window shows.</param>
    /// <param name="extent">How long it is.</param>
    /// <param name="stories">Where each story begins, in order; may be empty.</param>
    /// <param name="last">Where the part after the stories begins.</param>
    /// <returns>The place; the default value, which stays at the top, for a page that is not scrolled.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stories"/> is <see langword="null"/>.</exception>
    public static WhatsNewSpot Find(double offset, double viewport, double extent, IReadOnlyList<double> stories, double last)
    {
        ArgumentNullException.ThrowIfNull(stories);
        if (offset < Same)
        {
            return default;
        }

        int part = 0;
        while (part <= stories.Count && Begin(part + 1, stories, last) <= offset + (viewport / 3))
        {
            part++;
        }

        double begin = Begin(part, stories, last);
        return new WhatsNewSpot(part, offset - begin, End(part, extent, stories, last) - begin, offset + viewport > extent - Same);
    }

    /// <summary>Where the page has to be scrolled to in another layout, so that the same is read at the same place of the window.</summary>
    /// <param name="viewport">How much of the page the window shows.</param>
    /// <param name="extent">How long the page is now.</param>
    /// <param name="stories">Where each story begins now, in order.</param>
    /// <param name="last">Where the part after the stories begins now.</param>
    /// <returns>The scroll position, within what the page can scroll.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stories"/> is <see langword="null"/>.</exception>
    public double OffsetIn(double viewport, double extent, IReadOnlyList<double> stories, double last)
    {
        ArgumentNullException.ThrowIfNull(stories);
        double furthest = Math.Max(0, extent - viewport);
        if (AtEnd)
        {
            return furthest;
        }

        double begin = Begin(Part, stories, last);

        // Scrolled into a part, the page goes as far into it as before by the part's own measure: a long list of fixes takes more
        // lines in a narrow window, and the same distance would show other ones. Above it, the distance itself is what the eye sees.
        double past = Past > 0 && Length > 0 ? Past * (End(Part, extent, stories, last) - begin) / Length : Past;
        return Math.Clamp(begin + past, 0, furthest);
    }

    /// <summary>Where a part begins.</summary>
    /// <param name="part">Its number, as in <see cref="Part"/>.</param>
    /// <param name="stories">Where each story begins.</param>
    /// <param name="last">Where the part after them begins.</param>
    /// <returns>The distance from the page's top; endlessly far for a part the page does not have.</returns>
    private static double Begin(int part, IReadOnlyList<double> stories, double last) =>
        part <= 0 ? 0 : part <= stories.Count ? stories[part - 1] : part == stories.Count + 1 ? last : double.PositiveInfinity;

    /// <summary>Where a part ends: at the next one, or with the page.</summary>
    /// <param name="part">Its number.</param>
    /// <param name="extent">How long the page is.</param>
    /// <param name="stories">Where each story begins.</param>
    /// <param name="last">Where the part after them begins.</param>
    /// <returns>The distance from the page's top.</returns>
    private static double End(int part, double extent, IReadOnlyList<double> stories, double last) =>
        part <= stories.Count ? Begin(part + 1, stories, last) : extent;
}
