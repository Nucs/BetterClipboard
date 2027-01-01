using System.Diagnostics;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The order in which the steps of one paste reach the clipboard and the target (<see cref="PasteSequence"/>), and what
/// becomes of the rest when the target goes away.
/// </summary>
public sealed class PasteSequenceTests
{
    /// <summary>
    /// Write, Ctrl+V, wait until the target has read it, next. The next card is loaded while the target reads, and only the
    /// last payload is an ordinary copy; nobody waits after it.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Steps_FollowOneAnother()
    {
        var hands = new Hands { [1] = Text("BC-TEST a\n"), [2] = Picture(), [3] = Text("BC-TEST b") };
        var result = await PasteSequence.RunAsync(hands.Steps(1, 2, 3), hands);

        Assert.Equal(
            [
                "load 1", "write BC-TEST a\n, passing", "paste", "load 2", "wait",
                "write PNG, passing", "paste", "load 3", "wait",
                "write BC-TEST b, last", "paste",
            ],
            hands.Log);
        Assert.Equal((3, 0, 0), (result.Pasted, result.Missing, result.Left.Count));
    }

    /// <summary>One step is one ordinary write and one Ctrl+V, as a paste of one card is.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task OneStep_IsAnOrdinaryPaste()
    {
        var hands = new Hands();
        var command = new CardContent(new ChosenCard(new ClipEntry { Id = -1 }), [], "BC-TEST a");
        await PasteSequence.RunAsync([new PasteStep([command, command], PasteOffer.Text)], hands);

        Assert.Equal(["write BC-TEST a\r\nBC-TEST a, last", "paste"], hands.Log);
    }

    /// <summary>
    /// Once the target lost the keyboard nothing more is written or sent: the step that did not arrive and those after it are
    /// handed back.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATargetThatIsGone_EndsIt()
    {
        var hands = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), [3] = Text("BC-TEST b"), TargetLeavesBeforePaste = 2 };
        var result = await PasteSequence.RunAsync(hands.Steps(1, 2, 3), hands);

        Assert.Equal((1, 0), (result.Pasted, result.Missing));
        Assert.Equal([2, 3], result.Left.Select(step => step.StoredCard!.Id));
        Assert.Equal("paste", hands.Log[^1]);
        Assert.DoesNotContain("load 3", hands.Log);
    }

    /// <summary>A card deleted while the others were pasted is passed over and counted, and so is one that cannot be read.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ACardGoneMeanwhile_IsPassedOver()
    {
        var hands = new Hands { [1] = Text("BC-TEST a"), [3] = Text("BC-TEST b"), Unreadable = 4, [5] = Picture() };
        var result = await PasteSequence.RunAsync(hands.Steps(1, 2, 3, 4, 5), hands);

        Assert.Equal((3, 2, 0), (result.Pasted, result.Missing, result.Left.Count));
        Assert.Equal(["write BC-TEST a, passing", "write \r\nBC-TEST b, passing", "write PNG, last"], hands.Writes);
    }

    /// <summary>
    /// When the cards after a passing payload turn out to be gone, that payload is written once more as an ordinary copy: the
    /// clipboard keeps what was pasted last, for the user and for Windows' history.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ThePayloadThatStays_IsAnOrdinaryCopy()
    {
        var hands = new Hands { [1] = Text("BC-TEST a") };
        var result = await PasteSequence.RunAsync(hands.Steps(1, 2), hands);

        Assert.Equal((1, 1), (result.Pasted, result.Missing));
        Assert.Equal(["write BC-TEST a, passing", "write BC-TEST a, last"], hands.Writes);
        Assert.Equal("write BC-TEST a, last", hands.Log[^1]);
    }

    /// <summary>
    /// What stays on the clipboard is a new copy to Windows' history and to the next start of BetterClipboard. When it is no card of
    /// its own, several cards in one or a text behind the line break of this paste, both are told to leave it alone: after a restart
    /// a card came up that nobody had ever copied (found in the QA of 2026-12-25). A card that goes as it is stays an ordinary copy.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task WhatIsNoCardOfItsOwn_IsKeptOutOfHistories()
    {
        // Those that are only passing through have marks of their own; the rule is about the one that stays.
        Assert.Equal([false, false, true], await KeptOutAsync(1, 2, 3));
        Assert.Equal([false, false, false], await KeptOutAsync(4, 2, 3));
        Assert.Equal([false, false], await KeptOutAsync(1, 2));

        // The text turned out to be the last one after all, and is written again.
        Assert.Equal([false, false, false, true], await KeptOutAsync(1, 2, 3, 9));

        var copy = History();
        await DeliverAsync(copy, plainText: false, canPaste: false, 1, 3);
        Assert.Equal([true], copy.KeptOut);
        var alone = History();
        await DeliverAsync(alone, plainText: false, canPaste: false, 1, 9);
        Assert.Equal([false], alone.KeptOut);

        // A shell's command becomes a card with its use. Of a stored card only some files are left: that list is no card.
        var command = new ShellCommand(ShellKind.PowerShell, "BC-TEST dir", 1, null, "BC-TEST");
        Assert.Equal([false], await KeptOutAloneAsync(new CardContent(new ChosenCard(new ClipEntry { Id = -1 }, Command: command), [], "BC-TEST dir"), PasteOffer.Text));
        Assert.Equal([true], await KeptOutAloneAsync(new CardContent(new ChosenCard(new ClipEntry { Id = 7, Kind = ClipKind.Files }), [@"C:\BC-TEST\left.txt"], null), PasteOffer.Files));

        static Hands History() => new() { [1] = Text("BC-TEST a"), [2] = Picture(), [3] = Text("BC-TEST b"), [4] = Text("BC-TEST c\n") };

        static async Task<List<bool>> KeptOutAloneAsync(CardContent card, PasteOffer offer)
        {
            var hands = new Hands();
            await PasteSequence.RunAsync([new PasteStep([card], offer)], hands);
            return hands.KeptOut;
        }

        static async Task<List<bool>> KeptOutAsync(params long[] ids)
        {
            var hands = History();
            await PasteSequence.RunAsync(hands.Steps(ids), hands);
            return hands.KeptOut;
        }
    }

    /// <summary>
    /// A text after another text begins on a new line, plain and in HTML, whatever was pasted between them; not when the one
    /// before ended its line, and never the first.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ALaterText_BeginsOnANewLine()
    {
        var html = HtmlClipboardFormatTests.Build("<b>BC-TEST b</b>");
        var hands = new Hands
        {
            [1] = Text("BC-TEST a"),
            [2] = Picture(),
            [3] = [.. Text("BC-TEST b\r\n"), new ClipFormatData(ClipFormatNames.Html, html), new ClipFormatData(ClipFormatNames.Rtf, [1, 2])],
            [4] = Picture(),
            [5] = Text("BC-TEST c"),
        };
        await PasteSequence.RunAsync(hands.Steps(1, 2, 3, 4, 5), hands);

        Assert.Equal(
            ["write BC-TEST a, passing", "write PNG, passing", "write \r\nBC-TEST b\r\n, passing", "write PNG, passing", "write BC-TEST c, last"],
            hands.Writes);
        var rich = hands.Written[2];
        Assert.Equal([ClipFormatNames.UnicodeText, ClipFormatNames.Html, ClipFormatNames.Rtf], rich.Select(f => f.Name));
        Assert.Equal("<br><b>BC-TEST b</b>", HtmlClipboardFormat.ExtractFragment(rich[1].Data));
        Assert.Equal([1, 2], rich[2].Data);
    }

    /// <summary>
    /// A target that let a picture pass is not waited for as long at the next picture, but still at the next text: every
    /// class of content is judged on its own.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AClassTheTargetIgnores_IsWaitedForLessNextTime()
    {
        var hands = new Hands { [1] = Picture(), [2] = Text("BC-TEST a"), [3] = Picture(), [4] = Text("BC-TEST b"), [5] = Picture(), IgnoresPictures = true };
        await PasteSequence.RunAsync(hands.Steps(1, 2, 3, 4, 5), hands);

        Assert.Equal([PasteTakeRule.Limit, PasteTakeRule.Limit, PasteTakeRule.LimitAfterIgnored, PasteTakeRule.LimitWhenBusy], hands.Waits.Select(patience => patience.Limit));
        Assert.All(hands.Waits, patience => Assert.Equal(PasteTakeRule.RestAfterUnknown, patience.AfterALook));
    }

    /// <summary>
    /// A browser's page that has got a picture may be at work on it: the text after it, the first of the paste, gets the long
    /// limit and the long rest, and the same time when nobody can see whether the page has read it. The first payload gets the
    /// limit and the rest as well, for nobody knows what the page is doing.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ABrowser_GetsTimeForThePicturesItGot()
    {
        var hands = new Hands { [1] = Picture(), [2] = Text("BC-TEST a"), [3] = Picture(), [4] = Text("BC-TEST b"), IntoABrowser = true };
        await PasteSequence.RunAsync(hands.Steps(1, 2, 3, 4), hands);

        var picture = new PastePatience(PasteTakeRule.LimitWhenBusy, PasteTakeRule.RestOfAPageAtWork, PasteTakeRule.BlindWait);
        var text = picture with { Blind = PasteTakeRule.RestOfAPageAtWork };
        Assert.Equal([picture, text, picture], hands.Waits);
    }

    /// <summary>
    /// The clipboard can be held by another program between two pastes: what is left goes back like the rest of a paste whose
    /// target went away. Before the first one it is a paste that failed, and the caller hears of it.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AClipboardNobodyLetsGoOf_LeavesTheRest()
    {
        var hands = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), [3] = Text("BC-TEST b"), FailsAtWrite = 2 };
        var result = await PasteSequence.RunAsync(hands.Steps(1, 2, 3), hands);
        Assert.Equal((1, 0), (result.Pasted, result.Missing));
        Assert.Equal([2, 3], result.Left.Select(step => step.StoredCard!.Id));

        var held = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), FailsAtWrite = 1 };
        await Assert.ThrowsAsync<IOException>(() => PasteSequence.RunAsync(held.Steps(1, 2), held));
    }

    /// <summary>Cards that BetterClipboard can paste are planned and pasted in order; as text they are one paste.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Cards_ArePastedInOrder()
    {
        var hands = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), [3] = Picture(), [4] = Text("BC-TEST b") };
        var delivery = await DeliverAsync(hands, plainText: false, canPaste: true, 1, 2, 3, 4);
        Assert.Equal((3, 0, 0), (delivery.Pastes, delivery.Missing, delivery.Waiting));
        Assert.Equal([1, 2, 3, 4], delivery.Contents.Cards.Select(card => card.Card.Entry.Id));
        Assert.Equal(["write BC-TEST a, passing", "write p.png|p (2).png, passing", "write \r\nBC-TEST b, last"], hands.Writes);

        var text = new Hands { [1] = Text("BC-TEST a"), [2] = Picture() };
        delivery = await DeliverAsync(text, plainText: true, canPaste: true, 1, 2);
        Assert.Equal((1, 0, 0), (delivery.Pastes, delivery.Missing, delivery.Waiting));
        Assert.Equal(["write BC-TEST a\r\nC:\\BC-TEST\\p.png, last"], text.Writes);
    }

    /// <summary>
    /// A terminal gets one Ctrl+V after the other like any window, each waited for, the last one too; then that is written once more, to stay.
    /// A text behind paths goes on in their line: the line break it begins with elsewhere would be an Enter there, and run what stands
    /// before it.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATerminal_GetsItsPastesOnOneLine()
    {
        var hands = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), [3] = Picture(), [4] = Text("BC-TEST b") };
        var delivery = await DeliverAsync(hands, plainText: false, canPaste: true, intoATerminal: true, 1, 2, 3, 4, 5);

        Assert.Equal((3, 1, 0), (delivery.Pastes, delivery.Missing, delivery.Waiting));
        Assert.Equal(
            [
                "write BC-TEST a, passing", "paste", "wait",
                "write  \"C:\\BC-TEST\\p.png\" \"C:\\BC-TEST\\p (2).png\", passing", "paste", "wait",
                "write  BC-TEST b, passing", "paste", "wait", "write  BC-TEST b, last",
            ],
            hands.Log.Where(line => !line.StartsWith("read", StringComparison.Ordinal)));
        Assert.Equal([false, false, false, true], hands.KeptOut);
        Assert.All(hands.Waits, patience => Assert.Equal(PasteTakeRule.Limit, patience.Limit));
    }

    /// <summary>
    /// A terminal has a use for every text, and all it gets is text. One it does not come for has met something in the way: the terminal asks
    /// whether to paste several lines or so long a text, shows its settings, or found the clipboard open. The next would meet the same, so
    /// the paste ends there, and that text and all behind it wait on the clipboard, in the line they were meant for: the user answers and
    /// presses Ctrl+V. They were lost without a word, but for the last (QA of 2026-12-26: a long log, two pictures and a sentence for
    /// Claude Code). The last one counts too, or two pastes of which the second is lost would pass for a success.
    /// </summary>
    /// <param name="misses">The text it does not come for.</param>
    /// <param name="waiting">How many of the five cards wait then.</param>
    /// <param name="line">What waits.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(1, 5, "BC-TEST a \"C:\\BC-TEST\\p.png\" \"C:\\BC-TEST\\p (2).png\" BC-TEST b\r\nBC-TEST c")]
    [InlineData(2, 4, " \"C:\\BC-TEST\\p.png\" \"C:\\BC-TEST\\p (2).png\" BC-TEST b\r\nBC-TEST c")]
    [InlineData(3, 2, " BC-TEST b\r\nBC-TEST c")]
    public async Task ATerminalThatDoesNotComeForAText_LeavesTheRestAsOneLine(int misses, int waiting, string line)
    {
        var hands = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), [3] = Picture(), [4] = Text("BC-TEST b"), [5] = Text("BC-TEST c"), Misses = misses };
        var delivery = await DeliverAsync(hands, plainText: false, canPaste: true, intoATerminal: true, 1, 2, 3, 4, 5);

        Assert.Equal((misses - 1, 0, waiting, 0), (delivery.Pastes, delivery.Missing, delivery.Waiting, delivery.Lost));
        Assert.Equal(misses, hands.Log.Count(entry => entry == "paste"));
        Assert.Equal($"write {line}, last", hands.Log[^1]);
        Assert.True(hands.KeptOut[^1]);

        // Read once, however it goes: a picture keeps the file that was written for it.
        Assert.Equal(["read 2", "read 3"], hands.Log.Where(entry => entry is "read 2" or "read 3"));

        // And when the clipboard is held just then, the user hears that they are gone.
        var held = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), Misses = 2, FailsAtWrite = 3 };
        delivery = await DeliverAsync(held, plainText: false, canPaste: true, intoATerminal: true, 1, 2);
        Assert.Equal((1, 0, 1), (delivery.Pastes, delivery.Waiting, delivery.Lost));
    }

    /// <summary>
    /// The terminal has everything, but the last text cannot be written once more, to stay: another program holds the clipboard. That is no
    /// paste that failed.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATerminalThatHasItAll_IsDone()
    {
        var hands = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), FailsAtWrite = 3 };
        var delivery = await DeliverAsync(hands, plainText: false, canPaste: true, intoATerminal: true, 1, 2);
        Assert.Equal((2, 0, 0, 0), (delivery.Pastes, delivery.Missing, delivery.Waiting, delivery.Lost));
    }

    /// <summary>
    /// Any other window that does not come for a text may simply have no use for one: the next goes in after a shorter wait, and nothing is
    /// said.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AnyOtherWindowThatDoesNotComeForAText_GetsTheNext()
    {
        var hands = new Hands { [1] = Text("BC-TEST a"), [2] = Text("BC-TEST b"), [3] = Text("BC-TEST c"), Misses = 1 };
        var result = await PasteSequence.RunAsync(hands.Steps(1, 2, 3), hands);
        Assert.Equal((3, 0), (result.Pasted, result.Left.Count));
        Assert.Equal([PasteTakeRule.Limit, PasteTakeRule.LimitAfterIgnored], hands.Waits.Select(patience => patience.Limit));
    }

    /// <summary>
    /// A terminal that is gone changes nothing about what waits on the clipboard: the files as files and the texts as one text, without
    /// the spaces of the line they were meant for, whatever window the user goes to. No picture is read or written twice for it.
    /// </summary>
    /// <param name="leaves">The paste before which it goes.</param>
    /// <param name="waiting">How many cards wait then.</param>
    /// <param name="payload">What waits.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(1, 4, "p.png|p (2).png and BC-TEST a\r\nBC-TEST b")]
    [InlineData(2, 3, "p.png|p (2).png and BC-TEST b")]
    public async Task ATerminalThatIsGone_LeavesFilesAndText(int leaves, int waiting, string payload)
    {
        foreach (bool terminal in new[] { true, false })
        {
            var hands = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), [3] = Picture(), [4] = Text("BC-TEST b"), TargetLeavesBeforePaste = leaves };
            var delivery = await DeliverAsync(hands, plainText: false, canPaste: true, intoATerminal: terminal, 1, 2, 3, 4);

            Assert.Equal((leaves - 1, 0, waiting), (delivery.Pastes, delivery.Missing, delivery.Waiting));
            Assert.Equal($"write {payload}, last", hands.Log[^1]);
            Assert.Equal(["read 2", "read 3"], hands.Log.Where(line => line is "read 2" or "read 3"));
        }
    }

    /// <summary>
    /// Where BetterClipboard does not paste (a copy, a window that runs as administrator), everything goes on the clipboard at
    /// once: nothing is sent, and nothing counts as waiting, for the user asked for no more.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task CardsThatAreOnlyCopied_AreOnePayload()
    {
        var hands = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), [4] = Text("BC-TEST b") };
        var delivery = await DeliverAsync(hands, plainText: false, canPaste: false, 1, 2, 3, 4);

        Assert.Equal((0, 1, 0), (delivery.Pastes, delivery.Missing, delivery.Waiting));
        Assert.Equal("write p.png and BC-TEST a\r\nBC-TEST b, last", hands.Log[^1]);
        Assert.Single(hands.Writes);
        Assert.DoesNotContain("paste", hands.Log);
    }

    /// <summary>
    /// The target goes away between two pastes: all that did not arrive goes on the clipboard together. A picture that was to
    /// go as a bitmap is a file now, under a name none of the files that arrived has.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATargetThatIsGone_LeavesTheRestOnTheClipboard()
    {
        var hands = new Hands { [1] = Picture(), [2] = Picture(), [3] = Text("BC-TEST a"), [4] = Picture(), [5] = Text("BC-TEST b"), TargetLeavesBeforePaste = 2 };
        var delivery = await DeliverAsync(hands, plainText: false, canPaste: true, 1, 2, 3, 4, 5);

        Assert.Equal((1, 0, 3), (delivery.Pastes, delivery.Missing, delivery.Waiting));
        Assert.Equal(["write p.png|p (2).png, passing", "write BC-TEST a, passing", "write p (3).png and BC-TEST a\r\nBC-TEST b, last"], hands.Writes);

        // As text it stays a text.
        var text = new Hands { [1] = Picture(), [2] = Text("BC-TEST a"), TargetLeavesBeforePaste = 1 };
        delivery = await DeliverAsync(text, plainText: true, canPaste: true, 1, 2);
        Assert.Equal((0, 0, 2), (delivery.Pastes, delivery.Missing, delivery.Waiting));
        Assert.Equal("write C:\\BC-TEST\\p.png\r\nBC-TEST a, last", text.Log[^1]);
    }

    /// <summary>What was read as a file for the paste keeps that file on the clipboard: it is neither read nor written twice.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TheRest_KeepsTheFilesItHas()
    {
        var hands = new Hands { [1] = Picture(), [2] = Picture(), TargetLeavesBeforePaste = 1 };
        var delivery = await DeliverAsync(hands, plainText: false, canPaste: true, 1, 2);

        Assert.Equal((0, 0, 2), (delivery.Pastes, delivery.Missing, delivery.Waiting));
        Assert.Equal(["read 1", "read 2", "write p.png|p (2).png, last", "paste", "write p.png|p (2).png, last"], hands.Log);
    }

    /// <summary>A card of the rest that is gone by then is missing, not waiting; with none left nothing is written.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ACardOfTheRestThatIsGone_IsMissing()
    {
        var hands = new Hands { [1] = Picture(), [2] = Text("BC-TEST a"), [3] = Picture(), TargetLeavesBeforePaste = 1, GoneAfterPaste = 3 };
        var delivery = await DeliverAsync(hands, plainText: false, canPaste: true, 1, 2, 3);
        Assert.Equal((0, 1, 2), (delivery.Pastes, delivery.Missing, delivery.Waiting));

        var last = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), TargetLeavesBeforePaste = 2, GoneAfterPaste = 2 };
        delivery = await DeliverAsync(last, plainText: false, canPaste: true, 1, 2);
        Assert.Equal((1, 1, 0), (delivery.Pastes, delivery.Missing, delivery.Waiting));
        Assert.Equal(["write BC-TEST a, passing", "write PNG, last"], last.Writes);
    }

    /// <summary>
    /// A program that keeps the clipboard for longer than a paste waits also keeps the rest from being left there. Part of it has
    /// arrived, so the paste did not fail as a whole: the cards that are missing are counted, for the log and for the user, who lost
    /// three of four without a word (found in the QA of 2026-12-25).
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AClipboardNobodyEverLetsGoOf_LosesTheRest_NotSilently()
    {
        var hands = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), [3] = Text("BC-TEST b"), FailsAtWrite = 2 };
        var delivery = await DeliverAsync(hands, plainText: false, canPaste: true, 1, 2, 3, 9);

        Assert.Equal((1, 1, 0, 2), (delivery.Pastes, delivery.Missing, delivery.Waiting, delivery.Lost));
        Assert.Equal(["write BC-TEST a, passing"], hands.Writes);

        // Nothing at all could be written: that paste failed, and says so itself.
        var held = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), FailsAtWrite = 1 };
        await Assert.ThrowsAsync<IOException>(() => DeliverAsync(held, plainText: false, canPaste: true, 1, 2));
    }

    /// <summary>
    /// A target that takes its time is waited for for seconds, and the guard that holds the user's keys back gives a paste up that
    /// says nothing for five of them: what they typed would land between two cards. So a paste that waits says every second that it
    /// goes on, and not once more when it need not wait.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task APasteThatWaits_SaysThatItGoesOn()
    {
        var slow = new Hands { [1] = Text("BC-TEST a"), [2] = Picture(), TakesAfterSignsOfLife = 2 };
        var result = await PasteSequence.RunAsync(slow.Steps(1, 2), slow).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.Equal((2, 2), (result.Pasted, slow.SignsOfLife));

        var quick = new Hands { [1] = Text("BC-TEST a"), [2] = Picture() };
        await PasteSequence.RunAsync(quick.Steps(1, 2), quick);
        Assert.Equal(0, quick.SignsOfLife);
    }

    /// <summary>
    /// The log tells what became of the cards, in counts and times: how many went in with how many Ctrl+V, how many wait on the
    /// clipboard, how many had nothing left. One Ctrl+V is no "first" one.
    /// </summary>
    /// <param name="cards">How many cards were chosen.</param>
    /// <param name="pastes">How many Ctrl+V were sent.</param>
    /// <param name="missing">How many cards had nothing left.</param>
    /// <param name="waiting">How many wait on the clipboard.</param>
    /// <param name="expected">The line.</param>
    [Theory]
    [InlineData(5, 3, 0, 0, "Pasted 5 cards with 3 Ctrl+V, the first sent 84 ms after the key (cards 30 ms, sent 54 ms); the last 1212 ms after it.")]
    [InlineData(3, 1, 1, 0, "Pasted 2 cards with one Ctrl+V, sent 84 ms after the key (cards 30 ms, sent 54 ms); 1 card had nothing left.")]
    [InlineData(6, 2, 2, 1, "Pasted 3 cards with 2 Ctrl+V, the first sent 84 ms after the key (cards 30 ms, sent 54 ms); the last 1212 ms after it; 1 card did not arrive, on the clipboard now; 2 cards had nothing left.")]
    [InlineData(2, 0, 0, 2, "No card was pasted; 2 cards did not arrive, on the clipboard now.")]
    [InlineData(4, 0, 0, 0, "Copied 4 cards at once (cards 30 ms, sent 54 ms).")]
    [InlineData(2, 0, 2, 0, "No card was pasted or copied; 2 cards had nothing left.")]
    public void TheLog_CountsTheCards(int cards, int pastes, int missing, int waiting, string expected)
    {
        var timeline = new PasteTimeline(1);
        timeline.Mark("cards", 1 + (Stopwatch.Frequency * 30 / 1000));
        timeline.Mark("sent", 1 + (Stopwatch.Frequency * 84 / 1000));
        var contents = new CardContents([.. Enumerable.Range(1, cards).Select(id => new CardContent(new ChosenCard(new ClipEntry { Id = id }), [], "BC-TEST"))]);

        Assert.Equal(expected, new CardDelivery(contents, pastes, missing, waiting).Describe(timeline, TimeSpan.FromMilliseconds(1212)));

        // Let go of instead of chosen with a key (CLAUDE.md §2.95), the cards are counted the same, from another moment on.
        Assert.Equal(
            expected.Replace("after the key", "after the drop", StringComparison.Ordinal),
            new CardDelivery(contents, pastes, missing, waiting).Describe(timeline, TimeSpan.FromMilliseconds(1212), dropped: true));

        // Those that could not even wait on the clipboard are told apart from those that do.
        Assert.Equal(
            expected.Replace(", on the clipboard now", " and could not wait on the clipboard", StringComparison.Ordinal),
            new CardDelivery(contents, pastes, missing, 0, Lost: waiting).Describe(timeline, TimeSpan.FromMilliseconds(1212)));
    }

    /// <summary>Plans a choice of cards and delivers it, as the app does.</summary>
    /// <param name="hands">The history, the clipboard and the target.</param>
    /// <param name="plainText">Everything as text.</param>
    /// <param name="canPaste">Whether BetterClipboard sends the Ctrl+V.</param>
    /// <param name="ids">The cards, in order.</param>
    /// <returns>What became of them.</returns>
    private static Task<CardDelivery> DeliverAsync(Hands hands, bool plainText, bool canPaste, params long[] ids) =>
        DeliverAsync(hands, plainText, canPaste, intoATerminal: false, ids);

    /// <summary>The same for a window that may be a terminal's.</summary>
    /// <param name="hands">The history, the clipboard and the target.</param>
    /// <param name="plainText">Everything as text.</param>
    /// <param name="canPaste">Whether BetterClipboard sends the Ctrl+V.</param>
    /// <param name="intoATerminal">Whether the target is a terminal.</param>
    /// <param name="ids">The cards, in order.</param>
    /// <returns>What became of them.</returns>
    private static async Task<CardDelivery> DeliverAsync(Hands hands, bool plainText, bool canPaste, bool intoATerminal, params long[] ids)
    {
        var plan = await PastePlan.MakeAsync(hands.Cards(ids), PastePlan.MannerFor(plainText, canPaste, intoATerminal), hands.ReadAsync);
        return await PasteSequence.DeliverAsync(plan, canPaste, hands.ReadAsync, hands);
    }

    /// <summary>The formats of a text card.</summary>
    /// <param name="text">The text.</param>
    /// <returns>One format.</returns>
    private static ClipFormatData[] Text(string text) => [ReplayFormats.ForText(text)];

    /// <summary>The formats of a picture card.</summary>
    /// <returns>One format.</returns>
    private static ClipFormatData[] Picture() => [new ClipFormatData(ClipFormatNames.Png, [1])];

    /// <summary>A history, a clipboard and a target that write down what is done to them.</summary>
    private sealed class Hands : IPasteHands
    {
        /// <summary>The formats of the entries that are there.</summary>
        private readonly Dictionary<long, IReadOnlyList<ClipFormatData>> entries = [];

        /// <summary>How many times Ctrl+V was sent.</summary>
        private int pastes;

        /// <summary>See <see cref="SignsOfLife"/>.</summary>
        private int signsOfLife;

        /// <summary>Completes when the slow target has taken its payload.</summary>
        private readonly TaskCompletionSource slowTarget = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Everything that happened, in order.</summary>
        public List<string> Log { get; } = [];

        /// <summary>The payloads, in order.</summary>
        public List<IReadOnlyList<ClipFormatData>> Written { get; } = [];

        /// <summary>For each payload, whether it tells clipboard histories to leave it alone.</summary>
        public List<bool> KeptOut { get; } = [];

        /// <summary>How patient every wait was to be.</summary>
        public List<PastePatience> Waits { get; } = [];

        /// <summary>The writes of <see cref="Log"/>.</summary>
        public IEnumerable<string> Writes => Log.Where(line => line.StartsWith("write", StringComparison.Ordinal));

        /// <summary>The paste (from 1) before which the target loses the keyboard; 0 for never.</summary>
        public int TargetLeavesBeforePaste { get; init; }

        /// <summary>The entry whose loading fails; 0 for none.</summary>
        public long Unreadable { get; init; }

        /// <summary>The write (from 1) that finds the clipboard held by another program; 0 for none.</summary>
        public int FailsAtWrite { get; init; }

        /// <summary>The entry that is deleted while the target goes away; 0 for none.</summary>
        public long GoneAfterPaste { get; init; }

        /// <summary>Whether the target reads texts only.</summary>
        public bool IgnoresPictures { get; init; }

        /// <summary>The payload (from 1) of which the target asks for nothing; 0 for none.</summary>
        public int Misses { get; init; }

        /// <summary>How often the paste must say that it goes on before a slow target takes its first payload; 0 for a quick one.</summary>
        public int TakesAfterSignsOfLife { get; init; }

        /// <summary>How often the paste said so.</summary>
        public int SignsOfLife => Volatile.Read(ref signsOfLife);

        /// <inheritdoc/>
        public bool IntoABrowser { get; init; }

        /// <summary>Puts an entry into the history.</summary>
        /// <param name="id">Its id.</param>
        /// <returns>Never read by the tests.</returns>
        public IReadOnlyList<ClipFormatData> this[long id]
        {
            get => entries[id];
            init => entries[id] = value;
        }

        /// <summary>One step per entry, each pasting its card as a whole.</summary>
        /// <param name="ids">The entries' ids, also of entries that are gone.</param>
        /// <returns>The steps; a picture's for the entries that are one, a text's for the others.</returns>
        public IReadOnlyList<PasteStep> Steps(params long[] ids) =>
            [.. ids.Select(id => new PasteStep(
                [new CardContent(new ChosenCard(new ClipEntry { Id = id }), [], null) { IsWhole = true }],
                entries.TryGetValue(id, out var formats) && formats[0].Name == ClipFormatNames.Png ? PasteOffer.Picture : PasteOffer.Text))];

        /// <summary>The cards of entries, as a panel hands them over.</summary>
        /// <param name="ids">The entries' ids, also of entries that are gone.</param>
        /// <returns>The cards.</returns>
        public IReadOnlyList<ChosenCard> Cards(params long[] ids) => [.. ids.Select(id => new ChosenCard(new ClipEntry { Id = id, Kind = IsPicture(id) ? ClipKind.Image : ClipKind.Text }))];

        /// <summary>Reads a card as the app does: a picture is a file, all of them called the same.</summary>
        /// <param name="card">The card.</param>
        /// <param name="whole">Whether it may go as the history keeps it.</param>
        /// <param name="names">The names given away.</param>
        /// <returns>Its content; none for an entry that is gone.</returns>
        public Task<CardContent> ReadAsync(ChosenCard card, bool whole, PasteFileNames names)
        {
            long id = card.Entry.Id;
            if (!whole)
            {
                Log.Add($"read {id}");
            }

            return Task.FromResult(
                !entries.TryGetValue(id, out var formats) ? new CardContent(card, [], null)
                : whole ? new CardContent(card, [], null) { IsWhole = true }
                : IsPicture(id) ? new CardContent(card, [@"C:\BC-TEST\" + names.Claim("p.png")], null)
                : new CardContent(card, [], ReplayFormats.TextOf(formats)));
        }

        /// <inheritdoc/>
        public Task<IReadOnlyList<ClipFormatData>> LoadAsync(ClipEntry entry)
        {
            Log.Add($"load {entry.Id}");
            return entry.Id == Unreadable ? throw new IOException("BC-TEST") : Task.FromResult(entries.GetValueOrDefault(entry.Id) ?? []);
        }

        /// <inheritdoc/>
        public Task WriteAsync(IReadOnlyList<ClipFormatData> formats, PayloadStay stay)
        {
            if (Written.Count + 1 == FailsAtWrite)
            {
                throw new IOException("BC-TEST the clipboard is held");
            }

            Written.Add(formats);
            KeptOut.Add(stay == PayloadStay.OutOfHistories);
            string? files = formats.FirstOrDefault(format => format.Name == ClipFormatNames.HDrop) is { } drop
                ? string.Join('|', DropFilesCodec.Decode(drop.Data).Select(path => path[(path.LastIndexOf('\\') + 1)..]))
                : null;
            string? text = ReplayFormats.TextOf(formats);
            Log.Add($"write {(files is null ? text ?? formats[0].Name : text is null ? files : $"{files} and {text}")}, {(stay == PayloadStay.Passing ? "passing" : "last")}");
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task<bool> PasteAsync()
        {
            Log.Add("paste");
            bool sent = ++pastes != TargetLeavesBeforePaste;
            if (!sent)
            {
                entries.Remove(GoneAfterPaste);
            }

            return Task.FromResult(sent);
        }

        /// <inheritdoc/>
        public async Task<PayloadReadings> WaitUntilTakenAsync(PastePatience patience)
        {
            Log.Add("wait");
            Waits.Add(patience);
            if (TakesAfterSignsOfLife > 0)
            {
                await slowTarget.Task;
            }

            bool takes = (!IgnoresPictures || ReplayFormats.TextOf(Written[^1]) is not null) && Written.Count != Misses;
            return new PayloadReadings(takes ? [new PayloadRead(TimeSpan.FromMilliseconds(20), PayloadReader.Target)] : [], AnythingUnread: !takes);
        }

        /// <inheritdoc/>
        public void KeepHoldingKeys()
        {
            if (Interlocked.Increment(ref signsOfLife) == TakesAfterSignsOfLife)
            {
                slowTarget.SetResult();
            }
        }

        /// <summary>Whether an entry is a picture.</summary>
        /// <param name="id">Its id.</param>
        /// <returns><see langword="true"/> for a picture that is there.</returns>
        private bool IsPicture(long id) => entries.TryGetValue(id, out var formats) && formats[0].Name == ClipFormatNames.Png;
    }
}
