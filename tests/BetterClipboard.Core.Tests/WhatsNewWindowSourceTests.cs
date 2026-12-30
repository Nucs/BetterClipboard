using System.Text.RegularExpressions;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Read from the source of the What's new window (CLAUDE.md §2.96): what only a window on a screen could show, and what comes back unseen
/// when somebody writes it the usual way again.
/// </summary>
public sealed class WhatsNewWindowSourceTests
{
    /// <summary>
    /// The page takes the keyboard as if by a click. What a program gives the focus to, WinUI marks whenever a key was the last thing it
    /// heard of the user: an update confirmed with Enter, a click on the title bar of the window that comes after it, and a white frame stood
    /// around the whole page (2026-12-30). Coming into the window for the first time the keyboard is sent to the page on its way, which
    /// counts as the program's doing too, so the page takes it once more.
    /// </summary>
    [Fact]
    public void ThePage_TakesTheKeyboardWithoutAMark()
    {
        string code = CSharpSourceScanner.StripComments(File.ReadAllText(View())).ReplaceLineEndings("\n");
        Assert.Equal(["FocusState.Pointer"], Regex.Matches(code, @"\bScroller\s*\.\s*Focus\s*\(\s*([^)]*?)\s*\)").Select(call => call.Groups[1].Value));

        var first = Regex.Match(code, @"\n    private void Root_GettingFocus\([^\n]*\n    \{\n(.*?)\n    \}\n", RegexOptions.Singleline);
        Assert.True(first.Success, "Root_GettingFocus was not found: was it renamed?");

        // On every way behind the last return, not only where sending it there fails.
        Assert.EndsWith("        DispatcherQueue.TryEnqueueGuarded(FocusPage);", first.Groups[1].Value.TrimEnd());
    }

    /// <summary>The window's code: below the nearest folder above the test binaries that holds the solution.</summary>
    /// <returns>The file.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    private static string View()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return Path.Combine(folder.FullName, "src", "BetterClipboard.App", "Views", "WhatsNewView.xaml.cs");
            }
        }

        throw new InvalidOperationException($"BetterClipboard.sln was not found above {AppContext.BaseDirectory}.");
    }
}
