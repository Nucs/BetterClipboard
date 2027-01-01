using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Which places take cards by a paste because they take no drop (<see cref="DropPlaces"/>, CLAUDE.md §2.95). The classes and what the
/// windows say of themselves were read from the real ones (<c>tools/probes/drop_paste_lab</c>).
/// </summary>
public sealed class DropPlacesTests
{
    /// <summary>
    /// A field that never asked Windows for drops is a place, whatever its toolkit calls it; one that did takes them itself. Windows Forms'
    /// field for formatted text asks and then refuses, so it is the one exception.
    /// </summary>
    /// <param name="windowClass">The window's class.</param>
    /// <param name="registered">Whether it asked for drops.</param>
    /// <param name="edit">Whether it says it is a field.</param>
    /// <param name="readOnly">Whether it is locked.</param>
    /// <param name="expected">What it is.</param>
    [Theory]
    [InlineData("Edit", false, true, false, DropPlaceKind.TextBox)]
    [InlineData("WindowsForms10.EDIT.app.0.141b42a_r6_ad1", false, true, false, DropPlaceKind.TextBox)]
    [InlineData("TEdit", false, true, false, DropPlaceKind.TextBox)]
    [InlineData("Edit", true, true, false, DropPlaceKind.None)]
    [InlineData("Edit", false, true, true, DropPlaceKind.None)]
    [InlineData("RICHEDIT50W", false, true, false, DropPlaceKind.RichTextBox)]
    [InlineData("RichEditD2DPT", true, true, false, DropPlaceKind.None)]
    [InlineData("WindowsForms10.RichEdit20W.app.0.141b42a_r6_ad1", true, true, false, DropPlaceKind.RichTextBox)]
    [InlineData("WindowsForms10.RICHEDIT50W.app.0.2bf8098_r3_ad1", true, true, false, DropPlaceKind.RichTextBox)]
    [InlineData("WindowsForms10.RichEdit20W.app.0.141b42a_r6_ad1", true, true, true, DropPlaceKind.None)]
    [InlineData("ConsoleWindowClass", false, false, false, DropPlaceKind.Console)]
    [InlineData("IHWindowClass", false, false, false, DropPlaceKind.Screen)]
    [InlineData("OPWindowClass_mstscax", false, false, false, DropPlaceKind.Screen)]
    [InlineData("OPContainerClass", false, false, false, DropPlaceKind.Screen)]
    [InlineData("UIContainerClass", false, false, false, DropPlaceKind.Screen)]
    [InlineData("UIMainClass_mstscax", false, false, false, DropPlaceKind.Screen)]
    [InlineData("TscShellContainerClass", false, false, false, DropPlaceKind.None)]
    [InlineData("Button", false, false, false, DropPlaceKind.None)]
    [InlineData("SysListView32", true, false, false, DropPlaceKind.None)]
    [InlineData("Chrome_RenderWidgetHostHWND", true, false, false, DropPlaceKind.None)]
    [InlineData("Shell_TrayWnd", false, false, false, DropPlaceKind.None)]
    [InlineData("", false, false, false, DropPlaceKind.None)]
    public void WhatAWindowIs(string windowClass, bool registered, bool edit, bool readOnly, DropPlaceKind expected) =>
        Assert.Equal(expected, DropPlaces.KindOf(new DropWindowTraits(windowClass, registered, edit, readOnly)));

    /// <summary>
    /// Only windows XAML draws into are asked for their fields through accessibility: a browser would turn on its whole support for it, and a terminal, which XAML draws as well, would do
    /// several times the work at every change of its text from then on.
    /// </summary>
    /// <param name="windowClass">The window's class.</param>
    /// <param name="draws">Whether its fields are no windows of their own.</param>
    [Theory]
    [InlineData("Microsoft.UI.Content.DesktopChildSiteBridge", true)]
    [InlineData("Windows.UI.Composition.DesktopWindowContentBridge", false)]
    [InlineData("CASCADIA_HOSTING_WINDOW_CLASS", false)]
    [InlineData("Windows.UI.Core.CoreWindow", true)]
    [InlineData("Windows.UI.Input.InputSite.WindowClass", false)]
    [InlineData("Chrome_WidgetWin_1", false)]
    [InlineData("MozillaWindowClass", false)]
    [InlineData("Edit", false)]
    public void WhoseFieldsAreDrawn(string windowClass, bool draws) => Assert.Equal(draws, DropPlaces.DrawsItsFields(windowClass));

    /// <summary>
    /// A paste is offered only where these cards do something: a text anywhere, a picture where formatted text goes, and files on another
    /// computer's screen and in a console, which gets their paths. The Run box takes a dropped file by its path, and must go on doing so; a
    /// console does that too, but of several files it takes only the first.
    /// </summary>
    /// <param name="kind">The place.</param>
    /// <param name="text">With a text alone.</param>
    /// <param name="picture">With a picture alone.</param>
    /// <param name="file">With copied files alone.</param>
    /// <param name="mixed">With a text among files.</param>
    [Theory]
    [InlineData(DropPlaceKind.None, false, false, false, false)]
    [InlineData(DropPlaceKind.TextBox, true, false, false, true)]
    [InlineData(DropPlaceKind.RichTextBox, true, true, false, true)]
    [InlineData(DropPlaceKind.Console, true, true, true, true)]
    [InlineData(DropPlaceKind.Screen, true, true, true, true)]
    public void WhatAPlaceTakes(DropPlaceKind kind, bool text, bool picture, bool file, bool mixed)
    {
        Assert.Equal(text, kind.Takes([Stored(ClipKind.Text)]));
        Assert.Equal(text, kind.Takes([Stored(ClipKind.Link)]));
        Assert.Equal(picture, kind.Takes([Stored(ClipKind.Image)]));
        Assert.Equal(file, kind.Takes([Stored(ClipKind.Files)]));
        Assert.Equal(mixed, kind.Takes([Stored(ClipKind.Files), Stored(ClipKind.Text)]));
        Assert.False(kind.Takes([]));
    }

    /// <summary>
    /// Cards that are not stored count for what they stand for: their entry only presents them. A file opened in Everything is a file, a
    /// command is a text.
    /// </summary>
    [Fact]
    public void CardsThatAreNotStored_CountForWhatTheyStandFor()
    {
        // Both presented as a picture on purpose: if the entry's kind decided, both answers would be wrong.
        var pick = new ChosenCard(new ClipEntry { Id = -1, Kind = ClipKind.Image }, Pick: new EverythingPick(@"C:\BC-TEST\1.png", false, null, null, 1, null));
        var command = new ChosenCard(new ClipEntry { Id = -2, Kind = ClipKind.Image }, Command: new ShellCommand(ShellKind.PowerShell, "BC-TEST dir", 1, null, "BC-TEST"));

        Assert.False(DropPlaceKind.RichTextBox.Takes([pick]));
        Assert.False(DropPlaceKind.TextBox.Takes([pick]));
        Assert.True(DropPlaceKind.TextBox.Takes([command]));
        Assert.True(DropPlaceKind.Console.Takes([pick]));
        Assert.True(DropPlaceKind.Console.Takes([pick, command]));
        Assert.False(DropPlaces.HasText([pick]));
        Assert.True(DropPlaces.HasText([pick, command]));
    }

    /// <summary>
    /// The click says where the paste goes, except in a console: there it would begin a selection, and the program in it stands still until
    /// that is over.
    /// </summary>
    /// <param name="kind">The place.</param>
    /// <param name="clicks">Whether the paste comes after a click.</param>
    [Theory]
    [InlineData(DropPlaceKind.None, false)]
    [InlineData(DropPlaceKind.TextBox, true)]
    [InlineData(DropPlaceKind.RichTextBox, true)]
    [InlineData(DropPlaceKind.Console, false)]
    [InlineData(DropPlaceKind.Screen, true)]
    public void WhereAClickComesFirst(DropPlaceKind kind, bool clicks) => Assert.Equal(clicks, kind.NeedsClick());

    /// <summary>A stored card.</summary>
    /// <param name="kind">Its kind.</param>
    /// <returns>The card.</returns>
    private static ChosenCard Stored(ClipKind kind) => new(new ClipEntry { Id = 1, Kind = kind });
}
