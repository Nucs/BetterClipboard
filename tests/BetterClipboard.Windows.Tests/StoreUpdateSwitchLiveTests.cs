using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BetterClipboard.Core;
using BetterClipboard.Core.Updates;
using BetterClipboard.Windows.Packaging;
using BetterClipboard.Windows.Updates;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Runs alone: every test of it starts Windows PowerShell, which compiles the helper with the .NET Framework's C# compiler.
/// Those are seconds of full processor that would starve the suite's timing-sensitive tests (the clipboard's, the crash
/// watcher's, the hooks') if they ran beside them, and would stretch these tests' own waits in turn.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class StoreUpdateSwitchCollection
{
    /// <summary>The collection's name.</summary>
    public const string Name = "Store update switch (starts Windows PowerShell helpers)";
}

/// <summary>
/// The Store update switch, live (CLAUDE.md §2.47): the real helper, compiled and run by the real Windows PowerShell 5.1, talking
/// through its events to the real <see cref="StoreUpdateSwitch"/> about a stand-in for BetterClipboard (<see cref="StandIn"/>, a
/// ping). Every way an attempt can go up to the activation: called off before ready, the whole dry run, the marker the File
/// Explorer start leaves, an app that ends without go, a process that is not the app, another copy holding the lock, a setup
/// the helper refuses, a source that does not compile, a switch disposed while the helper waits, a log path of another name;
/// and the helper's own checks, compiled without ignoring warnings, asked in Windows PowerShell and compared with the app's.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing real is ever switched.</b> Every setup is a dry run (the helper stops before the activation), names a package
/// family no package has (<see cref="StoreUpdateTestData.Family"/>), a single-instance lock of the test's own and a scratch
/// folder under the test binaries; nothing of the installed BetterClipboard is touched or named.
/// </para>
/// <para>
/// <b>Why the test binaries' folder.</b> The switch refuses paths with a <c>~</c> (an 8.3 short name, which the .NET Framework
/// expands), and GitHub's runners have one in their temp folder. A checkout so deep that the scratch paths pass 259 characters
/// skips these tests rather than fail them.
/// </para>
/// </remarks>
[Collection(StoreUpdateSwitchCollection.Name)]
public sealed class StoreUpdateSwitchLiveTests : IDisposable
{
    /// <summary>
    /// The skip reason on a PC without Windows PowerShell 5.1 (a stripped-down Windows): no helper can run there, and the real
    /// switch cannot start one either (<see cref="StoreUpdateSwitch.Start(StoreUpdateSwitchSetup)"/> throws, and the app stays
    /// on its version until the next start).
    /// </summary>
    private const string NoPowerShell = "Windows PowerShell 5.1 is not on this PC, so no helper can run.";

    /// <summary>
    /// A line of the helper's log: a local stamp to the millisecond, a level and a text that is not empty. The app's reader
    /// (<see cref="StoreUpdateRestart.ParseLogLine"/>) reads only this shape with its stamp and level.
    /// </summary>
    private const string LogLineShape = @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} (INF|WRN|ERR) \S";

    /// <summary>
    /// The Windows PowerShell 5.1 script of the cross-check: compiles the stripped helper WITHOUT <c>-IgnoreWarnings</c> (a
    /// compiler warning fails it, which the real bootstrap would let pass), then asks the helper's private checks about each
    /// case of <c>BC_TEST_CASES</c> and prints <c>case N=1</c> or <c>=0</c>, then prints <c>name C=…</c>, the helper's words
    /// for each exit code from -1 to 12.
    /// </summary>
    /// <remarks>
    /// A case is a line of fields split by <c>|</c>: the method's name, then its arguments, each <c>n</c> for
    /// <see langword="null"/> or <c>b</c> and the UTF-8 text in Base64 (so a tab, a quote or a <c>|</c> in a path arrives as
    /// written), and <c>IsSafe</c>'s length as plain digits. The arguments are put into an <c>object[]</c> one by one: PowerShell's
    /// own array syntax would unroll a <see langword="null"/> or an empty array.
    /// </remarks>
    private const string CheckScript = """
        $ErrorActionPreference = 'Stop'
        Add-Type -TypeDefinition $env:BC_TEST_SOURCE
        $helper = [BetterClipboardStoreUpdate.Helper]
        $flags = [Reflection.BindingFlags]'NonPublic,Static'
        function Decode([string] $value) {
            if ($value -eq 'n') { return $null }
            return [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($value.Substring(1)))
        }
        $number = 0
        foreach ($line in ($env:BC_TEST_CASES -split "`n")) {
            if ($line.Length -eq 0) { continue }
            $fields = $line.Split('|')
            $method = $helper.GetMethod($fields[0], $flags)
            if ($fields[0] -eq 'IsSafe') {
                $values = New-Object object[] 3
                $values[0] = Decode $fields[1]
                $values[1] = [int] $fields[2]
                $values[2] = Decode $fields[3]
            } elseif ($fields[0] -eq 'IsFullPath') {
                $values = New-Object object[] 2
                $values[0] = Decode $fields[1]
                $values[1] = Decode $fields[2]
            } else {
                $values = New-Object object[] 1
                $values[0] = Decode $fields[1]
            }
            $answer = $method.Invoke($null, $values)
            $flag = if ($answer) { '1' } else { '0' }
            [Console]::Out.WriteLine('case ' + $number + '=' + $flag)
            $number++
        }
        $nameOf = $helper.GetMethod('NameOf', $flags)
        foreach ($code in -1..12) {
            $values = New-Object object[] 1
            $values[0] = [int] $code
            [Console]::Out.WriteLine('name ' + $code + '=' + $nameOf.Invoke($null, $values))
        }
        exit 0
        """;

    /// <summary>
    /// How long the helper gets to say ready: Windows PowerShell's start and the C# compile take seconds on a busy runner, and
    /// a virus scanner looking at the compiler's output adds more.
    /// </summary>
    private static readonly TimeSpan ReadyWait = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long the helper gets to end once the test did its part: its own waits after go (the stand-in's exit, the package's
    /// processes, the lock's grace) are short here, but its start is not.
    /// </summary>
    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(120);

    /// <summary>How long the cross-check's Windows PowerShell gets for its compile and every case.</summary>
    private static readonly TimeSpan ScriptWait = TimeSpan.FromSeconds(120);

    /// <summary>
    /// This test's scratch folder, under the test binaries (see the remarks): short names, so a deep checkout stays within 259
    /// characters, and a new one per test, so no test reads another's log or marker.
    /// </summary>
    private readonly string scratch = Path.Combine(AppContext.BaseDirectory, "su", Guid.NewGuid().ToString("N")[..12]);

    /// <summary>
    /// This test's single-instance lock name: unique, so the helper never sees the installed copy's lock (or another test's) as
    /// a running BetterClipboard.
    /// </summary>
    private readonly string lockName = @"Local\BetterClipboard-Tests.StoreUpdate." + Guid.NewGuid().ToString("N");

    /// <summary>Where the helper writes its log in this test (the app's log folder of the scratch data folder).</summary>
    private string LogPath => Path.Combine(scratch, "logs", StoreUpdateSwitch.LogFileName);

    /// <summary>Where a marker dry run leaves the marker in this test (the scratch data folder).</summary>
    private string MarkerPath => Path.Combine(scratch, StoreUpdateMarker.FileName);

    /// <summary>Removes this test's scratch folder; a helper still finishing may hold its log a moment longer, which is left alone.</summary>
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(scratch))
            {
                Directory.Delete(scratch, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A helper that a failed test left running holds its log until it ends by itself; the folder lies under the test
            // binaries, which the next clean build removes.
        }
    }

    /// <summary>
    /// A switch called off before the helper was ready: the app's side refuses go at once and every go after the call-off,
    /// a wait of zero times out, a canceled wait throws, and the helper, once it is ready, finds the call-off and ends
    /// without switching.
    /// </summary>
    [Fact]
    public void CalledOffBeforeReady_SwitchesNothing()
    {
        Prepare();
        using var standIn = StandIn.Start();
        using var update = StoreUpdateSwitch.Start(SetupFor(standIn, StoreUpdateDryRun.Activate));

        // Windows PowerShell has not even started its compile yet: nothing is ready and nothing has ended.
        Assert.Equal(StoreUpdateReadiness.TimedOut, update.WaitUntilReady(TimeSpan.Zero, TestContext.Current.CancellationToken));
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            Assert.Throws<OperationCanceledException>(() => update.WaitUntilReady(TimeSpan.FromSeconds(10), canceled.Token));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => update.WaitUntilReady(TimeSpan.FromSeconds(-2), TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentOutOfRangeException>(() => update.WaitForHelperExit(TimeSpan.FromSeconds(-2)));

        // Not seen ready, so no go: an app that exited now would leave a helper that finds it gone and starts nothing.
        Assert.False(update.Go());
        Assert.True(update.CallOff());
        Assert.True(update.CallOff());
        Assert.Throws<InvalidOperationException>(() => update.Go());

        AssertEnded(update, StoreUpdateHelperExit.NotSwitched);
        var log = ReadLog();
        AssertInOrder(log,
            $"Ready; waiting for BetterClipboard (process {standIn.Id}) to say go.",
            "BetterClipboard called the switch off.",
            "Done: not switched (exit code 2).");
        Assert.False(standIn.HasExited);
    }

    /// <summary>
    /// The whole dry run: the helper says ready, takes go (twice is still yes, and a call-off after go is refused), waits for
    /// the app's exit and for the package's other processes, asks which version Windows registered (none of the made-up
    /// family, so it lets no settle time pass), finds no other copy holding the lock, and stops where it would activate,
    /// logging every step without a warning.
    /// </summary>
    /// <remarks>
    /// The registration step is the fix for the switch that started the old version again (2026-12-21, live): the helper
    /// had activated the app before Windows took the package as unused. Its settle time cannot be shown here, since no
    /// package of the made-up family exists; that the step runs, compiles under Windows PowerShell 5.1 and answers at once
    /// for a family with nothing registered is.
    /// </remarks>
    [Fact]
    public void DryRunActivate_GoesUpToTheActivation()
    {
        Prepare();
        using var standIn = StandIn.Start();
        using var update = StoreUpdateSwitch.Start(SetupFor(standIn, StoreUpdateDryRun.Activate));
        Assert.True(update.HelperProcessId > 0);
        Assert.Null(update.HelperExitCode);

        AssertReady(update);
        Assert.Null(update.HelperExitCode);
        Assert.True(update.Go());
        Assert.True(update.Go());
        Assert.False(update.CallOff());

        // The app exits after go; the helper waits for exactly that.
        standIn.End(0);
        AssertEnded(update, StoreUpdateHelperExit.DryRunActivate);

        var log = ReadLog();
        AssertInOrder(log,
            "Store update switch: helper started (process ",
            $"Ready; waiting for BetterClipboard (process {standIn.Id}) to say go.",
            $"Go: waiting for BetterClipboard (process {standIn.Id}) to exit.",
            "BetterClipboard exited ",
            "No other process of the package runs (",
            "No version of the package is registered for this user; nothing to wait for.",
            $"Dry run: would activate {StoreUpdateTestData.Family}!App with: {StoreUpdateTestData.Args}",
            "Done: dry run (activation) (exit code 9).");
        Assert.Contains("outside any package", log[0].Text, StringComparison.Ordinal);
        Assert.All(log, line => Assert.Equal(StoreUpdateLogLevel.Info, line.Level));
        Assert.False(File.Exists(MarkerPath));
    }

    /// <summary>
    /// The marker dry run leaves the file the File Explorer fallback leaves, in the exact format the new version reads: UTF-8
    /// without a byte order mark, the stamp line and the arguments, which <see cref="StoreUpdateMarker.TryRead"/> gives back.
    /// </summary>
    [Fact]
    public void DryRunMarker_LeavesTheMarkerTheNewVersionReads()
    {
        Prepare();
        using var standIn = StandIn.Start();
        using var update = StoreUpdateSwitch.Start(SetupFor(standIn, StoreUpdateDryRun.Marker));
        AssertReady(update);
        Assert.True(update.Go());
        standIn.End(0);
        AssertEnded(update, StoreUpdateHelperExit.DryRunMarker);

        byte[] bytes = File.ReadAllBytes(MarkerPath);
        Assert.Equal((byte)'v', bytes[0]);
        string marker = Encoding.UTF8.GetString(bytes);
        Assert.Matches(@"^v1 \d+\n" + Regex.Escape(StoreUpdateTestData.Args) + @"\n\z", marker);
        Assert.Equal(StoreUpdateTestData.Args.Split(' '), StoreUpdateMarker.TryRead(marker, DateTime.UtcNow));
        AssertInOrder(ReadLog(), "Dry run: wrote the marker file.", "Done: dry run (marker) (exit code 10).");
    }

    /// <summary>
    /// An app that ends after the helper was ready but without saying go (a crash, an exit for another reason) is not switched,
    /// and a go said once the helper has ended is refused: nobody waits for the app's exit any more.
    /// </summary>
    [Fact]
    public void AnAppThatEndsWithoutGo_IsNotSwitched()
    {
        Prepare();
        using var standIn = StandIn.Start();
        using var update = StoreUpdateSwitch.Start(SetupFor(standIn, StoreUpdateDryRun.Activate));
        AssertReady(update);
        standIn.End(0);

        AssertEnded(update, StoreUpdateHelperExit.NotSwitched);
        Assert.False(update.Go());
        AssertInOrder(ReadLog(),
            $"BetterClipboard (process {standIn.Id}) ended without saying go; not switching.",
            "Done: not switched (exit code 2).");
    }

    /// <summary>
    /// A process whose id is the app's but whose start time is not (the app ended, and Windows gave its id to another process)
    /// is never taken for the app: the helper ends before it says ready, and the app's side never lets go through.
    /// </summary>
    [Fact]
    public void AProcessThatIsNotTheApp_IsNotSwitched()
    {
        Prepare();
        using var standIn = StandIn.Start();
        var setup = SetupFor(standIn, StoreUpdateDryRun.Activate) with { AppStartTicks = standIn.StartTicks + 1 };
        using var update = StoreUpdateSwitch.Start(setup);

        Assert.Equal(StoreUpdateReadiness.HelperExited, update.WaitUntilReady(ReadyWait, TestContext.Current.CancellationToken));
        AssertEnded(update, StoreUpdateHelperExit.NotSwitched);
        Assert.False(update.Go());
        var log = ReadLog();
        AssertInOrder(log,
            $"BetterClipboard (process {standIn.Id}) is not running any more, or that id is another process now; not switching.",
            "Done: not switched (exit code 2).");
        Assert.DoesNotContain(log, line => line.Text.StartsWith("Ready;", StringComparison.Ordinal));
        Assert.False(standIn.HasExited);
    }

    /// <summary>
    /// A BetterClipboard that already holds the single-instance lock when the helper would start one (the user started it by
    /// hand meanwhile) is left alone: the lock stays through its grace, and nothing is started a second time.
    /// </summary>
    [Fact]
    public void AnotherCopyHoldingTheLock_IsLeftAlone()
    {
        Prepare();
        using var held = new Mutex(initiallyOwned: false, lockName);
        using var standIn = StandIn.Start();
        using var update = StoreUpdateSwitch.Start(SetupFor(standIn, StoreUpdateDryRun.Activate));
        AssertReady(update);
        Assert.True(update.Go());
        standIn.End(0);

        AssertEnded(update, StoreUpdateHelperExit.AnotherInstance);
        var log = ReadLog();
        AssertInOrder(log,
            "No other process of the package runs (",
            "Another BetterClipboard runs already; not starting one.",
            "Done: another BetterClipboard runs (exit code 3).");
        Assert.DoesNotContain(log, line => line.Text.StartsWith("Dry run:", StringComparison.Ordinal));
    }

    /// <summary>
    /// A variable the helper cannot read (a process id that is no number) is an invalid setup: the helper logs the refusal and
    /// its end and does nothing else, not even its start line.
    /// </summary>
    [Fact]
    public void AMalformedVariable_IsAnInvalidSetup()
    {
        Prepare();
        using var standIn = StandIn.Start();
        using var update = StoreUpdateSwitch.Start(
            SetupFor(standIn, StoreUpdateDryRun.Activate),
            environment => environment[StoreUpdateSwitch.VariablePrefix + "PID"] = "abc");

        Assert.Equal(StoreUpdateReadiness.HelperExited, update.WaitUntilReady(ReadyWait, TestContext.Current.CancellationToken));
        AssertEnded(update, StoreUpdateHelperExit.InvalidSetup);
        var log = ReadLog();
        Assert.Equal(2, log.Count);
        Assert.Equal(new StoreUpdateLogLine(log[0].Stamp, StoreUpdateLogLevel.Error, "The helper was started without a valid setup; it does nothing."), log[0]);
        Assert.Equal(new StoreUpdateLogLine(log[1].Stamp, StoreUpdateLogLevel.Info, "Done: invalid setup (exit code 11)."), log[1]);
    }

    /// <summary>
    /// A source Windows PowerShell cannot compile ends in the bootstrap with its reserved code, and the bootstrap's one line,
    /// an error in the helper's own format, is all the log holds: the app reads why from there.
    /// </summary>
    [Fact]
    public void ASourceThatDoesNotCompile_IsReportedByTheBootstrap()
    {
        Prepare();
        using var standIn = StandIn.Start();
        using var update = StoreUpdateSwitch.Start(
            SetupFor(standIn, StoreUpdateDryRun.Activate),
            environment => environment[StoreUpdateSwitch.VariablePrefix + "SOURCE"] = "this is not C#");

        Assert.Equal(StoreUpdateReadiness.HelperExited, update.WaitUntilReady(ReadyWait, TestContext.Current.CancellationToken));
        AssertEnded(update, StoreUpdateHelperExit.SetupFailed);
        var line = Assert.Single(ReadLog());
        Assert.Equal(StoreUpdateLogLevel.Error, line.Level);
        Assert.StartsWith("The helper could not be set up: ", line.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// Disposing the switch while the helper waits for go calls the switch off before the handles close: the helper still sees
    /// the call-off through its own handles and ends without switching, while the disposed switch refuses every use but a
    /// call-off and no longer reads the helper's exit code.
    /// </summary>
    [Fact]
    public void DisposingWhileTheHelperWaits_CallsItOff()
    {
        Prepare();
        using var standIn = StandIn.Start();
        using var update = StoreUpdateSwitch.Start(SetupFor(standIn, StoreUpdateDryRun.Activate));
        AssertReady(update);

        // Opened while the helper surely runs (it waits for go): after the switch closed its own handle, this one still reads
        // the exit code.
        using var helper = Process.GetProcessById(update.HelperProcessId);
        _ = helper.Handle;

        update.Dispose();
        update.Dispose();
        Assert.Throws<ObjectDisposedException>(() => update.Go());
        Assert.Throws<ObjectDisposedException>(() => update.WaitUntilReady(TimeSpan.Zero, TestContext.Current.CancellationToken));
        Assert.Throws<ObjectDisposedException>(() => update.WaitForHelperExit(TimeSpan.Zero));
        Assert.True(update.CallOff());
        Assert.Null(update.HelperExitCode);

        Assert.True(helper.WaitForExit(ExitWait), "the helper did not end within 120 s");
        Assert.Equal((int)StoreUpdateHelperExit.NotSwitched, helper.ExitCode);
        AssertInOrder(ReadLog(), "BetterClipboard called the switch off.", "Done: not switched (exit code 2).");
    }

    /// <summary>
    /// A log variable that names another file is no log at all: the helper refuses the setup and writes nothing, neither to that
    /// file nor to its own, so a wrong variable can never make it write somewhere else.
    /// </summary>
    [Fact]
    public void ALogOfAnotherName_IsRefused_AndNothingIsWritten()
    {
        Prepare();
        string other = Path.Combine(scratch, "other.log");
        using var standIn = StandIn.Start();
        using var update = StoreUpdateSwitch.Start(
            SetupFor(standIn, StoreUpdateDryRun.Activate),
            environment => environment[StoreUpdateSwitch.VariablePrefix + "LOG"] = other);

        Assert.Equal(StoreUpdateReadiness.HelperExited, update.WaitUntilReady(ReadyWait, TestContext.Current.CancellationToken));
        AssertEnded(update, StoreUpdateHelperExit.InvalidSetup);
        Assert.False(File.Exists(other));
        Assert.False(File.Exists(LogPath));
    }

    /// <summary>
    /// The helper compiles in Windows PowerShell 5.1 without a single warning, and its own checks agree with the app's: the
    /// character, AUMID and object name checks give the same answers, every path the app accepts the helper accepts too (the
    /// app checks first, so a setup it passes is never refused there), the paths the helper's contract refuses are refused, and
    /// its words for the exit codes are the app's.
    /// </summary>
    /// <returns>A task completing when the test is done.</returns>
    [Fact]
    public async Task HelperChecks_AgreeWithTheApps_InWindowsPowerShell()
    {
        Assert.SkipUnless(File.Exists(ScriptUpdateInstaller.DefaultPowerShellPath), NoPowerShell);

        // Each case: the script's line, what it shows, and the helper's required answer (null: the helper may answer either).
        var cases = new List<(string Line, string Label, bool? Expected)>();
        foreach (var (text, maxLength, extra, safe) in StoreUpdateTestData.SafeCases)
        {
            cases.Add(($"IsSafe|{Field(text)}|{maxLength.ToString(CultureInfo.InvariantCulture)}|{Field(extra)}", $"IsSafe(\"{text}\", {maxLength}, \"{extra}\")", safe));
        }

        foreach (var (text, valid) in StoreUpdateTestData.AumidCases)
        {
            cases.Add(($"IsAppUserModelId|{Field(text)}", $"IsAppUserModelId(\"{text}\")", valid));
        }

        foreach (var (text, valid) in StoreUpdateTestData.LocalNameCases)
        {
            cases.Add(($"IsLocalName|{Field(text)}", $"IsLocalName(\"{text}\")", valid));
        }

        foreach (var (label, path, fileName, accepted) in StoreUpdateTestData.FullPathCases)
        {
            bool? expected = accepted ? true : StoreUpdateTestData.HelperRefuses.Contains(label) ? false : (bool?)null;
            cases.Add(($"IsFullPath|{Field(path)}|{Field(fileName)}", "IsFullPath: " + label, expected));
        }

        cases.Add(($"IsFullPath|n|{Field(StoreUpdateSwitch.LogFileName)}", "IsFullPath: null", false));

        var (exitCode, output, errors) = await RunCheckScriptAsync(StoreUpdateTestData.StrippedSource(), string.Join('\n', cases.Select(item => item.Line)));
        Assert.True(exitCode == 0, $"Windows PowerShell ended with {exitCode}: {errors}");

        var answers = new Dictionary<int, string>();
        var words = new Dictionary<int, string>();
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var match = Regex.Match(line, @"^(case|name) (-?\d+)=(.*)$");
            if (match.Success)
            {
                (match.Groups[1].Value == "case" ? answers : words)[int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)] = match.Groups[3].Value;
            }
        }

        Assert.Equal(cases.Count, answers.Count);
        for (int i = 0; i < cases.Count; i++)
        {
            if (cases[i].Expected is bool expected)
            {
                Assert.True(answers[i] == (expected ? "1" : "0"), $"{cases[i].Label}: the helper answered {answers[i]}, the app's contract needs {(expected ? 1 : 0)}");
            }
        }

        // The helper has no words for 5: the bootstrap answers it, never the helper, and the app has its own words for it.
        for (int code = -1; code <= 12; code++)
        {
            string expected = code == (int)StoreUpdateHelperExit.SetupFailed ? "unknown" : StoreUpdateSwitch.DescribeExit(code);
            Assert.Equal(expected, words[code]);
        }
    }

    /// <summary>
    /// Skips unless Windows PowerShell 5.1 is on this PC and the scratch paths are ones the switch accepts, then makes the
    /// scratch folder with its <c>logs</c> folder (the helper only appends to a log in a folder that exists, as the app's is).
    /// </summary>
    private void Prepare()
    {
        Assert.SkipUnless(File.Exists(ScriptUpdateInstaller.DefaultPowerShellPath), NoPowerShell);
        Assert.SkipUnless(
            StoreUpdateSwitchSetup.IsFullPath(LogPath, StoreUpdateSwitch.LogFileName) && StoreUpdateSwitchSetup.IsFullPath(MarkerPath, StoreUpdateMarker.FileName),
            "The test binaries' folder gives paths the switch refuses (longer than 259 characters, or with an 8.3 short name).");
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
    }

    /// <summary>
    /// A dry-run setup about the stand-in: its id and start time as the app's, this test's scratch folder and lock, the test
    /// family; never <see cref="StoreUpdateDryRun.None"/>, so no test can ever activate anything.
    /// </summary>
    /// <param name="standIn">The stand-in for BetterClipboard.</param>
    /// <param name="dryRun">How far the helper goes (<see cref="StoreUpdateDryRun.Activate"/> or <see cref="StoreUpdateDryRun.Marker"/>).</param>
    /// <returns>The setup.</returns>
    private StoreUpdateSwitchSetup SetupFor(StandIn standIn, StoreUpdateDryRun dryRun)
    {
        Assert.NotEqual(StoreUpdateDryRun.None, dryRun);
        return StoreUpdateSwitchSetup.For(new AppPaths(scratch), StoreUpdateTestData.Family, StoreUpdateTestData.Args) with
        {
            AppProcessId = standIn.Id,
            AppStartTicks = standIn.StartTicks,
            DryRun = dryRun,
            InstanceLockName = lockName,
        };
    }

    /// <summary>Waits until the helper says ready, failing with its exit code and log when it does not.</summary>
    /// <param name="update">The switch.</param>
    private void AssertReady(StoreUpdateSwitch update)
    {
        // The failure message is built only on failure: the helper writes its log right after it says ready, and reading the
        // file meanwhile could meet its write.
        var readiness = update.WaitUntilReady(ReadyWait, TestContext.Current.CancellationToken);
        if (readiness != StoreUpdateReadiness.Ready)
        {
            Assert.Fail($"the helper was not ready ({readiness}, exit code {Describe(update.HelperExitCode)}): {DescribeLog()}");
        }
    }

    /// <summary>Waits until the helper ends and checks how, failing with its log when it ends otherwise.</summary>
    /// <param name="update">The switch (not disposed).</param>
    /// <param name="expected">The exit the helper must answer.</param>
    private void AssertEnded(StoreUpdateSwitch update, StoreUpdateHelperExit expected)
    {
        if (!update.WaitForHelperExit(ExitWait))
        {
            Assert.Fail($"the helper did not end within {ExitWait.TotalSeconds} s: {DescribeLog()}");
        }

        if (update.HelperExitCode != (int)expected)
        {
            Assert.Fail($"the helper answered {Describe(update.HelperExitCode)}, expected {(int)expected} ({expected}): {DescribeLog()}");
        }
    }

    /// <summary>
    /// The helper's log, line by line: checked for the format the app reads back (UTF-8 without a byte order mark, every line
    /// ended by CR LF and of <see cref="LogLineShape"/>), then split by the app's own reader.
    /// </summary>
    /// <returns>The lines in order; none when the helper wrote no log.</returns>
    private List<StoreUpdateLogLine> ReadLog()
    {
        if (!File.Exists(LogPath))
        {
            return [];
        }

        byte[] bytes = File.ReadAllBytes(LogPath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "the helper's log starts with a byte order mark");
        string text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        Assert.EndsWith("\r\n", text, StringComparison.Ordinal);

        var lines = new List<StoreUpdateLogLine>();
        foreach (string raw in text[..^2].Split("\r\n"))
        {
            Assert.Matches(LogLineShape, raw);
            var line = StoreUpdateRestart.ParseLogLine(raw);
            Assert.NotNull(line.Stamp);
            lines.Add(line);
        }

        return lines;
    }

    /// <summary>
    /// The helper's log as one text for a failure message: its own words only (no clipboard content ever reaches it), or a
    /// note that there is none or that it could not be read.
    /// </summary>
    /// <returns>The log's lines joined with " | ", "no log", or why it could not be read.</returns>
    private string DescribeLog()
    {
        try
        {
            return File.Exists(LogPath) ? string.Join(" | ", File.ReadAllLines(LogPath)) : "no log";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A helper still running may be appending right now: the message says so instead of hiding the real failure.
            return $"the log could not be read ({ex.GetType().Name})";
        }
    }

    /// <summary>Checks that lines holding each part come in this order (other lines may come between them).</summary>
    /// <param name="lines">The log's lines.</param>
    /// <param name="parts">Texts each of a later line than the one before must contain.</param>
    private static void AssertInOrder(IReadOnlyList<StoreUpdateLogLine> lines, params string[] parts)
    {
        int next = 0;
        foreach (string part in parts)
        {
            int found = -1;
            for (int i = next; i < lines.Count && found < 0; i++)
            {
                if (lines[i].Text.Contains(part, StringComparison.Ordinal))
                {
                    found = i;
                }
            }

            if (found < 0)
            {
                Assert.Fail($"no line from line {next} on contains \"{part}\": {string.Join(" | ", lines.Select(line => $"{line.Level} {line.Text}"))}");
            }

            next = found + 1;
        }
    }

    /// <summary>An exit code for a failure message.</summary>
    /// <param name="code">The code, or <see langword="null"/> while the helper runs.</param>
    /// <returns>The number, or "none".</returns>
    private static string Describe(int? code) => code?.ToString(CultureInfo.InvariantCulture) ?? "none";

    /// <summary>One argument of a cross-check case: <c>n</c> for <see langword="null"/>, else <c>b</c> and its UTF-8 in Base64.</summary>
    /// <param name="value">The argument.</param>
    /// <returns>The field.</returns>
    private static string Field(string? value) =>
        value is null ? "n" : "b" + Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    /// <summary>
    /// Runs <see cref="CheckScript"/> in Windows PowerShell 5.1 with the source and the cases in its environment, and without
    /// the module path this process may carry (one inherited from PowerShell 7 would make <c>Add-Type</c> go missing).
    /// </summary>
    /// <param name="source">The stripped helper source.</param>
    /// <param name="cases">The cases, one per line.</param>
    /// <returns>The exit code and everything written to the two output streams.</returns>
    /// <exception cref="InvalidOperationException">Windows PowerShell did not start.</exception>
    private static async Task<(int ExitCode, string Output, string Errors)> RunCheckScriptAsync(string source, string cases)
    {
        var info = new ProcessStartInfo(
            ScriptUpdateInstaller.DefaultPowerShellPath,
            "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(CheckScript)))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory,
        };
        info.Environment.Remove(ScriptUpdateInstaller.ModulePathVariable);
        info.Environment["BC_TEST_SOURCE"] = source;
        info.Environment["BC_TEST_CASES"] = cases;

        using var process = Process.Start(info) ?? throw new InvalidOperationException("Windows PowerShell did not start.");
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var errors = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(ScriptWait);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
        {
            // A compile that hangs must not outlive the test: the PowerShell is ended, and the test fails with what it said.
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // It ended between the deadline and the kill: nothing is left to end.
            }

            Assert.Fail($"Windows PowerShell did not answer within {ScriptWait.TotalSeconds} s.");
        }

        return (process.ExitCode, await output, await errors);
    }
}
