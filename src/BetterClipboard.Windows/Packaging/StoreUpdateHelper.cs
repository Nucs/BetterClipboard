// The switch helper of the Microsoft Store edition's deferred update (CLAUDE.md §2.47, §2.82). NOT compiled into the app:
// BetterClipboard.Windows embeds this file as a resource, and StoreUpdateSwitch hands it to Windows PowerShell 5.1, whose
// Add-Type compiles it in a process outside the package. Rules for this file, because of that:
// - C# 5 only (the .NET Framework's compiler): no string interpolation, no null-conditional operator, no nameof, no
//   expression-bodied member, no out var, no pattern matching or tuples, no auto-property initializer.
// - Only mscorlib and System.dll.
// - Comments stand on lines of their own and no string literal spans lines: the app trims every line and drops comment
//   and blank lines before it hands the source over in an environment variable (at most 32,767 characters).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BetterClipboardStoreUpdate
{
    /// <summary>
    /// Switches the Microsoft Store edition into a Store update that Windows deferred while it ran: waits for the app to
    /// say go, waits until every process of the package has ended and Windows takes the package as unused, and activates
    /// the app through Windows' application activation manager, which registers the waiting version and starts it with
    /// the switch's arguments.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why a helper, and why this one.</b> Windows registers a deferred version only once no process of the package
    /// runs, so the switch must be finished by a process outside the package that outlives the app. Another
    /// BetterClipboard.exe would keep the package identity and so the package in use; Windows PowerShell is another
    /// program, so it runs without the identity (the log says so, and the helper refuses to go on when it has it).
    /// </para>
    /// <para>
    /// <b>Its contract with the app</b> is the environment (the <c>BETTERCLIPBOARD_SU_</c> variables), the three events,
    /// the exit codes below, its log's line format (<c>StoreUpdateRestart.ParseLog</c> reads it back) and the marker
    /// file's format (<c>StoreUpdateMarker</c>). The app of the same version starts it (<c>StoreUpdateSwitch</c>, from
    /// <c>AppController.StoreUpdate.cs</c>) and watches it until it says go, and the version it starts reads its log and the
    /// marker (<c>StoreUpdateFiles</c>); the tests start it only as a dry run.
    /// </para>
    /// <para>
    /// <b>Never hangs the switch for good.</b> Every wait has an end: two minutes for the app's word, a minute for the
    /// app's exit, a minute for the package's other processes, two seconds for Windows to take the package as unused, a
    /// minute for each start. A helper that gives up after the
    /// app exited leaves BetterClipboard closed until the next sign-in, when Windows' startup task starts it (and
    /// registers the waiting version then); the log names what it waited for.
    /// </para>
    /// </remarks>
    public static class Helper
    {
        /// <summary>Exit code: BetterClipboard runs again (it took its single-instance lock after the activation).</summary>
        public const int Activated = 0;

        /// <summary>Exit code: the started BetterClipboard ended with code 0 without taking its lock (it stepped aside).</summary>
        public const int SteppedAside = 1;

        /// <summary>
        /// Exit code: nothing was switched. The app called it off, ended or did not say go in time, did not exit in time,
        /// or its events or process were not the ones named.
        /// </summary>
        public const int NotSwitched = 2;

        /// <summary>Exit code: another BetterClipboard took the single-instance lock before the helper could start one.</summary>
        public const int AnotherInstance = 3;

        /// <summary>Exit code: BetterClipboard runs again, started through File Explorer with its arguments in the marker file.</summary>
        public const int StartedThroughShell = 4;

        /// <summary>
        /// Exit code of the PowerShell bootstrap (not of this class): Add-Type could not compile the helper (a broken
        /// source, or PowerShell's constrained language mode).
        /// </summary>
        public const int SetupFailed = 5;

        /// <summary>Exit code: no way of starting BetterClipboard worked (the activations and File Explorer).</summary>
        public const int NotStarted = 6;

        /// <summary>Exit code: the helper failed with an exception it did not expect (logged as an error).</summary>
        public const int Failed = 7;

        /// <summary>Exit code: the helper runs with BetterClipboard's package identity, so it would keep the package in use.</summary>
        public const int InsidePackage = 8;

        /// <summary>Exit code of a dry run (<c>DRYRUN=activate</c>): everything up to the activation, which is only logged.</summary>
        public const int DryRunActivate = 9;

        /// <summary>Exit code of a dry run (<c>DRYRUN=marker</c>): everything up to the activation, then the marker file written.</summary>
        public const int DryRunMarker = 10;

        /// <summary>Exit code: the environment does not hold a valid setup (a missing or malformed variable); nothing was done.</summary>
        public const int InvalidSetup = 11;

        /// <summary>The prefix of every environment variable the helper reads (and removes from what it starts).</summary>
        private const string Prefix = "BETTERCLIPBOARD_SU_";

        /// <summary>The log's file name; the helper refuses any other, so a wrong variable cannot make it write elsewhere.</summary>
        private const string LogFileName = "betterclipboard-store-update.log";

        /// <summary>The marker's file name (<c>StoreUpdateMarker.FileName</c>); the helper refuses any other.</summary>
        private const string MarkerFileName = "store-update.start";

        /// <summary>How long the helper waits for the app to say go (or call it off) once it is ready.</summary>
        private const int GoWait = 120000;

        /// <summary>How long the helper waits for the app's exit after go (the app ends itself after 15 s at most).</summary>
        private const uint AppExitWait = 60000;

        /// <summary>How long the helper waits for the package's other processes (the crash watcher, a bclip) to end.</summary>
        private const int PackageWait = 60000;

        /// <summary>
        /// How long the helper lets pass, once the package's last process left the process list, before it activates the app
        /// (see <see cref="WaitForRegistration"/>): Windows takes the package as unused 7 to 10 ms after that, and an
        /// activation before that moment starts the old version. Two hundred times that, for a PC that is busy.
        /// </summary>
        private const int RegistrationWait = 2000;

        /// <summary>The pause between two looks at the registered version (short: every look is cheap, and the switch's gap grows with it).</summary>
        private const int RegistrationPoll = 50;

        /// <summary>
        /// The switch in the arguments that names the version the app ran (<c>StoreUpdateRestart.FromSwitch</c>): the helper
        /// waits until Windows registered another one.
        /// </summary>
        private const string FromSwitch = "--store-update-from";

        /// <summary><c>ERROR_INSUFFICIENT_BUFFER</c>: what Windows answers when asked for the sizes of a list first.</summary>
        private const int InsufficientBuffer = 122;

        /// <summary>How long a started BetterClipboard gets to take its single-instance lock.</summary>
        private const int StartWait = 60000;

        /// <summary>How long a single-instance lock found before the start must stay to count as another BetterClipboard.</summary>
        private const int LockGrace = 2000;

        /// <summary>The pause between two looks while the helper waits for a state.</summary>
        private const int Poll = 250;

        /// <summary>How often the helper asks Windows to activate BetterClipboard before it turns to File Explorer.</summary>
        private const int ActivationAttempts = 3;

        /// <summary>The pause between two activations.</summary>
        private const int AttemptPause = 2000;

        /// <summary>
        /// The activation's options: <c>AO_NOERRORUI</c> (Windows shows no error of its own) and <c>AO_NOSPLASHSCREEN</c>.
        /// </summary>
        private const int ActivationOptions = 0x2 | 0x4;

        /// <summary>An internal answer of one activation: try again (never an exit code).</summary>
        private const int Retry = -1;

        /// <summary>Access to wait for a process.</summary>
        private const uint Synchronize = 0x00100000;

        /// <summary>Access to read a process's times, exit code and package.</summary>
        private const uint QueryLimitedInformation = 0x1000;

        /// <summary><c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c>: the job's processes end when its last handle closes.</summary>
        private const int KillOnJobClose = 0x2000;

        /// <summary><c>JOB_OBJECT_LIMIT_BREAKAWAY_OK</c> or <c>JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK</c>.</summary>
        private const int BreakawayAllowed = 0x800 | 0x1000;

        /// <summary>
        /// The log file, once its variable was found valid; <see langword="null"/> until then (nothing is logged).
        /// </summary>
        private static string logPath;

        /// <summary>
        /// Runs the switch (see the class remarks) and returns the process's exit code. Never throws: an unexpected
        /// exception is logged and answered with <see cref="Failed"/>.
        /// </summary>
        /// <returns>One of the exit codes declared above.</returns>
        public static int Run()
        {
            int code;
            try
            {
                code = RunCore();
            }
            catch (Exception ex)
            {
                Log("ERR", "The helper failed: " + Describe(ex));
                code = Failed;
            }

            Log("INF", "Done: " + NameOf(code) + " (exit code " + N(code) + ").");
            return code;
        }

        /// <summary>The switch's steps, in order (see the class remarks).</summary>
        /// <returns>The exit code.</returns>
        private static int RunCore()
        {
            // The log first, so every later refusal can be logged; a log path that is not the expected file is no log.
            string log = Read("LOG");
            if (IsFullPath(log, LogFileName))
            {
                logPath = log;
            }

            string aumid = Read("AUMID");
            string arguments = Read("ARGS");
            string readyName = Read("READY");
            string goName = Read("GO");
            string cancelName = Read("CANCEL");
            string family = Read("FAMILY");
            string mutexName = Read("MUTEX");
            string dryRun = Read("DRYRUN");
            string markerPath = Read("MARKER");
            int appId;
            long appTicks;
            if (logPath == null
                || !IsAppUserModelId(aumid)
                || !IsSafe(arguments, 1024, "._- ")
                || !IsLocalName(readyName) || !IsLocalName(goName) || !IsLocalName(cancelName) || !IsLocalName(mutexName)
                || !IsSafe(family, 64, "._-")
                || !int.TryParse(Read("PID"), NumberStyles.None, CultureInfo.InvariantCulture, out appId) || appId <= 0
                || !long.TryParse(Read("TICKS"), NumberStyles.None, CultureInfo.InvariantCulture, out appTicks) || appTicks <= 0
                || (dryRun.Length > 0 && dryRun != "activate" && dryRun != "marker")
                || !IsFullPath(markerPath, MarkerFileName))
            {
                Log("ERR", "The helper was started without a valid setup; it does nothing.");
                return InvalidSetup;
            }

            int ownId;
            int sessionId;
            using (Process own = Process.GetCurrentProcess())
            {
                ownId = own.Id;
                sessionId = own.SessionId;
            }

            string ownFamily = FamilyOf(GetCurrentProcess());
            Log("INF", "Store update switch: helper started (process " + N(ownId) + ", "
                + (ownFamily == null ? "outside any package" : "package identity " + ownFamily) + "). " + DescribeJob());
            if (ownFamily != null && string.Equals(ownFamily, family, StringComparison.OrdinalIgnoreCase))
            {
                Log("ERR", "The helper runs with BetterClipboard's package identity, which would keep the package in use; not switching.");
                return InsidePackage;
            }

            EventWaitHandle ready = null;
            EventWaitHandle go = null;
            EventWaitHandle cancel = null;
            IntPtr app = IntPtr.Zero;
            try
            {
                try
                {
                    ready = EventWaitHandle.OpenExisting(readyName);
                    go = EventWaitHandle.OpenExisting(goName);
                    cancel = EventWaitHandle.OpenExisting(cancelName);
                }
                catch (Exception ex)
                {
                    Log("WRN", "BetterClipboard's switch events are gone (" + Describe(ex) + "); not switching.");
                    return NotSwitched;
                }

                // The app by its id AND its start time: an id alone may already belong to another process.
                app = OpenProcess(Synchronize | QueryLimitedInformation, false, appId);
                if (app == IntPtr.Zero || StartTicksOf(app) != appTicks)
                {
                    Log("WRN", "BetterClipboard (process " + N(appId) + ") is not running any more, or that id is another process now; not switching.");
                    return NotSwitched;
                }

                ready.Set();
                Log("INF", "Ready; waiting for BetterClipboard (process " + N(appId) + ") to say go.");
                int signaled;
                using (ProcessWaitHandle appHandle = new ProcessWaitHandle(app))
                {
                    // The order matters: WaitAny answers the lowest index signaled, so a call-off wins over go, and go
                    // over the app's end (the app says go and exits at once).
                    signaled = WaitHandle.WaitAny(new WaitHandle[] { cancel, go, appHandle }, GoWait);
                }

                if (signaled == 0)
                {
                    Log("INF", "BetterClipboard called the switch off.");
                    return NotSwitched;
                }

                if (signaled == 2)
                {
                    Log("WRN", "BetterClipboard (process " + N(appId) + ") ended without saying go; not switching.");
                    return NotSwitched;
                }

                if (signaled != 1)
                {
                    Log("WRN", "BetterClipboard did not say go within " + N(GoWait / 1000) + " s; not switching.");
                    return NotSwitched;
                }

                Log("INF", "Go: waiting for BetterClipboard (process " + N(appId) + ") to exit.");
                Stopwatch clock = Stopwatch.StartNew();
                if (WaitForSingleObject(app, AppExitWait) != 0)
                {
                    Log("WRN", "BetterClipboard (process " + N(appId) + ") did not exit within " + N(AppExitWait / 1000) + " s; not switching.");
                    return NotSwitched;
                }

                Log("INF", "BetterClipboard exited " + N(clock.ElapsedMilliseconds) + " ms after go.");
            }
            finally
            {
                if (app != IntPtr.Zero)
                {
                    CloseHandle(app);
                }

                Dispose(ready);
                Dispose(go);
                Dispose(cancel);
            }

            // Windows registers the waiting version only once no process of the package runs: the crash watcher ends
            // on the app's stop event within a second, a bclip client when its pipe closes.
            Stopwatch packageClock = Stopwatch.StartNew();
            int left = PackageProcesses(family, sessionId, ownId);
            while (left > 0 && packageClock.ElapsedMilliseconds < PackageWait)
            {
                Thread.Sleep(Poll);
                left = PackageProcesses(family, sessionId, ownId);
            }

            if (left > 0)
            {
                Log("WRN", N(left) + " other process(es) of the package still run after " + N(PackageWait / 1000)
                    + " s; starting BetterClipboard anyway (Windows may start the version that is registered now).");
            }
            else
            {
                Log("INF", "No other process of the package runs (" + N(packageClock.ElapsedMilliseconds) + " ms).");

                // Windows takes the package as unused a moment after its last process left the process list, and only an
                // activation after that moment registers the waiting version; one before it starts the old version again (seen
                // live: the update then keeps waiting). Pointless while processes still run, so only here.
                WaitForRegistration(family, ArgumentAfter(arguments, FromSwitch));
            }

            if (LockStays(mutexName, LockGrace))
            {
                Log("INF", "Another BetterClipboard runs already; not starting one.");
                return AnotherInstance;
            }

            if (dryRun == "activate")
            {
                Log("INF", "Dry run: would activate " + aumid + " with: " + arguments);
                return DryRunActivate;
            }

            if (dryRun == "marker")
            {
                WriteMarker(markerPath, arguments);
                Log("INF", "Dry run: wrote the marker file.");
                return DryRunMarker;
            }

            for (int attempt = 1; attempt <= ActivationAttempts; attempt++)
            {
                if (attempt > 1)
                {
                    Thread.Sleep(AttemptPause);
                }

                int outcome = ActivateOnce(aumid, arguments, mutexName, attempt);
                if (outcome != Retry)
                {
                    return outcome;
                }
            }

            return StartThroughShell(aumid, arguments, mutexName, markerPath);
        }

        /// <summary>
        /// Asks Windows to activate BetterClipboard once (<c>IApplicationActivationManager::ActivateApplication</c>, which
        /// registers a waiting version when no process of the package runs) and watches the process it started.
        /// </summary>
        /// <param name="aumid">The app's user model id (<c>&lt;family&gt;!App</c>).</param>
        /// <param name="arguments">The new process's arguments.</param>
        /// <param name="mutexName">The single-instance lock's name.</param>
        /// <param name="attempt">Which attempt this is (for the log).</param>
        /// <returns><see cref="Activated"/>, <see cref="SteppedAside"/>, or <see cref="Retry"/> to try again.</returns>
        private static int ActivateOnce(string aumid, string arguments, string mutexName, int attempt)
        {
            IApplicationActivationManager manager = null;
            uint processId;
            int hr;
            Stopwatch clock = Stopwatch.StartNew();
            try
            {
                manager = (IApplicationActivationManager)new ApplicationActivationManager();
                hr = manager.ActivateApplication(aumid, arguments, ActivationOptions, out processId);
            }
            catch (Exception ex)
            {
                Log("WRN", "Windows did not activate BetterClipboard (attempt " + N(attempt) + "): " + Describe(ex));
                return Retry;
            }
            finally
            {
                if (manager != null)
                {
                    Marshal.ReleaseComObject(manager);
                }
            }

            if (hr < 0)
            {
                Log("WRN", "Windows did not activate BetterClipboard (attempt " + N(attempt) + ", HRESULT 0x"
                    + hr.ToString("X8", CultureInfo.InvariantCulture) + ").");
                return Retry;
            }

            Log("INF", "Windows activated BetterClipboard: process " + N(processId) + " (attempt " + N(attempt) + ", "
                + N(clock.ElapsedMilliseconds) + " ms).");
            return WatchStart(unchecked((int)processId), mutexName, attempt);
        }

        /// <summary>
        /// Watches a started BetterClipboard for up to <see cref="StartWait"/>: it runs once it takes its single-instance
        /// lock; an end with code 0 without the lock means it stepped aside; any other end asks for another attempt; a
        /// process still starting after the wait is left to finish.
        /// </summary>
        /// <param name="processId">The started process's id.</param>
        /// <param name="mutexName">The single-instance lock's name.</param>
        /// <param name="attempt">Which attempt this is (for the log).</param>
        /// <returns><see cref="Activated"/>, <see cref="SteppedAside"/>, or <see cref="Retry"/>.</returns>
        private static int WatchStart(int processId, string mutexName, int attempt)
        {
            IntPtr process = processId > 0 ? OpenProcess(Synchronize | QueryLimitedInformation, false, processId) : IntPtr.Zero;
            try
            {
                Stopwatch clock = Stopwatch.StartNew();
                while (true)
                {
                    if (InstanceRuns(mutexName))
                    {
                        Log("INF", "BetterClipboard runs: it took its single-instance lock " + N(clock.ElapsedMilliseconds)
                            + " ms after the activation.");
                        return Activated;
                    }

                    if (process == IntPtr.Zero || WaitForSingleObject(process, 0) == 0)
                    {
                        // A last look: it may have taken the lock between the two looks above.
                        if (InstanceRuns(mutexName))
                        {
                            Log("INF", "BetterClipboard runs (it took its single-instance lock).");
                            return Activated;
                        }

                        uint exitCode;
                        if (process == IntPtr.Zero || !GetExitCodeProcess(process, out exitCode))
                        {
                            Log("WRN", "The started BetterClipboard (process " + N(processId) + ") ended before it could be watched (attempt " + N(attempt) + ").");
                            return Retry;
                        }

                        if (exitCode == 0)
                        {
                            Log("WRN", "The started BetterClipboard ended with code 0 without taking its lock: it stepped aside (attempt " + N(attempt) + ").");
                            return SteppedAside;
                        }

                        Log("WRN", "The started BetterClipboard ended with code 0x" + exitCode.ToString("X8", CultureInfo.InvariantCulture)
                            + " without taking its lock (attempt " + N(attempt) + ").");
                        return Retry;
                    }

                    if (clock.ElapsedMilliseconds >= StartWait)
                    {
                        Log("WRN", "The started BetterClipboard (process " + N(processId) + ") still had not taken its lock after "
                            + N(StartWait / 1000) + " s; leaving it to finish.");
                        return Activated;
                    }

                    Thread.Sleep(Poll);
                }
            }
            finally
            {
                if (process != IntPtr.Zero)
                {
                    CloseHandle(process);
                }
            }
        }

        /// <summary>
        /// The last way of starting BetterClipboard: File Explorer's <c>shell:AppsFolder</c> start, which registers a waiting
        /// version too but carries no arguments, so they wait in the marker file the new process reads at its start.
        /// </summary>
        /// <param name="aumid">The app's user model id.</param>
        /// <param name="arguments">The new process's arguments (written into the marker).</param>
        /// <param name="mutexName">The single-instance lock's name.</param>
        /// <param name="markerPath">The marker file.</param>
        /// <returns><see cref="StartedThroughShell"/> or <see cref="NotStarted"/>.</returns>
        private static int StartThroughShell(string aumid, string arguments, string mutexName, string markerPath)
        {
            try
            {
                WriteMarker(markerPath, arguments);
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                ProcessStartInfo info = new ProcessStartInfo(explorer, "shell:AppsFolder\\" + aumid);
                info.UseShellExecute = false;
                RemoveOwnVariables(info);
                using (Process.Start(info))
                {
                }

                Log("INF", "Asked File Explorer to start BetterClipboard; its arguments wait in the marker file.");
            }
            catch (Exception ex)
            {
                Log("ERR", "Could not start BetterClipboard through File Explorer: " + Describe(ex));
                DeleteMarker(markerPath);
                return NotStarted;
            }

            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < StartWait)
            {
                if (InstanceRuns(mutexName))
                {
                    Log("INF", "BetterClipboard runs (started through File Explorer after " + N(clock.ElapsedMilliseconds) + " ms).");
                    return StartedThroughShell;
                }

                Thread.Sleep(Poll);
            }

            // A marker left behind would turn the user's next plain start (within its two minutes) into a background start.
            DeleteMarker(markerPath);
            Log("WRN", "BetterClipboard did not start through File Explorer within " + N(StartWait / 1000) + " s; the marker file was removed.");
            return NotStarted;
        }

        /// <summary>
        /// Counts the processes of the package in this session other than the helper: the app's own processes (the crash
        /// watcher, a Command Prompt history reader) and bclip clients, all of which keep Windows from registering the
        /// waiting version.
        /// </summary>
        /// <param name="family">The package family name.</param>
        /// <param name="sessionId">This session's id (other users' processes do not hold this user's registration).</param>
        /// <param name="ownId">The helper's own process id.</param>
        /// <returns>How many run.</returns>
        private static int PackageProcesses(string family, int sessionId, int ownId)
        {
            int count = 0;
            foreach (Process process in Process.GetProcesses())
            {
                try
                {
                    if (process.Id == ownId || process.SessionId != sessionId)
                    {
                        continue;
                    }

                    IntPtr handle = OpenProcess(QueryLimitedInformation, false, process.Id);
                    if (handle == IntPtr.Zero)
                    {
                        continue;
                    }

                    try
                    {
                        string name = FamilyOf(handle);
                        if (name != null && string.Equals(name, family, StringComparison.OrdinalIgnoreCase))
                        {
                            count++;
                        }
                    }
                    finally
                    {
                        CloseHandle(handle);
                    }
                }
                catch (Exception)
                {
                    // A process that ended meanwhile, or one this user may not read: it is not ours to count.
                }
                finally
                {
                    process.Dispose();
                }
            }

            return count;
        }

        /// <summary>
        /// Lets <see cref="RegistrationWait"/> pass before the activation, ending early should Windows register another
        /// version of the package than the one the app ran by itself, and logs how it went. Never throws: whatever happens,
        /// the activation follows.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Why.</b> The activation registers a deferred version (the deployment log shows it asking for
        /// <c>RegisterByPackageFamilyName</c> with immediate priority, then starting the new version), but only once
        /// Windows takes the package as unused, which happens a moment after the last process left the process list the
        /// helper reads (7 to 10 ms in a test desktop on 2026-12-21). The helper used to activate about 7 ms after the
        /// app's exit, inside that moment: two switches of six then started the version still registered, the package was
        /// in use again, and the update kept waiting.
        /// </para>
        /// <para>
        /// <b>Ending early.</b> Windows did not register a deferred version by itself on build 26200 (nothing in 26 s);
        /// should another build do so, the helper activates as soon as it sees it. A family with no registered package at
        /// all (the tests' made-up one, or a package removed meanwhile) has nothing to wait for.
        /// </para>
        /// </remarks>
        /// <param name="family">The package family name.</param>
        /// <param name="fromFullName">The full name of the version the app ran, or <see langword="null"/> when the arguments did not name one.</param>
        private static void WaitForRegistration(string family, string fromFullName)
        {
            if (fromFullName == null)
            {
                Log("WRN", "The arguments name no version the app ran; not waiting for Windows to register the new one.");
                return;
            }

            Stopwatch clock = Stopwatch.StartNew();
            while (true)
            {
                string[] registered = RegisteredFullNames(family);
                if (registered == null)
                {
                    Log("WRN", "Windows could not say which version of the package is registered; activating now.");
                    return;
                }

                if (registered.Length == 0)
                {
                    Log("INF", "No version of the package is registered for this user; nothing to wait for.");
                    return;
                }

                bool oldStays = false;
                foreach (string name in registered)
                {
                    if (string.Equals(name, fromFullName, StringComparison.OrdinalIgnoreCase))
                    {
                        oldStays = true;
                    }
                }

                if (!oldStays)
                {
                    Log("INF", "Windows registered " + string.Join(", ", registered) + " (" + N(clock.ElapsedMilliseconds)
                        + " ms after the package's last process).");
                    return;
                }

                if (clock.ElapsedMilliseconds >= RegistrationWait)
                {
                    Log("INF", "Waited " + N(RegistrationWait / 1000)
                        + " s for Windows to take the package as unused; activating, which registers the waiting version.");
                    return;
                }

                Thread.Sleep(RegistrationPoll);
            }
        }

        /// <summary>The value after a switch in the arguments (tokens separated by single spaces, as the app writes them).</summary>
        /// <param name="arguments">The arguments.</param>
        /// <param name="name">The switch.</param>
        /// <returns>The value, or <see langword="null"/> when the switch is missing or last.</returns>
        private static string ArgumentAfter(string arguments, string name)
        {
            string[] tokens = arguments.Split(' ');
            for (int i = 0; i + 1 < tokens.Length; i++)
            {
                if (tokens[i] == name)
                {
                    return tokens[i + 1];
                }
            }

            return null;
        }

        /// <summary>The full names of the family's packages registered for the current user (the documented appmodel call).</summary>
        /// <param name="family">The package family name.</param>
        /// <returns>The names (empty when none is registered), or <see langword="null"/> when Windows could not answer.</returns>
        private static string[] RegisteredFullNames(string family)
        {
            uint count = 0;
            uint length = 0;
            int result = GetPackagesByPackageFamily(family, ref count, null, ref length, null);
            if (result == 0 && count == 0)
            {
                return new string[0];
            }

            if (result != InsufficientBuffer)
            {
                return null;
            }

            IntPtr[] names = new IntPtr[count];
            char[] buffer = new char[length];

            // Pinned across the call and the reads: Windows writes pointers into the buffer, which must not move before
            // they are read.
            GCHandle pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                result = GetPackagesByPackageFamily(family, ref count, names, ref length, buffer);
                if (result != 0)
                {
                    return null;
                }

                string[] found = new string[count];
                for (int i = 0; i < count; i++)
                {
                    found[i] = Marshal.PtrToStringUni(names[i]);
                }

                return found;
            }
            finally
            {
                pinned.Free();
            }
        }

        /// <summary>A process's package family name.</summary>
        /// <param name="process">A handle with query access (or the pseudo handle of the current process).</param>
        /// <returns>The family name, or <see langword="null"/> for a process without package identity (or one not readable).</returns>
        private static string FamilyOf(IntPtr process)
        {
            int length = 256;
            StringBuilder name = new StringBuilder(length);
            return GetPackageFamilyName(process, ref length, name) == 0 ? name.ToString() : null;
        }

        /// <summary>Describes the job the helper runs in, for the log (whether it would end with the job's last handle).</summary>
        /// <returns>A sentence.</returns>
        private static string DescribeJob()
        {
            bool inJob;
            if (!IsProcessInJob(GetCurrentProcess(), IntPtr.Zero, out inJob))
            {
                return "Its job could not be read.";
            }

            if (!inJob)
            {
                return "It runs in no job.";
            }

            // JOBOBJECT_BASIC_LIMIT_INFORMATION (class 2): two LARGE_INTEGERs, then LimitFlags at byte 16; 64 bytes on
            // 64-bit Windows, 48 on 32-bit.
            byte[] info = new byte[IntPtr.Size == 8 ? 64 : 48];
            int returned;
            if (!QueryInformationJobObject(IntPtr.Zero, 2, info, info.Length, out returned))
            {
                return "It runs in a job whose limits could not be read.";
            }

            int flags = BitConverter.ToInt32(info, 16);
            return "It runs in a job (ends with the job: " + YesNo((flags & KillOnJobClose) != 0)
                + "; may break away: " + YesNo((flags & BreakawayAllowed) != 0) + ").";
        }

        /// <summary>Whether the single-instance lock exists now (another BetterClipboard, or the one just started, holds it).</summary>
        /// <param name="name">The lock's name.</param>
        /// <returns><see langword="true"/> when it exists (also when it exists but this user may not open it).</returns>
        private static bool InstanceRuns(string name)
        {
            try
            {
                Mutex mutex;
                if (Mutex.TryOpenExisting(name, out mutex))
                {
                    mutex.Dispose();
                    return true;
                }

                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
        }

        /// <summary>
        /// Whether the single-instance lock exists and stays for <paramref name="graceMilliseconds"/>: a bclip that looks
        /// whether BetterClipboard runs opens the lock for a moment, which is no BetterClipboard.
        /// </summary>
        /// <param name="name">The lock's name.</param>
        /// <param name="graceMilliseconds">How long it must stay.</param>
        /// <returns><see langword="true"/> when it was there at every look.</returns>
        private static bool LockStays(string name, int graceMilliseconds)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (true)
            {
                if (!InstanceRuns(name))
                {
                    return false;
                }

                if (clock.ElapsedMilliseconds >= graceMilliseconds)
                {
                    return true;
                }

                Thread.Sleep(Poll);
            }
        }

        /// <summary>A process's start time as the app computes it (<c>WatchedProcess.StartTicksOf</c>): UTC ticks.</summary>
        /// <param name="process">A handle with query access.</param>
        /// <returns>The ticks, or 0 when they could not be read.</returns>
        private static long StartTicksOf(IntPtr process)
        {
            long creation;
            long exit;
            long kernel;
            long user;
            if (!GetProcessTimes(process, out creation, out exit, out kernel, out user) || creation <= 0)
            {
                return 0;
            }

            return DateTime.FromFileTimeUtc(creation).Ticks;
        }

        /// <summary>Writes the marker file in <c>StoreUpdateMarker</c>'s format: <c>v1 &lt;utcTicks&gt;</c>, then the arguments.</summary>
        /// <param name="path">The marker file.</param>
        /// <param name="arguments">The arguments.</param>
        /// <exception cref="IOException">The file could not be written.</exception>
        /// <exception cref="UnauthorizedAccessException">The file may not be written.</exception>
        private static void WriteMarker(string path, string arguments)
        {
            string text = "v1 " + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture) + "\n" + arguments + "\n";
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        /// <summary>Deletes the marker file; a failure is logged, never thrown.</summary>
        /// <param name="path">The marker file.</param>
        private static void DeleteMarker(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                Log("WRN", "The marker file could not be removed: " + Describe(ex));
            }
        }

        /// <summary>
        /// Removes the helper's own variables from what a started program inherits (the C# source among them).
        /// </summary>
        /// <param name="info">The start's settings.</param>
        private static void RemoveOwnVariables(ProcessStartInfo info)
        {
            List<string> names = new List<string>();
            foreach (string name in info.EnvironmentVariables.Keys)
            {
                if (name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                {
                    names.Add(name);
                }
            }

            foreach (string name in names)
            {
                info.EnvironmentVariables.Remove(name);
            }
        }

        /// <summary>Reads one of the helper's environment variables.</summary>
        /// <param name="name">Its name without the prefix.</param>
        /// <returns>Its value, or an empty text when it is not set.</returns>
        private static string Read(string name)
        {
            return Environment.GetEnvironmentVariable(Prefix + name) ?? string.Empty;
        }

        /// <summary>
        /// Whether a text is made only of ASCII letters, digits and the given characters, is not empty, and is no longer
        /// than <paramref name="maxLength"/>: nothing in it can split or quote a command line.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="maxLength">The longest it may be.</param>
        /// <param name="extra">The other characters allowed.</param>
        /// <returns><see langword="true"/> when it is.</returns>
        private static bool IsSafe(string text, int maxLength, string extra)
        {
            if (string.IsNullOrEmpty(text) || text.Length > maxLength)
            {
                return false;
            }

            foreach (char ch in text)
            {
                bool letterOrDigit = (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9');
                if (!letterOrDigit && extra.IndexOf(ch) < 0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Whether a text is an app user model id: a package family name, one <c>!</c>, and an application id.</summary>
        /// <param name="text">The text.</param>
        /// <returns><see langword="true"/> when it is.</returns>
        private static bool IsAppUserModelId(string text)
        {
            if (!IsSafe(text, 200, "._-!"))
            {
                return false;
            }

            int bang = text.IndexOf('!');
            return bang > 0 && bang == text.LastIndexOf('!') && bang < text.Length - 1;
        }

        /// <summary>Whether a text is the name of a kernel object of this session (<c>Local\</c> and a safe name).</summary>
        /// <param name="text">The text.</param>
        /// <returns><see langword="true"/> when it is.</returns>
        private static bool IsLocalName(string text)
        {
            const string Local = "Local\\";
            return text.StartsWith(Local, StringComparison.Ordinal) && IsSafe(text.Substring(Local.Length), 200, "._-");
        }

        /// <summary>
        /// Whether a text is a full, normalized path to a file of the given name, at most 259 characters long: the
        /// longest a path may be for every file call of the .NET Framework without long-path support. The app checks the
        /// same before it starts the helper (StoreUpdateSwitchSetup.Validate), and refuses more.
        /// </summary>
        /// <param name="path">The text.</param>
        /// <param name="fileName">The file name it must end with.</param>
        /// <returns><see langword="true"/> when it is.</returns>
        private static bool IsFullPath(string path, string fileName)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 259 || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                return false;
            }

            try
            {
                return Path.IsPathRooted(path)
                    && string.Equals(Path.GetFullPath(path), path, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Appends one line to the log: a local stamp to the millisecond (invariant digits), the level and the text.
        /// Never throws; nothing is written before the log's variable was found valid.
        /// </summary>
        /// <param name="level"><c>INF</c>, <c>WRN</c> or <c>ERR</c>.</param>
        /// <param name="text">One line, in English, content-free.</param>
        private static void Log(string level, string text)
        {
            if (logPath == null)
            {
                return;
            }

            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + level
                    + " " + OneLine(text) + "\r\n";
                File.AppendAllText(logPath, line, new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // The log is a report, never a reason to fail the switch.
            }
        }

        /// <summary>An exception as one line: its type, its HRESULT and its message.</summary>
        /// <param name="ex">The exception.</param>
        /// <returns>The line.</returns>
        private static string Describe(Exception ex)
        {
            return ex.GetType().Name + " 0x" + ex.HResult.ToString("X8", CultureInfo.InvariantCulture) + ": " + OneLine(ex.Message);
        }

        /// <summary>Joins a text's lines with spaces and cuts it at 400 characters, so one log line stays one line.</summary>
        /// <param name="text">The text.</param>
        /// <returns>The line.</returns>
        private static string OneLine(string text)
        {
            if (text == null)
            {
                return string.Empty;
            }

            string line = string.Join(" ", text.Split(new char[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries));
            return line.Length > 400 ? line.Substring(0, 400) : line;
        }

        /// <summary>A number in invariant digits.</summary>
        /// <param name="value">The number.</param>
        /// <returns>Its text.</returns>
        private static string N(long value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>"yes" or "no".</summary>
        /// <param name="value">The value.</param>
        /// <returns>The word.</returns>
        private static string YesNo(bool value)
        {
            return value ? "yes" : "no";
        }

        /// <summary>An exit code's name, for the log's last line.</summary>
        /// <param name="code">The exit code.</param>
        /// <returns>Its name, or "unknown".</returns>
        private static string NameOf(int code)
        {
            switch (code)
            {
                case Activated: return "activated";
                case SteppedAside: return "stepped aside";
                case NotSwitched: return "not switched";
                case AnotherInstance: return "another BetterClipboard runs";
                case StartedThroughShell: return "started through File Explorer";
                case NotStarted: return "not started";
                case Failed: return "failed";
                case InsidePackage: return "inside the package";
                case DryRunActivate: return "dry run (activation)";
                case DryRunMarker: return "dry run (marker)";
                case InvalidSetup: return "invalid setup";
                default: return "unknown";
            }
        }

        /// <summary>Disposes a wait handle that may be <see langword="null"/>.</summary>
        /// <param name="handle">The handle.</param>
        private static void Dispose(WaitHandle handle)
        {
            if (handle != null)
            {
                handle.Dispose();
            }
        }

        /// <summary>A process handle as a <see cref="WaitHandle"/>, for <see cref="WaitHandle.WaitAny(WaitHandle[], int)"/>; it does not own the handle.</summary>
        private sealed class ProcessWaitHandle : WaitHandle
        {
            /// <summary>Wraps the handle (closing it stays the caller's).</summary>
            /// <param name="process">A process handle with <c>SYNCHRONIZE</c> access.</param>
            public ProcessWaitHandle(IntPtr process)
            {
                SafeWaitHandle = new SafeWaitHandle(process, false);
            }
        }

        /// <summary>Windows' application activation manager (<c>IApplicationActivationManager</c>); only its first method is declared.</summary>
        [ComImport]
        [Guid("2e941141-7f97-4756-ba1d-9decde894a3d")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationActivationManager
        {
            /// <summary>Activates a packaged app with arguments; registers a waiting version when no process of the package runs.</summary>
            /// <param name="appUserModelId">The app's user model id.</param>
            /// <param name="arguments">The arguments.</param>
            /// <param name="options">The <c>ACTIVATEOPTIONS</c>.</param>
            /// <param name="processId">The started process's id.</param>
            /// <returns>An HRESULT.</returns>
            [PreserveSig]
            int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
                [MarshalAs(UnmanagedType.LPWStr)] string arguments, int options, out uint processId);
        }

        /// <summary>The activation manager's class (<c>CLSID_ApplicationActivationManager</c>).</summary>
        [ComImport]
        [Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
        private class ApplicationActivationManager
        {
        }

        /// <summary>Opens a process.</summary>
        /// <param name="access">The access asked for.</param>
        /// <param name="inherit">Whether children inherit the handle.</param>
        /// <param name="processId">The process id.</param>
        /// <returns>The handle, or zero.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

        /// <summary>Closes a handle.</summary>
        /// <param name="handle">The handle.</param>
        /// <returns>Whether it was closed.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        /// <summary>The current process's pseudo handle (never closed).</summary>
        /// <returns>The pseudo handle.</returns>
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        /// <summary>A process's times as FILETIMEs.</summary>
        /// <param name="process">The process.</param>
        /// <param name="creation">When it started.</param>
        /// <param name="exit">When it ended.</param>
        /// <param name="kernel">Its kernel time.</param>
        /// <param name="user">Its user time.</param>
        /// <returns>Whether they were read.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);

        /// <summary>A process's exit code (259 while it runs).</summary>
        /// <param name="process">The process.</param>
        /// <param name="exitCode">The exit code.</param>
        /// <returns>Whether it was read.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

        /// <summary>Waits for an object.</summary>
        /// <param name="handle">The object.</param>
        /// <param name="milliseconds">How long.</param>
        /// <returns>0 when it was signaled, 258 on timeout.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        /// <summary>A process's package family name.</summary>
        /// <param name="process">The process.</param>
        /// <param name="length">The buffer's length in characters, then the name's.</param>
        /// <param name="name">The buffer.</param>
        /// <returns>0, 15700 for a process without a package, or another error.</returns>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetPackageFamilyName(IntPtr process, ref int length, StringBuilder name);

        /// <summary>The full names of a package family's packages registered for the current user.</summary>
        /// <param name="family">The family name.</param>
        /// <param name="count">In: the room in <paramref name="names"/>; out: how many packages there are.</param>
        /// <param name="names">Receives a pointer into <paramref name="buffer"/> per package; null to ask for the sizes.</param>
        /// <param name="length">In: the buffer's length in characters; out: the length needed.</param>
        /// <param name="buffer">Receives the names, each ending in NUL; null to ask for the sizes.</param>
        /// <returns>0, <see cref="InsufficientBuffer"/> when asked for the sizes, or another error.</returns>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr[] names, ref uint length, char[] buffer);

        /// <summary>Whether a process is in a job.</summary>
        /// <param name="process">The process.</param>
        /// <param name="job">The job, or zero for any job.</param>
        /// <param name="result">Whether it is.</param>
        /// <returns>Whether it could be read.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool result);

        /// <summary>Reads a job's information (zero: the caller's own job).</summary>
        /// <param name="job">The job.</param>
        /// <param name="infoClass">Which information (2: the basic limits).</param>
        /// <param name="info">The buffer.</param>
        /// <param name="length">The buffer's length.</param>
        /// <param name="returned">How much was written.</param>
        /// <returns>Whether it was read.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool QueryInformationJobObject(IntPtr job, int infoClass, byte[] info, int length, out int returned);
    }
}
