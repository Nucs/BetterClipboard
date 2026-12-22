using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Storage;

/// <summary>The store's self-check, used after a history was copied from another edition (CLAUDE.md §2.47).</summary>
public sealed partial class ClipStore
{
    /// <summary>
    /// Has SQLite check the database (<c>PRAGMA quick_check</c>): every page is read and the table and index structures
    /// are verified. Cheaper than <c>integrity_check</c> (it does not compare index contents with their tables), and
    /// enough to catch what a bad copy produces: a truncated file, a page that does not decrypt, a broken tree.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reads the whole database once (about a second per few hundred megabytes), so it runs where a copy must be proven
    /// before its source is deleted, not at every start.
    /// </para>
    /// <para>
    /// <b>On a connection of its own, never a pooled one.</b> SQLite's checks include the full-text index, and FTS5 checks it
    /// against what the connection last knew of it: one that searched once, before another connection wrote, answers
    /// "corruption found" for a sound index (SQLite 3.51 and 3.53, 2026-12-22). A fresh connection knows nothing yet.
    /// </para>
    /// </remarks>
    /// <returns><c>ok</c> for a sound database, otherwise SQLite's first finding.</returns>
    /// <exception cref="SqliteException">The database could not be read at all (then it is not sound either).</exception>
    public string QuickCheck()
    {
        using var connection = Open(pooled: false);
        return Scalar(connection, "PRAGMA quick_check(1);") as string ?? "no answer";
    }
}
