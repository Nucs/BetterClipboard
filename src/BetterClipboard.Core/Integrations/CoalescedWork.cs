using BetterClipboard.Core.Diagnostics;

namespace BetterClipboard.Core.Integrations;

/// <summary>
/// Work that many threads ask for and one does: nobody who asks ever waits, there is never a second run beside the first,
/// and every asking is answered by a run that began after it. For work that looks at how things are now (which folder a path
/// leads to, which screenshots are missing, what to write to the store): ten askings during a run need one more run, not ten.
/// </summary>
/// <remarks>
/// <para>
/// <b>Without a lock.</b> One counter says how often it was asked for and not answered yet. Whoever raises it from zero does
/// the work, for everybody; the others are gone at once. After a run the worker takes away as many as it saw before that run
/// began: what is left came later and gets a run of its own.
/// </para>
/// <para>
/// <b>What the work may keep in plain fields.</b> Everything only the work itself touches: the runs never overlap, and the
/// counter's own steps are full fences, so each run sees all of what the one before it wrote, whatever thread it was on.
/// </para>
/// </remarks>
public sealed class CoalescedWork
{
    private readonly string label;
    private readonly Func<Task> work;

    /// <summary>Askings not answered yet; above zero exactly while somebody works.</summary>
    private int asked;

    /// <summary>Creates it; nothing runs until it is asked for.</summary>
    /// <param name="label">The work in words for the log when it fails ("Catching up on ShareX screenshots"), without content.</param>
    /// <param name="work">The work. A failure is logged and answers those who asked: whoever needs it again asks again.</param>
    /// <exception cref="ArgumentNullException"><paramref name="work"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="label"/> is null or blank.</exception>
    public CoalescedWork(string label, Func<Task> work)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(work);
        this.label = label;
        this.work = work;
    }

    /// <summary>Whether a run is under way or about to begin. Only a glance: it may have changed when the caller reads it.</summary>
    public bool IsBusy => Volatile.Read(ref asked) != 0;

    /// <summary>Asks for a run, on the thread pool. Returns at once and never throws, so a folder watch's callback may call it as it is.</summary>
    public void Ask()
    {
        if (Interlocked.Increment(ref asked) == 1)
        {
            _ = Task.Run(AnswerAsync);
        }
    }

    /// <summary>
    /// Asks for a run, and does it on the calling thread when nobody else is at it: work without an <see langword="await"/>
    /// is then done when this returns. When another thread is at it, that one does it, and this returns at once.
    /// </summary>
    /// <returns>
    /// A task completing once this call's run is over, or at once when another thread does it. It never faults.
    /// </returns>
    public Task AskHere() => Interlocked.Increment(ref asked) == 1 ? AnswerHereAsync() : Task.CompletedTask;

    /// <summary>One run on the thread that asked; whoever asks meanwhile is the pool's: the caller came for its own, not for theirs.</summary>
    /// <returns>A task that never faults.</returns>
    private async Task AnswerHereAsync()
    {
        if (await RunAsync().ConfigureAwait(false))
        {
            _ = Task.Run(AnswerAsync);
        }
    }

    /// <summary>Works until nobody is left who asked after the last run began.</summary>
    /// <returns>A task that never faults.</returns>
    private async Task AnswerAsync()
    {
        while (await RunAsync().ConfigureAwait(false))
        {
        }
    }

    /// <summary>One run, for all who asked until it begins.</summary>
    /// <returns>Whether somebody asked since; then the caller goes on, and nobody else begins.</returns>
    private async Task<bool> RunAsync()
    {
        // Read before the run: this run answers these. Whoever asks from here on may have a reason the run no longer sees.
        int answered = Volatile.Read(ref asked);
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Nothing may leave here: on a thread of the pool it would go unheard, and the counter would stay above zero,
            // so nobody would ever do this work again.
            AppLog.Error($"{label} failed.", ex);
        }

        return Interlocked.Add(ref asked, -answered) != 0;
    }
}
