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

    /// <summary>
    /// What stands on the highlight color in high contrast has the color made for it, and Windows' plate behind each text would only
    /// cover the highlight: the number of a selected card, the count of the cards in hand, the word on the button that pastes them.
    /// </summary>
    [Fact]
    public void OnTheHighlight_NoPlateInHighContrast()
    {
        Assert.Equal("None", Style("SelectedCardNumberTextStyle")["HighContrastAdjustment"]);
        Assert.Equal("None", Style("DraggedCardCountTextStyle")["HighContrastAdjustment"]);
        var word = XDocument.Parse(Source("Views", "ClipboardFlyout.xaml")).Descendants().Single(element => element.Attribute(X + "Name")?.Value == "PasteSelectedWord");
        Assert.Equal("None", word.Attribute("HighContrastAdjustment")?.Value);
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
    /// A pinned panel leaves its keys to the app with every paste. What a click then begins in it goes on with keys: Enter for the
    /// selected cards, the words of a search. It takes them again for that, or Enter would send the unfinished message of a chat
    /// (found in the QA of 2026-12-25); and what a click ends, a click began: the keys are the app's again.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="handler">The method that begins or ends it.</param>
    /// <param name="asks">What it must ask for.</param>
    [Theory]
    [InlineData("ClipboardFlyout.Selection.cs", "SelectByUser", "TakeKeysAgain();")]
    [InlineData("ClipboardFlyout.SearchPlace.cs", "SearchGlass_Click", "TakeKeysAgain();")]
    [InlineData("ClipboardFlyout.Selection.cs", "ClickCard", "LeaveKeysAgain();")]
    [InlineData("ClipboardFlyout.SelectionBar.cs", "ClearSelectionButton_Click", "LeaveKeysAgain();")]
    [InlineData("ClipboardFlyout.SearchPlace.cs", "SearchGlass_Click", "LeaveKeysAgain();")]
    [InlineData("ClipboardFlyout.SearchPlace.cs", "SearchCloseButton_Click", "LeaveKeysAgain();")]
    public void WhatAClickBegins_HasThePanelsKeys(string file, string handler, string asks)
    {
        string source = Source("Views", file);
        int start = source.IndexOf($"    private void {handler}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{handler} was not found in {file}.");
        Assert.Contains(asks, source[start..source.IndexOf("\n    }", start, StringComparison.Ordinal)]);
    }

    /// <summary>
    /// A pinned panel that has left its keys to the app is still clicked, and after a paste it is busy for a moment: Ctrl and Shift go on
    /// being noted for it. Only for it, and only for as long as it shows: the panel that goes away, takes the keyboard or is summoned
    /// anew ends that.
    /// </summary>
    [Fact]
    public void APinnedPanelWithoutItsKeys_StillKnowsThoseOfAClick()
    {
        string source = Source("Views", "ClipboardFlyout.Focusless.cs");
        Assert.Contains("DisengageAsync(notesClickKeys: !isOver && focusless && presented && StaysOpen)", source);
        foreach (string ends in new[] { "private void EndFocusless()", "private void EndModeForKeyboard(" })
        {
            int start = source.IndexOf($"    {ends}", StringComparison.Ordinal);
            Assert.True(start >= 0, $"{ends} was not found.");
            string body = source[start..source.IndexOf("\n    }", start, StringComparison.Ordinal)];
            Assert.InRange(body.IndexOf("focusless = false;", StringComparison.Ordinal), 0, body.IndexOf("LeaveKeysToApp(", StringComparison.Ordinal));
        }

        Assert.Matches(@"LeaveKeysToApp\(isOver: true\);\s+\}\s+focusless = leave;", source);
    }

    /// <summary>
    /// A paste that waited for its turn gives the keys of a pinned panel to the app when it begins, but not from under the cards the
    /// user has selected meanwhile: their Enter comes next.
    /// </summary>
    [Fact]
    public void APasteThatWaited_LeavesTheKeysToNewlySelectedCards()
    {
        string source = Source("Views", "ClipboardFlyout.KeepOpen.cs");
        int start = source.IndexOf("    private void KeepOpenAfterUse(", StringComparison.Ordinal);
        Assert.True(start >= 0, "KeepOpenAfterUse was not found.");
        Assert.Contains("if (focusless && !SelectsMore)", source[start..source.IndexOf("\n    }", start, StringComparison.Ordinal)]);
        Assert.Matches(@"usedSelection = cardSelection;\s+var used = controller\.PasteCardsAsync\(", Source("Views", "ClipboardFlyout.Selection.cs"));
    }

    /// <summary>
    /// An Enter held down repeats while its paste is under way, and must not paste the current card behind it. But several cards take
    /// seconds, and the Enter for the next ones, picked meanwhile, is a new one: it is not ignored with the repeats.
    /// </summary>
    [Fact]
    public void EnterForNewCards_IsNoRepeat()
    {
        string source = Source("Views", "ClipboardFlyout.xaml.cs");
        int start = source.IndexOf("    private async Task PasteBestMatchAsync(", StringComparison.Ordinal);
        Assert.True(start >= 0, "PasteBestMatchAsync was not found.");
        string body = source[start..source.IndexOf("\n    }", start, StringComparison.Ordinal)];
        Assert.Contains("if (enterPending && !SelectsMore)", body);
        Assert.Single(Regex.Matches(body, @"if \(enterPending"));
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

        // The peek of a long text the same: Ctrl+click on it was lost, 12 of 12 (QA of 2026-12-25).
        Assert.Matches(@"popup\.IsOpen = true;\s+NotePeekOpened\(\);", Source("Views", "ClipboardFlyout.TextPreview.cs"));
        string pressed = Method("ClipboardFlyout.TextPreview.cs", "TextPeek_PointerPressed");
        Assert.Contains("CardClick.CountsThroughPeek(", pressed);
        Assert.InRange(pressed.IndexOf("PressThroughPeek(", StringComparison.Ordinal), 0, pressed.IndexOf("FrameContains(", StringComparison.Ordinal));
    }

    /// <summary>
    /// Each line is one fault of the QA of 2026-12-25 that only the running panel shows, and the call whose absence was the fault: Del on
    /// a card out of sight, Ctrl with the wheel, Ctrl+click on the shown tab, a paste's words that came back after the next one,
    /// Shift+Down before the tab's cards were there, a key ahead of the click before it, a release of Ctrl the panel never heard of.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="method">The method.</param>
    /// <param name="calls">What stands in it.</param>
    [Theory]
    [InlineData("ClipboardFlyout.SelectionActions.cs", "DeleteSelectedCards", "CardSelection.AsksBeforeDeleting(")]
    [InlineData("ClipboardFlyout.Navigation.cs", "ItemsList_PointerWheelChanged", "ScrollWithCtrl(e);")]
    [InlineData("ClipboardFlyout.xaml.cs", "Filters_SelectionChanged", "RestoreShownTab(null)")]
    [InlineData("ClipboardFlyout.SelectionBar.cs", "ShowSelectionInBar", "pasteMessage = null;")]
    [InlineData("ClipboardFlyout.SelectionBar.cs", "ShowSelectionInBar", "ViewModel.UpdateStatusAsync();")]
    [InlineData("ClipboardFlyout.Selection.cs", "FollowPresses", "EndPress(e, released: true)")]
    [InlineData("ClipboardFlyout.Selection.cs", "EndPress", "FinishLostClick(press);")]
    [InlineData("ClipboardFlyout.Selection.cs", "FinishLostClick", "ClickCard(lost.Card, press);")]
    [InlineData("ClipboardFlyout.DragOut.cs", "LookAtCardDrag", "press.At > clickDoneAt")]
    [InlineData("ClipboardFlyout.Navigation.cs", "MoveVertical", "ViewModel.ShowsAnotherView")]
    [InlineData("ClipboardFlyout.Focusless.cs", "OnFocuslessKey", "HandleNextFocuslessKey)")]
    [InlineData("ClipboardFlyout.Focusless.cs", "HandleNextFocuslessKey", "KeyAfterClick.Waits(")]
    [InlineData("ClipboardFlyout.Selection.cs", "EndPress", "clickDoneAt = ")]
    [InlineData("ClipboardFlyout.Selection.cs", "ClickCard", "CardClick.GoesOnSelecting(")]
    [InlineData("ClipboardFlyout.xaml.cs", "IsDownOnThisThread", "KeyboardInput.ForgetMissedReleases()")]
    [InlineData("../AppController.Paste.cs", "RunDeliveryAsync", "KeyboardInput.ForgetMissedReleases();")]
    [InlineData("../../BetterClipboard.Windows/Input/ForegroundHelper.cs", "Activate", "KeyboardInput.ForgetMissedReleases();")]
    public void WhatTheQaFound_StaysMended(string file, string method, string calls) => Assert.Contains(calls, Method(file, method));

    /// <summary>
    /// Whether the window is a terminal is asked before the cards are read: a paste of several cards would otherwise be planned for it
    /// as for any window, and a terminal pastes the first file of a list at most.
    /// </summary>
    [Fact]
    public void ATerminal_IsKnownBeforeThePlan() => Assert.Contains(
        "PastePlan.MannerFor(plainText, canPaste, PasteHands.IntoATerminal(delivery.Target))", Method("../AppController.SeveralCards.cs", "PasteCardsAsync"));

    /// <summary>The question before several cards are deleted says what the tested text says, with the pinned ones counted.</summary>
    [Fact]
    public void TheQuestionBeforeDeleting_CountsThePinnedOnes() => Assert.Contains(
        "SeveralCardsText.DeleteNotes(cards.Count, notShown, cards.Count(card => card.IsPinned))", Method("ClipboardFlyout.SelectionActions.cs", "AskBeforeDeleting"));

    /// <summary>
    /// With the bottom bar hidden, the selection's bar comes up where the last cards stood, under the mouse that just clicked one: the
    /// same click again, to take the card out, hit <em>Paste</em>. It takes no click before the mouse has moved.
    /// </summary>
    [Fact]
    public void ABarUnderTheMouse_WaitsForAMove()
    {
        Assert.Contains("KeepBarOutOfClick();", Method("ClipboardFlyout.SearchPlace.cs", "ApplyBottomBar"));
        Assert.Contains("BottomBar.IsHitTestVisible = false;", Method("ClipboardFlyout.SelectionBar.cs", "KeepBarOutOfClick"));
        Assert.Contains("LetBarTakeClicks(", Method("ClipboardFlyout.Selection.cs", "FollowPresses"));
        Assert.Contains("BottomBar.IsHitTestVisible = true;", Method("ClipboardFlyout.SelectionBar.cs", "LetBarTakeClicks"));
    }

    /// <summary>The plain setters of a style in App.xaml.</summary>
    /// <param name="key">The style's key.</param>
    /// <returns>Its properties and their values.</returns>
    private static Dictionary<string, string> Style(string key) => XDocument.Parse(Source("App.xaml")).Descendants()
        .Single(element => element.Name.LocalName == "Style" && element.Attribute(X + "Key")?.Value == key)
        .Elements().Where(element => element.Name.LocalName == "Setter" && element.Attribute("Value") is not null)
        .ToDictionary(setter => setter.Attribute("Property")!.Value, setter => setter.Attribute("Value")!.Value);

    /// <summary>The body of a method, from its signature to its end.</summary>
    /// <param name="file">The file, from the folder of the views.</param>
    /// <param name="name">The method's name; the first one of that name that is declared there.</param>
    /// <returns>Its text.</returns>
    private static string Method(string file, string name)
    {
        string source = Source(["Views", .. file.Split('/')]);
        var start = Regex.Match(source, $@"^    (?:(?:private|public|internal|static|async|unsafe) )+[\w<>?\[\]\(\), \.]*? ?{name}\(", RegexOptions.Multiline);
        Assert.True(start.Success, $"{name} was not found in {file}.");
        int end = source.IndexOf("\n    }", start.Index, StringComparison.Ordinal);
        int next = source.IndexOf("\n    /// ", start.Index, StringComparison.Ordinal);

        // An expression body has no brace of its own: it ends where the next member's description begins.
        return source[start.Index..(next >= 0 && next < end ? next : end)];
    }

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
