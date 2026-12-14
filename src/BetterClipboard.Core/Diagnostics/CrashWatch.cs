using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace BetterClipboard.Core.Diagnostics;

/// <summary>
/// What an end of the watched BetterClipboard means to its crash watcher (CLAUDE.md §2.85), read from the process's exit
/// code by <see cref="CrashWatch.Classify"/>. Only <see cref="Crashed"/>, <see cref="Frozen"/> and <see cref="StartFailed"/>
/// are started again (<see cref="CrashWatch.IsRestarted"/>): every other end was meant by someone, and a watcher that
/// brought the app back after the user quit it, or after Task Manager ended it, would fight the user.
/// </summary>
public enum CrashWatchExit
{
    /// <summary>
    /// Exit code 0: the app ended on its own (a start that found BetterClipboard running already, or an exit that did not
    /// tell the watcher first). Not started again.
    /// </summary>
    Closed,

    /// <summary>
    /// Ended from outside: Task Manager's <em>End task</em> and <c>taskkill /F</c> (code 1), PowerShell's
    /// <c>Stop-Process</c> and .NET's <c>Process.Kill</c> (code 0xFFFFFFFF), a console's Ctrl+C (0xC000013A). Not started
    /// again: someone meant it.
    /// </summary>
    Ended,

    /// <summary>Another code from 2 to 0x7FFFFFFF, which only the app itself chooses. Not started again.</summary>
    Deliberate,

    /// <summary>
    /// A start that failed before it could run (<see cref="CrashWatch.StartupFailedExitCode"/>): after a crash, a file the
    /// crashed process held may be held a moment longer. Counted as a crash and tried again, so a lasting failure ends at the
    /// same limit as crashes.
    /// </summary>
    StartFailed,

    /// <summary>
    /// A crash: any other code from 0x80000000 up — an access violation (0xC0000005), a WinUI fail-fast (0xC000027B), an
    /// unhandled .NET exception (0xE0434352), a stack overflow (0xC00000FD), a fail-fast (0xC0000409). Started again.
    /// </summary>
    Crashed,

    /// <summary>
    /// Ended by the watcher itself because it stopped responding (<see cref="CrashWatch.FrozenExitCode"/>). Counted as a crash
    /// and started again.
    /// </summary>
    Frozen,
}

/// <summary>
/// The rules of crash recovery (CLAUDE.md §2.85): a small watcher process, started by BetterClipboard with
/// <see cref="CrashWatchArguments.Switch"/>, waits for it to end and starts it again after a crash or after a minute without
/// an answer, unless it crashed <see cref="CrashesToGiveUp"/> times within <see cref="CrashWindow"/> (the owner's "unless we
/// crash 5 times in a span of 10 minutes"). Pure: the watcher's loop and its process calls live in the Windows assembly.
/// </summary>
/// <remarks>
/// <para>
/// <b>How the two processes talk.</b> Through three named events whose names carry a random token (<see cref="NewToken"/>):
/// <see cref="StopEventName"/>, which the app sets before every exit it means (quitting, an update, the silent restart,
/// Windows' request to close, the setting turned off), so the watcher leaves without starting anything;
/// <see cref="BeatEventName"/>, which the app sets every <see cref="BeatInterval"/> from its UI thread, so the watcher can
/// tell a frozen app from a busy one; and <see cref="PanelEventName"/>, which is set exactly while the app's panel is on
/// screen, so a restart shows the panel again when it was there at the end (<see cref="RestoresPanel"/>). Nothing else
/// passes between them, and nothing is written to disk.
/// </para>
/// <para>
/// <b>Footgun:</b> every deliberate exit must set the stop event before the process ends. One that does not, and ends with
/// a code from 0x80000000 up, is started again as a crash.
/// </para>
/// </remarks>
public static class CrashWatch
{
    /// <summary>The app's own switch, followed by the token: a start by the watcher after a crash keeps being watched by it.</summary>
    public const string TokenSwitch = "--crash-watch";

    /// <summary>
    /// The app's own switch, without a value, with which the watcher starts BetterClipboard again with its panel on screen
    /// (<see cref="RestoresPanel"/>): the panel was there when the app crashed or froze. Only the watcher passes it, next to
    /// <see cref="TokenSwitch"/> and <c>--background</c>; without it a restart stays in the notification area.
    /// </summary>
    public const string RestorePanelSwitch = "--restore-panel";

    /// <summary>The crash within <see cref="CrashWindow"/> at which the watcher gives up: crashes 1 to 4 are started again.</summary>
    public const int CrashesToGiveUp = 5;

    /// <summary>
    /// The exit code a start returns when it failed before it could run (<c>Program.Main</c> after "Startup failed."):
    /// error severity with the customer bit (0xE…), so no Windows status means the same, and the watcher counts it as a crash
    /// (<see cref="CrashWatchExit.StartFailed"/>).
    /// </summary>
    public const uint StartupFailedExitCode = 0xE0BC0001;

    /// <summary>
    /// The exit code with which the watcher ends a BetterClipboard that stopped responding, so the end reads as what it was
    /// in any tool that shows exit codes (<see cref="CrashWatchExit.Frozen"/>).
    /// </summary>
    public const uint FrozenExitCode = 0xE0BC0002;

    /// <summary>The span within which <see cref="CrashesToGiveUp"/> crashes make the watcher give up.</summary>
    public static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(10);

    /// <summary>How often the app tells the watcher it is alive (a timer on its UI thread).</summary>
    public static readonly TimeSpan BeatInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long without a beat counts as frozen: twelve beats missed in a row. The app's longest work on its UI thread lasts
    /// seconds, never a minute; a minute is also long past Windows' own "not responding" (5 s).
    /// </summary>
    public static readonly TimeSpan FreezeAfter = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long the watcher's own loop may go without running before it doubts its clock: a gap that long means the whole PC
    /// stalled or was suspended (Modern Standby), so the app is given a new minute instead of being blamed.
    /// </summary>
    public static readonly TimeSpan LoopGap = TimeSpan.FromSeconds(15);

    /// <summary>How often the watcher looks at the clock while nothing happens.</summary>
    public static readonly TimeSpan LookInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The wait before a restart: long enough for files the crashed process held to be let go, short enough that little is
    /// missed meanwhile.
    /// </summary>
    public static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(2);

    /// <summary>How long the watcher keeps its icon after giving up when nobody clicks it and BetterClipboard is not started.</summary>
    public static readonly TimeSpan GiveUpIconLifetime = TimeSpan.FromHours(24);

    /// <summary>The length of a token: 128 random bits as lowercase hexadecimal.</summary>
    private const int TokenLength = 32;

    /// <summary>
    /// What a token looks like. <c>\z</c>, not <c>$</c>: .NET's <c>$</c> also matches before a final line break, which would
    /// let "token\n" into an object name.
    /// </summary>
    private static readonly Regex TokenPattern = new(@"^[0-9a-f]{32}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>What separates arguments in a Windows Error Reporting command line (it quotes none of the ones read here).</summary>
    private static readonly char[] CommandLineBlanks = [' ', '\t'];

    /// <summary>
    /// Reads what an end means from the process's exit code (see <see cref="CrashWatchExit"/>). The stop event is not part of
    /// it: an exit after the stop event was set is never started again, whatever its code, and the watcher checks that first.
    /// </summary>
    /// <param name="exitCode">The exit code, as Windows keeps it (unsigned).</param>
    /// <returns>What the end means.</returns>
    public static CrashWatchExit Classify(uint exitCode) => exitCode switch
    {
        0 => CrashWatchExit.Closed,

        // 1: Task Manager and taskkill /F call TerminateProcess with it; 0xFFFFFFFF: .NET's Process.Kill (Stop-Process);
        // 0xC000013A: STATUS_CONTROL_C_EXIT. Each is a "stop" someone gave, not a failure of the app.
        1 or 0xFFFFFFFF or 0xC000013A => CrashWatchExit.Ended,
        StartupFailedExitCode => CrashWatchExit.StartFailed,
        FrozenExitCode => CrashWatchExit.Frozen,
        < 0x80000000 => CrashWatchExit.Deliberate,
        _ => CrashWatchExit.Crashed,
    };

    /// <summary>Whether an end of this kind is started again (and counted in the <see cref="CrashLedger"/>).</summary>
    /// <param name="exit">What the end means.</param>
    /// <returns><see langword="true"/> for a crash, a freeze and a failed start.</returns>
    public static bool IsRestarted(CrashWatchExit exit) =>
        exit is CrashWatchExit.Crashed or CrashWatchExit.Frozen or CrashWatchExit.StartFailed;

    /// <summary>A new token for the event names: 128 random bits, so no other watcher's events are ever opened by mistake.</summary>
    /// <returns>32 lowercase hexadecimal digits.</returns>
    public static string NewToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(TokenLength / 2));

    /// <summary>Whether <paramref name="token"/> is what <see cref="NewToken"/> makes (it goes into object names, so nothing else is let through).</summary>
    /// <param name="token">The text.</param>
    /// <returns><see langword="true"/> for 32 lowercase hexadecimal digits.</returns>
    public static bool IsValidToken(string? token) => token is not null && TokenPattern.IsMatch(token);

    /// <summary>The name of the event the app sets before an exit it means (see the class remarks).</summary>
    /// <param name="token">The token (<see cref="NewToken"/>).</param>
    /// <returns>The name, in the session's namespace.</returns>
    /// <exception cref="ArgumentException"><paramref name="token"/> is not a token.</exception>
    public static string StopEventName(string token) => EventName(token, "Stop");

    /// <summary>The name of the event the app sets every <see cref="BeatInterval"/> (see the class remarks).</summary>
    /// <param name="token">The token (<see cref="NewToken"/>).</param>
    /// <returns>The name, in the session's namespace.</returns>
    /// <exception cref="ArgumentException"><paramref name="token"/> is not a token.</exception>
    public static string BeatEventName(string token) => EventName(token, "Beat");

    /// <summary>
    /// The name of the event that is set exactly while the app's panel is on screen (manual reset; see the class remarks):
    /// the app sets it when the panel is presented and resets it when the panel is put away, and the watcher reads it once
    /// the app has ended (<see cref="RestoresPanel"/>). Nobody else writes it, so after a crash it still says what the
    /// screen showed at the end.
    /// </summary>
    /// <param name="token">The token (<see cref="NewToken"/>).</param>
    /// <returns>The name, in the session's namespace.</returns>
    /// <exception cref="ArgumentException"><paramref name="token"/> is not a token.</exception>
    public static string PanelEventName(string token) => EventName(token, "Panel");

    /// <summary>
    /// Whether the watcher starts BetterClipboard again with its panel on screen (<see cref="RestorePanelSwitch"/>): only when
    /// the panel was on screen when the app crashed or froze (the owner's "show only if panel was lastly visible"), and only
    /// for the first crash or freeze within <see cref="CrashWindow"/>.
    /// </summary>
    /// <param name="panelOnScreen">Whether the panel event (<see cref="PanelEventName"/>) was set when the app ended.</param>
    /// <param name="crashesInWindow">
    /// The crashes, freezes and failed starts within the span, this end included (<see cref="CrashLedger.Count"/> once it is
    /// recorded).
    /// </param>
    /// <returns><see langword="true"/> to show the panel again; <see langword="false"/> to stay in the notification area.</returns>
    /// <remarks>
    /// Why only the first: a crash the panel itself causes (a fault in drawing it, or in a screen reader's walk of it) would
    /// otherwise come back with every panel the watcher shows, and the app would crash its five times within seconds and be
    /// given up, where a restart into the notification area keeps the clipboard recorded. A second crash within the span
    /// already says something is wrong; the user opens the panel again with the shortcut.
    /// </remarks>
    public static bool RestoresPanel(bool panelOnScreen, int crashesInWindow) => panelOnScreen && crashesInWindow == 1;

    /// <summary>
    /// Whether a Windows Error Reporting command line names the process <paramref name="processId"/> (<c>-p 1234</c>): while
    /// one does, Windows is writing that process's crash report, and the process must not be ended (the Microsoft Store's
    /// crash reports come from it).
    /// </summary>
    /// <param name="commandLine">WerFault's command line, e.g. <c>C:\WINDOWS\system32\WerFault.exe -u -p 1234 -s 528</c>; <see langword="null"/> when unreadable.</param>
    /// <param name="processId">The watched process's id.</param>
    /// <returns><see langword="true"/> when a <c>-p</c> (or <c>/p</c>) argument equals the id.</returns>
    public static bool NamesProcess(string? commandLine, int processId)
    {
        if (string.IsNullOrEmpty(commandLine))
        {
            return false;
        }

        var parts = commandLine.Split(CommandLineBlanks, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < parts.Length; i++)
        {
            if (parts[i] is "-p" or "/p" or "-P" or "/P"
                && int.TryParse(parts[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int named)
                && named == processId)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What an end was, for the watcher's log (English, content-free): "crashed (exit code 0xC0000005)".
    /// </summary>
    /// <param name="exit">What the end means.</param>
    /// <param name="exitCode">The exit code.</param>
    /// <returns>The words.</returns>
    public static string Describe(CrashWatchExit exit, uint exitCode)
    {
        string code = string.Create(CultureInfo.InvariantCulture, $"exit code 0x{exitCode:X8}");
        return exit switch
        {
            CrashWatchExit.Closed => $"ended on its own ({code})",
            CrashWatchExit.Ended => $"was ended from outside ({code}: Task Manager, taskkill or a script)",
            CrashWatchExit.Deliberate => $"ended on its own ({code})",
            CrashWatchExit.StartFailed => $"could not start ({code})",
            CrashWatchExit.Frozen => $"stopped responding and was ended ({code})",
            _ => $"crashed ({code})",
        };
    }

    /// <summary>One of the two event names.</summary>
    /// <param name="token">The token.</param>
    /// <param name="kind">"Stop" or "Beat".</param>
    /// <returns>The name.</returns>
    /// <exception cref="ArgumentException"><paramref name="token"/> is not a token.</exception>
    private static string EventName(string token, string kind)
    {
        if (!IsValidToken(token))
        {
            throw new ArgumentException("Not a crash watch token.", nameof(token));
        }

        return $@"Local\BetterClipboard.CrashWatch.{token}.{kind}";
    }
}

/// <summary>
/// The watcher's count of recent crashes: each one is started again until the <see cref="CrashWatch.CrashesToGiveUp"/>th
/// within <see cref="CrashWatch.CrashWindow"/>, a sliding span (the count of crashes in the ten minutes up to now, not in
/// fixed ten-minute blocks). Kept in the watcher's memory only: a start by hand, a silent restart and every new watcher
/// begin with none. Not thread-safe: the watcher's loop alone uses it.
/// </summary>
public sealed class CrashLedger
{
    /// <summary>The times of the crashes still inside the span, oldest first.</summary>
    private readonly Queue<TimeSpan> crashes = new();

    /// <summary>The crash at which to give up.</summary>
    private readonly int limit;

    /// <summary>The span.</summary>
    private readonly TimeSpan window;

    /// <summary>The ledger with the owner's numbers: five crashes within ten minutes.</summary>
    public CrashLedger()
        : this(CrashWatch.CrashesToGiveUp, CrashWatch.CrashWindow)
    {
    }

    /// <summary>A ledger with other numbers (tests).</summary>
    /// <param name="limit">The crash within the span at which to give up (1 gives up at the first).</param>
    /// <param name="window">The span.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is below 1, or <paramref name="window"/> is not positive.</exception>
    public CrashLedger(int limit, TimeSpan window)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(window, TimeSpan.Zero);
        this.limit = limit;
        this.window = window;
    }

    /// <summary>The crashes inside the span as of the last <see cref="Record"/>, the last one included.</summary>
    public int Count => crashes.Count;

    /// <summary>
    /// Records a crash at <paramref name="now"/> and answers whether to start BetterClipboard again. A crash as old as the span
    /// or older no longer counts (crashes exactly ten minutes apart are not "within" ten minutes).
    /// </summary>
    /// <param name="now">
    /// The time on a clock that never goes back and runs while the PC sleeps (the watcher's <c>Environment.TickCount64</c>):
    /// "ten minutes" is the user's time.
    /// </param>
    /// <returns><see langword="true"/> to start it again; <see langword="false"/> to give up (this is the limit's crash).</returns>
    public bool Record(TimeSpan now)
    {
        while (crashes.Count > 0 && now - crashes.Peek() >= window)
        {
            crashes.Dequeue();
        }

        crashes.Enqueue(now);
        return crashes.Count < limit;
    }
}

/// <summary>
/// Tells a frozen BetterClipboard from a busy one by its beats (<see cref="CrashWatch.BeatEventName"/>): frozen once it went
/// <see cref="CrashWatch.FreezeAfter"/> without one. Armed only by a first beat, so a start that takes long is never ended,
/// and fed a clock that stands still while the PC sleeps, so sleep is never a freeze. Not thread-safe: the watcher's loop
/// alone uses it.
/// </summary>
public sealed class HeartbeatMonitor
{
    /// <summary>How long without a beat counts as frozen.</summary>
    private readonly TimeSpan freezeAfter;

    /// <summary>How long the loop may go without looking before its clock is doubted.</summary>
    private readonly TimeSpan loopGap;

    /// <summary>The last beat, or the moment the clock was last given a new start.</summary>
    private TimeSpan lastBeat;

    /// <summary>The loop's last look at the clock; <see langword="null"/> before the first.</summary>
    private TimeSpan? lastLook;

    /// <summary>The monitor with the owner's numbers: frozen after a minute without a beat.</summary>
    public HeartbeatMonitor()
        : this(CrashWatch.FreezeAfter, CrashWatch.LoopGap)
    {
    }

    /// <summary>A monitor with other numbers (tests).</summary>
    /// <param name="freezeAfter">How long without a beat counts as frozen.</param>
    /// <param name="loopGap">How long the loop may go without looking before its clock is doubted.</param>
    /// <exception cref="ArgumentOutOfRangeException">A span is not positive.</exception>
    public HeartbeatMonitor(TimeSpan freezeAfter, TimeSpan loopGap)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(freezeAfter, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(loopGap, TimeSpan.Zero);
        this.freezeAfter = freezeAfter;
        this.loopGap = loopGap;
    }

    /// <summary>Whether a beat has come since the last <see cref="Reset"/>: before that, nothing counts as frozen.</summary>
    public bool IsArmed { get; private set; }

    /// <summary>The app said it is alive.</summary>
    /// <param name="now">The watcher's clock (one that stands still while the PC sleeps).</param>
    public void Beat(TimeSpan now)
    {
        IsArmed = true;
        lastBeat = now;
        lastLook = now;
    }

    /// <summary>A new process is watched (a restart): unarmed until its first beat.</summary>
    public void Reset()
    {
        IsArmed = false;
        lastLook = null;
    }

    /// <summary>The PC woke from sleep: the time since the last beat is not the app's, so its minute starts again.</summary>
    /// <param name="now">The watcher's clock.</param>
    public void Resumed(TimeSpan now)
    {
        lastBeat = now;
        lastLook = now;
    }

    /// <summary>
    /// The loop's look at the clock, once per wake: whether the app counts as frozen now. A look that comes more than
    /// <see cref="CrashWatch.LoopGap"/> after the previous one first gives the app a new minute (the watcher itself did not
    /// run: the PC stalled or was suspended, and the app with it); a gap of exactly that length does not.
    /// </summary>
    /// <param name="now">The watcher's clock.</param>
    /// <returns><see langword="true"/> when armed and the last beat is <see cref="CrashWatch.FreezeAfter"/> old or older.</returns>
    public bool IsFrozen(TimeSpan now)
    {
        if (lastLook is { } last && now - last > loopGap)
        {
            lastBeat = now;
        }

        lastLook = now;
        return IsArmed && now - lastBeat >= freezeAfter;
    }

    /// <summary>How long ago the last beat was, for the log.</summary>
    /// <param name="now">The watcher's clock.</param>
    /// <returns>The time since the last beat (or since the clock's last new start).</returns>
    public TimeSpan SinceLastBeat(TimeSpan now) => now - lastBeat;
}

/// <summary>
/// The value of the app's <see cref="CrashWatch.TokenSwitch"/>, <c>token:watcherPid:watcherStartTicks</c>: what a
/// BetterClipboard that its watcher started again after a crash needs to stay watched by that same watcher, instead of
/// starting a second one. The events' token (the watcher holds both events open, so they outlive the crashed process), and
/// the watcher's process, named by id and start time (an id alone may belong to another process by the time it is opened),
/// so the new app can tell when the watcher itself ended.
/// </summary>
/// <param name="Token">The events' token (<see cref="CrashWatch.NewToken"/>).</param>
/// <param name="WatcherProcessId">The watcher's process id.</param>
/// <param name="WatcherStartTicks">The watcher's start time, as UTC ticks of its creation time.</param>
public sealed record CrashWatchHandOver(string Token, int WatcherProcessId, long WatcherStartTicks)
{
    /// <summary>The argument that follows <see cref="CrashWatch.TokenSwitch"/> (<see cref="TryParse"/> reads it back).</summary>
    /// <returns><c>token:watcherPid:watcherStartTicks</c>.</returns>
    public string ToArgument() => string.Create(CultureInfo.InvariantCulture, $"{Token}:{WatcherProcessId}:{WatcherStartTicks}");

    /// <summary>
    /// Reads the argument <see cref="ToArgument"/> wrote. Strict: a token that is not one, or a process that cannot be one,
    /// gives nothing, and the app then starts a watcher of its own as at any start.
    /// </summary>
    /// <param name="text">The argument; <see langword="null"/> gives nothing.</param>
    /// <returns>The hand-over, or <see langword="null"/>.</returns>
    public static CrashWatchHandOver? TryParse(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        // Exactly three parts: the token has no colon, and neither number has a sign or blanks (NumberStyles.None).
        var parts = text.Split(':');
        return parts.Length == 3
            && CrashWatch.IsValidToken(parts[0])
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && pid > 0
            && long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) && ticks > 0
            ? new CrashWatchHandOver(parts[0], pid, ticks)
            : null;
    }
}

/// <summary>
/// The watcher's command line (<see cref="Switch"/>), written by the app that starts it and read by <c>Program.Main</c>:
/// <c>--watch-crashes --app pid:startTicks --token T --logs DIR --instance NAME --language TAG [--ui-access]
/// [--reports DIR --edition E]</c>.
/// </summary>
/// <remarks>
/// The watcher is the app's own program in another mode, so it learns everything from here and opens nothing of the app's
/// (no settings, no history, no data folder: for the Microsoft Store edition, resolving the data folder can run cmd).
/// </remarks>
/// <param name="ProcessId">The app's process id.</param>
/// <param name="StartTicks">
/// The app's start time, as UTC ticks of its creation time (<c>GetProcessTimes</c>): an id alone may belong to another
/// process by the time the watcher opens it.
/// </param>
/// <param name="Token">The events' token (<see cref="CrashWatch.NewToken"/>).</param>
/// <param name="LogDirectory">The app's log folder: the watcher writes its few lines into the app's daily log.</param>
/// <param name="InstanceName">The app's single-instance name: after giving up, the watcher sees from its lock when the user started it again.</param>
/// <param name="Language">The app's interface language tag (<c>en</c>, <c>zh-Hans</c>): the give-up notification speaks it.</param>
/// <param name="UiAccess">
/// The app runs with Windows' UI access (CLAUDE.md §2.63): the app starts the watcher without it (the compatibility layer's
/// <c>RunAsInvoker</c>), and the watcher starts the app again through the shell, which gives it UI access back.
/// </param>
/// <param name="ReportsDirectory">
/// Where the watcher keeps a report of a freeze or of a crash the app could not report itself (<c>&lt;data&gt;\error-reports</c>,
/// CLAUDE.md §2.86); <see langword="null"/> when the user turned error reports off, or this copy sends none (an isolated
/// instance without a stand-in Worker): the watcher then reads no frozen stack and writes no report.
/// </param>
/// <param name="ReportEdition">
/// How the app was installed, for the reports the watcher writes (<see cref="Reports.ErrorReportStamp.Editions"/>): the watcher
/// opens nothing of the app's, so it cannot tell by itself. <see langword="null"/> exactly when
/// <paramref name="ReportsDirectory"/> is.
/// </param>
public sealed record CrashWatchArguments(int ProcessId, long StartTicks, string Token, string LogDirectory, string InstanceName, string Language, bool UiAccess, string? ReportsDirectory = null, string? ReportEdition = null)
{
    /// <summary>The first argument of a watcher's command line.</summary>
    public const string Switch = "--watch-crashes";

    /// <summary>The app's process (<c>pid:startTicks</c>).</summary>
    private const string AppSwitch = "--app";

    /// <summary>The token.</summary>
    private const string TokenSwitchName = "--token";

    /// <summary>The log folder.</summary>
    private const string LogsSwitch = "--logs";

    /// <summary>The instance name.</summary>
    private const string InstanceSwitch = "--instance";

    /// <summary>The language tag.</summary>
    private const string LanguageSwitch = "--language";

    /// <summary>The flag for UI access.</summary>
    private const string UiAccessSwitch = "--ui-access";

    /// <summary>The error reports' folder (CLAUDE.md §2.86).</summary>
    private const string ReportsSwitch = "--reports";

    /// <summary>The edition the watcher's reports name.</summary>
    private const string EditionSwitch = "--edition";

    /// <summary>
    /// What a language tag looks like (BCP 47's shape, short of its rarer parts); <c>\z</c>, because .NET's <c>$</c> would
    /// also take a tag with a line break after it.
    /// </summary>
    private static readonly Regex LanguagePattern = new(@"^[A-Za-z]{2,8}(-[A-Za-z0-9]{1,8})*\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>Whether a command line is a watcher's: its first argument is <see cref="Switch"/>.</summary>
    /// <param name="args">The process's arguments (without the program).</param>
    /// <returns><see langword="true"/> for a watcher's.</returns>
    public static bool Matches(IReadOnlyList<string> args) => args.Count > 0 && string.Equals(args[0], Switch, StringComparison.Ordinal);

    /// <summary>The arguments, one per item, for a quoting join (each path stays whole).</summary>
    /// <returns>The arguments, <see cref="Switch"/> first.</returns>
    public IReadOnlyList<string> ToArguments()
    {
        var arguments = new List<string>
        {
            Switch,
            AppSwitch, string.Create(CultureInfo.InvariantCulture, $"{ProcessId}:{StartTicks}"),
            TokenSwitchName, Token,
            LogsSwitch, LogDirectory,
            InstanceSwitch, InstanceName,
            LanguageSwitch, Language,
        };
        if (UiAccess)
        {
            arguments.Add(UiAccessSwitch);
        }

        // Both or neither: a watcher that keeps reports must know the edition they name, and one with an edition but no folder
        // would have nowhere to write.
        if (ReportsDirectory is not null && ReportEdition is not null)
        {
            arguments.Add(ReportsSwitch);
            arguments.Add(ReportsDirectory);
            arguments.Add(EditionSwitch);
            arguments.Add(ReportEdition);
        }

        return arguments;
    }

    /// <summary>
    /// Reads a watcher's command line. Strict about what it needs (each value checked, every switch present), lenient about
    /// the rest: an argument it does not know is skipped, so a later version may add one.
    /// </summary>
    /// <param name="args">The process's arguments (without the program).</param>
    /// <returns>The arguments, or <see langword="null"/> when the command line is not a complete, valid one.</returns>
    public static CrashWatchArguments? TryParse(IReadOnlyList<string> args)
    {
        if (!Matches(args))
        {
            return null;
        }

        int pid = 0;
        long ticks = 0;
        string? token = null, logs = null, instance = null, language = null, reports = null, edition = null;
        bool uiAccess = false;
        for (int i = 1; i < args.Count; i++)
        {
            string name = args[i];
            if (name == UiAccessSwitch)
            {
                uiAccess = true;
                continue;
            }

            // Every other switch takes the next argument as its value.
            if (i + 1 >= args.Count)
            {
                break;
            }

            string value = args[i + 1];
            switch (name)
            {
                case AppSwitch:
                    if (!TryParseProcess(value, out pid, out ticks))
                    {
                        return null;
                    }

                    i++;
                    break;
                case TokenSwitchName:
                    token = value;
                    i++;
                    break;
                case LogsSwitch:
                    logs = value;
                    i++;
                    break;
                case InstanceSwitch:
                    instance = value;
                    i++;
                    break;
                case LanguageSwitch:
                    language = value;
                    i++;
                    break;
                case ReportsSwitch:
                    reports = value;
                    i++;
                    break;
                case EditionSwitch:
                    edition = value;
                    i++;
                    break;
            }
        }

        // The reports are what the watch can do without: a folder or an edition that is not one turns them off, never the
        // watch (a crash is still started again, only without its report).
        bool keepsReports = IsLogDirectory(reports) && Reports.ErrorReportStamp.IsEdition(edition);
        return pid > 0 && ticks > 0 && CrashWatch.IsValidToken(token) && IsLogDirectory(logs) && IsInstanceName(instance) && IsLanguage(language)
            ? new CrashWatchArguments(pid, ticks, token!, logs!, instance!, language!, uiAccess, keepsReports ? reports : null, keepsReports ? edition : null)
            : null;
    }

    /// <summary>Reads <c>pid:startTicks</c>.</summary>
    /// <param name="text">The value.</param>
    /// <param name="pid">The id.</param>
    /// <param name="ticks">The start time's ticks.</param>
    /// <returns>Whether the text was one.</returns>
    private static bool TryParseProcess(string text, out int pid, out long ticks)
    {
        pid = 0;
        ticks = 0;
        int colon = text.IndexOf(':', StringComparison.Ordinal);
        return colon > 0
            && int.TryParse(text.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out pid)
            && long.TryParse(text.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out ticks);
    }

    /// <summary>A log folder must be a full path: the watcher runs in the system folder, where a relative one would land.</summary>
    /// <param name="path">The value.</param>
    /// <returns>Whether it is usable.</returns>
    private static bool IsLogDirectory(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0 && Path.IsPathFullyQualified(path);

    /// <summary>An instance name goes into a kernel object's name after <c>Local\</c>: no backslash, nothing empty, nothing long.</summary>
    /// <param name="name">The value.</param>
    /// <returns>Whether it is usable.</returns>
    private static bool IsInstanceName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 200 && !name.Contains('\\', StringComparison.Ordinal);

    /// <summary>Whether a value looks like a language tag.</summary>
    /// <param name="tag">The value.</param>
    /// <returns>Whether it is usable.</returns>
    private static bool IsLanguage(string? tag) => tag is { Length: <= 35 } && LanguagePattern.IsMatch(tag);
}
