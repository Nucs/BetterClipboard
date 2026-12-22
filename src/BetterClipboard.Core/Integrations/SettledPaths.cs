using System.Collections.Concurrent;
using BetterClipboard.Core.Diagnostics;

namespace BetterClipboard.Core.Integrations;

/// <summary>
/// Waits until a file's change events stop before it is dealt with: saving one screenshot raises several events, and the
/// file is only worth reading after the last one.
/// </summary>
/// <remarks>
/// <para>
/// Every event gets a number, and its wait acts only if that number is still the newest for the path when the time is over.
/// Nothing is cancelled: a wait that was overtaken ends by itself, unheard. The two screenshot watchers used to cancel the
/// earlier wait through its <see cref="CancellationTokenSource"/>, which that wait disposed as it ended; an event in that very
/// instant threw out of the folder watch's callback, on a pool thread, and ended BetterClipboard (the review of 2026-12-22).
/// </para>
/// <para>Thread-safe: folder watches raise events on several threads at once.</para>
/// </remarks>
public sealed class SettledPaths : IDisposable
{
    private readonly TimeSpan quiet;
    private readonly Func<string, Task> settled;

    /// <summary>The number of the newest event per path; an entry goes when its wait acts.</summary>
    private readonly ConcurrentDictionary<string, long> newest = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The last number given out.</summary>
    private long events;

    private volatile bool disposed;

    /// <summary>Creates the queue; nothing runs until <see cref="Touch"/>.</summary>
    /// <param name="quiet">How long a path must be quiet.</param>
    /// <param name="settled">
    /// Deals with a path that has been quiet long enough, on a pool thread; several paths may run at the same time, and a path
    /// touched again meanwhile runs again. A failure is logged and never leaves this class.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="settled"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="quiet"/> is negative.</exception>
    public SettledPaths(TimeSpan quiet, Func<string, Task> settled)
    {
        ArgumentNullException.ThrowIfNull(settled);
        ArgumentOutOfRangeException.ThrowIfLessThan(quiet, TimeSpan.Zero);
        this.quiet = quiet;
        this.settled = settled;
    }

    /// <summary>Notes an event for a path: its wait starts over. Never throws, so a folder watch's callback may call it as it is.</summary>
    /// <param name="path">The changed file (compared as Windows does, ignoring case).</param>
    public void Touch(string path)
    {
        if (disposed || string.IsNullOrEmpty(path))
        {
            return;
        }

        long mine = Interlocked.Increment(ref events);
        newest[path] = mine;
        _ = WaitThenActAsync(path, mine);
    }

    /// <summary>Drops every path that still waits; one that is being dealt with runs to its end.</summary>
    public void Dispose()
    {
        disposed = true;
        newest.Clear();
    }

    /// <summary>One event's wait, and the path's turn if no later event took it over.</summary>
    /// <param name="path">The path.</param>
    /// <param name="mine">The event's number.</param>
    /// <returns>A task that never faults.</returns>
    private async Task WaitThenActAsync(string path, long mine)
    {
        try
        {
            await Task.Delay(quiet).ConfigureAwait(false);

            // Only while the entry still holds this event's number, in one step: a later event has written its own.
            if (!disposed && newest.TryRemove(new KeyValuePair<string, long>(path, mine)))
            {
                await settled(path).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            // Content-free: a file's name can hold a window's title.
            AppLog.Error("A changed file could not be dealt with.", ex);
        }
    }
}
