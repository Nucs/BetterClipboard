using System.Buffers;
using System.Globalization;
using System.Text;

namespace BetterClipboard.Core.Search;

/// <summary>
/// The folding behind the search box's FUZZ toggle (CLAUDE.md §2.78; issue #11: "cafe" must find "café"): every character
/// mapped to what a person typing on a plain keyboard would type for it, so a query and a text that look alike compare
/// equal. Used on both sides, the query and every text it is compared with, so whatever it maps, it maps the same way.
/// </summary>
/// <remarks>
/// <para><b>What folds.</b></para>
/// <list type="bullet">
/// <item>Case: lowered with the invariant culture.</item>
/// <item>Accents and other marks: every character is taken apart (Unicode's compatibility decomposition, NFKD) and its
/// marks dropped: "é" → "e", "Ё" → "е", Hebrew points and Arabic vowel signs vanish. The same decomposition maps
/// look-alike forms to their plain letters: full-width "Ａ" → "a", "ﬁ" → "fi", "²" → "2", "…" → "...".</item>
/// <item>Letters with no decomposition that people still type plainly: "ß" → "ss", "æ" → "ae", "œ" → "oe", "ø" → "o",
/// "ł" → "l", "đ"/"ð" → "d", "þ" → "th", "ı" → "i" (<see cref="Special"/>).</item>
/// <item>Positional letter forms: Greek's final "ς" → "σ", Hebrew's final letters "ך ם ן ף ץ" → "כ מ נ פ צ" (a word typed
/// in part ends in the plain form), Arabic's "ى" → "ي", "ة" → "ه", "ٱ" → "ا", and the tatweel dropped.</item>
/// <item>Punctuation look-alikes: curly quotes → <c>'</c> and <c>"</c> (a text copied from Word or a web page has
/// "don’t", a person types "don't"), every dash and the minus sign → <c>-</c>, every space → a plain space, and the
/// backslash → <c>/</c> (a path copied from one shell or the other).</item>
/// <item>Format characters (right-to-left embedding, joiners, zero-width spaces) are dropped.</item>
/// </list>
/// <para>
/// A folded string can be longer or shorter than the original ("ß" → "ss", a dropped mark): matching runs on the folded
/// text alone and never maps back, since FUZZ highlights nothing.
/// </para>
/// <para>
/// Thread-safe: the per-character table is filled lazily, and a race only computes the same string twice.
/// </para>
/// </remarks>
internal static class FuzzyFold
{
    /// <summary>
    /// The folded form of every character of the Basic Multilingual Plane, computed on first use (<see langword="null"/>
    /// until then; <see cref="string.Empty"/> for a character that folds away). 65,536 references, about 512 KB, only once
    /// a FUZZ search ran: folding a 32,000-character text then costs one array read per character instead of a
    /// decomposition.
    /// </summary>
    private static readonly string?[] Bmp = new string?[0x10000];

    /// <summary>
    /// Characters whose plain form is not what Unicode's decomposition gives (it gives none for these): the letters people
    /// type with plain Latin letters, positional forms, and punctuation look-alikes. Looked up before the decomposition.
    /// </summary>
    private static readonly Dictionary<char, string> Special = new()
    {
        // Latin letters without a decomposition (the choices of most "ASCII folding" tables, e.g. Lucene's).
        ['ß'] = "ss", ['ẞ'] = "ss", ['æ'] = "ae", ['Æ'] = "ae", ['œ'] = "oe", ['Œ'] = "oe",
        ['ø'] = "o", ['Ø'] = "o", ['ł'] = "l", ['Ł'] = "l", ['đ'] = "d", ['Đ'] = "d", ['ð'] = "d", ['Ð'] = "d",
        ['þ'] = "th", ['Þ'] = "th", ['ħ'] = "h", ['Ħ'] = "h", ['ı'] = "i", ['ŧ'] = "t", ['Ŧ'] = "t", ['ĸ'] = "k",
        ['ŋ'] = "n", ['Ŋ'] = "n", ['ƒ'] = "f", ['ŀ'] = "l", ['Ŀ'] = "l",

        // Positional forms, as escapes (right-to-left letters in source code display out of order): Greek's final sigma →
        // sigma; Hebrew's final kaf, mem, nun, pe and tsadi → their plain forms; Arabic's alef maksura → yeh, teh marbuta →
        // heh, alef wasla → alef, and the tatweel (a stretching stroke) dropped.
        ['\u03C2'] = "\u03C3",
        ['\u05DA'] = "\u05DB", ['\u05DD'] = "\u05DE", ['\u05DF'] = "\u05E0", ['\u05E3'] = "\u05E4", ['\u05E5'] = "\u05E6",
        ['\u0649'] = "\u064A", ['\u0629'] = "\u0647", ['\u0671'] = "\u0627", ['\u0640'] = string.Empty,

        // Quotes → straight quotes, as escapes (the look-alikes cannot be told apart in source). Single: left, right, low-9
        // and reversed-9 quotes, prime, modifier apostrophe.
        ['\u2018'] = "'", ['\u2019'] = "'", ['\u201A'] = "'", ['\u201B'] = "'", ['\u2032'] = "'", ['\u02BC'] = "'",

        // Double: left, right, low-9 and reversed-9 quotes, double prime, both guillemets.
        ['\u201C'] = "\"", ['\u201D'] = "\"", ['\u201E'] = "\"", ['\u201F'] = "\"", ['\u2033'] = "\"",
        ['\u00AB'] = "\"", ['\u00BB'] = "\"",

        // Dashes → the hyphen-minus: hyphen, non-breaking hyphen, figure dash, en dash, em dash, horizontal bar, hyphen
        // bullet, minus sign, small em dash, small and full-width hyphen-minus.
        ['\u2010'] = "-", ['\u2011'] = "-", ['\u2012'] = "-", ['\u2013'] = "-", ['\u2014'] = "-", ['\u2015'] = "-",
        ['\u2043'] = "-", ['\u2212'] = "-", ['\uFE58'] = "-", ['\uFE63'] = "-", ['\uFF0D'] = "-",

        // The line and paragraph separators → a space (every other space decomposes to one). Raw, these two are line
        // breaks to the C# compiler.
        ['\u2028'] = " ", ['\u2029'] = " ",
    };

    /// <summary>
    /// Folds a whole string (a query, a word): see the class remarks.
    /// </summary>
    /// <param name="text">The text; <see langword="null"/> folds to an empty string.</param>
    /// <returns>The folded text.</returns>
    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c < 0x80)
            {
                builder.Append(FoldAscii(c));
            }
            else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                builder.Append(FoldSupplementary(text.Substring(i, 2)));
                i++;
            }
            else
            {
                builder.Append(FoldChar(c));
            }
        }

        return builder.ToString();
    }

    /// <summary>The folded form of an ASCII character: lowered, and the backslash as a slash.</summary>
    /// <param name="c">A character below U+0080.</param>
    /// <returns>The folded character.</returns>
    public static char FoldAscii(char c) => c switch
    {
        >= 'A' and <= 'Z' => (char)(c | 0x20),
        '\\' => '/',
        _ => c,
    };

    /// <summary>
    /// The folded form of one character of the Basic Multilingual Plane (a lone surrogate stays as it is).
    /// </summary>
    /// <param name="c">The character.</param>
    /// <returns>Its folded form: usually one character, sometimes none ("é"'s combining accent) or several ("ß" → "ss").</returns>
    public static string FoldChar(char c)
    {
        var cached = Bmp[c];
        if (cached is not null)
        {
            return cached;
        }

        var folded = Compute(c);
        Bmp[c] = folded;
        return folded;
    }

    /// <summary>
    /// The folded form of a character beyond the Basic Multilingual Plane (a surrogate pair): decomposed, marks dropped,
    /// lowered — "𝐀" (mathematical bold A) → "a"; an emoji stays as it is. Not cached: such characters are rare in text.
    /// </summary>
    /// <param name="pair">The two surrogates.</param>
    /// <returns>The folded form.</returns>
    public static string FoldSupplementary(string pair)
    {
        if (Rune.DecodeFromUtf16(pair, out var rune, out _) != OperationStatus.Done)
        {
            return pair;
        }

        if (IsDropped(Rune.GetUnicodeCategory(rune)))
        {
            return string.Empty;
        }

        return Lowered(pair.Normalize(NormalizationForm.FormKD));
    }

    /// <summary>
    /// Computes a character's folded form (see the class remarks): the special table, then format characters and marks
    /// dropped, then the compatibility decomposition with its marks dropped, lowered, every resulting character folded like
    /// ASCII or by the special table again (the decomposition of "＼" is "\", which folds on to "/").
    /// </summary>
    /// <param name="c">A character of the Basic Multilingual Plane above U+007F (ASCII goes through <see cref="FoldAscii"/>, which this also covers).</param>
    /// <returns>The folded form.</returns>
    private static string Compute(char c)
    {
        if (c < 0x80)
        {
            return FoldAscii(c).ToString();
        }

        if (Special.TryGetValue(c, out var special))
        {
            return special;
        }

        if (char.IsSurrogate(c))
        {
            return c.ToString(); // a lone half: nothing to decompose (a pair goes through FoldSupplementary)
        }

        var category = char.GetUnicodeCategory(c);
        if (IsDropped(category))
        {
            return string.Empty;
        }

        if (category is UnicodeCategory.SpaceSeparator)
        {
            return " ";
        }

        string decomposed;
        try
        {
            decomposed = c.ToString().Normalize(NormalizationForm.FormKD);
        }
        catch (ArgumentException)
        {
            // Not a character Unicode assigns (a noncharacter): compared as it is.
            return char.ToLowerInvariant(c).ToString();
        }

        return Lowered(decomposed);
    }

    /// <summary>
    /// Lowers a decomposed string and drops its marks; each remaining character folds on like ASCII or by the special table
    /// (a decomposition can produce a backslash, a curly quote, a final form).
    /// </summary>
    /// <param name="decomposed">The compatibility decomposition of one character.</param>
    /// <returns>The folded form.</returns>
    private static string Lowered(string decomposed)
    {
        var builder = new StringBuilder(decomposed.Length);
        foreach (var rune in decomposed.EnumerateRunes())
        {
            if (IsDropped(Rune.GetUnicodeCategory(rune)))
            {
                continue;
            }

            var lower = Rune.ToLowerInvariant(rune);
            if (lower.IsBmp)
            {
                char ch = (char)lower.Value;
                if (ch < 0x80)
                {
                    builder.Append(FoldAscii(ch));
                }
                else if (Special.TryGetValue(ch, out var special))
                {
                    builder.Append(special);
                }
                else
                {
                    builder.Append(ch);
                }
            }
            else
            {
                builder.Append(lower.ToString());
            }
        }

        return builder.ToString();
    }

    /// <summary>Whether characters of a category fold away: format characters and every kind of mark.</summary>
    /// <param name="category">The category.</param>
    /// <returns><see langword="true"/> for <see cref="UnicodeCategory.Format"/> and the three mark categories.</returns>
    private static bool IsDropped(UnicodeCategory category) => category is UnicodeCategory.Format
        or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
}

/// <summary>
/// A text folded for FUZZ (<see cref="FuzzyFold"/>) with the places where its words and camel humps start: the anchors a
/// fuzzy match may start at (<see cref="FuzzyMatcher"/>). Its buffers are rented from the shared array pool for the length of
/// one comparison, then given back with <see cref="Dispose"/>, so a scan over thousands of entries allocates almost nothing.
/// </summary>
/// <remarks>
/// <para>
/// <b>Word start</b> (<see cref="WordStart"/>): a letter or digit after anything else (or at the start). <b>Hump start</b>
/// (<see cref="HumpStart"/>): a word start, an upper-case letter after a lower-case one ("get<b>U</b>ser"), the last capital
/// of a run of capitals followed by a lower-case letter ("XML<b>P</b>arser"), and a change between letters and digits
/// ("v<b>2</b>beta"). Read from the original characters, before folding lowers them; marks and format characters between
/// two letters are skipped (they belong to the letter before them). Only the first character of a letter that folds into
/// several ("ß" → "ss") carries the letter's flags.
/// </para>
/// <para>Not thread-safe: one instance per comparison.</para>
/// </remarks>
internal sealed class FuzzyText : IDisposable
{
    /// <summary>The flag of a character that starts a word (a letter or digit after anything else).</summary>
    public const byte WordStart = 1;

    /// <summary>The flag of a character that starts a camel hump (every word start is one too).</summary>
    public const byte HumpStart = 2;

    /// <summary>The kind of the previous significant original character, for the boundary rules.</summary>
    private enum Kind : byte
    {
        /// <summary>Nothing yet, or neither a letter nor a digit (space, punctuation, symbol).</summary>
        Other,

        /// <summary>A lower-case letter.</summary>
        Lower,

        /// <summary>An upper-case (or title-case) letter.</summary>
        Upper,

        /// <summary>A letter without case (Hebrew, Arabic, Chinese, …) or a modifier letter.</summary>
        Caseless,

        /// <summary>A decimal digit.</summary>
        Digit,
    }

    /// <summary>The folded characters (only the first <see cref="Length"/> are the text's).</summary>
    private char[] chars;

    /// <summary>For each folded character, its <see cref="WordStart"/> and <see cref="HumpStart"/> flags.</summary>
    private byte[] flags;

    /// <summary>The anchors (hump starts, word starts included) in order, computed on first use.</summary>
    private List<int>? anchors;

    /// <summary>Creates an empty workspace of at least <paramref name="capacity"/> characters.</summary>
    /// <param name="capacity">The expected folded length.</param>
    private FuzzyText(int capacity)
    {
        chars = ArrayPool<char>.Shared.Rent(Math.Max(16, capacity));
        flags = ArrayPool<byte>.Shared.Rent(chars.Length);
    }

    /// <summary>The folded text's length.</summary>
    public int Length { get; private set; }

    /// <summary>The folded text.</summary>
    public ReadOnlySpan<char> Chars => chars.AsSpan(0, Length);

    /// <summary>
    /// Which characters the folded text holds, one bit per <see cref="CharBit"/>: lets <see cref="FuzzyMatcher"/> rule a
    /// word out without a scan when the text lacks one of its letters (most entries of a large history, for most words).
    /// </summary>
    public ulong Mask { get; private set; }

    /// <summary>
    /// The bit a folded character sets in <see cref="Mask"/>: one bit for each of <c>a</c>–<c>z</c> and <c>0</c>–<c>9</c>,
    /// and every other character shares one of 28 bits by its code. A shared bit only ever makes the test say "maybe
    /// present", never "absent" for a present character, so the test stays a superset.
    /// </summary>
    /// <param name="c">A folded character.</param>
    /// <returns>Its bit.</returns>
    public static ulong CharBit(char c) => c switch
    {
        >= 'a' and <= 'z' => 1UL << (c - 'a'),
        >= '0' and <= '9' => 1UL << (26 + c - '0'),
        _ => 1UL << (36 + (c % 28)),
    };

    /// <summary>The folded character at a position.</summary>
    /// <param name="index">A position below <see cref="Length"/>.</param>
    /// <returns>The character.</returns>
    public char this[int index] => chars[index];

    /// <summary>
    /// The positions where a fuzzy match may start: every hump start (word starts included), in order. Computed on first
    /// use, since a query whose words are all found as typed never needs them.
    /// </summary>
    public IReadOnlyList<int> Anchors
    {
        get
        {
            if (anchors is null)
            {
                anchors = [];
                for (int i = 0; i < Length; i++)
                {
                    if ((flags[i] & HumpStart) != 0)
                    {
                        anchors.Add(i);
                    }
                }
            }

            return anchors;
        }
    }

    /// <summary>Whether a position starts a word.</summary>
    /// <param name="index">A position below <see cref="Length"/>.</param>
    /// <returns><see langword="true"/> for a word start.</returns>
    public bool IsWordStart(int index) => (flags[index] & WordStart) != 0;

    /// <summary>Whether a position starts a camel hump (every word start does too).</summary>
    /// <param name="index">A position below <see cref="Length"/>.</param>
    /// <returns><see langword="true"/> for a hump start.</returns>
    public bool IsHumpStart(int index) => (flags[index] & HumpStart) != 0;

    /// <summary>Whether a folded character belongs to a word: a letter or a digit.</summary>
    /// <param name="c">The character.</param>
    /// <returns><see langword="true"/> for a letter or digit.</returns>
    public static bool IsWordChar(char c) => char.IsLetterOrDigit(c);

    /// <summary>Whether the folded text ends a word right before <paramref name="end"/> (the end, or a non-word character there).</summary>
    /// <param name="end">A position from 0 to <see cref="Length"/>.</param>
    /// <returns><see langword="true"/> when no word character follows.</returns>
    public bool IsWordEnd(int end) => end >= Length || !IsWordChar(chars[end]);

    /// <summary>
    /// Folds a text (see the class remarks). Dispose the result to give its buffers back.
    /// </summary>
    /// <param name="text">The text (not <see langword="null"/>).</param>
    /// <returns>The folded text with its flags.</returns>
    public static FuzzyText Fold(string text)
    {
        var result = new FuzzyText(text.Length + 8);
        var previous = Kind.Other;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            string? folded = null;
            char single = '\0';
            int width = 1;
            Kind kind;
            if (c < 0x80)
            {
                single = FuzzyFold.FoldAscii(c);
                kind = c switch
                {
                    >= 'a' and <= 'z' => Kind.Lower,
                    >= 'A' and <= 'Z' => Kind.Upper,
                    >= '0' and <= '9' => Kind.Digit,
                    _ => Kind.Other,
                };
            }
            else
            {
                UnicodeCategory category;
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    var pair = text.Substring(i, 2);
                    folded = FuzzyFold.FoldSupplementary(pair);
                    category = CharUnicodeInfo.GetUnicodeCategory(pair, 0);
                    width = 2;
                }
                else
                {
                    folded = FuzzyFold.FoldChar(c);
                    category = char.GetUnicodeCategory(c);
                }

                if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
                    or UnicodeCategory.EnclosingMark or UnicodeCategory.Format)
                {
                    // A mark belongs to the letter before it, and a format character is invisible: neither changes what the
                    // next character's boundary is measured against (and both usually fold away).
                    result.Append(folded, 0);
                    i += width - 1;
                    continue;
                }

                kind = category switch
                {
                    UnicodeCategory.LowercaseLetter => Kind.Lower,
                    UnicodeCategory.UppercaseLetter or UnicodeCategory.TitlecaseLetter => Kind.Upper,
                    UnicodeCategory.OtherLetter or UnicodeCategory.ModifierLetter => Kind.Caseless,
                    UnicodeCategory.DecimalDigitNumber => Kind.Digit,
                    _ => Kind.Other,
                };
            }

            byte flag = 0;
            if (kind != Kind.Other)
            {
                if (previous == Kind.Other)
                {
                    flag = WordStart | HumpStart;
                }
                else if ((previous == Kind.Lower && kind == Kind.Upper)
                    || (previous == Kind.Upper && kind == Kind.Upper && NextIsLower(text, i + width))
                    || (previous == Kind.Digit) != (kind == Kind.Digit))
                {
                    flag = HumpStart;
                }
            }

            if (folded is null)
            {
                result.Append(single, flag);
            }
            else
            {
                result.Append(folded, flag);
            }

            previous = kind;
            i += width - 1;
        }

        return result;
    }

    /// <summary>Gives the buffers back to the pool.</summary>
    public void Dispose()
    {
        if (chars.Length > 0)
        {
            ArrayPool<char>.Shared.Return(chars);
            ArrayPool<byte>.Shared.Return(flags);
            chars = [];
            flags = [];
            Length = 0;
        }
    }

    /// <summary>Whether the next significant original character (marks and format characters skipped) is a lower-case letter.</summary>
    /// <param name="text">The original text.</param>
    /// <param name="index">Where to start looking.</param>
    /// <returns><see langword="true"/> for a lower-case letter.</returns>
    private static bool NextIsLower(string text, int index)
    {
        for (int i = index; i < text.Length; i++)
        {
            var category = char.GetUnicodeCategory(text[i]);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark or UnicodeCategory.Format)
            {
                continue;
            }

            return category == UnicodeCategory.LowercaseLetter;
        }

        return false;
    }

    /// <summary>Appends one folded character with its flags.</summary>
    /// <param name="c">The character.</param>
    /// <param name="flag">Its flags.</param>
    private void Append(char c, byte flag)
    {
        EnsureRoom(1);
        chars[Length] = c;
        flags[Length] = flag;
        Mask |= CharBit(c);
        Length++;
    }

    /// <summary>Appends a folded string; only its first character carries the flags (the rest continue the same letter).</summary>
    /// <param name="folded">The folded form of one original character (possibly empty).</param>
    /// <param name="flag">The original character's flags.</param>
    private void Append(string folded, byte flag)
    {
        if (folded.Length == 0)
        {
            return;
        }

        EnsureRoom(folded.Length);
        folded.CopyTo(0, chars, Length, folded.Length);
        flags[Length] = flag;
        Mask |= CharBit(folded[0]);
        for (int k = 1; k < folded.Length; k++)
        {
            flags[Length + k] = 0;
            Mask |= CharBit(folded[k]);
        }

        Length += folded.Length;
    }

    /// <summary>Grows the buffers (rented anew, copied, the old ones given back) when <paramref name="extra"/> characters would not fit.</summary>
    /// <param name="extra">The characters about to be appended.</param>
    private void EnsureRoom(int extra)
    {
        if (Length + extra <= chars.Length)
        {
            return;
        }

        int size = Math.Max(chars.Length * 2, Length + extra);
        var newChars = ArrayPool<char>.Shared.Rent(size);
        var newFlags = ArrayPool<byte>.Shared.Rent(newChars.Length);
        Array.Copy(chars, newChars, Length);
        Array.Copy(flags, newFlags, Length);
        ArrayPool<char>.Shared.Return(chars);
        ArrayPool<byte>.Shared.Return(flags);
        chars = newChars;
        flags = newFlags;
    }
}
