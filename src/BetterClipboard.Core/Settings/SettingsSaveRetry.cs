using BetterClipboard.Core.Diagnostics;

namespace BetterClipboard.Core.Settings;

/// <summary>
/// Keeps trying to save settings that could not be written (<see cref="SettingsStore.SaveFailed"/>): every
/// <see cref="Interval"/>, for up to <see cref="Limit"/> (the owner's number), and then says that it gave up.
/// </summary>
/// <remarks>
/// <para>
/// The change itself applies from the first moment (<see cref="SettingsStore.Update"/>); this is only about its reaching the
/// drive. What keeps a small file from being written is mostly short: a backup or a virus scanner that has it open, a drive
/// that is full for a moment. What lasts longer needs the user, who is told once per series, at its end.
/// </para>
/// <para>
/// A change made while a series runs does not make it longer, or a user who changes something every few minutes would never
/// be told. After a series that gave up, the next change that cannot be saved begins a new one; every change writes all of the
/// settings, so the first one that works saves the earlier ones too.
/// </para>
/// <para>Thread-safe. The attempts run on the thread pool, never on the thread that changed the setting.</para>
/// </remarks>
public sealed class SettingsSaveRetry : IDisposable
{
    /// <summary>How long after an attempt the next one follows: soon enough that a crash rarely loses the change.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    /// <summary>How long a series goes on before the user is told: 5 minutes, the owner's choice.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(5);

    private readonly SettingsStore store;
    private readonly Action<Exception> gaveUp;
    private readonly TimeProvider time;

    /// <summary>Guards the series below. Taken before the store's own lock, never inside it: the store raises its event outside.</summary>
    private readonly Lock gate = new();

    /// <summary>The next attempt of the series that runs; <see langword="null"/> between series.</summary>
    private ITimer? next;

    /// <summary>Attempts the series still has. Counted, not timed, so a changed clock or a sleep neither ends nor stretches it.</summary>
    private int left;

    /// <summary>Whether the app is on its way out: nothing begins any more.</summary>
    private bool disposed;

    /// <summary>Watches a store from now on. A change that could not be saved before is only picked up by the next one.</summary>
    /// <param name="store">The settings.</param>
    /// <param name="gaveUp">
    /// Told at the end of a series that never worked, with the last failure: on a thread-pool thread, and once per series.
    /// </param>
    /// <param name="time">The clock; <see langword="null"/> for the system's (a test passes its own).</param>
    /// <exception cref="ArgumentNullException"><paramref name="store"/> or <paramref name="gaveUp"/> is <see langword="null"/>.</exception>
    public SettingsSaveRetry(SettingsStore store, Action<Exception> gaveUp, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(gaveUp);
        this.store = store;
        this.gaveUp = gaveUp;
        this.time = time ?? TimeProvider.System;
        store.SaveFailed += OnSaveFailed;
    }

    /// <summary>Stops the series that runs, if any, and begins none any more; the caller makes the last attempt itself.</summary>
    public void Dispose()
    {
        store.SaveFailed -= OnSaveFailed;
        lock (gate)
        {
            disposed = true;
            End();
        }
    }

    /// <summary>A change could not be saved: begins a series, unless one runs.</summary>
    /// <param name="sender">The store.</param>
    /// <param name="failure">Why.</param>
    private void OnSaveFailed(object? sender, Exception failure)
    {
        lock (gate)
        {
            if (disposed || next is not null)
            {
                return;
            }

            left = (int)(Limit / Interval);

            // One attempt at a time: a drive that takes longer than the interval to say no must not collect waiting threads.
            next = time.CreateTimer(_ => Attempt(), null, Interval, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>One attempt of the series (thread pool), which ends with it, or with the last one.</summary>
    private void Attempt()
    {
        Exception? failure;
        lock (gate)
        {
            if (next is null)
            {
                return; // stopped while this attempt was on its way
            }

            if (store.TrySave())
            {
                End();
                return;
            }

            if (--left > 0)
            {
                next.Change(Interval, Timeout.InfiniteTimeSpan);
                return;
            }

            End();
            failure = store.SaveFailure;
        }

        // Outside the lock: whoever is told may change a setting right away.
        if (failure is not null)
        {
            AppLog.Warn($"The settings could not be saved for {Limit.TotalMinutes:0} minutes ({failure.GetType().Name}); the next change and the exit try again.");
            gaveUp(failure);
        }
    }

    /// <summary>Ends the series; the caller holds <see cref="gate"/>.</summary>
    private void End()
    {
        next?.Dispose();
        next = null;
    }
}
