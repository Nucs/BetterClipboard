using BetterClipboard.Core.Startup;
using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Storage;

/// <summary>What a failure of the history means for whoever met it: what to do next, not what went wrong in detail.</summary>
public enum HistoryFailureKind
{
    /// <summary>Anything else (a newer version's file, a bug): trying again or repairing does not help.</summary>
    Other,

    /// <summary>
    /// A file of the history cannot be used right now: another program holds it, or the drive did not answer. Nothing is
    /// lost; try again later (CLAUDE.md §2.88).
    /// </summary>
    Held,

    /// <summary>Part of the database file is not what was written there: repair it (<see cref="ClipStore.Repair"/>, CLAUDE.md §2.89).</summary>
    Damaged,

    /// <summary>The drive is full: nothing can be stored until there is room again, and what is stored is fine.</summary>
    DriveFull,
}

/// <summary>
/// Sorts the failures of the history database and its files into the few kinds the app acts on differently
/// (<see cref="HistoryFailureKind"/>). Pure.
/// </summary>
/// <remarks>
/// Until 2026-12-22 only one of SQLite's codes was told apart (26, "not a database"). Every other one ended the start without
/// a word, or cost the copy that met it.
/// </remarks>
public static class HistoryFailure
{
    /// <summary><c>SQLITE_PERM</c>: the file may not be opened the way it is needed.</summary>
    private const int NoPermission = 3;

    /// <summary><c>SQLITE_BUSY</c>: another connection holds a lock beyond the timeout.</summary>
    private const int Busy = 5;

    /// <summary><c>SQLITE_LOCKED</c>: a lock inside this process.</summary>
    private const int Locked = 6;

    /// <summary><c>SQLITE_READONLY</c>: the file could only be opened for reading, because another program had it open for writing alone.</summary>
    private const int ReadOnly = 8;

    /// <summary><c>SQLITE_IOERR</c>: the operating system failed a read or a write.</summary>
    internal const int InputOutput = 10;

    /// <summary><c>SQLITE_CORRUPT</c>: a page does not pass its checksum, or its content makes no sense.</summary>
    internal const int Corrupt = 11;

    /// <summary><c>SQLITE_FULL</c>: no room on the drive.</summary>
    private const int Full = 13;

    /// <summary><c>SQLITE_CANTOPEN</c>: the database or one of its working files could not be opened.</summary>
    private const int CannotOpen = 14;

    /// <summary><c>SQLITE_NOTADB</c>: the first page does not decrypt, which a wrong key and a damaged page look like alike.</summary>
    internal const int NotADatabase = 26;

    /// <summary>Windows' error for a full drive (<c>ERROR_DISK_FULL</c>) as an exception's <see cref="Exception.HResult"/>.</summary>
    internal const int DriveFullResult = unchecked((int)0x80070070);

    /// <summary>Windows' other error for a full drive (<c>ERROR_HANDLE_DISK_FULL</c>).</summary>
    private const int HandleDriveFullResult = unchecked((int)0x80070027);

    /// <summary>
    /// Sorts an exception from opening, reading or writing the history.
    /// </summary>
    /// <param name="exception">What was thrown.</param>
    /// <returns>Its kind.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
    public static HistoryFailureKind KindOf(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception switch
        {
            HistoryDamagedException => HistoryFailureKind.Damaged,
            SqliteException sqlite => sqlite.SqliteErrorCode switch
            {
                Corrupt or NotADatabase => HistoryFailureKind.Damaged,
                NoPermission or Busy or Locked or ReadOnly or InputOutput or CannotOpen => HistoryFailureKind.Held,
                Full => HistoryFailureKind.DriveFull,
                _ => HistoryFailureKind.Other,
            },
            IOException { HResult: DriveFullResult or HandleDriveFullResult } => HistoryFailureKind.DriveFull,
            _ when HeldFile.IsHeldError(exception) => HistoryFailureKind.Held,
            _ => HistoryFailureKind.Other,
        };
    }
}

/// <summary>
/// Part of the history database is damaged. Unlike <see cref="HistoryUnreadableException"/>, the key fits and most of the
/// history can still be read: <see cref="Store"/> is ready for <see cref="ClipStore.Repair"/>, after which it opens again.
/// </summary>
public sealed class HistoryDamagedException : Exception
{
    /// <summary>
    /// Creates the exception.
    /// </summary>
    /// <param name="store">The store over the damaged file, not initialized.</param>
    /// <param name="innerException">SQLite's failure.</param>
    public HistoryDamagedException(ClipStore store, Exception innerException)
        : base("Part of the history database is damaged.", innerException)
    {
        Store = store;
    }

    /// <summary>The store over the damaged file, to repair.</summary>
    public ClipStore Store { get; }
}

/// <summary>
/// There is no room on the drive for the repaired copy of the history. Nothing was changed, and the repair can run as soon as
/// there is.
/// </summary>
public sealed class HistoryRepairNeedsRoomException : IOException
{
    /// <summary>
    /// Creates the exception.
    /// </summary>
    /// <param name="neededBytes">Free room the repair needs, in bytes.</param>
    /// <param name="freeBytes">Free room there is, in bytes.</param>
    public HistoryRepairNeedsRoomException(long neededBytes, long freeBytes)
        : base($"Repairing the history needs {neededBytes:N0} bytes of free space; {freeBytes:N0} are free.")
    {
        NeededBytes = neededBytes;
        FreeBytes = freeBytes;

        // Windows' own result for a full drive, so that whoever sorts failures by it (HistoryFailure) sees what this is.
        HResult = HistoryFailure.DriveFullResult;
    }

    /// <summary>Free room the repair needs, in bytes (for the message to the user).</summary>
    public long NeededBytes { get; }

    /// <summary>Free room there was, in bytes.</summary>
    public long FreeBytes { get; }
}
