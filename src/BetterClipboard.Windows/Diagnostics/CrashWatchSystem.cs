using System.ComponentModel;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Reports;
using BetterClipboard.Windows.Shell;
using BetterClipboard.Windows.Updates;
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
/// <para>
/// <b>Error reports</b> (CLAUDE.md §2.86), only when the app handed the watcher its reports folder (the user did not turn them
/// off): before a frozen app is ended, a helper process of this program reads where its UI thread stands
/// (<see cref="FrozenStackCommand"/>, at most <see cref="FrozenStackTimeout"/>); once a crash or a freeze ended it, the report
/// is written into that folder, where the app's next start finds it. Nothing is sent from here: the app asks or sends.
/// </para>
/// </remarks>
public sealed class CrashWatchSystem : ICrashWatchSystem
{
    /// <summary>
    /// How long the stack helper may take before it is ended and the freeze is reported without a stack: its start and the
    /// read take a fraction of a second; a minute of freeze is already over, so the end is not held up by much.
    /// </summary>
    public static readonly TimeSpan FrozenStackTimeout = TimeSpan.FromSeconds(15);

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

    /// <inheritdoc/>
    /// <remarks>See the class remarks. The helper writes into a file in the reports folder, which is deleted after the read.</remarks>
    public FrozenStack ReadFrozenStack(int processId, long startTicks)
    {
        if (arguments.ReportsDirectory is not { } folder)
        {
            return FrozenStack.Failed("error reports are off");
        }

        string output = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"stack-{processId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4))}.tmp"));
        try
        {
            Directory.CreateDirectory(folder);

            // A copy with UI access: CreateProcess refuses its program (740) unless the compatibility layer ignores the
            // manifest's request, as the watcher's own start does (CrashWatchLink); the helper needs no UI access.
            var environment = arguments.UiAccess
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["__COMPAT_LAYER"] = "RunAsInvoker" }
                : null;
            using var started = QuietProcess.Start(
                programPath,
                ScriptUpdateInstaller.JoinArguments(FrozenStackCommand.Arguments(processId, startTicks, output)),
                Environment.SystemDirectory,
                environment: environment);
            int id = started.Id;
            using var helper = WatchedProcess.Adopt(started.DetachHandle(), id);
            if (WaitForSingleObject(helper.Handle, (uint)FrozenStackTimeout.TotalMilliseconds) != WAIT_OBJECT_0)
            {
                helper.TryEnd(1, out _);
                return FrozenStack.Failed(string.Create(CultureInfo.InvariantCulture, $"the stack reader did not finish within {FrozenStackTimeout.TotalSeconds:0} s"));
            }

            string text = File.Exists(output) ? File.ReadAllText(output, Encoding.UTF8) : string.Empty;
            return helper.ExitCode() == FrozenStackCommand.Done && text.Length > 0
                ? FrozenStack.Of(text)
                : FrozenStack.Failed(text.Length > 0 ? text : string.Create(CultureInfo.InvariantCulture, $"the stack reader ended with code {helper.ExitCode() ?? 0}"));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return FrozenStack.Failed($"the stack reader could not run ({ex.Message})");
        }
        finally
        {
            TryDelete(output);
        }
    }

    /// <inheritdoc/>
    /// <remarks>See the class remarks. Written only while no app runs, like the log; a failure to write is logged and lost.</remarks>
    public void ReportFailure(CrashWatchFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        if (arguments.ReportsDirectory is not { } directory || arguments.ReportEdition is not { } edition)
        {
            return;
        }

        try
        {
            var folder = new ErrorReportFolder(directory);
            var now = DateTimeOffset.UtcNow;
            ErrorReport report;
            if (failure.Exit == CrashWatchExit.Frozen)
            {
                report = ErrorReportBuilder.FromFreeze(failure.Stack?.Stack, failure.Stack?.Problem, failure.FrozenFor, ErrorReportStamps.ForThisCopy(edition), now);
            }
            else if (failure.Exit == CrashWatchExit.Crashed)
            {
                // The app writes its own report as a .NET exception ends it, with the error and its stack: that one is better
                // than an exit code, so none is added. Only a native fault (a WinUI fail-fast, a stack overflow) leaves none.
                var started = new DateTimeOffset(failure.StartTicks, TimeSpan.Zero);
                if (folder.HasReportOfProcess(failure.ProcessId, started))
                {
                    return;
                }

                report = ErrorReportBuilder.FromExitCode(failure.ExitCode, ErrorReportStamps.ForThisCopy(edition), now);
            }
            else
            {
                return;
            }

            folder.Save(report, failure.ProcessId);
            folder.Prune(now);
            string what = failure.Exit == CrashWatchExit.Frozen
                ? failure.Stack?.Stack is not null ? "the freeze, with where its UI thread stood" : "the freeze, without where its UI thread stood"
                : "the crash, from its exit code";
            Log("INF", $"Crash watcher: kept an error report of {what}; BetterClipboard asks before it is sent, unless the user chose to send them automatically.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log("WRN", $"Crash watcher: the error report could not be kept ({ex.Message}).");
        }
    }

    /// <summary>Deletes a file, quietly (the stack helper's output).</summary>
    /// <param name="path">The file.</param>
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind: the reports folder's prune removes leftover temporary files after an hour.
        }
    }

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
