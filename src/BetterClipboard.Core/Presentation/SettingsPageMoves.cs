namespace BetterClipboard.Core.Presentation;

/// <summary>
/// Tells apart what the scroller of the Settings page reports: that the user scrolled, which moves the side menu's mark
/// (<see cref="SettingsMenu.Follow"/>), and that the page went where the app itself put it (a click in the menu, the same place
/// again at a new width), which does not: the mark says already what is to be seen there.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why it is needed.</b> WinUI reports every move the same way, later than it happens, and without its cause. Taken for the
/// user's, a glide marks every section it passes, and a click on a section that cannot reach the top (the page ends before) marks
/// the last one instead.
/// </para>
/// <para>
/// <b>A new width</b> is the worst of it. The page becomes shorter, the scroller cuts its offset to that and reports it while the
/// cards still say where they were; and a window that becomes too narrow for the full menu lays the page out twice, first beside
/// that, then beside the icons. At the page's end the mark went to places nobody had scrolled to, and the page after it (the
/// test desktop, 2026-12-24). So from <see cref="BeginNewWidth"/>, before the page gets its width, to <see cref="EndNewWidth"/>
/// no report counts.
/// </para>
/// <para>Pure, for the UI thread; the window asks it (<c>SettingsWindow.Menu.cs</c>).</para>
/// </remarks>
public sealed class SettingsPageMoves
{
    /// <summary>Offsets closer than this are the same place: the scroller rounds to the screen's pixels.</summary>
    private const double SamePlace = 1;

    /// <summary>Where the app put the page, until the user scrolls it away from there.</summary>
    private double? put;

    /// <summary>Whether the page got to <see cref="put"/>. Before that it is on its way; after it every other offset is the user's.</summary>
    private bool arrived;

    /// <summary>Whether the page glides to <see cref="put"/> instead of being there at once.</summary>
    private bool glides;

    /// <summary>Whether the page is being laid out for a new width.</summary>
    private bool newWidth;

    /// <summary>Whether two offsets are the same place to the eye.</summary>
    /// <param name="offset">One of them.</param>
    /// <param name="other">The other.</param>
    /// <returns><see langword="true"/> when nothing would be seen to move between them.</returns>
    public static bool AreSame(double offset, double other) => Math.Abs(offset - other) < SamePlace;

    /// <summary>
    /// The app put the page somewhere. From now on its reports from there, and those on the way, are not the user's; the first one
    /// from elsewhere after it arrived is.
    /// </summary>
    /// <param name="offset">Where it goes, or where it is when nothing moves.</param>
    /// <param name="moves">Whether it moves at all. When not, no report will say that it arrived, so it counts as there.</param>
    /// <param name="glides">Whether it glides there, which takes some tenths of a second, or is there at once.</param>
    public void Put(double offset, bool moves, bool glides = false)
    {
        put = offset;
        arrived = !moves;
        this.glides = moves && glides;
    }

    /// <summary>
    /// Whether the page is gliding to where the app put it. Whoever wants it elsewhere meanwhile has to let it glide there: put
    /// there at once, the scroller adds what is left of the glide, and the page ends at its bottom.
    /// </summary>
    /// <remarks>
    /// A window that opens keeps the page's place once its first layout has come to rest, and whoever is quick has pressed a digit
    /// by then: 3 of 5 presses between 0.75 and 1.1 s after the opening went to the page's last setting (the test desktop,
    /// 2026-12-29).
    /// </remarks>
    public bool IsGliding => put is not null && glides && !arrived;

    /// <summary>Whether the page glides to that very place already, so that nothing has to be done to get it there.</summary>
    /// <param name="offset">The place.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    public bool IsGlidingTo(double offset) => IsGliding && put is { } target && AreSame(offset, target);

    /// <summary>The page is about to get a new width: until <see cref="EndNewWidth"/>, no report is the user's.</summary>
    /// <returns>
    /// Whether this is the first word of it. The caller then has to see to <see cref="EndNewWidth"/>, once for any number of widths
    /// that follow each other.
    /// </returns>
    public bool BeginNewWidth()
    {
        bool first = !newWidth;
        newWidth = true;
        return first;
    }

    /// <summary>
    /// The page has its new layout: its reports count again. Whether one was lost that should have counted says
    /// <see cref="MissedTheUsers"/>.
    /// </summary>
    public void EndNewWidth() => newWidth = false;

    /// <summary>
    /// Whether the user scrolled while a new width was laid out and no report counted, so that the mark has to follow once that has
    /// come to rest.
    /// </summary>
    /// <param name="offset">How far the page is scrolled then.</param>
    /// <param name="keepsPlace">Whether the page has a place to go back to in its new layout. At its very top it has none.</param>
    /// <returns>
    /// <see langword="true"/> for a page that was at its top, where a new width leaves it, and is not there any more.
    /// </returns>
    /// <remarks>
    /// A window that opens gets its first width this way, and whoever is quick does something to it before that has come to rest:
    /// Shift+Tab right after the first frame went to the page's last setting, and the mark stayed on the first one (the test
    /// desktop, 2026-12-24).
    /// </remarks>
    public static bool MissedTheUsers(double offset, bool keepsPlace) => !keepsPlace && !AreSame(offset, 0);

    /// <summary>Whether a report means that the user scrolled, so that the mark has to follow.</summary>
    /// <param name="offset">How far the page is scrolled.</param>
    /// <param name="isMoving">Whether the scroller says that it is still moving.</param>
    /// <returns><see langword="false"/> for the app's own moves.</returns>
    public bool IsByUser(double offset, bool isMoving)
    {
        if (newWidth)
        {
            return false;
        }

        if (put is not { } target)
        {
            return true;
        }

        if (AreSame(offset, target))
        {
            // Moving, it may only be passing through: a glide that started a hair away from its target reports that first.
            arrived |= !isMoving;
            return false;
        }

        if (isMoving && !arrived)
        {
            return false; // on its way
        }

        // At rest somewhere else (the wheel ended the glide), or moved after it had arrived.
        put = null;
        return true;
    }
}
