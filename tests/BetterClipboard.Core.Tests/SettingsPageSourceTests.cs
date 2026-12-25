using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Read from the markup of the Settings page, which is what its side menu and its search are made from (CLAUDE.md §2.93, §2.43):
/// a new section or setting must bring what they need, since neither would fail without it, only show a hole or say nothing.
/// </summary>
public sealed class SettingsPageSourceTests
{
    /// <summary>WinUI's own elements.</summary>
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    /// <summary>The app's controls.</summary>
    private static readonly XNamespace Controls = "using:BetterClipboard.App.Controls";

    /// <summary>The <c>x:</c> attributes.</summary>
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>
    /// Every section title names an icon, each a different one: in a narrow window the menu is a strip of icons, and a title
    /// without one is an empty spot there that goes somewhere.
    /// </summary>
    [Fact]
    public void EverySectionTitle_HasAnIconOfItsOwn()
    {
        var titles = Page().Elements(Xaml + "TextBlock").ToList();
        Assert.True(titles.Count >= 10, "The page's section titles are its only TextBlock children.");
        var icons = titles
            .Select(title => (Title: (string?)title.Attribute("Text"), Icon: (string?)title.Attribute(Controls + "SettingsSection.Glyph")))
            .ToList();
        Assert.All(icons, one => Assert.True(
            one.Icon is { Length: 1 } icon && icon[0] is >= '\uE000' and <= '\uF8FF',
            $"{one.Title} needs controls:SettingsSection.Glyph."));
        Assert.Equal(icons.Count, icons.Select(one => one.Icon).Distinct().Count());
    }

    /// <summary>Every setting stands under a section title: one above the first would be in no section, and so not in the menu.</summary>
    [Fact]
    public void EverySetting_IsInASection()
    {
        var children = Page().Elements().ToList();
        int firstTitle = children.FindIndex(child => child.Name == Xaml + "TextBlock");
        int firstCard = children.FindIndex(child => child.Name == Controls + "SettingsCard");
        Assert.InRange(firstTitle, 0, firstCard);
        Assert.All(Cards(), card => Assert.False(string.IsNullOrWhiteSpace((string?)card.Attribute("Header")), "A setting without a title has no name in the menu."));
    }

    /// <summary>A setting with a mark says what the mark means, and one without a mark has nothing to say about it.</summary>
    [Fact]
    public void EveryMark_IsPutInWords()
    {
        var marked = Cards().Where(card => card.Attribute("Mark") is not null || card.Attribute("MarkText") is not null).ToList();
        Assert.NotEmpty(marked);
        Assert.All(marked, card => Assert.True(
            card.Attribute("Mark") is not null && card.Attribute("MarkText") is not null,
            $"{(string?)card.Attribute("Header")} needs both Mark and MarkText."));
    }

    /// <summary>
    /// Every limit that deletes when Settings closes marks its setting in the menu: the line that warns of it stands under one box
    /// on a page of ten screens, and the user may close Settings from any of them. For each line in the pending style, the
    /// state that shows it is in the card's mark.
    /// </summary>
    [Fact]
    public void EveryPendingLimit_IsMarkedInTheMenu()
    {
        var pending = Cards()
            .SelectMany(card => card.Descendants(Xaml + "TextBlock")
                .Where(text => ((string?)text.Attribute("Style"))?.Contains("PendingLimitTextStyle", StringComparison.Ordinal) == true)
                .Select(text => (Card: card, State: Regex.Match((string?)text.Attribute("Visibility") ?? string.Empty, @"ViewModel\.(\w+)").Groups[1].Value)))
            .ToList();
        Assert.True(pending.Count >= 7, $"Only {pending.Count} pending lines found: did their style change its name?");
        Assert.All(pending, one => Assert.True(
            one.State.Length > 0 && ((string?)one.Card.Attribute("Mark"))?.Contains("ViewModel." + one.State, StringComparison.Ordinal) == true,
            $"{(string?)one.Card.Attribute("Header")}: Mark must follow {one.State}."));
    }

    /// <summary>
    /// The strip of digits holds ten sections. An eleventh and twelfth have no key, which is fine; a page that grows much further
    /// needs another idea than digits, and this is the reminder.
    /// </summary>
    [Fact]
    public void Sections_AreFewEnoughForTheDigits() => Assert.InRange(Page().Elements(Xaml + "TextBlock").Count(), 10, 12);

    /// <summary>The page's panel.</summary>
    /// <returns>The element whose children are the titles and cards.</returns>
    private static XElement Page()
    {
        var file = Path.Combine(RepoRoot(), "src", "BetterClipboard.App", "Views", "SettingsWindow.xaml");
        return XDocument.Load(file).Descendants(Xaml + "StackPanel").Single(panel => (string?)panel.Attribute(X + "Name") == "SettingsPage");
    }

    /// <summary>Every settings card of the page, those of both editions.</summary>
    /// <returns>The cards.</returns>
    private static List<XElement> Cards() => [.. Page().Elements(Controls + "SettingsCard")];

    /// <summary>
    /// The repository root: the nearest folder above the test binaries that holds <c>BetterClipboard.sln</c> (as in
    /// <c>ThirdPartyCatalogTests</c>).
    /// </summary>
    /// <returns>The root folder.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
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
