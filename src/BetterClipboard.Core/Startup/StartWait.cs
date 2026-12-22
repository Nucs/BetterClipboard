using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Startup;

/// <summary>What a start of BetterClipboard waits for before it can go on.</summary>
public enum StartWaitKind
{
    /// <summary>Another program keeps <c>settings.json</c> from being read; the wait has an end (<see cref="HeldFile.StartWait"/>).</summary>
    Settings,

    /// <summary>
    /// Another program holds a file of the history. No end: without the history there is nothing to run, and starting another
    /// one beside it would hide the user's.
    /// </summary>
    History,

    /// <summary>The history is damaged and is being repaired (<see cref="ClipStore.Repair"/>).</summary>
    Repair,

    /// <summary>The drive has no room for the repaired copy of a damaged history, or for opening one.</summary>
    Room,
}

/// <summary>
/// A start that cannot go on yet (CLAUDE.md §2.88, §2.89): what it waits for, for the tray icon's text and the notification.
/// </summary>
/// <param name="Kind">What it waits for.</param>
/// <param name="Progress">How much of a repair is done, from 0 to 1; 0 for everything else.</param>
/// <param name="NeededBytes">The free room a repair needs; <see langword="null"/> when it is not known, and for everything else.</param>
public sealed record StartWait(StartWaitKind Kind, double Progress = 0, long? NeededBytes = null);

/// <summary>
/// The pace of a start that waits (CLAUDE.md §2.88): when it shows that it waits, and when it tries again. Pure.
/// </summary>
public static class StartWaitRules
{
    /// <summary>
    /// How long a wait stays silent. Most holds end within a moment, and a tray icon or a notification that comes and goes
    /// would only raise questions.
    /// </summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(3);

    /// <summary>
    /// What a failed opening of the history makes the start wait for.
    /// </summary>
    /// <param name="failure">What opening or repairing it threw.</param>
    /// <returns>The wait, or <see langword="null"/> when waiting does not help and the start fails.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="failure"/> is <see langword="null"/>.</exception>
    public static StartWait? For(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return HistoryFailure.KindOf(failure) switch
        {
            HistoryFailureKind.Held => new StartWait(StartWaitKind.History),
            HistoryFailureKind.Damaged => new StartWait(StartWaitKind.Repair),
            HistoryFailureKind.DriveFull => new StartWait(StartWaitKind.Room, NeededBytes: (failure as HistoryRepairNeedsRoomException)?.NeededBytes),
            _ => null,
        };
    }

    /// <summary>
    /// How long to pause before the history is opened again: a second at first, when the end is most likely near, then
    /// every five; half a minute for a drive without room, since every try measures a damaged history anew.
    /// </summary>
    /// <param name="kind">What the start waits for.</param>
    /// <param name="waited">How long it has waited already.</param>
    /// <returns>The pause.</returns>
    public static TimeSpan RetryAfter(StartWaitKind kind, TimeSpan waited) => kind switch
    {
        StartWaitKind.Room => TimeSpan.FromSeconds(30),
        _ => TimeSpan.FromSeconds(waited < TimeSpan.FromMinutes(1) ? 1 : 5),
    };
}
