using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Security;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Startup;
using BetterClipboard.Core.Storage;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Integrations;
using BetterClipboard.Windows.Security;
using BetterClipboard.Windows.Shell;
using Microsoft.UI.Dispatching;

namespace BetterClipboard.App;

/// <summary>
/// A start whose files are not ready (CLAUDE.md §2.88, §2.89): it waits for a settings file or a history another program holds,
/// repairs a damaged history, and only then goes on, instead of running on the defaults or ending without a word.
/// </summary>
/// <remarks>
/// <para>
/// <b>The order.</b> The settings first (up to <see cref="HeldFile.StartWait"/>, then the defaults, as the owner chose), since
/// everything else reads them. Then the history, without an end: there is nothing to run without it, and a new one started
/// beside a history that is only held would hide the user's. A start that meets neither runs as it always did, at once and
/// on this thread.
/// </para>
/// <para>
/// <b>On the defaults</b> nothing happens that the user's own settings could forbid and nobody could take back: no limit
/// deletes (<see cref="RulesOf"/>), nothing is imported from Windows or another app, and GitHub is not asked.
/// Capture stays paused until the actual privacy preferences are available.
/// </para>
/// <para>
/// <b>The window thread stays free.</b> Every wait is awaited and every opening and repair during it runs on the pool:
/// <c>--exit</c>, a second launch and Windows' own close request are answered meanwhile, and the crash watcher never takes
/// the wait for a freeze.
/// </para>
/// <para>
/// <b>What the user sees.</b> Nothing for <see cref="StartWaitRules.Quiet"/>. Then the tray icon, whose tooltip says what
/// BetterClipboard waits for and whose menu has <em>Exit</em>. A start by hand also gets a notification, because its user is
/// looking for a window; a start with Windows only when the wait is long or the history is being repaired.
/// </para>
/// </remarks>
public sealed partial class AppController
{
    /// <summary>How long a start with Windows waits before a notification says so: long enough that a sign-in's usual rush is over.</summary>
    private static readonly TimeSpan BackgroundWaitTold = TimeSpan.FromMinutes(1);

    /// <summary>How often the app looks whether settings it could not read at its start can be read now.</summary>
    private static readonly TimeSpan UnreadSettingsInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The shortest time between two notifications that a copy could not be kept: the reason lasts for many copies, and the
    /// first notification says all of it.
    /// </summary>
    private static readonly TimeSpan TroubleInterval = TimeSpan.FromMinutes(30);

    /// <summary>How long an exit waits for a repair to stop and to remove its half-built file; the exit's own deadline is far beyond it.</summary>
    private static readonly TimeSpan RepairStopTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long an exit keeps trying to save settings another program has open: a scanner lets go within a moment, and the
    /// person who chose <em>Exit</em>, or an installer, waits for this process to be gone.
    /// </summary>
    private static readonly TimeSpan LastSaveTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// What the start waits for; <see langword="null"/> before and after. While it is set, neither settings nor history exist,
    /// and everything that would open a window says so instead (<see cref="TellStartWait"/>). Written on the UI thread, read
    /// by the tray thread's menu.
    /// </summary>
    private volatile StartWait? startWait;

    /// <summary>The waits the user was already told about in a notification: each once. UI thread only.</summary>
    private readonly HashSet<StartWaitKind> startWaitsTold = [];

    /// <summary>Stops a repair at an exit.</summary>
    private readonly CancellationTokenSource startWaitCancel = new();

    /// <summary>The opening or repair of the history that runs on the pool during a wait; an exit waits for it. UI thread only.</summary>
    private Task? startWaitWork;

    /// <summary>Looks for settings that could not be read at the start (<see cref="FollowUnreadSettings"/>). UI thread only.</summary>
    private DispatcherQueueTimer? unreadSettingsTimer;

    /// <summary>When the user was last told that a copy could not be kept (<see cref="Environment.TickCount64"/>). UI thread only.</summary>
    private long? troubleToldAt;

    /// <summary>When the user was last told that settings could not be saved (<see cref="Environment.TickCount64"/>). UI thread only.</summary>
    private long? settingsTroubleToldAt;

    /// <summary>Whether the other apps' tabs were started (<see cref="StartIntegrations"/>), which happens once. UI thread only.</summary>
    private bool integrationsStarted;

    /// <summary>
    /// Called on the UI thread when a start failed for good after it had begun to wait, with the reason; <see cref="App"/> then
    /// ends the process exactly as for a failure that <see cref="Start"/> throws.
    /// </summary>
    public Action<Exception>? StartFailed { get; init; }

    /// <summary>
    /// Waits until <c>settings.json</c> can be read, for at most <see cref="HeldFile.StartWait"/>, and then goes on with the
    /// start; after that time it goes on without them (<see cref="SettingsStore.HasUnreadFile"/>).
    /// </summary>
    /// <returns>A task completing once the start went on, failed or was called off by an exit; never throws.</returns>
    private async Task StartOnceSettingsReadableAsync()
    {
        try
        {
            AppLog.Warn($"Another program keeps settings.json from being read; the start waits for it, for up to {HeldFile.StartWait.TotalSeconds:0} s.");

            // The chosen language is in the file that cannot be read: its copy words the wait. The settings themselves decide
            // once they are loaded (LoadSettings).
            UiText.Language = InterfaceLanguageCopy.Read(paths.InterfaceLanguagePath) ?? UiText.SystemSelection;
            var waited = Stopwatch.StartNew();
            while (SettingsStore.IsHeld(paths.SettingsPath) && waited.Elapsed < HeldFile.StartWait)
            {
                ShowStartWait(new StartWait(StartWaitKind.Settings), waited.Elapsed);
                await Task.Delay(HeldFile.PollInterval);
                if (ClosingDown)
                {
                    return;
                }
            }

            AppLog.Info(SettingsStore.IsHeld(paths.SettingsPath)
                ? $"settings.json is still held after {waited.Elapsed.TotalSeconds:0} s; starting without it."
                : $"settings.json can be read after {waited.Elapsed.TotalSeconds:0.#} s; starting.");
            startWait = null;
            SettleAndStart();
        }
        catch (Exception ex)
        {
            FailStart(ex);
        }
    }

    /// <summary>
    /// Opens the history and runs the start itself. In the usual case right here; a history that is held or damaged is waited
    /// for or repaired first (<see cref="StartOnceHistoryOpensAsync"/>), and this returns at once.
    /// </summary>
    /// <param name="historyExisted">For the start (<see cref="StartCore"/>).</param>
    /// <param name="preopened">The history when the Microsoft Store edition's setup opened it already, else <see langword="null"/>.</param>
    /// <exception cref="Exception">The history cannot be opened, and waiting does not help; or the start itself failed.</exception>
    private void OpenHistoryThenStart(bool historyExisted, MachineBoundHistoryResult? preopened)
    {
        // First, for the words of a wait: the interface language is one of them.
        settings ??= LoadSettings();
        if (preopened is null)
        {
            try
            {
                preopened = OpenMachineBoundHistory();
            }
            catch (Exception ex) when (StartWaitRules.For(ex) is not null)
            {
                _ = StartOnceHistoryOpensAsync(historyExisted, ex);
                return;
            }
        }

        StartCore(historyExisted, preopened);
    }

    /// <summary>
    /// Tries to open the history until it works, repairing it when it is damaged, and then runs the start itself. Without an
    /// end (see the class remarks); an exit calls it off.
    /// </summary>
    /// <param name="historyExisted">For the start (<see cref="StartCore"/>).</param>
    /// <param name="failure">Why the first attempt failed.</param>
    /// <returns>A task completing once the start went on, failed or was called off by an exit; never throws.</returns>
    private async Task StartOnceHistoryOpensAsync(bool historyExisted, Exception failure)
    {
        try
        {
            var waited = Stopwatch.StartNew();
            string? logged = null;
            while (!ClosingDown)
            {
                // A failure waiting cannot end is a failed start, also when it only shows after a wait.
                var wait = StartWaitRules.For(failure) ?? throw new InvalidOperationException("The history could not be opened.", failure);
                string line = $"{wait.Kind}: {failure.Message}";
                if (line != logged)
                {
                    // Each reason once: the same one every second would bury the rest of the log.
                    AppLog.Warn($"The history cannot be opened yet ({line}); the start goes on once it can.");
                    logged = line;
                }

                try
                {
                    MachineBoundHistoryResult opened;
                    if (failure is HistoryDamagedException damaged)
                    {
                        ShowStartWait(wait, waited.Elapsed);
                        opened = await RunStartWork(() => RepairMachineBoundHistory(damaged, ReportRepairProgress(waited)));
                    }
                    else
                    {
                        ShowStartWait(wait, waited.Elapsed);
                        await Task.Delay(StartWaitRules.RetryAfter(wait.Kind, waited.Elapsed));
                        if (ClosingDown)
                        {
                            return;
                        }

                        opened = await RunStartWork(OpenMachineBoundHistory);
                    }

                    if (ClosingDown)
                    {
                        return;
                    }

                    AppLog.Info($"The history opened after {waited.Elapsed.TotalSeconds:0.#} s; starting.");
                    startWait = null;
                    StartCore(historyExisted, opened);
                    return;
                }
                catch (Exception ex) when (startWait is not null && StartWaitRules.For(ex) is not null)
                {
                    // Only while the wait goes on: once the start itself runs, its failures are its own.
                    failure = ex;
                }
            }
        }
        catch (Exception ex)
        {
            FailStart(ex);
        }
    }

    /// <summary>Runs an opening or a repair of the history on the pool and remembers it for an exit (<see cref="StopStartWaitAsync"/>).</summary>
    /// <param name="work">The work.</param>
    /// <returns>The opened history; the work's failure comes out of the await.</returns>
    private async Task<MachineBoundHistoryResult> RunStartWork(Func<MachineBoundHistoryResult> work)
    {
        var running = Task.Run(work);
        startWaitWork = running;
        return await running;
    }

    /// <summary>
    /// Receives a repair's progress on the pool and brings it to the tray icon, at most a hundred times: the icon's text shows
    /// whole per cent.
    /// </summary>
    /// <param name="waited">How long the start waits by now, which decides whether anything shows yet.</param>
    /// <returns>What the repair reports to.</returns>
    private RepairProgress ReportRepairProgress(Stopwatch waited)
    {
        int shown = -1;
        return new RepairProgress(value =>
        {
            int percent = (int)(value * 100);
            if (percent != shown)
            {
                shown = percent;
                ui.TryEnqueueGuarded(() =>
                {
                    // Not over the start that went on meanwhile.
                    if (startWait is { Kind: StartWaitKind.Repair } && !ClosingDown)
                    {
                        ShowStartWait(new StartWait(StartWaitKind.Repair, value), waited.Elapsed);
                    }
                });
            }
        });
    }

    /// <summary>
    /// Hands a repair's progress to a callback on the thread that reports it: the framework's own <see cref="Progress{T}"/>
    /// posts to the window thread, where a callback that throws ends the process without a trace (CLAUDE.md §2.84).
    /// </summary>
    /// <param name="report">Takes each value, from 0 to 1.</param>
    private sealed class RepairProgress(Action<double> report) : IProgress<double>
    {
        /// <inheritdoc />
        public void Report(double value) => report(value);
    }

    /// <summary>
    /// Opens this machine's encrypted history: binds to MachineGuid + user SID, unseals the key with DPAPI,
    /// adopts a legacy plaintext database, and sets a store aside that no longer decrypts. Any thread.
    /// </summary>
    /// <returns>The opened history.</returns>
    /// <exception cref="Exception">Any failure <see cref="MachineBoundHistory.Open"/> documents.</exception>
    private MachineBoundHistoryResult OpenMachineBoundHistory() =>
        WithBinding(binding => MachineBoundHistory.Open(paths, new DpapiKeyProtector(), binding, DateTimeOffset.Now));

    /// <summary>Repairs this machine's damaged history and opens it (<see cref="MachineBoundHistory.RepairAndOpen"/>). On the pool only.</summary>
    /// <param name="damaged">What the opening threw.</param>
    /// <param name="progress">Receives how much is done.</param>
    /// <returns>The opened history, with what the repair saved.</returns>
    /// <exception cref="Exception">Any failure <see cref="MachineBoundHistory.RepairAndOpen"/> documents.</exception>
    private MachineBoundHistoryResult RepairMachineBoundHistory(HistoryDamagedException damaged, IProgress<double> progress) =>
        WithBinding(binding => MachineBoundHistory.RepairAndOpen(damaged, paths, new DpapiKeyProtector(), binding, DateTimeOffset.Now, progress, startWaitCancel.Token));

    /// <summary>Runs an opening with the machine's binding, and wipes the binding from memory afterwards.</summary>
    /// <param name="open">The opening.</param>
    /// <returns>Its result.</returns>
    /// <exception cref="Exception">Whatever reading the machine's identity or <paramref name="open"/> throws.</exception>
    private static MachineBoundHistoryResult WithBinding(Func<byte[], MachineBoundHistoryResult> open)
    {
        var identity = MachineIdentity.Current();
        byte[] binding = MachineBinding.Derive(identity.MachineGuid, identity.UserSid);
        try
        {
            return open(binding);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(binding);
        }
    }

    /// <summary>
    /// Notes what the start waits for and, once the wait is no longer a short one, shows it: the tray icon with its tooltip,
    /// and one notification for each kind of wait (see the class remarks). UI thread.
    /// </summary>
    /// <param name="wait">What the start waits for now.</param>
    /// <param name="waited">For how long already.</param>
    private void ShowStartWait(StartWait wait, TimeSpan waited)
    {
        startWait = wait;
        if (waited < StartWaitRules.Quiet)
        {
            return;
        }

        EnsureTray(HistorySafetyText.WaitTooltip(wait));
        bool tell = !options.Background || waited >= BackgroundWaitTold || wait.Kind is StartWaitKind.Repair or StartWaitKind.Room;
        if (tell && !startWaitsTold.Contains(wait.Kind))
        {
            TellStartWait();
        }
    }

    /// <summary>
    /// Says in a notification what the start waits for (UI thread): when the wait begins to last, and whenever the user asks
    /// for a window meanwhile, so that "nothing happens" never looks like a broken app.
    /// </summary>
    private void TellStartWait()
    {
        if (startWait is not { } wait || ClosingDown)
        {
            return;
        }

        startWaitsTold.Add(wait.Kind);
        var (title, text) = HistorySafetyText.WaitNotification(wait);
        EnsureTray(HistorySafetyText.WaitTooltip(wait)).ShowNotification(title, text);
    }

    /// <summary>
    /// The tray icon, made and wired on first use: by a start that waits, or by the start itself, which keeps the same icon.
    /// UI thread.
    /// </summary>
    /// <param name="tooltip">Its text from now on.</param>
    /// <returns>The icon, visible.</returns>
    /// <exception cref="System.ComponentModel.Win32Exception">The icon's window could not be created.</exception>
    private TrayIcon EnsureTray(string tooltip)
    {
        if (tray is { } existing)
        {
            existing.SetTooltip(tooltip);
            return existing;
        }

        // A silent restart's icon was added hidden by the bridge, and the old process revealed it as it removed its own, so
        // the icon never vanished or doubled: keep it, and wire it. Reveal brings it in line with that, and shows it when the
        // old process could not (then the icon was missing for the moment in between).
        var icon = RestartBridge?.TakeTray() ?? new TrayIcon(IconPath, tooltip);
        tray = icon;
        icon.SetTooltip(tooltip);
        icon.Reveal();
        icon.Invoked += (_, _) => ui.TryEnqueueGuarded(() => ShowFlyout(ForegroundContext.CursorOnly()));
        icon.NotificationClicked += (_, tag) => ui.TryEnqueueGuarded(() => OnNotificationClicked(tag));
        icon.MenuProvider = BuildTrayMenu;

        // Windows' request to close the app (a package update or removal, an installer through the Restart Manager) reaches
        // the icon's hidden window: the app exits at once instead of being ended 30 s later (AppController.CloseRequest.cs).
        WatchCloseRequests(icon);
        return icon;
    }

    /// <summary>The tray menu while the start waits: what for, and the way out. Tray thread.</summary>
    /// <param name="wait">What the start waits for.</param>
    /// <returns>The items.</returns>
    private IReadOnlyList<TrayMenuItem> BuildStartWaitMenu(StartWait wait) =>
    [
        new TrayMenuItem(HistorySafetyText.WaitTooltip(wait), null, IsEnabled: false),
        TrayMenuItem.Separator,
        new TrayMenuItem(UiText.Translate("Exit"), () => ui.TryEnqueueGuarded(() => _ = ExitAsync())),
    ];

    /// <summary>Ends a start that failed after it had begun to wait (<see cref="StartFailed"/>), unless the app is closing anyway.</summary>
    /// <param name="failure">Why.</param>
    private void FailStart(Exception failure)
    {
        startWait = null;
        if (ClosingDown)
        {
            AppLog.Info($"The start was called off by an exit ({failure.GetType().Name}).");
            return;
        }

        // Its icon would stay in the notification area after the process, until the mouse passes over it.
        tray?.Dispose();
        tray = null;
        StartFailed?.Invoke(failure);
    }

    /// <summary>
    /// Stops a repair that runs while the app exits, and gives it a moment to remove its half-built file. Changes made while
    /// the user's settings could not be read are saved if the file is free by now. Never throws.
    /// </summary>
    /// <returns>A task completing once nothing of the wait runs any more, or after <see cref="RepairStopTimeout"/>.</returns>
    private async Task StopStartWaitAsync()
    {
        // startWait stays as it is: the tray icon's menu, open or opened now, must go on without settings and history.
        unreadSettingsTimer?.Stop();
        settings?.TryAdoptUnreadFile();
        await startWaitCancel.CancelAsync();
        if (startWaitWork is { IsCompleted: false } running)
        {
            await Task.WhenAny(running, Task.Delay(RepairStopTimeout));
        }
    }

    /// <summary>
    /// The last attempt to bring changed settings to the drive, at the end of an exit, for at most
    /// <see cref="LastSaveTimeout"/>: what is not saved then is lost, and the log says so. Nothing when everything is saved.
    /// </summary>
    /// <returns>A task completing once nothing is owed any more, or the time is up. Never throws.</returns>
    private async Task SaveSettingsAtExitAsync()
    {
        settingsSaveRetry?.Dispose();
        if (settings is not { HasUnsavedChanges: true } store)
        {
            return;
        }

        var waited = Stopwatch.StartNew();
        while (true)
        {
            // Changes made while the user's file could not be read go onto that file, never over it.
            store.TryAdoptUnreadFile();
            store.TrySave();
            if (!store.HasUnsavedChanges || waited.Elapsed >= LastSaveTimeout)
            {
                break;
            }

            await Task.Delay(HeldFile.PollInterval);
        }

        if (store.HasUnsavedChanges)
        {
            AppLog.Warn($"The settings could not be saved at the exit either ({store.SaveFailure?.GetType().Name ?? "their file is still held"}): what was changed since the last save is lost, the file is as it was.");
        }
    }

    /// <summary>
    /// Tells the user that changed settings could not be saved for minutes (UI thread; <see cref="SettingsSaveRetry"/>): at
    /// most once per <see cref="TroubleInterval"/>, because the panel saves things of its own (the tab last shown), so on a
    /// full drive one attempt after the other would fail and say so.
    /// </summary>
    /// <param name="failure">Why they could not be saved.</param>
    private void TellSettingsNotSaved(Exception failure)
    {
        long now = Environment.TickCount64;
        if (settingsTroubleToldAt is { } last && now - last < TroubleInterval.TotalMilliseconds)
        {
            return;
        }

        settingsTroubleToldAt = now;
        Tell(HistorySafetyText.SettingsNotSaved(failure));
    }

    /// <summary>
    /// Tells the user what the start found out about their history and settings, once everything runs: a history that was
    /// repaired or set aside, settings that could not be read. UI thread, after the tray icon exists.
    /// </summary>
    /// <param name="opened">The history as it was opened.</param>
    private void TellWhatTheStartFound(MachineBoundHistoryResult opened)
    {
        if (opened.Repair is { } repair)
        {
            ShowHistoryRepaired(repair);
        }
        else if (opened.QuarantinedDirectory is not null)
        {
            Tell(HistorySafetyText.SetAside());
        }

        FollowUnreadSettings();
    }

    /// <summary>
    /// After a start on the default settings, because the user's could not be read: says so, and looks for the file until the
    /// user's settings can be taken over (<see cref="SettingsStore.TryAdoptUnreadFile"/>), which then apply like any change.
    /// </summary>
    private void FollowUnreadSettings()
    {
        if (settings is not { HasUnreadFile: true })
        {
            return;
        }

        Tell(HistorySafetyText.DefaultSettingsInUse());
        unreadSettingsTimer = ui.CreateTimer();
        unreadSettingsTimer.Interval = UnreadSettingsInterval;
        unreadSettingsTimer.IsRepeating = true;
        unreadSettingsTimer.Tick += UnreadSettingsTimer_Tick;
        unreadSettingsTimer.Start();
    }

    /// <summary>
    /// One look for the settings file (<see cref="FollowUnreadSettings"/>). The last one is the one that finds the user's
    /// settings in effect, whether this look took them over or a change of the user's did (<see cref="SettingsStore.Update"/>).
    /// </summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Nothing.</param>
    private void UnreadSettingsTimer_Tick(DispatcherQueueTimer sender, object args) => UiCallbacks.Run(() =>
    {
        if (ClosingDown || settings is not { } store)
        {
            sender.Stop();
            return;
        }

        // Nothing when a change of the user's took them over already.
        store.TryAdoptUnreadFile();
        if (store.HasUnreadFile)
        {
            return;
        }

        sender.Stop();

        // Everything else followed the settings as they came back; the language is read once, at a start. The defaults spoke
        // the user's, from its copy (InterfaceLanguageCopy): only without one, or with an older one, does a restart at a quiet
        // moment have to bring it.
        if (UiText.Resolve(store.Current.InterfaceLanguage, CultureInfo.CurrentUICulture.Name).Tag != UiText.Current.Tag)
        {
            AppLog.Info("The user's settings name another interface language: BetterClipboard restarts at a quiet moment.");
            RestartWhenQuiet();
        }
    });

    /// <summary>
    /// The capture rules of a settings snapshot. While the user's own settings could not be read, the defaults come without
    /// their limits: those would delete what the user's keep.
    /// </summary>
    /// <param name="snapshot">The settings in effect.</param>
    /// <returns>The rules.</returns>
    private CaptureRules RulesOf(AppSettings snapshot) => CaptureRules.FromSettings(snapshot, withLimits: settings is not { HasUnreadFile: true });

    /// <summary>
    /// Starts everything that reads or watches another app, each by its switch in the settings: ShareX, Windows' screenshots,
    /// Notepad++, Everything, Win+R, the shells and the agents' prompts. Once in a run: at the start, or as soon as the user's
    /// settings are known when they could not be read then. UI thread.
    /// </summary>
    private void StartIntegrations()
    {
        integrationsStarted = true;
        var current = Settings.Current;

        // Located on a pool thread (registry + a few small files); the tab appears once it is found.
        shareX = new ShareXIntegration(History, () => Settings.Current.MaxItemSizeMB * 1024L * 1024L)
        {
            CatchUpLimit = () => Settings.Current.MaxShareXCatchUp,
        };
        shareX.StatusChanged += (_, _) => ui.TryEnqueueGuarded(() => ShareXStatusChanged?.Invoke(this, EventArgs.Empty));
        _ = StartShareXAsync(shareX, current.ImportShareXScreenshots);

        // Windows' own screenshots (the Snipping tab): the Screenshots folder is looked up on the pool, then watched
        // (AppController.Snipping.cs).
        StartSnipping();

        // Notepad++ (its tab): the unsaved tabs from its own files, read once they rest; the files it opens, asked from a
        // running Notepad++ (AppController.NotepadPlusPlus.cs).
        StartNotepadPlusPlus();

        // Everything is only talked to while its tab is wanted; the first lookup (window, registry) runs on the pool.
        if (current.ShowEverythingTab)
        {
            SetEverything(enabled: true);
        }

        // The first look (and, on first activation, the import of Windows' 26) runs on the pool; the watch starts first.
        runHistory = new RunHistoryIntegration(History);
        runHistory.StatusChanged += (_, _) => ui.TryEnqueueGuarded(() => RunHistoryStatusChanged?.Invoke(this, EventArgs.Empty));
        _ = StartRunHistoryAsync(runHistory, current.RecordRunHistory);

        // The shell tabs (Pwsh, Cmd): PowerShell's file is only read when its tab loads; cmd windows are read on a
        // timer while that tab is on, through helper processes (AppController.Shells.cs).
        StartShellHistories();

        // The prompt tabs (Claude, Codex): each agent's files are imported once, then followed byte by byte on a
        // background-mode thread per agent (AppController.Prompts.cs).
        StartPromptArchives();
    }

    /// <summary>Tells the user that their history was repaired and what was saved (UI thread).</summary>
    /// <param name="result">The repair's result.</param>
    private void ShowHistoryRepaired(HistoryRepairResult result) => Tell(HistorySafetyText.Repaired(result));

    /// <summary>
    /// Reacts to something the history could not do (UI thread): tells the user, once in a while for copies that are not kept,
    /// and restarts BetterClipboard at a quiet moment when nothing of the history can be read any more, since only a start can
    /// set it aside and begin a new one.
    /// </summary>
    /// <param name="trouble">What went wrong.</param>
    private void OnHistoryTrouble(HistoryTrouble trouble)
    {
        if (ClosingDown)
        {
            return;
        }

        if (trouble.Unreadable)
        {
            AppLog.Warn("Nothing of the history can be read any more: BetterClipboard restarts at a quiet moment, sets it aside and begins a new one.");
            RestartWhenQuiet();
            return;
        }

        if (trouble.CopyLost)
        {
            long now = Environment.TickCount64;
            if (troubleToldAt is { } last && now - last < TroubleInterval.TotalMilliseconds)
            {
                return;
            }

            troubleToldAt = now;
        }

        Tell(HistorySafetyText.Trouble(trouble));
    }

    /// <summary>Shows a notification a click does nothing for (UI thread); nothing without a tray icon or while the app exits.</summary>
    /// <param name="message">Its title and text.</param>
    private void Tell((string Title, string Text) message)
    {
        if (!ClosingDown)
        {
            tray?.ShowNotification(message.Title, message.Text);
        }
    }
}
