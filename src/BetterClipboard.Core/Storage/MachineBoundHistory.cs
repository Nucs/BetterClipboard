using System.Globalization;
using System.Security.Cryptography;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Security;

namespace BetterClipboard.Core.Storage;

/// <summary>
/// Outcome of <see cref="MachineBoundHistory.Open"/>: the ready store plus what happened on the way, for the
/// log and the settings page. Contains no key material.
/// </summary>
/// <param name="Store">The initialized, encrypted store.</param>
/// <param name="StoreId">Id of the store (folder name), computed from the machine binding.</param>
/// <param name="StoreDirectory">Absolute path of the store folder.</param>
/// <param name="CreatedKey">A new database key was generated (first run on this machine/account, or after a quarantine).</param>
/// <param name="AdoptedLegacyDatabase">The pre-encryption <c>history.db</c> was moved into this store (and encrypted).</param>
/// <param name="QuarantinedDirectory">Where an unreadable store was set aside, or <see langword="null"/>.</param>
/// <param name="QuarantineReason">Why it was set aside, or <see langword="null"/>.</param>
public sealed record MachineBoundHistoryResult(
    ClipStore Store,
    Guid StoreId,
    string StoreDirectory,
    bool CreatedKey,
    bool AdoptedLegacyDatabase,
    string? QuarantinedDirectory,
    string? QuarantineReason)
{
    /// <summary>Whether the key file was missing or damaged and came back from its copy (<see cref="HistoryKeyVault.RestoredFromCopy"/>).</summary>
    public bool KeyRestored { get; init; }

    /// <summary>Whether a repair that an earlier run could not finish was finished now (<see cref="ClipStore.FinishInterruptedRepair"/>).</summary>
    public bool FinishedRepair { get; init; }

    /// <summary>What a repair of the damaged database saved at this start, or <see langword="null"/> when none was needed.</summary>
    public HistoryRepairResult? Repair { get; init; }
}

/// <summary>
/// What earlier trouble left beside a history: nothing deletes it by itself (CLAUDE.md §2.6.1, §2.89), so Settings › Privacy
/// names it for as long as it is there. It may hold what could not be saved, and it takes the room of a whole history.
/// </summary>
/// <param name="UnreadableFolder">Name of the newest store folder that was set aside because it could not be opened, or <see langword="null"/>.</param>
/// <param name="DamagedFile">Name of the newest damaged database a repair kept, or <see langword="null"/>.</param>
/// <param name="DamagedBytes">The size of <paramref name="DamagedFile"/>; 0 without one.</param>
public sealed record StoreLeftovers(string? UnreadableFolder, string? DamagedFile, long DamagedBytes)
{
    /// <summary>Nothing there.</summary>
    public static StoreLeftovers None { get; } = new(null, null, 0);
}

/// <summary>
/// Opens the history that belongs to <b>this machine and this Windows user</b>: resolves the store folder
/// from the machine binding, unseals (or creates) its database key, adopts a legacy plaintext database, and
/// sets aside a store that can no longer be decrypted instead of failing to start.
/// </summary>
/// <remarks>
/// <para>
/// Layout: <c>{data}\stores\{storeId}\history.db</c> (SQLite3MC-encrypted) and <c>history.key</c> (the
/// database key sealed by <see cref="IKeyProtector"/> with the binding as entropy). The store id is derived
/// from the binding, so the folder name itself proves nothing and reveals nothing — the key does the work.
/// </para>
/// <para>
/// <b>Quarantine, never delete.</b> When the key cannot be unsealed (Windows reinstalled, DPAPI keys lost,
/// profile copied from another PC) or does not decrypt the database, the whole folder is renamed to
/// <c>{storeId}.unreadable-{timestamp}</c> and a fresh store is created. Renaming it back (on the machine and
/// account that created it) restores it; nothing is ever destroyed automatically.
/// </para>
/// <para>
/// <b>Damaged and held are neither.</b> A database with a damaged page still holds nearly everything: <see cref="Open"/> says
/// so with <see cref="HistoryDamagedException"/>, and <see cref="RepairAndOpen"/> saves what can be read (CLAUDE.md §2.89). A
/// file another program holds comes as the I/O failure it is, and the caller tries again later
/// (<see cref="HistoryFailure.KindOf"/>, CLAUDE.md §2.88).
/// </para>
/// </remarks>
public static class MachineBoundHistory
{
    /// <summary>Database file name inside a store folder.</summary>
    public const string DatabaseFileName = "history.db";

    /// <summary>Sealed key file name inside a store folder.</summary>
    public const string KeyFileName = "history.key";

    /// <summary>What the name of a store folder that was set aside adds before its time. Frozen: Settings and users look for it.</summary>
    private const string UnreadableInfix = ".unreadable-";

    /// <summary>
    /// Opens (creating/migrating as needed) this machine's encrypted history.
    /// </summary>
    /// <param name="paths">Data locations.</param>
    /// <param name="protector">Key sealing (DPAPI for the current user in production).</param>
    /// <param name="binding">Machine binding from <see cref="MachineBinding.Derive"/>; the caller may zero it afterwards.</param>
    /// <param name="now">Clock for the quarantine folder name.</param>
    /// <returns>The opened store and what happened.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The binding has the wrong length.</exception>
    /// <exception cref="CryptographicException">A new key could not be sealed (DPAPI unavailable) — the app cannot store history safely.</exception>
    /// <exception cref="HistoryDamagedException">Part of the database is damaged; nothing was changed. <see cref="RepairAndOpen"/> goes on from here.</exception>
    /// <exception cref="IOException">The key file is held by another program, or the store folder could not be created, adopted into, or quarantined.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not use a file of the store.</exception>
    /// <exception cref="InvalidOperationException">The database was written by a newer BetterClipboard.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">The database is held or locked beyond the timeout, or the disk is full.</exception>
    public static MachineBoundHistoryResult Open(AppPaths paths, IKeyProtector protector, byte[] binding, DateTimeOffset now) =>
        OpenCore(paths, protector, binding, now, setDamagedAside: false);

    /// <summary>
    /// Repairs the database <see cref="Open"/> found damaged (<see cref="ClipStore.Repair"/>) and opens it. When nothing of
    /// it can be read any more, or the repair fails for a reason that would come again, it is set aside like an unreadable
    /// store and a new one starts: a history nobody can open must not keep the app from starting for good.
    /// </summary>
    /// <remarks>Takes as long as writing the history again: never call it on a window's thread.</remarks>
    /// <param name="damaged">What <see cref="Open"/> threw.</param>
    /// <param name="paths">Data locations, as for <see cref="Open"/>.</param>
    /// <param name="protector">Key sealing, as for <see cref="Open"/>.</param>
    /// <param name="binding">Machine binding, as for <see cref="Open"/>.</param>
    /// <param name="now">Clock for names and for entries whose time was lost.</param>
    /// <param name="progress">Receives how much of the repair is done, from 0 to 1, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Stops the repair and leaves everything as it was.</param>
    /// <returns>The opened store, with <see cref="MachineBoundHistoryResult.Repair"/> or the folder it was set aside in.</returns>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    /// <exception cref="HistoryRepairNeedsRoomException">There is not enough room on the drive; try again when there is.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="IOException">A file is held by another program or could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not use a file of the store.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">The new database could not be written or opened.</exception>
    public static MachineBoundHistoryResult RepairAndOpen(
        HistoryDamagedException damaged,
        AppPaths paths,
        IKeyProtector protector,
        byte[] binding,
        DateTimeOffset now,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(damaged);
        try
        {
            var repair = damaged.Store.Repair(now, progress, cancellationToken);
            return OpenCore(paths, protector, binding, now, setDamagedAside: false) with { Repair = repair };
        }
        catch (Exception ex) when (ex is not OperationCanceledException && HistoryFailure.KindOf(ex) is HistoryFailureKind.Other or HistoryFailureKind.Damaged)
        {
            // Nothing can be read, the new database did not pass its check, or it is damaged already (a drive that does not
            // keep what is written to it). A held file and a full drive go through: they end, and the repair works then.
            AppLog.Error("The damaged history cannot be repaired; it is set aside.", ex);
            return OpenCore(paths, protector, binding, now, setDamagedAside: true);
        }
    }

    /// <summary>
    /// Finds what earlier trouble left beside a history (<see cref="StoreLeftovers"/>), for Settings. Reads names and sizes
    /// only. Never throws: a folder that cannot be read has nothing to say here.
    /// </summary>
    /// <param name="storeDirectory">The store's folder (<see cref="MachineBoundHistoryResult.StoreDirectory"/>).</param>
    /// <returns>The newest of each kind.</returns>
    /// <exception cref="ArgumentException"><paramref name="storeDirectory"/> is null or blank.</exception>
    public static StoreLeftovers FindLeftovers(string storeDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeDirectory);
        try
        {
            // The names carry the time, so the last one in their own order is the newest.
            var store = new DirectoryInfo(storeDirectory);
            string? folder = store.Parent?.EnumerateDirectories(store.Name + UnreadableInfix + "*").Select(found => found.Name).Order(StringComparer.Ordinal).LastOrDefault();

            // A database alone: its log and its first page were set aside under longer names and belong to it.
            var file = store.EnumerateFiles(DatabaseFileName + ClipStore.DamagedInfix + "*")
                .Where(found => found.Name[(DatabaseFileName.Length + ClipStore.DamagedInfix.Length)..].All(c => char.IsAsciiDigit(c) || c == '-'))
                .OrderBy(found => found.Name, StringComparer.Ordinal)
                .LastOrDefault();
            return new StoreLeftovers(folder, file?.Name, file?.Length ?? 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"Looking for files kept beside the history failed ({ex.GetType().Name}).");
            return StoreLeftovers.None;
        }
    }

    /// <summary>The body of <see cref="Open"/>.</summary>
    /// <param name="paths">Data locations.</param>
    /// <param name="protector">Key sealing.</param>
    /// <param name="binding">Machine binding.</param>
    /// <param name="now">Clock for the quarantine folder name.</param>
    /// <param name="setDamagedAside">Whether a damaged database is set aside like an unreadable one, instead of being reported for a repair.</param>
    /// <returns>The opened store and what happened.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="HistoryDamagedException">Part of the database is damaged, and <paramref name="setDamagedAside"/> is <see langword="false"/>.</exception>
    private static MachineBoundHistoryResult OpenCore(AppPaths paths, IKeyProtector protector, byte[] binding, DateTimeOffset now, bool setDamagedAside)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(binding);

        var storeId = MachineBinding.StoreId(binding);
        var storeDirectory = paths.StoreDirectory(storeId);
        Directory.CreateDirectory(storeDirectory);
        var databasePath = Path.Combine(storeDirectory, DatabaseFileName);

        // First of all: a repair that was cut short may have left the database under another name, and the line after this one
        // would then take the store for an empty one.
        bool finishedRepair = ClipStore.FinishInterruptedRepair(databasePath);

        // Only adopt into a store that has no database yet; an existing store always wins over the legacy
        // file (which then stays where it is, untouched, for the user to inspect).
        bool adopted = !File.Exists(databasePath) && ClipStore.MoveDatabaseFiles(paths.LegacyDatabasePath, databasePath);

        try
        {
            var (store, createdKey, keyRestored) = OpenStore(storeDirectory, protector, binding);
            return new MachineBoundHistoryResult(store, storeId, storeDirectory, createdKey, adopted, null, null)
            {
                KeyRestored = keyRestored,
                FinishedRepair = finishedRepair,
            };
        }
        catch (Exception ex) when (ex is HistoryKeyUnavailableException or HistoryUnreadableException || (setDamagedAside && ex is HistoryDamagedException))
        {
            var quarantined = Quarantine(storeDirectory, now);
            Directory.CreateDirectory(storeDirectory);

            // A second failure on a brand-new folder is not a "wrong key" situation any more — let it surface.
            var (store, createdKey, _) = OpenStore(storeDirectory, protector, binding);
            return new MachineBoundHistoryResult(store, storeId, storeDirectory, createdKey, adopted, quarantined, ex.Message);
        }
    }

    /// <summary>Unseals/creates the key and initializes the encrypted store in <paramref name="storeDirectory"/>.</summary>
    /// <param name="storeDirectory">Existing store folder.</param>
    /// <param name="protector">Key sealing.</param>
    /// <param name="binding">Machine binding (DPAPI entropy).</param>
    /// <returns>The initialized store, whether its key was newly created, and whether it came back from its copy.</returns>
    /// <exception cref="HistoryKeyUnavailableException">The key file exists but cannot be unsealed.</exception>
    /// <exception cref="HistoryUnreadableException">The key does not decrypt the database.</exception>
    /// <exception cref="HistoryDamagedException">The key fits, and part of the database is damaged.</exception>
    private static (ClipStore Store, bool CreatedKey, bool KeyRestored) OpenStore(string storeDirectory, IKeyProtector protector, byte[] binding)
    {
        var vault = new HistoryKeyVault(Path.Combine(storeDirectory, KeyFileName), protector, binding);
        bool createdKey = !vault.Exists;
        var key = vault.GetOrCreateKey();
        try
        {
            var store = new ClipStore(Path.Combine(storeDirectory, DatabaseFileName), key);
            try
            {
                store.Initialize();
            }
            catch (HistoryUnreadableException ex) when (!createdKey && store.CanRestoreFirstPage())
            {
                // Not a wrong key: the copy of the first page opens with it. The page itself is what is damaged.
                throw new HistoryDamagedException(store, ex);
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex) when (HistoryFailure.KindOf(ex) == HistoryFailureKind.Damaged)
            {
                throw new HistoryDamagedException(store, ex);
            }

            return (store, createdKey, vault.RestoredFromCopy);
        }
        finally
        {
            // The store keeps its own (hex) copy for new connections; this byte copy has no further use.
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Renames an unreadable store folder out of the way.</summary>
    /// <param name="storeDirectory">The store folder.</param>
    /// <param name="now">Timestamp for the new name.</param>
    /// <returns>The quarantine folder path.</returns>
    /// <exception cref="IOException">The folder is in use and cannot be renamed.</exception>
    private static string Quarantine(string storeDirectory, DateTimeOffset now)
    {
        var stamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var target = storeDirectory + UnreadableInfix + stamp;

        // Two quarantines in the same second (e.g. a crash loop) must not collide.
        for (int i = 2; Directory.Exists(target) || File.Exists(target); i++)
        {
            target = $"{storeDirectory}{UnreadableInfix}{stamp}-{i}";
        }

        Directory.Move(storeDirectory, target);
        return target;
    }
}
