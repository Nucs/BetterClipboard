using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Shells;
using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Storage;

/// <summary>
/// Outcome of <see cref="ClipStore.Upsert"/>.
/// </summary>
/// <param name="Entry">The stored entry as it is now.</param>
/// <param name="IsNew">A new row was inserted (as opposed to merging into an existing duplicate).</param>
/// <param name="Changed">Something visible changed (new row, bumped recency, new pin); <see langword="false"/> for no-op imports.</param>
public sealed record UpsertResult(ClipEntry Entry, bool IsNew, bool Changed);

/// <summary>
/// Aggregate numbers about the history, for the settings page and tray tooltip.
/// </summary>
/// <param name="Count">Total entries.</param>
/// <param name="PinnedCount">Pinned entries.</param>
/// <param name="TotalBytes">Sum of stored payload sizes (excludes SQLite overhead, index and thumbnails).</param>
/// <param name="GroupedCount">Entries in at least one group (kept like pinned ones; may overlap <paramref name="PinnedCount"/>).</param>
/// <param name="ForgottenCount">Entries of the "Forget forever" list (content never recorded again; not history items).</param>
/// <param name="RunCount">Entries with a Win+R run time — the Run tab's size (may overlap every other count).</param>
/// <param name="HiddenCount">
/// Entries the panel leaves out because their tab is hidden with its rows (<see cref="ClipQuery.HiddenRows"/>), grouped ones
/// not counted (they stay shown); 0 unless the caller named such tabs. Included in <paramref name="Count"/>.
/// </param>
public sealed record StoreStats(long Count, long PinnedCount, long TotalBytes, long GroupedCount = 0, long ForgottenCount = 0, long RunCount = 0, long HiddenCount = 0);

/// <summary>Outcome of <see cref="ClipStore.PruneAndMeasure"/>.</summary>
/// <param name="Removed">Entries removed by every limit together.</param>
/// <param name="RemovedForSize">
/// Of those, the entries the size budget removed: above 0 means the budget is full and the history no longer keeps
/// everything (<see cref="Services.HistoryBudgetWarnings"/> warns of it).
/// </param>
/// <param name="CountedBytes">
/// The payload of the unprotected entries left, which is what the size budget counts; <see langword="null"/> when the policy
/// has no size budget, or when it is far away (<paramref name="IsFarFromBudget"/>): the sum is then never added up.
/// </param>
/// <param name="IsFarFromBudget">
/// Whether the whole file is still smaller than the size at which the budget's warnings begin: how full exactly makes no
/// difference to anybody then.
/// </param>
public sealed record PruneResult(int Removed, int RemovedForSize, long? CountedBytes, bool IsFarFromBudget = false);

/// <summary>
/// What each retention limit has to work with now (<see cref="ClipStore.GetRetentionStats"/>): Settings › History's "Now:"
/// lines and <c>bclip status</c> show it so the user can pick limits that fit.
/// </summary>
/// <param name="CountedItems">Entries the item limit and the size budget count: neither pinned nor in a group.</param>
/// <param name="CountedBytes">Their stored payload: what the size budget counts.</param>
/// <param name="ProtectedItems">Pinned or grouped entries, which no limit counts or removes.</param>
/// <param name="ProtectedBytes">Their stored payload.</param>
/// <param name="OldestCountedUseUtc">
/// The retention clock of the counted entry the age limit reaches first (its last use, or when it left its last group or
/// was unpinned, whichever is later); <see langword="null"/> when no entry is counted.
/// </param>
/// <param name="LargestItemBytes">The largest entry's payload, pinned and grouped ones included; 0 for an empty history.</param>
/// <param name="DatabaseBytes">
/// The history database file's size: the payload plus the search index, thumbnails and SQLite's own pages (the write-ahead
/// log beside it is not counted).
/// </param>
public sealed record RetentionStats(
    long CountedItems,
    long CountedBytes,
    long ProtectedItems,
    long ProtectedBytes,
    DateTimeOffset? OldestCountedUseUtc,
    long LargestItemBytes,
    long DatabaseBytes);

/// <summary>Outcome of <see cref="ClipStore.RemoveFromGroup"/>.</summary>
/// <param name="Removed">The entry was in the group and is not anymore.</param>
/// <param name="RetentionReset">
/// It was the entry's last group: it is subject to retention again, with its clock reset to the removal time.
/// </param>
public sealed record GroupRemoval(bool Removed, bool RetentionReset);

/// <summary>
/// SQLite-backed persistent clipboard history — the thing Windows' Win+V never had.
/// </summary>
/// <remarks>
/// <para>
/// <b>Schema.</b> <c>clips</c> holds one row per distinct content (unique <c>content_hash</c>) with display
/// metadata and a PNG thumbnail; <c>clip_formats</c> holds the raw payload of every stored clipboard format
/// (cascade-deleted with the clip); <c>clips_fts</c> is an external-content FTS5 <b>trigram</b> index over
/// <c>search_text</c>, kept in sync by triggers; <c>deleted_hashes</c> tombstones content the user deleted
/// so the next startup import from Windows' history does not resurrect it; <c>meta</c> stores
/// <c>last_clear_utc</c> for the same reason after "clear history".
/// </para>
/// <para>
/// <b>Groups.</b> <c>groups</c> (name, icon glyph, order) and <c>clip_groups</c> (membership, cascade-deleted
/// with either side) hold the user's collections. Membership protects an entry like a pin: retention and
/// <see cref="ClearUnpinned"/> skip it. When an entry leaves its last group, or is unpinned (<see cref="SetPinned"/>, since
/// 2026-11-14), <c>clips.retain_from_utc</c> is set to that moment. Retention then measures age and recency from
/// <c>max(last_used_utc, retain_from_utc)</c>
/// (<see cref="RetentionKey"/>), so an item grouped months ago is not pruned the moment it is ungrouped — and
/// its place in the list (by <c>last_used_utc</c>) does not change. These objects are <b>added idempotently at
/// every <see cref="Initialize"/></b> without bumping <see cref="SchemaVersion"/>: an older build still
/// opens the file (it ignores the new tables and the nullable column). Only the protection is lost while an
/// older build runs — its retention does not know about groups. A query may name several groups
/// (<see cref="ClipQuery.GroupIds"/>, the panel's Ctrl/Shift multi-selection): their members are merged into one
/// list, each entry once, in the usual order; <see cref="CountInGroups"/> counts that merged list.
/// </para>
/// <para>
/// <b>Forget forever.</b> <c>forgotten</c> lists content the user asked never to record again, keyed by its
/// <see cref="ForgetFingerprint"/> (normalized text, file list or pixels) plus content-free facts for the
/// Settings list (kind, length, source app, when, how often it was kept out). The history service consults
/// it for every capture (<see cref="IsForgotten"/>); <see cref="Forget"/> deletes the entry and its stored
/// look-alikes. Unlike the 30-day <c>deleted_hashes</c> tombstones it never expires, a new live copy does not
/// lift it, and no clear touches it: only "Allow again" does. Added idempotently like the groups (an older
/// build opens the file but records forgotten content again while it runs). It lives in the encrypted store,
/// not in <c>settings.json</c>, because a bare SHA-256 of a short secret can be guessed offline.
/// </para>
/// <para>
/// <b>Paths copied as text.</b> <c>clips.path_count</c> keeps <see cref="PathDetector"/>'s verdict per entry —
/// how many paths its text consists of, 0 for anything else, <c>NULL</c> for "not decided yet" — and the Files
/// filter lists entries above 0 next to real file lists. The column is added idempotently like the groups' one;
/// rows an older build writes stay <c>NULL</c> and are decided at the next <see cref="Initialize"/>, as is every
/// row once after <see cref="PathDetector.RulesVersion"/> changes (<see cref="BackfillPathCounts"/>). Verdicts
/// come from <c>search_text</c>, which equals the text for everything short enough to be paths.
/// </para>
/// <para>
/// <b>Win+R history.</b> <c>clips.run_last_utc</c> is when the entry's text was last run as a Win+R command
/// (<see cref="ClipOrigin.RunDialog"/> and <see cref="ClipOrigin.RunDialogHistory"/> captures set it; <c>NULL</c>
/// = never), and the Run filter lists every entry that has one — so a command copied first and run later is
/// one entry in both tabs. Added idempotently like <c>path_count</c>, with a partial index for the filter; an
/// older build ignores the column, and entries it bumps keep their run time.
/// </para>
/// <para>
/// <b>Prompt archive.</b> <c>prompts</c>, <c>prompt_files</c> and <c>prompt_tombstones</c> keep every prompt sent to Claude
/// Code and Codex, read from the agents' own files, apart from the history (no retention, no "All" tab): see
/// <c>ClipStore.Prompts.cs</c>. Added idempotently like the groups. "Forget forever" deletes archived prompts too.
/// </para>
/// <para>
/// <b>Tracked documents.</b> <c>tracked_documents</c> maps a document an integration follows (a Notepad++ "new" tab, by its
/// backup file) to the entry holding its text, with the content hash last recorded and the copy's loss bookkeeping
/// (<see cref="Documents.TrackedDocumentRule"/>); <see cref="RecordDocument"/> updates the entry in place or starts a new
/// copy, and moves the mapping, in one transaction (<c>ClipStore.Documents.cs</c>). <c>clips.source_title</c> (the tab's
/// name) and <c>clips.edited_utc</c> (when the text was last replaced in place) are nullable columns. All three are added
/// idempotently like the groups; an older build ignores them, and a row it bumps keeps them. The nullable
/// <c>tracked_documents.owns_clip</c> says whether a document still holds its entry alone, which in-place updates need
/// (CLAUDE.md §2.41): every merge into a row clears it (<see cref="DisownEntry"/>), and <c>NULL</c> (a mapping from before
/// the column, or an older build's) counts as not alone.
/// </para>
/// <para>
/// <b>Source files.</b> <c>clips.file_path</c>, <c>file_size</c>, <c>file_created_utc</c>, <c>file_modified_utc</c> and
/// <c>file_format</c> keep the file a picture was read from (a screenshot ShareX, Snipping Tool or Win+PrtScn saved) and what
/// it looked like then (<see cref="ClipEntry.File"/>); <c>NULL</c> path = no file known. Always written together: the path
/// never carries another file's dates. Added idempotently like the groups' column (<c>ClipStore.SourceFiles.cs</c>); an older
/// build ignores the columns, and a row it bumps keeps them. The one-time search for the files of screenshots stored before
/// the columns existed fills rows through <see cref="SetSourceFile"/>, which never replaces a file a row already has.
/// </para>
/// <para>
/// <b>Card titles.</b> <c>clips.title</c>, <c>title_place</c>, <c>title_own_place</c> and <c>title_hides_source</c> keep the
/// title a user gave a card (<see cref="ClipEntry.Title"/>, CLAUDE.md §2.73), with a partial index of titled cards that a search
/// reads to find a card by its title. Added idempotently like the groups' column (<c>ClipStore.Titles.cs</c>); an older build ignores them, and a row
/// it bumps keeps them.
/// </para>
/// <para>
/// <b>Threading.</b> Every public method opens its own pooled connection, so the store may be used from
/// any thread. WAL journaling lets the UI read while the history worker writes. Writers are expected to
/// be serialized by <see cref="Services.ClipHistoryService"/>; concurrent writers are still correct
/// (SQLite serializes them with busy-waiting up to the command timeout) but slower.
/// </para>
/// <para>
/// <b>Encryption at rest.</b> When constructed with a key, the whole file — every page, the WAL, the FTS
/// index and the thumbnails — is encrypted by SQLite3 Multiple Ciphers (ChaCha20-Poly1305, authenticated per
/// page), so search keeps working on decrypted pages in memory while nothing readable ever reaches the disk.
/// Temp tables/sorts are forced into memory (<c>temp_store = MEMORY</c>) because SQLite temp files are not
/// covered by the cipher. A pre-encryption (plaintext) database is encrypted in place on
/// <see cref="Initialize"/>. Where the key comes from is not this class's business (see
/// <see cref="Security.HistoryKeyVault"/>); without a key the store is plaintext, which only tests use.
/// </para>
/// </remarks>
public sealed partial class ClipStore
{
    /// <summary>Current schema version, stored in <c>PRAGMA user_version</c>.</summary>
    public const int SchemaVersion = 1;

    /// <summary>
    /// {0}: the file's schema version, {1}: <see cref="SchemaVersion"/>. Why a history is refused that a newer version changed
    /// in a way this one cannot read. Whoever goes back to an older version meets it in the box of the failed start, so it
    /// says what to do, in the interface language there (<see cref="MessageTemplates"/>).
    /// </summary>
    public const string NewerSchema = "This clipboard history was last used by a newer version of BetterClipboard, and this version cannot read it (format {0}, this version reads up to {1}). Install the newest version.";

    /// <summary>
    /// {0}: what SQLite found. Why a repaired history did not take the damaged one's place; it ends the start, so the user
    /// reads it in the same box (<see cref="MessageTemplates"/>).
    /// </summary>
    public const string RepairNotSound = "The repaired history did not pass its check ({0}).";

    /// <summary>
    /// This class's own reasons that can end a start, as templates for showing them in the interface language
    /// (<see cref="Presentation.HistorySafetyText.StartFailed"/>). The exceptions and the log keep the English.
    /// </summary>
    /// <remarks>
    /// A new reason that ends a start joins the list and every catalog, or the box shows an English sentence between a
    /// translated title and a translated last line, as <see cref="NewerSchema"/>'s did until 2026-12-23.
    /// </remarks>
    public static IReadOnlyList<string> MessageTemplates { get; } = [NewerSchema, RepairNotSound];

    /// <summary>Required encryption key length in bytes (256-bit).</summary>
    public const int KeyLength = 32;

    /// <summary>SQLite's "file is not a database" result code — what a wrong or missing key produces.</summary>
    private const int SqliteNotADatabase = 26;

    /// <summary>The first 16 bytes of every <b>unencrypted</b> SQLite file; encrypted files start with a random salt instead.</summary>
    private static readonly byte[] PlaintextHeader = "SQLite format 3\0"u8.ToArray();

    /// <summary>Separator for <c>clips.format_names</c>; the ASCII unit separator cannot appear in real format names.</summary>
    private const char FormatNameSeparator = '\u001F';

    /// <summary>
    /// Tombstones older than this are purged; Windows' own unpinned history never outlives a reboot anyway. Its pins do,
    /// so the history service keeps a deleted pin out by other means once it has brought it over
    /// (<see cref="Services.WindowsPinLedger"/>): this lifetime alone let such an item come back a month after its delete.
    /// </summary>
    private static readonly TimeSpan TombstoneLifetime = TimeSpan.FromDays(30);

    private const string EntryColumns =
        "c.id, c.kind, c.preview, c.content_hash, c.created_utc, c.last_used_utc, c.use_count, c.is_pinned, " +
        "c.origin, c.source_app_name, c.source_app_path, c.size_bytes, c.format_names, c.image_width, " +
        "c.image_height, (c.thumbnail IS NOT NULL) AS has_thumbnail, " +
        "(SELECT group_concat(cg.group_id) FROM clip_groups cg WHERE cg.clip_id = c.id) AS group_ids, " +
        "coalesce(c.path_count, 0) AS path_count, c.run_last_utc, c.source_title, c.edited_utc, " +
        "c.file_path, c.file_size, c.file_created_utc, c.file_modified_utc, c.file_format, " +
        "c.title, c.title_place, c.title_hides_source";

    /// <summary>
    /// <c>meta</c> flag of the path verdicts' rules (see <see cref="BackfillPathCounts"/>): a new
    /// <see cref="PathDetector.RulesVersion"/> is a new key, whose first insert recomputes every verdict.
    /// </summary>
    private static readonly string PathRulesKey = $"fixup.path_text.v{PathDetector.RulesVersion}";

    /// <summary>
    /// SQL predicate over the bare <c>clips</c> table: "not protected" — neither pinned nor in any group.
    /// Everything retention and "clear history" may delete matches it.
    /// </summary>
    private const string Unprotected =
        "is_pinned = 0 AND NOT EXISTS (SELECT 1 FROM clip_groups cg WHERE cg.clip_id = clips.id)";

    /// <summary>
    /// The payload the size budget counts: every entry that is not protected. Runs for every copy, so it must never read the
    /// entries themselves, only <c>ix_clips_size</c> (<see cref="EnsureCountIndexes"/>), which holds all it needs.
    /// </summary>
    internal const string CountedBytesSql = $"SELECT coalesce(sum(size_bytes), 0) FROM clips WHERE {Unprotected};";

    /// <summary>
    /// How many entries the limits count, without looking at them: all, less the grouped ones, less the pinned ones that are
    /// in no group. The first is a count SQLite keeps page by page, the others go through the few that are protected.
    /// </summary>
    internal const string CountedItemsSql =
        "SELECT (SELECT count(*) FROM clips) - (SELECT count(DISTINCT clip_id) FROM clip_groups) - " +
        "(SELECT count(*) FROM clips WHERE is_pinned = 1 AND NOT EXISTS (SELECT 1 FROM clip_groups cg WHERE cg.clip_id = clips.id));";

    /// <summary>
    /// SQL expression over the bare <c>clips</c> table that retention ages and ranks by: the last use, or the
    /// moment the entry left its last group when that is later (the "reset" retention clock). <c>ix_clips_retention</c> holds
    /// it, word for word: written differently, SQLite would not know it for the same and read every entry again.
    /// </summary>
    private const string RetentionKey = "max(last_used_utc, coalesce(retain_from_utc, 0))";

    /// <summary>
    /// Name of the per-query SQL function that runs <see cref="SearchMatcher.IsMatch"/> on an entry's search text
    /// (see <see cref="Query(ClipQuery, CancellationToken)"/>). Prefixed so it can never shadow a SQLite built-in.
    /// </summary>
    private const string SearchMatchFunction = "bc_search_match";

    /// <summary>
    /// Name of the per-query SQL function that finds a word in a text whatever its case, in every script
    /// (<see cref="AddFoldedTerms"/>).
    /// </summary>
    private const string FoldedContainsFunction = "bc_contains_folded";

    /// <summary>
    /// How every pooled connection is opened. It never creates the file (<see cref="InitializeSchema"/> does): a history that
    /// is out of its place for a moment must not be answered with an empty one.
    /// </summary>
    private readonly string connectionString;

    /// <summary>
    /// The passphrase handed to SQLite3MC (hex of the key), or <see langword="null"/> for a plaintext store.
    /// Kept only for the one-time plaintext→encrypted migration, which needs it outside the connection string.
    /// </summary>
    private readonly string? passphrase;

    /// <summary>
    /// Binds Microsoft.Data.Sqlite to the SQLite3 Multiple Ciphers engine before the first connection.
    /// </summary>
    /// <remarks>
    /// The <c>.Core</c> flavour of Microsoft.Data.Sqlite ships no engine and only auto-initializes the
    /// stock <c>SQLitePCLRaw.batteries_v2</c> assembly by name, which SQLite3MC's bundle does not use —
    /// without this call the first <see cref="SqliteConnection.Open"/> would fail with "call
    /// SQLitePCL.raw.SetProvider()". <c>Init</c> is idempotent, so a static constructor is enough.
    /// </remarks>
    static ClipStore() => SQLitePCL.Batteries_V2.Init();

    /// <summary>
    /// Creates a store over the database file at <paramref name="databasePath"/>. Nothing touches the disk
    /// until <see cref="Initialize"/> is called.
    /// </summary>
    /// <param name="databasePath">Full path of the SQLite file; its directory is created on initialize.</param>
    /// <param name="encryptionKey">
    /// 32-byte key that encrypts the file (see the class remarks), or <see langword="null"/> for a plaintext
    /// database (tests only). The same key must be supplied on every later open — a different key makes
    /// the history unreadable (<see cref="HistoryUnreadableException"/>), there is no recovery.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="databasePath"/> is null or blank, or the key is not <see cref="KeyLength"/> bytes.</exception>
    public ClipStore(string databasePath, byte[]? encryptionKey = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        if (encryptionKey is not null && encryptionKey.Length != KeyLength)
        {
            throw new ArgumentException($"The encryption key must be {KeyLength} bytes.", nameof(encryptionKey));
        }

        DatabasePath = Path.GetFullPath(databasePath);

        // Hex keeps the 256-bit key printable for PRAGMA key (which Microsoft.Data.Sqlite issues from the
        // Password keyword on every new physical connection); SQLite3MC then runs it through its KDF once
        // per physical connection, which pooling amortizes.
        passphrase = encryptionKey is null ? null : Convert.ToHexStringLower(encryptionKey);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
            // Seconds SQLite keeps retrying on SQLITE_BUSY before throwing; generous because a write can
            // briefly wait on an in-flight import transaction.
            DefaultTimeout = 30,
            Password = passphrase,
        }.ToString();
    }

    /// <summary>Absolute path of the database file.</summary>
    public string DatabasePath { get; }

    /// <summary>Whether the file is encrypted (a key was supplied).</summary>
    public bool IsEncrypted => passphrase is not null;

    /// <summary>
    /// For tests, which stand in for a full drive with it (<c>PRAGMA max_page_count</c> lasts as long as a connection): called
    /// for every connection before its first use. <see langword="null"/> in the app.
    /// </summary>
    internal Action<SqliteConnection>? ConnectionOpened { get; init; }

    /// <summary>
    /// Whether the last <see cref="Initialize"/> found a plaintext database from before encryption and
    /// encrypted it in place (for the log and the settings page).
    /// </summary>
    public bool MigratedFromPlaintext { get; private set; }

    /// <summary>
    /// How many previews the last <see cref="Initialize"/> rebuilt at the longer preview length
    /// (<see cref="RebuildShortPreviews"/>: history entries and archived prompts together, for the log); 0 on every start
    /// after the first one that ran the rebuild.
    /// </summary>
    public int RebuiltPreviews { get; private set; }

    /// <summary>
    /// Creates or migrates the schema, and encrypts a legacy plaintext file in place when this store has a
    /// key. Idempotent; call once at startup before any other member.
    /// </summary>
    /// <exception cref="HistoryUnreadableException">
    /// The file exists but does not decrypt with this store's key (another machine/user's key, a replaced key
    /// file, an encrypted file opened without a key) or is not a SQLite database at all.
    /// </exception>
    /// <exception cref="InvalidOperationException">The database was written by a newer BetterClipboard (downgrade refused to avoid corrupting it).</exception>
    /// <exception cref="SqliteException">
    /// The file is locked by another process beyond the timeout or damaged, or the disk is too full for a new history's tables.
    /// </exception>
    /// <exception cref="IOException">
    /// The data directory could not be created, the file header could not be read, or a plaintext database
    /// that needs encrypting is still open elsewhere.
    /// </exception>
    public void Initialize()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
        MigratedFromPlaintext = false;
        RebuiltPreviews = 0;
        if (passphrase is not null && HasPlaintextHeader(DatabasePath))
        {
            EncryptPlaintextDatabase();
            MigratedFromPlaintext = true;
        }

        try
        {
            InitializeSchema();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode != SqliteNotADatabase)
        {
            // Damaged or held: the caller repairs the file or tries again. Either way no connection of the failed attempt may
            // stay in the pool, where it would keep the file open and might have been opened for reading only.
            CloseIdleConnections();
            throw;
        }
        catch (SqliteException ex)
        {
            // With a cipher engine a wrong key and garbage look identical (page 1 fails authentication), so
            // both are reported as one "unreadable" condition the caller can quarantine. The failed
            // connection went back to the pool still holding the file open, which would make that
            // quarantine (a folder rename) fail with a sharing violation — so the pool is emptied first.
            CloseIdleConnections();
            throw new HistoryUnreadableException(
                IsEncrypted
                    ? $"The history database '{DatabasePath}' cannot be decrypted with this machine's key (or is not a database)."
                    : $"The history database '{DatabasePath}' is encrypted or is not a database.",
                ex);
        }
    }

    /// <summary>
    /// Moves a database file and its SQLite sidecars (<c>-wal</c>, <c>-shm</c>, <c>-journal</c>) to a new
    /// path, e.g. to adopt the pre-encryption <c>history.db</c> into a machine-bound store folder.
    /// </summary>
    /// <remarks>
    /// The <c>-wal</c> file holds committed transactions that are not yet in the main file — moving the
    /// main file without it would silently lose the newest history, hence the sidecars travel with it.
    /// Must only be called while no connection to either path is open (startup, single instance).
    /// </remarks>
    /// <param name="sourcePath">Existing database file.</param>
    /// <param name="destinationPath">Target path; must not exist.</param>
    /// <returns><see langword="false"/> when there was nothing to move (source missing).</returns>
    /// <exception cref="IOException">The destination exists or a file could not be moved.</exception>
    /// <exception cref="UnauthorizedAccessException">A file is not accessible.</exception>
    public static bool MoveDatabaseFiles(string sourcePath, string destinationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        if (!File.Exists(sourcePath))
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationPath))!);

        // Sidecars first: if a move fails midway, the main file is still at the source and the next start
        // retries; the reverse order could leave a main file at the destination with its WAL behind.
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            if (File.Exists(sourcePath + suffix))
            {
                File.Move(sourcePath + suffix, destinationPath + suffix, overwrite: true);
            }
        }

        File.Move(sourcePath, destinationPath, overwrite: false);
        return true;
    }

    /// <summary>Whether <paramref name="path"/> is an existing <b>unencrypted</b> SQLite database.</summary>
    /// <param name="path">Database path.</param>
    /// <returns><see langword="true"/> for a plaintext header; <see langword="false"/> for missing, empty, short or encrypted files.</returns>
    /// <exception cref="IOException">The file exists but could not be read.</exception>
    internal static bool HasPlaintextHeader(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        // FileShare.ReadWrite: another (pooled) connection of ours may still hold the file open.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> header = stackalloc byte[16];
        return stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length &&
               header.SequenceEqual(PlaintextHeader);
    }

    /// <summary>
    /// Creates or upgrades the schema inside one transaction (see <see cref="Initialize"/>), then adds and corrects what the
    /// history can also do without.
    /// </summary>
    /// <remarks>
    /// Every additive object (groups, the forget list, path counts, run times, the prompt archive, source titles and edit
    /// times, tracked documents, a picture's source file) is ensured at every start, so an older store gains them and a newer
    /// build's file still opens. What follows the transaction is left to a later start when the drive is full
    /// (<see cref="WhenThereIsRoom"/>).
    /// </remarks>
    /// <exception cref="InvalidOperationException">The database's schema version is newer than this build supports.</exception>
    /// <exception cref="SqliteException">The schema could not be read or changed; the migration transaction rolls back.</exception>
    /// <exception cref="IOException">A new database file could not be created.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder is not writable.</exception>
    private void InitializeSchema()
    {
        // An empty file is a new database to SQLite. This is the only place where one comes into being.
        if (!File.Exists(DatabasePath))
        {
            new FileStream(DatabasePath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose();
        }

        using var connection = Open();

        // auto_vacuum only takes effect on an empty database (before the first table), and journal_mode
        // cannot change inside a transaction — hence both run first, outside the migration transaction.
        Execute(connection, "PRAGMA auto_vacuum = INCREMENTAL;");
        Execute(connection, "PRAGMA journal_mode = WAL;");

        using var transaction = connection.BeginTransaction();
        var version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version;"));
        if (version > SchemaVersion)
        {
            throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, NewerSchema, version, SchemaVersion));
        }

        if (version < 1)
        {
            Execute(connection, SchemaV1);
            Execute(connection, $"PRAGMA user_version = {SchemaVersion};");
        }

        EnsureGroupsSchema(connection);
        EnsureForgottenSchema(connection);
        EnsurePathCountColumn(connection);
        EnsureRunColumn(connection);
        EnsurePromptsSchema(connection);
        EnsureSourceTitleAndEditedColumns(connection);
        EnsureTrackedDocumentsSchema(connection);
        EnsureSourceFileColumns(connection);
        EnsureTitleColumns(connection);
        transaction.Commit();

        // In this order: the paths are found through one of the indexes.
        WhenThereIsRoom("the indexes behind the counts", () => EnsureCountIndexes(connection));
        WhenThereIsRoom("corrections of older entries", () => ApplyDataFixups(connection));
        WhenThereIsRoom("the paths in older entries", () => BackfillPathCounts(connection));
        WhenThereIsRoom("longer previews of older entries", () => RebuiltPreviews = RebuildShortPreviews(connection));
    }

    /// <summary>
    /// Runs something a start adds or corrects, and leaves it to a later start when the drive is full. The history opens, shows
    /// and is counted right without it, only slower or as it was; a start that failed here would wait for room instead and
    /// show nothing at all (CLAUDE.md §2.88).
    /// </summary>
    /// <remarks>
    /// Only for steps that either happen or do not, one statement or one transaction at a time, and that the next start finds
    /// undone.
    /// </remarks>
    /// <param name="what">The step, for the log.</param>
    /// <param name="step">The step.</param>
    /// <exception cref="SqliteException">It failed for another reason, such as a damaged page or a lock, which the start handles.</exception>
    private static void WhenThereIsRoom(string what, Action step)
    {
        try
        {
            step();
        }
        catch (SqliteException ex) when (HistoryFailure.KindOf(ex) == HistoryFailureKind.DriveFull)
        {
            AppLog.Warn($"The drive has no room for {what}; a later start makes up for it.");
        }
    }

    /// <summary>
    /// The indexes that what runs after every copy is answered from, by name, with what SQLite is told to put into them. All
    /// small: most hold two numbers per entry, or a few entries only.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><c>ix_clips_undecided</c>: the entries <see cref="UndecidedPathsSql"/> looks for at every start. None, as a rule.</item>
    /// <item><c>ix_clips_size</c>: the sizes, for the budget's sum near the budget, the totals and the largest entry.</item>
    /// <item><c>ix_clips_retention</c>: the entries in the order the limits delete them (<see cref="RetentionKey"/>).</item>
    /// <item><c>ix_clips_files</c>: the entries of the Files tab, newest first.</item>
    /// <item><c>ix_clips_apps</c>: the entries of the tabs for other apps together (<see cref="AppTabs"/>), newest first, with
    /// what tells one tab from another.</item>
    /// <item><c>ix_clips_title_places</c>: the titles <see cref="SortTitlePlaces"/> looks for at every start. None, as a rule.</item>
    /// </list>
    /// The kinds, the runs and the pins had theirs before (<c>ix_clips_kind</c>, <c>ix_clips_run</c>, <c>ix_clips_recency</c>).
    /// </remarks>
    internal static IReadOnlyList<(string Name, string Definition)> CountIndexes { get; } =
    [
        ("ix_clips_undecided", "(id) WHERE path_count IS NULL"),
        ("ix_clips_size", "(is_pinned, size_bytes)"),
        ("ix_clips_retention", $"(is_pinned, {RetentionKey})"),
        ("ix_clips_files", $"(last_used_utc DESC) WHERE {OnTable(FilterPredicate(ClipFilter.Files)!)}"),
        ("ix_clips_apps", $"(last_used_utc DESC, origin, source_app_name, source_app_path) WHERE {string.Join(" OR ", AppTabs.Select(tab => OnTable(FilterPredicate(tab)!)))}"),
        ("ix_clips_title_places", "(id) WHERE title_place IS NOT NULL AND title_own_place IS NULL"),
    ];

    /// <summary>The tabs for other apps: rare entries, told by where they came from (<c>ix_clips_apps</c>).</summary>
    private static ClipFilter[] AppTabs =>
    [
        ClipFilter.ShareX, ClipFilter.Snipping, ClipFilter.NotepadPlusPlus, ClipFilter.Everything, ClipFilter.PowerShell, ClipFilter.Cmd, ClipFilter.ClaudeCode, ClipFilter.Codex,
    ];

    /// <summary>
    /// Makes the indexes that are missing (<see cref="CountIndexes"/>), and those anew that an earlier version defined
    /// differently: a tab whose condition changed would otherwise go on being looked up in an index that SQLite can no longer
    /// use for it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Additive and unversioned like the columns above: SQLite itself keeps an index current, also when an older version
    /// writes. A history from before the indexes pays for them once, at this start: SQLite reads past every stored text one
    /// last time (0.2 to 0.4 s for 100,000 entries and 100 MB; with an age limit a single copy took over 2 s until then).
    /// </para>
    /// <para>
    /// <b>One last time, not once for each.</b> Making an index reads every entry, and SQLite's usual 2 MB for pages in memory
    /// hold none of them until the next one. So this connection gets more for the time it takes
    /// (<see cref="PagesWhileIndexing"/>): the first index fetches and decrypts the pages, the others find them there.
    /// </para>
    /// <para>
    /// Each a step of its own: where only some find room, those stay. No query names them, so a history without them is
    /// counted, pruned and listed right, the slow way.
    /// </para>
    /// </remarks>
    /// <param name="connection">Open connection (outside any transaction).</param>
    /// <exception cref="SqliteException">An index could not be created (lock timeout, disk full, a damaged page); it is not there then.</exception>
    private static void EnsureCountIndexes(SqliteConnection connection)
    {
        // Development builds of 0.2.16 had one wide index for every tab, ten times the size of these.
        Execute(connection, "DROP INDEX IF EXISTS ix_clips_tabs;");
        var toMake = new List<(string Name, string Statement, bool IsThere)>();
        foreach (var (name, definition) in CountIndexes)
        {
            using var find = Command(connection, "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = $name;");
            find.Parameters.AddWithValue("$name", name);
            string wanted = $"CREATE INDEX {name} ON clips {definition}";
            var there = find.ExecuteScalar() as string;
            if (there != wanted)
            {
                toMake.Add((name, wanted, there is not null));
            }
        }

        if (toMake.Count == 0)
        {
            return; // every start but the first
        }

        long usual = Convert.ToInt64(Scalar(connection, "PRAGMA cache_size;"));
        Execute(connection, $"PRAGMA cache_size = {PagesWhileIndexing};");
        try
        {
            foreach (var (name, statement, isThere) in toMake)
            {
                using var transaction = connection.BeginTransaction();
                if (isThere)
                {
                    Execute(connection, $"DROP INDEX {name};");
                }

                Execute(connection, statement + ";");
                transaction.Commit();
            }
        }
        finally
        {
            // The connection goes back to the pool and stays open: it would keep all of that for as long as the app runs.
            Execute(connection, $"PRAGMA cache_size = {usual}; PRAGMA shrink_memory;");
        }
    }

    /// <summary>
    /// The memory for pages while indexes are made, as SQLite writes it (minus KiB): 256 MB, of which it takes what the entries
    /// need, a page or two for each. A history with more than that reads some of them again, as it did before.
    /// </summary>
    private const long PagesWhileIndexing = -256 * 1024;

    /// <summary>A condition over the alias <c>c</c> as one over the bare <c>clips</c> table, for an index, which knows no alias.</summary>
    /// <param name="condition">The condition (<see cref="FilterPredicate"/>).</param>
    /// <returns>The same condition, without the alias.</returns>
    private static string OnTable(string condition) => condition.Replace("c.", string.Empty, StringComparison.Ordinal);

    /// <summary>
    /// Adds the nullable <c>clips.path_count</c> column when missing (additive and unversioned like the groups,
    /// see the class remarks). Existing rows start as <c>NULL</c> = undecided, which <see cref="BackfillPathCounts"/>
    /// then decides.
    /// </summary>
    /// <remarks>Idempotent. Runs inside the caller's migration transaction; metadata-only, so instant on any history size.</remarks>
    /// <param name="connection">Open connection inside the migration transaction.</param>
    /// <exception cref="SqliteException">The schema could not be read or altered (lock timeout, disk full); the migration transaction rolls back.</exception>
    private static void EnsurePathCountColumn(SqliteConnection connection)
    {
        using (var columns = Command(connection, "SELECT 1 FROM pragma_table_info('clips') WHERE name = 'path_count';"))
        {
            if (columns.ExecuteScalar() is not null)
            {
                return;
            }
        }

        Execute(connection, "ALTER TABLE clips ADD COLUMN path_count INTEGER;");
    }

    /// <summary>
    /// Adds the nullable <c>clips.run_last_utc</c> column (the Win+R run time, see the class remarks) and the
    /// partial index the Run filter uses, when missing. Additive and unversioned like <see cref="EnsurePathCountColumn"/>:
    /// existing rows start as <c>NULL</c> = never run, which is the truth for every row of a store from before.
    /// </summary>
    /// <remarks>
    /// Idempotent. Runs inside the caller's migration transaction; a nullable column without a default is a
    /// metadata-only change, and the partial index covers only rows with a run time, so both are instant even on
    /// a large history.
    /// </remarks>
    /// <param name="connection">Open connection inside the migration transaction.</param>
    /// <exception cref="SqliteException">The schema could not be read or altered (lock timeout, disk full); the migration transaction rolls back.</exception>
    private static void EnsureRunColumn(SqliteConnection connection)
    {
        bool hasColumn;
        using (var columns = Command(connection, "SELECT 1 FROM pragma_table_info('clips') WHERE name = 'run_last_utc';"))
        {
            hasColumn = columns.ExecuteScalar() is not null;
        }

        if (!hasColumn)
        {
            Execute(connection, "ALTER TABLE clips ADD COLUMN run_last_utc INTEGER;");
        }

        Execute(connection, "CREATE INDEX IF NOT EXISTS ix_clips_run ON clips (last_used_utc DESC) WHERE run_last_utc IS NOT NULL;");
    }

    /// <summary>
    /// The entries <see cref="BackfillPathCounts"/> has to decide: none, as a rule. It runs at every start, so they have an
    /// index that lists just them (<see cref="CountIndexes"/>); without it SQLite read past every stored text to find that
    /// there are none (half a second with 25,000 longer ones).
    /// </summary>
    internal const string UndecidedPathsSql = "SELECT id, kind, search_text FROM clips WHERE path_count IS NULL;";

    /// <summary>
    /// Decides <see cref="PathDetector"/>'s verdict for every row that has none yet: all rows of a store from
    /// before the column, rows an older build inserted since, and — once per <see cref="PathDetector.RulesVersion"/>
    /// — every row, because verdicts of older rules may be wrong now.
    /// </summary>
    /// <remarks>
    /// The verdict is computed from <c>search_text</c>, not from the stored payload: for every text up to
    /// <see cref="PathDetector.MaxTextLength"/> the two are identical, and a cut search text is longer than that,
    /// which the detector rejects just as it rejects the full text — so no payload is loaded. Non-text kinds get 0.
    /// One transaction: an interrupted start leaves the rows undecided and the next one finishes the job.
    /// </remarks>
    /// <param name="connection">Open connection (outside any transaction).</param>
    /// <exception cref="SqliteException">A read or write failed (lock timeout, disk full); nothing is changed, and the next start retries.</exception>
    private static void BackfillPathCounts(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        using (var flag = Command(connection, "INSERT OR IGNORE INTO meta (key, value) VALUES ($key, '1');"))
        {
            flag.Parameters.AddWithValue("$key", PathRulesKey);

            // One inserted row = these rules never ran on this store: verdicts of earlier rules are void.
            if (flag.ExecuteNonQuery() > 0)
            {
                Execute(connection, "UPDATE clips SET path_count = NULL WHERE path_count IS NOT NULL;");
            }
        }

        var decided = new List<(long Id, int Count)>();
        using (var pending = Command(connection, UndecidedPathsSql))
        using (var reader = pending.ExecuteReader())
        {
            while (reader.Read())
            {
                var kind = (ClipKind)reader.GetInt32(1);
                decided.Add((reader.GetInt64(0), kind is ClipKind.Text or ClipKind.RichText ? PathDetector.CountPaths(reader.GetString(2)) : 0));
            }
        }

        using (var update = Command(connection, "UPDATE clips SET path_count = $count WHERE id = $id;"))
        {
            var countParameter = update.Parameters.Add("$count", SqliteType.Integer);
            var idParameter = update.Parameters.Add("$id", SqliteType.Integer);
            foreach (var (id, count) in decided)
            {
                countParameter.Value = count;
                idParameter.Value = id;
                update.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    /// <summary>
    /// <c>meta</c> flag of the one-time rebuild of the previews earlier versions cut short (see
    /// <see cref="RebuildShortPreviews"/>). Never reuse it: a new rebuild needs a new key.
    /// </summary>
    private const string LongPreviewsKey = "fixup.long_previews.v1";

    /// <summary>
    /// Rebuilds, once per store, every preview an earlier version cut at its shorter length: a text cut at 1,000 characters
    /// and a file list cut after five names, now <see cref="ContentClassifier.PreviewMaxChars"/> characters and
    /// <see cref="ContentClassifier.PreviewMaxFiles"/> names (CLAUDE.md §2.57), so that a card set to show many lines fills
    /// them for entries kept before the change too.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Where each preview comes from.</b> A history entry's text from its indexed text (<c>search_text</c>, the first
    /// <see cref="ContentClassifier.SearchMaxChars"/> characters of it), which gives exactly the preview the whole text gives
    /// (see <see cref="ContentClassifier.PreviewMaxChars"/>), so no payload is read for it; a file list from its own
    /// <c>CF_HDROP</c> format, the only place that has every name and their number; an archived prompt from its whole text.
    /// Only the head the classifier looks at is read (<c>substr</c>, twice the cap plus one, which still tells a longer
    /// text apart).
    /// </para>
    /// <para>
    /// <b>Which rows.</b> Only previews that end the way a cut one does ("…" for a text, "more" for a file list); a row is
    /// written only when its rebuilt preview differs, so a text that merely ends with "…" stays as it is. Ids are listed
    /// first and each row is read and written on its own, so a large archive is never held in memory at once. The full-text
    /// triggers fire on a change of the indexed text only, so no index is rebuilt.
    /// </para>
    /// <para>
    /// One transaction with its flag: an interrupted start leaves every preview as it was, and the next one does the whole
    /// job. Entries a version older than this one stores afterwards keep its short shape; their cards still recognize them
    /// as cut (<see cref="ContentClassifier.IsCutPreview"/>) and show as much as those previews hold.
    /// </para>
    /// </remarks>
    /// <param name="connection">Open connection (outside any transaction).</param>
    /// <returns>How many previews were rewritten (0 when the rebuild had run on an earlier start).</returns>
    /// <exception cref="SqliteException">A read or write failed (lock timeout, disk full); nothing is changed, and the next start retries.</exception>
    private static int RebuildShortPreviews(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        using (var flag = Command(connection, "INSERT OR IGNORE INTO meta (key, value) VALUES ($key, '1');"))
        {
            flag.Parameters.AddWithValue("$key", LongPreviewsKey);

            // Zero rows inserted = already done on an earlier start.
            if (flag.ExecuteNonQuery() == 0)
            {
                return 0;
            }
        }

        // Texts, formatted texts and links: their preview is BuildTextPreview's. A whitespace-only text never ends with "…".
        int rebuilt = RebuildPreviews(
            connection,
            $"SELECT id FROM clips WHERE kind IN ({(int)ClipKind.Text}, {(int)ClipKind.RichText}, {(int)ClipKind.Link}) AND substr(preview, -1) = '…';",
            "SELECT preview, substr(search_text, 1, $head) FROM clips WHERE id = $id;",
            "UPDATE clips SET preview = $preview WHERE id = $id;",
            reader => reader.IsDBNull(1) || reader.GetString(1) is not { Length: > 0 } text ? null : ContentClassifier.BuildTextPreview(text));

        // File lists with their "+N more" line: the names come from the list itself (the indexed text may stop mid-path).
        rebuilt += RebuildPreviews(
            connection,
            $"SELECT id FROM clips WHERE kind = {(int)ClipKind.Files} AND preview LIKE '%more';",
            $"SELECT c.preview, f.data FROM clips c JOIN clip_formats f ON f.clip_id = c.id AND f.name = '{ClipFormatNames.HDrop}' WHERE c.id = $id;",
            "UPDATE clips SET preview = $preview WHERE id = $id;",
            reader => reader.IsDBNull(1) || DropFilesCodec.Decode(reader.GetFieldValue<byte[]>(1)) is not { Count: > 0 } paths
                ? null
                : ContentClassifier.DescribeFiles(paths));

        // Archived prompts keep their whole text: the preview is BuildTextPreview's of it, as when it was stored.
        rebuilt += RebuildPreviews(
            connection,
            "SELECT id FROM prompts WHERE substr(preview, -1) = '…';",
            "SELECT preview, substr(text, 1, $head) FROM prompts WHERE id = $id;",
            "UPDATE prompts SET preview = $preview WHERE id = $id;",
            reader => reader.IsDBNull(1) || reader.GetString(1) is not { Length: > 0 } text ? null : ContentClassifier.BuildTextPreview(text));

        transaction.Commit();
        return rebuilt;
    }

    /// <summary>
    /// One table's part of <see cref="RebuildShortPreviews"/>: lists the candidate ids, then reads, rebuilds and writes each
    /// row on its own (inside the caller's transaction).
    /// </summary>
    /// <param name="connection">Open connection inside the caller's transaction.</param>
    /// <param name="candidates">SQL listing the candidate ids (constants only).</param>
    /// <param name="read">SQL reading one row by <c>$id</c>: column 0 the stored preview, column 1 the source to rebuild it from; may use <c>$head</c>.</param>
    /// <param name="write">SQL writing <c>$preview</c> to the row <c>$id</c>.</param>
    /// <param name="rebuild">The new preview from the read row, or <see langword="null"/> to leave the row alone.</param>
    /// <returns>How many rows were rewritten.</returns>
    /// <exception cref="SqliteException">A read or write failed; the caller's transaction rolls back.</exception>
    private static int RebuildPreviews(SqliteConnection connection, string candidates, string read, string write, Func<SqliteDataReader, string?> rebuild)
    {
        var ids = new List<long>();
        using (var list = Command(connection, candidates))
        using (var reader = list.ExecuteReader())
        {
            while (reader.Read())
            {
                ids.Add(reader.GetInt64(0));
            }
        }

        int rewritten = 0;
        using var select = Command(connection, read);
        var selectId = select.Parameters.Add("$id", SqliteType.Integer);

        // Twice the cap plus one: the classifier looks at twice the cap, and the one more tells it the text goes on.
        select.Parameters.AddWithValue("$head", (ContentClassifier.PreviewMaxChars * 2) + 1);
        using var update = Command(connection, write);
        var updateId = update.Parameters.Add("$id", SqliteType.Integer);
        var updatePreview = update.Parameters.Add("$preview", SqliteType.Text);
        foreach (long id in ids)
        {
            selectId.Value = id;
            string? preview;
            string stored;
            using (var reader = select.ExecuteReader())
            {
                if (!reader.Read())
                {
                    continue;
                }

                stored = reader.GetString(0);
                preview = rebuild(reader);
            }

            if (preview is null || preview == stored)
            {
                continue;
            }

            updateId.Value = id;
            updatePreview.Value = preview;
            update.ExecuteNonQuery();
            rewritten++;
        }

        return rewritten;
    }

    /// <summary>
    /// Adds the "Forget forever" table when missing (additive and unversioned like the groups, see the class
    /// remarks).
    /// </summary>
    /// <remarks>Idempotent. Runs inside the caller's migration transaction.</remarks>
    /// <param name="connection">Open connection inside the migration transaction.</param>
    private static void EnsureForgottenSchema(SqliteConnection connection) => Execute(connection, SchemaForgotten);

    /// <summary>
    /// Adds the groups objects when missing (see the class remarks for why this is additive and unversioned):
    /// the <c>groups</c> and <c>clip_groups</c> tables and the nullable <c>clips.retain_from_utc</c> column.
    /// </summary>
    /// <remarks>Idempotent. Runs inside the caller's migration transaction, so a failure leaves nothing half-added.</remarks>
    /// <param name="connection">Open connection inside the migration transaction.</param>
    private static void EnsureGroupsSchema(SqliteConnection connection)
    {
        Execute(connection, SchemaGroups);

        // ADD COLUMN has no IF NOT EXISTS: look first. A nullable column without a default is a metadata-only
        // change in SQLite (no table rewrite), so this is instant even on a large history.
        bool hasColumn = false;
        using (var columns = Command(connection, "SELECT 1 FROM pragma_table_info('clips') WHERE name = 'retain_from_utc';"))
        {
            hasColumn = columns.ExecuteScalar() is not null;
        }

        if (!hasColumn)
        {
            Execute(connection, "ALTER TABLE clips ADD COLUMN retain_from_utc INTEGER;");
        }
    }

    /// <summary>
    /// Encrypts the existing plaintext database in place with this store's key (<c>PRAGMA rekey</c>).
    /// </summary>
    /// <remarks>
    /// SQLite3MC cannot rekey a WAL-mode database, so the WAL is checkpointed away by switching to a rollback
    /// journal first; <see cref="InitializeSchema"/> switches back to WAL afterwards. The rekey rewrites every
    /// page inside one transaction, so a crash midway leaves the (still plaintext) file intact and the next
    /// start simply retries. A private, unpooled connection is used so no plaintext handle outlives it.
    /// </remarks>
    /// <exception cref="IOException">Another connection still has the database open, so WAL cannot be left.</exception>
    /// <exception cref="SqliteException">The file is locked or the rewrite failed.</exception>
    private void EncryptPlaintextDatabase()
    {
        var plaintext = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
            DefaultTimeout = 30,
        }.ToString();

        using var connection = new SqliteConnection(plaintext);
        connection.Open();

        // Leaving WAL needs every other connection closed; SQLite then silently keeps "wal" instead of
        // failing, and the rekey below would fail with a far less helpful message.
        var mode = Scalar(connection, "PRAGMA journal_mode = DELETE;") as string;
        if (!string.Equals(mode, "delete", StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException($"The plaintext history '{DatabasePath}' is in use by another connection and cannot be encrypted (journal mode stayed '{mode}').");
        }


        // PRAGMA takes no parameters; quote() produces the same literal Microsoft.Data.Sqlite uses for
        // PRAGMA key, so the rekeyed file opens with the Password in connectionString.
        using var quote = Command(connection, "SELECT quote($p);");
        quote.Parameters.AddWithValue("$p", passphrase);
        Execute(connection, $"PRAGMA rekey = {(string)quote.ExecuteScalar()!};");
    }

    /// <summary>
    /// Stores a capture: inserts new content, or merges into the existing row with the same content hash.
    /// </summary>
    /// <remarks>
    /// Merge semantics depend on <paramref name="bumpIfExists"/>:
    /// <list type="bullet">
    /// <item><see langword="true"/> (live copy): the existing row moves to the top (recency, use count),
    /// takes the new source app, and its formats are <b>replaced</b> by this capture's — paste replays what the
    /// user copied most recently.</item>
    /// <item><see langword="false"/> (import): the existing row is left untouched except that a requested
    /// pin is added. Imported content that the user deleted (tombstone) or that predates the last
    /// "clear history" is skipped entirely. The history service requests a pin of Windows' own history only the first
    /// time it brings that pin over (<see cref="Services.WindowsPinLedger"/>): Windows keeps its pins for good, and this
    /// rule alone re-pinned an entry the user had unpinned at every start.</item>
    /// </list>
    /// A live copy removes any tombstone for its hash: copying something again is explicit consent to keep it.
    /// <see cref="ClipOrigin.ShareX"/> is the hybrid. The caller bumps its duplicates (it is a new
    /// screenshot), but it never lifts a tombstone and is skipped when older than the last clear, because the
    /// startup catch-up can rediscover a screenshot file the user deleted from history. So is
    /// <see cref="ClipOrigin.WindowsScreenshot"/> (Snipping Tool's and Win+PrtScn's files), for the same reason.
    /// <see cref="ClipOrigin.RunDialog"/> lifts tombstones like a live copy: a rescan reports only runs newer
    /// than its snapshot of Windows' Run history, so it is always a new run — the old list that could bring a
    /// deleted command back arrives as <see cref="ClipOrigin.RunDialogHistory"/>, an import.
    /// <see cref="ClipOrigin.Everything"/> lifts tombstones too: such a row is only ever written because the user
    /// pasted, copied or kept that file in the panel's Everything tab. So do <see cref="ClipOrigin.PowerShell"/> and
    /// <see cref="ClipOrigin.Cmd"/>, for the same reason (a command pasted, copied or kept in a shell tab).
    /// <para>
    /// Both Win+R origins also set <c>run_last_utc</c> to the capture time (never moving it back), on a new row,
    /// a bumped one, and an existing row an import leaves otherwise untouched — the Run tab then lists the
    /// entry whatever its origin. Other origins keep the run time a row already has.
    /// </para>
    /// <para>
    /// A capture's <see cref="ClipCapture.File"/> (a screenshot's file and its details) goes into a new row; a bump replaces
    /// the row's file as a whole with it, and keeps the row's file when the capture has none — ShareX and Snipping Tool also
    /// copy the picture, and the order of that copy and the file is not fixed. An import (no bump) adds a file only to a row
    /// that has none.
    /// </para>
    /// <para>
    /// Every merge into an existing row, a bump or an import that changes nothing visible, ends a tracked document's sole hold
    /// on that row (CLAUDE.md §2.41, <see cref="DisownEntry"/>): the row then holds this capture's content as well, so the
    /// document's next change becomes a new copy instead of rewriting it. A Notepad++ tab's text copied by the user is the
    /// case this exists for.
    /// </para>
    /// </remarks>
    /// <param name="capture">The raw capture (formats, time, source, origin, pin request, the file it was read from).</param>
    /// <param name="classified">Its classification from <see cref="ContentClassifier.Classify"/>.</param>
    /// <param name="image">Image analysis for image clips (dimensions, thumbnail); may be <see langword="null"/>.</param>
    /// <param name="bumpIfExists">Whether a duplicate should be treated as a fresh copy (see remarks).</param>
    /// <returns>The result, or <see langword="null"/> when an import was skipped (tombstoned or cleared).</returns>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">The database write failed (disk full, corruption, lock timeout).</exception>
    /// <exception cref="InvalidOperationException">
    /// The row just written cannot be read back inside its own transaction (a corrupt database); nothing is changed.
    /// </exception>
    public UpsertResult? Upsert(ClipCapture capture, ClassifiedClip classified, ImageAnalysis? image, bool bumpIfExists)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(classified);

        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var result = UpsertCore(connection, capture, classified, image, bumpIfExists);
        if (result is null)
        {
            // A suppressed import: UpsertCore wrote nothing (it checks before any write for origins that can be suppressed).
            transaction.Rollback();
            return null;
        }

        transaction.Commit();
        return result;
    }

    /// <summary>
    /// The body of <see cref="Upsert"/> on a connection whose transaction the caller owns, so a tracked document's new copy
    /// and its mapping commit together (<see cref="RecordDocument"/>).
    /// </summary>
    /// <param name="connection">Open connection inside the caller's transaction.</param>
    /// <param name="capture">The raw capture.</param>
    /// <param name="classified">Its classification.</param>
    /// <param name="image">Image analysis for image clips, or <see langword="null"/>.</param>
    /// <param name="bumpIfExists">Whether a duplicate is treated as a fresh copy (see <see cref="Upsert"/>).</param>
    /// <returns>
    /// The result (read inside the transaction), or <see langword="null"/> for a suppressed import — in which case nothing
    /// was written, so the caller may still commit other work of its own.
    /// </returns>
    /// <exception cref="SqliteException">A read or write failed.</exception>
    /// <exception cref="InvalidOperationException">The row just written cannot be read back inside its own transaction (a corrupt database).</exception>
    private static UpsertResult? UpsertCore(SqliteConnection connection, ClipCapture capture, ClassifiedClip classified, ImageAnalysis? image, bool bumpIfExists)
    {
        long when = capture.CapturedAtUtc.ToUnixTimeMilliseconds();
        var hash = classified.ContentHash;
        var preview = classified.Kind == ClipKind.Image ? ContentClassifier.DescribeImage(image?.Width, image?.Height) : classified.Preview;
        var formatNames = string.Join(FormatNameSeparator, capture.Formats.Select(f => f.Name));

        // A Win+R capture stamps its run time on the row (see remarks); every other origin leaves it as it is.
        long? runAt = capture.Origin is ClipOrigin.RunDialog or ClipOrigin.RunDialogHistory ? when : null;

        long? existingId = null;
        bool existingPinned = false;
        long? existingRunAt = null;
        bool existingHasFile = false;
        using (var find = Command(connection, "SELECT id, is_pinned, run_last_utc, file_path IS NOT NULL FROM clips WHERE content_hash = $hash;"))
        {
            find.Parameters.AddWithValue("$hash", hash);
            using var reader = find.ExecuteReader();
            if (reader.Read())
            {
                existingId = reader.GetInt64(0);
                existingPinned = reader.GetInt64(1) != 0;
                existingRunAt = reader.IsDBNull(2) ? null : reader.GetInt64(2);
                existingHasFile = reader.GetInt64(3) != 0;
            }
        }

        // Everything picks, shell commands and archived prompts are stored only when the user pastes, copies or keeps one
        // in the panel: as explicit as a copy. So is a file opened in Notepad++ (as explicit as copying its path), and an edit
        // saved from the panel's editor (ClipStore.Edits.cs) — the user typed it.
        if (capture.Origin is ClipOrigin.Captured or ClipOrigin.RunDialog or ClipOrigin.Everything or ClipOrigin.PowerShell or ClipOrigin.Cmd
            or ClipOrigin.ClaudeCode or ClipOrigin.Codex or ClipOrigin.NotepadPlusPlusFile or ClipOrigin.Edited)
        {
            using var untomb = Command(connection, "DELETE FROM deleted_hashes WHERE content_hash = $hash;");
            untomb.Parameters.AddWithValue("$hash", hash);
            untomb.ExecuteNonQuery();
        }
        else if (existingId is null && IsSuppressedImport(connection, hash, when))
        {
            // An import must never undo the user's explicit delete/clear. Nothing was written yet: the caller ends its
            // transaction (Upsert rolls back; RecordDocument still records the document's mapping).
            return null;
        }

        if (existingId is { } merged)
        {
            // CLAUDE.md §2.41: the row holds this capture's content now too (a copy of a Notepad++ tab, Windows' history, an
            // edit, another tab's text), so a tracked document that made it may no longer rewrite it in place: its next
            // change becomes a new copy. Done for an import that changes nothing visible as well, since it holds the content
            // all the same.
            DisownEntry(connection, merged);
        }

        bool isNew = false;
        bool changed = false;
        long id;
        if (existingId is null)
        {
            using var insert = Command(connection,
                """
                INSERT INTO clips (kind, preview, search_text, content_hash, created_utc, last_used_utc, use_count,
                                   is_pinned, pinned_utc, origin, source_app_name, source_app_path, size_bytes,
                                   format_names, image_width, image_height, thumbnail, path_count, run_last_utc,
                                   source_title, file_path, file_size, file_created_utc, file_modified_utc, file_format)
                VALUES ($kind, $preview, $search, $hash, $when, $when, 1, $pinned, $pinnedUtc, $origin, $srcName,
                        $srcPath, $size, $formats, $width, $height, $thumb, $paths, $run, $title,
                        $filePath, $fileSize, $fileCreated, $fileModified, $fileFormat)
                RETURNING id;
                """);
            AddSourceFileParameters(insert, capture.File);
            insert.Parameters.AddWithValue("$kind", (int)classified.Kind);
            insert.Parameters.AddWithValue("$paths", classified.PathCount);
            insert.Parameters.AddWithValue("$run", (object?)runAt ?? DBNull.Value);
            insert.Parameters.AddWithValue("$title", (object?)capture.SourceTitle ?? DBNull.Value);
            insert.Parameters.AddWithValue("$preview", preview);
            insert.Parameters.AddWithValue("$search", classified.SearchText);
            insert.Parameters.AddWithValue("$hash", hash);
            insert.Parameters.AddWithValue("$when", when);
            insert.Parameters.AddWithValue("$pinned", capture.Pin ? 1 : 0);
            insert.Parameters.AddWithValue("$pinnedUtc", capture.Pin ? when : DBNull.Value);
            insert.Parameters.AddWithValue("$origin", (int)capture.Origin);
            insert.Parameters.AddWithValue("$srcName", (object?)capture.Source?.DisplayName ?? DBNull.Value);
            insert.Parameters.AddWithValue("$srcPath", (object?)capture.Source?.ExecutablePath ?? DBNull.Value);
            insert.Parameters.AddWithValue("$size", capture.TotalBytes);
            insert.Parameters.AddWithValue("$formats", formatNames);
            insert.Parameters.AddWithValue("$width", (object?)image?.Width ?? DBNull.Value);
            insert.Parameters.AddWithValue("$height", (object?)image?.Height ?? DBNull.Value);
            insert.Parameters.Add("$thumb", SqliteType.Blob).Value = (object?)image?.ThumbnailPng ?? DBNull.Value;
            id = (long)insert.ExecuteScalar()!;
            InsertFormats(connection, id, capture.Formats);
            isNew = changed = true;
        }
        else if (bumpIfExists)
        {
            id = existingId.Value;
            using var update = Command(connection,
                """
                UPDATE clips SET
                    kind = $kind, preview = $preview, search_text = $search, path_count = $paths,
                    last_used_utc = max(last_used_utc, $when), use_count = use_count + 1,
                    is_pinned = max(is_pinned, $pinned),
                    pinned_utc = CASE WHEN $pinned = 1 THEN coalesce(pinned_utc, $when) ELSE pinned_utc END,
                    source_app_name = coalesce($srcName, source_app_name),
                    source_app_path = coalesce($srcPath, source_app_path),
                    size_bytes = $size, format_names = $formats,
                    image_width = coalesce($width, image_width), image_height = coalesce($height, image_height),
                    thumbnail = coalesce($thumb, thumbnail),
                    run_last_utc = CASE WHEN $run IS NULL THEN run_last_utc ELSE max(coalesce(run_last_utc, 0), $run) END,
                    source_title = coalesce($title, source_title),
                    file_path = coalesce($filePath, file_path),
                    file_size = CASE WHEN $filePath IS NULL THEN file_size ELSE $fileSize END,
                    file_created_utc = CASE WHEN $filePath IS NULL THEN file_created_utc ELSE $fileCreated END,
                    file_modified_utc = CASE WHEN $filePath IS NULL THEN file_modified_utc ELSE $fileModified END,
                    file_format = CASE WHEN $filePath IS NULL THEN file_format ELSE $fileFormat END
                WHERE id = $id;
                """);

            // A new file replaces the earlier one as a whole (never a path with another file's dates); none keeps it as it is.
            AddSourceFileParameters(update, capture.File);
            update.Parameters.AddWithValue("$kind", (int)classified.Kind);
            update.Parameters.AddWithValue("$paths", classified.PathCount);
            update.Parameters.AddWithValue("$run", (object?)runAt ?? DBNull.Value);
            update.Parameters.AddWithValue("$title", (object?)capture.SourceTitle ?? DBNull.Value);
            update.Parameters.AddWithValue("$preview", preview);
            update.Parameters.AddWithValue("$search", classified.SearchText);
            update.Parameters.AddWithValue("$when", when);
            update.Parameters.AddWithValue("$pinned", capture.Pin ? 1 : 0);
            update.Parameters.AddWithValue("$srcName", (object?)capture.Source?.DisplayName ?? DBNull.Value);
            update.Parameters.AddWithValue("$srcPath", (object?)capture.Source?.ExecutablePath ?? DBNull.Value);
            update.Parameters.AddWithValue("$size", capture.TotalBytes);
            update.Parameters.AddWithValue("$formats", formatNames);
            update.Parameters.AddWithValue("$width", (object?)image?.Width ?? DBNull.Value);
            update.Parameters.AddWithValue("$height", (object?)image?.Height ?? DBNull.Value);
            update.Parameters.Add("$thumb", SqliteType.Blob).Value = (object?)image?.ThumbnailPng ?? DBNull.Value;
            update.Parameters.AddWithValue("$id", id);
            update.ExecuteNonQuery();

            // Latest copy wins: replay exactly what the user copied most recently.
            using (var clear = Command(connection, "DELETE FROM clip_formats WHERE clip_id = $id;"))
            {
                clear.Parameters.AddWithValue("$id", id);
                clear.ExecuteNonQuery();
            }

            InsertFormats(connection, id, capture.Formats);
            changed = true;
        }
        else
        {
            id = existingId.Value;
            if (capture.Pin && !existingPinned)
            {
                using var pin = Command(connection, "UPDATE clips SET is_pinned = 1, pinned_utc = coalesce(pinned_utc, $when) WHERE id = $id;");
                pin.Parameters.AddWithValue("$when", when);
                pin.Parameters.AddWithValue("$id", id);
                pin.ExecuteNonQuery();
                changed = true;
            }

            // An imported Win+R command already in history (copied before, or recorded by an earlier activation)
            // joins the Run tab, but keeps its place in the list: an import never reorders.
            if (runAt is { } run && (existingRunAt is null || existingRunAt < run))
            {
                using var mark = Command(connection, "UPDATE clips SET run_last_utc = $run WHERE id = $id;");
                mark.Parameters.AddWithValue("$run", run);
                mark.Parameters.AddWithValue("$id", id);
                mark.ExecuteNonQuery();
                changed = true;
            }

            // An import that knows the file of content already in history fills in what was missing, without reordering;
            // a file the row already has is the user's newer one and stays.
            if (capture.File is not null && !existingHasFile)
            {
                changed |= WriteSourceFile(connection, id, capture.File, onlyIfMissing: true);
            }
        }

        // Read inside the caller's transaction: the connection sees its own uncommitted rows.
        var entry = GetEntry(connection, id) ?? throw new InvalidOperationException($"Clip {id} vanished inside its own transaction.");
        return new UpsertResult(entry, isNew, changed);
    }

    /// <summary>
    /// Returns one page of history.
    /// </summary>
    /// <param name="query">Search text, filter, ordering and paging.</param>
    /// <returns>The matching entries (possibly empty), without payloads.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is <see langword="null"/>.</exception>
    /// <exception cref="SearchPatternException">The query is a regular expression (<see cref="SearchOptions.Regex"/>) that does not parse.</exception>
    /// <exception cref="SearchTooSlowException">The regular expression needs the backtracking engine and ran out of time on an entry.</exception>
    /// <exception cref="SqliteException">The read failed.</exception>
    public IReadOnlyList<ClipEntry> Query(ClipQuery query) => Query(query, CancellationToken.None);

    /// <summary>
    /// Returns one page of history; a search with <see cref="ClipQuery.SearchOptions"/> can be stopped mid-scan.
    /// </summary>
    /// <remarks>
    /// With toggles, the index only narrows the candidates (<see cref="SearchQueryBuilder.BuildPrefilter"/>) and a SQL
    /// function runs <see cref="SearchMatcher.IsMatch"/> on each one, as the last predicate: SQLite still orders, pages
    /// and stops at <see cref="ClipQuery.Limit"/> itself, and only keeps the small entry columns of matches in memory.
    /// The function is registered on this query's own connection — Microsoft.Data.Sqlite drops it when the connection
    /// goes back to the pool (verified), so no other query can call a stale matcher. The token is honored inside that
    /// function only; the classic search is a single index lookup with nothing worth stopping.
    /// <para>
    /// A search also finds a card by its title (CLAUDE.md §2.73): every word in the text, or every word in the title, each
    /// tested with the toggles (the classic search's words without them). The titled cards are read through their partial
    /// index, never by scanning the table, and join the index's hits in one list of row ids, so the classic search still
    /// starts from the index.
    /// </para>
    /// <para>
    /// With <see cref="ClipQuery.TitleMatchesOnly"/> (the panel's rule, the owner's choice of 2026-12-07) the titled cards of the
    /// slice are asked first (<see cref="AnyTitleMatches"/>): when one's title matches, the page lists only such cards, from
    /// the titled cards' ids alone, and no text is tested or read.
    /// </para>
    /// <para>
    /// A FUZZ search (<see cref="SearchOptions.Fuzzy"/>; CLAUDE.md §2.78) takes another path: no index, every entry of the
    /// slice matched, the page ordered by how well each matched (see <c>QueryFuzzy</c> in ClipStore.Fuzzy.cs).
    /// </para>
    /// </remarks>
    /// <param name="query">Search text and toggles, filter, ordering and paging.</param>
    /// <param name="cancellationToken">Stops a toggled search, or the look at the titles, at the next entry it would test (e.g. superseded while typing).</param>
    /// <returns>The matching entries (possibly empty), without payloads.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is <see langword="null"/>.</exception>
    /// <exception cref="SearchPatternException">The query is a regular expression (<see cref="SearchOptions.Regex"/>) that does not parse.</exception>
    /// <exception cref="SearchTooSlowException">The regular expression needs the backtracking engine and ran out of time on an entry.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled during a toggled search.</exception>
    /// <exception cref="SqliteException">The read failed.</exception>
    public IReadOnlyList<ClipEntry> Query(ClipQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // Compiled before the connection opens: a pattern that does not parse fails here, never halfway into a scan.
        var matcher = query.SearchOptions == SearchOptions.None
            ? null
            : SearchMatcher.Create(query.SearchText, query.SearchOptions, query.SearchAlternates);

        // FUZZ forgives spelling, so the index cannot narrow it and the order is its own: a path of its own.
        if (matcher is { IsFuzzy: true })
        {
            return QueryFuzzy(query, matcher, cancellationToken);
        }

        // A search also finds a card by the title the user gave it (CLAUDE.md §2.73), word for word like its text, with the
        // same toggles (without toggles, the classic search's words): compiled here for the same reason.
        var titleMatcher = matcher ?? SearchMatcher.Create(query.SearchText, SearchOptions.None);
        if (titleMatcher is null && !query.LargestFirst)
        {
            // What the panel shows, and loads anew after every copy: a page of a tab, with nothing to search for.
            return QueryPage(query);
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        var sql = new StringBuilder($"SELECT {EntryColumns} FROM clips c");
        var predicates = new List<string>();

        // The matchers run inside SQLite, which carries only an exception's message back (as a generic error 1): the
        // functions keep the exception itself, so the caller sees a cancellation as a cancellation and a slow pattern as
        // SearchTooSlowException. Registered first: the look at the titles below already calls the title's.
        Exception? matchFailure = null;
        if (titleMatcher is not null)
        {
            connection.CreateFunction<string?, bool>(TitleMatchFunction, title =>
            {
                try
                {
                    return titleMatcher.IsMatch(title, cancellationToken);
                }
                catch (Exception ex) when (ex is OperationCanceledException or SearchTooSlowException)
                {
                    matchFailure = ex;
                    throw;
                }
            });
        }

        // The panel's rule (ClipQuery.TitleMatchesOnly): the cards found by their title, alone, while the slice has any.
        bool titlesOnly = false;
        try
        {
            titlesOnly = query.TitleMatchesOnly && titleMatcher is not null && AnyTitleMatches(connection, query);
        }
        catch (SqliteException) when (matchFailure is not null)
        {
            ExceptionDispatchInfo.Throw(matchFailure);
        }

        if (titlesOnly)
        {
            // Every card listed is found by its title: the titled cards' ids drive the query (the partial index), and no
            // card's text is tested, nor read.
            predicates.Add(TitledSet);
            AddSliceConditions(command, query, predicates);
        }
        else
        {
            // The index answers the classic search on its own; with toggles it only narrows what the matcher must test.
            var (fts, likes, folded) = matcher is null
                ? SearchQueryBuilder.Build(query.SearchText)
                : SearchQueryBuilder.BuildPrefilter(query.SearchText, query.SearchOptions);
            if (fts is not null)
            {
                // The index's hits and the titled cards whose title matches: one list of row ids that still drives the query
                // (a compound subquery inside one IN, so SQLite never falls back to scanning every row because of an OR).
                predicates.Add(titleMatcher is null
                    ? "c.id IN (SELECT rowid FROM clips_fts WHERE clips_fts MATCH $fts)"
                    : $"c.id IN (SELECT rowid FROM clips_fts WHERE clips_fts MATCH $fts UNION {TitledIds})");
                command.Parameters.AddWithValue("$fts", fts);
            }

            // The text's other checks (short words, then the matcher, below): a card whose title matches needs none of them.
            var textChecks = new List<string>();
            for (int i = 0; i < likes.Count; i++)
            {
                textChecks.Add($"c.search_text LIKE $like{i} ESCAPE '{SearchQueryBuilder.LikeEscape}'");
                command.Parameters.AddWithValue($"$like{i}", likes[i]);
            }

            AddFoldedTerms(command, "c.search_text", folded, textChecks);
            AddSliceConditions(command, query, predicates);

            // Last, so every cheaper predicate above has narrowed the rows before a text is tested.
            if (matcher is not null)
            {
                connection.CreateFunction<string?, bool>(SearchMatchFunction, text =>
                {
                    try
                    {
                        return matcher.IsMatch(text, cancellationToken);
                    }
                    catch (Exception ex) when (ex is OperationCanceledException or SearchTooSlowException)
                    {
                        // As for the title above: SQLite would carry only the message back.
                        matchFailure = ex;
                        throw;
                    }
                });
                textChecks.Add($"{SearchMatchFunction}(c.search_text)");
            }

            if (titleMatcher is not null)
            {
                // Every word in the text (the index above, these checks), or every word in the title: (F ∪ T) ∧ (C ∨ T) is
                // F ∧ C or T. With nothing but long words the index's list above is the whole test.
                if (textChecks.Count > 0)
                {
                    predicates.Add($"(({string.Join(" AND ", textChecks)}) OR {TitledSet})");
                }
            }
            else
            {
                predicates.AddRange(textChecks);
            }
        }

        if (predicates.Count > 0)
        {
            sql.Append(" WHERE ").AppendJoin(" AND ", predicates);
        }

        sql.Append(
            query.LargestFirst ? " ORDER BY c.size_bytes DESC, c.last_used_utc DESC, c.id DESC"
            : query.PinnedFirst ? " ORDER BY c.is_pinned DESC, c.last_used_utc DESC, c.id DESC"
            : " ORDER BY c.last_used_utc DESC, c.id DESC");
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
                result.Add(ReadEntry(reader, foundByTitle: titlesOnly));
            }
        }
        catch (SqliteException) when (matchFailure is not null)
        {
            ExceptionDispatchInfo.Throw(matchFailure);
        }

        return result;
    }

    /// <summary>
    /// Reads a page of a list without a search (<see cref="PageSql"/>). The panel does it after every copy, also while it is
    /// closed, for the tab it was left on.
    /// </summary>
    /// <param name="query">The query; its search text is blank.</param>
    /// <returns>The entries.</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    private List<ClipEntry> QueryPage(ClipQuery query)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = PageSql(command, query);
        var page = new List<ClipEntry>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            page.Add(ReadEntry(reader, foundByTitle: false));
        }

        return page;
    }

    /// <summary>
    /// The query for a page of a list without a search: first which entries are on it, through an index that has the tab's
    /// entries newest first, then those entries and no others.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Two stretches.</b> The pins and the rest are looked up on their own, each newest first, as far as the page reaches,
    /// and put together in the order asked for. So one index per tab does for both orders, pins first or among the rest, and
    /// the few pins never lead SQLite through a tab's thousands.
    /// </para>
    /// <para>
    /// <b>Why SQLite is told which way to go.</b> Left to itself it goes by <c>is_pinned</c> through every entry newest first
    /// and reads each to see whether it is one of the tab's, which is right for a tab most entries are in and wrong for the
    /// others: with 100,000 entries the Text tab took 0.7 s and ShareX's 0.5 s, after every copy (2026-12-23). The plus sign
    /// takes <c>is_pinned</c> away from its choice, and what is left is the tab's own index. <c>INDEXED BY</c> is only for the
    /// one index every history has.
    /// </para>
    /// </remarks>
    /// <param name="command">The command the conditions' parameters are bound on.</param>
    /// <param name="query">The query.</param>
    /// <returns>The SQL.</returns>
    internal static string PageSql(SqliteCommand command, ClipQuery query)
    {
        var conditions = new List<string>();
        AddSliceConditions(command, query, conditions);
        string slice = string.Concat(conditions.Select(condition => $" AND {condition}"));
        long limit = Math.Clamp(query.Limit, 1, 1000), offset = Math.Max(0, query.Offset);
        command.Parameters.AddWithValue("$limit", limit);
        command.Parameters.AddWithValue("$offset", offset);
        command.Parameters.AddWithValue("$until", offset + limit);

        const string found = "SELECT c.id, c.is_pinned, c.last_used_utc FROM clips c";
        const string newest = "ORDER BY c.last_used_utc DESC, c.id DESC LIMIT $until";
        string pins = $"{found} INDEXED BY ix_clips_recency WHERE c.is_pinned = 1{slice} {newest}";
        string rest = HasOwnIndex(query.Filter)
            ? $"{found} WHERE +c.is_pinned = 0{slice} {newest}"
            : $"{found} INDEXED BY ix_clips_recency WHERE c.is_pinned = 0{slice} {newest}";
        string ids = query.Filter == ClipFilter.Pinned ? pins : $"SELECT * FROM ({pins}) UNION ALL SELECT * FROM ({rest})";
        string order = query.PinnedFirst ? "is_pinned DESC, last_used_utc DESC, id DESC" : "last_used_utc DESC, id DESC";
        return $"SELECT {EntryColumns} FROM clips c WHERE c.id IN (SELECT id FROM ({ids}) ORDER BY {order} LIMIT $limit OFFSET $offset) ORDER BY {order};";
    }

    /// <summary>
    /// Whether an index lists a tab's entries newest first and nothing else, or little else: every tab but those that nearly
    /// every entry is in, which are found quickest by going through all of them.
    /// </summary>
    /// <param name="filter">The tab.</param>
    /// <returns>Whether one does.</returns>
    private static bool HasOwnIndex(ClipFilter filter) =>
        filter is ClipFilter.Images or ClipFilter.Links or ClipFilter.Files or ClipFilter.Run || AppTabs.Contains(filter);

    /// <summary>
    /// Adds the conditions that pick a query's slice of the history apart from its search: the tab's filter, the time, the
    /// groups shown and the rows of hidden tabs. Shared by the usual search and FUZZ's (ClipStore.Fuzzy.cs), so the two can
    /// never list different slices.
    /// </summary>
    /// <param name="command">The command the conditions' parameters are bound on.</param>
    /// <param name="query">The query.</param>
    /// <param name="predicates">The query's predicates, over <c>clips c</c>; the conditions are appended in this order.</param>
    private static void AddSliceConditions(SqliteCommand command, ClipQuery query, List<string> predicates)
    {
        var filter = FilterPredicate(query.Filter);
        if (filter is not null)
        {
            predicates.Add(filter);
        }

        if (query.UsedSince is { } since)
        {
            predicates.Add("c.last_used_utc >= $since");
            command.Parameters.AddWithValue("$since", since.ToUnixTimeMilliseconds());
        }

        // Several selected groups are merged: EXISTS rather than a join, so an entry in two of them is one row, and the
        // ORDER BY interleaves them by recency like any other page (never group by group).
        if (query.GroupIds is { Count: > 0 } groupIds)
        {
            predicates.Add($"EXISTS (SELECT 1 FROM clip_groups cg WHERE cg.clip_id = c.id AND cg.group_id IN ({BindIds(command, "$group", groupIds)}))");
        }

        // The rows of tabs hidden with their rows: left out, unless the entry is in a group.
        if (HiddenRowsCondition(query.HiddenRows) is { } hiddenRows)
        {
            predicates.Add($"NOT {hiddenRows}");
        }
    }

    /// <summary>
    /// Returns the indexed search text of the most recently used entries, for regular-expression scans
    /// that the trigram index cannot answer (the command line's <c>grep</c>).
    /// </summary>
    /// <remarks>
    /// The search text is the entry's full text (or its file paths) cut at
    /// <see cref="ContentClassifier.SearchMaxChars"/>; callers that must see past the cap reload the
    /// payload when a text is exactly that long. Images carry no text and are skipped here.
    /// </remarks>
    /// <param name="filter">The slice to scan.</param>
    /// <param name="limit">Most recent entries to return, clamped to 1–100,000.</param>
    /// <returns>(Id, Text) pairs, most recently used first.</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public IReadOnlyList<(long Id, string Text)> GetSearchTexts(ClipFilter filter, int limit)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        var predicate = FilterPredicate(filter);
        command.CommandText =
            $"SELECT c.id, c.search_text FROM clips c WHERE c.search_text <> ''{(predicate is null ? string.Empty : " AND " + predicate)} " +
            "ORDER BY c.last_used_utc DESC, c.id DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 100_000));
        var result = new List<(long, string)>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add((reader.GetInt64(0), reader.GetString(1)));
        }

        return result;
    }

    /// <summary>
    /// Reads one entry.
    /// </summary>
    /// <param name="id">The entry id.</param>
    /// <returns>The entry, or <see langword="null"/> when it does not exist (e.g. deleted meanwhile).</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public ClipEntry? GetEntry(long id)
    {
        using var connection = Open();
        return GetEntry(connection, id);
    }

    /// <summary>
    /// Loads the stored payloads of an entry, in replay order.
    /// </summary>
    /// <param name="id">The entry id.</param>
    /// <returns>The formats; empty when the entry does not exist.</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public IReadOnlyList<ClipFormatData> GetFormats(long id)
    {
        using var connection = Open();
        return GetFormats(connection, id);
    }

    /// <summary>
    /// Loads one payload of an entry: the first of <paramref name="names"/> that it stores, in the order the names are given
    /// (and, among payloads of one name, the first stored). Only that payload is read.
    /// </summary>
    /// <remarks>
    /// For an image the panel shows full size: an entry copied from an app can hold a PNG next to a DIB of tens of megabytes
    /// (a 4K screenshot's DIBV5 is 33 MB), and <see cref="GetFormats(long)"/> would read all of them to use one. The names
    /// are read first — they come before the payload in each row, so no overflow page is read — then the one payload.
    /// </remarks>
    /// <param name="id">The entry id.</param>
    /// <param name="names">Format names, most wanted first (e.g. <see cref="Content.ContentClassifier.PrimaryImageFormats"/>).</param>
    /// <returns>The payload, or <see langword="null"/> when the entry stores none of them or does not exist.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="names"/> is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">The read failed.</exception>
    public ClipFormatData? GetFirstFormat(long id, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        using var connection = Open();
        var stored = new List<(long Ordinal, string Name)>();
        using (var list = Command(connection, "SELECT ordinal, name FROM clip_formats WHERE clip_id = $id ORDER BY ordinal;"))
        {
            list.Parameters.AddWithValue("$id", id);
            using var reader = list.ExecuteReader();
            while (reader.Read())
            {
                stored.Add((reader.GetInt64(0), reader.GetString(1)));
            }
        }

        foreach (var name in names)
        {
            foreach (var (ordinal, storedName) in stored)
            {
                if (!string.Equals(storedName, name, StringComparison.Ordinal))
                {
                    continue;
                }

                using var read = Command(connection, "SELECT data FROM clip_formats WHERE clip_id = $id AND ordinal = $ordinal;");
                read.Parameters.AddWithValue("$id", id);
                read.Parameters.AddWithValue("$ordinal", ordinal);
                using var reader = read.ExecuteReader();

                // Deleted between the two reads (another thread's delete): the entry is gone, so is its picture.
                return reader.Read() ? new ClipFormatData(storedName, (byte[])reader.GetValue(0)) : null;
            }
        }

        return null;
    }

    /// <summary>Loads an entry's payloads through an existing connection (e.g. inside a transaction).</summary>
    /// <param name="connection">Open connection.</param>
    /// <param name="id">The entry id.</param>
    /// <returns>The formats in replay order; empty when the entry does not exist.</returns>
    private static List<ClipFormatData> GetFormats(SqliteConnection connection, long id)
    {
        using var command = Command(connection, "SELECT name, data FROM clip_formats WHERE clip_id = $id ORDER BY ordinal;");
        command.Parameters.AddWithValue("$id", id);
        var formats = new List<ClipFormatData>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            formats.Add(new ClipFormatData(reader.GetString(0), (byte[])reader.GetValue(1)));
        }

        return formats;
    }

    /// <summary>
    /// Loads an entry's PNG thumbnail.
    /// </summary>
    /// <param name="id">The entry id.</param>
    /// <returns>PNG bytes, or <see langword="null"/> when the entry has no thumbnail or does not exist.</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public byte[]? GetThumbnail(long id)
    {
        using var connection = Open();
        using var command = Command(connection, "SELECT thumbnail FROM clips WHERE id = $id;");
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() as byte[];
    }

    /// <summary>
    /// Pins or unpins an entry. Pinned entries ignore retention and survive <see cref="ClearUnpinned"/>. An unpinned entry
    /// re-enters retention with its clock reset to <paramref name="now"/>, exactly like one that leaves its last group
    /// (<see cref="RemoveFromGroup"/>): it is neither pruned at once for its old age nor moved in the list.
    /// </summary>
    /// <remarks>
    /// Until 2026-11-14 unpinning left the clock alone, so with a days limit (or a history at its item cap) an entry pinned
    /// for months was deleted at the very next copy after its unpin: "unpin" acted as "delete". Only a real unpin resets
    /// the clock; unpinning an entry that is not pinned changes nothing.
    /// </remarks>
    /// <param name="id">The entry id.</param>
    /// <param name="pinned">The new state.</param>
    /// <param name="now">Timestamp recorded as the pin time, or as the reset retention clock when the entry is unpinned.</param>
    /// <returns><see langword="true"/> when the entry exists (whether or not the state actually changed).</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    public bool SetPinned(long id, bool pinned, DateTimeOffset now)
    {
        using var connection = Open();
        return SetRowPinned(connection, id, pinned, now);
    }

    /// <summary>
    /// Pins or unpins several entries, each as <see cref="SetPinned"/> does, in one transaction: all of
    /// them or none, and one wait for the drive instead of one per entry, during which no copy is stored.
    /// </summary>
    /// <param name="ids">The entry ids; ids of entries that do not exist are skipped.</param>
    /// <param name="pinned">The new state.</param>
    /// <param name="now">Timestamp recorded as for a single entry, the same for all.</param>
    /// <returns>The entries that exist, as they are now, in the order of <paramref name="ids"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="ids"/> is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">The write failed; nothing was changed.</exception>
    public IReadOnlyList<ClipEntry> SetPinnedEach(IReadOnlyList<long> ids, bool pinned, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ids);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var changed = new List<ClipEntry>(ids.Count);
        foreach (long id in ids.Distinct())
        {
            if (SetRowPinned(connection, id, pinned, now) && GetEntry(connection, id) is { } entry)
            {
                changed.Add(entry);
            }
        }

        transaction.Commit();
        return changed;
    }

    /// <summary>Pins or unpins one entry on an open connection, inside its transaction when it has one.</summary>
    /// <param name="connection">Open connection.</param>
    /// <param name="id">The entry id.</param>
    /// <param name="pinned">The new state.</param>
    /// <param name="now">Timestamp recorded as the pin time, or as the reset retention clock when the entry is unpinned.</param>
    /// <returns><see langword="true"/> when the entry exists.</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    private static bool SetRowPinned(SqliteConnection connection, long id, bool pinned, DateTimeOffset now)
    {
        // SQLite evaluates every SET expression against the row as it was, so is_pinned in the CASE is the old state.
        using var command = Command(connection,
            """
            UPDATE clips SET is_pinned = $p,
                pinned_utc = CASE WHEN $p = 1 THEN coalesce(pinned_utc, $now) ELSE NULL END,
                retain_from_utc = CASE WHEN $p = 0 AND is_pinned = 1 THEN $now ELSE retain_from_utc END
            WHERE id = $id;
            """);
        command.Parameters.AddWithValue("$p", pinned ? 1 : 0);
        command.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// Tells whether the entry holding some content is pinned, without loading it: what the import asks before it brings a
    /// Windows pin over (<see cref="Services.WindowsPinLedger.Decide"/>).
    /// </summary>
    /// <param name="contentHash">The content hash (<see cref="ContentHasher"/>; a picture's pixel hash).</param>
    /// <returns>
    /// <see langword="true"/> or <see langword="false"/> for the entry's pin; <see langword="null"/> when no entry holds
    /// the content (never kept, deleted, or pruned).
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="contentHash"/> is <see langword="null"/> or empty.</exception>
    /// <exception cref="SqliteException">The read failed.</exception>
    public bool? FindPinnedState(string contentHash)
    {
        ArgumentException.ThrowIfNullOrEmpty(contentHash);
        using var connection = Open();
        using var command = Command(connection, "SELECT is_pinned FROM clips WHERE content_hash = $hash;");
        command.Parameters.AddWithValue("$hash", contentHash);

        // content_hash is unique, so there is one row or none; is_pinned is NOT NULL, read as a 64-bit integer.
        return command.ExecuteScalar() is long pinned ? pinned != 0 : null;
    }

    /// <summary>
    /// Marks an entry as just used (pasted from history): moves it to the top and bumps its use count.
    /// </summary>
    /// <param name="id">The entry id.</param>
    /// <param name="now">The use time.</param>
    /// <returns><see langword="true"/> when the entry exists.</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    public bool Touch(long id, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = Command(connection, "UPDATE clips SET last_used_utc = max(last_used_utc, $now), use_count = use_count + 1 WHERE id = $id;");
        command.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// Marks several entries as just used together (pasted, copied or dropped at once): they move to the top and keep the
    /// order they had in the list, whatever order they are given in. All or none of them.
    /// </summary>
    /// <remarks>
    /// The list is ordered by time, so each entry gets a time of its own, one millisecond after the other and the last one
    /// <paramref name="now"/>. They start later when another entry was used within those milliseconds, a file recorded in the
    /// middle of the same use for one: it would end up between them.
    /// </remarks>
    /// <param name="ids">The entry ids; one that no longer exists is passed over, one given twice counts once.</param>
    /// <param name="now">The use time.</param>
    /// <returns>
    /// The ids of the entries that exist, the one used longest ago first: a listener that moves them to the top in this order
    /// gets the order of the list.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="ids"/> is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">The write failed; no entry was changed.</exception>
    public IReadOnlyList<long> Touch(IReadOnlyList<long> ids, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ids);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var found = new List<(long LastUsed, long Id)>(ids.Count);
        using (var read = Command(connection, "SELECT last_used_utc FROM clips WHERE id = $id;"))
        {
            var idParameter = read.Parameters.Add("$id", SqliteType.Integer);
            foreach (long id in ids.Distinct())
            {
                idParameter.Value = id;
                if (read.ExecuteScalar() is long lastUsed)
                {
                    found.Add((lastUsed, id));
                }
            }
        }

        if (found.Count == 0)
        {
            return [];
        }

        // The list's own order from its end: by time, and by id where two times are the same.
        found.Sort();
        long last = now.ToUnixTimeMilliseconds();
        long stamp = last - (found.Count - 1);

        // Asked for pinned and other entries apart: each is one step in an index, where the newest of all would be a scan.
        using (var newest = Command(connection,
            "SELECT max(coalesce((SELECT max(last_used_utc) FROM clips WHERE is_pinned = 0), 0), coalesce((SELECT max(last_used_utc) FROM clips WHERE is_pinned = 1), 0));"))
        {
            // A time that lies ahead (the clock was set back since) is no reason to give out more of them.
            if (newest.ExecuteScalar() is long used && used <= last)
            {
                stamp = Math.Max(stamp, used + 1);
            }
        }

        using (var update = Command(connection, "UPDATE clips SET last_used_utc = max(last_used_utc, $now), use_count = use_count + 1 WHERE id = $id;"))
        {
            var nowParameter = update.Parameters.Add("$now", SqliteType.Integer);
            var idParameter = update.Parameters.Add("$id", SqliteType.Integer);
            foreach (var (_, id) in found)
            {
                nowParameter.Value = stamp++;
                idParameter.Value = id;
                update.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        return [.. found.Select(entry => entry.Id)];
    }

    /// <summary>
    /// Deletes an entry and tombstones its content hash so imports from Windows' history cannot bring it back.
    /// </summary>
    /// <param name="id">The entry id.</param>
    /// <param name="now">Tombstone timestamp (tombstones expire after 30 days).</param>
    /// <returns><see langword="true"/> when something was deleted.</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    public bool Delete(long id, DateTimeOffset now)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        if (!DeleteRow(connection, id, now))
        {
            return false;
        }

        transaction.Commit();
        return true;
    }

    /// <summary>
    /// Deletes several entries, each as <see cref="Delete"/> does, in one transaction: all of them or none,
    /// and one wait for the drive instead of one per entry, during which no copy is stored.
    /// </summary>
    /// <param name="ids">The entry ids; ids of entries that do not exist are skipped.</param>
    /// <param name="now">Tombstone timestamp, the same for all.</param>
    /// <returns>The ids of the entries that were deleted, in the order of <paramref name="ids"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="ids"/> is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">The write failed; nothing was deleted.</exception>
    public IReadOnlyList<long> DeleteEach(IReadOnlyList<long> ids, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ids);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var deleted = new List<long>(ids.Count);
        foreach (long id in ids)
        {
            if (DeleteRow(connection, id, now))
            {
                deleted.Add(id);
            }
        }

        transaction.Commit();
        return deleted;
    }

    /// <summary>Deletes one entry and tombstones its content, inside the caller's transaction: both must be stored or neither.</summary>
    /// <param name="connection">Open connection, in a transaction.</param>
    /// <param name="id">The entry id.</param>
    /// <param name="now">Tombstone timestamp.</param>
    /// <returns><see langword="true"/> when the entry existed.</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    private static bool DeleteRow(SqliteConnection connection, long id, DateTimeOffset now)
    {
        string? hash;
        using (var delete = Command(connection, "DELETE FROM clips WHERE id = $id RETURNING content_hash;"))
        {
            delete.Parameters.AddWithValue("$id", id);
            hash = delete.ExecuteScalar() as string;
        }

        if (hash is null)
        {
            return false;
        }

        using (var tomb = Command(connection, "INSERT OR REPLACE INTO deleted_hashes (content_hash, deleted_utc) VALUES ($hash, $now);"))
        {
            tomb.Parameters.AddWithValue("$hash", hash);
            tomb.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
            tomb.ExecuteNonQuery();
        }

        return true;
    }

    /// <summary>
    /// Deletes all unpinned, ungrouped entries (the Win+V "Clear all" semantics, with groups kept like pins)
    /// and records the clear time so imports skip anything older.
    /// </summary>
    /// <param name="now">The clear time.</param>
    /// <returns>Number of entries deleted.</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    public int ClearUnpinned(DateTimeOffset now) => Clear($"DELETE FROM clips WHERE {Unprotected};", now);

    /// <summary>
    /// Deletes every entry including pinned and grouped ones, and records the clear time. The groups
    /// themselves stay (empty): they are the user's organization, not history.
    /// </summary>
    /// <param name="now">The clear time.</param>
    /// <returns>Number of entries deleted.</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    public int ClearAll(DateTimeOffset now) => Clear("DELETE FROM clips;", now);

    /// <summary>
    /// Applies retention to unprotected entries (neither pinned nor grouped): age first, then count, then
    /// total size (oldest first).
    /// </summary>
    /// <remarks>
    /// Age and order use <see cref="RetentionKey"/>: an entry that recently left its last group counts as
    /// fresh from that moment. Runs in one transaction; afterwards an incremental vacuum returns freed pages
    /// to the OS so the file actually shrinks (large images are the usual culprit). Also expires old tombstones.
    /// <see cref="PruneAndMeasure"/> does the same and also says what the size budget counts afterwards.
    /// </remarks>
    /// <param name="policy">The limits.</param>
    /// <param name="now">Reference time for the age limit.</param>
    /// <returns>Number of entries removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="policy"/> is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">The write failed.</exception>
    public int Prune(RetentionPolicy policy, DateTimeOffset now) => PruneAndMeasure(policy, now).Removed;

    /// <summary>
    /// Applies retention like <see cref="Prune"/>, and returns, besides how many entries went, what the size budget counts
    /// once they are gone: the payload of every unprotected entry. The history service watches that against the budget to
    /// warn the user before the oldest items start to go (<see cref="Services.HistoryBudgetWarnings"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Runs for every copy, so it does nothing that takes longer the more there is: the age limit asks an index for what is
    /// older than it (<c>ix_clips_retention</c>), the item limit compares a number (<see cref="CountedItemsSql"/>), and the
    /// size budget is only added up near the budget, because the file itself is never smaller than what is in it. Until
    /// 2026-12-23 a limit read every entry for every copy: over 2 s each with 100,000 of them.
    /// </para>
    /// <para>
    /// The size count is therefore only known while the policy has a size budget (<see cref="RetentionPolicy.MaxTotalBytes"/>
    /// above 0) and the history comes near it (<see cref="PruneResult.IsFarFromBudget"/>).
    /// </para>
    /// </remarks>
    /// <param name="policy">The limits.</param>
    /// <param name="now">Reference time for the age limit.</param>
    /// <returns>What was removed, and the unprotected payload left.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="policy"/> is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">The write failed.</exception>
    public PruneResult PruneAndMeasure(RetentionPolicy policy, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(policy);
        int removed = 0;
        int removedForSize = 0;
        long? countedBytes = null;
        bool farFromBudget = false;
        using var connection = Open();
        using (var transaction = connection.BeginTransaction())
        {
            if (policy.MaxAge is { } maxAge && maxAge > TimeSpan.Zero)
            {
                using var byAge = Command(connection, $"DELETE FROM clips WHERE {Unprotected} AND {RetentionKey} < $cutoff;");
                byAge.Parameters.AddWithValue("$cutoff", (now - maxAge).ToUnixTimeMilliseconds());
                removed += byAge.ExecuteNonQuery();
            }

            if (policy.MaxItems > 0 && Convert.ToInt64(Scalar(connection, CountedItemsSql)) - policy.MaxItems is > 0 and var over)
            {
                using var byCount = Command(connection, PruneOldestSql);
                byCount.Parameters.AddWithValue("$over", over);
                removed += byCount.ExecuteNonQuery();
            }

            if (policy.MaxTotalBytes > 0)
            {
                // The payloads are in the file, as they are, so they never add up to more than it. While even the file is too
                // small for a warning, or for one to be taken back, nobody needs the sum.
                farFromBudget = Services.HistoryBudgetWarnings.PercentUsed(FileBytes(connection), policy.MaxTotalBytes) < Services.HistoryBudgetWarnings.RearmPercent;
                if (!farFromBudget)
                {
                    removedForSize = PruneBySize(connection, policy.MaxTotalBytes, out long remaining);
                    removed += removedForSize;
                    countedBytes = remaining;
                }
            }

            using (var tombs = Command(connection, "DELETE FROM deleted_hashes WHERE deleted_utc < $cutoff;"))
            {
                tombs.Parameters.AddWithValue("$cutoff", (now - TombstoneLifetime).ToUnixTimeMilliseconds());
                tombs.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        if (removed > 0)
        {
            // Must run outside a transaction; frees up to all unused pages.
            Execute(connection, "PRAGMA incremental_vacuum;");
        }

        return new PruneResult(removed, removedForSize, countedBytes, farFromBudget);
    }

    /// <summary>
    /// Deletes the oldest unprotected entries, <c>$over</c> of them: from the old end of the index, so it finds them at once
    /// however many there are.
    /// </summary>
    internal const string PruneOldestSql = $"DELETE FROM clips WHERE id IN (SELECT id FROM clips WHERE {Unprotected} ORDER BY {RetentionKey} ASC, id ASC LIMIT $over);";

    /// <summary>The size of the database: every page of it, used or free. Two numbers SQLite has at hand.</summary>
    /// <param name="connection">Open connection.</param>
    /// <returns>The size in bytes; the write-ahead log beside the file is not counted.</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    private static long FileBytes(SqliteConnection connection) =>
        Convert.ToInt64(Scalar(connection, "PRAGMA page_count;")) * Convert.ToInt64(Scalar(connection, "PRAGMA page_size;"));

    /// <summary>
    /// What each retention limit has to work with right now, for Settings › History's "Now:" lines and <c>bclip status</c>:
    /// the entries the limits count (neither pinned nor grouped) and their payload, the protected ones, the entry the age
    /// limit would reach first, the largest entry, and how large the database file is.
    /// </summary>
    /// <remarks>
    /// From the indexes alone, past no stored text; the sums still go through every entry's size, so call it when a window that
    /// shows them opens or the history changed under it, never per copy. The file size comes from SQLite's page count, so no
    /// file system call. One statement, so the numbers belong together.
    /// </remarks>
    /// <returns>The numbers.</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public RetentionStats GetRetentionStats()
    {
        using var connection = Open();
        long countedItems, countedBytes, items, bytes, largest;
        DateTimeOffset? oldest;
        using (var command = Command(connection, RetentionStatsSql))
        using (var reader = command.ExecuteReader())
        {
            reader.Read();
            countedItems = reader.GetInt64(0);
            countedBytes = reader.GetInt64(1);
            items = reader.GetInt64(2);
            bytes = reader.GetInt64(3);
            oldest = reader.IsDBNull(4) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4));
            largest = reader.GetInt64(5);
        }

        // The main file only: the write-ahead log beside it is checkpointed back into it and stays small.
        return new RetentionStats(countedItems, countedBytes, items - countedItems, bytes - countedBytes, oldest, largest, FileBytes(connection));
    }

    /// <summary>
    /// The query behind <see cref="GetRetentionStats"/>: the unprotected entries and their payload, all entries and theirs, the
    /// oldest unprotected one's time, the largest entry. One way through the index of the sizes, and a look at the old end of
    /// the one the limits go by.
    /// </summary>
    internal const string RetentionStatsSql =
        "SELECT coalesce(sum(u), 0), coalesce(sum(u * size_bytes), 0), count(*), coalesce(sum(size_bytes), 0), " +
        $"(SELECT {RetentionKey} FROM clips WHERE {Unprotected} ORDER BY {RetentionKey} ASC, id ASC LIMIT 1), coalesce(max(size_bytes), 0) " +
        $"FROM (SELECT size_bytes, ({Unprotected}) AS u FROM clips);";

    /// <summary>
    /// Deletes several entries in one transaction, each tombstoned like <see cref="Delete"/> (an import from Windows' history
    /// cannot bring it back), then gives the freed pages back to the file system: <c>bclip delete</c> with several ids, the
    /// way an AI assistant frees space when the size budget fills up.
    /// </summary>
    /// <remarks>
    /// Pins and groups do not protect an entry here: naming it is the explicit request, as for <see cref="Delete"/>. The
    /// incremental vacuum makes the file shrink at once, which a one-by-one delete leaves to the next prune.
    /// </remarks>
    /// <param name="ids">The entry ids; unknown ids and repeats are skipped.</param>
    /// <param name="now">Tombstone timestamp (tombstones expire after 30 days).</param>
    /// <returns>The ids that were deleted, in the order given.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="ids"/> is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">The write failed (nothing is deleted then).</exception>
    public IReadOnlyList<long> DeleteMany(IReadOnlyList<long> ids, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var deleted = new List<long>(ids.Count);
        if (ids.Count == 0)
        {
            return deleted;
        }

        using var connection = Open();
        using (var transaction = connection.BeginTransaction())
        {
            using var delete = Command(connection, "DELETE FROM clips WHERE id = $id RETURNING content_hash;");
            var idParameter = delete.Parameters.Add("$id", SqliteType.Integer);
            using var tomb = Command(connection, "INSERT OR REPLACE INTO deleted_hashes (content_hash, deleted_utc) VALUES ($hash, $now);");
            var hashParameter = tomb.Parameters.Add("$hash", SqliteType.Text);
            tomb.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
            foreach (long id in ids.Distinct())
            {
                idParameter.Value = id;
                if (delete.ExecuteScalar() is string hash)
                {
                    hashParameter.Value = hash;
                    tomb.ExecuteNonQuery();
                    deleted.Add(id);
                }
            }

            transaction.Commit();
        }

        if (deleted.Count > 0)
        {
            // Outside the transaction, as after a prune: the file shrinks now instead of keeping the pages for later copies.
            Execute(connection, "PRAGMA incremental_vacuum;");
        }

        return deleted;
    }

    /// <summary>
    /// Returns aggregate counts and sizes.
    /// </summary>
    /// <returns>The statistics (<see cref="StoreStats.HiddenCount"/> 0).</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public StoreStats GetStats() => GetStats(null);

    /// <summary>
    /// Returns aggregate counts and sizes, and how many entries the panel leaves out because their tab is hidden with its
    /// rows — the footer's "· N hidden".
    /// </summary>
    /// <remarks>
    /// The panel asks after every copy, also in the background, so the entries themselves are never read: they hold the
    /// texts, and with 10,000 longer ones each count took a core for a third of a second, several at once while copies came
    /// in (found 2026-12-22). Every number has an index that lists what it counts and little else: the hidden rows are found
    /// through the indexes of their tabs, so they cost what there is of them. Only the sizes go through all entries, and the
    /// panel does not ask for them. Tests ask SQLite whether that still holds for every tab, and count the pages it reads.
    /// </remarks>
    /// <param name="hiddenRows">The tabs hidden with their rows (<see cref="ClipQuery.HiddenRows"/>); <see langword="null"/> or empty count nothing.</param>
    /// <param name="withBytes">Whether the sizes are added up (<see cref="StoreStats.TotalBytes"/>; 0 otherwise).</param>
    /// <returns>The statistics.</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public StoreStats GetStats(IReadOnlyList<ClipFilter>? hiddenRows, bool withBytes = true)
    {
        using var connection = Open();
        using var command = Command(connection, StatsSql(hiddenRows, withBytes));
        using var reader = command.ExecuteReader();
        reader.Read();
        return new StoreStats(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6));
    }

    /// <summary>The query behind <see cref="GetStats(IReadOnlyList{ClipFilter}, bool)"/>, in the order of <see cref="StoreStats"/>.</summary>
    /// <param name="hiddenRows">The tabs hidden with their rows.</param>
    /// <param name="withBytes">Whether the sizes are added up.</param>
    /// <returns>The SQL; built from enum constants only, so safe to inline.</returns>
    internal static string StatsSql(IReadOnlyList<ClipFilter>? hiddenRows, bool withBytes = true)
    {
        // A query of its own for the runs and for the hidden rows: each index holds what one of them needs, none holds all.
        // The runs are counted by a column that only the small index of the runs has, or SQLite takes a larger one for them.
        // With the sizes, one way through their index gives all three totals; without them SQLite need not look at an entry.
        string others = "(SELECT count(DISTINCT clip_id) FROM clip_groups), (SELECT count(*) FROM forgotten), " +
            $"(SELECT count(last_used_utc) FROM clips WHERE run_last_utc IS NOT NULL), {HiddenCountSql(hiddenRows)}";
        return withBytes
            ? $"SELECT count(*), coalesce(sum(clips.is_pinned), 0), coalesce(sum(clips.size_bytes), 0), {others} FROM clips;"
            : $"SELECT (SELECT count(*) FROM clips), (SELECT count(*) FROM clips WHERE is_pinned = 1), 0, {others};";
    }

    /// <summary>
    /// The count of the rows <see cref="HiddenRowsCondition"/> means: each hidden tab's entries through that tab's own index,
    /// an entry of several tabs once, less those in a group.
    /// </summary>
    /// <param name="hiddenRows">The tabs hidden with their rows.</param>
    /// <returns>A scalar expression; 0 when nothing is hidden.</returns>
    private static string HiddenCountSql(IReadOnlyList<ClipFilter>? hiddenRows)
    {
        var tabs = (hiddenRows ?? []).Distinct().Select(FilterPredicate).OfType<string>().Select(tab => $"SELECT c.id FROM clips c WHERE {tab}").ToList();

        // UNION ALL and a DISTINCT over it, not UNION: that one wants every part in the order of the ids, for which SQLite
        // goes through the entries themselves.
        return tabs.Count == 0
            ? "0"
            : $"(SELECT count({(tabs.Count > 1 ? "DISTINCT " : string.Empty)}h.id) FROM ({string.Join(" UNION ALL ", tabs)}) h WHERE NOT EXISTS (SELECT 1 FROM clip_groups hg WHERE hg.clip_id = h.id))";
    }

    /// <summary>
    /// The entry a tab lists that was used last, optionally only among entries of one kind — or <see langword="null"/>
    /// when the tab lists nothing of the sort. It answers "does this tab have anything?" for the tabs that show only then
    /// (<see cref="Services.ClipHistoryService.HasRunHistory"/>,
    /// <see cref="Services.ClipHistoryService.HasSnippingImages"/>), and the id it returns serves as the witness of that
    /// answer: the entry least likely to be pruned next.
    /// </summary>
    /// <remarks>
    /// What it costs depends on the tab, so call it when something happened, never once per copy. The Run tab's filter is
    /// answered from its partial index (<c>ix_clips_run</c>) in microseconds. With a <paramref name="kind"/>, the rows of
    /// that kind are walked newest first through <c>ix_clips_kind</c> and the walk stops at the first match; without any
    /// match it visits every row of the kind (measured: 37 ms for 2,000 pictures in an encrypted store of 12,000 BC-TEST
    /// entries, 2026-11-08). Any other filter scans the whole table, whose filter columns may lie behind a long search text
    /// in overflow pages (150 ms for the same store).
    /// </remarks>
    /// <param name="filter">The tab's filter; <see cref="ClipFilter.All"/> stands for any entry.</param>
    /// <param name="kind">Only entries of this kind; <see langword="null"/> for every kind.</param>
    /// <returns>The entry's id, or <see langword="null"/> when the tab lists no such entry.</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public long? FindNewestInFilter(ClipFilter filter, ClipKind? kind = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();

        // Ordered by last use, the order both indexes above keep: SQLite walks them without sorting and stops at LIMIT 1.
        command.CommandText = $"SELECT c.id FROM clips c WHERE {TabCondition(command, filter, kind)} ORDER BY c.last_used_utc DESC LIMIT 1;";
        return command.ExecuteScalar() is long id ? id : null;
    }

    /// <summary>
    /// Whether an entry exists and is one a tab lists, optionally only when it is of one kind: a single primary-key lookup,
    /// cheap enough to ask about every entry a change names.
    /// </summary>
    /// <param name="id">The entry's id; an id that does not exist (deleted meanwhile) answers <see langword="false"/>.</param>
    /// <param name="filter">The tab's filter; <see cref="ClipFilter.All"/> stands for any entry.</param>
    /// <param name="kind">Only when the entry is of this kind; <see langword="null"/> for every kind.</param>
    /// <returns><see langword="true"/> when the tab lists the entry.</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public bool IsInFilter(long id, ClipFilter filter, ClipKind? kind = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT EXISTS (SELECT 1 FROM clips c WHERE c.id = $id AND {TabCondition(command, filter, kind)});";
        command.Parameters.AddWithValue("$id", id);
        return (long)command.ExecuteScalar()! != 0;
    }

    /// <summary>
    /// Forgets an entry forever: puts its <see cref="ForgetFingerprint"/> on the "never record again" list and
    /// deletes it — together with stored look-alikes, the same text with other line endings or surrounding
    /// whitespace, which the cards show identically and which the fingerprint keeps out from now on anyway.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The fingerprint is recomputed from the stored formats, exactly as a capture computes it: the text is
    /// re-read through <see cref="ContentClassifier"/> (so a file list whose formats also carry text is still
    /// fingerprinted by its paths), and images use the stored content hash, which is the pixel hash.
    /// </para>
    /// <para>
    /// Already-forgotten content keeps its existing list entry (and counters). Pins and groups do not protect
    /// anything here — this is an explicit request about this very content. No tombstone is written: the list
    /// entry is stronger (it also stops live copies) and never expires. One transaction: either the list entry
    /// and every deletion happen, or nothing does.
    /// </para>
    /// </remarks>
    /// <param name="id">The entry id.</param>
    /// <param name="now">When it was forgotten.</param>
    /// <returns>The list entry and the deleted entry ids, or <see langword="null"/> when the entry does not exist (deleted meanwhile).</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    public ForgetResult? Forget(long id, DateTimeOffset now)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var entry = GetEntry(connection, id);
        if (entry is null)
        {
            return null;
        }

        var formats = GetFormats(connection, id);
        var classified = formats.Count == 0 ? null : ContentClassifier.Classify(new ClipCapture { Formats = formats });
        var text = classified?.PlainText;

        // Same rule as ForgetFingerprint.Of, spelled out because both halves are needed below (and hashing a
        // huge text twice is wasted work).
        var textFingerprint = text is { Length: > 0 } ? ForgetFingerprint.ForText(text) : null;
        var fingerprint = textFingerprint ?? entry.ContentHash;

        using (var insert = Command(connection,
            """
            INSERT OR IGNORE INTO forgotten (fingerprint, kind, text_length, file_count, image_width, image_height, source_app_name, forgotten_utc)
            VALUES ($fp, $kind, $textLength, $fileCount, $width, $height, $source, $now);
            """))
        {
            insert.Parameters.AddWithValue("$fp", fingerprint);
            insert.Parameters.AddWithValue("$kind", (int)entry.Kind);
            insert.Parameters.AddWithValue("$textLength", text is null ? DBNull.Value : (object)text.Length);
            insert.Parameters.AddWithValue("$fileCount", classified is { Kind: ClipKind.Files } ? (object)classified.FilePaths.Count : DBNull.Value);
            insert.Parameters.AddWithValue("$width", (object?)entry.ImageWidth ?? DBNull.Value);
            insert.Parameters.AddWithValue("$height", (object?)entry.ImageHeight ?? DBNull.Value);
            insert.Parameters.AddWithValue("$source", string.IsNullOrWhiteSpace(entry.SourceAppName) ? DBNull.Value : (object)entry.SourceAppName);
            insert.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
            insert.ExecuteNonQuery();
        }

        List<long> removed = [id];

        // Only a text fingerprint can be shared by several rows: every other kind is keyed by the row's own
        // (unique) content hash.
        if (textFingerprint is not null)
        {
            removed.AddRange(FindTextLookAlikes(connection, id, text!, textFingerprint));
        }

        using (var delete = Command(connection, "DELETE FROM clips WHERE id = $id;"))
        {
            var idParameter = delete.Parameters.Add("$id", SqliteType.Integer);
            foreach (var removedId in removed)
            {
                idParameter.Value = removedId;
                delete.ExecuteNonQuery();
            }
        }

        // The prompt archive holds texts too (ClipStore.Prompts.cs): a forgotten prompt leaves its Claude or Codex tab now,
        // not only the history.
        if (textFingerprint is not null)
        {
            DeleteForgottenPrompts(connection, textFingerprint);
        }

        var item = ReadForgotten(connection, fingerprint)
            ?? throw new InvalidOperationException("The forgotten entry vanished inside its own transaction.");
        transaction.Commit();
        return new ForgetResult(item, removed);
    }

    /// <summary>
    /// Forgets a file list forever by its paths, whether or not it is stored — for files shown without being
    /// history entries (the Everything tab's picks). Its fingerprint is the list's content hash
    /// (<see cref="ContentHasher.ForFiles"/>, case-insensitive paths), exactly what a copy of those files is checked
    /// against, and a stored entry with that hash is deleted (file lists have no look-alikes: the hash is unique).
    /// </summary>
    /// <remarks>
    /// Like <see cref="Forget"/>: already-forgotten content keeps its list entry, pins and groups protect nothing,
    /// no tombstone is written, and it is one transaction.
    /// </remarks>
    /// <param name="paths">The files, in list order.</param>
    /// <param name="sourceAppName">Where they were seen (shown in Settings' list), or <see langword="null"/>.</param>
    /// <param name="now">When they were forgotten.</param>
    /// <returns>The list entry and the deleted entry ids (empty when none was stored).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="paths"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="paths"/> is empty.</exception>
    /// <exception cref="SqliteException">The write failed.</exception>
    public ForgetResult ForgetFiles(IReadOnlyList<string> paths, string? sourceAppName, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw new ArgumentException("At least one path is required.", nameof(paths));
        }

        var fingerprint = ContentHasher.ForFiles(paths);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var insert = Command(connection,
            """
            INSERT OR IGNORE INTO forgotten (fingerprint, kind, text_length, file_count, image_width, image_height, source_app_name, forgotten_utc)
            VALUES ($fp, $kind, NULL, $fileCount, NULL, NULL, $source, $now);
            """))
        {
            insert.Parameters.AddWithValue("$fp", fingerprint);
            insert.Parameters.AddWithValue("$kind", (int)ClipKind.Files);
            insert.Parameters.AddWithValue("$fileCount", paths.Count);
            insert.Parameters.AddWithValue("$source", string.IsNullOrWhiteSpace(sourceAppName) ? DBNull.Value : (object)sourceAppName);
            insert.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
            insert.ExecuteNonQuery();
        }

        List<long> removed = [];
        using (var delete = Command(connection, "DELETE FROM clips WHERE content_hash = $hash RETURNING id;"))
        {
            delete.Parameters.AddWithValue("$hash", fingerprint);
            using var reader = delete.ExecuteReader();
            while (reader.Read())
            {
                removed.Add(reader.GetInt64(0));
            }
        }

        var item = ReadForgotten(connection, fingerprint)
            ?? throw new InvalidOperationException("The forgotten entry vanished inside its own transaction.");
        transaction.Commit();
        return new ForgetResult(item, removed);
    }

    /// <summary>
    /// Forgets a text forever, whether or not it is stored — for text shown without being a history entry (the
    /// shell tabs' live commands). Its fingerprint is <see cref="ForgetFingerprint.ForText"/>, exactly what a copy of
    /// that text is checked against, and every stored entry with that fingerprint (the text itself and its
    /// look-alikes: other line endings, surrounding whitespace) is deleted.
    /// </summary>
    /// <remarks>
    /// Like <see cref="Forget"/>: already-forgotten content keeps its list entry (and counters), pins and groups
    /// protect nothing, no tombstone is written, and it is one transaction.
    /// </remarks>
    /// <param name="text">The text.</param>
    /// <param name="sourceAppName">Where it was seen (shown in Settings' list), or <see langword="null"/>.</param>
    /// <param name="now">When it was forgotten.</param>
    /// <returns>The list entry and the deleted entry ids (empty when none was stored).</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is null, empty or only whitespace (whitespace has no text fingerprint).</exception>
    /// <exception cref="SqliteException">The write failed.</exception>
    public ForgetResult ForgetText(string text, string? sourceAppName, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var fingerprint = ForgetFingerprint.ForText(text)
            ?? throw new ArgumentException("Whitespace-only text has no text fingerprint.", nameof(text));
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var insert = Command(connection,
            """
            INSERT OR IGNORE INTO forgotten (fingerprint, kind, text_length, file_count, image_width, image_height, source_app_name, forgotten_utc)
            VALUES ($fp, $kind, $textLength, NULL, NULL, NULL, $source, $now);
            """))
        {
            insert.Parameters.AddWithValue("$fp", fingerprint);
            insert.Parameters.AddWithValue("$kind", (int)ClipKind.Text);
            insert.Parameters.AddWithValue("$textLength", text.Length);
            insert.Parameters.AddWithValue("$source", string.IsNullOrWhiteSpace(sourceAppName) ? DBNull.Value : (object)sourceAppName);
            insert.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
            insert.ExecuteNonQuery();
        }

        // Ids start at 1 (AUTOINCREMENT), so 0 excludes nothing: the text itself is one of its own look-alikes.
        var removed = FindTextLookAlikes(connection, 0, text, fingerprint);
        using (var delete = Command(connection, "DELETE FROM clips WHERE id = $id;"))
        {
            var idParameter = delete.Parameters.Add("$id", SqliteType.Integer);
            foreach (var removedId in removed)
            {
                idParameter.Value = removedId;
                delete.ExecuteNonQuery();
            }
        }

        // An archived prompt is forgotten with its text (a prompt tab's "Forget forever" ends up here).
        DeleteForgottenPrompts(connection, fingerprint);

        var item = ReadForgotten(connection, fingerprint)
            ?? throw new InvalidOperationException("The forgotten entry vanished inside its own transaction.");
        transaction.Commit();
        return new ForgetResult(item, removed);
    }

    /// <summary>
    /// Whether content with this fingerprint was forgotten forever (the capture path's check).
    /// </summary>
    /// <param name="fingerprint">A <see cref="ForgetFingerprint"/>.</param>
    /// <returns><see langword="true"/> when it must not be recorded.</returns>
    /// <exception cref="ArgumentException"><paramref name="fingerprint"/> is null or blank.</exception>
    /// <exception cref="SqliteException">The read failed.</exception>
    public bool IsForgotten(string fingerprint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        using var connection = Open();
        using var command = Command(connection, "SELECT EXISTS (SELECT 1 FROM forgotten WHERE fingerprint = $fp);");
        command.Parameters.AddWithValue("$fp", fingerprint);
        return Convert.ToInt64(command.ExecuteScalar()) != 0;
    }

    /// <summary>
    /// Which of many fingerprints are forgotten forever: one connection and one query per <see cref="ForgottenLookupChunk"/>
    /// fingerprints, instead of a connection per fingerprint (<see cref="IsForgotten"/>). What the merged tabs ask about every
    /// command or pick they show — since 2026-11-21 every one, not the newest 700 at most (CLAUDE.md §2.62).
    /// </summary>
    /// <remarks>
    /// The answer holds only fingerprints the caller passed in (the list's rows that match them), never another entry of the
    /// list: the forgotten list's fingerprints stay inside the store, as <see cref="ForgottenColumns"/> keeps them out of
    /// every listing.
    /// </remarks>
    /// <param name="fingerprints">Fingerprints to look up (<see cref="ForgetFingerprint"/>); duplicates and blanks are fine.</param>
    /// <returns>The forgotten ones, each once.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fingerprints"/> is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">The read failed.</exception>
    public IReadOnlySet<string> FindForgotten(IEnumerable<string> fingerprints)
    {
        ArgumentNullException.ThrowIfNull(fingerprints);
        var forgotten = new HashSet<string>(StringComparer.Ordinal);
        var distinct = fingerprints.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count == 0)
        {
            return forgotten;
        }

        using var connection = Open();
        foreach (var chunk in distinct.Chunk(ForgottenLookupChunk))
        {
            // Numbered parameters, never the values in the text: a fingerprint is data, and the chunk keeps the count far
            // below SQLite's limit on variables per statement.
            using var command = connection.CreateCommand();
            var names = new string[chunk.Length];
            for (int i = 0; i < chunk.Length; i++)
            {
                names[i] = "$fp" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                command.Parameters.AddWithValue(names[i], chunk[i]);
            }

            command.CommandText = $"SELECT fingerprint FROM forgotten WHERE fingerprint IN ({string.Join(", ", names)});";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                forgotten.Add(reader.GetString(0));
            }
        }

        return forgotten;
    }

    /// <summary>
    /// Counts one more new copy kept out by a forgotten entry (shown in Settings as "kept out N times").
    /// </summary>
    /// <param name="fingerprint">The fingerprint that matched.</param>
    /// <param name="now">When the copy arrived.</param>
    /// <returns><see langword="true"/> when the entry exists.</returns>
    /// <exception cref="ArgumentException"><paramref name="fingerprint"/> is null or blank.</exception>
    /// <exception cref="SqliteException">The write failed.</exception>
    public bool RecordForgottenBlock(string fingerprint, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        using var connection = Open();
        using var command = Command(connection,
            "UPDATE forgotten SET blocked_count = blocked_count + 1, last_blocked_utc = max(coalesce(last_blocked_utc, 0), $now) WHERE fingerprint = $fp;");
        command.Parameters.AddWithValue("$fp", fingerprint);
        command.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// Returns the "Forget forever" list, most recently forgotten first.
    /// </summary>
    /// <returns>The entries (possibly empty).</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public IReadOnlyList<ForgottenItem> GetForgotten()
    {
        using var connection = Open();
        using var command = Command(connection, $"SELECT {ForgottenColumns} FROM forgotten ORDER BY forgotten_utc DESC, id DESC;");
        var items = new List<ForgottenItem>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            items.Add(ReadForgotten(reader));
        }

        return items;
    }

    /// <summary>Counts the "Forget forever" list (lets the capture path skip fingerprinting while it is empty).</summary>
    /// <returns>The number of entries.</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public int CountForgotten()
    {
        using var connection = Open();
        return Convert.ToInt32(Scalar(connection, "SELECT count(*) FROM forgotten;"));
    }

    /// <summary>
    /// "Allow again": removes one entry from the list, so that content is recorded again from its next copy.
    /// Nothing that was deleted comes back.
    /// </summary>
    /// <param name="id">The list entry id (<see cref="ForgottenItem.Id"/>).</param>
    /// <returns><see langword="true"/> when the entry existed.</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    public bool RemoveForgotten(long id)
    {
        using var connection = Open();
        using var command = Command(connection, "DELETE FROM forgotten WHERE id = $id;");
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>"Allow all again": empties the list.</summary>
    /// <returns>How many entries were removed.</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    public int ClearForgotten()
    {
        using var connection = Open();
        using var command = Command(connection, "DELETE FROM forgotten;");
        return command.ExecuteNonQuery();
    }

    /// <summary>
    /// Adds the checks for short search words with letters of other scripts than ASCII's
    /// (<see cref="SearchQueryBuilder.Build"/>): SQLite's own <c>LIKE</c> does not know that "як" and "ЯК" are one word, so
    /// .NET compares, as it does for every search with toggles.
    /// </summary>
    /// <remarks>
    /// The function belongs to this connection until it goes back to the pool. It reads the text of every row the cheaper
    /// conditions leave, as <c>LIKE</c> does.
    /// </remarks>
    /// <param name="command">The query being built; receives the words as parameters.</param>
    /// <param name="column">The column to look in (a constant).</param>
    /// <param name="terms">The words, all of which must be found.</param>
    /// <param name="checks">Receives one condition per word.</param>
    private static void AddFoldedTerms(SqliteCommand command, string column, IReadOnlyList<string> terms, List<string> checks)
    {
        if (terms.Count == 0)
        {
            return;
        }

        command.Connection!.CreateFunction<string?, string, bool>(
            FoldedContainsFunction,
            (text, term) => text is not null && text.Contains(term, StringComparison.OrdinalIgnoreCase),
            isDeterministic: true);
        for (int i = 0; i < terms.Count; i++)
        {
            checks.Add($"{FoldedContainsFunction}({column}, $fold{i})");
            command.Parameters.AddWithValue($"$fold{i}", terms[i]);
        }
    }

    /// <summary>
    /// Finds stored entries whose text has the same fingerprint as <paramref name="text"/> (other line endings
    /// or surrounding whitespace), excluding <paramref name="excludeId"/>.
    /// </summary>
    /// <remarks>
    /// SQL narrows the scan and C# decides: <c>instr</c> with the normalized text's first line (it appears
    /// verbatim in every look-alike, which differs only in newline characters and surrounding whitespace), then
    /// the same normalization in SQL over <c>search_text</c> (the trim set is exactly .NET's whitespace), then
    /// the fingerprint of each candidate's full stored text — so only what the capture check would keep out is
    /// ever deleted. Texts longer than the indexed <c>search_text</c> are not searched for (their look-alikes
    /// stay until forgotten themselves; new copies are kept out either way).
    /// </remarks>
    /// <param name="connection">Open connection inside the caller's transaction.</param>
    /// <param name="excludeId">The entry being forgotten.</param>
    /// <param name="text">Its full text.</param>
    /// <param name="fingerprint">Its text fingerprint.</param>
    /// <returns>Ids of the look-alikes (possibly empty).</returns>
    private static List<long> FindTextLookAlikes(SqliteConnection connection, long excludeId, string text, string fingerprint)
    {
        var normalized = ForgetFingerprint.NormalizeText(text);
        if (normalized.Length == 0 || normalized.Length > ContentClassifier.SearchMaxChars)
        {
            return [];
        }

        // Normalized text starts with non-whitespace, so its first line is never empty; 64 characters are
        // plenty for instr to rule out almost every row cheaply.
        int newline = normalized.IndexOf('\n');
        int headLength = Math.Min(newline < 0 ? normalized.Length : newline, 64);
        if (headLength < normalized.Length && char.IsSurrogatePair(normalized[headLength - 1], normalized[headLength]))
        {
            // Half an emoji becomes U+FFFD on its way to SQLite, which no stored text holds there: nothing would be found.
            headLength--;
        }

        var head = normalized[..headLength];

        var candidates = new List<long>();
        using (var find = Command(connection,
            $"""
            SELECT id FROM clips
            WHERE id <> $id
              AND kind IN ({(int)ClipKind.Text}, {(int)ClipKind.RichText}, {(int)ClipKind.Link}, {(int)ClipKind.Color})
              AND instr(search_text, $head) > 0
              AND trim(replace(replace(search_text, char(13) || char(10), char(10)), char(13), char(10)), $ws) = $normalized;
            """))
        {
            find.Parameters.AddWithValue("$id", excludeId);
            find.Parameters.AddWithValue("$head", head);
            find.Parameters.AddWithValue("$ws", ForgetFingerprint.WhitespaceCharacters);
            find.Parameters.AddWithValue("$normalized", normalized);
            using var reader = find.ExecuteReader();
            while (reader.Read())
            {
                candidates.Add(reader.GetInt64(0));
            }
        }

        var lookAlikes = new List<long>();
        foreach (var candidate in candidates)
        {
            var candidateText = ContentClassifier.Classify(new ClipCapture { Formats = GetFormats(connection, candidate) })?.PlainText;
            if (candidateText is not null && ForgetFingerprint.ForText(candidateText) == fingerprint)
            {
                lookAlikes.Add(candidate);
            }
        }

        return lookAlikes;
    }

    /// <summary>Reads one "Forget forever" entry by fingerprint through an existing connection.</summary>
    /// <param name="connection">Open connection.</param>
    /// <param name="fingerprint">The fingerprint.</param>
    /// <returns>The entry or <see langword="null"/>.</returns>
    private static ForgottenItem? ReadForgotten(SqliteConnection connection, string fingerprint)
    {
        using var command = Command(connection, $"SELECT {ForgottenColumns} FROM forgotten WHERE fingerprint = $fp;");
        command.Parameters.AddWithValue("$fp", fingerprint);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadForgotten(reader) : null;
    }

    /// <summary>Materializes the current row of a reader selecting <see cref="ForgottenColumns"/>.</summary>
    /// <param name="reader">A reader positioned on a row.</param>
    /// <returns>The entry.</returns>
    private static ForgottenItem ReadForgotten(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        (ClipKind)reader.GetInt32(1),
        reader.IsDBNull(2) ? null : reader.GetInt32(2),
        reader.IsDBNull(3) ? null : reader.GetInt32(3),
        reader.IsDBNull(4) ? null : reader.GetInt32(4),
        reader.IsDBNull(5) ? null : reader.GetInt32(5),
        reader.IsDBNull(6) ? null : reader.GetString(6),
        DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(7)),
        reader.GetInt64(8),
        reader.IsDBNull(9) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(9)));

    /// <summary>
    /// Fingerprints asked about per query by <see cref="FindForgotten"/>: far below SQLite's limit on variables per statement
    /// (32,766), and small enough that one query stays a few milliseconds.
    /// </summary>
    private const int ForgottenLookupChunk = 500;

    /// <summary>Columns of <c>forgotten</c> in the order <see cref="ReadForgotten(SqliteDataReader)"/> reads them (never the fingerprint).</summary>
    private const string ForgottenColumns =
        "id, kind, text_length, file_count, image_width, image_height, source_app_name, forgotten_utc, blocked_count, last_blocked_utc";

    /// <summary>
    /// Returns all groups in column order, each with its current item count.
    /// </summary>
    /// <returns>The groups (possibly empty).</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public IReadOnlyList<ClipGroup> GetGroups()
    {
        using var connection = Open();
        using var command = Command(connection,
            """
            SELECT g.id, g.name, g.glyph, g.sort_order,
                   (SELECT count(*) FROM clip_groups cg WHERE cg.group_id = g.id)
            FROM groups g ORDER BY g.sort_order, g.id;
            """);
        var groups = new List<ClipGroup>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            groups.Add(new ClipGroup(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetInt64(4)));
        }

        return groups;
    }

    /// <summary>
    /// How many entries are in at least one of <paramref name="groupIds"/>: the footer of a view that merges several
    /// groups ("12 in Work + Home"). Adding up the groups' own <see cref="ClipGroup.ItemCount"/>s would count an entry
    /// that is in two of them twice; this counts what the merged list (<see cref="ClipQuery.GroupIds"/>) shows.
    /// </summary>
    /// <param name="groupIds">Group ids; unknown ids count nothing and duplicates are ignored.</param>
    /// <returns>The number of distinct entries; 0 for an empty list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="groupIds"/> is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">The read failed.</exception>
    public long CountInGroups(IReadOnlyCollection<long> groupIds)
    {
        ArgumentNullException.ThrowIfNull(groupIds);
        if (groupIds.Count == 0)
        {
            return 0; // nothing to bind: "IN ()" would not even parse
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT count(DISTINCT clip_id) FROM clip_groups WHERE group_id IN ({BindIds(command, "$group", groupIds)});";
        return (long)command.ExecuteScalar()!;
    }

    /// <summary>
    /// Creates a group at the end of the column.
    /// </summary>
    /// <param name="name">Display name (trimmed; 1–<see cref="ClipGroup.MaxNameLength"/> characters).</param>
    /// <param name="glyph">Icon character (see <see cref="ClipGroup.IsValidGlyph"/>).</param>
    /// <param name="now">Creation time.</param>
    /// <returns>The new group (0 items).</returns>
    /// <exception cref="ArgumentException">The name is blank or too long, or the glyph is not a single Private Use Area character.</exception>
    /// <exception cref="SqliteException">The write failed.</exception>
    public ClipGroup CreateGroup(string name, string glyph, DateTimeOffset now)
    {
        var validName = ValidGroupName(name);
        var validGlyph = ValidGroupGlyph(glyph);
        using var connection = Open();
        using var insert = Command(connection,
            """
            INSERT INTO groups (name, glyph, sort_order, created_utc)
            VALUES ($name, $glyph, coalesce((SELECT max(sort_order) FROM groups), -1) + 1, $now)
            RETURNING id, sort_order;
            """);
        insert.Parameters.AddWithValue("$name", validName);
        insert.Parameters.AddWithValue("$glyph", validGlyph);
        insert.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        using var reader = insert.ExecuteReader();
        reader.Read();
        return new ClipGroup(reader.GetInt64(0), validName, validGlyph, reader.GetInt32(1), 0);
    }

    /// <summary>
    /// Renames a group and/or changes its icon; <see langword="null"/> leaves that part as it is.
    /// </summary>
    /// <param name="id">Group id.</param>
    /// <param name="name">New name, or <see langword="null"/>.</param>
    /// <param name="glyph">New icon, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the group exists.</returns>
    /// <exception cref="ArgumentException">A given name or glyph is invalid (see <see cref="CreateGroup"/>).</exception>
    /// <exception cref="SqliteException">The write failed.</exception>
    public bool UpdateGroup(long id, string? name, string? glyph)
    {
        var validName = name is null ? null : ValidGroupName(name);
        var validGlyph = glyph is null ? null : ValidGroupGlyph(glyph);
        using var connection = Open();
        using var update = Command(connection,
            "UPDATE groups SET name = coalesce($name, name), glyph = coalesce($glyph, glyph) WHERE id = $id;");
        update.Parameters.AddWithValue("$name", (object?)validName ?? DBNull.Value);
        update.Parameters.AddWithValue("$glyph", (object?)validGlyph ?? DBNull.Value);
        update.Parameters.AddWithValue("$id", id);
        return update.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// Deletes a group. Its items stay in the history; those that were in no other group re-enter retention
    /// with their clock reset to <paramref name="now"/>.
    /// </summary>
    /// <param name="id">Group id.</param>
    /// <param name="now">Deletion time (the reset retention clock).</param>
    /// <returns>Ids of the former members (empty when the group did not exist or was empty).</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    public IReadOnlyList<long> DeleteGroup(long id, DateTimeOffset now)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var members = new List<long>();
        using (var select = Command(connection, "SELECT clip_id FROM clip_groups WHERE group_id = $id;"))
        {
            select.Parameters.AddWithValue("$id", id);
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                members.Add(reader.GetInt64(0));
            }
        }

        // Before the cascade: afterwards nobody can tell which members had no other group.
        using (var reset = Command(connection,
            """
            UPDATE clips SET retain_from_utc = $now
            WHERE id IN (SELECT clip_id FROM clip_groups WHERE group_id = $id)
              AND NOT EXISTS (SELECT 1 FROM clip_groups other WHERE other.clip_id = clips.id AND other.group_id <> $id);
            """))
        {
            reset.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
            reset.Parameters.AddWithValue("$id", id);
            reset.ExecuteNonQuery();
        }

        using (var delete = Command(connection, "DELETE FROM groups WHERE id = $id;"))
        {
            delete.Parameters.AddWithValue("$id", id);
            delete.ExecuteNonQuery();
        }

        transaction.Commit();
        return members;
    }

    /// <summary>
    /// Puts an entry into a group (no-op when it already is, or when either does not exist).
    /// </summary>
    /// <param name="clipId">Entry id.</param>
    /// <param name="groupId">Group id.</param>
    /// <param name="now">Membership time.</param>
    /// <returns><see langword="true"/> when a membership was added.</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    public bool AddToGroup(long clipId, long groupId, DateTimeOffset now)
    {
        using var connection = Open();

        // The EXISTS guards turn "gone meanwhile" (entry pruned, group deleted) into a quiet no-op instead of a
        // foreign-key error — OR IGNORE only covers the duplicate-membership case.
        using var insert = Command(connection,
            """
            INSERT OR IGNORE INTO clip_groups (clip_id, group_id, added_utc)
            SELECT $clip, $group, $now
            WHERE EXISTS (SELECT 1 FROM clips WHERE id = $clip) AND EXISTS (SELECT 1 FROM groups WHERE id = $group);
            """);
        insert.Parameters.AddWithValue("$clip", clipId);
        insert.Parameters.AddWithValue("$group", groupId);
        insert.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        return insert.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// Takes an entry out of a group. When that was its last group, the entry re-enters retention with its
    /// clock reset to <paramref name="now"/> (see the class remarks) — it is neither pruned at once for its
    /// old age nor moved in the list.
    /// </summary>
    /// <param name="clipId">Entry id.</param>
    /// <param name="groupId">Group id.</param>
    /// <param name="now">Removal time (the reset retention clock).</param>
    /// <returns>What happened.</returns>
    /// <exception cref="SqliteException">The write failed.</exception>
    public GroupRemoval RemoveFromGroup(long clipId, long groupId, DateTimeOffset now)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var delete = Command(connection, "DELETE FROM clip_groups WHERE clip_id = $clip AND group_id = $group;"))
        {
            delete.Parameters.AddWithValue("$clip", clipId);
            delete.Parameters.AddWithValue("$group", groupId);
            if (delete.ExecuteNonQuery() == 0)
            {
                return new GroupRemoval(false, false);
            }
        }

        int reset;
        using (var update = Command(connection,
            "UPDATE clips SET retain_from_utc = $now WHERE id = $clip AND NOT EXISTS (SELECT 1 FROM clip_groups WHERE clip_id = $clip);"))
        {
            update.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
            update.Parameters.AddWithValue("$clip", clipId);
            reset = update.ExecuteNonQuery();
        }

        transaction.Commit();
        return new GroupRemoval(true, reset > 0);
    }

    /// <summary>
    /// Validates and trims a group name, without its explicit direction controls (embeddings, overrides and isolates,
    /// U+202A–U+202E and U+2066–U+2069).
    /// </summary>
    /// <remarks>
    /// A name is set into other text (the panel's header, menus, sentences such as "Remove from {0}"), and one of those
    /// controls in it would turn the direction of the text after it, in every language. A group created in a
    /// right-to-left language gets its icon's translated name, which comes embedded (<c>UiText</c> wraps right-to-left
    /// text), and a pasted name can carry them too. Direction marks (U+200E, U+200F) open nothing and stay.
    /// </remarks>
    /// <param name="name">Raw name.</param>
    /// <returns>The trimmed name.</returns>
    /// <exception cref="ArgumentException">Blank or longer than <see cref="ClipGroup.MaxNameLength"/>.</exception>
    private static string ValidGroupName(string name)
    {
        var trimmed = WithoutDirectionControls(name ?? string.Empty).Trim();
        if (trimmed.Length == 0 || trimmed.Length > ClipGroup.MaxNameLength)
        {
            throw new ArgumentException($"A group name must be 1-{ClipGroup.MaxNameLength} characters.", nameof(name));
        }

        return trimmed;
    }

    /// <summary>A text without the explicit direction controls <see cref="ValidGroupName"/> drops.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text; the same instance when it holds none.</returns>
    private static string WithoutDirectionControls(string text)
    {
        return text.Any(IsDirectionControl) ? string.Concat(text.Where(c => !IsDirectionControl(c))) : text;

        // U+202A–U+202E: LRE, RLE, PDF, LRO, RLO. U+2066–U+2069: LRI, RLI, FSI, PDI.
        static bool IsDirectionControl(char c) => c is (>= (char)0x202A and <= (char)0x202E) or (>= (char)0x2066 and <= (char)0x2069);
    }

    /// <summary>Validates a group icon.</summary>
    /// <param name="glyph">Raw glyph.</param>
    /// <returns>The glyph.</returns>
    /// <exception cref="ArgumentException">Not a single Private Use Area character.</exception>
    private static string ValidGroupGlyph(string glyph) =>
        ClipGroup.IsValidGlyph(glyph) ? glyph : throw new ArgumentException("A group icon must be one Segoe Fluent Icons character.", nameof(glyph));

    /// <summary>
    /// Reads a small piece of integration state kept with the history (e.g. the newest ShareX screenshot
    /// already handled), stored in <c>meta</c> under <c>state.&lt;name&gt;</c>.
    /// </summary>
    /// <remarks>
    /// Kept in the encrypted store rather than <c>settings.json</c> because it describes <i>this</i> history:
    /// when a store is quarantined and a fresh one starts, the state resets with it — a new store then
    /// starts ShareX from "now" instead of re-importing screenshots its predecessor had.
    /// </remarks>
    /// <param name="name">State name (letters, digits, <c>.</c>, <c>_</c>, <c>-</c>).</param>
    /// <returns>The value, or <see langword="null"/> when never set.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a valid state name.</exception>
    /// <exception cref="SqliteException">The read failed.</exception>
    public string? GetStateValue(string name)
    {
        // Validate before opening: a bad name must fail without touching the database.
        var key = StateKey(name);
        using var connection = Open();
        using var command = Command(connection, "SELECT value FROM meta WHERE key = $key;");
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    /// <summary>
    /// Writes a piece of integration state (see <see cref="GetStateValue"/>).
    /// </summary>
    /// <param name="name">State name.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a valid state name.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">The write failed.</exception>
    public void SetStateValue(string name, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var key = StateKey(name);
        using var connection = Open();
        using var command = Command(connection, "INSERT OR REPLACE INTO meta (key, value) VALUES ($key, $value);");
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Maps a state name to its <c>meta</c> key. The fixed <c>state.</c> prefix keeps callers away from the
    /// store's own keys (<c>last_clear_utc</c>, <c>fixup.*</c>), which drive import suppression and migrations.
    /// </summary>
    /// <param name="name">State name.</param>
    /// <returns>The key.</returns>
    /// <exception cref="ArgumentException">Blank, too long, or with characters outside <c>[A-Za-z0-9._-]</c>.</exception>
    private static string StateKey(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Length > 64 || !name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-'))
        {
            throw new ArgumentException($"'{name}' is not a valid state name.", nameof(name));
        }

        return "state." + name;
    }

    /// <summary>Opens a connection with per-connection pragmas applied, from the pool unless told otherwise.</summary>
    /// <param name="pooled">
    /// <see langword="false"/> for a connection of its own, which knows nothing from an earlier use and closes the file when
    /// it is disposed; it goes through the key's derivation every time.
    /// </param>
    /// <returns>An open connection the caller must dispose.</returns>
    /// <exception cref="SqliteException">The database could not be opened or read.</exception>
    /// <exception cref="IOException">A repaired database could not take its place yet, because another program holds a file (<see cref="Repair"/>).</exception>
    /// <exception cref="UnauthorizedAccessException">As above, when the file may not be renamed.</exception>
    private SqliteConnection Open(bool pooled = true)
    {
        var connection = new SqliteConnection(pooled ? connectionString : new SqliteConnectionStringBuilder(connectionString) { Pooling = false }.ToString());
        try
        {
            // A repaired database takes the damaged one's place either before the file is opened or not until it is closed: an
            // open file cannot be renamed.
            lock (opening)
            {
                if (exchangeUnfinished)
                {
                    FinishExchange();
                }

                connection.Open();
            }

            // foreign_keys is per-connection and OFF by default — without it clip_formats would not cascade.
            // synchronous=FULL flushes the log at every commit, so what was stored survives a power cut. With NORMAL the
            // last minutes of copies could go with the power (never the file itself): the log reached the drive only when it
            // was written back. Costs about 2.5 ms a write on a solid-state drive, on the history's own thread.
            // temp_store=MEMORY keeps sorter/temp-index spill files (which the cipher does not cover) off disk.
            Execute(connection, "PRAGMA foreign_keys = ON; PRAGMA synchronous = FULL; PRAGMA temp_store = MEMORY;");
            ConnectionOpened?.Invoke(connection);
            return connection;
        }
        catch
        {
            // With a wrong key these pragmas are the first statements to touch page 1 and fail with
            // SQLITE_NOTADB. An undisposed connection would keep the file open until finalization, which
            // breaks the caller's quarantine (folder rename); disposing hands it to the pool, which
            // Initialize then clears.
            connection.Dispose();
            throw;
        }
    }

    /// <summary>SQL predicate (over alias <c>c</c>) for a filter pill, or <see langword="null"/> for <see cref="ClipFilter.All"/>.</summary>
    /// <param name="filter">The filter.</param>
    /// <returns>The predicate; built from enum constants only, so safe to inline.</returns>
    private static string? FilterPredicate(ClipFilter filter) => filter switch
    {
        ClipFilter.Pinned => "c.is_pinned = 1",
        ClipFilter.Text => $"c.kind IN ({(int)ClipKind.Text}, {(int)ClipKind.RichText}, {(int)ClipKind.Color})",
        ClipFilter.Images => $"c.kind = {(int)ClipKind.Image}",
        ClipFilter.Links => $"c.kind = {(int)ClipKind.Link}",

        // File lists, and text that is nothing but paths (path_count, decided at capture or by the backfill).
        ClipFilter.Files => $"(c.kind = {(int)ClipKind.Files} OR c.path_count > 0)",

        // Both ways ShareX content arrives: picked up from its folders, or copied to the clipboard by
        // ShareX.exe (then only the source app tells). LIKE is ASCII case-insensitive and treats '\' literally.
        ClipFilter.ShareX => $"(c.origin = {(int)ClipOrigin.ShareX} OR c.source_app_path LIKE '%\\ShareX.exe' OR c.source_app_name = 'ShareX')",

        // Whatever the origin: a command copied first and run later carries a run time too (ix_clips_run).
        ClipFilter.Run => "c.run_last_utc IS NOT NULL",

        // The stored half of the Everything tab: kept or pasted picks, and copies Everything.exe made itself
        // (Ctrl+C / Ctrl+Shift+C on a result; its file description is "Everything"). The tab adds the live picks.
        ClipFilter.Everything => $"(c.origin = {(int)ClipOrigin.Everything} OR c.source_app_path LIKE '%\\Everything.exe' OR c.source_app_name = 'Everything')",

        // The stored halves of the shell tabs: commands kept from them. A keep that bumped an older row (the command
        // was copied before) leaves its origin but sets the source name, which nothing else produces: copies made in
        // a terminal belong to the terminal's window (Windows Terminal, the console host), never to the shell.
        ClipFilter.PowerShell => $"(c.origin = {(int)ClipOrigin.PowerShell} OR c.source_app_name = '{ShellSources.PowerShellName}')",
        ClipFilter.Cmd => $"(c.origin = {(int)ClipOrigin.Cmd} OR c.source_app_name = '{ShellSources.CmdName}')",

        // The stored halves of the prompt tabs: prompts kept from them, and — for Claude Code, whose claude.exe describes
        // itself as "Claude Code" — whatever Claude Code put on the clipboard itself (its /copy), like the Everything tab's
        // copies made in Everything. Codex's executables carry no description, so only keeps produce "Codex".
        ClipFilter.ClaudeCode => $"(c.origin = {(int)ClipOrigin.ClaudeCode} OR c.source_app_name = '{PromptAgents.ClaudeCodeName}')",
        ClipFilter.Codex => $"(c.origin = {(int)ClipOrigin.Codex} OR c.source_app_name = '{PromptAgents.CodexName}')",

        // The Snipping tab: screenshot files picked up from the Screenshots folder, and everything Snipping Tool put on the
        // clipboard (every snip — the file may be off or come second). An import that bumped an older row keeps that row's
        // origin but takes the tool's source name. A Win+PrtScn shot's own clipboard copy, if Windows makes one, belongs to
        // explorer.exe and is matched once the file has merged into it.
        ClipFilter.Snipping => $"(c.origin = {(int)ClipOrigin.WindowsScreenshot} OR c.source_app_path LIKE '%\\{WindowsScreenshots.SnippingToolExecutableName}' " +
                               $"OR c.source_app_name IN ('{WindowsScreenshots.SnippingToolName}', '{WindowsScreenshots.WinPrtScnName}'))",

        // The Notepad++ tab: unsaved tabs' text and opened files' paths (both integration origins), and every copy made in
        // Notepad++ (its executable describes itself as "Notepad++"). A capture of either origin that bumped an older row
        // keeps that row's origin but takes the source name.
        ClipFilter.NotepadPlusPlus => $"(c.origin IN ({(int)ClipOrigin.NotepadPlusPlusTab}, {(int)ClipOrigin.NotepadPlusPlusFile}) " +
                                      $"OR c.source_app_path LIKE '%\\{NotepadPlusPlus.NotepadPlusPlusSources.ExecutableName}' " +
                                      $"OR c.source_app_name = '{NotepadPlusPlus.NotepadPlusPlusSources.DisplayName}')",
        _ => null,
    };

    /// <summary>
    /// The condition (over alias <c>c</c>) "a tab lists it, and it is of a kind", for <see cref="FindNewestInFilter"/> and
    /// <see cref="IsInFilter"/>. The kind comes first and as a bound value, so SQLite can serve it from <c>ix_clips_kind</c>.
    /// </summary>
    /// <param name="command">The command the condition goes into; <c>$kind</c> is bound on it when a kind is given.</param>
    /// <param name="filter">The tab's filter; <see cref="ClipFilter.All"/> adds no condition of its own.</param>
    /// <param name="kind">Only entries of this kind; <see langword="null"/> for every kind.</param>
    /// <returns>The condition, never empty.</returns>
    private static string TabCondition(SqliteCommand command, ClipFilter filter, ClipKind? kind)
    {
        string condition = FilterPredicate(filter) ?? "1";
        if (kind is { } only)
        {
            command.Parameters.AddWithValue("$kind", (int)only);
            condition = $"c.kind = $kind AND {condition}";
        }

        return condition;
    }

    /// <summary>
    /// The condition (over alias <c>c</c>) "this entry is a hidden row": one of the tabs hidden with their rows
    /// (<see cref="ClipQuery.HiddenRows"/>) lists it, and it is in no group — an entry in a group stays wherever it shows
    /// (the owner's choice, 2026-11-09). <see cref="Query(ClipQuery, CancellationToken)"/> leaves such entries out, and
    /// <see cref="GetStats(IReadOnlyList{ClipFilter}, bool)"/> counts the same ones for the panel's footer
    /// (<see cref="HiddenCountSql"/>).
    /// </summary>
    /// <remarks>
    /// Never NULL, which is what makes <c>NOT</c> of it safe: a tab's filter can be NULL for an entry that is not in the tab
    /// (ShareX's <c>source_app_path LIKE …</c> on an entry without a path, Files' <c>path_count &gt; 0</c> on a row the
    /// backfill has not decided), and <c>NOT NULL</c> would have left such an entry out of every list. Built from enum
    /// constants only (<see cref="FilterPredicate"/>), so safe to inline.
    /// </remarks>
    /// <param name="hiddenRows">The tabs; <see langword="null"/>, empty or "All" alone hide nothing.</param>
    /// <returns>The condition, or <see langword="null"/> when nothing is hidden.</returns>
    private static string? HiddenRowsCondition(IReadOnlyList<ClipFilter>? hiddenRows)
    {
        var tabs = (hiddenRows ?? []).Distinct().Select(FilterPredicate).OfType<string>().ToList();
        if (tabs.Count == 0)
        {
            return null;
        }

        // Each predicate in its own parentheses: some are bare comparisons, and none may bind to its neighbor's OR.
        return $"(coalesce({string.Join(" OR ", tabs.Select(tab => $"({tab})"))}, 0) AND NOT EXISTS (SELECT 1 FROM clip_groups hg WHERE hg.clip_id = c.id))";
    }

    /// <summary>
    /// One-time data fix-ups for rows written by earlier builds, each guarded by a <c>meta</c> flag so it
    /// runs exactly once per database (no schema version bump — older builds can still open the file).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>fixup.import_source.v1</c>: v0.1.0 stamped every imported item with a made-up source app named
    /// "Windows clipboard history" (Windows does not report the real one), which the panel then showed on
    /// every imported card. Imports now carry no source; this clears the stored label from older rows.
    /// A row that was later re-copied live has a real app path and is left alone.
    /// </para>
    /// <para>
    /// <c>fixup.snipping_tool_name.v1</c>: Snipping Tool's executable describes itself as "SnippingTool.exe" (its file
    /// name; the product name is "Snipping Tool"), and the source resolver used to take that description, so every snip
    /// copied before the resolver skipped such descriptions is labeled "SnippingTool.exe". This renames those rows; it
    /// touches only rows whose path is Snipping Tool's executable.
    /// </para>
    /// <para>
    /// <c>fixup.whitespace_only.v1</c>: copies that are only whitespace are no longer kept (2026-11-17,
    /// <see cref="ContentClassifier.IsWhitespaceOnly"/>); the ones earlier builds kept are deleted once, so the stray space
    /// that caused the report stops sitting under the newest copy. Left alone: a pinned or grouped one (the user chose to
    /// keep it), one whose text was cut at the search cap (its search text says nothing of the rest), and one that carries
    /// a picture (the same exception the capture rule makes). No tombstone: the capture rule keeps the same content out of
    /// every later copy and import.
    /// </para>
    /// </remarks>
    /// <param name="connection">Open connection (outside any transaction).</param>
    private static void ApplyDataFixups(SqliteConnection connection)
    {
        ApplyDataFixup(connection, "fixup.import_source.v1",
            $"""
            UPDATE clips SET source_app_name = NULL
            WHERE origin IN ({(int)ClipOrigin.WindowsHistory}, {(int)ClipOrigin.WindowsPinned})
              AND source_app_path IS NULL
              AND source_app_name = '{LegacyImportSourceName}';
            """);
        ApplyDataFixup(connection, "fixup.snipping_tool_name.v1",
            $"""
            UPDATE clips SET source_app_name = '{WindowsScreenshots.SnippingToolName}'
            WHERE source_app_name = '{WindowsScreenshots.SnippingToolExecutableName}'
              AND source_app_path LIKE '%\{WindowsScreenshots.SnippingToolExecutableName}';
            """);

        // A text kept whole has its search text equal to it (shorter than the cap); the empty search text of a
        // "Formatted content" row (HTML or RTF without text) is not whitespace. foreign_keys is on for this connection, so
        // the formats, group memberships and tracked-document links go with each row; the full-text triggers update the index.
        ApplyDataFixup(connection, "fixup.whitespace_only.v1",
            $"""
            DELETE FROM clips
            WHERE kind IN ({(int)ClipKind.Text}, {(int)ClipKind.RichText})
              AND is_pinned = 0
              AND length(search_text) BETWEEN 1 AND {ContentClassifier.SearchMaxChars - 1}
              AND trim(search_text, {WhitespaceSqlCharacters}) = ''
              AND NOT EXISTS (SELECT 1 FROM clip_groups g WHERE g.clip_id = clips.id)
              AND NOT EXISTS (SELECT 1 FROM clip_formats f WHERE f.clip_id = clips.id AND f.name IN ({PictureFormatSqlList}));
            """);
    }

    /// <summary>
    /// SQLite's <c>char(…)</c> of every character .NET counts as whitespace (<see cref="ForgetFingerprint.WhitespaceCharacters"/>):
    /// the set <c>trim</c> strips in <c>fixup.whitespace_only.v1</c>, so the store and <see cref="string.IsNullOrWhiteSpace"/>
    /// agree on what is blank. Built from constants (code points), never from content.
    /// </summary>
    private static readonly string WhitespaceSqlCharacters =
        $"char({string.Join(", ", ForgetFingerprint.WhitespaceCharacters.Select(c => (int)c))})";

    /// <summary>
    /// The picture formats (<see cref="ContentClassifier.PrimaryImageFormats"/>) as a quoted SQL list, for the fix-up's
    /// "carries a picture" exception. Constants only.
    /// </summary>
    private static readonly string PictureFormatSqlList =
        string.Join(", ", ContentClassifier.PrimaryImageFormats.Select(name => $"'{name}'"));

    /// <summary>
    /// Runs one fix-up unless its flag says it already ran: flag and change commit together, so a crash in between
    /// neither loses the change nor runs it twice.
    /// </summary>
    /// <param name="connection">Open connection (outside any transaction).</param>
    /// <param name="flagKey">The <c>meta</c> key that marks it as done (one per fix-up; never reuse a key).</param>
    /// <param name="sql">The change, built from constants only.</param>
    /// <exception cref="SqliteException">The change failed (the transaction rolls back and the next start retries).</exception>
    private static void ApplyDataFixup(SqliteConnection connection, string flagKey, string sql)
    {
        using var transaction = connection.BeginTransaction();
        using (var flag = Command(connection, "INSERT OR IGNORE INTO meta (key, value) VALUES ($key, '1');"))
        {
            flag.Parameters.AddWithValue("$key", flagKey);

            // Zero rows inserted = already applied on an earlier start.
            if (flag.ExecuteNonQuery() == 0)
            {
                return;
            }
        }

        Execute(connection, sql);
        transaction.Commit();
    }

    /// <summary>The synthetic source-app name v0.1.0 gave imported items (see <see cref="ApplyDataFixups"/>).</summary>
    private const string LegacyImportSourceName = "Windows clipboard history";

    /// <summary>Returns whether an import of <paramref name="hash"/> copied at <paramref name="when"/> must be skipped.</summary>
    /// <param name="connection">Open connection inside the caller's transaction.</param>
    /// <param name="hash">Content hash of the import.</param>
    /// <param name="when">Original copy time of the import (Unix ms).</param>
    /// <returns><see langword="true"/> when the content is tombstoned or predates the last clear.</returns>
    private static bool IsSuppressedImport(SqliteConnection connection, string hash, long when)
    {
        using var command = Command(connection,
            """
            SELECT EXISTS (SELECT 1 FROM deleted_hashes WHERE content_hash = $hash)
                OR $when <= coalesce((SELECT CAST(value AS INTEGER) FROM meta WHERE key = 'last_clear_utc'), -1);
            """);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$when", when);
        return Convert.ToInt64(command.ExecuteScalar()) != 0;
    }

    /// <summary>Runs a clearing DELETE and records <c>last_clear_utc</c> in one transaction.</summary>
    /// <param name="deleteSql">The DELETE statement.</param>
    /// <param name="now">The clear time.</param>
    /// <returns>Rows deleted.</returns>
    private int Clear(string deleteSql, DateTimeOffset now)
    {
        int removed;
        using var connection = Open();
        using (var transaction = connection.BeginTransaction())
        {
            using (var delete = Command(connection, deleteSql))
            {
                removed = delete.ExecuteNonQuery();
            }

            using (var meta = Command(connection, "INSERT OR REPLACE INTO meta (key, value) VALUES ('last_clear_utc', $now);"))
            {
                meta.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
                meta.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        if (removed > 0)
        {
            Execute(connection, "PRAGMA incremental_vacuum;");
        }

        return removed;
    }

    /// <summary>Deletes the oldest unprotected rows (by <see cref="RetentionKey"/>) until their total size fits <paramref name="maxBytes"/>.</summary>
    /// <param name="connection">Open connection inside the caller's transaction.</param>
    /// <param name="maxBytes">The size cap.</param>
    /// <param name="remaining">The unprotected payload left afterwards (what the size budget counts).</param>
    /// <returns>Rows deleted.</returns>
    private static int PruneBySize(SqliteConnection connection, long maxBytes, out long remaining)
    {
        long total = Convert.ToInt64(Scalar(connection, CountedBytesSql));
        remaining = total;
        if (total <= maxBytes)
        {
            return 0;
        }

        var victims = new List<long>();
        using (var oldest = Command(connection, $"SELECT id, size_bytes FROM clips WHERE {Unprotected} ORDER BY {RetentionKey} ASC, id ASC;"))
        using (var reader = oldest.ExecuteReader())
        {
            while (total > maxBytes && reader.Read())
            {
                victims.Add(reader.GetInt64(0));
                total -= reader.GetInt64(1);
            }
        }

        using var delete = Command(connection, "DELETE FROM clips WHERE id = $id;");
        var idParameter = delete.Parameters.Add("$id", SqliteType.Integer);
        foreach (var id in victims)
        {
            idParameter.Value = id;
            delete.ExecuteNonQuery();
        }

        // What the loop above left: the victims' sizes are already taken off.
        remaining = total;
        return victims.Count;
    }

    /// <summary>Inserts the payload rows of a clip, preserving their order as ordinals.</summary>
    /// <param name="connection">Open connection inside the caller's transaction.</param>
    /// <param name="clipId">Owning clip id.</param>
    /// <param name="formats">Formats in replay order.</param>
    private static void InsertFormats(SqliteConnection connection, long clipId, IReadOnlyList<ClipFormatData> formats)
    {
        using var insert = Command(connection, "INSERT INTO clip_formats (clip_id, ordinal, name, data) VALUES ($clip, $ordinal, $name, $data);");
        insert.Parameters.AddWithValue("$clip", clipId);
        var ordinal = insert.Parameters.Add("$ordinal", SqliteType.Integer);
        var name = insert.Parameters.Add("$name", SqliteType.Text);
        var data = insert.Parameters.Add("$data", SqliteType.Blob);
        for (int i = 0; i < formats.Count; i++)
        {
            ordinal.Value = i;
            name.Value = formats[i].Name;
            data.Value = formats[i].Data;
            insert.ExecuteNonQuery();
        }
    }

    /// <summary>Reads one entry through an existing connection.</summary>
    /// <param name="connection">Open connection.</param>
    /// <param name="id">The entry id.</param>
    /// <returns>The entry or <see langword="null"/>.</returns>
    private static ClipEntry? GetEntry(SqliteConnection connection, long id)
    {
        using var command = Command(connection, $"SELECT {EntryColumns} FROM clips c WHERE c.id = $id;");
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadEntry(reader) : null;
    }

    /// <summary>Materializes the current row of a reader selecting <see cref="EntryColumns"/>.</summary>
    /// <param name="reader">A reader positioned on a row.</param>
    /// <param name="searchQuality">How well the row matched a FUZZ search (<see cref="ClipEntry.SearchQuality"/>), or <see langword="null"/>.</param>
    /// <param name="foundByTitle">The query listed only cards found by their title (<see cref="ClipEntry.FoundByTitle"/>).</param>
    /// <returns>The entry snapshot.</returns>
    private static ClipEntry ReadEntry(SqliteDataReader reader, double? searchQuality = null, bool foundByTitle = false) => new()
    {
        Id = reader.GetInt64(0),
        Kind = (ClipKind)reader.GetInt32(1),
        Preview = reader.GetString(2),
        ContentHash = reader.GetString(3),
        CreatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)),
        LastUsedUtc = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(5)),
        UseCount = reader.GetInt32(6),
        IsPinned = reader.GetInt64(7) != 0,
        Origin = (ClipOrigin)reader.GetInt32(8),
        SourceAppName = reader.IsDBNull(9) ? null : reader.GetString(9),
        SourceAppPath = reader.IsDBNull(10) ? null : reader.GetString(10),
        SizeBytes = reader.GetInt64(11),
        FormatNames = reader.GetString(12).Split(FormatNameSeparator, StringSplitOptions.RemoveEmptyEntries),
        ImageWidth = reader.IsDBNull(13) ? null : reader.GetInt32(13),
        ImageHeight = reader.IsDBNull(14) ? null : reader.GetInt32(14),
        HasThumbnail = reader.GetInt64(15) != 0,
        GroupIds = reader.IsDBNull(16) ? [] : ParseIds(reader.GetString(16)),
        PathCount = reader.GetInt32(17),
        LastRunUtc = reader.IsDBNull(18) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(18)),
        SourceTitle = reader.IsDBNull(19) ? null : reader.GetString(19),
        EditedUtc = reader.IsDBNull(20) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(20)),

        // The file's details are only ever written together with its path (ClipStore.SourceFiles.cs): no path, no file.
        File = reader.IsDBNull(21) ? null : new SourceFile(
            reader.GetString(21),
            reader.IsDBNull(22) ? null : reader.GetInt64(22),
            reader.IsDBNull(23) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(23)),
            reader.IsDBNull(24) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(24)),
            reader.IsDBNull(25) ? null : reader.GetString(25)),

        // The title the user gave the card (ClipStore.Titles.cs): normalized as it is read, so a hand-edited value can never
        // reach the card as something the title dialog would not have stored.
        Title = CardTitles.FromStore(
            reader.IsDBNull(26) ? null : reader.GetString(26),
            reader.IsDBNull(27) ? null : reader.GetInt64(27),
            reader.IsDBNull(28) ? null : reader.GetInt64(28)),
        SearchQuality = searchQuality,
        FoundByTitle = foundByTitle,
    };

    /// <summary>Parses <c>group_concat</c>'s comma list (unspecified order) into ascending ids.</summary>
    /// <param name="csv">E.g. <c>"7,3"</c>.</param>
    /// <returns>E.g. [3, 7].</returns>
    private static long[] ParseIds(string csv)
    {
        var ids = csv.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => long.Parse(part, System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();
        Array.Sort(ids);
        return ids;
    }

    /// <summary>
    /// Binds a list of ids as numbered parameters (<c>$group0</c>, <c>$group1</c>, …) and returns their names for an
    /// <c>IN (…)</c> list, so no id is ever spliced into the SQL text.
    /// </summary>
    /// <param name="command">The command the parameters are added to (its text uses the returned list).</param>
    /// <param name="prefix">Parameter name prefix including the <c>$</c>; unique within the command.</param>
    /// <param name="ids">The ids; duplicates are bound once. Must not be empty: <c>IN ()</c> is a syntax error in SQLite.</param>
    /// <returns>E.g. <c>"$group0, $group1"</c>.</returns>
    /// <exception cref="ArgumentException"><paramref name="ids"/> is empty.</exception>
    private static string BindIds(SqliteCommand command, string prefix, IEnumerable<long> ids)
    {
        var names = new List<string>();
        foreach (var id in ids.Distinct())
        {
            var name = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{prefix}{names.Count}");
            command.Parameters.AddWithValue(name, id);
            names.Add(name);
        }

        return names.Count > 0 ? string.Join(", ", names) : throw new ArgumentException("At least one id is needed.", nameof(ids));
    }

    /// <summary>Creates a command bound to <paramref name="connection"/>.</summary>
    /// <param name="connection">Open connection.</param>
    /// <param name="sql">Statement text.</param>
    /// <returns>The command (caller disposes).</returns>
    private static SqliteCommand Command(SqliteConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return command;
    }

    /// <summary>Executes a statement without results.</summary>
    /// <param name="connection">Open connection.</param>
    /// <param name="sql">Statement text (may contain several statements).</param>
    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = Command(connection, sql);
        command.ExecuteNonQuery();
    }

    /// <summary>Executes a statement returning one value.</summary>
    /// <param name="connection">Open connection.</param>
    /// <param name="sql">Statement text.</param>
    /// <returns>The first column of the first row.</returns>
    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = Command(connection, sql);
        return command.ExecuteScalar();
    }

    /// <summary>Schema v1. External-content FTS5 with triggers; see the class remarks.</summary>
    private const string SchemaV1 =
        """
        CREATE TABLE IF NOT EXISTS meta (
            key   TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS clips (
            id              INTEGER PRIMARY KEY AUTOINCREMENT,
            kind            INTEGER NOT NULL,
            preview         TEXT    NOT NULL,
            search_text     TEXT    NOT NULL DEFAULT '',
            content_hash    TEXT    NOT NULL UNIQUE,
            created_utc     INTEGER NOT NULL,
            last_used_utc   INTEGER NOT NULL,
            use_count       INTEGER NOT NULL DEFAULT 1,
            is_pinned       INTEGER NOT NULL DEFAULT 0,
            pinned_utc      INTEGER,
            origin          INTEGER NOT NULL DEFAULT 0,
            source_app_name TEXT,
            source_app_path TEXT,
            size_bytes      INTEGER NOT NULL DEFAULT 0,
            format_names    TEXT    NOT NULL DEFAULT '',
            image_width     INTEGER,
            image_height    INTEGER,
            thumbnail       BLOB
        );

        CREATE INDEX IF NOT EXISTS ix_clips_recency ON clips (is_pinned DESC, last_used_utc DESC);
        CREATE INDEX IF NOT EXISTS ix_clips_kind ON clips (kind, last_used_utc DESC);

        CREATE TABLE IF NOT EXISTS clip_formats (
            clip_id INTEGER NOT NULL REFERENCES clips (id) ON DELETE CASCADE,
            ordinal INTEGER NOT NULL,
            name    TEXT    NOT NULL,
            data    BLOB    NOT NULL,
            PRIMARY KEY (clip_id, ordinal)
        ) WITHOUT ROWID;

        CREATE TABLE IF NOT EXISTS deleted_hashes (
            content_hash TEXT PRIMARY KEY,
            deleted_utc  INTEGER NOT NULL
        ) WITHOUT ROWID;

        CREATE VIRTUAL TABLE IF NOT EXISTS clips_fts USING fts5 (
            search_text,
            content = 'clips',
            content_rowid = 'id',
            tokenize = 'trigram'
        );

        CREATE TRIGGER IF NOT EXISTS clips_fts_ai AFTER INSERT ON clips BEGIN
            INSERT INTO clips_fts (rowid, search_text) VALUES (new.id, new.search_text);
        END;

        CREATE TRIGGER IF NOT EXISTS clips_fts_ad AFTER DELETE ON clips BEGIN
            INSERT INTO clips_fts (clips_fts, rowid, search_text) VALUES ('delete', old.id, old.search_text);
        END;

        CREATE TRIGGER IF NOT EXISTS clips_fts_au AFTER UPDATE OF search_text ON clips BEGIN
            INSERT INTO clips_fts (clips_fts, rowid, search_text) VALUES ('delete', old.id, old.search_text);
            INSERT INTO clips_fts (rowid, search_text) VALUES (new.id, new.search_text);
        END;
        """;

    /// <summary>
    /// Groups tables (added by <see cref="EnsureGroupsSchema"/>, see the class remarks). Memberships cascade
    /// with the entry (delete, prune) and with the group; <c>ix_clip_groups_group</c> serves the group filter
    /// and the per-group counts, the primary key serves "is this entry grouped".
    /// </summary>
    private const string SchemaGroups =
        """
        CREATE TABLE IF NOT EXISTS groups (
            id          INTEGER PRIMARY KEY AUTOINCREMENT,
            name        TEXT    NOT NULL,
            glyph       TEXT    NOT NULL,
            sort_order  INTEGER NOT NULL,
            created_utc INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS clip_groups (
            clip_id   INTEGER NOT NULL REFERENCES clips (id) ON DELETE CASCADE,
            group_id  INTEGER NOT NULL REFERENCES groups (id) ON DELETE CASCADE,
            added_utc INTEGER NOT NULL,
            PRIMARY KEY (clip_id, group_id)
        ) WITHOUT ROWID;

        CREATE INDEX IF NOT EXISTS ix_clip_groups_group ON clip_groups (group_id, clip_id);
        """;

    /// <summary>
    /// The "Forget forever" list (added by <see cref="EnsureForgottenSchema"/>, see the class remarks). The
    /// unique fingerprint serves the per-capture check; everything else is content-free display data.
    /// AUTOINCREMENT keeps an id from being reused, so a stale "Allow again" can never hit a newer entry.
    /// </summary>
    private const string SchemaForgotten =
        """
        CREATE TABLE IF NOT EXISTS forgotten (
            id               INTEGER PRIMARY KEY AUTOINCREMENT,
            fingerprint      TEXT    NOT NULL UNIQUE,
            kind             INTEGER NOT NULL,
            text_length      INTEGER,
            file_count       INTEGER,
            image_width      INTEGER,
            image_height     INTEGER,
            source_app_name  TEXT,
            forgotten_utc    INTEGER NOT NULL,
            blocked_count    INTEGER NOT NULL DEFAULT 0,
            last_blocked_utc INTEGER
        );
        """;
}
