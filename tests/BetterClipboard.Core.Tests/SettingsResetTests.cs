using System.Text.RegularExpressions;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The reset of all settings (CLAUDE.md §2.97; the owner, 2026-12-31: "I want to reset all the settings but i never want to harm any
/// of the copies i already have"): every setting goes back or stays on purpose, nothing that can delete changes without the
/// user's word, a real history loses nothing, and the settings from before are in a file first.
/// </summary>
public sealed class SettingsResetTests : IDisposable
{
    /// <summary>The font copied text has by default in these tests.</summary>
    private const string Font = "Cascadia Mono";

    /// <summary>The settings as a fresh start has them.</summary>
    private static readonly AppSettings Defaults = new AppSettings().Normalize();

    /// <summary>
    /// Settings of a user who changed everything there is, each to a value that stays as it is when settings are normalized. A new
    /// setting joins here: <see cref="EverythingChanged_IsReallyEverything"/> fails until it does.
    /// </summary>
    private static readonly AppSettings Changed = new AppSettings
    {
        InterfaceLanguage = "he",
        LanguageChosen = true,
        StoreWelcomeAccepted = true,
        OpenHotkey = "Alt+Q",
        ExtraOpenHotkeys = ["Ctrl+Alt+B"],
        HotkeyHistory = ["Alt+Win+V"],
        UseKeyboardHookFallback = false,
        MaxItems = 500,
        RetentionDays = 90,
        MaxItemSizeMB = 512,
        MaxTotalSizeMB = 0,
        CaptureImages = false,
        TempImageDays = 60,
        CaptureFiles = false,
        PreserveAllFormats = true,
        PasteOnSelect = false,
        MoveToTopOnPaste = false,
        PinnedOnTop = false,
        ShowGroupsPane = true,
        KeepPanelOpen = true,
        HiddenPanelButtons = [nameof(PanelButton.Updates)],
        PanelButtonOrder = [nameof(PanelButton.Groups), nameof(PanelButton.Pause)],
        LeaveFocusInApp = false,
        KeepOpenTipDismissed = true,
        FlyoutWidth = 503,
        FlyoutHeight = 760,
        HiddenCardParts = [nameof(CardPart.Time)],
        CardPartsBelow = [nameof(CardPart.App)],
        CardPartsOnHover = [nameof(CardPart.Pin)],
        CardWordOrder = [nameof(CardPart.Details)],
        CardLineAbove = nameof(LineSide.Split),
        CardLineBelow = nameof(LineSide.Right),
        SearchBoxPlace = nameof(Core.Presentation.SearchBoxPlace.UnderHeader),
        ShowBottomBar = false,
        LinesPerCard = 12,
        PeekPicturesOnHover = false,
        PeekLongTextsOnHover = true,
        PicturePeekDelayMs = 1000,
        LongTextPeekDelayMs = 3000,
        PeekOnlyWithShift = true,
        LastTab = nameof(ClipFilter.Images),
        AlwaysOpenInAll = true,
        BoldCardTitles = false,
        CardTitlePlace = nameof(TitlePlace.End),
        CardTitleHidesSource = true,
        TabOrder = [nameof(ClipFilter.Images), nameof(ClipFilter.Text)],
        HiddenTabs = [nameof(ClipFilter.Links)],
        HiddenTabRows = [nameof(ClipFilter.Links)],
        SearchMatchCase = true,
        SearchWholeWord = true,
        SearchUseRegex = true,
        SearchFuzzy = true,
        SearchFuzzyBlend = true,
        TextViewerTextSize = 1.5,
        TextViewerWrap = false,
        TextViewerLineNumbers = false,
        TextFont = "Candara",
        TextFontsByPlace = new Dictionary<string, string> { [nameof(TextFontPlace.Cards)] = "Consolas" },
        ImportWindowsHistoryOnStartup = false,
        IsCapturePaused = true,
        SkipAllUsersStartup = true,
        ImportShareXScreenshots = false,
        MaxShareXCatchUp = 11,
        ImportWindowsScreenshots = false,
        MaxScreenshotsCatchUp = 12,
        RecordRunHistory = false,
        ShowEverythingTab = false,
        MaxHiddenEverythingPicks = 13,
        ShowPowerShellTab = false,
        MaxHiddenPowerShellCommands = 14,
        ShowCmdTab = false,
        MaxKeptCmdCommands = 15,
        MaxHiddenCmdCommands = 16,
        KeepClaudeCodePrompts = false,
        KeepCodexPrompts = false,
        KeepNotepadPlusPlusTabs = false,
        RecordNotepadPlusPlusFiles = false,
        IgnoredApps = ["BC-TEST"],
        SeededIgnoredApps = ["BC-TEST-SEEN"],
        Placement = FlyoutPlacement.CenterScreen,
        CenterOnMainScreen = true,
        Theme = AppTheme.Dark,
        BackgroundTransparency = 80,
        KeepPanelInMemorySeconds = 0,
        RestartAfterCrash = false,
        EnableCommandLine = true,
        CheckForUpdates = false,
        ErrorReports = "off",
        ErrorReportsInstallId = "0123456789abcdef",
        SkippedUpdateVersion = "9.9.9",
        ShowWhatsNew = false,
        WhatsNewSeen = "0.2.17",
        UpdateReminderShownUtc = TestData.Now,
        UpdateReminderVersion = "9.9.8",
        UpdateReminderFirstShownUtc = TestData.Now.AddDays(-3),
        RatingPromptPastes = 42,
        RatingPromptSinceUtc = TestData.Now.AddDays(-10),
        RatingPromptDone = true,
    }.Normalize();

    /// <summary>The settings whose change can take something from the user in one direction, by member.</summary>
    private static readonly HashSet<string> CanDelete =
    [
        nameof(AppSettings.CaptureImages), nameof(AppSettings.CaptureFiles), nameof(AppSettings.PreserveAllFormats), nameof(AppSettings.MaxItemSizeMB),
        nameof(AppSettings.MaxItems), nameof(AppSettings.RetentionDays), nameof(AppSettings.MaxTotalSizeMB), nameof(AppSettings.TempImageDays),
        nameof(AppSettings.ShowPowerShellTab), nameof(AppSettings.MaxHiddenPowerShellCommands),
        nameof(AppSettings.ShowCmdTab), nameof(AppSettings.MaxKeptCmdCommands), nameof(AppSettings.MaxHiddenCmdCommands),
        nameof(AppSettings.ShowEverythingTab), nameof(AppSettings.MaxHiddenEverythingPicks),
    ];

    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Path of the settings file under test.</summary>
    private string FilePath => Path.Combine(temp.Path, "settings.json");

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// No setting is forgotten: each stands in one line of the dialog, or is kept with a reason. This is the test a new setting
    /// fails first; its author then decides what a reset does with it, and whether its default can delete something.
    /// </summary>
    [Fact]
    public void EverySetting_GoesBack_OrIsKeptForAReason()
    {
        var listed = SettingsReset.RowMembers.SelectMany(row => row).ToList();
        Assert.Equal(listed.Count, listed.Distinct().Count());
        Assert.Empty(listed.Intersect(SettingsReset.Kept.Keys));
        Assert.Equal(
            SettingsMerge.Members.Select(member => member.Name).Order(StringComparer.Ordinal),
            listed.Concat(SettingsReset.Kept.Keys).Order(StringComparer.Ordinal));
        Assert.All(SettingsReset.Kept.Values, reason => Assert.EndsWith(".", reason, StringComparison.Ordinal));
    }

    /// <summary>The snapshot the tests below reset differs from the defaults in every setting there is, but the file's own version.</summary>
    [Fact]
    public void EverythingChanged_IsReallyEverything() => Assert.Equal(
        [nameof(AppSettings.SchemaVersion)],
        SettingsMerge.Members.Where(member => SettingsMerge.Same(member.GetValue(Changed), member.GetValue(Defaults))).Select(member => member.Name));

    /// <summary>
    /// With the user's word everything goes back but what is kept, and that is untouched; a second reset finds nothing. The kept
    /// list of shortcuts gains the default one, as at any change of a shortcut, and loses none.
    /// </summary>
    [Fact]
    public void WithTheTick_EverythingGoesBack_ButWhatIsKept()
    {
        var after = SettingsReset.Apply(Changed, deleteToo: true);
        foreach (var member in SettingsMerge.Members.Where(member => member.Name != nameof(AppSettings.HotkeyHistory)))
        {
            object? expected = member.GetValue(SettingsReset.Kept.ContainsKey(member.Name) ? Changed : Defaults);
            Assert.True(SettingsMerge.Same(expected, member.GetValue(after)), $"{member.Name} is {member.GetValue(after)}.");
        }

        Assert.Equal(["Win+V", "Alt+Q", "Ctrl+Alt+B", "Alt+Win+V"], after.HotkeyHistory);
        Assert.True(SettingsReset.Plan(after, Font).IsEmpty);
        Assert.True(SettingsReset.Plan(Defaults, Font).IsEmpty);
    }

    /// <summary>
    /// Without it, exactly the settings whose defaults can delete stay as they are: the size budget (none, and 16 GB by
    /// default), the largest item, the app-specific formats and the days of the temporary pictures. The dialog lists them apart.
    /// </summary>
    [Fact]
    public void WithoutTheTick_WhatCanDeleteStays()
    {
        string[] stays = [nameof(AppSettings.PreserveAllFormats), nameof(AppSettings.MaxItemSizeMB), nameof(AppSettings.MaxTotalSizeMB), nameof(AppSettings.TempImageDays)];
        var after = SettingsReset.Apply(Changed, deleteToo: false);
        var ticked = SettingsReset.Apply(Changed, deleteToo: true);
        foreach (var member in SettingsMerge.Members)
        {
            var expected = member.GetValue(stays.Contains(member.Name) ? Changed : ticked);
            Assert.True(SettingsMerge.Same(expected, member.GetValue(after)), $"{member.Name} is {member.GetValue(after)}.");
        }

        var plan = SettingsReset.Plan(Changed, Font);
        Assert.Equal(["Preserve app-specific formats", "Largest item (MB)", "History size budget (MB)", "Keep temporary pictures for (days)"], plan.Deleting.Select(change => change.Name));

        // Asked again, only those four are left to say anything about.
        var again = SettingsReset.Plan(after, Font);
        Assert.Empty(again.Changes);
        Assert.Equal(plan.Deleting, again.Deleting);
    }

    /// <summary>
    /// The dialog has one line for everything a reset changes, none twice, and none that reads as if nothing changed; also when only
    /// one of the settings behind a line differs, which its words may leave out (the main screen, for a panel at the caret).
    /// </summary>
    [Fact]
    public void Plan_NamesEveryChange_OldAndNew()
    {
        var plan = SettingsReset.Plan(Changed, Font);
        var all = plan.Changes.Concat(plan.Deleting).ToList();
        Assert.Equal(SettingsReset.RowMembers.Count, all.Count);
        Assert.Equal(all.Count, all.Select(change => change.Name).Distinct().Count());
        Assert.All(all, AssertReadsAsAChange);
        Assert.Contains(new SettingsResetChange("Open BetterClipboard", "Alt+Q · Ctrl+Alt+B", "Win+V"), plan.Changes);
        Assert.Contains(new SettingsResetChange("Panel position", "Center of the main screen", "Next to the text cursor"), plan.Changes);
        Assert.Contains(new SettingsResetChange("Panel size", "503 × 760", "400 × 560"), plan.Changes);
        Assert.Contains(new SettingsResetChange("Search box", "Magnifying glass, opens under the header", "Magnifying glass, opens in the header"), plan.Changes);
        Assert.Contains(new SettingsResetChange("Search options", "Aa · W · .* · FUZZ ↑", "Off"), plan.Changes);
        Assert.Contains(new SettingsResetChange("Text font", "Candara", Font), plan.Changes);
        Assert.Contains(new SettingsResetChange("Tabs", "Custom", "Default"), plan.Changes);
        Assert.Contains(new SettingsResetChange("Maximum items", "500", "No limit"), plan.Changes);
        Assert.Contains(new SettingsResetChange("Everything", "Off", "On"), plan.Changes);
        Assert.Contains(new SettingsResetChange("Keep the panel in memory", PanelMemoryText(0), PanelMemoryText(null)), plan.Changes);
        Assert.Contains(plan.Deleting, change => change.Name == "History size budget (MB)" && change.Before == "No limit" && Digits(change.After) == "16384");

        int alone = 0;
        foreach (string name in SettingsReset.RowMembers.SelectMany(row => row))
        {
            var member = SettingsMerge.Members.Single(one => one.Name == name);
            var one = Defaults with { };
            member.SetValue(one, member.GetValue(Changed));
            one = one.Normalize();
            if (SettingsMerge.Same(member.GetValue(one), member.GetValue(Defaults)))
            {
                // The rows of a tab are hidden only while the tab is: nothing by itself.
                Assert.Equal(nameof(AppSettings.HiddenTabRows), name);
                continue;
            }

            alone++;
            var single = SettingsReset.Plan(one, Font);
            AssertReadsAsAChange(Assert.Single(single.Changes.Concat(single.Deleting)));
            Assert.True(SettingsReset.Plan(SettingsReset.Apply(one, deleteToo: true), Font).IsEmpty, name);
        }

        Assert.Equal(SettingsReset.RowMembers.Sum(row => row.Count) - 1, alone);

        static string Digits(string text) => string.Concat(text.Where(char.IsAsciiDigit));
        static string PanelMemoryText(int? seconds) => Diagnostics.PanelMemory.Describe(seconds);
        static void AssertReadsAsAChange(SettingsResetChange change)
        {
            Assert.False(string.IsNullOrWhiteSpace(change.Name) || string.IsNullOrWhiteSpace(change.Before) || string.IsNullOrWhiteSpace(change.After));
            Assert.NotEqual(change.Before, change.After);
        }
    }

    /// <summary>
    /// Every limit that deletes when Settings closes (<see cref="PendingLimits"/>) waits for the tick when the default keeps less, and
    /// only then: 0 is no limit, so any number keeps less than it. A limit added there without a rule in the reset fails here.
    /// </summary>
    /// <param name="now">The limit in effect.</param>
    /// <param name="next">What stands for its default.</param>
    /// <param name="deletes">Whether the change can delete.</param>
    [Theory]
    [InlineData(0, 100, true)]
    [InlineData(200, 100, true)]
    [InlineData(101, 100, true)]
    [InlineData(50, 100, false)]
    [InlineData(100, 0, false)]
    public void EveryLimit_WaitsForTheTick_WhenItsDefaultKeepsLess(int now, int next, bool deletes)
    {
        var limits = typeof(PendingLimits).GetProperties().Where(property => property.PropertyType == typeof(int?)).Select(property => property.Name).ToList();
        Assert.Equal(7, limits.Count);
        Assert.Equal(deletes, PendingLimits.KeepsLess(now, next));
        foreach (string name in limits)
        {
            var member = SettingsMerge.Members.Single(one => one.Name == name);
            var before = With(member.Name, now);
            var target = With(member.Name, next);
            Assert.Equal(deletes ? now : next, member.GetValue(SettingsReset.Apply(before, target, deleteToo: false)));
            Assert.Equal(next, member.GetValue(SettingsReset.Apply(before, target, deleteToo: true)));

            // What Settings holds back is the same limit, and only when it deletes.
            var held = PendingLimits.Tighter(before, target);
            Assert.Equal(!deletes, held.IsEmpty);
            Assert.Equal(deletes ? next : null, typeof(PendingLimits).GetProperty(name)!.GetValue(held));
            Assert.Equal(deletes ? now : next, member.GetValue(held.KeepOutOf(target, before)));
            Assert.Equal(target, held.ApplyTo(held.KeepOutOf(target, before)));
        }
    }

    /// <summary>
    /// The other settings that can take something, each in the direction that takes: recording less strips an older copy when the same
    /// thing is copied again, fewer days delete temporary pictures, and the Cmd tab forgets its commands when it is switched off.
    /// </summary>
    /// <param name="setting">The setting.</param>
    /// <param name="more">Its value that keeps more.</param>
    /// <param name="less">Its value that keeps less.</param>
    /// <param name="recordsLess">Whether it is one of those that decide what a copy is made of.</param>
    [Theory]
    [InlineData(nameof(AppSettings.PreserveAllFormats), true, false, true)]
    [InlineData(nameof(AppSettings.CaptureImages), true, false, true)]
    [InlineData(nameof(AppSettings.CaptureFiles), true, false, true)]
    [InlineData(nameof(AppSettings.MaxItemSizeMB), 512, 64, true)]
    [InlineData(nameof(AppSettings.TempImageDays), 60, 30, false)]
    [InlineData(nameof(AppSettings.TempImageDays), 30, 0, false)]
    [InlineData(nameof(AppSettings.ShowCmdTab), true, false, false)]
    public void EveryOtherLoss_WaitsForTheTick(string setting, object more, object less, bool recordsLess)
    {
        var member = SettingsMerge.Members.Single(one => one.Name == setting);
        var (much, little) = (With(setting, more), With(setting, less));
        Assert.Equal(more, member.GetValue(SettingsReset.Apply(much, little, deleteToo: false)));
        Assert.Equal(less, member.GetValue(SettingsReset.Apply(much, little, deleteToo: true)));
        Assert.Equal(more, member.GetValue(SettingsReset.Apply(little, much, deleteToo: false)));
        Assert.Equal(recordsLess, SettingsReset.RecordsLess(much, little));
        Assert.False(SettingsReset.RecordsLess(little, much));
    }

    /// <summary>
    /// No other setting ever waits for the tick, whichever way it changes. A new one that can delete joins <see cref="CanDelete"/> with
    /// its rule; one that waits for no reason would show the user a box that means nothing.
    /// </summary>
    [Fact]
    public void NothingElse_WaitsForTheTick()
    {
        foreach (var (now, next) in new[] { (Changed, Defaults), (Defaults, Changed) })
        {
            var unticked = SettingsReset.Apply(now, next, deleteToo: false);
            var ticked = SettingsReset.Apply(now, next, deleteToo: true);
            Assert.Subset(CanDelete, SettingsMerge.Members.Where(one => !SettingsMerge.Same(one.GetValue(unticked), one.GetValue(ticked))).Select(one => one.Name).ToHashSet());
        }
    }

    /// <summary>
    /// The promise itself, on real histories: whatever limits the user has and whatever the defaults become, a reset without the tick
    /// leaves nothing for the prune to delete. With the tick the same histories do lose items, so the check would notice.
    /// </summary>
    [Fact]
    public void WithoutTheTick_NoHistoryLosesAnItem()
    {
        var random = new Random(31);
        long lostWithTheTick = 0;
        for (int round = 0; round < 24; round++)
        {
            var store = new ClipStore(Path.Combine(temp.Path, $"{round}.db"));
            store.Initialize();
            for (int i = 0; i < 25; i++)
            {
                // Pictures, some two megabytes in all: a budget is set in whole megabytes, which small texts would never reach,
                // and large ones would spend the test's time in the search index.
                var capture = new ClipCapture
                {
                    Formats = [new ClipFormatData(ClipFormatNames.Png, Enumerable.Repeat((byte)i, random.Next(1, 160_000)).ToArray())],
                    CapturedAtUtc = TestData.Now.AddHours(-random.Next(24 * 20)),
                    Source = TestData.Notepad,
                };
                long id = store.Upsert(capture, ContentClassifier.Classify(capture)!, null, bumpIfExists: true)!.Entry.Id;
                if (random.Next(6) == 0)
                {
                    store.SetPinned(id, true, TestData.Now);
                }
            }

            AppSettings now = Limits(), next = round % 4 == 0 ? Defaults : Limits();

            // What the user's own limits delete is theirs to lose; the reset is judged by what is left.
            store.PruneAndMeasure(RetentionOf(now), TestData.Now);
            var before = store.GetRetentionStats();

            var after = SettingsReset.Apply(now, next, deleteToo: false);
            Assert.Equal(0, store.PruneAndMeasure(RetentionOf(after), TestData.Now).Removed);
            Assert.Equal(before, store.GetRetentionStats());

            lostWithTheTick += store.PruneAndMeasure(RetentionOf(SettingsReset.Apply(now, next, deleteToo: true)), TestData.Now).Removed;
        }

        Assert.InRange(lostWithTheTick, 50, long.MaxValue);

        static RetentionPolicy RetentionOf(AppSettings settings) => CaptureRules.FromSettings(settings).Retention;
        AppSettings Limits() => (Defaults with
        {
            MaxItems = random.Next(2) == 0 ? 0 : random.Next(1, 30),
            RetentionDays = random.Next(2) == 0 ? 0 : random.Next(1, 25),
            MaxTotalSizeMB = random.Next(2) == 0 ? 0 : random.Next(1, 3),
        }).Normalize();
    }

    /// <summary>
    /// Why recording less counts as a loss: the newest copy of the same thing replaces the formats of the one kept, pinned or not. If
    /// this ever changes, the reset may stop asking about those settings.
    /// </summary>
    [Fact]
    public void ACopyMadeAgain_ReplacesTheKeptOnesFormats()
    {
        var store = new ClipStore(temp.DatabasePath);
        store.Initialize();
        var rich = TestData.Rich("BC-TEST", "<b>BC-TEST</b>");
        long id = store.Upsert(rich, ContentClassifier.Classify(rich)!, null, bumpIfExists: true)!.Entry.Id;
        store.SetPinned(id, true, TestData.Now);

        var plain = TestData.Text("BC-TEST", TestData.Now.AddMinutes(1));
        Assert.Equal(id, store.Upsert(plain, ContentClassifier.Classify(plain)!, null, bumpIfExists: true)!.Entry.Id);

        Assert.Equal([ClipFormatNames.UnicodeText], store.GetFormats(id).Select(format => format.Name));
    }

    /// <summary>
    /// A reset as the app does it: the settings from before lie in a file of their own that loads as they were, the new ones apply and
    /// are saved, and everyone hears of them once.
    /// </summary>
    [Fact]
    public void Run_ArchivesFirst_ThenResets()
    {
        var store = Saved(Changed);
        var before = store.Current;
        var heard = new List<AppSettings>();
        store.Changed += (_, settings) => heard.Add(settings);

        var result = SettingsReset.Run(store, deleteToo: false, new DateTimeOffset(2026, 12, 31, 14, 5, 9, TimeSpan.FromHours(2)));

        Assert.Equal(Path.Combine(temp.Path, "settings-before-reset-20261231-140509.json"), result.ArchivePath);
        AssertSame(before, new SettingsStore(result.ArchivePath).Load());
        AssertSame(SettingsReset.Apply(before, deleteToo: false), store.Current);
        AssertSame(store.Current, new SettingsStore(FilePath).Load());
        Assert.Same(store.Current, Assert.Single(heard));
        Assert.True(result.Later.IsEmpty);
        Assert.Equal(SettingsReset.Plan(before, Font).Changes.Count, result.Count);

        // The way back: the archive in the place of the settings.
        File.Copy(result.ArchivePath, FilePath, overwrite: true);
        AssertSame(before, new SettingsStore(FilePath).Load());
    }

    /// <summary>
    /// With the tick, the limits that delete still do not apply: they are handed back for the time Settings closes, like limits typed
    /// there, so a click by mistake can be taken back. Everything else applies at once.
    /// </summary>
    [Fact]
    public void Run_WithTheTick_HandsTheLimitsBack()
    {
        var store = Saved(Changed);
        var before = store.Current;

        var result = SettingsReset.Run(store, deleteToo: true, TestData.Now);

        Assert.Equal(PendingLimits.None with { MaxTotalSizeMB = AppSettings.DefaultMaxTotalSizeMB }, result.Later);
        Assert.Equal(0, store.Current.MaxTotalSizeMB);
        Assert.Equal((false, 64, 30), (store.Current.PreserveAllFormats, store.Current.MaxItemSizeMB, store.Current.TempImageDays));
        AssertSame(SettingsReset.Apply(before, deleteToo: true), result.Later.ApplyTo(store.Current));
        Assert.Equal(SettingsReset.RowMembers.Count, result.Count);
    }

    /// <summary>
    /// Every reset has a file of its own, and none is ever written over ("Keep reset forever in a file archived"): two within one
    /// second get a number, and the earlier ones stay byte for byte.
    /// </summary>
    [Fact]
    public void Run_EveryResetHasItsOwnArchive()
    {
        var store = Saved(Changed);
        var archives = new Dictionary<string, byte[]>();
        for (int reset = 0; reset < 4; reset++)
        {
            store.Update(settings => settings with { LinesPerCard = 10 + reset });
            var result = SettingsReset.Run(store, deleteToo: false, TestData.Now.AddSeconds(reset / 3));
            Assert.All(archives, one => Assert.Equal(one.Value, File.ReadAllBytes(one.Key)));
            Assert.Equal(10 + reset, new SettingsStore(result.ArchivePath).Load().LinesPerCard);
            archives.Add(result.ArchivePath, File.ReadAllBytes(result.ArchivePath));
        }

        string name = "settings-before-reset-20260925-120000";
        Assert.Equal([$"{name}.json", $"{name}-2.json", $"{name}-3.json", "settings-before-reset-20260925-120001.json"], archives.Keys.Select(Path.GetFileName));
        Assert.Equal(archives.Keys.Order(StringComparer.OrdinalIgnoreCase), SettingsStore.ArchivesIn(temp.Path));
        Assert.Empty(SettingsStore.ArchivesIn(Path.Combine(temp.Path, "none")));
    }

    /// <summary>No archive, no reset: with nowhere to write it, every setting stays, on the drive too, and nobody hears of a change.</summary>
    [Fact]
    public void Run_WithoutAnArchive_ChangesNothing()
    {
        // The settings' folder is a file: nothing can be made in it.
        string blocked = Path.Combine(temp.Path, "blocked");
        File.WriteAllText(blocked, "BC-TEST");
        var store = new SettingsStore(Path.Combine(blocked, "settings.json"));
        store.Update(_ => Changed);
        var before = store.Current;
        int heard = 0;
        store.Changed += (_, _) => heard++;

        Assert.ThrowsAny<IOException>(() => SettingsReset.Run(store, deleteToo: true, TestData.Now));

        Assert.Same(before, store.Current);
        Assert.Equal(0, heard);
        Assert.Equal("BC-TEST", File.ReadAllText(blocked));
    }

    /// <summary>
    /// While the user's file was never read, there is nothing to reset: the defaults apply already, and an archive of them would pass
    /// for the user's settings. Once the file can be read, a reset takes it over first, archives that, and keeps what is to be kept.
    /// </summary>
    [Fact]
    public void Run_WaitsForAFileThatWasNeverRead()
    {
        string own = File.ReadAllText(Saved(Changed).FilePath);
        var store = new SettingsStore(FilePath);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Load();
            var defaults = store.Current;
            Assert.Throws<InvalidOperationException>(() => SettingsReset.Run(store, deleteToo: false, TestData.Now));
            Assert.Same(defaults, store.Current);
        }

        Assert.Equal(own, File.ReadAllText(FilePath));
        Assert.Empty(SettingsStore.ArchivesIn(temp.Path));

        var result = SettingsReset.Run(store, deleteToo: false, TestData.Now);
        AssertSame(Changed, new SettingsStore(result.ArchivePath).Load());
        AssertSame(SettingsReset.Apply(Changed, deleteToo: false), store.Current);
        Assert.Equal("he", store.Current.InterfaceLanguage);
    }

    /// <summary>
    /// The user's file can be read again, and in the same moment the archive fails: nothing is reset, but everyone hears that the user's
    /// own settings apply. They would otherwise go on with the defaults they were told of, until some later change.
    /// </summary>
    [Fact]
    public void Run_WhenOnlyTheArchiveFails_StillTakesTheUsersSettingsOver()
    {
        Saved(Changed);
        var store = new SettingsStore(FilePath);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Load();
        }

        // A folder stands where the archive should go.
        Directory.CreateDirectory(Path.Combine(temp.Path, "settings-before-reset-20260925-120000.json"));
        var heard = new List<AppSettings>();
        store.Changed += (_, settings) => heard.Add(settings);

        var failure = Record.Exception(() => SettingsReset.Run(store, deleteToo: true, TestData.Now));

        Assert.True(failure is IOException or UnauthorizedAccessException, $"{failure}");
        AssertSame(Changed, Assert.Single(heard));
        AssertSame(Changed, store.Current);
    }

    /// <summary>
    /// A change that could not be saved yet applies all the same, so it belongs into the archive; and a reset that cannot be saved
    /// applies and is saved later like any other change, with the archive on the drive already.
    /// </summary>
    [Fact]
    public void Run_WhileTheFileCannotBeReplaced_ArchivesWhatApplies()
    {
        var store = Saved(Defaults);
        SettingsResetResult result;
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            store.Update(settings => settings with { LinesPerCard = 9 });
            Assert.True(store.HasUnsavedChanges);
            result = SettingsReset.Run(store, deleteToo: false, TestData.Now);
            Assert.Equal(9, new SettingsStore(result.ArchivePath).Load().LinesPerCard);
            Assert.Equal(AppSettings.DefaultLinesPerCard, store.Current.LinesPerCard);
            Assert.True(store.HasUnsavedChanges);
        }

        Assert.True(store.TrySave());
        Assert.Equal(AppSettings.DefaultLinesPerCard, new SettingsStore(FilePath).Load().LinesPerCard);
    }

    /// <summary>
    /// The Microsoft Store edition's page has no switch for the update check, so its reset neither shows nor changes it: the same data
    /// folder can serve another edition, whose user switched it off.
    /// </summary>
    [Fact]
    public void StoreEdition_LeavesTheUpdateCheckAlone()
    {
        Assert.Contains(SettingsReset.Plan(Changed, Font).Changes, change => change.Name == "Check for updates automatically");
        Assert.DoesNotContain(SettingsReset.Plan(Changed, Font, storeEdition: true).Changes, change => change.Name == "Check for updates automatically");
        Assert.False(SettingsReset.Apply(Changed, deleteToo: true, storeEdition: true).CheckForUpdates);
        Assert.False(SettingsReset.Run(Saved(Changed), deleteToo: true, TestData.Now, storeEdition: true).Count == SettingsReset.RowMembers.Count);
    }

    /// <summary>
    /// The dialog calls each setting by the title of its card, in the page's order, and what stays by its card's title too: read from
    /// the page itself, so a card renamed there is renamed here. The few without a card are set in the panel or inside one.
    /// </summary>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    [Fact]
    public void Names_AreThePagesTitles_InItsOrder()
    {
        string page = File.ReadAllText(Path.Combine(RepoRoot(), "src", "BetterClipboard.App", "Views", "SettingsWindow.xaml"));
        var titles = Regex.Matches(page, @"Header=""(?:\{loc:Tr Text=(?:'(?<title>[^']+)'|&quot;(?<title>.+?)&quot;)\}|(?<title>[^""{]+))""")
            .Select(match => match.Groups["title"].Value).ToList();
        Assert.True(titles.Count > 45, $"Only {titles.Count} cards found.");

        var plan = SettingsReset.Plan(Changed, Font);
        string[] elsewhere = ["Panel size", "Groups column", "Pin: keep the panel open after pasting", "Tabs", "Search options", "Text viewer"];
        foreach (var part in new[] { plan.Changes, plan.Deleting })
        {
            var places = part.Select(change => change.Name).Except(elsewhere).Select(name => (Name: name, Place: titles.IndexOf(name))).ToList();
            Assert.All(places, one => Assert.True(one.Place >= 0, $"No card is called \"{one.Name}\"."));
            Assert.Equal(places.OrderBy(one => one.Place), places);
        }

        Assert.All(elsewhere, name => Assert.DoesNotContain(name, titles));
        var staying = SettingsResetText.Staying().Select(title => titles.IndexOf(title)).ToList();
        Assert.DoesNotContain(-1, staying);
        Assert.Equal(staying.Order(), staying);
    }

    /// <summary>
    /// Every text of the reset exists in every language: a missing one shows in English, in the one dialog where the user has to
    /// understand each word before they click.
    /// </summary>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    [Fact]
    public void EveryText_IsTranslated()
    {
        string sources = Path.Combine(RepoRoot(), "src");
        var scan = new UiTextSourceScan(sources);
        static bool IsReset(string where) => where.Contains("SettingsReset", StringComparison.Ordinal) || where.Contains("ResetSettings", StringComparison.Ordinal) || where.Contains("SettingsWindow.Reset", StringComparison.Ordinal);
        var texts = scan.Lookups.Concat(scan.XamlTexts).Where(one => IsReset(one.Where)).Select(one => one.Text).Distinct().ToList();
        var plurals = scan.Plurals.Where(one => IsReset(one.Where)).ToList();
        Assert.True(texts.Count > 60 && plurals.Count >= 7, $"{texts.Count} texts and {plurals.Count} plurals found.");

        foreach (var language in UiText.Languages.Where(language => language.Tag != UiText.EnglishTag))
        {
            string catalog = File.ReadAllText(Path.Combine(sources, "BetterClipboard.Core", "Localization", $"{language.Tag}.json"));
            using var rows = System.Text.Json.JsonDocument.Parse(catalog, UiText.CatalogParseOptions);
            Assert.All(texts, text => Assert.True(rows.RootElement.TryGetProperty(text, out _), $"{language.Tag} lacks \"{text}\"."));
            Assert.All(plurals, one => Assert.True(rows.RootElement.TryGetProperty(one.Other + "#other", out _), $"{language.Tag} lacks \"{one.Other}\"."));
        }
    }

    /// <summary>Asserts that two snapshots have the same settings: lists by their content, which a record's own equality leaves out.</summary>
    /// <param name="expected">One snapshot.</param>
    /// <param name="actual">The other one.</param>
    private static void AssertSame(AppSettings expected, AppSettings actual) => Assert.All(
        SettingsMerge.Members,
        member => Assert.True(SettingsMerge.Same(member.GetValue(expected), member.GetValue(actual)), $"{member.Name}: {member.GetValue(expected)} and {member.GetValue(actual)}."));

    /// <summary>The defaults with one setting changed.</summary>
    /// <param name="setting">The setting's name.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The normalized settings.</returns>
    private static AppSettings With(string setting, object value)
    {
        var settings = Defaults with { };
        SettingsMerge.Members.Single(member => member.Name == setting).SetValue(settings, value);
        return settings.Normalize();
    }

    /// <summary>A store over a file with these settings in it, loaded.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The store.</returns>
    private SettingsStore Saved(AppSettings settings)
    {
        new SettingsStore(FilePath).Update(_ => settings);
        var store = new SettingsStore(FilePath);
        store.Load();
        AssertSame(settings, store.Current);
        return store;
    }

    /// <summary>
    /// The repository root: the nearest folder above the test binaries that holds <c>BetterClipboard.sln</c> (as in
    /// <c>SettingsPageSourceTests</c>).
    /// </summary>
    /// <returns>The root folder.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    private static string RepoRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException($"BetterClipboard.sln was not found above {AppContext.BaseDirectory}.");
    }
}
