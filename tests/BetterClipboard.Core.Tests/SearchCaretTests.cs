using System.Globalization;
using System.Reflection;
using System.Text;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The caret the panel draws in its search box while it leaves the keyboard with the app the user types in, and Ctrl+A there
/// (CLAUDE.md §2.74): when the caret blinks (<see cref="CaretBlink"/>, WinUI's own numbers), which side of the last character
/// it stands on (<see cref="SearchCaret"/>, Unicode's bidirectional rules at the end of a left-to-right line), and what a key
/// typed over the whole search text selected leaves (<see cref="SearchTyping.ReplaceAll"/>).
/// </summary>
public sealed class SearchCaretTests
{
    /// <summary>One tick, the smallest step of a <see cref="TimeSpan"/>.</summary>
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    /// <summary>"Shalom" in Hebrew letters: a word written right to left.</summary>
    private const string Shalom = "\u05E9\u05DC\u05D5\u05DD";

    /// <summary>"Salam" in Arabic letters: a word written right to left.</summary>
    private const string Salam = "\u0633\u0644\u0627\u0645";

    /// <summary>UTF-8 that throws on a lone surrogate, to prove a text well formed.</summary>
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Pieces the random replacements type: printable characters, white space, control characters and long characters.</summary>
    private static readonly string[] Pieces =
    [
        "a", "Z", "7", " ", "\u00A0", "\u05E9", "e\u0301", "\U0001F600", "\t", "\r", "\u001B", "\u007F",
    ];

    /// <summary>
    /// What Windows answers (the blink time, whether blinking is allowed) and the blink that follows, in milliseconds: how long
    /// the caret is on (and then off) in one blink, and how long it blinks; 0 and 0 for a caret that never blinks.
    /// </summary>
    public static TheoryData<uint, bool, int, int> Blinks => new()
    {
        // Windows' default; 0 (Windows could not read the setting) blinks at WinUI's default, 500 ms.
        { 500, true, 500, 5000 },
        { 0, true, 500, 5000 },

        // 530 ms (an old default): 5 s hold 4 whole blinks of 1,060 ms, so it blinks for 4,240 ms and stops on.
        { 530, true, 530, 4240 },

        // Control Panel's "None", and blinking switched off for the session (a remote desktop can): steady, whatever the time.
        { CaretBlink.NoBlink, true, 0, 0 },
        { 530, false, 0, 0 },
        { 0, false, 0, 0 },

        // One blink fits exactly or not at all; a blink time over WinUI's 10 s cap is cut, and then no blink fits either.
        { 2000, true, 2000, 4000 },
        { 2500, true, 2500, 5000 },
        { 2501, true, 0, 0 },
        { 20_000, true, 0, 0 },
        { 1, true, 1, 5000 },
    };

    /// <summary>
    /// Search texts and whether the caret after them stands at the last character's left edge: after a character written
    /// right to left, or after a space, punctuation mark or symbol that ends a line reading right to left (marks and
    /// invisible joiners belong to the character before them).
    /// </summary>
    public static TheoryData<string?, bool> Ends => new()
    {
        { null, false },
        { "", false },
        { "abc", false },
        { "abc ", false },
        { "abc!", false },

        // Hebrew and Arabic letters at the end are drawn right to left: the caret on their left, whichever way the line reads.
        { Shalom, true },
        { "abc " + Shalom, true },
        { Salam, true },
        { "123 " + Shalom, true },

        // A line that starts with Hebrew reads right to left: a space, punctuation or an emoji at its end goes to its left end,
        // the caret with it. A line that starts with Latin reads left to right: the same go to its right end.
        { Shalom + " ", true },
        { Shalom + "!", true },
        { Shalom + "\U0001F600", true },
        { Shalom + " abc!", true },
        { "abc " + Shalom + "!", false },
        { "abc " + Shalom + " ", false },

        // Digits keep their left-to-right order, also at the end of a right-to-left line: the caret on their right. A percent
        // or currency sign after European digits joins them; after Arabic-Indic digits, or alone, it follows the line.
        { Shalom + " 123", false },
        { Salam + " \u0661\u0662", false },
        { Shalom + " 100%", false },
        { Shalom + " \u20AA100", false },
        { Shalom + " %", true },
        { Salam + " \u0661\u066A", true },
        { "\u0661\u066A", false },
        { Shalom + " abc", false },

        // The right-to-left scripts' own punctuation is strong: Arabic's question mark, Hebrew's maqaf and geresh. Arabic's
        // comma is neutral: it follows the line, which an Arabic letter makes right to left.
        { Salam + "\u061F", true },
        { "\u05D1\u05BE", true },
        { "\u05D3\u05F3", true },
        { "\u0633\u060C", true },
        { "abc\u060C", false },

        // Points and marks take their base letter's direction; NKo's digits are written right to left, Thaana's letters too.
        { "\u05D1\u05BC\u05B0", true },
        { "abc\u0301", false },
        { "\u07C1", true },
        { "\u078B", true },

        // Direction marks decide; an isolate's end at the end follows the line; a zero-width joiner, a no-break space of zero
        // width and an embedding's end pass over to the character before them.
        { "abc\u200F", true },
        { "abc\u061C", true },
        { Shalom + "\u200E", false },
        { Shalom + "\u2069", true },
        { "abc\u2069", false },
        { Shalom + "\u200D", true },
        { Shalom + "\uFEFF", true },
        { Shalom + "\u202C", true },

        // Text inside an isolate does not decide the line's direction: what follows the isolate does.
        { "\u2067abc\u2069 " + Shalom + "!", true },
        { "\u2066" + Shalom + "\u2069 abc!", false },
        { "\u200Fabc!", true },

        // Beyond the Basic Multilingual Plane: a Phoenician letter is right to left, a Latin ligature is not; a lone surrogate
        // is a replacement symbol, neutral, so it follows the line.
        { "\U00010900", true },
        { "\uFB01", false },
        { "\uFB1D", true },
        { "\u05D0\uD83D", true },
        { "a\uD83D", false },
    };

    /// <summary>
    /// Texts and whether the search box reads them right to left: by their first strong letter, numbers, spaces and
    /// punctuation passed over, and isolated text left out.
    /// </summary>
    public static TheoryData<string?, bool> Directions => new()
    {
        { null, false },
        { "", false },
        { "abc " + Shalom, false },
        { Shalom + " abc", true },
        { "123 " + Shalom, true },
        { " !? " + Salam, true },
        { "\u0661\u0662\u0663", false },
        { "100%", false },
        { "\u2067abc\u2069 " + Shalom, true },
        { "\u2066" + Shalom + "\u2069 abc", false },
        { "\u2067abc", false },
        { "\u200F", true },
        { "\u200Fabc", true },
        { "\u200E" + Shalom, false },
        { "\U0001F600 " + Shalom, true },
    };

    /// <summary>
    /// Texts, the keyboard's direction, and where WinUI's caret stands after them: the cases measured on 2026-11-27 against
    /// WinUI's own caret (an English and a Hebrew keyboard, marked "measured"), and the rule's other branches.
    /// </summary>
    public static TheoryData<string?, bool, CaretPlace> Places => new()
    {
        { null, false, CaretPlace.LineStart },
        { "", true, CaretPlace.LineStart },

        // A letter the keyboard types: beside it, on its far side (measured: "abc", and the Hebrew word with a Hebrew keyboard).
        { "abc", false, CaretPlace.RightOfLast },
        { Shalom, true, CaretPlace.LeftOfLast },
        { "abc " + Shalom, true, CaretPlace.LeftOfLast },
        { Shalom + " abc", false, CaretPlace.RightOfLast },

        // A letter the keyboard does not type: the paragraph's end, the line's end in the line's direction (measured: the
        // right end after "abc שלום" with an English keyboard, the left end after "שלום abc" with a Hebrew one). Where the
        // letter runs the line's way, that end is the letter's own far side.
        { "abc " + Shalom, false, CaretPlace.LineRightEnd },
        { Shalom + " abc", true, CaretPlace.LineLeftEnd },
        { "abc", true, CaretPlace.RightOfLast },
        { Shalom, false, CaretPlace.LeftOfLast },
        { Salam, false, CaretPlace.LeftOfLast },
        { "abc " + Shalom + "\u05BC", false, CaretPlace.LineRightEnd },
        { "abc\u200F", false, CaretPlace.LineRightEnd },
        { "abc\u200F", true, CaretPlace.LeftOfLast },

        // A number: right of it whatever the keyboard (measured: "abc שלום 12" with an English keyboard, "שלום 12" with a
        // Hebrew one, typed and not).
        { "abc " + Shalom + " 12", false, CaretPlace.RightOfLast },
        { "abc " + Shalom + " 12", true, CaretPlace.RightOfLast },
        { Shalom + " 12", true, CaretPlace.RightOfLast },
        { Shalom + " 12", false, CaretPlace.RightOfLast },
        { Shalom + " 100%", true, CaretPlace.RightOfLast },
        { Salam + " \u0661\u0662", true, CaretPlace.RightOfLast },

        // A neutral: the line's direction, whatever the keyboard (measured: "שלום " and "שלום!" with an English keyboard).
        { Shalom + " ", false, CaretPlace.LeftOfLast },
        { Shalom + "!", false, CaretPlace.LeftOfLast },
        { Shalom + " ", true, CaretPlace.LeftOfLast },
        { Shalom + " %", false, CaretPlace.LeftOfLast },
        { "abc!", true, CaretPlace.RightOfLast },
        { "abc " + Shalom + "!", false, CaretPlace.RightOfLast },
        { "abc " + Shalom + "!", true, CaretPlace.RightOfLast },
        { "\u0661\u066A", true, CaretPlace.RightOfLast },
    };

    /// <summary>Texts and where their last text element (what a text box treats as one character) starts.</summary>
    public static TheoryData<string, int> LastElements => new()
    {
        { "a", 0 },
        { "ab", 1 },
        { "a\U0001F600", 1 },
        { "e\u0301", 0 },
        { "xe\u0301", 1 },
        { "\U0001F468\u200D\U0001F469\u200D\U0001F467", 0 },
        { "a\U0001F468\u200D\U0001F469\u200D\U0001F467", 1 },
        { "a\U0001F1EE\U0001F1F1", 1 },
        { "\u05E9\u05B8", 0 },
        { "a\r\n", 1 },
    };

    /// <summary>What a key typed over a whole search text selected, and the search text that replaces it (null: none, the selection stays).</summary>
    public static TheoryData<string?, string?> Replacements => new()
    {
        { null, null },
        { "", null },

        // Enter, Tab, Esc, DEL and a lone surrogate type nothing printable: the text stays selected.
        { "\r", null },
        { "\t", null },
        { "\u001B", null },
        { "\u007F", null },
        { "\uD83D", null },
        { "x", "x" },
        { "\t b", " b" },
        { "\U0001F600", "\U0001F600" },
        { "\u05E9", "\u05E9" },
    };

    /// <summary>Windows' settings become WinUI's blink: its default for 0, steady for "None" or blinking off, whole blinks in five seconds.</summary>
    /// <param name="blinkMilliseconds">What <c>GetCaretBlinkTime</c> answered.</param>
    /// <param name="blinkingEnabled">Whether Windows allows the caret to blink.</param>
    /// <param name="halfMilliseconds">The expected on (and off) time of one blink, 0 for steady.</param>
    /// <param name="blinkForMilliseconds">How long it is expected to blink, 0 for steady.</param>
    [Theory]
    [MemberData(nameof(Blinks))]
    public void FromSystem_IsWinUIsBlink(uint blinkMilliseconds, bool blinkingEnabled, int halfMilliseconds, int blinkForMilliseconds)
    {
        var blink = CaretBlink.FromSystem(blinkMilliseconds, blinkingEnabled);
        Assert.Equal(TimeSpan.FromMilliseconds(halfMilliseconds), blink.Half);
        Assert.Equal(TimeSpan.FromMilliseconds(blinkForMilliseconds), blink.BlinkFor);
        Assert.Equal(halfMilliseconds > 0, blink.Blinks);
    }

    /// <summary>
    /// A 500-ms blink: on for the first second after a change, then on and off every 500 ms, on for good after six seconds
    /// (one second plus five of blinking); a time before the change (a clock that went back) counts as on.
    /// </summary>
    [Fact]
    public void IsOnAt_FollowsTheTimeline()
    {
        var blink = CaretBlink.FromSystem(500, blinkingEnabled: true);
        (double Seconds, bool On)[] timeline =
        [
            (-1, true), (0, true), (0.999, true), (1.0, true), (1.499, true), (1.5, false), (1.999, false), (2.0, true),
            (5.499, true), (5.5, false), (5.999, false), (6.0, true), (60, true),
        ];
        foreach (var (seconds, on) in timeline)
        {
            Assert.True(on == blink.IsOnAt(TimeSpan.FromSeconds(seconds)), $"At {seconds} s the caret should be {(on ? "on" : "off")}.");
        }
    }

    /// <summary>
    /// Waiting from one change to the next walks the whole blink: the first change at 1.5 s, then every half blink, off and on
    /// in turn, ten changes for five blinks, ending on at six seconds, where nothing changes any more.
    /// </summary>
    [Fact]
    public void NextChangeAfter_WalksTheWholeBlink()
    {
        var blink = CaretBlink.FromSystem(500, blinkingEnabled: true);
        Assert.Equal(TimeSpan.FromSeconds(1.5), blink.NextChangeAfter(TimeSpan.Zero));

        var now = TimeSpan.Zero;
        bool on = true;
        int changes = 0;
        while (blink.NextChangeAfter(now) is { } wait)
        {
            Assert.True(wait > TimeSpan.Zero);
            now += wait;
            changes++;
            Assert.True(blink.IsOnAt(now) != on, $"Change {changes} at {now} did not switch the caret.");
            on = !on;
        }

        Assert.Equal(10, changes);
        Assert.Equal(TimeSpan.FromSeconds(6), now);
        Assert.True(on);
        Assert.Null(blink.NextChangeAfter(now));
        Assert.Null(blink.NextChangeAfter(TimeSpan.FromMinutes(1)));
    }

    /// <summary>A steady caret is on whenever it shows and never asks for a timer.</summary>
    [Fact]
    public void Steady_IsAlwaysOn()
    {
        var steady = CaretBlink.Steady;
        Assert.False(steady.Blinks);
        foreach (double seconds in new[] { 0, 0.5, 1.0, 1.5, 3.0, 6.0, 100.0 })
        {
            Assert.True(steady.IsOnAt(TimeSpan.FromSeconds(seconds)));
            Assert.Null(steady.NextChangeAfter(TimeSpan.FromSeconds(seconds)));
        }

        Assert.Equal(steady, CaretBlink.FromSystem(CaretBlink.NoBlink, blinkingEnabled: true));
    }

    /// <summary>
    /// For 2,000 random blink times and moments: the wait to the next change is positive, the caret keeps its state until
    /// just before it, and switches at it.
    /// </summary>
    [Fact]
    public void RandomMoments_NextChangeIsExactlyWhereTheStateFlips()
    {
        var random = new Random(20261127);
        for (int run = 0; run < 2000; run++)
        {
            var blink = CaretBlink.FromSystem((uint)random.Next(1, 3001), blinkingEnabled: true);
            var now = TimeSpan.FromMilliseconds(random.NextDouble() * 10_000);
            bool on = blink.IsOnAt(now);
            if (blink.NextChangeAfter(now) is not { } wait)
            {
                Assert.True(on, $"Blinking ended off at {now} ({blink}).");
                continue;
            }

            Assert.True(wait > TimeSpan.Zero, $"A wait of {wait} at {now} ({blink}).");
            Assert.True(on == blink.IsOnAt(now + wait - Tick), $"The caret switched before the change at {now} + {wait} ({blink}).");
            Assert.True(on != blink.IsOnAt(now + wait), $"The caret did not switch at {now} + {wait} ({blink}).");
        }
    }

    /// <summary>The side of the last character the caret stands on, for every kind of ending and both directions of a line.</summary>
    /// <param name="text">The search text.</param>
    /// <param name="onTheLeft">Whether the caret stands at the last character's left edge.</param>
    [Theory]
    [MemberData(nameof(Ends))]
    public void EndsOnTheLeft_FollowsTheLastCharacterAndTheLine(string? text, bool onTheLeft) =>
        Assert.Equal(onTheLeft, SearchCaret.EndsOnTheLeft(text));

    /// <summary>A line reads right to left when its first strong letter is written so; numbers, spaces and isolated text do not decide.</summary>
    /// <param name="text">The search text.</param>
    /// <param name="rightToLeft">Whether it reads right to left.</param>
    [Theory]
    [MemberData(nameof(Directions))]
    public void ReadsRightToLeft_ByTheFirstStrongLetter(string? text, bool rightToLeft) =>
        Assert.Equal(rightToLeft, SearchCaret.ReadsRightToLeft(text));

    /// <summary>Where the caret stands after a text, for the keyboard typing it: the measured cases and the rule's branches.</summary>
    /// <param name="text">The search text.</param>
    /// <param name="keyboardRightToLeft">Whether the keyboard writes right to left.</param>
    /// <param name="place">Where WinUI's caret stands.</param>
    [Theory]
    [MemberData(nameof(Places))]
    public void AtEnd_IsWhereWinUIsCaretStands(string? text, bool keyboardRightToLeft, CaretPlace place) =>
        Assert.Equal(place, SearchCaret.AtEnd(text, keyboardRightToLeft));

    /// <summary>
    /// For random texts of letters, digits, spaces, punctuation and marks of both directions, and both keyboards, the
    /// placement keeps the rule's shape: beside the last character exactly where its own direction decides (the side
    /// <see cref="SearchCaret.EndsOnTheLeft"/> gives); a line's end only after a letter written against the keyboard and the
    /// line; the keyboard changes nothing after a number or a neutral; an empty text alone at the line's start.
    /// </summary>
    [Fact]
    public void RandomTexts_KeepTheRulesShape()
    {
        string[] pieces = ["a", "Z", "7", " ", "!", "%", "\u05E9", "\u05DD", "\u05BC", "\u0633", "\u0661", "\u066A", "\u200F", "\u200E", "\U0001F600"];
        var random = new Random(20261127);
        for (int round = 0; round < 3000; round++)
        {
            var builder = new StringBuilder();
            int count = random.Next(0, 7);
            for (int i = 0; i < count; i++)
            {
                builder.Append(pieces[random.Next(pieces.Length)]);
            }

            string text = builder.ToString();
            bool lineRightToLeft = SearchCaret.ReadsRightToLeft(text);
            bool onTheLeft = SearchCaret.EndsOnTheLeft(text);
            var withLeftToRight = SearchCaret.AtEnd(text, keyboardRightToLeft: false);
            var withRightToLeft = SearchCaret.AtEnd(text, keyboardRightToLeft: true);
            foreach (var (keyboard, place) in new[] { (false, withLeftToRight), (true, withRightToLeft) })
            {
                string where = $"round {round}, text of {text.Length} code units, keyboard {(keyboard ? "right to left" : "left to right")}";
                Assert.True((place == CaretPlace.LineStart) == (text.Length == 0), where);
                switch (place)
                {
                    case CaretPlace.LeftOfLast or CaretPlace.RightOfLast:
                        Assert.True((place == CaretPlace.LeftOfLast) == onTheLeft, where);
                        break;
                    case CaretPlace.LineRightEnd:
                        // A right-to-left letter last, in a line that reads left to right, typed with a left-to-right keyboard.
                        Assert.True(onTheLeft && !lineRightToLeft && !keyboard, where);
                        break;
                    case CaretPlace.LineLeftEnd:
                        // A left-to-right letter last, in a line that reads right to left, typed with a right-to-left keyboard.
                        Assert.True(!onTheLeft && lineRightToLeft && keyboard, where);
                        break;
                }
            }

            // The keyboard matters only where one of the two is a line's end.
            if (withLeftToRight is not (CaretPlace.LineRightEnd or CaretPlace.LineLeftEnd)
                && withRightToLeft is not (CaretPlace.LineRightEnd or CaretPlace.LineLeftEnd))
            {
                Assert.Equal(withLeftToRight, withRightToLeft);
            }
        }
    }

    /// <summary>
    /// Without a right-to-left keyboard the caret is WinUI's plain bar, where it was placed, at every scale.
    /// </summary>
    /// <param name="scale">The display scale.</param>
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void Shape_LeftToRightKeyboard_IsThePlainBar(double scale)
    {
        double width = 1 / scale;
        var shape = SearchCaret.Shape(37, width, 19, keyboardRightToLeft: false, scale);
        Assert.Equal(37, shape.Left);
        Assert.Equal(0, shape.FlagWidth);
        Assert.Equal([(0, 0), (width, 0), (width, 19), (0, 19)], shape.Corners);
    }

    /// <summary>
    /// With a right-to-left keyboard the bar carries WinUI's flag: two DIPs, rounded up to whole pixels at the scale, from the
    /// bar's top leftwards, its lower edge slanting back to the bar; the outline starts the flag's width left of the caret.
    /// </summary>
    /// <param name="scale">The display scale.</param>
    /// <param name="pixels">The flag's expected width in physical pixels.</param>
    [Theory]
    [InlineData(1.0, 2)]
    [InlineData(1.25, 3)]
    [InlineData(1.5, 3)]
    [InlineData(1.75, 4)]
    [InlineData(2.0, 4)]
    public void Shape_RightToLeftKeyboard_AddsWinUIsFlag(double scale, int pixels)
    {
        double width = 1 / scale;
        double flag = pixels / scale;
        var shape = SearchCaret.Shape(37, width, 19, keyboardRightToLeft: true, scale);
        Assert.Equal(flag, shape.FlagWidth, 9);
        Assert.Equal(37 - flag, shape.Left, 9);
        Assert.Equal([(0, 0), (flag + width, 0), (flag + width, 19), (flag, 19), (flag, flag)], shape.Corners);
    }

    /// <summary>
    /// A caret too near the text's start for its flag (an empty search, the first characters): WinUI starts the outline at
    /// the caret's place and moves the bar right by the flag's width, so nothing is drawn left of the text.
    /// </summary>
    /// <param name="x">The caret's place, left of the flag's width.</param>
    /// <param name="left">Where the outline is expected to start.</param>
    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(1.0, 1.0)]
    [InlineData(1.999, 1.999)]
    [InlineData(2.0, 0.0)]
    [InlineData(3.0, 1.0)]
    public void Shape_AtTheStart_KeepsTheFlagInsideTheText(double x, double left)
    {
        var shape = SearchCaret.Shape(x, 1, 19, keyboardRightToLeft: true, scale: 1);
        Assert.Equal(left, shape.Left, 9);
        Assert.Equal(2, shape.FlagWidth);
        Assert.True(shape.Left >= 0, "The outline starts inside the text.");
    }

    /// <summary>A bar of no width or height, or a scale that is no scale, is refused.</summary>
    [Fact]
    public void Shape_RefusesAnEmptyBarOrScale()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SearchCaret.Shape(0, 0, 19, false, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SearchCaret.Shape(0, 1, -1, false, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SearchCaret.Shape(0, 1, 19, true, 0));
    }

    /// <summary>
    /// Characters and which way each is drawn by itself (<see cref="SearchCaret.ElementReadsRightToLeft"/>): a letter of a
    /// right-to-left script (with its points), the right-to-left marks; Latin letters, digits of every script (Arabic-Indic
    /// ones are drawn left to right too: WinUI's caret stood right of them, 2026-11-27); and the characters whose direction
    /// comes from around them.
    /// </summary>
    public static TheoryData<string, int, bool?> DrawnDirections => new()
    {
        { "\u05E9", 0, true },
        { "\u05E9\u05BC", 0, true },
        { "\u0627", 0, true },
        { "\u200F", 0, true },
        { "\u061C", 0, true },
        { "\u05D0\u200D", 0, true },
        { "abc \u05E9\u05DC\u05D5\u05DD", 4, true },
        { "abc \u05E9\u05DC\u05D5\u05DD", 7, true },
        { "a", 0, false },
        { "e\u0301", 0, false },
        { "\u200E", 0, false },
        { "abc \u05E9\u05DC\u05D5\u05DD", 0, false },
        { "1", 0, false },
        { "\u0662", 0, false },
        { "\u06F2", 0, false },
        { "abc \u0661\u0662\u05E9\u05DC\u05D5\u05DD", 5, false },
        { "abc \u05E9\u05DC\u05D5\u05DD", 3, null },
        { "!", 0, null },
        { "%", 0, null },
        { "\u20AA", 0, null },
        { "\U0001F600", 0, null },
        { "\u05B0", 0, null },
        { "\u200D", 0, null },
        { "\uFEFF", 0, null },
        { "\u2067", 0, null },
    };

    /// <summary>A character is drawn the way its own letter or digit reads; a space, a sign or a lone mark cannot tell.</summary>
    /// <param name="text">The text.</param>
    /// <param name="index">Where the element asked about starts.</param>
    /// <param name="rightToLeft">Which way it is drawn, or <see langword="null"/> when its surroundings decide.</param>
    [Theory]
    [MemberData(nameof(DrawnDirections))]
    public void ElementReadsRightToLeft_IsTheCharactersOwnDirection(string text, int index, bool? rightToLeft) =>
        Assert.Equal(rightToLeft, SearchCaret.ElementReadsRightToLeft(text, index));

    /// <summary>No text, or an index outside it, is refused.</summary>
    [Fact]
    public void ElementReadsRightToLeft_RefusesWhatIsNotInTheText()
    {
        Assert.Throws<ArgumentNullException>(() => SearchCaret.ElementReadsRightToLeft(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => SearchCaret.ElementReadsRightToLeft("abc", -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SearchCaret.ElementReadsRightToLeft("abc", 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => SearchCaret.ElementReadsRightToLeft(string.Empty, 0));
    }

    /// <summary>
    /// Every assigned character of Unicode, alone, agrees with .NET's own data on which way it is drawn: right to left exactly
    /// when it is strongly right to left (bidi classes R and AL); every other character (Latin, digits, signs, spaces) is never
    /// called right to left. Asked through reflection like the test below.
    /// </summary>
    [Fact]
    public void ElementReadsRightToLeft_AgreesWithUnicodeForEveryCharacter()
    {
        var bidiOf = typeof(CharUnicodeInfo).GetMethod(
            "GetBidiCategory", BindingFlags.NonPublic | BindingFlags.Static, [typeof(string), typeof(int)]);
        Assert.True(bidiOf is not null, ".NET no longer has CharUnicodeInfo.GetBidiCategory(string, int): find its new name.");

        // StrongBidiCategory.StrongRightToLeft (0x40) is R and AL; StrongLeftToRight (0x20) is L; anything else is 0.
        const int StrongRightToLeft = 0x40;
        var wrong = new List<string>();
        for (int codePoint = 0; codePoint <= 0x10FFFF; codePoint++)
        {
            if (codePoint is >= 0xD800 and <= 0xDFFF)
            {
                continue;
            }

            var category = CharUnicodeInfo.GetUnicodeCategory(codePoint);
            if (category is UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse)
            {
                continue;
            }

            string text = char.ConvertFromUtf32(codePoint);
            int strong = Convert.ToInt32(bidiOf!.Invoke(null, [text, 0]));
            bool? drawn = SearchCaret.ElementReadsRightToLeft(text, 0);
            // Strongly left-to-right symbols of left-to-right scripts may come back unknown (the class's documented
            // approximation outside the right-to-left blocks); none may ever come back right to left.
            bool agrees = strong == StrongRightToLeft ? drawn == true : drawn != true;
            if (!agrees)
            {
                wrong.Add($"U+{codePoint:X4} ({category}, strong {strong:X2}, drawn {drawn?.ToString() ?? "unknown"})");
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} characters disagree: {string.Join(", ", wrong.Take(40))}");
    }

    /// <summary>
    /// Every assigned character of Unicode, alone, agrees with .NET's own data: the caret stands on its left exactly when the
    /// character is strongly right to left (bidi classes R and AL). .NET keeps that data internal, so this asks it through
    /// reflection; a .NET that renames it fails here with a message, rather than leaving the rule unchecked.
    /// </summary>
    [Fact]
    public void EndsOnTheLeft_AgreesWithUnicodeForEveryCharacter()
    {
        var bidiOf = typeof(CharUnicodeInfo).GetMethod(
            "GetBidiCategory", BindingFlags.NonPublic | BindingFlags.Static, [typeof(string), typeof(int)]);
        Assert.True(bidiOf is not null, ".NET no longer has CharUnicodeInfo.GetBidiCategory(string, int): find its new name.");

        // StrongBidiCategory.StrongRightToLeft (0x40) is R and AL; StrongLeftToRight (0x20) is L; anything else is 0.
        const int StrongRightToLeft = 0x40;
        var wrong = new List<string>();
        for (int codePoint = 0; codePoint <= 0x10FFFF; codePoint++)
        {
            if (codePoint is >= 0xD800 and <= 0xDFFF)
            {
                continue;
            }

            var category = CharUnicodeInfo.GetUnicodeCategory(codePoint);
            if (category is UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse)
            {
                continue;
            }

            string text = char.ConvertFromUtf32(codePoint);
            bool strongRightToLeft = Convert.ToInt32(bidiOf!.Invoke(null, [text, 0])) == StrongRightToLeft;
            if (SearchCaret.EndsOnTheLeft(text) != strongRightToLeft)
            {
                wrong.Add($"U+{codePoint:X4} ({category}, {(strongRightToLeft ? "right to left" : "not right to left")})");
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} characters disagree: {string.Join(", ", wrong.Take(40))}");
    }

    /// <summary>A mark after a letter written right to left keeps the caret on the letter's left, whichever mark it is.</summary>
    [Fact]
    public void EndsOnTheLeft_MarksTakeTheirLettersDirection()
    {
        foreach (string mark in new[] { "\u05B0", "\u05BC", "\u0301", "\u064B", "\u20DD", "\uFE0F" })
        {
            Assert.True(SearchCaret.EndsOnTheLeft("\u05D0" + mark), $"After alef with U+{(int)mark[0]:X4}.");
            Assert.False(SearchCaret.EndsOnTheLeft("a" + mark), $"After a with U+{(int)mark[0]:X4}.");
        }
    }

    /// <summary>Where the last character a text box treats as one starts: after accents, joiners and flags, never inside them.</summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The expected UTF-16 index of its last text element.</param>
    [Theory]
    [MemberData(nameof(LastElements))]
    public void LastTextElementStart_IsTheLastWholeCharacter(string text, int start) =>
        Assert.Equal(start, SearchCaret.LastTextElementStart(text));

    /// <summary>An empty or missing text has no last character.</summary>
    [Fact]
    public void LastTextElementStart_RefusesAnEmptyText()
    {
        Assert.ThrowsAny<ArgumentException>(() => SearchCaret.LastTextElementStart(string.Empty));
        Assert.ThrowsAny<ArgumentException>(() => SearchCaret.LastTextElementStart(null!));
    }

    /// <summary>A key typed over the whole search text selected replaces it with its printable characters; one that types none keeps it.</summary>
    /// <param name="typed">What the key typed.</param>
    /// <param name="expected">The new search text, or <see langword="null"/> when nothing replaces it.</param>
    [Theory]
    [MemberData(nameof(Replacements))]
    public void ReplaceAll_TypesOverTheSelection(string? typed, string? expected) =>
        Assert.Equal(expected, SearchTyping.ReplaceAll(typed));

    /// <summary>A replacement longer than the search's limit is cut there, like any typing.</summary>
    [Fact]
    public void ReplaceAll_StopsAtTheLimit() =>
        Assert.Equal(new string('b', SearchTyping.MaxLength), SearchTyping.ReplaceAll(new string('b', SearchTyping.MaxLength + 7)));

    /// <summary>
    /// For 2,000 random keys: a replacement is what typing the key into an empty search gives, never empty, never longer than
    /// the limit, without control characters or lone surrogates; no replacement only when the key typed nothing printable.
    /// </summary>
    [Fact]
    public void RandomReplacements_AreTypingIntoAnEmptySearch()
    {
        var random = new Random(20261127);
        for (int run = 0; run < 2000; run++)
        {
            var typed = new StringBuilder();
            int pieces = random.Next(1, 6);
            for (int piece = 0; piece < pieces; piece++)
            {
                typed.Append(Pieces[random.Next(Pieces.Length)]);
            }

            string key = typed.ToString();
            string? replacement = SearchTyping.ReplaceAll(key);
            string typedIntoEmpty = SearchTyping.Append(string.Empty, key);
            if (replacement is null)
            {
                Assert.Equal(string.Empty, typedIntoEmpty);
                continue;
            }

            Assert.Equal(typedIntoEmpty, replacement);
            Assert.NotEmpty(replacement);
            Assert.True(replacement.Length <= SearchTyping.MaxLength);
            Assert.DoesNotContain(replacement, char.IsControl);
            Assert.True(Strict.GetByteCount(replacement) > 0);
        }
    }
}
