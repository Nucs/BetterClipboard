namespace BetterClipboard.Core.Search;

/// <summary>
/// FUZZ's "wrong keyboard layout" level (CLAUDE.md §2.78; the owner's choice): a search as it reads when the same keys are
/// typed in another of the PC's keyboard layouts. "akuo" typed while the English layout was on, meaning Hebrew, is "שלום";
/// "ghbdtn" is Russian's "привет". The Windows layer hands in the PC's installed layouts; this class only reads keys.
/// </summary>
/// <remarks>
/// <para>
/// <b>How.</b> Which layout a search was typed in is not known, so every installed layout that can type the whole text is a
/// possible source (<see cref="IKeyboardLayout.KeyOf"/> finds each character's key and shift state), and each other layout
/// reads those keys (<see cref="IKeyboardLayout.TextOf"/>). A key the other layout types nothing with (a dead key, an unused
/// key) keeps its character. Readings equal to the search, and repeats, are dropped; at most <see cref="MaxAlternates"/>.
/// </para>
/// <para>
/// The matcher (<see cref="FuzzyMatcher"/>) ranks a match found this way below every other level: the search as typed comes
/// first whenever it matches too.
/// </para>
/// </remarks>
public static class WrongLayout
{
    /// <summary>Most readings handed to the matcher (two layouts give one each way; four layouts twelve).</summary>
    public const int MaxAlternates = 8;

    /// <summary>The longest search converted (a pasted paragraph is no mistyped word).</summary>
    public const int MaxLength = 200;

    /// <summary>
    /// The search as read in the PC's other layouts (see the class remarks).
    /// </summary>
    /// <param name="text">The search as typed.</param>
    /// <param name="layouts">The PC's keyboard layouts (one or none gives no reading).</param>
    /// <returns>The readings, without the search itself and without repeats; empty when there is nothing to convert.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="layouts"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<string> Alternates(string? text, IReadOnlyList<IKeyboardLayout> layouts)
    {
        ArgumentNullException.ThrowIfNull(layouts);
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength || layouts.Count < 2)
        {
            return [];
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { text };
        var keys = new LayoutKey[text.Length];
        foreach (var source in layouts)
        {
            if (!KeysOf(text, source, keys))
            {
                continue;
            }

            foreach (var target in layouts)
            {
                if (ReferenceEquals(target, source))
                {
                    continue;
                }

                var reading = Read(text, keys, target);
                if (seen.Add(reading))
                {
                    result.Add(reading);
                    if (result.Count == MaxAlternates)
                    {
                        return result;
                    }
                }
            }
        }

        return result;
    }

    /// <summary>The keys a layout types a text with.</summary>
    /// <param name="text">The text.</param>
    /// <param name="layout">The layout.</param>
    /// <param name="keys">Receives one key per character.</param>
    /// <returns><see langword="false"/> when the layout cannot type some character (it was not the source).</returns>
    private static bool KeysOf(string text, IKeyboardLayout layout, LayoutKey[] keys)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (layout.KeyOf(text[i]) is not { } key)
            {
                return false;
            }

            keys[i] = key;
        }

        return true;
    }

    /// <summary>What a layout types with keys.</summary>
    /// <param name="text">The text the keys came from (a key the layout types nothing with keeps its character).</param>
    /// <param name="keys">One key per character.</param>
    /// <param name="layout">The layout.</param>
    /// <returns>The reading.</returns>
    private static string Read(string text, LayoutKey[] keys, IKeyboardLayout layout)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            builder.Append(layout.TextOf(keys[i]) is { Length: > 0 } typed ? typed : text[i].ToString());
        }

        return builder.ToString();
    }

    /// <summary>One keyboard layout, as the conversion reads it.</summary>
    public interface IKeyboardLayout
    {
        /// <summary>The key that types a character in this layout.</summary>
        /// <param name="c">The character.</param>
        /// <returns>The key and its shift state, or <see langword="null"/> when no key types it.</returns>
        LayoutKey? KeyOf(char c);

        /// <summary>What a key types in this layout.</summary>
        /// <param name="key">The key and its shift state.</param>
        /// <returns>The characters, or <see langword="null"/> when it types none (a dead key, an unused key).</returns>
        string? TextOf(LayoutKey key);
    }
}

/// <summary>A key of a keyboard: its virtual-key code and the shift state that goes with it.</summary>
/// <param name="VirtualKey">The virtual-key code (Windows' <c>VK_*</c>).</param>
/// <param name="Shift">The modifiers held: 1 Shift, 2 Ctrl, 4 Alt (Ctrl+Alt is AltGr), as <c>VkKeyScanEx</c> answers them.</param>
public readonly record struct LayoutKey(int VirtualKey, int Shift);
