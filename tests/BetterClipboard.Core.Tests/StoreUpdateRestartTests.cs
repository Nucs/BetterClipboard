using BetterClipboard.Core.Updates;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The Microsoft Store edition's switch into a Store update that Windows deferred while it ran (CLAUDE.md §2.47, §2.82):
/// when it happens (<see cref="StoreUpdateRules"/>), how a switch that does not take is held off
/// (<see cref="StoreUpdateBackOff"/>), the arguments the new version starts with and how the helper's log is read
/// (<see cref="StoreUpdateRestart"/>), and the marker file Explorer's start reads them from (<see cref="StoreUpdateMarker"/>).
/// </summary>
public sealed class StoreUpdateRestartTests
{
    /// <summary>A package full name of the Store edition, as Windows writes it.</summary>
    private const string Old = "Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4";

    /// <summary>The next version's full name.</summary>
    private const string New = "Nucs.BetterClipboard_1.2.17.0_x64__mgez7y7xa0my4";

    /// <summary>A moment that allows the switch: an update waits, nothing shows, the user away for minutes.</summary>
    private static readonly StoreUpdateState Quiet = new()
    {
        UpdatePending = true,
        SinceInput = TimeSpan.FromMinutes(5),
    };

    /// <summary>A fixed "now" for the back-off and the marker.</summary>
    private static readonly DateTime Now = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>All quiet: switch now, with no reason to wait and none to call it off.</summary>
    [Fact]
    public void Quiet_SwitchesNow()
    {
        Assert.Equal(StoreUpdateDecision.Now, StoreUpdateRules.Decide(Quiet));
        Assert.Null(StoreUpdateRules.WaitingFor(Quiet));
        Assert.Null(StoreUpdateRules.CallOffReason(Quiet));
    }

    /// <summary>No switch is wanted while no update waits, or while the app exits.</summary>
    [Fact]
    public void NotWanted_WithoutAnUpdate_OrWhileExiting()
    {
        Assert.Equal(StoreUpdateDecision.NotNeeded, StoreUpdateRules.Decide(Quiet with { UpdatePending = false }));
        Assert.Equal(StoreUpdateDecision.NotNeeded, StoreUpdateRules.Decide(Quiet with { Exiting = true }));
        Assert.Equal(StoreUpdateRules.NotNeededReason, StoreUpdateRules.WaitingFor(Quiet with { UpdatePending = false }));
        Assert.Equal(StoreUpdateRules.NotNeededReason, StoreUpdateRules.WaitingFor(Quiet with { Exiting = true }));
    }

    /// <summary>Each thing that holds the switch back makes it wait, and is named in the log's words.</summary>
    /// <param name="change">Which fact is not quiet.</param>
    /// <param name="reason">The reason expected.</param>
    [Theory]
    [MemberData(nameof(Blockers))]
    public void Waits_ForEachBlocker(string change, string reason)
    {
        var state = Apply(Quiet, change);
        Assert.Equal(StoreUpdateDecision.Wait, StoreUpdateRules.Decide(state));
        Assert.Equal(reason, StoreUpdateRules.WaitingFor(state));
    }

    /// <summary>The blockers and the reason each one is logged with.</summary>
    public static TheoryData<string, string> Blockers => new()
    {
        { "language", "the new version would ask for a language" },
        { "error-report question", "the new version would ask about error reports" },
        { "step aside", "the new version would step aside (another BetterClipboard is installed)" },
        { "setup", "the setup window is open" },
        { "settings", "Settings is open" },
        { "picker", "the language picker is open" },
        { "error-report window", "the error report window is open" },
        { "what's new", "the What's new window is open" },
        { "panel", "the panel is open" },
        { "unsaved setting", "a changed setting could not be saved yet" },
        { "bclip", "a command-line request is being served" },
        { "silent restart", "the silent restart after Settings is under way" },
        { "busy", "Windows reports the user busy (a full-screen app or a presentation)" },
        { "key held", "a key or mouse button is held down" },
        { "input", "keyboard or mouse was used in the last minute" },
    };

    /// <summary>The quiet minute's edge: exactly a minute without input is enough, a millisecond less is not.</summary>
    [Fact]
    public void QuietMinute_IsInclusive()
    {
        Assert.Equal(StoreUpdateDecision.Now, StoreUpdateRules.Decide(Quiet with { SinceInput = StoreUpdateRules.QuietInput }));
        Assert.Equal(StoreUpdateDecision.Wait, StoreUpdateRules.Decide(Quiet with { SinceInput = StoreUpdateRules.QuietInput - TimeSpan.FromMilliseconds(1) }));
        Assert.Equal(TimeSpan.FromMinutes(1), StoreUpdateRules.QuietInput);
    }

    /// <summary>
    /// The most lasting reason is the one named when several hold: a new version that would step aside outranks an open
    /// panel, which outranks a key press, so the log names what really holds the switch back.
    /// </summary>
    [Fact]
    public void SeveralBlockers_NameTheMostLasting()
    {
        var state = Quiet with { PanelOpen = true, SinceInput = TimeSpan.Zero, KeysOrButtonsHeld = true };
        Assert.Equal("the panel is open", StoreUpdateRules.WaitingFor(state));
        Assert.Equal("the new version would step aside (another BetterClipboard is installed)",
            StoreUpdateRules.WaitingFor(state with { WouldStepAside = true }));
    }

    /// <summary>
    /// Until the helper goes, everything that would make a switch wait also calls one off, worded as what happened
    /// meanwhile; and an update that no longer waits calls it off too.
    /// </summary>
    [Fact]
    public void CallOff_ForEverythingThatHappenedMeanwhile()
    {
        Assert.Equal("the app is exiting", StoreUpdateRules.CallOffReason(Quiet with { Exiting = true }));
        Assert.Equal("no update waits any more", StoreUpdateRules.CallOffReason(Quiet with { UpdatePending = false }));
        Assert.Equal("the new version would ask for a language", StoreUpdateRules.CallOffReason(Quiet with { LanguageWouldBeAsked = true }));
        Assert.Equal("the new version would ask about error reports", StoreUpdateRules.CallOffReason(Quiet with { ErrorReportQuestionWouldBeAsked = true }));
        Assert.Equal("the new version would step aside (another BetterClipboard is installed)", StoreUpdateRules.CallOffReason(Quiet with { WouldStepAside = true }));
        Assert.Equal("the setup window opened", StoreUpdateRules.CallOffReason(Quiet with { SetupOpen = true }));
        Assert.Equal("Settings opened", StoreUpdateRules.CallOffReason(Quiet with { SettingsOpen = true }));
        Assert.Equal("the language picker opened", StoreUpdateRules.CallOffReason(Quiet with { LanguagePickerOpen = true }));
        Assert.Equal("the error report window opened", StoreUpdateRules.CallOffReason(Quiet with { ErrorReportWindowOpen = true }));
        Assert.Equal("the What's new window opened", StoreUpdateRules.CallOffReason(Quiet with { WhatsNewOpen = true }));
        Assert.Equal("the panel opened", StoreUpdateRules.CallOffReason(Quiet with { PanelOpen = true }));
        Assert.Equal("a changed setting could not be saved", StoreUpdateRules.CallOffReason(Quiet with { SettingsUnsaved = true }));
        Assert.Equal("a command-line request came in", StoreUpdateRules.CallOffReason(Quiet with { CommandLineRequests = 1 }));
        Assert.Equal("the silent restart after Settings began", StoreUpdateRules.CallOffReason(Quiet with { SilentRestartUnderWay = true }));
        Assert.Equal("Windows reports the user busy (a full-screen app or a presentation)", StoreUpdateRules.CallOffReason(Quiet with { UserBusy = true }));
        Assert.Equal("a key or mouse button is held down", StoreUpdateRules.CallOffReason(Quiet with { KeysOrButtonsHeld = true }));
        Assert.Equal("keyboard or mouse was used meanwhile", StoreUpdateRules.CallOffReason(Quiet with { SinceInput = TimeSpan.FromSeconds(3) }));
    }

    /// <summary>
    /// The decision and the call-off agree everywhere: over every combination of the boolean facts and three input
    /// pauses, a moment that would switch now is never called off, and one that would wait always is.
    /// </summary>
    [Fact]
    public void Decision_AndCallOff_Agree()
    {
        var pauses = new[] { TimeSpan.Zero, StoreUpdateRules.QuietInput - TimeSpan.FromMilliseconds(1), StoreUpdateRules.QuietInput };
        for (int bits = 0; bits < 1 << 14; bits++)
        {
            foreach (var pause in pauses)
            {
                var state = new StoreUpdateState
                {
                    UpdatePending = (bits & 1) != 0,
                    Exiting = (bits & 2) != 0,
                    LanguageWouldBeAsked = (bits & 4) != 0,
                    WouldStepAside = (bits & 8) != 0,
                    SetupOpen = (bits & 16) != 0,
                    SettingsOpen = (bits & 32) != 0,
                    LanguagePickerOpen = (bits & 64) != 0,
                    PanelOpen = (bits & 128) != 0,
                    CommandLineRequests = (bits & 256) != 0 ? 1 : 0,
                    SilentRestartUnderWay = (bits & 512) != 0,
                    UserBusy = (bits & 1024) != 0,
                    ErrorReportQuestionWouldBeAsked = (bits & 2048) != 0,
                    ErrorReportWindowOpen = (bits & 4096) != 0,
                    SettingsUnsaved = (bits & 8192) != 0,
                    SinceInput = pause,
                };
                foreach (bool held in new[] { false, true })
                {
                    var moment = state with { KeysOrButtonsHeld = held };
                    bool now = StoreUpdateRules.Decide(moment) == StoreUpdateDecision.Now;
                    Assert.Equal(now, StoreUpdateRules.CallOffReason(moment) is null);
                }
            }
        }
    }

    /// <summary>A null state is refused by every rule.</summary>
    [Fact]
    public void NullState_IsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => StoreUpdateRules.Decide(null!));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateRules.WaitingFor(null!));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateRules.CallOffReason(null!));
    }

    /// <summary>Only Windows 11 24H2 (build 26100) and later defers updates while the app runs.</summary>
    [Fact]
    public void Supported_FromBuild26100()
    {
        Assert.False(StoreUpdateRules.Supported(19045));
        Assert.False(StoreUpdateRules.Supported(22631));
        Assert.False(StoreUpdateRules.Supported(26099));
        Assert.True(StoreUpdateRules.Supported(26100));
        Assert.True(StoreUpdateRules.Supported(26200));
        Assert.True(StoreUpdateRules.Supported(26300));
    }

    /// <summary>A back-off record survives its state line, and the line has the documented shape.</summary>
    [Fact]
    public void BackOff_RoundTrips()
    {
        var record = new StoreUpdateBackOff(3, Old, Now.AddHours(24));
        string line = record.Format();
        Assert.Equal($"v1|3|{Old}|{Now.AddHours(24).Ticks}", line);
        Assert.Equal(record, StoreUpdateBackOff.Parse(line));
        Assert.Equal(DateTimeKind.Utc, StoreUpdateBackOff.Parse(line)!.UntilUtc.Kind);
    }

    /// <summary>Anything that is not a whole, valid record reads as none, including the empty line that clears it.</summary>
    /// <param name="line">The stored line.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("v2|1|Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4|1")]
    [InlineData("v1|0|Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4|1")]
    [InlineData("v1|1001|Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4|1")]
    [InlineData("v1|-1|Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4|1")]
    [InlineData("v1|1|not a name|1")]
    [InlineData("v1|1|Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4|-5")]
    [InlineData("v1|1|Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4|99999999999999999999")]
    [InlineData("v1|1|Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4|3155378976000000001")]
    [InlineData("v1|1|Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4")]
    [InlineData("v1|1|Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4|1|extra")]
    public void BackOff_ParseRefusesWhatIsNotARecord(string? line) => Assert.Null(StoreUpdateBackOff.Parse(line));

    /// <summary>
    /// A record holds the same version off until its end, ignoring letter case; another version, a past end, and an end
    /// further ahead than a day (a clock set back) do not hold.
    /// </summary>
    [Fact]
    public void BackOff_HoldsTheSameVersionUntilItsEnd()
    {
        var record = new StoreUpdateBackOff(1, Old, Now.AddHours(6));
        Assert.True(record.Holds(Old, Now));
        Assert.True(record.Holds(Old.ToUpperInvariant(), Now));
        Assert.True(record.Holds(Old, Now.AddHours(6) - TimeSpan.FromTicks(1)));
        Assert.False(record.Holds(Old, Now.AddHours(6)));
        Assert.False(record.Holds(New, Now));
        Assert.True(new StoreUpdateBackOff(2, Old, Now + StoreUpdateBackOff.LaterBackOff).Holds(Old, Now));
        Assert.False(new StoreUpdateBackOff(2, Old, Now + StoreUpdateBackOff.LaterBackOff + TimeSpan.FromTicks(1)).Holds(Old, Now));
        Assert.Throws<ArgumentNullException>(() => record.Holds(null!, Now));
    }

    /// <summary>
    /// The first failed switch waits six hours, every later one a day; attempts are clamped to the documented range, and
    /// a text that is no package full name is refused.
    /// </summary>
    [Fact]
    public void BackOff_AfterAFailure_GrowsFromSixHoursToADay()
    {
        Assert.Equal(new StoreUpdateBackOff(1, Old, Now.AddHours(6)), StoreUpdateBackOff.After(1, Old, Now));
        Assert.Equal(new StoreUpdateBackOff(2, Old, Now.AddHours(24)), StoreUpdateBackOff.After(2, Old, Now));
        Assert.Equal(new StoreUpdateBackOff(9, Old, Now.AddHours(24)), StoreUpdateBackOff.After(9, Old, Now));
        Assert.Equal(new StoreUpdateBackOff(1, Old, Now.AddHours(6)), StoreUpdateBackOff.After(0, Old, Now));
        Assert.Equal(new StoreUpdateBackOff(1, Old, Now.AddHours(6)), StoreUpdateBackOff.After(int.MinValue, Old, Now));
        Assert.Equal(StoreUpdateRestart.MaxAttempt, StoreUpdateBackOff.After(int.MaxValue, Old, Now).Attempt);
        Assert.Throws<ArgumentException>(() => StoreUpdateBackOff.After(1, "not a name", Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => StoreUpdateBackOff.After(1, Old, DateTime.MaxValue));
    }

    /// <summary>The next attempt counts on from a record about the same version, and starts over for another one.</summary>
    [Fact]
    public void BackOff_NextAttemptCountsOnForTheSameVersion()
    {
        Assert.Equal(1, StoreUpdateBackOff.NextAttempt(null, Old));
        Assert.Equal(3, StoreUpdateBackOff.NextAttempt(new StoreUpdateBackOff(2, Old, Now), Old));
        Assert.Equal(3, StoreUpdateBackOff.NextAttempt(new StoreUpdateBackOff(2, Old.ToUpperInvariant(), Now), Old));
        Assert.Equal(1, StoreUpdateBackOff.NextAttempt(new StoreUpdateBackOff(2, Old, Now), New));
        Assert.Equal(StoreUpdateRestart.MaxAttempt,
            StoreUpdateBackOff.NextAttempt(new StoreUpdateBackOff(StoreUpdateRestart.MaxAttempt, Old, Now), Old));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateBackOff.NextAttempt(null, null!));
    }

    /// <summary>The new version's arguments are exactly the contract's, and their parts are checked.</summary>
    [Fact]
    public void Arguments_AreTheContract()
    {
        Assert.Equal(
            $"--background --store-update-from {Old} --store-update-attempt 1 --clipboard-sequence 412",
            StoreUpdateRestart.ArgumentsFor(Old, 1, 412));
        Assert.Equal(
            $"--background --store-update-from {Old} --store-update-attempt 1000 --clipboard-sequence 4294967295",
            StoreUpdateRestart.ArgumentsFor(Old, 1000, uint.MaxValue));
        Assert.Throws<ArgumentException>(() => StoreUpdateRestart.ArgumentsFor("not a name", 1, 0));
        Assert.Throws<ArgumentException>(() => StoreUpdateRestart.ArgumentsFor(null!, 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => StoreUpdateRestart.ArgumentsFor(Old, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => StoreUpdateRestart.ArgumentsFor(Old, StoreUpdateRestart.MaxAttempt + 1, 0));
    }

    /// <summary>
    /// A start by the switch is told by its two switches, read back from exactly the arguments the contract writes and in
    /// any letter case (the app reads all its switches so). A start without both, or with a value that does not parse, is
    /// no such start, so a shortcut someone edited never records a switch that failed.
    /// </summary>
    [Fact]
    public void Start_ReadsTheSwitchsOwnArguments()
    {
        Assert.Equal(new StoreUpdateStart(Old, 3), StoreUpdateRestart.ReadStart(StoreUpdateRestart.ArgumentsFor(Old, 3, 412).Split(' ')));
        Assert.Equal(new StoreUpdateStart(Old, 1), StoreUpdateRestart.ReadStart(["--STORE-UPDATE-FROM", Old, "--Store-Update-Attempt", "1"]));
        Assert.Null(StoreUpdateRestart.ReadStart([]));
        Assert.Null(StoreUpdateRestart.ReadStart(["--background"]));
        Assert.Null(StoreUpdateRestart.ReadStart(["--store-update-from", Old]));
        Assert.Null(StoreUpdateRestart.ReadStart(["--store-update-attempt", "1"]));
        Assert.Null(StoreUpdateRestart.ReadStart(["--store-update-from", "not a name", "--store-update-attempt", "1"]));
        Assert.Null(StoreUpdateRestart.ReadStart(["--store-update-from", Old, "--store-update-attempt", "0"]));
        Assert.Null(StoreUpdateRestart.ReadStart(["--store-update-from", Old, "--store-update-attempt"]));
        Assert.Null(StoreUpdateRestart.ReadStart(["--store-update-from", "--store-update-attempt", "1"]));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateRestart.ReadStart(null!));
    }

    /// <summary>
    /// The process a switch started tells by its own version whether the update took: another version than the one it was
    /// switched from means it did, and the back-off record is cleared; the same version (in any letter case) means Windows
    /// started the old one again, and the next attempt waits six hours after the first failure and a day after later ones.
    /// </summary>
    [Fact]
    public void Outcome_TookUnlessTheSameVersionCameBack()
    {
        var took = StoreUpdateRestart.OutcomeOf(new StoreUpdateStart(Old, 2), New, Now);
        Assert.True(took.Took);
        Assert.Null(took.BackOff);
        Assert.Equal("Microsoft Store edition: restarted into the waiting Store update, from 1.2.16.0 to 1.2.17.0 (attempt 2).", took.Describe());

        var failed = StoreUpdateRestart.OutcomeOf(new StoreUpdateStart(Old, 1), Old.ToUpperInvariant(), Now);
        Assert.False(failed.Took);
        Assert.Equal(StoreUpdateBackOff.After(1, Old.ToUpperInvariant(), Now), failed.BackOff);
        Assert.Equal(
            "Microsoft Store edition: the switch into the waiting Store update (attempt 1) started version 1.2.16.0 again, so the update did not take; the next attempt waits until 2026-12-13 18:00 UTC.",
            failed.Describe());
        Assert.Equal(Now.AddHours(24), StoreUpdateRestart.OutcomeOf(new StoreUpdateStart(Old, 2), Old, Now).BackOff!.UntilUtc);

        Assert.Throws<ArgumentNullException>(() => StoreUpdateRestart.OutcomeOf(null!, Old, Now));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateRestart.OutcomeOf(new StoreUpdateStart(Old, 1), null!, Now));
        Assert.Throws<ArgumentException>(() => StoreUpdateRestart.OutcomeOf(new StoreUpdateStart(Old, 1), "not a name", Now));
    }

    /// <summary>
    /// The app's own switch for the clipboard sequence is the one the contract writes: the App's
    /// <c>StartupOptions.ClipboardSequenceSwitch</c> is read from its source (Core's tests cannot load the WinUI app).
    /// </summary>
    [Fact]
    public void ClipboardSequenceSwitch_IsTheAppsOwn()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "BetterClipboard.App", "StartupOptions.cs"));
        Assert.Contains($"public const string ClipboardSequenceSwitch = \"{StoreUpdateRestart.ClipboardSequenceSwitch}\";", source);
    }

    /// <summary>
    /// The single-instance mutex's name that the switch helper watches (<see cref="AppPaths.InstanceLockName"/>) is the
    /// one the app takes and the one <c>bclip</c> looks for: their sources are read, since a helper that watched another
    /// name would never see the new version start, and would start it a second time.
    /// </summary>
    [Fact]
    public void InstanceLockName_IsTheOneTheAppAndBclipUse()
    {
        string root = RepoRoot();
        string app = File.ReadAllText(Path.Combine(root, "src", "BetterClipboard.App", "SingleInstance.cs"));
        string cli = File.ReadAllText(Path.Combine(root, "src", "BetterClipboard.Cli", "Program.cs"));

        // The app takes the lock and looks for it with the same spelling; bclip looks for it with its own variable's name.
        Assert.Contains("new Mutex(initiallyOwned: true, $@\"Local\\{name}.Instance\", out bool createdNew)", app);
        Assert.Contains("Mutex.TryOpenExisting($@\"Local\\{name}.Instance\", out var mutex)", app);
        Assert.Contains("Mutex.TryOpenExisting($@\"Local\\{instanceName}.Instance\", out var mutex)", cli);

        // The property spells the same: the installed copy's name and an isolated instance's.
        var installed = new AppPaths(Path.Combine(Path.GetTempPath(), "bc-lock-home"), Path.Combine(Path.GetTempPath(), "bc-lock-home"));
        Assert.Equal(@"Local\BetterClipboard.Instance", installed.InstanceLockName);
        var isolated = new AppPaths(Path.Combine(Path.GetTempPath(), "bc-lock-other"), Path.Combine(Path.GetTempPath(), "bc-lock-home"));
        Assert.Equal($@"Local\{isolated.InstanceName}.Instance", isolated.InstanceLockName);
        Assert.StartsWith(@"Local\BetterClipboard.dir-", isolated.InstanceLockName, StringComparison.Ordinal);
    }

    /// <summary>Package full names of every shape Windows writes pass; anything that could split or quote a command line does not.</summary>
    /// <param name="text">The text.</param>
    /// <param name="valid">Whether it is a package full name.</param>
    [Theory]
    [InlineData("Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4", true)]
    [InlineData("Nucs.BetterClipboard_1.2.16.0_arm64__mgez7y7xa0my4", true)]
    [InlineData("Microsoft.WindowsTerminal_1.18.10301.0_x64__8wekyb3d8bbwe", true)]
    [InlineData("Microsoft.VCLibs.140.00_14.0.33519.0_x64_resource_8wekyb3d8bbwe", true)]
    [InlineData("A-b.c_0.0.0.0_neutral__x", true)]
    [InlineData("Nucs.BetterClipboard_65535.65535.65535.65535_x64__mgez7y7xa0my4", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("Nucs.BetterClipboard_1.2.16.0_x64_mgez7y7xa0my4", false)]
    [InlineData("Nucs.BetterClipboard_1.2.16.0_x64___mgez7y7xa0my4", false)]
    [InlineData("Nucs.BetterClipboard_1.2.16_x64__mgez7y7xa0my4", false)]
    [InlineData("Nucs.BetterClipboard_1.2.16.0.1_x64__mgez7y7xa0my4", false)]
    [InlineData("Nucs.BetterClipboard_1.2.65536.0_x64__mgez7y7xa0my4", false)]
    [InlineData("Nucs.BetterClipboard_1.2.x.0_x64__mgez7y7xa0my4", false)]
    [InlineData("Nucs.BetterClipboard_1..16.0_x64__mgez7y7xa0my4", false)]
    [InlineData("_1.2.16.0_x64__mgez7y7xa0my4", false)]
    [InlineData("Nucs.BetterClipboard_1.2.16.0___mgez7y7xa0my4", false)]
    [InlineData("Nucs.BetterClipboard_1.2.16.0_x64__", false)]
    [InlineData("Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --exit", false)]
    [InlineData("Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4\"", false)]
    [InlineData("Nucs Better_1.2.16.0_x64__mgez7y7xa0my4", false)]
    [InlineData("Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4\n", false)]
    [InlineData("Nucs.BétterClipboard_1.2.16.0_x64__mgez7y7xa0my4", false)]
    public void FullName_IsStrict(string? text, bool valid) => Assert.Equal(valid, StoreUpdateRestart.IsValidFullName(text));

    /// <summary>A full name longer than Windows allows is refused, one of exactly that length passes.</summary>
    [Fact]
    public void FullName_HasWindowsLengthLimit()
    {
        const string tail = "_1.2.16.0_x64__mgez7y7xa0my4";
        string longest = new string('a', StoreUpdateRestart.MaxFullNameLength - tail.Length) + tail;
        Assert.True(StoreUpdateRestart.IsValidFullName(longest));
        Assert.False(StoreUpdateRestart.IsValidFullName("a" + longest));
    }

    /// <summary>The log names a version by its number, and a text that is no full name as itself.</summary>
    [Fact]
    public void VersionOf_ReadsTheVersion()
    {
        Assert.Equal("1.2.16.0", StoreUpdateRestart.VersionOf(Old));
        Assert.Equal("something else", StoreUpdateRestart.VersionOf("something else"));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateRestart.VersionOf(null!));
    }

    /// <summary>Attempt numbers are digits only, 1 to the cap.</summary>
    /// <param name="text">The text.</param>
    /// <param name="expected">The attempt, or 0 when refused.</param>
    [Theory]
    [InlineData("1", 1)]
    [InlineData("01", 1)]
    [InlineData("1000", 1000)]
    [InlineData("0", 0)]
    [InlineData("1001", 0)]
    [InlineData("-1", 0)]
    [InlineData("+1", 0)]
    [InlineData(" 1", 0)]
    [InlineData("1 ", 0)]
    [InlineData("1e2", 0)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    public void Attempt_DigitsOnlyInRange(string? text, int expected)
    {
        Assert.Equal(expected != 0, StoreUpdateRestart.TryParseAttempt(text, out int attempt));
        Assert.Equal(expected, attempt);
    }

    /// <summary>The helper's lines are read with their stamp and level, blank lines left out, line endings of any kind.</summary>
    [Fact]
    public void Log_ReadsStampLevelAndText()
    {
        const string text = "2026-12-13 10:00:01.250 INF The helper is ready (no package identity).\r\n"
            + "\r\n"
            + "2026-12-13 10:00:05.001 WRN BetterClipboard 1.2.16.0 still ran 60 s after Go.\n"
            + "2026-12-13 10:00:07.999 ERR ActivateApplication failed: 0x80073CF2.\r"
            + "a line of another shape\n";
        var lines = StoreUpdateRestart.ParseLog(text, startedMidFile: false);
        Assert.Equal(4, lines.Count);
        Assert.Equal(new StoreUpdateLogLine("2026-12-13 10:00:01.250", StoreUpdateLogLevel.Info, "The helper is ready (no package identity)."), lines[0]);
        Assert.Equal(new StoreUpdateLogLine("2026-12-13 10:00:05.001", StoreUpdateLogLevel.Warning, "BetterClipboard 1.2.16.0 still ran 60 s after Go."), lines[1]);
        Assert.Equal(new StoreUpdateLogLine("2026-12-13 10:00:07.999", StoreUpdateLogLevel.Error, "ActivateApplication failed: 0x80073CF2."), lines[2]);
        Assert.Equal(new StoreUpdateLogLine(null, StoreUpdateLogLevel.Info, "a line of another shape"), lines[3]);
    }

    /// <summary>
    /// The end of a longer file loses its first, likely cut line; only the newest lines are kept, each cut to its cap and
    /// never between the halves of a surrogate pair.
    /// </summary>
    [Fact]
    public void Log_KeepsTheNewestLinesWithinTheirCaps()
    {
        var many = string.Join('\n', Enumerable.Range(1, StoreUpdateRestart.MaxLogLines + 50)
            .Select(i => $"2026-12-13 10:00:00.000 INF line {i}"));
        var lines = StoreUpdateRestart.ParseLog(many, startedMidFile: false);
        Assert.Equal(StoreUpdateRestart.MaxLogLines, lines.Count);
        Assert.Equal("line 51", lines[0].Text);
        Assert.Equal($"line {StoreUpdateRestart.MaxLogLines + 50}", lines[^1].Text);

        var cut = StoreUpdateRestart.ParseLog("ut line\n2026-12-13 10:00:00.000 INF whole", startedMidFile: true);
        Assert.Equal("whole", Assert.Single(cut).Text);

        string longLine = new string('x', StoreUpdateRestart.MaxLogLineLength + 500);
        Assert.Equal(StoreUpdateRestart.MaxLogLineLength, Assert.Single(StoreUpdateRestart.ParseLog(longLine, false)).Text.Length);

        // An emoji (two UTF-16 units) straddling the cap: the cut steps back before it instead of keeping half.
        string straddling = new string('y', StoreUpdateRestart.MaxLogLineLength - 1) + "😀" + "tail";
        string kept = Assert.Single(StoreUpdateRestart.ParseLog(straddling, false)).Text;
        Assert.Equal(StoreUpdateRestart.MaxLogLineLength - 1, kept.Length);
        Assert.False(char.IsHighSurrogate(kept[^1]));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateRestart.ParseLog(null!, false));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateRestart.ParseLogLine(null!));
    }

    /// <summary>A marker written by the helper reads back as exactly the arguments it was written with.</summary>
    [Fact]
    public void Marker_RoundTrips()
    {
        string arguments = StoreUpdateRestart.ArgumentsFor(Old, 2, 77);
        string text = StoreUpdateMarker.Format(Now, arguments);
        Assert.Equal($"v1 {Now.Ticks}\n{arguments}\n", text);
        Assert.Equal(arguments.Split(' '), StoreUpdateMarker.TryRead(text, Now.AddSeconds(3)));
        Assert.Equal(arguments.Split(' '), StoreUpdateMarker.TryRead(text.Replace("\n", "\r\n"), Now));
        Assert.Equal(arguments.Split(' '), StoreUpdateMarker.TryRead(text.TrimEnd('\n'), Now));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateMarker.Format(Now, null!));
    }

    /// <summary>
    /// The longest arguments the contract can write (the longest full name, the highest attempt and sequence) fit in a
    /// marker and read back.
    /// </summary>
    [Fact]
    public void Marker_HoldsTheLongestArguments()
    {
        const string tail = "_1.2.16.0_x64__mgez7y7xa0my4";
        string longest = new string('a', StoreUpdateRestart.MaxFullNameLength - tail.Length) + tail;
        string arguments = StoreUpdateRestart.ArgumentsFor(longest, StoreUpdateRestart.MaxAttempt, uint.MaxValue);
        string text = StoreUpdateMarker.Format(Now, arguments);
        Assert.True(text.Length <= StoreUpdateMarker.MaxLength);
        Assert.Equal(arguments.Split(' '), StoreUpdateMarker.TryRead(text, Now));
    }

    /// <summary>
    /// A marker counts for two minutes after it was written and up to five seconds ahead of the reader's clock; an older
    /// one, or one further ahead, does not.
    /// </summary>
    [Fact]
    public void Marker_AgesOut()
    {
        string text = StoreUpdateMarker.Format(Now, StoreUpdateRestart.ArgumentsFor(Old, 1, 5));
        Assert.NotNull(StoreUpdateMarker.TryRead(text, Now + StoreUpdateMarker.MaxAge));
        Assert.Null(StoreUpdateMarker.TryRead(text, Now + StoreUpdateMarker.MaxAge + TimeSpan.FromTicks(1)));
        Assert.NotNull(StoreUpdateMarker.TryRead(text, Now - StoreUpdateMarker.Slack));
        Assert.Null(StoreUpdateMarker.TryRead(text, Now - StoreUpdateMarker.Slack - TimeSpan.FromTicks(1)));
        Assert.Null(StoreUpdateMarker.TryRead(text, DateTime.MaxValue));
        Assert.Null(StoreUpdateMarker.TryRead(StoreUpdateMarker.Format(DateTime.MaxValue, StoreUpdateRestart.ArgumentsFor(Old, 1, 5)), Now));
    }

    /// <summary>
    /// Only the switch's own arguments may come out of a marker: anything else (another switch, a switch twice, a missing
    /// one, a bad value, more lines, a broken stamp, a file too long) reads as no marker.
    /// </summary>
    /// <param name="arguments">The marker's argument line.</param>
    [Theory]
    [InlineData("--background --store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --store-update-attempt 1 --exit")]
    [InlineData("--background --store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --store-update-attempt 1 --show-flyout")]
    [InlineData("--background --background --store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --store-update-attempt 1")]
    [InlineData("--background --store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --store-update-attempt 1 --store-update-attempt 2")]
    [InlineData("--store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --store-update-attempt 1")]
    [InlineData("--background --store-update-attempt 1")]
    [InlineData("--background --store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4")]
    [InlineData("--background --store-update-from not-a-name --store-update-attempt 1")]
    [InlineData("--background --store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --store-update-attempt 0")]
    [InlineData("--background --store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --store-update-attempt 1 --clipboard-sequence -1")]
    [InlineData("--background --store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --store-update-attempt 1 --clipboard-sequence 4294967296")]
    [InlineData("--background --store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --store-update-attempt 1 --clipboard-sequence")]
    [InlineData("--background  --store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --store-update-attempt 1")]
    [InlineData("--BACKGROUND --store-update-from Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4 --store-update-attempt 1")]
    [InlineData("")]
    public void Marker_RefusesAnythingButTheSwitchsArguments(string arguments) =>
        Assert.Null(StoreUpdateMarker.TryRead(StoreUpdateMarker.Format(Now, arguments), Now));

    /// <summary>The clipboard sequence is optional, and the switches may come in any order.</summary>
    [Fact]
    public void Marker_TakesTheSwitchesInAnyOrder()
    {
        string reordered = $"--store-update-attempt 4 --background --store-update-from {Old}";
        Assert.Equal(reordered.Split(' '), StoreUpdateMarker.TryRead(StoreUpdateMarker.Format(Now, reordered), Now));
    }

    /// <summary>Texts that are no marker at all read as none.</summary>
    [Fact]
    public void Marker_RefusesWhatIsNoMarker()
    {
        string arguments = StoreUpdateRestart.ArgumentsFor(Old, 1, 5);
        Assert.Null(StoreUpdateMarker.TryRead(null, Now));
        Assert.Null(StoreUpdateMarker.TryRead("", Now));
        Assert.Null(StoreUpdateMarker.TryRead("v1 " + Now.Ticks, Now));
        Assert.Null(StoreUpdateMarker.TryRead($"v2 {Now.Ticks}\n{arguments}\n", Now));
        Assert.Null(StoreUpdateMarker.TryRead($"v1 soon\n{arguments}\n", Now));
        Assert.Null(StoreUpdateMarker.TryRead($"v1 {Now.Ticks} extra\n{arguments}\n", Now));
        Assert.Null(StoreUpdateMarker.TryRead($"v1 -{Now.Ticks}\n{arguments}\n", Now));
        Assert.Null(StoreUpdateMarker.TryRead($"v1 {Now.Ticks}\n{arguments}\n--exit\n", Now));
        Assert.Null(StoreUpdateMarker.TryRead($"v1 {Now.Ticks}\n{arguments}\n" + new string(' ', StoreUpdateMarker.MaxLength), Now));
    }

    /// <summary>Changes one fact of a quiet moment.</summary>
    /// <param name="state">The quiet moment.</param>
    /// <param name="change">Which fact to change (the names <see cref="Blockers"/> uses).</param>
    /// <returns>The changed state.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="change"/> is not one of the known names.</exception>
    private static StoreUpdateState Apply(StoreUpdateState state, string change) => change switch
    {
        "language" => state with { LanguageWouldBeAsked = true },
        "error-report question" => state with { ErrorReportQuestionWouldBeAsked = true },
        "error-report window" => state with { ErrorReportWindowOpen = true },
        "what's new" => state with { WhatsNewOpen = true },
        "step aside" => state with { WouldStepAside = true },
        "setup" => state with { SetupOpen = true },
        "settings" => state with { SettingsOpen = true },
        "picker" => state with { LanguagePickerOpen = true },
        "panel" => state with { PanelOpen = true },
        "unsaved setting" => state with { SettingsUnsaved = true },
        "bclip" => state with { CommandLineRequests = 2 },
        "silent restart" => state with { SilentRestartUnderWay = true },
        "busy" => state with { UserBusy = true },
        "key held" => state with { KeysOrButtonsHeld = true },
        "input" => state with { SinceInput = TimeSpan.FromSeconds(30) },
        _ => throw new ArgumentOutOfRangeException(nameof(change), change, "Unknown change."),
    };

    /// <summary>The repository's root: the folder above the test binaries that holds the solution.</summary>
    /// <returns>Its path.</returns>
    /// <exception cref="InvalidOperationException">No folder above the test binaries holds BetterClipboard.sln.</exception>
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
