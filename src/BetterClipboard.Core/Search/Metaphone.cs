namespace BetterClipboard.Core.Search;

/// <summary>
/// Lawrence Philips' original Metaphone (1990): an English word's sound as a short key, so that words spelled differently
/// but said alike share it — "smyth" and "smith" are both <c>SM0</c>, "kathryn" and "catherine" both <c>K0RN</c>. FUZZ's
/// "sounds alike" level (<see cref="FuzzyMatcher"/>, CLAUDE.md §2.78) compares the keys of whole words.
/// </summary>
/// <remarks>
/// <para>
/// Written from the published rules (Wikipedia's "Metaphone" lists them), with two refinements most implementations make:
/// a repeated letter is skipped while reading (so "GG" still reads as "G" before a vowel would not), and "C" is silent in
/// "SCI", "SCE", "SCY" ("science" → <c>SNS</c>). The key uses <c>0</c> (zero) for "th" and <c>X</c> for "sh".
/// </para>
/// <para>
/// Input: the lower-case ASCII letters of one word (anything else ends the encoding where it stands); the key is upper case
/// and at most <see cref="MaxKeyLength"/> characters. English only: other languages' spellings follow other rules, which is
/// why FUZZ uses it as its weakest level.
/// </para>
/// </remarks>
internal static class Metaphone
{
    /// <summary>The longest key produced: enough to tell words apart, short enough to stay on the stack.</summary>
    public const int MaxKeyLength = 16;

    /// <summary>
    /// The key of a word.
    /// </summary>
    /// <param name="word">The word's lower-case ASCII letters.</param>
    /// <returns>Its key (empty for an empty word).</returns>
    public static string Encode(ReadOnlySpan<char> word)
    {
        Span<char> key = stackalloc char[MaxKeyLength];
        int length = Encode(word, key, ReadOnlySpan<char>.Empty);
        return new string(key[..Math.Max(0, length)]);
    }

    /// <summary>
    /// Whether a word's key equals <paramref name="target"/>, stopping as soon as the key being built leaves it (most words
    /// differ at their first sound, so most comparisons end after a letter or two).
    /// </summary>
    /// <param name="word">The word's lower-case ASCII letters.</param>
    /// <param name="target">The key to compare with (from <see cref="Encode(ReadOnlySpan{char})"/>).</param>
    /// <returns><see langword="true"/> when the keys are equal.</returns>
    public static bool Matches(ReadOnlySpan<char> word, string target)
    {
        Span<char> key = stackalloc char[MaxKeyLength];
        return Encode(word, key, target) == target.Length;
    }

    /// <summary>
    /// Builds a word's key into <paramref name="key"/>.
    /// </summary>
    /// <param name="word">The word's lower-case ASCII letters.</param>
    /// <param name="key">Room for <see cref="MaxKeyLength"/> characters.</param>
    /// <param name="target">
    /// A key to compare with as the key grows, or empty for none: the build stops (returning -1) at the first character that
    /// differs from it, or when the key grows longer than it.
    /// </param>
    /// <returns>The key's length, or -1 when it left <paramref name="target"/>.</returns>
    private static int Encode(ReadOnlySpan<char> word, Span<char> key, ReadOnlySpan<char> target)
    {
        int n = word.Length;
        int length = 0;

        // The initial exceptions: KN, GN, PN, AE and WR drop their first letter; an initial X sounds like S; WH like W.
        int start = 0;
        if (n >= 2)
        {
            var first = word[..2];
            if (first is "kn" or "gn" or "pn" or "ae" or "wr")
            {
                start = 1;
            }
        }

        for (int i = start; i < n && length < MaxKeyLength; i++)
        {
            char c = word[i];
            if (c is < 'a' or > 'z')
            {
                break;
            }

            // A repeated letter is read once (C is the exception: "cc" in "accent" is two sounds).
            if (i > start && c == word[i - 1] && c != 'c')
            {
                continue;
            }

            char prev = i > 0 ? word[i - 1] : '\0';
            char next = i + 1 < n ? word[i + 1] : '\0';
            char after = i + 2 < n ? word[i + 2] : '\0';
            bool atStart = i == start;

            switch (c)
            {
                case 'a' or 'e' or 'i' or 'o' or 'u':
                    // Vowels only count as the word's first sound.
                    if (atStart && !Emit(key, ref length, char.ToUpperInvariant(c), target))
                    {
                        return -1;
                    }

                    break;

                case 'b':
                    // Silent in a final "mb" ("lamb", "dumb").
                    if (!(prev == 'm' && i == n - 1) && !Emit(key, ref length, 'B', target))
                    {
                        return -1;
                    }

                    break;

                case 'c':
                    if (prev == 's' && next is 'i' or 'e' or 'y')
                    {
                        break; // "sci", "sce", "scy": the C is silent
                    }

                    char cSound = next == 'i' && after == 'a' ? 'X' // "cia"
                        : next == 'h' ? (prev == 's' ? 'K' : 'X') // "sch" is hard, "ch" soft
                        : next is 'i' or 'e' or 'y' ? 'S'
                        : 'K';
                    if (!Emit(key, ref length, cSound, target))
                    {
                        return -1;
                    }

                    break;

                case 'd':
                    if (next == 'g' && after is 'e' or 'y' or 'i')
                    {
                        // "dge", "dgy", "dgi": one J, and the G and its vowel are read with it.
                        if (!Emit(key, ref length, 'J', target))
                        {
                            return -1;
                        }

                        i += 2;
                    }
                    else if (!Emit(key, ref length, 'T', target))
                    {
                        return -1;
                    }

                    break;

                case 'g':
                    if (next == 'h' && !(i + 2 >= n || IsVowel(after)))
                    {
                        break; // "gh" not at the end and not before a vowel: silent ("night")
                    }

                    if ((next == 'n' && i + 2 == n) || (next == 'n' && after == 'e' && i + 3 < n && word[i + 3] == 'd' && i + 4 == n))
                    {
                        break; // a final "gn" or "gned": silent ("sign", "signed")
                    }

                    if (!Emit(key, ref length, next is 'i' or 'e' or 'y' ? 'J' : 'K', target))
                    {
                        return -1;
                    }

                    break;

                case 'h':
                    // After C, S, P, T or G the H belongs to that letter's sound (handled there); after a vowel and not before
                    // one it is silent ("ah"); otherwise it is heard.
                    if (prev is 'c' or 's' or 'p' or 't' or 'g')
                    {
                        break;
                    }

                    if (IsVowel(prev) && !IsVowel(next))
                    {
                        break;
                    }

                    if (!Emit(key, ref length, 'H', target))
                    {
                        return -1;
                    }

                    break;

                case 'k':
                    if (prev != 'c' && !Emit(key, ref length, 'K', target))
                    {
                        return -1; // "ck" is one K, emitted by the C
                    }

                    break;

                case 'p':
                    if (!Emit(key, ref length, next == 'h' ? 'F' : 'P', target))
                    {
                        return -1;
                    }

                    break;

                case 'q':
                    if (!Emit(key, ref length, 'K', target))
                    {
                        return -1;
                    }

                    break;

                case 's':
                    char sSound = next == 'h' || (next == 'i' && after is 'o' or 'a') ? 'X' : 'S';
                    if (!Emit(key, ref length, sSound, target))
                    {
                        return -1;
                    }

                    break;

                case 't':
                    if (next == 'c' && after == 'h')
                    {
                        break; // "tch": the T is silent, the CH speaks
                    }

                    char tSound = next == 'i' && after is 'a' or 'o' ? 'X' : next == 'h' ? '0' : 'T';
                    if (!Emit(key, ref length, tSound, target))
                    {
                        return -1;
                    }

                    break;

                case 'v':
                    if (!Emit(key, ref length, 'F', target))
                    {
                        return -1;
                    }

                    break;

                case 'w':
                    if (atStart && next == 'h')
                    {
                        // An initial "wh" sounds like W ("white"); the H is skipped.
                        if (!Emit(key, ref length, 'W', target))
                        {
                            return -1;
                        }

                        i++;
                    }
                    else if (IsVowel(next) && !Emit(key, ref length, 'W', target))
                    {
                        return -1;
                    }

                    break;

                case 'x':
                    if (atStart)
                    {
                        if (!Emit(key, ref length, 'S', target))
                        {
                            return -1;
                        }
                    }
                    else if (!Emit(key, ref length, 'K', target) || !Emit(key, ref length, 'S', target))
                    {
                        return -1;
                    }

                    break;

                case 'y':
                    if (IsVowel(next) && !Emit(key, ref length, 'Y', target))
                    {
                        return -1;
                    }

                    break;

                case 'z':
                    if (!Emit(key, ref length, 'S', target))
                    {
                        return -1;
                    }

                    break;

                default:
                    // F, J, L, M, N, R sound as written.
                    if (!Emit(key, ref length, char.ToUpperInvariant(c), target))
                    {
                        return -1;
                    }

                    break;
            }
        }

        return target.IsEmpty || length == target.Length ? length : -1;
    }

    /// <summary>
    /// Appends one sound to the key, unless it would leave <paramref name="target"/> (or the key is full).
    /// </summary>
    /// <param name="key">The key being built.</param>
    /// <param name="length">The key's length so far; advanced by one.</param>
    /// <param name="sound">The sound's character.</param>
    /// <param name="target">The key to stay within, or empty for none.</param>
    /// <returns><see langword="false"/> when the key left <paramref name="target"/> (the caller stops).</returns>
    private static bool Emit(Span<char> key, ref int length, char sound, ReadOnlySpan<char> target)
    {
        if (length >= MaxKeyLength)
        {
            return target.IsEmpty;
        }

        if (!target.IsEmpty && (length >= target.Length || target[length] != sound))
        {
            return false;
        }

        key[length++] = sound;
        return true;
    }

    /// <summary>Whether a letter is a vowel (Metaphone's five; Y is a consonant here).</summary>
    /// <param name="c">A lower-case letter, or <c>'\0'</c> past the word's ends.</param>
    /// <returns><see langword="true"/> for a, e, i, o, u.</returns>
    private static bool IsVowel(char c) => c is 'a' or 'e' or 'i' or 'o' or 'u';
}
