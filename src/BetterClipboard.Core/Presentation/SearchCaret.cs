using System.Globalization;
using System.Text;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// When the caret the panel draws in its search box shows, and when it blinks: what WinUI does for the caret of its own text
/// boxes, which it cannot draw while the panel leaves the keyboard with the app the user types in (CLAUDE.md §2.74). Pure:
/// the app reads Windows' settings and asks this at every turn, so the rules are unit-tested.
/// </summary>
/// <param name="Half">
/// How long the caret is on, and then off, in one blink (Windows' cursor blink rate); <see cref="TimeSpan.Zero"/> when it
/// does not blink (Control Panel's "None", or blinking switched off for the session): it then stays on.
/// </param>
/// <param name="BlinkFor">
/// How long it blinks once it started, in whole blinks (on and off): WinUI's five seconds, rounded down; then it stays on
/// until the next change. <see cref="TimeSpan.Zero"/> means it never blinks.
/// </param>
/// <remarks>
/// <para>
/// <b>WinUI's numbers</b> (microsoft-ui-xaml, <c>TextBoxHelpers.cpp</c> <c>GetCaretBlinkingPeriod</c>,
/// <c>TextSelectionSettings.cpp</c>, <c>TextBoxView.cpp</c>, read 2026-11-27): the blink time is Windows' own
/// (<c>GetCaretBlinkTime</c>, used only while <c>SM_CARETBLINKINGENABLED</c> allows it), 500 ms when Windows answers 0, at most
/// 10 s, and no blinking for <c>INFINITE</c>; a blink is on for one blink time and off for one (the storyboard's up plateau and
/// ramp down, 0.38 + 0.12 of the period); blinking starts one second after the caret last moved and pauses, on, after the five
/// seconds' worth of whole blinks (<c>m_rCaretBlinkStart</c>, <c>m_rCaretBlinkTimeout</c>) — to save power.
/// </para>
/// <para>
/// <b>One difference, on purpose:</b> at a caret move WinUI only restarts its one-second timer
/// (<c>CTextBoxView::ResumeCaretBlink</c>) and leaves a blink that is running alone, so its caret can be off for a moment
/// right after a key. This one is on from every change (typing, the panel showing) until it starts blinking, as a classic
/// Windows caret is, so a key never lands while the caret is gone.
/// </para>
/// </remarks>
public readonly record struct CaretBlink(TimeSpan Half, TimeSpan BlinkFor)
{
    /// <summary>How long the caret stays on after a change before it starts blinking (WinUI's <c>m_rCaretBlinkStart</c>).</summary>
    public static readonly TimeSpan StartAfter = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long the caret blinks before it stays on, rounded down to whole blinks (WinUI's <c>m_rCaretBlinkTimeout</c>, a
    /// power-saving rule: a caret that blinks for ever keeps the screen drawing for ever).
    /// </summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>The blink time used when Windows answers 0 (WinUI's <c>DEFAULT_TEXTBOX_BLINK_TIME</c>).</summary>
    public const uint DefaultBlinkMilliseconds = 500;

    /// <summary>The longest blink time honored; a longer one is cut to this (WinUI's upper bound).</summary>
    public const uint MaxBlinkMilliseconds = 10_000;

    /// <summary>What <c>GetCaretBlinkTime</c> answers when the caret does not blink (<c>INFINITE</c>, Control Panel's "None").</summary>
    public const uint NoBlink = uint.MaxValue;

    /// <summary>A caret that never blinks: on whenever it shows.</summary>
    public static CaretBlink Steady => default;

    /// <summary>Whether the caret blinks at all (else it is on for as long as it shows).</summary>
    public bool Blinks => Half > TimeSpan.Zero && BlinkFor > TimeSpan.Zero;

    /// <summary>
    /// The blink Windows' settings ask for, the way WinUI reads them for its own text boxes (see the type's remarks).
    /// </summary>
    /// <param name="blinkMilliseconds">What <c>GetCaretBlinkTime</c> answered: milliseconds, 0 on failure, or <see cref="NoBlink"/>.</param>
    /// <param name="blinkingEnabled">
    /// Whether Windows allows the caret to blink (<c>SM_CARETBLINKINGENABLED</c>, which a remote session can switch off);
    /// <see langword="false"/> makes it steady whatever the blink time says.
    /// </param>
    /// <returns>
    /// The blink: <see cref="Steady"/> for no blinking (also when one blink would outlast <see cref="Timeout"/>), else on and
    /// off for the blink time, five seconds' worth of whole blinks.
    /// </returns>
    public static CaretBlink FromSystem(uint blinkMilliseconds, bool blinkingEnabled)
    {
        uint half = blinkingEnabled ? blinkMilliseconds : NoBlink;

        // Windows answers 0 when it cannot read the setting: WinUI blinks at its default then, not "never".
        if (half == 0)
        {
            half = DefaultBlinkMilliseconds;
        }

        if (half == NoBlink)
        {
            return Steady;
        }

        var halfSpan = TimeSpan.FromMilliseconds(Math.Min(half, MaxBlinkMilliseconds));
        long period = halfSpan.Ticks * 2;

        // Whole blinks only, so it always stops on the "on" edge; a blink longer than the timeout gives none (WinUI's timer
        // then fires at once and pauses the caret on), which is a steady caret.
        long blinks = Timeout.Ticks / period;
        return blinks == 0 ? Steady : new CaretBlink(halfSpan, TimeSpan.FromTicks(blinks * period));
    }

    /// <summary>Whether the caret is on <paramref name="sinceChange"/> after it last changed (moved, or began to show).</summary>
    /// <param name="sinceChange">The time since the change; a negative one (a clock that went back) counts as none.</param>
    /// <returns><see langword="true"/> while it is on: always before blinking starts, during each blink's first half, and once blinking ended.</returns>
    public bool IsOnAt(TimeSpan sinceChange)
    {
        if (!Blinks || sinceChange < StartAfter || sinceChange >= StartAfter + BlinkFor)
        {
            return true;
        }

        long phase = (sinceChange - StartAfter).Ticks % (Half.Ticks * 2);
        return phase < Half.Ticks;
    }

    /// <summary>
    /// How long after <paramref name="sinceChange"/> the caret next turns on or off, so a timer can wait exactly that long.
    /// </summary>
    /// <param name="sinceChange">The time since the change; a negative one counts as none.</param>
    /// <returns>The wait (always more than zero), or <see langword="null"/> when nothing changes any more (a steady caret, or blinking over).</returns>
    public TimeSpan? NextChangeAfter(TimeSpan sinceChange)
    {
        if (sinceChange < TimeSpan.Zero)
        {
            sinceChange = TimeSpan.Zero;
        }

        if (!Blinks || sinceChange >= StartAfter + BlinkFor)
        {
            return null;
        }

        // Before blinking starts, the first change is the end of the first blink's on half.
        if (sinceChange < StartAfter)
        {
            return StartAfter + Half - sinceChange;
        }

        // The next half boundary; the last one (StartAfter + BlinkFor, whole blinks) turns it on for good.
        long into = (sinceChange - StartAfter).Ticks;
        long nextEdge = ((into / Half.Ticks) + 1) * Half.Ticks;
        return StartAfter + TimeSpan.FromTicks(nextEdge) - sinceChange;
    }
}

/// <summary>Where the caret after the end of the search text stands (<see cref="SearchCaret.AtEnd"/>).</summary>
public enum CaretPlace
{
    /// <summary>An empty text: the start of its empty line, on the left.</summary>
    LineStart,

    /// <summary>Right of the last character: at its right edge.</summary>
    RightOfLast,

    /// <summary>Left of the last character: at its left edge, the caret just outside it.</summary>
    LeftOfLast,

    /// <summary>
    /// At the line's right end, the edge of the character drawn rightmost (a line that reads left to right). The bar stands on
    /// the side that character reads toward (<see cref="SearchCaret.ElementReadsRightToLeft"/>), as beside any character:
    /// usually the first letter of the Hebrew run the line ends with, so the bar stands just inside the line (measured: WinUI's
    /// bar one pixel left of the line's end); Arabic digits that start that run are drawn there instead, and the bar then stands
    /// outside the line, right of them (measured too).
    /// </summary>
    LineRightEnd,

    /// <summary>
    /// At the line's left end, the edge of the character drawn leftmost (a line that reads right to left): the first character
    /// of the run of left-to-right text the line ends with, a letter or a digit, so the bar stands on its side, just inside the
    /// line, right of the end (measured against WinUI's bar).
    /// </summary>
    LineLeftEnd,
}

/// <summary>
/// The outline of the caret the panel draws (<see cref="SearchCaret.Shape"/>): where it starts, how wide its right-to-left
/// flag is, and its corners.
/// </summary>
/// <param name="Left">Where the outline starts, in the coordinates the caret's place was given in (DIPs).</param>
/// <param name="FlagWidth">The width of the flag left of the bar (DIPs); 0 without one.</param>
/// <param name="Corners">
/// The outline's corners, clockwise from its top-left, relative to <paramref name="Left"/> and the caret's top (DIPs): four
/// for a plain bar, five with the flag.
/// </param>
public readonly record struct CaretShape(double Left, double FlagWidth, IReadOnlyList<(double X, double Y)> Corners);

/// <summary>
/// Where the caret the panel draws in its search box stands, after the end of the text (where typing without the keyboard
/// adds, <see cref="SearchTyping"/>), and its outline (CLAUDE.md §2.74): what a WinUI text box shows for the same text and the
/// same keyboard. Pure, so the rules are unit-tested.
/// </summary>
/// <remarks>
/// <para>
/// <b>How the line reads.</b> The search box takes its paragraph direction from its text (measured 2026-11-27: a Hebrew
/// search is drawn right-aligned, reading right to left): the first strong letter decides (<see cref="ReadsRightToLeft"/>,
/// Unicode's bidirectional algorithm, UAX #9, rules P2 and P3).
/// </para>
/// <para>
/// <b>Where the caret stands</b> (<see cref="AtEnd"/>; measured 2026-11-27 against WinUI's own caret over the same texts with
/// an English and a Hebrew keyboard, every case on the same pixel column). The last character decides (rules W1–W7, N1, N2
/// and L1 resolve it):
/// </para>
/// <list type="bullet">
/// <item>a number (European or Arabic digits, with a percent or currency sign right after European ones, W5): right of it,
/// whatever the keyboard, as digits are drawn left to right;</item>
/// <item>a space, punctuation, a symbol or an emoji: it takes the line's direction and stands at the line's end, so the caret
/// stands beside it there (left of it in a line that reads right to left, right of it otherwise);</item>
/// <item>a letter written the way the keyboard types (a Latin letter with an English keyboard, a Hebrew letter with a Hebrew
/// one): beside it, on its far side in its own direction (right of a Latin letter, left of a Hebrew one);</item>
/// <item>a letter written the other way: at the paragraph's end, the line's end in the line's direction (right of the whole
/// line when it reads left to right, left of it otherwise). That is the letter's own far side when it runs the line's way;
/// otherwise it is the far end of the run of opposite text the line ends with: "abc שלום" with an English keyboard puts the
/// caret right of the whole line, not left of the final mem.</item>
/// </list>
/// <para>
/// <b>Which side of its edge the bar takes.</b> Always the side the character at that edge reads toward
/// (<see cref="ElementReadsRightToLeft"/>): right of a Latin letter's or a digit's edge, left of a Hebrew letter's (and of a
/// space or a sign that took a right-to-left line's direction). Beside the last character that is its outside; at a line's end
/// after text of the other direction the character drawn there decides: the first letter of a Hebrew run puts the bar just
/// inside the line (one pixel, the bar's width), Arabic digits drawn at the end put it outside (measured 2026-11-27, "abc" and
/// Hebrew with an English keyboard, with and without Arabic digits before the Hebrew).
/// </para>
/// <para>
/// So RichEdit, the text engine under a WinUI text box, settles the caret's two possible places at a change of direction by
/// the keyboard's language: a caret for a Hebrew keyboard stands where the next Hebrew letter joins the text. The panel never
/// has the keyboard while it draws this caret, so the keyboard meant is the one of the app in front, whose layout types the
/// search (<c>FocuslessPanelInput</c>).
/// </para>
/// <para>
/// <b>The outline</b> (<see cref="Shape"/>): WinUI's bar, and with a right-to-left keyboard its small flag at the top pointing
/// left (<c>CTextBoxView::GenerateRTLCaret</c>, microsoft-ui-xaml, read 2026-11-27).
/// </para>
/// <para>
/// <b>Exact where it matters, approximate elsewhere.</b> Inside the right-to-left blocks every character is classed by
/// Unicode's own data (a test checks every one of them against .NET's); outside them letters count as left to right, digits
/// as European numbers, currency symbols and Unicode's other terminators as terminators, and everything else as neutral.
/// That misses the symbols and punctuation of left-to-right scripts that Unicode makes strong (a Tibetan mark, an Indic
/// danda, enclosed CJK), the digits of left-to-right scripts (strong there, numbers here), the rule that makes European
/// digits after an Arabic letter Arabic numbers (W2), and explicit embeddings: the caret can stand on the wrong side of such
/// a final character, nothing more.
/// </para>
/// </remarks>
public static class SearchCaret
{
    /// <summary>
    /// The width of the flag a right-to-left keyboard adds to the caret, in DIPs (WinUI's
    /// <c>CTextBoxView::GetRTLIndicatorSize</c>); rounded up to whole pixels at the display's scale.
    /// </summary>
    public const double FlagDips = 2.0;

    /// <summary>What a character does to the direction around it, in the terms of Unicode's bidirectional classes.</summary>
    private enum Kind
    {
        /// <summary>Nothing of its own: a mark takes its base's direction (W1), invisible formatting is passed over (X9).</summary>
        None,

        /// <summary>Strong left to right (L): a letter of a left-to-right script, the left-to-right mark.</summary>
        LeftToRight,

        /// <summary>Strong right to left (R, AL): a letter or punctuation mark of a right-to-left script, the right-to-left mark.</summary>
        RightToLeft,

        /// <summary>A European number (EN): drawn left to right, and pulls terminators after it along (W5).</summary>
        EuropeanNumber,

        /// <summary>An Arabic number (AN): drawn left to right, but terminators after it stay neutral.</summary>
        ArabicNumber,

        /// <summary>A terminator (ET): a currency, percent or degree sign; a number when it follows a European number (W5).</summary>
        Terminator,

        /// <summary>Neutral (WS, ON, CS, ES, S, B, an isolate mark): takes the direction around it, at a line's end the line's own.</summary>
        Neutral,

        /// <summary>An isolate's start (LRI, RLI, FSI): what follows up to its end does not decide the line's direction (P2).</summary>
        IsolateStart,

        /// <summary>An isolate's end (PDI).</summary>
        IsolateEnd,
    }

    /// <summary>What the text's last character is, for where the caret after it stands (the type's remarks).</summary>
    private enum Last
    {
        /// <summary>A number, with the terminators W5 joins to European digits: drawn left to right, the caret on its right.</summary>
        Number,

        /// <summary>A strong left-to-right letter.</summary>
        LeftToRight,

        /// <summary>A strong right-to-left letter.</summary>
        RightToLeft,

        /// <summary>Anything else (a space, punctuation, a symbol, a terminator alone): it takes the line's direction at the end.</summary>
        Neutral,
    }

    /// <summary>
    /// Where the caret after the end of <paramref name="text"/> stands for a keyboard of the given direction (the type's
    /// remarks have the rules and the measurements).
    /// </summary>
    /// <param name="text">The search text; <see langword="null"/> counts as empty.</param>
    /// <param name="keyboardRightToLeft">
    /// Whether the keyboard typing the search writes right to left (a Hebrew, Arabic or Persian layout): it settles the
    /// caret's place after a letter written the other way.
    /// </param>
    /// <returns>
    /// <see cref="CaretPlace.LineStart"/> for an empty text (its empty line's start, on the left whatever the keyboard:
    /// measured with a Hebrew keyboard too); otherwise beside the last character, or at one end of the line.
    /// </returns>
    public static CaretPlace AtEnd(string? text, bool keyboardRightToLeft)
    {
        if (string.IsNullOrEmpty(text))
        {
            return CaretPlace.LineStart;
        }

        bool lineRightToLeft = ReadsRightToLeft(text);
        return LastOf(text) switch
        {
            Last.Number => CaretPlace.RightOfLast,

            // A letter the keyboard does not type: the paragraph's end. In a line that reads right to left that is the left end
            // of the run of left-to-right text the line ends with, which only the line's geometry tells; in a line that reads
            // left to right it is the letter's own right edge (it stands last). And the mirror image for a Hebrew letter.
            Last.LeftToRight => keyboardRightToLeft && lineRightToLeft ? CaretPlace.LineLeftEnd : CaretPlace.RightOfLast,
            Last.RightToLeft => !keyboardRightToLeft && !lineRightToLeft ? CaretPlace.LineRightEnd : CaretPlace.LeftOfLast,

            // A neutral at the end takes the line's direction (N1, N2, L1): it stands at the line's end, the caret beside it.
            _ => lineRightToLeft ? CaretPlace.LeftOfLast : CaretPlace.RightOfLast,
        };
    }

    /// <summary>
    /// Whether the caret after the end of <paramref name="text"/> stands at its last character's left edge when that
    /// character's own direction decides, as it does for a keyboard that writes the same way, a number and a neutral: after
    /// a right-to-left letter, or after a space or punctuation mark that ends a line reading right to left.
    /// <see cref="AtEnd"/> is the whole rule, with the keyboard.
    /// </summary>
    /// <param name="text">The search text; <see langword="null"/> counts as empty.</param>
    /// <returns><see langword="true"/> for the last character's left edge.</returns>
    public static bool EndsOnTheLeft(string? text) =>
        !string.IsNullOrEmpty(text) && LastOf(text) switch
        {
            Last.RightToLeft => true,
            Last.Neutral => ReadsRightToLeft(text),
            _ => false,
        };

    /// <summary>
    /// The caret's outline, as WinUI draws its own (the type's remarks): a bar from <paramref name="x"/>, and with a
    /// right-to-left keyboard a flag at its top pointing left. WinUI keeps the outline inside the text: where the flag would
    /// begin left of the text's start (a caret at the very start), the outline begins at the caret's place instead and the
    /// bar moves right by the flag's width.
    /// </summary>
    /// <param name="x">The caret's left edge in the text's own coordinates (DIPs; 0 is where the text starts).</param>
    /// <param name="width">The bar's width (DIPs).</param>
    /// <param name="height">The bar's height (DIPs).</param>
    /// <param name="keyboardRightToLeft">Whether the keyboard writes right to left: the flag shows.</param>
    /// <param name="scale">The display scale (1 at 100 %): the flag is a whole number of pixels wide and high.</param>
    /// <returns>Where the outline begins, and its corners.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/>, <paramref name="height"/> or <paramref name="scale"/> is not positive.</exception>
    public static CaretShape Shape(double x, double width, double height, bool keyboardRightToLeft, double scale)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        if (!keyboardRightToLeft)
        {
            return new CaretShape(x, 0, [(0, 0), (width, 0), (width, height), (0, height)]);
        }

        // WinUI's flag: 2 DIPs, rounded up to whole pixels (GetRTLIndicatorSize), from the bar's top-left corner leftwards,
        // its lower edge slanting back to the bar.
        double flag = Math.Ceiling(FlagDips * scale) / scale;
        double left = x - flag >= 0 ? x - flag : x;
        return new CaretShape(left, flag, [(0, 0), (flag + width, 0), (flag + width, height), (flag, height), (flag, flag)]);
    }

    /// <summary>
    /// Whether <paramref name="text"/>, as one line of the search box, reads right to left: its first strong character is
    /// written right to left (rules P2 and P3, the way the search box takes its direction from its text). Numbers, spaces and
    /// punctuation do not decide; neither do characters inside an isolate (from LRI, RLI or FSI to its PDI). No strong
    /// character at all reads left to right, the box's own direction.
    /// </summary>
    /// <param name="text">The text; <see langword="null"/> counts as empty.</param>
    /// <returns><see langword="true"/> for a line that reads right to left.</returns>
    public static bool ReadsRightToLeft(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        int isolates = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            switch (KindOf(rune))
            {
                case Kind.IsolateStart:
                    isolates++;
                    break;
                case Kind.IsolateEnd when isolates > 0:
                    isolates--;
                    break;
                case Kind.LeftToRight when isolates == 0:
                    return false;
                case Kind.RightToLeft when isolates == 0:
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What the last character of <paramref name="text"/> is, for the caret after it: read from the end, marks and invisible
    /// formatting passed over (they take their base's direction), terminators joined to European digits before them (W5) and
    /// otherwise neutral.
    /// </summary>
    /// <param name="text">A text that is not empty.</param>
    /// <returns>Its last character's kind.</returns>
    private static Last LastOf(string text)
    {
        ReadOnlySpan<char> rest = text;
        bool afterTerminators = false;
        while (!rest.IsEmpty)
        {
            // Whole code points from the end; a lone surrogate comes back as U+FFFD, a neutral symbol.
            Rune.DecodeLastFromUtf16(rest, out var rune, out int consumed);
            rest = rest[..^Math.Max(1, consumed)];
            switch (KindOf(rune))
            {
                case Kind.None:
                    continue;
                case Kind.Terminator:
                    // A run of terminators is decided by what stands before it: a European number makes them one (W5).
                    afterTerminators = true;
                    continue;
                case Kind.EuropeanNumber:
                    return Last.Number;
                case Kind.ArabicNumber:
                    // Terminators after Arabic digits stay neutral: W5 is for European ones.
                    return afterTerminators ? Last.Neutral : Last.Number;
                case Kind.LeftToRight:
                    return afterTerminators ? Last.Neutral : Last.LeftToRight;
                case Kind.RightToLeft:
                    return afterTerminators ? Last.Neutral : Last.RightToLeft;
                default:
                    // A space, punctuation, a symbol or an isolate mark at the end takes the line's direction (N1, N2, L1).
                    return Last.Neutral;
            }
        }

        // Nothing but terminators and formatting: neutral.
        return Last.Neutral;
    }

    /// <summary>
    /// Where the last text element of <paramref name="text"/> starts (<see cref="StringInfo"/>): a letter with its accents,
    /// an emoji with its joiners, a flag — the character a text box treats as one, whose edge the caret stands at.
    /// </summary>
    /// <param name="text">The text; must not be empty.</param>
    /// <returns>The UTF-16 index of the last text element's first code unit.</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is <see langword="null"/> or empty.</exception>
    public static int LastTextElementStart(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        int last = 0;
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            last = elements.ElementIndex;
        }

        return last;
    }

    /// <summary>
    /// Which way the text element starting at <paramref name="index"/> is drawn by itself, and so which side of its edges a
    /// caret beside it takes (WinUI's caret stands on the side the character reads toward): right to left for a letter of a
    /// right-to-left script, left to right for a letter of a left-to-right script and for digits (drawn left to right in any
    /// line); unknown for a space, punctuation or a symbol, which take their direction from the characters around them.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="index">Where the element starts: a UTF-16 index, as <see cref="StringInfo"/> enumerates text elements.</param>
    /// <returns>
    /// <see langword="true"/> right to left, <see langword="false"/> left to right, <see langword="null"/> when the
    /// characters around it decide. A letter's accents and invisible formatting do not count (W1, X9): its base decides.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not inside <paramref name="text"/>.</exception>
    /// <remarks>
    /// Asked of the character drawn at an end of the line when the caret stands there (<see cref="CaretPlace.LineRightEnd"/>,
    /// <see cref="CaretPlace.LineLeftEnd"/>). By Unicode's bidirectional algorithm only a letter or a digit can be drawn there
    /// (a space or a sign between them takes the direction of the text it joins), so <see langword="null"/> is a safety net:
    /// characters outside the right-to-left blocks are classed approximately (the type's remarks).
    /// </remarks>
    public static bool? ElementReadsRightToLeft(string text, int index)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, text.Length);
        ReadOnlySpan<char> element = text.AsSpan(index, StringInfo.GetNextTextElementLength(text, index));
        while (!element.IsEmpty)
        {
            // Whole code points from the element's start; a lone surrogate comes back as U+FFFD, a neutral symbol.
            Rune.DecodeFromUtf16(element, out var rune, out int consumed);
            element = element[Math.Max(1, consumed)..];
            switch (KindOf(rune))
            {
                case Kind.None:
                    // An accent or invisible formatting: the element's next character decides (W1, X9).
                    continue;
                case Kind.RightToLeft:
                    return true;
                case Kind.LeftToRight or Kind.EuropeanNumber or Kind.ArabicNumber:
                    return false;
                default:
                    return null;
            }
        }

        // Nothing but accents and formatting.
        return null;
    }

    /// <summary>What a character does to the direction around it (the type's remarks say how exactly).</summary>
    /// <param name="rune">The character.</param>
    /// <returns>Its kind.</returns>
    private static Kind KindOf(Rune rune)
    {
        int value = rune.Value;
        switch (value)
        {
            case 0x200F or 0x061C:
                return Kind.RightToLeft; // RIGHT-TO-LEFT MARK, ARABIC LETTER MARK.
            case 0x200E:
                return Kind.LeftToRight; // LEFT-TO-RIGHT MARK.
            case >= 0x2066 and <= 0x2068:
                return Kind.IsolateStart; // LRI, RLI, FSI.
            case 0x2069:
                return Kind.IsolateEnd; // PDI.
            case 0xFEFF:
                return Kind.None; // ZERO WIDTH NO-BREAK SPACE: invisible formatting inside an Arabic block (X9).
        }

        var category = Rune.GetUnicodeCategory(rune);
        if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
        {
            return Kind.None; // A mark takes the direction of the character it sits on (W1).
        }

        if (IsRightToLeftScript(value))
        {
            return KindInRightToLeftBlocks(value);
        }

        return category switch
        {
            UnicodeCategory.Format => Kind.None, // Joiners and embeddings are passed over (X9).
            UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
                or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.LetterNumber or UnicodeCategory.PrivateUse => Kind.LeftToRight,
            UnicodeCategory.DecimalDigitNumber or UnicodeCategory.OtherNumber => Kind.EuropeanNumber,
            UnicodeCategory.CurrencySymbol => Kind.Terminator,
            _ when IsTerminator(value) => Kind.Terminator,
            _ => Kind.Neutral,
        };
    }

    /// <summary>
    /// The kind of a character inside the right-to-left blocks, from Unicode's own data (UnicodeData.txt's bidi column,
    /// Unicode 16, the version .NET 10 carries): nearly all of them are written right to left — letters, Hebrew's and Arabic's
    /// own punctuation, NKo's and Adlam's digits — and unassigned ones default to it too. The few that are not: Arabic numbers
    /// (the Arabic-Indic digits and their separators, the Arabic number signs, Hanifi Rohingya, Garay and Rumi digits), the
    /// Extended Arabic-Indic digits (European numbers), three terminators (per mille, per ten thousand, the Arabic percent
    /// sign), and neutral marks and symbols (the Arabic comma, cube and fourth roots, poetic and Qur'anic signs, ornate
    /// parentheses and ligature symbols, NKo's neutral marks, Hebrew's alternative plus sign, the Phoenician word separator,
    /// Avestan's punctuation, Garay's hyphen, two Arabic mathematical operators). .NET keeps a character's bidi class to
    /// itself (<c>CharUnicodeInfo.GetBidiCategory</c> is internal), hence the list; a test walks every character of Unicode
    /// against .NET's data.
    /// </summary>
    /// <param name="codePoint">A code point inside the right-to-left blocks (<see cref="IsRightToLeftScript"/>), not a mark.</param>
    /// <returns>Its kind.</returns>
    private static Kind KindInRightToLeftBlocks(int codePoint) => codePoint switch
    {
        (>= 0x0600 and <= 0x0605) or (>= 0x0660 and <= 0x0669) or (>= 0x066B and <= 0x066C) or 0x06DD
            or (>= 0x0890 and <= 0x0891) or 0x08E2 or (>= 0x10D30 and <= 0x10D39) or (>= 0x10D40 and <= 0x10D49)
            or (>= 0x10E60 and <= 0x10E7E) => Kind.ArabicNumber,
        >= 0x06F0 and <= 0x06F9 => Kind.EuropeanNumber,
        0x0609 or 0x060A or 0x066A => Kind.Terminator,
        (>= 0x0606 and <= 0x0607) or 0x060C or (>= 0x060E and <= 0x060F) or 0x06DE or 0x06E9 or (>= 0x07F6 and <= 0x07F9)
            or 0xFB29 or (>= 0xFD3E and <= 0xFD4F) or 0xFDCF or (>= 0xFDFD and <= 0xFDFF) or 0x1091F
            or (>= 0x10B39 and <= 0x10B3F) or 0x10D6E or (>= 0x1EEF0 and <= 0x1EEF1) => Kind.Neutral,
        _ => Kind.RightToLeft,
    };

    /// <summary>
    /// The terminators (ET) outside the right-to-left blocks that are not currency symbols (every currency symbol is one):
    /// the number and percent signs, degree, plus-minus and minus-or-plus, per mille and per ten thousand, the primes, the
    /// estimated symbol, North Indic's quantity mark, and the small and full-width number and percent signs.
    /// </summary>
    /// <param name="codePoint">The code point.</param>
    /// <returns><see langword="true"/> for one of them.</returns>
    private static bool IsTerminator(int codePoint) =>
        codePoint is 0x0023 or 0x0025 or 0x00B0 or 0x00B1 or (>= 0x2030 and <= 0x2034) or 0x212E or 0x2213 or 0xA839
            or 0xFE5F or 0xFE6A or 0xFF03 or 0xFF05;

    /// <summary>
    /// Whether a code point lies in a right-to-left script's blocks: Hebrew, Arabic, Syriac, Thaana, NKo, Samaritan, Mandaic
    /// and their presentation forms, and the right-to-left blocks beyond the Basic Multilingual Plane — the ranges the
    /// interface's own right-to-left check uses (<c>UiText.HoldsRightToLeftText</c>).
    /// </summary>
    /// <param name="codePoint">The code point.</param>
    /// <returns><see langword="true"/> inside those blocks.</returns>
    private static bool IsRightToLeftScript(int codePoint) =>
        codePoint is (>= 0x0590 and <= 0x08FF) or (>= 0xFB1D and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFF)
            or (>= 0x10800 and <= 0x10FFF) or (>= 0x1E800 and <= 0x1EFFF);
}
