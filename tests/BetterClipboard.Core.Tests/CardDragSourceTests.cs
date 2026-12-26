using System.Text.RegularExpressions;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// What dragging cards out of the panel (CLAUDE.md §2.94) needs from the app's sources, which these tests cannot run: the places
/// where the panel would go, act on a key or select a card while the user still holds cards of it in hand. Each of them is a line
/// that a later change can lose without anything else noticing.
/// </summary>
public sealed class CardDragSourceTests
{
    /// <summary>
    /// Whatever would take the panel away asks first whether cards are in the user's hand: another window coming to the front,
    /// with the keyboard in the panel or with the app, the late look at who is in front, and the shortcut.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="method">The method's name.</param>
    /// <param name="goes">What it does that would end the drag; the question must come before it.</param>
    [Theory]
    [InlineData("ClipboardFlyout.xaml.cs", "OnActivated", "Conceal();")]
    [InlineData("ClipboardFlyout.Focusless.cs", "HandleLeave", "Conceal();")]
    [InlineData("ClipboardFlyout.Leaving.cs", "ConcealIfUserLeft", "Conceal();")]
    [InlineData("AppController.cs", "OnHotkey", "CloseByUser(")]
    public void ThePanelStays_WhileCardsAreCarried(string file, string method, string goes)
    {
        string body = Method(file, method);
        int asked = body.IndexOf("IsCarryingCards", StringComparison.Ordinal);
        Assert.InRange(asked, 0, body.IndexOf(goes, StringComparison.Ordinal));
    }

    /// <summary>
    /// Both ways a key reaches the panel, from its own search box and from the hook, ask for the drag before anything else: Esc
    /// ends the drag and must close neither a peek nor the search nor the panel.
    /// </summary>
    /// <param name="file">The file of the handler.</param>
    /// <param name="handler">The handler.</param>
    [Theory]
    [InlineData("ClipboardFlyout.xaml.cs", "Root_PreviewKeyDown")]
    [InlineData("ClipboardFlyout.Focusless.cs", "HandleKeyWithoutFocus")]
    public void Keys_AreTheDragsFirst_BothWays(string file, string handler)
    {
        string body = Method(file, handler);
        int asked = body.IndexOf("if (TakeKeyOfCardDrag(", StringComparison.Ordinal);
        Assert.InRange(asked, 0, body.IndexOf("HidePeek();", StringComparison.Ordinal));
        Assert.InRange(asked, 0, body.IndexOf("if (TakeSelectionKey(", StringComparison.Ordinal));
        Assert.InRange(asked, 0, body.IndexOf("switch (", StringComparison.Ordinal));
    }

    /// <summary>
    /// Every look at a drag whose button is up asks whether WinUI has left it behind, and the end of a drag looks once more: the last
    /// look of a busy panel may be older than the release. A press that makes the click itself is none after a flick.
    /// </summary>
    [Fact]
    public void AReleaseThatWasMissed_IsMadeUpFor()
    {
        Assert.Contains("EndIfLeftBehind(run);", Method("ClipboardFlyout.DragOut.cs", "LookAtCardDrag"), StringComparison.Ordinal);
        Assert.Contains("press.RunsClick && CardDrag.IsClick(press.Track.Farthest, ", Method("ClipboardFlyout.DragOut.cs", "LookAtCardDrag"), StringComparison.Ordinal);
        string behind = Method("ClipboardFlyout.DragOut.cs", "EndIfLeftBehind");
        Assert.Contains("CardDrag.IsLeftBehind(", behind, StringComparison.Ordinal);

        // Many windows ask as soon as the cards are over them, so only what was asked after the release shows that they are being taken.
        Assert.Contains("run.AsksBefore = run.Content.Asks;", behind, StringComparison.Ordinal);
        Assert.Contains("run.Content.Asks > run.AsksBefore", behind, StringComparison.Ordinal);
        string finish = Method("ClipboardFlyout.DragOut.cs", "FinishCardDrag");
        Assert.InRange(finish.IndexOf(".Look(", StringComparison.Ordinal), 0, finish.IndexOf("CardDrag.EndOf(", StringComparison.Ordinal));
    }

    /// <summary>
    /// A drag that began on a peek holds that peek to its end, although it was closed at the press: WinUI tells the drag of the mouse
    /// through the peek's window, and a garbage collection that took it away left the cards hanging over the desktop (found in the QA of
    /// 2026-12-25: 41 of 356 drags, and 0 of 99 with the peek held).
    /// </summary>
    [Fact]
    public void ADragThroughAPeek_HoldsThePeek()
    {
        string through = Method("ClipboardFlyout.PeekClicks.cs", "PressThroughPeek");
        Assert.InRange(
            through.IndexOf("var peek = textPeekPopup ?? peekPopup;", StringComparison.Ordinal), 0, through.IndexOf("HidePeek();", StringComparison.Ordinal));
        Assert.Matches(@"PressCard\(card, row, press, .*, peek\);", through);
        Assert.Contains("Through = through,", Method("ClipboardFlyout.DragOut.cs", "PressCard"), StringComparison.Ordinal);
        Assert.Contains("Through = press.Through,", Method("ClipboardFlyout.DragOut.cs", "BeginCardDrag"), StringComparison.Ordinal);
    }

    /// <summary>
    /// Cards that are stored one after the other, for a group or a pin, come out in the order the list has them only when the oldest
    /// goes first: three commands dropped on a group stood at the top of their tab the wrong way round (found in the QA of
    /// 2026-12-25). And so do the ones that were pasted.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="method">The method that stores them.</param>
    [Theory]
    [InlineData("ClipboardFlyout.SelectionActions.cs", "PinSelectedCardsAsync")]
    [InlineData("ClipboardFlyout.SelectionActions.cs", "AddCardsToGroupAsync")]
    [InlineData("AppController.SeveralCards.cs", "NoteCardsUsedAsync")]
    public void CardsStoredTogether_KeepTheirOrder(string file, string method) =>
        Assert.Contains(".OldestFirst(", Method(file, method), StringComparison.Ordinal);

    /// <summary>
    /// The panel never goes, is summoned or closes for good with a drag left behind: it would go on without its panel, or put
    /// the next summon's panel away when it ends.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="method">The method.</param>
    /// <param name="call">What it must call.</param>
    [Theory]
    [InlineData("ClipboardFlyout.Summon.cs", "PutAway", "LetGoOfCards();")]
    [InlineData("ClipboardFlyout.xaml.cs", "ShowAt", "ForgetCardDrag();")]
    [InlineData("ClipboardFlyout.xaml.cs", "TearDownForExit", "DisposeCardDrag();")]
    public void ADrag_EndsWithItsPanel(string file, string method, string call) => Assert.Contains(call, Method(file, method), StringComparison.Ordinal);

    /// <summary>
    /// The mouse selects no card, opens no peek and gives no panel the keyboard while cards are dragged, and the list's click is
    /// not run beside the drag's own.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="method">The method.</param>
    [Theory]
    [InlineData("ClipboardFlyout.Navigation.cs", "CanPointerSelect")]
    [InlineData("ClipboardFlyout.ImagePreview.cs", "CanShowPeek")]
    [InlineData("ClipboardFlyout.TextPreview.cs", "CanShowTextPeek")]
    [InlineData("ClipboardFlyout.Focusless.cs", "KeyboardTakenByActivation")]
    [InlineData("ClipboardFlyout.xaml.cs", "ItemsList_ItemClick")]
    public void NothingElseHappens_WhileCardsAreDragged(string file, string method) =>
        Assert.Matches(@"\bcardDrag is (?:not )?null\b", Method(file, method));

    /// <summary>
    /// WinUI's question for the data is answered at once. While a drag waited for anything (its picture, once), cards let go in that
    /// time were lost, and once the panel's thread hung until the crash watcher ended it.
    /// </summary>
    [Fact]
    public void ADrag_WaitsForNothingToBegin()
    {
        string answer = Method("ClipboardFlyout.DragOut.cs", "OfferCards");
        Assert.DoesNotContain("await", answer, StringComparison.Ordinal);
        Assert.DoesNotContain("GetDeferral", Code(Path.Combine(AppFolder(), "Views", "ClipboardFlyout.DragOut.cs")), StringComparison.Ordinal);
    }

    /// <summary>
    /// The card under the pointer is drawn as its row draws it: the same border and corners, in the size of the card and not of its row,
    /// which WinUI leaves unfilled at its edges (a ring of the bare ground stood between the outline and the tint of a selected card, QA of
    /// 2026-12-26). The padding, so that the words stand as in the list, is <c>CardSelectionSourceTests</c>' sum.
    /// </summary>
    [Fact]
    public void TheDraggedCard_LooksLikeItsRow()
    {
        string app = File.ReadAllText(Path.Combine(AppFolder(), "App.xaml"));
        string face = StyleOf(app, "DraggedCardFaceStyle");
        string row = StyleOf(app, "ClipItemContainerStyle");
        foreach (string property in (string[])["Background", "BorderBrush", "BorderThickness", "CornerRadius"])
        {
            string setter = Regex.Match(row, $"<Setter Property=\"{property}\" Value=\"[^\"]*\" />").Value;
            Assert.NotEqual(string.Empty, setter);
            Assert.Contains(setter, face, StringComparison.Ordinal);
        }

        string picture = File.ReadAllText(Path.Combine(AppFolder(), "Controls", "DraggedCardsPicture.cs"));
        Assert.Contains("row.ActualWidth - (2 * CardTintReach.RowSide)", picture, StringComparison.Ordinal);
        Assert.Contains("row.ActualHeight - (2 * CardTintReach.RowEnd)", picture, StringComparison.Ordinal);

        // Solid but for what hides it in the panel: WinUI blends every element by itself, and the card behind shone through as a line.
        Assert.Equal(["Opacity = 0,"], Regex.Matches(picture, @"Opacity = [^,;}]+[,;}]").Select(match => match.Value));

        static string StyleOf(string xaml, string key)
        {
            int start = xaml.IndexOf($"<Style x:Key=\"{key}\"", StringComparison.Ordinal);
            Assert.True(start >= 0, $"{key} was not found in App.xaml.");
            return xaml[start..xaml.IndexOf("</Style>", start, StringComparison.Ordinal)];
        }
    }

    /// <summary>
    /// A group's icon takes no drop from the mouse: Windows would put the panel in front for it, and the app the user types in
    /// would lose the keyboard and end its rename. The cards let go there are noticed as they leave the icon.
    /// </summary>
    [Fact]
    public void GroupIcons_TakeNoDropFromTheMouse()
    {
        string accept = Method("ClipboardFlyout.DragOut.cs", "AcceptCardDrag");
        Assert.Contains("e.AcceptedOperation = byMouse ? DataPackageOperation.None : DataPackageOperation.Copy;", accept, StringComparison.Ordinal);
        string leave = Method("ClipboardFlyout.DragOut.cs", "LeaveGroupIconAsync");
        Assert.Contains("!MouseState.IsPrimaryButtonDown()", leave, StringComparison.Ordinal);
        Assert.Contains("JoinGroupAsync(run, group)", leave, StringComparison.Ordinal);
        Assert.Contains("button.DragLeave += (_, _) => _ = LeaveGroupIconAsync(button, group);", Code(Path.Combine(AppFolder(), "Views", "ClipboardFlyout.xaml.cs")), StringComparison.Ordinal);
    }

    /// <summary>
    /// The list calls every release on the card of the press a click, however far away: a flick would paste the card. Its handler
    /// asks how far the pointer went before it clicks.
    /// </summary>
    [Fact]
    public void AFlick_IsNoClick()
    {
        string body = Method("ClipboardFlyout.xaml.cs", "ItemsList_ItemClick");
        Assert.InRange(body.IndexOf("CardDrag.IsClick(press.Farthest, press.IsQuick)", StringComparison.Ordinal), 0, body.IndexOf("ClickCard(item);", StringComparison.Ordinal));
    }

    /// <summary>
    /// The list's own drag is for fingers and pens. Allowed for the mouse too, it would begin at half the way and swallow clicks
    /// of an unsteady hand, beside the panel's own drag. One place decides, so the property must not stand in XAML either.
    /// </summary>
    [Fact]
    public void TheListsOwnDrag_IsNeverTheMouses()
    {
        string place = Assert.Single(
            Directory.EnumerateFiles(Path.Combine(AppFolder(), "Views"), "ClipboardFlyout*.cs"),
            file => Regex.IsMatch(Code(file), @"\bCanDragItems\s*=[^=]"));
        Assert.Equal("ClipboardFlyout.DragOut.cs", Path.GetFileName(place));
        Assert.Contains("listPointer is PointerDeviceType.Touch or PointerDeviceType.Pen", Method("ClipboardFlyout.DragOut.cs", "ApplyListDrag"), StringComparison.Ordinal);
        Assert.DoesNotMatch(@"CanDragItems\s*=\s*""", File.ReadAllText(Path.Combine(AppFolder(), "Views", "ClipboardFlyout.xaml")));
    }

    /// <summary>A method's code, comments blanked out.</summary>
    /// <param name="file">The name of one of the app's files.</param>
    /// <param name="method">The method's name; its first declaration counts.</param>
    /// <returns>From its declaration to its end.</returns>
    private static string Method(string file, string method)
    {
        string code = Code(Directory.EnumerateFiles(AppFolder(), file, SearchOption.AllDirectories).Single(path => !path.Contains("obj", StringComparison.Ordinal)));
        var declaration = Regex.Match(code, @"\n    (?:public|internal|private) (?:static )?(?:async )?(?:void|bool|Task) " + Regex.Escape(method) + @"\(");
        Assert.True(declaration.Success, $"{method} was not found in {file}.");

        // An expression ends with its semicolon, a body with the brace at the declaration's own depth.
        int arrow = code.IndexOf("=>", declaration.Index, StringComparison.Ordinal);
        int brace = code.IndexOf("\n    {", declaration.Index, StringComparison.Ordinal);
        int end = arrow >= 0 && arrow < brace ? code.IndexOf(';', arrow) : code.IndexOf("\n    }", brace, StringComparison.Ordinal);
        return code[declaration.Index..end];
    }

    /// <summary>A file's code with its comments blanked out, with LF line ends however git checked it out.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The code.</returns>
    private static string Code(string path) => CSharpSourceScanner.StripComments(File.ReadAllText(path)).ReplaceLineEndings("\n");

    /// <summary>The folder of the app's project.</summary>
    /// <returns>Its path.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run inside the repository.</exception>
    private static string AppFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return Path.Combine(folder.FullName, "src", "BetterClipboard.App");
            }
        }

        throw new InvalidOperationException("BetterClipboard.sln was not found above the tests' folder.");
    }
}
