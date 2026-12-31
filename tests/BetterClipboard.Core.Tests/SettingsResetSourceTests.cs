using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The app's part of the reset of all settings (CLAUDE.md §2.97), read from its sources: these holes cost the user copies or bring old
/// settings back, and none of them shows in a test of the rules, nor at once when the app is tried.
/// </summary>
public sealed partial class SettingsResetSourceTests
{
    /// <summary>
    /// Whatever the Settings page holds back and saves later goes with the reset. A limit typed before it would otherwise apply when
    /// Settings closes and delete copies, after a dialog that said everything stays. A new value that waits is found by its name.
    /// </summary>
    [Fact]
    public void WhatWaitsOnThePage_GoesWithTheReset()
    {
        string folder = Path.Combine(AppFolder(), "ViewModels");
        var waiting = Directory.EnumerateFiles(folder, "SettingsViewModel*.cs")
            .SelectMany(file => PendingField().Matches(File.ReadAllText(file)))
            .Select(match => match.Groups["name"].Value)

            // Tells one count from the next; no value of a setting.
            .Except(["pendingNotesVersion"])
            .ToList();
        Assert.Subset(waiting.ToHashSet(), new HashSet<string> { "pendingLimits", "pendingBackgroundTransparency", "pendingPanelMemoryPosition", "pendingPicturePeekDelay", "pendingLongTextPeekDelay" });

        string forget = Body(File.ReadAllText(Path.Combine(folder, "SettingsViewModel.Reset.cs")), "private void ForgetWhatWaits()");
        Assert.All(waiting, name => Assert.Contains($"{name} = ", forget, StringComparison.Ordinal));

        // Every timer that saves such a value is stopped too, or it would save the one it finds later.
        var timers = Directory.EnumerateFiles(folder, "SettingsViewModel*.cs")
            .SelectMany(file => TimerField().Matches(File.ReadAllText(file)))
            .Select(match => match.Groups["name"].Value)
            .ToList();
        Assert.True(timers.Count >= 3, $"Only {timers.Count} timers found.");
        Assert.All(timers, name => Assert.Contains($"{name}?.Stop();", forget, StringComparison.Ordinal));
    }

    /// <summary>
    /// The page lets go of it in the very step that resets, not once the dialog has faded out: in between, closing Settings would
    /// still apply a typed limit.
    /// </summary>
    [Fact]
    public void ThePageFinishesTheReset_BeforeTheDialogIsGone()
    {
        string show = Body(File.ReadAllText(Path.Combine(AppFolder(), "Views", "SettingsWindow.Reset.cs")), "private async Task ShowResetSettingsAsync()");
        int click = show.IndexOf("dialog.PrimaryButtonClick +=", StringComparison.Ordinal);
        int reset = show.IndexOf("model.Reset()", StringComparison.Ordinal);
        int finish = show.IndexOf("ViewModel.FinishReset(result)", StringComparison.Ordinal);
        int shown = show.IndexOf("await dialog.ShowAsync()", StringComparison.Ordinal);
        Assert.True(click >= 0 && click < reset && reset < finish && finish < shown, $"Found at {click}, {reset}, {finish}, {shown}.");
        Assert.DoesNotContain("await", show[click..finish], StringComparison.Ordinal);
    }

    /// <summary>
    /// The keyboard starts on Cancel, by the event that announces every move of it. WinUI gives it to the first control of the content,
    /// which is the box that deletes when the list is short, and a <c>Focus</c> at <c>Opened</c> lost to that 9 times out of 9 (the test
    /// desktop, 2026-12-31): a Space still on its way would have ticked the box.
    /// </summary>
    [Fact]
    public void TheKeyboard_StartsOnCancel()
    {
        string show = Body(File.ReadAllText(Path.Combine(AppFolder(), "Views", "SettingsWindow.Reset.cs")), "private async Task ShowResetSettingsAsync()");
        Assert.Contains("DefaultButton = ContentDialogButton.Close", show, StringComparison.Ordinal);
        Assert.Contains("FindNamedDescendant<Button>(dialog, \"CloseButton\")", show, StringComparison.Ordinal);
        int guard = show.IndexOf("view.GettingFocus +=", StringComparison.Ordinal);
        Assert.True(guard >= 0 && guard < show.IndexOf("await dialog.ShowAsync()", StringComparison.Ordinal), $"Found at {guard}.");
        Assert.Contains("args.TrySetNewFocusedElement(cancel)", show[guard..show.IndexOf("});", guard, StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    /// <summary>
    /// What the ticked box deletes is never cut off or out of sight: the list gives way to it, its place is kept from the start (the
    /// click that ticks the box would otherwise move the box and the buttons), and a very low window scrolls to it.
    /// </summary>
    [Fact]
    public void WhatTheTickDeletes_IsAlwaysSeen()
    {
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var view = XDocument.Load(Path.Combine(AppFolder(), "Views", "ResetSettingsView.xaml"));
        var panel = view.Descendants().Single(element => element.Name.LocalName == "DialogLinesPanel");
        var list = panel.Elements().ElementAt((int)panel.Attribute("ListAt")!);
        Assert.Contains(list.Descendants(), element => (string?)element.Attribute(xaml + "Name") == "ChangesScroller");
        Assert.Equal("ScrollViewer", panel.Parent!.Name.LocalName);

        var note = view.Descendants().Single(element => (string?)element.Attribute(xaml + "Name") == "NoteText");
        Assert.Contains(note.Parent!.Elements(), twin => (string?)twin.Attribute("Opacity") == "0" && ((string?)twin.Attribute("Text"))!.Contains("ViewModel.TickedNote", StringComparison.Ordinal));

        string show = Body(File.ReadAllText(Path.Combine(AppFolder(), "Views", "SettingsWindow.Reset.cs")), "private async Task ShowResetSettingsAsync()");
        int changed = show.IndexOf("case nameof(ResetSettingsViewModel.Note):", StringComparison.Ordinal);
        Assert.True(changed >= 0);
        Assert.Contains("view.ShowNote", show[changed..show.IndexOf("case nameof(ResetSettingsViewModel.Error):", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    /// <summary>
    /// A list that goes on is seen to: the view tells the panel where the middle of each row's first line is, and that place follows from
    /// the padding of the row's template. Changed there alone, the list would end between two rows again and look complete.
    /// </summary>
    [Fact]
    public void AListThatGoesOn_EndsInTheWordsOfARow()
    {
        string view = File.ReadAllText(Path.Combine(AppFolder(), "Views", "ResetSettingsView.xaml.cs"));
        Assert.Contains("Lines.ListEnds = ListEnds;", view, StringComparison.Ordinal);

        var template = XDocument.Load(Path.Combine(AppFolder(), "Views", "ResetSettingsView.xaml")).Descendants().Single(element => element.Name.LocalName == "DataTemplate");
        string padding = ((string)template.Elements().Single().Attribute("Padding")!).Split(',')[1];
        Assert.Contains($"private const double MiddleOfFirstLine = {padding} + 10;", view, StringComparison.Ordinal);
        Assert.Contains("ListEnds?.Invoke()", File.ReadAllText(Path.Combine(AppFolder(), "Controls", "DialogLinesPanel.cs")), StringComparison.Ordinal);
    }

    /// <summary>
    /// The panel, built once and kept, follows the tabs' arrangement in the settings: it used to read it at its start only and to write
    /// all of it at every change, so the first tab moved after a reset would have brought the hidden tabs back into the settings.
    /// </summary>
    [Fact]
    public void ThePanel_FollowsTheTabsOfTheSettings()
    {
        string controller = File.ReadAllText(Path.Combine(AppFolder(), "AppController.cs"));
        int step = controller.IndexOf(".Add(\"the panel\"", StringComparison.Ordinal);
        Assert.True(step > 0);
        Assert.Contains("flyout?.ApplyTabArrangement();", controller[step..controller.IndexOf("});", step, StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    /// <summary>The text between a method's outer braces.</summary>
    /// <param name="source">The file.</param>
    /// <param name="signature">The method's signature, as written there.</param>
    /// <returns>Its body.</returns>
    /// <exception cref="InvalidOperationException">There is no such method.</exception>
    private static string Body(string source, string signature)
    {
        int at = source.IndexOf(signature, StringComparison.Ordinal);
        if (at < 0)
        {
            throw new InvalidOperationException($"{signature} was not found.");
        }

        int start = source.IndexOf('{', at), depth = 0;
        for (int i = start; i < source.Length; i++)
        {
            depth += source[i] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return source[start..i];
            }
        }

        throw new InvalidOperationException($"{signature} does not end.");
    }

    /// <summary>The app project's folder, found from the nearest folder above the test binaries that holds <c>BetterClipboard.sln</c>.</summary>
    /// <returns>The folder.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    private static string AppFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return Path.Combine(folder.FullName, "src", "BetterClipboard.App");
            }
        }

        throw new InvalidOperationException($"BetterClipboard.sln was not found above {AppContext.BaseDirectory}.");
    }

    /// <summary>A field of the view model that is called pending.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"^    private (?!static|readonly)[\w.?<>]+ (?<name>pending\w+)( =[^;]*)?;", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex PendingField();

    /// <summary>A field of the view model that is a timer.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"^    private [\w.]*DispatcherQueueTimer\? (?<name>\w+);", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex TimerField();
}
