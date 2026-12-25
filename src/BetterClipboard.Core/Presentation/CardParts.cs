namespace BetterClipboard.Core.Presentation;

/// <summary>
/// One part of a card in the panel that Settings › Panel › What cards show can hide (CLAUDE.md §2.87; issue #20). Every
/// element the card template draws belongs to exactly one of them, so nothing on a card is out of the user's reach.
/// </summary>
/// <remarks>
/// <para>
/// The owner's request of 2026-12-22: "I want coverage of all components inside a row card to be toggleable". A new element
/// in the card template therefore needs a member here, a place in <see cref="CardParts.GroupOf"/>, a label in Settings and a
/// sample card that shows it (<see cref="CardSamples"/>); the tests fail until all four are there.
/// </para>
/// <para>
/// Stored by name in <see cref="Settings.AppSettings.HiddenCardParts"/>, read leniently (<see cref="CardParts.TryParse"/>) and
/// never written as an enum, for <see cref="PanelButton"/>'s reason: a name an older version does not know would make its JSON
/// reader throw and set the whole settings file aside. Never rename a member: its stored name would stop answering, and the
/// part would show again.
/// </para>
/// </remarks>
public enum CardPart
{
    /// <summary>The icon of what the card is (text, link, picture, prompt…), at the start of its first line.</summary>
    TypeIcon,

    /// <summary>The app the copy came from ("Notepad", "Claude Code", "Unknown app").</summary>
    App,

    /// <summary>The place inside that app, where an integration knows it: a Notepad++ tab's name, a prompt's project folder.</summary>
    Document,

    /// <summary>
    /// When it was copied, sent, typed or opened ("5 min ago"). Hidden, no time shows anywhere on the card: an edit's own time
    /// goes too (<see cref="CaptionPiece.TextWithoutTime"/>).
    /// </summary>
    Time,

    /// <summary>That the text was edited after it was copied ("edited 2 min ago", "edited").</summary>
    Edited,

    /// <summary>What is worth knowing about the kind: a picture's size, the number of files, "formatted", how often it was used.</summary>
    Details,

    /// <summary>
    /// The title the user gave the card (CLAUDE.md §2.73), wherever it goes. Hidden, the card reads as it does without one: a
    /// title that shows <em>instead of</em> the app gives the app back. The title is kept, and the search still finds it.
    /// </summary>
    Title,

    /// <summary>The page with a pencil on a card whose edit was left unsaved; the draft itself is kept whatever this says.</summary>
    UnsavedEdit,

    /// <summary>The icons of the groups the card is in.</summary>
    Groups,

    /// <summary>The pin of a pinned card.</summary>
    Pin,

    /// <summary>The copied text itself (also a link, a file list, a prompt, a command).</summary>
    Text,

    /// <summary>The thin "⋯" line under a text the card shows only the start of.</summary>
    MoreLine,

    /// <summary>The eye that opens such a text whole; F3 and the card menu's View open it without the eye.</summary>
    TextEye,

    /// <summary>A copied picture's thumbnail. Hidden, it is not read from the store either.</summary>
    Picture,

    /// <summary>The eye on a picture; the card menu's View opens the picture without it.</summary>
    PictureEye,

    /// <summary>The round sample of a copied color.</summary>
    Color,

    /// <summary>A copied color's code ("#E07A5F"), next to its sample.</summary>
    ColorCode,
}

/// <summary>
/// The three groups Settings lists the parts of a card in, each under a box that shows or hides the whole group at once: issue
/// #20's "option to hide the card header" is one click on <see cref="FirstLine"/>.
/// </summary>
/// <remarks>Never stored: a group is only a way to change its parts together.</remarks>
public enum CardPartGroup
{
    /// <summary>Where the copy came from and when: the card's first line.</summary>
    FirstLine,

    /// <summary>
    /// What the user put on the card: its title, its groups, its pin, an unsaved edit. A group of its own, so hiding the first
    /// line never takes away marks the user set; with the first line gone they stand beside the content
    /// (<see cref="CardLayout.MarksBesideContent"/>).
    /// </summary>
    Added,

    /// <summary>The copied content, and what lies on it.</summary>
    Content,
}

/// <summary>
/// Which parts a card shows: a small value every card holds, cheap to compare and to ask for each part of each card. Its
/// default value shows everything, so a set nobody filled hides nothing.
/// </summary>
/// <remarks>Immutable and thread-safe. Made from the stored names once per settings change (<see cref="FromHidden"/>).</remarks>
public readonly record struct CardPartSet
{
    /// <summary>One bit per hidden part (bit = the member's number). A <see cref="uint"/> holds 32 parts; the tests check there is room.</summary>
    private readonly uint hidden;

    /// <summary>Creates a set from its bits.</summary>
    /// <param name="hidden">One bit per hidden part.</param>
    private CardPartSet(uint hidden) => this.hidden = hidden;

    /// <summary>Everything shows: how cards looked before parts could be hidden, and the default.</summary>
    public static CardPartSet Everything => default;

    /// <summary>Whether cards show a part.</summary>
    /// <param name="part">The part.</param>
    /// <returns><see langword="true"/> unless it is hidden.</returns>
    public bool Shows(CardPart part) => (hidden & Bit(part)) == 0;

    /// <summary>The set with one part shown or hidden, the others as they are.</summary>
    /// <param name="part">The part.</param>
    /// <param name="shown">Whether it shows.</param>
    /// <returns>The new set; this value is not changed.</returns>
    public CardPartSet With(CardPart part, bool shown) => new(shown ? hidden & ~Bit(part) : hidden | Bit(part));

    /// <summary>
    /// The set that hides the parts named in <paramref name="names"/> (<see cref="Settings.AppSettings.HiddenCardParts"/>), read
    /// leniently: a name no part answers to hides nothing.
    /// </summary>
    /// <param name="names">The stored names (may be <see langword="null"/> or hold <see langword="null"/>).</param>
    /// <returns>The set.</returns>
    public static CardPartSet FromHidden(IReadOnlyList<string>? names)
    {
        var set = Everything;
        foreach (var name in names ?? [])
        {
            if (CardParts.TryParse(name, out var part))
            {
                set = set.With(part, shown: false);
            }
        }

        return set;
    }

    /// <summary>A part's bit.</summary>
    /// <param name="part">The part.</param>
    /// <returns>A value with that one bit set.</returns>
    private static uint Bit(CardPart part) => 1u << (int)part;
}

/// <summary>
/// Rules for <see cref="Settings.AppSettings.HiddenCardParts"/>: the parts in Settings' order, the group of each, reading a
/// stored name, keeping the list canonical, and what a tick or a group's box does to it (CLAUDE.md §2.87).
/// </summary>
/// <remarks>Pure and thread-safe, so the rules are unit-tested; the panel and Settings only apply them.</remarks>
public static class CardParts
{
    /// <summary>
    /// Every part, in the order Settings lists them: each group's parts together, the first line's as they stand on a card.
    /// Also the order the hidden ones are stored in.
    /// </summary>
    public static IReadOnlyList<CardPart> All { get; } = Enum.GetValues<CardPart>();

    /// <summary>Settings' groups, from left to right.</summary>
    public static IReadOnlyList<CardPartGroup> Groups { get; } = Enum.GetValues<CardPartGroup>();

    /// <summary>The group Settings lists a part in.</summary>
    /// <param name="part">The part.</param>
    /// <returns>Its group.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="part"/> is no member: a new one needs its group here.</exception>
    public static CardPartGroup GroupOf(CardPart part) => part switch
    {
        CardPart.TypeIcon or CardPart.App or CardPart.Document or CardPart.Time or CardPart.Edited or CardPart.Details => CardPartGroup.FirstLine,
        CardPart.Title or CardPart.UnsavedEdit or CardPart.Groups or CardPart.Pin => CardPartGroup.Added,
        CardPart.Text or CardPart.MoreLine or CardPart.TextEye or CardPart.Picture or CardPart.PictureEye or CardPart.Color or CardPart.ColorCode => CardPartGroup.Content,
        _ => throw new ArgumentOutOfRangeException(nameof(part), part, "No group for it."),
    };

    /// <summary>A group's parts, in Settings' order.</summary>
    /// <param name="group">The group.</param>
    /// <returns>Its parts; empty for a value that is no group.</returns>
    public static IReadOnlyList<CardPart> In(CardPartGroup group) => All.Where(part => GroupOf(part) == group).ToArray();

    /// <summary>
    /// Reads a stored part name: a <see cref="CardPart"/> member's name, ignoring case and surrounding spaces.
    /// </summary>
    /// <remarks>
    /// Names only, compared one by one, as <see cref="PanelButtons.TryParse"/> does for buttons:
    /// <see cref="Enum.TryParse{TEnum}(string, bool, out TEnum)"/> would also take numbers ("3", and "99", which is no part at
    /// all) and comma-separated lists, neither of which this app writes.
    /// </remarks>
    /// <param name="name">The stored name; may be <see langword="null"/> or anything a hand-edited file holds.</param>
    /// <param name="part">The part; <see cref="CardPart.TypeIcon"/> when the name is unknown (check the result).</param>
    /// <returns><see langword="true"/> when the name is a part's (never an exception).</returns>
    public static bool TryParse(string? name, out CardPart part)
    {
        var trimmed = name?.Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            foreach (var candidate in All)
            {
                if (string.Equals(candidate.ToString(), trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    part = candidate;
                    return true;
                }
            }
        }

        part = CardPart.TypeIcon;
        return false;
    }

    /// <summary>
    /// The canonical form of a stored list of hidden parts: the known names, spelled as their member, each once, in Settings'
    /// order (<see cref="All"/>).
    /// </summary>
    /// <remarks>
    /// Idempotent, since <see cref="Settings.AppSettings.Normalize"/> runs on every load and save. A name no part answers to (a
    /// part of a newer version, a typo in a hand-edited file, a blank) is dropped: the cost is that a newer version's part
    /// shows again after an older version saved the file, never a broken file.
    /// </remarks>
    /// <param name="names">The stored names (may be <see langword="null"/> or hold <see langword="null"/>).</param>
    /// <returns>The known names, canonical, distinct and in Settings' order.</returns>
    public static string[] Normalize(IReadOnlyList<string>? names) => ToHidden(CardPartSet.FromHidden(names));

    /// <summary>The list to store for a set: the hidden parts' names, in Settings' order; empty while everything shows.</summary>
    /// <param name="set">The set.</param>
    /// <returns>The names (<see cref="Settings.AppSettings.HiddenCardParts"/>).</returns>
    public static string[] ToHidden(CardPartSet set) => All.Where(part => !set.Shows(part)).Select(part => part.ToString()).ToArray();

    /// <summary>The hidden list after Settings showed or hid one part, the rest kept, canonical.</summary>
    /// <param name="hidden">The stored names (may be <see langword="null"/>).</param>
    /// <param name="part">The part the user ticked or unticked.</param>
    /// <param name="shown">Whether it should show.</param>
    /// <returns>The new list, normalized (<see cref="Normalize"/>).</returns>
    public static string[] WithShown(IReadOnlyList<string>? hidden, CardPart part, bool shown) =>
        ToHidden(CardPartSet.FromHidden(hidden).With(part, shown));

    /// <summary>The hidden list after a group's box showed or hid all of its parts, the other groups kept, canonical.</summary>
    /// <param name="hidden">The stored names (may be <see langword="null"/>).</param>
    /// <param name="group">The group whose box the user ticked or unticked.</param>
    /// <param name="shown">Whether its parts should show.</param>
    /// <returns>The new list, normalized (<see cref="Normalize"/>).</returns>
    public static string[] WithShown(IReadOnlyList<string>? hidden, CardPartGroup group, bool shown)
    {
        var set = CardPartSet.FromHidden(hidden);
        foreach (var part in In(group))
        {
            set = set.With(part, shown);
        }

        return ToHidden(set);
    }

    /// <summary>What a group's box shows: ticked, empty, or the dash of a box that stands for a mix.</summary>
    /// <param name="set">The parts cards show.</param>
    /// <param name="group">The group.</param>
    /// <returns><see langword="true"/> when all of its parts show, <see langword="false"/> when none does, <see langword="null"/> for some.</returns>
    public static bool? StateOf(CardPartSet set, CardPartGroup group)
    {
        var parts = In(group);
        int shown = parts.Count(set.Shows);
        return shown == parts.Count ? true : shown == 0 ? false : null;
    }
}
