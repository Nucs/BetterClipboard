using BetterClipboard.Core.Content;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// When a paste of several cards may put its next payload on the clipboard (CLAUDE.md §2.94): too early, and the target pastes
/// the next card in place of this one.
/// </summary>
public sealed class PasteTakeRuleTests
{
    /// <summary>The target had the keys 30 ms after they were sent, in every test that does not say otherwise.</summary>
    private static readonly TimeSpan TakenAfter = Milliseconds(30);

    /// <summary>
    /// A program that reads one format after the other: each reading moves the end on, whatever order they are told in, and the
    /// limit for a target that reads nothing no longer matters.
    /// </summary>
    [Fact]
    public void AfterTheTargetsLastReading_AShortRest()
    {
        PayloadRead[] reads = [Read(12), Read(45), Read(20)];

        Assert.Equal(Milliseconds(45) + PasteTakeRule.RestAfterTarget, End(reads));
        Assert.Equal(Milliseconds(45) + PasteTakeRule.RestAfterTarget, End(reads, limit: PasteTakeRule.LimitAfterIgnored));
        Assert.Equal(Milliseconds(45) + PasteTakeRule.RestAfterTarget, End(reads, anythingUnread: false));
        Assert.True(new PayloadReadings(reads, AnythingUnread: true).WasTaken);
    }

    /// <summary>
    /// A reader Windows cannot name may be the target or not: the rest is longer, so that a target that reads right after it
    /// still finds its payload.
    /// </summary>
    [Fact]
    public void AfterAReaderWithoutAWindow_ALongerRest()
    {
        Assert.Equal(Milliseconds(12) + PasteTakeRule.RestAfterUnknown, End([Read(12, PayloadReader.Unknown)]));

        // The later end counts, not the later reading.
        Assert.Equal(Milliseconds(12) + PasteTakeRule.RestAfterUnknown, End([Read(12, PayloadReader.Unknown), Read(60)]));
        Assert.Equal(Milliseconds(200) + PasteTakeRule.RestAfterTarget, End([Read(12, PayloadReader.Unknown), Read(200)]));
        Assert.True(new PayloadReadings([Read(12, PayloadReader.Unknown)], AnythingUnread: true).WasTaken);
    }

    /// <summary>
    /// Another program's reading is not the paste. But what it asked for is on the clipboard now, and the target's own reading
    /// of that no longer shows: the target gets the time a program usually needs, whatever the limit says.
    /// </summary>
    [Fact]
    public void AnotherProgramsReading_LeavesTheTargetItsTime()
    {
        PayloadRead[] reads = [Read(12, PayloadReader.Other)];

        Assert.Equal(TakenAfter + PasteTakeRule.BlindWait, End(reads));
        Assert.Equal(TakenAfter + PasteTakeRule.BlindWait, End(reads, limit: PasteTakeRule.LimitAfterIgnored));
        Assert.Equal(TakenAfter + PasteTakeRule.BlindWait, End([], anythingUnread: false));
        Assert.Null(new PayloadReadings(reads, AnythingUnread: true).WasTaken);

        // The target's reading shows after all: another format of the same payload.
        Assert.Equal(Milliseconds(90) + PasteTakeRule.RestAfterTarget, End([.. reads, Read(90)]));
    }

    /// <summary>
    /// A target that looks at every copy (an office program) has read before the Ctrl+V came: that was not the paste, and it
    /// must not end the wait before the paste has happened.
    /// </summary>
    [Fact]
    public void AReadingBeforeTheKeys_IsNotThePaste()
    {
        Assert.Equal(TakenAfter + PasteTakeRule.BlindWait, End([Read(-35)]));
        Assert.Equal(TakenAfter + PasteTakeRule.BlindWait, End([Read(-35, PayloadReader.Unknown)]));
        Assert.Equal(Milliseconds(8) + PasteTakeRule.RestAfterTarget, End([Read(-35), Read(8)]));
        Assert.Null(new PayloadReadings([Read(-35)], AnythingUnread: true).WasTaken);
        Assert.Null(new PayloadReadings([Read(-35, PayloadReader.Unknown)], AnythingUnread: true).WasTaken);
    }

    /// <summary>
    /// A target that asks for nothing gets the limit. The time counts from when the target's thread took the keys, so a frozen
    /// one is not taken for one that has no use for them.
    /// </summary>
    [Fact]
    public void NothingRead_WaitsForTheLimit()
    {
        Assert.Equal(TakenAfter + PasteTakeRule.Limit, End([]));
        Assert.Equal(TakenAfter + PasteTakeRule.LimitWhenBusy, End([], limit: PasteTakeRule.LimitWhenBusy));
        Assert.True(End([], takenAfter: Milliseconds(900)) >= Milliseconds(900) + PasteTakeRule.Limit);
        Assert.False(new PayloadReadings([], AnythingUnread: true).WasTaken);
        Assert.Null(new PayloadReadings([], AnythingUnread: false).WasTaken);
        Assert.True(PasteTakeRule.LimitAfterIgnored < PasteTakeRule.BlindWait && PasteTakeRule.BlindWait < PasteTakeRule.Limit && PasteTakeRule.Limit < PasteTakeRule.LimitWhenBusy);
    }

    /// <summary>
    /// The patience a target gets for a class of content: some while nothing is known, much once it took such content, little
    /// once it let some pass. The last payload that could be told counts, so a target that stops taking a class (a dialog's box
    /// that has the files it wanted) costs the long wait once.
    /// </summary>
    [Fact]
    public void Patience_FollowsWhatTheTargetDid()
    {
        var habits = new TargetHabits(isBrowser: false);
        Assert.Equal(PasteTakeRule.Limit, habits.PatienceFor(PasteOffer.Text).Limit);

        habits.Note(PasteOffer.Text, new PayloadReadings([Read(20)], AnythingUnread: false));
        Assert.Equal(PasteTakeRule.LimitWhenBusy, habits.PatienceFor(PasteOffer.Text).Limit);

        // An editor that takes texts may well have no use for files.
        Assert.Equal(PasteTakeRule.Limit, habits.PatienceFor(PasteOffer.Files).Limit);
        habits.Note(PasteOffer.Files, new PayloadReadings([], AnythingUnread: true));
        Assert.Equal(PasteTakeRule.LimitAfterIgnored, habits.PatienceFor(PasteOffer.Files).Limit);

        // What another program's reading hides says nothing new.
        habits.Note(PasteOffer.Files, new PayloadReadings([Read(5, PayloadReader.Other)], AnythingUnread: false));
        habits.Note(PasteOffer.Text, new PayloadReadings([Read(-20)], AnythingUnread: false));
        Assert.Equal(PasteTakeRule.LimitAfterIgnored, habits.PatienceFor(PasteOffer.Files).Limit);
        Assert.Equal(PasteTakeRule.LimitWhenBusy, habits.PatienceFor(PasteOffer.Text).Limit);

        habits.Note(PasteOffer.Text, new PayloadReadings([], AnythingUnread: true));
        Assert.Equal(PasteTakeRule.LimitAfterIgnored, habits.PatienceFor(PasteOffer.Text).Limit);
    }

    /// <summary>
    /// A terminal that did not ask for a text was turned away from the clipboard: that changes nothing about the next, neither while
    /// nothing is known of it nor once it has taken one.
    /// </summary>
    [Fact]
    public void ATerminal_IsNeverWithoutAUseForTexts()
    {
        var habits = new TargetHabits(isBrowser: false, isTerminal: true);
        habits.Note(PasteOffer.Text, new PayloadReadings([], AnythingUnread: true));
        Assert.Equal(PasteTakeRule.Limit, habits.PatienceFor(PasteOffer.Text).Limit);

        habits.Note(PasteOffer.Text, new PayloadReadings([Read(20)], AnythingUnread: false));
        habits.Note(PasteOffer.Text, new PayloadReadings([], AnythingUnread: true));
        Assert.Equal(PasteTakeRule.LimitWhenBusy, habits.PatienceFor(PasteOffer.Text).Limit);
    }

    /// <summary>
    /// A browser's page may be busy with the pictures it just got when a text comes, the first of this paste: what was never
    /// offered before gets the long limit too, once the page has taken anything. So does the very first payload, for a page may be
    /// busy before any of it: a chat page that got to its first Ctrl+V after 1.5 s got the third payload in place of the first two
    /// (seen on 2026-12-25). What a page let pass stays with the short one.
    /// </summary>
    [Fact]
    public void ABrowser_GetsPatienceForEveryClass()
    {
        var habits = new TargetHabits(isBrowser: true);
        Assert.Equal(PasteTakeRule.LimitWhenBusy, habits.PatienceFor(PasteOffer.Picture).Limit);
        Assert.Equal(PasteTakeRule.Limit, new TargetHabits(isBrowser: false).PatienceFor(PasteOffer.Picture).Limit);
        habits.Note(PasteOffer.Picture, new PayloadReadings([], AnythingUnread: true));
        Assert.Equal(PasteTakeRule.Limit, habits.PatienceFor(PasteOffer.Text).Limit);

        habits.Note(PasteOffer.Files, new PayloadReadings([Read(40, PayloadReader.Unknown)], AnythingUnread: false));
        Assert.Equal(PasteTakeRule.LimitWhenBusy, habits.PatienceFor(PasteOffer.Text).Limit);
        Assert.Equal(PasteTakeRule.LimitWhenBusy, habits.PatienceFor(PasteOffer.Files).Limit);
        Assert.Equal(PasteTakeRule.LimitAfterIgnored, habits.PatienceFor(PasteOffer.Picture).Limit);
    }

    /// <summary>
    /// A console opens the clipboard without a name like a browser, but handles its keys at once and never takes a picture: a
    /// paste of text, picture, text took 3.4 s there while the missing name alone made it a browser (2026-12-25).
    /// </summary>
    [Fact]
    public void ANamelessReader_IsNoBrowserForThat()
    {
        var console = new TargetHabits(isBrowser: false);
        console.Note(PasteOffer.Text, new PayloadReadings([Read(25, PayloadReader.Unknown, isPlainText: true)], AnythingUnread: false));

        Assert.Equal(PasteTakeRule.Limit, console.PatienceFor(PasteOffer.Picture).Limit);
        Assert.Equal(PasteTakeRule.LimitWhenBusy, console.PatienceFor(PasteOffer.Text).Limit);
    }

    /// <summary>
    /// Edge looks at a text itself, at once, while its page may still be at work on the pictures it got: that look must not pass
    /// for the page's paste, or the next payload takes the text's place. What only a page asks for ends the doubt.
    /// </summary>
    [Fact]
    public void ABrowsersLook_IsNotItsPagesPaste()
    {
        var look = Read(30, PayloadReader.Unknown, isPlainText: true);
        var atWork = new PastePatience(PasteTakeRule.LimitWhenBusy, PasteTakeRule.RestOfAPageAtWork, PasteTakeRule.BlindWait);
        Assert.Equal(Milliseconds(30) + PasteTakeRule.RestOfAPageAtWork, End([look], patience: atWork));
        Assert.Equal(Milliseconds(30) + PasteTakeRule.RestAfterUnknown, End([look]));

        // HTML beside the text is read by the page alone, and so are files.
        Assert.Equal(Milliseconds(900) + PasteTakeRule.RestAfterUnknown, End([look, Read(900, PayloadReader.Unknown)], patience: atWork));
        Assert.Equal(Milliseconds(70) + PasteTakeRule.RestAfterUnknown, End([Read(70, PayloadReader.Unknown)], patience: atWork));

        // A program that names itself reads what it pastes, and another program's reading is none of it.
        Assert.False(Read(30, isPlainText: true).MayBeALook);
        Assert.Equal(Milliseconds(30) + PasteTakeRule.RestAfterTarget, End([Read(30, isPlainText: true)], patience: atWork));
        Assert.False(Read(30, PayloadReader.Other, isPlainText: true).MayBeALook);
        Assert.False(Read(-30, PayloadReader.Unknown, isPlainText: true).MayBeALook);
    }

    /// <summary>
    /// Only a browser's page keeps its reading of a text to itself, so only a browser costs the long rest after a look, and from
    /// the first text on: a chat page that was busy when the paste began lost its text without a word, with the pictures behind it
    /// in place (seen on 2026-12-25). An editor with a picture in it costs no such rest.
    /// </summary>
    [Fact]
    public void OnlyABrowsersPage_IsGivenTimeBehindALook()
    {
        var editor = new TargetHabits(isBrowser: false);
        editor.Note(PasteOffer.Picture, new PayloadReadings([Read(30)], AnythingUnread: false));
        Assert.Equal(PasteTakeRule.RestAfterUnknown, editor.PatienceFor(PasteOffer.Text).AfterALook);

        var page = new TargetHabits(isBrowser: true);
        Assert.Equal(PasteTakeRule.RestOfAPageAtWork, page.PatienceFor(PasteOffer.Text).AfterALook);
        page.Note(PasteOffer.Text, new PayloadReadings([Read(30, PayloadReader.Unknown, isPlainText: true)], AnythingUnread: false));
        page.Note(PasteOffer.Files, new PayloadReadings([Read(60, PayloadReader.Unknown)], AnythingUnread: false));
        Assert.Equal(PasteTakeRule.RestOfAPageAtWork, page.PatienceFor(PasteOffer.Text).AfterALook);
    }

    /// <summary>
    /// Edge looks at every new copy, and now and then before the Ctrl+V is even sent: that is no reading of the paste, but it hides the
    /// page's own just as well. So does a program that reads every copy. A text gets a browser's page the same time then as after a
    /// look that came in time: with 0.4 s, a page at work on its pictures lost the text behind them, 1 time of 6, and 3 times of 3
    /// beside such a program (found in the QA of 2026-12-25). Files a page takes without such a delay, and no other program costs more.
    /// </summary>
    [Fact]
    public void ALookNobodySeesThrough_LeavesAPageItsTime()
    {
        var text = new TargetHabits(isBrowser: true).PatienceFor(PasteOffer.Text);
        Assert.Equal(TakenAfter + PasteTakeRule.RestOfAPageAtWork, End([Read(-35, PayloadReader.Unknown, isPlainText: true)], anythingUnread: false, patience: text));
        Assert.Equal(TakenAfter + PasteTakeRule.RestOfAPageAtWork, End([Read(12, PayloadReader.Other, isPlainText: true)], anythingUnread: false, patience: text));

        // The page's reading shows after all, by the HTML beside the text.
        Assert.Equal(
            Milliseconds(700) + PasteTakeRule.RestAfterUnknown, End([Read(-35, PayloadReader.Unknown, isPlainText: true), Read(700, PayloadReader.Unknown)], patience: text));

        var files = new TargetHabits(isBrowser: true).PatienceFor(PasteOffer.Files);
        Assert.Equal(TakenAfter + PasteTakeRule.BlindWait, End([Read(12, PayloadReader.Other)], anythingUnread: false, patience: files));
        var editor = new TargetHabits(isBrowser: false).PatienceFor(PasteOffer.Text);
        Assert.Equal(TakenAfter + PasteTakeRule.BlindWait, End([Read(-35, PayloadReader.Unknown, isPlainText: true)], anythingUnread: false, patience: editor));
    }

    /// <summary>
    /// On an overloaded PC everything after the V takes longer, as the V itself did: twice as long for the V, twice the wait, up
    /// to five times. What is long by itself is not stretched beyond four seconds, and on a PC that has time nothing changes.
    /// </summary>
    [Fact]
    public void ASlowTarget_GetsMoreTime()
    {
        PayloadRead[] look = [Read(30, PayloadReader.Unknown, isPlainText: true)];
        foreach (int taken in new[] { 0, 5, 30, 50 })
        {
            Assert.Equal(Milliseconds(30) + PasteTakeRule.RestAfterUnknown, End(look, takenAfter: Milliseconds(taken)));
        }

        // The two that lost a card: Edge's page behind its look, and a program that asked late for its first payload.
        Assert.Equal(Milliseconds(30) + (PasteTakeRule.RestAfterUnknown * 4.84), End(look, takenAfter: Milliseconds(242)));
        Assert.Equal(Milliseconds(766) + (PasteTakeRule.Limit * 5), End([], takenAfter: Milliseconds(766)));

        Assert.Equal(Milliseconds(130) + (PasteTakeRule.RestAfterTarget * 2), End([Read(130)], takenAfter: Milliseconds(100)));
        Assert.Equal(Milliseconds(100) + (PasteTakeRule.BlindWait * 2), End([Read(5, PayloadReader.Other)], takenAfter: Milliseconds(100)));
        Assert.Equal(Milliseconds(500) + Milliseconds(4000), End([], limit: PasteTakeRule.LimitWhenBusy, takenAfter: Milliseconds(500)));
        Assert.Equal(TimeSpan.FromSeconds(9), PasteTakeRule.AtThePace(TimeSpan.FromSeconds(9), Milliseconds(500)));
    }

    /// <summary>The rule's answer in these tests.</summary>
    /// <param name="reads">The readings.</param>
    /// <param name="anythingUnread">Whether some of the payload is still only promised.</param>
    /// <param name="limit">How long a target that reads nothing is waited for; <see langword="null"/> for the usual limit.</param>
    /// <param name="patience">The whole patience, instead of a limit.</param>
    /// <param name="takenAfter">When the target had the keys; <see langword="null"/> for <see cref="TakenAfter"/>.</param>
    /// <returns>The end, from the Ctrl+V.</returns>
    private static TimeSpan End(
        IReadOnlyList<PayloadRead> reads, bool anythingUnread = true, TimeSpan? limit = null, PastePatience? patience = null, TimeSpan? takenAfter = null) =>
        PasteTakeRule.EndOf(
            new PayloadReadings(reads, anythingUnread),
            patience ?? new PastePatience(limit ?? PasteTakeRule.Limit, PasteTakeRule.RestAfterUnknown, PasteTakeRule.BlindWait),
            takenAfter ?? TakenAfter);

    /// <summary>A reading.</summary>
    /// <param name="milliseconds">When, from the Ctrl+V.</param>
    /// <param name="reader">Who read.</param>
    /// <param name="isPlainText">Whether plain text was read.</param>
    /// <returns>The reading.</returns>
    private static PayloadRead Read(double milliseconds, PayloadReader reader = PayloadReader.Target, bool isPlainText = false) => new(Milliseconds(milliseconds), reader, isPlainText);

    /// <summary>A duration.</summary>
    /// <param name="milliseconds">Milliseconds.</param>
    /// <returns>The duration.</returns>
    private static TimeSpan Milliseconds(double milliseconds) => TimeSpan.FromMilliseconds(milliseconds);
}
