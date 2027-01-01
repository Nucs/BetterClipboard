using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for the search's wait (CLAUDE.md §2.76): the list follows the search text 0.4 s after its last change, a key that
/// needs the results either awaits the latest load or makes the search run now, and the arrow keys pressed meanwhile are
/// kept in order with the text they were pressed for until the reload of that text replays them.
/// </summary>
public sealed class SearchDelayTests
{
    /// <summary>The wait is the owner's 0.4 s: Settings' search box waits as long, so both read this one value.</summary>
    [Fact]
    public void AfterTyping_IsFourTenthsOfASecond() =>
        Assert.Equal(TimeSpan.FromMilliseconds(400), SearchDelay.AfterTyping);

    /// <summary>
    /// The cases of "does the list not show the box's text yet": a typed change waiting always counts; otherwise only the
    /// text the list shows, compared as typed (ordinal: "Abc" is another search than "abc" while match case is on).
    /// </summary>
    public static TheoryData<bool, string?, string, bool> PendingCases => new()
    {
        // Shown already, nothing waits: the arrow keys act at once.
        { false, "abc", "abc", false },
        { false, "", "", false },

        // A typed change still waits, also back to the text shown (a letter typed and erased within the wait).
        { true, "abc", "abc", true },
        { true, "ab", "abc", true },

        // Its search loads, or failed without showing anything.
        { false, "ab", "abc", true },
        { false, "abc", "Abc", true },
        { false, "abc ", "abc", true },

        // Before the first load the list shows nothing of any text.
        { false, null, "", true },
        { false, null, "abc", true },
    };

    /// <summary>Each case answers as its note says.</summary>
    /// <param name="waiting">Whether the latest load still waits out the delay.</param>
    /// <param name="shown">The text whose results the list shows.</param>
    /// <param name="current">The box's text.</param>
    /// <param name="expected">Whether the search is pending.</param>
    [Theory]
    [MemberData(nameof(PendingCases))]
    public void IsPending_FollowsTheRule(bool waiting, string? shown, string current, bool expected) =>
        Assert.Equal(expected, SearchDelay.IsPending(waiting, shown, current));

    /// <summary>
    /// The cases of a key that needs the results (Enter, the arrow keys): it cuts a wait short, awaits a load that shows or
    /// searches the box's text, and searches again when nothing does.
    /// </summary>
    public static TheoryData<bool, string?, string?, bool, string, SearchSettle> SettleCases => new()
    {
        // A typed change waits: the wait is cut short, whatever else is known.
        { true, "abc", null, true, "abcd", SearchSettle.SearchNow },
        { true, "abc", null, false, "abc", SearchSettle.SearchNow },

        // Shown already: the latest load (a tab switch, a history change) is awaited, running or not.
        { false, "abc", "abc", false, "abc", SearchSettle.AwaitLatestLoad },
        { false, "abc", "abc", true, "abc", SearchSettle.AwaitLatestLoad },

        // The 2026-10-09 case: "delta" typed, Enter at once. Its search runs already: awaited, never started twice.
        { false, "", "delta", true, "delta", SearchSettle.AwaitLatestLoad },

        // The running load searches an older text (more was typed since, with the reload suppressed): search now.
        { false, "", "delt", true, "delta", SearchSettle.SearchNow },

        // The latest load finished without showing the text (it failed): searched again, as Enter always did.
        { false, "", "delta", false, "delta", SearchSettle.SearchNow },

        // Never loaded at all.
        { false, null, null, false, "", SearchSettle.SearchNow },
    };

    /// <summary>Each case decides as its note says.</summary>
    /// <param name="waiting">Whether the latest load still waits out the delay.</param>
    /// <param name="shown">The text whose results the list shows.</param>
    /// <param name="searching">The text the latest load searches, once its wait is over.</param>
    /// <param name="running">Whether the latest load has not finished.</param>
    /// <param name="current">The box's text.</param>
    /// <param name="expected">What the key does first.</param>
    [Theory]
    [MemberData(nameof(SettleCases))]
    public void Settle_FollowsTheRule(bool waiting, string? shown, string? searching, bool running, string current, SearchSettle expected) =>
        Assert.Equal(expected, SearchDelay.Settle(waiting, shown, searching, running, current));

    /// <summary>
    /// Every combination of the inputs over a few texts, against the rule written another way: awaiting the latest load is
    /// right exactly when nothing waits and the list shows the text, or the running load searches it; and a key never awaits
    /// a load while the search is pending unless that load searches the text (or the list shows it, which is no pending).
    /// </summary>
    [Fact]
    public void Settle_EveryCombination_KeepsTheInvariants()
    {
        string?[] texts = [null, "", "a", "ab", "Ab"];
        int checkedCases = 0;
        foreach (bool waiting in new[] { false, true })
        {
            foreach (string? shown in texts)
            {
                foreach (string? searching in texts)
                {
                    foreach (bool running in new[] { false, true })
                    {
                        foreach (string? current in texts)
                        {
                            if (current is null)
                            {
                                continue; // the box always has a text
                            }

                            var settle = SearchDelay.Settle(waiting, shown, searching, running, current);
                            bool shows = string.Equals(shown, current, StringComparison.Ordinal);
                            bool searches = running && string.Equals(searching, current, StringComparison.Ordinal);
                            var expected = !waiting && (shows || searches) ? SearchSettle.AwaitLatestLoad : SearchSettle.SearchNow;
                            Assert.Equal(expected, settle);

                            // Awaiting while pending is only right for a load that searches the text: anything else would
                            // leave the key acting on a list that never shows what was typed.
                            if (settle == SearchSettle.AwaitLatestLoad && SearchDelay.IsPending(waiting, shown, current))
                            {
                                Assert.True(searches);
                            }

                            checkedCases++;
                        }
                    }
                }
            }
        }

        Assert.Equal(2 * 5 * 5 * 2 * 4, checkedCases);
    }

    /// <summary>The box's text is required: a <see langword="null"/> is a caller's bug, not "no search".</summary>
    [Fact]
    public void NullCurrentText_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => SearchDelay.IsPending(false, "a", null!));
        Assert.Throws<ArgumentNullException>(() => SearchDelay.Settle(false, "a", "a", false, null!));
    }

    /// <summary>
    /// "type, Down, Down, Up" for one text: replayed in the order pressed, with each key's repeat flag, once — the reload of
    /// that text takes them all and nothing waits afterwards.
    /// </summary>
    [Fact]
    public void Moves_ForOneText_AreReplayedInOrderOnce()
    {
        var moves = new PendingSelectionMoves();
        Assert.False(moves.HasMoves);
        Assert.Equal(0, moves.Batch);

        Assert.True(moves.Add(new SelectionMove(1, false), "abc"));
        Assert.False(moves.Add(new SelectionMove(1, true), "abc"));
        Assert.False(moves.Add(new SelectionMove(-1, false), "abc"));
        Assert.True(moves.HasMoves);
        Assert.Equal(1, moves.Batch);

        Assert.Equal([new SelectionMove(1, false), new SelectionMove(1, true), new SelectionMove(-1, false)], moves.TakeFor("abc"));
        Assert.False(moves.HasMoves);
        Assert.Empty(moves.TakeFor("abc"));
    }

    /// <summary>
    /// What a move that waits does to the selected cards comes back with it, in order: "type, Shift+Down, Ctrl+Space" selects among
    /// the results, although the keys may be up by the time they show.
    /// </summary>
    [Fact]
    public void Moves_KeepWhatTheyDoToTheSelectedCards()
    {
        var moves = new PendingSelectionMoves();
        SelectionMove[] pressed =
        [
            new(1, false, MoveSelection.Run),
            new(1, true, MoveSelection.AddRun),
            new(1, false),
            new(0, false, MoveSelection.Toggle),
        ];
        foreach (var move in pressed)
        {
            moves.Add(move, "abc");
        }

        Assert.Equal(MoveSelection.None, pressed[2].Cards);
        Assert.Equal(pressed, moves.TakeFor("abc"));
    }

    /// <summary>
    /// Moves pressed for "ab", then the user typed on and pressed Down for "abc": the first batch is dropped (meant for a
    /// list that will never show), the second starts, and only it is replayed.
    /// </summary>
    [Fact]
    public void Moves_ForAnotherText_StartANewBatchAndDropTheOld()
    {
        var moves = new PendingSelectionMoves();
        moves.Add(new SelectionMove(1, false), "ab");
        moves.Add(new SelectionMove(1, false), "ab");
        Assert.True(moves.Add(new SelectionMove(PanelNavigation.PageStep, false), "abc"));
        Assert.Equal(2, moves.Batch);
        Assert.Equal([new SelectionMove(PanelNavigation.PageStep, false)], moves.TakeFor("abc"));
    }

    /// <summary>
    /// The reload shows another text than the moves were pressed for (the user typed on, no key since): the moves are
    /// dropped, not replayed on the wrong results, and the next reload of their text finds nothing either.
    /// </summary>
    [Fact]
    public void Moves_TakenForAnotherText_AreDropped()
    {
        var moves = new PendingSelectionMoves();
        moves.Add(new SelectionMove(1, false), "abc");
        Assert.Empty(moves.TakeFor("abcd"));
        Assert.False(moves.HasMoves);
        Assert.Empty(moves.TakeFor("abc"));
    }

    /// <summary>
    /// The search of a batch ended without its reload (superseded, failed, the panel went away): dropping that batch clears
    /// it; a late drop of an older batch leaves a newer one alone.
    /// </summary>
    [Fact]
    public void Drop_TouchesOnlyItsOwnBatch()
    {
        var moves = new PendingSelectionMoves();
        moves.Add(new SelectionMove(1, false), "a");
        int first = moves.Batch;
        moves.Add(new SelectionMove(-1, false), "ab");
        int second = moves.Batch;
        Assert.NotEqual(first, second);

        moves.Drop(first);
        Assert.True(moves.HasMoves);

        moves.Drop(second);
        Assert.False(moves.HasMoves);
    }

    /// <summary>
    /// <see cref="PendingSelectionMoves.Clear"/> (the panel went away, a change of tab) drops everything, but batch numbers go
    /// on: the drop that the cleared batch's wait sends at its end must not clear a batch started after the clear.
    /// </summary>
    [Fact]
    public void Clear_KeepsTheNumbering()
    {
        var moves = new PendingSelectionMoves();
        moves.Add(new SelectionMove(1, false), "a");
        int cleared = moves.Batch;
        moves.Clear();
        Assert.False(moves.HasMoves);

        Assert.True(moves.Add(new SelectionMove(1, false), "a"));
        Assert.NotEqual(cleared, moves.Batch);
        moves.Drop(cleared);
        Assert.True(moves.HasMoves);
    }

    /// <summary>The same text after a clear starts a new batch: its first move is the one that starts the new wait.</summary>
    [Fact]
    public void Add_AfterEverythingWasTaken_StartsANewBatch()
    {
        var moves = new PendingSelectionMoves();
        Assert.True(moves.Add(new SelectionMove(1, false), "a"));
        moves.TakeFor("a");
        Assert.True(moves.Add(new SelectionMove(1, false), "a"));
        Assert.Equal(2, moves.Batch);
    }

    /// <summary>Texts are required: a <see langword="null"/> is a caller's bug.</summary>
    [Fact]
    public void Moves_NullText_Throws()
    {
        var moves = new PendingSelectionMoves();
        Assert.Throws<ArgumentNullException>(() => moves.Add(new SelectionMove(1, false), null!));
        Assert.Throws<ArgumentNullException>(() => moves.TakeFor(null!));
    }

    /// <summary>
    /// Random runs of keys, typing and reloads against a plain model: a reload replays exactly the moves pressed since the
    /// last reload or text change for the text it shows, in order, and nothing else.
    /// </summary>
    [Fact]
    public void RandomRuns_ReplayExactlyTheMovesOfTheShownText()
    {
        var random = new Random(2026_12_04);
        string[] texts = ["", "a", "ab", "abc"];
        for (int run = 0; run < 2000; run++)
        {
            var moves = new PendingSelectionMoves();
            var model = new List<SelectionMove>();
            string? modelText = null;
            for (int step = 0; step < 20; step++)
            {
                string text = texts[random.Next(texts.Length)];
                if (random.Next(3) > 0)
                {
                    var move = new SelectionMove(random.Next(-3, 4), random.Next(2) == 0);
                    bool newBatch = model.Count == 0 || modelText != text;
                    if (newBatch)
                    {
                        model.Clear();
                        modelText = text;
                    }

                    model.Add(move);
                    Assert.Equal(newBatch, moves.Add(move, text));
                }
                else
                {
                    SelectionMove[] expected = modelText == text ? [.. model] : [];
                    Assert.Equal(expected, moves.TakeFor(text));
                    model.Clear();
                    modelText = null;
                }

                Assert.Equal(model.Count > 0, moves.HasMoves);
            }
        }
    }
}
