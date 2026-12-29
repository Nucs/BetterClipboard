using System.Text.RegularExpressions;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// What pasting where cards are let go (CLAUDE.md §2.95) needs from the sources of the app and of its Windows side, which these tests cannot run: the order of
/// steps, and the panel that must never stay behind invisible. Each is a line a later change can lose without anything else noticing.
/// </summary>
public sealed class DropPasteSourceTests
{
    /// <summary>
    /// Whatever ends the panel's use, or begins the next one, makes it whole again: put away, summoned, gone from the screen where Windows cannot cloak it, and the end
    /// of every drag, failed ones included. A panel that stayed see-through would look like an app that no longer opens.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="method">The method.</param>
    /// <param name="after">What must come before it, so that nobody sees the panel jump back; empty for nothing.</param>
    /// <param name="call">The call.</param>
    [Theory]
    [InlineData("ClipboardFlyout.Summon.cs", "PutAway", "WindowInterop.SetCloaked(hwnd, true);", "ComeBack(asideFor);")]
    [InlineData("ClipboardFlyout.Summon.cs", "FinishPuttingAway", "AppWindow.Hide();", "ComeBack(asideFor);")]
    [InlineData("ClipboardFlyout.DragOut.cs", "ForgetCardDrag", "", "ComeBack(asideFor);")]
    [InlineData("ClipboardFlyout.DragOut.cs", "FinishCardDrag", "finally", "ComeBack(run);")]
    [InlineData("ClipboardFlyout.DragOut.cs", "SettleAfterCardDragAsync", "Dismiss(restoreFocus: false);", "ComeBack(run);")]
    [InlineData("ClipboardFlyout.DropPaste.cs", "PasteWhereLetGoAsync", "await controller.PasteCardsAsync(", "ComeBack(run);")]
    [InlineData("ClipboardFlyout.DropPaste.cs", "LeaveDropToProgram", "if (cardDrag is { IsHeld: false })", "ComeBack(asideFor);")]
    [InlineData("ClipboardFlyout.KeepOpen.cs", "BringForward", "if (!IsOpen)", "LeaveDropToProgram();")]
    public void ThePanel_IsMadeWholeAgain(string file, string method, string after, string call)
    {
        string body = Method(App(file), method);
        int before = body.IndexOf(after, StringComparison.Ordinal);
        Assert.True(before >= 0, $"{after} was not found in {method}.");
        Assert.True(body.IndexOf(call, before, StringComparison.Ordinal) > before, $"{method} does not call {call} after {after}.");
    }

    /// <summary>
    /// A pinned panel is back in its place as soon as the cards are let go (the owner in the design review of 2026-12-26: "if we pinned the window, the window reappears after
    /// drop"). Where BetterClipboard pastes them it comes with the click already: after the paste would be seconds later for several cards. Where a program takes them, the pin keeps
    /// the use from putting the panel away.
    /// </summary>
    [Fact]
    public void APinnedPanel_IsBackOnceTheCardsAreLetGo()
    {
        Assert.Contains(
            "Clicked: () => DispatcherQueue.TryEnqueueGuarded(() => ComeBack(run))",
            Method(App("ClipboardFlyout.DropPaste.cs"), "PasteWhereLetGoAsync"), StringComparison.Ordinal);
        string dismiss = Method(App("ClipboardFlyout.xaml.cs"), "Dismiss");
        int pinned = dismiss.IndexOf("if (StaysOpen)", StringComparison.Ordinal);
        Assert.InRange(pinned, 0, dismiss.IndexOf("CloseByUser(restoreFocus);", StringComparison.Ordinal));
        Assert.InRange(dismiss.IndexOf("return;", pinned, StringComparison.Ordinal), pinned, dismiss.IndexOf("CloseByUser(restoreFocus);", StringComparison.Ordinal));
    }

    /// <summary>
    /// A summon reaches <c>ForgetCardDrag</c> before the panel is placed and shown, and only the one place there is makes the window see-through.
    /// </summary>
    [Fact]
    public void OnePlaceAlone_MakesThePanelSeeThrough()
    {
        string show = Method(App("ClipboardFlyout.xaml.cs"), "ShowAt");
        Assert.InRange(show.IndexOf("ForgetCardDrag();", StringComparison.Ordinal), 0, show.IndexOf("PresentAsync(", StringComparison.Ordinal));
        string place = Assert.Single(Directory.EnumerateFiles(Path.Combine(Folder("BetterClipboard.App"), "Views"), "*.cs"), file => Code(file).Contains("WindowInterop.ShowThrough(", StringComparison.Ordinal));
        Assert.Equal("ClipboardFlyout.DropPaste.cs", Path.GetFileName(place));
        Assert.Contains("asideFor = run;", Method(App("ClipboardFlyout.DropPaste.cs"), "StandAside"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The sign lies over the user's field and catches the mouse. It goes before anybody asks what is under the pointer, before the click, and when a drag does not
    /// end after its button came up; and it is asked away again whenever a drag is forgotten.
    /// </summary>
    [Fact]
    public void TheSign_GoesBeforeAnythingIsClicked()
    {
        string finish = Method(App("ClipboardFlyout.DragOut.cs"), "FinishCardDrag");
        int hidden = finish.IndexOf("dropSign?.Hide();", StringComparison.Ordinal);
        int place = finish.IndexOf("await FindPlaceAsync(run)", StringComparison.Ordinal);
        int end = finish.IndexOf("CardDrag.EndOf(", StringComparison.Ordinal);
        Assert.InRange(hidden, 0, place);
        Assert.InRange(place, hidden, end);
        Assert.Contains("dropSign?.Hide();", Method(App("ClipboardFlyout.DragOut.cs"), "ForgetCardDrag"), StringComparison.Ordinal);
        Assert.Contains("TakeSignDown(", Method(App("ClipboardFlyout.DragOut.cs"), "LookAtCardDrag"), StringComparison.Ordinal);
        string look = Method(Windows("DropPlaceFinder.cs"), "Look");
        Assert.InRange(look.IndexOf("sign?.Hide();", StringComparison.Ordinal), 0, look.IndexOf("Find(at)", StringComparison.Ordinal));
    }

    /// <summary>
    /// The panel lets the mouse through before the look at what lies under the cards: over its own place the look would find the panel otherwise, and the cards let go there
    /// would go nowhere.
    /// </summary>
    [Fact]
    public void ThePanelStandsAside_BeforeTheLook()
    {
        string look = Method(App("ClipboardFlyout.DragOut.cs"), "LookAtCardDrag");
        Assert.InRange(look.IndexOf("StandAside(run, at, now);", StringComparison.Ordinal), 0, look.IndexOf("LookUnderCards(run, at);", StringComparison.Ordinal));
    }

    /// <summary>
    /// Cards thrown so quickly that nobody looked before the button came up are looked for right after it, by the timer or by the end of the drag, whichever comes first; and
    /// the sign is not put up for that: the drag is over, and it would only catch the user's next click.
    /// </summary>
    [Fact]
    public void AThrowNobodySaw_IsLookedForAfterwards()
    {
        Assert.Contains("if (run.LetGoAt is null)", Method(App("ClipboardFlyout.DragOut.cs"), "LookAtCardDrag"), StringComparison.Ordinal);
        string finish = Method(App("ClipboardFlyout.DragOut.cs"), "FinishCardDrag");
        int unseen = finish.IndexOf("if (!track.IsHeld)", StringComparison.Ordinal);
        Assert.InRange(unseen, finish.IndexOf("track.Look(", StringComparison.Ordinal), finish.IndexOf("await FindPlaceAsync(run)", StringComparison.Ordinal));
        string paste = App("ClipboardFlyout.DropPaste.cs");
        Assert.Contains("(run.Track is { EndedUnseen: true } ? now : null)", Method(paste, "LookWhereLetGo"), StringComparison.Ordinal);
        Assert.Contains("&& run.IsHeld)", Method(paste, "LookUnderCards"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The order of the paste: the window comes to the front, the click puts the caret, and only then are the cards read and pasted. A click that could not be made ends in a
    /// copy, never in a paste at another place; and it is told apart from a window that runs as administrator, about which the user is told something else.
    /// </summary>
    [Fact]
    public void TheClick_ComesBeforeThePaste()
    {
        string cards = Method(App("AppController.SeveralCards.cs"), "PasteCardsAsync");
        int front = cards.IndexOf("delivery.Activate();", StringComparison.Ordinal);
        int click = cards.IndexOf("bool pointed = await delivery.PointAsync()", StringComparison.Ordinal);
        int read = cards.IndexOf("PastePlan.MakeAsync(", StringComparison.Ordinal);
        Assert.InRange(front, 0, click);
        Assert.InRange(click, front, read);
        Assert.Contains("bool canPaste = delivery.Inject && pointed && ", cards, StringComparison.Ordinal);
        Assert.Contains("return !pointed ? PasteOutcome.NotForeground", cards, StringComparison.Ordinal);
    }

    /// <summary>
    /// After the click the paste waits until the field has the keyboard: File Explorer's got it 28 to 45 ms later, just when the Ctrl+V came (live check of 2026-12-26). The panel comes
    /// back before that wait, for only the click needed it out of the way.
    /// </summary>
    [Fact]
    public void TheField_IsWaitedForAfterTheClick()
    {
        string paste = App("AppController.Paste.cs");
        string point = paste[paste.IndexOf("public async Task<bool> PointAsync()", StringComparison.Ordinal)..paste.IndexOf("public async Task HoldKeysAsync()", StringComparison.Ordinal)];
        int click = point.IndexOf("PointerClick.At(spot.Place, spot.At)", StringComparison.Ordinal);
        int back = point.IndexOf("spot.Clicked();", StringComparison.Ordinal);
        int wait = point.IndexOf("FieldKeyboard.WaitFor(spot.Place);", StringComparison.Ordinal);
        Assert.InRange(click, 0, back);
        Assert.InRange(point.IndexOf("if (pointed)", StringComparison.Ordinal), back, wait);
        Assert.InRange(wait, back, point.IndexOf("return pointed;", StringComparison.Ordinal));
    }

    /// <summary>
    /// A field its program draws is asked afterwards whether it pasted, and only where cards were let go on one, while its window is in front: no other paste asks a program through
    /// accessibility, for that is not free for every one.
    /// </summary>
    [Fact]
    public void ADrawnField_IsAskedWhetherItPasted()
    {
        Assert.Contains("{ IntoDrawnField = spot?.Place.IsDrawn == true };", App("AppController.SeveralCards.cs"), StringComparison.Ordinal);
        Assert.Contains("PasteInjector.PasteIntoWithOutcomeAsync(target, writtenAt, last, series, IntoDrawnField)", Windows("PasteHands.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("PasteIntoWithOutcomeAsync(delivery.Target, delivery.ActivatedAt, timeline, ", App("AppController.Paste.cs"), StringComparison.Ordinal);
        Assert.Contains("using var accessibility = intoDrawnField ? AccessibilityOrNone() : null;", Windows("PasteInjector.cs"), StringComparison.Ordinal);
        Assert.Contains("ForegroundHelper.IsForeground(target) ? accessibility.StateOfFieldWithKeyboard() : null", Windows("PasteInjector.cs"), StringComparison.Ordinal);
        Assert.Contains("ForegroundHelper.IsForeground(place.Window) ? accessibility.FieldWithKeyboard() : null", Windows("FieldKeyboard.cs"), StringComparison.Ordinal);
    }

    /// <summary>
    /// "Paste here" pastes there, whatever *Paste after choosing an item* says, and into the window under the cards instead of the one the user came from.
    /// </summary>
    [Fact]
    public void ThePlace_DecidesWhereThePasteGoes()
    {
        string paste = App("AppController.Paste.cs");
        Assert.Contains("nint target = spot?.Place.Window ?? pasteTarget?.TargetWindow ?? 0;", paste, StringComparison.Ordinal);
        Assert.Contains("bool pasteOnSelect = spot is not null || Settings.Current.PasteOnSelect;", paste, StringComparison.Ordinal);
    }

    /// <summary>
    /// The pointer's shape is asked of the real pointer, and it is the real mouse that is moved for it; what follows from that is tested on windows (<c>DropPlaceFinderTests</c>).
    /// </summary>
    [Fact]
    public void ThePointer_IsTheRealOne()
    {
        string finder = Windows("DropPlaceFinder.cs");
        Assert.Contains("this.showsText = showsText ?? IsTextPointer;", finder, StringComparison.Ordinal);
        Assert.Contains("this.nudge = nudge ?? PointerClick.Nudge;", finder, StringComparison.Ordinal);
    }

    /// <summary>
    /// The end of a drag waits for a place that shows itself late, but not on the panel itself, and no longer than this use of the panel lasts. The looks at the mouse go on
    /// meanwhile: they must not take the drag, which is over, for one that WinUI left behind, and end it as given up.
    /// </summary>
    [Fact]
    public void TheWaitForAPlace_BelongsToThisUseOfThePanel()
    {
        Assert.Contains(
            "run.Finder is { } finder && run.Under != hwnd ? await finder.WaitForPlaceAsync(run.At, () => ReferenceEquals(cardDrag, run)) : null;",
            Method(App("ClipboardFlyout.DropPaste.cs"), "FindPlaceAsync") + ";", StringComparison.Ordinal);
        Assert.Contains("if (run.IsOver || ", Method(App("ClipboardFlyout.DragOut.cs"), "EndIfLeftBehind"), StringComparison.Ordinal);
    }

    /// <summary>
    /// What the user types after letting go of the cards is meant for the program under them, and must not end in the search of a panel nobody can see: its keys go on to
    /// the app from the first look after the button came up, and come back to it with the panel.
    /// </summary>
    [Fact]
    public void KeysTypedWhileThePanelIsOutOfSight_AreTheApps()
    {
        string look = Method(App("ClipboardFlyout.DragOut.cs"), "LookAtCardDrag");
        int released = look.IndexOf("LookWhereLetGo(run, at);", StringComparison.Ordinal);
        Assert.True(released > 0);
        Assert.InRange(look.IndexOf("LeaveKeysWhileAside();", StringComparison.Ordinal), released, look.IndexOf("EndIfLeftBehind(run);", StringComparison.Ordinal));
        string paste = App("ClipboardFlyout.DropPaste.cs");
        Assert.Contains("if (IsAside && focuslessInput is { } input)", Method(paste, "LeaveKeysWhileAside"), StringComparison.Ordinal);
        Assert.Contains("input.LetsKeysPass = false;", Method(paste, "ComeBack"), StringComparison.Ordinal);
    }

    /// <summary>
    /// Every press and release of the click carries its place in itself. Sent as a move before them, even in the same call, the place was lost to the next move of the user's
    /// hand: the press went to where the hand was, once onto a dialog's Cancel button (live check of 2026-12-26).
    /// </summary>
    [Fact]
    public void ThePress_CarriesItsPlace()
    {
        string click = Windows("PointerClick.cs");
        Assert.Contains("ToPlace = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;", click, StringComparison.Ordinal);
        Assert.Equal(["ToPlace", "ToPlace", "ToPlace"], Regex.Matches(Method(click, "At"), @"\bEvent\((?<flags>\w+)").Select(match => match.Groups["flags"].Value));
    }

    /// <summary>
    /// Where the cards were let go is told by a trail of its own that no busy moment of the panel interrupts. It begins before the picture of the cards is made, and the last look
    /// of the drag is taken at its end, by the timer or by the drag's end, whichever comes first.
    /// </summary>
    [Fact]
    public void TheSpot_IsWhereTheButtonCameUp()
    {
        string drag = App("ClipboardFlyout.DragOut.cs");
        string begin = Method(drag, "BeginCardDrag");
        Assert.InRange(begin.IndexOf("Trail = MouseTrail.Follow(),", StringComparison.Ordinal), 0, begin.IndexOf("PictureOf(", StringComparison.Ordinal));
        Assert.Contains("run.Trail?.Dispose();", Method(drag, "FinishCardDrag"), StringComparison.Ordinal);
        Assert.Contains("LookWhereLetGo(run, at);", Method(drag, "LookAtCardDrag"), StringComparison.Ordinal);
        Assert.Contains("LookWhereLetGo(run, at);", Method(drag, "FinishCardDrag"), StringComparison.Ordinal);
        Assert.Contains("run.Trail?.WhereLetGo() ??", Method(App("ClipboardFlyout.DropPaste.cs"), "LookWhereLetGo"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The card hangs below the pointer by a ground nobody sees: WinUI holds a drag's picture by its corner at the most, and cuts off what is wholly transparent around it. Without
    /// the ground the card covers the line again, and the caret the program shows in it.
    /// </summary>
    [Fact]
    public void TheDraggedCard_HangsBelowThePointer()
    {
        string picture = App("DraggedCardsPicture.cs");
        Assert.Contains("whole.Padding = new Thickness(CardDragPicture.Beside, CardDragPicture.Below - overlap, 0, 0);", picture, StringComparison.Ordinal);
        Assert.Contains("return (whole, press.GetTransformedPoint(new Placed(default)));", picture, StringComparison.Ordinal);
        Assert.Contains("Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(1, ", picture, StringComparison.Ordinal);
    }

    /// <summary>
    /// The click BetterClipboard makes is no click of the user's: the hook that tells the panel when the user goes elsewhere passes over it, by the mark every event of
    /// it carries.
    /// </summary>
    [Fact]
    public void OurOwnClick_IsNotTheUsers()
    {
        Assert.Contains("data->dwExtraInfo != (nuint)KeyboardInput.OwnInjectionMarker", Windows("FocuslessPanelInput.cs"), StringComparison.Ordinal);
        Assert.Contains("dwExtraInfo = KeyboardInput.OwnInjectionMarker", Method(Windows("PointerClick.cs"), "Event"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The sign never takes a drop: Windows puts the window that takes one in front, and a rename in File Explorer ends with that. Its words stand alone beside the
    /// pointer, without the "no" and without the card, which would cover the text the user aims at.
    /// </summary>
    [Fact]
    public void TheSign_TakesNothing()
    {
        string sign = Windows("DropSign.cs");
        Assert.Equal(["DataPackageOperation.None"], Regex.Matches(sign, @"DataPackageOperation\.\w+").Select(match => match.Value).Distinct());
        string enter = Method(sign, "EnterAsync");
        Assert.Contains("dragUIOverride.Caption = words;", enter, StringComparison.Ordinal);
        Assert.Contains("dragUIOverride.IsGlyphVisible = false;", enter, StringComparison.Ordinal);
        Assert.Contains("dragUIOverride.IsContentVisible = false;", enter, StringComparison.Ordinal);
    }

    /// <summary>
    /// A panel that stands aside while a program still works on the drop cannot be seen, so the shortcut brings it back instead of closing it.
    /// </summary>
    [Fact]
    public void TheShortcut_BringsAPanelThatStandsAsideBack() =>
        Assert.Contains("PanelShortcut.Decide(window.IsOpen && !window.IsAside, ", Method(App("AppController.cs"), "OnHotkey"), StringComparison.Ordinal);

    /// <summary>A method's code, comments blanked out.</summary>
    /// <param name="code">The code of its file.</param>
    /// <param name="method">The method's name; its first declaration counts.</param>
    /// <returns>From its declaration to its end.</returns>
    private static string Method(string code, string method)
    {
        var declaration = Regex.Match(code, @"\n    (?:public|internal|private) (?:static )?(?:async )?[\w<>?\[\], ]+ " + Regex.Escape(method) + @"\(");
        Assert.True(declaration.Success, $"{method} was not found.");

        // An expression ends with its semicolon, a body with the brace at the declaration's own depth.
        int arrow = code.IndexOf("=>", declaration.Index, StringComparison.Ordinal);
        int brace = code.IndexOf("\n    {", declaration.Index, StringComparison.Ordinal);
        int end = arrow >= 0 && (brace < 0 || arrow < brace) ? code.IndexOf(';', arrow) : code.IndexOf("\n    }", brace, StringComparison.Ordinal);
        return code[declaration.Index..end];
    }

    /// <summary>One of the app's files, comments blanked out.</summary>
    /// <param name="file">Its name.</param>
    /// <returns>Its code.</returns>
    private static string App(string file) => Code(Find("BetterClipboard.App", file));

    /// <summary>One of the files of the Windows side, comments blanked out.</summary>
    /// <param name="file">Its name.</param>
    /// <returns>Its code.</returns>
    private static string Windows(string file) => Code(Find("BetterClipboard.Windows", file));

    /// <summary>The one file of a name in a project.</summary>
    /// <param name="project">The project.</param>
    /// <param name="file">The name.</param>
    /// <returns>Its path.</returns>
    private static string Find(string project, string file) =>
        Directory.EnumerateFiles(Folder(project), file, SearchOption.AllDirectories).Single(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    /// <summary>A file's code with its comments blanked out, with LF line ends however git checked it out.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The code.</returns>
    private static string Code(string path) => CSharpSourceScanner.StripComments(File.ReadAllText(path)).ReplaceLineEndings("\n");

    /// <summary>The folder of a project.</summary>
    /// <param name="project">Its name.</param>
    /// <returns>Its path.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run inside the repository.</exception>
    private static string Folder(string project)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return Path.Combine(folder.FullName, "src", project);
            }
        }

        throw new InvalidOperationException("BetterClipboard.sln was not found above the tests' folder.");
    }
}
