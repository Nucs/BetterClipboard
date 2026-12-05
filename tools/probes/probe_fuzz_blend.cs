// probe_fuzz_blend.cs — what FUZZ's second state, the ↑ (SearchOptions.FuzzyBlend: one score from match and recency),
// changes against plain FUZZ (best matches first) on a real history: which entries match, and in what order (CLAUDE.md §2.78).
//
// It reads the user's own history the way the app opens it (the machine binding, the key sealed with DPAPI), takes a
// read-only snapshot through SQLite's backup API into a scratch file under a key of its own (kept in memory only), searches
// the snapshot with the app's own store code (ClipStore.Query, ClipStore.QueryPrompts) in both states, and deletes the
// snapshot when done. It prints numbers only: its own search terms, counts, ranks and ages, never an entry's text; the
// terms it derives from the history are printed as their kind and length, never as words.
//
// Usage (from the repository root; the user's installed app may keep running):
//   dotnet run tools/probes/probe_fuzz_blend.cs -- --scratch <empty folder> [--derived 60] [--seed 7] [--terms a,b,c]
#:project ../../src/BetterClipboard.Windows/BetterClipboard.Windows.csproj
#:property TargetFramework=net10.0-windows10.0.26100.0
#:property PublishAot=false
#:property Nullable=enable

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using BetterClipboard.Core;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Search;
using BetterClipboard.Core.Security;
using BetterClipboard.Core.Storage;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Security;
using Microsoft.Data.Sqlite;

return FuzzBlendProbe.Run(args);

/// <summary>
/// Compares FUZZ and FUZZ ↑ on a snapshot of the user's history (see the file's header). Content-free by construction: no
/// row's text leaves the store code, and every printed term is either the probe's own or described by its shape.
/// </summary>
internal static class FuzzBlendProbe
{
    /// <summary>Rows asked for per page: the store's own most (it clamps every page to 1..1000).</summary>
    private const int PageSize = 1000;

    /// <summary>Rows read per search at most: far above any history tab, low enough that a word in every entry stays quick.</summary>
    private const int MaxRows = 20_000;

    /// <summary>How many rows the panel shows on its first screen, about (the default four lines per card).</summary>
    internal const int FirstScreen = 10;

    /// <summary>
    /// Search terms the probe brings itself (not taken from the history): common words of a developer's clipboard, their
    /// typos, an abbreviation and look-alikes, so the table can name them.
    /// </summary>
    private static readonly string[] DefaultTerms =
    [
        "git", "dotnet", "error", "http", "claude", "test", "build", "commit", "release", "settings", "clipboard", "windows",
        "powershell", "file", "json", "install", "update", "search", "panel", "fuzz",
        "clipbaord", "comit", "relase", "eror", "pwershell", "instal", "settigns", "serach", "upadte", "windwos", "clpbrd",
    ];

    /// <summary>Runs the probe.</summary>
    /// <param name="args">Command-line arguments (see the file's header).</param>
    /// <returns>0 when it ran; 2 for bad arguments or a store it could not read.</returns>
    /// <remarks>Whatever ends the run, the snapshot and its folder are deleted (the <c>finally</c> below).</remarks>
    /// <exception cref="InvalidOperationException">Windows has no MachineGuid, or the token has no user SID (the binding).</exception>
    /// <exception cref="System.Security.SecurityException">The MachineGuid's registry key cannot be read.</exception>
    /// <exception cref="HistoryKeyUnavailableException">The history's key file cannot be read or unsealed for this user.</exception>
    /// <exception cref="SqliteException">The live store or the snapshot cannot be opened, copied or searched.</exception>
    /// <exception cref="IOException">The scratch folder cannot be created.</exception>
    public static int Run(string[] args)
    {
        string? scratch = Argument(args, "--scratch");
        if (scratch is null || (Directory.Exists(scratch) && Directory.EnumerateFileSystemEntries(scratch).Any()))
        {
            Console.Error.WriteLine("--scratch must name an empty or new folder (the snapshot goes there, and is deleted).");
            return 2;
        }

        // A bad number is a usage error (exit code 2), as the header promises, not an exception.
        if (!int.TryParse(Argument(args, "--derived") ?? "60", NumberStyles.None, CultureInfo.InvariantCulture, out int derived)
            || !int.TryParse(Argument(args, "--seed") ?? "7", NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int seed))
        {
            Console.Error.WriteLine("--derived takes a count (0 or more) and --seed a whole number.");
            return 2;
        }

        string[] terms = Argument(args, "--terms")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            ?? DefaultTerms;

        // The store code registers the SQLite3MC engine in ClipStore's static constructor; the snapshot opens connections
        // before any ClipStore exists, so the engine is registered here first.
        SQLitePCL.Batteries_V2.Init();

        Directory.CreateDirectory(scratch);
        string copyPath = Path.Combine(scratch, "snapshot.db");
        byte[] copyKey = RandomNumberGenerator.GetBytes(ClipStore.KeyLength);
        try
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            if (!Snapshot(copyPath, copyKey))
            {
                return 2;
            }

            Console.WriteLine($"Snapshot taken in {stopwatch.Elapsed.TotalSeconds:0.0} s (a read-only copy under a key of the probe's own).");

            var store = new ClipStore(copyPath, copyKey);
            store.Initialize();
            DescribeHistory(copyPath, copyKey);

            // One clock for every search of the run, as one panel load has (ClipQuery.RankedAt).
            var rankedAt = DateTimeOffset.UtcNow;
            bool pinnedFirst = ReadPinnedFirst();
            Console.WriteLine($"Ranked at {rankedAt:u}; pinned first: {pinnedFirst} (the user's own setting).");
            Console.WriteLine();

            Console.WriteLine("The history (the All tab), the probe's own terms:");
            Console.WriteLine(Comparison.Header);
            foreach (string term in terms)
            {
                var comparison = CompareHistory(store, term, rankedAt, pinnedFirst);
                Console.WriteLine(comparison.Line(term));
            }

            Console.WriteLine();
            Console.WriteLine("The Claude and Codex tabs' archives, the probe's own terms:");
            Console.WriteLine(Comparison.Header);
            foreach (var agent in new[] { PromptAgent.ClaudeCode, PromptAgent.Codex })
            {
                foreach (string term in terms)
                {
                    var comparison = ComparePrompts(store, agent, term, rankedAt);
                    if (comparison.Count > 0)
                    {
                        Console.WriteLine(comparison.Line($"{(agent == PromptAgent.ClaudeCode ? "claude" : "codex")}: {term}"));
                    }
                }
            }

            Console.WriteLine();
            SummarizeDerived(store, copyPath, copyKey, derived, seed, rankedAt, pinnedFirst);
            return 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(copyKey);

            // Every pooled connection holds the file open; the snapshot is deleted with its journal files.
            SqliteConnection.ClearAllPools();
            foreach (string suffix in new[] { "", "-wal", "-shm", "-journal" })
            {
                try
                {
                    File.Delete(copyPath + suffix);
                }
                catch (IOException ex)
                {
                    Console.Error.WriteLine($"Could not delete the snapshot's file {Path.GetFileName(copyPath + suffix)}: {ex.Message}");
                }
            }

            try
            {
                Directory.Delete(scratch);
            }
            catch (IOException)
            {
                // The folder keeps whatever could not be deleted; the message above named it.
            }

            Console.WriteLine($"Snapshot deleted: {!File.Exists(copyPath)}.");
        }
    }

    /// <summary>The value after <paramref name="name"/> in the arguments, or <see langword="null"/>.</summary>
    /// <param name="args">The arguments.</param>
    /// <param name="name">The switch, e.g. <c>--scratch</c>.</param>
    /// <returns>Its value.</returns>
    private static string? Argument(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    /// <summary>
    /// Copies the user's history into <paramref name="copyPath"/>, encrypted with <paramref name="copyKey"/>: the live store
    /// is opened read-only, and SQLite's backup API copies one consistent snapshot while the app goes on writing (WAL).
    /// </summary>
    /// <param name="copyPath">The snapshot's file (new).</param>
    /// <param name="copyKey">The snapshot's key (32 bytes).</param>
    /// <returns>Whether the snapshot was taken.</returns>
    /// <remarks>
    /// The user's own key is unsealed exactly as the app does (DPAPI, the machine binding as entropy), used for the
    /// read-only connection and zeroed; the key file is never written (a missing one is a refusal, never a new key).
    /// </remarks>
    /// <exception cref="InvalidOperationException">Windows has no MachineGuid, or the token has no user SID.</exception>
    /// <exception cref="System.Security.SecurityException">The MachineGuid's registry key cannot be read.</exception>
    /// <exception cref="HistoryKeyUnavailableException">The key file cannot be read or unsealed (another account, a reset password).</exception>
    /// <exception cref="SqliteException">The live store cannot be opened or read, or the snapshot cannot be written.</exception>
    private static bool Snapshot(string copyPath, byte[] copyKey)
    {
        var paths = new AppPaths(AppPaths.DefaultDataDirectory);
        var identity = MachineIdentity.Current();
        byte[] binding = MachineBinding.Derive(identity.MachineGuid, identity.UserSid);
        string storeDirectory = paths.StoreDirectory(MachineBinding.StoreId(binding));
        string livePath = Path.Combine(storeDirectory, MachineBoundHistory.DatabaseFileName);
        var vault = new HistoryKeyVault(Path.Combine(storeDirectory, MachineBoundHistory.KeyFileName), new DpapiKeyProtector(), binding);
        if (!vault.Exists || !File.Exists(livePath))
        {
            Console.Error.WriteLine("No history on this PC for this user (the store folder has no key or no database).");
            return false;
        }

        byte[] liveKey = vault.GetOrCreateKey();
        try
        {
            string source = new SqliteConnectionStringBuilder
            {
                DataSource = livePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
                Password = Convert.ToHexStringLower(liveKey),
            }.ToString();
            string target = new SqliteConnectionStringBuilder
            {
                DataSource = copyPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false,
                Password = Convert.ToHexStringLower(copyKey),
            }.ToString();
            using var from = new SqliteConnection(source);
            from.Open();
            using var to = new SqliteConnection(target);
            to.Open();
            from.BackupDatabase(to);

            using var check = to.CreateCommand();
            check.CommandText = "PRAGMA quick_check";
            string result = Convert.ToString(check.ExecuteScalar(), CultureInfo.InvariantCulture) ?? "";
            if (!string.Equals(result, "ok", StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"The snapshot failed SQLite's check: {result}");
                return false;
            }

            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(liveKey);
            CryptographicOperations.ZeroMemory(binding);
        }
    }

    /// <summary>Prints the snapshot's size: entries, pinned ones, archived prompts, and the age of the entries.</summary>
    /// <param name="copyPath">The snapshot's file.</param>
    /// <param name="copyKey">Its key.</param>
    /// <exception cref="SqliteException">The snapshot cannot be opened or read.</exception>
    private static void DescribeHistory(string copyPath, byte[] copyKey)
    {
        using var connection = OpenCopy(copyPath, copyKey);
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT count(*), coalesce(sum(is_pinned), 0), min(last_used_utc), max(last_used_utc) FROM clips;";
        using var reader = command.ExecuteReader();
        reader.Read();
        long entries = reader.GetInt64(0);
        long pinned = reader.GetInt64(1);
        var oldest = reader.IsDBNull(2) ? (DateTimeOffset?)null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2));
        reader.Close();

        command.CommandText = "SELECT count(*) FROM prompts;";
        long prompts = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        Console.WriteLine(
            $"History: {entries:N0} entries ({pinned:N0} pinned), the oldest last used {oldest:yyyy-MM-dd}; {prompts:N0} archived prompt sends.");
    }

    /// <summary>Opens a connection to the snapshot (not pooled).</summary>
    /// <param name="copyPath">The snapshot's file.</param>
    /// <param name="copyKey">Its key.</param>
    /// <returns>The open connection.</returns>
    /// <exception cref="SqliteException">The snapshot cannot be opened with that key.</exception>
    private static SqliteConnection OpenCopy(string copyPath, byte[] copyKey)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = copyPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            Password = Convert.ToHexStringLower(copyKey),
        }.ToString());
        connection.Open();
        return connection;
    }

    /// <summary>The user's "Show pinned items first" (Settings › Panel), which both states honor; on when unreadable.</summary>
    /// <returns>The setting.</returns>
    private static bool ReadPinnedFirst()
    {
        var settings = BetterClipboard.Core.Settings.SettingsStore.TryReadSnapshot(new AppPaths(AppPaths.DefaultDataDirectory).SettingsPath);
        return settings?.PinnedOnTop ?? true;
    }

    /// <summary>Runs one search over the whole history in both states, as the panel's All tab asks for it, and compares.</summary>
    /// <param name="store">The snapshot's store.</param>
    /// <param name="term">The search.</param>
    /// <param name="rankedAt">The run's clock.</param>
    /// <param name="pinnedFirst">The user's pinned-first setting.</param>
    /// <returns>The comparison.</returns>
    /// <exception cref="SqliteException">The snapshot cannot be searched.</exception>
    private static Comparison CompareHistory(ClipStore store, string term, DateTimeOffset rankedAt, bool pinnedFirst)
    {
        var alternates = KeyboardLayouts.SearchAlternates(term);
        var classic = Rows(store, new ClipQuery { SearchText = term, PinnedFirst = pinnedFirst }, fuzzy: false);
        var fuzz = Rows(store, Query(term, alternates, rankedAt, pinnedFirst, blend: false), fuzzy: true);
        var blend = Rows(store, Query(term, alternates, rankedAt, pinnedFirst, blend: true), fuzzy: true);
        return Comparison.Of(classic.Count, fuzz, blend, rankedAt, pinnedFirst);
    }

    /// <summary>The panel's FUZZ query for <paramref name="term"/> (the All tab, every row).</summary>
    /// <param name="term">The search.</param>
    /// <param name="alternates">The search as typed in this PC's other keyboard layouts (as the panel reads them).</param>
    /// <param name="rankedAt">The run's clock.</param>
    /// <param name="pinnedFirst">The user's pinned-first setting.</param>
    /// <param name="blend">FUZZ's ↑.</param>
    /// <returns>The query.</returns>
    private static ClipQuery Query(string term, IReadOnlyList<string> alternates, DateTimeOffset rankedAt, bool pinnedFirst, bool blend) => new()
    {
        SearchText = term,
        SearchOptions = SearchOptions.Fuzzy | (blend ? SearchOptions.FuzzyBlend : SearchOptions.None),
        SearchAlternates = alternates,
        RankedAt = rankedAt,
        PinnedFirst = pinnedFirst,
    };

    /// <summary>Every row a history query returns, page by page, as content-free rows.</summary>
    /// <param name="store">The snapshot's store.</param>
    /// <param name="query">The query (its page is replaced).</param>
    /// <param name="fuzzy">Whether the rows carry a FUZZ quality (classic rows count only).</param>
    /// <returns>The rows in the store's order.</returns>
    /// <exception cref="SqliteException">The snapshot cannot be searched.</exception>
    private static List<Row> Rows(ClipStore store, ClipQuery query, bool fuzzy)
    {
        var rows = new List<Row>();
        for (int offset = 0; rows.Count < MaxRows; offset += PageSize)
        {
            var page = store.Query(query with { Offset = offset, Limit = PageSize });
            rows.AddRange(page.Select(e => new Row(e.Id, fuzzy ? e.SearchQuality ?? double.NaN : 1, e.IsPinned, e.LastUsedUtc)));
            if (page.Count < PageSize)
            {
                break;
            }
        }

        return rows;
    }

    /// <summary>Runs one search over an agent's prompt archive in both states (one row per text, as its tab lists them).</summary>
    /// <param name="store">The snapshot's store.</param>
    /// <param name="agent">Claude Code or Codex.</param>
    /// <param name="term">The search.</param>
    /// <param name="rankedAt">The run's clock.</param>
    /// <returns>The comparison (prompts are never pinned).</returns>
    /// <exception cref="SqliteException">The snapshot cannot be searched.</exception>
    private static Comparison ComparePrompts(ClipStore store, PromptAgent agent, string term, DateTimeOffset rankedAt)
    {
        var alternates = KeyboardLayouts.SearchAlternates(term);
        var classic = PromptRows(store, new PromptQuery { Agent = agent, SearchText = term }, fuzzy: false);
        var fuzz = PromptRows(store, PromptQuery(agent, term, alternates, rankedAt, blend: false), fuzzy: true);
        var blend = PromptRows(store, PromptQuery(agent, term, alternates, rankedAt, blend: true), fuzzy: true);
        return Comparison.Of(classic.Count, fuzz, blend, rankedAt, pinnedFirst: false);
    }

    /// <summary>The prompt tab's FUZZ query for <paramref name="term"/>.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="term">The search.</param>
    /// <param name="alternates">The layout readings.</param>
    /// <param name="rankedAt">The run's clock.</param>
    /// <param name="blend">FUZZ's ↑.</param>
    /// <returns>The query.</returns>
    private static PromptQuery PromptQuery(PromptAgent agent, string term, IReadOnlyList<string> alternates, DateTimeOffset rankedAt, bool blend) => new()
    {
        Agent = agent,
        SearchText = term,
        SearchOptions = SearchOptions.Fuzzy | (blend ? SearchOptions.FuzzyBlend : SearchOptions.None),
        SearchAlternates = alternates,
        RankedAt = rankedAt,
    };

    /// <summary>Every row an archive query returns, page by page, as content-free rows.</summary>
    /// <param name="store">The snapshot's store.</param>
    /// <param name="query">The query (its page is replaced).</param>
    /// <param name="fuzzy">Whether the rows carry a FUZZ quality.</param>
    /// <returns>The rows in the store's order.</returns>
    /// <exception cref="SqliteException">The snapshot cannot be searched.</exception>
    private static List<Row> PromptRows(ClipStore store, PromptQuery query, bool fuzzy)
    {
        var rows = new List<Row>();
        for (int offset = 0; rows.Count < MaxRows; offset += PageSize)
        {
            var page = store.QueryPrompts(query with { Offset = offset, Limit = PageSize }, includeText: false, CancellationToken.None);
            rows.AddRange(page.Select(p => new Row(p.Id, fuzzy ? p.SearchQuality ?? double.NaN : 1, false, p.LastSentUtc)));
            if (page.Count < PageSize)
            {
                break;
            }
        }

        return rows;
    }

    /// <summary>
    /// Searches words taken from the history itself (never printed): <paramref name="count"/> random words of 5 to 12
    /// letters, each as it is, with two middle letters swapped, and with a middle letter dropped. Prints only the totals.
    /// </summary>
    /// <param name="store">The snapshot's store.</param>
    /// <param name="copyPath">The snapshot's file (read for its words).</param>
    /// <param name="copyKey">Its key.</param>
    /// <param name="count">How many words.</param>
    /// <param name="seed">The random seed (the same seed, the same words).</param>
    /// <param name="rankedAt">The run's clock.</param>
    /// <param name="pinnedFirst">The user's pinned-first setting.</param>
    /// <exception cref="SqliteException">The snapshot cannot be read or searched.</exception>
    private static void SummarizeDerived(
        ClipStore store, string copyPath, byte[] copyKey, int count, int seed, DateTimeOffset rankedAt, bool pinnedFirst)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        using (var connection = OpenCopy(copyPath, copyKey))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT search_text FROM clips WHERE search_text IS NOT NULL;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                foreach (string word in Words(reader.GetString(0)))
                {
                    words.Add(word);
                }
            }
        }

        var random = new Random(seed);
        var picked = words.OrderBy(w => w, StringComparer.Ordinal).OrderBy(_ => random.Next()).Take(count).ToList();
        var byKind = new Dictionary<string, List<Comparison>>
        {
            ["as it is"] = [],
            ["two letters swapped"] = [],
            ["a letter dropped"] = [],
        };
        foreach (string word in picked)
        {
            int middle = word.Length / 2;
            string swapped = string.Concat(word.AsSpan(0, middle - 1), word[middle].ToString(), word[middle - 1].ToString(), word.AsSpan(middle + 1));
            string dropped = word.Remove(middle, 1);
            byKind["as it is"].Add(CompareHistory(store, word, rankedAt, pinnedFirst));
            if (!string.Equals(swapped, word, StringComparison.Ordinal))
            {
                byKind["two letters swapped"].Add(CompareHistory(store, swapped, rankedAt, pinnedFirst));
            }

            byKind["a letter dropped"].Add(CompareHistory(store, dropped, rankedAt, pinnedFirst));
        }

        Console.WriteLine($"Words taken from the history ({picked.Count:N0} of {words.Count:N0} distinct words of 5-12 letters, seed {seed}; never printed):");
        foreach (var (kind, list) in byKind)
        {
            Console.WriteLine(Comparison.Summary(kind, list));
        }
    }

    /// <summary>The words of a text: runs of 5 to 12 letters, lowercased (invariant).</summary>
    /// <param name="text">A text.</param>
    /// <returns>Its words.</returns>
    private static IEnumerable<string> Words(string text)
    {
        var current = new StringBuilder();
        foreach (char c in text.Append(' '))
        {
            if (char.IsLetter(c))
            {
                current.Append(char.ToLowerInvariant(c));
                continue;
            }

            if (current.Length is >= 5 and <= 12)
            {
                yield return current.ToString();
            }

            current.Clear();
        }
    }
}

/// <summary>One result row without its content: its id, FUZZ quality, pin and the time it is ranked by.</summary>
/// <param name="Id">The entry's or prompt's id.</param>
/// <param name="Quality">Its FUZZ quality (NaN when the store gave none).</param>
/// <param name="Pinned">Whether it is pinned.</param>
/// <param name="Time">When it was last used (a prompt: last sent).</param>
internal sealed record Row(long Id, double Quality, bool Pinned, DateTimeOffset Time);

/// <summary>
/// How FUZZ ↑'s order compares with FUZZ's for one search: whether the same rows match, where the orders first part, how
/// much of the first screen and of the whole list differs, and why each swapped pair swapped.
/// </summary>
internal sealed record Comparison
{
    /// <summary>The table's header line (see <see cref="Line"/>).</summary>
    public const string Header =
        "search                    classic  fuzz  same rows  parts t/c/r  1st diff  top10 same  moved  swapped pairs  (pin / part / within)  sorted";

    /// <summary>Rows the classic search (FUZZ off) finds.</summary>
    public int Classic { get; init; }

    /// <summary>Rows FUZZ finds.</summary>
    public int Count { get; init; }

    /// <summary>Whether FUZZ and FUZZ ↑ return exactly the same rows.</summary>
    public bool SameRows { get; init; }

    /// <summary>FUZZ's rows by part: found as typed, close spellings, the rest (sounds alike, another layout).</summary>
    public (int Typed, int Close, int Other) Parts { get; init; }

    /// <summary>The first 1-based rank where the two orders differ, or 0 when they are the same.</summary>
    public int FirstDifference { get; init; }

    /// <summary>Whether the first screen (<see cref="FuzzBlendProbe.FirstScreen"/> rows) is the same in both orders.</summary>
    public bool FirstScreenSame { get; init; }

    /// <summary>Rows whose rank differs between the two orders.</summary>
    public int Moved { get; init; }

    /// <summary>Pairs the two orders put the other way round.</summary>
    public long Swapped { get; init; }

    /// <summary>Of <see cref="Swapped"/>: pairs where exactly one row is pinned (↑ lifts every pin above every unpinned row).</summary>
    public long SwappedByPin { get; init; }

    /// <summary>Of <see cref="Swapped"/>: pairs of different parts (↑ lets a recent close match pass an old exact one).</summary>
    public long SwappedAcrossParts { get; init; }

    /// <summary>Of <see cref="Swapped"/>: pairs of one part (↑ weighs quality within it, FUZZ only recency).</summary>
    public long SwappedWithinPart { get; init; }

    /// <summary>Whether each list is sorted by its own ranking's key (the store sorted as <see cref="SearchRanking"/> says).</summary>
    public bool Sorted { get; init; }

    /// <summary>Compares the two orders of one search.</summary>
    /// <param name="classic">Rows the classic search found.</param>
    /// <param name="fuzz">FUZZ's rows, in its order.</param>
    /// <param name="blend">FUZZ ↑'s rows, in its order.</param>
    /// <param name="rankedAt">The run's clock.</param>
    /// <param name="pinnedFirst">The pinned-first setting both orders used.</param>
    /// <returns>The comparison.</returns>
    public static Comparison Of(int classic, IReadOnlyList<Row> fuzz, IReadOnlyList<Row> blend, DateTimeOffset rankedAt, bool pinnedFirst)
    {
        var fuzzRank = new SearchRanking(blend: false, pinnedFirst, rankedAt);
        var blendRank = new SearchRanking(blend: true, pinnedFirst, rankedAt);
        bool sameRows = fuzz.Count == blend.Count && fuzz.Select(r => r.Id).ToHashSet().SetEquals(blend.Select(r => r.Id));

        int first = 0;
        for (int i = 0; i < Math.Min(fuzz.Count, blend.Count); i++)
        {
            if (fuzz[i].Id != blend[i].Id)
            {
                first = i + 1;
                break;
            }
        }

        if (first == 0 && fuzz.Count != blend.Count)
        {
            first = Math.Min(fuzz.Count, blend.Count) + 1;
        }

        var blendIndex = new Dictionary<long, int>(blend.Count);
        for (int i = 0; i < blend.Count; i++)
        {
            blendIndex[blend[i].Id] = i;
        }

        int moved = 0;
        for (int i = 0; i < fuzz.Count; i++)
        {
            if (!blendIndex.TryGetValue(fuzz[i].Id, out int j) || j != i)
            {
                moved++;
            }
        }

        // Every pair FUZZ orders one way and ↑ the other, and why: a pin on one side only, two parts, or one part.
        long swapped = 0, byPin = 0, acrossParts = 0, withinPart = 0;
        var common = fuzz.Where(r => blendIndex.ContainsKey(r.Id)).ToList();
        for (int a = 0; a < common.Count; a++)
        {
            int ja = blendIndex[common[a].Id];
            for (int b = a + 1; b < common.Count; b++)
            {
                if (blendIndex[common[b].Id] > ja)
                {
                    continue;
                }

                swapped++;
                if (pinnedFirst && common[a].Pinned != common[b].Pinned)
                {
                    byPin++;
                }
                else if (SearchRanking.PartOf(common[a].Quality) != SearchRanking.PartOf(common[b].Quality))
                {
                    acrossParts++;
                }
                else
                {
                    withinPart++;
                }
            }
        }

        return new Comparison
        {
            Classic = classic,
            Count = fuzz.Count,
            SameRows = sameRows,
            Parts = (
                fuzz.Count(r => SearchRanking.PartOf(r.Quality) == 2),
                fuzz.Count(r => SearchRanking.PartOf(r.Quality) == 1),
                fuzz.Count(r => SearchRanking.PartOf(r.Quality) == 0)),
            FirstDifference = first,
            FirstScreenSame = fuzz.Take(FuzzBlendProbe.FirstScreen).Select(r => r.Id)
                .SequenceEqual(blend.Take(FuzzBlendProbe.FirstScreen).Select(r => r.Id)),
            Moved = moved,
            Swapped = swapped,
            SwappedByPin = byPin,
            SwappedAcrossParts = acrossParts,
            SwappedWithinPart = withinPart,
            Sorted = IsSorted(fuzz, fuzzRank) && IsSorted(blend, blendRank),
        };
    }

    /// <summary>Whether rows are in non-increasing order of their ranking's key (ties left as the store broke them).</summary>
    /// <param name="rows">The rows, in the store's order.</param>
    /// <param name="ranking">The ranking the store was asked for.</param>
    /// <returns>Whether the store sorted them by that key.</returns>
    private static bool IsSorted(IReadOnlyList<Row> rows, SearchRanking ranking)
    {
        for (int i = 1; i < rows.Count; i++)
        {
            if (ranking.Key(rows[i].Quality, rows[i].Pinned, rows[i].Time) > ranking.Key(rows[i - 1].Quality, rows[i - 1].Pinned, rows[i - 1].Time))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>One table line for a search (see <see cref="Header"/>).</summary>
    /// <param name="search">What to call the search (the probe's own term, never a word from the history).</param>
    /// <returns>The line.</returns>
    public string Line(string search) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{search,-25} {Classic,7} {Count,5}  {(SameRows ? "yes" : "NO"),9}  {Parts.Typed,4}/{Parts.Close}/{Parts.Other,-4} {(FirstDifference == 0 ? "-" : FirstDifference.ToString(CultureInfo.InvariantCulture)),8}  {(FirstScreenSame ? "yes" : "no"),10}  {Moved,5}  {Swapped,13}  ({SwappedByPin} / {SwappedAcrossParts} / {SwappedWithinPart}){"",3}{(Sorted ? "yes" : "NO")}");

    /// <summary>Totals over many searches of one kind (the history's own words, never printed).</summary>
    /// <param name="kind">What kind of search (as it is, a typo, …).</param>
    /// <param name="list">The searches' comparisons.</param>
    /// <returns>The summary line.</returns>
    public static string Summary(string kind, IReadOnlyList<Comparison> list)
    {
        int n = list.Count;
        int found = list.Count(c => c.Count > 0);
        int sameRows = list.Count(c => c.SameRows);
        int sameOrder = list.Count(c => c.FirstDifference == 0);
        int sameScreen = list.Count(c => c.FirstScreenSame);
        int mixed = list.Count(c => (c.Parts.Typed > 0 ? 1 : 0) + (c.Parts.Close > 0 ? 1 : 0) + (c.Parts.Other > 0 ? 1 : 0) > 1);
        int sorted = list.Count(c => c.Sorted);
        long swapped = list.Sum(c => c.Swapped);
        return string.Create(CultureInfo.InvariantCulture,
            $"  {kind,-20} {n,3} searches, {found} found something; same rows {sameRows}/{n}; same order {sameOrder}/{n}; same first screen {sameScreen}/{n}; " +
            $"more than one part {mixed}/{n}; swapped pairs {swapped:N0} (pin {list.Sum(c => c.SwappedByPin):N0} / part {list.Sum(c => c.SwappedAcrossParts):N0} / within {list.Sum(c => c.SwappedWithinPart):N0}); sorted by key {sorted}/{n}");
    }
}
