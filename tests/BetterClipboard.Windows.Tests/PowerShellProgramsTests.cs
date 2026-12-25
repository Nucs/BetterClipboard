using System.ComponentModel;
using System.Diagnostics;
using BetterClipboard.Windows.Updates;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Tests for which PowerShells BetterClipboard tries for its scripts, in which order, and when it goes on to the next one
/// (<see cref="PowerShellPrograms"/>, CLAUDE.md §2.91). The programs are files in a scratch folder, and what is started is
/// <c>cmd.exe</c> under the name a test gives it.
/// </summary>
public sealed class PowerShellProgramsTests : IDisposable
{
    /// <summary><c>ERROR_CANCELLED</c>: the consent prompt was declined.</summary>
    private const int Cancelled = 1223;

    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "BetterClipboard.Tests", $"shells {Guid.NewGuid():N}")).FullName;

    /// <summary>Removes the scratch folder.</summary>
    public void Dispose()
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file still in use on a slow machine; the temp folder is cleaned by Windows eventually.
        }
    }

    /// <summary>
    /// Windows PowerShell comes first, there or not; then PowerShell 7 from Program Files, the newest first and previews
    /// last; then the ones the PATH names (from the Store, a zip, a package manager), each once. An entry may be quoted,
    /// empty, of another folder or relative; the last is not looked up.
    /// </summary>
    [Fact]
    public void Find_WindowsPowerShellFirst_ThenTheNewestOther()
    {
        var windows = Path.Combine(root, "System32", "powershell.exe");
        var programFiles = Path.Combine(root, "Program Files");
        foreach (var version in (string[])["7", "10", "7-preview", "6", "8-preview"])
        {
            Make("Program Files", "PowerShell", version);
        }

        Directory.CreateDirectory(Path.Combine(programFiles, "PowerShell", "Modules"));
        var quoted = Make("with quotes");
        var zip = Make("zip");
        var path = $"\"{Path.GetDirectoryName(quoted)}\";;relative\\folder; {Path.Combine(programFiles, "PowerShell", "7")} ;{Path.Combine(root, "nothing here")};.;{Path.GetDirectoryName(zip)}\\;C:";

        string[] installed = [.. ((string[])["10", "7", "6", "8-preview", "7-preview"]).Select(version => Path.Combine(programFiles, "PowerShell", version, "pwsh.exe"))];
        Assert.Equal([windows, .. installed, quoted, zip], PowerShellPrograms.Find(windows, programFiles, path));

        // For a script that will run as administrator, nothing from a folder the user may write to.
        Assert.Equal([windows, .. installed], PowerShellPrograms.Find(windows, programFiles, searchPath: null));
    }

    /// <summary>A PC without PowerShell 7, as most are, has Windows PowerShell alone.</summary>
    /// <param name="searchPath">The PATH.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@";;C:\BC-TEST nowhere;\\?\;|<>")]
    public void Find_WithoutPowerShell7_IsWindowsPowerShellAlone(string? searchPath) =>
        Assert.Equal([@"C:\BC-TEST\powershell.exe"], PowerShellPrograms.Find(@"C:\BC-TEST\powershell.exe", Path.Combine(root, "no program files"), searchPath));

    /// <summary>On a real PC: the known place first, everything else is there, and an administrator's list stays in Program Files.</summary>
    [Fact]
    public void Find_OnThisPc()
    {
        var programs = PowerShellPrograms.Find(asAdministrator: false);
        Assert.Equal(ScriptUpdateInstaller.DefaultPowerShellPath, programs[0]);
        Assert.All(programs.Skip(1), program => Assert.True(File.Exists(program)));
        Assert.All(programs.Skip(1), program => Assert.Equal("pwsh.exe", Path.GetFileName(program), ignoreCase: true));

        var protectedFolder = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + @"\";
        Assert.All(PowerShellPrograms.Find(asAdministrator: true).Skip(1), program => Assert.StartsWith(protectedFolder, program, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The first one that is there and starts is used, and none after it; the finding was that the second one was never
    /// tried.
    /// </summary>
    /// <param name="first">The first program: <c>good</c>, <c>missing</c> or <c>broken</c> (a file that is no program).</param>
    /// <param name="exitCode">The exit code of the one that ran: 1 for the first, 2 for the second.</param>
    [Theory]
    [InlineData("good", 1)]
    [InlineData("missing", 2)]
    [InlineData("broken", 2)]
    public void Start_TheFirstThatStarts(string first, int exitCode)
    {
        string[] programs = [Program("first", first), Program("second", "good"), Program("third", "good")];
        var described = new List<string>();

        using var process = PowerShellPrograms.Start(programs, program =>
        {
            described.Add(program);
            return new ProcessStartInfo(program, $"/d /c exit {Array.IndexOf(programs, program) + 1}") { UseShellExecute = false, CreateNoWindow = true };
        })!;
        process.WaitForExit();

        Assert.Equal(exitCode, process.ExitCode);
        Assert.Equal(programs[exitCode - 1], described[^1]);
        Assert.DoesNotContain(programs.Where((program, index) => index >= exitCode), described.Contains);
    }

    /// <summary>When none starts, the failure is the first one's; when none is there, it names the first one's place.</summary>
    [Fact]
    public void Start_None_SaysWhatIsWrongWithTheFirst()
    {
        string[] broken = [Program("first", "broken"), Program("second", "missing"), Program("third", "broken")];
        var refused = Assert.Throws<Win32Exception>(() => PowerShellPrograms.Start(broken, Describe));
        Assert.Contains("first", refused.Message, StringComparison.Ordinal);

        string[] missing = [Program("fourth", "missing"), Program("fifth", "missing")];
        var gone = Assert.Throws<FileNotFoundException>(() => PowerShellPrograms.Start(missing, Describe));
        Assert.Equal(missing[0], gone.FileName);
    }

    /// <summary>A declined consent prompt is the user's answer: nobody asks again for the next PowerShell.</summary>
    /// <exception cref="Win32Exception">Never out of the test: what Windows reports for a declined prompt.</exception>
    [Fact]
    public void Start_ADeclinedPrompt_IsNotAskedAgain()
    {
        string[] programs = [Program("first", "good"), Program("second", "good")];
        int asked = 0;

        var declined = Assert.Throws<Win32Exception>(() => PowerShellPrograms.Start(programs, _ =>
        {
            asked++;
            throw new Win32Exception(Cancelled);
        }));

        Assert.Equal(Cancelled, declined.NativeErrorCode);
        Assert.Equal(1, asked);
    }

    /// <summary>A plain start of a program, for the cases where none may start.</summary>
    /// <param name="program">The program.</param>
    /// <returns>The start information.</returns>
    private static ProcessStartInfo Describe(string program) => new(program) { UseShellExecute = false, CreateNoWindow = true };

    /// <summary>Makes a file named like PowerShell 7's program.</summary>
    /// <param name="folders">Its folder, below the scratch folder.</param>
    /// <returns>Its full path.</returns>
    private string Make(params string[] folders)
    {
        var path = Path.Combine([root, .. folders, "pwsh.exe"]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "BC-TEST");
        return path;
    }

    /// <summary>Makes a program that stands in for a PowerShell.</summary>
    /// <param name="name">Its name, without the extension.</param>
    /// <param name="kind"><c>good</c> (a copy of <c>cmd.exe</c>), <c>broken</c> (a file that is no program) or <c>missing</c>.</param>
    /// <returns>Its full path.</returns>
    private string Program(string name, string kind)
    {
        var path = Path.Combine(root, name + ".exe");
        if (kind == "good")
        {
            File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), path);
        }
        else if (kind == "broken")
        {
            File.WriteAllText(path, "BC-TEST");
        }

        return path;
    }
}
