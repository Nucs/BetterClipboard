using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Read from the source of the Settings window: the areas of Settings › Panel's looks are made after the window shows (CLAUDE.md
/// §2.87), and nothing fails when one is forgotten. Its place stays empty, or the page stops at the wrong setting for whoever is
/// quicker than the window.
/// </summary>
public sealed class LateLooksSourceTests
{
    /// <summary>The app's controls.</summary>
    private static readonly XNamespace Controls = "using:BetterClipboard.App.Controls";

    /// <summary>WinUI's own elements.</summary>
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    /// <summary>The <c>x:</c> attributes.</summary>
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>Every late place of the page is in the window's list, in the page's order, so that the page grows from its top.</summary>
    [Fact]
    public void EveryLatePlace_IsInTheList_InPageOrder()
    {
        var places = Places().Select(place => (string?)place.Attribute(X + "Name")).ToList();
        Assert.True(places.Count >= 7, "Settings › Panel has seven areas.");
        string list = Regex.Match(Code("SettingsWindow.LateLooks.cs"), @"lateLooks = \[([^\]]+)\];").Groups[1].Value;
        Assert.Equal(places, list.Split(',', StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// Every late place has a part of its own, whose bindings start at the view model: what it is given (another type there leaves it
    /// without a single value, and nothing says so).
    /// </summary>
    [Fact]
    public void EveryLatePlace_HasAPartOfTheViewModel()
    {
        var parts = Window().Descendants(Xaml + "DataTemplate")
            .Where(template => (string?)template.Attribute(X + "DataType") == "vm:SettingsViewModel")
            .Select(template => "{StaticResource " + (string?)template.Attribute(X + "Key") + "}")
            .ToList();
        Assert.Equal(parts, Places().Select(place => (string?)place.Attribute("Part")));
        Assert.Equal(parts.Count, parts.Distinct().Count());
    }

    /// <summary>
    /// Whoever asks where something stands on the page, or what it says, has the late areas made first: the way to a setting, before
    /// it measures; the search, before it reads; a scroll, before anything comes in above what the user looks at; and a key,
    /// before anything hears it, since Shift+Tab goes to the page's last control and brings it into view.
    /// </summary>
    /// <param name="file">The window's file.</param>
    /// <param name="method">The method.</param>
    /// <param name="before">What it must not do before.</param>
    [Theory]
    [InlineData("SettingsWindow.Menu.cs", "void GoTo", "PageStops()")]
    [InlineData("SettingsWindow.Search.cs", "List<SearchEntry> BuildSearchIndex", "DocumentOf(")]
    [InlineData("SettingsWindow.Menu.cs", "void Scroller_ViewChanged", "FollowPage()")]
    [InlineData("SettingsWindow.Menu.cs", "void Root_PreviewKeyDown", "if (")]
    public void WhoeverNeedsThePage_MakesTheAreasFirst(string file, string method, string before)
    {
        string body = Body(Code(file), method);
        int made = body.IndexOf("MakeAllLooks();", StringComparison.Ordinal);
        Assert.True(made >= 0, $"{method} must call MakeAllLooks.");
        Assert.InRange(made, 0, body.IndexOf(before, StringComparison.Ordinal));
    }

    /// <summary>
    /// The search reads what a late place shows, not what it was given: that is the view model, which has no text, so the names of
    /// all circles would be lost to it.
    /// </summary>
    [Fact]
    public void TheSearch_ReadsWhatALatePlaceShows()
    {
        string body = Body(Code("SettingsWindow.Search.cs"), "void CollectTexts");
        int late = body.IndexOf("case LateContent late:", StringComparison.Ordinal);
        Assert.InRange(late, 0, body.IndexOf("case ContentControl control:", StringComparison.Ordinal));
        Assert.Contains("CollectTexts(late.ContentTemplateRoot,", body, StringComparison.Ordinal);
    }

    /// <summary>
    /// The first width of the page is laid out while the areas come, and until it has come to rest no scroll moves the menu's mark:
    /// the window has to look then whether one was missed (<see cref="Core.Presentation.SettingsPageMoves.MissedTheUsers"/>).
    /// </summary>
    [Fact]
    public void AfterANewWidth_TheWindowAsksForAMissedScroll()
    {
        string body = Body(Code("SettingsWindow.Menu.cs"), "void EndNewWidth");
        int asks = body.IndexOf("if (SettingsPageMoves.MissedTheUsers(", StringComparison.Ordinal);
        int follows = body.IndexOf("FollowPage();", StringComparison.Ordinal);
        Assert.True(asks >= 0, "EndNewWidth must ask MissedTheUsers.");
        Assert.InRange(follows, asks, body.IndexOf("KeepPlace();", StringComparison.Ordinal));
    }

    /// <summary>The late places of the page, from its top to its end.</summary>
    /// <returns>The elements.</returns>
    private static List<XElement> Places() => [.. Window().Descendants(Controls + "LateContent")];

    /// <summary>The window's markup.</summary>
    /// <returns>The document.</returns>
    private static XDocument Window() => XDocument.Load(Path.Combine(Views(), "SettingsWindow.xaml"));

    /// <summary>A file of the window's code.</summary>
    /// <param name="file">Its name.</param>
    /// <returns>Its text, with line feeds alone.</returns>
    private static string Code(string file) => File.ReadAllText(Path.Combine(Views(), file)).ReplaceLineEndings("\n");

    /// <summary>The body of a method.</summary>
    /// <param name="code">The code of its file.</param>
    /// <param name="method">Its return type and name, as they stand there.</param>
    /// <returns>From its first line to the closing brace in the method's own column.</returns>
    private static string Body(string code, string method)
    {
        var match = Regex.Match(code, @"\n    private [^\n]*" + Regex.Escape(method) + @"\([^\n]*\n    \{\n(.*?)\n    \}\n", RegexOptions.Singleline);
        Assert.True(match.Success, $"{method} was not found: was it renamed?");
        return match.Groups[1].Value;
    }

    /// <summary>The folder of the app's windows: below the nearest folder above the test binaries that holds the solution.</summary>
    /// <returns>The folder.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    private static string Views()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return Path.Combine(folder.FullName, "src", "BetterClipboard.App", "Views");
            }
        }

        throw new InvalidOperationException($"BetterClipboard.sln was not found above {AppContext.BaseDirectory}.");
    }
}
