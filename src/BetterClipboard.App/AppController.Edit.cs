using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Editing;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Services;

namespace BetterClipboard.App;

/// <summary>
/// The panel editor's side of the controller (Edit, F2; ClipboardFlyout.Edit.cs, CLAUDE.md §2.71): the text a card is edited
/// from, the saves, and the edits left unsaved.
/// </summary>
/// <remarks>
/// <para>
/// <b>Drafts.</b> An edit the editor closed with changes — Esc, another window, a paste, the panel put away, the app
/// exiting while it is open (kept before the history stops, <see cref="ExitAsync"/>) — is kept (the owner's "Keep the
/// draft") under the card's key (<see cref="ViewModels.ClipItemViewModel.EditKey"/>), and Edit on that
/// card brings it back. They are kept in the encrypted store (state <see cref="EditDrafts.StateName"/>), not in memory alone:
/// the silent restart after Settings (CLAUDE.md §2.46) replaces the process a few seconds after Settings closes, and an update
/// restarts it too. At most <see cref="EditDrafts.MaxDrafts"/>, the newest first. A draft of a stored card goes with its card
/// (deleted, forgotten, pruned, a history cleared): no card is left to open it from.
/// </para>
/// <para>
/// UI thread only: the list, its event and every call. Writes go through the history worker; a failed write is logged and
/// the drafts in memory stay, so the next change writes them again.
/// </para>
/// </remarks>
public sealed partial class AppController
{
    /// <summary>The edits left unsaved, newest first (UI thread); read from the store once the history has opened.</summary>
    private List<EditDraft> editDrafts = [];

    /// <summary>The drafts changed (one added, replaced, saved, discarded, or gone with its card). UI thread.</summary>
    public event EventHandler? EditDraftsChanged;

    /// <summary>Whether an edit of the card with this key was left unsaved.</summary>
    /// <param name="key">The card's <see cref="ViewModels.ClipItemViewModel.EditKey"/>.</param>
    /// <returns><see langword="true"/> when a draft is kept for it.</returns>
    public bool HasEditDraft(string key) => editDrafts.Exists(d => d.Key == key);

    /// <summary>The edit left unsaved for the card with this key, or <see langword="null"/>.</summary>
    /// <param name="key">The card's <see cref="ViewModels.ClipItemViewModel.EditKey"/>.</param>
    /// <returns>The draft, or <see langword="null"/>.</returns>
    public EditDraft? GetEditDraft(string key) => editDrafts.Find(d => d.Key == key);

    /// <summary>
    /// Keeps an unsaved edit (it replaces the card's earlier one and becomes the newest), and writes the drafts to the store.
    /// </summary>
    /// <param name="draft">The draft.</param>
    /// <exception cref="ArgumentNullException"><paramref name="draft"/> is <see langword="null"/>.</exception>
    public void SetEditDraft(EditDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        editDrafts.RemoveAll(d => d.Key == draft.Key);
        editDrafts.Insert(0, draft);
        if (editDrafts.Count > EditDrafts.MaxDrafts)
        {
            editDrafts.RemoveRange(EditDrafts.MaxDrafts, editDrafts.Count - EditDrafts.MaxDrafts);
        }

        AppLog.Info($"Kept an unsaved edit ({editDrafts.Count} kept).");
        DraftsChanged();
    }

    /// <summary>Forgets the unsaved edit of a card (it was saved or discarded); nothing happens when none is kept.</summary>
    /// <param name="key">The card's <see cref="ViewModels.ClipItemViewModel.EditKey"/>.</param>
    public void RemoveEditDraft(string key)
    {
        if (editDrafts.RemoveAll(d => d.Key == key) > 0)
        {
            DraftsChanged();
        }
    }

    /// <summary>
    /// Saves an edit through the history worker (<see cref="ClipHistoryService.SaveEditAsync"/>): in place, as a new card, or
    /// a refusal the editor words.
    /// </summary>
    /// <param name="request">The edit.</param>
    /// <returns>What happened.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The history is not open, or it is shutting down.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">Persisting failed; nothing was changed.</exception>
    public Task<ClipEditOutcome> SaveEditAsync(ClipEditRequest request) => History.SaveEditAsync(request);

    /// <summary>Whether an edit of this card can only be saved as a new card (<see cref="ClipHistoryService.MustSaveEditAsCopyAsync"/>).</summary>
    /// <param name="entry">The card's entry (a stand-in for a card that is not stored).</param>
    /// <returns><see langword="true"/> when the edit becomes a new card.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The history is not open.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">The store could not be read.</exception>
    public Task<bool> MustSaveEditAsCopyAsync(ClipEntry entry) => History.MustSaveEditAsCopyAsync(entry);

    /// <summary>
    /// Reads the text a stored card is edited from: its <c>CF_UNICODETEXT</c> exactly as copied (its own line breaks, kept
    /// when it is saved again), or for a file list its paths, one per line. Never a formatted copy's HTML or RTF: the editor
    /// edits the plain text such a copy carries (<see cref="ClipEdits.CanEdit"/>).
    /// </summary>
    /// <param name="id">The entry's id.</param>
    /// <param name="kind">Its kind (a file list is read from its <c>CF_HDROP</c>).</param>
    /// <param name="cancellationToken">Stops the read when the editor closes first.</param>
    /// <returns>The text, or <see langword="null"/> when the entry is gone or holds no such format.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="InvalidOperationException">The history is not open.</exception>
    public async Task<string?> GetEditTextAsync(long id, ClipKind kind, CancellationToken cancellationToken)
    {
        if (kind == ClipKind.Files)
        {
            var drop = await History.GetFirstFormatAsync(id, [ClipFormatNames.HDrop]).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            // CRLF like any text the user types: the editor reads its lines back with ClipEdits.ParsePaths, which takes any.
            return drop is null ? null : string.Join("\r\n", DropFilesCodec.Decode(drop.Data));
        }

        var format = await History.GetFirstFormatAsync(id, [ClipFormatNames.UnicodeText]).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return format is null ? null : UnicodeTextCodec.Decode(format.Data);
    }

    /// <summary>Reads the drafts kept in the store (the history just opened). Failures are logged, never thrown.</summary>
    /// <returns>A task completing when they are read (or could not be).</returns>
    private async Task LoadEditDraftsAsync()
    {
        try
        {
            var value = await History.GetStateValueAsync(EditDrafts.StateName).ConfigureAwait(true);
            var drafts = EditDrafts.Parse(value);
            if (drafts.Count == 0)
            {
                return;
            }

            // An edit made meanwhile (the panel can be used before this read ends) wins over the stored one of its card.
            editDrafts = [.. editDrafts, .. drafts.Where(d => !editDrafts.Exists(kept => kept.Key == d.Key))];
            AppLog.Info($"Unsaved edits: {editDrafts.Count} kept from before.");
            EditDraftsChanged?.Invoke(this, EventArgs.Empty);
            await DropDraftsOfGoneEntriesAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Reading the unsaved edits failed: {ex.Message}");
        }
    }

    /// <summary>
    /// A history change reached the panel's thread: the draft of a stored card that left the history goes with it. Called for
    /// every change, so it is cheap: a removal is a list lookup, and only a reset (a clear, a prune, a merge of many) asks the
    /// store which drafted entries are left.
    /// </summary>
    /// <param name="change">The change.</param>
    private void NoteHistoryChangeForDrafts(ClipChangedEventArgs change)
    {
        if (editDrafts.Count == 0)
        {
            return;
        }

        if (change.Kind == ClipChangeKind.Removed && change.EntryId is { } id)
        {
            RemoveEditDraft(EditDrafts.EntryKey(id));
        }
        else if (change.Kind == ClipChangeKind.Reset)
        {
            _ = DropDraftsOfGoneEntriesAsync();
        }
    }

    /// <summary>Drops the drafts whose stored card is no longer in the history. Failures are logged, never thrown.</summary>
    /// <returns>A task completing when done.</returns>
    private async Task DropDraftsOfGoneEntriesAsync()
    {
        try
        {
            var gone = new List<string>();
            foreach (var draft in editDrafts.ToList())
            {
                if (EditDrafts.TryGetEntryId(draft.Key, out long id) && await History.GetEntryAsync(id).ConfigureAwait(true) is null)
                {
                    gone.Add(draft.Key);
                }
            }

            if (gone.Count > 0 && editDrafts.RemoveAll(d => gone.Contains(d.Key)) > 0)
            {
                AppLog.Info($"Dropped {gone.Count} unsaved edit(s) of cards no longer in the history.");
                DraftsChanged();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Checking the unsaved edits against the history failed: {ex.Message}");
        }
    }

    /// <summary>Writes the drafts to the store (through the worker, without waiting) and tells the panel.</summary>
    private void DraftsChanged()
    {
        var value = EditDrafts.Format(editDrafts);
        _ = WriteDraftsAsync(value);
        EditDraftsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Writes the drafts' stored form; a failure is logged (the drafts in memory stay, and the next change writes them).</summary>
    /// <param name="value">The stored form (<see cref="EditDrafts.Format"/>).</param>
    /// <returns>A task completing when written or failed.</returns>
    private async Task WriteDraftsAsync(string value)
    {
        try
        {
            await History.SetStateValueAsync(EditDrafts.StateName, value).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Writing the unsaved edits failed: {ex.Message}");
        }
    }
}
