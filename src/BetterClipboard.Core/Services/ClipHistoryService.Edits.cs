using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Editing;
using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Services;

/// <summary>
/// The panel editor's saves through the history worker (CLAUDE.md §2.71): an edit replaces a card's text in place or becomes
/// a new card (<see cref="ClipEdits.MustSaveAsCopy"/>), under rules of its own.
/// </summary>
/// <remarks>
/// <para>
/// <b>Rules.</b> Saving is the most explicit action there is, so neither "pause capturing" nor ignored apps keep it out, and
/// "Record images" / "Record copied files" do not either (the card exists because they were on). The size limit and "Forget
/// forever" apply, and an edit that is only white space is not kept (CLAUDE.md §2.3): those refusals come back as outcomes,
/// which the editor words, and nothing is written. A refusal of forgotten content is not counted as a copy kept out: the
/// user typed it, nothing was copied.
/// </para>
/// <para>
/// <b>Events.</b> In place: <see cref="ClipChangeKind.Updated"/>. A merge into the card that held the text already:
/// <see cref="ClipChangeKind.Removed"/> for the edited card, then <see cref="ClipChangeKind.Updated"/> for the other. A new
/// card: <see cref="ClipChangeKind.Added"/> and retention, or <see cref="ClipChangeKind.Updated"/> when a card holding that
/// text moved up. <see cref="GroupsChanged"/> when the edit joined or moved group memberships.
/// </para>
/// <para>
/// Logs are content-free: what happened and the card's id.
/// </para>
/// </remarks>
public sealed partial class ClipHistoryService
{
    /// <summary>
    /// Saves an edit made in the panel's editor (see the class remarks): in place for a card the clipboard alone gave, as a
    /// new card for one another app keeps, for a card that is not stored, and whenever <see cref="ClipEditRequest.AsCopy"/>
    /// asks; a stored card deleted meanwhile is saved as a new card too, so the user's text is never lost.
    /// </summary>
    /// <param name="request">The edit.</param>
    /// <returns>What happened: a saved kind with the card that holds the edit, or a refusal.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">Persisting failed; nothing was changed.</exception>
    public Task<ClipEditOutcome> SaveEditAsync(ClipEditRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return EnqueueAsync(() => Task.FromResult(SaveEdit(request)));
    }

    /// <summary>
    /// Whether an edit of this card can only be saved as a new card (<see cref="ClipEdits.MustSaveAsCopy"/>, with the store's
    /// word on whether an app's document keeps it): asked by the editor as it opens, to offer the right Save. A hint only —
    /// <see cref="SaveEditAsync"/> decides again when it saves, on the worker, so a change in between cannot make it wrong.
    /// </summary>
    /// <param name="entry">The card's entry (a stand-in for a card that is not stored: its id is not positive).</param>
    /// <returns><see langword="true"/> when the edit becomes a new card.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">The store could not be read.</exception>
    /// <remarks>A read on the pool (one indexed lookup), like the service's other reads; never on the worker.</remarks>
    public Task<bool> MustSaveEditAsCopyAsync(ClipEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return ReadAsync(() => ClipEdits.MustSaveAsCopy(entry, entry.Id > 0 && store.IsTracked(entry.Id)));
    }

    /// <summary>Saves an edit on the worker (see <see cref="SaveEditAsync"/>).</summary>
    /// <param name="request">The edit.</param>
    /// <returns>The outcome.</returns>
    private ClipEditOutcome SaveEdit(ClipEditRequest request)
    {
        var rules = rulesProvider();
        var capture = request.Capture;
        if (capture.TotalBytes > rules.MaxItemBytes)
        {
            return new ClipEditOutcome(ClipEditOutcomeKind.TooLarge);
        }

        var classified = ContentClassifier.Classify(capture);
        if (classified is null || classified.Kind == ClipKind.Image)
        {
            return new ClipEditOutcome(ClipEditOutcomeKind.NotStorable);
        }

        if (ContentClassifier.IsWhitespaceOnly(classified, capture))
        {
            return new ClipEditOutcome(ClipEditOutcomeKind.Empty);
        }

        // "Forget forever" holds for every way content arrives, typed into the editor too. Asked like the capture path does,
        // with the cache that skips fingerprinting while nothing is forgotten.
        anyForgotten ??= store.CountForgotten() > 0;
        if (anyForgotten.Value && store.IsForgotten(ForgetFingerprint.Of(classified)))
        {
            AppLog.Info("Edit not saved: its text is forgotten forever.");
            return new ClipEditOutcome(ClipEditOutcomeKind.Forgotten);
        }

        // Asked here, on the worker, where no other write can come between the decision and the save.
        var original = request.EntryId is { } id ? store.GetEntry(id) : null;
        bool inPlace = !request.AsCopy && original is not null && !ClipEdits.MustSaveAsCopy(original, store.IsTracked(original.Id));
        var write = inPlace ? store.ReplaceContent(original!.Id, capture, classified) : null;

        // Not in place (asked, or required), or the card was deleted between the reads above and the write: a new card, so
        // the text the user typed is kept either way.
        write ??= store.InsertEditedCopy(capture, classified, original?.Id);
        var outcome = write.Outcome;
        switch (outcome.Kind)
        {
            case ClipEditOutcomeKind.InPlace:
                AppLog.Info($"Edit saved in place: entry {outcome.Entry?.Id}.");
                Raise(new ClipChangedEventArgs(ClipChangeKind.Updated, outcome.Entry));
                break;
            case ClipEditOutcomeKind.Merged:
                AppLog.Info($"Edit saved: its text was entry {outcome.Entry?.Id}'s already, so entry {outcome.RemovedId} was merged into it (its pin and groups kept).");
                Raise(new ClipChangedEventArgs(ClipChangeKind.Removed, entryId: outcome.RemovedId));
                Raise(new ClipChangedEventArgs(ClipChangeKind.Updated, outcome.Entry));
                break;
            case ClipEditOutcomeKind.Copied:
                AppLog.Info(write.IsNew
                    ? $"Edit saved as a new card: entry {outcome.Entry?.Id}{(original is null ? string.Empty : $" (edited from entry {original.Id})")}."
                    : $"Edit saved: entry {outcome.Entry?.Id} held that text already and moved up.");
                Raise(new ClipChangedEventArgs(write.IsNew ? ClipChangeKind.Added : ClipChangeKind.Updated, outcome.Entry));
                if (write.IsNew && ApplyRetention(rules.Retention) > 0)
                {
                    Raise(new ClipChangedEventArgs(ClipChangeKind.Reset));
                }

                break;
        }

        if (write.GroupsChanged)
        {
            RaiseGroupsChanged();
        }

        return outcome;
    }
}
