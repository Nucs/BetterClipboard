using System.Globalization;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Services;

namespace BetterClipboard.Windows.Integrations;

/// <summary>
/// Keeps a screenshot integration's <see cref="FileLedger"/> with the history, from one run of BetterClipboard to the next:
/// what the next start has to look for is always in the store, whenever this run ends.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two values.</b> The mark under the name and in the form it always had, so an older BetterClipboard goes on from it, and
/// the files beyond it that are dealt with, empty nearly always. The mark is written first: ended between the two, the list
/// is only longer than it has to be. In the encrypted store because they describe this history: a new store starts afresh.
/// </para>
/// <para>
/// <b>Written as things are, not as they were.</b> Every change of the ledger asks for a write, and one write answers all who
/// asked. What is written is read from the ledger at the worker's turn, after the screenshots stored before it: a write that
/// waited long is as good as a new one, and none can overtake another.
/// </para>
/// </remarks>
internal sealed class LedgerKeeper
{
    /// <summary>
    /// How long a change waits for others before it is written: one screenshot makes four of them. Ended meanwhile (a power
    /// cut), the next start imports that screenshot once more, into the entry it has; an exit writes at once.
    /// </summary>
    private static readonly TimeSpan Gather = TimeSpan.FromMilliseconds(100);

    private readonly ClipHistoryService history;
    private readonly string label;
    private readonly string markName;
    private readonly string beyondName;
    private readonly TimeProvider time;
    private readonly CoalescedWork save;

    /// <summary>The ledger that is kept; <see langword="null"/> while the integration is off.</summary>
    private volatile FileLedger? current;

    /// <summary>What the last write left in the store, and of which ledger. Only touched by <see cref="save"/>.</summary>
    private (FileLedger? Of, string Mark, string Beyond) saved;

    /// <summary>Creates the keeper; nothing is read or written yet.</summary>
    /// <param name="history">The history whose store keeps the ledger.</param>
    /// <param name="label">What the log calls the mark ("ShareX catch-up marker").</param>
    /// <param name="markName">State name of the mark.</param>
    /// <param name="beyondName">State name of the files beyond it.</param>
    /// <param name="time">The clock.</param>
    public LedgerKeeper(ClipHistoryService history, string label, string markName, string beyondName, TimeProvider time)
    {
        this.history = history;
        this.label = label;
        this.markName = markName;
        this.beyondName = beyondName;
        this.time = time;
        save = new CoalescedWork($"Saving the {label}", SaveChangesAsync);
    }

    /// <summary>
    /// Goes on with the ledger of the last run, or begins one that knows everything up to now: a first activation never
    /// imports an archive of old screenshots.
    /// </summary>
    /// <returns>The ledger, kept from now on; a fresh one is in the store already.</returns>
    public async Task<FileLedger> OpenAsync()
    {
        var kept = await ReadAsync().ConfigureAwait(false);
        var ledger = kept ?? new FileLedger(time.GetUtcNow(), null, time);
        ledger.Changed += save.Ask;
        current = ledger;
        if (kept is null)
        {
            // Awaited, so that whoever turned the integration on finds it in the store.
            await SaveAsync().ConfigureAwait(false);
        }

        return ledger;
    }

    /// <summary>Writes the ledger as it is now and waits for that: for the exit, and for a fresh one. Failures are logged, never thrown.</summary>
    /// <returns>A task completing once it is written.</returns>
    public async Task SaveAsync()
    {
        try
        {
            await WriteAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Saving the {label} failed ({ex.GetType().Name}).");
        }
    }

    /// <summary>Forgets the ledger, so that the next activation begins afresh. Failures are logged, never thrown.</summary>
    /// <returns>A task completing once the store has forgotten it too.</returns>
    public async Task ClearAsync()
    {
        // First: a write that still waits for its turn then finds no ledger, and brings nothing back.
        current = null;
        try
        {
            if (!string.IsNullOrEmpty(await history.GetStateValueAsync(markName).ConfigureAwait(false)))
            {
                await history.UpdateStateValuesAsync(() => [(markName, string.Empty), (beyondName, string.Empty)]).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Clearing the {label} failed ({ex.GetType().Name}).");
        }
    }

    /// <summary>Writes the ledger if there is something new to keep: most changes are a file that is under way.</summary>
    /// <returns>A task.</returns>
    private async Task SaveChangesAsync()
    {
        await Task.Delay(Gather).ConfigureAwait(false);
        if (current is not { } ledger)
        {
            return;
        }

        var page = ledger.Read();
        if (saved.Of == ledger && saved.Mark == FormatMark(page) && saved.Beyond == page.FormatBeyond())
        {
            return;
        }

        try
        {
            saved = await WriteAsync().ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // The history is closed: BetterClipboard is, and the screenshot in hand took longer than the exit waited. It is
            // stored, and nobody noted that down: the next start reads it once more, into the entry it has.
            AppLog.Info($"BetterClipboard closed before the {label} was saved; the next start looks at the last screenshot once more.");
        }
        catch (Exception ex)
        {
            // The next change tries again, and so does the exit. Until then the store is behind, which costs a second look
            // at what was stored since, never a screenshot.
            AppLog.Warn($"Saving the {label} failed ({ex.GetType().Name}).");
        }
    }

    /// <summary>Writes the ledger as it is at the worker's turn.</summary>
    /// <returns>What was written, and of which ledger; nothing when there is none by then.</returns>
    /// <exception cref="InvalidOperationException">The history is shutting down.</exception>
    private async Task<(FileLedger? Of, string Mark, string Beyond)> WriteAsync()
    {
        (FileLedger? Of, string Mark, string Beyond) written = default;
        await history.UpdateStateValuesAsync(() =>
        {
            if (current is not { } ledger)
            {
                return [];
            }

            var page = ledger.Read();
            written = (ledger, FormatMark(page), page.FormatBeyond());
            return [(markName, written.Mark), (beyondName, written.Beyond)];
        }).ConfigureAwait(false);
        return written;
    }

    /// <summary>Reads the ledger of the last run.</summary>
    /// <returns>The ledger, or <see langword="null"/> when none is stored (first activation, or cleared).</returns>
    private async Task<FileLedger?> ReadAsync()
    {
        try
        {
            var mark = await history.GetStateValueAsync(markName).ConfigureAwait(false);
            if (!DateTimeOffset.TryParse(mark, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            {
                return null;
            }

            return new FileLedger(parsed, LedgerPage.ParseBeyond(await history.GetStateValueAsync(beyondName).ConfigureAwait(false)), time);
        }
        catch (Exception ex)
        {
            // Unreadable = treat as first activation: better to miss old screenshots than to import an archive.
            AppLog.Warn($"Reading the {label} failed ({ex.GetType().Name}).");
            return null;
        }
    }

    /// <summary>Writes a mark the way it always was: ISO 8601, to the tick.</summary>
    /// <param name="page">The page.</param>
    /// <returns>The text.</returns>
    private static string FormatMark(LedgerPage page) => page.Mark.UtcDateTime.ToString("o", CultureInfo.InvariantCulture);
}
