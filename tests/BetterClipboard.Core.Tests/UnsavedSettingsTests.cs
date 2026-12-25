using BetterClipboard.Core.Reports;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Updates;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Settings that cannot be written (a full drive, a file another program has open): the change applies and everyone hears of
/// it, it reaches the drive as soon as that works, and nobody who needs it on the drive is told that it is
/// (<see cref="SettingsStore.Update"/>, <see cref="SettingsSaveRetry"/>).
/// </summary>
/// <remarks>
/// "Cannot be written" is made with a program that reads the file and shares it for reading only, as a backup does: the
/// file can be read all the time, and only putting a new one in its place fails.
/// </remarks>
public sealed class UnsavedSettingsTests : IDisposable
{
    /// <summary>What is in the file before a test changes something.</summary>
    private const string Before = """{ "SchemaVersion": 2, "Theme": "Dark", "MaxItems": 77 }""";

    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>The clock of the tests that wait for minutes.</summary>
    private readonly ManualTimeProvider time = new(TestData.Now);

    /// <summary>Path of the settings file under test.</summary>
    private string FilePath => Path.Combine(temp.Path, "settings.json");

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// The finding: with the file unwritable, "Pause capturing" changed the snapshot (the tray menu showed it ticked) and
    /// then threw before anyone was told, so copies went on being recorded. The change is announced, once, and the rules
    /// made of it pause.
    /// </summary>
    [Fact]
    public void Update_NotWritable_AppliesAndTellsEveryone()
    {
        var store = Load();
        var raised = new List<AppSettings>();
        store.Changed += (_, s) => raised.Add(s);
        using (HoldForReading())
        {
            var returned = store.Update(s => s with { IsCapturePaused = true });

            Assert.True(store.Current.IsCapturePaused);
            Assert.Same(store.Current, Assert.Single(raised));
            Assert.Same(store.Current, returned);
            Assert.True(CaptureRules.FromSettings(raised[0]).IsPaused);
            Assert.True(store.HasUnsavedChanges);
            Assert.NotNull(store.SaveFailure);
        }

        // The user's file is as it was, and no half of a new one lies beside it.
        Assert.Equal(Before, File.ReadAllText(FilePath));
        Assert.Equal(["settings.json"], Directory.GetFiles(temp.Path).Select(Path.GetFileName));
    }

    /// <summary>
    /// Several changes one after the other while nothing can be written: each applies on top of the one before, each says
    /// that it is not saved, after everyone heard of the change itself.
    /// </summary>
    [Fact]
    public void Updates_NotWritable_PileUp_AndSaySoEachTime()
    {
        var store = Load();
        var heard = new List<string>();
        store.Changed += (_, s) => heard.Add($"changed {s.LinesPerCard} {s.IsCapturePaused}");
        store.SaveFailed += (_, _) => heard.Add("not saved");
        using (HoldForReading())
        {
            store.Update(s => s with { LinesPerCard = 9 });
            store.Update(s => s with { IsCapturePaused = true });
        }

        Assert.Equal(["changed 9 False", "not saved", "changed 9 True", "not saved"], heard);
    }

    /// <summary>What was owed is written once the file is free, all of it, and only then; without a debt nothing is written.</summary>
    [Fact]
    public void TrySave_WritesWhatIsOwed_AndOnlyThen()
    {
        var store = Load();
        Assert.True(store.TrySave());
        Assert.Equal(Before, File.ReadAllText(FilePath));

        int changed = 0;
        using (HoldForReading())
        {
            store.Update(s => s with { LinesPerCard = 9 });
            store.Update(s => s with { IsCapturePaused = true });
            store.Changed += (_, _) => changed++;
            Assert.False(store.TrySave());
            Assert.True(store.HasUnsavedChanges);
        }

        Assert.True(store.TrySave());
        Assert.False(store.HasUnsavedChanges);
        Assert.Null(store.SaveFailure);
        Assert.Equal(0, changed);
        AssertSaved(lines: 9, paused: true);

        // Nothing is owed: a file somebody edits now is not written over.
        File.WriteAllText(FilePath, Before);
        Assert.True(store.TrySave());
        Assert.Equal(Before, File.ReadAllText(FilePath));
    }

    /// <summary>The next change saves the ones that could not be saved before.</summary>
    [Fact]
    public void NextUpdate_SavesTheEarlierOnesToo()
    {
        var store = Load();
        using (HoldForReading())
        {
            store.Update(s => s with { LinesPerCard = 9 });
        }

        int failed = 0;
        store.SaveFailed += (_, _) => failed++;
        store.Update(s => s with { IsCapturePaused = true });

        Assert.Equal(0, failed);
        Assert.False(store.HasUnsavedChanges);
        AssertSaved(lines: 9, paused: true);
    }

    /// <summary>A folder where the file belongs, or one that cannot be made: no exception reaches the caller either.</summary>
    [Fact]
    public void Update_WithoutAPlaceToWrite_AppliesToo()
    {
        // The settings' folder is a file: neither the folder nor the settings can be made in it.
        string blocked = Path.Combine(temp.Path, "blocked");
        File.WriteAllText(blocked, "BC-TEST");
        var store = new SettingsStore(Path.Combine(blocked, "settings.json"));

        Assert.Equal(9, store.Update(s => s with { LinesPerCard = 9 }).LinesPerCard);
        Assert.True(store.HasUnsavedChanges);

        File.Delete(blocked);
        Assert.True(store.TrySave());
        Assert.Equal(9, new SettingsStore(store.FilePath).Load().LinesPerCard);
    }

    /// <summary>
    /// The user's settings come back after a start without them, but the change made meanwhile cannot be written: they
    /// apply, everyone hears of them, and the change is owed like any other.
    /// </summary>
    [Fact]
    public void Adopt_NotWritable_AppliesTheUsersSettings_AndOwesTheChange()
    {
        File.WriteAllText(FilePath, Before);
        var store = new SettingsStore(FilePath);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Load();
            store.Update(s => s with { LinesPerCard = 9 });
            Assert.Null(store.SaveFailure);
        }

        var raised = new List<AppSettings>();
        store.Changed += (_, s) => raised.Add(s);
        using (HoldForReading())
        {
            Assert.True(store.TryAdoptUnreadFile());
            Assert.False(store.HasUnreadFile);
            Assert.Equal((77, 9), (Assert.Single(raised).MaxItems, raised[0].LinesPerCard));
            Assert.True(store.HasUnsavedChanges);
        }

        Assert.True(store.TrySave());
        var saved = new SettingsStore(FilePath).Load();
        Assert.Equal((77, 9), (saved.MaxItems, saved.LinesPerCard));
    }

    /// <summary>A change that waits for a file nobody has read is no failed save: only taking that file over may write it.</summary>
    [Fact]
    public void TrySave_NeverReplacesAnUnreadFile()
    {
        File.WriteAllText(FilePath, Before);
        var store = new SettingsStore(FilePath);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Load();
            store.Update(s => s with { LinesPerCard = 9 });
        }

        Assert.True(store.TrySave());
        Assert.True(store.HasUnsavedChanges);
        Assert.Equal(Before, File.ReadAllText(FilePath));
    }

    /// <summary>
    /// The installer's commands are processes that end: a change that is not on the drive then never happened, so they still
    /// say that it was not saved.
    /// </summary>
    [Fact]
    public void InstallerCommands_NotWritable_SaySo()
    {
        File.WriteAllText(FilePath, Before);
        using var output = new StringWriter();
        using (HoldForReading())
        {
            Assert.Equal(UpdateSetupCommand.ExitSaveFailed, UpdateSetupCommand.Run(["--set-update-check", "off"], output, FilePath, () => false, TimeSpan.Zero));
            Assert.Equal(ErrorReportSetupCommand.ExitSaveFailed, ErrorReportSetupCommand.Run(["--set-error-reports", "off"], output, FilePath, () => false, TimeSpan.Zero));
        }

        Assert.Equal(2, output.ToString().Split("could not be saved").Length - 1);
        Assert.Equal(Before, File.ReadAllText(FilePath));
        Assert.Equal(UpdateSetupCommand.ExitOk, UpdateSetupCommand.Run(["--set-update-check", "off"], output, FilePath, () => false, TimeSpan.Zero));
        Assert.False(new SettingsStore(FilePath).Load().CheckForUpdates);
    }

    /// <summary>The retries save the change as soon as the file is free, and then stop; the user hears nothing of it.</summary>
    [Fact]
    public void Retry_SavesOnceTheFileIsFree()
    {
        var store = Load();
        var gaveUp = new List<Exception>();
        using var retry = new SettingsSaveRetry(store, gaveUp.Add, time);
        using (HoldForReading())
        {
            store.Update(s => s with { LinesPerCard = 9 });
            time.Advance(TimeSpan.FromMinutes(4));
            Assert.True(store.HasUnsavedChanges);
        }

        time.Advance(SettingsSaveRetry.Interval);
        Assert.False(store.HasUnsavedChanges);
        AssertSaved(lines: 9, paused: false);

        // The series is over: the file is not written again.
        File.WriteAllText(FilePath, Before);
        time.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(Before, File.ReadAllText(FilePath));
        Assert.Empty(gaveUp);
    }

    /// <summary>
    /// After five minutes the user is told, once, and nothing is tried any more; a change made in the middle does not put
    /// that off. A later change that fails begins a series of its own.
    /// </summary>
    [Fact]
    public void Retry_GivesUpAfterFiveMinutes_OncePerSeries()
    {
        var store = Load();
        var gaveUp = new List<Exception>();
        using var retry = new SettingsSaveRetry(store, gaveUp.Add, time);
        using (HoldForReading())
        {
            store.Update(s => s with { LinesPerCard = 9 });
            time.Advance(TimeSpan.FromMinutes(3));
            store.Update(s => s with { IsCapturePaused = true });
            time.Advance(TimeSpan.FromMinutes(2) - TimeSpan.FromSeconds(1));
            Assert.Empty(gaveUp);

            time.Advance(TimeSpan.FromSeconds(1));
            Assert.Same(store.SaveFailure, Assert.Single(gaveUp));
            time.Advance(TimeSpan.FromHours(1));
            Assert.Single(gaveUp);
        }

        // Free again, but the series is over: the exit's last attempt, or the next change, writes it.
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.True(store.HasUnsavedChanges);
        using (HoldForReading())
        {
            store.Update(s => s with { LinesPerCard = 10 });
            time.Advance(SettingsSaveRetry.Limit);
            Assert.Equal(2, gaveUp.Count);
        }

        Assert.True(store.TrySave());
        AssertSaved(lines: 10, paused: true);
    }

    /// <summary>A change that can be saved ends the series of an earlier one: nothing is owed, so nobody is told.</summary>
    [Fact]
    public void Retry_EndsWithAChangeThatIsSaved()
    {
        var store = Load();
        var gaveUp = new List<Exception>();
        using var retry = new SettingsSaveRetry(store, gaveUp.Add, time);
        using (HoldForReading())
        {
            store.Update(s => s with { LinesPerCard = 9 });
        }

        store.Update(s => s with { IsCapturePaused = true });
        time.Advance(TimeSpan.FromMinutes(10));

        Assert.Empty(gaveUp);
        AssertSaved(lines: 9, paused: true);
    }

    /// <summary>An exit stops the retries: nothing is written behind the last attempt, and nobody is told any more.</summary>
    [Fact]
    public void Retry_StopsAtTheExit()
    {
        var store = Load();
        var gaveUp = new List<Exception>();
        var retry = new SettingsSaveRetry(store, gaveUp.Add, time);
        using (HoldForReading())
        {
            store.Update(s => s with { LinesPerCard = 9 });
            retry.Dispose();
            store.Update(s => s with { LinesPerCard = 10 });
            time.Advance(TimeSpan.FromMinutes(10));
        }

        time.Advance(TimeSpan.FromMinutes(10));
        Assert.Empty(gaveUp);
        Assert.Equal(Before, File.ReadAllText(FilePath));
    }

    /// <summary>The user's settings, loaded.</summary>
    /// <returns>The store.</returns>
    private SettingsStore Load()
    {
        File.WriteAllText(FilePath, Before);
        var store = new SettingsStore(FilePath);
        store.Load();
        return store;
    }

    /// <summary>Opens the file as a backup does: others may read it, and nobody may replace it.</summary>
    /// <returns>The open file; disposing it lets go.</returns>
    private FileStream HoldForReading() => new(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);

    /// <summary>Checks what a new start would read: the changes, on top of what was in the file before.</summary>
    /// <param name="lines">The expected lines per card.</param>
    /// <param name="paused">Whether capturing is paused.</param>
    private void AssertSaved(int lines, bool paused)
    {
        var saved = new SettingsStore(FilePath).Load();
        Assert.Equal((77, AppTheme.Dark, lines, paused), (saved.MaxItems, saved.Theme, saved.LinesPerCard, saved.IsCapturePaused));
    }
}
