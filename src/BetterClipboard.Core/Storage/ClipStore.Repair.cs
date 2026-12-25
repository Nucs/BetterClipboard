using System.Diagnostics;
using System.Globalization;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Editions;
using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Storage;

/// <summary>
/// Repairing a damaged history (CLAUDE.md §2.89): everything that can still be read goes into a new database, which takes the
/// damaged one's place in one step, and the damaged one is set aside, never deleted.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> Every page of the file carries a checksum. A power cut on a drive that lies about its writes, a bad sector or a
/// program writing into the file costs a page, and SQLite then fails every statement that touches it. The app used to end
/// at every start then, or run and store nothing. Yet a damaged page usually holds one or two entries of thousands, and most
/// pages hold indexes that can be made again.
/// </para>
/// <para>
/// <b>Atomic.</b> The new database is built beside the old one (<see cref="BuildingSuffix"/>), checked, flushed to the drive,
/// and renamed to say that it is complete (<see cref="RepairedSuffix"/>). Only then are the files exchanged, and an exchange
/// that a crash or a power cut stops is finished by the next start (<see cref="FinishInterruptedRepair"/>). At every moment
/// one complete history exists under a name the next start looks for.
/// </para>
/// <para>
/// <b>Honest.</b> The page checksums stay on, so nothing altered is ever taken for the user's content: what cannot be read is
/// counted as lost, and it still lies in the file set aside.
/// </para>
/// <para>
/// <b>The first page.</b> Every other page can be spared, but not this one: it holds the key's salt and the list of tables, so
/// without it nothing in the file can be decrypted. It is also the page written most often. So a second copy of these 4 KB is
/// kept beside the database (<see cref="KeepFirstPage"/>), encrypted as it is in the file.
/// </para>
/// </remarks>
public sealed partial class ClipStore
{
    /// <summary>What the name of the new database adds while it is being built; worthless after a crash, so it is deleted then.</summary>
    private const string BuildingSuffix = ".repairing";

    /// <summary>What the name of a complete new database adds until it takes the damaged one's place.</summary>
    private const string RepairedSuffix = ".repaired";

    /// <summary>
    /// What the name of a damaged database that was set aside adds before its time. Frozen: Settings looks for it
    /// (<see cref="MachineBoundHistory.FindLeftovers"/>), and users have such files.
    /// </summary>
    internal const string DamagedInfix = ".damaged-";

    /// <summary>What the name of the second copy of the database's first page adds.</summary>
    private const string FirstPageSuffix = ".first-page";

    /// <summary>
    /// What the name of the file adds that keeps the damaged first page while its copy stands in for it
    /// (<see cref="RestoreFirstPage"/>). While this file is there, the database is for reading only.
    /// </summary>
    private const string DamagedFirstPageSuffix = ".first-page.damaged";

    /// <summary>The working files SQLite keeps beside a database; they belong to it and travel with it.</summary>
    private static readonly string[] WorkingFileSuffixes = ["-wal", "-shm", "-journal"];

    /// <summary>
    /// How long the exchange of the files waits for reads of the old one to end (a search over a large history takes seconds).
    /// A statement that starts meanwhile waits for the exchange, so at most this long too.
    /// </summary>
    private static readonly TimeSpan ExchangeTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Room to leave on the drive beyond the new database itself, for SQLite's working files.</summary>
    private const long RepairReserveBytes = 64L * 1024 * 1024;

    /// <summary>
    /// How much later than a complete repaired copy the damaged database may have been written for the copy still to count as
    /// its replacement (<see cref="FinishInterruptedRepair"/>): closing the old database writes its log back, which happens
    /// within the exchange's own time. Anything later means that the app went on with the old one.
    /// </summary>
    private static readonly TimeSpan RepairedCopyMaxAge = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Held while <see cref="Open"/> opens a connection, while the pool is emptied, and while the files are exchanged. Without
    /// it a connection could be opened in the instant in which neither database has the name.
    /// </summary>
    /// <remarks>
    /// It covers a race in the library's pool as well (Microsoft.Data.Sqlite 10.0.12): a connection that is just being handed
    /// out looks abandoned for an instant, and a thread that opens another one or empties the pool right then closes it under
    /// its user. The pool lets only one connection open at a time by itself, so this lock costs nothing.
    /// </remarks>
    private readonly Lock opening = new();

    /// <summary>
    /// Whether an exchange stopped after the damaged database was set aside and before the repaired one had its name, because
    /// another program held a file. <see cref="Open"/> then finishes the exchange first: there is nothing to open until then.
    /// </summary>
    private volatile bool exchangeUnfinished;

    /// <summary>
    /// Finishes what a repair that was cut short left behind: a complete new database takes the damaged one's place, and an
    /// incomplete one is deleted. Call it before anything opens the database.
    /// </summary>
    /// <param name="databasePath">The database file.</param>
    /// <returns><see langword="true"/> when a repaired database was put in place now.</returns>
    /// <exception cref="IOException">A file of the exchange is held by another program; the next call goes on where this one stopped.</exception>
    /// <exception cref="UnauthorizedAccessException">A file may not be renamed; as above.</exception>
    internal static bool FinishInterruptedRepair(string databasePath)
    {
        DeleteDatabase(databasePath + BuildingSuffix);
        string repaired = databasePath + RepairedSuffix;
        if (!File.Exists(repaired))
        {
            TakeFirstPageBack(databasePath);
            return false;
        }

        // A copy that could neither take its place nor be deleted then, while the app went on with the damaged database and
        // stored more in it: it is out of date, and the database shows its damage again soon enough. Once the damaged one was
        // set aside, though, the copy is the history, whatever else is in the place now.
        var completed = File.GetLastWriteTimeUtc(repaired);
        if (!File.Exists(NameAside(databasePath)) &&
            ((string[])[databasePath, databasePath + "-wal"]).Any(path => File.Exists(path) && File.GetLastWriteTimeUtc(path) > completed + RepairedCopyMaxAge))
        {
            AppLog.Warn("A repaired copy of the history is older than the history itself; it is not used.");
            DeleteDatabase(repaired);
            TakeFirstPageBack(databasePath);
            return false;
        }

        ExchangeFiles(databasePath);
        return true;
    }

    /// <summary>
    /// Whether <see cref="Repair"/> can do anything about a database that does not decrypt: the damage is its first page, and
    /// the second copy of that page fits this store's key. A wrong key looks the same from outside and cannot be mended.
    /// </summary>
    /// <returns><see langword="true"/> when the first page can be put back.</returns>
    internal bool CanRestoreFirstPage()
    {
        if (passphrase is null || !File.Exists(DatabasePath + FirstPageSuffix))
        {
            return false;
        }

        try
        {
            return IsFirstPage(File.ReadAllBytes(DatabasePath + FirstPageSuffix));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether some bytes are a sound first page of a history with this store's key. Derives the key once, so it takes a few
    /// dozen milliseconds.
    /// </summary>
    /// <param name="page">The bytes.</param>
    /// <returns><see langword="true"/> when the page decrypts and names a history's schema version.</returns>
    /// <exception cref="IOException">The trial file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder is not writable.</exception>
    private bool IsFirstPage(byte[] page)
    {
        // The page alone, as a database of its own: its header reads only when the key and the salt in it are the right ones.
        // writable_schema makes SQLite accept that the other pages the header speaks of are not there.
        string trial = DatabasePath + FirstPageSuffix + ".trial";
        try
        {
            File.WriteAllBytes(trial, page);
            using var connection = OpenBare(trial, SqliteOpenMode.ReadWrite, passphrase);
            Execute(connection, "PRAGMA writable_schema = ON;");
            return Convert.ToInt32(Scalar(connection, "PRAGMA user_version;")) > 0;
        }
        catch (SqliteException)
        {
            return false;
        }
        finally
        {
            DeleteDatabase(trial);
        }
    }

    /// <summary>
    /// Keeps a second copy of the database's first page up to date (see the class remarks). Cheap: it writes 4 KB, and only
    /// when the page changed. Call it on the thread that writes the history, after a start and from time to time; the
    /// pages the file gained after the last call could not be reached with an older copy.
    /// </summary>
    /// <returns><see langword="true"/> when the copy is the page as it is now; <see langword="false"/> when that has to wait for the next call.</returns>
    public bool KeepFirstPage()
    {
        if (passphrase is null)
        {
            return false;
        }

        try
        {
            int size;
            using (var connection = Open())
            {
                size = Convert.ToInt32(Scalar(connection, "PRAGMA page_size;"));

                // What was written lately is still in the write-ahead log, and the page in the file may be an older one. Passive:
                // it never waits for a reader; when one is in the way, the next call tries again.
                using var checkpoint = Command(connection, "PRAGMA wal_checkpoint(PASSIVE);");
                using var reader = checkpoint.ExecuteReader();
                if (!reader.Read() || reader.GetInt64(0) != 0 || reader.GetInt64(1) != reader.GetInt64(2))
                {
                    return false;
                }
            }

            byte[] page = new byte[size];
            using (var file = new FileStream(DatabasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                file.ReadExactly(page);
            }

            string copy = DatabasePath + FirstPageSuffix;
            if (File.Exists(copy) && File.ReadAllBytes(copy).AsSpan().SequenceEqual(page))
            {
                return true;
            }

            // SQLite keeps the page in memory, so nobody may have noticed yet that it was damaged on the drive. That is the
            // moment this copy exists for: it must never be replaced by the damaged page.
            if (!IsFirstPage(page))
            {
                AppLog.Warn("The history's first page is damaged in its file; its copy is kept as it is.");
                return false;
            }

            AtomicFile.WriteAllBytes(copy, page);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            // A safeguard, not part of the history: whatever is wrong shows where the history itself is used.
            AppLog.Warn($"The copy of the history's first page could not be renewed ({ex.GetType().Name}).");
            return false;
        }
    }

    /// <summary>
    /// Builds a sound database from everything that can still be read of this one, and puts it in this one's place (see the
    /// class remarks). Reads may go on meanwhile; writes must not, so call it on the thread that writes the history, or before
    /// anything else uses the store.
    /// </summary>
    /// <remarks>
    /// Takes as long as writing the whole history again: seconds for most, minutes for one of many gigabytes. It needs as much
    /// free room as the database has now. When it fails, nothing has changed.
    /// </remarks>
    /// <param name="now">Clock for the entries whose time was lost with their row.</param>
    /// <param name="progress">Receives how much is done, from 0 to 1; may be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Stops the repair and leaves everything as it was.</param>
    /// <returns>What was saved, and where the damaged database is now.</returns>
    /// <exception cref="HistoryUnreadableException">Nothing of the history can be read: there is nothing to save.</exception>
    /// <exception cref="HistoryRepairNeedsRoomException">There is not enough room on the drive for the new database.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="IOException">A file could not be written, or the database is still in use after the exchange's time.</exception>
    /// <exception cref="UnauthorizedAccessException">A file may not be written or renamed.</exception>
    /// <exception cref="SqliteException">The new database could not be written.</exception>
    public HistoryRepairResult Repair(DateTimeOffset now, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        string building = DatabasePath + BuildingSuffix;
        string repaired = DatabasePath + RepairedSuffix;
        if (exchangeUnfinished)
        {
            // The last repair's result is the only complete history there is: it must get its place before anything is deleted.
            FinishExchange();
        }

        DeleteDatabase(building);
        DeleteDatabase(repaired);
        EnsureRoomForRepair();
        try
        {
            SalvageCounts saved;
            using (var source = OpenDamaged())
            {
                saved = BuildFrom(source, building, now, progress, cancellationToken);
            }

            FinishBuilding(building, repaired);
            cancellationToken.ThrowIfCancellationRequested();
            string damaged = PutRepairedInPlace(cancellationToken);
            return new HistoryRepairResult(saved.Whole, saved.Reduced, saved.Lost, saved.Prompts, saved.PromptsLost, saved.LostIsMinimum, saved.ListsIncomplete, damaged, watch.Elapsed);
        }
        catch
        {
            DeleteDatabase(building);

            // Past the point of no return the repaired copy is the history, and only its name is missing: it stays.
            if (!exchangeUnfinished)
            {
                // Otherwise the damaged database is still in place and goes on being used, with the first page it had. A copy
                // that stayed would take its place at the next start, without what was stored meanwhile.
                DeleteDatabase(repaired);
                TakeFirstPageBack(DatabasePath);
            }

            throw;
        }
    }

    /// <summary>
    /// Has Windows write the finished database to the drive and gives it the name that says it is complete, trying for a few
    /// seconds: a virus scanner likes to open a new file for a moment, and the work of minutes is in this one.
    /// </summary>
    /// <param name="building">The finished database, closed.</param>
    /// <param name="repaired">Its new name.</param>
    /// <exception cref="IOException">It is still in use, or a part of it is still in its log.</exception>
    /// <exception cref="UnauthorizedAccessException">It may not be renamed.</exception>
    private static void FinishBuilding(string building, string repaired)
    {
        if (new FileInfo(building + "-wal") is { Exists: true, Length: > 0 })
        {
            throw new IOException("The repaired history was not written back completely.");
        }

        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                using (var file = new FileStream(building, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
                {
                    file.Flush(flushToDisk: true);
                }

                File.Move(building, repaired);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && waited.Elapsed < ExchangeTimeout)
            {
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>
    /// Creates the new database and fills it with everything <paramref name="source"/> still gives (<see cref="Salvage"/>),
    /// then proves it: a damaged history must never be replaced by another one that is not sound.
    /// </summary>
    /// <param name="source">The damaged database.</param>
    /// <param name="building">Path of the new database; nothing exists there.</param>
    /// <param name="now">Clock for entries whose time was lost.</param>
    /// <param name="progress">Receives how much is done, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What was saved.</returns>
    /// <exception cref="HistoryUnreadableException">The damaged database gives nothing at all.</exception>
    /// <exception cref="InvalidOperationException">The new database did not pass its check.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="SqliteException">The new database could not be written.</exception>
    private SalvageCounts BuildFrom(SqliteConnection source, string building, DateTimeOffset now, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        // An ordinary store of its own, so the new database is what this version creates for a new user, in every detail.
        var fresh = new ClipStore(building, passphrase is null ? null : Convert.FromHexString(passphrase));
        fresh.InitializeSchema();
        fresh.CloseIdleConnections();

        using var target = OpenBare(building, SqliteOpenMode.ReadWrite, passphrase);

        // No journal and no waiting for the drive: a build that is cut short is thrown away as a whole, and the finished file
        // is flushed at its end. Foreign keys come last too, once every table is there.
        Execute(target, "PRAGMA journal_mode = OFF; PRAGMA synchronous = OFF; PRAGMA foreign_keys = OFF; PRAGMA temp_store = MEMORY; PRAGMA cache_size = -65536;");
        SalvageCounts saved;
        using (var transaction = target.BeginTransaction())
        {
            saved = new Salvage(source, target, now, progress, cancellationToken).Run();
            transaction.Commit();
        }

        string check = Scalar(target, "PRAGMA integrity_check(1);") as string ?? "no answer";
        if (check != "ok" || Scalar(target, "PRAGMA foreign_key_check;") is not null)
        {
            throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, RepairNotSound, check));
        }

        Execute(target, "PRAGMA journal_mode = WAL;");
        return saved;
    }

    /// <summary>
    /// Opens the damaged database for reading only, so that nothing in it changes, with the settings that let SQLite go on
    /// past a table definition it cannot read. Puts the first page back first when that is what is missing.
    /// </summary>
    /// <returns>The open connection.</returns>
    /// <exception cref="HistoryUnreadableException">The database does not decrypt, and its first page cannot be put back.</exception>
    /// <exception cref="IOException">The database could not be opened, or the first page not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The first page may not be written.</exception>
    private SqliteConnection OpenDamaged()
    {
        for (bool pageRestored = false; ; pageRestored = true)
        {
            var connection = OpenBare(DatabasePath, SqliteOpenMode.ReadOnly, passphrase);
            try
            {
                Execute(connection, "PRAGMA writable_schema = ON; PRAGMA temp_store = MEMORY;");

                // The header is on the first page: it reads, or nothing does.
                Scalar(connection, "PRAGMA user_version;");
                return connection;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is HistoryFailure.NotADatabase or HistoryFailure.Corrupt or HistoryFailure.InputOutput)
            {
                connection.Dispose();
                if (pageRestored || !CanRestoreFirstPage())
                {
                    throw new HistoryUnreadableException("Nothing of the damaged history can be read: its first page is lost.", ex);
                }

                RestoreFirstPage();
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
    }

    /// <summary>
    /// Writes the second copy of the first page into the damaged database, keeping the page that was there as a file of its
    /// own. Only for reading what is left: the copy may be older than the rest, and SQLite would then write new pages over
    /// ones that are in use. So the page that was there goes back when the repair does not come to its end
    /// (<see cref="TakeFirstPageBack"/>), whether it fails, is stopped or is cut off by a crash.
    /// </summary>
    /// <exception cref="IOException">The page could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be written.</exception>
    private void RestoreFirstPage()
    {
        byte[] page = File.ReadAllBytes(DatabasePath + FirstPageSuffix);
        byte[] damaged = new byte[page.Length];
        CloseIdleConnections();
        using var file = new FileStream(DatabasePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        int read = file.ReadAtLeast(damaged, damaged.Length, throwOnEndOfStream: false);

        // On the drive before the page changes: this file is what says that the page is only on loan.
        AtomicFile.WriteAllBytes(DatabasePath + DamagedFirstPageSuffix, damaged[..read]);
        file.Position = 0;
        file.Write(page);
        file.Flush(flushToDisk: true);
        AppLog.Warn("The history's first page could not be read; its copy stands in for it while the rest is saved.");
    }

    /// <summary>
    /// Puts the damaged first page back that <see cref="RestoreFirstPage"/> replaced, after a repair that did not come to its
    /// end. The database then does not open, as before, and the next repair starts over. Nothing to do otherwise.
    /// </summary>
    /// <param name="databasePath">The database file, not open anywhere.</param>
    /// <exception cref="IOException">The page could not be written: the database must not be used until it is.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be written; as above.</exception>
    private static void TakeFirstPageBack(string databasePath)
    {
        string kept = databasePath + DamagedFirstPageSuffix;
        if (!File.Exists(kept) || !File.Exists(databasePath))
        {
            return;
        }

        using (var file = new FileStream(databasePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            file.Write(File.ReadAllBytes(kept));
            file.Flush(flushToDisk: true);
        }

        File.Delete(kept);
    }

    /// <summary>
    /// Exchanges the files while the store is in use: new statements wait, the pooled connections are closed, and the exchange
    /// is tried until the last statement that still reads the old database has ended.
    /// </summary>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>Where the damaged database is now.</returns>
    /// <exception cref="IOException">The database was still in use after <see cref="ExchangeTimeout"/>.</exception>
    /// <exception cref="UnauthorizedAccessException">A file may not be renamed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    private string PutRepairedInPlace(CancellationToken cancellationToken)
    {
        lock (opening)
        {
            try
            {
                var waited = Stopwatch.StartNew();
                while (true)
                {
                    CloseIdleConnections();
                    try
                    {
                        return ExchangeFiles(DatabasePath);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && waited.Elapsed < ExchangeTimeout)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        Thread.Sleep(50);
                    }
                }
            }
            finally
            {
                // Before anyone may open the database again: the damaged one may be set aside and the repaired one not be in
                // its place yet.
                exchangeUnfinished = !File.Exists(DatabasePath) && File.Exists(DatabasePath + RepairedSuffix);
            }
        }
    }

    /// <summary>
    /// Finishes an exchange that another program's hold on a file stopped half way (<see cref="exchangeUnfinished"/>), for the
    /// next statement that wants to open the database.
    /// </summary>
    /// <exception cref="IOException">The file is still held; the statement fails, and nothing is lost.</exception>
    /// <exception cref="UnauthorizedAccessException">A file may not be renamed; as above.</exception>
    private void FinishExchange()
    {
        lock (opening)
        {
            // Another thread may have finished it while this one waited for the lock.
            if (exchangeUnfinished)
            {
                ExchangeFiles(DatabasePath);
                exchangeUnfinished = false;
                AppLog.Info("The repaired history is in place now.");
            }
        }
    }

    /// <summary>
    /// Sets a damaged database aside under a name with the time of its repair, and gives the repaired one its name.
    /// </summary>
    /// <remarks>
    /// Safe to stop anywhere and to call again: the repaired database is complete, whoever finds it finishes the exchange, and
    /// the name to set aside under comes from the repaired file, so both halves of the work use the same one. The database goes
    /// first: while anything has it open, that fails, and nothing was touched. Its log goes before the repaired database gets
    /// the name, or SQLite would apply the damaged one's log to it.
    /// </remarks>
    /// <param name="databasePath">The database's name.</param>
    /// <returns>Where the damaged database is now.</returns>
    /// <exception cref="IOException">A file is in use.</exception>
    /// <exception cref="UnauthorizedAccessException">A file may not be renamed.</exception>
    private static string ExchangeFiles(string databasePath)
    {
        string repaired = databasePath + RepairedSuffix;
        string name = NameAside(databasePath);
        string aside = name;

        // An exchange that was cut short goes on under the name it began with. But a database that is here although one was set
        // aside under that name already is another one (an older version started in between and made a new history): it gets a
        // name of its own, or it would replace the only copy of the damaged one.
        for (int i = 2; File.Exists(databasePath) && File.Exists(aside); i++)
        {
            aside = $"{name}-{i}";
        }

        foreach (string suffix in (string[])[string.Empty, .. WorkingFileSuffixes, FirstPageSuffix, DamagedFirstPageSuffix])
        {
            if (File.Exists(databasePath + suffix))
            {
                File.Move(databasePath + suffix, aside + suffix, overwrite: true);
            }
        }

        File.Move(repaired, databasePath);
        return aside;
    }

    /// <summary>
    /// The name a damaged database is set aside under: it carries the time its repaired copy was completed, so every attempt at
    /// one exchange finds the same name, and whether that file exists tells whether the exchange began.
    /// </summary>
    /// <param name="databasePath">The database's name; its repaired copy must exist.</param>
    /// <returns>The path.</returns>
    /// <exception cref="IOException">The repaired copy could not be looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">As above.</exception>
    private static string NameAside(string databasePath) =>
        databasePath + DamagedInfix + File.GetLastWriteTimeUtc(databasePath + RepairedSuffix).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    /// <summary>
    /// Checks that the drive has room for a second database of this one's size, before anything is written.
    /// </summary>
    /// <exception cref="HistoryRepairNeedsRoomException">It does not.</exception>
    private void EnsureRoomForRepair()
    {
        long size = 0;
        foreach (string path in (string[])[DatabasePath, DatabasePath + "-wal"])
        {
            size += File.Exists(path) ? new FileInfo(path).Length : 0;
        }

        // A drive that cannot be asked (a network share) counts as having room: the write itself will tell.
        long free = EditionDataMigrator.FreeBytes(Path.GetDirectoryName(DatabasePath)!);
        if (free < size + RepairReserveBytes)
        {
            throw new HistoryRepairNeedsRoomException(size + RepairReserveBytes, free);
        }
    }

    /// <summary>
    /// Opens a connection of its own, outside the pool, with the key given as a statement: with the key in the connection
    /// string the library reads the list of tables at once, which a damaged one fails before anything can be done about it.
    /// </summary>
    /// <param name="path">The database file; it must exist.</param>
    /// <param name="mode">What the file is opened for.</param>
    /// <param name="passphrase">The key as <see cref="passphrase"/> holds it, or <see langword="null"/> for a plaintext database.</param>
    /// <returns>The open connection.</returns>
    /// <exception cref="SqliteException">The file could not be opened.</exception>
    private static SqliteConnection OpenBare(string path, SqliteOpenMode mode, string? passphrase)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false, DefaultTimeout = 30 }.ToString());
        try
        {
            connection.Open();
            if (passphrase is not null)
            {
                // Hexadecimal digits only, so there is nothing to quote; the same words the library itself uses.
                Execute(connection, $"PRAGMA key = '{passphrase}';");
            }

            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>Closes the store's idle pooled connections, which keep the file open; one in use closes when its statement ends.</summary>
    internal void CloseIdleConnections()
    {
        using var any = new SqliteConnection(connectionString);
        lock (opening)
        {
            SqliteConnection.ClearPool(any);
        }
    }

    /// <summary>Deletes a database of this class's own making with its working files; never the history itself.</summary>
    /// <param name="path">The database file (<see cref="BuildingSuffix"/>, <see cref="RepairedSuffix"/>).</param>
    private static void DeleteDatabase(string path)
    {
        foreach (string suffix in (string[])[string.Empty, .. WorkingFileSuffixes])
        {
            TryDelete(path + suffix);
        }
    }

    /// <summary>Deletes a file of this class's own making; a failure is logged, and the next repair tries again.</summary>
    /// <param name="path">The file.</param>
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"A working file of the history's repair could not be deleted ({Path.GetFileName(path)}, {ex.GetType().Name}).");
        }
    }
}
