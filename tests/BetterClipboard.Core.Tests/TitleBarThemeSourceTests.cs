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
}
