namespace BetterClipboard.Core.Presentation;

/// <summary>
/// One part of a card in the panel that Settings › Panel › What cards show can place or hide (<see cref="CardPlace"/>,
/// CLAUDE.md §2.87; issue #20). Every element the card template draws belongs to exactly one of them, so nothing on a card is
/// out of the user's reach.
/// </summary>
/// <remarks>
/// <para>
/// The owner's request of 2026-12-22: "I want coverage of all components inside a row card to be toggleable". A new element
/// in the card template therefore needs a member here, a place in <see cref="CardParts.GroupOf"/>, a label in Settings and a
/// sample card that shows it (<see cref="CardSamples"/>); the tests fail until all four are there.
/// </para>
/// <para>
/// Stored by name in the list of its place (<see cref="Settings.AppSettings.HiddenCardParts"/>,
/// <see cref="Settings.AppSettings.CardPartsBelow"/>, <see cref="Settings.AppSettings.CardPartsOnHover"/>), read leniently
/// (<see cref="CardParts.TryParse"/>) and never written as an enum, for <see cref="PanelButton"/>'s reason: a name an older
/// version does not know would make its JSON reader throw and set the whole settings file aside. Never rename a member: its
/// stored name would stop answering, and the part would go back to where it ships.
/// </para>
/// </remarks>
public enum CardPart
{
    /// <summary>The icon of what the card is (text, link, picture, prompt…), at the start of the line it stands on.</summary>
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
/// The tables Settings lists the parts in (Settings › Panel › What cards show), each with a row of circles that moves all of
/// its parts at once. The owner's own ask, hiding the app and the time, is one click on the first.
/// </summary>
public enum CardPartGroup
{
    /// <summary>
    /// What says where the copy came from and when: the type icon and the words. Named "First line" until its parts could stand
    /// below the content too (2026-12-24).
    /// </summary>
    Copy,

    /// <summary>What the user added to the card: a title, an unsaved edit, groups, the pin.</summary>
    Added,

    /// <summary>The copied content, and what lies on it.</summary>
    Content,
}

/// <summary>
/// The parts in Settings' order, the table each is in, the places each can have, and reading a stored name (CLAUDE.md §2.87).
/// </summary>
/// <remarks>Pure and thread-safe, so the rules are unit-tested; the panel and Settings only apply them.</remarks>
public static class CardParts
{
    /// <summary>
    /// Every part, in the order Settings lists them: each group's parts together, the words as they ship on a card.
    /// Also the order the lists of a place are stored in (<see cref="CardPlaces.NamesAt"/>).
    /// </summary>
    public static IReadOnlyList<CardPart> All { get; } = Enum.GetValues<CardPart>();

    /// <summary>Settings' groups, from top to bottom.</summary>
    public static IReadOnlyList<CardPartGroup> Groups { get; } = Enum.GetValues<CardPartGroup>();

    /// <summary>The group Settings lists a part in.</summary>
    /// <param name="part">The part.</param>
    /// <returns>Its group.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="part"/> is no member: a new one needs its group here.</exception>
    public static CardPartGroup GroupOf(CardPart part) => part switch
    {
        CardPart.TypeIcon or CardPart.App or CardPart.Document or CardPart.Time or CardPart.Edited or CardPart.Details => CardPartGroup.Copy,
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
    /// Whether a part can have a place: the words, the icons and the title all four; the two eyes can show, wait for the mouse or
    /// be hidden; the rest of the content can show or be hidden.
    /// </summary>
    /// <remarks>
    /// A text or a picture that came with the mouse would open and close the card under it, and nothing would be left to know it
    /// by at rest; the dotted line says that there is more, which a mouse is not needed for.
    /// </remarks>
    /// <param name="part">The part.</param>
    /// <param name="place">The place.</param>
    /// <returns><see langword="true"/> when Settings offers it.</returns>
    public static bool CanStand(CardPart part, CardPlace place) => place switch
    {
        CardPlace.Above or CardPlace.Hidden => true,
        CardPlace.Below => GroupOf(part) != CardPartGroup.Content,
        CardPlace.OnHover => GroupOf(part) != CardPartGroup.Content || part is CardPart.TextEye or CardPart.PictureEye,
        _ => false,
    };
}
