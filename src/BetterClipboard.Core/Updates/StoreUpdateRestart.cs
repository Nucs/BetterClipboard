using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using BetterClipboard.Core.Startup;

namespace BetterClipboard.Core.Updates;

/// <summary>
/// What the Microsoft Store edition knows when it asks whether to restart into a waiting Store update now (CLAUDE.md
/// §2.47, §2.82): the facts <see cref="StoreUpdateRules.Decide"/> weighs. Captured on the UI thread in one go, so the
/// decision sees one moment.
/// </summary>
/// <remarks>
/// The package asks Windows to defer updates while BetterClipboard runs (<c>uap17:UpdateWhileInUse</c> "defer", Windows 11
/// 24H2 and later), so a Store or winget update stages the new version and leaves the running copy alone, where without it
/// Windows closes the copy and, when it cannot answer (a copy Modern Standby keeps suspended), ends it as hung: the hangs
/// the Store counted. Windows registers the new version at the package's next start, which for an app that runs all day may
/// be days away; so the app watches for the pending registration and restarts itself into it at a quiet moment
/// (<c>AppController.StoreUpdate.cs</c>). These are the facts that moment is judged by.
/// </remarks>
public sealed record StoreUpdateState
{
    /// <summary>Windows holds a newer version of the package, to be registered at the package's next start.</summary>
    public required bool UpdatePending { get; init; }

    /// <summary>The app is exiting (or already switching): nothing more to decide.</summary>
    public bool Exiting { get; init; }

    /// <summary>
    /// The new process would show the language picker (no language chosen yet). A switch must never show a window, so
    /// it waits until a language is chosen.
    /// </summary>
    public bool LanguageWouldBeAsked { get; init; }

    /// <summary>
    /// The new process would show the error-report question (CLAUDE.md §2.86: never answered yet), which a background start
    /// shows as the language picker does: a window out of nowhere while the user is away, so the switch waits until the
    /// question is answered.
    /// </summary>
    public bool ErrorReportQuestionWouldBeAsked { get; init; }

    /// <summary>
    /// The new process would step aside at its start (another BetterClipboard is installed, or the welcome was never
    /// accepted: <c>Program.ContinueStoreEditionInBackground</c> ends such a start), so the switch would leave no
    /// BetterClipboard running at all.
    /// </summary>
    public bool WouldStepAside { get; init; }

    /// <summary>The Microsoft Store edition's setup window (the language, the welcome, another copy's pages) is open.</summary>
    public bool SetupOpen { get; init; }

    /// <summary>Settings is open.</summary>
    public bool SettingsOpen { get; init; }

    /// <summary>The first start's language picker is open.</summary>
    public bool LanguagePickerOpen { get; init; }

    /// <summary>The error-report window is open (the question, or a report offered after a failure): the switch would close it.</summary>
    public bool ErrorReportWindowOpen { get; init; }

    /// <summary>
    /// The What's new window is open (CLAUDE.md §2.96): the switch would close it under its reader. The news of the update
    /// that waits come with the new version's own window.
    /// </summary>
    public bool WhatsNewOpen { get; init; }

    /// <summary>The clipboard panel is on screen (presented), with or without a popup of its own.</summary>
    public bool PanelOpen { get; init; }

    /// <summary>
    /// A changed setting is not on the drive yet (<see cref="Settings.SettingsStore.HasUnsavedChanges"/>): the new version
    /// would read the old file and undo what the user just chose.
    /// </summary>
    public bool SettingsUnsaved { get; init; }

    /// <summary>Command-line requests being served (a <c>bclip wait</c> would lose its answer).</summary>
    public int CommandLineRequests { get; init; }

    /// <summary>The silent restart after Settings (CLAUDE.md §2.46) is under way: one switch at a time.</summary>
    public bool SilentRestartUnderWay { get; init; }

    /// <summary>
    /// Windows reports the user busy: a full-screen app or game, a presentation, an app in Windows' own full-screen mode
    /// (<c>SHQueryUserNotificationState</c>). A missing tray icon and Win+V falling back to Windows for a second are least
    /// welcome then.
    /// </summary>
    public bool UserBusy { get; init; }

    /// <summary>How long ago the user last touched keyboard or mouse (anywhere in the session).</summary>
    public TimeSpan SinceInput { get; init; }

    /// <summary>A modifier key or a mouse button is held down right now (a shortcut or a drag in progress).</summary>
    public bool KeysOrButtonsHeld { get; init; }
}

/// <summary>What <see cref="StoreUpdateRules.Decide"/> answers.</summary>
public enum StoreUpdateDecision
{
    /// <summary>No switch is wanted: no update waits, or the app exits.</summary>
    NotNeeded,

    /// <summary>A switch is wanted, but not now: ask again at the next check.</summary>
    Wait,

    /// <summary>Switch now.</summary>
    Now,
}

/// <summary>
/// When the Microsoft Store edition restarts itself into a Store update that Windows deferred while it ran (CLAUDE.md
/// §2.47, §2.82): once nothing of the app is on screen and nobody touched keyboard or mouse for a minute. Pure: the
/// caller gathers the facts and owns the timer and the back-off (<see cref="StoreUpdateBackOff"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why it waits so long.</b> The switch is not seamless the way the silent restart after Settings is (§2.46): the new
/// version can only start once every process of the old one has ended, so for a second or two there is no tray icon and
/// Win+V falls back to Windows' own panel. A minute without input (<see cref="QuietInput"/>) puts that second where
/// nobody notices it: the user is away, reading, or the screen is locked. An update that waits is no hurry: the copy
/// that runs works as before, and Windows keeps the new version staged.
/// </para>
/// <para>
/// <b>Never</b> while a window of the app shows, while a changed setting is not saved, while a command-line request is
/// served, while the silent restart runs, while Windows reports the user busy (a full-screen game), and never when the new
/// process would show a window (the
/// language picker, the error-report question) or step aside: a switch that leaves no BetterClipboard running, or opens a
/// window unasked, would be worse than the old version.
/// </para>
/// <para>
/// <b>Windows 11 24H2 and later only</b> (<see cref="MinimumBuild"/>): older Windows ignores the manifest's request and
/// updates a running copy the old way (asks it to close, which it answers since 0.2.14), so there is nothing to wait for.
/// </para>
/// </remarks>
public static class StoreUpdateRules
{
    /// <summary>
    /// The first Windows build that honors <c>uap17:UpdateWhileInUse</c> (Windows 11 24H2 is build 26100): below it the
    /// app never looks for a pending update.
    /// </summary>
    public const int MinimumBuild = 26100;

    /// <summary>How soon after the start the app first asks Windows whether an update waits.</summary>
    public static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1);

    /// <summary>How often the app asks Windows again while nothing waits (a cheap call, but a call into Windows' deployment service).</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(10);

    /// <summary>How often the app looks for a quiet moment once an update waits.</summary>
    public static readonly TimeSpan QuietCheck = TimeSpan.FromSeconds(15);

    /// <summary>How long nobody must have touched keyboard or mouse before the switch.</summary>
    public static readonly TimeSpan QuietInput = TimeSpan.FromMinutes(1);

    /// <summary>How long the app waits for the helper that does the switch to say it is ready before it gives up.</summary>
    public static readonly TimeSpan HelperReady = TimeSpan.FromSeconds(30);

    /// <summary>Whether this Windows defers updates while the app runs (see <see cref="MinimumBuild"/>).</summary>
    /// <param name="windowsBuild">Windows' build number (<c>Environment.OSVersion.Version.Build</c>).</param>
    /// <returns><see langword="true"/> from build 26100 on.</returns>
    public static bool Supported(int windowsBuild) => windowsBuild >= MinimumBuild;

    /// <summary>Decides whether to switch now, later or not at all (see the class remarks).</summary>
    /// <param name="state">The facts of this moment.</param>
    /// <returns>The decision.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    public static StoreUpdateDecision Decide(StoreUpdateState state) =>
        WaitingFor(state) switch
        {
            null => StoreUpdateDecision.Now,
            NotNeededReason => StoreUpdateDecision.NotNeeded,
            _ => StoreUpdateDecision.Wait,
        };

    /// <summary>
    /// What a wanted switch waits for, in English for the log ("the panel is open"); <see langword="null"/> when it can
    /// happen now, and <see cref="NotNeededReason"/> when no switch is wanted at all.
    /// </summary>
    /// <param name="state">The facts of this moment.</param>
    /// <returns>The reason, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    public static string? WaitingFor(StoreUpdateState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.UpdatePending || state.Exiting)
        {
            return NotNeededReason;
        }

        // Ordered from the most to the least lasting reason, so the log names what really holds the switch back.
        return state.LanguageWouldBeAsked ? "the new version would ask for a language"
            : state.ErrorReportQuestionWouldBeAsked ? "the new version would ask about error reports"
            : state.WouldStepAside ? "the new version would step aside (another BetterClipboard is installed)"
            : state.SetupOpen ? "the setup window is open"
            : state.SettingsOpen ? "Settings is open"
            : state.LanguagePickerOpen ? "the language picker is open"
            : state.ErrorReportWindowOpen ? "the error report window is open"
            : state.WhatsNewOpen ? "the What's new window is open"
            : state.PanelOpen ? "the panel is open"
            : state.SettingsUnsaved ? "a changed setting could not be saved yet"
            : state.CommandLineRequests > 0 ? "a command-line request is being served"
            : state.SilentRestartUnderWay ? "the silent restart after Settings is under way"
            : state.UserBusy ? "Windows reports the user busy (a full-screen app or a presentation)"
            : state.KeysOrButtonsHeld ? "a key or mouse button is held down"
            : state.SinceInput < QuietInput ? "keyboard or mouse was used in the last minute"
            : null;
    }

    /// <summary>
    /// Whether a switch already under way must be called off (in English for the log), asked once the helper that does
    /// it is ready and before it is told to go: something of the app opened, the user came back (any input since the
    /// decision), or the new process would now show a window or step aside. Once the helper goes, the app exits; this is
    /// the last moment to stay.
    /// </summary>
    /// <param name="state">The facts of this moment.</param>
    /// <returns>Why it is called off, or <see langword="null"/> to go on.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    public static string? CallOffReason(StoreUpdateState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Exiting ? "the app is exiting"
            : !state.UpdatePending ? "no update waits any more"
            : state.LanguageWouldBeAsked ? "the new version would ask for a language"
            : state.ErrorReportQuestionWouldBeAsked ? "the new version would ask about error reports"
            : state.WouldStepAside ? "the new version would step aside (another BetterClipboard is installed)"
            : state.SetupOpen ? "the setup window opened"
            : state.SettingsOpen ? "Settings opened"
            : state.LanguagePickerOpen ? "the language picker opened"
            : state.ErrorReportWindowOpen ? "the error report window opened"
            : state.WhatsNewOpen ? "the What's new window opened"
            : state.PanelOpen ? "the panel opened"
            : state.SettingsUnsaved ? "a changed setting could not be saved"
            : state.CommandLineRequests > 0 ? "a command-line request came in"
            : state.SilentRestartUnderWay ? "the silent restart after Settings began"
            : state.UserBusy ? "Windows reports the user busy (a full-screen app or a presentation)"
            : state.KeysOrButtonsHeld ? "a key or mouse button is held down"
            : state.SinceInput < QuietInput ? "keyboard or mouse was used meanwhile"
            : null;
    }

    /// <summary>The <see cref="WaitingFor"/> answer that means no switch is wanted.</summary>
    public const string NotNeededReason = "no Store update is waiting";
}

/// <summary>
/// The record that keeps the app from trying the same switch again and again when it does not take (CLAUDE.md §2.47):
/// which attempt it was, from which version, and until when not to try again. Kept in the history's state (encrypted,
/// <see cref="StateName"/>) as one line, <c>v1|attempt|fullName|untilTicks</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Who writes it.</b> Only the process a switch started, which knows the outcome: it was started with the old version's
/// package full name (<see cref="StoreUpdateRestart.FromSwitch"/>) and compares it with its own. Another name: the update
/// took, and the record is cleared (written empty). The same name: Windows started the old version again (some process
/// of the package still ran, or the registration failed), so the update still waits and the next attempt waits too:
/// <see cref="FirstBackOff"/> after the first failure, <see cref="LaterBackOff"/> after every later one.
/// </para>
/// <para>
/// <b>A clock that moved.</b> A record whose end lies more than <see cref="LaterBackOff"/> ahead is not believed
/// (<see cref="Holds"/>): a clock set back by days must not stop updates for days.
/// </para>
/// </remarks>
/// <param name="Attempt">Which attempt failed (1 for the first), at most <see cref="StoreUpdateRestart.MaxAttempt"/>.</param>
/// <param name="FullName">The package full name the failed switch started from (and came back to).</param>
/// <param name="UntilUtc">Until when no switch from that version is tried (UTC).</param>
public sealed record StoreUpdateBackOff(int Attempt, string FullName, DateTime UntilUtc)
{
    /// <summary>The state name the record is kept under in the history (see <c>ClipStore.GetStateValue</c>).</summary>
    public const string StateName = "store_update.backoff";

    /// <summary>How long the app waits after the first switch that did not take.</summary>
    public static readonly TimeSpan FirstBackOff = TimeSpan.FromHours(6);

    /// <summary>How long the app waits after every later switch that did not take, and the longest a record is believed.</summary>
    public static readonly TimeSpan LaterBackOff = TimeSpan.FromHours(24);

    /// <summary>The record as its state line (see the class summary).</summary>
    /// <returns><c>v1|attempt|fullName|untilTicks</c>.</returns>
    public string Format() => string.Join('|', "v1", Attempt.ToString(CultureInfo.InvariantCulture), FullName,
        UntilUtc.Ticks.ToString(CultureInfo.InvariantCulture));

    /// <summary>Reads a state line back; anything that is not a whole, valid record reads as none.</summary>
    /// <param name="value">The stored line (<see langword="null"/> or empty: no record).</param>
    /// <returns>The record, or <see langword="null"/>.</returns>
    public static StoreUpdateBackOff? Parse(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        var parts = value.Split('|');
        if (parts.Length != 4 || parts[0] != "v1"
            || !StoreUpdateRestart.TryParseAttempt(parts[1], out int attempt)
            || !StoreUpdateRestart.IsValidFullName(parts[2])
            || !long.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks)
            || ticks > DateTime.MaxValue.Ticks)
        {
            return null;
        }

        return new StoreUpdateBackOff(attempt, parts[2], new DateTime(ticks, DateTimeKind.Utc));
    }

    /// <summary>
    /// Whether the record still keeps a switch from <paramref name="currentFullName"/> from being tried: it names that
    /// version, its end has not come, and its end is no further ahead than <see cref="LaterBackOff"/> (a clock set back
    /// must not hold updates off for longer).
    /// </summary>
    /// <param name="currentFullName">The running version's package full name.</param>
    /// <param name="nowUtc">The current time (UTC).</param>
    /// <returns><see langword="true"/> while no switch may be tried.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="currentFullName"/> is <see langword="null"/>.</exception>
    public bool Holds(string currentFullName, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(currentFullName);
        return string.Equals(FullName, currentFullName, StringComparison.OrdinalIgnoreCase)
            && nowUtc < UntilUtc
            && UntilUtc - nowUtc <= LaterBackOff;
    }

    /// <summary>The record a failed switch leaves: the attempt, the version, and the back-off its number earns.</summary>
    /// <param name="attempt">Which attempt failed (clamped to 1 to <see cref="StoreUpdateRestart.MaxAttempt"/>).</param>
    /// <param name="fullName">The version the switch started from and came back to.</param>
    /// <param name="nowUtc">The current time (UTC).</param>
    /// <returns>The record to store.</returns>
    /// <exception cref="ArgumentException"><paramref name="fullName"/> is not a package full name.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="nowUtc"/> lies so close to the calendar's end that the back-off would pass it.
    /// </exception>
    public static StoreUpdateBackOff After(int attempt, string fullName, DateTime nowUtc)
    {
        if (!StoreUpdateRestart.IsValidFullName(fullName))
        {
            throw new ArgumentException("Not a package full name.", nameof(fullName));
        }

        int clamped = Math.Clamp(attempt, 1, StoreUpdateRestart.MaxAttempt);
        return new StoreUpdateBackOff(clamped, fullName, nowUtc + (clamped <= 1 ? FirstBackOff : LaterBackOff));
    }

    /// <summary>
    /// Which attempt the next switch from <paramref name="currentFullName"/> is: one more than the record's when the record
    /// is about the same version (its earlier switches failed), else the first.
    /// </summary>
    /// <param name="record">The stored record, if any.</param>
    /// <param name="currentFullName">The running version's package full name.</param>
    /// <returns>The attempt number, 1 to <see cref="StoreUpdateRestart.MaxAttempt"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="currentFullName"/> is <see langword="null"/>.</exception>
    public static int NextAttempt(StoreUpdateBackOff? record, string currentFullName)
    {
        ArgumentNullException.ThrowIfNull(currentFullName);
        return record is not null && string.Equals(record.FullName, currentFullName, StringComparison.OrdinalIgnoreCase)
            ? Math.Min(record.Attempt + 1, StoreUpdateRestart.MaxAttempt)
            : 1;
    }
}

/// <summary>How serious a line of the switch helper's log is (its <c>INF</c>, <c>WRN</c> or <c>ERR</c>).</summary>
public enum StoreUpdateLogLevel
{
    /// <summary><c>INF</c>: what happened.</summary>
    Info,

    /// <summary><c>WRN</c>: something did not go as planned, and the helper went on.</summary>
    Warning,

    /// <summary><c>ERR</c>: the helper could not do its work.</summary>
    Error,
}

/// <summary>One line of the switch helper's log, as the app logs it again.</summary>
/// <param name="Stamp">When the helper wrote it (its own local time, <c>yyyy-MM-dd HH:mm:ss.fff</c>), or <see langword="null"/> for a line without one.</param>
/// <param name="Level">How serious it is.</param>
/// <param name="Text">What it says (content-free: the helper writes only its own words, versions and numbers).</param>
public sealed record StoreUpdateLogLine(string? Stamp, StoreUpdateLogLevel Level, string Text);

/// <summary>
/// What the arguments of a start by the update switch say (<see cref="StoreUpdateRestart.ReadStart"/>): which version the
/// switch came from, and which attempt it was. A start without them is any other start.
/// </summary>
/// <param name="FromFullName">The package full name of the version the switch started from (the old process's).</param>
/// <param name="Attempt">Which attempt the switch was, 1 to <see cref="StoreUpdateRestart.MaxAttempt"/>.</param>
public sealed record StoreUpdateStart(string FromFullName, int Attempt);

/// <summary>
/// What the process a switch started found about it (<see cref="StoreUpdateRestart.OutcomeOf"/>): whether the update took,
/// and the back-off record to store (none when it took, which clears the record).
/// </summary>
/// <param name="Start">What the start's arguments said.</param>
/// <param name="CurrentFullName">The package full name of the process that runs now.</param>
/// <param name="BackOff">The record to store, or <see langword="null"/> to clear it (the update took).</param>
public sealed record StoreUpdateOutcome(StoreUpdateStart Start, string CurrentFullName, StoreUpdateBackOff? BackOff)
{
    /// <summary>Whether the update took: the process runs another version than the one the switch started from.</summary>
    public bool Took => BackOff is null;

    /// <summary>The outcome in English for the log: content-free (versions, the attempt and a time only).</summary>
    /// <returns>One line.</returns>
    public string Describe()
    {
        string from = StoreUpdateRestart.VersionOf(Start.FromFullName);
        string now = StoreUpdateRestart.VersionOf(CurrentFullName);
        string attempt = Start.Attempt.ToString(CultureInfo.InvariantCulture);
        return BackOff is { } record
            ? $"Microsoft Store edition: the switch into the waiting Store update (attempt {attempt}) started version {now} again, so the update did not take; the next attempt waits until {record.UntilUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC."
            : $"Microsoft Store edition: restarted into the waiting Store update, from {from} to {now} (attempt {attempt}).";
    }
}

/// <summary>
/// The contract between the Microsoft Store edition and the process its switch into a waiting Store update starts
/// (CLAUDE.md §2.47): the command-line switches the new process gets, what a package full name looks like, and how the
/// switch helper's log is read back.
/// </summary>
/// <remarks>
/// <para>
/// <b>How the switch goes</b> (<c>AppController.StoreUpdate.cs</c> on the old process's side). The old process starts a
/// helper outside the package (Windows PowerShell running a small C# class), waits until it is ready, tells it to go and
/// exits the usual way. The helper waits until every process of the package has ended and Windows takes the package as
/// unused (a moment later; an activation before that moment starts the old version again), then activates the app through
/// Windows' application activation manager with <see cref="ArgumentsFor"/>, which registers the waiting version. Windows
/// starts it with those arguments: <c>--background</c> (the tray, nothing on screen), the old version's full name (so the new process can
/// tell whether the update took, <see cref="StoreUpdateBackOff"/>), the attempt, and the clipboard's sequence number (a
/// copy made in the gap is read at once, as after the silent restart).
/// </para>
/// <para>
/// <b>A contract with every released Store version.</b> Each version's helper starts the next version with these
/// switches. Never rename them, and keep a later version accepting them; <see cref="ClipboardSequenceSwitch"/> must stay
/// the app's own <c>StartupOptions.ClipboardSequenceSwitch</c> (a test reads it).
/// </para>
/// </remarks>
public static partial class StoreUpdateRestart
{
    /// <summary>The switch that names the package full name the new process was switched from.</summary>
    public const string FromSwitch = "--store-update-from";

    /// <summary>The switch that names which attempt this switch is (1 for the first).</summary>
    public const string AttemptSwitch = "--store-update-attempt";

    /// <summary>The app's switch for the clipboard sequence number the old process handled last.</summary>
    public const string ClipboardSequenceSwitch = "--clipboard-sequence";

    /// <summary>The highest attempt number written or read (a cap, so a corrupt record cannot overflow).</summary>
    public const int MaxAttempt = 1000;

    /// <summary>The longest package full name Windows allows (<c>PACKAGE_FULL_NAME_MAX_LENGTH</c>).</summary>
    public const int MaxFullNameLength = 127;

    /// <summary>How many lines of the helper's log are logged again at most (the newest).</summary>
    public const int MaxLogLines = 200;

    /// <summary>The longest line of the helper's log that is logged again; a longer one is cut.</summary>
    public const int MaxLogLineLength = 2000;

    /// <summary>The arguments the new process is started with (see the class remarks), one space between tokens.</summary>
    /// <param name="fromFullName">The running (old) version's package full name.</param>
    /// <param name="attempt">Which attempt this switch is, 1 to <see cref="MaxAttempt"/>.</param>
    /// <param name="clipboardSequence">The clipboard sequence number the old process handled last (0 when none).</param>
    /// <returns>The arguments, e.g. <c>--background --store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --store-update-attempt 1 --clipboard-sequence 412</c>.</returns>
    /// <exception cref="ArgumentException"><paramref name="fromFullName"/> is not a package full name.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="attempt"/> is outside 1 to <see cref="MaxAttempt"/>.</exception>
    public static string ArgumentsFor(string fromFullName, int attempt, uint clipboardSequence)
    {
        if (!IsValidFullName(fromFullName))
        {
            throw new ArgumentException("Not a package full name.", nameof(fromFullName));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(attempt, MaxAttempt);
        return string.Join(' ', SignInStartup.BackgroundSwitch, FromSwitch, fromFullName,
            AttemptSwitch, attempt.ToString(CultureInfo.InvariantCulture),
            ClipboardSequenceSwitch, clipboardSequence.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Reads what a start by the switch says about it: <see cref="FromSwitch"/> with a package full name and
    /// <see cref="AttemptSwitch"/> with an attempt number, both required, each switch name in any letter case (the app reads
    /// all its switches so), the first valid value of each counting.
    /// </summary>
    /// <param name="args">The process's arguments.</param>
    /// <returns>The switch's facts, or <see langword="null"/> for any other start (also one with a value that does not parse,
    /// so a shortcut someone edited never records a switch that failed).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="args"/> is <see langword="null"/>.</exception>
    public static StoreUpdateStart? ReadStart(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string? from = null;
        int attempt = 0;
        for (int i = 0; i + 1 < args.Count; i++)
        {
            if (from is null && string.Equals(args[i], FromSwitch, StringComparison.OrdinalIgnoreCase) && IsValidFullName(args[i + 1]))
            {
                from = args[i + 1];
            }
            else if (attempt == 0 && string.Equals(args[i], AttemptSwitch, StringComparison.OrdinalIgnoreCase))
            {
                // A value that does not parse leaves 0, which reads as no attempt: the start is then no switch's.
                _ = TryParseAttempt(args[i + 1], out attempt);
            }
        }

        return from is not null && attempt > 0 ? new StoreUpdateStart(from, attempt) : null;
    }

    /// <summary>
    /// What a process the switch started finds about the switch, by its own version (see <see cref="StoreUpdateBackOff"/>):
    /// another version than the one it was switched from means the update took, and the back-off record is cleared; the
    /// same version means Windows started the old one again, and the next attempt waits.
    /// </summary>
    /// <param name="start">What the start's arguments said (<see cref="ReadStart"/>).</param>
    /// <param name="currentFullName">The package full name of the process that runs now.</param>
    /// <param name="nowUtc">The current time (UTC), from which a back-off counts.</param>
    /// <returns>The outcome, with the record to store.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="start"/> or <paramref name="currentFullName"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="currentFullName"/> is not a package full name.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="nowUtc"/> lies so close to the calendar's end that a back-off would pass it.</exception>
    public static StoreUpdateOutcome OutcomeOf(StoreUpdateStart start, string currentFullName, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(currentFullName);
        if (!IsValidFullName(currentFullName))
        {
            throw new ArgumentException("Not a package full name.", nameof(currentFullName));
        }

        bool took = !string.Equals(start.FromFullName, currentFullName, StringComparison.OrdinalIgnoreCase);
        return new StoreUpdateOutcome(start, currentFullName, took ? null : StoreUpdateBackOff.After(start.Attempt, currentFullName, nowUtc));
    }

    /// <summary>
    /// Whether a text is a package full name (<c>Name_Version_Architecture_ResourceId_PublisherId</c>): at most
    /// <see cref="MaxFullNameLength"/> characters of letters, digits, <c>.</c>, <c>-</c> and <c>_</c>, five parts, a
    /// name, a four-part version, an architecture and a publisher id (the resource id may be empty).
    /// </summary>
    /// <remarks>
    /// Strict on purpose: the name travels on a command line, in an environment variable and in a file another process
    /// reads, so nothing that could split or quote it (a space, a quote) may pass.
    /// </remarks>
    /// <param name="fullName">The text.</param>
    /// <returns><see langword="true"/> for a package full name.</returns>
    public static bool IsValidFullName([NotNullWhen(true)] string? fullName)
    {
        if (string.IsNullOrEmpty(fullName) || fullName.Length > MaxFullNameLength)
        {
            return false;
        }

        foreach (char ch in fullName)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not ('.' or '-' or '_'))
            {
                return false;
            }
        }

        var parts = fullName.Split('_');
        return parts.Length == 5 && parts[0].Length > 0 && IsPackageVersion(parts[1]) && parts[2].Length > 0
            && parts[4].Length > 0;
    }

    /// <summary>The version part of a package full name, for the log ("1.2.16.0").</summary>
    /// <param name="fullName">The package full name.</param>
    /// <returns>Its version, or the text itself when it is not a package full name (a log line never fails).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fullName"/> is <see langword="null"/>.</exception>
    public static string VersionOf(string fullName)
    {
        ArgumentNullException.ThrowIfNull(fullName);
        return IsValidFullName(fullName) ? fullName.Split('_')[1] : fullName;
    }

    /// <summary>Reads an attempt number: digits only, 1 to <see cref="MaxAttempt"/>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="attempt">The number, or 0 when the text is not one.</param>
    /// <returns><see langword="true"/> for a valid attempt number.</returns>
    public static bool TryParseAttempt(string? text, out int attempt)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out attempt)
            && attempt >= 1 && attempt <= MaxAttempt)
        {
            return true;
        }

        attempt = 0;
        return false;
    }

    /// <summary>
    /// Reads the switch helper's log for logging again: the newest <see cref="MaxLogLines"/> lines that are not blank,
    /// each cut at <see cref="MaxLogLineLength"/> characters (never inside a surrogate pair) and split into its stamp,
    /// level and text.
    /// </summary>
    /// <param name="text">The log's text (or its end).</param>
    /// <param name="startedMidFile">The text is the end of a longer file: its first line is likely cut, and is dropped.</param>
    /// <returns>The lines, oldest first.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<StoreUpdateLogLine> ParseLog(string text, bool startedMidFile)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        IEnumerable<string> kept = startedMidFile ? lines.Skip(1) : lines;
        return kept.Where(line => line.Trim().Length > 0)
            .TakeLast(MaxLogLines)
            .Select(line => ParseLogLine(Cut(line)))
            .ToList();
    }

    /// <summary>
    /// Splits one line of the helper's log (<c>yyyy-MM-dd HH:mm:ss.fff LEVEL text</c>) into its parts; a line of another
    /// shape is kept whole as an <see cref="StoreUpdateLogLevel.Info"/> line without a stamp.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns>The parsed line.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="line"/> is <see langword="null"/>.</exception>
    public static StoreUpdateLogLine ParseLogLine(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var match = LogLinePattern().Match(line);
        if (!match.Success)
        {
            return new StoreUpdateLogLine(null, StoreUpdateLogLevel.Info, line.Trim());
        }

        var level = match.Groups["level"].Value switch
        {
            "WRN" => StoreUpdateLogLevel.Warning,
            "ERR" => StoreUpdateLogLevel.Error,
            _ => StoreUpdateLogLevel.Info,
        };
        return new StoreUpdateLogLine(match.Groups["stamp"].Value, level, match.Groups["text"].Value.Trim());
    }

    /// <summary>Whether a version text is a package version: four numbers of 0 to 65535, digits only.</summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> for a package version.</returns>
    private static bool IsPackageVersion(string text)
    {
        var numbers = text.Split('.');
        return numbers.Length == 4
            && numbers.All(n => n.Length > 0 && ushort.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out _));
    }

    /// <summary>Cuts a line at <see cref="MaxLogLineLength"/> characters, never between the halves of a surrogate pair.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The line, or its beginning.</returns>
    private static string Cut(string line)
    {
        if (line.Length <= MaxLogLineLength)
        {
            return line;
        }

        int length = char.IsHighSurrogate(line[MaxLogLineLength - 1]) ? MaxLogLineLength - 1 : MaxLogLineLength;
        return line[..length];
    }

    /// <summary>The helper's log line: a local stamp to the millisecond, a level, and the text.</summary>
    /// <returns>The pattern (compiled once by the source generator).</returns>
    [GeneratedRegex(@"^(?<stamp>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}) (?<level>INF|WRN|ERR) (?<text>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex LogLinePattern();
}

/// <summary>
/// The marker file the switch helper leaves when it can only start the new version through File Explorer (CLAUDE.md
/// §2.47): Explorer's start carries no arguments, so the helper writes them here, and the new process, started without
/// arguments, reads them back (<see cref="TryRead"/>) and deletes the file. Format: two lines, <c>v1 &lt;utcTicks&gt;</c>
/// and then the arguments together, separated by single spaces as <see cref="StoreUpdateRestart.ArgumentsFor"/> writes
/// them (UTF-8 without a byte order mark; see <see cref="Format"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why it is so strict.</b> A start of the Store edition without arguments that finds the file runs with its arguments,
/// so the file must never smuggle in anything else: only the switches <see cref="StoreUpdateRestart.ArgumentsFor"/>
/// writes, each at most once, with valid values, and only for <see cref="MaxAge"/> after it was written. Anything else
/// reads as no marker (and the start goes on as a plain start).
/// </para>
/// <para>
/// <b>Why it ages out.</b> A marker that outlived its switch (the Explorer start never came) must not turn the user's own
/// later start from the Start menu into a background start: after two minutes it no longer counts.
/// </para>
/// </remarks>
public static class StoreUpdateMarker
{
    /// <summary>The marker's file name, in the app's data folder.</summary>
    public const string FileName = "store-update.start";

    /// <summary>How long after it was written the marker counts.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);

    /// <summary>How far ahead of the reader's clock the marker's time may lie (two processes read the same clock, but not at the same tick).</summary>
    public static readonly TimeSpan Slack = TimeSpan.FromSeconds(5);

    /// <summary>The longest marker text read; a longer file is not a marker.</summary>
    public const int MaxLength = 1024;

    /// <summary>The marker's text, as the helper writes it.</summary>
    /// <param name="writtenUtc">When it is written (UTC).</param>
    /// <param name="arguments">The arguments (from <see cref="StoreUpdateRestart.ArgumentsFor"/>).</param>
    /// <returns><c>v1 &lt;ticks&gt;\n&lt;arguments&gt;\n</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="arguments"/> is <see langword="null"/>.</exception>
    public static string Format(DateTime writtenUtc, string arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return "v1 " + writtenUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "\n" + arguments + "\n";
    }

    /// <summary>
    /// Reads a marker's text: its arguments when it is whole, fresh (written at most <see cref="MaxAge"/> ago and no more
    /// than <see cref="Slack"/> ahead) and holds exactly the switch's arguments (see the class remarks).
    /// </summary>
    /// <param name="text">The file's text.</param>
    /// <param name="nowUtc">The current time (UTC).</param>
    /// <returns>The arguments as tokens, or <see langword="null"/> when the text is no valid marker.</returns>
    public static IReadOnlyList<string>? TryRead(string? text, DateTime nowUtc)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxLength)
        {
            return null;
        }

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Length < 2 || lines.Skip(2).Any(line => line.Length > 0))
        {
            return null;
        }

        // The stamp: "v1 <ticks>", a time no older than the maximum age and not further ahead than the slack.
        var head = lines[0].Split(' ');
        if (head.Length != 2 || head[0] != "v1"
            || !long.TryParse(head[1], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks)
            || ticks > DateTime.MaxValue.Ticks)
        {
            return null;
        }

        var written = new DateTime(ticks, DateTimeKind.Utc);
        // Differences, never sums: a sum could run past the calendar's end and throw, and this method only ever answers.
        if (written - nowUtc > Slack || nowUtc - written > MaxAge)
        {
            return null;
        }

        var tokens = lines[1].Split(' ');
        return HasOnlyTheSwitchArguments(tokens) ? tokens : null;
    }

    /// <summary>
    /// Whether the tokens are exactly what <see cref="StoreUpdateRestart.ArgumentsFor"/> writes: <c>--background</c>,
    /// the full name and the attempt (all three required), and the clipboard sequence (optional), each at most once
    /// with a valid value, and nothing else.
    /// </summary>
    /// <param name="tokens">The tokens, split at single spaces.</param>
    /// <returns><see langword="true"/> when they may be run.</returns>
    private static bool HasOnlyTheSwitchArguments(string[] tokens)
    {
        bool background = false, from = false, attempt = false, sequence = false;
        for (int i = 0; i < tokens.Length; i++)
        {
            string token = tokens[i];
            string? value = i + 1 < tokens.Length ? tokens[i + 1] : null;
            if (token == SignInStartup.BackgroundSwitch && !background)
            {
                background = true;
            }
            else if (token == StoreUpdateRestart.FromSwitch && !from && StoreUpdateRestart.IsValidFullName(value))
            {
                from = true;
                i++;
            }
            else if (token == StoreUpdateRestart.AttemptSwitch && !attempt && StoreUpdateRestart.TryParseAttempt(value, out _))
            {
                attempt = true;
                i++;
            }
            else if (token == StoreUpdateRestart.ClipboardSequenceSwitch && !sequence
                && uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                sequence = true;
                i++;
            }
            else
            {
                // Anything else, a switch given twice, or a value that does not parse: not the switch's marker.
                return false;
            }
        }

        return background && from && attempt;
    }
}
