namespace BetterClipboard.Core.Presentation;

/// <summary>
/// The cards the user selected in the panel to use together, in the order they selected them: the order they are pasted in and
/// the numbers the cards show. Changed with Explorer's selection keys (CLAUDE.md §2.94): Ctrl selects a card or takes it out,
/// Shift selects the run of cards from the anchor, Ctrl and Shift together add that run.
/// </summary>
/// <remarks>
/// <para>
/// Immutable and free of UI types, so the rules are unit-tested; the panel keeps one instance and replaces it on every change.
/// Every operation that changes nothing returns the same instance, so a caller can tell by reference that no card needs a new
/// number. Whoever took <see cref="Cards"/> for a paste keeps them, whatever the user selects meanwhile.
/// </para>
/// <para>
/// <b>Not the current card.</b> The row the arrow keys and the mouse are on is the list's own selection, it is there all the time
/// and says what Enter pastes. This is a second, deliberate choice: empty until the user makes it.
/// </para>
/// <para>
/// <b>Cards, not rows.</b> A selected card stays selected when the list stops showing it (another tab, a search, a page a reload
/// dropped), and it is found again by its <see cref="CardKey"/> when it comes back. That is why every run is made from the list
/// shown at that moment: it lets go of cards the user sees outside the run, never of cards they cannot see.
/// </para>
/// <para>
/// <b>The anchor</b> (<see cref="Anchor"/>) is where a run starts: the card selected or taken out last without Shift, as in
/// Explorer. It stays while runs are made from it, so several Shift+clicks pivot on one card. It goes with the last selected
/// card, and when its own card is deleted.
/// </para>
/// </remarks>
public sealed class CardSelection
{
    /// <summary>The selected cards in the order they were selected, each once (never handed out: <see cref="Cards"/> is a view).</summary>
    private readonly ChosenCard[] cards;

    /// <summary>Every selected card's number, 1 for the one selected first: asked for every row the list shows.</summary>
    private readonly Dictionary<CardKey, int> numbers;

    /// <summary>Creates a selection from cards that are known to be each there once.</summary>
    /// <param name="cards">The cards in order, owned by the new instance from now on.</param>
    /// <param name="anchor">Where the next run starts; ignored (kept as <see langword="null"/>) when no card is selected.</param>
    private CardSelection(ChosenCard[] cards, CardKey? anchor)
    {
        this.cards = cards;
        numbers = new Dictionary<CardKey, int>(cards.Length);
        for (int i = 0; i < cards.Length; i++)
        {
            numbers.Add(cards[i].Key, i + 1);
        }

        Cards = Array.AsReadOnly(cards);
        Anchor = cards.Length == 0 ? null : anchor;
    }

    /// <summary>
    /// Whether Del asks before it deletes: for several cards, and for a single one the list does not show. That one went without a
    /// sign while the user looked at another card (7 of 7 in the QA of 2026-12-25).
    /// </summary>
    /// <param name="selected">How many cards are selected.</param>
    /// <param name="notShown">How many of them the list does not show (<see cref="CountOutside"/>).</param>
    /// <returns><see langword="false"/> for the one card the user sees.</returns>
    public static bool AsksBeforeDeleting(int selected, int notShown) => selected > 1 || notShown > 0;

    /// <summary>Nothing is selected: a click pastes, and the keys act on the current card.</summary>
    public static CardSelection None { get; } = new([], null);

    /// <summary>The selected cards in the order they were selected, which is the order they are pasted in.</summary>
    public IReadOnlyList<ChosenCard> Cards { get; }

    /// <summary>How many cards are selected.</summary>
    public int Count => cards.Length;

    /// <summary>Whether nothing is selected.</summary>
    public bool IsEmpty => cards.Length == 0;

    /// <summary>
    /// The card a run starts from; <see langword="null"/> while nothing is selected, or after that card was deleted. It need not
    /// be selected: taking a card out makes it the anchor too, as in Explorer.
    /// </summary>
    public CardKey? Anchor { get; }

    /// <summary>Whether a card is selected.</summary>
    /// <param name="key">The card's key.</param>
    /// <returns><see langword="true"/> when it is one of <see cref="Cards"/>.</returns>
    public bool Contains(CardKey key) => numbers.ContainsKey(key);

    /// <summary>The number a card shows: its place in the order of selecting, and so in the paste.</summary>
    /// <param name="key">The card's key.</param>
    /// <returns>1 for the card selected first; 0 when the card is not selected.</returns>
    public int NumberOf(CardKey key) => numbers.GetValueOrDefault(key);

    /// <summary>
    /// How many selected cards a list does not show. The user cannot see their numbers there, so whatever acts on all of them
    /// says how many there are.
    /// </summary>
    /// <param name="shown">The keys of the cards the list shows, in any order.</param>
    /// <returns>The number of selected cards that are not among them.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="shown"/> is <see langword="null"/>.</exception>
    public int CountOutside(IEnumerable<CardKey> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);

        // Asked at every load, almost always with nothing selected: then the rows need not be looked at.
        return IsEmpty ? 0 : Count - shown.Where(Contains).Distinct().Count();
    }

    /// <summary>
    /// Selects a card as the last one, or takes it out: Ctrl+click, Ctrl+Space, the menu's <em>Select</em>, and a plain click
    /// while cards are selected. The numbers after a card that leaves close up.
    /// </summary>
    /// <param name="card">The card.</param>
    /// <returns>The new selection with that card as its anchor; <see cref="None"/> when it was the only one selected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="card"/> is <see langword="null"/>.</exception>
    public CardSelection Toggle(ChosenCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var key = card.Key;
        return Contains(key) ? Create(cards.Where(other => other.Key != key), key) : Create(cards.Append(card), key);
    }

    /// <summary>
    /// Selects the run of cards from the anchor to a card, the anchor first whichever way the run goes: Shift+click, and Shift
    /// with the keys that move through the rows.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Of the cards the list shows only the run is selected afterwards; selected cards it does not show stay, in front of the
    /// run, in the order they had. With <paramref name="add"/> nothing is let go: the run's cards that are not selected yet
    /// follow the others.
    /// </para>
    /// <para>
    /// <b>Without an anchor in the list</b> (it stands in another tab, it was deleted, nothing is selected) the run starts at
    /// <paramref name="from"/>, or is the card alone, and is added in any case: the user cannot see what the run would have
    /// started from, so nothing they selected may go. The start is the anchor from then on.
    /// </para>
    /// </remarks>
    /// <param name="shown">The cards the list shows, from top to bottom.</param>
    /// <param name="to">The card the run ends at: the one clicked, or the row the keys moved to.</param>
    /// <param name="add">Ctrl is held as well: keep every card that is selected.</param>
    /// <param name="from">
    /// Where the run starts when the anchor is not in the list: the row the keys leave. <see langword="null"/> for a click, which
    /// starts at the clicked card.
    /// </param>
    /// <returns>
    /// The new selection; this instance when the run is what was selected already, or when the list does not show
    /// <paramref name="to"/> (a card that left it while the click was on its way).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="shown"/> is <see langword="null"/>.</exception>
    public CardSelection SelectRun(IReadOnlyList<ChosenCard> shown, CardKey to, bool add = false, CardKey? from = null)
    {
        ArgumentNullException.ThrowIfNull(shown);
        var places = new Dictionary<CardKey, int>(shown.Count);
        for (int i = 0; i < shown.Count; i++)
        {
            places.TryAdd(shown[i].Key, i);
        }

        if (!places.TryGetValue(to, out int end))
        {
            return this;
        }

        if (Anchor is not { } anchor || !places.TryGetValue(anchor, out int start))
        {
            add = true;
            if (from is not { } row || !places.TryGetValue(row, out start))
            {
                start = end;
            }
        }

        // The kept cards first, then the run in its direction: the numbers of cards the user cannot see never change, and those
        // of the run count from the anchor.
        List<ChosenCard> selected = [.. add ? cards : cards.Where(card => !places.ContainsKey(card.Key))];
        var taken = selected.Select(card => card.Key).ToHashSet();
        int step = end < start ? -1 : 1;
        for (int i = start; i != end + step; i += step)
        {
            if (taken.Add(shown[i].Key))
            {
                selected.Add(shown[i]);
            }
        }

        return Create(selected, shown[start].Key);
    }

    /// <summary>
    /// Takes cards out because they are gone (deleted, forgotten), not because the user let them go: the anchor stays where it
    /// is, unless its own card is among them.
    /// </summary>
    /// <param name="gone">The keys of the cards that are gone; keys that are not selected are ignored.</param>
    /// <returns>The selection without them; <see cref="None"/> when none is left; this instance when it held none of them.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gone"/> is <see langword="null"/>.</exception>
    public CardSelection Without(IEnumerable<CardKey> gone)
    {
        ArgumentNullException.ThrowIfNull(gone);
        if (IsEmpty)
        {
            return this;
        }

        var left = gone.ToHashSet();
        return Create(cards.Where(card => !left.Contains(card.Key)), Anchor is { } anchor && left.Contains(anchor) ? null : Anchor);
    }

    /// <summary>
    /// Puts another card in a selected card's place, with its number: a live card (a file opened in Everything, a command, a
    /// prompt) that was just kept in the history is a stored entry from now on, and the tab shows that one instead of it.
    /// </summary>
    /// <remarks>
    /// Footgun avoided: without it the entry would come into the tab without a number, while the selection still counted the
    /// live card it was made from.
    /// </remarks>
    /// <param name="key">The selected card's key.</param>
    /// <param name="card">The card that takes its place. Selected already by itself, it keeps its own place and the other leaves.</param>
    /// <returns>The new selection; this instance when no card with that key is selected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="card"/> is <see langword="null"/>.</exception>
    public CardSelection Replace(CardKey key, ChosenCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        int number = NumberOf(key);
        if (number == 0)
        {
            return this;
        }

        CardKey? anchor = Anchor == key ? card.Key : Anchor;
        if (card.Key != key && Contains(card.Key))
        {
            return Create(cards.Where(other => other.Key != key), anchor);
        }

        ChosenCard[] changed = [.. cards];
        changed[number - 1] = card;
        return new CardSelection(changed, anchor);
    }

    /// <summary>
    /// Follows live cards that were kept in the history since they were selected, whatever kept them (a pin, a group, a title, a
    /// paste of that card alone): their tab shows the stored entry in the live card's place from then on, so that one is selected
    /// now, with the same number.
    /// </summary>
    /// <param name="shown">The cards the list shows, just loaded.</param>
    /// <param name="isFromHere">
    /// Whether a live card comes from the tab shown. An entry with the same content in another tab is somebody's copy, not this
    /// card.
    /// </param>
    /// <returns>The new selection; this instance when no live card of the tab was replaced.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="shown"/> or <paramref name="isFromHere"/> is <see langword="null"/>.</exception>
    public CardSelection FollowKept(IReadOnlyList<ChosenCard> shown, Func<ChosenCard, bool> isFromHere)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(isFromHere);
        ChosenCard[] live = [.. cards.Where(card => !card.IsStored && isFromHere(card))];
        if (live.Length == 0)
        {
            return this;
        }

        // A live card that is still listed was not replaced, whatever else has its content. One that is neither listed nor
        // replaced is on a page that is not loaded yet, or hidden by a search: it stays as it is.
        var listed = shown.Where(card => !card.IsStored).Select(card => card.Key).ToHashSet();
        var entries = new Dictionary<string, ChosenCard>(StringComparer.Ordinal);
        foreach (var card in shown.Where(card => card.IsStored))
        {
            entries.TryAdd(card.Entry.ContentHash, card);
        }

        var selection = this;
        foreach (var card in live)
        {
            if (!listed.Contains(card.Key) && entries.TryGetValue(card.Entry.ContentHash, out var kept))
            {
                selection = selection.Replace(card.Key, kept);
            }
        }

        return selection;
    }

    /// <summary>
    /// Takes over what a load or a change of the history brought for cards that are selected (pinned now, in a group, edited), so
    /// that what is done with all of them later goes by how they are, not by how they were when they were selected.
    /// </summary>
    /// <param name="newer">The cards as they are now; cards that are not selected are ignored.</param>
    /// <returns>The same cards in the same order; this instance when nothing about them is new.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="newer"/> is <see langword="null"/>.</exception>
    public CardSelection Refresh(IEnumerable<ChosenCard> newer)
    {
        ArgumentNullException.ThrowIfNull(newer);
        if (IsEmpty)
        {
            return this;
        }

        ChosenCard[]? changed = null;
        foreach (var card in newer)
        {
            if (NumberOf(card.Key) is > 0 and var number && (changed ?? cards)[number - 1] != card)
            {
                (changed ??= [.. cards])[number - 1] = card;
            }
        }

        return changed is null ? this : new CardSelection(changed, Anchor);
    }

    /// <summary>Makes a selection of these cards, or hands back what there is when it is the same.</summary>
    /// <param name="selected">The cards in order, each once.</param>
    /// <param name="anchor">Where the next run starts.</param>
    /// <returns>The selection; <see cref="None"/> without cards; this instance for the same cards, order and anchor.</returns>
    private CardSelection Create(IEnumerable<ChosenCard> selected, CardKey? anchor)
    {
        ChosenCard[] next = [.. selected];
        return next.Length == 0 ? None
            : anchor == Anchor && next.Select(card => card.Key).SequenceEqual(cards.Select(card => card.Key)) ? this
            : new CardSelection(next, anchor);
    }
}
