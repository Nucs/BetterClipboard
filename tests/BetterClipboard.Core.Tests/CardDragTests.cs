using BetterClipboard.Core.Content;
using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The rules of dragging cards out of the panel (<see cref="CardDrag"/>): what other programs are offered, and what a drag
/// that ended was. The drag itself is checked on a desktop.
/// </summary>
public sealed class CardDragTests
{
    /// <summary>
    /// One text card brings the formats it was copied with, in their order, and never a privacy marker: a program that
    /// understands formatting gets it, as from a paste.
    /// </summary>
    [Fact]
    public void OneTextCard_OffersEverythingItWasCopiedWith()
    {
        ChosenCard card = Stored(ClipKind.RichText, ClipFormatNames.Html, ClipFormatNames.CanIncludeInHistory, ClipFormatNames.Rtf, ClipFormatNames.UnicodeText);

        Assert.True(CardDrag.BringsItsFormats([card]));
        Assert.Equal([ClipFormatNames.Html, ClipFormatNames.Rtf, ClipFormatNames.UnicodeText], CardDrag.Formats([card]));
    }

    /// <summary>Pictures and files go as files, alone and together, and say that they are copied, never moved.</summary>
    /// <param name="kinds">The kinds of the dragged cards.</param>
    [Theory]
    [InlineData(ClipKind.Image)]
    [InlineData(ClipKind.Files)]
    [InlineData(ClipKind.Image, ClipKind.Image, ClipKind.Files)]
    public void PicturesAndFiles_OfferFiles(params ClipKind[] kinds)
    {
        ChosenCard[] cards = [.. kinds.Select(kind => Stored(kind, ClipFormatNames.Png, ClipFormatNames.Dib, ClipFormatNames.HDrop))];

        Assert.False(CardDrag.BringsItsFormats(cards));
        Assert.Equal([ClipFormatNames.HDrop, ClipFormatNames.PreferredDropEffect], CardDrag.Formats(cards));
    }

    /// <summary>Several texts offer their plain text only: formatted texts of several programs cannot be joined.</summary>
    /// <param name="kind">The kind of both cards.</param>
    [Theory]
    [InlineData(ClipKind.Text)]
    [InlineData(ClipKind.RichText)]
    [InlineData(ClipKind.Link)]
    [InlineData(ClipKind.Color)]
    public void SeveralTexts_OfferPlainText(ClipKind kind)
    {
        ChosenCard[] cards = [Stored(kind, ClipFormatNames.UnicodeText, ClipFormatNames.Html), Stored(kind, ClipFormatNames.UnicodeText)];

        Assert.False(CardDrag.BringsItsFormats(cards));
        Assert.Equal([ClipFormatNames.UnicodeText], CardDrag.Formats(cards));
    }

    /// <summary>A mixed choice offers both, the files first, whatever the order of the cards: an app's drop code asks for files before text.</summary>
    [Fact]
    public void MixedCards_OfferFilesAndText()
    {
        ChosenCard text = Stored(ClipKind.Text, ClipFormatNames.UnicodeText);
        ChosenCard picture = Stored(ClipKind.Image, ClipFormatNames.Png);

        string[] both = [ClipFormatNames.HDrop, ClipFormatNames.PreferredDropEffect, ClipFormatNames.UnicodeText];
        Assert.Equal(both, CardDrag.Formats([text, picture]));
        Assert.Equal(both, CardDrag.Formats([picture, text]));
    }

    /// <summary>
    /// Cards that are not stored offer what they stand for: a file opened in Everything its file, a command and a prompt their
    /// text. Their entry only presents them, so its kind and formats must not decide.
    /// </summary>
    [Fact]
    public void CardsThatAreNotStored_OfferWhatTheyStandFor()
    {
        Assert.Equal([ClipFormatNames.HDrop, ClipFormatNames.PreferredDropEffect], CardDrag.Formats([Pick()]));
        Assert.Equal([ClipFormatNames.UnicodeText], CardDrag.Formats([Command()]));
        Assert.Equal([ClipFormatNames.UnicodeText], CardDrag.Formats([Prompt()]));
        Assert.Equal(
            [ClipFormatNames.HDrop, ClipFormatNames.PreferredDropEffect, ClipFormatNames.UnicodeText],
            CardDrag.Formats([Command(), Pick(), Prompt()]));
    }

    /// <summary>A text that is nothing but paths stays a text, as it does in a paste, although the Files tab lists it.</summary>
    [Fact]
    public void PathsCopiedAsText_StayText()
    {
        var card = new ChosenCard(new ClipEntry { Id = 7, Kind = ClipKind.Text, PathCount = 2, FormatNames = [ClipFormatNames.UnicodeText] });

        Assert.False(card.IsFile);
        Assert.Equal([ClipFormatNames.UnicodeText], CardDrag.Formats([card]));
    }

    /// <summary>A stored text whose formats are unknown still offers its text, and no cards offer nothing: then no drag begins.</summary>
    [Fact]
    public void UnknownFormatsAndNoCards()
    {
        Assert.Equal([ClipFormatNames.UnicodeText], CardDrag.Formats([Stored(ClipKind.Text)]));
        Assert.Empty(CardDrag.Formats([]));
    }

    /// <summary>
    /// The files of all cards are one list, the texts one text, and neither shows up in the other: a mail that takes the
    /// files gets no paths as text, an editor that takes the text gets no file names.
    /// </summary>
    [Fact]
    public void TheData_IsOneListOfFilesAndOneText()
    {
        var contents = new CardContents(
        [
            new CardContent(Stored(ClipKind.Image), [@"C:\BC-TEST\1.png"], null),
            new CardContent(Stored(ClipKind.Text), [], "BC-TEST one"),
            new CardContent(Stored(ClipKind.Files), [@"C:\BC-TEST\2.txt", @"C:\BC-TEST\3.txt"], null),
            new CardContent(Stored(ClipKind.Text), [], "BC-TEST two"),
        ]);

        Assert.Equal(
            [@"C:\BC-TEST\1.png", @"C:\BC-TEST\2.txt", @"C:\BC-TEST\3.txt"],
            DropFilesCodec.Decode(CardDrag.Data(ClipFormatNames.HDrop, () => contents)!));
        Assert.Equal("BC-TEST one\r\nBC-TEST two", UnicodeTextCodec.Decode(CardDrag.Data(ClipFormatNames.UnicodeText, () => contents)!));
        Assert.Null(CardDrag.Data(ClipFormatNames.Html, () => contents));
    }

    /// <summary>
    /// Asking what a drop would do reads nothing: a window the pointer only crosses must not make BetterClipboard write
    /// pictures into the temporary folder.
    /// </summary>
    [Fact]
    public void TheDropEffect_IsCopy_AndReadsNothing() =>
        Assert.Equal([1, 0, 0, 0], CardDrag.Data(ClipFormatNames.PreferredDropEffect, () => throw new InvalidOperationException("read")));

    /// <summary>Cards with nothing left give nothing, so the target is told the format is not there instead of getting an empty one.</summary>
    [Fact]
    public void CardsWithNothingLeft_GiveNothing()
    {
        var contents = new CardContents([new CardContent(Stored(ClipKind.Files), [], null), new CardContent(Stored(ClipKind.Text), [], "")]);

        Assert.Null(CardDrag.Data(ClipFormatNames.HDrop, () => contents));
        Assert.Null(CardDrag.Data(ClipFormatNames.UnicodeText, () => contents));
    }

    /// <summary>Joined texts begin on lines of their own, without a blank line after one that ends with a line break.</summary>
    /// <param name="first">The first text.</param>
    /// <param name="second">The second text.</param>
    /// <param name="joined">What the target gets.</param>
    [Theory]
    [InlineData("one", "two", "one\r\ntwo")]
    [InlineData("one\r\n", "two", "one\r\ntwo")]
    [InlineData("one\n", "two\n", "one\ntwo\n")]
    [InlineData("one", "", "one")]
    [InlineData("", "two", "two")]
    [InlineData("one\r\n\r\n", "two", "one\r\n\r\ntwo")]
    public void Texts_AreJoinedLineByLine(string first, string second, string joined)
    {
        CardContent[] cards = [new(Stored(ClipKind.Text), [], first), new(Stored(ClipKind.Image), [@"C:\BC-TEST\1.png"], null), new(Stored(ClipKind.Text), [], second)];
        Assert.Equal(joined, CardDrag.TextOf(new CardContents(cards)));
    }

    /// <summary>
    /// A press that moves by up to 8 device-independent pixels stays a click, in every direction; the next one makes it a
    /// drag. A smaller distance made quick clicks into drags that pasted nothing.
    /// </summary>
    /// <param name="x">The way to the right.</param>
    /// <param name="y">The way downwards.</param>
    /// <param name="starts">Whether it is a drag.</param>
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(8, 0, false)]
    [InlineData(-8, 8, false)]
    [InlineData(0, -8, false)]
    [InlineData(8.01, 0, true)]
    [InlineData(0, -8.5, true)]
    [InlineData(-9, 3, true)]
    public void APressBecomesADrag_BeyondEightPixels(double x, double y, bool starts) => Assert.Equal(starts, CardDrag.Starts(x, y));

    /// <summary>
    /// Ctrl held at the press takes the pressed card along with the selected ones, as in Explorer; nothing else selects a card
    /// by dragging it, and with nothing selected Ctrl means nothing here.
    /// </summary>
    /// <param name="ctrl">Ctrl was down at the press.</param>
    /// <param name="selecting">Cards are selected.</param>
    /// <param name="isSelected">The pressed card is one of them.</param>
    /// <param name="joins">Whether it joins them.</param>
    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, false)]
    [InlineData(false, false, false, false)]
    public void ACtrlDrag_SelectsItsCardFirst(bool ctrl, bool selecting, bool isSelected, bool joins) =>
        Assert.Equal(joins, CardDrag.SelectsFirst(ctrl, selecting, isSelected));

    /// <summary>
    /// What a drag was, by how it ended: a click when it ended on its own card, at once or after a small slip. Slow and far, the user
    /// brought the card home.
    /// </summary>
    /// <param name="onGroup">Let go on a group's icon.</param>
    /// <param name="taken">Another program took the cards.</param>
    /// <param name="canceled">Esc ended it.</param>
    /// <param name="overItsCard">It ended on the card it began on.</param>
    /// <param name="farthest">The farthest it went.</param>
    /// <param name="quick">Whether it took no longer than a click.</param>
    /// <param name="expected">What it was.</param>
    [Theory]
    [InlineData(false, false, false, true, 9, false, CardDragEnd.Click)]
    [InlineData(false, false, false, true, 16, false, CardDragEnd.Click)]
    [InlineData(false, false, false, true, 16.5, false, CardDragEnd.GivenUp)]
    [InlineData(false, false, false, true, 700, false, CardDragEnd.GivenUp)]
    [InlineData(false, false, false, true, 90, true, CardDragEnd.Click)]
    [InlineData(false, false, false, false, 10, false, CardDragEnd.GivenUp)]
    [InlineData(false, false, false, false, 90, true, CardDragEnd.GivenUp)]
    [InlineData(false, false, true, true, 9, false, CardDragEnd.GivenUp)]
    [InlineData(false, false, true, true, 9, true, CardDragEnd.GivenUp)]
    [InlineData(false, true, false, false, 700, false, CardDragEnd.Program)]
    [InlineData(false, true, false, false, 300, true, CardDragEnd.Program)]
    [InlineData(false, true, true, false, 700, false, CardDragEnd.Program)]
    [InlineData(true, false, false, false, 120, false, CardDragEnd.Group)]
    [InlineData(true, false, false, false, 120, true, CardDragEnd.Group)]
    [InlineData(true, true, false, false, 120, false, CardDragEnd.Group)]
    public void HowADragEnded(bool onGroup, bool taken, bool canceled, bool overItsCard, double farthest, bool quick, CardDragEnd expected) =>
        Assert.Equal(expected, CardDrag.EndOf(onGroup, taken, canceled, overItsCard, farthest, quick));

    /// <summary>
    /// Who gets the keyboard after a drag, for a panel that leaves it with the app, the default. The drop inside the panel is
    /// the one that needs help: Windows puts the panel in front for it, and the app's rename would end.
    /// </summary>
    /// <param name="end">What the drag was.</param>
    /// <param name="pinned">Whether the panel is pinned.</param>
    /// <param name="front">Who is in front.</param>
    /// <param name="expected">What is to be done.</param>
    [Theory]
    [InlineData(CardDragEnd.GivenUp, false, CardDragFront.AsBefore, CardDragKeyboard.AsItIs)]
    [InlineData(CardDragEnd.GivenUp, true, CardDragFront.AsBefore, CardDragKeyboard.AsItIs)]
    [InlineData(CardDragEnd.GivenUp, false, CardDragFront.Panel, CardDragKeyboard.BackToApp)]
    [InlineData(CardDragEnd.GivenUp, false, CardDragFront.Other, CardDragKeyboard.PanelAgain)]
    [InlineData(CardDragEnd.GivenUp, true, CardDragFront.Other, CardDragKeyboard.LeftToApp)]
    [InlineData(CardDragEnd.Click, false, CardDragFront.AsBefore, CardDragKeyboard.AsItIs)]
    [InlineData(CardDragEnd.Group, false, CardDragFront.AsBefore, CardDragKeyboard.AsItIs)]
    [InlineData(CardDragEnd.Group, false, CardDragFront.Panel, CardDragKeyboard.BackToApp)]
    [InlineData(CardDragEnd.Group, true, CardDragFront.Panel, CardDragKeyboard.BackToApp)]
    [InlineData(CardDragEnd.Program, false, CardDragFront.AsBefore, CardDragKeyboard.AsItIs)]
    [InlineData(CardDragEnd.Program, false, CardDragFront.Other, CardDragKeyboard.AsItIs)]
    [InlineData(CardDragEnd.Program, true, CardDragFront.Other, CardDragKeyboard.AsItIs)]
    public void KeyboardAfterADrag_WhileTheAppKeepsIt(CardDragEnd end, bool pinned, CardDragFront front, CardDragKeyboard expected) =>
        Assert.Equal(expected, CardDrag.KeyboardAfter(end, pinned, panelHasKeyboard: false, front));

    /// <summary>
    /// The same for a panel that has the keyboard: a drop into a program hands it to that program, as a paste does, and nothing
    /// else takes it from the panel unless it is pinned.
    /// </summary>
    /// <param name="end">What the drag was.</param>
    /// <param name="pinned">Whether the panel is pinned.</param>
    /// <param name="front">Who is in front.</param>
    /// <param name="expected">What is to be done.</param>
    [Theory]
    [InlineData(CardDragEnd.GivenUp, false, CardDragFront.AsBefore, CardDragKeyboard.AsItIs)]
    [InlineData(CardDragEnd.GivenUp, false, CardDragFront.Panel, CardDragKeyboard.AsItIs)]
    [InlineData(CardDragEnd.GivenUp, false, CardDragFront.Other, CardDragKeyboard.PanelAgain)]
    [InlineData(CardDragEnd.GivenUp, true, CardDragFront.Other, CardDragKeyboard.AsItIs)]
    [InlineData(CardDragEnd.Group, false, CardDragFront.AsBefore, CardDragKeyboard.AsItIs)]
    [InlineData(CardDragEnd.Program, false, CardDragFront.AsBefore, CardDragKeyboard.ToDropWindow)]
    [InlineData(CardDragEnd.Program, true, CardDragFront.AsBefore, CardDragKeyboard.ToDropWindow)]
    [InlineData(CardDragEnd.Program, false, CardDragFront.Other, CardDragKeyboard.AsItIs)]
    public void KeyboardAfterADrag_WhileThePanelHasIt(CardDragEnd end, bool pinned, CardDragFront front, CardDragKeyboard expected) =>
        Assert.Equal(expected, CardDrag.KeyboardAfter(end, pinned, panelHasKeyboard: true, front));

    /// <summary>
    /// Let go where BetterClipboard pastes itself (CLAUDE.md §2.95), a drag is that paste, however far or quickly it went. What a program
    /// took, or a group, is theirs all the same, and Esc still ends a drag without anything.
    /// </summary>
    /// <param name="onGroup">Let go on a group's icon.</param>
    /// <param name="taken">Another program took the cards.</param>
    /// <param name="canceled">Esc ended it.</param>
    /// <param name="overItsCard">The pointer was over the card's own place, where the panel stands no more.</param>
    /// <param name="quick">Whether it took no longer than a click.</param>
    /// <param name="expected">What it was.</param>
    [Theory]
    [InlineData(false, false, false, false, false, CardDragEnd.Paste)]
    [InlineData(false, false, false, true, true, CardDragEnd.Paste)]
    [InlineData(false, false, true, false, false, CardDragEnd.GivenUp)]
    [InlineData(false, true, false, false, false, CardDragEnd.Program)]
    [InlineData(true, false, false, false, false, CardDragEnd.Group)]
    public void LetGoWhereAPasteGoes(bool onGroup, bool taken, bool canceled, bool overItsCard, bool quick, CardDragEnd expected) =>
        Assert.Equal(expected, CardDrag.EndOf(onGroup, taken, canceled, overItsCard, farthest: 300, quick, onPlace: true));

    /// <summary>
    /// A paste where the cards were let go gives the keyboard to its target itself, once the panel is out of the way: nothing else may move
    /// it meanwhile, whoever is in front.
    /// </summary>
    /// <param name="front">Who is in front.</param>
    [Theory]
    [InlineData(CardDragFront.AsBefore)]
    [InlineData(CardDragFront.Panel)]
    [InlineData(CardDragFront.Other)]
    public void APasteWhereLetGo_SeesToTheKeyboardItself(CardDragFront front)
    {
        foreach (bool pinned in (bool[])[false, true])
        {
            Assert.Equal(CardDragKeyboard.AsItIs, CardDrag.KeyboardAfter(CardDragEnd.Paste, pinned, panelHasKeyboard: false, front));
            Assert.Equal(CardDragKeyboard.AsItIs, CardDrag.KeyboardAfter(CardDragEnd.Paste, pinned, panelHasKeyboard: true, front));
        }
    }

    /// <summary>
    /// The way a hand may slip is the same on every screen: 8 device-independent pixels are 8 pixels at 100 % and 12 at 150 %.
    /// </summary>
    /// <param name="scale">The monitor's scale; 0 before the panel's content is loaded counts as 100 %.</param>
    /// <param name="still">The way in pixels that is still a click.</param>
    [Theory]
    [InlineData(1.0, 8)]
    [InlineData(1.5, 12)]
    [InlineData(2.0, 16)]
    [InlineData(0.0, 8)]
    public void AHandMaySlip_ByTheSameWayOnEveryScreen(double scale, int still)
    {
        var track = new CardDragTrack(100, 200, scale, At(0));
        Assert.False(track.Look(100 - still, 200 + still, buttonDown: true, At(15)));
        Assert.False(track.IsDrag);
        Assert.Equal(CardDrag.StartDistance, track.Farthest);

        Assert.True(track.Look(100, 200 - still - 1, buttonDown: true, At(30)));
        Assert.True(track.IsDrag);

        // Only one look begins the drag, wherever the mouse goes from there.
        Assert.False(track.Look(100, 200 - still - 40, buttonDown: true, At(45)));
        Assert.True(track.IsHeld);
    }

    /// <summary>
    /// The way back does not make a drag shorter, and what the mouse does after the button came up does not make it longer;
    /// a second press while a slow program still takes the cards is not this drag's.
    /// </summary>
    [Fact]
    public void ADrag_IsAsLongAsItsFarthestPlace_WhileTheButtonIsDown()
    {
        var track = new CardDragTrack(0, 0, 1, At(0));
        Assert.True(track.Look(9, 0, buttonDown: true, At(15)));
        track.Look(-300, 20, buttonDown: true, At(400));
        track.Look(2, 1, buttonDown: true, At(415));
        Assert.Equal(300, track.Farthest);

        Assert.False(track.Look(900, 900, buttonDown: false, At(430)));
        Assert.False(track.IsHeld);
        Assert.False(track.EndedUnseen);
        Assert.False(track.Look(1200, 900, buttonDown: true, At(2_000)));
        Assert.False(track.IsHeld);
        Assert.False(track.Look(1200, 900, buttonDown: false, At(4_000)));
        Assert.Equal(300, track.Farthest);
        Assert.True(track.IsDrag);
    }

    /// <summary>
    /// The looks come every 15 ms, but the first drag after a start can keep the panel's thread busy for half a second. A flick over
    /// 30 pixels was seen only at its beginning then, and its card was pasted: after such a gap the place at which the mouse is
    /// found counts, too. The slip of a clicking hand stays a click, and so does one that ended in time.
    /// </summary>
    [Fact]
    public void AReleaseNobodySaw_CountsWhereTheMouseIsFound()
    {
        var flick = new CardDragTrack(0, 0, 1, At(0));
        flick.Look(9, 0, buttonDown: true, At(15));
        Assert.False(flick.EndedUnseen);
        flick.Look(30, 0, buttonDown: false, At(560));
        Assert.Equal(30, flick.Farthest);

        // And where it is found then is where the cards were let go, as far as anybody can tell; the next looks change nothing about that.
        Assert.True(flick.EndedUnseen);
        flick.Look(500, 0, buttonDown: false, At(575));
        Assert.True(flick.EndedUnseen);
        Assert.Equal(30, flick.Farthest);
        Assert.False(CardDrag.IsClick(flick.Farthest, quick: false));

        var slip = new CardDragTrack(0, 0, 1, At(0));
        slip.Look(9, 0, buttonDown: true, At(15));
        slip.Look(10, 2, buttonDown: false, At(560));
        Assert.True(CardDrag.IsClick(slip.Farthest, quick: false));

        var unseen = new CardDragTrack(0, 0, 1, At(0));
        unseen.Look(-40, 0, buttonDown: false, At(300));
        Assert.Equal(40, unseen.Farthest);
        Assert.False(unseen.IsDrag);

        // Seen in time, the hand has gone on to the next card by the look after the release.
        var click = new CardDragTrack(0, 0, 1, At(0));
        click.Look(9, 0, buttonDown: true, At(15));
        click.Look(60, 40, buttonDown: false, At(45));
        Assert.True(CardDrag.IsClick(click.Farthest, quick: false));
    }

    /// <summary>
    /// How long the button was down is known up to the last look, and no longer grows once it came up: a press that began long ago
    /// is no quick one because the program that takes its cards needs its time.
    /// </summary>
    [Fact]
    public void APress_LastsUntilTheButtonIsFoundUp()
    {
        var press = new CardDragTrack(0, 0, 1, At(100));
        Assert.Equal(TimeSpan.Zero, press.Lasted);
        press.Look(4, 0, buttonDown: true, At(115));
        Assert.Equal(At(15), press.Lasted);
        Assert.Equal(TimeSpan.Zero, press.SinceUp(At(200)));
        press.Look(30, 0, buttonDown: false, At(220));
        Assert.Equal(At(120), press.Lasted);
        Assert.Equal(At(35), press.SinceUp(At(255)));

        // Neither the looks after it nor the next press count for this one.
        press.Look(30, 0, buttonDown: false, At(900));
        press.Look(30, 0, buttonDown: true, At(1_000));
        Assert.Equal(At(120), press.Lasted);
    }

    /// <summary>
    /// A drag that goes on although the button is up is ended by the panel, but not from under a program that takes the cards: one
    /// that has asked for them may need long, and one that does not answer may be busy with the drop.
    /// </summary>
    /// <param name="milliseconds">How long ago the button came up.</param>
    /// <param name="wasAsked">Whether anybody asked for the cards.</param>
    /// <param name="windowAnswers">Whether the window under the pointer answers.</param>
    /// <param name="expected">Whether the drag is ended.</param>
    [Theory]
    [InlineData(1_000, false, true, true)]
    [InlineData(20_000, false, true, true)]
    [InlineData(985, false, true, false)]
    [InlineData(20_000, true, true, false)]
    [InlineData(20_000, false, false, false)]
    public void ADragLeftBehind_IsEnded(int milliseconds, bool wasAsked, bool windowAnswers, bool expected) =>
        Assert.Equal(expected, CardDrag.IsLeftBehind(At(milliseconds), wasAsked, windowAnswers));

    /// <summary>A button that came up before the mouse went far enough was a click, wherever the mouse is at the next look.</summary>
    [Fact]
    public void AClick_NeverBecomesADrag()
    {
        var track = new CardDragTrack(0, 0, 1, At(0));
        Assert.False(track.Look(5, 5, buttonDown: true, At(15)));
        Assert.False(track.Look(60, 5, buttonDown: false, At(30)));
        Assert.False(track.IsDrag);
        Assert.False(track.IsHeld);
        Assert.Equal(5, track.Farthest);
    }

    /// <summary>A moment on the clock of these tests.</summary>
    /// <param name="milliseconds">Milliseconds since its start.</param>
    /// <returns>The moment.</returns>
    private static TimeSpan At(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    /// <summary>
    /// The picture under the pointer: a card of the panel at its usual width fits, a wide one is cut at its right rather than
    /// drawn too small to read, a high one at its end, and nothing is ever drawn larger than in the list.
    /// </summary>
    /// <param name="cardWidth">The card's width.</param>
    /// <param name="cardHeight">The card's height.</param>
    /// <param name="scale">How much smaller it is drawn.</param>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">The picture's height.</param>
    [Theory]
    [InlineData(375, 100, 0.8, 300, 80)]
    [InlineData(200, 60, 1, 200, 60)]
    [InlineData(1000, 100, 0.75, 300, 75)]
    [InlineData(300, 900, 1, 300, 110)]
    public void Picture_KeepsAHandySize(double cardWidth, double cardHeight, double scale, double width, double height)
    {
        var picture = CardDragPicture.Of(cardWidth, cardHeight, cardWidth / 2, cardHeight / 2, 1);
        Assert.Equal(scale, picture.Scale, 6);
        Assert.Equal(width, picture.Width, 6);
        Assert.Equal(height, picture.Height, 6);
    }

    /// <summary>The pointer holds the card where the user took it, and never beside the picture when that part is cut off.</summary>
    /// <param name="x">Where the card was taken, from its left.</param>
    /// <param name="y">Where the card was taken, from its top.</param>
    /// <param name="pointerX">Where the pointer is in the picture.</param>
    /// <param name="pointerY">Where the pointer is in the picture.</param>
    [Theory]
    [InlineData(200, 40, 150, 30)]
    [InlineData(990, 95, 290, 65)]
    [InlineData(0, 0, 10, 10)]
    [InlineData(-3, 60, 10, 45)]
    public void Picture_IsHeldWhereTheCardWasTaken(double x, double y, double pointerX, double pointerY)
    {
        var picture = CardDragPicture.Of(1000, 100, x, y, 1);
        Assert.Equal(pointerX, picture.PointerX, 6);
        Assert.Equal(pointerY, picture.PointerY, 6);
    }

    /// <summary>Up to three cards are seen behind one another; the number beside them tells the rest.</summary>
    /// <param name="cards">How many are dragged.</param>
    /// <param name="sheets">How many are seen.</param>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(400, 3)]
    public void Picture_ShowsUpToThreeCards(int cards, int sheets) => Assert.Equal(sheets, CardDragPicture.Of(300, 80, 10, 10, cards).Sheets);

    /// <summary>A row that left the list has no size: there is no picture then, and the drag goes on without one.</summary>
    [Fact]
    public void Picture_OfNothing_IsEmpty()
    {
        Assert.Equal(0, CardDragPicture.Of(0, 80, 0, 0, 3).Sheets);
        Assert.Equal(0, CardDragPicture.Of(300, double.NaN, 0, 0, 3).Width);

        // A sliver of a card is held at its middle.
        Assert.Equal(6, CardDragPicture.Of(300, 12, 0, 0, 1).PointerY);
    }

    /// <summary>
    /// A press that ended on its card is a click when it was quick, however far the hand slipped on the card, as it was before cards could
    /// be dragged; a slow one only as far as an unsteady hand slips. In a drag that ended there and without one.
    /// </summary>
    /// <param name="farthest">The farthest the pointer went, in device-independent pixels.</param>
    /// <param name="quick">Whether the button came up within the time of a double click.</param>
    /// <param name="click">Whether it was a click.</param>
    [Theory]
    [InlineData(0, false, true)]
    [InlineData(CardDrag.ClickReach, false, true)]
    [InlineData(CardDrag.ClickReach + 0.1, false, false)]
    [InlineData(300, false, false)]
    [InlineData(0, true, true)]
    [InlineData(18, true, true)]
    [InlineData(90, true, true)]
    public void APress_IsAClickWithinReach(double farthest, bool quick, bool click)
    {
        Assert.Equal(click, CardDrag.IsClick(farthest, quick));
        Assert.Equal(click ? CardDragEnd.Click : CardDragEnd.GivenUp, CardDrag.EndOf(onGroup: false, taken: false, canceled: false, overItsCard: true, farthest, quick));
    }

    /// <summary>The rules refuse a missing list instead of offering nothing silently.</summary>
    [Fact]
    public void NullCards_AreRefused()
    {
        Assert.Throws<ArgumentNullException>(() => CardDrag.Formats(null!));
        Assert.Throws<ArgumentNullException>(() => CardDrag.BringsItsFormats(null!));
        Assert.Throws<ArgumentNullException>(() => CardDrag.TextOf(null!));
        Assert.Throws<ArgumentNullException>(() => CardDrag.Data(null!, () => new CardContents([])));
        Assert.Throws<ArgumentNullException>(() => CardDrag.Data(ClipFormatNames.HDrop, null!));
    }

    /// <summary>A stored card.</summary>
    /// <param name="kind">Its kind.</param>
    /// <param name="formats">The formats it was copied with.</param>
    /// <returns>The card.</returns>
    private static ChosenCard Stored(ClipKind kind, params string[] formats) => new(new ClipEntry { Id = 1, Kind = kind, FormatNames = formats });

    /// <summary>The card of a file opened in Everything, which nothing has stored yet.</summary>
    /// <returns>The card.</returns>
    private static ChosenCard Pick() =>
        new(new ClipEntry { Id = -1, Kind = ClipKind.Files }, Pick: new EverythingPick(@"C:\BC-TEST\a.txt", false, null, null, 1, null));

    /// <summary>The card of a command its shell remembers, which nothing has stored yet.</summary>
    /// <returns>The card.</returns>
    private static ChosenCard Command() =>
        new(new ClipEntry { Id = -2, Kind = ClipKind.Text, FormatNames = [ClipFormatNames.Html] }, Command: new ShellCommand(ShellKind.Cmd, "BC-TEST dir", 1, null, "BC-TEST"));

    /// <summary>The card of an archived prompt.</summary>
    /// <returns>The card.</returns>
    private static ChosenCard Prompt()
    {
        var prompt = new PromptSummary
        {
            Id = 1,
            Agent = PromptAgent.ClaudeCode,
            TextHash = "BC-TEST-hash",
            Preview = "BC-TEST",
            LastSentUtc = DateTimeOffset.UnixEpoch,
            FirstSentUtc = DateTimeOffset.UnixEpoch,
            Sends = 1,
        };
        return new ChosenCard(new ClipEntry { Id = -3, Kind = ClipKind.Text }, Prompt: prompt);
    }
}
