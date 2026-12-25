using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// What the selection of several cards (CLAUDE.md §2.94) needs from the app's sources, which these tests cannot run: numbers and
/// keys that stand in two places and must stay the same in both.
/// </summary>
public sealed class CardSelectionSourceTests
{
    /// <summary>XAML's own namespace, of <c>x:Key</c> and <c>x:Name</c>.</summary>
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>
    /// The card panel draws the mark of a selected card on the edge of the row it stands in, which it cannot measure: its idea of
    /// that edge is the row's padding and border. Otherwise the frame would lie beside the card's edge.
    /// </summary>
    [Fact]
    public void Mark_StandsOnTheCardsEdge()
    {
        var row = Style("ClipItemContainerStyle");
        double border = double.Parse(row["BorderThickness"], CultureInfo.InvariantCulture);
        double[] padding = [.. row["Padding"].Split(',').Select(side => double.Parse(side, CultureInfo.InvariantCulture))];

        var edge = Regex.Match(Source("Controls", "CardPanel.cs"), @"Thickness CardEdge = new\((\d+), (\d+), (\d+), (\d+)\);");
        Assert.True(edge.Success, "CardPanel's CardEdge was not found: this test reads it from the source.");
        Assert.Equal(padding.Select(side => side + border), edge.Groups.Values.Skip(1).Select(side => double.Parse(side.Value, CultureInfo.InvariantCulture)));

        // The frame covers the card's own border, round corners included.
        Assert.Equal(row["CornerRadius"], Style("SelectedCardFrameStyle")["CornerRadius"]);
    }

    /// <summary>The list's cards take their number from the selection; without the binding nothing would show that a card is selected.</summary>
    [Fact]
    public void Cards_ShowTheirNumber()
    {
        var card = XDocument.Parse(Source("Views", "ClipboardFlyout.xaml")).Descendants()
            .Single(element => element.Name.LocalName == "ListView.ItemTemplate").Descendants().Single(element => element.Name.LocalName == "CardPanel");
        Assert.Equal("{x:Bind SelectionNumber, Mode=OneWay}", card.Attribute("Number")?.Value);
    }

    /// <summary>
    /// Both ways a key reaches the panel, from its own search box and from the hook, know the selected cards alike: they are asked
    /// before the panel's own keys, Shift goes along with every key that moves through the rows, and Esc gives the selection up
    /// after what lies over the panel and before the search and the panel itself.
    /// </summary>
    /// <param name="file">The file of the handler.</param>
    /// <param name="handler">The handler.</param>
    [Theory]
    [InlineData("ClipboardFlyout.xaml.cs", "Root_PreviewKeyDown")]
    [InlineData("ClipboardFlyout.Focusless.cs", "HandleKeyWithoutFocus")]
    public void Keys_ReachTheSelectionBothWays(string file, string handler)
    {
        string source = Source("Views", file);
        int start = source.IndexOf($"    private void {handler}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{handler} was not found in {file}.");
        string body = source[start..source.IndexOf("\n    }", start, StringComparison.Ordinal)];

        int asked = body.IndexOf("if (TakeSelectionKey(", StringComparison.Ordinal);
        Assert.InRange(asked, 0, body.IndexOf("switch (", StringComparison.Ordinal));
        Assert.Contains("CardSelectionKeys.ForMove(ctrl, shift)", body);
        Assert.Equal(4, Regex.Count(body, @"MoveVertical\("));
        Assert.Equal(4, Regex.Count(body, @"MoveVertical\([^;]+, repeat, cards\);"));

        string[] escapes = [.. Regex.Matches(body, @"case VirtualKey\.Escape( when (?<when>[^\n]+))?:").Select(match => match.Groups["when"].Value)];
        Assert.Equal("!cardSelection.IsEmpty", escapes[^2]);
        Assert.Equal(string.Empty, escapes[^1]);
        Assert.Contains("KeepOpenTip.IsOpen", escapes);
    }

    /// <summary>
    /// The buttons of the bar that counts the selected cards leave the keyboard with the search box or the app, and say what they
    /// are when only their glyph shows.
    /// </summary>
    [Fact]
    public void Bar_TakesNoKeyboard_AndHasNames()
    {
        var bar = XDocument.Parse(Source("Views", "ClipboardFlyout.xaml")).Descendants().Single(element => element.Attribute(X + "Name")?.Value == "SelectionBar");
        XElement[] buttons = [.. bar.Elements().Where(element => element.Name.LocalName == "Button")];
        Assert.Equal(3, buttons.Length);
        Assert.All(buttons, button =>
        {
            var style = Style(Regex.Match(button.Attribute("Style")!.Value, @"StaticResource (\w+)").Groups[1].Value);
            Assert.Equal("False", style["AllowFocusOnInteraction"]);
            Assert.Equal("False", style["IsTabStop"]);
            Assert.Equal(style["Height"], bar.Attribute("Height")!.Value);
            Assert.Contains(button.Attributes(), attribute => attribute.Name.LocalName == "AutomationProperties.Name");
            Assert.Contains(button.Attributes(), attribute => attribute.Name.LocalName == "ToolTipService.ToolTip");
        });
    }

    /// <summary>The plain setters of a style in App.xaml.</summary>
    /// <param name="key">The style's key.</param>
    /// <returns>Its properties and their values.</returns>
    private static Dictionary<string, string> Style(string key) => XDocument.Parse(Source("App.xaml")).Descendants()
        .Single(element => element.Name.LocalName == "Style" && element.Attribute(X + "Key")?.Value == key)
        .Elements().Where(element => element.Name.LocalName == "Setter" && element.Attribute("Value") is not null)
        .ToDictionary(setter => setter.Attribute("Property")!.Value, setter => setter.Attribute("Value")!.Value);

    /// <summary>The text of one of the app's files.</summary>
    /// <param name="path">Its path in the app's project.</param>
    /// <returns>The text.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run inside the repository.</exception>
    private static string Source(params string[] path)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return File.ReadAllText(Path.Combine([folder.FullName, "src", "BetterClipboard.App", .. path]));
            }
        }

        throw new InvalidOperationException("BetterClipboard.sln was not found above the tests' folder.");
    }
}
