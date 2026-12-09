using System.Globalization;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for crash recovery's rules (CLAUDE.md §2.85): which ends are started again, the tokens and event names, the crash
/// report check, the ledger that gives up at the fifth crash within ten minutes, the heartbeat that tells a frozen app from a
/// sleeping PC, the watcher's command line and the app's hand-over argument, the setting, and the give-up words in every
/// language.
/// </summary>
public sealed class CrashWatchTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>
    /// What each exit code means, with a note per row: the stops someone gave (Task Manager, taskkill, Stop-Process, Ctrl+C)
    /// are never started again, and every Windows status from 0x80000000 up is a crash.
    /// </summary>
    public static TheoryData<uint, CrashWatchExit> ExitCodes => new()
    {
        { 0u, CrashWatchExit.Closed },              // an exit that did not tell the watcher (or a start that found the app running)
        { 1u, CrashWatchExit.Ended },               // Task Manager's End task, taskkill /F
        { 0xFFFFFFFFu, CrashWatchExit.Ended },      // Stop-Process, Process.Kill
        { 0xC000013Au, CrashWatchExit.Ended },      // STATUS_CONTROL_C_EXIT
        { 2u, CrashWatchExit.Deliberate },
        { 3u, CrashWatchExit.Deliberate },
        { 0x7FFFFFFFu, CrashWatchExit.Deliberate }, // the largest code below the error bit
        { 0xE0BC0001u, CrashWatchExit.StartFailed },
        { 0xE0BC0002u, CrashWatchExit.Frozen },
        { 0x80000000u, CrashWatchExit.Crashed },    // the smallest code with the error bit
        { 0xC0000005u, CrashWatchExit.Crashed },    // access violation
        { 0xC000027Bu, CrashWatchExit.Crashed },    // WinUI's fail-fast (a stowed exception)
        { 0xE0434352u, CrashWatchExit.Crashed },    // an unhandled .NET exception
        { 0xC00000FDu, CrashWatchExit.Crashed },    // stack overflow
        { 0xC0000409u, CrashWatchExit.Crashed },    // a fail-fast (Environment.FailFast, a broken stack cookie)
        { 0xE0BC0003u, CrashWatchExit.Crashed },    // a code of the same family nobody gave a meaning yet
        { 0xFFFFFFFEu, CrashWatchExit.Crashed },
    };

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>Every exit code reads as what it means (see <see cref="ExitCodes"/>).</summary>
    /// <param name="code">The exit code.</param>
    /// <param name="expected">What it means.</param>
    [Theory]
    [MemberData(nameof(ExitCodes))]
    public void Classify_TellsCrashesFromEndsSomeoneMeant(uint code, CrashWatchExit expected) =>
        Assert.Equal(expected, CrashWatch.Classify(code));

    /// <summary>Only a crash, a freeze and a failed start are started again; every other end was meant by someone.</summary>
    [Fact]
    public void IsRestarted_OnlyCrashesFreezesAndFailedStarts()
    {
        var restarted = Enum.GetValues<CrashWatchExit>().Where(CrashWatch.IsRestarted).ToHashSet();
        Assert.Equal(new HashSet<CrashWatchExit> { CrashWatchExit.Crashed, CrashWatchExit.Frozen, CrashWatchExit.StartFailed }, restarted);
    }

    /// <summary>
    /// The two exit codes of the app's own are distinct, in the customer range (no Windows status means the same), and read
    /// back as what they were given for.
    /// </summary>
    [Fact]
    public void OwnExitCodes_AreTheirOwn()
    {
        Assert.NotEqual(CrashWatch.StartupFailedExitCode, CrashWatch.FrozenExitCode);
        Assert.Equal(0xE0000000u, CrashWatch.StartupFailedExitCode & 0xE0000000u);
        Assert.Equal(0xE0000000u, CrashWatch.FrozenExitCode & 0xE0000000u);
        Assert.Equal(CrashWatchExit.StartFailed, CrashWatch.Classify(CrashWatch.StartupFailedExitCode));
        Assert.Equal(CrashWatchExit.Frozen, CrashWatch.Classify(CrashWatch.FrozenExitCode));
    }

    /// <summary>
    /// A token is 32 random lowercase hexadecimal digits, a new one each time, and names the three events in the session's
    /// namespace; anything else is refused before it can reach an object name.
    /// </summary>
    [Fact]
    public void Tokens_AreRandomHexAndNameTheirEvents()
    {
        var tokens = Enumerable.Range(0, 50).Select(_ => CrashWatch.NewToken()).ToList();
        Assert.All(tokens, token => Assert.True(CrashWatch.IsValidToken(token), token));
        Assert.Equal(tokens.Count, tokens.Distinct(StringComparer.Ordinal).Count());

        string sample = tokens[0];
        Assert.Equal($@"Local\BetterClipboard.CrashWatch.{sample}.Stop", CrashWatch.StopEventName(sample));
        Assert.Equal($@"Local\BetterClipboard.CrashWatch.{sample}.Beat", CrashWatch.BeatEventName(sample));
        Assert.Equal($@"Local\BetterClipboard.CrashWatch.{sample}.Panel", CrashWatch.PanelEventName(sample));

        foreach (var bad in new[] { "", "ABCDEF0123456789abcdef0123456789", "0123456789abcdef0123456789abcde", "0123456789abcdef0123456789abcdef0",
                     @"0123456789abcdef0123456789abcd\x", "0123456789abcdef 123456789abcdef", "g123456789abcdef0123456789abcdef",
                     sample + "\n", sample + "\r\n" })
        {
            Assert.False(CrashWatch.IsValidToken(bad), bad);
            Assert.Throws<ArgumentException>(() => CrashWatch.StopEventName(bad));
            Assert.Throws<ArgumentException>(() => CrashWatch.BeatEventName(bad));
            Assert.Throws<ArgumentException>(() => CrashWatch.PanelEventName(bad));
        }

        Assert.False(CrashWatch.IsValidToken(null));
    }

    /// <summary>
    /// The panel comes back only where it was, and only at the first crash or freeze within the span: never when it was put
    /// away, never at a later crash within the span (a panel that crashes the app cannot loop), never for a count that is
    /// not a crash at all.
    /// </summary>
    /// <param name="panelOnScreen">Whether the panel event was set at the end.</param>
    /// <param name="crashesInWindow">The crashes within the span, this one included.</param>
    /// <param name="expected">Whether the restart shows the panel.</param>
    [Theory]
    [InlineData(true, 1, true)]
    [InlineData(true, 2, false)]
    [InlineData(true, 4, false)]
    [InlineData(true, 5, false)]
    [InlineData(true, 0, false)]
    [InlineData(true, -1, false)]
    [InlineData(false, 1, false)]
    [InlineData(false, 2, false)]
    [InlineData(false, 0, false)]
    public void RestoresPanel_OnlyWhereItWas_AtTheFirstCrash(bool panelOnScreen, int crashesInWindow, bool expected) =>
        Assert.Equal(expected, CrashWatch.RestoresPanel(panelOnScreen, crashesInWindow));

    /// <summary>
    /// The ledger's count after a crash is what the panel's rule reads: the first crash, and the first after the span slid
    /// past the earlier ones, show the panel again; the second within the span does not.
    /// </summary>
    [Fact]
    public void RestoresPanel_ReadsTheLedgersCount()
    {
        var ledger = new CrashLedger();
        Assert.True(ledger.Record(TimeSpan.FromMinutes(0)));
        Assert.True(CrashWatch.RestoresPanel(panelOnScreen: true, ledger.Count));
        Assert.True(ledger.Record(TimeSpan.FromMinutes(1)));
        Assert.False(CrashWatch.RestoresPanel(panelOnScreen: true, ledger.Count));
        Assert.True(ledger.Record(TimeSpan.FromMinutes(12)));
        Assert.True(CrashWatch.RestoresPanel(panelOnScreen: true, ledger.Count));
    }

    /// <summary>
    /// The switch the watcher puts on a restart's command line, which the app reads: its word, and a word of its own next to
    /// the hand-over's.
    /// </summary>
    [Fact]
    public void RestorePanelSwitch_IsItsOwnWord()
    {
        Assert.Equal("--restore-panel", CrashWatch.RestorePanelSwitch);
        Assert.NotEqual(CrashWatch.TokenSwitch, CrashWatch.RestorePanelSwitch);
    }

    /// <summary>
    /// A Windows Error Reporting command line names the process it reports on with <c>-p</c>: only that process's id counts,
    /// written as Windows writes it, and nothing is read from a line that names no process.
    /// </summary>
    [Fact]
    public void NamesProcess_FindsOnlyItsOwnId()
    {
        const string werFault = @"C:\WINDOWS\system32\WerFault.exe -u -p 1234 -s 528";
        Assert.True(CrashWatch.NamesProcess(werFault, 1234));
        Assert.False(CrashWatch.NamesProcess(werFault, 123));
        Assert.False(CrashWatch.NamesProcess(werFault, 12345));
        Assert.False(CrashWatch.NamesProcess(werFault, 528)); // the -s value is not a process
        Assert.True(CrashWatch.NamesProcess(@"C:\WINDOWS\system32\WerFault.exe /p 77 /s 1", 77));
        Assert.True(CrashWatch.NamesProcess("WerFault.exe -u\t-p\t4242 -ip 1", 4242));
        Assert.True(CrashWatch.NamesProcess("WerFault.exe -P 9", 9));
        Assert.False(CrashWatch.NamesProcess("WerFault.exe -u -p", 1234));
        Assert.False(CrashWatch.NamesProcess("WerFault.exe -p -1234", -1234));
        Assert.False(CrashWatch.NamesProcess("WerFault.exe -pid 1234", 1234));
        Assert.False(CrashWatch.NamesProcess("WerFault.exe -p +1234", 1234));
        Assert.False(CrashWatch.NamesProcess(string.Empty, 1234));
        Assert.False(CrashWatch.NamesProcess(null, 1234));
    }

    /// <summary>The log's words say what happened and give the exit code in hexadecimal, as Windows' tools write it.</summary>
    [Fact]
    public void Describe_SaysWhatHappenedWithTheCode()
    {
        Assert.Equal("crashed (exit code 0xC0000005)", CrashWatch.Describe(CrashWatchExit.Crashed, 0xC0000005));
        Assert.Equal("stopped responding and was ended (exit code 0xE0BC0002)", CrashWatch.Describe(CrashWatchExit.Frozen, CrashWatch.FrozenExitCode));
        Assert.Equal("could not start (exit code 0xE0BC0001)", CrashWatch.Describe(CrashWatchExit.StartFailed, CrashWatch.StartupFailedExitCode));
        Assert.Equal("ended on its own (exit code 0x00000000)", CrashWatch.Describe(CrashWatchExit.Closed, 0));
        Assert.Equal("ended on its own (exit code 0x00000002)", CrashWatch.Describe(CrashWatchExit.Deliberate, 2));
        Assert.Equal("was ended from outside (exit code 0x00000001: Task Manager, taskkill or a script)", CrashWatch.Describe(CrashWatchExit.Ended, 1));
    }

    /// <summary>The owner's numbers: crashes 1 to 4 within ten minutes are started again, the fifth is not.</summary>
    [Fact]
    public void Ledger_StartsAgainUntilTheFifthCrashWithinTenMinutes()
    {
        var ledger = new CrashLedger();
        for (int minute = 0; minute < 4; minute++)
        {
            Assert.True(ledger.Record(TimeSpan.FromMinutes(minute)), $"crash {minute + 1}");
            Assert.Equal(minute + 1, ledger.Count);
        }

        Assert.False(ledger.Record(TimeSpan.FromMinutes(9.99)));
        Assert.Equal(5, ledger.Count);
        Assert.Equal(5, CrashWatch.CrashesToGiveUp);
        Assert.Equal(TimeSpan.FromMinutes(10), CrashWatch.CrashWindow);
    }

    /// <summary>
    /// The span slides: a crash exactly ten minutes old no longer counts ("within" ten minutes), so crashes every three minutes
    /// are started again for ever, while crashes every two minutes reach five within ten.
    /// </summary>
    [Fact]
    public void Ledger_Slides_AndACrashTenMinutesOldNoLongerCounts()
    {
        var ledger = new CrashLedger();
        foreach (int minute in new[] { 0, 1, 2, 3 })
        {
            Assert.True(ledger.Record(TimeSpan.FromMinutes(minute)));
        }

        // The crash at 0 is exactly ten minutes old: it drops, and this one is the fourth within the span.
        Assert.True(ledger.Record(TimeSpan.FromMinutes(10)));
        Assert.Equal(4, ledger.Count);
        Assert.False(ledger.Record(TimeSpan.FromMinutes(10) + TimeSpan.FromMilliseconds(1)));

        var everyThree = new CrashLedger();
        for (int crash = 0; crash < 100; crash++)
        {
            Assert.True(everyThree.Record(TimeSpan.FromMinutes(3 * crash)), $"crash {crash + 1} three minutes apart");
        }

        var everyTwo = new CrashLedger();
        for (int crash = 0; crash < 4; crash++)
        {
            Assert.True(everyTwo.Record(TimeSpan.FromMinutes(2 * crash)));
        }

        Assert.False(everyTwo.Record(TimeSpan.FromMinutes(8)));
    }

    /// <summary>Other numbers work the same way (a limit of 1 gives up at the first crash), and nonsense is refused.</summary>
    [Fact]
    public void Ledger_OtherNumbers_AndRefusals()
    {
        Assert.False(new CrashLedger(1, TimeSpan.FromSeconds(1)).Record(TimeSpan.Zero));

        var two = new CrashLedger(2, TimeSpan.FromSeconds(5));
        Assert.True(two.Record(TimeSpan.FromSeconds(1)));
        Assert.False(two.Record(TimeSpan.FromSeconds(5.9)));
        Assert.True(two.Record(TimeSpan.FromSeconds(20)));

        Assert.Throws<ArgumentOutOfRangeException>(() => new CrashLedger(0, TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CrashLedger(-1, TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CrashLedger(5, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CrashLedger(5, TimeSpan.FromSeconds(-1)));
    }

    /// <summary>Before the first beat nothing is frozen, however long the start takes.</summary>
    [Fact]
    public void Heartbeat_UnarmedIsNeverFrozen()
    {
        var monitor = new HeartbeatMonitor();
        Assert.False(monitor.IsArmed);
        Assert.False(LookEverySecond(monitor, 0, 600));
    }

    /// <summary>
    /// Armed by a beat, the app counts as frozen once a whole minute passed without another (59 s is not yet), and a beat
    /// gives it a new minute.
    /// </summary>
    [Fact]
    public void Heartbeat_FrozenAfterAMinuteWithoutABeat()
    {
        var monitor = new HeartbeatMonitor();
        monitor.Beat(TimeSpan.Zero);
        Assert.True(monitor.IsArmed);
        Assert.False(LookEverySecond(monitor, 1, 59));
        Assert.True(monitor.IsFrozen(TimeSpan.FromSeconds(60)));
        Assert.Equal(TimeSpan.FromSeconds(60), monitor.SinceLastBeat(TimeSpan.FromSeconds(60)));

        monitor.Beat(TimeSpan.FromSeconds(61));
        Assert.False(LookEverySecond(monitor, 62, 120));
        Assert.True(monitor.IsFrozen(TimeSpan.FromSeconds(121)));
    }

    /// <summary>
    /// A look more than <see cref="CrashWatch.LoopGap"/> after the previous one means the watcher itself did not run (the PC
    /// stalled or slept, the app with it): the app gets a new minute. A gap of exactly 15 s is still the watcher's own.
    /// </summary>
    [Fact]
    public void Heartbeat_ALoopGapGivesANewMinute()
    {
        var monitor = new HeartbeatMonitor();
        monitor.Beat(TimeSpan.Zero);
        Assert.False(LookEverySecond(monitor, 1, 40));
        Assert.False(monitor.IsFrozen(TimeSpan.FromSeconds(56))); // 16 s since the last look: a new minute from 56
        Assert.False(LookEverySecond(monitor, 57, 115));
        Assert.True(monitor.IsFrozen(TimeSpan.FromSeconds(116)));

        var exact = new HeartbeatMonitor();
        exact.Beat(TimeSpan.Zero);
        Assert.False(LookEverySecond(exact, 1, 40));
        Assert.False(exact.IsFrozen(TimeSpan.FromSeconds(55))); // 15 s since the last look: no new minute
        Assert.False(LookEverySecond(exact, 56, 59));
        Assert.True(exact.IsFrozen(TimeSpan.FromSeconds(60)));
    }

    /// <summary>A wake from sleep gives the app a new minute; a reset disarms the monitor until the next process's first beat.</summary>
    [Fact]
    public void Heartbeat_ResumedAndReset()
    {
        var monitor = new HeartbeatMonitor();
        monitor.Beat(TimeSpan.Zero);
        Assert.False(LookEverySecond(monitor, 1, 50));
        monitor.Resumed(TimeSpan.FromSeconds(50));
        Assert.False(LookEverySecond(monitor, 51, 109));
        Assert.True(monitor.IsFrozen(TimeSpan.FromSeconds(110)));

        monitor.Reset();
        Assert.False(monitor.IsArmed);
        Assert.False(LookEverySecond(monitor, 111, 400));
        monitor.Beat(TimeSpan.FromSeconds(401));
        Assert.True(monitor.IsArmed);
        Assert.False(LookEverySecond(monitor, 402, 460));
        Assert.True(monitor.IsFrozen(TimeSpan.FromSeconds(461)));

        Assert.Throws<ArgumentOutOfRangeException>(() => new HeartbeatMonitor(TimeSpan.Zero, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HeartbeatMonitor(TimeSpan.FromSeconds(1), TimeSpan.Zero));
    }

    /// <summary>
    /// The watcher's command line reads back as it was written, with and without UI access, also with paths and names that
    /// hold blanks, and with a switch a later version adds.
    /// </summary>
    [Fact]
    public void Arguments_RoundTrip()
    {
        var token = CrashWatch.NewToken();
        var full = new CrashWatchArguments(1234, 638_700_000_000_000_000, token, @"C:\Users\A B\AppData\Local\BetterClipboard\logs", "BetterClipboard", "zh-Hans", UiAccess: true);
        Assert.Equal(full, CrashWatchArguments.TryParse(full.ToArguments()));
        Assert.Contains("--ui-access", full.ToArguments());

        var plain = full with { UiAccess = false, Language = "en", InstanceName = "BetterClipboard.dir-0123456789ab" };
        Assert.Equal(plain, CrashWatchArguments.TryParse(plain.ToArguments()));
        Assert.DoesNotContain("--ui-access", plain.ToArguments());

        var later = plain.ToArguments().Concat(["--future-flag", "--future-value", "x"]).ToList();
        later.Insert(1, "--another-flag");
        Assert.Equal(plain, CrashWatchArguments.TryParse(later));

        Assert.True(CrashWatchArguments.Matches(plain.ToArguments()));
        Assert.Equal(CrashWatchArguments.Switch, plain.ToArguments()[0]);
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"1234:{638_700_000_000_000_000L}"), plain.ToArguments()[2]);
    }

    /// <summary>A command line that is not a complete, valid watcher's gives nothing: the watcher then ends at once.</summary>
    [Fact]
    public void Arguments_RefuseIncompleteOrInvalid()
    {
        var good = new CrashWatchArguments(42, 7, CrashWatch.NewToken(), @"D:\logs", "BetterClipboard", "he", UiAccess: false).ToArguments().ToList();
        Assert.NotNull(CrashWatchArguments.TryParse(good));

        Assert.Null(CrashWatchArguments.TryParse([]));
        Assert.Null(CrashWatchArguments.TryParse(["--background", .. good]));
        Assert.Null(CrashWatchArguments.TryParse([CrashWatchArguments.Switch]));
        Assert.False(CrashWatchArguments.Matches(["--background", CrashWatchArguments.Switch]));

        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--app", "42")));
        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--app", "0:7")));
        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--app", "42:0")));
        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--app", "-42:7")));
        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--token", "not a token")));
        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--logs", @"logs\relative")));
        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--logs", "  ")));
        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--instance", @"Global\BetterClipboard")));
        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--instance", new string('x', 201))));
        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--language", "x")));
        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--language", "en; rm")));
        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--language", "en\n")));
        Assert.Null(CrashWatchArguments.TryParse(Replace(good, "--token", good[good.IndexOf("--token") + 1] + "\n")));

        foreach (var name in new[] { "--app", "--token", "--logs", "--instance", "--language" })
        {
            int at = good.IndexOf(name);
            var without = good.Where((_, i) => i != at && i != at + 1).ToList();
            Assert.Null(CrashWatchArguments.TryParse(without));
        }
    }

    /// <summary>
    /// The app's hand-over argument (<c>token:watcherPid:watcherStartTicks</c>) reads back as written, and anything else
    /// gives nothing, so the app starts a watcher of its own.
    /// </summary>
    [Fact]
    public void HandOver_RoundTripsAndRefusesTheRest()
    {
        var token = CrashWatch.NewToken();
        var handOver = new CrashWatchHandOver(token, 9876, 638_700_000_000_000_001);
        Assert.Equal($"{token}:9876:638700000000000001", handOver.ToArgument());
        Assert.Equal(handOver, CrashWatchHandOver.TryParse(handOver.ToArgument()));

        foreach (var bad in new[] { null, "", token, $"{token}:9876", $"{token}:9876:1:2", $"{token}:0:5", $"{token}:9876:0", $"{token}:-1:5",
                     $"{token}: 9876:5", $"{token.ToUpperInvariant()}:9876:5", $"x{token}:9876:5", ":9876:5" })
        {
            Assert.Null(CrashWatchHandOver.TryParse(bad));
        }
    }

    /// <summary>
    /// Crash recovery is on for a new install and for a settings file from before it existed; turned off, it stays off
    /// through a reload under its own name.
    /// </summary>
    [Fact]
    public void Setting_OnByDefaultAndRoundTrips()
    {
        Assert.True(new AppSettings().RestartAfterCrash);

        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"Theme\": \"Dark\" }");
        Assert.True(new SettingsStore(path).Load().RestartAfterCrash);

        var store = new SettingsStore(path);
        store.Load();
        store.Update(s => s with { RestartAfterCrash = false });
        Assert.False(new SettingsStore(path).Load().RestartAfterCrash);
        Assert.Contains("\"RestartAfterCrash\": false", File.ReadAllText(path), StringComparison.Ordinal);

        store.Update(s => s with { RestartAfterCrash = true });
        Assert.True(new SettingsStore(path).Load().RestartAfterCrash);
    }

    /// <summary>
    /// The give-up words name the numbers the ledger uses (they are written out in every catalog, so a change of the numbers
    /// must change the words), and in every language they fit a toast's two lines of title and four of text, a tooltip's
    /// 127 characters, and a menu.
    /// </summary>
    [Fact]
    public void GiveUpWords_NameTheNumbers_AndFitInEveryLanguage()
    {
        var previous = UiText.Language;
        try
        {
            UiText.Language = "en";
            string crashes = CrashWatch.CrashesToGiveUp.ToString(CultureInfo.InvariantCulture);
            string minutes = CrashWatch.CrashWindow.TotalMinutes.ToString(CultureInfo.InvariantCulture);
            Assert.Contains($"{crashes} times within {minutes} minutes", CrashRecoveryText.GiveUpText, StringComparison.Ordinal);
            Assert.Contains($"{crashes} times within {minutes} minutes", CrashRecoveryText.IconTooltip, StringComparison.Ordinal);

            foreach (var language in UiText.AllShipped)
            {
                UiText.Language = language.Tag;
                var title = CrashRecoveryText.GiveUpTitle;
                var text = CrashRecoveryText.GiveUpText;
                var tooltip = CrashRecoveryText.IconTooltip;
                Assert.True(title.Length <= HistoryLimitsText.MaxNotificationTitle, $"{language.Tag} title: {title.Length} characters");
                Assert.True(ToastLines(title, 35) <= 2, $"{language.Tag} title: {ToastLines(title, 35)} lines");
                Assert.True(text.Length <= HistoryLimitsText.MaxNotificationText, $"{language.Tag} text: {text.Length} characters");
                Assert.True(ToastLines(text, 38) <= 4, $"{language.Tag} text: {ToastLines(text, 38)} lines");
                Assert.True(tooltip.Length <= CrashRecoveryText.MaxTooltip, $"{language.Tag} tooltip: {tooltip.Length} characters");
                Assert.False(string.IsNullOrWhiteSpace(CrashRecoveryText.StartItem));
                Assert.False(string.IsNullOrWhiteSpace(CrashRecoveryText.RemoveIconItem));

                // The numbers are in every language's words too (as digits: every catalog writes them so).
                Assert.Contains(crashes, text, StringComparison.Ordinal);
                Assert.Contains(minutes, text, StringComparison.Ordinal);
                Assert.Contains(crashes, tooltip, StringComparison.Ordinal);
                Assert.Contains(minutes, tooltip, StringComparison.Ordinal);
            }
        }
        finally
        {
            UiText.Language = previous;
        }
    }

    /// <summary>Looks at the monitor once a second from <paramref name="from"/> to <paramref name="to"/>, as the watcher's loop does.</summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="from">The first second.</param>
    /// <param name="to">The last second (included).</param>
    /// <returns>Whether any look found the app frozen.</returns>
    private static bool LookEverySecond(HeartbeatMonitor monitor, int from, int to)
    {
        bool frozen = false;
        for (int second = from; second <= to; second++)
        {
            frozen |= monitor.IsFrozen(TimeSpan.FromSeconds(second));
        }

        return frozen;
    }

    /// <summary>A copy of a command line with one switch's value replaced.</summary>
    /// <param name="args">The command line.</param>
    /// <param name="name">The switch.</param>
    /// <param name="value">Its new value.</param>
    /// <returns>The copy.</returns>
    private static List<string> Replace(IReadOnlyList<string> args, string name, string value)
    {
        var copy = args.ToList();
        copy[copy.IndexOf(name) + 1] = value;
        return copy;
    }

    /// <summary>
    /// How many lines a toast wraps a text into, greedily by words, at a width in characters: Chinese, Japanese and Korean
    /// characters (and full-width signs) count two and may break anywhere, the way a toast breaks them (the rule of
    /// <c>HistoryLimitsTextTests</c>).
    /// </summary>
    /// <param name="text">The text (direction marks and other format characters take no room).</param>
    /// <param name="width">The line's width in narrow characters.</param>
    /// <returns>The number of lines.</returns>
    private static int ToastLines(string text, int width)
    {
        static int Width(char c) => char.GetUnicodeCategory(c) == UnicodeCategory.Format ? 0
            : c is (>= '\u1100' and <= '\u115F') or (>= '\u2E80' and <= '\uA4CF') or (>= '\uAC00' and <= '\uD7A3')
                or (>= '\uF900' and <= '\uFAFF') or (>= '\uFE30' and <= '\uFE4F') or (>= '\uFF00' and <= '\uFF60') ? 2 : 1;

        // A wide character is a word of its own: the toast breaks between any two of them.
        var words = new List<string>();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var run = new System.Text.StringBuilder();
            foreach (char c in word)
            {
                if (Width(c) == 2)
                {
                    if (run.Length > 0)
                    {
                        words.Add(run.ToString());
                        run.Clear();
                    }

                    words.Add(c.ToString());
                }
                else
                {
                    run.Append(c);
                }
            }

            if (run.Length > 0)
            {
                words.Add(run.ToString());
            }
        }

        int lines = 0, used = 0;
        foreach (var word in words)
        {
            int size = word.Sum(Width);
            int needed = used == 0 ? size : used + 1 + size;
            if (used > 0 && needed > width)
            {
                lines++;
                used = size;
            }
            else
            {
                used = needed;
            }
        }

        return used > 0 ? lines + 1 : lines;
    }
}
