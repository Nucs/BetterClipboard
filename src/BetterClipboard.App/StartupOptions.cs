using System.Globalization;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Updates;
using BetterClipboard.Windows.Shell;

namespace BetterClipboard.App;

/// <summary>
/// Parsed command line.
/// </summary>
/// <param name="Background">Start silently in the tray (set by the "start with Windows" Run entry).</param>
/// <param name="Command">What a launch asks of an already-running instance (plain launch = <see cref="InstanceCommand.Activate"/>).</param>
/// <param name="FromAllUsersEntry">
/// Started by the sign-in entry an installation for every user of the PC wrote (<see cref="StartupRegistration.AllUsersSwitch"/>):
/// before anything else, <c>Program.Main</c> asks whether this user wants it, and ends the process when not.
/// </param>
/// <param name="RestartAfter">
/// The process this start replaces (<see cref="RestartSwitch"/>): Settings' <em>Restart now</em> starts the new process
/// before the old one exits, and the new one waits for it before it takes the single-instance lock.
/// </param>
/// <param name="ClipboardSequence">
/// The old process's last handled clipboard sequence number (<see cref="ClipboardSequenceSwitch"/>), passed by a silent
/// restart (CLAUDE.md §2.46) and by the Microsoft Store edition's update switch (§2.47) so the new process reads a copy
/// made while neither listened. Counted only for those starts (<see cref="ReplacesRunningCopy"/>).
/// </param>
public sealed record StartupOptions(bool Background, InstanceCommand Command, bool FromAllUsersEntry = false, RestartTarget? RestartAfter = null, uint? ClipboardSequence = null)
{
    /// <summary>
    /// Switch, followed by a number, with which a silent restart hands its last handled clipboard sequence number to the new
    /// process (<see cref="ClipboardSequence"/>).
    /// </summary>
    public const string ClipboardSequenceSwitch = "--clipboard-sequence";

    /// <summary>
    /// Whether this start is a silent restart (CLAUDE.md §2.46): it replaces a process (<see cref="RestartAfter"/>) and
    /// shows nothing (<see cref="Background"/>). Settings' <em>Restart now</em> is a restart too, but a visible one: it
    /// opens Settings again.
    /// </summary>
    public bool IsSilentRestart => Background && RestartAfter is not null;

    /// <summary>
    /// What a start by the Microsoft Store edition's update switch says about the switch (CLAUDE.md §2.47): the version it
    /// came from and which attempt it was (<see cref="StoreUpdateRestart.ReadStart"/>); <see langword="null"/> for any other
    /// start. The new process compares the version with its own to tell whether the update took
    /// (<c>AppController.StoreUpdate.cs</c>).
    /// </summary>
    public StoreUpdateStart? StoreUpdate { get; init; }

    /// <summary>
    /// Whether this start is the Store update switch's: a background start into the version Windows held, after the copy
    /// that ran until a moment ago exited for it. Counted only with <see cref="Background"/>, as the switch always starts.
    /// </summary>
    public bool IsStoreUpdateStart => Background && StoreUpdate is not null;

    /// <summary>
    /// Whether this start replaces a copy that ran until a moment ago, unasked by the user: a silent restart or the Store
    /// update switch. Such a start reads a clipboard change made in between (<see cref="ClipboardSequence"/>) and repeats
    /// none of a start's catch-up work (the import of Windows' history, the cleaning of saved pictures), which the old copy
    /// did already.
    /// </summary>
    public bool ReplacesRunningCopy => IsSilentRestart || IsStoreUpdateStart;

    /// <summary>
    /// The older copies this start replaced, for the log (e.g. <c>0.2.10 (process 4312)</c>), or <see langword="null"/>.
    /// Set by <c>Program.Main</c>, not from the command line: a newer copy started by hand while an older one ran asked it
    /// to exit and took its place (<see cref="Core.Startup.InstanceTakeover"/>, CLAUDE.md §2.29).
    /// </summary>
    public string? TookOverFrom { get; init; }

    /// <summary>
    /// The crash watcher that started this process again after a crash or a freeze (<see cref="CrashWatch.TokenSwitch"/>,
    /// CLAUDE.md §2.85), or <see langword="null"/> for any other start. Such a start adopts that watcher instead of starting
    /// one of its own, so its count of crashes goes on, and it takes the single-instance lock the crashed process abandoned.
    /// </summary>
    public CrashWatchHandOver? WatchedBy { get; init; }

    /// <summary>
    /// Whether this start shows the panel once it runs (<see cref="CrashWatch.RestorePanelSwitch"/>, CLAUDE.md §2.85): the
    /// crash watcher passes it when the panel was on screen at the first crash or freeze within its span, so the user finds
    /// the panel where it was. Counted only next to <see cref="WatchedBy"/>, the switch's one sender: on any other start (a
    /// shortcut someone edited) it is ignored, and the start stays what its other switches say.
    /// </summary>
    public bool RestorePanel { get; init; }

    /// <summary>Switch that opens the flyout in the running instance.</summary>
    public const string ShowFlyoutSwitch = "--show-flyout";

    /// <summary>Switch that asks the running instance to quit.</summary>
    public const string ExitSwitch = "--exit";

    /// <summary>
    /// Switch, followed by <c>pid:startTicks</c>, that makes a start wait for the process it replaces
    /// (<see cref="RestartTarget"/>): Settings' <em>Restart now</em>.
    /// </summary>
    public const string RestartSwitch = "--restart-after";

    /// <summary>
    /// Parses the command line (unknown arguments are ignored so older shortcuts never break startup).
    /// </summary>
    /// <param name="args">Arguments.</param>
    /// <returns>The options. <see cref="StartupRegistration.AllUsersSwitch"/> also counts as a background start: only a sign-in entry passes it.</returns>
    public static StartupOptions Parse(IReadOnlyList<string> args)
    {
        bool Has(string flag) => args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
        var command = Has(ExitSwitch) ? InstanceCommand.Exit
            : Has(ShowFlyoutSwitch) ? InstanceCommand.ShowFlyout
            : InstanceCommand.Activate;
        bool fromAllUsers = Has(StartupRegistration.AllUsersSwitch);
        RestartTarget? restartAfter = null;
        uint? clipboardSequence = null;
        CrashWatchHandOver? watchedBy = null;
        for (int i = 0; i + 1 < args.Count; i++)
        {
            if (string.Equals(args[i], RestartSwitch, StringComparison.OrdinalIgnoreCase) && RestartTarget.TryParse(args[i + 1], out var target))
            {
                restartAfter = target;
            }
            else if (string.Equals(args[i], ClipboardSequenceSwitch, StringComparison.OrdinalIgnoreCase)
                && uint.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out uint sequence))
            {
                clipboardSequence = sequence;
            }
            else if (string.Equals(args[i], CrashWatch.TokenSwitch, StringComparison.OrdinalIgnoreCase)
                && CrashWatchHandOver.TryParse(args[i + 1]) is { } handOver)
            {
                // Malformed text is no hand-over: the start then starts a watcher of its own, as any other start does.
                watchedBy = handOver;
            }
        }

        return new StartupOptions(Has(StartupRegistration.BackgroundSwitch) || fromAllUsers, command, fromAllUsers, restartAfter, clipboardSequence)
        {
            WatchedBy = watchedBy,

            // Only the watcher's start may show the panel by itself (see RestorePanel).
            RestorePanel = watchedBy is not null && Has(CrashWatch.RestorePanelSwitch),

            // Both of the switch's own switches, or none: a value that does not parse makes this any other start.
            StoreUpdate = StoreUpdateRestart.ReadStart(args),
        };
    }
}

/// <summary>
/// The process a restart replaces, named by its id and its start time: an id alone may be reused by another process
/// the moment the old one ends, and the new start would then wait for a stranger.
/// </summary>
/// <param name="ProcessId">The old process's id.</param>
/// <param name="StartTicks">The old process's start time, as UTC ticks.</param>
public sealed record RestartTarget(int ProcessId, long StartTicks)
{
    /// <summary>The argument that names this process (<c>pid:startTicks</c>), to pass after <see cref="StartupOptions.RestartSwitch"/>.</summary>
    /// <returns>The argument.</returns>
    public string ToArgument() => string.Create(CultureInfo.InvariantCulture, $"{ProcessId}:{StartTicks}");

    /// <summary>Reads the argument <see cref="ToArgument"/> wrote.</summary>
    /// <param name="text">The argument.</param>
    /// <param name="target">The target, when the text is one.</param>
    /// <returns>Whether it is.</returns>
    public static bool TryParse(string? text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out RestartTarget? target)
    {
        target = null;
        int colon = text?.IndexOf(':', StringComparison.Ordinal) ?? -1;
        if (colon <= 0
            || !int.TryParse(text.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out int pid)
            || !long.TryParse(text.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out long ticks))
        {
            return false;
        }

        target = new RestartTarget(pid, ticks);
        return true;
    }
}
