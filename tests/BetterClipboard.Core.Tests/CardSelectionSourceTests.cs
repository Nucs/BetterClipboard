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
    /// The card panel draws the mark of a selected card round the row it stands in, which it cannot measure: its idea of where that
    /// is comes from the row's padding and border, from how far short of its edge WinUI fills a row, and from the frame's own
    /// thickness. Otherwise the frame would lie beside the card or over its words.
    /// </summary>
    [Fact]
    public void Mark_StandsRoundTheCard()
    {
        // ListViewItemPresenter's round fill: 4 DIPs short of the row's edge at the sides, 2 above and below. At the sides the
        // frame leaves one of them free.
        double[] unfilled = [4 - 1, 2, 4 - 1, 2];
        var row = Style("ClipItemContainerStyle");
        var frame = Style("SelectedCardFrameStyle");
        double border = Number(row["BorderThickness"]);
        double line = Number(frame["BorderThickness"]);
        double[] padding = [.. row["Padding"].Split(',').Select(Number)];

        var edge = Regex.Match(Source("Controls", "CardPanel.cs"), @"Thickness CardEdge = new\((\d+), (\d+), (\d+), (\d+)\);");
        Assert.True(edge.Success, "CardPanel's CardEdge was not found: this test reads it from the source.");
        Assert.Equal(padding.Zip(unfilled, (side, short_) => side + border - short_ + line), edge.Groups.Values.Skip(1).Select(side => Number(side.Value)));

        // Outside the card's round corner by its thickness, and the number's corner lies in the frame's.
        Assert.Equal(Number(row["CornerRadius"]) + line, Number(frame["CornerRadius"]));
        Assert.Equal(frame["CornerRadius"], Style("SelectedCardNumberStyle")["CornerRadius"].Split(',')[0]);

        static double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);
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
    /// are when only their glyph shows. None is higher than the bar, whose margins are made for its height: the list would move.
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
            Assert.Equal(bar.Attribute("MinHeight")!.Value, style.GetValueOrDefault("Height") ?? style["MinHeight"]);
            Assert.Contains(button.Attributes(), attribute => attribute.Name.LocalName == "AutomationProperties.Name");
            Assert.Contains(button.Attributes(), attribute => attribute.Name.LocalName == "ToolTipService.ToolTip");
        });
    }

    /// <summary>
    /// A click on a card, on the bar's buttons and on a group's icon counts with the keys held when it was made: asked for the
    /// keyboard as it is, a panel that is busy pastes the card the user meant to select, or shows one group alone that was to be
    /// added to the others (<c>ClickKeyChanges</c>).
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="handler">The method that handles the click.</param>
    [Theory]
    [InlineData("ClipboardFlyout.Selection.cs", "ClickCard")]
    [InlineData("ClipboardFlyout.SelectionBar.cs", "PasteSelectedButton_Click")]
    [InlineData("ClipboardFlyout.SelectionBar.cs", "CopySelectedButton_Click")]
    [InlineData("ClipboardFlyout.xaml.cs", "ClickGroup")]
    public void Clicks_CountWithTheKeysTheyWereMadeWith(string file, string handler)
    {
        string source = Source("Views", file);
        int start = source.IndexOf($"    private void {handler}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{handler} was not found in {file}.");
        int end = source.IndexOf("\n\n", start, StringComparison.Ordinal);
        string body = end < 0 ? source[start..] : source[start..end];
        Assert.Contains("KeysOfClick()", body);
        Assert.DoesNotContain("IsKeyDown(", body);
    }

    /// <summary>
    /// Neither peek opens while cards are selected: it would hide their numbers and the neighbors to be clicked next. Nor while the
    /// button is down, for it would take the release, and with it the click. A click on a picture's peek reaches the card, also one
    /// that comes too early for WinUI to tell of it.
    /// </summary>
    [Fact]
    public void Peeks_DoNotStandInTheWayOfClicks()
    {
        string picture = Regex.Match(Source("Views", "ClipboardFlyout.ImagePreview.cs"), @"private bool CanShowPeek\(\) =>[^;]*;").Value;
        string text = Regex.Match(Source("Views", "ClipboardFlyout.TextPreview.cs"), @"private bool CanShowTextPeek\(\) =>[^;]*;").Value;
        Assert.All([picture, text], rule =>
        {
            Assert.Contains("cardSelection.IsEmpty", rule);
            Assert.Contains("cardPress is null", rule);
            Assert.Contains("!MouseState.IsPrimaryButtonDown()", rule);
        });
        Assert.Contains("CardClick.CountsThroughPeek(", Source("Views", "ClipboardFlyout.PeekClicks.cs"));
        Assert.Matches(@"peekPopup\.IsOpen = true;\s+NotePeekOpened\(\);", Source("Views", "ClipboardFlyout.ImagePreview.cs"));
        Assert.Matches(@"void LookAtCardDrag\(\)\s+\{[^}]*LookForUntoldPress\(down\);", Source("Views", "ClipboardFlyout.DragOut.cs"));
    }

    /// <summary>The plain setters of a style in App.xaml.</summary>
    /// <param name="key">The style's key.</param>
    /// <returns>Its properties and their values.</returns>
    private static Dictionary<string, string> Style(string key) => XDocument.Parse(Source("App.xaml")).Descendants()
        .Single(element => element.Name.LocalName == "Style" && element.Attribute(X + "Key")?.Value == key)
        .Elements().Where(element => element.Name.LocalName == "Setter" && element.Attribute("Value") is not null)
        .ToDictionary(setter => setter.Attribute("Property")!.Value, setter => setter.Attribute("Value")!.Value);

    /// <summary>The text of one of the app's files, with LF line ends however git checked it out.</summary>
    /// <param name="path">Its path in the app's project.</param>
    /// <returns>The text.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run inside the repository.</exception>
    private static string Source(params string[] path)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return File.ReadAllText(Path.Combine([folder.FullName, "src", "BetterClipboard.App", .. path])).ReplaceLineEndings("\n");
            }
        }

        throw new InvalidOperationException("BetterClipboard.sln was not found above the tests' folder.");
    }
}
