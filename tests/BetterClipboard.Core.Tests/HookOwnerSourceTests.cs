using System.Text.RegularExpressions;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Read from the App project's sources: the panel's hook owners are got only through their shared helpers, never made with
/// <c>new</c> (CLAUDE.md, Conventions › Code: a hook's owner stays reachable while its hook is installed). Their constructors
/// start a hook thread and wait for it on the UI thread, and a second summon or paste dispatched during that wait must end up
/// with the same instance; the helpers make sure of it (<c>FocuslessPanelInput.Shared</c>, <c>PasteKeyGuard.TryGetShared</c>),
/// and the Windows tests prove them. A field filled with <c>??= new …</c> is what crashed BetterClipboard on 2026-12-12, and
/// most likely in the Microsoft Store's report for 1.2.15.0 of 2026-12-19.
/// </summary>
public sealed class HookOwnerSourceTests
{
    /// <summary>
    /// No App source makes a <c>FocuslessPanelInput</c> or a <c>PasteKeyGuard</c> with <c>new</c> (comments skipped), and the
    /// App does get them through the helpers. 0.2.12 to 0.2.15 had <c>focuslessInput ??= new FocuslessPanelInput(…)</c> in
    /// the panel, which this rejects.
    /// </summary>
    [Fact]
    public void App_GetsThePanelsHookOwners_OnlyThroughTheirSharedHelpers()
    {
        var sources = AppSources().ToList();
        var made = new List<string>();
        foreach (var (file, code) in sources)
        {
            foreach (Match match in Regex.Matches(code, @"\bnew\s+(?:FocuslessPanelInput|PasteKeyGuard)\s*\("))
            {
                made.Add($"{Path.GetFileName(file)}:{LineOf(code, match.Index)}");
            }
        }

        Assert.True(
            made.Count == 0,
            "A hook owner made with new in the App (use FocuslessPanelInput.Shared or PasteKeyGuard.TryGetShared): " + string.Join(", ", made));

        // The helpers are what the App uses: a search that no longer matched the sources would pass the check above by itself.
        Assert.Contains(sources, source => source.Code.Contains("FocuslessPanelInput.Shared(ref", StringComparison.Ordinal));
        Assert.Contains(sources, source => source.Code.Contains("PasteKeyGuard.TryGetShared(", StringComparison.Ordinal));
    }

    /// <summary>The App project's C# sources with comments blanked out (build output skipped).</summary>
    /// <returns>Each file's path and code.</returns>
    /// <exception cref="InvalidOperationException">The repository's root was not found (<see cref="RepoRoot"/>).</exception>
    private static IEnumerable<(string File, string Code)> AppSources()
    {
        string app = Path.Combine(RepoRoot(), "src", "BetterClipboard.App");
        return Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(app, file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Select(file => (file, CSharpSourceScanner.StripComments(File.ReadAllText(file))));
    }

    /// <summary>The 1-based line of an offset in a source (comments were blanked, never removed, so lines are the file's).</summary>
    /// <param name="code">The source.</param>
    /// <param name="index">The offset.</param>
    /// <returns>The line.</returns>
    private static int LineOf(string code, int index) => code.AsSpan(0, index).Count('\n') + 1;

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
