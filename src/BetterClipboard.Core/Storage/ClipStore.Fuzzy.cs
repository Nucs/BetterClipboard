using System.Runtime.ExceptionServices;
using System.Text;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Search;
using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Storage;

/// <summary>
/// The store's part for the search box's FUZZ toggle (CLAUDE.md §2.78): the history's FUZZ query, the remembered qualities of
/// the search being paged, and the three SQL functions a FUZZ query registers on its connection (the prompt archive's FUZZ
/// query uses them too, in ClipStore.Prompts.cs).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a full scan.</b> FUZZ forgives spelling, so the trigram index cannot narrow its candidates: every entry the other
/// conditions leave (filter, time, groups, hidden rows) is matched, by <see cref="FuzzyMatchFunction"/> as the last
/// predicate, and the page is sorted by <see cref="FuzzyRankFunction"/> (<see cref="SearchRanking.Key"/>). SQLite still
/// pages and keeps only the matching rows' small columns.
/// </para>
/// <para>
/// <b>The memo.</b> A list pages its search (60 cards at a time), and every page sorts the whole slice again. The qualities
/// of the search's last query are kept (<see cref="FuzzyMemo"/>, one for the history, one for the prompt archive), so the
/// pages after the first only read the rows: a row is matched again only when its content or title changed. A new search
/// (another text, word toggle or set of alternates) starts a new memo; FUZZ's order (its ↑) changes no quality and keeps it.
/// </para>
/// <para>
/// <b>The memo is asked first.</b> The predicate is <c>coalesce(bc_known(…), bc_fuzzy(…))</c>: SQLite evaluates
/// <c>coalesce</c> lazily (its code jumps past the later arguments once one is not NULL), so a remembered row never has its
/// text read, nor turned into a .NET string for the function (<see cref="FuzzyKnownFunction"/>). Measured on 10,000 synthetic
/// entries (CLAUDE.md §2.78): a remembered page took about as long as a first one before; the text's string was most of it.
/// </para>
/// <para>
/// <b>Order of evaluation.</b> The rank function reads the quality the match function just remembered for the same row:
/// SQLite tests a row's <c>WHERE</c> before it computes the row's sort key (and, in a <c>GROUP BY</c>, every row of a group
/// before the group's output), so the quality is there. A row the memo does not know ranks as quality 0, last.
/// </para>
/// </remarks>
public sealed partial class ClipStore
{
    /// <summary>
    /// The per-query SQL function that gives a row's FUZZ quality (0 = no match) and remembers it: over an entry's id, content
    /// hash, search text and title, or over an archived prompt's text hash and search text.
    /// </summary>
    private const string FuzzyMatchFunction = "bc_fuzzy";

    /// <summary>
    /// The per-query SQL function that gives a row's sort key from its remembered quality (<see cref="SearchRanking.Key"/>):
    /// over an entry's id, pin and last use, or a prompt's text hash and send time.
    /// </summary>
    private const string FuzzyRankFunction = "bc_rank";

    /// <summary>
    /// The per-query SQL function that gives a row's remembered quality without its text (<see cref="FuzzyMemo.Known"/>), or
    /// NULL when the row was not matched by this search yet (or changed since): over an entry's id, content hash and title,
    /// or an archived prompt's text hash. Asked before <see cref="FuzzyMatchFunction"/> (see the class remarks).
    /// </summary>
    private const string FuzzyKnownFunction = "bc_known";

    /// <summary>The qualities of the history search being paged (see the class remarks), or <see langword="null"/>.</summary>
    private FuzzyMemo? historyMemo;

    /// <summary>The qualities of the prompt-archive search being paged, or <see langword="null"/>.</summary>
    private FuzzyMemo? promptMemo;

    /// <summary>
    /// What identifies a FUZZ search for its memo: the text, the one toggle besides FUZZ that changes a quality (whole word),
    /// and the alternates — not FUZZ's order, which only sorts.
    /// </summary>
    /// <param name="search">The search text.</param>
    /// <param name="options">The toggles.</param>
    /// <param name="alternates">The wrong-layout alternates, or <see langword="null"/>.</param>
    /// <returns>The key.</returns>
    internal static string FuzzySearchKey(string? search, SearchOptions options, IReadOnlyList<string>? alternates) =>
        $"{(options.HasFlag(SearchOptions.WholeWord) ? 'W' : '-')}{search}\u0001{string.Join('\u0001', alternates ?? [])}";

    /// <summary>
    /// The FUZZ path of <see cref="Query(ClipQuery, CancellationToken)"/>: every entry of the query's slice matched (with the
    /// remembered qualities of the same search), the page ordered by <see cref="SearchRanking"/> unless the query asks for the
    /// largest first, each entry carrying its quality (<see cref="ClipEntry.SearchQuality"/>).
    /// </summary>
    /// <remarks>
    /// With <see cref="ClipQuery.TitleMatchesOnly"/> and a title of the slice that FUZZ matches, only the cards whose titles
    /// match are listed, ranked by how well their titles matched: the titled cards' ids drive the query, no text is read, and
    /// the qualities go into a memo of this query's own (a few titled rows need none), so the history's memo of the search
    /// stays for the tabs that list texts.
    /// </remarks>
    /// <param name="query">The query (its search, toggles, slice, order and page).</param>
    /// <param name="matcher">The query's FUZZ matcher (<see cref="SearchMatcher.IsFuzzy"/>).</param>
    /// <param name="cancellationToken">Stops the scan, or the look at the titles, at the next entry it would match.</param>
    /// <returns>The page.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled during the scan.</exception>
    /// <exception cref="SqliteException">The read failed.</exception>
    private IReadOnlyList<ClipEntry> QueryFuzzy(ClipQuery query, SearchMatcher matcher, CancellationToken cancellationToken)
    {
        var ranking = new SearchRanking(
            query.SearchOptions.HasFlag(SearchOptions.FuzzyBlend),
            query.PinnedFirst,
            query.RankedAt ?? DateTimeOffset.UtcNow);
        var key = FuzzySearchKey(query.SearchText, query.SearchOptions, query.SearchAlternates);
        using var connection = Open();
        using var command = connection.CreateCommand();
        var predicates = new List<string>();

        // The panel's rule (ClipQuery.TitleMatchesOnly): asked first, with the title function the probe needs (FUZZ's IsMatch
        // is a quality above 0). SQLite would carry only an exception's message back: the function keeps the exception.
        Exception? matchFailure = null;
        connection.CreateFunction<string?, bool>(TitleMatchFunction, title =>
        {
            try
            {
                return matcher.IsMatch(title, cancellationToken);
            }
            catch (OperationCanceledException ex)
            {
                matchFailure = ex;
                throw;
            }
        });

        bool titlesOnly = false;
        try
        {
            titlesOnly = query.TitleMatchesOnly && AnyTitleMatches(connection, query);
        }
        catch (SqliteException) when (matchFailure is not null)
        {
            ExceptionDispatchInfo.Throw(matchFailure);
        }

        // The titled cards' ids drive a titles-only query (the partial index); otherwise the slice is scanned.
        if (titlesOnly)
        {
            predicates.Add(TitledSet);
        }

        AddSliceConditions(command, query, predicates);

        // A titles-only query ranks its few titled rows with a memo of its own: the history's memo of this search keeps the
        // qualities of text and title together, which a tab without a matching title pages through.
        var memo = titlesOnly ? new FuzzyMemo(key) : HistoryMemoFor(key);
        connection.CreateFunction<long, string, string, string, double>(FuzzyMatchFunction, (id, hash, text, title) =>
        {
            try
            {
                // Checked on every row, also a remembered one: a superseded search stops at the next row either way.
                cancellationToken.ThrowIfCancellationRequested();

                // The text or the title (CLAUDE.md §2.73), whichever matched better: every word in one of them. A titles-only
                // query weighs the title alone (its text is not even read: the SQL hands an empty one).
                return memo.Get(id, FuzzyMemo.StampOf(hash, title), () => titlesOnly
                    ? matcher.Quality(title, cancellationToken)
                    : Math.Max(matcher.Quality(text, cancellationToken), matcher.Quality(title, cancellationToken)));
            }
            catch (OperationCanceledException ex)
            {
                // SQLite carries only the message back (as a generic error 1): keep the exception itself.
                matchFailure = ex;
                throw;
            }
        });
        connection.CreateFunction<long, string, string, double?>(FuzzyKnownFunction, (id, hash, title) =>
        {
            try
            {
                // The scan's cancellation point for remembered rows, which never reach the match function.
                cancellationToken.ThrowIfCancellationRequested();
                return memo.Known(id, FuzzyMemo.StampOf(hash, title));
            }
            catch (OperationCanceledException ex)
            {
                matchFailure = ex;
                throw;
            }
        });
        connection.CreateFunction<long, long, long, long>(FuzzyRankFunction, (id, pinned, lastUsed) =>
            ranking.Key(memo.QualityOf(id) ?? 0, pinned != 0, DateTimeOffset.FromUnixTimeMilliseconds(lastUsed)));

        // Last, so every cheaper condition above has narrowed the rows before a text is matched; the memo first, so a row an
        // earlier page matched is not read again (the class remarks). A title is never NULL to the functions (an empty title
        // matches nothing), and both see the same one, so their stamps agree. A titles-only query's memo is new: nothing to
        // ask first, and no text to read.
        predicates.Add(titlesOnly
            ? $"{FuzzyMatchFunction}(c.id, c.content_hash, '', coalesce(c.title, '')) > 0"
            : $"coalesce({FuzzyKnownFunction}(c.id, c.content_hash, coalesce(c.title, '')), "
              + $"{FuzzyMatchFunction}(c.id, c.content_hash, c.search_text, coalesce(c.title, ''))) > 0");

        var sql = new StringBuilder($"SELECT {EntryColumns} FROM clips c WHERE ").AppendJoin(" AND ", predicates);
        sql.Append(
            query.LargestFirst
                ? " ORDER BY c.size_bytes DESC, c.last_used_utc DESC, c.id DESC"
                : $" ORDER BY {FuzzyRankFunction}(c.id, c.is_pinned, c.last_used_utc) DESC, c.last_used_utc DESC, c.id DESC");
        sql.Append(" LIMIT $limit OFFSET $offset;");
        command.Parameters.AddWithValue("$limit", Math.Clamp(query.Limit, 1, 1000));
        command.Parameters.AddWithValue("$offset", Math.Max(0, query.Offset));
        command.CommandText = sql.ToString();

        var result = new List<ClipEntry>();
        try
        {
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                result.Add(ReadEntry(reader, memo.QualityOf(reader.GetInt64(0)), titlesOnly));
            }
        }
        catch (SqliteException) when (matchFailure is not null)
        {
            ExceptionDispatchInfo.Throw(matchFailure);
        }

        return result;
    }

    /// <summary>
    /// Registers FUZZ's three functions for an archive query on its connection: <see cref="FuzzyKnownFunction"/> over
    /// <c>(text_hash)</c>, <see cref="FuzzyMatchFunction"/> over <c>(text_hash, search_text)</c> and
    /// <see cref="FuzzyRankFunction"/> over <c>(text_hash, send time)</c>; the predicate is <see cref="PromptFuzzyPredicate"/>.
    /// </summary>
    /// <param name="connection">The query's connection (the functions go with it when it returns to the pool).</param>
    /// <param name="matcher">The FUZZ matcher.</param>
    /// <param name="ranking">The order.</param>
    /// <param name="memo">The archive's memo of this search.</param>
    /// <param name="cancellationToken">Stops the scan at the next prompt it would match.</param>
    /// <param name="onFailure">Receives a cancellation before it is thrown into SQLite, which would carry only its message.</param>
    private static void RegisterPromptFuzzyFunctions(
        SqliteConnection connection,
        SearchMatcher matcher,
        SearchRanking ranking,
        FuzzyMemo memo,
        CancellationToken cancellationToken,
        Action<Exception> onFailure)
    {
        connection.CreateFunction<string, double?>(FuzzyKnownFunction, hash =>
        {
            try
            {
                // The cancellation point for remembered prompts (every send of a text after its first, every later page).
                cancellationToken.ThrowIfCancellationRequested();
                return memo.Known(FuzzyMemo.KeyOf(hash), 0);
            }
            catch (OperationCanceledException ex)
            {
                onFailure(ex);
                throw;
            }
        });
        connection.CreateFunction<string, string, double>(FuzzyMatchFunction, (hash, text) =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                // A text hash names one text for good: the hash is the stamp, and every send of a text is matched once.
                return memo.Get(FuzzyMemo.KeyOf(hash), 0, () => matcher.Quality(text, cancellationToken));
            }
            catch (OperationCanceledException ex)
            {
                onFailure(ex);
                throw;
            }
        });

        // An archived prompt is never pinned: a kept one is a history entry, which the prompt tabs merge in by the same key.
        connection.CreateFunction<string, long, long>(FuzzyRankFunction, (hash, sent) =>
            ranking.Key(memo.QualityOf(FuzzyMemo.KeyOf(hash)) ?? 0, pinned: false, DateTimeOffset.FromUnixTimeMilliseconds(sent)));
    }

    /// <summary>
    /// The archive query's FUZZ predicate over <c>prompts p</c>: the memo first, the text only for a prompt not matched yet
    /// (the class remarks).
    /// </summary>
    private static string PromptFuzzyPredicate =>
        $"coalesce({FuzzyKnownFunction}(p.text_hash), {FuzzyMatchFunction}(p.text_hash, p.search_text)) > 0";

    /// <summary>
    /// The history's memo for a search: the current one when it belongs to the search, else a new one (which replaces it).
    /// </summary>
    /// <param name="key">The search's key (<see cref="FuzzySearchKey"/>).</param>
    /// <returns>The memo to use for this query.</returns>
    private FuzzyMemo HistoryMemoFor(string key)
    {
        var memo = Volatile.Read(ref historyMemo);
        if (memo is null || !string.Equals(memo.Search, key, StringComparison.Ordinal))
        {
            memo = new FuzzyMemo(key);
            Volatile.Write(ref historyMemo, memo);
        }

        return memo;
    }

    /// <summary>
    /// The prompt archive's memo for a search: the current one when it belongs to the search, else a new one.
    /// </summary>
    /// <param name="key">The search's key (<see cref="FuzzySearchKey"/>).</param>
    /// <returns>The memo to use for this query.</returns>
    private FuzzyMemo PromptMemoFor(string key)
    {
        var memo = Volatile.Read(ref promptMemo);
        if (memo is null || !string.Equals(memo.Search, key, StringComparison.Ordinal))
        {
            memo = new FuzzyMemo(key);
            Volatile.Write(ref promptMemo, memo);
        }

        return memo;
    }
}
