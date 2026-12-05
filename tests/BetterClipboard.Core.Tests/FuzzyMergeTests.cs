using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Search;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for FUZZ's order in the merged tabs (CLAUDE.md §2.78): <see cref="MergedTabOrder{TItem}"/>'s rank mode, where each
/// row sorts by its key (<see cref="SearchRanking.Key"/>) instead of its time, with the same rules — one row per content, a
/// twin at the better place, pages that agree with one list — and <see cref="ShellTab.Merge"/> passing it on.
/// </summary>
public sealed class FuzzyMergeTests
{
    private static readonly DateTimeOffset Now = TestData.Now;

    /// <summary>
    /// Best matches first: as typed, then close spellings, then the rest; within each part a pinned entry first, then the
    /// better step of quality (one per part here), then entries and items newest first, interleaved.
    /// </summary>
    [Fact]
    public void BestMatchesFirst_EntriesAndItemsInterleaved()
    {
        var order = Ranked(
            [Entry(1, "kept exact", 1.0, Now.AddDays(-3)), Entry(2, "kept typo", 0.85, Now), Entry(3, "pinned typo", 0.85, Now.AddDays(-10), pinned: true)],
            blend: false);
        var rows = order.Next(
            [Item("sent exact new", 1.0, Now.AddMinutes(-1)), Item("sent exact old", 1.0, Now.AddDays(-5)), Item("sent typo", 0.85, Now.AddHours(-1)), Item("sound", 0.5, Now)],
            last: true);

        Assert.Equal(["sent exact new", "#1", "sent exact old", "#3", "#2", "sent typo", "sound"], Describe(rows));
    }

    /// <summary>
    /// One row per content: an entry ranking below its twin shows at the twin's place with the twin's newer time; an entry
    /// ranking above it goes by its own key, and the twin is dropped.
    /// </summary>
    [Fact]
    public void ATwin_ShowsOnceAtTheBetterPlace()
    {
        var keptLongAgo = Entry(1, "continue", 0.85, Now.AddDays(-2));
        var usedLately = Entry(2, "commit", 1.0, Now.AddMinutes(-2));
        var rows = Ranked([keptLongAgo, usedLately], blend: false)
            .Next([Item("continue", 0.85, Now.AddMinutes(-5)), Item("other", 0.85, Now.AddMinutes(-30)), Item("commit", 1.0, Now.AddHours(-1))], last: true);

        Assert.Equal(["#2", "#1", "other"], Describe(rows));
        Assert.Equal(Now.AddMinutes(-5), rows[1].Time);
        Assert.Same(keptLongAgo, rows[1].Entry);
    }

    /// <summary>One score from both: pinned entries lead the whole list when asked, and go by their score when not.</summary>
    [Fact]
    public void OneScore_PinsLeadOnlyWhenAsked()
    {
        var pinnedWeak = Entry(1, "pinned sound", 0.5, Now.AddDays(-10), pinned: true);
        IReadOnlyList<AppItem> items = [Item("exact now", 1.0, Now), Item("typo now", 0.85, Now)];

        Assert.Equal(["#1", "exact now", "typo now"], Describe(Ranked([pinnedWeak], blend: true).Next(items, last: true)));
        Assert.Equal(["exact now", "typo now", "#1"], Describe(Ranked([pinnedWeak], blend: true, pinnedFirst: false).Next(items, last: true)));
    }

    /// <summary>
    /// Items without times (PowerShell's) are keyed at the newest command's time: within a step of quality (one per part
    /// here) they keep the file's order, an entry used after the newest command leads it, and one used before it follows.
    /// </summary>
    [Fact]
    public void UntimedItems_KeepTheirOrderWithinAPart()
    {
        var newest = Now.AddMinutes(-10);
        var rows = Ranked([Entry(1, "kept after", 0.85, Now), Entry(2, "kept before", 0.85, Now.AddDays(-1))], blend: false)
            .Next([Item("a", 1.0, null), Item("b", 0.85, null), Item("c", 1.0, null), Item("d", 0.85, null)], last: true, newest);

        Assert.Equal(["a", "c", "#1", "b", "d", "#2"], Describe(rows));
    }

    /// <summary>
    /// Pages agree with one list: random entries and items (the items sorted by key, as the store hands its pages), handed in
    /// random page sizes, give the same rows as one call; every entry is placed once and no content twice.
    /// </summary>
    /// <param name="seed">The random seed.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Pages_AgreeWithOneList(int seed)
    {
        var random = new Random(seed);
        double[] qualities = [1.0, 0.99, 0.85, 0.8, 0.5, 0.45];
        for (int round = 0; round < 200; round++)
        {
            var entries = Enumerable.Range(1, random.Next(0, 6))
                .Select(i => Entry(i, $"t{random.Next(12)}", qualities[random.Next(qualities.Length)], Now.AddMinutes(-random.Next(500)), pinned: random.Next(4) == 0))
                .GroupBy(e => e.ContentHash).Select(g => g.First()).ToList();
            bool blend = random.Next(2) == 0;
            var ranking = new SearchRanking(blend, pinnedFirst: true, Now);
            var items = Enumerable.Range(0, random.Next(0, 20))
                .Select(_ => Item($"t{random.Next(12)}", qualities[random.Next(qualities.Length)], Now.AddMinutes(-random.Next(500))))
                .GroupBy(i => i.Text).Select(g => g.First())
                .OrderByDescending(i => ranking.Key(i.Quality, pinned: false, i.At!.Value))
                .ToList();

            var whole = Describe(Ranked(entries, blend).Next(items, last: true));
            var paged = Describe(InPages(Ranked(entries, blend), items, random));
            Assert.Equal(whole, paged);
            Assert.Equal(entries.Count, whole.Count(d => d.StartsWith('#')));
            var contents = whole.Select(d => d.StartsWith('#') ? entries.Single(e => $"#{e.Id}" == d).Preview : d).ToList();
            Assert.Equal(contents.Count, contents.Distinct().Count());
        }
    }

    /// <summary>A ranking needs a quality for the items; the order by time does not.</summary>
    [Fact]
    public void Ranking_NeedsTheItemsQuality()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new MergedTabOrder<AppItem>([], pinnedFirst: true, i => i.Hash, i => i.At, new SearchRanking(false, true, Now), qualityOf: null));
        Assert.Empty(new MergedTabOrder<AppItem>([], pinnedFirst: true, i => i.Hash, i => i.At, ranking: null, qualityOf: null).Next([], last: true));
    }

    /// <summary>
    /// The shell tabs pass the ranking on: commands sorted by quality (newest first within a step), hidden and forgotten ones
    /// still left out.
    /// </summary>
    [Fact]
    public void ShellTab_Merge_Ranked()
    {
        var exactOld = Command("git status", Now.AddHours(-2));
        var typoNew = Command("git stauts", Now);
        var exactNew = Command("git status -s", Now.AddMinutes(-1));
        var forgotten = Command("git status --porcelain", Now);
        var quality = new Dictionary<ShellCommand, double>
        {
            [exactOld] = 1.0, [typoNew] = 0.85, [exactNew] = 1.0, [forgotten] = 1.0,
        };

        var rows = ShellTab.Merge(
            [], [typoNew, forgotten, exactNew, exactOld], [], new HashSet<string> { forgotten.Fingerprint }, pinnedFirst: true,
            ranking: new SearchRanking(false, true, Now), qualityOf: c => quality[c]);

        Assert.Equal(["git status -s", "git status", "git stauts"], rows.Select(r => r.Command!.Text));
    }

    /// <summary>A Command Prompt command typed once.</summary>
    /// <param name="text">The command.</param>
    /// <param name="at">When it was seen.</param>
    /// <returns>The command.</returns>
    private static ShellCommand Command(string text, DateTimeOffset at) => new(ShellKind.Cmd, text, 1, at, ShellSources.CmdName);

    /// <summary>An order in FUZZ's ranking over test items.</summary>
    /// <param name="stored">The stored entries.</param>
    /// <param name="blend">One score from both (FUZZ's ↑).</param>
    /// <param name="pinnedFirst">Pinned entries first.</param>
    /// <returns>The order.</returns>
    private static MergedTabOrder<AppItem> Ranked(IEnumerable<ClipEntry> stored, bool blend, bool pinnedFirst = true) =>
        new(stored, pinnedFirst, i => i.Hash, i => i.At, new SearchRanking(blend, pinnedFirst, Now), i => i.Quality);

    /// <summary>Hands items to an order in random page sizes, the last call marked last, and joins the rows.</summary>
    /// <param name="order">The order.</param>
    /// <param name="items">The items, best first.</param>
    /// <param name="random">The random source of the page sizes.</param>
    /// <returns>Every page's rows, in order.</returns>
    private static List<MergedTabRow<AppItem>> InPages(MergedTabOrder<AppItem> order, IReadOnlyList<AppItem> items, Random random)
    {
        var rows = new List<MergedTabRow<AppItem>>();
        int at = 0;
        do
        {
            var page = items.Skip(at).Take(random.Next(0, 6)).ToList();
            at += page.Count;
            rows.AddRange(order.Next(page, last: false));
        }
        while (at < items.Count);

        rows.AddRange(order.Next([], last: true));
        return rows;
    }

    /// <summary>The rows as "#id" for entries and the text for items.</summary>
    /// <param name="rows">The rows.</param>
    /// <returns>The descriptions, in order.</returns>
    private static List<string> Describe(IEnumerable<MergedTabRow<AppItem>> rows) =>
        rows.Select(r => r.Entry is { } entry ? $"#{entry.Id}" : r.Item!.Text).ToList();

    /// <summary>A stored entry whose content is <paramref name="text"/>, with a FUZZ quality.</summary>
    /// <param name="id">Its id.</param>
    /// <param name="text">Its content (the hash a twin item shares).</param>
    /// <param name="quality">Its match quality.</param>
    /// <param name="lastUsed">Its last use.</param>
    /// <param name="pinned">Whether pinned.</param>
    /// <returns>The entry.</returns>
    private static ClipEntry Entry(long id, string text, double quality, DateTimeOffset lastUsed, bool pinned = false) => new()
    {
        Id = id,
        Kind = ClipKind.Text,
        Preview = text,
        ContentHash = "hash:" + text,
        CreatedUtc = lastUsed,
        LastUsedUtc = lastUsed,
        UseCount = 1,
        IsPinned = pinned,
        Origin = ClipOrigin.ClaudeCode,
        SearchQuality = quality,
    };

    /// <summary>An item of the other app.</summary>
    /// <param name="text">Its content.</param>
    /// <param name="quality">Its match quality.</param>
    /// <param name="at">Its own time, or <see langword="null"/> when its app keeps none.</param>
    /// <returns>The item.</returns>
    private static AppItem Item(string text, double quality, DateTimeOffset? at) => new(text, quality, at);

    /// <summary>An item of a made-up app: its content, match quality and own time.</summary>
    /// <param name="Text">The content.</param>
    /// <param name="Quality">Its match quality.</param>
    /// <param name="At">Its time, or <see langword="null"/>.</param>
    public sealed record AppItem(string Text, double Quality, DateTimeOffset? At)
    {
        /// <summary>The content hash a stored copy of it would have.</summary>
        public string Hash => "hash:" + Text;
    }
}
