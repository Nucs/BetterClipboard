using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Services;

/// <summary>
/// What the user hid from the live tabs (Delete on a command of the Pwsh and Cmd tabs, on a file of the Everything tab;
/// CLAUDE.md §2.62): lists kept in the store's state, changed one item at a time.
/// </summary>
/// <remarks>
/// <b>Every change is one step of the history's worker</b> (<see cref="UpdateStateValueAsync"/>): read, changed and written
/// with nothing in between. Delete pressed three times in a row asks for three changes within a tenth of a second; when each
/// read the list for itself and wrote it back later, all three began with the same list, the last one won, and the first two
/// commands were back in the tab (the review of 2026-12-22).
/// </remarks>
public sealed partial class ClipHistoryService
{
    /// <summary>
    /// Changes a value of the store's state in one step of the worker: no other change of it, and no other write at all, comes
    /// between the reading and the writing. The way to change a value that is a list; a value that is simply replaced has
    /// <see cref="SetStateValueAsync"/>.
    /// </summary>
    /// <param name="name">State name.</param>
    /// <param name="change">
    /// Makes the new value from the one stored now (<see langword="null"/> when never set); <see langword="null"/> or the
    /// same value leaves it alone. Runs on the worker, which everything waits for: quick, and without a call back into this
    /// service.
    /// </param>
    /// <returns>Whether something was written.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a valid state name.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="change"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<bool> UpdateStateValueAsync(string name, Func<string?, string?> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return EnqueueAsync(() =>
        {
            var value = store.GetStateValue(name);
            var next = change(value);
            if (next is null || string.Equals(next, value, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            store.SetStateValue(name, next);
            return Task.FromResult(true);
        });
    }

    /// <summary>
    /// Writes several values of the store's state in one step of the worker, as they are at its turn: nothing comes between
    /// them, and a write that waited behind others still writes what is true then. For state that lives in memory and is kept
    /// as it changes (which screenshots are dealt with).
    /// </summary>
    /// <param name="make">
    /// Says what to write, in this order; ended halfway (a power cut), the first ones are written and the rest are as before.
    /// Runs on the worker, which everything waits for: quick, and without a call back into this service.
    /// </param>
    /// <returns>How many were written: one that is stored like that already is left alone.</returns>
    /// <exception cref="ArgumentException">A name is not a valid state name.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="make"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<int> UpdateStateValuesAsync(Func<IReadOnlyList<(string Name, string Value)>> make)
    {
        ArgumentNullException.ThrowIfNull(make);
        return EnqueueAsync(() =>
        {
            int written = 0;
            foreach (var (name, value) in make())
            {
                if (!string.Equals(store.GetStateValue(name), value, StringComparison.Ordinal))
                {
                    store.SetStateValue(name, value);
                    written++;
                }
            }

            return Task.FromResult(written);
        });
    }

    /// <summary>
    /// Hides a command from its shell tab until it is typed again (<see cref="ShellTab.Hide"/>). Its content hash is kept,
    /// never its text.
    /// </summary>
    /// <param name="shell">The tab's shell.</param>
    /// <param name="contentHash">The command's <see cref="ShellCommand.ContentHash"/>.</param>
    /// <param name="count">Its <see cref="ShellCommand.Count"/> now.</param>
    /// <param name="limit">Most hides kept (<see cref="Settings.ListLimit"/>: 0 = no limit).</param>
    /// <returns>A task completing once stored.</returns>
    /// <exception cref="ArgumentException"><paramref name="contentHash"/> is null or blank.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task HideCommandAsync(ShellKind shell, string contentHash, int count, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);
        return UpdateStateValueAsync(ShellTab.HiddenStateName(shell), value => ShellTab.FormatHidden(ShellTab.Hide(ShellTab.ParseHidden(value), contentHash, count, limit)));
    }

    /// <summary>Hides a file from the Everything tab until it is opened in Everything again (<see cref="EverythingTab.Hide"/>).</summary>
    /// <param name="pick">The file.</param>
    /// <param name="limit">Most hides kept (<see cref="Settings.ListLimit"/>: 0 = no limit).</param>
    /// <returns>A task completing once stored.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pick"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task HidePickAsync(EverythingPick pick, int limit)
    {
        ArgumentNullException.ThrowIfNull(pick);

        // The time of the asking, not of the worker's turn: a file opened again in between must show.
        var now = time.GetUtcNow();
        return UpdateStateValueAsync(EverythingTab.HiddenStateName, value => EverythingTab.FormatHidden(EverythingTab.Hide(EverythingTab.ParseHidden(value), pick, now, limit)));
    }

    /// <summary>Keeps a shell tab's newest hides (its limit was lowered): the older ones go, so their commands show again.</summary>
    /// <param name="shell">The tab's shell.</param>
    /// <param name="limit">The new limit (<see cref="Settings.ListLimit"/>: 0 = none, which drops nothing).</param>
    /// <returns>How many went, and how many are left; nothing is written when none went.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<(int Shown, int Hidden)> TrimHiddenCommandsAsync(ShellKind shell, int limit) =>
        TrimHiddenAsync(ShellTab.HiddenStateName(shell), value =>
        {
            var hidden = ShellTab.ParseHidden(value);
            var kept = ShellTab.Trim(hidden, limit);
            return (hidden.Count, kept.Count, () => ShellTab.FormatHidden(kept));
        });

    /// <summary>Keeps the Everything tab's newest hides (its limit was lowered): the older ones go, so their files show again.</summary>
    /// <param name="limit">The new limit (<see cref="Settings.ListLimit"/>: 0 = none, which drops nothing).</param>
    /// <returns>How many went, and how many are left; nothing is written when none went.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<(int Shown, int Hidden)> TrimHiddenPicksAsync(int limit) =>
        TrimHiddenAsync(EverythingTab.HiddenStateName, value =>
        {
            var hidden = EverythingTab.ParseHidden(value);
            var kept = EverythingTab.Trim(hidden, limit);
            return (hidden.Count, kept.Count, () => EverythingTab.FormatHidden(kept));
        });

    /// <summary>The common part of the two trims.</summary>
    /// <param name="name">State name.</param>
    /// <param name="trim">Trims the stored value: how many there were, how many are kept, and what writes those.</param>
    /// <returns>How many went, and how many are left.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    private async Task<(int Shown, int Hidden)> TrimHiddenAsync(string name, Func<string?, (int Before, int After, Func<string> Format)> trim)
    {
        (int Before, int After) counts = default;
        await UpdateStateValueAsync(name, value =>
        {
            var (before, after, format) = trim(value);
            counts = (before, after);
            return after < before ? format() : null;
        }).ConfigureAwait(false);
        return (counts.Before - counts.After, counts.After);
    }
}
