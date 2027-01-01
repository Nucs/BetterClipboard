using BetterClipboard.Core.Localization;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using BetterClipboard.App.Views;
using BetterClipboard.Core;
using BetterClipboard.Core.Cli;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Security;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;
using BetterClipboard.Windows.Cli;
using BetterClipboard.Windows.Clipboard;
using BetterClipboard.Windows.Imaging;
using BetterClipboard.Windows.Import;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Integrations;
using BetterClipboard.Windows.Packaging;
using BetterClipboard.Windows.Security;
using BetterClipboard.Windows.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App;

/// <summary>
/// Composition root and orchestrator: owns every long-lived service (storage, capture, hotkey, tray) and
/// every window, and implements the user-level flows (summon, paste, import, exit).
/// </summary>
/// <remarks>
/// <para>
/// <b>Threads.</b> Public members are called on the UI thread unless noted. Services raise events on their
/// own threads (history worker, clipboard thread, input thread, tray thread); this class marshals them to
/// the UI with <see cref="UiCallbacks.TryEnqueueGuarded(DispatcherQueue, DispatcherQueueHandler, string, string, int)"/>
/// before touching windows: never with <see cref="DispatcherQueue.TryEnqueue(DispatcherQueueHandler)"/> itself, whose
/// callback ends the process without a trace when it throws (CLAUDE.md §2.84).
/// </para>
/// <para>
/// <b>Lifetime.</b> Created once by <see cref="App"/>; lives until <see cref="ExitAsync"/>. Windows are
/// created lazily: the flyout once (then shown/hidden) — a few seconds after startup at the latest, when it is prepared
/// off-screen so the first Win+V is fast — and the settings window on demand (closed = freed).
/// </para>
/// </remarks>
public sealed partial class AppController
{
    /// <summary>
    /// How long after startup the panel is prepared (<see cref="WarmUpFlyoutAsync"/>): late enough to stay out of the
    /// sign-in rush and the startup imports, early enough to come before a typical first Win+V.
    /// </summary>
    private static readonly TimeSpan FlyoutWarmUpDelay = TimeSpan.FromSeconds(3);

    private readonly DispatcherQueue ui;
    private readonly StartupOptions options;

    /// <summary>
    /// Where this copy keeps its data (<see cref="Program.ResolvePaths"/>): the override folder of an isolated instance,
    /// the Microsoft Store package's own folder for the Store edition, otherwise the classic folder.
    /// </summary>
    private readonly AppPaths paths = Program.ResolvePaths();

    /// <summary>
    /// The single-instance guard. The Microsoft Store edition's setup needs it (AppController.Store.cs): it tells whether
    /// another edition holds the lock, asks that copy to exit, and takes the lock over.
    /// </summary>
    private readonly SingleInstance instance;

    /// <summary>
    /// DIB → PNG encoder for <see cref="GetImagePngAsync"/> (<em>Save to temp and</em>). Stateless, so one instance is reused.
    /// </summary>
    private readonly WicImageExporter imageExporter = new();
    private SettingsStore? settings;
    private ClipHistoryService? history;
    private ClipboardMonitor? monitor;
    private HotkeyService? hotkeys;
    private TrayIcon? tray;
    private ClipboardFlyout? flyout;

    /// <summary>
    /// Builds <see cref="flyout"/> (<see cref="TryGetPanel"/>): a Win+V pressed while the panel is being built runs inside its
    /// constructor, and waits for that panel instead of building a second one. UI thread only.
    /// </summary>
    private readonly WindowBuild panelBuild = new();
    private SettingsWindow? settingsWindow;

    /// <summary>
    /// The first start's language picker while it is open (<see cref="AskForLanguageAsync"/>); <see langword="null"/>
    /// otherwise. While it is open, every way to open the panel or Settings brings it to the front instead: those
    /// windows would read their labels before the language is chosen. UI thread only.
    /// </summary>
    private LanguageWindow? languageWindow;

    /// <summary>
    /// Whether this start asks for the language and has no answer yet: set at the start's very beginning, before the shortcuts
    /// work, and cleared when the picker is done, also after it failed. UI thread only.
    /// </summary>
    /// <remarks>
    /// Why the open picker (<see cref="languageWindow"/>) is not enough: a Win+V pressed at once runs in the middle of the
    /// start, inside any wait of it, before the picker exists. The panel it opened stood beside the picker and kept its labels
    /// in Windows' language after another one was chosen.
    /// </remarks>
    private bool languagePickerDue;
    /// <summary>One immutable snapshot for the listener and history worker, refreshed when settings change.</summary>
    private volatile CaptureOptions captureOptions = new();

    /// <summary>
    /// Everything that follows a changed setting, step by step (<see cref="CreateSettingsFollowers"/>); <see langword="null"/>
    /// before <see cref="StartCore"/>. UI thread only.
    /// </summary>
    private SettingsFollowers? settingsFollowers;

    /// <summary>
    /// The limits the history was last pruned for: a change of any other setting prunes nothing. UI thread only.
    /// </summary>
    private RetentionPolicy? prunedFor;

    /// <summary>Tries again to save settings that could not be written; made with the settings, disposed at the exit.</summary>
    private SettingsSaveRetry? settingsSaveRetry;

    /// <summary>
    /// Where a paste from the panel goes: the window in front when the shortcut opened it (the caret and the mouse with it),
    /// replaced while a pinned panel shows by each window of another app the user goes to (<see cref="NoteForeignForeground"/>,
    /// CLAUDE.md §2.55). <see langword="null"/> before the first summon. UI thread only.
    /// </summary>
    private ForegroundContext? pasteTarget;

    /// <summary>
    /// Elevated windows the user was already told about ("press Ctrl+V"): one notification per window and session, so
    /// someone who pastes into an admin terminal all day is not shown it again and again. UI thread only.
    /// </summary>
    private readonly HashSet<nint> elevatedPasteNotified = [];

    /// <summary>
    /// The shortcut inputs last applied: every shortcut text joined by line breaks, and the hook fallback. A settings change
    /// re-applies only when these differ.
    /// </summary>
    private (string Hotkeys, bool HookFallback) appliedHotkey;
    private bool exiting;

    /// <summary>The bclip pipe server while command-line access is on; <see langword="null"/> otherwise.</summary>
    private CliPipeServer? commandLine;

    /// <summary>Serializes starting/stopping <see cref="commandLine"/> (toggling quickly must not race two servers).</summary>
    private readonly SemaphoreSlim commandLineGate = new(1, 1);

    /// <summary>ShareX detection and screenshot import (created in <see cref="Start"/>, disposed on exit).</summary>
    private ShareXIntegration? shareX;

    /// <summary>
    /// voidtools Everything (the panel's Everything tab) while <see cref="AppSettings.ShowEverythingTab"/> is on:
    /// created in <see cref="Start"/> or when the setting is switched on, disposed when it is switched off and on
    /// exit — off means BetterClipboard does not talk to Everything at all. UI thread only.
    /// </summary>
    private EverythingIntegration? everything;

    /// <summary>
    /// The Win+R history (the panel's Run tab): created in <see cref="Start"/>, switched on and off with
    /// <see cref="AppSettings.RecordRunHistory"/>, disposed on exit (which keeps its snapshot, unlike "off").
    /// </summary>
    private RunHistoryIntegration? runHistory;

    /// <summary>
    /// Creates the controller; nothing starts until <see cref="Start"/>.
    /// </summary>
    /// <param name="ui">The UI thread's dispatcher.</param>
    /// <param name="options">Command-line options.</param>
    /// <param name="instance">
    /// The single-instance guard of this process. It holds the lock, except in a Microsoft Store edition that was started
    /// while another edition runs, whose setup takes the lock (AppController.Store.cs).
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is <see langword="null"/>.</exception>
    public AppController(DispatcherQueue ui, StartupOptions options, SingleInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        this.ui = ui;
        this.options = options;
        this.instance = instance;
    }

    /// <summary>Raised on the UI thread after the history changed (forwarded from the worker thread).</summary>
    public event EventHandler<ClipChangedEventArgs>? HistoryChanged;

    /// <summary>Raised on the UI thread after the global shortcuts were (re)applied; <see cref="HotkeyStatuses"/> has their states.</summary>
    public event EventHandler? HotkeyStatusChanged;

    /// <summary>
    /// Raised on the UI thread after groups were created, renamed, re-iconed, deleted, or gained/lost items
    /// (forwarded from the worker thread); the flyout rebuilds its groups column.
    /// </summary>
    public event EventHandler? GroupsChanged;

    /// <summary>
    /// Raised on the UI thread after the "Forget forever" list changed: something was forgotten, allowed again,
    /// or kept out once more (forwarded from the worker thread); Settings refreshes its list.
    /// </summary>
    public event EventHandler? ForgottenChanged;

    /// <summary>Raised on the UI thread after command-line access was switched on or off (or failed to start).</summary>
    public event EventHandler? CommandLineStatusChanged;

    /// <summary>
    /// Raised on the UI thread when ShareX was found or lost, its screenshot watch started or stopped, or a
    /// screenshot was imported (the flyout shows or hides its ShareX tab; Settings refreshes its status).
    /// </summary>
    public event EventHandler? ShareXStatusChanged;

    /// <summary>
    /// Raised on the UI thread when Everything started, stopped, finished loading or was installed, and when the
    /// Everything tab was switched on or off (the flyout shows or hides the tab; Settings refreshes its status).
    /// </summary>
    public event EventHandler? EverythingStatusChanged;

    /// <summary>
    /// Raised on the UI thread when the Win+R history watch started or stopped, Windows' list was read, a run was
    /// recorded, or the history gained its first Win+R command or lost its last (the flyout shows or hides its Run tab;
    /// Settings refreshes its status line).
    /// </summary>
    public event EventHandler? RunHistoryStatusChanged;

    /// <summary>Data locations (database, settings, logs).</summary>
    public AppPaths Paths => paths;

    /// <summary>Settings store (valid after <see cref="Start"/>).</summary>
    /// <exception cref="InvalidOperationException">Read before <see cref="Start"/> (a bug; the message goes to the log, so it stays English).</exception>
    public SettingsStore Settings => settings ?? throw new InvalidOperationException("Not started.");

    /// <summary>History service (valid after <see cref="Start"/>).</summary>
    /// <exception cref="InvalidOperationException">Read before <see cref="Start"/> (a bug; the message goes to the log, so it stays English).</exception>
    public ClipHistoryService History => history ?? throw new InvalidOperationException("Not started.");

    /// <summary>
    /// How the encrypted history store was opened (store id, folder, migration/quarantine flags) — for the
    /// settings page. <see langword="null"/> before <see cref="Start"/>. Holds no key material.
    /// </summary>
    public MachineBoundHistoryResult? StorageInfo { get; private set; }

    /// <summary>
    /// Capture accounting of the clipboard listener since startup (notifications, reads, superseded,
    /// watchdog recoveries); <see langword="null"/> before <see cref="Start"/>. Cheap to read from any thread.
    /// </summary>
    public ClipboardMonitorStatistics? CaptureStatistics => monitor?.Statistics;

    /// <summary>
    /// Current state of each global shortcut, in the settings' order (the main one first); empty until the shortcuts were
    /// applied once. Invalid texts in the settings have no entry: they were skipped with a warning.
    /// </summary>
    public IReadOnlyList<HotkeyRegistration> HotkeyStatuses => hotkeys?.Registrations ?? [];

    /// <summary>Lets the panel leave the rest of an intercepted keypress with its shortcut hook.</summary>
    internal HotkeyService? PanelHotkeys => hotkeys;

    /// <summary>Whether the bclip pipe is being served right now.</summary>
    public bool IsCommandLineActive => commandLine is not null;

    /// <summary>Why command-line access could not start (e.g. the pipe name is taken), or <see langword="null"/>.</summary>
    public string? CommandLineError { get; private set; }

    /// <summary>
    /// What is known about ShareX (<see cref="ShareXInstallation.NotFound"/> until located, which happens
    /// off the UI thread shortly after <see cref="Start"/>). Decides whether the flyout has a ShareX tab.
    /// </summary>
    public ShareXInstallation ShareX => shareX?.Installation ?? ShareXInstallation.NotFound;

    /// <summary>Whether ShareX's screenshot folders are being watched right now (installed and the setting on).</summary>
    public bool IsShareXWatching => shareX?.IsWatching == true;

    /// <summary>The ShareX screenshot folders being watched (empty when not watching).</summary>
    public IReadOnlyList<string> ShareXWatchedFolders => shareX?.WatchedFolders ?? [];

    /// <summary>ShareX screenshots stored since the app started.</summary>
    public int ShareXImportedThisSession => shareX?.ImportedThisSession ?? 0;

    /// <summary>The Everything integration while the Everything tab is switched on; <see langword="null"/> while off.</summary>
    public EverythingIntegration? Everything => everything;

    /// <summary>
    /// Whether the panel shows its Everything tab: the setting is on and Everything is installed or running (as
    /// of the last refresh, which every summon starts).
    /// </summary>
    public bool IsEverythingTabAvailable => Settings.Current.ShowEverythingTab && everything?.IsAvailable == true;

    /// <summary>
    /// Whether the panel shows its Run tab: the <see cref="AppSettings.RecordRunHistory"/> setting is on and the history
    /// holds at least one command run with Win+R (<see cref="ClipHistoryService.HasRunHistory"/>) — an empty tab would only
    /// take room in the strip. It appears with the first run (or the first import of Windows' list) and goes with the
    /// last entry deleted; <see cref="RunHistoryStatusChanged"/> tells the panel either way.
    /// </summary>
    public bool IsRunTabAvailable => settings?.Current.RecordRunHistory == true && history?.HasRunHistory == true;

    /// <summary>Whether Windows' Win+R history is being watched right now (the setting on and started).</summary>
    public bool IsRunHistoryWatching => runHistory?.IsWatching == true;

    /// <summary>How many commands Windows' own Win+R list held at the last look (-1 before the first one).</summary>
    public int RunHistoryWindowsCount => runHistory?.WindowsCount ?? -1;

    /// <summary>Win+R runs recorded since the app started (seen in Windows' list or run from the panel).</summary>
    public int RunHistoryRecordedThisSession => runHistory?.RecordedThisSession ?? 0;

    /// <summary>Where <c>bclip.exe</c> ships: next to the app (release builds; absent in a dev build's bin folder).</summary>
    public static string CommandLinePath => Path.Combine(AppContext.BaseDirectory, "bclip.exe");

    /// <summary>The folder to put on PATH so <c>bclip</c> runs by name.</summary>
    public static string CommandLineDirectory => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    /// <summary>Path of the running executable (for the Run key).</summary>
    public static string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "BetterClipboard.exe");

    /// <summary>Path of the multi-size app icon shipped next to the executable.</summary>
    public static string IconPath => Path.Combine(AppContext.BaseDirectory, "Assets", "BetterClipboard.ico");

    /// <summary>Informational version of the app.</summary>
    public static string Version =>
        typeof(AppController).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <summary>
    /// Starts storage, capture, the shortcut, the tray icon and (optionally) the Windows-history import
    /// (<see cref="StartCore"/>). The Microsoft Store edition first settles other copies of BetterClipboard on the PC and
    /// shows its welcome when either is due (AppController.Store.cs, CLAUDE.md §2.47); everything else then starts once
    /// that is done, or never, when the user leaves. A start whose settings or history another program holds, or whose
    /// history is damaged, returns before everything runs and goes on by itself (AppController.StartWait.cs).
    /// </summary>
    /// <exception cref="Exception">Storage or the clipboard listener could not start (the app cannot work without them).</exception>
    public void Start()
    {
        paths.EnsureCreated();
        AppLog.Initialize(paths.LogDirectory);
        string restarted = options.IsSilentRestart ? ", restarted silently after Settings"
            : options.IsStoreUpdateStart && options.StoreUpdate is { } switched
                ? $", started by the Store update switch from {Core.Updates.StoreUpdateRestart.VersionOf(switched.FromFullName)} (attempt {switched.Attempt})"
            : options.RestartAfter is null ? string.Empty : ", restarted from Settings";
        string edition = IsStoreEdition ? $", Microsoft Store edition {PackageIdentity.FullName}" : string.Empty;

        // Program.Main took the lock over from an older copy before the log existed (it writes to the same file): said here.
        string tookOver = options.TookOverFrom is { } older ? $", took over from BetterClipboard {older}, which was asked to exit" : string.Empty;

        // The crash watcher's start after a crash or a freeze (CLAUDE.md §2.85); its own line said why, just before.
        string afterCrash = options.WatchedBy is null ? string.Empty
            : options.RestorePanel ? ", started again by the crash watcher, its panel shown again"
            : ", started again by the crash watcher";
        AppLog.Info($"BetterClipboard {Version} starting (data: {paths.DataDirectory}, background: {options.Background}{restarted}{edition}{tookOver}{afterCrash}).");

        // Program.Main lowered the level of a copy that runs with UI access before the log existed (CLAUDE.md §2.63).
        if (UiAccess.AtStart?.Describe() is { } uiAccess)
        {
            AppLog.Info(uiAccess);
        }

        LogStoreDataFolder();

        // Everything below reads the settings, so a file another program holds is waited for right here, unless this very
        // process did that already, before it took the lock.
        if (!Program.WaitedForSettings && SettingsStore.IsHeld(paths.SettingsPath))
        {
            _ = StartOnceSettingsReadableAsync();
            return;
        }

        SettleAndStart();
    }

    /// <summary>
    /// The start once the settings can be read (or were waited for long enough): settles what the Microsoft Store edition has
    /// to settle first, then opens the history and runs the start itself.
    /// </summary>
    /// <exception cref="Exception">As <see cref="Start"/>.</exception>
    private void SettleAndStart()
    {
        // First, because it may undo a move that was left unfinished, which changes whether a history exists.
        bool setupDue = NeedsStoreSetup(out bool welcomed);

        // Before the store is opened (which creates it): no history yet means the app's very first start in this folder.
        // The language picker asks whenever no language was ever chosen (LanguageChoice.ShouldAsk); this only tells its
        // log line a first start from a start after an update.
        bool historyExisted = paths.HasHistory();

        if (setupDue)
        {
            if (options.IsSilentRestart)
            {
                // A silent restart shows nothing, whatever it finds (CLAUDE.md §2.46): the process it replaces ran with the
                // user's consent until a moment ago. What is due waits for the next start.
                AppLog.Info("Microsoft Store edition: a setup is due (another copy of BetterClipboard on this PC, or the welcome), but a silent restart shows nothing; it waits for the next start.");
            }
            else if (options.Background)
            {
                // Started by Windows (the startup task at sign-in, or again after a Store update) or by bclip: the setup
                // only ever shows on a start by hand, because a window out of nowhere is not the way to ask, and nothing
                // may be recorded before the welcome's Start. Program.Main ends such a start before the lock whenever it
                // can tell beforehand (ContinueStoreEditionInBackground); this is the same answer for what it could not
                // see (another copy that merely runs, a history that waits to be brought over).
                AppLog.Info(welcomed
                    ? "Microsoft Store edition: started in the background while a setup is due (another copy of BetterClipboard on this PC, or a history to bring over). Exiting; the setup shows when BetterClipboard is opened by hand."
                    : "Microsoft Store edition: started in the background before its welcome was accepted; nothing is recorded. Exiting; the welcome shows when BetterClipboard is opened by hand.");
                _ = ExitAsync();
                return;
            }
            else
            {
                _ = RunStoreSetupAsync(historyExisted);
                return;
            }
        }
        else if (!instance.IsPrimary)
        {
            // A Store edition that found another edition running when it started, and nothing left to settle now: that
            // copy ended in between. Become the instance; if yet another start took the lock in that moment, hand over to
            // it like any second launch.
            if (!instance.TryBecomePrimary())
            {
                AppLog.Info("Another BetterClipboard became the running copy while this one started; handing over to it.");
                instance.Signal(options.Command);
                _ = ExitAsync();
                return;
            }

            instance.DiscardPendingCommands();
        }

        OpenHistoryThenStart(historyExisted, preopened: null);
    }

    /// <summary>
    /// Loads the settings and applies the saved interface language, before any view model or XAML markup words a label.
    /// Settings that cannot be read now leave the defaults in place and their file alone
    /// (<see cref="SettingsStore.HasUnreadFile"/>).
    /// </summary>
    /// <returns>The loaded settings store.</returns>
    private SettingsStore LoadSettings()
    {
        var loaded = new SettingsStore(paths.SettingsPath);

        // From the first change on, which may be the language picker's or the Store edition's welcome.
        settingsSaveRetry = new SettingsSaveRetry(loaded, failure => ui.TryEnqueueGuarded(() => TellSettingsNotSaved(failure)));
        loaded.Load(() => InterfaceLanguageCopy.Read(paths.InterfaceLanguagePath));

        // Read the persisted selection before any view model or XAML markup resolves its labels.
        Core.Localization.UiText.Language = loaded.Current.InterfaceLanguage;
        ApplyLanguageToWindowsText(UiText.Current);
        return loaded;
    }

    /// <summary>
    /// The start itself: storage, capture, the integrations, the shortcuts, the tray icon, updates, the Windows-history
    /// import, and then the language picker, the panel's warm-up and Settings, as the start asks. For every edition; the
    /// Microsoft Store edition comes here once its setup has nothing left to settle.
    /// </summary>
    /// <param name="historyExisted">
    /// Whether this copy's folder held a history before this start (or one was just brought over from another edition): what
    /// tells a first start from a later one, for the language picker's log line and for the What's new window, which has no
    /// news for a new user.
    /// </param>
    /// <param name="opened">
    /// The opened history (<see cref="OpenHistoryThenStart"/>), or the one the Store edition's setup opened to check a history
    /// it brought over.
    /// </param>
    /// <exception cref="Exception">Storage or the clipboard listener could not start (the app cannot work without them).</exception>
    private void StartCore(bool historyExisted, MachineBoundHistoryResult opened)
    {
        // Loaded here, or a moment ago by the Store edition's setup, which needed them for its welcome.
        settings ??= LoadSettings();

        // Whether the picker comes at the end of this start (below), known before a shortcut can open the panel. Never while
        // the user's settings could not be read: they most likely chose long ago.
        languagePickerDue = !settings.HasUnreadFile && LanguageChoice.ShouldAsk(settings.Current.LanguageChosen, settings.Current.InterfaceLanguage);
        captureOptions = CreateCaptureOptions(settings.Current);

        // The lists on disk were written under these limits (or under the larger caps of older versions): a later change is
        // compared with them (AppController.Limits.cs).
        appliedListLimits = ListLimitsOf(settings.Current);

        // The start prunes by itself, below.
        prunedFor = captureOptions.Rules.Retention;
        settingsFollowers = CreateSettingsFollowers();
        settings.Changed += OnSettingsChanged;

        // At every start too, not only at a change: whoever updated from a version without the copy has none yet.
        _ = KeepLanguageCopyAsync(settings.Current);

        // The fonts copied text is drawn in (Settings › Panel › Text font): resolved at once, then checked against the fonts
        // Windows has, read on the pool and again at every font change Windows broadcasts (AppController.Fonts.cs).
        StartFonts();

        var store = NoteStoreOpened(opened);
        SortTitlePlaces(store);
        history = new ClipHistoryService(store, new WinRtImageAnalyzer(), () => captureOptions.Rules);
        history.Changed += (_, e) => ui.TryEnqueueGuarded(() => HistoryChanged?.Invoke(this, e));

        // An unsaved edit of a card that left the history goes with it (AppController.Edit.cs).
        history.Changed += (_, e) => ui.TryEnqueueGuarded(() => NoteHistoryChangeForDrafts(e));
        history.GroupsChanged += (_, _) => ui.TryEnqueueGuarded(() => GroupsChanged?.Invoke(this, EventArgs.Empty));
        history.ForgottenChanged += (_, _) => ui.TryEnqueueGuarded(() => ForgottenChanged?.Invoke(this, EventArgs.Empty));

        // Before the start's prune below: the service keeps a warning's mark when it raises it, so a warning nobody listened
        // to would never come again. Queued to the UI thread, it runs once this start is done and the tray icon exists.
        history.BudgetWarning += (_, warning) => ui.TryEnqueueGuarded(() => ShowBudgetWarning(warning));

        // A history found damaged while the app runs was repaired, or something could not be kept (AppController.StartWait.cs).
        history.Repaired += (_, result) => ui.TryEnqueueGuarded(() => ShowHistoryRepaired(result));
        history.Trouble += (_, trouble) => ui.TryEnqueueGuarded(() => OnHistoryTrouble(trouble));

        // The Run and Snipping tabs show only with something in them: the worker tells when a tab got its first entry or
        // lost its last (also right after it starts, for a history that has some), through each tab's own status event.
        history.TabContentChanged += (_, tab) => ui.TryEnqueueGuarded(() =>
        {
            if (tab == ClipFilter.Run)
            {
                RunHistoryStatusChanged?.Invoke(this, EventArgs.Empty);
            }
            else if (tab == ClipFilter.Snipping)
            {
                SnippingStatusChanged?.Invoke(this, EventArgs.Empty);
            }
            else if (tab == ClipFilter.NotepadPlusPlus)
            {
                NotepadPlusPlusStatusChanged?.Invoke(this, EventArgs.Empty);
            }
        });
        history.Start();
        _ = history.PruneAsync();

        // The edits left unsaved before this start (the editor's drafts, AppController.Edit.cs): a read on the pool.
        _ = LoadEditDraftsAsync();

        monitor = new ClipboardMonitor(() => captureOptions, new SourceAppResolver());
        monitor.Captured += (_, capture) => history.TryEnqueueCapture(capture);

        // A silent restart and the Store update switch hand over the old process's last clipboard state: a copy made while
        // neither listened is read now (CLAUDE.md §2.46, §2.47; the switch's gap lasts seconds). Any other start leaves what is
        // on the clipboard alone, as always.
        monitor.Start(options.ReplacesRunningCopy ? options.ClipboardSequence : null);

        // The other apps' tabs. Not while the user's settings could not be read: the defaults have every one of them on, and
        // one that is switched on for the first time brings in what the other app holds already, unasked by a user who
        // switched it off. They start as soon as the switches are known (CreateSettingsFollowers).
        if (!settings.HasUnreadFile)
        {
            StartIntegrations();
        }

        if (settings.Current.EnableCommandLine)
        {
            _ = SetCommandLineAsync(enabled: true);
        }

        hotkeys = new HotkeyService() { ProtectPanelInput = true };

        // High priority: the summon goes ahead of whatever else is queued (a list refresh, thumbnail decodes), since every
        // millisecond until the panel is in front is a millisecond in which typed keys still reach the app underneath.
        hotkeys.Pressed += (_, context) => ui.TryEnqueueGuarded(DispatcherQueuePriority.High, () => OnHotkey(context));

        // After a silent restart the bridge still holds the shortcuts: it lets go once ours are registered, and a press it
        // caught meanwhile opens the panel then (AppController.SilentRestart.cs).
        _ = ApplyHotkeysAndTakeOverAsync();

        // The bridge's icon after a silent restart, the one a start that waited shows already, or a new one, wired for clicks,
        // its menu and Windows' request to close the app (AppController.StartWait.cs).
        EnsureTray(TrayTooltip(settings.Current));

        // The news of the version this start brings (AppController.WhatsNew.cs, CLAUDE.md §2.96). Before the updates, whose
        // report of an installed update leaves the telling to that window when it is about to open.
        PlanWhatsNew(historyExisted);

        // Updates from GitHub's releases (AppController.Updates.cs). After the tray icon: the outcome of an update that
        // restarted the app is told through its notification. The first automatic check comes a minute later.
        StartUpdates();

        // Before any window: Settings then shows the "Start with Windows" entry as it now is (AppController.SignIn.cs). A
        // silent restart is the same program, which the entry names already.
        if (!options.IsSilentRestart)
        {
            FollowSignInEntry();
        }

        // Not after a silent restart or the Store update switch: the old process was capturing until a moment ago, and the
        // clipboard hand-over above reads a copy made in between; the import would only repeat the start's work, on CPU the
        // user may notice. Nor while the user's settings could not be read: whether they want the import is not known then.
        if (settings.Current.ImportWindowsHistoryOnStartup && !options.ReplacesRunningCopy && !settings.HasUnreadFile)
        {
            _ = ImportWindowsHistoryAsync();
        }

        // Pictures "Save to temp and" wrote that the setting no longer keeps (AppController.ImageFiles.cs). Not after a silent
        // restart or the Store update switch: neither is a start the user made, and with the setting at 0 it would delete a
        // file pasted a moment ago. Nor by the default days while the user's own number could not be read.
        if (!options.ReplacesRunningCopy && !settings.HasUnreadFile)
        {
            CleanTemporaryPictures();
        }

        // The start's imports, catch-ups and the panel's warm-up leave garbage behind, much of it native memory that only
        // a collection gives back (AppController.Memory.cs).
        RequestMemoryReclaim("the start", StartupReclaimDelay);

        // Settings › App › Keep the panel in memory: logged, and with a keep time its timer counts from the start until the
        // first use (the start's reclaim above trims when the keep time is shorter).
        ApplyPanelMemorySetting(atStart: true);

        // Error reports (AppController.ErrorReports.cs, CLAUDE.md §2.86): before crash recovery, whose watcher learns where to
        // keep a freeze's report from here. The question itself waits for the end of the start, below.
        StartErrorReports(opened.Store);

        // Once everything a crash would take down runs (AppController.CrashRecovery.cs, CLAUDE.md §2.85), and before the
        // language question: a crash while the picker waits is recovered too.
        StartCrashRecovery();

        // A history that was repaired or set aside, settings that could not be read (AppController.StartWait.cs).
        TellWhatTheStartFound(opened);

        // A start whose user never chose a language asks for it before any other window is built: a first start, and the
        // first start after an update from a version that never asked. The panel and Settings read their labels when they
        // are built, so waiting for the choice spares a restart. Capture, shortcuts and the tray already run meanwhile;
        // a Win+V or a tray click brings the picker to the front.
        if (languagePickerDue)
        {
            _ = AskForLanguageAsync(showSettingsAfter: !options.Background, afterUpdate: historyExisted);
            return;
        }

        // The error-report question (CLAUDE.md §2.86), once, at the first start of the version that brings it, a background
        // start included, as the language picker does: the start waits for it like for the picker, then goes on as below.
        if (ErrorReportQuestionDue)
        {
            _ = AskAboutErrorReportsThenContinueAsync(showSettingsAfter: !options.Background, restorePanel: options.RestorePanel);
            return;
        }

        // The panel is otherwise built on the first Win+V, and keys typed during those few hundred milliseconds went to the
        // app underneath: build and render it now, once the startup work has settled (ClipboardFlyout.WarmUp).
        _ = WarmUpFlyoutAsync();

        // A start by hand opens Settings, or the error reports that wait for the user's answer (AppController.ErrorReports.cs,
        // CLAUDE.md §2.86): such a start shows no failure notification of its own.
        if (!options.Background)
        {
            ShowForLaunch();
        }

        // The crash watcher's start when the panel was on screen at the crash (AppController.CrashRecovery.cs, CLAUDE.md
        // §2.85): queued, so the start's own work queued so far goes first, and the panel shows as a summon before the
        // warm-up does (the warm-up then finds it built and skips). Not in the branch above: a start that asks for a language
        // had no panel to lose, since the panel cannot open before a language is chosen.
        if (options.RestorePanel)
        {
            ui.TryEnqueueGuarded(RestorePanelAfterCrash);
        }
    }

    /// <summary>
    /// The language picker (<see cref="LanguageWindow"/>) of a start whose user never chose a language: shows it with the
    /// language that fits Windows selected, saves the choice as an explicit language and marks the question answered
    /// (<c>AppSettings.LanguageChosen</c>), applies it before any other window exists, then continues the startup that
    /// waited for it (the panel's warm-up, and Settings for a start that shows it).
    /// </summary>
    /// <param name="showSettingsAfter">Whether this start opens Settings (a plain launch, such as the installer's).</param>
    /// <param name="afterUpdate">
    /// Whether a history existed before this start: the user already used BetterClipboard (a version that never asked, or
    /// a start that closed with the picker open), so this is not the first start. Only the log line says it.
    /// </param>
    /// <returns>A task completing once startup continued; failures are logged, never thrown (the app then follows Windows' language).</returns>
    private async Task AskForLanguageAsync(bool showSettingsAfter, bool afterUpdate)
    {
        // Not past a picker that Windows or another program closed: the exit it asked for is queued, and Settings must not
        // open meanwhile. ClosingDown, not exiting alone: a close request taken elsewhere (the tray icon hearing Windows)
        // may still wait in the queue while the user's own choice was saved.
        bool goOn = await PickLanguageAsync(afterUpdate);
        if (!goOn || ClosingDown)
        {
            return;
        }

        // The error-report question comes right after the language is chosen, worded in it (CLAUDE.md §2.86): one window at a
        // time, both before the panel and Settings are built.
        if (ErrorReportQuestionDue && (!await AskAboutErrorReportsAsync() || ClosingDown))
        {
            return;
        }

        // Settings, or the error reports that wait for an answer (ShowForLaunch), as at the end of any start by hand.
        _ = WarmUpFlyoutAsync();
        if (showSettingsAfter)
        {
            ShowForLaunch();
        }
    }

    /// <summary>
    /// Shows the language picker and applies and saves the choice (see <see cref="AskForLanguageAsync"/>, which continues
    /// a normal start afterwards). The Microsoft Store edition's setup calls it by itself, before its welcome and before
    /// anything of the app started, so the welcome is worded in the chosen language.
    /// </summary>
    /// <param name="afterUpdate">Whether a history existed before this start; only the log line says it.</param>
    /// <returns>
    /// A task giving whether the start goes on: <see langword="true"/> once the choice is saved, and also after a failure
    /// (logged, never thrown: the app then follows Windows' language and asks again at the next start);
    /// <see langword="false"/> when the picker closed through an exit, because Windows ended the app or the session
    /// while it showed, or because another program closed it. None saves anything, and each leaves an exit under way
    /// (or queued) that the caller must not run ahead of (check <see cref="ClosingDown"/> too).
    /// </returns>
    /// <remarks>
    /// <b>A close from outside is no answer</b> (CLAUDE.md §2.82): before an update or removal of the Microsoft Store
    /// edition, or a sign-out, WinUI closes the picker like its close button, which counts as a choice; Task Manager's
    /// <em>End task</em>, <c>taskkill</c> without <c>/F</c> and a script's <c>CloseMainWindow</c> close it the same way.
    /// The picker tells those apart from the user's close (<see cref="LanguageWindow.ClosedFromOutside"/>); this method
    /// then saves nothing, so the question stays unanswered, and asks for the exit itself, because during the Store
    /// edition's setup no tray icon exists yet to hear Windows, and Task Manager ends a process whose windows are gone
    /// 40 to 50 ms later anyway.
    /// </remarks>
    private async Task<bool> PickLanguageAsync(bool afterUpdate)
    {
        try
        {
            var suggested = LanguageChoice.Suggest(CultureInfo.CurrentUICulture.Name);
            var picker = new LanguageWindow(this, suggested);
            languageWindow = picker;
            picker.Present();
            var chosen = await picker.Choice;
            languageWindow = null;

            // The picker's window and its flags are garbage now: given back once it is torn down (AppController.Memory.cs).
            RequestMemoryReclaim("the language picker closed", SettingsClosedReclaimDelay);

            // Closed by an exit from the tray: the tray and the settings are being disposed, so nothing is saved, and the
            // question stays unanswered: the next start asks again.
            if (exiting)
            {
                return false;
            }

            // Closed by Windows ending the app or the session, or by another program: nobody chose, so nothing is saved
            // either. The exit is asked for here as well (taken once, whoever asks first): the tray icon may not exist yet,
            // or may hear Windows only after WinUI closed this window, and another program's close reaches no other window.
            // Its queued exit runs next; the caller must not show anything meanwhile.
            if (picker.ClosedFromOutside)
            {
                if (picker.ClosedByAnotherProgram)
                {
                    AppLog.Info("Another program closed the language picker (Task Manager's End task, taskkill, a script's CloseMainWindow): nothing was chosen, so nothing is saved, BetterClipboard exits, and the next start asks again.");
                    TakeCloseRequest("another program closed the language picker's window", cameEarlier: false);
                }
                else
                {
                    AppLog.Info("Windows closed the language picker (it is ending BetterClipboard or the session: an update, a removal, a sign-out): nothing was chosen, so nothing is saved, and the next start asks again.");
                    TakeCloseRequest("the language picker's window", cameEarlier: false);
                }

                return false;
            }

            // Applied before saving: the settings change below raises events that may word things already.
            UiText.Language = chosen.Tag;
            ApplyLanguageToWindowsText(chosen);
            Settings.Update(s => s with { InterfaceLanguage = chosen.Tag, LanguageChosen = true });
            AppLog.Info(afterUpdate
                ? $"Interface language chosen at a start with a history already kept (an update from a version that did not ask, or an earlier start that closed without a choice): {chosen.Tag} (Windows suggested {suggested.Tag})."
                : $"Interface language chosen at the first start: {chosen.Tag} (Windows suggested {suggested.Tag}).");

            // The tray icon was made before the choice; word its tooltip again.
            tray?.SetTooltip(TrayTooltip(Settings.Current));
            return true;
        }
        catch (Exception ex)
        {
            // Never stuck behind a broken picker: continue in Windows' language. Nothing is saved, so the next start asks
            // again.
            languageWindow = null;
            AppLog.Error("The language picker failed; the interface follows Windows' language.", ex);
            return true;
        }
        finally
        {
            // However it ended: from here on Win+V opens the panel, after a failure in Windows' language.
            languagePickerDue = false;
        }
    }

    /// <summary>
    /// Prepares the panel <see cref="FlyoutWarmUpDelay"/> after startup, at low UI priority, so the first summon is as fast
    /// as later ones (see <see cref="ClipboardFlyout.WarmUp"/>). Skipped when the panel was opened already or the app exits, and
    /// when a Win+V came while the panel was being built: that press has opened it by then (<see cref="TryGetPanel"/>).
    /// </summary>
    /// <returns>A task completing once the warm-up is queued; failures are logged, never thrown.</returns>
    private async Task WarmUpFlyoutAsync()
    {
        try
        {
            await Task.Delay(FlyoutWarmUpDelay).ConfigureAwait(false);
            ui.TryEnqueueGuarded(DispatcherQueuePriority.Low, () =>
            {
                if (!ClosingDown && flyout is null && TryGetPanel(request: null, out var window))
                {
                    window.WarmUp();
                }
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Queuing the panel's warm-up failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Shows the flyout at <paramref name="context"/> (no paste target when opened from the tray). Called while the panel is
    /// being built (a Win+V runs inside its constructor), it shows that panel a moment later, once it is ready; the newest such
    /// call counts.
    /// </summary>
    /// <param name="context">Where the user was.</param>
    public void ShowFlyout(ForegroundContext context)
    {
        if (ClosingDown)
        {
            context.TypeAhead?.Cancel();
            return;
        }

        // The start waits for a file or repairs the history (AppController.StartWait.cs): there is nothing to show yet.
        if (startWait is not null)
        {
            context.TypeAhead?.Cancel();
            TellStartWait();
            return;
        }

        // The first start's language picker is still open: the panel would be built with its labels in a language not
        // chosen yet. Bring the picker forward instead. Before it opened (a Win+V pressed at once runs in the middle of the
        // start) there is nothing to bring forward: it shows by itself in a moment.
        if (languageWindow is not null || languagePickerDue)
        {
            context.TypeAhead?.Cancel();
            languageWindow?.Present();
            return;
        }

        // The Microsoft Store edition's setup is still open (AppController.Store.cs): nothing is recorded yet and there is
        // no panel to show. Bring the setup forward, so "nothing happens" never looks like a broken app.
        if (setupWindow is not null)
        {
            context.TypeAhead?.Cancel();
            setupWindow.Present();
            return;
        }

        // A pinned panel on screen is brought forward where it stands, not summoned again (the tray's Open clipboard, a second
        // launch): a summon would move it and reset its view, and a context from the tray would take its paste target away.
        if (flyout is { IsOpen: true, StaysOpen: true } pinned)
        {
            BringPinnedForward(pinned, context);
            return;
        }

        // Never a second panel: a summon that runs while the panel is being built waits here and is carried out once it is
        // ready, and one that builds it leaves the opening to a newer summon that came meanwhile.
        if (!TryGetPanel(() => ShowFlyout(context), out var window))
        {
            return;
        }

        // Start, Search, Quick settings, the notification center and Task View live in a layer of Windows above every app
        // window, where the panel can never go (CLAUDE.md §2.61). Beside Start or Search, when there is room, the panel opens
        // there and pastes into the search box; otherwise the surface is closed first, the way Esc closes it, and the panel
        // opens over the window that has the keyboard then.
        if (MustCloseShellSurface(window, context, bringForward: false))
        {
            context.TypeAhead?.Cancel();
            CloseShellSurfaceThenSummon(context);
            return;
        }

        // One snapshot for both halves of the placement (where, and which screen when centered).
        var settings = Settings.Current;

        // "Next to the text cursor" over an app that keeps no Win32 caret (Chromium, Firefox, the classic console): its
        // accessibility caret is asked for here, on the UI thread and before the panel shows, never on the shortcut's input
        // thread, which runs the keyboard hook (CLAUDE.md §2.64). The other placements never ask: no wait, and Firefox's
        // accessibility stays off.
        if (PlacesByCaret(settings.Placement))
        {
            context = context.WithAccessibleCaret(AccessibleCaret.DefaultDeadline);
        }

        pasteTarget = context;
        window.ShowAt(context, settings.Placement, settings.CenterOnMainScreen);

        // The looks that may show or hide a tab come after the panel, never before it: the tabs follow when they land, as
        // they always did. Before the panel, these four lookups (two of them queries of the prompt archive) cost a summon
        // 0 to 2 ms with the app's memory in place, and 0.1 to 1.2 s in a test desktop once it had been paged out to disk
        // (CLAUDE.md §2.53).
        ui.TryEnqueueGuarded(DispatcherQueuePriority.Low, RefreshTabSourcesAfterSummon);
    }

    /// <summary>
    /// The looks a summon asks for once the panel is on screen: whether Everything runs, PowerShell's history file exists,
    /// an agent's prompts exist, and the Screenshots folder exists. Each answers on the pool and shows or hides its tab when
    /// it lands. UI thread, queued at low priority by <see cref="ShowFlyout"/>, so the panel's own work goes first.
    /// </summary>
    private void RefreshTabSourcesAfterSummon()
    {
        if (ClosingDown)
        {
            return;
        }

        // Everything may have started or exited since the last look; the tab follows when the refresh lands (ms).
        _ = everything?.RefreshAsync();

        // Same for PowerShell's history file (a profile may have just created it): the Pwsh tab follows in ms.
        RefreshPowerShellAvailability();

        // And for the agents' prompts (an agent installed or first used meanwhile): the Claude and Codex tabs follow.
        RefreshPromptAvailability();

        // A Screenshots folder that did not exist may have been created by the first screenshot: look again (only then).
        RefreshSnippingIfWaiting();
    }

    /// <summary>Opens (or focuses) the settings window.</summary>
    public void ShowSettings()
    {
        if (ClosingDown)
        {
            return;
        }

        // Same as for the panel: a start that waits has no settings to show yet.
        if (startWait is not null)
        {
            TellStartWait();
            return;
        }

        // Same as for the panel: Settings waits for the first start's language choice (the picker opens it afterwards on
        // a plain launch).
        if (languageWindow is not null)
        {
            languageWindow.Present();
            return;
        }

        // Same for the Microsoft Store edition's setup: Settings exists once it is done.
        if (setupWindow is not null)
        {
            setupWindow.Present();
            return;
        }

        // A second launch and the tray bypass the gear click. An always-on-top panel would obscure Settings
        // even after it takes focus. Close it just as the gear does, retaining the pin for the next summon.
        if (flyout is { IsOpen: true } panel)
        {
            panel.CloseByUser(restoreFocus: false);
        }

        if (settingsWindow is null)
        {
            settingsWindow = new SettingsWindow(this);
            settingsWindow.Closed += OnSettingsWindowClosed;

            // From now on this process carries memory only a restart gives back (AppController.SilentRestart.cs).
            NoteSettingsOpened();
        }

        settingsWindow.Present();

        // Opening Settings is when a user who just installed ShareX looks for it: re-locate now instead of
        // waiting for the periodic check.
        _ = shareX?.RefreshAsync();

        // Same for the Screenshots folder and Snipping Tool: its card shows the folder and Snipping Tool's saving as of now.
        _ = snipping?.RefreshAsync();

        // Same for Everything: its card shows the install and the running state as of now.
        _ = everything?.RefreshAsync(forceInstallation: true);

        // Same for Notepad++: a copy installed or started meanwhile shows in its cards at once.
        RefreshNotepadPlusPlus();

        // Same for the fonts: one installed by a program that did not tell Windows' windows shows in the font lists now.
        _ = ReadInstalledFontsAsync("Settings opened");
    }

    /// <summary>
    /// The Settings window closed: forget it, take this handler off it, and give its memory back once its XAML tree is torn
    /// down (AppController.Memory.cs).
    /// </summary>
    /// <remarks>
    /// The handler unsubscribes itself: a <see cref="Microsoft.UI.Xaml.Window"/> is not covered by WinUI's reference
    /// tracking, so any handler left on a closed window keeps the native window (and through it, its event plumbing) alive
    /// (SettingsWindow.OnClosed has the measurements).
    /// </remarks>
    /// <param name="sender">The closed window.</param>
    /// <param name="args">Close data.</param>
    private void OnSettingsWindowClosed(object sender, WindowEventArgs args)
    {
        if (sender is SettingsWindow closed)
        {
            closed.Closed -= OnSettingsWindowClosed;
        }

        // Only one Settings window exists at a time (ShowSettings focuses it instead of making another).
        settingsWindow = null;
        RequestMemoryReclaim("Settings closed", SettingsClosedReclaimDelay);

        // What the collector cannot give back, a silent restart does, a few seconds from now (AppController.SilentRestart.cs).
        ScheduleSilentRestart();
    }

    /// <summary>
    /// Pastes (or only copies) a file opened in Everything — the Everything tab's live picks, which are not history
    /// entries: the file itself (<c>CF_HDROP</c>, drop effect "copy"), or its path as text.
    /// </summary>
    /// <remarks>
    /// What went through the clipboard becomes history like any copy: it is stored as an Everything item
    /// (<see cref="ClipOrigin.Everything"/>), and then the tab shows that entry in the pick's place. Pause, ignored
    /// apps ("Everything") and "Forget forever" apply in the history service. Our own clipboard write is not
    /// captured by the listener (echo suppression), which is why it is stored explicitly.
    /// </remarks>
    /// <param name="pick">The pick.</param>
    /// <param name="plainText">Paste the path as text instead of the file.</param>
    /// <param name="paste">Inject Ctrl+V into the target (otherwise only copy).</param>
    /// <param name="timeline">
    /// The paste's timeline, started at the key that asked for it; <see langword="null"/> starts one now (a click, a menu).
    /// </param>
    /// <returns>A task completing when done; failures are logged, never thrown (fire-and-forget safe).</returns>
    public async Task PastePickAsync(EverythingPick pick, bool plainText, bool paste = true, PasteTimeline? timeline = null)
    {
        try
        {
            var formats = ReplayFormats.ForFiles([pick.FullPath], plainText);
            await DeliverAsync(formats, paste, timeline ?? PasteTimeline.StartNow());

            // Stored after the paste (AppController.Paste.cs): nothing but the paste between the key and the Ctrl+V.
            _ = StorePickAsync(formats, pin: false);
        }
        catch (Exception ex)
        {
            // Content-free: never the path.
            AppLog.Error("Pasting a file opened in Everything failed.", ex);
            flyout?.Dismiss(restoreFocus: true);
        }
    }

    /// <summary>
    /// Keeps a pick in the history (Pin, or adding it to a group): stores the file like an Explorer copy, as an
    /// Everything item, so it stays when Everything's run history forgets it.
    /// </summary>
    /// <param name="pick">The pick.</param>
    /// <param name="pin">Pin the stored entry.</param>
    /// <returns>The stored entry, or <see langword="null"/> when it was not kept (paused, Everything ignored, forgotten, failed — logged).</returns>
    public Task<ClipEntry?> KeepPickAsync(EverythingPick pick, bool pin) =>
        StorePickAsync(ReplayFormats.ForFiles([pick.FullPath], plainTextOnly: false), pin);

    /// <summary>
    /// Hides a pick from the Everything tab until it is opened in Everything again (Delete on a pick: nothing in
    /// Everything is changed — the integration only reads). Kept in the encrypted store.
    /// </summary>
    /// <param name="pick">The pick.</param>
    /// <returns>A task completing when stored; failures are logged, never thrown.</returns>
    public async Task HidePickAsync(EverythingPick pick)
    {
        try
        {
            await History.HidePickAsync(pick, Settings.Current.MaxHiddenEverythingPicks);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Hiding a file in the Everything tab failed: {ex.Message}");
        }
    }

    /// <summary>
    /// "Forget forever" for a pick: the file is never recorded again, from any app, and the tab stops showing it.
    /// Works without storing it first (and while paused), since a file list's fingerprint is its paths.
    /// </summary>
    /// <param name="pick">The pick.</param>
    /// <returns>A task completing when stored; failures are logged, never thrown.</returns>
    public async Task ForgetPickAsync(EverythingPick pick)
    {
        try
        {
            await History.ForgetFilesAsync([pick.FullPath], "Everything");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Forgetting a file from the Everything tab failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Shows a path in Everything's own window (the running instance, else the installed one is started) and hides
    /// the panel, which would otherwise cover it.
    /// </summary>
    /// <param name="path">An absolute path.</param>
    /// <returns>
    /// A task giving <see langword="true"/> when Everything took the request; <see langword="false"/> when Everything is
    /// not available, could not be asked or started (logged), or the app exited meanwhile.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="path"/> is empty or white space (<see cref="ArgumentNullException"/> when <see langword="null"/>);
    /// through the returned task, like every failure of an async method.
    /// </exception>
    /// <remarks>
    /// The request goes out from a thread-pool thread, never the UI thread: a running Everything is sent its command line
    /// with <c>SendMessageTimeout</c>, which waits up to 2 s for one that is slow to answer, and a stopped one is started
    /// through the shell, whose own message loop must not run inside a XAML event (CLAUDE.md §4). Both held the panel's
    /// thread until 2026-12-13. The panel goes away once the request was taken, after it as before (Everything is
    /// allowed to the foreground first), and not while the app is closing down: its windows are going anyway.
    /// </remarks>
    public async Task<bool> ShowInEverythingAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        bool shown = false;
        if (everything is { } integration)
        {
            try
            {
                shown = await Task.Run(() => integration.ShowInEverything(path)).ConfigureAwait(true);
            }
            catch (ObjectDisposedException)
            {
                // The app exited while the request waited for the pool, and its exit disposed Everything's client.
                return false;
            }
        }

        if (!shown)
        {
            AppLog.Info("Show in Everything: Everything is not available.");
            return false;
        }

        if (!ClosingDown)
        {
            flyout?.Dismiss(restoreFocus: false);
        }

        return true;
    }

    /// <summary>Starts the installed (or last seen) Everything in the background, from the tab's "not running" state.</summary>
    /// <returns>
    /// A task giving <see langword="true"/> when Everything was started; <see langword="false"/> when no Everything is
    /// known, or its start failed (logged by the integration).
    /// </returns>
    /// <remarks>
    /// Started from a thread-pool thread: a start through the shell runs Windows' own message loop, which must not run
    /// inside the button's click on the UI thread (CLAUDE.md §4), and looking whether the program is still there is a
    /// read of the disk.
    /// </remarks>
    public async Task<bool> StartEverythingAsync() =>
        everything is { } integration && await Task.Run(() => integration.StartEverything()).ConfigureAwait(true);

    /// <summary>Stores formats of a pick as an Everything item through the history worker.</summary>
    /// <param name="formats">What to store (the file, or its path as text).</param>
    /// <param name="pin">Pin the entry.</param>
    /// <returns>The entry, or <see langword="null"/> when rules rejected it or storing failed (logged).</returns>
    private async Task<ClipEntry?> StorePickAsync(IReadOnlyList<ClipFormatData> formats, bool pin)
    {
        try
        {
            var entry = await History.AddAsync(new ClipCapture
            {
                Formats = formats,
                CapturedAtUtc = DateTimeOffset.UtcNow,
                Origin = ClipOrigin.Everything,
                Pin = pin,
                Source = new SourceAppInfo("Everything", everything?.Status.ExecutablePath ?? everything?.Installation.ExecutablePath, "Everything"),
            });
            if (entry is null)
            {
                AppLog.Info("A file from Everything was not kept (capturing paused, Everything ignored, or forgotten forever).");
            }

            return entry;
        }
        catch (Exception ex)
        {
            AppLog.Error("Keeping a file from Everything failed.", ex);
            return null;
        }
    }

    /// <summary>
    /// Re-applies the shortcuts from settings: the main one and every extra one (<see cref="AppSettings.OpenHotkeys"/>).
    /// </summary>
    /// <remarks>
    /// Texts that are not shortcuts (a hand-edited file) are skipped with a warning; only when none is left does Win+V stand
    /// in, so a broken extra never takes Win+V from Windows behind the user's back.
    /// </remarks>
    /// <returns>The resulting registrations, in order.</returns>
    public async Task<IReadOnlyList<HotkeyRegistration>> ApplyHotkeyAsync()
    {
        if (hotkeys is null)
        {
            return HotkeyStatuses;
        }

        var current = Settings.Current;
        appliedHotkey = (string.Join('\n', current.OpenHotkeys), current.UseKeyboardHookFallback);
        var parsed = HotkeyList.Parse(current.OpenHotkeys);
        foreach (var invalid in parsed.Invalid)
        {
            AppLog.Warn($"Invalid shortcut '{invalid}' in settings; skipped.");
        }

        var gestures = parsed.Gestures;
        if (gestures.Count == 0)
        {
            AppLog.Warn("No valid shortcut in settings; falling back to Win+V.");
            HotkeyGesture.TryParse("Win+V", out var winV);
            gestures = [winV];
        }

        // An isolated dev/test instance must never steal the shortcut from the installed app: a keyboard
        // hook installed later is called first and would swallow Win+V before the user's instance sees it.
        bool allowHook = current.UseKeyboardHookFallback;
        if (allowHook && paths.InstanceScope is not null && SingleInstance.IsRunning(AppPaths.DefaultInstanceName))
        {
            allowHook = false;
            AppLog.Info("Isolated instance while the installed BetterClipboard runs: not intercepting shortcuts with a keyboard hook.");
        }

        var result = await hotkeys.ApplyAsync(gestures, allowHook);
        HotkeyStatusChanged?.Invoke(this, EventArgs.Empty);
        tray?.SetTooltip(TrayTooltip(current));
        return result;
    }

    /// <summary>
    /// Lets go of every shortcut until <see cref="ApplyHotkeyAsync"/> runs again — so a restarting Explorer can register
    /// the shortcuts it was just given back (it registers them once, when it starts).
    /// </summary>
    /// <returns>A task completing when the shortcuts and the hook are released (at once before <see cref="Start"/>).</returns>
    public Task SuspendHotkeysAsync() => hotkeys?.DisableAsync() ?? Task.CompletedTask;

    /// <summary>
    /// Waits until another program — normally the restarted Explorer — has registered Win+key for each of
    /// <paramref name="keys"/>, polling every 250 ms. Call <see cref="SuspendHotkeysAsync"/> first: shortcuts BetterClipboard
    /// holds itself count as taken.
    /// </summary>
    /// <remarks>
    /// A key nobody registers (one Explorer does not use, or one another part of Windows holds already) simply ends the wait
    /// at the timeout or at once; the caller re-applies its shortcuts either way.
    /// </remarks>
    /// <param name="keys">Letters or digits of exactly Win+key shortcuts.</param>
    /// <param name="timeout">How long to wait at most.</param>
    /// <returns><see langword="true"/> when every key was taken before the timeout.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="keys"/> is <see langword="null"/>.</exception>
    public async Task<bool> WaitForShortcutsTakenAsync(IReadOnlyCollection<char> keys, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (hotkeys is null || keys.Count == 0)
        {
            return true;
        }

        var gestures = keys.Select(k => new HotkeyGesture(HotkeyModifiers.Win, char.ToUpperInvariant(k))).ToArray();
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            bool allTaken = true;
            foreach (var gesture in gestures)
            {
                if (!await hotkeys.IsTakenElsewhereAsync(gesture))
                {
                    allTaken = false;
                    break;
                }
            }

            if (allTaken)
            {
                return true;
            }

            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            await Task.Delay(250);
        }
    }

    /// <summary>
    /// Imports Windows' own clipboard history and pinned items.
    /// </summary>
    /// <returns>A human-readable summary for the settings page.</returns>
    public async Task<string> ImportWindowsHistoryAsync()
    {
        try
        {
            var importer = new WindowsHistoryImporter();
            var result = await Task.Run(() => importer.ReadAllAsync());
            int created = await History.ImportAsync(result.Captures);

            // The log stays English whatever the interface language (the developer reads it); the returned summary is
            // shown in Settings, so it follows the interface language.
            AppLog.Info($"Imported {created} new item{(created == 1 ? "" : "s")} from Windows " +
                        $"({result.Captures.Count} found; Win+V history: {Describe(result.HistoryStatus, translate: false)}; pinned on disk: {result.PinnedOnDisk}).");
            return UiText.Plural(created, $"Imported {created} new item from Windows ", $"Imported {created} new items from Windows ") +
                   UiText.Format($"({result.Captures.Count} found; Win+V history: {Describe(result.HistoryStatus, translate: true)}; pinned on disk: {result.PinnedOnDisk}).");
        }
        catch (Exception ex)
        {
            AppLog.Error("Importing Windows clipboard history failed.", ex);
            return UiText.Format($"Import failed: {ex.Message}");
        }

        // The state of Windows' own history in words: translated for Settings, English for the log.
        static string Describe(string status, bool translate) => status switch
        {
            "Success" => translate ? UiText.Translate("read") : "read",
            "ClipboardHistoryDisabled" => translate ? UiText.Translate("turned off in Windows") : "turned off in Windows",
            "AccessDenied" => translate ? UiText.Translate("access denied") : "access denied",
            _ => status,
        };
    }

    /// <summary>
    /// Applies the theme preference to a window's root element. Before the settings are loaded (the Microsoft Store
    /// edition's setup window is built that early), the theme the setup found is used: this edition's own saved choice,
    /// else that of the copy it replaces, else Windows' (AppController.Store.cs).
    /// </summary>
    /// <param name="root">The window content.</param>
    public void ApplyTheme(FrameworkElement root)
    {
        root.RequestedTheme = (settings?.Current.Theme ?? setupTheme) switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
    }

    /// <summary>
    /// Windows' first preferred language, the one WinUI gives every text that names none (<see cref="ReadWindowsFirstLanguage"/>).
    /// Read once: it changes while BetterClipboard runs only when the user reorders their languages, and then every window
    /// goes on with the fonts it has until the next start, like the rest of the interface.
    /// </summary>
    private static readonly Lazy<string?> WindowsFirstLanguage = new(ReadWindowsFirstLanguage);

    /// <summary>
    /// Names the language of everything a window shows (<see cref="UiLanguage.TextLanguage"/>), which decides the font of its
    /// Chinese characters and the voice of a screen reader. Every window calls it once, before it draws anything; without it
    /// a Chinese interface on an English Windows comes in a Japanese font.
    /// </summary>
    /// <remarks>
    /// The elements below the root inherit the name, and WinUI hands it on to their tooltips, menus and flyouts. Footgun: not to
    /// a popup or a dialog made in code, nor to a teaching tip, which have no parent to inherit it from. Those name it themselves
    /// (<c>Language = Root.Language</c>, <c>ClipboardFlyout.OpenTip</c>). Never throws.
    /// </remarks>
    /// <param name="root">The window's content.</param>
    public static void ApplyTextLanguage(FrameworkElement root) => ApplyTextLanguage(root, UiText.Current);

    /// <summary>
    /// <see cref="ApplyTextLanguage(FrameworkElement)"/> for words in a given language: a window that can show another one than the
    /// interface's (What's new, CLAUDE.md §2.96), and what stands in it in a language of its own.
    /// </summary>
    /// <param name="root">The element whose words, and those of everything below it, are in that language.</param>
    /// <param name="textLanguage">The language of the words.</param>
    public static void ApplyTextLanguage(FrameworkElement root, UiLanguage textLanguage)
    {
        string language = textLanguage.TextLanguage(WindowsFirstLanguage.Value);
        try
        {
            root.Language = language;
        }
        catch (Exception ex)
        {
            // WinUI refuses a name it cannot read, and this one may be Windows' own. A window in Windows' fonts costs less than
            // one that is never built.
            AppLog.Warn($"WinUI did not take {language} as the language of a window's text ({ex.GetType().Name}: {ex.Message}); it keeps Windows' own.");
        }
    }

    /// <summary>Asks Windows for the user's first preferred language, for <see cref="WindowsFirstLanguage"/>.</summary>
    /// <returns>
    /// Its name as Windows gives it (<c>en-US</c>, <c>zh-Hans-CN</c>); the display language's when Windows does not answer.
    /// </returns>
    private static string? ReadWindowsFirstLanguage()
    {
        try
        {
            // Not ApplicationLanguages, where WinUI looks: in the Store edition that list starts with the interface language
            // (ApplyLanguageToWindowsText), which would hide a Chinese Windows behind an English interface.
            return global::Windows.System.UserProfile.GlobalizationPreferences.Languages.FirstOrDefault();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Windows did not name the user's languages ({ex.GetType().Name}: {ex.Message}); its display language stands in for the first of them.");
            return CultureInfo.CurrentUICulture.Name;
        }
    }

    /// <summary>
    /// Has the close button of a window whose content reaches into the title bar follow the theme <see cref="ApplyTheme"/> gave
    /// that content. Windows colors the button by its own app mode: with BetterClipboard on Dark and Windows on Light it was
    /// black on black, and with the two the other way round white on white.
    /// </summary>
    /// <remarks>
    /// Nothing is set while BetterClipboard follows Windows: its own color is right then, also when its mode changes while the
    /// window is open. Not for Settings and the Microsoft Store edition's setup, whose title bar Windows draws whole
    /// (<see cref="Interop.WindowInterop.SetDarkTitleBar"/>). Never throws.
    /// </remarks>
    /// <param name="titleBar">The window's title bar, once its content was extended into it.</param>
    public void ApplyTitleBarTheme(AppWindowTitleBar titleBar)
    {
        var theme = settings?.Current.Theme ?? setupTheme;
        if (theme == AppTheme.System)
        {
            return;
        }

        try
        {
            titleBar.PreferredTheme = theme == AppTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        }
        catch (Exception ex)
        {
            // Called while a window is built, on every version of Windows it runs on: a button in the wrong color costs less
            // than a language picker that never opens.
            AppLog.Warn($"A window's title bar did not take the theme ({ex.GetType().Name}: {ex.Message}); its close button keeps Windows' color.");
        }
    }

    /// <summary>
    /// Shows a Background transparency level on the panel while Settings' slider is dragged, before it is saved: Settings
    /// writes the file once the drag settles (every save makes Settings reload, too slow for each step of a drag), and the
    /// saved level then reaches the panel through the settings change as usual (CLAUDE.md §2.58). UI thread only; nothing
    /// happens before the panel exists, which reads the saved level when it is built.
    /// </summary>
    /// <param name="level">The level, 0 (most frosted) to 100 (clearest); clamped.</param>
    public void PreviewBackgroundTransparency(int level) => flyout?.PreviewBackdropLevel(level);

    /// <summary>
    /// Loads an image entry as full-resolution PNG bytes, for what must hand a PNG file on (<em>Save to temp and</em>). The
    /// image overlays read <see cref="GetImageForDisplayAsync"/> instead: it never encodes.
    /// </summary>
    /// <param name="id">An image entry's id.</param>
    /// <param name="cancellationToken">Cancels a load whose overlay was dismissed before it finished.</param>
    /// <returns>
    /// PNG bytes — the stored PNG when the producer put one on the clipboard, else a WIC encode of the stored DIB — or
    /// <see langword="null"/> when the entry has no decodable image (the caller then falls back to the card thumbnail).
    /// </returns>
    /// <exception cref="OperationCanceledException">The load was cancelled.</exception>
    public async Task<byte[]?> GetImagePngAsync(long id, CancellationToken cancellationToken = default)
    {
        // Only the picture the panel shows is read: an entry copied from an app may hold a PNG and a DIB of tens of
        // megabytes side by side, and every hover over an image card preloads its picture (ClipboardFlyout.ImagePreview).
        var primary = await History.GetFirstFormatAsync(id, ContentClassifier.PrimaryImageFormats).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (primary is null)
        {
            return null;
        }

        // Prefer the stored PNG as-is (lossless, no re-encode); fall back to encoding the stored bitmap.
        return primary.Name is ClipFormatNames.Png or ClipFormatNames.PngMime
            ? primary.Data
            : await imageExporter.ToPngAsync([primary], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Loads an image entry for the image overlays (hover peek, eye-icon viewer) as an encoded file an image decoder reads
    /// directly: the stored PNG as it is, or the stored bitmap wrapped as a .bmp file — never re-encoded.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why not <see cref="GetImagePngAsync"/>: for a copy that holds only a bitmap (a PrintScreen copy, many apps' image
    /// copies), that encodes a PNG first. For a 3840 × 2400 picture the overlay took 1.4 s in a test desktop, 0.8 s with the
    /// bitmap shown as it is (CLAUDE.md §2.53), and a real screenshot compresses worse than that test picture (1.7 to 2.0 s,
    /// §6 until then). A .bmp file is the bitmap with a 14-byte header in front, so decoding it copies its pixels. The PNG
    /// path read the same .bmp file through the same decoder (<see cref="WicImageExporter"/>), so both show the same
    /// pixels, alpha included.
    /// </para>
    /// <para>
    /// For the overlays only: <em>Save to temp and</em> and <c>bclip get</c> still make a PNG file.
    /// </para>
    /// </remarks>
    /// <param name="id">An image entry's id.</param>
    /// <param name="cancellationToken">Cancels a load whose overlay was dismissed before it finished.</param>
    /// <returns>
    /// PNG or BMP bytes, or <see langword="null"/> when the entry has no image or its bitmap is malformed (the caller then
    /// falls back to the card thumbnail).
    /// </returns>
    /// <exception cref="OperationCanceledException">The load was cancelled.</exception>
    public async Task<byte[]?> GetImageForDisplayAsync(long id, CancellationToken cancellationToken = default)
    {
        // The one format the overlays show, read the way GetImagePngAsync reads it: never the DIB next to a PNG.
        var primary = await History.GetFirstFormatAsync(id, ContentClassifier.PrimaryImageFormats).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (primary is null)
        {
            return null;
        }

        if (primary.Name is ClipFormatNames.Png or ClipFormatNames.PngMime)
        {
            return primary.Data;
        }

        try
        {
            return DibImage.ToBmpFile(primary.Data);
        }
        catch (FormatException ex)
        {
            // A producer's bitmap can be malformed: the overlay shows the card's thumbnail instead (content-free line).
            AppLog.Warn($"The bitmap of entry {id} ({primary.Data.Length:N0} bytes) could not be shown: {ex.Message}");
            return null;
        }
    }

    /// <summary>Opens the data folder in Explorer.</summary>
    /// <remarks>
    /// Started from a thread-pool thread and not awaited: a start through the shell runs Windows' own message loop, which
    /// must not run inside the button's click on the UI thread (CLAUDE.md §4). A failure is logged.
    /// </remarks>
    public void OpenDataFolder()
    {
        string folder = paths.DataDirectory;
        _ = Task.Run(() =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                // Nothing is waiting for this start: a failure that escaped would only reach the unobserved-task log.
                AppLog.Warn($"Opening the data folder in Explorer failed: {ex.Message}");
            }
        });
    }

    /// <summary>
    /// Restarts BetterClipboard: Settings' <em>Restart now</em>, after the interface language changed (XAML words a window
    /// once, when it is built, so a new language needs new windows), or after a pick of a font Windows installed while the
    /// app ran (WinUI reads Windows' fonts once per process, CLAUDE.md §2.79). Starts a new process that waits for this one
    /// (<see cref="StartupOptions.RestartSwitch"/>), then exits this one the usual way, queued captures drained. The new
    /// process opens Settings, in the new language and with the new fonts.
    /// </summary>
    /// <returns>
    /// Whether the new process started. When it did not, this one keeps running and the failure is logged: a restart that
    /// left no BetterClipboard behind would silently stop recording copies.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Capture pauses for the second or two between the two processes: a copy made in that moment is not recorded (it is
    /// still on the clipboard, and Windows' own history has it).
    /// </para>
    /// <para>
    /// The new process is started from a thread-pool thread and awaited: a start through the shell runs Windows' own
    /// message loop, which must not run inside Settings' click on the UI thread (CLAUDE.md §4). Its failures still come
    /// back here, so a restart that did not start keeps this process running.
    /// </para>
    /// </remarks>
    public async Task<bool> RestartAsync()
    {
        if (ClosingDown)
        {
            return false;
        }

        try
        {
            using var self = Process.GetCurrentProcess();
            var target = new RestartTarget(self.Id, self.StartTime.ToUniversalTime().Ticks);

            // ShellExecute, so the new process inherits none of this one's handles (a script that redirected this one's
            // output must not wait for the restarted app); it still inherits this process's environment, so an isolated
            // instance (BETTERCLIPBOARD_DATA_DIR) comes back as itself, and its rights.
            var start = new ProcessStartInfo(ExecutablePath, $"{StartupOptions.RestartSwitch} {target.ToArgument()}")
            {
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory,
            };
            // From the pool (the remarks say why); the await hands a failure to the catch below unwrapped.
            await Task.Run(() => Process.Start(start)?.Dispose()).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            AppLog.Error("Restarting failed: the new BetterClipboard process did not start, so this one keeps running.", ex);
            return false;
        }

        AppLog.Info("Restarting (Settings' Restart now).");
        await ExitAsync();
        return true;
    }

    /// <summary>
    /// Stops everything (draining queued captures) and ends the process.
    /// </summary>
    /// <returns>A task completing just before the app exits.</returns>
    public async Task ExitAsync()
    {
        if (exiting)
        {
            return;
        }

        exiting = true;
        AppLog.Info("Exiting.");

        // Before anything that can stall or fail: this end is meant, so the crash watcher leaves and never starts the app
        // again, whatever the exit code turns out to be (AppController.CrashRecovery.cs).
        StopCrashRecovery();

        // A Store update switch under way is called off unless it said go, so its helper never starts a BetterClipboard this
        // exit did not hand over to it; one that said go is this exit's reason, and its helper waits for it to end
        // (AppController.StoreUpdate.cs).
        StopStoreUpdates();

        // Then the deadline (AppController.CloseRequest.cs): an exit that stalls from here on ends the process 15 s from now,
        // so that neither Windows (which would count a hang) nor a new start (which only signals this instance) waits on it.
        // A close request started it already, with its own reason; this call then keeps that one.
        StartExitDeadline("Exit, --exit, an update's installer, a restart or the setup's Quit");

        // Release the shortcut first so Win+V instantly belongs to Windows again.
        hotkeys?.Dispose();

        // An open editor's unsaved change is kept now, before anything stops: its write is queued at once and the history
        // drains it below. The window closes only after the history has stopped, too late to keep it then (CLAUDE.md §2.71).
        flyout?.KeepUnsavedEditForExit();

        // The rating banner's count since its last write (at most nine pastes) would be lost otherwise; written while the
        // settings can still be written (CLAUDE.md §2.75).
        SaveRatingPromptAtExit();

        // No more requests to GitHub, and a download in flight is cancelled. An installer that asked for this exit keeps
        // running: it waits for this process to end before it replaces the files.
        await DisposeUpdatesAsync();

        // Nor to the error-report Worker: a send in flight is cancelled (the report stays for the next start), and an open
        // error-report window closes (AppController.ErrorReports.cs).
        StopErrorReports();

        // A start that still waits is called off, and a repair of the history stops and leaves the file as it was; settings
        // changed while their file could not be read get their last chance (AppController.StartWait.cs).
        await StopStartWaitAsync();

        // Stop answering bclip before the history it reads from is drained and disposed.
        await SetCommandLineAsync(enabled: false);

        // Everything that watches folders, at the same time: each may wait a moment for a file in hand, or for a drive that
        // does not answer, and one after the other they could use up the time the history needs for its last copies.
        await Task.WhenAll(
            // The ShareX watch before the history closes: a screenshot delivered after that would fail, and the catch-up
            // marker must only move for screenshots that were really stored.
            shareX?.DisposeAsync().AsTask() ?? Task.CompletedTask,

            // Same for the Screenshots folder watch (the Snipping tab).
            DisposeSnippingAsync(),

            // Same for Notepad++: a tab's version must only be recorded while the history runs (the next start catches up).
            DisposeNotepadPlusPlusAsync(),

            // Same for the prompt archives: a file's checkpoint must only move with the prompts stored up to it.
            DisposePromptArchivesAsync());

        // Same for the Win+R watch: its snapshot must only move past runs that were really stored, and a rescan
        // in flight is cancelled (the next start finds those runs again).
        if (runHistory is not null)
        {
            await runHistory.DisposeAsync();
        }

        // The cmd reader writes its kept list through the history: stop it (a read in flight finishes) first.
        await DisposeShellHistoriesAsync();

        // Its reply window lives on its own thread; nothing it holds needs the history.
        everything?.Dispose();
        everything = null;

        // The font watcher's window and thread too (AppController.Fonts.cs).
        DisposeFonts();
        tray?.Dispose();
        monitor?.Dispose();
        if (history is not null)
        {
            await history.DisposeAsync();
        }

        flyout?.CloseForExit();
        settingsWindow?.Close();
        whatsNewWindow?.Close();

        // An exit from the tray while the first start's picker is open closes it, which keeps its selected language.
        languageWindow?.Close();

        // An exit while the Microsoft Store edition's setup is open (its own Quit, or --exit from a script) closes its
        // window; whoever waits for a button there gets "quit" and finds the app exiting. The field stays: the setup's
        // own code still holds on to the window for a moment, and a closed window ignores what it is asked.
        setupWindow?.CloseWhenDone();

        // After every window: Settings hands its last changes over as it closes (AppController.StartWait.cs).
        await SaveSettingsAtExitAsync();
        AppLog.Shutdown();
        Application.Current.Exit();
    }

    /// <summary>
    /// Handles the global shortcut (UI thread): opens the panel, closes it when it is in front, and brings a pinned panel
    /// that waits behind another app forward (<see cref="PanelShortcut.Decide"/>, CLAUDE.md §2.55).
    /// </summary>
    /// <param name="context">Where the user was when pressing it.</param>
    private void OnHotkey(ForegroundContext context)
    {
        // An exit (or a silent restart's hand-over) is under way: building the panel now would race its teardown. During a
        // silent restart the new process holds the shortcuts by then and opens the panel itself (RestartBridge).
        if (ClosingDown)
        {
            return;
        }

        // No panel yet: the press came before the warm-up, or while the panel is being built. Nothing is open, so it opens the
        // panel. Not built here, but in ShowFlyout, which looks first whether another window comes before it: a panel built
        // while the language picker still asks would keep its labels in a language the user did not choose.
        if (flyout is not { } window)
        {
            ShowFlyout(context);
            return;
        }

        // Cards of the panel in the user's hand: it stays where it is until they are let go, and a new summon would take it to
        // another place under them (ClipboardFlyout.DragOut.cs). The keys typed next are the app's.
        if (window.IsCarryingCards)
        {
            context.TypeAhead?.Cancel();
            return;
        }

        // In front: its window, or — shown without the keyboard (ClipboardFlyout.Focusless.cs) — taking the keys while the
        // app keeps the focus. Pressed again then, the shortcut closes the panel, as it does with the keyboard.
        bool inFront = ForegroundHelper.IsForeground(window.Handle) || window.TakesKeysWithoutFocus;

        // Out of sight while a program still works on cards dropped into it, the panel is not there to be closed: the user wants it
        // back (ClipboardFlyout.DropPaste.cs).
        switch (PanelShortcut.Decide(window.IsOpen && !window.IsAside, window.StaysOpen, inFront))
        {
            case PanelShortcutAction.Close:
                // Pressing the shortcut again while the flyout is up closes it, like Win+V does; a pinned one too (the user
                // closed it, and it opens pinned again next time).
                window.CloseByUser(restoreFocus: true);
                return;
            case PanelShortcutAction.BringForward:
                // The pinned panel waits behind the app the user types in: it takes the keyboard where it stands, and its
                // next paste goes into that app (the owner's choice, 2026-11-20).
                BringPinnedForward(window, context);
                return;
            default:
                ShowFlyout(context);
                return;
        }
    }

    /// <summary>
    /// Gives the keyboard to the pinned panel on screen, making the window the user was in (<paramref name="context"/>) the
    /// target of its next paste when it names one: a context from the tray names none, and then the window the tracker saw
    /// last stays the target.
    /// </summary>
    /// <param name="window">The panel (open and pinned).</param>
    /// <param name="context">Where the user was when asking.</param>
    private void BringPinnedForward(ClipboardFlyout window, ForegroundContext context)
    {
        // Start or Search over the pinned panel, or another shell surface in front: closed first, unless the panel stands
        // beside Start or Search already, where it takes the keys and pastes into the search box (CLAUDE.md §2.61).
        if (MustCloseShellSurface(window, context, bringForward: true))
        {
            CloseShellSurfaceThenSummon(context);
            return;
        }

        if (context.TargetWindow != 0 && context.TargetWindow != window.Handle)
        {
            pasteTarget = context;
        }

        // A panel shown without the keyboard takes the keys again over the window the user types in now; from the tray (no
        // window) it takes the keyboard the usual way.
        window.BringForward(context);
    }

    /// <summary>
    /// A click in the pinned panel has begun something that goes on with keys (<c>ClipboardFlyout.TakeKeysAgain</c>): the panel takes
    /// them as if the shortcut had been pressed in the window its next paste goes into.
    /// </summary>
    internal void GiveKeysToPanel()
    {
        if (!ClosingDown && flyout is { IsOpen: true } panel)
        {
            BringPinnedForward(panel, pasteTarget ?? ForegroundContext.CursorOnly());
        }
    }

    /// <summary>
    /// The longest a summon waits for a shell surface it closed with Esc to leave the foreground (<see cref="CloseShellSurfaceAsync"/>).
    /// Measured: 17 to 45 ms for Start in a test desktop; the rest is room for a busy PC.
    /// </summary>
    private static readonly TimeSpan ShellSurfaceCloseTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Whether a summon over <paramref name="context"/> must close a shell surface first (CLAUDE.md §2.61): one was in front
    /// (Start, Search, Quick settings, the notification center, Task View), and the panel cannot open beside it — not Start or
    /// Search, the panel would take the keyboard (the setting is off), or there is no room beside it
    /// (<see cref="ClipboardFlyout.CanOpenBeside"/>).
    /// </summary>
    /// <param name="window">The panel, which knows the room it needs and whether it may stand there.</param>
    /// <param name="context">Where the user was when asking.</param>
    /// <param name="bringForward">The pinned panel on screen is brought forward where it stands (not placed anew).</param>
    /// <returns><see langword="true"/> to close the surface before the panel shows.</returns>
    private static bool MustCloseShellSurface(ClipboardFlyout window, ForegroundContext context, bool bringForward) =>
        context.Surface.Kind != ShellSurfaceKind.None && !window.CanOpenBeside(context, bringForward);

    /// <summary>
    /// Closes the shell surface in front, then summons the panel over the window in front afterwards, as if the shortcut had
    /// been pressed there: the pinned panel is brought forward when it shows, otherwise the panel opens (UI thread).
    /// </summary>
    /// <param name="context">The summon's context; its window is the surface.</param>
    /// <remarks><c>async void</c>: started from the shortcut's handler, awaited by nobody; it catches everything itself.</remarks>
    private async void CloseShellSurfaceThenSummon(ForegroundContext context)
    {
        try
        {
            var after = await CloseShellSurfaceAsync(context);
            if (exiting)
            {
                return;
            }

            // The panel may have been closed, opened or pinned meanwhile (the wait is up to half a second): decided anew.
            // The surface is cleared in the new context, so nothing is closed a second time.
            if (flyout is { IsOpen: true, StaysOpen: true } pinned)
            {
                BringPinnedForward(pinned, after);
            }
            else
            {
                ShowFlyout(after);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Opening the panel past Start, Search or another shell surface failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Closes the shell surface <paramref name="context"/> names, the way Esc does, and logs it (content-free): Windows then
    /// gives the foreground back to the window the user was in before opening it (<see cref="ShellSurfaces.CloseAsync"/>).
    /// </summary>
    /// <param name="context">The context whose window is the surface.</param>
    /// <returns>The context of the window in front afterwards, its surface cleared.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    internal async Task<ForegroundContext> CloseShellSurfaceAsync(ForegroundContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var kind = context.Surface.Kind;
        long started = Stopwatch.GetTimestamp();
        var after = await ShellSurfaces.CloseAsync(context, ShellSurfaceCloseTimeout);
        long elapsed = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        string what = kind == ShellSurfaceKind.Search ? "Start or Search" : "Quick settings, the notification center or Task View";
        AppLog.Info(after.TargetWindow != context.TargetWindow
            ? $"Closed {what} in {elapsed} ms (the way Esc does) to show the panel over the window in front then."
            : $"{what} did not close within {elapsed} ms of an Esc; the panel may show under it.");
        return after;
    }

    /// <summary>
    /// The panel beside Start or Search takes the keyboard (a click into its search box, Ctrl+F, a viewer; CLAUDE.md §2.61):
    /// nothing can take the keyboard from Start, so it is closed first, and the panel's next paste goes into the window in
    /// front then instead of the search box. A no-op when the paste target is no shell surface.
    /// </summary>
    /// <returns>A task completing once the surface left the foreground (or the wait ended).</returns>
    internal async Task CloseShellSurfaceForKeyboardAsync()
    {
        if (pasteTarget is not { Surface.Kind: not ShellSurfaceKind.None } surfaceContext)
        {
            return;
        }

        var after = await CloseShellSurfaceAsync(surfaceContext);

        // The window Windows gave the foreground back to; never the panel itself, which stays unable to activate until the
        // surface is gone for exactly this reason.
        if (after.TargetWindow != 0 && after.TargetProcessId != (uint)Environment.ProcessId)
        {
            pasteTarget = after;
        }
        else if (pasteTarget == surfaceContext)
        {
            // No other window took the foreground: no target, as for a panel opened from the tray, rather than a hidden Start.
            pasteTarget = ForegroundContext.CursorOnly();
        }
    }

    /// <summary>
    /// A window of another app took the foreground while the pinned panel shows (<c>ForegroundTracker</c>, UI thread): it is
    /// where the panel's next paste goes, as if the shortcut had been pressed there (CLAUDE.md §2.55). Ignored once the panel
    /// is put away or unpinned, when the next summon captures its own target.
    /// </summary>
    /// <param name="window">The window (never 0, never one of this process's, never the taskbar, Start or Alt+Tab).</param>
    internal void NoteForeignForeground(nint window)
    {
        if (ClosingDown || window == 0 || flyout is not { IsOpen: true, StaysOpen: true })
        {
            return;
        }

        pasteTarget = ForegroundContext.ForWindow(window);
    }

    /// <summary>
    /// Gets the panel, building it on first use: normally in the warm-up, a few seconds after the start. The only way to it, so
    /// that there is never a second one (<see cref="WindowBuild"/>, which has the report and the reproduction).
    /// </summary>
    /// <param name="request">
    /// The caller's own work from its start, run later when the panel is being built right now (the caller then runs inside its
    /// constructor, as a Win+V does); <see langword="null"/> when nothing is to be done then.
    /// </param>
    /// <param name="window">The panel, or <see langword="null"/> when this returns <see langword="false"/>.</param>
    /// <returns>
    /// <see langword="true"/> to go on with the panel; <see langword="false"/> when the caller has nothing left to do: its
    /// request waits, a newer one was carried out in its place, or the app is closing.
    /// </returns>
    private bool TryGetPanel(Action? request, [NotNullWhen(true)] out ClipboardFlyout? window)
    {
        if (request is not null && panelBuild.IsRunning)
        {
            AppLog.Info("The panel was asked for while it was being built; it opens as soon as it is ready.");
        }

        if (!panelBuild.TryGet(ref flyout, () => new ClipboardFlyout(this), request, out window))
        {
            return false;
        }

        // A close request from Windows runs inside the constructor too: nothing is shown or warmed up for an app that is on its
        // way out, and its exit closes the panel it finds in the field now.
        if (ClosingDown)
        {
            window = null;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Decides about the titles an earlier version gave their places: the ones that stand where Settings puts titles go where it
    /// says from now on, the others keep their place (<see cref="ClipStore.SortTitlePlaces"/>, CLAUDE.md §2.73). Before anything
    /// reads the history, so no card is drawn with what was decided about it still open.
    /// </summary>
    /// <remarks>
    /// Not while the user's settings could not be read (CLAUDE.md §2.88): where they put titles is not known then, and it is
    /// decided once. The next start does it. Nor does a failure keep the app from starting: every title stands where it stood.
    /// </remarks>
    /// <param name="store">The opened history.</param>
    private void SortTitlePlaces(ClipStore store)
    {
        if (settings is not { HasUnreadFile: false } known)
        {
            return;
        }

        try
        {
            int sorted = store.SortTitlePlaces(known.Current.CardTitlePlaceValue);
            if (sorted > 0)
            {
                AppLog.Info($"{sorted:N0} card title(s) an earlier version placed were looked at: the ones at the place Settings names follow it from now on.");
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"The places of the titles an earlier version gave could not be looked at; the next start tries again: {ex.Message}");
        }
    }

    /// <summary>
    /// Records an opened history store as the one this app runs on: keeps what <see cref="StorageInfo"/> shows and writes
    /// the log line. For a store <see cref="OpenMachineBoundHistory"/> just opened, and for one the Microsoft Store
    /// edition's setup opened to check a history it brought over.
    /// </summary>
    /// <param name="opened">The opened store with what happened while opening it.</param>
    /// <returns>The store itself.</returns>
    private ClipStore NoteStoreOpened(MachineBoundHistoryResult opened)
    {
        StorageInfo = opened;

        // Ids and flags only — never the key, the binding or the identifiers they come from.
        AppLog.Info($"History store {opened.StoreId} opened (encrypted: {opened.Store.IsEncrypted}, new key: {opened.CreatedKey}, " +
                    $"adopted legacy: {opened.AdoptedLegacyDatabase}, encrypted legacy in place: {opened.Store.MigratedFromPlaintext}).");

        // Once per store, at the first start of a version with the longer previews (CLAUDE.md §2.57): a count, never content.
        if (opened.Store.RebuiltPreviews > 0)
        {
            AppLog.Info($"Rebuilt {opened.Store.RebuiltPreviews} preview(s) that earlier versions cut short, so cards set to show many lines fill them.");
        }

        if (opened.QuarantinedDirectory is not null)
        {
            AppLog.Warn($"The previous history could not be opened and was set aside at '{opened.QuarantinedDirectory}': {opened.QuarantineReason}");
        }

        if (opened.KeyRestored)
        {
            AppLog.Warn("The history's key file was missing or damaged and was written again from its copy.");
        }

        if (opened.FinishedRepair)
        {
            AppLog.Warn("A repair of the history that was interrupted has been finished: the repaired file is in place, the damaged one beside it.");
        }

        if (opened.Repair is { } repair)
        {
            AppLog.Warn($"The history was damaged and has been repaired: {repair.Describe()}. The damaged file is kept as '{Path.GetFileName(repair.DamagedPath)}'.");
        }

        return opened.Store;
    }

    /// <summary>
    /// The paste target: the window captured when the flyout was summoned, or — while a pinned panel shows — the window of
    /// another app the user was in last (<see cref="NoteForeignForeground"/>); 0 when none.
    /// </summary>
    internal nint PasteTargetWindow => pasteTarget?.TargetWindow ?? 0;

    /// <summary>
    /// Whether the app is on its way out (<see cref="ClosingDown"/>): <see cref="ExitAsync"/> has begun, and the
    /// integrations and then the history are being stopped, or an exit was asked for and is queued. The panel starts no list
    /// load from then on (<c>FlyoutViewModel.ReloadAsync</c>).
    /// </summary>
    /// <remarks>
    /// Why the panel needs to know: a stopping integration still announces its last status change, and a panel that is in
    /// that integration's tab answers with a reload. That load would still be reading when the store closes, and its end
    /// — on whatever thread is left — was logged as an error ("Loading the flyout list failed", seen 2026-10-09 with the
    /// panel in the Cmd tab), although nothing was wrong. A panel that opens in the tab last chosen is in such a tab far
    /// more often than one that always opened in "All".
    /// </remarks>
    internal bool IsExiting => ClosingDown;

    /// <summary>Capture options for the clipboard thread, from the current settings snapshot.</summary>
    /// <returns>The options.</returns>
    /// <param name="current">Settings snapshot for both the reader and history policy.</param>
    private CaptureOptions CreateCaptureOptions(AppSettings current)
    {
        return new CaptureOptions
        {
            Rules = RulesOf(current),
            PreserveAllFormats = current.PreserveAllFormats,
            CaptureImages = current.CaptureImages,
            CaptureFiles = current.CaptureFiles,
            MaxItemBytes = current.MaxItemSizeMB * 1024L * 1024L,
        };
    }

    /// <summary>
    /// Whether a panel position puts the panel by the text caret, so that a summon must find the caret: "Next to the text
    /// cursor", and any value no version knows, which <see cref="FlyoutPositioner.ChooseScreen"/> also counts as it.
    /// </summary>
    /// <remarks>
    /// Only these placements make a summon ask an app without a Win32 caret for its accessibility caret
    /// (<see cref="ForegroundContext.WithAccessibleCaret"/>), which can hold the panel up to
    /// <see cref="AccessibleCaret.DefaultDeadline"/> and starts Firefox's accessibility.
    /// </remarks>
    /// <param name="placement">The placement (<see cref="AppSettings.Placement"/>).</param>
    /// <returns><see langword="true"/> unless the panel goes next to the mouse or centered.</returns>
    private static bool PlacesByCaret(FlyoutPlacement placement) =>
        placement is not (FlyoutPlacement.NearCursor or FlyoutPlacement.CenterScreen);

    /// <summary>
    /// Reacts to settings changes (any thread): the capture rules and the update check at once, everything else on the UI
    /// thread, each in a step of its own (<see cref="CreateSettingsFollowers"/>).
    /// </summary>
    /// <remarks>
    /// Awaits nothing itself and keeps no snapshot: what follows a change after an await must follow the settings as they are
    /// by then (<see cref="SettingsFollowers"/> says what went wrong otherwise).
    /// </remarks>
    /// <param name="sender">The store.</param>
    /// <param name="changed">The settings of this change; the newest are read instead.</param>
    private void OnSettingsChanged(object? sender, AppSettings changed)
    {
        // Not from the event's snapshot: of two changes made on two threads, the older one may be heard of last.
        var updatedOptions = CreateCaptureOptions(Settings.Current);
        if (captureOptions.Rules.IsPaused && !updatedOptions.Rules.IsPaused)
        {
            monitor?.SkipCurrentOnResume();
        }

        captureOptions = updatedOptions;

        // Thread-safe and cheap (it announces a change only when the update settings themselves changed): the automatic
        // check follows its switch at once, and a skipped version stops highlighting the update button.
        ApplyUpdateSettings();
        ui.TryEnqueueGuarded(() => _ = settingsFollowers?.FollowAsync());
    }

    /// <summary>
    /// What follows a changed setting: each part of the app in a step of its own, so that a slow one (a lowered limit deletes
    /// for seconds) neither holds up the others nor brings back what was switched off meanwhile, and a failing one takes
    /// nobody with it (<see cref="SettingsFollowers"/>). Every step is idempotent: all of them run at every change, on the UI
    /// thread, and none begins once the app exits.
    /// </summary>
    /// <returns>The steps, in the order they begin.</returns>
    private SettingsFollowers CreateSettingsFollowers() => new SettingsFollowers(() => Settings.Current, () => exiting)
        .Add("the tray icon's tooltip", s => tray?.SetTooltip(TrayTooltip(s)))

        // The interface language once more, in a file of its own, for a start that cannot read settings.json.
        .Add("the copy of the interface language", s => KeepLanguageCopyAsync(s))
        .Add("the shortcuts", async s =>
        {
            // Only re-register when the shortcut inputs changed: re-registering drops and re-installs the
            // hook, which is cheap but would needlessly flicker the status text on unrelated edits.
            if ((string.Join('\n', s.OpenHotkeys), s.UseKeyboardHookFallback) != appliedHotkey)
            {
                await ApplyHotkeyAsync();
            }
        })
        .Add("the history's limits", async s =>
        {
            // Limits changed in Settings arrive here once it has closed (SettingsViewModel.Limits.cs); when the whole app is
            // closing, the next start prunes.
            var retention = RulesOf(s).Retention;
            if (retention == prunedFor)
            {
                return;
            }

            int removed = await History.PruneAsync();
            prunedFor = retention;
            if (removed > 0)
            {
                AppLog.Info($"The changed limits removed {removed:N0} item(s) from the history.");
            }
        })
        .Add("command-line access", async s =>
        {
            if (s.EnableCommandLine != IsCommandLineActive)
            {
                await SetCommandLineAsync(s.EnableCommandLine);
            }
        })
        .Add("the start of the other apps' tabs", _ =>
        {
            // After a start without the user's settings (AppController.StartWait.cs): now their switches are known.
            if (!integrationsStarted && !Settings.HasUnreadFile)
            {
                StartIntegrations();
            }
        })

        // The integration ignores an unchanged value.
        .Add("ShareX", s => shareX?.SetEnabledAsync(s.ImportShareXScreenshots) ?? Task.CompletedTask)

        // The Screenshots folder watch starts (first activation: from now on) or stops (forgetting its marker); the Snipping
        // tab follows the setting.
        .Add("the Snipping tab", ApplySnippingSettingsAsync)

        // Switching on imports what Windows remembers now, off clears the snapshot. The tab follows through
        // RunHistoryStatusChanged, which applying always raises.
        .Add("the Run tab", s => runHistory?.SetEnabledAsync(s.RecordRunHistory) ?? Task.CompletedTask)

        // The Cmd tab's reading starts or stops; both shell tabs follow.
        .Add("the shell tabs", ApplyShellSettingsAsync)

        // A lowered list limit applies at once (the Cmd tab's kept commands, the hidden lists); nothing when none changed.
        .Add("the lists' limits", ApplyListLimitsAsync)

        // An agent's archive reader starts (catching up from its checkpoints) or stops (the archive stays).
        .Add("the prompt tabs", ApplyPromptSettingsAsync)

        // Notepad++'s tabs start (first activation: an import) or stop (forgetting which entry is which tab), and the
        // opened-files watch starts or stops; the Notepad++ tab follows.
        .Add("the Notepad++ tab", ApplyNotepadPlusPlusSettingsAsync)
        .Add("the Everything tab", s =>
        {
            if (integrationsStarted && s.ShowEverythingTab != (everything is not null))
            {
                SetEverything(s.ShowEverythingTab);
            }
        })

        // A new keep time for the panel's memory re-arms its timer, and one already past asks for its trim
        // (AppController.Memory.cs).
        .Add("the panel's memory", _ => ApplyPanelMemorySetting())

        // Settings › App › Restart after a crash starts the crash watcher or tells it to stop
        // (AppController.CrashRecovery.cs).
        .Add("crash recovery", ApplyCrashRecoverySetting)

        // Settings › Privacy › Error reports: the crash capture follows the answer, and "Don't send" stops what is being sent
        // and deletes what was kept (AppController.ErrorReports.cs).
        .Add("error reports", ApplyErrorReportSetting)

        // The header's buttons follow Settings › Buttons in the panel, the pin its state, and a pinned panel starts or stops
        // following the window in front (ClipboardFlyout.KeepOpen.cs). The search box and the bottom bar follow their settings
        // (ClipboardFlyout.SearchPlace.cs). The cards are arranged as Settings › What cards show and Card titles say, show the
        // lines Settings › Lines per card asks for, and draw their titles bold or not, also while the panel shows
        // (ClipboardFlyout.TextPreview.cs). Always open in All, turned on while the
        // panel is closed, sends it back to All at once (ClipboardFlyout.Navigation.cs). A peek switched off in Settings ›
        // Panel › Peek on hover stops waiting at once, and the change is logged (ClipboardFlyout.HoverPeek.cs). The fonts
        // copied text is drawn in follow Settings › Panel › Text font: the cards at once, the viewers at their next text
        // (AppController.Fonts.cs). The tabs' order and the hidden ones follow a reset of all settings
        // (ClipboardFlyout.TabArrangement.cs). A panel not built yet reads them all when it is.
        .Add("the panel", _ =>
        {
            flyout?.ApplyTabArrangement();
            flyout?.ApplySearchBoxPlace();
            flyout?.ApplyBottomBar();
            flyout?.ApplyHeaderButtons();
            flyout?.ApplyCardArrangement();
            flyout?.ApplyCardLines();
            flyout?.ApplyCardTitles();
            flyout?.ApplyAlwaysOpenInAll();
            flyout?.ApplyHoverPeekSettings();
            ApplyTextFonts();
        });

    /// <summary>
    /// Keeps the interface language in its file of its own (<see cref="InterfaceLanguageCopy"/>), on the pool. Nothing while the
    /// user's settings could not be read: what applies then may be Windows' language, and must not replace the user's.
    /// </summary>
    /// <param name="current">The settings to follow.</param>
    /// <returns>A task completing once the copy is in line, or could not be written; never faults.</returns>
    private Task KeepLanguageCopyAsync(AppSettings current) =>
        Settings.HasUnreadFile ? Task.CompletedTask : Task.Run(() => InterfaceLanguageCopy.Keep(paths.InterfaceLanguagePath, current.InterfaceLanguage));

    /// <summary>
    /// Starts or stops the Everything integration (UI thread). Off disposes it, so BetterClipboard stops talking to
    /// Everything at once; on creates it and looks Everything up on the pool. Either way the tab and Settings are
    /// told, so the tab appears or disappears without waiting for the next summon. A failure is logged: the rest
    /// of the app keeps working without the tab.
    /// </summary>
    /// <param name="enabled">Desired state.</param>
    private void SetEverything(bool enabled)
    {
        if (enabled && everything is null)
        {
            try
            {
                var integration = new EverythingIntegration();
                integration.StatusChanged += (_, _) => ui.TryEnqueueGuarded(() => EverythingStatusChanged?.Invoke(this, EventArgs.Empty));
                everything = integration;
                _ = integration.RefreshAsync(forceInstallation: true);
            }
            catch (Exception ex)
            {
                AppLog.Error("Starting the Everything integration failed.", ex);
            }
        }
        else if (!enabled && everything is not null)
        {
            var integration = everything;
            everything = null;
            integration.Dispose();
            AppLog.Info("Everything tab switched off.");
        }

        ui.TryEnqueueGuarded(() => EverythingStatusChanged?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>
    /// Starts the ShareX integration without letting a failure escape into the fire-and-forget caller.
    /// </summary>
    /// <param name="integration">The integration.</param>
    /// <param name="enable">The <c>ImportShareXScreenshots</c> setting at startup.</param>
    /// <returns>A task completing once started (or failed, logged).</returns>
    private static async Task StartShareXAsync(ShareXIntegration integration, bool enable)
    {
        try
        {
            await integration.StartAsync(enable);
        }
        catch (Exception ex)
        {
            // ShareX support is optional: the rest of the app keeps working without it.
            AppLog.Error("Starting the ShareX integration failed.", ex);
        }
    }

    /// <summary>
    /// Starts the Win+R history without letting a failure escape into the fire-and-forget caller.
    /// </summary>
    /// <param name="integration">The integration.</param>
    /// <param name="enable">The <c>RecordRunHistory</c> setting at startup.</param>
    /// <returns>A task completing once started (or failed, logged).</returns>
    private static async Task StartRunHistoryAsync(RunHistoryIntegration integration, bool enable)
    {
        try
        {
            await integration.StartAsync(enable);
        }
        catch (Exception ex)
        {
            // Optional like ShareX: capture, paste and the other tabs keep working without it.
            AppLog.Error("Starting the Win+R history failed.", ex);
        }
    }

    /// <summary>
    /// Reads Windows' Win+R list now and stores the runs it shows since the last look (entering the Run tab), on
    /// top of the live watch. Never throws.
    /// </summary>
    /// <returns>How many entries were stored or refreshed (0 while the feature is off).</returns>
    public Task<int> RescanRunHistoryAsync() => runHistory?.RescanAsync("tab") ?? Task.FromResult(0);

    /// <summary>
    /// Runs a stored Win+R command again the way the Run dialog would (Ctrl+Enter on a command, or the card
    /// menu), then closes the panel and records the run, which moves the command to the top of the history.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Launch first, hide after.</b> The panel is the foreground window while the command starts, and Windows lets
    /// a process started by the foreground process bring its window to the front. Hiding first would hand the
    /// foreground back to the app below, and the new window could open behind it. The panel is then hidden
    /// without re-activating that app: the new window keeps the focus. While the panel leaves the keyboard with the app
    /// (CLAUDE.md §2.59) it is not the foreground window: a key that runs a command makes the panel take the keyboard first
    /// (ClipboardFlyout.TakeKeyboardBeforeLaunchAsync), and a click on the card menu is input this process received, which
    /// gives it the same leave (both measured 2026-11-21).
    /// </para>
    /// <para>
    /// Only offered for entries with a run time (<see cref="ClipEntry.HasRunHistory"/>): commands the user ran
    /// with Win+R before. Windows' own list is not written. The command never reaches the log — Win+R is where
    /// people paste one-off secrets too.
    /// </para>
    /// </remarks>
    /// <param name="entry">The entry (its <c>CF_UNICODETEXT</c> is the command).</param>
    /// <param name="asAdministrator">
    /// Run elevated where Windows can: Windows asks for consent first. A target Windows has no administrator mode for (a
    /// picture, a document, a folder, a link) is opened normally, as Win+R's Ctrl+Shift+Enter does
    /// (<see cref="RunCommandResult.WithoutAdministrator"/>).
    /// </param>
    /// <param name="ownerWindow">The panel's window, owner of the consent prompt.</param>
    /// <returns>How it ended, or <see langword="null"/> when the entry holds no single-line command or reading it failed (logged). Never throws.</returns>
    public async Task<RunCommandResult?> RunCommandAsync(ClipEntry entry, bool asAdministrator, nint ownerWindow)
    {
        try
        {
            if (await ReadRunCommandAsync(entry) is not { } command)
            {
                AppLog.Warn($"Entry {entry.Id} holds no single-line command to run.");
                return null;
            }

            var result = await RunCommandLauncher.RunAsync(command, asAdministrator, ownerWindow);

            // Content-free either way; the second form says why "as administrator" opened it normally, so a report of "no
            // administrator prompt" can be read from the log.
            AppLog.Info(result.WithoutAdministrator
                ? $"Ran entry {entry.Id} as a Win+R command, asked as administrator: Windows has no administrator mode for it, so it was opened without one, as Win+R's Ctrl+Shift+Enter does. {result.Describe()}"
                : $"Ran entry {entry.Id} as a Win+R command{(asAdministrator ? " as administrator" : string.Empty)}: {result.Describe()}");
            if (result.Outcome != RunCommandOutcome.Started)
            {
                return result;
            }

            flyout?.Dismiss(restoreFocus: false);
            if (runHistory is not null)
            {
                try
                {
                    await runHistory.RecordRunAsync(command);
                }
                catch (Exception ex) when (ex is InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
                {
                    // It ran; only its new place at the top is lost (shutting down, or the store failed).
                    AppLog.Warn($"Recording the run of entry {entry.Id} failed ({ex.GetType().Name}).");
                }
            }

            return result;
        }
        catch (Exception ex)
        {
            AppLog.Error($"Running entry {entry.Id} failed.", ex);
            return null;
        }
    }

    /// <summary>
    /// Whether Windows can run a stored Win+R command as administrator (<see cref="RunCommandLauncher.CanRunAsAdministrator(string)"/>):
    /// the card menu grays its "Run as administrator" when the answer is <see langword="false"/> (the owner's choice,
    /// 2026-11-21: a picture's item used to do nothing).
    /// </summary>
    /// <remarks>
    /// The command is read from the store and judged on the thread pool: judging it reads the file system (a shortcut's
    /// target, a network share that may not answer), which never belongs on the UI thread. Nothing is logged for a normal
    /// answer: the menu asks every time it opens.
    /// </remarks>
    /// <param name="entry">A card's entry with <see cref="ClipEntry.HasRunHistory"/>.</param>
    /// <returns>
    /// The answer, or <see langword="null"/> when only running tells, the entry holds no single-line command, or the
    /// question failed (logged, content-free). Never throws.
    /// </returns>
    public async Task<bool?> CanRunAsAdministratorAsync(ClipEntry entry)
    {
        try
        {
            if (await ReadRunCommandAsync(entry) is not { } command)
            {
                return null;
            }

            return await Task.Run(() => RunCommandLauncher.CanRunAsAdministrator(command));
        }
        catch (Exception ex)
        {
            // The menu keeps the item enabled then: a run asked as administrator still opens what Windows cannot elevate.
            AppLog.Warn($"Could not tell whether entry {entry.Id} can run as administrator ({ex.GetType().Name}).");
            return null;
        }
    }

    /// <summary>
    /// The single-line Win+R command a stored entry holds: its <c>CF_UNICODETEXT</c>, trimmed.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The command, or <see langword="null"/> when the entry has no text or more than one line (Win+R takes one).</returns>
    /// <exception cref="InvalidOperationException">Called before <see cref="Start"/> (<see cref="History"/> is not there yet).</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">The store could not be read.</exception>
    private async Task<string?> ReadRunCommandAsync(ClipEntry entry)
    {
        var formats = await History.GetFormatsAsync(entry.Id);
        var text = formats.FirstOrDefault(f => f.Name == ClipFormatNames.UnicodeText);
        var command = text is null ? string.Empty : UnicodeTextCodec.Decode(text.Data).Trim();
        return command.Length == 0 || command.AsSpan().IndexOfAny('\r', '\n') >= 0 ? null : command;
    }

    /// <summary>
    /// Adds the app folder (which holds <c>bclip.exe</c>) to the user PATH, so new terminals and AI tools
    /// can run <c>bclip</c> by name.
    /// </summary>
    /// <returns>
    /// A task giving <see langword="true"/> when the PATH changed; <see langword="false"/> when it was already there.
    /// </returns>
    /// <exception cref="UnauthorizedAccessException">The user environment is locked by policy.</exception>
    /// <exception cref="System.Security.SecurityException">The user environment is not accessible.</exception>
    /// <exception cref="IOException">The environment key could not be written (it was marked for deletion, say).</exception>
    /// <remarks>
    /// The change runs on a thread-pool thread: after writing the PATH, <see cref="UserPath"/> tells every top-level
    /// window of the session with <c>WM_SETTINGCHANGE</c> and waits up to 2 s for each one that is slow without being
    /// hung. On the UI thread that held Settings and the panel for as long, and a few slow windows could keep the crash
    /// watcher's heartbeat away for its whole minute, which ends the app as frozen (CLAUDE.md §2.85).
    /// </remarks>
    public async Task<bool> AddCommandLineToPathAsync()
    {
        string folder = CommandLineDirectory;
        bool changed = await Task.Run(() => UserPath.Add(folder)).ConfigureAwait(true);
        AppLog.Info(changed ? $"Added {folder} to the user PATH." : "bclip's folder was already on the user PATH.");
        return changed;
    }

    /// <summary>
    /// Starts or stops the bclip pipe server (idempotent, serialized). Failures are logged and surfaced
    /// through <see cref="CommandLineError"/> rather than thrown: the rest of the app keeps working.
    /// </summary>
    /// <param name="enabled">Desired state.</param>
    /// <returns>A task completing once the server is in the desired state (or failed to start).</returns>
    private async Task SetCommandLineAsync(bool enabled)
    {
        await commandLineGate.WaitAsync();
        try
        {
            if (enabled && commandLine is null && history is not null && monitor is not null)
            {
                var processor = new CliCommandProcessor(history, monitor, new WicImageExporter(), () => Settings.Current, CaptureStatisticsForCli, Version);
                var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("No user SID.");
                var server = new CliPipeServer(CliEndpoint.PipeName(sid, Process.GetCurrentProcess().SessionId, paths.InstanceScope), processor.ExecuteAsync);
                try
                {
                    server.Start();
                    commandLine = server;
                    CommandLineError = null;
                    AppLog.Info("Command-line access is on (bclip).");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // FirstPipeInstance failed: someone else holds the name. Never share it. Settings shows the error in the
                    // interface language; the log keeps it in English.
                    CommandLineError = UiText.Format($"The bclip pipe is already in use by another program ({ex.Message}).");
                    AppLog.Warn($"The bclip pipe is already in use by another program ({ex.Message}).");
                    await server.DisposeAsync();
                }
            }
            else if (!enabled && commandLine is not null)
            {
                var server = commandLine;
                commandLine = null;
                await server.DisposeAsync();
                AppLog.Info("Command-line access is off.");
            }
        }
        finally
        {
            commandLineGate.Release();
        }

        ui.TryEnqueueGuarded(() => CommandLineStatusChanged?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>The listener accounting in the command line's wire shape.</summary>
    /// <returns>The statistics, or <see langword="null"/> before capture started.</returns>
    private CliCaptureStats? CaptureStatisticsForCli() => monitor?.Statistics is { } s
        ? new CliCaptureStats(s.Notifications, s.Read, s.Captured, s.Superseded, s.SelfWrites, s.LockedOut, s.Recovered)
        : null;

    /// <summary>Builds the tray menu (tray thread).</summary>
    /// <returns>The items.</returns>
    private IReadOnlyList<TrayMenuItem> BuildTrayMenu()
    {
        // While the start waits there is neither a panel nor settings (AppController.StartWait.cs).
        if (startWait is { } wait)
        {
            return BuildStartWaitMenu(wait);
        }

        var current = Settings.Current;
        List<TrayMenuItem> items =
        [
            new TrayMenuItem(UiText.Format($"Open clipboard\t{current.OpenHotkey}"), () => ui.TryEnqueueGuarded(() => ShowFlyout(ForegroundContext.CursorOnly()))),
            new TrayMenuItem(UiText.Translate("Settings…"), () => ui.TryEnqueueGuarded(ShowSettings)),
            new TrayMenuItem(UiText.Translate("What's new"), () => ui.TryEnqueueGuarded(ShowWhatsNew)),
        ];

        // Only while an update waits that the user did not skip: the same condition that highlights the panel's update
        // button, so the menu never nags about a version they chose to pass over. The snapshot is safe to read here.
        if (UpdateStatus is { IsInstalling: false, IsSkipped: false, Offer: not null } waiting)
        {
            // "Install 0.2.9…" when the offer is the way back from a development build: "Update to" an older version misleads.
            items.Add(new TrayMenuItem(UpdateText.OfferAction(waiting), () => ui.TryEnqueueGuarded(ShowUpdate)));
        }

        items.Add(TrayMenuItem.Separator);
        items.Add(new TrayMenuItem(UiText.Translate("Pause capturing"), () => ui.TryEnqueueGuarded(() => Settings.Update(s => s with { IsCapturePaused = !s.IsCapturePaused })), IsChecked: current.IsCapturePaused));
        items.Add(TrayMenuItem.Separator);
        items.Add(new TrayMenuItem(UiText.Translate("Exit"), () => ui.TryEnqueueGuarded(() => _ = ExitAsync())));
        return items;
    }

    /// <summary>
    /// Makes the text WinUI words itself — a text box's Cut, Copy and Paste, the parts of its controls BetterClipboard
    /// never names — speak the interface language too, not Windows' display language: the process's preferred UI
    /// languages pick WinUI's <c>.mui</c> files (<see cref="ProcessLanguages"/>), and the Windows App SDK's language
    /// override picks the controls' resources.
    /// </summary>
    /// <remarks>
    /// Called before any window is built (settings read at start, or the first start's language picker), because text
    /// WinUI has already loaded keeps its language: like the interface itself, a change in Settings shows after a
    /// restart. Failures only leave that text in Windows' language, so they are logged and nothing else.
    /// </remarks>
    /// <param name="language">The interface language in effect.</param>
    private static void ApplyLanguageToWindowsText(UiLanguage language)
    {
        var names = language.WindowsLanguageNames;
        if (names.Count == 0)
        {
            return;
        }

        if (!ProcessLanguages.TryPrefer(names, out int error))
        {
            AppLog.Warn($"Windows did not take the interface language {language.Tag} for WinUI's own text (error {error}).");
        }

        try
        {
            Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = names[0];
        }
        catch (Exception ex)
        {
            // The override is the Windows App SDK's; an unpackaged app that cannot set it still has the .mui choice above.
            AppLog.Warn($"Setting the Windows App SDK's language override to {names[0]} failed: {ex.Message}");
        }

        AppLog.Info($"Interface language: {language.Tag} (WinUI's own text: {string.Join(", ", names)}; the windows name {language.TextLanguage(WindowsFirstLanguage.Value)}).");
    }

    /// <summary>
    /// Tray hover text reflecting capture state and shortcut, in the interface language <see cref="UiText.Language"/>
    /// names. Static: a silent restart's bridge words its tray icon before any controller exists (RestartBridge).
    /// </summary>
    /// <param name="current">Current settings.</param>
    /// <returns>The tooltip.</returns>
    internal static string TrayTooltip(AppSettings current) =>
        current.IsCapturePaused ? UiText.Translate("BetterClipboard — paused") : UiText.Format($"BetterClipboard — {current.OpenHotkey} to open");
}
