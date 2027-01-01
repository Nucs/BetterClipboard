using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Services;

/// <summary>
/// The titles users give cards (CLAUDE.md §2.73), written through the history worker like every other change, so a title
/// set while a copy of the same content is stored lands in order.
/// </summary>
public sealed partial class ClipHistoryService
{
    /// <summary>
    /// Gives a stored card a title, changes it, or takes it away (<see langword="null"/>, or a text that is blank once
    /// normalized). The card keeps its place in the list. Raises <see cref="ClipChangeKind.Updated"/> with the card as it is
    /// now, so the panel redraws its first row (and its second line).
    /// </summary>
    /// <remarks>
    /// Saving a title is explicit, so neither "pause capturing" nor ignored apps stop it. The log line is content-free: the
    /// card's id, whether it has a title now, and where it shows.
    /// </remarks>
    /// <param name="id">The card.</param>
    /// <param name="title">The title, or <see langword="null"/> to take it away.</param>
    /// <returns>The card as it is now; <see langword="null"/> when it is gone (deleted meanwhile).</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<ClipEntry?> SetTitleAsync(long id, CardTitle? title) => EnqueueAsync(() =>
    {
        var entry = store.SetTitle(id, title);
        if (entry is not null)
        {
            AppLog.Info(entry.Title is { } kept
                ? $"Card {id} titled ({kept.Place?.ToString() ?? "where Settings puts titles"}{(kept.HidesSource ? ", instead of its source" : string.Empty)})."
                : $"Card {id}'s title was taken away.");
            Raise(new ClipChangedEventArgs(ClipChangeKind.Updated, entry));
        }

        return Task.FromResult(entry);
    });
}
