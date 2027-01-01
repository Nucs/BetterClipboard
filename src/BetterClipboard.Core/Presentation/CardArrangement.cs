using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Presentation;

/// <summary>Where the words of one of a card's lines stand (Settings › Panel › What cards show › The lines, CLAUDE.md §2.87).</summary>
/// <remarks>
/// Stored by name (<see cref="LineSides.Name"/>) and read leniently (<see cref="LineSides.Parse"/>), never written as an enum: a
/// name an older version does not know would make its JSON reader throw and set the whole settings file aside.
/// </remarks>
public enum LineSide
{
    /// <summary>From the left, as every line did before the choice; the default.</summary>
    Left,

    /// <summary>Against the card's right edge, before the marks when they stand on the line.</summary>
    Right,

    /// <summary>The time (with the edit's) at the right edge, everything else from the left: the app here, "5 min ago" there.</summary>
    Split,
}

/// <summary>Reading and writing <see cref="LineSide"/> in the settings file.</summary>
public static class LineSides
{
    /// <summary>The side's name as the settings file stores it.</summary>
    /// <param name="side">The side.</param>
    /// <returns>"Left", "Right" or "Split"; the default's name for a value that is no side.</returns>
    public static string Name(LineSide side) => (Enum.IsDefined(side) ? side : LineSide.Left).ToString();

    /// <summary>
    /// Reads a side's name, ignoring case and surrounding spaces. Names only: <see cref="Enum.TryParse{TEnum}(string, bool, out
    /// TEnum)"/> would also take numbers and lists, which this app never writes.
    /// </summary>
    /// <param name="name">The stored name; may be <see langword="null"/> or anything a hand-edited file holds.</param>
    /// <returns>The side; <see cref="LineSide.Left"/> for a blank or unknown name (never an exception).</returns>
    public static LineSide Parse(string? name) =>
        Enum.GetValues<LineSide>().FirstOrDefault(side => string.Equals(side.ToString(), name?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The order of the words on a card's lines (Settings › Panel › What cards show › The lines, CLAUDE.md §2.87): the app, the
/// document, the time, the edit and the details, each before those that come after it on whichever line it stands.
/// </summary>
/// <remarks>
/// Compares by value, so a card asked to take the order it has does nothing. Immutable and thread-safe. The type icon always
/// starts its line and the marks end it, whatever the order; the title has places of its own (<see cref="TitlePlace"/>).
/// </remarks>
public sealed class CardWordOrder : IEquatable<CardWordOrder>
{
    /// <summary>The parts that are words, in the order they always had.</summary>
    public static IReadOnlyList<CardPart> Words { get; } = [CardPart.App, CardPart.Document, CardPart.Time, CardPart.Edited, CardPart.Details];

    /// <summary>The order cards always had.</summary>
    public static CardWordOrder AsShipped { get; } = new([.. Words]);

    /// <summary>All words, each once, in this order.</summary>
    private readonly CardPart[] order;

    /// <summary>Creates an order from a complete list.</summary>
    /// <param name="order">Every word once.</param>
    private CardWordOrder(CardPart[] order) => this.order = order;

    /// <summary>The words in this order.</summary>
    public IReadOnlyList<CardPart> Parts => order;

    /// <summary>
    /// The order the settings store, read leniently: known words in their stored order, each once, then the ones it does not
    /// name where they always stood (a word a later version adds, or a list a user cut by hand).
    /// </summary>
    /// <param name="names">The stored names (<see cref="Settings.AppSettings.CardWordOrder"/>); may be <see langword="null"/> or hold anything.</param>
    /// <returns>The order; <see cref="AsShipped"/>, the very object, when nothing differs from it.</returns>
    public static CardWordOrder From(IReadOnlyList<string>? names)
    {
        var known = Known(names);
        if (known.Count == 0)
        {
            return AsShipped;
        }

        var order = known.Concat(Words.Where(word => !known.Contains(word))).ToArray();
        return order.SequenceEqual(Words) ? AsShipped : new CardWordOrder(order);
    }

    /// <summary>
    /// The canonical form of a stored order: complete and spelled as the members, or empty for the order cards ship with, so
    /// "nothing chosen" is stored as nothing. Idempotent, since the settings are normalized at every load and save.
    /// </summary>
    /// <param name="names">The stored names (may be <see langword="null"/>).</param>
    /// <returns>The names to store.</returns>
    public static string[] Normalize(IReadOnlyList<string>? names) => From(names).ToNames();

    /// <summary>The names to store for this order; empty for the one cards ship with.</summary>
    /// <returns>The names (<see cref="Settings.AppSettings.CardWordOrder"/>).</returns>
    public string[] ToNames() => ReferenceEquals(this, AsShipped) ? [] : order.Select(word => word.ToString()).ToArray();

    /// <summary>The order with one word moved past its neighbor (the chips' arrows in Settings).</summary>
    /// <param name="word">The word.</param>
    /// <param name="later"><see langword="true"/> to move it one place on, <see langword="false"/> one place back.</param>
    /// <returns>The new order; this one when the word already stands at that end, or is no word.</returns>
    public CardWordOrder Move(CardPart word, bool later)
    {
        int from = Array.IndexOf(order, word), to = from + (later ? 1 : -1);
        if (from < 0 || to < 0 || to >= order.Length)
        {
            return this;
        }

        var moved = order.ToArray();
        (moved[from], moved[to]) = (moved[to], moved[from]);
        return moved.SequenceEqual(Words) ? AsShipped : new CardWordOrder(moved);
    }

    /// <summary>An order of the caller's making (Shuffle).</summary>
    /// <param name="words">Every word once, in any order.</param>
    /// <returns>The order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="words"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="words"/> does not hold every word exactly once.</exception>
    public static CardWordOrder Of(IReadOnlyList<CardPart> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        if (words.Count != Words.Count || !Words.All(words.Contains))
        {
            throw new ArgumentException("An order names every word once.", nameof(words));
        }

        return words.SequenceEqual(Words) ? AsShipped : new CardWordOrder([.. words]);
    }

    /// <summary>A word's place in the order.</summary>
    /// <param name="part">The part.</param>
    /// <returns>0 for the first; behind them all for a part that is no word.</returns>
    public int RankOf(CardPart part) => Array.IndexOf(order, part) is var at and >= 0 ? at : order.Length;

    /// <inheritdoc/>
    public bool Equals(CardWordOrder? other) => ReferenceEquals(this, other) || (other is not null && order.AsSpan().SequenceEqual(other.order));

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as CardWordOrder);

    /// <inheritdoc/>
    public override int GetHashCode() => order.Aggregate(17, (hash, word) => (hash * 31) + (int)word);

    /// <summary>The words of a stored list, each once, in its order.</summary>
    /// <param name="names">The stored names.</param>
    /// <returns>The known ones.</returns>
    private static List<CardPart> Known(IReadOnlyList<string>? names)
    {
        var known = new List<CardPart>(Words.Count);
        foreach (var name in names ?? [])
        {
            if (CardParts.TryParse(name, out var part) && Words.Contains(part) && !known.Contains(part))
            {
                known.Add(part);
            }
        }

        return known;
    }
}

/// <summary>
/// Everything Settings › Panel says about how a card is laid out (CLAUDE.md §2.87): where each part stands, the order of the
/// words, the side of each line, and where titles go. One value for all cards, made once per settings change
/// (<see cref="Settings.AppSettings.CardArrangement"/>) and handed to each card.
/// </summary>
/// <param name="Places">Where each part stands.</param>
/// <param name="Order">The order of the words on a line.</param>
/// <param name="AboveSide">The side of the line above the content.</param>
/// <param name="BelowSide">The side of the line below the content.</param>
/// <param name="TitlePlace">Where a title goes that has no place of its own (<see cref="CardTitle.Place"/>).</param>
public sealed record CardArrangement(CardPlaces Places, CardWordOrder Order, LineSide AboveSide, LineSide BelowSide, TitlePlace TitlePlace)
{
    /// <summary>
    /// How cards look out of the box, and how they looked before any of it could be chosen. Also what shows a card whole where
    /// the panel's choices do not count: the text viewer's header.
    /// </summary>
    public static CardArrangement AsShipped { get; } =
        new(CardPlaces.AsShipped, CardWordOrder.AsShipped, LineSide.Left, LineSide.Left, CardTitles.DefaultPlace);

    /// <summary>
    /// Where a part stands, the title included: a title that shows stands on the side its place is on, so Settings' circles say
    /// the same of it as of every other part.
    /// </summary>
    /// <param name="part">The part.</param>
    /// <returns>Its place.</returns>
    public CardPlace PlaceOf(CardPart part) =>
        part == CardPart.Title && Places.Of(part) == CardPlace.Above && CardTitles.IsBelow(TitlePlace) ? CardPlace.Below : Places.Of(part);

    /// <summary>
    /// What a group's own row of circles shows: the place all of its parts share, or none for a mix, as a box shows a dash.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <returns>The place, or <see langword="null"/>.</returns>
    public CardPlace? PlaceOf(CardPartGroup group)
    {
        var places = CardParts.In(group).Select(PlaceOf).Distinct().ToArray();
        return places.Length == 1 ? places[0] : null;
    }

    /// <summary>The side of one of the two lines.</summary>
    /// <param name="below">Whether the line below the content is meant.</param>
    /// <returns>Its side.</returns>
    public LineSide SideOf(bool below) => below ? BelowSide : AboveSide;
}
