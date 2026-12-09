using System.ComponentModel;
using System.Runtime.ExceptionServices;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Shell;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Diagnostics;

/// <summary>
/// What the crash watcher needs of Windows, for real (<see cref="ICrashWatchSystem"/>, CLAUDE.md §2.85): the clocks, the
/// session's state from the watcher's window, Windows Error Reporting's processes, the app's lock, its program, a restart,
/// the icon a crashed app leaves, and the app's log.
/// </summary>
/// <remarks>
/// <para>
/// <b>The restart</b> is the silent restart's start (CLAUDE.md §2.46): no launch feedback, no inherited handle, this
/// process's environment (an isolated instance comes back as itself), the program's folder as working folder; through the
/// shell for a copy with Windows' UI access, which only the shell starts with it (CLAUDE.md §2.63). The app's own
/// arguments are <c>--background --crash-watch token:pid:startTicks</c>: into the notification area, and this watcher handed
/// over (<see cref="CrashWatchHandOver"/>); plus <c>--restore-panel</c> when the panel was on screen at the first crash or
/// freeze within the span (<see cref="CrashWatch.RestoresPanel"/>), so the app shows it again once it runs.
/// </para>
/// <para>
/// <b>Windows Error Reporting.</b> While Windows writes a crashing process's report (its dump), the process stays and
/// answers nothing, which the heartbeat would take for a freeze. A report is written by <c>WerFault.exe</c> (or
/// <c>WerFaultSecure.exe</c>) with <c>-p &lt;pid&gt;</c> on its command line, started by the crashing process or by the
/// reporting service. Ending the process then would cut the report off, and the Microsoft Store's crash data comes from it.
/// So a reporting process that names the app, or whose parent is the app, or whose command line cannot be read, counts as
/// reporting the app: an end is delayed, never wrongly done.
/// </para>
/// </remarks>
public sealed class CrashWatchSystem : ICrashWatchSystem
{
    /// <summary>The programs of Windows Error Reporting that write a crash report.</summary>
    private static readonly string[] ReportPrograms = ["WerFault.exe", "WerFaultSecure.exe"];

    /// <summary>What the app handed the watcher.</summary>
    private readonly CrashWatchArguments arguments;

    /// <summary>The watcher's window (the session's state, the wakes).</summary>
    private readonly CrashWatchWindow window;

    /// <summary>Whether an instance with a name holds its lock (the app's <c>SingleInstance.IsRunning</c>).</summary>
    private readonly Func<string, bool> isInstanceRunning;

    /// <summary>The app's program (this program: the watcher is a mode of it).</summary>
    private readonly string programPath;

    /// <summary>Creates the system for one watcher.</summary>
    /// <param name="arguments">What the app handed the watcher.</param>
    /// <param name="window">The watcher's window.</param>
    /// <param name="isInstanceRunning">Whether an instance with a name holds its lock (lives in the app's assembly).</param>
    /// <param name="programPath">The app's program.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="programPath"/> is empty.</exception>
    public CrashWatchSystem(CrashWatchArguments arguments, CrashWatchWindow window, Func<string, bool> isInstanceRunning, string programPath)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(isInstanceRunning);
        ArgumentException.ThrowIfNullOrEmpty(programPath);
        this.arguments = arguments;
        this.window = window;
        this.isInstanceRunning = isInstanceRunning;
        this.programPath = programPath;
    }

    /// <inheritdoc/>
    /// <remarks>Windows' unbiased interrupt time, in 100-ns units like a <see cref="TimeSpan"/>'s ticks; it never fails in practice.</remarks>
    public TimeSpan UnbiasedNow => QueryUnbiasedInterruptTime(out ulong time) ? TimeSpan.FromTicks((long)time) : Now;

    /// <inheritdoc/>
    /// <remarks><see cref="Environment.TickCount64"/>: milliseconds since Windows started, sleep and hibernation included.</remarks>
    public TimeSpan Now => TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <inheritdoc/>
    public bool SessionEnding => window.SessionEnding;

    /// <inheritdoc/>
    public int ResumeCount => window.ResumeCount;

    /// <inheritdoc/>
    /// <remarks>See the class remarks. A snapshot Windows refuses also counts as reporting: the freeze waits for the next look.</remarks>
    public unsafe bool IsReportingCrash(int processId)
    {
        nint snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == INVALID_HANDLE_VALUE)
        {
            return true;
        }

        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)sizeof(PROCESSENTRY32W) };
            for (bool more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
            {
                string image = new(entry.szExeFile);
                if (!ReportPrograms.Contains(image, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Started by the app itself (a crash reported in-process), or naming it (the reporting service's start).
                if (entry.th32ParentProcessID == (uint)processId)
                {
                    return true;
                }

                string? commandLine = CommandLineOf((int)entry.th32ProcessID);
                if (commandLine is null || CrashWatch.NamesProcess(commandLine, processId))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    /// <inheritdoc/>
    public bool IsAppRunning() => isInstanceRunning(arguments.InstanceName);

    /// <inheritdoc/>
    public bool ProgramExists() => File.Exists(programPath);

    /// <inheritdoc/>
    /// <remarks>See the class remarks.</remarks>
    public WatchedProcess StartApp(CrashWatchHandOver handOver, bool restorePanel)
    {
        ArgumentNullException.ThrowIfNull(handOver);

        string appArguments = AppArguments(handOver, restorePanel);
        string folder = Path.GetDirectoryName(programPath) ?? AppContext.BaseDirectory;
        using var started = arguments.UiAccess
            ? OnStaThread(() => QuietProcess.StartThroughShell(programPath, appArguments, folder))
            : QuietProcess.Start(programPath, appArguments, folder);

        // The start's handle names the new process for certain; Adopt opens it once more with the rights a freeze needs.
        int id = started.Id;
        return WatchedProcess.Adopt(started.DetachHandle(), id);
    }

    /// <summary>
    /// The command line a restarted app gets (see the class remarks): into the notification area, with this watcher handed
    /// over, and the panel's switch only when the panel is to come back. Internal for the tests: the app reads these words
    /// (its <c>StartupOptions</c>), so a change here is a change of what every restart does.
    /// </summary>
    /// <param name="handOver">What the new app adopts.</param>
    /// <param name="restorePanel">Whether the new app shows its panel once it runs (<see cref="CrashWatch.RestoresPanel"/>).</param>
    /// <returns>The arguments, without the program.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handOver"/> is <see langword="null"/>.</exception>
    internal static string AppArguments(CrashWatchHandOver handOver, bool restorePanel)
    {
        ArgumentNullException.ThrowIfNull(handOver);

        // No argument holds a blank or a quote: the switches are fixed, the hand-over is hex and digits. The panel's switch
        // goes last, after --background: the app starts into the notification area as every restart does, and shows the
        // panel once it runs, the way a summon from the tray does.
        return $"{StartupRegistration.BackgroundSwitch} {CrashWatch.TokenSwitch} {handOver.ToArgument()}"
            + (restorePanel ? $" {CrashWatch.RestorePanelSwitch}" : string.Empty);
    }

    /// <inheritdoc/>
    public nint FindTrayWindow(int processId) => TrayIcon.FindHostWindowOf(processId);

    /// <inheritdoc/>
    public void RemoveTrayIcon(nint trayWindow) => TrayIcon.RemoveLeftover(trayWindow);

    /// <inheritdoc/>
    public void Log(string level, string message) => AppLog.AppendFromOtherProcess(arguments.LogDirectory, level, message);

    /// <summary>
    /// Runs a shell start on a short-lived single-threaded apartment, as the shell asks of its callers (it may hand the start to
    /// shell extensions), while the watcher's own thread is a multi-threaded one. Internal: the give-up icon's start
    /// (<see cref="CrashWatchCommand"/>) goes through it too.
    /// </summary>
    /// <param name="start">The start.</param>
    /// <returns>What it returned.</returns>
    /// <exception cref="Win32Exception">The shell refused the start (thrown again on the caller's thread).</exception>
    /// <exception cref="InvalidOperationException">The shell handed back no process (thrown again on the caller's thread).</exception>
    internal static QuietProcess OnStaThread(Func<QuietProcess> start)
    {
        QuietProcess? result = null;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = start();
            }
            catch (Exception ex)
            {
                // Carried to the caller, whose catch decides what a failed start means.
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        })
        {
            IsBackground = true,
            Name = "BetterClipboard.Crash Watch start",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
        return result ?? throw new InvalidOperationException("The shell start ended without a process.");
    }

    /// <summary>A process's command line (Windows 8.1+), or <see langword="null"/> when it cannot be read.</summary>
    /// <param name="processId">The process.</param>
    /// <returns>The command line; <see langword="null"/> when the process cannot be opened or read (another account's, ended).</returns>
    private static unsafe string? CommandLineOf(int processId)
    {
        nint process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, bInheritHandle: false, (uint)processId);
        if (process == 0)
        {
            return null;
        }

        try
        {
            // Two tries: the size Windows asks for, then that size.
            int size = 2048;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var bytes = new byte[size];
                fixed (byte* pointer = bytes)
                {
                    int status = NtQueryInformationProcess(process, ProcessCommandLineInformation, pointer, bytes.Length, out int needed);
                    if (status == 0)
                    {
                        // A UNICODE_STRING header: its length in bytes, its capacity, then a pointer to the characters inside
                        // this buffer.
                        ushort lengthBytes = *(ushort*)pointer;
                        nint characters = *(nint*)(pointer + nint.Size);
                        return lengthBytes == 0 || characters == 0 ? string.Empty : new string((char*)characters, 0, lengthBytes / 2);
                    }

                    if (needed <= size || needed > 1 << 20)
                    {
                        return null;
                    }

                    size = needed;
                }
            }

            return null;
        }
        finally
        {
            CloseHandle(process);
        }
    }
}
