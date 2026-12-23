using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using BetterClipboard.Core.Reports;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Startup;
using BetterClipboard.Core.Storage;
using BetterClipboard.Core.Updates;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// A settings file another program holds (CLAUDE.md §2.88): never set aside, never written over, waited for, and taken over
/// as soon as it can be read, with what was changed meanwhile on top.
/// </summary>
public sealed class HeldSettingsTests : IDisposable
{
    /// <summary>The user's settings in these tests: three choices of theirs, one of them a list with a name of their own.</summary>
    private const string OwnSettings = """{ "SchemaVersion": 2, "Theme": "Dark", "IsCapturePaused": true, "IgnoredApps": ["BC-TEST-Vault"], "MaxItems": 77 }""";

    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Path of the settings file under test.</summary>
    private string FilePath => Path.Combine(temp.Path, "settings.json");

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// The finding: a start that met a held file ran on the defaults and wrote them over the user's file at the next change.
    /// Now the read says that it did not happen, and neither the file nor the snapshot changes.
    /// </summary>
    [Fact]
    public void TryLoad_FileHeld_ChangesNothing()
    {
        File.WriteAllText(FilePath, OwnSettings);
        var store = new SettingsStore(FilePath);
        var before = store.Current;
        using (Hold(FileShare.None))
        {
            Assert.True(HeldFile.IsHeld(FilePath));
            Assert.False(store.TryLoad());
            Assert.Same(before, store.Current);
            Assert.False(store.HasUnreadFile);
        }

        Assert.False(HeldFile.IsHeld(FilePath));
        Assert.True(store.TryLoad());
        Assert.Equal(AppTheme.Dark, store.Current.Theme);
        AssertOnlyTheFile();
    }

    /// <summary>After the wait: the defaults apply, the store says the file was never read, and the file is as it was.</summary>
    [Fact]
    public void Load_FileHeld_RunsOnDefaultsAndKeepsTheFile()
    {
        File.WriteAllText(FilePath, OwnSettings);
        var store = new SettingsStore(FilePath);
        using (Hold(FileShare.None))
        {
            Assert.Equal(AppTheme.System, store.Load().Theme);
            Assert.True(store.HasUnreadFile);
        }

        Assert.Equal(OwnSettings, File.ReadAllText(FilePath));
        AssertOnlyTheFile();
    }

    /// <summary>
    /// While the file is held, a change applies at once (a pause that only looks like one would record what it should not) and
    /// nothing is written, also when the holder would allow the file to be replaced (<see cref="FileShare.Delete"/>):
    /// replacing works then, and would lose the user's settings.
    /// </summary>
    /// <param name="share">What the other program shares.</param>
    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Delete)]
    public void Update_WhileHeld_AppliesAndNeverReplacesTheFile(FileShare share)
    {
        File.WriteAllText(FilePath, OwnSettings);
        var store = new SettingsStore(FilePath);
        var raised = new List<AppSettings>();
        store.Changed += (_, s) => raised.Add(s);
        using (Hold(share))
        {
            store.Load();
            Assert.False(store.HasUnsavedChanges);
            store.Update(s => s with { LinesPerCard = 9 });
            Assert.Equal(9, Assert.Single(raised).LinesPerCard);
            Assert.Same(raised[0], store.Current);
            Assert.True(store.HasUnreadFile);
            Assert.True(store.HasUnsavedChanges);
        }

        Assert.Equal(OwnSettings, File.ReadAllText(FilePath));
        AssertOnlyTheFile();
        Assert.True(store.TryAdoptUnreadFile());
        Assert.False(store.HasUnsavedChanges);
        Assert.Equal(9, new SettingsStore(FilePath).Load().LinesPerCard);
    }

    /// <summary>
    /// The defaults that stand in for unread settings delete nothing: the user may have allowed a history far larger than the
    /// default budget. Their other rules apply, the ignored password managers above all.
    /// </summary>
    [Fact]
    public void CaptureRules_ForUnreadSettings_HaveNoLimits()
    {
        var defaults = new AppSettings { MaxItems = 10, RetentionDays = 3 }.Normalize();
        var rules = CaptureRules.FromSettings(defaults, withLimits: false);
        Assert.Equal(RetentionPolicy.Unlimited, rules.Retention);
        Assert.NotEmpty(rules.IgnoredProcessNames);

        var usual = CaptureRules.FromSettings(defaults).Retention;
        Assert.Equal((10, TimeSpan.FromDays(3), AppSettings.DefaultMaxTotalSizeMB * 1024L * 1024L), (usual.MaxItems, usual.MaxAge, usual.MaxTotalBytes));
    }

    /// <summary>Neither fallback nor a settings change may leak copies. Adoption restores the real privacy preferences.</summary>
    /// <param name="paused">The user's saved Pause switch.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnreadPrivacySettings_StopCaptureUntilAdoption(bool paused)
    {
        File.WriteAllText(FilePath, paused ? OwnSettings : OwnSettings.Replace("true", "false", StringComparison.Ordinal));
        var store = new SettingsStore(FilePath);
        using (Hold(FileShare.None))
        {
            Assert.True(CaptureRules.FromSettings(store.Load()).IsPaused);
            store.Update(s => s with { LinesPerCard = 7, IsCapturePaused = false });
            Assert.True(store.Current.IsCapturePaused);
            Assert.False(store.TryAdoptUnreadFile());
        }

        Assert.True(store.TryAdoptUnreadFile());
        var restored = new SettingsStore(FilePath).Load();
        Assert.Equal(paused, store.Current.IsCapturePaused);
        Assert.Equal(paused, restored.IsCapturePaused);
        Assert.Contains("BC-TEST-Vault", restored.IgnoredApps);
        Assert.Equal(7, restored.LinesPerCard);
    }

    /// <summary>A change made once the file can be read goes onto the user's own settings, not onto the defaults.</summary>
    [Fact]
    public void Update_OnceReadable_ChangesTheUsersOwnSettings()
    {
        File.WriteAllText(FilePath, OwnSettings);
        var store = new SettingsStore(FilePath);
        using (Hold(FileShare.None))
        {
            store.Load();
        }

        int raised = 0;
        store.Changed += (_, _) => raised++;
        store.Update(s => s with { LinesPerCard = 9 });

        Assert.Equal(1, raised);
        Assert.False(store.HasUnreadFile);
        var saved = new SettingsStore(FilePath).Load();
        Assert.Equal((AppTheme.Dark, true, 77, 9), (saved.Theme, saved.IsCapturePaused, saved.MaxItems, saved.LinesPerCard));
        Assert.Contains("BC-TEST-Vault", saved.IgnoredApps);
    }

    /// <summary>
    /// The regular look takes the user's settings over once it can, tells everyone once, and puts the changes made on the
    /// defaults on top: a switch as it was left, and a list by what was added and removed, so names of the user's own stay.
    /// </summary>
    [Fact]
    public void TryAdopt_OnceReadable_BringsTheUsersSettingsBackWithTheChangesMadeMeanwhile()
    {
        File.WriteAllText(FilePath, OwnSettings);
        var store = new SettingsStore(FilePath);
        var raised = new List<AppSettings>();
        string dropped;
        using (Hold(FileShare.None))
        {
            var defaults = store.Load();
            dropped = defaults.IgnoredApps[0];
            store.Update(s => s with
            {
                CaptureImages = false,
                IgnoredApps = [.. s.IgnoredApps.Skip(1), "BC-TEST-New"],
            });
            Assert.False(store.TryAdoptUnreadFile());
            store.Changed += (_, s) => raised.Add(s);
        }

        Assert.True(store.TryAdoptUnreadFile());
        Assert.False(store.TryAdoptUnreadFile());
        Assert.Same(store.Current, Assert.Single(raised));

        var saved = new SettingsStore(FilePath).Load();
        Assert.Equal((AppTheme.Dark, true, 77, false), (saved.Theme, saved.IsCapturePaused, saved.MaxItems, saved.CaptureImages));
        Assert.Contains("BC-TEST-Vault", saved.IgnoredApps);
        Assert.Contains("BC-TEST-New", saved.IgnoredApps);
        Assert.DoesNotContain(dropped, saved.IgnoredApps);
        AssertOnlyTheFile();
    }

    /// <summary>Without a change of the user's, taking the file over writes nothing: it is not this app's turn to rewrite it.</summary>
    [Fact]
    public void TryAdopt_NothingChangedMeanwhile_WritesNothing()
    {
        File.WriteAllText(FilePath, OwnSettings);
        var store = new SettingsStore(FilePath);
        Assert.False(store.TryAdoptUnreadFile());
        using (Hold(FileShare.None))
        {
            store.Load();
        }

        Assert.True(store.TryAdoptUnreadFile());
        Assert.Equal(AppTheme.Dark, store.Current.Theme);
        Assert.Equal(OwnSettings, File.ReadAllText(FilePath));
    }

    /// <summary>
    /// A program that has the file open for writing but lets others read: a whole file is read beside it, and half a file is
    /// its unfinished work, which is waited for and never set aside as corrupt.
    /// </summary>
    [Fact]
    public void TryLoad_WhileAnotherProgramWrites_ReadsAWholeFileAndWaitsForHalfOfOne()
    {
        File.WriteAllText(FilePath, OwnSettings);
        var store = new SettingsStore(FilePath);
        using (Hold(FileShare.ReadWrite, FileAccess.ReadWrite))
        {
            Assert.True(store.TryLoad());
            Assert.Equal(77, store.Current.MaxItems);
        }

        File.WriteAllText(FilePath, OwnSettings[..40]);
        using (Hold(FileShare.ReadWrite, FileAccess.ReadWrite))
        {
            // The start waits for this too, although the file itself opens (HeldFile.IsHeld).
            Assert.True(SettingsStore.IsHeld(FilePath));
            Assert.False(HeldFile.IsHeld(FilePath));
            Assert.False(store.TryLoad());
            Assert.Equal(77, store.Current.MaxItems);
        }

        AssertOnlyTheFile();

        // The writer is gone and left half a file: corrupt now. Only a load sets it aside, a look does not.
        Assert.False(SettingsStore.IsHeld(FilePath));
        AssertOnlyTheFile();
        Assert.True(store.TryLoad());
        Assert.False(File.Exists(FilePath));
        Assert.False(SettingsStore.IsHeld(FilePath));
    }

    /// <summary>
    /// A file this user may not read at all does not end by itself: the first change sets it aside under a name that says so
    /// and is saved, and the user's file still exists.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void Update_ReadingRefused_SetsTheFileAsideAndSaves()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs Windows' file permissions.");
        File.WriteAllText(FilePath, OwnSettings);
        var file = new FileInfo(FilePath);
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);
        var security = file.GetAccessControl();
        security.AddAccessRule(rule);
        file.SetAccessControl(security);

        var store = new SettingsStore(FilePath);
        Assert.False(store.TryLoad());
        store.Load();
        store.Update(s => s with { LinesPerCard = 9 });

        Assert.False(store.HasUnreadFile);
        Assert.Equal(9, new SettingsStore(FilePath).Load().LinesPerCard);
        var aside = new FileInfo(Assert.Single(Directory.GetFiles(temp.Path, "settings.json.unread-*")));
        security = aside.GetAccessControl();
        security.RemoveAccessRule(rule);
        aside.SetAccessControl(security);
        Assert.Equal(OwnSettings, File.ReadAllText(aside.FullName));
    }

    /// <summary>The wait ends as soon as the file is free, not at the end of its time, and gives up at the end of it.</summary>
    [Fact]
    public async Task TryLoad_WithTime_ReturnsWhenTheFileIsFree()
    {
        File.WriteAllText(FilePath, OwnSettings);
        var store = new SettingsStore(FilePath);
        var hold = Hold(FileShare.None);
        Assert.False(store.TryLoad(TimeSpan.FromMilliseconds(300)));
        Assert.False(HeldFile.Wait(() => HeldFile.IsHeld(FilePath), TimeSpan.FromMilliseconds(300)));

        var waited = Stopwatch.StartNew();
        var load = Task.Run(() => store.TryLoad(TimeSpan.FromMinutes(2)), TestContext.Current.CancellationToken);
        var wait = Task.Run(() => HeldFile.Wait(() => HeldFile.IsHeld(FilePath), TimeSpan.FromMinutes(2)), TestContext.Current.CancellationToken);
        hold.Dispose();
        Assert.True(await load);
        Assert.True(await wait);
        Assert.True(waited.Elapsed < TimeSpan.FromMinutes(1), $"Waited {waited.Elapsed}.");
        Assert.Equal(AppTheme.Dark, store.Current.Theme);
    }

    /// <summary>
    /// The installer's commands never write the defaults over a file they could not read: they say so and end with the exit
    /// code of a save that failed.
    /// </summary>
    [Fact]
    public void InstallerCommands_FileHeld_LeaveItAndSaySo()
    {
        File.WriteAllText(FilePath, OwnSettings);
        using (Hold(FileShare.Delete))
        {
            var output = new StringWriter();
            Assert.Equal(UpdateSetupCommand.ExitSaveFailed, UpdateSetupCommand.Run(["--set-update-check", "off"], output, FilePath, () => false, TimeSpan.Zero));
            Assert.Equal(ErrorReportSetupCommand.ExitSaveFailed, ErrorReportSetupCommand.Run(["--set-error-reports", "off"], output, FilePath, () => false, TimeSpan.Zero));
            Assert.Equal(2, output.ToString().Split("error: ").Length - 1);
        }

        Assert.Equal(OwnSettings, File.ReadAllText(FilePath));
        AssertOnlyTheFile();
    }

    /// <summary>
    /// The merge on its own: untouched members keep the user's value, the two lists that say an order are taken as they were
    /// left, and maps and plain values are replaced.
    /// </summary>
    [Fact]
    public void Merge_TakesOnlyWhatChanged()
    {
        var before = new AppSettings().Normalize();
        var after = before with
        {
            TabOrder = ["Images", "Text"],
            HiddenTabs = ["Links"],
            TextFontsByPlace = new Dictionary<string, string> { ["Cards"] = "Consolas" },
            KeepPanelInMemorySeconds = 60,
        };
        var own = before with { TabOrder = ["Text", "Images", "Links"], HiddenTabs = ["Files"], MaxItems = 5, TextFont = "Cascadia Code" };

        var merged = SettingsMerge.Apply(before, after, own);

        Assert.Equal(["Images", "Text"], merged.TabOrder);
        Assert.Equal(["Files", "Links"], merged.HiddenTabs);
        Assert.Equal("Consolas", Assert.Single(merged.TextFontsByPlace).Value);
        Assert.Equal((60, 5, "Cascadia Code"), (merged.KeepPanelInMemorySeconds, merged.MaxItems, merged.TextFont));
        Assert.Equal(["Files"], own.HiddenTabs);

        // Nothing changed: nothing is taken, whatever the two sides are.
        Assert.Equal(own, SettingsMerge.Apply(after, after with { }, own));
    }

    /// <summary>A write replaces the whole content or, when it cannot, nothing; the temporary file never stays.</summary>
    [Fact]
    public void AtomicFile_WritesAllOrNothing()
    {
        AtomicFile.WriteAllText(FilePath, "one");
        AtomicFile.WriteAllText(FilePath, "two");
        Assert.Equal("two", File.ReadAllText(FilePath));
        Assert.Throws<IOException>(() => AtomicFile.WriteAllText(FilePath, "three", overwrite: false));
        using (Hold(FileShare.Read))
        {
            Assert.ThrowsAny<Exception>(() => AtomicFile.WriteAllText(FilePath, "four"));
        }

        Assert.Equal("two", File.ReadAllText(FilePath));
        AssertOnlyTheFile();
    }

    /// <summary>Opens the settings file as another program would.</summary>
    /// <param name="share">What it lets others do.</param>
    /// <param name="access">What it opened the file for.</param>
    /// <returns>The hold; dispose it to let go.</returns>
    private FileStream Hold(FileShare share, FileAccess access = FileAccess.Read) => new(FilePath, FileMode.Open, access, share);

    /// <summary>Asserts that nothing was set aside and no temporary file was left: the folder holds the settings file alone.</summary>
    private void AssertOnlyTheFile() => Assert.Equal(["settings.json"], Directory.GetFiles(temp.Path).Select(Path.GetFileName));
}
