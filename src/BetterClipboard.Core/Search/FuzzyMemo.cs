using System.Collections.Concurrent;
using System.Globalization;

namespace BetterClipboard.Core.Search;

/// <summary>
/// The qualities one FUZZ search found, kept while the same search is paged (CLAUDE.md §2.78): a store query that sorts by
/// match quality must read and match every candidate for every page (no index can order by it), and the memo spares the
/// matching — folding and comparing every text again — on the pages after the first.
/// </summary>
/// <remarks>
/// <para>
/// A remembered quality is used only while the row's stamp is unchanged (<see cref="StampOf"/> over its content hash and
/// title for a history entry): a card edited or retitled between two pages is matched again. The memo belongs to one search
/// (<see cref="Search"/>: its text, word option and alternates); the store starts a new one when the search changes.
/// </para>
/// <para>
/// <b>Small on purpose.</b> A row is a 64-bit key and a 64-bit stamp (about 40 bytes with the dictionary's own share), never
/// the strings they come from: the memo lives until the next FUZZ search, and the history has no item limit by default, so
/// a memo of strings would keep megabytes of hashes alive after the panel closed. Two different stamps of one row share a
/// 64-bit value with a chance of about 1 in 2⁶⁴; the cost of that is one stale quality until the next search.
/// </para>
/// <para>Thread-safe: overlapping queries of the same search may share it.</para>
/// </remarks>
internal sealed class FuzzyMemo
{
    /// <summary>The remembered rows.</summary>
    private readonly ConcurrentDictionary<long, Slot> slots = new();

    /// <summary>Starts an empty memo for a search.</summary>
    /// <param name="search">What identifies the search (see <see cref="Search"/>).</param>
    public FuzzyMemo(string search)
    {
        Search = search;
    }

    /// <summary>
    /// The search this memo belongs to: the text, the toggles that change a quality (FUZZ's order does not) and the
    /// alternates, joined.
    /// </summary>
    public string Search { get; }

    /// <summary>How many rows are remembered (for tests).</summary>
    public int Count => slots.Count;

    /// <summary>
    /// The quality of a row: remembered when its stamp is unchanged, else computed and remembered.
    /// </summary>
    /// <param name="key">The row (an entry's id, <see cref="KeyOf"/> of a prompt's text hash).</param>
    /// <param name="stamp">What its quality depends on besides the search (<see cref="StampOf"/>).</param>
    /// <param name="compute">Computes the quality (called at most once per call).</param>
    /// <returns>The quality.</returns>
    /// <exception cref="Exception">Whatever <paramref name="compute"/> throws (a cancellation); nothing is remembered then.</exception>
    public double Get(long key, long stamp, Func<double> compute)
    {
        if (slots.TryGetValue(key, out var slot) && slot.Stamp == stamp)
        {
            return slot.Quality;
        }

        double quality = compute();
        slots[key] = new Slot(stamp, quality);
        return quality;
    }

    /// <summary>
    /// The remembered quality of a row while its stamp is unchanged: what a query asks before it reads the row's text (the
    /// store's <c>bc_known</c>), so a row matched by an earlier page is not read again.
    /// </summary>
    /// <param name="key">The row.</param>
    /// <param name="stamp">What its quality depends on besides the search (<see cref="StampOf"/>).</param>
    /// <returns>The quality, or <see langword="null"/> when the row was not matched yet or changed since.</returns>
    public double? Known(long key, long stamp) => slots.TryGetValue(key, out var slot) && slot.Stamp == stamp ? slot.Quality : null;

    /// <summary>The remembered quality of a row, whatever its stamp (a row just matched in the same query).</summary>
    /// <param name="key">The row.</param>
    /// <returns>The quality, or <see langword="null"/> when the row was not matched.</returns>
    public double? QualityOf(long key) => slots.TryGetValue(key, out var slot) ? slot.Quality : null;

    /// <summary>
    /// A row's 64-bit key from a content hash: its first 16 hexadecimal digits (BetterClipboard's hashes are SHA-256 in hex,
    /// <see cref="Content.ContentHasher"/>), or for any other text a 64-bit value from two of .NET's string hash codes.
    /// </summary>
    /// <param name="hash">A content hash (an archived prompt's text hash).</param>
    /// <returns>The key.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="hash"/> is <see langword="null"/>.</exception>
    public static long KeyOf(string hash)
    {
        ArgumentNullException.ThrowIfNull(hash);
        return hash.Length >= 16 && long.TryParse(hash.AsSpan(0, 16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long prefix)
            ? prefix
            : StampOf(hash, null);
    }

    /// <summary>
    /// A row's 64-bit stamp from the texts its quality depends on (a history entry's content hash and title): .NET's ordinal
    /// string hash code of each, one in each half. Stable within the process, which is all a memo needs.
    /// </summary>
    /// <param name="first">The first text, or <see langword="null"/>.</param>
    /// <param name="second">The second text, or <see langword="null"/>.</param>
    /// <returns>The stamp.</returns>
    public static long StampOf(string? first, string? second)
    {
        // A null and an empty text differ (no title, an empty title), so neither hashes like the other.
        long high = first is null ? 0x5A5A5A5A : string.GetHashCode(first, StringComparison.Ordinal);
        long low = second is null ? 0x3C3C3C3C : string.GetHashCode(second, StringComparison.Ordinal);
        return (high << 32) ^ (uint)low;
    }

    /// <summary>One remembered row.</summary>
    /// <param name="Stamp">What the quality was computed for.</param>
    /// <param name="Quality">The quality (0 = no match).</param>
    private readonly record struct Slot(long Stamp, double Quality);
}
