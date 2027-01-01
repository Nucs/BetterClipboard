using System.Globalization;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Updates;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Packaging;
using BetterClipboard.Windows.Store;
using Microsoft.UI.Dispatching;

namespace BetterClipboard.App;

/// <summary>
/// The Microsoft Store edition's deferred update (CLAUDE.md §2.47, §2.82): the package asks Windows not to close a running
/// BetterClipboard for an update (<c>uap17:UpdateWhileInUse</c> "defer", Windows 11 24H2 and later), so the app itself
/// restarts into the version Windows holds, at a moment nobody notices.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> Without the defer, a Store or winget update asks the running copy to close, and ends it as hung about 30 s
/// later when it cannot answer. A copy Modern Standby keeps suspended never can, and each such end was a hang in the Store's
/// report. With the defer, Windows leaves the running copy alone and registers the new version at the package's next start,
/// which for an app that runs all day, on a PC that sleeps instead of restarting, may be days or weeks away. So:
/// </para>
/// <list type="number">
/// <item>From a minute after the start, every ten minutes, the app asks Windows on the thread pool whether a newer version
/// waits for this one to end (<see cref="PackageRegistration.IsPending(string)"/>).</item>
/// <item>Once one waits, it looks every 15 s for a quiet moment (<see cref="StoreUpdateRules"/>): nothing of the app on
/// screen, no command-line request, Windows not reporting the user busy, and a minute without keyboard or mouse. A
/// back-off left by an earlier switch that did not take holds the same version off for hours
/// (<see cref="StoreUpdateBackOff"/>).</item>
/// <item>Then it starts the helper outside the package (<see cref="StoreUpdateSwitch"/>: Windows PowerShell compiling a small
/// C# class), waits until the helper says it is ready, takes a last look (<see cref="StoreUpdateRules.CallOffReason"/>), says
/// go and exits the usual way. The helper waits until every process of the package has ended and two seconds more
/// (Windows takes the package as unused a moment after its last process; an activation before that starts the old
/// version), then activates the app, which registers the new version and starts it in the tray with the switch's
/// arguments.</item>
/// <item>The new process compares its version with the one it was switched from (<see cref="StoreUpdateRestart.OutcomeOf"/>):
/// another version means the update took and the back-off is cleared; the same one means Windows started the old version
/// again, and the next attempt waits. Half a minute after its start it logs the helper's lines again and deletes the
/// helper's log.</item>
/// </list>
/// <para>
/// <b>What the user may notice:</b> for a second or two there is no tray icon, and Win+V falls back to Windows' own panel;
/// the quiet minute puts that second where nobody looks. Nothing opens: the new process starts in the background, and the
/// switch waits while it would ask for a language or about error reports, or step aside for another installed copy.
/// </para>
/// <para>
/// <b>Bounded.</b> One attempt at a time; at most <see cref="StoreUpdateAttemptsPerRun"/> failed attempts per process, and
/// none after a failure that would repeat (<see cref="StoreUpdateSwitch.IsLasting"/>, a check Windows cannot answer): the
/// update then applies at the next start (sign-in, or a start by hand), where Windows registers it before the app runs.
/// Never on an isolated instance (<c>BETTERCLIPBOARD_DATA_DIR</c>), and not on Windows older than 24H2, which ignores the
/// defer and closes the app for an update as before (answered since 0.2.14, CLAUDE.md §2.82).
/// </para>
/// </remarks>
public sealed partial class AppController
{
    /// <summary>
    /// How many switches one process tries before it leaves the update to the next start: a switch that fails three times
    /// in a row will most likely fail again, and every attempt costs a Windows PowerShell start.
    /// </summary>
    private const int StoreUpdateAttemptsPerRun = 3;

    /// <summary>
    /// How long after a start the helper's log is taken: the helper of the switch that started this process writes its last
    /// lines once it sees this process hold the single-instance lock, a moment after the start.
    /// </summary>
    private static readonly TimeSpan StoreUpdateHelperLogDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long the app waits, on the thread pool, for the helper of a switch that did not go to end before it takes its log:
    /// a helper that was called off ends at once, and every wait of its own ends within two minutes.
    /// </summary>
    private static readonly TimeSpan StoreUpdateHelperEndWait = TimeSpan.FromMinutes(2);

    /// <summary>How often a waiting switch says again what it waits for, at most (one line per hour, not one per look).</summary>
    private static readonly TimeSpan StoreUpdateWaitLogInterval = TimeSpan.FromHours(1);

    /// <summary>Asks Windows and looks for the quiet moment; created by <see cref="StartStoreUpdates"/>. UI thread only.</summary>
    private DispatcherQueueTimer? storeUpdateTimer;

    /// <summary>
    /// The running package's full name while the watch runs (the name Windows is asked about, and the version a switch starts
    /// from); <see langword="null"/> when there is no watch.
    /// </summary>
    private string? storeUpdateFullName;

    /// <summary>The running package's family name (the AUMID the helper activates, and the processes it waits for).</summary>
    private string? storeUpdateFamily;

    /// <summary>Windows answered that a newer version waits for this one to end. UI thread only.</summary>
    private bool storeUpdatePending;

    /// <summary>A check or a switch runs (on the pool, or waiting for its helper): the timer's looks skip meanwhile. UI thread only.</summary>
    private bool storeUpdateBusy;

    /// <summary>No more checks or switches in this process's lifetime (see the class remarks). UI thread only.</summary>
    private bool storeUpdateGivenUp;

    /// <summary>Switches that failed in this process (a call-off is no failure). UI thread only.</summary>
    private int storeUpdateFailures;

    /// <summary>
    /// The back-off of an earlier switch that did not take (read from the history at the start, or written by this process
    /// when its own start was such a switch); <see langword="null"/> when none. UI thread only.
    /// </summary>
    private StoreUpdateBackOff? storeUpdateBackOff;

    /// <summary>When the last "waits" line was logged (<see cref="Environment.TickCount64"/>), or <see langword="null"/>. UI thread only.</summary>
    private long? storeUpdateWaitLoggedAt;

    /// <summary>The kind of the last failed check that was logged (a repeat of the same kind is not). UI thread only.</summary>
    private string? storeUpdateCheckFailure;

    /// <summary>The switch under way, between its helper's start and its end or this process's exit; for <see cref="StopStoreUpdates"/>.</summary>
    private StoreUpdateSwitch? storeUpdateSwitch;

    /// <summary>Canceled at the exit: ends the waits of a switch under way and the delayed log import.</summary>
    private CancellationTokenSource? storeUpdateStop;

    /// <summary>
    /// Starts the deferred update's side of the app (see the class remarks), from <see cref="StartUpdates"/> on the Store
    /// edition: records what a switch that started this process left, takes the helper's log a moment later, and starts the
    /// timer where Windows defers updates. Never throws: without it, the update applies at the next start.
    /// </summary>
    private void StartStoreUpdates()
    {
        // An isolated instance (BETTERCLIPBOARD_DATA_DIR) never switches: its data folder is not the regular instance's, and
        // a switch would start the regular one.
        if (paths.InstanceScope is not null)
        {
            return;
        }

        string? fullName = PackageIdentity.FullName;
        string? family = PackageIdentity.FamilyName;
        if (!StoreUpdateRestart.IsValidFullName(fullName) || family is null)
        {
            AppLog.Warn("Store updates: this copy's package names could not be read, so it never restarts into a waiting update; an update applies at the next start.");
            return;
        }

        storeUpdateStop = new CancellationTokenSource();
        _ = RecordStoreUpdateOutcomeAsync(fullName);
        _ = TakeStoreUpdateHelperLogAsync(StoreUpdateHelperLogDelay);

        int build = Environment.OSVersion.Version.Build;
        if (!StoreUpdateRules.Supported(build))
        {
            AppLog.Info($"Store updates: Windows build {build} does not defer an update while BetterClipboard runs (build {StoreUpdateRules.MinimumBuild} and later do); the Store closes and restarts it for an update instead.");
            return;
        }

        storeUpdateFullName = fullName;
        storeUpdateFamily = family;
        storeUpdateTimer = ui.CreateTimer();
        storeUpdateTimer.Interval = StoreUpdateRules.FirstCheck;
        storeUpdateTimer.IsRepeating = true;
        storeUpdateTimer.Tick += StoreUpdateTimer_Tick;
        storeUpdateTimer.Start();
        AppLog.Info($"Store updates: Windows holds an update back while BetterClipboard runs; BetterClipboard asks every {StoreUpdateRules.CheckInterval.TotalMinutes:0} minutes whether one waits, and restarts into it at a quiet moment.");
    }

    /// <summary>
    /// Ends the deferred update's side at the exit (from <see cref="ExitAsync"/>): stops the timer, ends the waits of a switch
    /// under way, and calls that switch off unless it said go (disposing it sets the helper's cancel event; after go it only
    /// closes this process's handles, and the helper, which holds its own, starts the new version once this process ended).
    /// </summary>
    private void StopStoreUpdates()
    {
        storeUpdateTimer?.Stop();
        storeUpdateStop?.Cancel();
        storeUpdateSwitch?.Dispose();
    }

    /// <summary>One look: ask Windows while nothing waits, look for the quiet moment once something does.</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Nothing.</param>
    private void StoreUpdateTimer_Tick(DispatcherQueueTimer sender, object args) => UiCallbacks.Run(() =>
    {
        if (ClosingDown || storeUpdateGivenUp)
        {
            sender.Stop();
            return;
        }

        // A check or a switch in flight answers for itself; looking again meanwhile could start a second helper.
        if (storeUpdateBusy)
        {
            return;
        }

        if (storeUpdatePending)
        {
            ConsiderStoreUpdateSwitch();
        }
        else
        {
            _ = CheckForStoreUpdateAsync();
        }
    });

    /// <summary>
    /// Asks Windows, on the thread pool, whether a newer version waits for this one to end, and looks for the quiet moment
    /// at once when it does. Never throws: a failed check is logged (once per kind) and asked again later, and one Windows
    /// can never answer (no library, no export, an older Windows) ends the watch.
    /// </summary>
    /// <returns>A task completing once the answer is handled.</returns>
    private async Task CheckForStoreUpdateAsync()
    {
        if (storeUpdateFullName is not { } fullName)
        {
            return;
        }

        storeUpdateBusy = true;
        try
        {
            bool pending = await Task.Run(() => PackageRegistration.IsPending(fullName)).ConfigureAwait(true);
            storeUpdateCheckFailure = null;
            if (ClosingDown)
            {
                return;
            }

            if (!pending)
            {
                SetStoreUpdateCadence(StoreUpdateRules.CheckInterval);
                return;
            }

            storeUpdatePending = true;
            storeUpdateWaitLoggedAt = null;
            AppLog.Info($"Store updates: Windows holds a newer version of BetterClipboard until this one ({StoreUpdateRestart.VersionOf(fullName)}) ends; BetterClipboard restarts into it once nothing of it shows and keyboard and mouse have rested for a minute.");
            SetStoreUpdateCadence(StoreUpdateRules.QuietCheck);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or PlatformNotSupportedException or BadImageFormatException)
        {
            // The library or its export is missing, or this Windows has no deferred registrations: every later check would
            // fail the same way.
            GiveUpStoreUpdates($"Windows cannot be asked whether an update waits ({ex.GetType().Name}: {ex.Message})");
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Marshal.GetExceptionForHR turns Windows' failure HRESULT into whatever exception .NET maps it to (COMException,
            // UnauthorizedAccessException, FileNotFoundException, ...), so no list of types is complete: anything but running
            // out of memory is a check that may answer next time.
            string kind = string.Create(CultureInfo.InvariantCulture, $"{ex.GetType().Name} 0x{ex.HResult:X8}");
            if (kind != storeUpdateCheckFailure)
            {
                storeUpdateCheckFailure = kind;
                AppLog.Warn($"Store updates: asking Windows whether an update waits failed ({kind}); asking again in {StoreUpdateRules.CheckInterval.TotalMinutes:0} minutes.");
            }

            SetStoreUpdateCadence(StoreUpdateRules.CheckInterval);
        }
        finally
        {
            storeUpdateBusy = false;
        }

        // Outside the try: a moment that is already quiet switches now rather than 15 s later.
        if (storeUpdatePending && !ClosingDown)
        {
            ConsiderStoreUpdateSwitch();
        }
    }

    /// <summary>
    /// Decides on the UI thread whether to switch now (see <see cref="StoreUpdateRules"/>), and starts the switch when the
    /// moment is quiet and no back-off holds this version off.
    /// </summary>
    private void ConsiderStoreUpdateSwitch()
    {
        if (storeUpdateFullName is not { } fullName || storeUpdateBusy || storeUpdateGivenUp)
        {
            return;
        }

        // An earlier switch from this very version did not take: the next one waits until the back-off ends (asked every
        // ten minutes meanwhile, not every 15 s).
        if (storeUpdateBackOff is { } backOff && backOff.Holds(fullName, DateTime.UtcNow))
        {
            NoteStoreUpdateWait(string.Create(CultureInfo.InvariantCulture, $"an earlier switch from this version did not take; the next attempt waits until {backOff.UntilUtc:yyyy-MM-dd HH:mm} UTC"));
            SetStoreUpdateCadence(StoreUpdateRules.CheckInterval);
            return;
        }

        SetStoreUpdateCadence(StoreUpdateRules.QuietCheck);
        string? reason = StoreUpdateRules.WaitingFor(CaptureStoreUpdateState(wouldStepAside: false));
        if (reason is null)
        {
            _ = SwitchIntoStoreUpdateAsync(fullName);
        }
        else if (reason != StoreUpdateRules.NotNeededReason)
        {
            NoteStoreUpdateWait(reason);
        }
    }

    /// <summary>
    /// The switch itself (see the class remarks): checks once more on the thread pool that the update still waits and that
    /// the new process would start, starts the helper and waits until it is ready, takes the last look, and says go and
    /// exits. Never throws: a switch that cannot happen leaves this process running and its reason in the log.
    /// </summary>
    /// <param name="fullName">The running package's full name (the version the switch starts from).</param>
    /// <returns>A task completing when this process exits, or when the switch was called off or failed.</returns>
    private async Task SwitchIntoStoreUpdateAsync(string fullName)
    {
        if (storeUpdateBusy || ClosingDown || storeUpdateFamily is not { } family || storeUpdateStop is not { } stop)
        {
            return;
        }

        storeUpdateBusy = true;
        StoreUpdateSwitch? attempt = null;
        try
        {
            // 1. On the pool: still waiting (it may have been registered or removed meanwhile), and would the new process start
            // at all? A start by Windows steps aside before the welcome was accepted or while another copy is installed
            // (Program.ContinueStoreEditionInBackground): a switch would leave no BetterClipboard running then.
            bool welcomed = settings?.Current.StoreWelcomeAccepted == true;
            var (pending, othersInstalled) = await Task.Run(
                () => (PackageRegistration.IsPending(fullName),
                    OtherEditionLocator.Find(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), regularInstanceHeldByAnother: false).Count > 0),
                stop.Token).ConfigureAwait(true);
            if (!pending)
            {
                storeUpdatePending = false;
                AppLog.Info("Store updates: the newer version Windows held waits no more (registered or removed meanwhile); asking again later.");
                SetStoreUpdateCadence(StoreUpdateRules.CheckInterval);
                return;
            }

            // 2. The moment again, on the UI thread: time passed on the pool.
            if (StoreUpdateRules.WaitingFor(CaptureStoreUpdateState(wouldStepAside: !welcomed || othersInstalled)) is { } reason)
            {
                NoteStoreUpdateWait(reason);
                return;
            }

            // 3. The helper: started on the pool (it reads its source and starts Windows PowerShell, a blocking moment), then
            // waited for on the pool until it checked this process and waits for go.
            int number = StoreUpdateBackOff.NextAttempt(storeUpdateBackOff, fullName);
            string arguments = StoreUpdateRestart.ArgumentsFor(fullName, number, monitor?.LastHandledSequence ?? 0);
            var setup = StoreUpdateSwitchSetup.For(paths, family, arguments);
            AppLog.Info($"Store update: switching from version {StoreUpdateRestart.VersionOf(fullName)} into the waiting one (attempt {number}); starting the helper.");
            attempt = await Task.Run(() => StoreUpdateSwitch.Start(setup), stop.Token).ConfigureAwait(true);
            storeUpdateSwitch = attempt;
            var started = attempt;
            var readiness = await Task.Run(() => started.WaitUntilReady(StoreUpdateRules.HelperReady, stop.Token), stop.Token).ConfigureAwait(true);
            if (readiness != StoreUpdateReadiness.Ready)
            {
                int? code = attempt.HelperExitCode;
                NoteStoreUpdateFailure(
                    readiness == StoreUpdateReadiness.TimedOut
                        ? $"the helper was not ready within {StoreUpdateRules.HelperReady.TotalSeconds:0} s"
                        : $"the helper ended before it was ready ({(code is { } c ? $"{StoreUpdateSwitch.DescribeExit(c)}, exit code {c}" : "exit code unknown")})",
                    lasting: code is { } ended && StoreUpdateSwitch.IsLasting(ended));
                return;
            }

            // 4. The last look: whatever came up while the helper started calls the switch off (the panel, a key, a window).
            if (StoreUpdateRules.CallOffReason(CaptureStoreUpdateState(wouldStepAside: false)) is { } callOff)
            {
                AppLog.Info($"Store update switch called off: {callOff}. Trying again at the next quiet moment.");
                return;
            }

            if (!attempt.Go())
            {
                NoteStoreUpdateFailure("the helper no longer waited for go", lasting: false);
                return;
            }

            // 5. Go: from here this process only exits. The helper waits until every process of the package has ended and
            // Windows takes the package as unused, then activates the app, which registers the new version and starts it.
            attempt = null;
            AppLog.Info($"Restarting into the waiting Store update: BetterClipboard {Version} exits now; the helper (process {started.HelperProcessId}) starts the new version once every process of the package has ended.");
            await ExitAsync();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The app exits (StopStoreUpdates): the switch was called off there.
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or PlatformNotSupportedException or BadImageFormatException)
        {
            GiveUpStoreUpdates($"Windows cannot be asked whether an update waits ({ex.GetType().Name}: {ex.Message})");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // StoreUpdateSwitch.Start documents ArgumentException, InvalidOperationException, UnauthorizedAccessException,
            // WaitHandleCannotBeOpenedException, IOException and Win32Exception; IsPending adds whatever its HRESULT maps to.
            // Each leaves this process running on its version, which is the safe outcome, so none is worth more than a line.
            // An ArgumentException is a setup the helper would refuse (a data folder whose path it cannot take, an invalid
            // argument Windows reports): the same next time, so it ends this process's attempts.
            NoteStoreUpdateFailure($"{ex.GetType().Name}: {ex.Message}", lasting: ex is ArgumentException);
        }
        finally
        {
            if (attempt is null)
            {
                // Nothing started, or it said go (the exit is under way and keeps the busy mark: no look starts another).
                if (!ClosingDown)
                {
                    storeUpdateBusy = false;
                }
            }
            else
            {
                // Called off, failed or not ready: end it and take its log once it ended; the busy mark stays until then, so
                // no second helper starts beside it.
                _ = EndStoreUpdateAttemptAsync(attempt);
            }
        }
    }

    /// <summary>
    /// Ends a switch that did not go: calls it off, waits on the thread pool for its helper to end, logs how it ended, closes
    /// its handles, takes the helper's log, and lets the next look start another. Never throws.
    /// </summary>
    /// <param name="attempt">The switch.</param>
    /// <returns>A task completing once the helper ended (or the wait ran out) and its log was taken.</returns>
    private async Task EndStoreUpdateAttemptAsync(StoreUpdateSwitch attempt)
    {
        try
        {
            attempt.CallOff();
            int? code = await Task.Run(() =>
            {
                try
                {
                    return attempt.WaitForHelperExit(StoreUpdateHelperEndWait) ? attempt.HelperExitCode : null;
                }
                catch (ObjectDisposedException)
                {
                    // The exit disposed it meanwhile (StopStoreUpdates): its end is the helper's own business now.
                    return null;
                }
            }).ConfigureAwait(true);

            if (code is { } ended)
            {
                AppLog.Info($"Store update helper ended: {StoreUpdateSwitch.DescribeExit(ended)} (exit code {ended}).");
            }
        }
        finally
        {
            attempt.Dispose();
            if (ReferenceEquals(storeUpdateSwitch, attempt))
            {
                storeUpdateSwitch = null;
            }

            if (!ClosingDown)
            {
                storeUpdateBusy = false;
            }
        }

        await TakeStoreUpdateHelperLogAsync(TimeSpan.Zero).ConfigureAwait(true);
    }

    /// <summary>
    /// The facts <see cref="StoreUpdateRules"/> decides on, as of now. UI thread only.
    /// </summary>
    /// <param name="wouldStepAside">
    /// Whether the new process would step aside (the welcome not accepted, another copy installed): found on the thread pool
    /// right before the switch, since it reads the registry; <see langword="false"/> for the looks that only judge the moment.
    /// </param>
    /// <returns>The state.</returns>
    private StoreUpdateState CaptureStoreUpdateState(bool wouldStepAside)
    {
        var current = settings?.Current;
        return new StoreUpdateState
        {
            UpdatePending = storeUpdatePending,
            Exiting = ClosingDown,
            LanguageWouldBeAsked = current is null || LanguageChoice.ShouldAsk(current.LanguageChosen, current.InterfaceLanguage),
            ErrorReportQuestionWouldBeAsked = ErrorReportQuestionWouldBeAsked,
            WouldStepAside = wouldStepAside,
            SetupOpen = setupWindow is not null,
            SettingsOpen = settingsWindow is not null,
            LanguagePickerOpen = languageWindow is not null,
            ErrorReportWindowOpen = errorReportWindow is not null,
            WhatsNewOpen = whatsNewWindow is { IsShown: true },
            PanelOpen = flyout?.IsOpen == true,
            SettingsUnsaved = settings?.HasUnsavedChanges == true,
            CommandLineRequests = commandLine?.ActiveConnections ?? 0,
            SilentRestartUnderWay = silentRestartInProgress,
            UserBusy = UserActivity.UserBusy(),
            SinceInput = UserActivity.SinceLastInput(),
            KeysOrButtonsHeld = UserActivity.AnyModifierOrButtonHeld(),
        };
    }

    /// <summary>
    /// What a switch that started this process left (see <see cref="StoreUpdateRestart.OutcomeOf"/>): for a start by the
    /// switch, whether the update took, logged, with the back-off stored (or cleared); for any other start, the stored
    /// back-off read back. Never throws: a record that cannot be read or written only costs a back-off.
    /// </summary>
    /// <param name="fullName">The running package's full name.</param>
    /// <returns>A task completing once the record is read or written.</returns>
    private async Task RecordStoreUpdateOutcomeAsync(string fullName)
    {
        try
        {
            if (options.IsStoreUpdateStart && options.StoreUpdate is { } start)
            {
                var outcome = StoreUpdateRestart.OutcomeOf(start, fullName, DateTime.UtcNow);
                if (outcome.Took)
                {
                    AppLog.Info(outcome.Describe());
                }
                else
                {
                    AppLog.Warn(outcome.Describe());
                }

                storeUpdateBackOff = outcome.BackOff;

                // Empty clears the record: the update took, so nothing is held off any more.
                await History.SetStateValueAsync(StoreUpdateBackOff.StateName, outcome.BackOff?.Format() ?? string.Empty).ConfigureAwait(true);
                return;
            }

            storeUpdateBackOff = StoreUpdateBackOff.Parse(await History.GetStateValueAsync(StoreUpdateBackOff.StateName).ConfigureAwait(true));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Store updates: the record of earlier switches could not be read or written ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>
    /// Takes the helper's log (<see cref="StoreUpdateFiles.TakeHelperLog"/>) and logs its lines again, each with the helper's
    /// own time and level, so one log tells the whole switch. Never throws.
    /// </summary>
    /// <param name="delay">How long to wait first (after a start, the helper that started this process may still write).</param>
    /// <returns>A task completing once the lines are logged.</returns>
    private async Task TakeStoreUpdateHelperLogAsync(TimeSpan delay)
    {
        try
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, storeUpdateStop?.Token ?? CancellationToken.None).ConfigureAwait(false);
            }

            string path = Path.Combine(paths.LogDirectory, StoreUpdateSwitch.LogFileName);
            var lines = await Task.Run(() => StoreUpdateFiles.TakeHelperLog(path)).ConfigureAwait(false);
            foreach (var line in lines)
            {
                string text = line.Stamp is { } stamp ? $"Store update helper ({stamp}): {line.Text}" : $"Store update helper: {line.Text}";
                switch (line.Level)
                {
                    case StoreUpdateLogLevel.Error:
                        AppLog.Error(text);
                        break;
                    case StoreUpdateLogLevel.Warning:
                        AppLog.Warn(text);
                        break;
                    default:
                        AppLog.Info(text);
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The app exits before the delay ended: the log stays for the next start.
        }
    }

    /// <summary>
    /// A switch failed: counted, and after <see cref="StoreUpdateAttemptsPerRun"/> failures, or one that would repeat, no
    /// more attempts in this process (the update then applies at the next start). Otherwise the next look comes after the
    /// check interval, so a failing helper is not started every 15 s. UI thread only.
    /// </summary>
    /// <param name="what">What failed, in English for the log.</param>
    /// <param name="lasting">Whether every later attempt of this process would fail the same way.</param>
    private void NoteStoreUpdateFailure(string what, bool lasting)
    {
        storeUpdateFailures++;
        if (lasting || storeUpdateFailures >= StoreUpdateAttemptsPerRun)
        {
            GiveUpStoreUpdates($"the switch failed: {what}");
            return;
        }

        AppLog.Warn($"Store update switch failed: {what}. Trying again later ({storeUpdateFailures} of {StoreUpdateAttemptsPerRun} attempts).");
        SetStoreUpdateCadence(StoreUpdateRules.CheckInterval);
    }

    /// <summary>Ends the watch for this process's lifetime, with its reason in the log. UI thread only.</summary>
    /// <param name="why">Why, in English for the log.</param>
    private void GiveUpStoreUpdates(string why)
    {
        storeUpdateGivenUp = true;
        storeUpdateTimer?.Stop();
        AppLog.Warn($"Store updates: {why}. No more attempts until BetterClipboard starts again; a waiting update applies at that start.");
    }

    /// <summary>Logs what a wanted switch waits for: the first time, then at most once an hour. UI thread only.</summary>
    /// <param name="reason">The reason, in English for the log.</param>
    private void NoteStoreUpdateWait(string reason)
    {
        long now = Environment.TickCount64;
        if (storeUpdateWaitLoggedAt is { } last && now - last < (long)StoreUpdateWaitLogInterval.TotalMilliseconds)
        {
            return;
        }

        storeUpdateWaitLoggedAt = now;
        AppLog.Info($"Store update waits: {reason}.");
    }

    /// <summary>Sets how often the timer looks, restarting it only when the interval changes. UI thread only.</summary>
    /// <param name="interval">The interval.</param>
    private void SetStoreUpdateCadence(TimeSpan interval)
    {
        if (storeUpdateTimer is not { } timer || storeUpdateGivenUp || ClosingDown || timer.Interval == interval)
        {
            return;
        }

        // Stopped and started again: the new interval then counts from now, whatever the timer had counted so far.
        timer.Stop();
        timer.Interval = interval;
        timer.Start();
    }
}
