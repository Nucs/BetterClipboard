using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The rules of selecting several cards (<see cref="CardSelection"/>): the order, the anchor, what a run lets go of and what it
/// keeps, and what becomes of cards that are deleted, kept or changed meanwhile.
/// </summary>
public class CardSelectionTests
{
    /// <summary>
    /// What is stored or used goes to the top of its list, so the oldest goes first: by the time of the last use, and by the row
    /// where times are the same or unknown (a shell's commands). Live cards count downwards from -1, stored ones upwards.
    /// </summary>
    [Fact]
    public void OldestFirst_BringsCardsOutAsTheListHadThem()
    {
        var noon = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        ChosenCard[] list =
        [
            new(new ClipEntry { Id = -1, LastUsedUtc = noon }),
            new(new ClipEntry { Id = -2, LastUsedUtc = noon }),
            new(new ClipEntry { Id = 9, LastUsedUtc = noon.AddMinutes(-1) }),
            new(new ClipEntry { Id = 4, LastUsedUtc = noon.AddMinutes(-1) }),
            new(new ClipEntry { Id = 12, LastUsedUtc = noon.AddMinutes(-2) }),
        ];
        ChosenCard[] chosen = [list[2], list[0], list[4], list[1], list[3]];
        Assert.Equal(list.Reverse().Select(card => card.Entry.Id), chosen.OldestFirst(card => card).Select(card => card.Entry.Id));
    }

    /// <summary>The cards the list shows in most tests, by id from top to bottom.</summary>
    private static readonly IReadOnlyList<ChosenCard> Shown = Cards(1, 2, 3, 4, 5, 6);

    /// <summary>Nothing is selected at first: no number, no anchor, and nothing outside any list.</summary>
    [Fact]
    public void None_IsEmpty()
    {
        Assert.True(CardSelection.None.IsEmpty);
        Assert.Empty(CardSelection.None.Cards);
        Assert.Equal(0, CardSelection.None.Count);
        Assert.Null(CardSelection.None.Anchor);
        Assert.Equal(0, CardSelection.None.NumberOf(Card(1).Key));
        Assert.Equal(0, CardSelection.None.CountOutside([Card(1).Key]));
    }

    /// <summary>Ctrl+click selects one card after the other: the order of selecting is the order of the numbers, not the list's.</summary>
    [Fact]
    public void Toggle_SelectsInTheOrderOfTheClicks()
    {
        var selection = CardSelection.None.Toggle(Card(4)).Toggle(Card(1)).Toggle(Card(6));

        AssertSelected(selection, 4, 1, 6);
        Assert.Equal(1, selection.NumberOf(Card(4).Key));
        Assert.Equal(2, selection.NumberOf(Card(1).Key));
        Assert.Equal(3, selection.NumberOf(Card(6).Key));
        Assert.Equal(0, selection.NumberOf(Card(2).Key));
        Assert.Equal(Card(6).Key, selection.Anchor);
    }

    /// <summary>A card taken out closes the gap in the numbers, and is the anchor all the same, as in Explorer.</summary>
    [Fact]
    public void Toggle_TakesACardOut_AndTheNumbersCloseUp()
    {
        var selection = CardSelection.None.Toggle(Card(4)).Toggle(Card(1)).Toggle(Card(6)).Toggle(Card(1));

        AssertSelected(selection, 4, 6);
        Assert.Equal(2, selection.NumberOf(Card(6).Key));
        Assert.False(selection.Contains(Card(1).Key));
        Assert.Equal(Card(1).Key, selection.Anchor);
    }

    /// <summary>The last card taken out ends the selection, its anchor with it: the next click pastes again.</summary>
    [Fact]
    public void Toggle_OfTheOnlyCard_EndsTheSelection() =>
        Assert.Same(CardSelection.None, CardSelection.None.Toggle(Card(4)).Toggle(Card(4)));

    /// <summary>A card selected again after it was taken out comes last.</summary>
    [Fact]
    public void Toggle_BackIn_ComesLast() =>
        AssertSelected(CardSelection.None.Toggle(Card(1)).Toggle(Card(2)).Toggle(Card(1)).Toggle(Card(1)), 2, 1);

    /// <summary>A run counts from the anchor in its own direction, downwards and upwards.</summary>
    /// <param name="to">The card clicked with Shift; the anchor is card 3.</param>
    /// <param name="expected">The ids in the order they must be selected.</param>
    [Theory]
    [InlineData(6, new long[] { 3, 4, 5, 6 })]
    [InlineData(1, new long[] { 3, 2, 1 })]
    [InlineData(3, new long[] { 3 })]
    public void Run_CountsFromTheAnchor(long to, long[] expected)
    {
        var selection = CardSelection.None.Toggle(Card(3)).SelectRun(Shown, Card(to).Key);

        AssertSelected(selection, expected);
        Assert.Equal(Card(3).Key, selection.Anchor);
    }

    /// <summary>Several Shift+clicks pivot on the same anchor: each run replaces the one before, also on the other side.</summary>
    [Fact]
    public void Runs_PivotOnTheAnchor()
    {
        var down = CardSelection.None.Toggle(Card(3)).SelectRun(Shown, Card(6).Key);
        var shorter = down.SelectRun(Shown, Card(4).Key);
        var up = shorter.SelectRun(Shown, Card(1).Key);

        AssertSelected(shorter, 3, 4);
        AssertSelected(up, 3, 2, 1);
        Assert.Equal(Card(3).Key, up.Anchor);
    }

    /// <summary>A run lets go of the shown cards outside it, also of those selected one by one before.</summary>
    [Fact]
    public void Run_LetsGoOfShownCardsOutsideIt()
    {
        var selection = CardSelection.None.Toggle(Card(1)).Toggle(Card(6)).Toggle(Card(3)).SelectRun(Shown, Card(4).Key);

        AssertSelected(selection, 3, 4);
    }

    /// <summary>
    /// A run keeps the cards the list does not show, in front and in their order: the user selected them in another tab and cannot
    /// see that a click here would drop them.
    /// </summary>
    [Fact]
    public void Run_KeepsCardsTheListDoesNotShow()
    {
        var elsewhere = CardSelection.None.Toggle(Card(20)).Toggle(Card(2)).Toggle(Card(10)).Toggle(Card(4));

        var selection = elsewhere.SelectRun(Shown, Card(6).Key);

        AssertSelected(selection, 20, 10, 4, 5, 6);
        Assert.Equal(2, selection.CountOutside(Shown.Select(card => card.Key)));
    }

    /// <summary>Ctrl+Shift adds the run: what is selected keeps its place and number, only the missing cards follow.</summary>
    [Fact]
    public void AddedRun_LetsNothingGo()
    {
        var selection = CardSelection.None.Toggle(Card(1)).Toggle(Card(5)).Toggle(Card(3)).SelectRun(Shown, Card(6).Key, add: true);

        AssertSelected(selection, 1, 5, 3, 4, 6);
        Assert.Equal(Card(3).Key, selection.Anchor);
    }

    /// <summary>
    /// The anchor is a card the list does not show (selected in another tab): the clicked card is added, nothing goes, and the
    /// next Shift+click runs from it.
    /// </summary>
    [Fact]
    public void Run_WithAnAnchorElsewhere_AddsTheCardAndStartsThere()
    {
        var before = CardSelection.None.Toggle(Card(2)).Toggle(Card(20));

        var added = before.SelectRun(Shown, Card(4).Key);
        var run = added.SelectRun(Shown, Card(6).Key);

        AssertSelected(added, 2, 20, 4);
        Assert.Equal(Card(4).Key, added.Anchor);

        // Card 2 is in view and outside the run, card 20 is not in view.
        AssertSelected(run, 20, 4, 5, 6);
    }

    /// <summary>The first Ctrl+Shift+click, with nothing selected, selects the card.</summary>
    [Fact]
    public void Run_WithNothingSelected_SelectsTheCard()
    {
        var selection = CardSelection.None.SelectRun(Shown, Card(4).Key, add: true);

        AssertSelected(selection, 4);
        Assert.Equal(Card(4).Key, selection.Anchor);
    }

    /// <summary>Shift+Down with nothing selected: the row the keys leave is the anchor and is selected too.</summary>
    [Fact]
    public void KeyRun_StartsAtTheRowTheKeysLeave()
    {
        var first = CardSelection.None.SelectRun(Shown, Card(3).Key, from: Card(2).Key);
        var second = first.SelectRun(Shown, Card(4).Key, from: Card(3).Key);
        var back = second.SelectRun(Shown, Card(3).Key, from: Card(4).Key).SelectRun(Shown, Card(2).Key, from: Card(3).Key).SelectRun(Shown, Card(1).Key, from: Card(2).Key);

        AssertSelected(first, 2, 3);
        AssertSelected(second, 2, 3, 4);
        AssertSelected(back, 2, 1);
        Assert.Equal(Card(2).Key, back.Anchor);
    }

    /// <summary>With an anchor in the list the row the keys leave does not matter: Ctrl+Space, a few rows down, Shift+Down.</summary>
    [Fact]
    public void KeyRun_StartsAtTheAnchorWhileTheListShowsIt() =>
        AssertSelected(CardSelection.None.Toggle(Card(1)).SelectRun(Shown, Card(4).Key, from: Card(3).Key), 1, 2, 3, 4);

    /// <summary>
    /// The keys in another tab than the anchor's: the run starts at the row they leave and is added. A start the list does not
    /// show either leaves the card alone.
    /// </summary>
    [Fact]
    public void KeyRun_WithoutAnAnchorInTheList_IsAdded()
    {
        var elsewhere = CardSelection.None.Toggle(Card(6)).Toggle(Card(20));

        AssertSelected(elsewhere.SelectRun(Shown, Card(3).Key, from: Card(2).Key), 6, 20, 2, 3);
        AssertSelected(elsewhere.SelectRun(Shown, Card(3).Key, from: Card(30).Key), 6, 20, 3);
    }

    /// <summary>The anchor may be a card just taken out: the run from it selects it again, as in Explorer.</summary>
    [Fact]
    public void Run_FromACardTakenOut_TakesItBackIn()
    {
        var selection = CardSelection.None.Toggle(Card(1)).Toggle(Card(3)).Toggle(Card(3)).SelectRun(Shown, Card(5).Key);

        AssertSelected(selection, 3, 4, 5);
    }

    /// <summary>A click on a card that left the list meanwhile, and a run that is selected already, change nothing.</summary>
    [Fact]
    public void Run_ThatChangesNothing_IsTheSameInstance()
    {
        var selection = CardSelection.None.Toggle(Card(2)).SelectRun(Shown, Card(4).Key);

        Assert.Same(selection, selection.SelectRun(Shown, Card(30).Key));
        Assert.Same(selection, selection.SelectRun(Shown, Card(4).Key));
        Assert.Same(selection, selection.SelectRun(Shown, Card(3).Key, add: true));
        Assert.Same(selection, selection.SelectRun([], Card(4).Key));
    }

    /// <summary>A deleted card leaves the selection; the anchor goes only with its own card, and then a click starts anew.</summary>
    [Fact]
    public void Without_TakesDeletedCardsOut()
    {
        var selection = CardSelection.None.Toggle(Card(1)).Toggle(Card(2)).Toggle(Card(3));

        var other = selection.Without([Card(1).Key, Card(30).Key]);
        var anchor = selection.Without([Card(3).Key]);

        AssertSelected(other, 2, 3);
        Assert.Equal(Card(3).Key, other.Anchor);
        AssertSelected(anchor, 1, 2);
        Assert.Null(anchor.Anchor);
        AssertSelected(anchor.SelectRun(Shown, Card(5).Key), 1, 2, 5);
    }

    /// <summary>Deleting nothing selected is no change; deleting all of it ends the selection.</summary>
    [Fact]
    public void Without_KnowsWhenNothingChanged()
    {
        var selection = CardSelection.None.Toggle(Card(1)).Toggle(Card(2));

        Assert.Same(selection, selection.Without([]));
        Assert.Same(selection, selection.Without([Card(9).Key]));
        Assert.Same(CardSelection.None, selection.Without([Card(2).Key, Card(1).Key]));
        Assert.Same(CardSelection.None, CardSelection.None.Without([Card(1).Key]));
    }

    /// <summary>
    /// An anchor that is no longer selected (taken out by the user) is gone too once its card is deleted, although no selected
    /// card leaves.
    /// </summary>
    [Fact]
    public void Without_DropsAnAnchorThatWasNotSelected()
    {
        var selection = CardSelection.None.Toggle(Card(1)).Toggle(Card(2)).Toggle(Card(2));

        Assert.Equal(Card(2).Key, selection.Anchor);
        Assert.Null(selection.Without([Card(2).Key]).Anchor);
    }

    /// <summary>A live card that is kept becomes the stored entry, in its place, with its number and as the anchor.</summary>
    [Fact]
    public void Replace_PutsTheKeptEntryInTheLiveCardsPlace()
    {
        var live = LiveCard("BC-TEST-a", -1);
        var selection = CardSelection.None.Toggle(Card(1)).Toggle(live).Toggle(Card(2)).Toggle(live).Toggle(live);
        AssertSelected(selection, 1, 2, -1);

        var kept = selection.Replace(live.Key, Card(40));

        AssertSelected(kept, 1, 2, 40);
        Assert.Equal(Card(40).Key, kept.Anchor);
        Assert.False(kept.Contains(live.Key));
        Assert.Same(selection, selection.Replace(LiveCard("BC-TEST-b", -2).Key, Card(41)));
    }

    /// <summary>The entry a live card is kept as was selected by itself: it is one card now, where it stood.</summary>
    [Fact]
    public void Replace_ByACardThatIsSelected_LeavesOne()
    {
        var live = LiveCard("BC-TEST-a", -1);
        var selection = CardSelection.None.Toggle(Card(40)).Toggle(Card(1)).Toggle(live);

        var kept = selection.Replace(live.Key, Card(40));

        AssertSelected(kept, 40, 1);
        Assert.Equal(Card(40).Key, kept.Anchor);
    }

    /// <summary>
    /// A live card that was kept is followed to the entry its tab shows in its place, by its content. Not while the live card is
    /// still listed, not when it is not there for another reason (a search, a page not loaded yet), and not to a copy with the
    /// same content in a tab the live card does not come from.
    /// </summary>
    [Fact]
    public void FollowKept_GoesToTheEntryInTheLiveCardsPlace()
    {
        var live = LiveCard("BC-TEST-a", -1);
        var other = LiveCard("BC-TEST-b", -2);
        var kept = new ChosenCard(new ClipEntry { Id = 40, ContentHash = live.Entry.ContentHash });
        var selection = CardSelection.None.Toggle(Card(1)).Toggle(live).Toggle(other);

        var followed = selection.FollowKept([kept, other, Card(3)], _ => true);

        AssertSelected(followed, 1, 40, -2);
        Assert.Same(kept, followed.Cards[1]);
        Assert.Equal(other.Key, followed.Anchor);

        Assert.Same(selection, selection.FollowKept([live, kept, other], _ => true));
        Assert.Same(selection, selection.FollowKept([Card(3)], _ => true));
        Assert.Same(selection, selection.FollowKept([kept], _ => false));
        Assert.Same(CardSelection.None, CardSelection.None.FollowKept([kept], _ => true));
    }

    /// <summary>A selected card's newer snapshot takes the older one's place, wherever it comes from; nothing else moves.</summary>
    [Fact]
    public void Refresh_TakesOverHowTheCardsAreNow()
    {
        var selection = CardSelection.None.Toggle(Card(1)).Toggle(Card(2)).Toggle(Card(3));
        var pinned = new ChosenCard(new ClipEntry { Id = 2, ContentHash = "BC-TEST-2", IsPinned = true });

        var refreshed = selection.Refresh([Card(9), pinned]);

        AssertSelected(refreshed, 1, 2, 3);
        Assert.Same(pinned, refreshed.Cards[1]);
        Assert.Equal(selection.Anchor, refreshed.Anchor);
        Assert.Same(refreshed, refreshed.Refresh([Card(9), pinned]));
        Assert.Same(CardSelection.None, CardSelection.None.Refresh([pinned]));
    }

    /// <summary>A live card is found again in the next load, which gave it another id.</summary>
    [Fact]
    public void LiveCard_StaysSelectedAcrossALoad()
    {
        var selection = CardSelection.None.Toggle(LiveCard("BC-TEST-a", -1)).Toggle(Card(1));
        var again = LiveCard("BC-TEST-a", -7);

        Assert.Equal(1, selection.NumberOf(again.Key));
        Assert.Same(again, selection.Refresh([again]).Cards[0]);
        AssertSelected(selection.Toggle(again), 1);
    }

    /// <summary>How many selected cards a list does not show, whatever else it shows and however often.</summary>
    [Fact]
    public void CountOutside_CountsWhatTheListDoesNotShow()
    {
        var selection = CardSelection.None.Toggle(Card(1)).Toggle(Card(20)).Toggle(Card(30));

        Assert.Equal(2, selection.CountOutside(Shown.Select(card => card.Key)));
        Assert.Equal(0, selection.CountOutside([Card(30).Key, Card(1).Key, Card(1).Key, Card(20).Key, Card(5).Key]));
        Assert.Equal(3, selection.CountOutside([]));
    }

    /// <summary>What a paste took stays what it took: the list cannot be changed, and a later click makes another instance.</summary>
    [Fact]
    public void Cards_AreASnapshot()
    {
        var selection = CardSelection.None.Toggle(Card(1)).Toggle(Card(2));
        var taken = selection.Cards;

        _ = selection.Toggle(Card(1)).Toggle(Card(3));

        Assert.Equal([1, 2], taken.Select(card => card.Entry.Id));
        Assert.Throws<NotSupportedException>(() => ((IList<ChosenCard>)taken)[0] = Card(9));
    }

    /// <summary>
    /// Any mix of clicks, keys, deletions and tabs, thousands of them: no card is there twice, every number is the card's place,
    /// a run ends with every card between its ends selected, and no run ever drops a card the list does not show.
    /// </summary>
    [Fact]
    public void AnyMixOfActions_KeepsTheRules()
    {
        var random = new Random(19);
        ChosenCard[] all = [.. Enumerable.Range(1, 12).Select(id => Card(id)), LiveCard("BC-TEST-a", -1), LiveCard("BC-TEST-b", -2)];
        var selection = CardSelection.None;
        for (int step = 0; step < 20_000; step++)
        {
            // A tab: any part of the cards, in any order.
            ChosenCard[] shown = [.. all.Where(_ => random.Next(3) > 0).OrderBy(_ => random.Next())];
            if (shown.Length == 0)
            {
                continue;
            }

            var card = shown[random.Next(shown.Length)];
            var row = shown[random.Next(shown.Length)];
            var before = selection;
            switch (random.Next(6))
            {
                case 0:
                    selection = before.Toggle(card);
                    Assert.NotEqual(before.Contains(card.Key), selection.Contains(card.Key));
                    break;
                case 1:
                    selection = before.Without([card.Key]);
                    Assert.False(selection.Contains(card.Key));
                    break;
                default:
                    bool add = random.Next(2) == 0;
                    selection = before.SelectRun(shown, card.Key, add, random.Next(2) == 0 ? row.Key : null);
                    var hidden = before.Cards.Where(other => !shown.Contains(other)).ToArray();
                    Assert.Equal(hidden, selection.Cards.Where(other => !shown.Contains(other)));
                    int start = Array.FindIndex(shown, other => other.Key == selection.Anchor);
                    int end = Array.IndexOf(shown, card);
                    Assert.All(shown[Math.Min(start, end)..(Math.Max(start, end) + 1)], other => Assert.True(selection.Contains(other.Key)));
                    if (add)
                    {
                        Assert.Equal(before.Cards, selection.Cards.Take(before.Count));
                    }

                    break;
            }

            Assert.Equal(selection.Count, selection.Cards.Select(other => other.Key).Distinct().Count());
            Assert.All(selection.Cards.Index(), place => Assert.Equal(place.Index + 1, selection.NumberOf(place.Item.Key)));
            Assert.Equal(selection.IsEmpty, ReferenceEquals(selection, CardSelection.None));
        }
    }

    /// <summary>A forgotten argument is an error, not an empty list.</summary>
    [Fact]
    public void NullArguments_AreRefused()
    {
        Assert.Throws<ArgumentNullException>(() => CardSelection.None.Toggle(null!));
        Assert.Throws<ArgumentNullException>(() => CardSelection.None.SelectRun(null!, Card(1).Key));
        Assert.Throws<ArgumentNullException>(() => CardSelection.None.Without(null!));
        Assert.Throws<ArgumentNullException>(() => CardSelection.None.Replace(Card(1).Key, null!));
        Assert.Throws<ArgumentNullException>(() => CardSelection.None.FollowKept(null!, _ => true));
        Assert.Throws<ArgumentNullException>(() => CardSelection.None.FollowKept([], null!));
        Assert.Throws<ArgumentNullException>(() => CardSelection.None.Refresh(null!));
        Assert.Throws<ArgumentNullException>(() => CardSelection.None.CountOutside(null!));
    }

    /// <summary>Compares a selection with the ids it must hold, in order, and its numbers with their places.</summary>
    /// <param name="selection">The selection.</param>
    /// <param name="ids">The ids, the card selected first in front.</param>
    private static void AssertSelected(CardSelection selection, params long[] ids)
    {
        Assert.Equal(ids, selection.Cards.Select(card => card.Entry.Id));
        Assert.Equal(ids.Length, selection.Count);
        Assert.Equal(Enumerable.Range(1, ids.Length), selection.Cards.Select(card => selection.NumberOf(card.Key)));
    }

    /// <summary>Stored cards by id.</summary>
    /// <param name="ids">The ids.</param>
    /// <returns>The cards, in the same order.</returns>
    private static ChosenCard[] Cards(params long[] ids) => [.. ids.Select(Card)];

    /// <summary>A stored card.</summary>
    /// <param name="id">Its entry's id.</param>
    /// <returns>A new card each time, equal by its key only, as every load makes them.</returns>
    private static ChosenCard Card(long id) => new(new ClipEntry { Id = id, ContentHash = $"BC-TEST-{id}" });

    /// <summary>The card of a file opened in Everything, which is not stored.</summary>
    /// <param name="name">The file's name.</param>
    /// <param name="id">The negative id the load gave it.</param>
    /// <returns>The card.</returns>
    private static ChosenCard LiveCard(string name, long id)
    {
        var pick = new EverythingPick($@"C:\BC-TEST\{name}.txt", false, null, null, 1, null);
        return new ChosenCard(new ClipEntry { Id = id, Kind = ClipKind.Files, ContentHash = pick.FilesHash }, Pick: pick);
    }
}

/// <summary>What a click on a card does (<see cref="CardClick"/>): the table of issue #19, line by line.</summary>
public class CardClickTests
{
    /// <summary>While nothing is selected every click but those with Ctrl does what it did before cards could be selected.</summary>
    /// <param name="ctrl">Ctrl is held.</param>
    /// <param name="shift">Shift is held.</param>
    /// <param name="isPicture">The card is a picture.</param>
    /// <param name="expected">What the click does.</param>
    [Theory]
    [InlineData(false, false, false, CardClickAction.Paste)]
    [InlineData(false, false, true, CardClickAction.Paste)]
    [InlineData(false, true, false, CardClickAction.PasteAsText)]
    [InlineData(false, true, true, CardClickAction.Toggle)]
    [InlineData(true, false, false, CardClickAction.Toggle)]
    [InlineData(true, false, true, CardClickAction.Toggle)]
    [InlineData(true, true, false, CardClickAction.AddRun)]
    [InlineData(true, true, true, CardClickAction.AddRun)]
    public void NothingSelected(bool ctrl, bool shift, bool isPicture, CardClickAction expected) =>
        Assert.Equal(expected, CardClick.ActionFor(ctrl, shift, selecting: false, isPicture));

    /// <summary>While cards are selected no click pastes, whatever is held and whatever the card is.</summary>
    /// <param name="ctrl">Ctrl is held.</param>
    /// <param name="shift">Shift is held.</param>
    /// <param name="expected">What the click does.</param>
    [Theory]
    [InlineData(false, false, CardClickAction.Toggle)]
    [InlineData(false, true, CardClickAction.SelectRun)]
    [InlineData(true, false, CardClickAction.Toggle)]
    [InlineData(true, true, CardClickAction.AddRun)]
    public void CardsSelected(bool ctrl, bool shift, CardClickAction expected)
    {
        Assert.Equal(expected, CardClick.ActionFor(ctrl, shift, selecting: true, isPicture: false));
        Assert.Equal(expected, CardClick.ActionFor(ctrl, shift, selecting: true, isPicture: true));
    }

    /// <summary>
    /// Del asks for several cards and for one the list does not show: a picture selected in Images was deleted without a sign while the
    /// user looked at a text (found in the QA of 2026-12-25). The one card in view goes at once, as it always did.
    /// </summary>
    /// <param name="selected">How many cards are selected.</param>
    /// <param name="notShown">How many of them the list does not show.</param>
    /// <param name="asks">Whether Del asks.</param>
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, true)]
    [InlineData(2, 0, true)]
    [InlineData(5, 3, true)]
    public void Del_AsksUnlessTheUserSeesTheCard(int selected, int notShown, bool asks) =>
        Assert.Equal(asks, CardSelection.AsksBeforeDeleting(selected, notShown));

    /// <summary>
    /// A double click on the only selected card takes it out and selects it again; its second click pasted the card before. A click on
    /// another card, or a later one, is a click of its own.
    /// </summary>
    /// <param name="sameCard">Whether it is on the card that was taken out.</param>
    /// <param name="milliseconds">How long ago that was.</param>
    /// <param name="goesOn">Whether it still selects.</param>
    [Theory]
    [InlineData(true, 90, true)]
    [InlineData(true, 500, true)]
    [InlineData(true, 501, false)]
    [InlineData(false, 90, false)]
    public void TheSecondClickOfADoubleClick_StillSelects(bool sameCard, int milliseconds, bool goesOn) =>
        Assert.Equal(goesOn, CardClick.GoesOnSelecting(sameCard, TimeSpan.FromMilliseconds(milliseconds), TimeSpan.FromMilliseconds(500)));

    /// <summary>
    /// A click on the open peek of a picture or a text counts for the card whenever it chooses, and never pastes a picture: what
    /// counts through the peek is always a change of the selection. For a text, Shift pastes it as plain text, as on the card.
    /// </summary>
    /// <param name="ctrl">Ctrl is held.</param>
    /// <param name="shift">Shift is held.</param>
    /// <param name="selecting">Cards are selected.</param>
    /// <param name="counts">Whether the click counts.</param>
    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(true, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, true, true, true)]
    public void ThroughThePeek(bool ctrl, bool shift, bool selecting, bool counts)
    {
        Assert.Equal(counts, CardClick.CountsThroughPeek(ctrl, shift, selecting));
        var action = CardClick.ActionFor(ctrl, shift, selecting, isPicture: true);
        Assert.Equal(counts, action is not (CardClickAction.Paste or CardClickAction.PasteAsText));
    }
}
