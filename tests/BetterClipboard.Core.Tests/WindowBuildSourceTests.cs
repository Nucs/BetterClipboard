using System.Text.RegularExpressions;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Read from the sources: the App builds the windows a Win+V can reach only through <c>WindowBuild</c> (CLAUDE.md, Conventions
/// › WinUI and the panel). A WinUI window's constructor runs what is queued at high priority, the shortcut among it, and with
/// <c>flyout ??= new ClipboardFlyout(this)</c> such a press built a second panel (the owner's report of 2026-12-23).
/// </summary>
public sealed class WindowBuildSourceTests
{
    /// <summary>
    /// The panel is constructed in one place, inside <c>panelBuild.TryGet</c>, and its field is assigned nowhere else but to
    /// empty it. Rejects every version before 0.2.16, whose <c>EnsureFlyout</c> used <c>??=</c>.
    /// </summary>
    [Fact]
    public void App_BuildsThePanel_OnlyThroughItsWindowBuild()
    {
        var sources = AppSources().ToList();
        var made = Find(sources, @"\bnew\s+ClipboardFlyout\s*\(");

        Assert.Single(made);
        Assert.Single(Find(sources, @"\bpanelBuild\s*\.\s*TryGet\s*\(\s*ref\s+flyout\s*,\s*\(\s*\)\s*=>\s*new\s+ClipboardFlyout\s*\("));

        // The controller's field: "flyout = null" (the panel closed from outside) is the only assignment outside WindowBuild.
        var controller = sources.Where(source => Path.GetFileName(source.File).StartsWith("AppController", StringComparison.Ordinal)).ToList();
        Assert.Empty(Find(controller, @"\bflyout\s*(?:\?\?)?=(?!=)(?!\s*null\b)"));
    }

    /// <summary>
    /// A start that will ask for the language says so before its shortcuts work, and the summon asks for it before it builds the
    /// panel: a Win+V pressed at once runs in the middle of the start, before the picker exists, and opened a panel beside it,
    /// worded in a language the user did not choose.
    /// </summary>
    [Fact]
    public void App_KnowsTheLanguageQuestion_BeforeAShortcutCanOpenThePanel()
    {
        var sources = AppSources().ToList();
        string start = Method(sources, "private void StartCore(bool historyExisted, MachineBoundHistoryResult opened)");
        int due = start.IndexOf("languagePickerDue =", StringComparison.Ordinal);
        int shortcuts = start.IndexOf("new HotkeyService(", StringComparison.Ordinal);
        int asked = start.IndexOf("if (languagePickerDue)", StringComparison.Ordinal);
        Assert.True(due >= 0 && shortcuts > due && asked > shortcuts, "StartCore must set languagePickerDue before it registers the shortcuts, and ask at its end.");

        string summon = Method(sources, "public void ShowFlyout(ForegroundContext context)");
        int gate = summon.IndexOf("languagePickerDue", StringComparison.Ordinal);
        int build = summon.IndexOf("TryGetPanel(", StringComparison.Ordinal);
        Assert.True(gate >= 0 && build > gate, "ShowFlyout must ask languagePickerDue before it builds the panel.");

        // Cleared whichever way the picker ends, or no Win+V would open the panel until the next start.
        string picker = Method(sources, "private async Task<bool> PickLanguageAsync(bool afterUpdate)");
        Assert.Matches(@"finally\s*\{\s*languagePickerDue\s*=\s*false;\s*\}", picker);
    }

    /// <summary>
    /// The shortcut itself builds no panel: it opens one through <c>ShowFlyout</c>, which looks first whether a window comes
    /// before the panel. Before that (2026-12-23), every Win+V at the language picker built the panel behind it, and that panel
    /// kept its labels in Windows' language after the user chose another one, until the next start.
    /// </summary>
    [Fact]
    public void App_TheShortcutBuildsNoPanel_BeforeShowFlyoutLookedForAnotherWindow()
    {
        string shortcut = Method(AppSources().ToList(), "private void OnHotkey(ForegroundContext context)");

        // The panel it works with is the one that is there; without one, ShowFlyout is its first and last step.
        Assert.Matches(@"if\s*\(\s*flyout\s+is\s+not\s*\{\s*\}\s*window\s*\)\s*\{\s*ShowFlyout\(context\);\s*return;\s*\}", shortcut);
        Assert.DoesNotContain("TryGetPanel(", shortcut, StringComparison.Ordinal);
        Assert.DoesNotContain("panelBuild", shortcut, StringComparison.Ordinal);
    }

    /// <summary>Every place a pattern matches in the sources.</summary>
    /// <param name="sources">The sources (comments blanked).</param>
    /// <param name="pattern">The regular expression.</param>
    /// <returns>"File.cs:line" of each match.</returns>
    internal static List<string> Find(List<(string File, string Code)> sources, string pattern) =>
        [.. sources.SelectMany(source => Regex.Matches(source.Code, pattern).Select(match => $"{Path.GetFileName(source.File)}:{source.Code.AsSpan(0, match.Index).Count('\n') + 1}"))];

    /// <summary>The body of one method, from its signature to the brace that closes it at its own indentation.</summary>
    /// <param name="sources">The sources (comments blanked).</param>
    /// <param name="signature">The method's signature line, without its indentation.</param>
    /// <returns>The method's text.</returns>
    internal static string Method(List<(string File, string Code)> sources, string signature)
    {
        var (_, code) = Assert.Single(sources, source => source.Code.Contains(signature, StringComparison.Ordinal));
        int start = code.IndexOf(signature, StringComparison.Ordinal);
        int end = code.IndexOf("\n    }", start, StringComparison.Ordinal);
        Assert.True(end > start, $"The end of {signature} was not found.");
        return code[start..end];
    }

    /// <summary>The App project's C# sources with comments blanked out, line breaks as <c>\n</c> (build output skipped).</summary>
    /// <returns>Each file's path and code.</returns>
    /// <exception cref="InvalidOperationException">No folder above the test binaries holds BetterClipboard.sln.</exception>
    internal static IEnumerable<(string File, string Code)> AppSources()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "BetterClipboard.sln")))
        {
            root = root.Parent;
        }

        string folder = Path.Combine(
            root?.FullName ?? throw new InvalidOperationException($"BetterClipboard.sln was not found above {AppContext.BaseDirectory}."),
            "src",
            "BetterClipboard.App");
        return Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Select(file => (file, CSharpSourceScanner.StripComments(File.ReadAllText(file)).ReplaceLineEndings("\n")));
    }
}
