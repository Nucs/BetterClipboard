using System.Text.RegularExpressions;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Read from the sources: the error-report window (CLAUDE.md §2.86) takes no answer from keys that were typed for another
/// program. It comes in front by itself, and with the keyboard on "Send reports" two spaces of a sentence agreed to sending
/// every report automatically (live, 2026-12-23). A window's focus cannot be tested without WinUI, so its code is.
/// </summary>
public sealed class ErrorReportWindowSourceTests
{
    /// <summary>
    /// No code puts the keyboard on an answer that sends or that decides for good, and both steps, and the wait while a report
    /// goes, start at the question. Rejects the window before 2026-12-23, which focused its first button in both steps.
    /// </summary>
    [Fact]
    public void App_PutsTheKeyboardOnNoAnswer()
    {
        var window = WindowBuildSourceTests.AppSources().Where(source => Path.GetFileName(source.File) == "ErrorReportWindow.xaml.cs").ToList();
        Assert.Empty(WindowBuildSourceTests.Find(window, @"\b(?:Primary|Never)Button\s*\.\s*Focus\s*\("));
        foreach (string step in new[] { "public void Present()", "private void ShowSecondStep(ErrorReportSendSummary? summary)", "private async void PrimaryButton_Click(object sender, RoutedEventArgs e)" })
        {
            Assert.Contains("StartAtTheQuestion", WindowBuildSourceTests.Method(window, step), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The question can hold the keyboard, and comes before the answers: WinUI puts it on the first tab stop as the window
    /// opens, which would be "Send reports" again, silently.
    /// </summary>
    [Fact]
    public void App_TheQuestionCanHoldTheKeyboard()
    {
        var (file, _) = Assert.Single(WindowBuildSourceTests.AppSources(), source => Path.GetFileName(source.File) == "ErrorReportWindow.xaml.cs");
        string xaml = File.ReadAllText(file[..^".cs".Length]);
        var heading = Regex.Match(xaml, @"<TextBlock\s+x:Name=""Heading""[^>]*>");
        Assert.True(heading.Success, "The question's heading was not found in ErrorReportWindow.xaml.");
        Assert.Contains(@"IsTabStop=""True""", heading.Value, StringComparison.Ordinal);
        Assert.True(xaml.IndexOf(@"x:Name=""PrimaryButton""", StringComparison.Ordinal) > heading.Index, "The question must come before its answers.");
    }
}
