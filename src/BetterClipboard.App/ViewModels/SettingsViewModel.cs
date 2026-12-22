using System.Globalization;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Reports;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Startup;
using BetterClipboard.Core.Storage;
using BetterClipboard.Windows.Clipboard;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Integrations;
using BetterClipboard.Windows.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// Backs the settings window: two-way settings properties (each change is persisted immediately through
/// <see cref="Core.Settings.SettingsStore.Update"/>) plus read-only status for the shortcut, Windows'
/// own clipboard history, statistics and the import.
/// </summary>
/// <remarks>
/// UI thread only. While <see cref="Load"/> copies a snapshot into the properties, the generated
/// change hooks are muted (<c>loading</c>) so reading settings never writes them back.
/// </remarks>
public sealed partial class SettingsViewModel : ObservableObject
{
    /// <summary>
    /// The shortcut box's hint while it listens and holds nothing recorded yet (<see cref="HotkeyHint"/>), in the interface
    /// language (read each time: the language is set before Settings opens, but this class's statics may load earlier).
    /// </summary>
    private static string ListeningHint => UiText.Translate("Listening: press the shortcut, or type it. Enter adds it.");

    private readonly AppController controller;
    private bool loading;

    /// <summary>
    /// The shortcut texts of the last loaded settings (<see cref="AppSettings.OpenHotkeys"/>, main one first): what the
    /// rows show and what adding or removing a shortcut starts from.
    /// </summary>
    private IReadOnlyList<string> hotkeyTexts = [];

    /// <summary>
    /// The shortcut history of the last loaded settings (<see cref="AppSettings.HotkeyHistory"/>, most recent first): what the
    /// menu's "Used before" part is built from.
    /// </summary>
    private IReadOnlyList<string> hotkeyHistory = [];

    /// <summary>
    /// The text the recorder last wrote into the shortcut box, or <see langword="null"/>: lets
    /// <see cref="OnNewHotkeyTextChanged(string)"/> tell the recorder's own write from the user editing the box.
    /// </summary>
    private string? recordedHotkeyText;

    /// <summary>
    /// How long the Background transparency slider must rest before its level is saved: long enough that a drag saves once,
    /// short enough that closing Settings right after a change rarely needs <see cref="Close"/>'s save.
    /// </summary>
    private static readonly TimeSpan BackgroundTransparencySaveDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>The level the slider shows and the panel previews, not saved yet; <see langword="null"/> when saved.</summary>
    private int? pendingBackgroundTransparency;

    /// <summary>Saves the slider's level once it rested (<see cref="BackgroundTransparencySaveDelay"/>); created at its first move.</summary>
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? backgroundTransparencyTimer;

    /// <summary>
    /// The Keep the panel in memory slider's position, not saved yet; <see langword="null"/> when saved. A position, not the
    /// keep time it stands for: "Never release from memory" is a keep time of <see langword="null"/>, which would read as
    /// "nothing pending" here.
    /// </summary>
    private int? pendingPanelMemoryPosition;

    /// <summary>
    /// Saves the Keep the panel in memory slider's position once it rested (the transparency slider's
    /// <see cref="BackgroundTransparencySaveDelay"/>: a drag over twenty stops saves once); created at its first move.
    /// </summary>
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? panelMemoryTimer;

    /// <summary>
    /// Creates the view model and loads the current settings/status.
    /// </summary>
    /// <param name="controller">App controller.</param>
    public SettingsViewModel(AppController controller)
    {
        this.controller = controller;

        // Written in the saved (canonical) form: a preset labelled "Win+Alt+V" would come back as
        // "Alt+Win+V" once saved, so the box would change under the user right after picking it.
        HotkeyPresets = new[] { "Win+V", "Win+Alt+V", "Ctrl+Shift+V", "Ctrl+Alt+V", "Ctrl+`", "Alt+Insert" }
            .Select(preset => HotkeyGesture.TryParse(preset, out var gesture) ? gesture.ToString() : preset)
            .ToArray();

        // One place per listed button; Load fills them with the saved order.
        PanelButtonRows = Enumerable.Range(0, PanelButtons.All.Count(IsPanelButtonListed))
            .Select(position => new PanelButtonRowViewModel(position, SetPanelButtonShown))
            .ToArray();
        Load(controller.Settings.Current);
        RefreshSystemStatus();
    }

    /// <summary>Suggested shortcuts for the presets menu next to the shortcut box, in canonical form.</summary>
    public IReadOnlyList<string> HotkeyPresets { get; }

    /// <summary>
    /// The menu's "Used before" part, below the presets: every shortcut in <see cref="AppSettings.HotkeyHistory"/> that is a
    /// valid shortcut and not a preset, most recently added first, each once (by keys, so <c>Win+Alt+V</c> and
    /// <c>Alt+Win+V</c> are one entry). Current shortcuts are included; the menu shows them checked.
    /// </summary>
    /// <remarks>Computed on each call from the last loaded settings: the menu reads it when it opens.</remarks>
    public IReadOnlyList<string> UsedBeforeHotkeys
    {
        get
        {
            var presets = HotkeyList.Parse(HotkeyPresets).Gestures;
            var seen = new List<HotkeyGesture>();
            var result = new List<string>();
            foreach (var text in hotkeyHistory)
            {
                if (HotkeyGesture.TryParse(text, out var gesture) && !presets.Contains(gesture) && !seen.Contains(gesture))
                {
                    seen.Add(gesture);
                    result.Add(gesture.ToString());
                }
            }

            return result;
        }
    }

    /// <summary>Version string for the About card.</summary>
    public string VersionText => IsStoreEdition
        ? UiText.Format($"Version {AppController.Version} · Microsoft Store edition")
        : UiText.Format($"Version {AppController.Version}");

    /// <summary>Data folder path.</summary>
    public string DataFolder => controller.Paths.DataDirectory;

    /// <summary>
    /// The Data folder card's description: the path, and for the Microsoft Store edition whether the folder stays when the
    /// app is uninstalled. The Store asks an app to say clearly how it is removed completely (policy 10.2.7), and since
    /// 2026-11-14 that edition's history outlives it when it shares the folder with the other kinds of install.
    /// </summary>
    public string DataFolderDescription => !IsStoreEdition
        ? DataFolder
        : DataFolder + "\n" + (controller.SharesDataWithOtherEditions
            ? UiText.Translate("Every kind of BetterClipboard install uses this folder, and it stays when the app is uninstalled. To remove your history for good, delete this folder.")
            : UiText.Translate("This edition's own folder: Windows deletes it when the app is uninstalled."));

    /// <summary>
    /// Rows of Third party › Works with: the apps BetterClipboard reads from (Everything, PowerShell, ShareX) and their
    /// official sites. Listed whether or not they are installed, since the card is also where to get them from their
    /// makers.
    /// </summary>
    /// <remarks>An array on purpose: a plain array is what WinRT's list marshaling handles most directly.</remarks>
    public IReadOnlyList<ThirdPartyItemViewModel> WorksWith { get; } = ThirdPartyCatalog.Integrations.Select(ThirdPartyItemViewModel.From).ToArray();

    /// <summary>Rows of Third party › Built with: the components inside BetterClipboard, their licenses and official links.</summary>
    /// <remarks>An array, like <see cref="WorksWith"/>.</remarks>
    public IReadOnlyList<ThirdPartyItemViewModel> BuiltWith { get; } = ThirdPartyCatalog.Components.Select(ThirdPartyItemViewModel.From).ToArray();

    /// <summary>The full license notices (<c>THIRD-PARTY-NOTICES.md</c> on GitHub), for the Built with card's link.</summary>
    public Uri NoticesLink => ThirdPartyCatalog.NoticesLink;

    /// <summary>
    /// One-paragraph description of how the history is protected on disk (cipher, key sealing, store id), and of what lies
    /// beside it since an earlier trouble: an unreadable store that was set aside, the damaged file of a repair. Looked up
    /// anew by every Settings window, so it says so for as long as they are there, not only in the run that made them.
    /// </summary>
    public string EncryptionStatus
    {
        get
        {
            var info = controller.StorageInfo;
            if (info is null || !info.Store.IsEncrypted)
            {
                return UiText.Translate("Not encrypted.");
            }

            var text = UiText.Translate("On — every item, the search index and thumbnails are encrypted (ChaCha20-Poly1305). ") +
                       UiText.Format($"The key is sealed to this PC and your Windows account. Store {info.StoreId}.");
            var left = MachineBoundHistory.FindLeftovers(info.StoreDirectory);
            if (left.UnreadableFolder is { } folder)
            {
                text += UiText.Format($" A previous history that could not be opened here was set aside in '{folder}'.");
            }

            if (left.DamagedFile is { } file)
            {
                text += UiText.Format($" A repair kept the damaged file as '{file}' ({ByteSizeText.Format(left.DamagedBytes)}).");
            }

            return text;
        }
    }

    // ───── Settings (persisted on change) ─────

    /// <summary>
    /// One row per shortcut that opens the panel, main one first, each with how it is wired right now. Rebuilt whole on
    /// every settings load and shortcut re-apply (the list is short); UI thread only.
    /// </summary>
    public System.Collections.ObjectModel.ObservableCollection<HotkeyItemViewModel> Hotkeys { get; } = [];

    /// <summary>
    /// What is typed or recorded into the "add a shortcut" box. Nothing is saved while typing or recording:
    /// <see cref="AddHotkey"/> runs on Enter, the Add button or a preset, so a half-typed shortcut, or a combination pressed
    /// by mistake, never becomes a global hotkey.
    /// </summary>
    [ObservableProperty]
    public partial string NewHotkeyText { get; set; } = string.Empty;

    /// <summary>
    /// The line under the shortcut box while it listens: how to record or type a shortcut, then which one Enter adds.
    /// Empty while the box does not have focus; <see cref="HotkeyError"/> shows problems instead.
    /// </summary>
    [ObservableProperty]
    public partial string HotkeyHint { get; set; } = string.Empty;

    /// <summary>The shortcuts for the header chip, e.g. "Win+V · Alt+Win+V".</summary>
    [ObservableProperty]
    public partial string HotkeysSummary { get; set; } = string.Empty;

    /// <summary>See <see cref="AppSettings.UseKeyboardHookFallback"/>.</summary>
    [ObservableProperty]
    public partial bool UseKeyboardHookFallback { get; set; }

    /// <summary>See <see cref="AppSettings.MaxItems"/>.</summary>
    [ObservableProperty]
    public partial double MaxItems { get; set; }

    /// <summary>See <see cref="AppSettings.RetentionDays"/>.</summary>
    [ObservableProperty]
    public partial double RetentionDays { get; set; }

    /// <summary>See <see cref="AppSettings.MaxItemSizeMB"/>.</summary>
    [ObservableProperty]
    public partial double MaxItemSizeMB { get; set; }

    /// <summary>See <see cref="AppSettings.MaxTotalSizeMB"/>.</summary>
    [ObservableProperty]
    public partial double MaxTotalSizeMB { get; set; }

    /// <summary>See <see cref="AppSettings.TempImageDays"/>: how many days a picture "Save to temp and" wrote is kept.</summary>
    [ObservableProperty]
    public partial double TempImageDays { get; set; }

    /// <summary>See <see cref="AppSettings.CaptureImages"/>.</summary>
    [ObservableProperty]
    public partial bool CaptureImages { get; set; }

    /// <summary>See <see cref="AppSettings.CaptureFiles"/>.</summary>
    [ObservableProperty]
    public partial bool CaptureFiles { get; set; }

    /// <summary>See <see cref="AppSettings.PreserveAllFormats"/>.</summary>
    [ObservableProperty]
    public partial bool PreserveAllFormats { get; set; }

    /// <summary>See <see cref="AppSettings.PasteOnSelect"/>.</summary>
    [ObservableProperty]
    public partial bool PasteOnSelect { get; set; }

    /// <summary>
    /// Settings › Panel › Leave the keyboard with your app (<see cref="AppSettings.LeaveFocusInApp"/>, CLAUDE.md §2.59):
    /// the panel opens without taking the keyboard from the app the user types in. Takes effect at the next summon.
    /// </summary>
    [ObservableProperty]
    public partial bool LeaveFocusInApp { get; set; }

    /// <summary>See <see cref="AppSettings.MoveToTopOnPaste"/>.</summary>
    [ObservableProperty]
    public partial bool MoveToTopOnPaste { get; set; }

    /// <summary>See <see cref="AppSettings.PinnedOnTop"/>.</summary>
    [ObservableProperty]
    public partial bool PinnedOnTop { get; set; }

    /// <summary>
    /// Settings › Panel › Always open in All (<see cref="AppSettings.AlwaysOpenInAll"/>, CLAUDE.md §2.70): every close of the
    /// panel sends it back to the All tab. Turned on, it applies at once to a closed panel; an open one goes back at its close.
    /// </summary>
    [ObservableProperty]
    public partial bool AlwaysOpenInAll { get; set; }

    /// <summary>
    /// Settings › App › Restart after a crash (<see cref="AppSettings.RestartAfterCrash"/>, CLAUDE.md §2.85): a small watcher
    /// process starts BetterClipboard again after a crash or a freeze, unless it crashed five times within ten minutes. Turned
    /// off, the watcher is told to stop at once; turned on, one starts at once (AppController.CrashRecovery.cs).
    /// </summary>
    [ObservableProperty]
    public partial bool RestartAfterCrash { get; set; }

    /// <summary>
    /// Settings › Panel › Card titles › <i>Bold titles</i> (<see cref="AppSettings.BoldCardTitles"/>, CLAUDE.md §2.73): the
    /// titles users give cards drawn bold. Applied to the panel at once, also while it shows.
    /// </summary>
    [ObservableProperty]
    public partial bool BoldCardTitles { get; set; }

    /// <summary>
    /// Settings › Panel › Card titles' list (<see cref="AppSettings.CardTitlePlace"/>): where the title dialog offers to put
    /// a card's first title — 0 the start of the first row, 1 its end, 2 a line of its own (the list's order is
    /// <see cref="TitlePlace"/>'s).
    /// </summary>
    [ObservableProperty]
    public partial int CardTitlePlaceIndex { get; set; }

    /// <summary>
    /// Settings › Panel › Card titles › <i>New titles show instead of the app the copy came from</i>
    /// (<see cref="AppSettings.CardTitleHidesSource"/>): whether the title dialog's <i>Instead of the app it came from</i> starts
    /// ticked for a card's first title.
    /// </summary>
    [ObservableProperty]
    public partial bool CardTitleHidesSource { get; set; }

    /// <summary>See <see cref="AppSettings.ImportWindowsHistoryOnStartup"/>.</summary>
    [ObservableProperty]
    public partial bool ImportWindowsHistoryOnStartup { get; set; }

    /// <summary>See <see cref="AppSettings.IsCapturePaused"/>.</summary>
    [ObservableProperty]
    public partial bool IsCapturePaused { get; set; }

    /// <summary>Ignored apps, one per line or comma-separated; applied on <see cref="ApplyIgnoredApps"/>.</summary>
    [ObservableProperty]
    public partial string IgnoredAppsText { get; set; } = string.Empty;

    /// <summary>
    /// Index into Settings' panel position list: 0 next to the text cursor, 1 next to the mouse, 2 center of the main
    /// screen, 3 center of the current screen (<see cref="PlacementIndexOf"/>, <see cref="OnPlacementIndexChanged(int)"/>).
    /// </summary>
    /// <remarks>
    /// The list's order is not the stored values' order: the two centered entries are one stored placement
    /// (<see cref="FlyoutPlacement.CenterScreen"/>) told apart by <see cref="AppSettings.CenterOnMainScreen"/>, kept apart
    /// so older versions can still read the file.
    /// </remarks>
    [ObservableProperty]
    public partial int PlacementIndex { get; set; }

    /// <summary>
    /// Settings › Panel › Buttons in the panel (CLAUDE.md §2.55, §2.58): one row per header button Settings lists, top to
    /// bottom as the header runs left to right, each with its box (shown or hidden) and its up and down arrows. Fixed places,
    /// built once; <see cref="RefreshPanelButtonRows"/> puts the saved order and boxes into them (see
    /// <see cref="PanelButtonRowViewModel"/>'s remarks for why rows are places). The update button has no row in a copy
    /// without an update system (the Microsoft Store edition: <see cref="IsPanelButtonListed"/>).
    /// </summary>
    /// <remarks>An array on purpose, like <see cref="WorksWith"/>: a plain array is what WinRT's list marshaling handles most directly.</remarks>
    public IReadOnlyList<PanelButtonRowViewModel> PanelButtonRows { get; }

    /// <summary>
    /// Settings › Panel › Lines per card (<see cref="AppSettings.LinesPerCard"/>, CLAUDE.md §2.57): how many lines of its
    /// text each card in the panel shows, 1 to 40. A double, as the number box's value is.
    /// </summary>
    [ObservableProperty]
    public partial double LinesPerCard { get; set; } = AppSettings.DefaultLinesPerCard;

    /// <summary>Index into System / Light / Dark.</summary>
    [ObservableProperty]
    public partial int ThemeIndex { get; set; }

    /// <summary>
    /// Settings › Panel › Background transparency's slider: <see cref="AppSettings.BackgroundTransparency"/>, 0 (most frosted)
    /// to 100 (clearest), 50 the usual look (CLAUDE.md §2.58). Each step shows on the panel at once and is saved once the
    /// slider rests (<see cref="OnBackgroundTransparencyChanged(double)"/>).
    /// </summary>
    [ObservableProperty]
    public partial double BackgroundTransparency { get; set; } = PanelBackdrop.DefaultLevel;

    /// <summary>
    /// Settings › App › Keep the panel in memory's slider (<see cref="AppSettings.KeepPanelInMemorySeconds"/>, CLAUDE.md
    /// §2.69): a <see cref="PanelMemory"/> position, from <see cref="PanelMemory.NeverKeepPosition"/> ("Never keep in
    /// memory") through the stops of 1 second to 7 days to <see cref="PanelMemoryLastPosition"/> ("Never release from memory",
    /// the default). Its words show under it at once (<see cref="PanelMemoryText"/>); it is saved once the slider rests
    /// (<see cref="OnPanelMemoryPositionChanged(double)"/>).
    /// </summary>
    [ObservableProperty]
    public partial double PanelMemoryPosition { get; set; } = PanelMemory.NeverReleasePosition;

    /// <summary>
    /// The slider's position in words, under it and as its help text for screen readers ("For 10 minutes", "Never release
    /// from memory"); follows the thumb before the position is saved.
    /// </summary>
    [ObservableProperty]
    public partial string PanelMemoryText { get; set; } = PanelMemory.Describe(null);

    /// <summary>The Keep the panel in memory slider's last position, its maximum: "Never release from memory".</summary>
    public double PanelMemoryLastPosition => PanelMemory.NeverReleasePosition;

    /// <summary>
    /// Index into <see cref="LanguageOptions"/>: 0 is "Use Windows setting", then every offered language. A change is
    /// saved at once and applies with a restart (windows read their labels when they are built), which
    /// <see cref="IsLanguageRestartPending"/> offers.
    /// </summary>
    [ObservableProperty]
    public partial int LanguageIndex { get; set; }

    /// <summary>
    /// Whether the saved language differs from the one on screen, so Settings shows <em>Restart now</em> next to the
    /// list: choosing the language already shown (or "Use Windows setting" when Windows picks it) offers no restart.
    /// </summary>
    [ObservableProperty]
    public partial bool IsLanguageRestartPending { get; set; }

    /// <summary>
    /// The Language card's choices: "Use Windows setting" (with the flag and name of the language it picks now), then
    /// every language this build ships with its flag and names (<see cref="UiText.Languages"/>): a new catalog appears
    /// here without code. While the Windows row is chosen, the closed box shows "🇺🇸 English · Windows setting".
    /// Built once per window, on the UI thread.
    /// </summary>
    public IReadOnlyList<LanguageOptionViewModel> LanguageOptions { get; } =
    [
        new LanguageOptionViewModel(
            UiText.Translate("Use Windows setting"),
            UiText.MatchSystem(CultureInfo.CurrentUICulture.Name),
            UiText.Translate("Windows setting")),
        .. UiText.Languages.Select(language => new LanguageOptionViewModel(language)),
    ];

    /// <summary>
    /// Start with Windows: whether this copy starts when this user signs in (<see cref="SignInStartup.StartsThisCopy"/>),
    /// from the user's own Run entry, or from the entry an installation for every user wrote unless this user turned it
    /// off (<see cref="AppSettings.SkipAllUsersStartup"/>, the only part kept in settings.json).
    /// </summary>
    [ObservableProperty]
    public partial bool LaunchAtStartup { get; set; }

    /// <summary>
    /// The Start with Windows card's description: what the switch does, and when an installation set BetterClipboard up
    /// for every user of this PC, that turning it off changes it only for this user (<see cref="SignInStartup.Describe"/>).
    /// </summary>
    [ObservableProperty]
    public partial string LaunchAtStartupDescription { get; set; } = UiText.Translate("Start quietly in the notification area when you sign in.");

    /// <summary>See <see cref="AppSettings.EnableCommandLine"/> (off by default).</summary>
    [ObservableProperty]
    public partial bool EnableCommandLine { get; set; }

    /// <summary>
    /// Settings › Privacy › Error reports (<see cref="AppSettings.ErrorReports"/>, CLAUDE.md §2.86): 0 "Ask each time", 1 "Send
    /// automatically", 2 "Don't send"; -1, nothing selected (the list shows "Not chosen yet"), while the question was never
    /// answered (<see cref="ErrorReportsIndexOf"/>, <see cref="OnErrorReportsIndexChanged(int)"/>).
    /// </summary>
    /// <remarks>
    /// Picking an entry answers the question for good: the window that asks it at a start does not show any more. "Don't
    /// send" also deletes the reports kept on this PC (the controller follows the setting, AppController.ErrorReports.cs).
    /// </remarks>
    [ObservableProperty]
    public partial int ErrorReportsIndex { get; set; } = -1;

    /// <summary>See <see cref="AppSettings.ImportShareXScreenshots"/> (on by default).</summary>
    [ObservableProperty]
    public partial bool ImportShareXScreenshots { get; set; }

    /// <summary>See <see cref="AppSettings.RecordRunHistory"/> (on by default).</summary>
    [ObservableProperty]
    public partial bool RecordRunHistory { get; set; }

    /// <summary>See <see cref="AppSettings.ShowEverythingTab"/> (on by default).</summary>
    [ObservableProperty]
    public partial bool ShowEverythingTab { get; set; }

    // ───── Status ─────

    /// <summary>
    /// The shortcut card's description: what the list is for, plus how many shortcuts do not work right now when any
    /// does not (each row says why).
    /// </summary>
    [ObservableProperty]
    public partial string HotkeyStatus { get; set; } = string.Empty;

    /// <summary>Whether every shortcut works right now.</summary>
    [ObservableProperty]
    public partial bool IsHotkeyActive { get; set; }

    /// <summary>"1,234 items · 56.1 MB · 12 pinned · 30 in groups", plus "· 2 forgotten" once anything is forgotten forever.</summary>
    [ObservableProperty]
    public partial string StatsText { get; set; } = "…";

    /// <summary>
    /// "Since start: 523 copies read · none missed …" — the listener's accounting, so a missed copy is
    /// visible instead of silent.
    /// </summary>
    [ObservableProperty]
    public partial string CaptureReliabilityText { get; set; } = "…";

    /// <summary>Last import result.</summary>
    [ObservableProperty]
    public partial string ImportStatus { get; set; } = string.Empty;

    /// <summary>Whether an import is running (disables the button).</summary>
    [ObservableProperty]
    public partial bool IsImporting { get; set; }

    /// <summary>Windows' own history toggle state (null when never configured).</summary>
    [ObservableProperty]
    public partial bool IsWindowsHistoryEnabled { get; set; }

    /// <summary>Human description of Windows' own history state.</summary>
    [ObservableProperty]
    public partial string WindowsHistoryStatus { get; set; } = string.Empty;

    /// <summary>
    /// What "Release from Explorer" would do next for the current shortcuts and Explorer's <c>DisabledHotkeys</c> (see
    /// <see cref="ExplorerHotkeys.Plan"/>); the confirmation reads its keys. Recomputed by <see cref="RefreshExplorerRelease"/>.
    /// </summary>
    public ExplorerReleasePlan ExplorerPlan { get; private set; } = new(ExplorerReleaseAction.None, [], string.Empty);

    /// <summary>The Explorer card's status line: which Win+letter shortcuts are released, and any released Win+V that does nothing.</summary>
    [ObservableProperty]
    public partial string ExplorerReleaseStatus { get; set; } = string.Empty;

    /// <summary>The Explorer card's button text: "Release…" or "Give back to Explorer…".</summary>
    [ObservableProperty]
    public partial string ExplorerReleaseButtonText { get; set; } = UiText.Translate("Release…");

    /// <summary>Whether the Explorer card's button has anything to do (no Win+letter shortcut and Win+V with Explorer: nothing).</summary>
    [ObservableProperty]
    public partial bool CanChangeExplorerRelease { get; set; }

    /// <summary>Validation message for the shortcut box.</summary>
    [ObservableProperty]
    public partial string HotkeyError { get; set; } = string.Empty;

    /// <summary>Where bclip is, whether it is on PATH, and whether the pipe is being served (or why not).</summary>
    [ObservableProperty]
    public partial string CommandLineStatus { get; set; } = string.Empty;

    /// <summary>Whether "Add to PATH" makes sense (bclip.exe exists and its folder is not on PATH yet).</summary>
    [ObservableProperty]
    public partial bool CanAddCommandLineToPath { get; set; }

    /// <summary>Whether ShareX was found, how, which folders are watched, and how many screenshots came in.</summary>
    [ObservableProperty]
    public partial string ShareXStatus { get; set; } = string.Empty;

    /// <summary>Whether the Win+R list is watched, how many commands Windows still remembers, and how many runs came in.</summary>
    [ObservableProperty]
    public partial string RunHistoryStatus { get; set; } = string.Empty;

    /// <summary>Whether Everything is installed and running, its version and signer, and what the tab shows.</summary>
    [ObservableProperty]
    public partial string EverythingStatus { get; set; } = string.Empty;

    /// <summary>
    /// The "Forget forever" list, most recently forgotten first (see <see cref="RefreshForgottenAsync"/>).
    /// Replaced wholesale on refresh; UI thread only.
    /// </summary>
    public System.Collections.ObjectModel.ObservableCollection<ForgottenItemViewModel> Forgotten { get; } = [];

    /// <summary>One line over the list: "Nothing is forgotten." or "3 items are never recorded.".</summary>
    [ObservableProperty]
    public partial string ForgottenSummary { get; set; } = string.Empty;

    /// <summary>Whether the list has entries (shows it, enables "Allow all again").</summary>
    [ObservableProperty]
    public partial bool HasForgotten { get; set; }

    /// <summary>
    /// Copies a settings snapshot into the properties without persisting anything.
    /// </summary>
    /// <param name="settings">The snapshot.</param>
    public void Load(AppSettings settings)
    {
        loading = true;
        try
        {
            hotkeyTexts = settings.OpenHotkeys;
            hotkeyHistory = settings.HotkeyHistory;
            HotkeysSummary = string.Join(" · ", hotkeyTexts);
            UseKeyboardHookFallback = settings.UseKeyboardHookFallback;
            MaxItems = settings.MaxItems;
            RetentionDays = settings.RetentionDays;
            MaxItemSizeMB = settings.MaxItemSizeMB;
            MaxTotalSizeMB = settings.MaxTotalSizeMB;
            TempImageDays = settings.TempImageDays;
            CaptureImages = settings.CaptureImages;
            CaptureFiles = settings.CaptureFiles;
            PreserveAllFormats = settings.PreserveAllFormats;
            PasteOnSelect = settings.PasteOnSelect;
            LeaveFocusInApp = settings.LeaveFocusInApp;
            MoveToTopOnPaste = settings.MoveToTopOnPaste;
            PinnedOnTop = settings.PinnedOnTop;
            AlwaysOpenInAll = settings.AlwaysOpenInAll;
            RestartAfterCrash = settings.RestartAfterCrash;
            BoldCardTitles = settings.BoldCardTitles;
            CardTitlePlaceIndex = (int)settings.CardTitlePlaceValue;
            CardTitleHidesSource = settings.CardTitleHidesSource;
            ImportWindowsHistoryOnStartup = settings.ImportWindowsHistoryOnStartup;
            IsCapturePaused = settings.IsCapturePaused;
            IgnoredAppsText = string.Join(Environment.NewLine, settings.IgnoredApps);
            PlacementIndex = PlacementIndexOf(settings);
            RefreshPanelButtonRows(settings);
            LoadCardParts(settings);
            LinesPerCard = settings.LinesPerCard;
            LoadTextFonts(settings);
            LoadHoverPeek(settings);
            ThemeIndex = (int)settings.Theme;

            // Not over a value the slider holds and has not saved yet: another setting saved meanwhile would put the thumb
            // back for a moment (its own save comes when it rests, and loads it again).
            if (pendingBackgroundTransparency is null)
            {
                BackgroundTransparency = settings.BackgroundTransparency;
            }

            // The same for the memory slider: another setting saved while its thumb waits to be saved must not move it back.
            if (pendingPanelMemoryPosition is null)
            {
                PanelMemoryPosition = PanelMemory.PositionOf(settings.KeepPanelInMemorySeconds);
            }

            // A saved tag this build does not ship (a newer version's language) shows as "Use Windows setting", which is
            // also what it means here (UiText.Resolve).
            LanguageIndex = Math.Max(0, LanguageOptions.ToList().FindIndex(option =>
                !option.IsSystem && string.Equals(option.Selection, settings.InterfaceLanguage, StringComparison.OrdinalIgnoreCase)));
            RefreshLaunchAtStartup(settings);
            EnableCommandLine = settings.EnableCommandLine;
            ErrorReportsIndex = ErrorReportsIndexOf(settings.ErrorReports);
            ImportShareXScreenshots = settings.ImportShareXScreenshots;
            ImportWindowsScreenshots = settings.ImportWindowsScreenshots;
            KeepNotepadPlusPlusTabs = settings.KeepNotepadPlusPlusTabs;
            RecordNotepadPlusPlusFiles = settings.RecordNotepadPlusPlusFiles;
            ShowEverythingTab = settings.ShowEverythingTab;
            ShowPowerShellTab = settings.ShowPowerShellTab;
            ShowCmdTab = settings.ShowCmdTab;
            LoadListLimits(settings);
            KeepClaudeCodePrompts = settings.KeepClaudeCodePrompts;
            KeepCodexPrompts = settings.KeepCodexPrompts;
            RecordRunHistory = settings.RecordRunHistory;
            CheckForUpdates = settings.CheckForUpdates;
            RefreshHotkeyStatus();
            RefreshExplorerRelease();
            RefreshCommandLineStatus();
            RefreshShareXStatus();
            RefreshSnippingStatus();
            RefreshNotepadPlusPlusStatus();
            RefreshEverythingStatus();
            RefreshRunHistoryStatus();
            RefreshShellHistoryStatus();
            RefreshPromptsStatus();
            RefreshUpdateStatus();

            // A changed limit rewords History's "Now:" lines at once, from the numbers read last (no I/O).
            ApplyRetentionLines();
        }
        finally
        {
            loading = false;
        }
    }

    /// <summary>
    /// Re-reads the Everything integration state: installed or not, running (version, loading, signer) or not, and
    /// what the tab shows meanwhile. Never names files.
    /// </summary>
    public void RefreshEverythingStatus()
    {
        if (!ShowEverythingTab)
        {
            EverythingStatus = UiText.Translate("Off — BetterClipboard does not talk to Everything. Copies made in Everything are still recorded like any copy.");
            return;
        }

        if (controller.Everything is not { } everything)
        {
            EverythingStatus = UiText.Translate("Starting…");
            return;
        }

        var installation = everything.Installation;
        var status = everything.Status;
        // The installation's and the trust check's reasons are worded in English for the log; shown, they are translated.
        var detectedBy = UiText.TranslateFormatted(installation.DetectedBy, EverythingLocator.DetectedByTemplates);
        var trust = UiText.TranslateFormatted(status.Trust?.Reason, EverythingOwnerVerifier.ReasonTemplates);
        var installed = installation.IsInstalled
            ? UiText.Format($"Installed: {installation.ExecutablePath}{(installation.Version is { } version ? $" ({version})" : string.Empty)}.")
            : installation.DetectedBy == EverythingInstallation.NotInstalled
                ? UiText.Translate("Not installed.") // not "Not installed (not installed)."
                : UiText.Format($"Not installed ({detectedBy}).");
        var running = status.State switch
        {
            EverythingState.Ready => status.IsBusy
                ? UiText.Format($"Running: Everything {status.Version}, {trust}, updating its index. The tab lists the files you open in it, live.")
                : UiText.Format($"Running: Everything {status.Version}, {trust}. The tab lists the files you open in it, live."),
            EverythingState.Loading => UiText.Format($"Running: Everything {status.Version}, still loading its index — until it is ready the tab shows the history it saved last."),
            EverythingState.NotResponding => UiText.Translate("Everything is running but not responding — the tab shows the history it saved last."),
            EverythingState.Untrusted => UiText.Format($"A program answering as Everything was ignored: {trust}."),
            _ => installation.IsInstalled
                ? UiText.Translate("Not running — the tab shows the history Everything saved last, and can start it.")
                : UiText.Translate("Not running. Install or start Everything (voidtools) and the panel gets its tab (checked whenever the panel or Settings opens)."),
        };
        EverythingStatus = $"{installed}\n{running}";
    }

    /// <summary>Re-reads bclip's location, PATH state and whether the pipe is live.</summary>
    public void RefreshCommandLineStatus()
    {
        bool exists = File.Exists(AppController.CommandLinePath);

        // The Microsoft Store edition never touches the PATH: its package declares bclip as an app execution alias.
        bool onPath = exists && !IsStoreEdition && UserPath.Contains(AppController.CommandLineDirectory);
        CanAddCommandLineToPath = exists && !onPath && !IsStoreEdition;
        // The path is the file's own; the words after it are the interface language's, one whole template each.
        var where = exists
            ? IsStoreEdition
                ? UiText.Translate("In this edition every new terminal runs it as bclip: Windows lists it under Settings › Apps › Advanced app settings › App execution aliases.")
                : onPath
                    ? UiText.Format($"{AppController.CommandLinePath} · on your PATH (new terminals run it as bclip)")
                    : UiText.Format($"{AppController.CommandLinePath} · not on your PATH")
            : UiText.Translate("bclip.exe is not next to the app (development build) — release builds include it.");
        var state = controller.CommandLineError is { } error ? UiText.Format($"Could not start: {error}")
            : controller.IsCommandLineActive ? UiText.Translate("Serving bclip now.")
            : UiText.Translate("Off — bclip is refused.");
        CommandLineStatus = $"{state}\n{where}";
    }

    /// <summary>
    /// The status lines' "3 screenshots added since BetterClipboard started", shared by the ShareX and the Snipping
    /// cards so both read the same and a language words it once.
    /// </summary>
    /// <param name="count">Screenshots added this session (more than zero; the callers show nothing for none).</param>
    /// <returns>The line, starting with a line break.</returns>
    private static string ScreenshotsAdded(int count) =>
        UiText.Plural(count, $"\n{count:N0} screenshot added since BetterClipboard started.", $"\n{count:N0} screenshots added since BetterClipboard started.");

    /// <summary>
    /// Re-reads the ShareX integration state. Folders are listed as watched only while really watched, so
    /// a folder that does not exist yet (ShareX creates it with the first screenshot) is visible as such.
    /// </summary>
    public void RefreshShareXStatus()
    {
        var shareX = controller.ShareX;
        if (!shareX.IsInstalled)
        {
            ShareXStatus = UiText.Translate("ShareX was not found on this PC. Install it and this turns on by itself (checked when Settings opens and every few minutes).");
            return;
        }

        var via = UiText.TranslateFormatted(shareX.DetectedBy, ShareXLocator.DetectedByTemplates);
        var found = shareX.ExecutablePath is { } exe ? UiText.Format($"ShareX found: {exe} (via {via}).") : UiText.Format($"ShareX found (via {via}).");
        if (!ImportShareXScreenshots)
        {
            ShareXStatus = UiText.Format($"{found}\nOff — screenshots are not imported; copies made by ShareX are still recorded and shown in its tab.");
            return;
        }

        var watched = controller.ShareXWatchedFolders;
        var folders = watched.Count > 0
            ? UiText.Format($"Watching: {string.Join("; ", watched)}")
            : UiText.Format($"Waiting for ShareX to create its screenshots folder ({string.Join("; ", shareX.WatchFolders)}).");
        int imported = controller.ShareXImportedThisSession;
        var count = imported > 0 ? ScreenshotsAdded(imported) : string.Empty;
        ShareXStatus = $"{found}\n{folders}{count}";
    }

    /// <summary>
    /// Re-reads the Win+R history state. Windows' own count is shown against its cap of 26, which is the point of
    /// the feature: past 26, Windows forgets and BetterClipboard does not.
    /// </summary>
    public void RefreshRunHistoryStatus()
    {
        if (!RecordRunHistory)
        {
            RunHistoryStatus = UiText.Translate("Off — new Win+R commands are not recorded. The ones kept so far stay in your history.");
            return;
        }

        if (!controller.IsRunHistoryWatching)
        {
            RunHistoryStatus = UiText.Translate("Starting… (if this stays, the log says why).");
            return;
        }

        int windows = controller.RunHistoryWindowsCount;
        var remembered = windows < 0
            ? UiText.Translate("Watching Windows' Win+R list.")
            : UiText.Format($"Watching Windows' Win+R list: Windows remembers {windows:N0} of its {RunMru.Capacity} commands.");
        int recorded = controller.RunHistoryRecordedThisSession;
        var count = recorded > 0
            ? UiText.Plural(recorded, $"\n{recorded:N0} run recorded since BetterClipboard started.", $"\n{recorded:N0} runs recorded since BetterClipboard started.")
            : string.Empty;
        RunHistoryStatus = remembered + count;
    }

    /// <summary>Adds bclip's folder to the user PATH and refreshes the status text.</summary>
    /// <returns>A task completing once the PATH was changed, or the change failed (logged), and the card was refreshed.</returns>
    /// <remarks>
    /// The change runs on a thread-pool thread (<see cref="AppController.AddCommandLineToPathAsync"/> says why). The
    /// button is disabled meanwhile, so a second click cannot start a second change; the refresh enables it again while
    /// the folder is still missing.
    /// </remarks>
    public async Task AddCommandLineToPathAsync()
    {
        CanAddCommandLineToPath = false;
        try
        {
            await controller.AddCommandLineToPathAsync();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            AppLog.Warn($"Adding bclip to PATH failed: {ex.Message}");
        }

        RefreshCommandLineStatus();
    }

    /// <summary>
    /// Re-reads how each shortcut is wired and rebuilds the rows: one per shortcut text in the settings, with the
    /// registration of the same gesture (matched by keys, not text, since the settings may spell it differently).
    /// </summary>
    public void RefreshHotkeyStatus()
    {
        var registrations = controller.HotkeyStatuses;
        var rows = new List<HotkeyItemViewModel>();
        var seen = new List<HotkeyGesture>();
        foreach (var text in hotkeyTexts)
        {
            if (!HotkeyGesture.TryParse(text, out var gesture, out var problem))
            {
                // A hand-edited entry, or one an older version accepted (Ctrl+V): the app skipped it, and the row says why
                // instead of hiding it.
                var reason = UiText.TranslateFormatted(problem, HotkeyGesture.ProblemTemplates);
                rows.Add(new HotkeyItemViewModel(text, UiText.Format($"{reason} It is skipped: remove it."), IsActive: false));
                continue;
            }

            if (seen.Contains(gesture))
            {
                continue;
            }

            seen.Add(gesture);
            var registration = registrations.FirstOrDefault(r => r.Gesture == gesture);
            rows.Add(registration is null
                ? new HotkeyItemViewModel(gesture.ToString(), UiText.Translate("Registering…"), IsActive: true)
                : new HotkeyItemViewModel(gesture.ToString(), UiText.TranslateFormatted(registration.DescribeState(), HotkeyRegistration.StateTemplates), registration.IsActive));
        }

        // The last shortcut cannot go: without one, only the tray icon would open BetterClipboard.
        bool canRemove = rows.Count > 1;
        Hotkeys.Clear();
        foreach (var row in rows)
        {
            Hotkeys.Add(row with { CanRemove = canRemove });
        }

        int broken = rows.Count(r => !r.IsActive);
        IsHotkeyActive = broken == 0;
        HotkeyStatus = broken == 0
            ? UiText.Translate("Any of these opens BetterClipboard. The first one is shown in the tray.")
            : UiText.Plural(
                broken,
                $"Any of these opens BetterClipboard. {broken} of {rows.Count} does not work right now: see below.",
                $"Any of these opens BetterClipboard. {broken} of {rows.Count} do not work right now: see below.");
    }

    /// <summary>Re-reads Windows-side state (clipboard history toggle, Explorer hotkey release).</summary>
    public void RefreshSystemStatus()
    {
        var enabled = WindowsClipboardSettings.IsWindowsHistoryEnabled();
        IsWindowsHistoryEnabled = enabled == true;
        WindowsHistoryStatus = WindowsClipboardSettings.IsWindowsHistoryBlockedByPolicy()
            ? UiText.Translate("Disabled by your organization's policy.")
            : enabled == true
                ? UiText.Translate("On — Windows keeps its own 25-item copy of what you copy (and forgets it on restart).")
                : UiText.Translate("Off — BetterClipboard is your only clipboard history. Win+V pins can still be imported.");
        RefreshExplorerRelease();
    }

    /// <summary>
    /// Re-reads Explorer's <c>DisabledHotkeys</c> and works out what the "Release from Explorer" card offers for the current
    /// shortcuts (<see cref="ExplorerPlan"/>, its status line and button).
    /// </summary>
    public void RefreshExplorerRelease()
    {
        var gestures = HotkeyList.Parse(hotkeyTexts).Gestures;
        ExplorerPlan = ExplorerHotkeys.Plan(gestures, WindowsClipboardSettings.GetDisabledHotkeys());
        ExplorerReleaseStatus = ExplorerPlan.Status;
        ExplorerReleaseButtonText = ExplorerPlan.Action == ExplorerReleaseAction.GiveBack ? UiText.Translate("Give back to Explorer…") : UiText.Translate("Release…");
        CanChangeExplorerRelease = ExplorerPlan.Action != ExplorerReleaseAction.None;
    }

    /// <summary>
    /// Adds a shortcut that opens the panel (Enter in the box, the Add button, a preset or an entry used before). It is saved
    /// at once, and the app registers it — or takes it over with the keyboard hook when another app or Windows owns it.
    /// </summary>
    /// <param name="text">The typed, recorded or picked shortcut, any spelling (<c>ctrl + alt + v</c>).</param>
    /// <returns><see langword="true"/> when it was added; otherwise <see cref="HotkeyError"/> says why.</returns>
    public bool AddHotkey(string? text)
    {
        if (!HotkeyGesture.TryParse(text, out var gesture, out var problem))
        {
            // The problem is worded in English (the installer prints it too); Settings shows its translation.
            HotkeyError = problem is not null
                ? UiText.TranslateFormatted(problem, HotkeyGesture.ProblemTemplates)
                : UiText.Translate("Not a valid shortcut. Press the keys in the box, or type them, for example Ctrl+Shift+V.");
            return false;
        }

        var current = HotkeyList.Parse(hotkeyTexts).Gestures;
        if (current.Contains(gesture))
        {
            HotkeyError = UiText.Format($"{gesture} is already in the list.");
            return false;
        }

        if (current.Count >= AppSettings.MaxOpenHotkeys)
        {
            HotkeyError = UiText.Format($"At most {AppSettings.MaxOpenHotkeys} shortcuts. Remove one first.");
            return false;
        }

        HotkeyError = string.Empty;
        NewHotkeyText = string.Empty;

        // While the box still listens (Enter added it), the hint goes back to how to record the next one.
        if (HotkeyHint.Length > 0)
        {
            HotkeyHint = ListeningHint;
        }

        SaveHotkeys([.. current, gesture]);
        return true;
    }

    /// <summary>
    /// The shortcut box got focus in the active window and its recorder listens: show how to record or type a shortcut.
    /// </summary>
    public void BeginHotkeyListening() => HotkeyHint = ListeningHint;

    /// <summary>The box lost focus, or its window was deactivated: the recorder stopped, so the hint goes.</summary>
    public void EndHotkeyListening() => HotkeyHint = string.Empty;

    /// <summary>
    /// The recorder could not start (its keyboard hook was refused): say that typing still works, and log why.
    /// </summary>
    /// <param name="reason">The error, for the log only.</param>
    public void HotkeyListeningFailed(string reason)
    {
        AppLog.Warn($"The shortcut box cannot record shortcuts: {reason}");
        HotkeyHint = UiText.Translate("Recording shortcuts does not work right now. Type the shortcut instead, for example Ctrl+Alt+F9.");
    }

    /// <summary>
    /// A shortcut was pressed in the box (the recorder swallowed it): show it there, ready for Enter or Add, or say why it
    /// cannot be added. Nothing is saved yet, so a combination pressed by mistake costs nothing.
    /// </summary>
    /// <param name="gesture">The recorded shortcut (one <see cref="HotkeyGesture.Problem"/> accepts).</param>
    public void OnHotkeyRecorded(HotkeyGesture gesture)
    {
        var text = gesture.ToString();

        // Set first, so the change hook below recognizes this write as the recorder's and keeps the hint it sets next.
        recordedHotkeyText = text;
        NewHotkeyText = text;
        var current = HotkeyList.Parse(hotkeyTexts).Gestures;
        var problem = HotkeyGesture.Problem(gesture.Modifiers, gesture.VirtualKey);
        if (problem is not null)
        {
            HotkeyError = UiText.TranslateFormatted(problem, HotkeyGesture.ProblemTemplates);
            HotkeyHint = ListeningHint;
        }
        else if (current.Contains(gesture))
        {
            HotkeyError = UiText.Format($"{text} is already in the list.");
            HotkeyHint = ListeningHint;
        }
        else
        {
            HotkeyError = string.Empty;
            HotkeyHint = UiText.Format($"Enter adds {text}. Press other keys to change it.");
        }
    }

    /// <summary>
    /// The box's text changed. When the user edited it (typing, Backspace, the clear button) rather than the recorder writing
    /// it, the hint about the recorded shortcut ("Enter adds Win+E.") and an earlier problem no longer describe the text, so
    /// both go back to their neutral state.
    /// </summary>
    /// <param name="value">The new text.</param>
    partial void OnNewHotkeyTextChanged(string value)
    {
        if (value == recordedHotkeyText)
        {
            return; // the recorder's own write (OnHotkeyRecorded): its hint and error follow right after
        }

        recordedHotkeyText = null;
        if (HotkeyHint.Length > 0)
        {
            HotkeyHint = ListeningHint;
        }

        HotkeyError = string.Empty;
    }

    /// <summary>
    /// Forgets the shortcuts used before ("Clear this list" in the menu). The current shortcuts stay listed: the history
    /// always holds them (<see cref="AppSettings.HotkeyHistory"/>).
    /// </summary>
    public void ClearHotkeyHistory() => Update(s => s with { HotkeyHistory = [] });

    /// <summary>
    /// Removes a shortcut (its row's button). The last one stays: without a shortcut only the tray icon would open
    /// BetterClipboard.
    /// </summary>
    /// <remarks>
    /// A Win+letter shortcut that was released from Explorer stays released; the Explorer card then offers Win+V back if it
    /// was Win+V (a released Win+V that is no shortcut does nothing).
    /// </remarks>
    /// <param name="text">The row's shortcut text.</param>
    public void RemoveHotkey(string? text)
    {
        var current = HotkeyList.Parse(hotkeyTexts).Gestures;
        IReadOnlyList<HotkeyGesture> remaining = HotkeyGesture.TryParse(text, out var gesture)
            ? current.Where(g => g != gesture).ToArray()
            : current;
        if (remaining.Count == 0)
        {
            HotkeyError = UiText.Translate("Keep at least one shortcut: without one, only the tray icon opens BetterClipboard.");
            return;
        }

        // A hand-edited entry that does not parse is dropped by any save, which is how its row's Remove works.
        HotkeyError = string.Empty;
        SaveHotkeys(remaining);
    }

    /// <summary>
    /// A preset or a "Used before" entry in the menu: adds it, or removes it when it is in the list already (the menu shows it
    /// checked). Removing the last shortcut is refused like the row's Remove button.
    /// </summary>
    /// <param name="preset">The shortcut, in canonical form.</param>
    public void TogglePreset(string preset)
    {
        if (HotkeyGesture.TryParse(preset, out var gesture) && HotkeyList.Parse(hotkeyTexts).Gestures.Contains(gesture))
        {
            RemoveHotkey(preset);
        }
        else
        {
            AddHotkey(preset);
        }
    }

    /// <summary>Whether a preset is among the shortcuts (its menu item shows a check).</summary>
    /// <param name="preset">The preset, in canonical form.</param>
    /// <returns><see langword="true"/> when it is in the list.</returns>
    public bool HasHotkey(string preset) =>
        HotkeyGesture.TryParse(preset, out var gesture) && HotkeyList.Parse(hotkeyTexts).Gestures.Contains(gesture);

    /// <summary>Saves the shortcuts in canonical form, main one first (the app re-applies them through the settings change).</summary>
    /// <param name="gestures">The shortcuts, at least one.</param>
    private void SaveHotkeys(IReadOnlyList<HotkeyGesture> gestures) =>
        Update(s => s.WithOpenHotkeys(gestures.Select(g => g.ToString()).ToArray()));

    /// <summary>
    /// Refreshes the statistics text.
    /// </summary>
    /// <returns>A task completing when updated.</returns>
    public async Task RefreshStatsAsync()
    {
        try
        {
            var stats = await controller.History.GetStatsAsync();
            StatsText = UiText.Plural(
                            stats.Count,
                            $"{stats.Count:N0} item · {FormatBytes(stats.TotalBytes)} · {stats.PinnedCount:N0} pinned · {stats.GroupedCount:N0} in groups",
                            $"{stats.Count:N0} items · {FormatBytes(stats.TotalBytes)} · {stats.PinnedCount:N0} pinned · {stats.GroupedCount:N0} in groups") +
                        (stats.ForgottenCount > 0 ? UiText.Format($" · {stats.ForgottenCount:N0} forgotten") : string.Empty);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Stats failed: {ex.Message}");
        }

        CaptureReliabilityText = DescribeCapture(controller.CaptureStatistics);
    }

    /// <summary>
    /// Re-reads the "Forget forever" list (rows, summary, and the stats line that counts it).
    /// </summary>
    /// <returns>A task completing when updated (failures are logged; the old rows stay).</returns>
    public async Task RefreshForgottenAsync()
    {
        try
        {
            var items = await controller.History.GetForgottenAsync();
            var now = DateTimeOffset.UtcNow;
            Forgotten.Clear();
            foreach (var item in items)
            {
                Forgotten.Add(ForgottenItemViewModel.From(item, now));
            }

            HasForgotten = items.Count > 0;
            ForgottenSummary = items.Count switch
            {
                0 => UiText.Translate("Nothing is forgotten. To forget something, right-click it in the panel (or press the Menu key) and choose Forget forever."),
                _ => UiText.Plural(items.Count, $"{items.Count:N0} item is never recorded:", $"{items.Count:N0} items are never recorded:"),
            };
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Reading the forgotten list failed: {ex.Message}");
        }

        await RefreshStatsAsync();
    }

    /// <summary>"Allow again" on one row: its content is recorded again from its next copy.</summary>
    /// <param name="id">The list entry id.</param>
    /// <returns>A task completing when stored (the list refreshes through <see cref="AppController.ForgottenChanged"/>).</returns>
    public async Task AllowAgainAsync(long id)
    {
        try
        {
            await controller.History.AllowAgainAsync(id);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Allowing a forgotten item again failed: {ex.Message}");
        }
    }

    /// <summary>"Allow all again": empties the list.</summary>
    /// <returns>A task completing when stored.</returns>
    public async Task AllowAllAgainAsync()
    {
        try
        {
            await controller.History.AllowAllAgainAsync();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Allowing all forgotten items again failed: {ex.Message}");
        }

        // No event fires when the list was already empty; refresh anyway so the page matches the store.
        await RefreshForgottenAsync();
    }

    /// <summary>Turns the listener accounting into one honest sentence for the settings page.</summary>
    /// <param name="stats">Statistics, or <see langword="null"/> when capture has not started.</param>
    /// <returns>The description.</returns>
    private static string DescribeCapture(ClipboardMonitorStatistics? stats)
    {
        if (stats is not { } s)
        {
            return UiText.Translate("Not watching the clipboard.");
        }

        var text = UiText.Plural(
            s.Read,
            $"Since start: {s.Read:N0} clipboard change read the moment Windows announced it",
            $"Since start: {s.Read:N0} clipboard changes read the moment Windows announced them");
        text += s.Superseded == 0
            ? UiText.Translate(" — none overwritten before they could be read.")
            : UiText.Format($" — {s.Superseded:N0} replaced by a newer one within a fraction of a millisecond (usually one app updating the same copy twice).");
        if (s.LockedOut > 0)
        {
            text += UiText.Format($" {s.LockedOut:N0} skipped because another app kept the clipboard locked.");
        }

        if (s.Recovered > 0)
        {
            text += UiText.Plural(s.Recovered, $" The watchdog recovered {s.Recovered:N0} change Windows never announced.", $" The watchdog recovered {s.Recovered:N0} changes Windows never announced.");
        }

        return text;
    }

    /// <summary>
    /// Imports Windows' clipboard history now.
    /// </summary>
    /// <returns>A task completing when the import finished.</returns>
    public async Task ImportNowAsync()
    {
        IsImporting = true;
        ImportStatus = UiText.Translate("Importing…");
        try
        {
            ImportStatus = await controller.ImportWindowsHistoryAsync();
            await RefreshStatsAsync();
        }
        finally
        {
            IsImporting = false;
        }
    }

    /// <summary>
    /// Persists the ignored-apps text (normalized: one process name per entry).
    /// </summary>
    public void ApplyIgnoredApps()
    {
        var apps = ParseIgnoredApps(IgnoredAppsText);
        Update(s => s with { IgnoredApps = apps });
    }

    /// <summary>
    /// Appends every catalogued password manager and authenticator missing from the text box — including
    /// ones the user deleted earlier, which the automatic seeding never brings back — and saves the list.
    /// </summary>
    /// <remarks>
    /// Merges into the text box rather than the saved list, so unsaved edits the user typed are kept (and
    /// saved with it) instead of being overwritten.
    /// </remarks>
    /// <returns>How many process names were added (0 when all were already listed).</returns>
    public int AddKnownPasswordManagers()
    {
        var merged = KnownPasswordManagers.AddMissing(ParseIgnoredApps(IgnoredAppsText), out int added);
        IgnoredAppsText = string.Join(Environment.NewLine, merged);
        ApplyIgnoredApps();
        return added;
    }

    /// <summary>Splits the ignored-apps text box into entries (lines, commas or semicolons).</summary>
    /// <param name="text">The text.</param>
    /// <returns>Trimmed, non-empty entries in typed order.</returns>
    private static string[] ParseIgnoredApps(string text) =>
        text.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// Turns Windows' own clipboard history on or off.
    /// </summary>
    /// <param name="enabled">New state.</param>
    public void SetWindowsHistory(bool enabled)
    {
        try
        {
            WindowsClipboardSettings.SetWindowsHistoryEnabled(enabled);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppLog.Warn($"Changing Windows clipboard history failed: {ex.Message}");
        }

        RefreshSystemStatus();
    }

    /// <summary>
    /// Carries out <paramref name="plan"/> — releases its Win+letter shortcuts from Explorer, or gives them back — and
    /// restarts Explorer so it takes effect. Call after the user confirmed: the restart closes File Explorer windows.
    /// </summary>
    /// <remarks>
    /// Giving back suspends every BetterClipboard shortcut until Explorer has registered the keys again (at most 10 s), so
    /// Explorer is never beaten to its own shortcut; a key that is still one of BetterClipboard's shortcuts is then taken
    /// over through the keyboard hook, which lets go of it the moment BetterClipboard quits.
    /// </remarks>
    /// <param name="plan">The plan the user confirmed (the card's <see cref="ExplorerPlan"/> at that moment).</param>
    /// <returns>A task completing after Explorer restarted and the shortcuts were re-applied; failures are logged, never thrown.</returns>
    public async Task ApplyExplorerReleaseAsync(ExplorerReleasePlan plan)
    {
        if (plan.Action == ExplorerReleaseAction.None)
        {
            return;
        }

        try
        {
            bool release = plan.Action == ExplorerReleaseAction.Release;
            if (!release)
            {
                // Explorer registers its shortcuts once, when it starts. A shortcut BetterClipboard holds at that moment
                // stays BetterClipboard's and is dead once it quits (seen on a test desktop: Win+E re-registered by
                // BetterClipboard 1.5 s after the restart, before Explorer). So let go of every shortcut first, and take them
                // back - through the hook - only after Explorer registered the keys it was given back.
                await controller.SuspendHotkeysAsync();
            }

            if (WindowsClipboardSettings.SetReleasedByExplorer(plan.Keys.ToArray(), release))
            {
                await WindowsClipboardSettings.RestartExplorer();
                if (release)
                {
                    // Give the new Explorer a moment to start without the released keys, then re-apply ours so they switch
                    // from the hook to RegisterHotKey.
                    await Task.Delay(1500);
                }
                else if (!await controller.WaitForShortcutsTakenAsync(plan.Keys, TimeSpan.FromSeconds(10)))
                {
                    AppLog.Info($"{plan.KeyNames}: not registered by Explorer within 10 s of its restart; taking the shortcuts back anyway.");
                }
            }

            await controller.ApplyHotkeyAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Changing Explorer's shortcut registrations failed.", ex);
        }

        RefreshSystemStatus();
        RefreshHotkeyStatus();
    }

    /// <summary>
    /// Formats a byte count (KB/MB/GB); shared with the Delete stored dialog, which shows the same sizes, and with a picture's
    /// file details in the panel — all through <see cref="ByteSizeText"/>, so one rule formats every size the app shows.
    /// </summary>
    /// <param name="bytes">Byte count.</param>
    /// <returns>The formatted size.</returns>
    internal static string FormatBytes(long bytes) => ByteSizeText.Format(bytes);

    /// <summary>Persists a settings change unless loading.</summary>
    /// <param name="mutate">The change.</param>
    private void Update(Func<AppSettings, AppSettings> mutate)
    {
        if (loading)
        {
            return;
        }

        try
        {
            controller.Settings.Update(mutate);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Saving settings failed.", ex);
        }
    }

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnUseKeyboardHookFallbackChanged(bool value) => Update(s => s with { UseKeyboardHookFallback = value });

    /// <summary>Persists the change (NumberBox yields NaN when cleared; ignored).</summary>
    /// <param name="value">New value.</param>
    partial void OnMaxItemsChanged(double value)
    {
        if (!double.IsNaN(value))
        {
            Update(s => s with { MaxItems = (int)value });
        }
    }

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnRetentionDaysChanged(double value)
    {
        if (!double.IsNaN(value))
        {
            Update(s => s with { RetentionDays = (int)value });
        }
    }

    /// <summary>Persists the change (a NumberBox cleared by hand reports NaN, which keeps the saved value).</summary>
    /// <param name="value">New value.</param>
    partial void OnTempImageDaysChanged(double value)
    {
        if (!double.IsNaN(value))
        {
            Update(s => s with { TempImageDays = (int)value });
        }
    }

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnMaxItemSizeMBChanged(double value)
    {
        if (!double.IsNaN(value))
        {
            Update(s => s with { MaxItemSizeMB = (int)value });
        }
    }

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnMaxTotalSizeMBChanged(double value)
    {
        if (!double.IsNaN(value))
        {
            Update(s => s with { MaxTotalSizeMB = (int)value });
        }
    }

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnCaptureImagesChanged(bool value) => Update(s => s with { CaptureImages = value });

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnCaptureFilesChanged(bool value) => Update(s => s with { CaptureFiles = value });

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnPreserveAllFormatsChanged(bool value) => Update(s => s with { PreserveAllFormats = value });

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnPasteOnSelectChanged(bool value) => Update(s => s with { PasteOnSelect = value });

    /// <summary>Persists the change; the next summon opens the panel the chosen way (ClipboardFlyout.Focusless.cs).</summary>
    /// <param name="value">New value.</param>
    partial void OnLeaveFocusInAppChanged(bool value) => Update(s => s with { LeaveFocusInApp = value });

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnMoveToTopOnPasteChanged(bool value) => Update(s => s with { MoveToTopOnPaste = value });

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnPinnedOnTopChanged(bool value) => Update(s => s with { PinnedOnTop = value });

    /// <summary>
    /// Persists the change; the panel follows it when the controller sees the new settings (turned on, a closed panel goes
    /// back to All at once, ClipboardFlyout.Navigation.cs).
    /// </summary>
    /// <param name="value">New value.</param>
    partial void OnAlwaysOpenInAllChanged(bool value) => Update(s => s with { AlwaysOpenInAll = value });

    /// <summary>
    /// Persists the change; the crash watcher follows it when the controller sees the new settings (it starts, or is told to
    /// stop, at once: AppController.CrashRecovery.cs).
    /// </summary>
    /// <param name="value">New value.</param>
    partial void OnRestartAfterCrashChanged(bool value) => Update(s => s with { RestartAfterCrash = value });

    /// <summary>Persists the change; the cards follow it when the controller sees the new settings (ClipboardFlyout.ApplyCardTitles).</summary>
    /// <param name="value">New value.</param>
    partial void OnBoldCardTitlesChanged(bool value) => Update(s => s with { BoldCardTitles = value });

    /// <summary>Persists the place picked in the list, by its name (a later version's places read as the default).</summary>
    /// <param name="value">New list index; -1 (nothing selected, while the list is rebuilt) or an index past the list changes nothing.</param>
    partial void OnCardTitlePlaceIndexChanged(int value)
    {
        if (value is >= 0 and <= (int)TitlePlace.SecondLine)
        {
            Update(s => s with { CardTitlePlace = CardTitles.PlaceName((TitlePlace)value) });
        }
    }

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnCardTitleHidesSourceChanged(bool value) => Update(s => s with { CardTitleHidesSource = value });

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnImportWindowsHistoryOnStartupChanged(bool value) => Update(s => s with { ImportWindowsHistoryOnStartup = value });

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnIsCapturePausedChanged(bool value) => Update(s => s with { IsCapturePaused = value });

    /// <summary>Persists the change; the controller starts or stops the pipe when it sees the new settings.</summary>
    /// <param name="value">New value.</param>
    partial void OnEnableCommandLineChanged(bool value) => Update(s => s with { EnableCommandLine = value });

    /// <summary>
    /// Persists the error-report answer picked in the list (see <see cref="ErrorReportsIndex"/>); the controller follows it
    /// when it sees the new settings.
    /// </summary>
    /// <param name="value">New list index; -1 (nothing selected: never answered) or an index past the list changes nothing.</param>
    partial void OnErrorReportsIndexChanged(int value)
    {
        string? name = value switch
        {
            0 => ErrorReportChoice.AskName,
            1 => ErrorReportChoice.AutomaticName,
            2 => ErrorReportChoice.OffName,
            _ => null,
        };
        if (name is not null)
        {
            Update(s => s with { ErrorReports = name });
        }
    }

    /// <summary>The error-report list's entry for a stored answer (the inverse of <see cref="OnErrorReportsIndexChanged(int)"/>).</summary>
    /// <param name="stored">The settings' value (<see cref="AppSettings.ErrorReports"/>).</param>
    /// <returns>0 ask each time, 1 automatically, 2 don't send, -1 never answered.</returns>
    private static int ErrorReportsIndexOf(string? stored) => ErrorReportChoice.Parse(stored) switch
    {
        ErrorReportConsent.Ask => 0,
        ErrorReportConsent.Automatic => 1,
        ErrorReportConsent.Off => 2,
        _ => -1,
    };

    /// <summary>Persists the ShareX import switch (the controller starts or stops the folder watch).</summary>
    /// <param name="value">New value.</param>
    partial void OnImportShareXScreenshotsChanged(bool value) => Update(s => s with { ImportShareXScreenshots = value });

    /// <summary>
    /// Persists the Win+R history switch (the controller starts the watch and imports, or stops it and clears the
    /// snapshot); the status line follows the controller's status event.
    /// </summary>
    /// <param name="value">New value.</param>
    partial void OnRecordRunHistoryChanged(bool value) => Update(s => s with { RecordRunHistory = value });

    /// <summary>Persists the Everything tab switch (the controller starts or stops talking to Everything).</summary>
    /// <param name="value">New value.</param>
    partial void OnShowEverythingTabChanged(bool value)
    {
        Update(s => s with { ShowEverythingTab = value });
        RefreshEverythingStatus();
    }

    /// <summary>
    /// Persists the panel position picked in the list (<see cref="PlacementIndex"/>): both halves of it, the placement and
    /// whether a centered panel goes to the main screen, in one write.
    /// </summary>
    /// <param name="value">New list index; -1 (nothing selected, while the list is rebuilt) changes nothing.</param>
    partial void OnPlacementIndexChanged(int value)
    {
        (FlyoutPlacement Placement, bool MainScreen)? choice = value switch
        {
            0 => (FlyoutPlacement.NearCaret, false),
            1 => (FlyoutPlacement.NearCursor, false),
            2 => (FlyoutPlacement.CenterScreen, true),
            3 => (FlyoutPlacement.CenterScreen, false),
            _ => null,
        };
        if (choice is { } picked)
        {
            Update(s => s with { Placement = picked.Placement, CenterOnMainScreen = picked.MainScreen });
        }
    }

    /// <summary>The panel position list's entry for a settings snapshot (the inverse of <see cref="OnPlacementIndexChanged(int)"/>).</summary>
    /// <param name="settings">The snapshot.</param>
    /// <returns>0 next to the text cursor (also for an unknown placement), 1 next to the mouse, 2 center of the main screen, 3 center of the current screen.</returns>
    private static int PlacementIndexOf(AppSettings settings) => settings.Placement switch
    {
        FlyoutPlacement.NearCursor => 1,
        FlyoutPlacement.CenterScreen => settings.CenterOnMainScreen ? 2 : 3,
        _ => 0,
    };

    /// <summary>
    /// Persists the lines per card; the controller then applies them to the panel, also while it shows
    /// (<c>ClipboardFlyout.ApplyCardLines</c>). A number box cleared by hand reports NaN, which keeps the saved value; one
    /// out of range is kept in range by the settings (<see cref="AppSettings.Normalize"/>), as the box itself does.
    /// </summary>
    /// <param name="value">New value.</param>
    partial void OnLinesPerCardChanged(double value)
    {
        if (!double.IsNaN(value))
        {
            Update(s => s with { LinesPerCard = (int)Math.Round(value) });
        }
    }

    /// <summary>
    /// Persists one ticked or unticked box of Settings › Panel › Buttons in the panel, keeping the others as stored
    /// (<see cref="PanelButtons.WithShown"/>); the controller then applies the header (<c>ClipboardFlyout.ApplyHeaderButtons</c>).
    /// Unticking the pin also lets the panel close after pasting again (<see cref="AppSettings.PanelStaysOpen"/>).
    /// </summary>
    /// <param name="button">The button.</param>
    /// <param name="shown">Whether it shows.</param>
    private void SetPanelButtonShown(PanelButton button, bool shown) =>
        Update(s => s with { HiddenPanelButtons = PanelButtons.WithShown(s.HiddenPanelButtons, button, shown) });

    /// <summary>
    /// Settings' up or down arrow on a row of Buttons in the panel: moves that row's button one listed place left (up) or
    /// right (down) in the panel's header (<see cref="PanelButtons.Move"/>), saves the order
    /// (<see cref="AppSettings.PanelButtonOrder"/>, empty again for the default order), and shows it in the rows at once, so
    /// the window can give the keyboard to the arrow that follows the button (CLAUDE.md §2.58).
    /// </summary>
    /// <param name="position">The row whose arrow was pressed (<see cref="PanelButtonRowViewModel.Position"/>).</param>
    /// <param name="later"><see langword="true"/> for the down arrow (right in the panel), <see langword="false"/> for up (left).</param>
    /// <returns>
    /// The row the button stands in afterwards; <paramref name="position"/> itself when it could not move (the top row's up
    /// arrow, the bottom row's down arrow, a position out of range).
    /// </returns>
    public int MovePanelButton(int position, bool later)
    {
        if (position < 0 || position >= PanelButtonRows.Count)
        {
            return position;
        }

        var button = PanelButtonRows[position].Button;
        var order = PanelButtons.Arrange(controller.Settings.Current.PanelButtonOrder);
        if (!PanelButtons.CanMove(order, button, later, IsPanelButtonListed))
        {
            return position;
        }

        var moved = PanelButtons.Move(order, button, later, IsPanelButtonListed);
        Update(s => s with { PanelButtonOrder = PanelButtons.ToStored(moved) });

        // At once, not when the settings change comes back through the window (queued): the window moves the keyboard next,
        // and needs the rows to say where the button is now. The queued load then puts the same values in again.
        RefreshPanelButtonRows(controller.Settings.Current);
        for (int row = 0; row < PanelButtonRows.Count; row++)
        {
            if (PanelButtonRows[row].Button == button)
            {
                return row;
            }
        }

        return position;
    }

    /// <summary>
    /// Puts the saved order and boxes into the rows of Buttons in the panel: the listed buttons in the order the header shows
    /// them (<see cref="PanelButtons.Arrange"/>), each with its tick and which arrows can move it. Changes no setting.
    /// </summary>
    /// <param name="settings">The settings snapshot.</param>
    private void RefreshPanelButtonRows(AppSettings settings)
    {
        var order = PanelButtons.Arrange(settings.PanelButtonOrder);
        var listed = order.Where(IsPanelButtonListed).ToArray();
        for (int row = 0; row < PanelButtonRows.Count && row < listed.Length; row++)
        {
            var button = listed[row];
            PanelButtonRows[row].Assign(
                button,
                !PanelButtons.IsHidden(settings.HiddenPanelButtons, button),
                PanelButtons.CanMove(order, button, later: false, IsPanelButtonListed),
                PanelButtons.CanMove(order, button, later: true, IsPanelButtonListed));
        }
    }

    /// <summary>
    /// Whether Settings lists a header button: every one, except the update button in the Microsoft Store edition, whose
    /// updates come from the Store (it has no update button to show, hide or move; CLAUDE.md §2.47).
    /// </summary>
    /// <param name="button">The button.</param>
    /// <returns><see langword="true"/> when it has a row.</returns>
    private static bool IsPanelButtonListed(PanelButton button) => button != PanelButton.Updates || !AppController.IsStoreEdition;

    /// <summary>
    /// The slider moved (a drag's step, an arrow key, a click on the track): the panel shows the level at once
    /// (<see cref="AppController.PreviewBackgroundTransparency"/>), and the level is saved once the slider rested for
    /// <see cref="BackgroundTransparencySaveDelay"/>. Saving every step would make Settings reload after each one
    /// (<c>SettingsWindow.OnSettingsChanged</c> → <see cref="Load"/>, which reads the registry and more), and stutter the drag.
    /// </summary>
    /// <param name="value">The slider's value; NaN is ignored.</param>
    partial void OnBackgroundTransparencyChanged(double value)
    {
        if (loading || double.IsNaN(value))
        {
            return;
        }

        int level = PanelBackdrop.Normalize((int)Math.Round(value));
        controller.PreviewBackgroundTransparency(level);
        pendingBackgroundTransparency = level;
        if (backgroundTransparencyTimer is null)
        {
            backgroundTransparencyTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
            backgroundTransparencyTimer.Interval = BackgroundTransparencySaveDelay;
            backgroundTransparencyTimer.IsRepeating = false;
            backgroundTransparencyTimer.Tick += BackgroundTransparencyTimer_Tick;
        }

        backgroundTransparencyTimer.Stop();
        backgroundTransparencyTimer.Start();
    }

    /// <summary>The slider rested: saves the level it shows.</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Unused.</param>
    private void BackgroundTransparencyTimer_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) => UiCallbacks.Run(() => SaveBackgroundTransparency());

    /// <summary>
    /// Saves the level the slider shows when it has not been saved yet (<see cref="AppSettings.BackgroundTransparency"/>); the
    /// settings change then reaches the panel as usual. Nothing to do otherwise.
    /// </summary>
    private void SaveBackgroundTransparency()
    {
        backgroundTransparencyTimer?.Stop();
        if (pendingBackgroundTransparency is not { } level)
        {
            return;
        }

        pendingBackgroundTransparency = null;
        Update(s => s with { BackgroundTransparency = level });
    }

    /// <summary>
    /// The Keep the panel in memory slider moved (a drag's step, an arrow key, a click on the track): its words follow at once
    /// (<see cref="PanelMemoryText"/>), and the keep time is saved once the slider rested, as the transparency slider's level
    /// is (each save reloads Settings, which would stutter a drag). Loading sets the words and saves nothing.
    /// </summary>
    /// <param name="value">The slider's value; NaN is ignored, anything else is rounded and kept within the slider.</param>
    partial void OnPanelMemoryPositionChanged(double value)
    {
        if (double.IsNaN(value))
        {
            return;
        }

        int position = Math.Clamp((int)Math.Round(value), PanelMemory.NeverKeepPosition, PanelMemory.NeverReleasePosition);
        PanelMemoryText = PanelMemory.Describe(PanelMemory.KeepSecondsAt(position));
        if (loading)
        {
            return;
        }

        pendingPanelMemoryPosition = position;
        if (panelMemoryTimer is null)
        {
            panelMemoryTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
            panelMemoryTimer.Interval = BackgroundTransparencySaveDelay;
            panelMemoryTimer.IsRepeating = false;
            panelMemoryTimer.Tick += PanelMemoryTimer_Tick;
        }

        panelMemoryTimer.Stop();
        panelMemoryTimer.Start();
    }

    /// <summary>The memory slider rested: saves the keep time it shows.</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Unused.</param>
    private void PanelMemoryTimer_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) => UiCallbacks.Run(() => SavePanelMemory());

    /// <summary>
    /// Saves the keep time the memory slider shows when it has not been saved yet
    /// (<see cref="AppSettings.KeepPanelInMemorySeconds"/>); the settings change then reaches the controller, which re-arms its
    /// keep timer (<c>AppController.ApplyPanelMemorySetting</c>). Nothing to do otherwise.
    /// </summary>
    private void SavePanelMemory()
    {
        panelMemoryTimer?.Stop();
        if (pendingPanelMemoryPosition is not { } position)
        {
            return;
        }

        pendingPanelMemoryPosition = null;
        var keep = PanelMemory.KeepSecondsAt(position);
        Update(s => s with { KeepPanelInMemorySeconds = keep });
    }

    /// <summary>
    /// The window is closing: saves what a slider shows and has not saved yet (Settings closed within a moment of the last
    /// step: the transparency level, the panel's keep time, the hover delay), and lets go of their timers: a handler on a
    /// timer that refers to this object would keep it, and the window with it, in memory (CLAUDE.md §4, the timers of a
    /// closed window). Called from <c>SettingsWindow.OnClosed</c>.
    /// </summary>
    public void Close()
    {
        SaveBackgroundTransparency();
        if (backgroundTransparencyTimer is not null)
        {
            backgroundTransparencyTimer.Tick -= BackgroundTransparencyTimer_Tick;
            backgroundTransparencyTimer = null;
        }

        // The memory slider's position too, and its timer let go for the same reason.
        SavePanelMemory();
        if (panelMemoryTimer is not null)
        {
            panelMemoryTimer.Tick -= PanelMemoryTimer_Tick;
            panelMemoryTimer = null;
        }

        // And the hover delay's (SettingsViewModel.HoverPeek.cs).
        CloseHoverPeek();
    }

    /// <summary>Persists the change.</summary>
    /// <param name="value">New value.</param>
    partial void OnThemeIndexChanged(int value)
    {
        if (value >= 0)
        {
            Update(s => s with { Theme = (AppTheme)value });
        }
    }

    /// <summary>
    /// Persists the UI language without restarting or interrupting clipboard capture, and offers the restart that applies
    /// it (<see cref="IsLanguageRestartPending"/>). A choice made here answers the language question too
    /// (<see cref="AppSettings.LanguageChosen"/>), so "Use Windows setting" picked here is never asked over at a start.
    /// </summary>
    /// <param name="value">An index into <see cref="LanguageOptions"/> (-1 while the combo box has no selection: ignored).</param>
    partial void OnLanguageIndexChanged(int value)
    {
        if (value >= 0 && value < LanguageOptions.Count)
        {
            // Update is muted while the settings load, so only the user's own change marks the question answered.
            Update(s => s with { InterfaceLanguage = LanguageOptions[value].Selection, LanguageChosen = true });
            IsLanguageRestartPending = !ReferenceEquals(
                UiText.Resolve(LanguageOptions[value].Selection, CultureInfo.CurrentUICulture.Name),
                UiText.Current);
        }
    }

    /// <summary>
    /// Settings' <em>Restart now</em>: restarts BetterClipboard so the chosen language applies everywhere
    /// (<see cref="AppController.RestartAsync"/>). The new process opens Settings again, in the new language.
    /// </summary>
    /// <returns>A task completing when the restart was started, or failed (then this process keeps running).</returns>
    public async Task RestartForLanguageAsync()
    {
        if (!await controller.RestartAsync())
        {
            // The log has the reason; the card keeps offering the restart, so the user can try again or restart by hand.
            IsLanguageRestartPending = true;
        }
    }

    /// <summary>
    /// Makes this copy start, or not, when this user signs in: writes or removes the user's own Run entry, clears an
    /// "off" mark Windows' startup apps list keeps for it, and declines or accepts the entry for every user
    /// (<see cref="SignInStartup.Plan"/>). Then shows what Windows holds now, so a write that failed does not leave the
    /// switch saying something untrue.
    /// </summary>
    /// <param name="value">New value.</param>
    partial void OnLaunchAtStartupChanged(bool value)
    {
        if (loading)
        {
            return;
        }

        // The Microsoft Store edition starts through its package's startup task, never through the Run key
        // (SettingsViewModel.Store.cs).
        if (IsStoreEdition)
        {
            _ = SetPackagedStartupAsync(value);
            return;
        }

        var exe = AppController.ExecutablePath;
        var skipBefore = controller.Settings.Current.SkipAllUsersStartup;
        try
        {
            var change = SignInStartup.Plan(value, StartupRegistration.ReadEntries(), exe, skipBefore);
            StartupRegistration.Apply(change, exe);
            if (change.SkipAllUsers != skipBefore)
            {
                Update(s => s with { SkipAllUsersStartup = change.SkipAllUsers });
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            AppLog.Warn($"Changing start-with-Windows failed: {ex.Message}");
        }

        // As loading: the property set below must not run this handler again.
        loading = true;
        try
        {
            RefreshLaunchAtStartup(controller.Settings.Current);
        }
        finally
        {
            loading = false;
        }
    }

    /// <summary>
    /// Reads what Windows holds for this user's sign-in start into the switch and its description.
    /// </summary>
    /// <param name="settings">The settings whose <see cref="AppSettings.SkipAllUsersStartup"/> counts.</param>
    /// <remarks>Never throws: <see cref="StartupRegistration.ReadEntries()"/> takes an unreadable key for an empty one.</remarks>
    private void RefreshLaunchAtStartup(AppSettings settings)
    {
        // The Microsoft Store edition asks Windows about its startup task instead; the answer arrives a moment later
        // (SettingsViewModel.Store.cs).
        if (IsStoreEdition)
        {
            _ = RefreshPackagedStartupAsync();
            return;
        }

        var exe = AppController.ExecutablePath;
        var entries = StartupRegistration.ReadEntries();
        LaunchAtStartup = SignInStartup.StartsThisCopy(entries, exe, settings.SkipAllUsersStartup);
        LaunchAtStartupDescription = SignInStartup.Describe(entries, exe);
    }
}
