using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Settings;

/// <summary>One line of the reset's dialog: a setting that is not at its default, what it is, and what it becomes.</summary>
/// <param name="Name">The setting as the Settings page titles it, in the interface language.</param>
/// <param name="Before">What it is now, in words.</param>
/// <param name="After">Its default, in words. Never the same text as <paramref name="Before"/>, which would read as no change.</param>
public sealed record SettingsResetChange(string Name, string Before, string After);

/// <summary>What a reset would change, worked out for the settings of one moment (<see cref="SettingsReset.Plan"/>).</summary>
/// <param name="Changes">The settings that go back to their defaults, in the order of the Settings page.</param>
/// <param name="Deleting">
/// The settings whose defaults can delete something the user has. They stay as they are unless the user says otherwise in the
/// dialog, so they are never part of <paramref name="Changes"/>.
/// </param>
public sealed record SettingsResetPlan(IReadOnlyList<SettingsResetChange> Changes, IReadOnlyList<SettingsResetChange> Deleting)
{
    /// <summary>Whether every setting a reset touches is at its default already.</summary>
    public bool IsEmpty => Changes.Count == 0 && Deleting.Count == 0;
}

/// <summary>What a reset did (<see cref="SettingsReset.Run"/>).</summary>
/// <param name="ArchivePath">The file with the settings from before (<see cref="SettingsStore.Archive"/>).</param>
/// <param name="Count">How many settings went back to their defaults, those in <paramref name="Later"/> among them.</param>
/// <param name="Before">The settings that were replaced: what the archive holds.</param>
/// <param name="Later">
/// The limits that delete and are not in effect yet: the caller holds them back until Settings closes, like limits the user
/// typed there (CLAUDE.md §2.60). Dropping them only means that they stay as they were. Empty unless the user asked to delete.
/// </param>
public sealed record SettingsResetResult(string ArchivePath, int Count, AppSettings Before, PendingLimits Later);

/// <summary>
/// Puts every setting back to its default, and never takes anything from the user on the way (Settings › App › Reset all
/// settings, CLAUDE.md §2.97; the owner, 2026-12-31: "I want to reset all the settings but i never want to harm any of the copies i
/// already have").
/// </summary>
/// <remarks>
/// <para>
/// <b>Three kinds of settings.</b> Most simply go back. A few stay whatever the user ticks (<see cref="Kept"/>): what the user
/// answered, wrote or was told once, and what they could not use BetterClipboard without. And some have a default that can
/// delete something: a size budget of 16 GB in place of none, or <em>Preserve app-specific formats</em> off, after which copying
/// the same thing again takes those formats from the copy already kept. Those stay unless the user ticks <em>Delete data
/// too</em> (the owner: "a checkbox of delete data which is unchecked. that forces settings that removes data to remain as is").
/// </para>
/// <para>
/// <b>Judged by the settings in effect, every time.</b> Whether a default deletes depends on what the user has now, so
/// <see cref="Apply(AppSettings, bool, bool)"/> looks again instead of trusting the plan the dialog showed: a setting changed from
/// the tray meanwhile must not slip through.
/// </para>
/// <para>
/// <b>Nothing is forgotten.</b> A setting is either in <see cref="Rows"/> or in <see cref="Kept"/>; <c>SettingsResetTests</c> fail
/// for one that is in neither. A new one whose change can delete needs its <see cref="Row.Deletes"/>.
/// </para>
/// </remarks>
public static class SettingsReset
{
    /// <summary>The settings by name, for reading and setting them as a list.</summary>
    private static readonly FrozenDictionary<string, PropertyInfo> Members = SettingsMerge.Members.ToFrozenDictionary(member => member.Name, StringComparer.Ordinal);

    /// <summary>
    /// The settings a reset never touches, by name, each with its reason. The ones that have a place on the Settings page are
    /// named in the dialog (<see cref="SettingsResetText.Staying"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, string> Kept { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [nameof(AppSettings.SchemaVersion)] = "The file's format, no setting.",
        [nameof(AppSettings.InterfaceLanguage)] = "What the user reads, this dialog included: another language could leave them unable to read anything.",
        [nameof(AppSettings.LanguageChosen)] = "The answer to the language question, asked once.",
        [nameof(AppSettings.StoreWelcomeAccepted)] = "The user's yes to recording: without it the Microsoft Store edition records nothing and asks again.",
        [nameof(AppSettings.HotkeyHistory)] = "The shortcuts used before: how the user gets their old one back with a click.",
        [nameof(AppSettings.IsCapturePaused)] = "What the user does at the moment. A reset that resumed recording could keep what they paused it for.",
        [nameof(AppSettings.IgnoredApps)] = "The user's own list. A name lost from it would let a password be recorded, which nothing takes back.",
        [nameof(AppSettings.SeededIgnoredApps)] = "Belongs to the list above: what was offered to it already.",
        [nameof(AppSettings.SkipAllUsersStartup)] = "Start with Windows, which otherwise lives in Windows and stays as well.",
        [nameof(AppSettings.ErrorReports)] = "The answer about sending something, asked once.",
        [nameof(AppSettings.ErrorReportsInstallId)] = "Which copy the reports sent so far came from.",
        [nameof(AppSettings.LastTab)] = "Where the panel was left, no setting.",
        [nameof(AppSettings.KeepOpenTipDismissed)] = "A tip the user has read.",
        [nameof(AppSettings.WhatsNewSeen)] = "News the user has seen.",
        [nameof(AppSettings.SkippedUpdateVersion)] = "A version the user turned down.",
        [nameof(AppSettings.UpdateReminderShownUtc)] = "When the user was last reminded.",
        [nameof(AppSettings.UpdateReminderVersion)] = "Which version the user was reminded of.",
        [nameof(AppSettings.UpdateReminderFirstShownUtc)] = "When those reminders began.",
        [nameof(AppSettings.RatingPromptPastes)] = "How far the count to the rating question is.",
        [nameof(AppSettings.RatingPromptSinceUtc)] = "When that count began.",
        [nameof(AppSettings.RatingPromptDone)] = "The answer to the rating question.",
    };

    /// <summary>
    /// The settings that go back, in the order of the Settings page, as the dialog lists them. Behind the Panel section's stand
    /// those the user sets in the panel itself.
    /// </summary>
    private static readonly Row[] Rows =
    [
        // Shortcut
        new(() => UiText.Translate("Open BetterClipboard"), [nameof(AppSettings.OpenHotkey), nameof(AppSettings.ExtraOpenHotkeys)], s => UiText.JoinLine(" · ", s.OpenHotkeys)),
        Switch(() => UiText.Translate("Take over shortcuts owned by Windows"), nameof(AppSettings.UseKeyboardHookFallback)),

        // Panel
        new(() => UiText.Translate("Panel position"), [nameof(AppSettings.Placement), nameof(AppSettings.CenterOnMainScreen)], PlacementText),
        Switch(() => UiText.Translate("Leave the keyboard with your app"), nameof(AppSettings.LeaveFocusInApp)),
        Switch(() => UiText.Translate("Show pinned items first"), nameof(AppSettings.PinnedOnTop)),
        Switch(() => UiText.Translate("Always open in All"), nameof(AppSettings.AlwaysOpenInAll)),
        new(
            () => UiText.Translate("What cards show"),
            [nameof(AppSettings.HiddenCardParts), nameof(AppSettings.CardPartsBelow), nameof(AppSettings.CardPartsOnHover), nameof(AppSettings.CardWordOrder), nameof(AppSettings.CardLineAbove), nameof(AppSettings.CardLineBelow)]),
        new(() => UiText.Translate("Card titles"), [nameof(AppSettings.BoldCardTitles), nameof(AppSettings.CardTitlePlace), nameof(AppSettings.CardTitleHidesSource)]),
        new(() => UiText.Translate("Search box"), [nameof(AppSettings.SearchBoxPlace)], SearchBoxText),
        Switch(() => UiText.Translate("Bottom bar"), nameof(AppSettings.ShowBottomBar)),
        Number(() => UiText.Translate("Lines per card"), nameof(AppSettings.LinesPerCard)),
        new(() => UiText.Translate("Text font"), [nameof(AppSettings.TextFont)], (s, defaultTextFont) => s.TextFont ?? defaultTextFont),
        new(() => UiText.Translate("Font per place"), [nameof(AppSettings.TextFontsByPlace)]),
        new(
            () => UiText.Translate("Peek on hover"),
            [nameof(AppSettings.PeekPicturesOnHover), nameof(AppSettings.PeekLongTextsOnHover), nameof(AppSettings.PicturePeekDelayMs), nameof(AppSettings.LongTextPeekDelayMs), nameof(AppSettings.PeekOnlyWithShift)]),
        new(() => UiText.Translate("Buttons in the panel"), [nameof(AppSettings.HiddenPanelButtons), nameof(AppSettings.PanelButtonOrder)]),
        new(() => UiText.Translate("Theme"), [nameof(AppSettings.Theme)], ThemeText),
        Number(() => UiText.Translate("Background transparency"), nameof(AppSettings.BackgroundTransparency)),

        // Set in the panel itself
        new(() => UiText.Translate("Panel size"), [nameof(AppSettings.FlyoutWidth), nameof(AppSettings.FlyoutHeight)], s => UiText.PixelSize(s.FlyoutWidth, s.FlyoutHeight)),
        Switch(() => UiText.Translate("Groups column"), nameof(AppSettings.ShowGroupsPane)),
        Switch(() => UiText.Translate("Pin: keep the panel open after pasting"), nameof(AppSettings.KeepPanelOpen)),
        new(() => UiText.Translate("Tabs"), [nameof(AppSettings.TabOrder), nameof(AppSettings.HiddenTabs), nameof(AppSettings.HiddenTabRows)]),
        new(
            () => UiText.Translate("Search options"),
            [nameof(AppSettings.SearchMatchCase), nameof(AppSettings.SearchWholeWord), nameof(AppSettings.SearchUseRegex), nameof(AppSettings.SearchFuzzy), nameof(AppSettings.SearchFuzzyBlend)],
            SearchTogglesText),
        new(() => UiText.Translate("Text viewer"), [nameof(AppSettings.TextViewerTextSize), nameof(AppSettings.TextViewerWrap), nameof(AppSettings.TextViewerLineNumbers)]),

        // Pasting
        Switch(() => UiText.Translate("Paste after choosing an item"), nameof(AppSettings.PasteOnSelect)),
        Switch(() => UiText.Translate("Move pasted items to the top"), nameof(AppSettings.MoveToTopOnPaste)),

        // Capture. None of these deletes anything by itself, but a setting that records less strips older copies one by one
        // (RecordsLess).
        Switch(() => UiText.Translate("Record images"), nameof(AppSettings.CaptureImages), (now, next) => now.CaptureImages && !next.CaptureImages),
        Switch(() => UiText.Translate("Record copied files"), nameof(AppSettings.CaptureFiles), (now, next) => now.CaptureFiles && !next.CaptureFiles),
        Switch(() => UiText.Translate("Preserve app-specific formats"), nameof(AppSettings.PreserveAllFormats), (now, next) => now.PreserveAllFormats && !next.PreserveAllFormats),

        // History. The largest item is a capture setting in this respect: a format that does not fit is left out.
        Limit(() => UiText.Translate("Maximum items"), nameof(AppSettings.MaxItems)),
        Limit(() => UiText.Translate("Keep items for (days)"), nameof(AppSettings.RetentionDays)),
        Number(() => UiText.Translate("Largest item (MB)"), nameof(AppSettings.MaxItemSizeMB), (now, next) => next.MaxItemSizeMB < now.MaxItemSizeMB),
        Limit(() => UiText.Translate("History size budget (MB)"), nameof(AppSettings.MaxTotalSizeMB)),

        // Not a Limit: 0 days keeps the least here, not the most.
        Number(() => UiText.Translate("Keep temporary pictures for (days)"), nameof(AppSettings.TempImageDays), (now, next) => next.TempImageDays < now.TempImageDays),

        // Privacy
        Switch(() => UiText.Translate("Command line (bclip)"), nameof(AppSettings.EnableCommandLine)),

        // Windows clipboard
        Switch(() => UiText.Translate("Import from Windows"), nameof(AppSettings.ImportWindowsHistoryOnStartup)),

        // Integrations: each card's switch, with the limits on the same card.
        Switches(() => UiText.Translate("ShareX screenshots"), [nameof(AppSettings.ImportShareXScreenshots), nameof(AppSettings.MaxShareXCatchUp)]),
        Switches(() => UiText.Translate("Snipping Tool and Win+PrtScn"), [nameof(AppSettings.ImportWindowsScreenshots), nameof(AppSettings.MaxScreenshotsCatchUp)]),
        Switch(() => UiText.Translate("Notepad++ unsaved tabs"), nameof(AppSettings.KeepNotepadPlusPlusTabs)),
        Switch(() => UiText.Translate("Files opened in Notepad++"), nameof(AppSettings.RecordNotepadPlusPlusFiles)),
        Switch(() => UiText.Translate("Win+R history"), nameof(AppSettings.RecordRunHistory)),
        Switches(
            () => UiText.Translate("Pwsh tab (PowerShell history)"),
            [nameof(AppSettings.ShowPowerShellTab), nameof(AppSettings.MaxHiddenPowerShellCommands)],
            (now, next) => PendingLimits.KeepsLess(now.MaxHiddenPowerShellCommands, next.MaxHiddenPowerShellCommands)),

        // Switched off, the Cmd tab forgets the commands it kept: the one switch that deletes.
        Switches(
            () => UiText.Translate("Cmd tab (Command Prompt history)"),
            [nameof(AppSettings.ShowCmdTab), nameof(AppSettings.MaxKeptCmdCommands), nameof(AppSettings.MaxHiddenCmdCommands)],
            (now, next) => (now.ShowCmdTab && !next.ShowCmdTab)
                || PendingLimits.KeepsLess(now.MaxKeptCmdCommands, next.MaxKeptCmdCommands)
                || PendingLimits.KeepsLess(now.MaxHiddenCmdCommands, next.MaxHiddenCmdCommands)),
        Switch(() => UiText.Translate("Claude Code prompts"), nameof(AppSettings.KeepClaudeCodePrompts)),
        Switch(() => UiText.Translate("Codex prompts"), nameof(AppSettings.KeepCodexPrompts)),
        Switches(
            static () => "Everything",
            [nameof(AppSettings.ShowEverythingTab), nameof(AppSettings.MaxHiddenEverythingPicks)],
            (now, next) => PendingLimits.KeepsLess(now.MaxHiddenEverythingPicks, next.MaxHiddenEverythingPicks)),

        // App
        Switch(() => UiText.Translate("Restart after a crash"), nameof(AppSettings.RestartAfterCrash)),
        new(() => UiText.Translate("Keep the panel in memory"), [nameof(AppSettings.KeepPanelInMemorySeconds)], s => PanelMemory.Describe(s.KeepPanelInMemorySeconds)),

        // Updates
        Switch(() => UiText.Translate("Check for updates automatically"), nameof(AppSettings.CheckForUpdates)) with { InStoreEdition = false },
        Switch(() => UiText.Translate("What's new"), nameof(AppSettings.ShowWhatsNew)),
    ];

    /// <summary>The settings of each row by name, for the tests that no setting is forgotten and none stands twice.</summary>
    internal static IReadOnlyList<IReadOnlyList<string>> RowMembers => [.. Rows.Select(row => row.Settings)];

    /// <summary>Works out what a reset would change now. Changes nothing.</summary>
    /// <param name="now">The settings in effect.</param>
    /// <param name="defaultTextFont">The font copied text has by default on this PC (<see cref="TextFontSet.DefaultFamily"/>).</param>
    /// <param name="storeEdition">
    /// Whether this is the Microsoft Store edition: a setting its page does not have is neither shown nor reset, since the same
    /// file can serve another edition too.
    /// </param>
    /// <returns>The plan, in the interface language and the user's own number format.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="now"/> or <paramref name="defaultTextFont"/> is <see langword="null"/>.</exception>
    public static SettingsResetPlan Plan(AppSettings now, string defaultTextFont, bool storeEdition = false)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(defaultTextFont);
        var defaults = Defaults();
        var changes = new List<SettingsResetChange>();
        var deleting = new List<SettingsResetChange>();
        foreach (var row in Changed(now, defaults, storeEdition))
        {
            (row.Deletes(now, defaults) ? deleting : changes).Add(row.Describe(now, defaults, defaultTextFont));
        }

        return new SettingsResetPlan(changes, deleting);
    }

    /// <summary>The settings after a reset; nothing is saved or archived (<see cref="Run"/> does that).</summary>
    /// <param name="now">The settings in effect.</param>
    /// <param name="deleteToo">Whether settings whose defaults can delete something go back as well.</param>
    /// <param name="storeEdition">See <see cref="Plan"/>.</param>
    /// <returns>The normalized settings.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="now"/> is <see langword="null"/>.</exception>
    public static AppSettings Apply(AppSettings now, bool deleteToo, bool storeEdition = false) => Apply(now, Defaults(), deleteToo, storeEdition);

    /// <summary>
    /// <see cref="Apply(AppSettings, bool, bool)"/> towards given settings instead of the defaults: the tests' way to ask what
    /// happens once a default of a later version deletes.
    /// </summary>
    /// <param name="now">The settings in effect.</param>
    /// <param name="defaults">What stands for the defaults, normalized.</param>
    /// <param name="deleteToo">Whether settings that can delete something change as well.</param>
    /// <param name="storeEdition">See <see cref="Plan"/>.</param>
    /// <returns>The normalized settings.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="now"/> or <paramref name="defaults"/> is <see langword="null"/>.</exception>
    internal static AppSettings Apply(AppSettings now, AppSettings defaults, bool deleteToo, bool storeEdition = false)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(defaults);
        var next = now with { };
        foreach (string name in Changed(now, defaults, storeEdition).Where(row => deleteToo || !row.Deletes(now, defaults)).SelectMany(row => row.Settings))
        {
            // Reflection may set an init-only member; the copy is this method's own until it is returned.
            Members[name].SetValue(next, Members[name].GetValue(defaults));
        }

        return next.Normalize();
    }

    /// <summary>
    /// Archives the settings, then resets them, in one change (<see cref="SettingsStore.Update"/>). Without an archive nothing is
    /// reset: the user can always go back.
    /// </summary>
    /// <remarks>
    /// The limits that delete are not applied here, also when the user asked for it: what a limit deletes is gone for good, so
    /// it waits until Settings closes, like every other changed limit (<see cref="SettingsResetResult.Later"/>).
    /// </remarks>
    /// <param name="store">The settings.</param>
    /// <param name="deleteToo">Whether the user ticked <em>Delete data too</em>.</param>
    /// <param name="time">The time for the archive's name, in the user's offset.</param>
    /// <param name="storeEdition">See <see cref="Plan"/>.</param>
    /// <returns>What was done. A change that could not be saved applies all the same and is saved later (<see cref="SettingsStore.SaveFailure"/>).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="store"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The user's file cannot be read now (<see cref="SettingsStore.HasUnreadFile"/>); nothing was changed.</exception>
    /// <exception cref="IOException">The archive could not be written; nothing was changed.</exception>
    /// <exception cref="UnauthorizedAccessException">The archive could not be written; nothing was changed.</exception>
    public static SettingsResetResult Run(SettingsStore store, bool deleteToo, DateTimeOffset time, bool storeEdition = false)
    {
        ArgumentNullException.ThrowIfNull(store);

        // By itself, so that everyone hears of the user's own settings even when the archive then fails.
        store.TryAdoptUnreadFile();

        string archive = string.Empty;
        string summary = string.Empty;
        int count = 0;
        var before = store.Current;
        var later = PendingLimits.None;
        store.Update(now =>
        {
            before = now;

            // Inside the change, and first: the archive holds exactly the settings that are replaced, and an exception here
            // leaves everything as it is.
            archive = store.Archive(time);
            var defaults = Defaults();
            var rows = Changed(now, defaults, storeEdition).ToLookup(row => deleteToo || !row.Deletes(now, defaults));
            count = rows[true].Count();
            summary = $"{Names(rows[true])} back to default; kept, because the default can delete: {Names(rows[false])}";
            var next = Apply(now, defaults, deleteToo, storeEdition);
            later = PendingLimits.Tighter(now, next);
            return later.KeepOutOf(next, now);
        });

        // Names of settings only, never a value: one can be the user's own word (a font, an app).
        AppLog.Info($"Settings reset: {summary}. The settings from before are archived as {Path.GetFileName(archive)}.");
        return new SettingsResetResult(archive, count, before, later);

        static string Names(IEnumerable<Row> rows) => string.Join(", ", rows.SelectMany(row => row.Settings)) is { Length: > 0 } names ? names : "nothing";
    }

    /// <summary>
    /// Whether a copy recorded under other settings can hold fewer formats than one recorded now. The newest copy of the same
    /// content replaces the formats of the one already kept (<see cref="Storage.ClipStore"/>: the latest copy wins), pinned or
    /// not, so from then on every repeated copy takes them from an older one: a loss that comes slowly, with nothing to see.
    /// </summary>
    /// <param name="now">The settings in effect.</param>
    /// <param name="next">The settings to come.</param>
    /// <returns><see langword="true"/> when formats can be lost.</returns>
    internal static bool RecordsLess(AppSettings now, AppSettings next) =>
        (now.CaptureImages && !next.CaptureImages)
        || (now.CaptureFiles && !next.CaptureFiles)
        || (now.PreserveAllFormats && !next.PreserveAllFormats)
        || next.MaxItemSizeMB < now.MaxItemSizeMB;

    /// <summary>The defaults as a fresh start has them.</summary>
    /// <returns>A new normalized snapshot.</returns>
    private static AppSettings Defaults() => new AppSettings().Normalize();

    /// <summary>The rows whose settings differ from the defaults, in the page's order.</summary>
    /// <param name="now">The settings in effect.</param>
    /// <param name="defaults">The defaults.</param>
    /// <param name="storeEdition">See <see cref="Plan"/>.</param>
    /// <returns>The rows.</returns>
    private static IEnumerable<Row> Changed(AppSettings now, AppSettings defaults, bool storeEdition) =>
        Rows.Where(row => (row.InStoreEdition || !storeEdition)
            && row.Settings.Any(name => !SettingsMerge.Same(Members[name].GetValue(now), Members[name].GetValue(defaults))));

    /// <summary>A row of one switch.</summary>
    /// <param name="name">Its title.</param>
    /// <param name="setting">The setting, a <see cref="bool"/>.</param>
    /// <param name="deletes">Whether the change can delete something; <see langword="null"/> when it never can.</param>
    /// <returns>The row.</returns>
    private static Row Switch(Func<string> name, string setting, Func<AppSettings, AppSettings, bool>? deletes = null) => Switches(name, [setting], deletes);

    /// <summary>A row of a switch and what belongs to it on the same card; the words are the switch's.</summary>
    /// <param name="name">Its title.</param>
    /// <param name="settings">The switch, a <see cref="bool"/>, and the others behind it.</param>
    /// <param name="deletes">Whether the change can delete something; <see langword="null"/> when it never can.</param>
    /// <returns>The row.</returns>
    private static Row Switches(Func<string> name, string[] settings, Func<AppSettings, AppSettings, bool>? deletes = null) =>
        new(name, settings, s => OnOff((bool)Members[settings[0]].GetValue(s)!), deletes);

    /// <summary>A row of one number, shown as it is.</summary>
    /// <param name="name">Its title.</param>
    /// <param name="setting">The setting, an <see cref="int"/>.</param>
    /// <param name="deletes">Whether the change can delete something; <see langword="null"/> when it never can.</param>
    /// <returns>The row.</returns>
    private static Row Number(Func<string> name, string setting, Func<AppSettings, AppSettings, bool>? deletes = null) =>
        new(name, [setting], s => NumberText((int)Members[setting].GetValue(s)!), deletes);

    /// <summary>A row of a limit that deletes, 0 being none: it can delete whenever the default keeps less.</summary>
    /// <param name="name">Its title.</param>
    /// <param name="setting">The setting, an <see cref="int"/>.</param>
    /// <returns>The row.</returns>
    private static Row Limit(Func<string> name, string setting)
    {
        return new Row(name, [setting], s => Read(s) is var limit && limit > 0 ? NumberText(limit) : UiText.Translate("No limit"), (now, next) => PendingLimits.KeepsLess(Read(now), Read(next)));

        int Read(AppSettings settings) => (int)Members[setting].GetValue(settings)!;
    }

    /// <summary>A switch in words, as the page writes them beside it.</summary>
    /// <param name="on">Its state.</param>
    /// <returns>The word.</returns>
    private static string OnOff(bool on) => on ? UiText.Translate("On") : UiText.Translate("Off");

    /// <summary>A number in the user's own format.</summary>
    /// <param name="number">The number.</param>
    /// <returns>The text.</returns>
    private static string NumberText(int number) => number.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>The panel's position, as its list on the page says it.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The words.</returns>
    private static string PlacementText(AppSettings settings) => settings.Placement switch
    {
        FlyoutPlacement.NearCursor => UiText.Translate("Next to the mouse"),
        FlyoutPlacement.CenterScreen => settings.CenterOnMainScreen ? UiText.Translate("Center of the main screen") : UiText.Translate("Center of the current screen"),
        _ => UiText.Translate("Next to the text cursor"),
    };

    /// <summary>The place of the search box, as the choices on the page say it.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The words.</returns>
    private static string SearchBoxText(AppSettings settings) => settings.SearchBoxPlaceValue switch
    {
        SearchBoxPlace.UnderHeader => UiText.Translate("Magnifying glass, opens under the header"),
        SearchBoxPlace.Always => UiText.Translate("Always shown"),
        _ => UiText.Translate("Magnifying glass, opens in the header"),
    };

    /// <summary>The theme, as its list on the page says it.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The words.</returns>
    private static string ThemeText(AppSettings settings) => settings.Theme switch
    {
        AppTheme.Light => UiText.Translate("Light"),
        AppTheme.Dark => UiText.Translate("Dark"),
        _ => UiText.Translate("Use Windows setting"),
    };

    /// <summary>The toggles of the panel's search box that are on, by the signs they carry there.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The signs, or "Off" for none.</returns>
    private static string SearchTogglesText(AppSettings settings)
    {
        var on = new List<string>(4);
        if (settings.SearchMatchCase)
        {
            on.Add("Aa");
        }

        if (settings.SearchWholeWord)
        {
            on.Add("W");
        }

        if (settings.SearchUseRegex)
        {
            on.Add(".*");
        }

        if (settings.SearchFuzzy)
        {
            on.Add(settings.SearchFuzzyBlend ? "FUZZ ↑" : "FUZZ");
        }

        return on.Count == 0 ? OnOff(false) : UiText.JoinLine(" · ", on);
    }

    /// <summary>One line of the dialog: a title, the settings behind it, and how to say what they are.</summary>
    private sealed record Row
    {
        /// <summary>How the row says what its settings are; <see langword="null"/> for an arrangement no few words can give.</summary>
        private readonly Func<AppSettings, string, string>? words;

        /// <summary>Whether the change can delete something; <see langword="null"/> when it never can.</summary>
        private readonly Func<AppSettings, AppSettings, bool>? deletes;

        /// <summary>Creates a row whose words need nothing but the settings.</summary>
        /// <param name="name">Its title in the interface language, asked for at every use: the language is not known when this is made.</param>
        /// <param name="settings">Names of the settings it stands for, which go back together.</param>
        /// <param name="words">What they are, in words; <see langword="null"/> for "Custom" and "Default".</param>
        /// <param name="deletes">Whether going from the first settings to the second can delete something of the user's.</param>
        public Row(Func<string> name, string[] settings, Func<AppSettings, string>? words = null, Func<AppSettings, AppSettings, bool>? deletes = null)
        {
            Name = name;
            Settings = settings;
            this.words = words is null ? null : (now, _) => words(now);
            this.deletes = deletes;
        }

        /// <summary>Creates a row whose words also need the font copied text has by default on this PC.</summary>
        /// <param name="name">See the other constructor.</param>
        /// <param name="settings">See the other constructor.</param>
        /// <param name="words">What they are, in words, from the settings and that font.</param>
        public Row(Func<string> name, string[] settings, Func<AppSettings, string, string> words)
        {
            Name = name;
            Settings = settings;
            this.words = words;
        }

        /// <summary>The title in the interface language.</summary>
        public Func<string> Name { get; }

        /// <summary>Names of the settings the row stands for.</summary>
        public string[] Settings { get; }

        /// <summary>Whether the Microsoft Store edition's page has the setting.</summary>
        public bool InStoreEdition { get; init; } = true;

        /// <summary>
        /// Whether going from <paramref name="now"/> to <paramref name="next"/> can delete something: at once, once a list has
        /// grown, or at the next copy of the same thing. Then the whole row waits for the user's word.
        /// </summary>
        /// <param name="now">The settings in effect.</param>
        /// <param name="next">The settings to come.</param>
        /// <returns><see langword="true"/> when something can be lost.</returns>
        public bool Deletes(AppSettings now, AppSettings next) => deletes?.Invoke(now, next) == true;

        /// <summary>The row's line in the dialog.</summary>
        /// <param name="now">The settings in effect, which differ from the defaults in this row.</param>
        /// <param name="defaults">The defaults.</param>
        /// <param name="defaultTextFont">See <see cref="Plan"/>.</param>
        /// <returns>The line.</returns>
        public SettingsResetChange Describe(AppSettings now, AppSettings defaults, string defaultTextFont)
        {
            string? before = words?.Invoke(now, defaultTextFont);
            string? after = words?.Invoke(defaults, defaultTextFont);

            // The same words on both sides would say that nothing changes: the difference is in a part they leave out (a limit
            // beside its switch, a font picked by the name of the default).
            return before is null || after is null || before == after
                ? new SettingsResetChange(Name(), UiText.Translate("Custom"), UiText.Translate("Default"))
                : new SettingsResetChange(Name(), before, after);
        }
    }
}
