using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Storage;

/// <summary>What limits would delete if they applied now (<see cref="ClipStore.PreviewPrune"/>).</summary>
/// <param name="Items">Entries that would go.</param>
/// <param name="Bytes">Their payload together.</param>
public sealed record RetentionPreview(long Items, long Bytes);

/// <summary>Counting what a prune would delete, for Settings (CLAUDE.md §2.60).</summary>
public sealed partial class ClipStore
{
    /// <summary>
    /// Counts what <see cref="PruneAndMeasure"/> would delete under <paramref name="policy"/>, and deletes nothing: Settings
    /// says it before a changed limit applies.
    /// </summary>
    /// <remarks>
    /// The three limits all delete from the old end, so what stays is a stretch from the newest entry on: the first entry one
    /// of them reaches ends it. Reads every unprotected row once, so call it on the pool.
    /// </remarks>
    /// <param name="policy">The limits to try.</param>
    /// <param name="now">Clock for the age limit.</param>
    /// <returns>What would go.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="policy"/> is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">The read failed.</exception>
    public RetentionPreview PreviewPrune(RetentionPolicy policy, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(policy);
        long? cutoff = policy.MaxAge is { } maxAge && maxAge > TimeSpan.Zero ? (now - maxAge).ToUnixTimeMilliseconds() : null;
        long keptItems = 0;
        long keptBytes = 0;
        long items = 0;
        long bytes = 0;
        using var connection = Open();

        // The order both deletions by number and by size follow, newest first.
        using var command = Command(connection, $"SELECT {RetentionKey} AS k, size_bytes FROM clips WHERE {Unprotected} ORDER BY k DESC, id DESC;");
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            long size = reader.GetInt64(1);
            if (items > 0
                || (cutoff is { } oldest && reader.GetInt64(0) < oldest)
                || (policy.MaxItems > 0 && keptItems >= policy.MaxItems)
                || (policy.MaxTotalBytes > 0 && keptBytes + size > policy.MaxTotalBytes))
            {
                items++;
                bytes += size;
            }
            else
            {
                keptItems++;
                keptBytes += size;
            }
        }

        return new RetentionPreview(items, bytes);
    }
}
