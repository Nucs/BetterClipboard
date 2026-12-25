using System.Globalization;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;
using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Storage;

/// <summary>Reading what is left of a damaged history into a new one, for <see cref="Repair"/>.</summary>
public sealed partial class ClipStore
{
    /// <summary>What <see cref="Salvage"/> brought over and what it could not.</summary>
    private sealed class SalvageCounts
    {
        /// <summary>Entries brought over with everything they had.</summary>
        public long Whole { get; set; }

        /// <summary>Entries whose content is there, without some of their details or a second format.</summary>
        public long Reduced { get; set; }

        /// <summary>Entries known to have existed of which nothing could be read.</summary>
        public long Lost { get; set; }

        /// <summary>Archived prompts brought over.</summary>
        public long Prompts { get; set; }

        /// <summary>Archived prompts known to have existed that could not be read.</summary>
        public long PromptsLost { get; set; }

        /// <summary>
        /// Whether more may be lost than the two counts say: no index that names every entry (or prompt) could be read to its
        /// end, so nobody knows how many there were.
        /// </summary>
        public bool LostIsMinimum { get; set; }

        /// <summary>Whether a smaller table could not be read to its end.</summary>
        public bool ListsIncomplete { get; set; }
    }

    /// <summary>
    /// Copies every row that can still be read from a damaged database into a new one, entry by entry.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Around the damage.</b> A table is read from its start until a page fails, then from its end back to there; only the
    /// rows on the failed pages are missing then. Those of the history are looked up one by one after that, by the ids its
    /// indexes and the payload table still name.
    /// </para>
    /// <para>
    /// <b>Nearly everything is there twice.</b> A text or a file list lies in its entry's row (the search text) and again among
    /// its formats, and an entry's time, pin and content hash lie in the indexes too. So an entry whose row is lost is made
    /// again from its formats, and one whose formats are lost from its search text, when the hash proves that this is all of
    /// it. Only a picture's bytes and a very long text are there once.
    /// </para>
    /// <para>
    /// <b>Deleted stays deleted.</b> Only rows are read, never free pages. When the lists that keep deleted items out of
    /// imports may miss a row, the time of the repair becomes the time of the last clear, so that no import brings an older
    /// item back.
    /// </para>
    /// </remarks>
    private sealed class Salvage
    {
        /// <summary>Entries read at once: enough to be quick, few enough that their thumbnails fit into memory.</summary>
        private const int BatchSize = 100;

        /// <summary>
        /// The longest gap between two readable stretches that is tried id by id without any index naming the ids in it. A
        /// statement that fails costs about 0.1 ms.
        /// </summary>
        private const long LongestBlindGap = 100_000;

        /// <summary>The icon of a group whose own row was lost while its members still name it: a folder.</summary>
        private const string RecoveredGroupGlyph = "\uE8B7";

        private readonly SqliteConnection source;
        private readonly SqliteConnection target;
        private readonly DateTimeOffset now;
        private readonly IProgress<double>? progress;
        private readonly CancellationToken cancellationToken;
        private readonly SalvageCounts counts = new();

        /// <summary>The entries brought over so far, by id.</summary>
        private readonly HashSet<long> copied = [];

        /// <summary>What the indexes and the payload table know of entries whose own row could not be read.</summary>
        private readonly Dictionary<long, KnownEntry> known = [];

        /// <summary>The columns of <c>clips</c> both databases have, the id first.</summary>
        private string[] clipColumns = [];

        /// <summary>How many entries there are to read, for the progress; 0 when nothing could tell.</summary>
        private long expected;

        /// <summary>Whether the payload table can be read at all.</summary>
        private bool hasFormats;

        /// <summary>
        /// Prepares the copy; nothing is read yet.
        /// </summary>
        /// <param name="source">The damaged database, open for reading.</param>
        /// <param name="target">The new database with its tables, inside a transaction, foreign keys off.</param>
        /// <param name="now">Clock for entries whose time was lost.</param>
        /// <param name="progress">Receives how much is done, from 0 to 1, or <see langword="null"/>.</param>
        /// <param name="cancellationToken">Stops the copy between two rows.</param>
        public Salvage(SqliteConnection source, SqliteConnection target, DateTimeOffset now, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            this.source = source;
            this.target = target;
            this.now = now;
            this.progress = progress;
            this.cancellationToken = cancellationToken;
        }

        /// <summary>One entry as the indexes know it, for when its row is gone.</summary>
        private sealed class KnownEntry
        {
            /// <summary>When it was used last (Unix milliseconds), or <see langword="null"/>.</summary>
            public long? LastUsed { get; set; }

            /// <summary>Whether it was pinned.</summary>
            public bool Pinned { get; set; }

            /// <summary>Its content hash, or <see langword="null"/>.</summary>
            public string? Hash { get; set; }
        }

        /// <summary>Copies everything.</summary>
        /// <returns>What was saved.</returns>
        /// <exception cref="HistoryUnreadableException">
        /// Neither an entry nor a prompt can be read: nothing to save. An empty history in the damaged one's place would only
        /// look like a repaired one.
        /// </exception>
        /// <exception cref="OperationCanceledException">The copy was cancelled.</exception>
        /// <exception cref="SqliteException">The new database could not be written.</exception>
        public SalvageCounts Run()
        {
            clipColumns = CommonColumns("clips");
            hasFormats = CommonColumns("clip_formats").Length > 0;
            if (clipColumns.Length == 0 && !hasFormats)
            {
                throw new HistoryUnreadableException("Nothing of the damaged history can be read: its tables are not listed any more.");
            }

            // The fix-ups a new database marks as done never ran on the old one's rows: what the old one says counts.
            Execute(target, "DELETE FROM meta;");
            bool stateWhole = CopyTable("meta", "rowid");
            CopyTable("groups", "id");
            CopyEntries();
            CopyTable("clip_groups", "clip_id, group_id");
            bool deletedWhole = CopyTable("deleted_hashes", "content_hash");
            CopyTable("forgotten", "id");
            CopyPrompts();
            if (counts.LostIsMinimum && counts.Whole + counts.Reduced + counts.Prompts == 0)
            {
                throw new HistoryUnreadableException("Nothing of the damaged history can be read: neither an entry nor a prompt.");
            }

            CopyTable("prompt_files", "agent, file_key");
            deletedWhole &= CopyTable("prompt_tombstones", "agent, text_hash");
            CopyTable("tracked_documents", "scope, doc_key");
            CopySequences();
            MendReferences();
            if (!stateWhole || !deletedWhole)
            {
                KeepOlderImportsOut();
            }

            progress?.Report(1);
            return counts;
        }

        /// <summary>
        /// The columns a table has in both databases, in the new one's order: an older version's file lacks the newer ones, and
        /// a newer version's extra ones stay in the file that is set aside.
        /// </summary>
        /// <param name="table">The table.</param>
        /// <returns>The names; empty when the damaged database does not have the table, or cannot say.</returns>
        private string[] CommonColumns(string table)
        {
            var old = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Read($"SELECT name FROM pragma_table_info('{table}');", row => old.Add((string)row[0]!));
            var columns = new List<string>();
            using var command = Command(target, $"SELECT name FROM pragma_table_info('{table}') ORDER BY cid;");
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (old.Contains(reader.GetString(0)))
                {
                    columns.Add(reader.GetString(0));
                }
            }

            return [.. columns];
        }

        /// <summary>
        /// Copies one of the smaller tables: from its start until a page fails, then from its end back to there.
        /// </summary>
        /// <param name="table">The table.</param>
        /// <param name="key">What its rows are stored by, as an <c>ORDER BY</c> list.</param>
        /// <returns><see langword="true"/> when every row was read (also for a table the old database never had).</returns>
        private bool CopyTable(string table, string key)
        {
            var columns = CommonColumns(table);
            if (columns.Length == 0)
            {
                return true;
            }

            using var insert = InsertInto(table, columns);
            string select = $"SELECT {string.Join(", ", columns)} FROM {table} ORDER BY ";
            bool whole = Read($"{select}{key};", row =>
            {
                Insert(insert, row);
                return true;
            });
            if (!whole)
            {
                // A row that is there already is the end of the first stretch: everything readable was read.
                string backwards = string.Join(", ", key.Split(", ").Select(column => column + " DESC"));
                Read($"{select}{backwards};", row => Insert(insert, row));
                counts.ListsIncomplete = true;
                AppLog.Warn($"History repair: the table {table} could not be read to its end; some of its rows may be missing.");
            }

            return whole;
        }

        /// <summary>
        /// Copies the history itself: the readable stretches in batches, then the ids in between, then the entries whose row is
        /// gone but whose content is not.
        /// </summary>
        private void CopyEntries()
        {
            if (clipColumns.Length > 0)
            {
                expected = Count("clips");
                string select = $"SELECT {string.Join(", ", clipColumns)} FROM clips";
                using var insert = InsertInto("clips", clipColumns);
                long last = long.MinValue;
                bool whole = ReadBatches(
                    () => $"{select} WHERE id > {last.ToString(CultureInfo.InvariantCulture)} ORDER BY id LIMIT {BatchSize};",
                    row => CopyEntry(insert, last = (long)row[0]!, row));
                long first = long.MaxValue;
                if (!whole)
                {
                    ReadBatches(
                        () => $"{select} WHERE id > {last.ToString(CultureInfo.InvariantCulture)} AND id < {first.ToString(CultureInfo.InvariantCulture)} ORDER BY id DESC LIMIT {BatchSize};",
                        row => CopyEntry(insert, first = (long)row[0]!, row));
                    ReadIndexes();
                    foreach (long id in IdsBetween(last, first))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        Read($"{select} WHERE id = {id.ToString(CultureInfo.InvariantCulture)};", row =>
                        {
                            CopyEntry(insert, id, row);
                            return false;
                        });
                    }
                }
            }
            else
            {
                ReadIndexes();
            }

            RebuildEntries();
        }

        /// <summary>The ids between the two readable stretches that are worth a look of their own.</summary>
        /// <param name="last">The last id of the first stretch.</param>
        /// <param name="first">The first id of the second one, or <see cref="long.MaxValue"/> when there is none.</param>
        /// <returns>Every id the indexes know there; without a usable index, every number of a gap that is not too long.</returns>
        private List<long> IdsBetween(long last, long first)
        {
            var ids = known.Keys.Where(id => id > last && id < first && !copied.Contains(id)).Order().ToList();
            if (ids.Count == 0 && last > 0 && first < long.MaxValue && first - last <= LongestBlindGap)
            {
                for (long id = last + 1; id < first; id++)
                {
                    ids.Add(id);
                }
            }

            return ids;
        }

        /// <summary>
        /// Brings one entry over: its row, and its formats. An entry that lost a format is kept when what is left is still the
        /// same content; one that lost its content is not, since it would show in the list and paste nothing.
        /// </summary>
        /// <param name="insert">The prepared insert into <c>clips</c>.</param>
        /// <param name="id">The entry's id.</param>
        /// <param name="row">Its values, in the order of <see cref="clipColumns"/>.</param>
        private void CopyEntry(SqliteCommand insert, long id, object?[] row)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!copied.Add(id))
            {
                return;
            }

            string[] names = ((string)Value(row, "format_names")!).Split(FormatNameSeparator, StringSplitOptions.RemoveEmptyEntries);
            var formats = ReadFormats(id, names.Length, out bool complete);
            if (!complete)
            {
                // In the order they had: a paste offers them that way, and the first one is what most programs take.
                formats = [.. StillTheSame(row, formats).OrderBy(f => Array.IndexOf(names, f.Name))];
                if (formats.Count == 0)
                {
                    counts.Lost++;
                    ReportProgress();
                    return;
                }

                SetValue(row, "format_names", string.Join(FormatNameSeparator, formats.Select(f => f.Name)));
                SetValue(row, "size_bytes", formats.Sum(f => f.Data.LongLength));
            }

            // A second row with the same content cannot be: the damaged unique index may have let one in. The first one stays.
            if (Insert(insert, row))
            {
                InsertFormats(target, id, formats);

                // An entry whose one format came back from its search text lacks nothing.
                _ = formats.Count >= names.Length ? counts.Whole++ : counts.Reduced++;
            }

            ReportProgress();
        }

        /// <summary>
        /// What can stand for an entry some of whose formats could not be read: the remaining formats when they are the same
        /// content, else the text its row holds for the search, when the content hash proves that this is all of it.
        /// </summary>
        /// <param name="row">The entry's values.</param>
        /// <param name="formats">The formats that were read.</param>
        /// <returns>The formats to keep; empty when the content is lost.</returns>
        private IReadOnlyList<ClipFormatData> StillTheSame(object?[] row, IReadOnlyList<ClipFormatData> formats)
        {
            string hash = (string)Value(row, "content_hash")!;
            var remaining = new ClipCapture { Formats = formats };
            if ((ClipKind)Convert.ToInt32(Value(row, "kind"), CultureInfo.InvariantCulture) == ClipKind.Image)
            {
                // A picture is known by its pixels, which nothing here can compute; its bytes passed their checksums.
                return ContentClassifier.FindPrimaryImage(remaining) is null ? [] : formats;
            }

            if (formats.Count > 0 && ContentClassifier.Classify(remaining)?.ContentHash == hash)
            {
                return formats;
            }

            // The search text is a text itself, or a file list's paths, one a line; it is cut when it is long, which the hash
            // tells.
            string text = (string)Value(row, "search_text")!;
            if (text.Length == 0)
            {
                return [];
            }

            if (ContentHasher.ForText(text) == hash)
            {
                return [new ClipFormatData(ClipFormatNames.UnicodeText, UnicodeTextCodec.Encode(text)), .. formats.Where(f => f.Name != ClipFormatNames.UnicodeText)];
            }

            string[] paths = text.Split('\n');
            return ContentHasher.ForFiles(paths) == hash
                ? [new ClipFormatData(ClipFormatNames.HDrop, DropFilesCodec.Encode(paths)), .. formats.Where(f => f.Name != ClipFormatNames.HDrop)]
                : [];
        }

        /// <summary>
        /// Makes the entries again whose row could not be read, from their formats and what the indexes know of them, and counts
        /// those of which nothing is left.
        /// </summary>
        private void RebuildEntries()
        {
            var missing = known.Keys.Where(id => !copied.Contains(id)).Order().ToList();
            if (missing.Count == 0)
            {
                return;
            }

            using var insert = InsertInto("clips",
                ["id", "kind", "preview", "search_text", "content_hash", "created_utc", "last_used_utc", "is_pinned", "pinned_utc", "size_bytes", "format_names", "path_count", "retain_from_utc"]);
            long newest = missing[^1];
            foreach (long id in missing)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var facts = known[id];
                var formats = ReadFormats(id, null, out _);
                var classified = formats.Count == 0 ? null : ContentClassifier.Classify(new ClipCapture { Formats = formats });

                // Everything but a picture proves itself by its hash: another one means that the format it was made from is gone.
                if (classified is null || (facts.Hash is not null && classified.Kind != ClipKind.Image && classified.ContentHash != facts.Hash))
                {
                    counts.Lost++;
                    continue;
                }

                // Without a time of its own an entry goes by its number, just before now: the order stays, the date is unknown.
                long time = facts.LastUsed ?? now.ToUnixTimeMilliseconds() - (newest - id) - 1;
                bool inserted = Insert(insert,
                [
                    id, (int)classified.Kind, classified.Preview, classified.SearchText, facts.Hash ?? classified.ContentHash, time, time,
                    facts.Pinned ? 1 : 0, facts.Pinned ? time : null, formats.Sum(f => f.Data.LongLength),
                    string.Join(FormatNameSeparator, formats.Select(f => f.Name)), classified.PathCount,

                    // Its retention clock starts over: the limits must not take at once what was just saved.
                    now.ToUnixTimeMilliseconds(),
                ]);
                if (inserted)
                {
                    copied.Add(id);
                    InsertFormats(target, id, formats);
                    counts.Reduced++;
                }
            }
        }

        /// <summary>
        /// Collects what the indexes and the payload table still say about the entries (<see cref="known"/>): their ids, times,
        /// pins and hashes. Each is read from both ends, like every table.
        /// </summary>
        private void ReadIndexes()
        {
            // An index that was read to its end names every entry there is. Only without one may the payload table name entries
            // too: a leftover payload of a deleted entry must never bring that entry back.
            bool allNamed = false;
            if (clipColumns.Length > 0)
            {
                allNamed = ReadBothWays("SELECT id, is_pinned, last_used_utc FROM clips INDEXED BY ix_clips_recency ORDER BY ", ["is_pinned DESC, last_used_utc DESC", "is_pinned, last_used_utc"], row =>
                {
                    var entry = Known((long)row[0]!);
                    entry.Pinned = Convert.ToInt64(row[1], CultureInfo.InvariantCulture) != 0;
                    entry.LastUsed = Convert.ToInt64(row[2], CultureInfo.InvariantCulture);
                });
                allNamed |= ReadBothWays("SELECT id, content_hash FROM clips INDEXED BY sqlite_autoindex_clips_1 ORDER BY ", ["content_hash", "content_hash DESC"], row =>
                    Known((long)row[0]!).Hash = (string)row[1]!);
            }

            if (!allNamed)
            {
                counts.LostIsMinimum = true;
                if (hasFormats)
                {
                    ReadBothWays("SELECT clip_id FROM clip_formats ORDER BY ", ["clip_id, ordinal", "clip_id DESC, ordinal DESC"], row => Known((long)row[0]!));
                }
            }
        }

        /// <summary>Reads an index from its start, and from its end as well when a page of it cannot be read.</summary>
        /// <param name="select">The query up to its order.</param>
        /// <param name="orders">The index's own order, and the same one backwards; any other would make SQLite sort.</param>
        /// <param name="row">Takes a row's values; a row may come twice.</param>
        /// <returns><see langword="true"/> when the index was read to its end.</returns>
        private bool ReadBothWays(string select, string[] orders, Action<object?[]> row)
        {
            bool Take(object?[] values)
            {
                row(values);
                return true;
            }

            if (Read($"{select}{orders[0]};", Take))
            {
                return true;
            }

            Read($"{select}{orders[1]};", Take);
            return false;
        }

        /// <summary>The facts collected about an entry so far, made on first use.</summary>
        /// <param name="id">The entry's id.</param>
        /// <returns>The facts.</returns>
        private KnownEntry Known(long id)
        {
            if (!known.TryGetValue(id, out var entry))
            {
                known[id] = entry = new KnownEntry();
            }

            return entry;
        }

        /// <summary>Reads an entry's formats, and when a page fails, each one on its own.</summary>
        /// <param name="id">The entry's id.</param>
        /// <param name="expectedCount">How many it had, from its row; <see langword="null"/> when that is not known.</param>
        /// <param name="complete">Whether all of them were read.</param>
        /// <returns>The formats in their order.</returns>
        private IReadOnlyList<ClipFormatData> ReadFormats(long id, int? expectedCount, out bool complete)
        {
            complete = false;
            if (!hasFormats)
            {
                return [];
            }

            string select = $"SELECT ordinal, name, data FROM clip_formats WHERE clip_id = {id.ToString(CultureInfo.InvariantCulture)}";
            var formats = new SortedDictionary<long, ClipFormatData>();
            bool Take(object?[] row)
            {
                formats[(long)row[0]!] = new ClipFormatData((string)row[1]!, (byte[])row[2]!);
                return true;
            }

            bool whole = Read($"{select} ORDER BY ordinal;", Take);
            if (!whole)
            {
                // An unknown number of formats: no app offers as many as this.
                for (int ordinal = 0; ordinal < (expectedCount ?? 64); ordinal++)
                {
                    if (!formats.ContainsKey(ordinal))
                    {
                        Read($"{select} AND ordinal = {ordinal.ToString(CultureInfo.InvariantCulture)};", Take);
                    }
                }
            }

            // The page that failed may be the next entry's: what counts is whether all of this one's formats came.
            complete = expectedCount is { } count ? formats.Count >= count : whole;
            return [.. formats.Values];
        }

        /// <summary>Copies the prompt archive, and counts what its indexes name and its rows do not give.</summary>
        private void CopyPrompts()
        {
            var columns = CommonColumns("prompts");
            if (columns.Length == 0)
            {
                return;
            }

            var ids = new HashSet<long>();
            using var insert = InsertInto("prompts", columns);
            string select = $"SELECT {string.Join(", ", columns)} FROM prompts";
            bool Take(object?[] row)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!ids.Add((long)row[0]!))
                {
                    return false;
                }

                counts.Prompts += Insert(insert, row) ? 1 : 0;
                return true;
            }

            if (Read($"{select} ORDER BY id;", Take))
            {
                return;
            }

            Read($"{select} ORDER BY id DESC;", Take);
            var named = new HashSet<long>();
            counts.LostIsMinimum |= !ReadBothWays("SELECT id FROM prompts INDEXED BY ix_prompts_sent ORDER BY ", ["agent, sent_utc DESC", "agent DESC, sent_utc"], row => named.Add((long)row[0]!));
            foreach (long id in named.Except(ids).Order().ToList())
            {
                Read($"{select} WHERE id = {id.ToString(CultureInfo.InvariantCulture)};", Take);
            }

            counts.PromptsLost = named.Except(ids).Count();
        }

        /// <summary>
        /// Carries the counters over that keep a number from being given out twice: a later "Allow again" or a card still on
        /// screen must never meet another entry under an old number.
        /// </summary>
        private void CopySequences()
        {
            using var raise = Command(target, "UPDATE sqlite_sequence SET seq = max(seq, $seq) WHERE name = $name;");
            var sequence = raise.Parameters.Add("$seq", SqliteType.Integer);
            var name = raise.Parameters.Add("$name", SqliteType.Text);
            using var add = Command(target, "INSERT INTO sqlite_sequence (name, seq) SELECT $name, $seq WHERE NOT EXISTS (SELECT 1 FROM sqlite_sequence WHERE name = $name);");
            var addedSequence = add.Parameters.Add("$seq", SqliteType.Integer);
            var addedName = add.Parameters.Add("$name", SqliteType.Text);
            Read("SELECT name, seq FROM sqlite_sequence;", row =>
            {
                addedName.Value = name.Value = row[0];
                addedSequence.Value = sequence.Value = row[1];
                add.ExecuteNonQuery();
                raise.ExecuteNonQuery();
                return true;
            });
        }

        /// <summary>
        /// Puts right what points at rows that are gone. A group whose own row was lost comes back under a plain name, because
        /// its members would otherwise lose the protection from the limits that being in a group gives them.
        /// </summary>
        private void MendReferences()
        {
            using (var groups = Command(target,
                """
                INSERT INTO groups (id, name, glyph, sort_order, created_utc)
                SELECT DISTINCT group_id, 'Group ' || group_id, $glyph, (SELECT coalesce(max(sort_order), 0) FROM groups) + group_id, $now
                FROM clip_groups WHERE group_id NOT IN (SELECT id FROM groups) AND clip_id IN (SELECT id FROM clips);
                """))
            {
                groups.Parameters.AddWithValue("$glyph", RecoveredGroupGlyph);
                groups.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
                groups.ExecuteNonQuery();
            }

            Execute(target,
                """
                DELETE FROM clip_groups WHERE clip_id NOT IN (SELECT id FROM clips) OR group_id NOT IN (SELECT id FROM groups);
                UPDATE tracked_documents SET clip_id = NULL WHERE clip_id IS NOT NULL AND clip_id NOT IN (SELECT id FROM clips);
                """);
        }

        /// <summary>Makes the repair count as the last "clear history" for imports (see the class remarks).</summary>
        private void KeepOlderImportsOut()
        {
            using var clear = Command(target, "INSERT OR REPLACE INTO meta (key, value) VALUES ('last_clear_utc', $now);");
            clear.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
            clear.ExecuteNonQuery();
        }

        /// <summary>Reads a query in batches until one comes back empty.</summary>
        /// <param name="next">The query of the next batch; it must start behind the last row handled.</param>
        /// <param name="row">Handles one row. It may run other statements: the batch is read to its end first.</param>
        /// <returns><see langword="false"/> when a batch met a page that cannot be read; the rows before it were handled.</returns>
        private bool ReadBatches(Func<string> next, Action<object?[]> row)
        {
            while (true)
            {
                var batch = new List<object?[]>(BatchSize);
                bool whole = Read(next(), values =>
                {
                    batch.Add(values);
                    return true;
                });
                batch.ForEach(row);
                if (!whole)
                {
                    return false;
                }

                if (batch.Count == 0)
                {
                    return true;
                }
            }
        }

        /// <summary>
        /// Runs a query against the damaged database and hands every row over, until its end, until a page cannot be read, or
        /// until the caller has enough.
        /// </summary>
        /// <param name="sql">The query, built from constants and numbers only.</param>
        /// <param name="row">Takes a row's values; returns <see langword="false"/> to stop.</param>
        /// <returns><see langword="true"/> unless a page could not be read.</returns>
        /// <remarks>
        /// Only failures of reading are caught. What <paramref name="row"/> throws (the new database, a cancellation) ends the
        /// repair.
        /// </remarks>
        private bool Read(string sql, Func<object?[], bool> row)
        {
            for (int attempt = 0; ; attempt++)
            {
                using var command = Command(source, sql);
                SqliteDataReader reader;
                try
                {
                    reader = command.ExecuteReader();
                }
                catch (SqliteException ex) when (IsUnreadable(ex))
                {
                    // Reading the list of tables stops at a damaged page of it once and then goes on without it.
                    if (attempt == 0)
                    {
                        continue;
                    }

                    return false;
                }

                using (reader)
                {
                    while (true)
                    {
                        object?[] values;
                        try
                        {
                            if (!reader.Read())
                            {
                                return true;
                            }

                            values = new object?[reader.FieldCount];
                            for (int i = 0; i < values.Length; i++)
                            {
                                values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                            }
                        }
                        catch (SqliteException ex) when (IsUnreadable(ex))
                        {
                            return false;
                        }

                        if (!row(values))
                        {
                            return true;
                        }
                    }
                }
            }
        }

        /// <summary>Whether a failure of reading means "this part is gone", so that the copy goes on around it.</summary>
        /// <param name="exception">SQLite's failure.</param>
        /// <returns><see langword="true"/> for a damaged page, one the drive cannot read, and a table whose definition is gone (SQLite's plain error).</returns>
        private static bool IsUnreadable(SqliteException exception) =>
            exception.SqliteErrorCode is HistoryFailure.Corrupt or HistoryFailure.NotADatabase or HistoryFailure.InputOutput or 1;

        /// <summary>How many rows a table has by its smallest index, or its counter when that cannot be read; 0 when nothing can tell.</summary>
        /// <param name="table">The table.</param>
        /// <returns>The number, for the progress only.</returns>
        private long Count(string table)
        {
            long count = 0;
            bool Take(object?[] row)
            {
                count = (long)row[0]!;
                return false;
            }

            if (!Read($"SELECT count(*) FROM {table};", Take))
            {
                Read($"SELECT seq FROM sqlite_sequence WHERE name = '{table}';", Take);
            }

            return count;
        }

        /// <summary>Tells the listener how far the history is, which is nearly all of the work.</summary>
        private void ReportProgress()
        {
            if (progress is not null && expected > 0 && copied.Count % 25 == 1)
            {
                progress.Report(Math.Min(0.99, copied.Count / (double)expected));
            }
        }

        /// <summary>One value of an entry's row.</summary>
        /// <param name="row">The values, in the order of <see cref="clipColumns"/>.</param>
        /// <param name="column">The column; one of schema version 1, which every history has.</param>
        /// <returns>The value.</returns>
        private object? Value(object?[] row, string column) => row[Array.IndexOf(clipColumns, column)];

        /// <summary>Replaces one value of an entry's row.</summary>
        /// <param name="row">The values.</param>
        /// <param name="column">The column (see <see cref="Value"/>).</param>
        /// <param name="value">The new value.</param>
        private void SetValue(object?[] row, string column, object value) => row[Array.IndexOf(clipColumns, column)] = value;

        /// <summary>Prepares an insert that skips a row whose key is taken.</summary>
        /// <param name="table">The table of the new database.</param>
        /// <param name="columns">The columns, in the order the values will come.</param>
        /// <returns>The command, for <see cref="Insert"/>.</returns>
        private SqliteCommand InsertInto(string table, string[] columns)
        {
            var command = Command(target, $"INSERT OR IGNORE INTO {table} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", columns.Select((_, i) => "$" + i.ToString(CultureInfo.InvariantCulture)))});");
            for (int i = 0; i < columns.Length; i++)
            {
                command.Parameters.Add(new SqliteParameter { ParameterName = "$" + i.ToString(CultureInfo.InvariantCulture) });
            }

            return command;
        }

        /// <summary>Inserts one row.</summary>
        /// <param name="command">From <see cref="InsertInto"/>.</param>
        /// <param name="row">The values, <see langword="null"/> for NULL.</param>
        /// <returns><see langword="false"/> when a row with that key was there already.</returns>
        /// <exception cref="SqliteException">The new database could not be written.</exception>
        private static bool Insert(SqliteCommand command, object?[] row)
        {
            for (int i = 0; i < row.Length; i++)
            {
                command.Parameters[i].Value = row[i] ?? DBNull.Value;
            }

            return command.ExecuteNonQuery() > 0;
        }
    }
}
