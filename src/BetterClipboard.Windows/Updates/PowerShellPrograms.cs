using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Updates;

/// <summary>
/// The PowerShells of this PC that can run BetterClipboard's installer script, in the order they are tried: Windows
/// PowerShell 5.1 (<c>powershell.exe</c>), which comes with Windows, then PowerShell 7, a program of its own with a name of
/// its own (<c>pwsh.exe</c>). Use it wherever BetterClipboard starts PowerShell for a script that runs in both.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a second one</b> (CLAUDE.md §2.91). Not every PC has the first: it can be removed or locked away, with PowerShell
/// 7 in its place. Until 0.2.16 only the first was known, so on such a PC the update button said that Windows PowerShell was
/// not found, and the Store edition could not take over from an installed copy.
/// </para>
/// <para>
/// <b>Why the first one first.</b> Every Windows 10 and 11 comes with it in one known place, and PowerShell 7 differs from
/// PC to PC in version and place. The installer is tested in both.
/// </para>
/// <para>
/// Footgun: the second one is for a first one that is <em>missing or that Windows does not start</em>, never for one that
/// ran and refused. An administrator's policy against script files is their answer; the update then says so
/// (<see cref="Core.Updates.UpdateMessages.InstallerNeverStarted"/>), and another PowerShell must not get around it.
/// </para>
/// </remarks>
public static class PowerShellPrograms
{
    /// <summary>PowerShell 7's program, in every edition of it (its previews included).</summary>
    private const string PowerShell7Name = "pwsh.exe";

    /// <summary>
    /// The PowerShells to try on this PC, best first. Looks at the disk (a PATH entry may be a network folder), so not on
    /// the UI thread.
    /// </summary>
    /// <param name="asAdministrator">
    /// Whether the script will run as administrator: then only a PowerShell 7 in Program Files counts, where only an
    /// administrator can put one. One found through the PATH may lie in a folder the user can write to, and what stands
    /// there must not run with more rights than they have.
    /// </param>
    /// <returns>
    /// Full paths. The first is always Windows PowerShell's, whether or not it is there (<see cref="Start"/> passes over one
    /// that is not, and a message can name it); the others exist.
    /// </returns>
    public static IReadOnlyList<string> Find(bool asAdministrator) => Find(
        ScriptUpdateInstaller.DefaultPowerShellPath,
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        asAdministrator ? null : Environment.GetEnvironmentVariable("PATH"));

    /// <summary><see cref="Find(bool)"/> with the places given, so tests can make a PC of their own.</summary>
    /// <param name="windowsPowerShell">Windows PowerShell's full path.</param>
    /// <param name="programFiles">Program Files, where PowerShell 7's installer puts it (<c>PowerShell\7</c>).</param>
    /// <param name="searchPath">The PATH, for the ones installed from the Store or by hand; <see langword="null"/> to leave it out.</param>
    /// <returns>As <see cref="Find(bool)"/>, each program once.</returns>
    internal static IReadOnlyList<string> Find(string windowsPowerShell, string programFiles, string? searchPath)
    {
        List<string> programs = [windowsPowerShell];
        void Add(string program)
        {
            if (File.Exists(program) && !programs.Contains(program, StringComparer.OrdinalIgnoreCase))
            {
                programs.Add(program);
            }
        }

        try
        {
            // One folder per major version ("7", "7-preview"): the newest one that is no preview first.
            var versions = new DirectoryInfo(Path.Combine(programFiles, "PowerShell")).EnumerateDirectories()
                .Select(folder => (folder.FullName, Parts: folder.Name.Split('-', 2)))
                .Select(folder => (folder.FullName, IsPreview: folder.Parts.Length > 1, Major: int.TryParse(folder.Parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major) ? major : 0))
                .OrderBy(folder => folder.IsPreview)
                .ThenByDescending(folder => folder.Major);
            foreach (var (folder, _, _) in versions)
            {
                Add(Path.Combine(folder, PowerShell7Name));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Not installed there, as on most PCs.
        }

        foreach (var entry in (searchPath ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // An entry may stand in quotes. A relative one would be looked up in whatever folder this process works in.
            var folder = entry.Trim('"');
            if (Path.IsPathFullyQualified(folder))
            {
                Add(Path.Combine(folder, PowerShell7Name));
            }
        }

        return programs;
    }

    /// <summary>
    /// Starts the first of some PowerShells that is there and that Windows starts. One that Windows refuses (a policy against
    /// that program, a damaged file) is logged and passed over.
    /// </summary>
    /// <param name="programs">Full paths, best first (<see cref="Find(bool)"/>).</param>
    /// <param name="describe">Builds the process description for one of them; called again for the next one.</param>
    /// <returns>
    /// The running process, which the caller disposes; <see langword="null"/> when Windows names none after a start through
    /// the shell. It may run all the same, so no other one is started then.
    /// </returns>
    /// <exception cref="FileNotFoundException">None of them is on this PC.</exception>
    /// <exception cref="Win32Exception">
    /// None could be started: the first one's error. Or the user declined the consent prompt
    /// (<c>ERROR_CANCELLED</c>): that is their answer, so nobody is asked a second time for the next one.
    /// </exception>
    /// <exception cref="InvalidOperationException">None could be started: the first one's error.</exception>
    /// <exception cref="IOException">None could be started: the first one's error.</exception>
    internal static Process? Start(IReadOnlyList<string> programs, Func<string, ProcessStartInfo> describe)
    {
        ExceptionDispatchInfo? first = null;
        foreach (var program in programs)
        {
            if (!File.Exists(program))
            {
                continue;
            }

            try
            {
                var process = Process.Start(describe(program));
                if (program != programs[0])
                {
                    AppLog.Info($"PowerShell: {Path.GetFileName(program)} runs the script, since {Path.GetFileName(programs[0])} {(first is null ? "is not on this PC" : "could not be started")}.");
                }

                return process;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException || ex is Win32Exception { NativeErrorCode: not NativeMethods.ERROR_CANCELLED })
            {
                AppLog.Warn($"PowerShell: {Path.GetFileName(program)} could not be started: {ex.Message}");
                first ??= ExceptionDispatchInfo.Capture(ex);
            }
        }

        // The first one's: it is the one everybody expects to be there, so its error is the one that says something.
        first?.Throw();
        throw new FileNotFoundException("No PowerShell was found on this PC.", programs[0]);
    }
}
