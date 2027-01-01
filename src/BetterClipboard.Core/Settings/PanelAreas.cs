using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Settings;

/// <summary>
/// The areas of Settings › Panel that say how the panel and its cards look, each with examples of its own beside its choices, and
/// Reset, Shuffle and Undo under them (CLAUDE.md §2.87, §2.92; the owner's design of 2026-12-24).
/// </summary>
/// <remarks>Never stored: a member may be renamed or moved.</remarks>
public enum PanelArea
{
    /// <summary><i>What cards show</i>, the table <i>About the copy</i>: the type icon and the words.</summary>
    Copy,

    /// <summary><i>What cards show</i>, the table <i>What you added</i>: the title, the unsaved edit, the group icons, the pin.</summary>
    Added,

    /// <summary><i>What cards show</i>, the table <i>Content</i>.</summary>
    Content,

    /// <summary><i>What cards show</i>, <i>The lines</i>: the order of the words, and the side of each line.</summary>
    Lines,

    /// <summary><i>Card titles</i>.</summary>
    Titles,

    /// <summary><i>Search box</i>.</summary>
    SearchBox,

    /// <summary><i>Bottom bar</i>.</summary>
    BottomBar,
}

/// <summary>
/// What each area of Settings › Panel holds, and what its buttons do: Reset takes the area back to how it ships, Shuffle gives it
/// a look by chance, and <see cref="PanelLookHistory"/> takes changes back (CLAUDE.md §2.87).
/// </summary>
/// <remarks>Pure and thread-safe, so the rules are unit-tested; Settings only applies them.</remarks>
public static class PanelAreas
{
    /// <summary>Every area, in Settings' order.</summary>
    public static IReadOnlyList<PanelArea> All { get; } = Enum.GetValues<PanelArea>();

    /// <summary>
    /// The areas of the card <i>What cards show</i>: what its own Reset all, Shuffle all and Undo act on, and the only ones with
    /// a Shuffle (the owner's "No shuffle here" on the titles, the search box and the bottom bar, 2026-12-24).
    /// </summary>
    public static IReadOnlyList<PanelArea> OfCards { get; } = [PanelArea.Copy, PanelArea.Added, PanelArea.Content, PanelArea.Lines];

    /// <summary>The area Settings lists a group of parts in.</summary>
    /// <param name="group">The group.</param>
    /// <returns>Its area.</returns>
    public static PanelArea Of(CardPartGroup group) => group switch
    {
        CardPartGroup.Added => PanelArea.Added,
        CardPartGroup.Content => PanelArea.Content,
        _ => PanelArea.Copy,
    };

    /// <summary>One settings value with everything an area holds taken from another.</summary>
    /// <remarks>
    /// The title's side is in two areas: the row <i>Title</i> of <see cref="PanelArea.Added"/> moves it, and
    /// <see cref="PanelArea.Titles"/> says where exactly it goes. So each takes the place along: whichever area is reset or taken
    /// back, what its circles say is what the cards do.
    /// </remarks>
    /// <param name="into">The settings to change.</param>
    /// <param name="from">The settings to take the area from.</param>
    /// <param name="area">The area.</param>
    /// <returns><paramref name="into"/> with that area's members of <paramref name="from"/>; all others are kept.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="into"/> or <paramref name="from"/> is <see langword="null"/>.</exception>
    public static AppSettings Take(AppSettings into, AppSettings from, PanelArea area)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(from);
        return area switch
        {
            PanelArea.Copy => TakeParts(into, from, CardPartGroup.Copy),
            PanelArea.Added => TakeTitlePlace(TakeParts(into, from, CardPartGroup.Added), from),
            PanelArea.Content => TakeParts(into, from, CardPartGroup.Content),
            PanelArea.Lines => into with { CardWordOrder = from.CardWordOrder, CardLineAbove = from.CardLineAbove, CardLineBelow = from.CardLineBelow },
            PanelArea.Titles => TakeTitlePlace(into, from) with { BoldCardTitles = from.BoldCardTitles, CardTitleHidesSource = from.CardTitleHidesSource },
            PanelArea.SearchBox => into with { SearchBoxPlace = from.SearchBoxPlace },
            PanelArea.BottomBar => into with { ShowBottomBar = from.ShowBottomBar },
            _ => into,
        };
    }

    /// <summary>Whether an area holds the title's place: two do (<see cref="Take"/>).</summary>
    /// <param name="area">The area.</param>
    /// <returns><see langword="true"/> for <see cref="PanelArea.Added"/> and <see cref="PanelArea.Titles"/>.</returns>
    internal static bool HoldsTitlePlace(PanelArea area) => area is PanelArea.Added or PanelArea.Titles;

    /// <summary>Settings with only the title's place taken from others: whether titles show, and where.</summary>
    /// <param name="into">The settings to change.</param>
    /// <param name="from">The settings to take the place from.</param>
    /// <returns><paramref name="into"/> with that place; all other members are kept.</returns>
    internal static AppSettings TakeTitlePlace(AppSettings into, AppSettings from) =>
        Put(into, CardPart.Title, from.CardPlaces.Of(CardPart.Title)) with { CardTitlePlace = from.CardTitlePlace };

    /// <summary>Whether an area is the same in two settings values.</summary>
    /// <param name="one">One value.</param>
    /// <param name="other">The other.</param>
    /// <param name="area">The area.</param>
    /// <returns><see langword="true"/> when nothing the area holds differs, however the lists are spelled.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="one"/> or <paramref name="other"/> is <see langword="null"/>.</exception>
    public static bool Same(AppSettings one, AppSettings other, PanelArea area)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);
        return area switch
        {
            PanelArea.Copy => SameParts(CardPartGroup.Copy),
            PanelArea.Added => SameParts(CardPartGroup.Added) && one.CardTitlePlaceValue == other.CardTitlePlaceValue,
            PanelArea.Content => SameParts(CardPartGroup.Content),
            PanelArea.Lines => one.CardArrangement.Order.Equals(other.CardArrangement.Order)
                && (one.CardArrangement.AboveSide, one.CardArrangement.BelowSide) == (other.CardArrangement.AboveSide, other.CardArrangement.BelowSide),
            PanelArea.Titles => one.CardPlaces.Of(CardPart.Title) == other.CardPlaces.Of(CardPart.Title)
                && (one.CardTitlePlaceValue, one.BoldCardTitles, one.CardTitleHidesSource) == (other.CardTitlePlaceValue, other.BoldCardTitles, other.CardTitleHidesSource),
            PanelArea.SearchBox => one.SearchBoxPlaceValue == other.SearchBoxPlaceValue,
            PanelArea.BottomBar => one.ShowBottomBar == other.ShowBottomBar,
            _ => true,
        };

        bool SameParts(CardPartGroup group)
        {
            var (these, those) = (one.CardPlaces, other.CardPlaces);
            return CardParts.In(group).All(part => these.Of(part) == those.Of(part));
        }
    }

    /// <summary>Settings with one area as it ships.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="area">The area.</param>
    /// <returns>The settings with that area reset; all others are kept.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <see langword="null"/>.</exception>
    public static AppSettings Reset(AppSettings settings, PanelArea area) => Take(settings, new AppSettings(), area);

    /// <summary>
    /// Settings with one part moved, as its row of circles in Settings moves it: a title goes to the twin of its place on the
    /// chosen side, so one that stood at the end of its line still does.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="part">The part.</param>
    /// <param name="place">Its new place; one the part cannot have changes nothing (<see cref="CardParts.CanStand"/>).</param>
    /// <returns>The settings with that part moved.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <see langword="null"/>.</exception>
    public static AppSettings Move(AppSettings settings, CardPart part, CardPlace place)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var moved = Put(settings, part, place);
        return part == CardPart.Title && place is CardPlace.Above or CardPlace.Below
            ? moved with { CardTitlePlace = CardTitles.PlaceName(CardTitles.OnSide(settings.CardTitlePlaceValue, place == CardPlace.Below)) }
            : moved;
    }

    /// <summary>
    /// Settings with the titles somewhere else, as a circle of <i>Card titles</i> puts them: hidden titles show again, since
    /// nobody picks a place for what they do not want to see; titles that wait for the mouse go on waiting.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="place">Where titles go from now on.</param>
    /// <returns>The settings with the titles there.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <see langword="null"/>.</exception>
    public static AppSettings PlaceTitles(AppSettings settings, TitlePlace place)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var placed = settings with { CardTitlePlace = CardTitles.PlaceName(place) };
        return settings.CardPlaces.Of(CardPart.Title) == CardPlace.Hidden ? Put(placed, CardPart.Title, CardPlace.Above) : placed;
    }

    /// <summary>Settings with all parts of a group moved, as the group's own row of circles moves them.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="group">The group.</param>
    /// <param name="place">The place; a part that cannot have it stays where it is (the content's text on <i>On hover</i>).</param>
    /// <returns>The settings with the group moved.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <see langword="null"/>.</exception>
    public static AppSettings Move(AppSettings settings, CardPartGroup group, CardPlace place) =>
        CardParts.In(group).Aggregate(settings, (changed, part) => Move(changed, part, place));

    /// <summary>
    /// Settings with one area of the cards rolled by chance, never the look it has: something to be surprised by and to start
    /// from.
    /// </summary>
    /// <remarks>
    /// Weighted, not even: most parts stay in sight, few hide or wait for the mouse, and the copied content always shows, so
    /// every roll is a look someone could want. Undo takes it back (<see cref="PanelLookHistory"/>).
    /// </remarks>
    /// <param name="settings">The settings.</param>
    /// <param name="area">The area; one without a Shuffle (<see cref="OfCards"/>) comes back unchanged.</param>
    /// <param name="chance">Where the rolls come from: the tests bring a seeded one.</param>
    /// <returns>The settings with that area rolled.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> or <paramref name="chance"/> is <see langword="null"/>.</exception>
    public static AppSettings Shuffle(AppSettings settings, PanelArea area, Random chance)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(chance);
        if (!OfCards.Contains(area))
        {
            return settings;
        }

        AppSettings rolled;
        do
        {
            rolled = area switch
            {
                PanelArea.Copy => CardParts.In(CardPartGroup.Copy).Aggregate(settings, (changed, part) => Move(changed, part, AnyPlace())),
                PanelArea.Added => CardParts.In(CardPartGroup.Added).Aggregate(settings, (changed, part) => Move(changed, part, AnyPlace())),
                PanelArea.Content => Move(Move(Move(Reset(settings, area),
                    CardPart.MoreLine, Roll((CardPlace.Above, 60), (CardPlace.Hidden, 40))),
                    CardPart.TextEye, AnyEye()),
                    CardPart.PictureEye, AnyEye()),
                _ => settings with
                {
                    CardWordOrder = CardWordOrder.Of(CardWordOrder.Words.OrderBy(_ => chance.Next()).ToArray()).ToNames(),
                    CardLineAbove = AnySide(),
                    CardLineBelow = AnySide(),
                },
            };
        }
        while (Same(rolled, settings, area));
        return rolled;

        CardPlace AnyPlace() => Roll((CardPlace.Above, 40), (CardPlace.Below, 36), (CardPlace.OnHover, 16), (CardPlace.Hidden, 8));
        CardPlace AnyEye() => Roll((CardPlace.Above, 45), (CardPlace.OnHover, 40), (CardPlace.Hidden, 15));
        string AnySide() => LineSides.Name(Roll((LineSide.Left, 40), (LineSide.Right, 20), (LineSide.Split, 40)));

        // One of the values, each as likely as its weight says among all of them.
        T Roll<T>(params ReadOnlySpan<(T Value, int Weight)> values)
        {
            int total = 0;
            foreach (var (_, weight) in values)
            {
                total += weight;
            }

            int left = chance.Next(total);
            foreach (var (value, weight) in values)
            {
                if ((left -= weight) < 0)
                {
                    return value;
                }
            }

            return values[0].Value;
        }
    }

    /// <summary>Settings with one part put into the list of its place, and out of the others.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="part">The part.</param>
    /// <param name="place">Its place; for a title only whether it shows (<see cref="CardPlaces"/>' remarks).</param>
    /// <returns>The settings with the lists rewritten.</returns>
    private static AppSettings Put(AppSettings settings, CardPart part, CardPlace place) => settings.WithCardPlaces(settings.CardPlaces.With(part, place));

    /// <summary>Settings with the places of one group's parts taken from others.</summary>
    /// <param name="into">The settings to change.</param>
    /// <param name="from">The settings to take the places from.</param>
    /// <param name="group">The group.</param>
    /// <returns>The settings with the lists rewritten.</returns>
    private static AppSettings TakeParts(AppSettings into, AppSettings from, CardPartGroup group)
    {
        var source = from.CardPlaces;
        return into.WithCardPlaces(CardParts.In(group).Aggregate(into.CardPlaces, (places, part) => places.With(part, source.Of(part))));
    }
}

/// <summary>
/// What was changed in the areas of Settings › Panel while the window is open, so Undo can take it back one step at a time: under
/// an area's examples the last change of that area, at the top of <i>What cards show</i> the last change in any of its areas
/// (CLAUDE.md §2.87; the owner's "below each example have reset and shuffle and undo").
/// </summary>
/// <remarks>
/// <para>
/// <b>Every change counts</b>, a circle like a Shuffle: the button never needs explaining, and a look built by hand is never lost
/// to a click on Shuffle or Reset.
/// </para>
/// <para>
/// A step remembers, per area it touched, that area as it was. Taking one area back leaves the rest of the step in place, so
/// "Shuffle all" can be kept but for one area, and the button at the top still takes back what is left of it.
/// </para>
/// <para>
/// Kept in memory only, one per window: closing Settings forgets it. Not thread-safe; Settings uses it on the UI thread.
/// </para>
/// </remarks>
public sealed class PanelLookHistory
{
    /// <summary>The steps, newest last: for each area a step changed, the settings from before it (only that area of them counts).</summary>
    private readonly List<Dictionary<PanelArea, AppSettings>> steps = [];

    /// <summary>Notes a change.</summary>
    /// <param name="before">The settings before it.</param>
    /// <param name="after">The settings after it.</param>
    /// <returns>Whether anything in an area changed; a change that changed nothing is no step.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public bool Note(AppSettings before, AppSettings after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var step = PanelAreas.All.Where(area => !PanelAreas.Same(before, after, area)).ToDictionary(area => area, _ => before);
        if (step.Count == 0)
        {
            return false;
        }

        steps.Add(step);
        return true;
    }

    /// <summary>Whether there is anything to take back in any of the given areas.</summary>
    /// <param name="areas">The areas a button acts on.</param>
    /// <returns><see langword="true"/> while the button should be there to press.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="areas"/> is <see langword="null"/>.</exception>
    public bool CanUndo(params IReadOnlyCollection<PanelArea> areas)
    {
        ArgumentNullException.ThrowIfNull(areas);
        return steps.Any(step => areas.Any(step.ContainsKey));
    }

    /// <summary>
    /// Takes back the newest step that touched any of the given areas, in those areas only.
    /// </summary>
    /// <param name="current">The settings now.</param>
    /// <param name="areas">The areas a button acts on.</param>
    /// <returns>The settings with them as they were before that step; <paramref name="current"/> when there is none.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public AppSettings Undo(AppSettings current, params IReadOnlyCollection<PanelArea> areas)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(areas);
        int at = steps.FindLastIndex(step => areas.Any(step.ContainsKey));
        if (at < 0)
        {
            return current;
        }

        var step = steps[at];
        var restored = current;
        bool titleTakenBack = false;
        foreach (var area in areas)
        {
            if (step.Remove(area, out var before))
            {
                restored = PanelAreas.Take(restored, before, area);
                titleTakenBack |= PanelAreas.HoldsTitlePlace(area);
            }
        }

        if (titleTakenBack)
        {
            ForgetTitlesMove(at, restored);
        }

        if (step.Count == 0)
        {
            steps.RemoveAt(at);
        }

        return restored;
    }

    /// <summary>
    /// Keeps the other area that holds the title's place (<see cref="PanelAreas.HoldsTitlePlace"/>) in step after one of the two
    /// took it back: it was taken back for both.
    /// </summary>
    /// <remarks>
    /// Without this, the other area's Undo would bring back a move of the title that is undone: its newer steps remember the
    /// title where it no longer is.
    /// </remarks>
    /// <param name="at">The step it was taken back from; what the button took back is out of it already.</param>
    /// <param name="restored">The settings now, with the title where it was before that step.</param>
    private void ForgetTitlesMove(int at, AppSettings restored)
    {
        // Every newer move of the title was taken back before this one, by one button or the other, since both look for the
        // newest. So wherever a newer step still remembers the title's place, it is the one just restored.
        foreach (var newer in steps.Skip(at + 1))
        {
            foreach (var area in newer.Keys.ToArray())
            {
                newer[area] = PanelAreas.TakeTitlePlace(newer[area], restored);
            }
        }

        // The other area stays in the step only if something else of it changed there too: the step left it as its next newer
        // change found it, or as it is now.
        foreach (var other in steps[at].Keys.Where(PanelAreas.HoldsTitlePlace).ToArray())
        {
            var after = steps.Skip(at + 1).FirstOrDefault(newer => newer.ContainsKey(other))?[other] ?? restored;
            if (PanelAreas.Same(after, steps[at][other], other))
            {
                steps[at].Remove(other);
            }
        }
    }
}
