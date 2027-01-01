using System.Text.RegularExpressions;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Read from the sources: a window whose content reaches into the title bar also gives that title bar its theme. Windows
/// colors the close button by its own app mode, so with BetterClipboard on Dark and Windows on Light the button was black on
/// black, in the language picker and the error-report window (the owner's choice of 2026-12-23: fix it).
/// </summary>
public sealed class TitleBarThemeSourceTests
{
    /// <summary>Every such window calls <c>ApplyTitleBarTheme</c>, after it extended its content: a new one is caught here.</summary>
    [Fact]
    public void App_WindowsInTheTitleBar_ThemeItsCloseButton()
    {
        var windows = WindowBuildSourceTests.AppSources().Where(source => Regex.IsMatch(source.Code, @"\bExtendsContentIntoTitleBar\s*=\s*true\b")).ToList();
        Assert.NotEmpty(windows);
        foreach (var (file, code) in windows)
        {
            int extended = Regex.Match(code, @"\bExtendsContentIntoTitleBar\s*=\s*true\b").Index;
            int themed = code.IndexOf("ApplyTitleBarTheme(AppWindow.TitleBar)", StringComparison.Ordinal);
            Assert.True(themed > extended, $"{Path.GetFileName(file)} must call ApplyTitleBarTheme after it extends its content into the title bar.");
        }
    }

    /// <summary>
    /// The app's theme is set on a window's outermost element. Mica takes its theme from that one alone: set on an element inside,
    /// the words turn with BetterClipboard's theme and the ground stays Windows', as in the Store edition's welcome up to 0.2.16
    /// (white words on light ground, found 2026-12-29).
    /// </summary>
    [Fact]
    public void App_Theme_IsSetOnTheWindowsOutermostElement()
    {
        var calls = WindowBuildSourceTests.AppSources()
            .SelectMany(source => Regex.Matches(source.Code, @"\bcontroller\.ApplyTheme\((?<on>[^()]+)\)").Select(match => (source.File, On: match.Groups["on"].Value)))
            .ToList();
        Assert.NotEmpty(calls);
        foreach (var (file, on) in calls)
        {
            if (on == "Root")
            {
                // The XAML of the window itself: its first element is the one named Root.
                string xaml = Path.ChangeExtension(Regex.Replace(file, @"\.(?:Summon\.cs|xaml\.cs)$", ".x"), ".xaml");
                string inside = Regex.Replace(File.ReadAllText(xaml), @"(?s)<!--.*?-->|^.*?<Window\b[^>]*>|<Window\.\w+>.*?</Window\.\w+>", string.Empty);
                Assert.Matches(@"^\s*<\w+\s[^>]*x:Name=""Root""", inside);
                continue;
            }

            // A window made in code around a view: the view itself is the outermost element.
            Assert.True(on is "ThemeRoot" or "view.ThemeRoot", $"{Path.GetFileName(file)} sets the theme on {on}: is that the window's outermost element?");
        }

        var roots = WindowBuildSourceTests.AppSources()
            .SelectMany(source => Regex.Matches(source.Code, @"\bFrameworkElement\s+ThemeRoot\s*=>\s*(?<is>[^;]+);").Select(match => (source.File, Is: match.Groups["is"].Value)))
            .ToList();
        Assert.Equal(2, roots.Count);
        Assert.All(roots, root => Assert.Equal("this", root.Is));
    }
}
