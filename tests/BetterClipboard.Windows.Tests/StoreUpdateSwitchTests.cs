using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BetterClipboard.Core;
using BetterClipboard.Core.Updates;
using BetterClipboard.Windows.Diagnostics;
using BetterClipboard.Windows.Packaging;
using BetterClipboard.Windows.Updates;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// What the Store update switch's tests share (CLAUDE.md §2.47): a package family and full name no package has, the arguments
/// a switch from that name would start the new version with, the helper's source as it travels, the cases both sides'
/// checks are held to, and the repository's files.
/// </summary>
/// <remarks>
/// Never the real family (<c>Nucs.BetterClipboard_mgez7y7xa0my4</c>) or the installed copy's single-instance lock
/// (<c>Local\BetterClipboard.Instance</c>): a live test that met either could end or restart the owner's installed
/// BetterClipboard. Every live setup is a dry run for the same reason, so no test ever activates anything.
/// </remarks>
internal static class StoreUpdateTestData
{
    /// <summary>
    /// A package family name no package has: the helper finds no process of it to wait for, and a dry run's activation names
    /// nothing that exists.
    /// </summary>
    public const string Family = "BetterClipboard.Tests_0000000000000";

    /// <summary>A package full name of <see cref="Family"/> (never installed either), the version a switch would start from.</summary>
    public const string FromFullName = "BetterClipboard.Tests_1.0.0.0_x64__0000000000000";

    /// <summary>The helper's log file name, the one most path cases end in.</summary>
    public const string LogFile = StoreUpdateSwitch.LogFileName;

    /// <summary>The arguments a first switch from <see cref="FromFullName"/> starts the new version with.</summary>
    public static readonly string Args = StoreUpdateRestart.ArgumentsFor(FromFullName, 1, 0u);

    /// <summary>
    /// Paths with the answer <see cref="StoreUpdateSwitchSetup.IsFullPath"/> must give: the shapes a real data folder has, the
    /// edges of its length rules, and every shape the two .NET versions normalize differently (a <c>/</c>, an 8.3 short name,
    /// trailing dots and blanks) or that is no full drive path at all. The live tests hand the same cases to the helper in
    /// Windows PowerShell 5.1, which must accept every path the app accepts.
    /// </summary>
    /// <remarks>
    /// Two cases for the <c>~</c>: <c>PROGRA~1</c> exists on most PCs, and .NET 10's own <c>GetFullPath</c> expands it, so
    /// that case alone would pass even without the rule; <c>BCTEST~1</c> exists nowhere, nothing expands it, and only the
    /// rule refuses it (a mutation check found the first case alone left the rule untested).
    /// </remarks>
    public static readonly IReadOnlyList<(string Label, string Path, string FileName, bool Accepted)> FullPathCases =
    [
        ("the app's own shape", @"C:\bc-test-data\logs\betterclipboard-store-update.log", LogFile, true),
        ("a lowercase drive", @"c:\bc-test-data\logs\betterclipboard-store-update.log", LogFile, true),
        ("the name in another case", @"C:\bc-test-data\logs\BetterClipboard-Store-Update.LOG", LogFile, true),
        ("spaces inside names", @"C:\Users\Some One\App Data\betterclipboard-store-update.log", LogFile, true),
        ("letters beyond ASCII", "C:\\Donn\u00E9es\\Ma\u00EEtre\\betterclipboard-store-update.log", LogFile, true),
        ("259 characters", @"C:\" + new string('a', 223) + @"\betterclipboard-store-update.log", LogFile, true),
        ("a 255-character name", @"C:\" + new string('b', 255), new string('b', 255), true),
        ("260 characters", @"C:\" + new string('a', 224) + @"\betterclipboard-store-update.log", LogFile, false),
        ("a 256-character name", @"C:\" + new string('b', 256), new string('b', 256), false),
        ("a forward slash", @"C:\bc-test-data/logs\betterclipboard-store-update.log", LogFile, false),
        ("an 8.3 short name", @"C:\PROGRA~1\bc-test-data\betterclipboard-store-update.log", LogFile, false),
        ("a tilde in a name no short name expands", @"C:\bc-test-data\BCTEST~1\betterclipboard-store-update.log", LogFile, false),
        ("a quote", "C:\\bc\"test\\betterclipboard-store-update.log", LogFile, false),
        ("a less-than sign", @"C:\bc<test\betterclipboard-store-update.log", LogFile, false),
        ("a greater-than sign", @"C:\bc>test\betterclipboard-store-update.log", LogFile, false),
        ("a pipe", @"C:\bc|test\betterclipboard-store-update.log", LogFile, false),
        ("an asterisk", @"C:\bc*test\betterclipboard-store-update.log", LogFile, false),
        ("a question mark", @"C:\bc?test\betterclipboard-store-update.log", LogFile, false),
        ("a tab", "C:\\bc\ttest\\betterclipboard-store-update.log", LogFile, false),
        ("a colon after the drive", @"C:\bc:test\betterclipboard-store-update.log", LogFile, false),
        ("a relative path", @"bc-test-data\logs\betterclipboard-store-update.log", LogFile, false),
        ("a UNC path", @"\\server\share\betterclipboard-store-update.log", LogFile, false),
        ("a device path", @"\\?\C:\bc-test-data\betterclipboard-store-update.log", LogFile, false),
        ("a drive-relative path", @"C:betterclipboard-store-update.log", LogFile, false),
        ("a dot folder", @"C:\bc-test-data\.\betterclipboard-store-update.log", LogFile, false),
        ("a dot-dot folder", @"C:\bc-test-data\..\betterclipboard-store-update.log", LogFile, false),
        ("a folder ending in a dot", @"C:\bc-test-data.\betterclipboard-store-update.log", LogFile, false),
        ("a folder starting with a space", @"C:\ bc-test-data\betterclipboard-store-update.log", LogFile, false),
        ("a folder ending in a space", @"C:\bc-test-data \betterclipboard-store-update.log", LogFile, false),
        ("an empty folder name", @"C:\bc-test-data\\betterclipboard-store-update.log", LogFile, false),
        ("a trailing backslash", @"C:\bc-test-data\betterclipboard-store-update.log\", LogFile, false),
        ("another file name", @"C:\bc-test-data\logs\other.log", LogFile, false),
        ("a digit for a drive", @"1:\bc-test-data\betterclipboard-store-update.log", LogFile, false),
        ("only a drive", @"C:\", LogFile, false),
        ("nothing", string.Empty, LogFile, false),
    ];

    /// <summary>
    /// Labels of <see cref="FullPathCases"/> the helper must refuse by its own check too: a log it would write somewhere else
    /// (another name, a relative or drive-relative path, nothing) or past the .NET Framework's 259 characters. The app refuses
    /// more than these; the helper's answer to the rest is not part of its contract.
    /// </summary>
    public static readonly IReadOnlySet<string> HelperRefuses = new HashSet<string>(StringComparer.Ordinal)
    {
        "260 characters",
        "a relative path",
        "a drive-relative path",
        "another file name",
        "nothing",
    };

    /// <summary>
    /// Values for the shared character check (<see cref="StoreUpdateSwitchSetup.IsSafe"/>, the helper's <c>IsSafe</c>), with the
    /// answer both must give: the length limit's edge, characters outside ASCII, and the extra characters each caller allows.
    /// </summary>
    public static readonly IReadOnlyList<(string? Text, int MaxLength, string Extra, bool Safe)> SafeCases =
    [
        ("abc", 3, string.Empty, true),
        ("abcd", 3, string.Empty, false),
        ("a b", 10, string.Empty, false),
        ("a b", 10, " ", true),
        ("a_b.c-d", 10, "._-", true),
        ("a_b", 10, ".-", false),
        ("Az09", 4, string.Empty, true),
        (string.Empty, 10, string.Empty, false),
        (null, 10, string.Empty, false),
        ("\u00E9", 10, string.Empty, false),
        ("\u0661", 10, string.Empty, false),
        ("a\"b", 10, "._- ", false),
        ("a\\b", 10, "._-", false),
    ];

    /// <summary>
    /// Values for the AUMID check (<see cref="StoreUpdateSwitchSetup.IsAppUserModelId"/>, the helper's <c>IsAppUserModelId</c>):
    /// exactly one <c>!</c> with something on both sides, safe characters only, at most 200 characters.
    /// </summary>
    public static readonly IReadOnlyList<(string? Text, bool Valid)> AumidCases =
    [
        (Family + "!App", true),
        ("a!b", true),
        ("!App", false),
        (Family + "!", false),
        (Family + "!App!X", false),
        (Family, false),
        ("Better Clipboard!App", false),
        (new string('a', 196) + "!App", true),
        (new string('a', 197) + "!App", false),
        (string.Empty, false),
        (null, false),
    ];

    /// <summary>
    /// Values for the kernel object name check (<see cref="StoreUpdateSwitchSetup.IsLocalName"/>, the helper's
    /// <c>IsLocalName</c>): <c>Local\</c> in that case, then a safe name of at most 200 characters.
    /// </summary>
    public static readonly IReadOnlyList<(string Text, bool Valid)> LocalNameCases =
    [
        (@"Local\BetterClipboard.Instance", true),
        (@"Local\BetterClipboard.dir-0123abcd.Instance", true),
        (@"Local\" + new string('a', 200), true),
        (@"Local\" + new string('a', 201), false),
        (@"local\BetterClipboard.Instance", false),
        (@"Global\BetterClipboard.Instance", false),
        (@"Local\a\b", false),
        (@"Local\a b", false),
        (@"Local\", false),
        ("BetterClipboard.Instance", false),
    ];

    /// <summary>A setup for paths no test creates (<c>C:\bc-test-data</c>), for the checks that start nothing.</summary>
    /// <returns>The setup, naming this process (its id and start time) as the app.</returns>
    public static StoreUpdateSwitchSetup OfflineSetup() =>
        StoreUpdateSwitchSetup.For(new AppPaths(@"C:\bc-test-data"), Family, Args);

    /// <summary>The helper's source as the switch hands it over: read from the assembly's resource, then stripped.</summary>
    /// <returns>The stripped source.</returns>
    public static string StrippedSource() => StoreUpdateSwitch.StripSource(StoreUpdateSwitch.ReadHelperSource());

    /// <summary>
    /// A file of the repository, found by walking up from the test binaries to the folder that holds the solution: for the
    /// checks that compare the app with files it does not embed (the package manifest, the central package versions).
    /// </summary>
    /// <param name="relativePath">The file's path under the repository's root.</param>
    /// <returns>Its full path, or <see langword="null"/> when the tests do not run from a checkout or the file is not there.</returns>
    public static string? FindRepositoryFile(string relativePath)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                string path = Path.Combine(folder.FullName, relativePath);
                return File.Exists(path) ? path : null;
            }
        }

        return null;
    }
}

/// <summary>
/// The Microsoft Store edition's update switch, without starting anything (CLAUDE.md §2.47): the contract between the app and
/// the helper it hands to Windows PowerShell (exit codes, variables, waits, file names), the helper's source as it travels
/// (stripped, small enough for one environment variable, C# 5), the PowerShell bootstrap and its arguments, and every check of
/// <see cref="StoreUpdateSwitchSetup"/>. The real helper in the real Windows PowerShell is <see cref="StoreUpdateSwitchLiveTests"/>.
/// </summary>
/// <remarks>
/// Both halves of the contract live in this repository but in two languages and two runtimes: the helper is never compiled into
/// the app, so the compiler cannot tell when one side changes a number or a name. These tests read the helper's source and
/// compare, so such a change fails here instead of making a real switch misread its helper.
/// </remarks>
public sealed class StoreUpdateSwitchTests
{
    /// <summary>
    /// Spellings of C# 6 and later that the .NET Framework's compiler (C# 5) refuses, or that the stripping would change:
    /// <c>=&gt;</c> (an expression body; the helper uses no lambda either), <c>?.</c> and <c>?[</c>, interpolated strings,
    /// verbatim strings (they may span lines, which trimming would alter), <c>nameof</c>, <c>out var</c>, exception filters and
    /// <c>using static</c>. Windows PowerShell's own compile is the real guard; this one also runs where PowerShell is missing.
    /// </summary>
    private static readonly string[] NewerSyntax = ["=>", "?.", "?[", "$\"", "@\"", "nameof(", "out var ", " when (", "using static "];

    /// <summary>
    /// The namespaces the helper may use: all of them in mscorlib and System.dll, the only assemblies Windows PowerShell 5.1's
    /// <c>Add-Type</c> references without being told.
    /// </summary>
    private static readonly string[] HelperNamespaces =
    [
        "Microsoft.Win32.SafeHandles", "System", "System.Collections.Generic", "System.Diagnostics", "System.Globalization",
        "System.IO", "System.Runtime.InteropServices", "System.Text", "System.Threading",
    ];

    /// <summary>
    /// The malformed members <see cref="StoreUpdateSwitchSetup.Validate"/> refuses, each with the member its exception must
    /// name (the names <see cref="Break"/> knows).
    /// </summary>
    public static TheoryData<string, string> Malformed => new()
    {
        { "family with a space", nameof(StoreUpdateSwitchSetup.PackageFamilyName) },
        { "family of 65 characters", nameof(StoreUpdateSwitchSetup.PackageFamilyName) },
        { "AUMID of another family", nameof(StoreUpdateSwitchSetup.AppUserModelId) },
        { "AUMID without an application", nameof(StoreUpdateSwitchSetup.AppUserModelId) },
        { "AUMID with two applications", nameof(StoreUpdateSwitchSetup.AppUserModelId) },
        { "arguments with a quote", nameof(StoreUpdateSwitchSetup.Arguments) },
        { "no arguments", nameof(StoreUpdateSwitchSetup.Arguments) },
        { "arguments of 1,025 characters", nameof(StoreUpdateSwitchSetup.Arguments) },
        { "lock in the global namespace", nameof(StoreUpdateSwitchSetup.InstanceLockName) },
        { "lock with a folder", nameof(StoreUpdateSwitchSetup.InstanceLockName) },
        { "relative log", nameof(StoreUpdateSwitchSetup.LogPath) },
        { "log of another name", nameof(StoreUpdateSwitchSetup.LogPath) },
        { "log under a short name", nameof(StoreUpdateSwitchSetup.LogPath) },
        { "marker of another name", nameof(StoreUpdateSwitchSetup.MarkerPath) },
        { "process id 0", nameof(StoreUpdateSwitchSetup.AppProcessId) },
        { "negative process id", nameof(StoreUpdateSwitchSetup.AppProcessId) },
        { "unknown start time", nameof(StoreUpdateSwitchSetup.AppStartTicks) },
        { "unknown dry run", nameof(StoreUpdateSwitchSetup.DryRun) },
        { "relative PowerShell", nameof(StoreUpdateSwitchSetup.PowerShellPath) },
        { "no PowerShell", nameof(StoreUpdateSwitchSetup.PowerShellPath) },
    };

    /// <summary>Every case of <see cref="StoreUpdateTestData.FullPathCases"/>, as theory rows.</summary>
    public static TheoryData<string, string, string, bool> FullPaths
    {
        get
        {
            var rows = new TheoryData<string, string, string, bool>();
            foreach (var (label, path, fileName, accepted) in StoreUpdateTestData.FullPathCases)
            {
                rows.Add(label, path, fileName, accepted);
            }

            return rows;
        }
    }

    /// <summary>
    /// Every exit code the app knows is the helper's constant of the same name and value, and the helper declares no other: a
    /// helper that renumbered one would otherwise be misread by the app (a "not switched" read as "activated").
    /// </summary>
    [Fact]
    public void ExitCodes_AreTheHelpersConstants()
    {
        var constants = Regex.Matches(StoreUpdateTestData.StrippedSource(), @"^public const int (\w+) = (-?\d+);$", RegexOptions.Multiline)
            .ToDictionary(match => match.Groups[1].Value, match => int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));

        Assert.Equal(Enum.GetNames<StoreUpdateHelperExit>().Order(StringComparer.Ordinal), constants.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, value) in constants)
        {
            Assert.Equal((int)Enum.Parse<StoreUpdateHelperExit>(name), value);
        }
    }

    /// <summary>
    /// The numbers and names both sides spell on their own agree: the helper waits for go exactly as long as the app believes
    /// (and the app stops saying go well before), and the variable prefix, the log's and the marker's file names and the
    /// longest path are the same on both sides. A drift in any of them would make a real switch wait for nobody, or write where
    /// nobody reads.
    /// </summary>
    [Fact]
    public void SharedConstants_AgreeWithTheHelper()
    {
        string source = StoreUpdateTestData.StrippedSource();
        Assert.Contains($"private const int GoWait = {(int)StoreUpdateSwitch.HelperGoWait.TotalMilliseconds};", source);
        Assert.True(StoreUpdateSwitch.GoDeadline < StoreUpdateSwitch.HelperGoWait, "the app must stop saying go before the helper stops listening");
        Assert.True(StoreUpdateSwitch.HelperGoWait - StoreUpdateSwitch.GoDeadline >= TimeSpan.FromSeconds(10), "the margin between the two waits is too thin for a busy PC");
        Assert.Contains($"private const string Prefix = \"{StoreUpdateSwitch.VariablePrefix}\";", source);
        Assert.Contains($"private const string LogFileName = \"{StoreUpdateSwitch.LogFileName}\";", source);
        Assert.Contains($"private const string MarkerFileName = \"{StoreUpdateMarker.FileName}\";", source);
        Assert.Contains($"path.Length > {StoreUpdateSwitchSetup.MaxPathLength}", source);
        Assert.Contains($"'{StoreUpdateSwitch.LogFileName}'", StoreUpdateSwitch.Bootstrap);
    }

    /// <summary>
    /// The app sets exactly the variables the helper and its bootstrap read, no fewer (the helper would refuse the setup) and no
    /// more (a variable nobody reads is a contract nobody keeps).
    /// </summary>
    [Fact]
    public void Variables_AreExactlyTheOnesTheHelperReads()
    {
        string prefix = StoreUpdateSwitch.VariablePrefix;
        var read = Regex.Matches(StoreUpdateTestData.StrippedSource(), @"Read\(""([A-Z]+)""\)")
            .Select(match => prefix + match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        // The bootstrap reads the source itself (the helper cannot read the text it is compiled from) and the log's path for
        // its one line when the compile fails.
        read.Add(prefix + "SOURCE");
        Assert.Contains($"$env:{prefix}SOURCE", StoreUpdateSwitch.Bootstrap);
        Assert.Contains($"$env:{prefix}LOG", StoreUpdateSwitch.Bootstrap);

        var given = StoreUpdateSwitch.BuildEnvironment(StoreUpdateTestData.OfflineSetup(), "source", @"Local\r", @"Local\g", @"Local\c")
            .Keys.Where(name => name.StartsWith(prefix, StringComparison.Ordinal));
        Assert.Equal(read.Order(StringComparer.Ordinal), given.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The source as it travels fits one environment variable and is C# 5 for the .NET Framework's compiler: only code lines,
    /// trimmed, with no comment and no blank line left, no syntax newer than C# 5, and only namespaces of mscorlib and System.dll.
    /// </summary>
    [Fact]
    public void StrippedSource_FitsOneVariable_AsCSharp5()
    {
        string stripped = StoreUpdateTestData.StrippedSource();
        Assert.True(stripped.Length <= StoreUpdateSwitch.MaxSourceLength, $"the stripped helper has {stripped.Length} characters");
        Assert.False(stripped.Contains('\r', StringComparison.Ordinal), "a carriage return survived the stripping");
        foreach (string line in stripped.Split('\n'))
        {
            Assert.NotEmpty(line);
            Assert.False(line.StartsWith("//", StringComparison.Ordinal), $"a comment line was kept: {line}");
            Assert.Equal(line.Trim(), line);
        }

        foreach (string spelling in NewerSyntax)
        {
            Assert.False(stripped.Contains(spelling, StringComparison.Ordinal), $"the helper uses '{spelling}', which C# 5 refuses");
        }

        Assert.DoesNotMatch(@"\{\s*get;[^}]*\}\s*=", stripped);
        var usings = Regex.Matches(stripped, @"^using ([\w.]+);$", RegexOptions.Multiline).Select(match => match.Groups[1].Value);
        Assert.Equal(HelperNamespaces.Order(StringComparer.Ordinal), usings.Order(StringComparer.Ordinal));
        Assert.Contains("namespace BetterClipboardStoreUpdate", stripped);
        Assert.Contains("public static class Helper", stripped);
        Assert.Contains("public static int Run()", stripped);
    }

    /// <summary>
    /// The embedded resource is the repository's helper, and the helper is not compiled into the app (the project file removes
    /// it from the compile): the app carries the source only, so the switch's helper never runs with the app's identity.
    /// </summary>
    [Fact]
    public void EmbeddedSource_IsTheRepositorysHelper_AndNotCompiledIn()
    {
        Assert.Null(typeof(StoreUpdateSwitch).Assembly.GetType("BetterClipboardStoreUpdate.Helper"));
        string? file = StoreUpdateTestData.FindRepositoryFile(Path.Combine("src", "BetterClipboard.Windows", "Packaging", "StoreUpdateHelper.cs"));
        Assert.SkipWhen(file is null, "The tests do not run from a checkout of the repository, so there is no helper source to compare.");
        Assert.Equal(StoreUpdateSwitch.StripSource(File.ReadAllText(file)), StoreUpdateTestData.StrippedSource());
    }

    /// <summary>
    /// Stripping keeps code lines only, trimmed and joined with line feeds (a comment after code stays: it is code to the
    /// compiler), and refuses a result one character longer than an environment variable holds.
    /// </summary>
    [Fact]
    public void StripSource_KeepsCodeLinesOnly_WithinTheLimit()
    {
        Assert.Equal("a\nb", StoreUpdateSwitch.StripSource("  a  \r\n// c\r\n\r\n  b\n"));
        Assert.Equal("x // y", StoreUpdateSwitch.StripSource("    x // y\r\n    /// <summary>doc</summary>\r\n"));
        Assert.Equal(string.Empty, StoreUpdateSwitch.StripSource("// only a comment\r\n\r\n"));

        string longest = new('x', StoreUpdateSwitch.MaxSourceLength);
        Assert.Equal(longest, StoreUpdateSwitch.StripSource(longest));
        Assert.Throws<InvalidOperationException>(() => StoreUpdateSwitch.StripSource(longest + "x"));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateSwitch.StripSource(null!));
    }

    /// <summary>
    /// Windows PowerShell gets no logo, no profile, no prompt and no execution policy, and the bootstrap as UTF-16 in Base64:
    /// nothing of the command needs quoting, and the decoded command is the bootstrap to the character.
    /// </summary>
    [Fact]
    public void Arguments_CarryTheBootstrapEncoded()
    {
        const string Prefix = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand ";
        string arguments = StoreUpdateSwitch.BuildArguments();
        Assert.StartsWith(Prefix, arguments, StringComparison.Ordinal);
        Assert.Equal(StoreUpdateSwitch.Bootstrap, Encoding.Unicode.GetString(Convert.FromBase64String(arguments[Prefix.Length..])));
    }

    /// <summary>
    /// The bootstrap ends only with the two codes the helper reserves for it (the compile failed, the helper threw) or with the
    /// helper's own answer, compiles with warnings ignored (a future compiler's warning must not stop a real switch), and writes
    /// its one line only into the helper's log.
    /// </summary>
    [Fact]
    public void Bootstrap_ExitsWithTheReservedCodesOrTheHelpers()
    {
        string bootstrap = StoreUpdateSwitch.Bootstrap;
        var exits = Regex.Matches(bootstrap, @"\bexit (\d+)").Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
        Assert.Equal(new[] { (int)StoreUpdateHelperExit.SetupFailed, (int)StoreUpdateHelperExit.Failed }, exits.Order());
        Assert.Contains("exit $code", bootstrap);
        Assert.Contains("[BetterClipboardStoreUpdate.Helper]::Run()", bootstrap);
        Assert.Contains("-IgnoreWarnings", bootstrap);
        Assert.Contains(" ERR The helper could not be set up: ", bootstrap);
    }

    /// <summary>
    /// The helper's environment holds every member of the setup under its variable (names in any case), the numbers in
    /// invariant digits, and Windows PowerShell's own two module folders, so a PowerShell 7 module path the app inherited can
    /// never make <c>Add-Type</c> go missing.
    /// </summary>
    [Fact]
    public void Environment_HoldsTheWholeSetup()
    {
        var setup = StoreUpdateTestData.OfflineSetup() with
        {
            AppProcessId = 1234567,
            AppStartTicks = 638_000_000_000_000_001,
            DryRun = StoreUpdateDryRun.Marker,
        };
        var environment = StoreUpdateSwitch.BuildEnvironment(setup, "SOURCE TEXT", @"Local\r", @"Local\g", @"Local\c");
        string prefix = StoreUpdateSwitch.VariablePrefix;

        Assert.Equal(14, environment.Count);
        Assert.Equal(setup.LogPath, environment[prefix + "LOG"]);
        Assert.Equal(setup.AppUserModelId, environment[prefix + "AUMID"]);
        Assert.Equal(setup.Arguments, environment[prefix + "ARGS"]);
        Assert.Equal(@"Local\r", environment[prefix + "READY"]);
        Assert.Equal(@"Local\g", environment[prefix + "GO"]);
        Assert.Equal(@"Local\c", environment[prefix + "CANCEL"]);
        Assert.Equal(setup.PackageFamilyName, environment[prefix + "FAMILY"]);
        Assert.Equal(setup.InstanceLockName, environment[prefix + "MUTEX"]);
        Assert.Equal("1234567", environment[prefix + "PID"]);
        Assert.Equal("638000000000000001", environment[prefix + "TICKS"]);
        Assert.Equal("marker", environment[prefix + "DRYRUN"]);
        Assert.Equal(setup.MarkerPath, environment[prefix + "MARKER"]);
        Assert.Equal("SOURCE TEXT", environment[prefix + "SOURCE"]);
        Assert.Equal(setup.LogPath, environment[(prefix + "Log").ToLowerInvariant()]);

        string modules = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsPowerShell", "Modules")
            + ";" + Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "Modules");
        Assert.Equal(modules, environment[ScriptUpdateInstaller.ModulePathVariable]);
    }

    /// <summary>
    /// Each dry-run mode reaches the helper as its word, and the real switch as an empty value: a <c>DRYRUN</c> variable a test
    /// left in the environment can never turn a real switch into a dry run, or a dry run into a real one.
    /// </summary>
    /// <param name="dryRun">The setup's mode.</param>
    /// <param name="expected">The variable's value.</param>
    [Theory]
    [InlineData(StoreUpdateDryRun.None, "")]
    [InlineData(StoreUpdateDryRun.Activate, "activate")]
    [InlineData(StoreUpdateDryRun.Marker, "marker")]
    public void Environment_NamesTheDryRun(StoreUpdateDryRun dryRun, string expected)
    {
        var environment = StoreUpdateSwitch.BuildEnvironment(StoreUpdateTestData.OfflineSetup() with { DryRun = dryRun }, "s", @"Local\r", @"Local\g", @"Local\c");
        Assert.Equal(expected, environment[StoreUpdateSwitch.VariablePrefix + "DRYRUN"]);
    }

    /// <summary>
    /// A setup for a data folder names the package's AUMID, the helper's log in the log folder, the marker in the data folder
    /// and that folder's own single-instance lock (an isolated instance's here, never the installed copy's), and this process
    /// as the app; by default it is a real switch through Windows PowerShell 5.1, and it passes its own check.
    /// </summary>
    [Fact]
    public void For_FillsEveryMember()
    {
        var paths = new AppPaths(@"C:\bc-test-data");
        var setup = StoreUpdateSwitchSetup.For(paths, StoreUpdateTestData.Family, StoreUpdateTestData.Args);

        Assert.Equal(StoreUpdateTestData.Family + "!App", setup.AppUserModelId);
        Assert.Equal(StoreUpdateTestData.Family, setup.PackageFamilyName);
        Assert.Equal(StoreUpdateTestData.Args, setup.Arguments);
        Assert.Equal(@"C:\bc-test-data\logs\betterclipboard-store-update.log", setup.LogPath);
        Assert.Equal(@"C:\bc-test-data\store-update.start", setup.MarkerPath);
        Assert.Equal(paths.InstanceLockName, setup.InstanceLockName);
        Assert.NotEqual(@"Local\BetterClipboard.Instance", setup.InstanceLockName);
        Assert.Equal(Environment.ProcessId, setup.AppProcessId);
        Assert.Equal(WatchedProcess.CurrentStartTicks(), setup.AppStartTicks);
        Assert.Equal(StoreUpdateDryRun.None, setup.DryRun);
        Assert.Equal(ScriptUpdateInstaller.DefaultPowerShellPath, setup.PowerShellPath);
        Assert.Null(Record.Exception(setup.Validate));

        Assert.Throws<ArgumentNullException>(() => StoreUpdateSwitchSetup.For(null!, StoreUpdateTestData.Family, StoreUpdateTestData.Args));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateSwitchSetup.For(paths, null!, StoreUpdateTestData.Args));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateSwitchSetup.For(paths, StoreUpdateTestData.Family, null!));
    }

    /// <summary>
    /// Each malformed member is refused before anything starts, by its name and never by its value (a path names the user's
    /// account, and the message goes to the log).
    /// </summary>
    /// <param name="change">Which member is broken, and how (see <see cref="Break"/>).</param>
    /// <param name="member">The member the refusal must name.</param>
    [Theory]
    [MemberData(nameof(Malformed))]
    public void Validate_RefusesEachMalformedMember(string change, string member)
    {
        var setup = Break(StoreUpdateTestData.OfflineSetup(), change);
        var refusal = Assert.Throws<ArgumentException>(setup.Validate);
        Assert.Equal(member, refusal.ParamName);
        Assert.DoesNotContain(@":\", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An AUMID whose family differs from the setup's only in letter case passes: Windows compares package names without regard
    /// to case, and so does the check.
    /// </summary>
    [Fact]
    public void Validate_TakesTheFamilyInAnyCase()
    {
        var setup = StoreUpdateTestData.OfflineSetup() with { AppUserModelId = StoreUpdateTestData.Family.ToUpperInvariant() + "!App" };
        Assert.Null(Record.Exception(setup.Validate));
    }

    /// <summary>
    /// A path passes only when it is a full drive path to the named file that .NET 10 and the .NET Framework both take as
    /// written (see <see cref="StoreUpdateTestData.FullPathCases"/>).
    /// </summary>
    /// <param name="label">What the case shows.</param>
    /// <param name="path">The path.</param>
    /// <param name="fileName">The file name it must end in.</param>
    /// <param name="accepted">Whether it passes.</param>
    [Theory]
    [MemberData(nameof(FullPaths))]
    public void IsFullPath_TakesOnlyPathsBothRuntimesAgreeOn(string label, string path, string fileName, bool accepted)
    {
        Assert.True(accepted == StoreUpdateSwitchSetup.IsFullPath(path, fileName), $"{label}: expected {(accepted ? "accepted" : "refused")}");
        Assert.False(StoreUpdateSwitchSetup.IsFullPath(null, fileName));
    }

    /// <summary>
    /// The shared character checks give the answers the helper's own copies give (the live tests ask those in Windows
    /// PowerShell): the length edges, characters outside ASCII, and only the extra characters each caller allows.
    /// </summary>
    [Fact]
    public void CharacterChecks_GiveTheDocumentedAnswers()
    {
        foreach (var (text, maxLength, extra, safe) in StoreUpdateTestData.SafeCases)
        {
            Assert.True(safe == StoreUpdateSwitchSetup.IsSafe(text, maxLength, extra), $"IsSafe(\"{text}\", {maxLength}, \"{extra}\")");
        }

        foreach (var (text, valid) in StoreUpdateTestData.AumidCases)
        {
            Assert.True(valid == StoreUpdateSwitchSetup.IsAppUserModelId(text), $"IsAppUserModelId(\"{text}\")");
        }

        foreach (var (text, valid) in StoreUpdateTestData.LocalNameCases)
        {
            Assert.True(valid == StoreUpdateSwitchSetup.IsLocalName(text), $"IsLocalName(\"{text}\")");
        }

        Assert.False(StoreUpdateSwitchSetup.IsLocalName(null));
    }

    /// <summary>
    /// <see cref="StoreUpdateSwitch.Start(StoreUpdateSwitchSetup)"/> refuses a missing or malformed setup before it creates
    /// anything, and a PowerShell that cannot be started surfaces as Windows' refusal (the events it made are closed again).
    /// </summary>
    [Fact]
    public void Start_RefusesBeforeAnythingRuns()
    {
        Assert.Throws<ArgumentNullException>(() => StoreUpdateSwitch.Start(null!));
        Assert.Throws<ArgumentException>(() => StoreUpdateSwitch.Start(StoreUpdateTestData.OfflineSetup() with { Arguments = string.Empty }));

        // A dry run, so that even a PowerShell that did start (it cannot: the file is not there) would only log.
        var missing = StoreUpdateTestData.OfflineSetup() with
        {
            PowerShellPath = @"C:\bc-test-data\missing\powershell.exe",
            DryRun = StoreUpdateDryRun.Activate,
        };
        Assert.Throws<Win32Exception>(() => StoreUpdateSwitch.Start(missing));
    }

    /// <summary>
    /// Every exit code has words of its own in the log, and a code nobody answers reads "unknown"; the helper's own words for
    /// its codes are the app's, except for the bootstrap's 5, which the helper never answers itself.
    /// </summary>
    [Fact]
    public void DescribeExit_NamesEveryCode_AsTheHelperDoes()
    {
        var words = Enum.GetValues<StoreUpdateHelperExit>().Select(code => StoreUpdateSwitch.DescribeExit((int)code)).ToList();
        Assert.Equal(words.Count, words.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain("unknown", words);
        Assert.Equal("unknown", StoreUpdateSwitch.DescribeExit(-1));
        Assert.Equal("unknown", StoreUpdateSwitch.DescribeExit(12));
        Assert.Equal("unknown", StoreUpdateSwitch.DescribeExit(99));

        var helperWords = Regex.Matches(StoreUpdateTestData.StrippedSource(), @"^case (\w+): return ""([^""]+)"";$", RegexOptions.Multiline)
            .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value);
        Assert.Equal(Enum.GetValues<StoreUpdateHelperExit>().Length - 1, helperWords.Count);
        Assert.DoesNotContain(nameof(StoreUpdateHelperExit.SetupFailed), helperWords.Keys);
        foreach (var (name, text) in helperWords)
        {
            Assert.Equal(StoreUpdateSwitch.DescribeExit((int)Enum.Parse<StoreUpdateHelperExit>(name)), text);
        }
    }

    /// <summary>A setup in the log names its AUMID, the app's process and the dry-run mode, and no path.</summary>
    [Fact]
    public void SetupDescription_NamesNoPath()
    {
        var setup = StoreUpdateTestData.OfflineSetup() with { AppProcessId = 4321, DryRun = StoreUpdateDryRun.Activate };
        string text = setup.ToString();
        Assert.Contains(setup.AppUserModelId, text);
        Assert.Contains("app process 4321", text);
        Assert.Contains("dry run Activate", text);
        Assert.DoesNotContain("bc-test-data", text);
        Assert.DoesNotContain(@":\", text);
    }

    /// <summary>
    /// The package manifest has exactly the one application the switch activates, under the id the AUMID ends in: renaming it
    /// there alone would make every switch activate an application that does not exist.
    /// </summary>
    [Fact]
    public void Manifest_HasTheApplicationTheAumidNames()
    {
        string? manifest = StoreUpdateTestData.FindRepositoryFile(Path.Combine("packaging", "msix", "Package.appxmanifest"));
        Assert.SkipWhen(manifest is null, "The tests do not run from a checkout of the repository, so there is no package manifest to read.");

        var application = Assert.Single(XDocument.Load(manifest).Descendants(), element => element.Name.LocalName == "Application");
        Assert.Equal(StoreUpdateSwitchSetup.ApplicationId, (string?)application.Attribute("Id"));
        Assert.Equal("BetterClipboard.exe", (string?)application.Attribute("Executable"));
    }

    /// <summary>
    /// The Store's hangs while a PC sleeps (CLAUDE.md §2.82): the package asks Windows to defer an update while
    /// BetterClipboard runs (<c>uap17:UpdateWhileInUse</c> "defer" under <c>Properties</c>), with the <c>uap17</c> prefix
    /// ignorable. Without it, a Store or winget update asks the running copy to close and ends it as hung about 30 s later
    /// when it cannot answer, which a copy Modern Standby keeps suspended never can: the hang the Store's report counts.
    /// Without the ignorable prefix, Windows older than 11 24H2 would refuse to install the package at all.
    /// </summary>
    /// <remarks>
    /// The same rule as <c>tools/release/package-msix.ps1</c>'s <c>Get-ManifestStoreProblems</c>, which refuses a built
    /// package; this test catches the template already, at every test run.
    /// </remarks>
    [Fact]
    public void Manifest_DefersUpdatesWhileTheAppRuns()
    {
        string? manifest = StoreUpdateTestData.FindRepositoryFile(Path.Combine("packaging", "msix", "Package.appxmanifest"));
        Assert.SkipWhen(manifest is null, "The tests do not run from a checkout of the repository, so there is no package manifest to read.");

        XNamespace uap17 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/17";
        var root = XDocument.Load(manifest).Root!;
        var properties = Assert.Single(root.Elements(), element => element.Name.LocalName == "Properties");
        var defer = Assert.Single(properties.Elements(uap17 + "UpdateWhileInUse"));
        Assert.Equal("defer", defer.Value.Trim());

        // The prefix Windows reads is whatever the root binds to the namespace, so it is asked for, not assumed.
        string? prefix = root.GetPrefixOfNamespace(uap17);
        Assert.False(string.IsNullOrEmpty(prefix), "The uap17 namespace has no prefix on the manifest's root.");
        string[] ignorable = ((string?)root.Attribute("IgnorableNamespaces") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains(prefix, ignorable);
    }

    /// <summary>Breaks one member of a valid setup.</summary>
    /// <param name="setup">The valid setup.</param>
    /// <param name="change">Which member, and how (the names <see cref="Malformed"/> uses).</param>
    /// <returns>The broken setup.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="change"/> is not one of the known names.</exception>
    private static StoreUpdateSwitchSetup Break(StoreUpdateSwitchSetup setup, string change) => change switch
    {
        "family with a space" => setup with { PackageFamilyName = "BetterClipboard Tests_0000000000000" },
        "family of 65 characters" => setup with { PackageFamilyName = new string('a', 65) },
        "AUMID of another family" => setup with { AppUserModelId = "Other.App_0000000000000!App" },
        "AUMID without an application" => setup with { AppUserModelId = StoreUpdateTestData.Family + "!" },
        "AUMID with two applications" => setup with { AppUserModelId = StoreUpdateTestData.Family + "!App!X" },
        "arguments with a quote" => setup with { Arguments = StoreUpdateTestData.Args + " \"x\"" },
        "no arguments" => setup with { Arguments = string.Empty },
        "arguments of 1,025 characters" => setup with { Arguments = new string('a', 1025) },
        "lock in the global namespace" => setup with { InstanceLockName = @"Global\BetterClipboard.Tests" },
        "lock with a folder" => setup with { InstanceLockName = @"Local\a\b" },
        "relative log" => setup with { LogPath = @"logs\betterclipboard-store-update.log" },
        "log of another name" => setup with { LogPath = @"C:\bc-test-data\logs\other.log" },
        "log under a short name" => setup with { LogPath = @"C:\PROGRA~1\bc-test-data\logs\betterclipboard-store-update.log" },
        "marker of another name" => setup with { MarkerPath = @"C:\bc-test-data\other.start" },
        "process id 0" => setup with { AppProcessId = 0 },
        "negative process id" => setup with { AppProcessId = -1 },
        "unknown start time" => setup with { AppStartTicks = 0 },
        "unknown dry run" => setup with { DryRun = (StoreUpdateDryRun)99 },
        "relative PowerShell" => setup with { PowerShellPath = "powershell.exe" },
        "no PowerShell" => setup with { PowerShellPath = string.Empty },
        _ => throw new ArgumentOutOfRangeException(nameof(change), change, "Unknown change."),
    };
}
