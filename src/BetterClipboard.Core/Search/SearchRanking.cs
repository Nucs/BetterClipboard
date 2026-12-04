using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Search;

/// <summary>
/// The order of a FUZZ search's results (CLAUDE.md §2.78): one sortable number per row, from how well it matched (its
/// quality, <see cref="SearchMatcher.Quality"/>), whether it is pinned, and when it was last used. The store sorts its pages
/// by it (SQL <c>ORDER BY</c>) and the merged tabs sort their rows by the very same number
/// (<see cref="Presentation.MergedTabOrder{TItem}"/>), so a tab that pages one source and merges another stays in one order.
/// </summary>
/// <remarks>
/// <para><b>The owner's two orders</b> (2026-12-04), picked with the toggle's two "on" states:</para>
/// <list type="bullet">
/// <item><b>Best matches first</b> (FUZZ): three parts in turn — found as typed (quality ≥ <see cref="AsTypedFloor"/>), close
/// spellings (≥ <see cref="CloseFloor"/>), then the rest (sounds alike, another keyboard layout); within each part the pinned
/// ones first (while "Show pinned items first" is on), then the newest.</item>
/// <item><b>One score from both</b> (FUZZ with its ↑): the pinned ones first (same setting), then by quality minus
/// <see cref="RecencyWeight"/> × log₂(1 + age in days). An exact hit loses 0.12 by its first day, 0.19 by its second, 0.59 by
/// its 30th: a close spelling made today (≤ 0.85) comes before an exact hit from last month (≈ 0.41), never before an exact
/// hit made within the last 24 hours (≥ 0.86).</item>
/// </list>
/// <para>
/// <b>The key's bits.</b> Best matches first: the part (0–2) in bits 61–62, the pin in bit 60, the time's ticks / 4 below
/// (below 2⁶⁰ until the year 9999). One score from both: the pin in bit 62, the score (clamped to ±4, plus 4) × 10¹⁷ below.
/// Either way the number is not negative, and a larger one sorts first.
/// </para>
/// <para>
/// The age is measured from <see cref="RankedAt"/>, fixed for one load of a list, so the pages of one search agree even while
/// the clock moves. Immutable and thread-safe.
/// </para>
/// </remarks>
public sealed class SearchRanking
{
    /// <summary>The lowest quality of a match found as typed (folded): the first part of the best-matches order.</summary>
    public const double AsTypedFloor = 0.9;

    /// <summary>The lowest quality of a close spelling: the second part; lower ones (sounds, layouts) form the third.</summary>
    public const double CloseFloor = 0.7;

    /// <summary>How much a doubling of a result's age in days costs it in the one-score order.</summary>
    public const double RecencyWeight = 0.12;

    /// <summary>The bit position of the part in a best-matches key.</summary>
    private const int TierShift = 61;

    /// <summary>The pin's bit in a best-matches key.</summary>
    private const long TierPinBit = 1L << 60;

    /// <summary>The pin's bit in a one-score key.</summary>
    private const long BlendPinBit = 1L << 62;

    /// <summary>The scale of a one-score key's score.</summary>
    private const double ScoreScale = 1e17;

    /// <summary>The score's clamp, either way (well beyond any real score: a century costs 1.82).</summary>
    private const double ScoreClamp = 4;

    /// <summary>
    /// Creates a ranking.
    /// </summary>
    /// <param name="blend">One score from quality and recency (FUZZ with its ↑), instead of best matches first.</param>
    /// <param name="pinnedFirst">Put pinned rows first ("Show pinned items first"), within each part or before the scores.</param>
    /// <param name="rankedAt">The moment ages are measured from, fixed for one load of a list.</param>
    public SearchRanking(bool blend, bool pinnedFirst, DateTimeOffset rankedAt)
    {
        Blend = blend;
        PinnedFirst = pinnedFirst;
        RankedAt = rankedAt;
    }

    /// <summary>Whether this is the one-score order (FUZZ with its ↑).</summary>
    public bool Blend { get; }

    /// <summary>Whether pinned rows come first.</summary>
    public bool PinnedFirst { get; }

    /// <summary>The moment ages are measured from.</summary>
    public DateTimeOffset RankedAt { get; }

    /// <summary>
    /// The ranking a query's toggles ask for.
    /// </summary>
    /// <param name="options">The search box's toggles.</param>
    /// <param name="pinnedFirst">Whether pinned rows come first.</param>
    /// <param name="rankedAt">The moment ages are measured from.</param>
    /// <returns>The ranking, or <see langword="null"/> when FUZZ is off (the list keeps its usual order).</returns>
    public static SearchRanking? For(SearchOptions options, bool pinnedFirst, DateTimeOffset rankedAt) =>
        options.HasFlag(SearchOptions.Fuzzy) ? new SearchRanking(options.HasFlag(SearchOptions.FuzzyBlend), pinnedFirst, rankedAt) : null;

    /// <summary>
    /// The part of the best-matches order a quality falls in.
    /// </summary>
    /// <param name="quality">A match's quality.</param>
    /// <returns>2 for as typed, 1 for a close spelling, 0 for the rest.</returns>
    public static int PartOf(double quality) => quality >= AsTypedFloor ? 2 : quality >= CloseFloor ? 1 : 0;

    /// <summary>
    /// A match's one score (see the class remarks).
    /// </summary>
    /// <param name="quality">The match's quality.</param>
    /// <param name="time">When the row was last used (a time after <see cref="RankedAt"/> counts as age 0).</param>
    /// <returns>The quality less the recency cost.</returns>
    public double Score(double quality, DateTimeOffset time)
    {
        double hours = Math.Max(0, (RankedAt - time).TotalHours);
        return quality - (RecencyWeight * Math.Log2(1 + (hours / 24)));
    }

    /// <summary>
    /// A row's sort key (see the class remarks): larger sorts first.
    /// </summary>
    /// <param name="quality">The row's match quality.</param>
    /// <param name="pinned">Whether the row is pinned.</param>
    /// <param name="time">When the row was last used (or sent, typed, opened).</param>
    /// <returns>The key, never negative.</returns>
    public long Key(double quality, bool pinned, DateTimeOffset time)
    {
        bool pin = pinned && PinnedFirst;
        if (!Blend)
        {
            long ticks = Math.Max(0, time.UtcTicks) >> 2;
            return ((long)PartOf(quality) << TierShift) | (pin ? TierPinBit : 0) | ticks;
        }

        double score = Math.Clamp(Score(quality, time), -ScoreClamp, ScoreClamp);
        return (pin ? BlendPinBit : 0) | (long)Math.Round((score + ScoreClamp) * ScoreScale);
    }
}
