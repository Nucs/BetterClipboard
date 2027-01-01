using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// Where a part of a card shows (Settings › Panel › What cards show, CLAUDE.md §2.87): the four sets of circles of the owner's
/// design of 2026-12-24.
/// </summary>
/// <remarks>
/// Never written as an enum: a part that is not <see cref="Above"/> is stored by its name in the list of its place
/// (<see cref="Settings.AppSettings.CardPartsBelow"/>, <see cref="Settings.AppSettings.CardPartsOnHover"/>,
/// <see cref="Settings.AppSettings.HiddenCardParts"/>), so an older version, which knows only the hidden ones, shows the others
/// where it always did.
/// </remarks>
public enum CardPlace
{
    /// <summary>
    /// On the line above the content, where every part stood before places could be chosen; for a part of the content itself
    /// (the text, a picture, an eye), simply shown. The default, and 0, so places nobody filled change nothing.
    /// </summary>
    Above,

    /// <summary>On a line below the content. Not for parts of the content itself.</summary>
    Below,

    /// <summary>
    /// Only on the card the user is on: the one under the mouse, or the one the arrow keys reached. The part shows inside the
    /// card, never as a tooltip (the owner: "On hover doesn't mean shown as tooltip. means it shows inside the row content");
    /// where exactly is <see cref="CardCaption"/>'s and <see cref="CardLayout"/>'s rule, which never moves what already shows.
    /// </summary>
    OnHover,

    /// <summary>Nowhere on the card. The text viewer's header, the search and screen readers still know the part.</summary>
    Hidden,
}

/// <summary>
/// Where every part of a card stands: a small value every card holds, cheap to compare and to ask for each part of each card.
/// Its default value has everything above the content and shown, so places nobody filled change nothing.
/// </summary>
/// <remarks>
/// Immutable and thread-safe. The title is the odd one out: <see cref="CardPlace.Above"/> here only says that it shows, and
/// <see cref="CardArrangement.PlaceOf(CardPart)"/> says on which side, which its own place decides (<see cref="TitlePlace"/>).
/// </remarks>
public readonly record struct CardPlaces
{
    /// <summary>How many bits a part takes: enough for <see cref="CardPlace"/>'s four members.</summary>
    private const int BitsPerPart = 2;

    /// <summary>A part's bits, all set.</summary>
    private const ulong PlaceMask = (1UL << BitsPerPart) - 1;

    /// <summary>Two bits per part (the part's number times two). A <see cref="ulong"/> holds 32 parts; the tests check there is room.</summary>
    private readonly ulong bits;

    /// <summary>Creates places from their bits.</summary>
    /// <param name="bits">Two bits per part.</param>
    private CardPlaces(ulong bits) => this.bits = bits;

    /// <summary>Everything above the content and shown: how cards looked before parts could be placed, and the default.</summary>
    public static CardPlaces AsShipped => default;

    /// <summary>Where a part stands.</summary>
    /// <param name="part">The part.</param>
    /// <returns>Its place; for the title see the type's remarks.</returns>
    public CardPlace Of(CardPart part) => (CardPlace)((bits >> Shift(part)) & PlaceMask);

    /// <summary>Whether a part shows on a card nobody is on: above or below the content, not on hover and not hidden.</summary>
    /// <param name="part">The part.</param>
    /// <returns><see langword="true"/> when it shows at rest.</returns>
    public bool ShowsAtRest(CardPart part) => Of(part) is CardPlace.Above or CardPlace.Below;

    /// <summary>
    /// Whether any part waits for the user to come to its card: without one, a card looks the same at rest and under the mouse,
    /// and nothing needs to be worked out twice.
    /// </summary>
    public bool AnyOnHover
    {
        get
        {
            // OnHover is 2 (binary 10): a part's high bit without its low one, looked for in all parts at once.
            const ulong LowBits = 0x5555_5555_5555_5555;
            return ((bits >> 1) & ~bits & LowBits) != 0;
        }
    }

    /// <summary>The places with one part moved, the others as they are.</summary>
    /// <param name="part">The part.</param>
    /// <param name="place">Its new place.</param>
    /// <returns>
    /// The new places; this value is not changed. A place the part cannot have (<see cref="CardParts.CanStand"/>: text below
    /// itself) leaves it where it is, so no list a user edited by hand can make a card nobody can read. A title put below only
    /// shows: its side is its own place's (the type's remarks).
    /// </returns>
    public CardPlaces With(CardPart part, CardPlace place)
    {
        if (!CardParts.CanStand(part, place))
        {
            return this;
        }

        var stored = part == CardPart.Title && place == CardPlace.Below ? CardPlace.Above : place;
        return new((bits & ~(PlaceMask << Shift(part))) | ((ulong)stored << Shift(part)));
    }

    /// <summary>
    /// The places the settings store, read leniently: a name no part answers to, and a place its part cannot have, change
    /// nothing.
    /// </summary>
    /// <remarks>A part named in several lists (a hand-edited file) is hidden before it is on hover, and on hover before it is below.</remarks>
    /// <param name="hidden">The hidden parts' names (<see cref="Settings.AppSettings.HiddenCardParts"/>); may be <see langword="null"/>.</param>
    /// <param name="below">The names of the parts below the content (<see cref="Settings.AppSettings.CardPartsBelow"/>); may be <see langword="null"/>.</param>
    /// <param name="onHover">The names of the parts that wait for the mouse (<see cref="Settings.AppSettings.CardPartsOnHover"/>); may be <see langword="null"/>.</param>
    /// <returns>The places.</returns>
    public static CardPlaces From(IReadOnlyList<string>? hidden, IReadOnlyList<string>? below = null, IReadOnlyList<string>? onHover = null)
    {
        var places = AsShipped;

        // The strongest last: each list overwrites what the one before it said about a part.
        foreach (var (names, place) in new[] { (below, CardPlace.Below), (onHover, CardPlace.OnHover), (hidden, CardPlace.Hidden) })
        {
            foreach (var name in names ?? [])
            {
                if (CardParts.TryParse(name, out var part))
                {
                    places = places.With(part, place);
                }
            }
        }

        return places;
    }

    /// <summary>The list to store for one place: the names of the parts that stand there, in Settings' order.</summary>
    /// <param name="place">The place; <see cref="CardPlace.Above"/> has no list, since it is the default.</param>
    /// <returns>The names; empty when no part stands there.</returns>
    public string[] NamesAt(CardPlace place)
    {
        var here = this;
        return CardParts.All.Where(part => here.Of(part) == place).Select(part => part.ToString()).ToArray();
    }

    /// <summary>Where a part's bits begin.</summary>
    /// <param name="part">The part.</param>
    /// <returns>The number of bits below them.</returns>
    private static int Shift(CardPart part) => (int)part * BitsPerPart;
}
