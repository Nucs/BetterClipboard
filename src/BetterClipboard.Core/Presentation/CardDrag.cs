using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Presentation;

/// <summary>Where a drag of cards ended (<see cref="CardDrag.EndOf"/>), which alone decides what happens to the panel and the cards.</summary>
public enum CardDragEnd
{
    /// <summary>
    /// Nowhere: Esc, a place that takes nothing, a target that refused, the panel itself. Nothing changes: the panel stays as
    /// it is, with its selection, and nothing is recorded.
    /// </summary>
    GivenUp,

    /// <summary>
    /// On the card it began on, hardly moved or at once: the hand slipped while clicking. The click the list no longer reports is
    /// run after all, so a card pastes whether or not the hand was perfectly still.
    /// </summary>
    Click,

    /// <summary>On a group's icon: every dragged card joins the group; the panel and the selection stay.</summary>
    Group,

    /// <summary>
    /// In another program, which took something. The cards were used, exactly as by a paste: the selection ends, *Move pasted
    /// items to the top* applies, and the panel goes away unless it is pinned.
    /// </summary>
    Program,

    /// <summary>
    /// Over a place that takes a paste but no drop (<see cref="DropPlaces"/>, CLAUDE.md §2.95): BetterClipboard pastes the cards there. All that
    /// follows is that paste's, the keyboard, the history and the panel's going included.
    /// </summary>
    Paste,
}

/// <summary>Which window is in front when a drag of cards is over, compared with its beginning (<see cref="CardDrag.KeyboardAfter"/>).</summary>
public enum CardDragFront
{
    /// <summary>The one that was in front when the drag began; for a panel that has the keyboard, the panel itself.</summary>
    AsBefore,

    /// <summary>
    /// The panel, although it leaves the keyboard with the app: a drop on something of its own makes Windows put its window in
    /// front, whatever the window's style says.
    /// </summary>
    Panel,

    /// <summary>
    /// Another window: the user rested on a taskbar button with the cards in hand, which brings that button's window to the
    /// front, or the program the cards were dropped on came forward by itself.
    /// </summary>
    Other,
}

/// <summary>Who gets the keyboard once a drag of cards is over (<see cref="CardDrag.KeyboardAfter"/>).</summary>
public enum CardDragKeyboard
{
    /// <summary>Whoever has it keeps it: nothing is to be done.</summary>
    AsItIs,

    /// <summary>
    /// The window the cards were dropped on, as the target of a paste gets it: the panel had it and has done its work. Left
    /// alone, Windows would give it to whatever window lies next below.
    /// </summary>
    ToDropWindow,

    /// <summary>The app the user types in, which lost it to the panel by a drop inside the panel.</summary>
    BackToApp,

    /// <summary>
    /// The panel goes on where it stands, over the window that is in front by now, and its next paste goes there: the user
    /// brought that window forward and then gave the drag up.
    /// </summary>
    PanelAgain,

    /// <summary>
    /// The app: a pinned panel leaves the keys to the window the user goes to, here with the cards in hand, until the
    /// shortcut asks for them again.
    /// </summary>
    LeftToApp,
}

/// <summary>
/// The rules of dragging cards out of the panel (CLAUDE.md §2.94) that need no window: what another program is offered, how
/// far a hand may slip before a click becomes a drag, what a drag that ended was, and who gets the keyboard afterwards.
/// </summary>
public static class CardDrag
{
    /// <summary>
    /// How far the pointer goes on either axis, in device-independent pixels, before a press on a card becomes a drag: twice
    /// Windows' own distance, as in WinUI's lists. A smaller one turns the slips of a quick click into drags.
    /// </summary>
    public const double StartDistance = 8;

    /// <summary>
    /// The farthest a drag that took its time may have gone on either axis, in device-independent pixels, and still count as a click
    /// when it ends on its own card. Beyond it the user meant a drag and gave it up by bringing the card home; pasting then would
    /// be a surprise.
    /// </summary>
    public const double ClickReach = 16;

    /// <summary>
    /// How long a drag may go on after the button came up without anybody asking for the cards (<see cref="IsLeftBehind"/>): a program
    /// that takes them asks within tenths of a second.
    /// </summary>
    public static readonly TimeSpan LeftBehindAfter = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Whether a drag was left behind: the button is up, and WinUI goes on as if it were not. It has missed the release then, as it does
    /// when the window the press was made on goes during the drag: the card's picture stood still over the desktop for up to half a
    /// minute, neither Esc nor a click ended it, and nothing arrived. The panel keeps that window (a peek's was the one that went, QA of
    /// 2026-12-25), so this is for a reason nobody has met yet.
    /// </summary>
    /// <param name="sinceLetGo">How long ago the button came up.</param>
    /// <param name="wasAsked">
    /// Whether anybody has asked for what the cards hold since: then a program is taking them, however long it needs. What it asked
    /// for while the pointer was only over it says nothing.
    /// </param>
    /// <param name="windowAnswers">
    /// Whether the window under the pointer answers: one that does not may be busy with the drop, and the drag waits for it.
    /// </param>
    /// <returns><see langword="true"/> when the panel is to end it.</returns>
    public static bool IsLeftBehind(TimeSpan sinceLetGo, bool wasAsked, bool windowAnswers) =>
        sinceLetGo >= LeftBehindAfter && !wasAsked && windowAnswers;

    /// <summary>Whether a press that moved this far is a drag.</summary>
    /// <param name="x">The way since the press to the right (negative to the left), in device-independent pixels.</param>
    /// <param name="y">The way since the press downwards (negative upwards), in device-independent pixels.</param>
    /// <returns><see langword="true"/> once either is more than <see cref="StartDistance"/>; exactly that far is still a click.</returns>
    public static bool Starts(double x, double y) => Math.Abs(x) > StartDistance || Math.Abs(y) > StartDistance;

    /// <summary>
    /// Whether the card a drag begins on joins the selected ones first, and then takes them all along, as in Explorer: the user
    /// held Ctrl, the key that selects one more, and went on to drag instead of letting go. Without it a card that is not
    /// selected goes alone. A drag given up leaves it selected, like the Ctrl+click it nearly was.
    /// </summary>
    /// <param name="ctrl">Whether Ctrl was down when the button went down.</param>
    /// <param name="selecting">Whether any card is selected; with none, a drag begins with a single card and selects nothing.</param>
    /// <param name="isSelected">Whether the card is one of the selected ones: then it is there already, and a drag never takes one out.</param>
    /// <returns><see langword="true"/> when the card is to be selected before <em>every selected card</em> is asked for.</returns>
    public static bool SelectsFirst(bool ctrl, bool selecting, bool isSelected) => ctrl && selecting && !isSelected;

    /// <summary>What a drag that is over was.</summary>
    /// <remarks>
    /// A target's answer comes first: whatever took the cards has them, also when the user pressed Esc a moment too late.
    /// </remarks>
    /// <param name="onGroup">Whether the cards were let go on a group's icon.</param>
    /// <param name="taken">Whether another program took what they hold.</param>
    /// <param name="canceled">Whether Esc, or the program's end, ended the drag rather than the mouse button.</param>
    /// <param name="overItsCard">Whether the pointer was on the card the drag began on when it ended.</param>
    /// <param name="farthest">
    /// The farthest the pointer was from the press on either axis, in device-independent pixels, at any time of the drag: not
    /// where it ended, so a card carried across the screen and brought back is not a click.
    /// </param>
    /// <param name="quick">Whether the button came up within the time of a click (<see cref="IsClick"/>).</param>
    /// <param name="onPlace">
    /// Whether the cards were let go where BetterClipboard pastes them itself, for the program there takes no drop (CLAUDE.md §2.95).
    /// </param>
    /// <returns>The end; <see cref="CardDragEnd.GivenUp"/> when nothing else fits.</returns>
    public static CardDragEnd EndOf(bool onGroup, bool taken, bool canceled, bool overItsCard, double farthest, bool quick, bool onPlace = false)
    {
        if (onGroup)
        {
            return CardDragEnd.Group;
        }

        if (taken)
        {
            return CardDragEnd.Program;
        }

        if (!canceled && onPlace)
        {
            return CardDragEnd.Paste;
        }

        return !canceled && overItsCard && IsClick(farthest, quick) ? CardDragEnd.Click : CardDragEnd.GivenUp;
    }

    /// <summary>
    /// Whether a press on a card that came up on the same card was a click: always when it was quick, as before cards could be
    /// dragged, for a hand that shakes slips by a card's height; and a slow one that hardly moved.
    /// </summary>
    /// <remarks>
    /// Slow and far is a drag the user thought better of: they brought the card home. With the way alone as the measure, a click by an
    /// unsteady hand did nothing at all (15 of 15 slips of 18 to 90 pixels, QA of 2026-12-25).
    /// </remarks>
    /// <param name="farthest">
    /// The farthest the pointer was from the press on either axis while the button was down, in device-independent pixels.
    /// </param>
    /// <param name="quick">
    /// Whether the button came up within the time Windows gives the user for a double click, which those with a slow hand make longer.
    /// </param>
    /// <returns><see langword="true"/> for a quick press, and up to <see cref="ClickReach"/>.</returns>
    public static bool IsClick(double farthest, bool quick) => quick || farthest <= ClickReach;

    /// <summary>
    /// Who gets the keyboard after a drag. A drop into another program is a paste's twin: the panel, if it had the keyboard,
    /// hands it to the program. Every other end leaves the user where they were before the drag, but for a paste where the cards were
    /// let go, which sees to the keyboard itself.
    /// </summary>
    /// <param name="end">What the drag was.</param>
    /// <param name="pinned">Whether the panel stays on screen after a use.</param>
    /// <param name="panelHasKeyboard">Whether the panel has the keyboard, rather than leaving it with the app and taking its keys from there.</param>
    /// <param name="front">Which window is in front now.</param>
    /// <returns>What is to be done; <see cref="CardDragKeyboard.AsItIs"/> in the usual case.</returns>
    public static CardDragKeyboard KeyboardAfter(CardDragEnd end, bool pinned, bool panelHasKeyboard, CardDragFront front)
    {
        if (end == CardDragEnd.Paste)
        {
            return CardDragKeyboard.AsItIs;
        }

        if (panelHasKeyboard)
        {
            return front != CardDragFront.Other ? (end == CardDragEnd.Program ? CardDragKeyboard.ToDropWindow : CardDragKeyboard.AsItIs)
                : end == CardDragEnd.Program || pinned ? CardDragKeyboard.AsItIs
                : CardDragKeyboard.PanelAgain;
        }

        return front switch
        {
            CardDragFront.Panel => CardDragKeyboard.BackToApp,
            CardDragFront.Other when end != CardDragEnd.Program => pinned ? CardDragKeyboard.LeftToApp : CardDragKeyboard.PanelAgain,

            // Dropped into a program, the panel goes, and with it its hold on the keys; a pinned one lets go of them as after a
            // paste. Either way the app has the keyboard already, or the program that came forward.
            _ => CardDragKeyboard.AsItIs,
        };
    }

    /// <summary>
    /// The clipboard formats a drag of these cards offers other programs. Known without reading the store, because every
    /// target the pointer crosses asks for the list, long before one of them asks for the data.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>One text card brings everything it was copied with, so a program that understands formatting gets it, as from a
    /// paste. Several texts are joined, and only their plain text can be.</item>
    /// <item>A picture goes as a file, its own or a temporary PNG: any program that takes files takes it, and any number of
    /// them fit into one drag, which holds one bitmap at most.</item>
    /// <item>A mixed choice offers both; the target takes what it can use, which for many is one of the two.</item>
    /// </list>
    /// </remarks>
    /// <param name="cards">The dragged cards.</param>
    /// <returns>
    /// Canonical names (<see cref="ClipFormatNames"/>), the preferred ones first; empty for no cards: then there is nothing to
    /// drag.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="cards"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<string> Formats(IReadOnlyList<ChosenCard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (BringsItsFormats(cards))
        {
            return [.. cards[0].Entry.FormatNames.Where(name => !ClipFormatNames.IsPrivacyMarker(name))];
        }

        var formats = new List<string>(3);
        if (cards.Any(card => card.IsFile))
        {
            formats.Add(ClipFormatNames.HDrop);

            // Says "copy" to the targets that would move files of the same drive otherwise.
            formats.Add(ClipFormatNames.PreferredDropEffect);
        }

        if (cards.Any(card => !card.IsFile))
        {
            formats.Add(ClipFormatNames.UnicodeText);
        }

        return formats;
    }

    /// <summary>What one format of a drag holds: the cards joined, or their files as one list.</summary>
    /// <param name="format">One of <see cref="Formats"/>, for cards that do not bring formats of their own.</param>
    /// <param name="read">
    /// Reads the cards. Called only for a format that needs it: this may write a picture's file, and a target that asks what
    /// a drop would do must not cost that.
    /// </param>
    /// <returns>
    /// The bytes as they lie on a clipboard; <see langword="null"/> when nothing is left to give (every file is gone, every
    /// text is empty) and for a format the drag does not offer.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="format"/> or <paramref name="read"/> is <see langword="null"/>.</exception>
    public static byte[]? Data(string format, Func<CardContents> read)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(read);
        switch (format)
        {
            case ClipFormatNames.PreferredDropEffect:
                // DROPEFFECT_COPY, a DWORD: what lies in the user's folders is never moved by a drag from a history.
                return [1, 0, 0, 0];
            case ClipFormatNames.HDrop:
                return read().Files is { Count: > 0 } files ? DropFilesCodec.Encode(files) : null;
            case ClipFormatNames.UnicodeText:
                return TextOf(read()) is { Length: > 0 } text ? UnicodeTextCodec.Encode(text) : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// The text of several cards, joined as in a paste (<see cref="PastePlan.JoinLines"/>): each begins on a line of its own.
    /// Cards without text leave no trace, so a mixed choice's files do not show up in it.
    /// </summary>
    /// <param name="contents">The cards.</param>
    /// <returns>The text, CRLF between the cards; empty when no card has any.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="contents"/> is <see langword="null"/>.</exception>
    public static string TextOf(CardContents contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        return PastePlan.JoinLines(contents.Cards.Select(card => card.Text ?? ""));
    }

    /// <summary>
    /// Whether the drag is one stored text card, which goes with every format it was copied with instead of only its text.
    /// </summary>
    /// <param name="cards">The dragged cards.</param>
    /// <returns>
    /// <see langword="true"/> for one stored card that is neither a picture nor files and knows its formats; a command or a
    /// prompt that is not stored has none but its text.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="cards"/> is <see langword="null"/>.</exception>
    public static bool BringsItsFormats(IReadOnlyList<ChosenCard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return cards is [{ IsStored: true, IsFile: false } only] && only.Entry.FormatNames.Count > 0;
    }
}
