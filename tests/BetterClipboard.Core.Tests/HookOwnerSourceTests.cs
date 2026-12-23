using System.Text.RegularExpressions;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Read from the sources: the App gets every hook-thread owner it keeps in a field (a class of the Windows project whose
/// constructor starts a <c>MessageWindowThread</c> and waits for its window) through a creation that a second call can never
/// duplicate, never with <c>??=</c> (CLAUDE.md, Conventions › Code). On the UI thread that wait lets Windows dispatch work
/// queued meanwhile, and a second summon, focus or paste dispatched during it finds the field still empty and makes an owner
/// of its own, which the first one's assignment then replaces: the replaced owner keeps whatever it hooked. For the panel's
/// input that was the crash of 2026-12-12 (and most likely the Microsoft Store's crash report for 1.2.15.0 of 2026-12-19);
/// for Settings' shortcut recorder, a second recorder whose hook goes on taking shortcuts typed in Settings.
/// </summary>
public sealed class HookOwnerSourceTests
{
    /// <summary>The search handoff keeps intercepting until WinUI has taken the keyboard and can accept input.</summary>
    [Fact]
    public void CtrlF_VerifiesForegroundBeforeReleasingThePanelHook()
    {
        string source = AppSources().Single(s => s.File.EndsWith("ClipboardFlyout.Focusless.cs", StringComparison.Ordinal)).Code;
        string method = source.Split("private async Task FocusSearchFromHookAsync()", StringSplitOptions.None)[1]
            .Split("private void ApplyEarlySearch", StringSplitOptions.None)[0];
        int activate = method.IndexOf("ForegroundHelper.Activate(hwnd)", StringComparison.Ordinal);
        int verify = method.IndexOf("ForegroundHelper.IsForeground(hwnd)", StringComparison.Ordinal);
        int release = method.IndexOf("input.DisengageAsync()", StringComparison.Ordinal);
        Assert.True(activate >= 0 && activate < verify && verify < release);
        Assert.Contains("transferredSearch = focuslessGeneration", method, StringComparison.Ordinal);
    }

    /// <summary>Every path into Settings, including a second process signalling it, clears the topmost panel first.</summary>
    [Fact]
    public void Settings_DismissesThePanelBeforePresenting()
    {
        string source = AppSources().Single(s => Path.GetFileName(s.File) == "AppController.cs").Code;
        int sharedEntry = source.IndexOf("public void ShowSettings()", StringComparison.Ordinal);
        int hide = source.IndexOf("panel.CloseByUser(restoreFocus: false)", sharedEntry, StringComparison.Ordinal);
        int show = source.IndexOf("settingsWindow.Present()", sharedEntry, StringComparison.Ordinal);
        Assert.True(sharedEntry >= 0 && hide > sharedEntry && hide < show);
    }

    /// <summary>
    /// No App source makes a <c>FocuslessPanelInput</c> or a <c>PasteKeyGuard</c> with <c>new</c> (comments skipped), and the
    /// App does get them through their helpers. 0.2.12 to 0.2.15 had <c>focuslessInput ??= new FocuslessPanelInput(…)</c> in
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

    /// <summary>
    /// No App field that holds a hook-thread owner is filled with <c>??=</c>: such a field is filled through
    /// <c>CreateOnce.Get</c> (or a helper built on it), which keeps the owner stored first and releases any other. The owner
    /// types are found in the Windows project's sources (a class whose body makes a <c>MessageWindowThread</c>), so a new
    /// one is covered without editing this test; the floor of eight only tells a search that no longer matches the sources.
    /// </summary>
    /// <remarks>
    /// Found by this test (2026-12-21) after the panel's input was fixed: Settings started its shortcut recorder with
    /// <c>recorder ??= CreateRecorder()</c>, from both the window's activation and the box's focus, which arrive together when
    /// a click puts the box of an inactive Settings window in focus.
    /// </remarks>
    [Fact]
    public void App_NeverFillsAHookThreadOwnersFieldWithNullCoalescingAssignment()
    {
        var owners = HookThreadOwnerTypes();
        Assert.True(owners.Count >= 8, $"Only {owners.Count} hook-thread owner types were found: the search no longer matches the sources.");
        Assert.Contains("FocuslessPanelInput", owners);
        Assert.Contains("HotkeyRecorder", owners);

        var lazy = new List<string>();
        int fields = 0;
        string typeAlternation = string.Join("|", owners.Select(Regex.Escape));
        var declaration = new Regex(@"(?:private|internal|protected|public)\s+(?:readonly\s+)?(?:" + typeAlternation + @")\??\s+(?<name>\w+)\s*[;=]");
        foreach (var (file, code) in AppSources())
        {
            foreach (Match field in declaration.Matches(code))
            {
                fields++;
                string name = field.Groups["name"].Value;
                foreach (Match fill in Regex.Matches(code, @"\b" + Regex.Escape(name) + @"\s*\?\?="))
                {
                    lazy.Add($"{Path.GetFileName(file)}:{LineOf(code, fill.Index)} ({name})");
                }
            }
        }

        Assert.True(fields >= 3, $"Only {fields} App fields of hook-thread owner types were found: the search no longer matches the sources.");
        Assert.True(
            lazy.Count == 0,
            "A hook-thread owner's field filled with ??= (use CreateOnce.Get, FocuslessPanelInput.Shared or PasteKeyGuard.TryGetShared): "
            + string.Join(", ", lazy));
    }

    /// <summary>
    /// The Windows project's classes whose own body makes a <c>MessageWindowThread</c> (the class declared last before the
    /// <c>new MessageWindowThread(</c>, so a file's helper types are not mistaken for it), MessageWindowThread itself excluded.
    /// </summary>
    /// <returns>Their simple names.</returns>
    /// <exception cref="InvalidOperationException">The repository's root was not found (<see cref="RepoRoot"/>).</exception>
    private static HashSet<string> HookThreadOwnerTypes()
    {
        var owners = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, code) in Sources("BetterClipboard.Windows"))
        {
            var classes = Regex.Matches(code, @"\bclass\s+(?<name>\w+)").Cast<Match>().ToList();
            foreach (Match made in Regex.Matches(code, @"\bnew\s+MessageWindowThread\s*\("))
            {
                var owner = classes.LastOrDefault(c => c.Index < made.Index);
                if (owner is not null && owner.Groups["name"].Value != "MessageWindowThread")
                {
                    owners.Add(owner.Groups["name"].Value);
                }
            }
        }

        return owners;
    }

    /// <summary>The App project's C# sources with comments blanked out (build output skipped).</summary>
    /// <returns>Each file's path and code.</returns>
    /// <exception cref="InvalidOperationException">The repository's root was not found (<see cref="RepoRoot"/>).</exception>
    private static IEnumerable<(string File, string Code)> AppSources() => Sources("BetterClipboard.App");

    /// <summary>A project's C# sources under <c>src</c> with comments blanked out (build output skipped).</summary>
    /// <param name="project">The project's folder name under <c>src</c>.</param>
    /// <returns>Each file's path and code.</returns>
    /// <exception cref="InvalidOperationException">The repository's root was not found (<see cref="RepoRoot"/>).</exception>
    private static IEnumerable<(string File, string Code)> Sources(string project)
    {
        string folder = Path.Combine(RepoRoot(), "src", project);
        return Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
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
