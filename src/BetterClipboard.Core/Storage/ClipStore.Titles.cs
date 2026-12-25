using BetterClipboard.Core.Model;
using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Storage;

/// <summary>
/// The store's part for the titles users give cards (CLAUDE.md §2.73): <c>clips.title</c>, <c>clips.title_place</c>,
/// <c>clips.title_own_place</c> and <c>clips.title_hides_source</c>, and the partial index a search uses to find titled cards.
/// </summary>
/// <remarks>
/// <para>
/// <b>Additive and unversioned</b>, like the groups' column: added at every <see cref="Initialize"/> when missing, so an older
/// build still opens the file, ignores the columns, and keeps a title on a row it bumps (its <c>UPDATE</c>s name the columns
/// they change). <c>NULL</c> text = no title; the others mean nothing without one.
/// </para>
/// <para>
/// <b>Whose place it is</b> (since 2026-12-24): a title without a place follows Settings › Panel › Card titles, one with a place has
/// it of its own. Versions before the choice stored a place with every title, the one Settings offered as a rule, and still do:
/// <c>title_own_place</c> is 1 once it is known that the user meant it, and <see cref="SortTitlePlaces"/> decides about the
/// others. An older version shows a title without a place at the start of the first row.
/// </para>
/// <para>
/// <b>What keeps a title.</b> A live copy of the same content bumps the card and keeps it; an edit saved in place keeps it; an
/// edit saved as a new card gives the copy the original's title, as it gives the pin and the groups; an edit that turned the
/// text into another card's keeps that card's title, or hands it the edited card's when it has none
/// (<c>ClipStore.Edits.cs</c>). Deleting or forgetting the card removes it with the card. Setting a title never moves the card
/// in the list: naming a card is not using it.
/// </para>
/// <para>
/// <b>Search.</b> A search finds a card by its text or by its title (<see cref="TitledIds"/>), each with the search box's
/// toggles: every word in the text, or every word in the title (a card with one word in each is not a match).
/// </para>
/// <para>
/// <b>Titles first, in the panel.</b> With <see cref="ClipQuery.TitleMatchesOnly"/>, which the panel sets and <c>bclip</c>
/// does not, a search whose words are in the title of some card of the slice lists only the cards whose titles match
/// (<see cref="AnyTitleMatches"/> asks first); the cards found by their text come back once no title matches. The owner's
/// choice of 2026-12-07: two letters of a title list the cards with that title, not every text that holds the letters.
/// </para>
/// </remarks>
public sealed partial class ClipStore
{
    /// <summary>
    /// Name of the per-query SQL function that runs the search's matcher on a title (see
    /// <see cref="Query(ClipQuery, CancellationToken)"/>). Prefixed so it can never shadow a SQLite built-in.
    /// </summary>
    private const string TitleMatchFunction = "bc_title_match";

    /// <summary>The title columns and their types, in the order <see cref="EnsureTitleColumns"/> adds them.</summary>
    private static readonly (string Name, string Type)[] TitleColumns =
    [
        ("title", "TEXT"), ("title_place", "INTEGER"), ("title_hides_source", "INTEGER"), ("title_own_place", "INTEGER"),
    ];

    /// <summary>
    /// The SQL subquery of a search's titled cards whose title matches: <see cref="TitleMatchFunction"/> over the titled
    /// cards alone, which the partial index <c>ix_clips_title</c> lists without reading a row. Uncorrelated, so SQLite runs it
    /// once per query.
    /// </summary>
    private static readonly string TitledIds =
        $"SELECT t.id FROM clips t WHERE t.title IS NOT NULL AND {TitleMatchFunction}(t.title)";

    /// <summary>The SQL condition over the outer <c>clips c</c> of a search: the card is one of <see cref="TitledIds"/>.</summary>
    private static readonly string TitledSet = $"c.id IN ({TitledIds})";

    /// <summary>
    /// Whether the search matches the title of some card in the query's slice (its tab, groups, time and hidden rows): what
    /// <see cref="ClipQuery.TitleMatchesOnly"/> asks before its search runs, in the usual search and in FUZZ's.
    /// </summary>
    /// <remarks>
    /// The titled cards' ids come from the partial index (<see cref="TitledSet"/>), each looked up by its row id for the
    /// slice's conditions, and the question stops at the first card that answers: it costs the few titled cards of the
    /// history, however long the history is. The caller registered <see cref="TitleMatchFunction"/> on
    /// <paramref name="connection"/> with the search's matcher, and turns the error SQLite reports for a failing matcher
    /// back into the matcher's own exception.
    /// </remarks>
    /// <param name="connection">The query's connection, with <see cref="TitleMatchFunction"/> registered.</param>
    /// <param name="query">The query, whose slice is asked about.</param>
    /// <returns><see langword="true"/> when at least one card of the slice has a title the search matches.</returns>
    /// <exception cref="SqliteException">The read failed, or the title matcher threw (its exception's message only).</exception>
    private static bool AnyTitleMatches(SqliteConnection connection, ClipQuery query)
    {
        using var probe = connection.CreateCommand();
        var predicates = new List<string> { TitledSet };
        AddSliceConditions(probe, query, predicates);
        probe.CommandText = $"SELECT 1 FROM clips c WHERE {string.Join(" AND ", predicates)} LIMIT 1;";
        return probe.ExecuteScalar() is not null;
    }

    /// <summary>
    /// Gives a card a title, changes it, or takes it away. The card's place in the list (<c>last_used_utc</c>) is not touched.
    /// </summary>
    /// <param name="id">The card.</param>
    /// <param name="title">The title (its text normalized again here, whatever the caller did), or <see langword="null"/> to take the title away.</param>
    /// <returns>The card as it is now; <see langword="null"/> when it is gone (deleted meanwhile).</returns>
    /// <exception cref="SqliteException">The write failed (disk full, lock timeout).</exception>
    public ClipEntry? SetTitle(long id, CardTitle? title)
    {
        // A text that normalizes to nothing is no title: the card's title is taken away rather than stored blank.
        string? text = CardTitles.Normalize(title?.Text);
        using var connection = Open();
        using var command = Command(connection,
            "UPDATE clips SET title = $title, title_place = $place, title_own_place = $own, title_hides_source = $hides WHERE id = $id;");
        command.Parameters.AddWithValue("$title", (object?)text ?? DBNull.Value);
        command.Parameters.AddWithValue("$place", text is not null && title!.Place is { } place ? (int)place : DBNull.Value);
        command.Parameters.AddWithValue("$own", text is not null && title!.Place is not null ? 1 : DBNull.Value);
        command.Parameters.AddWithValue("$hides", text is null ? DBNull.Value : title!.HidesSource ? 1 : 0);
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() > 0 ? GetEntry(connection, id) : null;
    }

    /// <summary>
    /// Decides once for each title of a version before 2026-12-24 whether its place is its own: those versions stored the place
    /// Settings offered with every title, so a title that stands where Settings puts titles follows Settings from here on, and
    /// one that stands elsewhere was put there by hand and stays.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Without it, a user who has titles and moves them below the content in Settings would see none of them move. Nothing a card
    /// shows changes here: a sorted title stands where it stood.
    /// </para>
    /// <para>
    /// For every start, once the settings are read: an older version may have made or changed titles since. It looks only at the
    /// titles nobody decided about, which have an index of their own (<see cref="CountIndexes"/>), so it costs a page when there
    /// are none, however many titles there are. Left to a later start when the drive is full (<see cref="WhenThereIsRoom"/>).
    /// </para>
    /// </remarks>
    /// <param name="place">Where Settings puts titles (<see cref="Settings.AppSettings.CardTitlePlaceValue"/>).</param>
    /// <returns>How many titles were sorted.</returns>
    /// <exception cref="SqliteException">The write failed for another reason than a full drive (a lock, a damaged page).</exception>
    public int SortTitlePlaces(TitlePlace place)
    {
        int sorted = 0;
        WhenThereIsRoom("the places of older titles", () =>
        {
            using var connection = Open();
            using var command = Command(connection,
                """
                UPDATE clips SET
                    title_own_place = CASE WHEN title_place <> $place THEN 1 END,
                    title_place = CASE WHEN title_place <> $place THEN title_place END
                WHERE title_place IS NOT NULL AND title_own_place IS NULL;
                """);
            command.Parameters.AddWithValue("$place", (int)place);
            sorted = command.ExecuteNonQuery();
        });
        return sorted;
    }

    /// <summary>
    /// Adds the nullable title columns of <c>clips</c> and the partial index of titled cards when missing (see the class
    /// remarks). Existing rows start without a title, which is the truth for every row of a store from before.
    /// </summary>
    /// <remarks>
    /// Idempotent. Runs inside the caller's migration transaction; nullable columns without defaults are metadata-only changes,
    /// and the partial index covers only titled rows, so both are instant on any history size.
    /// </remarks>
    /// <param name="connection">Open connection inside the migration transaction.</param>
    /// <exception cref="SqliteException">The schema could not be read or altered (lock timeout, disk full); the migration transaction rolls back.</exception>
    private static void EnsureTitleColumns(SqliteConnection connection)
    {
        foreach (var (name, type) in TitleColumns)
        {
            using (var columns = Command(connection, "SELECT 1 FROM pragma_table_info('clips') WHERE name = $name;"))
            {
                columns.Parameters.AddWithValue("$name", name);
                if (columns.ExecuteScalar() is not null)
                {
                    continue;
                }
            }

            // Names and types come from the fixed list above, never from input: safe to splice.
            Execute(connection, $"ALTER TABLE clips ADD COLUMN {name} {type};");
        }

        // Covering for the search's title subquery (TitledSet): the titles and their row ids, without reading a row, which
        // would mean walking a long text's and a thumbnail's overflow pages to reach columns added after them.
        Execute(connection, "CREATE INDEX IF NOT EXISTS ix_clips_title ON clips (title) WHERE title IS NOT NULL;");
    }

    /// <summary>
    /// Gives a card the title of another, unless it has one of its own: an edit saved as a new card (the copy takes the
    /// original's), and an edit that turned a card's text into another card's (that card takes the edited card's).
    /// </summary>
    /// <param name="connection">Open connection inside the caller's transaction.</param>
    /// <param name="targetId">The card that may take the title.</param>
    /// <param name="sourceId">The card whose title it takes.</param>
    /// <returns>Whether the target took a title.</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    private static bool AdoptTitle(SqliteConnection connection, long targetId, long sourceId)
    {
        using var command = Command(connection,
            """
            UPDATE clips SET
                title = (SELECT s.title FROM clips s WHERE s.id = $source),
                title_place = (SELECT s.title_place FROM clips s WHERE s.id = $source),
                title_own_place = (SELECT s.title_own_place FROM clips s WHERE s.id = $source),
                title_hides_source = (SELECT s.title_hides_source FROM clips s WHERE s.id = $source)
            WHERE id = $target AND title IS NULL
              AND EXISTS (SELECT 1 FROM clips s WHERE s.id = $source AND s.title IS NOT NULL);
            """);
        command.Parameters.AddWithValue("$target", targetId);
        command.Parameters.AddWithValue("$source", sourceId);
        return command.ExecuteNonQuery() > 0;
    }
}
