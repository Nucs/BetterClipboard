using BetterClipboard.Core.Content;
using BetterClipboard.Core.Editing;
using BetterClipboard.Core.Model;
using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Storage;

/// <summary>
/// What saving an edit wrote (<see cref="ClipStore.ReplaceContent"/>, <see cref="ClipStore.InsertEditedCopy"/>): the outcome
/// the editor reports, and what the history service must announce.
/// </summary>
/// <param name="Outcome">The outcome, with the card that holds the edit now.</param>
/// <param name="IsNew">Whether a new card was inserted (announced as added; otherwise as updated).</param>
/// <param name="GroupsChanged">Whether group memberships changed (the groups column's counts follow).</param>
internal sealed record EditWrite(ClipEditOutcome Outcome, bool IsNew, bool GroupsChanged);

/// <summary>
/// The panel editor's writes (CLAUDE.md §2.71): a card's text replaced in place, or the edit stored as a new card.
/// </summary>
/// <remarks>
/// <para>
/// <b>In place</b> keeps everything that is the card's rather than its text's — its id, its place in the list
/// (<c>last_used_utc</c>), its use count, pin, groups, title, source and first-copied time — and replaces the text and its
/// derivatives: kind (a formatted copy saved as plain text becomes text; a text edited into a URL becomes a link), preview,
/// search text, hash, path count, size and formats; <c>edited_utc</c> is set, which the card's caption shows. The replaced
/// text is tombstoned like a deleted card's: Windows' own clipboard history still holds it and is imported at every start,
/// and would otherwise bring it back as a card of its own. A live copy of the old text lifts the tombstone, as for any
/// deleted card: copying it again is a new event.
/// </para>
/// <para>
/// <b>A new card</b> goes through <see cref="UpsertCore"/> with <see cref="ClipOrigin.Edited"/>: a card holding exactly the
/// edited text already is moved up instead (it is that card), a tombstone is lifted. It joins the original's groups and
/// takes its pin, so it shows where the user edited it — a group view, the Pinned tab — and its title (CLAUDE.md §2.73) when
/// it has none of its own.
/// </para>
/// </remarks>
public sealed partial class ClipStore
{
    /// <summary>Whether a tracked document (a Notepad++ tab, CLAUDE.md §2.41) maps to a card: the editor must then save a new card.</summary>
    /// <param name="clipId">The card's id.</param>
    /// <returns><see langword="true"/> when some document's text is this card.</returns>
    /// <exception cref="SqliteException">The read failed.</exception>
    public bool IsTracked(long clipId)
    {
        using var connection = Open();
        using var command = Command(connection, "SELECT EXISTS (SELECT 1 FROM tracked_documents WHERE clip_id = $id);");
        command.Parameters.AddWithValue("$id", clipId);
        return command.ExecuteScalar() is long found && found != 0;
    }

    /// <summary>
    /// Replaces a card's text in place (see the class remarks), or — when another card holds exactly the edited text
    /// already — merges the card into that one: it takes the edited card's pin and groups, its title when it has none of its
    /// own, and the later of the two places, and the edited card goes. Either way the replaced text is tombstoned. One
    /// transaction.
    /// </summary>
    /// <remarks>
    /// The card that holds the edit afterwards holds what the user typed, so a tracked document (a Notepad++ tab) that held it
    /// alone no longer does (CLAUDE.md §2.41, <see cref="DisownEntry"/>): the tab's next change becomes a new copy instead of
    /// rewriting the edit. That matters for the merge, whose card may be a tab's; the editor never changes a card a document
    /// maps to in place (<see cref="ClipEdits.MustSaveAsCopy"/>), and the in-place branch disowns too only so that a caller
    /// skipping that rule still cannot lose an edit.
    /// </remarks>
    /// <param name="id">The edited card.</param>
    /// <param name="capture">The edited content (<see cref="ClipOrigin.Edited"/>; its time is the edit's).</param>
    /// <param name="classified">Its classification.</param>
    /// <returns>
    /// What was written; <see langword="null"/> when the card no longer exists (nothing written: the caller stores the edit
    /// as a new card instead).
    /// </returns>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">A read or write failed; nothing is changed.</exception>
    internal EditWrite? ReplaceContent(long id, ClipCapture capture, ClassifiedClip classified)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(classified);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        string? oldHash = null;
        bool pinned = false;
        long pinnedUtc = 0;
        long lastUsed = 0;
        using (var read = Command(connection, "SELECT content_hash, is_pinned, coalesce(pinned_utc, 0), last_used_utc FROM clips WHERE id = $id;"))
        {
            read.Parameters.AddWithValue("$id", id);
            using var reader = read.ExecuteReader();
            if (reader.Read())
            {
                oldHash = reader.GetString(0);
                pinned = reader.GetInt64(1) != 0;
                pinnedUtc = reader.GetInt64(2);
                lastUsed = reader.GetInt64(3);
            }
        }

        if (oldHash is null)
        {
            return null;
        }

        if (string.Equals(oldHash, classified.ContentHash, StringComparison.Ordinal))
        {
            // The same text (the user changed nothing, or changed it back): nothing to write, and a formatted copy keeps
            // its formatting.
            return new EditWrite(new ClipEditOutcome(ClipEditOutcomeKind.Unchanged, GetEntry(connection, id)), IsNew: false, GroupsChanged: false);
        }

        long when = capture.CapturedAtUtc.ToUnixTimeMilliseconds();
        long? holder;
        using (var find = Command(connection, "SELECT id FROM clips WHERE content_hash = $hash AND id <> $id;"))
        {
            find.Parameters.AddWithValue("$hash", classified.ContentHash);
            find.Parameters.AddWithValue("$id", id);
            holder = find.ExecuteScalar() as long?;
        }

        EditWrite write;
        if (holder is { } other)
        {
            // The hash is unique, so two cards cannot hold one text: the card that has it already takes over the edited
            // card's pin, groups and place, which the user expects of "this card" after the edit.
            using (var merge = Command(connection,
                """
                UPDATE clips SET
                    is_pinned = max(is_pinned, $pinned),
                    pinned_utc = CASE WHEN $pinned = 1 THEN coalesce(pinned_utc, $pinnedUtc) ELSE pinned_utc END,
                    last_used_utc = max(last_used_utc, $lastUsed),
                    edited_utc = max(coalesce(edited_utc, 0), $when)
                WHERE id = $holder;
                """))
            {
                merge.Parameters.AddWithValue("$pinned", pinned ? 1 : 0);
                merge.Parameters.AddWithValue("$pinnedUtc", pinnedUtc != 0 ? pinnedUtc : when);
                merge.Parameters.AddWithValue("$lastUsed", lastUsed);
                merge.Parameters.AddWithValue("$when", when);
                merge.Parameters.AddWithValue("$holder", other);
                merge.ExecuteNonQuery();
            }

            int groupsMoved;
            using (var groups = Command(connection,
                "INSERT OR IGNORE INTO clip_groups (clip_id, group_id, added_utc) SELECT $holder, group_id, added_utc FROM clip_groups WHERE clip_id = $id;"))
            {
                groups.Parameters.AddWithValue("$holder", other);
                groups.Parameters.AddWithValue("$id", id);
                groupsMoved = groups.ExecuteNonQuery();
            }

            // The user's title goes with the card too (ClipStore.Titles.cs), unless the card that holds the text has a title
            // of its own, which the user gave that card on purpose.
            AdoptTitle(connection, other, id);

            // The card that holds the text may be a Notepad++ tab's: it now also stands for what the user typed and kept, so
            // the tab's next change must not rewrite it in place (CLAUDE.md §2.41).
            DisownEntry(connection, other);

            using (var delete = Command(connection, "DELETE FROM clips WHERE id = $id;"))
            {
                delete.Parameters.AddWithValue("$id", id);
                delete.ExecuteNonQuery();
            }

            Tombstone(connection, oldHash, when);
            write = new EditWrite(new ClipEditOutcome(ClipEditOutcomeKind.Merged, GetEntry(connection, other), RemovedId: id), IsNew: false, GroupsChanged: groupsMoved > 0);
        }
        else
        {
            using (var update = Command(connection,
                """
                UPDATE clips SET
                    kind = $kind, preview = $preview, search_text = $search, content_hash = $hash, path_count = $paths,
                    size_bytes = $size, format_names = $formats,
                    edited_utc = max(coalesce(edited_utc, 0), $when),
                    image_width = NULL, image_height = NULL, thumbnail = NULL
                WHERE id = $id;
                """))
            {
                update.Parameters.AddWithValue("$kind", (int)classified.Kind);
                update.Parameters.AddWithValue("$preview", classified.Preview);
                update.Parameters.AddWithValue("$search", classified.SearchText);
                update.Parameters.AddWithValue("$hash", classified.ContentHash);
                update.Parameters.AddWithValue("$paths", classified.PathCount);
                update.Parameters.AddWithValue("$size", capture.TotalBytes);
                update.Parameters.AddWithValue("$formats", string.Join(FormatNameSeparator, capture.Formats.Select(f => f.Name)));
                update.Parameters.AddWithValue("$when", when);
                update.Parameters.AddWithValue("$id", id);
                update.ExecuteNonQuery();
            }

            using (var clear = Command(connection, "DELETE FROM clip_formats WHERE clip_id = $id;"))
            {
                clear.Parameters.AddWithValue("$id", id);
                clear.ExecuteNonQuery();
            }

            InsertFormats(connection, id, capture.Formats);
            Tombstone(connection, oldHash, when);

            // A card a document maps to is never edited in place (SaveEdit asks ClipEdits.MustSaveAsCopy on the worker), but
            // should a caller skip that rule, the document must still not replace the user's edit at its next change
            // (CLAUDE.md §2.41). Changes nothing otherwise.
            DisownEntry(connection, id);

            // The user typed the new text, which is as explicit as copying it: a tombstone of a card deleted earlier with
            // the same text is lifted, as a live copy lifts it (UpsertCore).
            using (var untomb = Command(connection, "DELETE FROM deleted_hashes WHERE content_hash = $hash;"))
            {
                untomb.Parameters.AddWithValue("$hash", classified.ContentHash);
                untomb.ExecuteNonQuery();
            }

            write = new EditWrite(new ClipEditOutcome(ClipEditOutcomeKind.InPlace, GetEntry(connection, id)), IsNew: false, GroupsChanged: false);
        }

        transaction.Commit();
        return write;
    }

    /// <summary>
    /// Stores an edit as a new card (see the class remarks): a card holding exactly that text already is moved up instead.
    /// The card that holds the edit is marked as edited, and takes the original's pin, joins its groups, and takes its title
    /// when it has none of its own. One transaction.
    /// </summary>
    /// <param name="capture">The edited content (<see cref="ClipOrigin.Edited"/>, the original's source app and title).</param>
    /// <param name="classified">Its classification.</param>
    /// <param name="originalId">The card that was edited, or <see langword="null"/> for one that is not stored (a prompt, a command, a pick).</param>
    /// <returns>What was written.</returns>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    /// <exception cref="SqliteException">A read or write failed; nothing is changed.</exception>
    /// <exception cref="InvalidOperationException">The stored card cannot be read back (a corrupt database).</exception>
    internal EditWrite InsertEditedCopy(ClipCapture capture, ClassifiedClip classified, long? originalId)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(classified);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        // An edit is never suppressed (its origin lifts tombstones, like a live copy): UpsertCore returns a result.
        var upsert = UpsertCore(connection, capture, classified, image: null, bumpIfExists: true)
            ?? throw new InvalidOperationException("An edited copy was suppressed like an import.");
        long copyId = upsert.Entry.Id;
        long when = capture.CapturedAtUtc.ToUnixTimeMilliseconds();
        using (var mark = Command(connection, "UPDATE clips SET edited_utc = max(coalesce(edited_utc, 0), $when) WHERE id = $id;"))
        {
            mark.Parameters.AddWithValue("$when", when);
            mark.Parameters.AddWithValue("$id", copyId);
            mark.ExecuteNonQuery();
        }

        bool groupsChanged = false;
        if (originalId is { } original && original != copyId)
        {
            using (var pin = Command(connection,
                """
                UPDATE clips SET is_pinned = 1, pinned_utc = coalesce(pinned_utc, $when)
                WHERE id = $copy AND EXISTS (SELECT 1 FROM clips WHERE id = $original AND is_pinned = 1);
                """))
            {
                pin.Parameters.AddWithValue("$when", when);
                pin.Parameters.AddWithValue("$copy", copyId);
                pin.Parameters.AddWithValue("$original", original);
                pin.ExecuteNonQuery();
            }

            // The copy is named like the card it was edited from (a card that held the text already keeps a title of its own).
            AdoptTitle(connection, copyId, original);

            using var groups = Command(connection,
                "INSERT OR IGNORE INTO clip_groups (clip_id, group_id, added_utc) SELECT $copy, group_id, $when FROM clip_groups WHERE clip_id = $original;");
            groups.Parameters.AddWithValue("$copy", copyId);
            groups.Parameters.AddWithValue("$original", original);
            groups.Parameters.AddWithValue("$when", when);
            groupsChanged = groups.ExecuteNonQuery() > 0;
        }

        var entry = GetEntry(connection, copyId) ?? throw new InvalidOperationException("The edited copy cannot be read back.");
        transaction.Commit();
        return new EditWrite(new ClipEditOutcome(ClipEditOutcomeKind.Copied, entry), upsert.IsNew, groupsChanged);
    }

    /// <summary>
    /// Tombstones a content hash, as deleting its card does: imports (Windows' history, at every start) skip it for 30 days,
    /// and a live copy of the same content lifts it.
    /// </summary>
    /// <param name="connection">Open connection inside the caller's transaction.</param>
    /// <param name="hash">The content hash.</param>
    /// <param name="when">The tombstone's time (Unix milliseconds).</param>
    private static void Tombstone(SqliteConnection connection, string hash, long when)
    {
        using var tomb = Command(connection, "INSERT OR REPLACE INTO deleted_hashes (content_hash, deleted_utc) VALUES ($hash, $now);");
        tomb.Parameters.AddWithValue("$hash", hash);
        tomb.Parameters.AddWithValue("$now", when);
        tomb.ExecuteNonQuery();
    }
}
