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
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    [Fact]
    public void ThePage_TakesTheKeyboardWithoutAMark()
    {
        string code = Code("Views/WhatsNewView.xaml.cs");
        Assert.Equal(["FocusState.Pointer"], Regex.Matches(code, @"\bScroller\s*\.\s*Focus\s*\(\s*([^)]*?)\s*\)").Select(call => call.Groups[1].Value));

        // On every way behind the last return, not only where sending it there fails.
        Assert.EndsWith("        DispatcherQueue.TryEnqueueGuarded(FocusPage);", Body(code, "private void Root_GettingFocus(").TrimEnd());
    }

    /// <summary>
    /// A picture that slides out when the window closes is left alone. Its slide ends on Windows' own clock, up to a fifth of a second
    /// later, and at the app's exit WinUI is gone by then: taking the picture away failed, and an exit asked for within that fifth of a
    /// second wrote an error into the log (7 of 24 exits around it, 2026-12-30). The page before or after the one that shows can have
    /// such a picture too, and so can one that comes or goes with a change of language.
    /// </summary>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    [Fact]
    public void ASlideThatOutlivesTheWindow_TouchesNothing()
    {
        string player = Code("Controls/ScenePlayer.xaml.cs");
        Assert.Matches(@"Slide\(old,[^;]*\(\) =>\s*\{\s*if \(!givenUp\)\s*\{\s*Layers\.Children\.Remove\(old\);", player);
        string close = Body(Code("Views/WhatsNewView.xaml.cs"), "internal void Close(");
        Assert.Matches(@"\bpage\?\.GiveUp\(\);[\s\S]*\bpage = null;", close);
        Assert.Matches(@"\bspare\?\.Page\.GiveUp\(\);[\s\S]*\bspare = null;", close);
        Assert.Matches(@"foreach \(var (\w+) in Wings\.Children\.OfType<WhatsNewPageView>\(\)\)\s*\{\s*\1\.GiveUp\(\);[\s\S]*\bWings\.Children\.Clear\(\);", close);
        Assert.Matches(@"foreach \(var player in Players\)\s*\{\s*player\.GiveUp\(\);", Body(Code("Views/WhatsNewPageView.xaml.cs"), "internal void GiveUp("));
    }

    /// <summary>
    /// Another language does not stop the page on its way to a story. What says where it goes survives the exchange of the pages, which
    /// forgets it for every other page: forgotten here too, a press of the language button within a quarter of a second of a click on a
    /// tile left the window stranded between two stories (2026-12-31).
    /// </summary>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    [Fact]
    public void AnotherLanguage_LetsThePageGoOnToItsStory() => Assert.Matches(
        @"\((\w+), (\w+), (\w+)\) = \(spot, chosen, travels\);[\s\S]*\bExchange\(current, coming\);\s*\(spot, chosen, travels\) = \(\1, \2, \3\);\s*KeepSpot\(coming\);",
        Body(Code("Views/WhatsNewView.xaml.cs"), "private void TakeOver("));

    /// <summary>A method's body.</summary>
    /// <param name="code">The code of its file, without comments.</param>
    /// <param name="signature">How its first line begins, up to the parenthesis.</param>
    /// <returns>From its first line to the closing brace in the method's own column.</returns>
    private static string Body(string code, string signature)
    {
        var match = Regex.Match(code, @"\n    " + Regex.Escape(signature) + @"[^\n]*\n    \{\n(.*?)\n    \}\n", RegexOptions.Singleline);
        Assert.True(match.Success, $"{signature}…) was not found: was it renamed?");
        return match.Groups[1].Value;
    }

    /// <summary>A file of the app, without its comments: below the nearest folder above the test binaries that holds the solution.</summary>
    /// <param name="file">Its path below the app's folder, with forward slashes.</param>
    /// <returns>Its text, with line feeds alone.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    private static string Code(string file)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                string path = Path.Combine([folder.FullName, "src", "BetterClipboard.App", .. file.Split('/')]);
                return CSharpSourceScanner.StripComments(File.ReadAllText(path)).ReplaceLineEndings("\n");
            }
        }

        throw new InvalidOperationException($"BetterClipboard.sln was not found above {AppContext.BaseDirectory}.");
    }
}
