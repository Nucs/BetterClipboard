using Microsoft.Data.Sqlite;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// A real history that cannot store, as on a full drive, for as long as this exists: every change of the tables it is given
/// fails with a <see cref="SqliteException"/>. A connection beside the store's sees to it, so the store and everything above
/// it are the app's own, and a test can say exactly what fails (the text, the mark that an import is over).
/// </summary>
/// <remarks>
/// Not <c>PRAGMA max_page_count</c>, which Core's own tests use: what still fits on a page that is there would be stored, and
/// which write is the first to fail would depend on the history.
/// </remarks>
internal sealed class HistoryRefusal : IDisposable
{
    private static readonly string[] Verbs = ["INSERT", "UPDATE", "DELETE"];

    private readonly string connectionString;
    private readonly string[] tables;
    private readonly string[] verbs;

    /// <summary>From now on nothing in these tables can be changed.</summary>
    /// <param name="databasePath">The history's file (not encrypted, as in tests).</param>
    /// <param name="tables">The tables.</param>
    public HistoryRefusal(string databasePath, params string[] tables)
        : this(databasePath, tables, Verbs, string.Empty)
    {
    }

    /// <summary>Creates the triggers.</summary>
    /// <param name="databasePath">The history's file.</param>
    /// <param name="tables">The tables.</param>
    /// <param name="verbs">The kinds of change that fail.</param>
    /// <param name="when">The condition, with its keyword; empty for every row.</param>
    private HistoryRefusal(string databasePath, string[] tables, string[] verbs, string when)
    {
        // Not pooled: a pooled connection would keep the file open after the test.
        connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        this.tables = tables;
        this.verbs = verbs;
        Run((table, verb) => $"CREATE TRIGGER bc_test_no_{verb}_{table} BEFORE {verb} ON {table} {when} BEGIN SELECT RAISE(ABORT, 'BC-TEST: no room'); END;");
    }

    /// <summary>From now on some rows cannot be written, as if there were something about them that nobody thought of.</summary>
    /// <param name="databasePath">The history's file.</param>
    /// <param name="table">The table.</param>
    /// <param name="condition">Which rows, in SQL (<c>new.text LIKE …</c>).</param>
    /// <returns>The refusal; its end is their end.</returns>
    public static HistoryRefusal OfSome(string databasePath, string table, string condition) =>
        new(databasePath, [table], ["INSERT", "UPDATE"], $"WHEN {condition}");

    /// <summary>From now on it stores again.</summary>
    public void Dispose() => Run((table, verb) => $"DROP TRIGGER bc_test_no_{verb}_{table};");

    /// <summary>Runs a statement for every table and every kind of change, all in one step.</summary>
    /// <param name="statement">Words the statement.</param>
    private void Run(Func<string, string, string> statement)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "BEGIN IMMEDIATE; " + string.Concat(tables.SelectMany(table => verbs.Select(verb => statement(table, verb)))) + " COMMIT;";
        command.ExecuteNonQuery();
    }
}
