namespace BetterClipboard.Core.Presentation;

/// <summary>How Settings' side menu stands beside the page, by how wide the window is (<see cref="SettingsMenu.LayoutFor"/>).</summary>
public enum SettingsMenuLayout
{
    /// <summary>Icons, titles and the settings of the section in view, in a column of its own beside the page.</summary>
    Full,

    /// <summary>A strip of the sections' icons: what stays while the titles would squeeze the page. The settings are not listed.</summary>
    Icons,

    /// <summary>No room beside the page at all: the menu opens over it from a button and goes once something is picked.</summary>
    Hidden,
}

/// <summary>What a setting's card asks the user to look at, as the side menu marks it; ordered by how much it matters.</summary>
public enum SettingsMark
{
    /// <summary>Nothing: no mark.</summary>
    None,

    /// <summary>Something waits for the user and nothing is wrong (an update).</summary>
    Attention,

    /// <summary>Something will be lost unless the user does something (a limit that deletes when Settings closes).</summary>
    Caution,

    /// <summary>Something does not work now (a shortcut another program holds).</summary>
    Critical,
}

/// <summary>A place on the Settings page: a section's title, or one of its settings.</summary>
/// <param name="Section">The section, counted from 0 in page order.</param>
/// <param name="Setting">The setting within the section, counted from 0, or <see cref="Title"/> for the section itself.</param>
public readonly record struct SettingsPlace(int Section, int Setting)
{
    /// <summary>The <see cref="Setting"/> of a place that is the section's own title.</summary>
    public const int Title = -1;

    /// <summary>Whether this is a section's title and not one of its settings.</summary>
    public bool IsTitle => Setting == Title;

    /// <summary>The place of a section's title.</summary>
    /// <param name="section">The section, counted from 0.</param>
    /// <returns>The place.</returns>
    public static SettingsPlace Of(int section) => new(section, Title);
}

/// <summary>Where a section's title or a setting's card starts on the page, for finding the one in view.</summary>
/// <param name="Place">Which one it is.</param>
/// <param name="Top">Its top edge, from the top of the page.</param>
public readonly record struct SettingsStop(SettingsPlace Place, double Top);

/// <summary>Where a place stood in the view, to put it back there after the page got another width (<see cref="SettingsMenu.OffsetKeeping"/>).</summary>
/// <param name="Top">How far its top edge stood below the view's; negative once the page was scrolled past it.</param>
/// <param name="Height">How high it was: another width wraps its texts anew.</param>
public readonly record struct SettingsSpot(double Top, double Height);

/// <summary>
/// The state of Settings' side menu and the rules it follows (CLAUDE.md §2.93; the owner's request, 2026-12-24: "a side scroll
/// menu, meaning that you click on the side menu on title and it scrolls to the position in the settings"): which section and
/// setting is in view, which sections list their settings, and what a search leaves of it.
/// </summary>
/// <remarks>
/// <para>
/// <b>What is open.</b> The section in view lists its settings, the others do not ("Titles that open", the owner's choice). The
/// arrow of a title overrules that for its section (<see cref="SetOpen"/>) without moving the page: to look what a section holds
/// before going there, or to fold the one in view. A section folded that way opens again when its title is clicked
/// (<see cref="GoTo"/>) or the page scrolls back into it (<see cref="Follow"/>), since a menu that stays folded where the user
/// is would hide where they are.
/// </para>
/// <para>
/// <b>What a search leaves.</b> Only what the page shows ("when searching it also filters the left side"): sections without a
/// match go, and those with one list the settings that match, all of them open. Arrows work there too, and are forgotten with
/// the search, so a list folded among the results comes back as it was before.
/// </para>
/// <para>Pure, for the UI thread; the window draws it (<c>SettingsWindow.Menu.cs</c>).</para>
/// </remarks>
public sealed class SettingsMenu
{
    /// <summary>
    /// The full menu's width in DIPs. It holds the widest section title of the five languages ("Portapapeles de Windows", 165
    /// in semibold) beside its icon, number, mark and arrow, and the longest English name of a setting on one line; longer
    /// ones (Russian, Spanish) wrap.
    /// </summary>
    public const double FullWidth = 280;

    /// <summary>The icon strip's width in DIPs: the icons stand where they stand in the full menu, so they do not move when it folds.</summary>
    public const double IconsWidth = 56;

    /// <summary>
    /// From this width of the window's content on, the full menu shows. Below it the cards beside it would be narrower than
    /// about 700 DIPs, where their texts wrap to columns beside the lists and number boxes. Low enough for a screen of 1,600
    /// pixels at 150 %, where the window opens as wide as the screen and has 1,052 inside its frame.
    /// </summary>
    public const double FullFrom = 1040;

    /// <summary>From this width of the window's content on, at least the icons show; below it the page needs all of it.</summary>
    public const double IconsFrom = 640;

    /// <summary>
    /// How far below the top of the view a section's title already makes its section the one in view, in DIPs. Less than where
    /// the next title stands once the last card of a section was clicked (<see cref="AirAboveSetting"/>, the lowest card's 68,
    /// the 32 between two sections), or that click would mark the section after it.
    /// </summary>
    private const double TitleLine = 120;

    /// <summary>
    /// The same for a card, a little below where a click puts it (<see cref="AirAboveSetting"/>). Close to the top, since the
    /// lowest cards are 68 high: with one line for both, the card after a clicked one took its mark at the next small scroll.
    /// </summary>
    private const double CardLine = AirAboveSetting + 12;

    /// <summary>Both lines as a share of the view at most: in a low window they would reach its middle.</summary>
    private const double ReadingShare = 0.28;

    /// <summary>What a section's title keeps above it when the page goes there: some air, not the card before.</summary>
    private const double AirAboveTitle = 10;

    /// <summary>
    /// What a setting's card keeps above it: for a section's first card that is its title, for the others the lower edge of the
    /// card before, which says that there is more above.
    /// </summary>
    private const double AirAboveSetting = 48;

    /// <summary>How many settings each section has, in page order.</summary>
    private readonly int[] settings;

    /// <summary>Sections opened (<see langword="true"/>) or folded by their arrow, outside a search.</summary>
    private readonly Dictionary<int, bool> byHand = [];

    /// <summary>The same within the search that shows now; emptied with every change of what it found.</summary>
    private readonly Dictionary<int, bool> byHandInSearch = [];

    /// <summary>The settings a search left on the page, or <see langword="null"/> while none shows.</summary>
    private HashSet<SettingsPlace>? found;

    /// <summary>
    /// Creates the menu of a page that stands at its top: its first section is in view, with the setting under its title, as after
    /// scrolling back there.
    /// </summary>
    /// <param name="settingsPerSection">How many settings each section has, in page order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="settingsPerSection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">There is no section, or a count is negative.</exception>
    public SettingsMenu(IReadOnlyList<int> settingsPerSection)
    {
        ArgumentNullException.ThrowIfNull(settingsPerSection);
        if (settingsPerSection.Count == 0 || settingsPerSection.Any(count => count < 0))
        {
            throw new ArgumentException("A menu needs at least one section, and no negative count.", nameof(settingsPerSection));
        }

        settings = [.. settingsPerSection];
        Current = FirstSettingOf(0) ?? SettingsPlace.Of(0);
    }

    /// <summary>
    /// The section in view and the setting in it, both marked in the menu. A title as the setting
    /// (<see cref="SettingsPlace.IsTitle"/>) marks the section alone.
    /// </summary>
    public SettingsPlace Current { get; private set; }

    /// <summary>Whether a search shows: the menu then holds only what it found.</summary>
    public bool IsFiltered => found is not null;

    /// <summary>
    /// The width of the menu's column beside the page, in DIPs: 0 while it has none (<see cref="SettingsMenuLayout.Hidden"/>).
    /// </summary>
    /// <param name="layout">How the menu stands.</param>
    /// <returns>The width.</returns>
    public static double WidthOf(SettingsMenuLayout layout) => layout switch
    {
        SettingsMenuLayout.Full => FullWidth,
        SettingsMenuLayout.Icons => IconsWidth,
        _ => 0,
    };

    /// <summary>How the menu stands in a window.</summary>
    /// <param name="width">The width of the window's content in DIPs. Not a number (a window without a layout yet) counts as wide.</param>
    /// <returns>The layout.</returns>
    public static SettingsMenuLayout LayoutFor(double width) =>
        double.IsNaN(width) || width >= FullFrom ? SettingsMenuLayout.Full
        : width >= IconsFrom ? SettingsMenuLayout.Icons
        : SettingsMenuLayout.Hidden;

    /// <summary>
    /// The key that goes to a section, as the menu prints it: 1 to 9, then 0 for the tenth. Sections after that have none: a
    /// second digit would make the first one wait.
    /// </summary>
    /// <param name="section">The section, counted from 0.</param>
    /// <returns>The digit, or an empty text for a section without one.</returns>
    public static string KeyOf(int section) => section switch
    {
        >= 0 and < 9 => ((char)('1' + section)).ToString(),
        9 => "0",
        _ => string.Empty,
    };

    /// <summary>The section a digit key goes to (<see cref="KeyOf"/> the other way round).</summary>
    /// <param name="digit">The digit, 0 to 9.</param>
    /// <returns>
    /// The section, or <see langword="null"/> when the page has no such section, or a search left nothing of it: the key then
    /// does nothing, as its title is not there to click either.
    /// </returns>
    public int? SectionOf(int digit)
    {
        int section = digit is >= 1 and <= 9 ? digit - 1 : digit == 0 ? 9 : -1;
        return section >= 0 && section < settings.Length && Shows(SettingsPlace.Of(section)) ? section : null;
    }

    /// <summary>Whether the menu lists a place at all: everything without a search, with one only what it found and the sections of that.</summary>
    /// <param name="place">The section or setting.</param>
    /// <returns><see langword="true"/> when it is there (its section may still be folded, <see cref="IsOpen"/>).</returns>
    public bool Shows(SettingsPlace place) =>
        found is null || (place.IsTitle ? found.Any(one => one.Section == place.Section) : found.Contains(place));

    /// <summary>Whether a section lists its settings under its title now.</summary>
    /// <param name="section">The section, counted from 0.</param>
    /// <returns><see langword="true"/> when it does; always <see langword="false"/> for one a search left nothing of.</returns>
    public bool IsOpen(int section) =>
        found is null
            ? byHand.TryGetValue(section, out bool open) ? open : section == Current.Section
            : Shows(SettingsPlace.Of(section)) && (!byHandInSearch.TryGetValue(section, out bool shown) || shown);

    /// <summary>
    /// Opens or folds a section by its arrow. The page does not move. Does nothing when the section is that way already, so
    /// that drawing the state never counts as the user's choice.
    /// </summary>
    /// <param name="section">The section, counted from 0.</param>
    /// <param name="open">Whether it lists its settings from now on.</param>
    public void SetOpen(int section, bool open)
    {
        if (IsOpen(section) == open)
        {
            return;
        }

        (found is null ? byHand : byHandInSearch)[section] = open;
    }

    /// <summary>
    /// The user picked a place (a title, a setting, a digit key): it is the one in view from now on, and its section is open, also
    /// one folded by its arrow before. A title marks the setting right under it as well, as scrolling there does
    /// (<see cref="InView"/>).
    /// </summary>
    /// <param name="place">The place.</param>
    public void GoTo(SettingsPlace place)
    {
        Current = place.IsTitle ? FirstSettingOf(place.Section) ?? place : place;
        Unfold(place.Section);
    }

    /// <summary>
    /// The page scrolled: what it shows now is the one in view. A section folded by its arrow opens again when the page comes
    /// into it from another one, and stays folded while the page moves within it.
    /// </summary>
    /// <param name="place">The place in view (<see cref="InView"/>).</param>
    /// <returns>Whether anything changed; the menu needs no drawing otherwise.</returns>
    public bool Follow(SettingsPlace place)
    {
        if (place == Current)
        {
            return false;
        }

        if (place.Section != Current.Section)
        {
            Unfold(place.Section);
        }

        Current = place;
        return true;
    }

    /// <summary>
    /// A search shows, changed or ended: the menu holds only what it found, or everything again. What was folded among the
    /// earlier results is forgotten.
    /// </summary>
    /// <param name="shown">The settings the page shows, or <see langword="null"/> once the search ended.</param>
    public void Filter(IEnumerable<SettingsPlace>? shown)
    {
        found = shown?.Where(place => !place.IsTitle).ToHashSet();
        byHandInSearch.Clear();
    }

    /// <summary>
    /// What is in view: the last section whose title is near the top of the view or above it, and the last of its settings that
    /// is. At the very end of the page it is the last section, whose title may never get up there.
    /// </summary>
    /// <param name="stops">The titles and cards the page shows, from top to bottom.</param>
    /// <param name="offset">How far the page is scrolled.</param>
    /// <param name="viewport">How much of the page shows at once.</param>
    /// <param name="extent">How long the page is.</param>
    /// <returns>The place, or <see langword="null"/> when the page shows none (a search that found nothing).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stops"/> is <see langword="null"/>.</exception>
    public static SettingsPlace? InView(IReadOnlyList<SettingsStop> stops, double offset, double viewport, double extent)
    {
        ArgumentNullException.ThrowIfNull(stops);
        double titleLine = offset + Math.Min(TitleLine, viewport * ReadingShare);
        double cardLine = offset + Math.Min(CardLine, viewport * ReadingShare);

        // A page that fits into the view is never "at its end": nothing was scrolled, so its first section is the one in view.
        bool atEnd = extent > viewport && offset + viewport >= extent - 1;
        int? section = null;
        foreach (var stop in stops)
        {
            if (stop.Place.IsTitle && (section is null || atEnd || stop.Top <= titleLine))
            {
                section = stop.Place.Section;
            }
        }

        if (section is not { } shown)
        {
            return null;
        }

        var place = SettingsPlace.Of(shown);
        foreach (var stop in stops)
        {
            // The section's first setting counts from the start: it stands right under the title.
            if (stop.Place.Section == shown && !stop.Place.IsTitle && (place.IsTitle || stop.Top <= cardLine))
            {
                place = stop.Place;
            }
        }

        return place;
    }

    /// <summary>How far the page scrolls to show a place at its top.</summary>
    /// <param name="stop">The place and where it starts.</param>
    /// <param name="isFirst">
    /// Whether it is the first title the page shows: that one takes the page to its very top, which is where the app's name and
    /// its state stand above it.
    /// </param>
    /// <param name="scrollable">How far the page can scroll at all.</param>
    /// <returns>The offset, within what the page can scroll.</returns>
    public static double OffsetFor(SettingsStop stop, bool isFirst, double scrollable) =>
        isFirst && stop.Place.IsTitle ? 0 : Math.Clamp(stop.Top - (stop.Place.IsTitle ? AirAboveTitle : AirAboveSetting), 0, Math.Max(0, scrollable));

    /// <summary>How far the page scrolls to show a place where it stood in the view before the page got another width.</summary>
    /// <param name="spot">Where it stood and how high it was then.</param>
    /// <param name="top">Its top edge on the page now.</param>
    /// <param name="height">How high it is now.</param>
    /// <param name="scrollable">How far the page can scroll at all.</param>
    /// <returns>The offset, within what the page can scroll.</returns>
    public static double OffsetKeeping(SettingsSpot spot, double top, double height, double scrollable)
    {
        // Its top edge had left the view: the user was reading further down in it, and what is above there became longer or shorter
        // too. The same share of it stays above the view, or a card of three views ("Works with") would come back at other rows.
        double below = spot.Top < 0 && spot.Height > 0 ? spot.Top * height / spot.Height : spot.Top;
        return Math.Clamp(top - below, 0, Math.Max(0, scrollable));
    }

    /// <summary>The first setting of a section that shows.</summary>
    /// <param name="section">The section, counted from 0.</param>
    /// <returns>The setting, or <see langword="null"/> for a section without one.</returns>
    private SettingsPlace? FirstSettingOf(int section)
    {
        int count = section >= 0 && section < settings.Length ? settings[section] : 0;
        for (int setting = 0; setting < count; setting++)
        {
            var place = new SettingsPlace(section, setting);
            if (Shows(place))
            {
                return place;
            }
        }

        return null;
    }

    /// <summary>Forgets that a section was folded by its arrow; one opened that way stays open.</summary>
    /// <param name="section">The section, counted from 0.</param>
    private void Unfold(int section)
    {
        var choices = found is null ? byHand : byHandInSearch;
        if (choices.TryGetValue(section, out bool open) && !open)
        {
            choices.Remove(section);
        }
    }
}
