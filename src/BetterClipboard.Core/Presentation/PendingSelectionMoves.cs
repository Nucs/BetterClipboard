namespace BetterClipboard.Core.Presentation;

/// <summary>One move of the list's selection a key asked for: Up or Down (one row), Page Up or Page Down (a page).</summary>
/// <param name="Delta">Rows to move: negative is up (<see cref="PanelNavigation.PageStep"/> rows for a page key).</param>
/// <param name="IsRepeat">
/// Whether the key repeated because it was held down: a held key stops at an edge instead of crossing it
/// (<see cref="PanelNavigation.MoveInList"/>), and that holds for a move replayed later too.
/// </param>
/// <param name="Cards">
/// What the key does to the selected cards. It waits with the move: Shift may be up again by the time the results show, and a
/// card is selected among the results, never in the list they replace.
/// </param>
public readonly record struct SelectionMove(int Delta, bool IsRepeat, MoveSelection Cards = MoveSelection.None);

/// <summary>
/// Up, Down, Page Up and Page Down pressed while the panel's list did not show the search box's text yet — a typed change
/// waiting out <see cref="SearchDelay.AfterTyping"/>, or its search still loading — kept in order with the text they were
/// pressed for, until the reload that brings that text's results replays them (CLAUDE.md §2.76).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why they wait:</b> every load arms its own card (the first match, or the newest copy below the pins), so a move made in
/// the old list was undone a moment later by the reload of the text typed just before it. Replayed after that reload, the
/// moves start from the armed match: "type, Down, Enter" pastes the second match, as the user meant.
/// </para>
/// <para>
/// <b>Batches:</b> the moves of one search text form a batch. A move pressed for another text (the user typed on after the
/// keys) starts a new batch and drops the old one: its moves were meant for a list that will never show. Batch numbers only
/// grow, also across <see cref="Clear"/>, so a late <see cref="Drop"/> of an old batch never touches a newer one.
/// </para>
/// <para>Not thread-safe: the panel's UI thread only.</para>
/// </remarks>
public sealed class PendingSelectionMoves
{
    /// <summary>The waiting moves, in the order the keys were pressed.</summary>
    private readonly List<SelectionMove> moves = [];

    /// <summary>The search text the waiting moves were pressed for; <see langword="null"/> while none waits.</summary>
    private string? searchText;

    /// <summary>
    /// Whether moves wait. While they do, a new move must wait behind them whatever the list shows by then, or it would act
    /// before the keys pressed earlier.
    /// </summary>
    public bool HasMoves => moves.Count > 0;

    /// <summary>
    /// The number of the current batch: 0 before the first move, then one more for every batch started by
    /// <see cref="Add"/>. A caller that waits for a batch's search keeps it to <see cref="Drop"/> exactly that batch.
    /// </summary>
    public int Batch { get; private set; }

    /// <summary>
    /// Adds a move pressed while the list did not show <paramref name="text"/> yet. When the waiting moves were pressed for
    /// another text, they are dropped first and a new batch starts.
    /// </summary>
    /// <param name="move">The move.</param>
    /// <param name="text">The search box's text when the key was pressed.</param>
    /// <returns>
    /// <see langword="true"/> when this move started a new batch (<see cref="Batch"/> is its number): its caller starts the
    /// wait for the search that replays it. <see langword="false"/> when it joined the waiting batch, whose wait runs already.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public bool Add(SelectionMove move, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        bool newBatch = moves.Count == 0 || !string.Equals(searchText, text, StringComparison.Ordinal);
        if (newBatch)
        {
            // Pressed for another text: the user typed on after the earlier keys, which were meant for the old list.
            moves.Clear();
            searchText = text;
            Batch++;
        }

        moves.Add(move);
        return newBatch;
    }

    /// <summary>
    /// Takes the waiting moves now that the list shows <paramref name="shownText"/>'s results: all of them, in order, when
    /// they were pressed for that text. None when they were pressed for another text (the user typed on since): those are
    /// dropped. Either way none waits afterwards.
    /// </summary>
    /// <param name="shownText">The search text whose results the list now shows.</param>
    /// <returns>The moves to replay, oldest first; empty when none waited or they were meant for another text.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="shownText"/> is <see langword="null"/>.</exception>
    public IReadOnlyList<SelectionMove> TakeFor(string shownText)
    {
        ArgumentNullException.ThrowIfNull(shownText);
        if (moves.Count == 0)
        {
            return [];
        }

        SelectionMove[] taken = string.Equals(searchText, shownText, StringComparison.Ordinal) ? [.. moves] : [];
        Clear();
        return taken;
    }

    /// <summary>
    /// Drops what still waits of batch <paramref name="batch"/>: its search ended without the reload that replays it (more
    /// typing superseded it, it failed, the panel went away), and a later reload of the same text must not move the selection
    /// by surprise. A newer batch is left alone.
    /// </summary>
    /// <param name="batch">The batch number <see cref="Batch"/> gave when the batch started.</param>
    public void Drop(int batch)
    {
        if (batch == Batch)
        {
            Clear();
        }
    }

    /// <summary>Drops every waiting move (the panel went away, or opens for a new use). The batch numbering goes on.</summary>
    public void Clear()
    {
        moves.Clear();
        searchText = null;
    }
}
