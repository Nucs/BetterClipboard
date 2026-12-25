using BetterClipboard.Core.Diagnostics;

namespace BetterClipboard.Core.Settings;

/// <summary>
/// Brings what runs in line with changed settings, in steps that know nothing of each other: every step always ends on the
/// settings as they are now, and a slow or failing one neither holds up nor stops the others.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> The app used to follow a change in one long pass that kept the settings it began with and awaited one step
/// after the other. Lowering a limit makes one of those steps delete thousands of items, for seconds; a switch flipped
/// meanwhile was followed by a pass of its own at once, and then <b>undone</b> as the first pass went on with its old copy:
/// <c>bclip</c>, switched off, could read the history again while Settings showed it off (the review of 2026-12-22). And a
/// step that failed took every later one with it, down to "Don't send" for error reports.
/// </para>
/// <para>
/// <b>The rule.</b> A step reads the newest settings when it begins, runs once at a time, and runs once more when something
/// changed while it ran. Several changes in that time make one more run, not several. Steps must be idempotent: every change
/// runs all of them, and most have nothing to do.
/// </para>
/// <para>
/// Thread-safe, but made for one thread: a step continues where <see cref="FollowAsync"/> was called, the app's window
/// thread, so its steps never run at the same instant and may touch what that thread owns.
/// </para>
/// </remarks>
public sealed class SettingsFollowers
{
    private readonly Func<AppSettings> newest;
    private readonly Func<bool> stopped;

    /// <summary>The steps in the order they were added, which is the order they begin in.</summary>
    private readonly List<Step> steps = [];

    /// <summary>Guards the steps' state; nothing of a step runs under it.</summary>
    private readonly Lock gate = new();

    /// <summary>Creates a follower without steps.</summary>
    /// <param name="newest">The settings at the moment of the call (<see cref="SettingsStore.Current"/>), never a copy kept from earlier.</param>
    /// <param name="stopped">Whether nothing may begin any more (the app exits). A step that runs is not interrupted.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public SettingsFollowers(Func<AppSettings> newest, Func<bool> stopped)
    {
        ArgumentNullException.ThrowIfNull(newest);
        ArgumentNullException.ThrowIfNull(stopped);
        this.newest = newest;
        this.stopped = stopped;
    }

    /// <summary>Adds a step that may take its time.</summary>
    /// <param name="name">What it brings in line, in English, for the log of a failure.</param>
    /// <param name="follow">
    /// Brings it in line with the settings it is given. It must act on those alone, also after an await: what changed
    /// meanwhile comes with its next run.
    /// </param>
    /// <returns>This object, to add the next one.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null or blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="follow"/> is <see langword="null"/>.</exception>
    public SettingsFollowers Add(string name, Func<AppSettings, Task> follow)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(follow);
        lock (gate)
        {
            steps.Add(new Step(name, follow));
        }

        return this;
    }

    /// <summary>Adds a step that is done when it returns.</summary>
    /// <param name="name">What it brings in line, in English, for the log of a failure.</param>
    /// <param name="follow">Brings it in line with the settings it is given.</param>
    /// <returns>This object, to add the next one.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null or blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="follow"/> is <see langword="null"/>.</exception>
    public SettingsFollowers Add(string name, Action<AppSettings> follow)
    {
        ArgumentNullException.ThrowIfNull(follow);
        return Add(name, settings =>
        {
            follow(settings);
            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// The settings changed: every step that rests begins, in order, each up to its first await before the next one; a step
    /// that runs is told to run once more.
    /// </summary>
    /// <returns>
    /// A task that completes once every step has rested, on settings at least as new as now; it never faults (a failure is
    /// logged). The app does not wait for it.
    /// </returns>
    public Task FollowAsync()
    {
        Step[] all;
        lock (gate)
        {
            all = [.. steps];
        }

        var work = new List<Task>(all.Length);
        foreach (var step in all)
        {
            lock (gate)
            {
                if (stopped())
                {
                    break;
                }

                if (step.Running)
                {
                    step.Again = true;
                    work.Add(step.Work.Task);
                    continue;
                }

                step.Running = true;
                step.Work = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            work.Add(step.Work.Task);
            _ = RunAsync(step);
        }

        return Task.WhenAll(work);
    }

    /// <summary>Runs a step until it rests: once, and again as long as something changed while it ran.</summary>
    /// <param name="step">The step, marked as running.</param>
    /// <returns>A task that completes with its rest; it never faults.</returns>
    private async Task RunAsync(Step step)
    {
        bool again;
        do
        {
            try
            {
                // Read here, not where the change was heard: the newest settings are the only ones worth following. No
                // ConfigureAwait: a further run belongs on the caller's thread too.
                await step.Follow(newest());
            }
            catch (Exception ex)
            {
                // This step alone: the others follow the change all the same, and this one tries again with the next.
                AppLog.Error($"Following a changed setting failed ({step.Name}).", ex);
            }

            lock (gate)
            {
                again = step.Again && !stopped();
                step.Again = false;
                step.Running = again;
            }
        }
        while (again);

        step.Work.TrySetResult();
    }

    /// <summary>One step and where it stands; its state is guarded by <see cref="gate"/>.</summary>
    /// <param name="name">What it brings in line.</param>
    /// <param name="follow">How.</param>
    private sealed class Step(string name, Func<AppSettings, Task> follow)
    {
        /// <summary>What it brings in line, for the log.</summary>
        public string Name { get; } = name;

        /// <summary>Brings it in line with the settings given.</summary>
        public Func<AppSettings, Task> Follow { get; } = follow;

        /// <summary>Whether it runs now.</summary>
        public bool Running { get; set; }

        /// <summary>Whether something changed since the run under way read the settings, so that it runs once more.</summary>
        public bool Again { get; set; }

        /// <summary>Completes when it rests; a new one for every time it begins.</summary>
        public TaskCompletionSource Work { get; set; } = new();
    }
}
