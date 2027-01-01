using System.Runtime.InteropServices;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Pasting where cards are let go over a program that takes no drop (CLAUDE.md §2.95): what windows say of themselves, what lies over them, where
/// the click goes, and the window that says "Paste here". On real windows, which stand far outside every screen: nobody sees them, and no
/// test moves the mouse.
/// </summary>
public sealed class DropPlaceTests
{
    /// <summary>A place no screen reaches.</summary>
    private const int Far = -20_000;

    /// <summary><c>WS_CHILD</c>.</summary>
    private const uint Child = 0x40000000;

    /// <summary><c>WS_VISIBLE</c>.</summary>
    private const uint Visible = 0x10000000;

    /// <summary>
    /// What a window says of itself is enough to tell a field from everything else, whatever its program calls it, and a field that is locked, or that
    /// asked Windows for drops, from one a paste is for.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task WhatAWindowSaysOfItself()
    {
        using var thread = new MessageWindowThread("BC-TEST places", messageOnly: false);
        var (field, locked, registered, label, button, rich) = await thread.InvokeAsync(() =>
        {
            // The field for formatted text comes with its own library.
            NativeLibrary.Load("msftedit.dll");
            nint make(string name) => Make(name, Child, thread.Handle, 0, 0, 100, 20);
            return (make("Edit"), make("Edit"), make("Edit"), make("Static"), make("Button"), make("RICHEDIT50W"));
        });
        Assert.Equal(new DropWindowTraits("Edit", IsRegistered: false, IsEdit: true, IsReadOnly: false), DropPlaceFinder.TraitsOf(field));
        Assert.Equal(DropPlaceKind.TextBox, DropPlaces.KindOf(DropPlaceFinder.TraitsOf(field)));

        // EM_SETREADONLY.
        SendMessage(locked, 0x00CF, 1, 0);
        Assert.Equal(new DropWindowTraits("Edit", IsRegistered: false, IsEdit: true, IsReadOnly: true), DropPlaceFinder.TraitsOf(locked));

        // What RegisterDragDrop leaves on a window.
        Assert.True(SetProp(registered, "OleDropTargetInterface", 1));
        Assert.True(DropPlaceFinder.TraitsOf(registered).IsRegistered);
        Assert.Equal(DropPlaceKind.None, DropPlaces.KindOf(DropPlaceFinder.TraitsOf(registered)));

        Assert.False(DropPlaceFinder.TraitsOf(label).IsEdit);
        Assert.False(DropPlaceFinder.TraitsOf(button).IsEdit);
        Assert.True(DropPlaceFinder.TraitsOf(rich) is { IsEdit: true, IsReadOnly: false });
        Assert.Equal(new DropWindowTraits(string.Empty, false, false, false), DropPlaceFinder.TraitsOf(0));
    }

    /// <summary>
    /// The sign stands only over what can be seen of a place: a field that is scrolled out of its frame by half counts by the other half, and one
    /// that is out of it altogether is none.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task OnlyWhatCanBeSeenOfAField_Counts()
    {
        using var thread = new MessageWindowThread("BC-TEST areas", messageOnly: false);
        var (window, inside, half, outside, mirrored) = await thread.InvokeAsync(() =>
        {
            nint top = Make("Static", 0x80000000, 0, Far, Far, 300, 200);
            nint frame = Make("Static", Child, top, 50, 40, 100, 60);

            // WS_EX_LAYOUTRTL: counts from the right.
            nint rightToLeft = Make("Static", 0x80000000, 0, Far, Far, 300, 200, 0x00400000);
            return (top, Make("Edit", Child, frame, 10, 10, 40, 20), Make("Edit", Child, frame, 80, 45, 50, 50), Make("Edit", Child, frame, 10, 70, 40, 20),
                Make("Edit", Child, rightToLeft, 10, 10, 40, 20));
        });
        Assert.Equal(new ScreenRect(Far + 60, Far + 50, Far + 100, Far + 70), DropPlaceFinder.VisibleArea(inside, window));
        Assert.Equal(new ScreenRect(Far + 130, Far + 85, Far + 150, Far + 100), DropPlaceFinder.VisibleArea(half, window));
        Assert.Null(DropPlaceFinder.VisibleArea(outside, window));
        Assert.Equal(new ScreenRect(Far, Far, Far + 300, Far + 200), DropPlaceFinder.VisibleArea(window, window));
        Assert.Equal(new ScreenRect(Far + 250, Far + 10, Far + 290, Far + 30), DropPlaceFinder.VisibleArea(mirrored, GetAncestor(mirrored, 2)));
        Assert.Null(DropPlaceFinder.VisibleArea(0, window));
    }

    /// <summary>
    /// The windows at a place come from the front to the back, without what is hidden and what lets the mouse through as a whole: the picture of a
    /// drag does, and lies over everything.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task TheWindowsAtAPlace_FromTheFront()
    {
        using var thread = new MessageWindowThread("BC-TEST stack", messageOnly: false);
        var made = await thread.InvokeAsync(() =>
        {
            // WS_EX_TOOLWINDOW and WS_EX_NOACTIVATE; each one is made in front of those before it.
            const uint quiet = 0x08000080;
            const uint shown = 0x80000000 | Visible;
            nint back = Make("Static", shown, 0, Far, Far, 300, 200, quiet);
            nint aside = Make("Static", shown, 0, Far + 200, Far, 100, 200, quiet);
            nint hidden = Make("Static", 0x80000000, 0, Far, Far, 300, 200, quiet);
            nint picture = Make("Static", shown, 0, Far, Far, 300, 200, quiet | 0x00080020);
            nint front = Make("Static", shown, 0, Far, Far, 100, 200, quiet);
            foreach (nint window in (nint[])[back, aside, front])
            {
                // HWND_TOP: a window that is not made active is not always made in front.
                SetWindowPos(window, 0, 0, 0, 0, 0, 0x0013);
            }

            return (back, aside, hidden, picture, front);
        });
        Assert.Equal([made.front, made.back], WindowStack.At(new ScreenPoint(Far + 50, Far + 50)));
        Assert.Equal([made.aside, made.back], WindowStack.At(new ScreenPoint(Far + 250, Far + 50)));
        Assert.Equal([made.back], WindowStack.At(new ScreenPoint(Far + 150, Far + 50)));
        Assert.Empty(WindowStack.At(new ScreenPoint(Far + 150, Far + 200)));
    }

    /// <summary>
    /// A place counts as covered once a window comes over it that was not there when it was found: the sign, which stands over it, and what Windows
    /// had looked through do not count. One that is gone is covered, too.
    /// </summary>
    [Fact]
    public void WhatLiesOverAPlace()
    {
        const nint place = 7, sign = 1, overlay = 2, other = 3, behind = 9;
        Assert.False(WindowStack.Hides([place, behind], place, []));
        Assert.False(WindowStack.Hides([sign, overlay, place, behind], place, [overlay, sign]));
        Assert.True(WindowStack.Hides([sign, other, place, behind], place, [overlay, sign]));
        Assert.True(WindowStack.Hides([sign, behind], place, [sign]));
        Assert.True(WindowStack.Hides([], place, []));
    }

    /// <summary>
    /// File Explorer's address bar as it is while nobody types into it: the field lies under the parts of the path, each a button that would leave the folder. Cards let
    /// go on one of them go in beside them all; where the field shows, the click goes to that very point.
    /// </summary>
    /// <param name="x">Where the cards are.</param>
    /// <param name="y">Where the cards are.</param>
    /// <param name="clickX">Where the click goes.</param>
    [Theory]
    [InlineData(750, 104, 891)]
    [InlineData(650, 104, 891)]
    [InlineData(886, 104, 891)]
    [InlineData(887, 104, 887)]
    [InlineData(950, 104, 950)]
    [InlineData(635, 104, 635)]
    [InlineData(750, 90, 750)]
    public void TheClick_AvoidsButtonsOnTheField(int x, int y, int clickX) =>
        Assert.Equal(new ScreenPoint(clickX, y), AddressBar(887).Aim(new ScreenPoint(x, y)));

    /// <summary>
    /// The end of a field with a cross on it: cards let go on the cross go in at the end of the text beside it. And a path so long that it leaves no room for a click is no
    /// place at all where its parts are.
    /// </summary>
    [Fact]
    public void ButtonsAtTheEnd_AndEverywhere()
    {
        var search = new DropPlace(DropPlaceKind.TextBox, 1, 2, new ScreenRect(100, 10, 300, 40)) { Buttons = [new ScreenRect(270, 10, 300, 40)] };
        Assert.Equal(new ScreenPoint(265, 20), search.Aim(new ScreenPoint(280, 20)));
        Assert.Equal(new ScreenPoint(120, 20), search.Aim(new ScreenPoint(120, 20)));

        Assert.Null(AddressBar(996).Aim(new ScreenPoint(750, 104)));
        Assert.Equal(new ScreenPoint(999, 104), AddressBar(995).Aim(new ScreenPoint(750, 104)));
        Assert.Equal(new ScreenPoint(5, 5), new DropPlace(DropPlaceKind.TextBox, 1, 2, new ScreenRect(0, 0, 10, 10)).Aim(new ScreenPoint(5, 5)));
    }

    /// <summary>File Explorer's address bar as read from a Windows 11 test desktop.</summary>
    /// <param name="end">Where the last part of the path ends.</param>
    /// <returns>The place; the small gap at its left is too narrow to be trusted.</returns>
    private static DropPlace AddressBar(int end) => new(DropPlaceKind.TextBox, 1, 2, new ScreenRect(629, 88, 1007, 120))
    {
        Buttons = [new ScreenRect(784, 92, end, 116), new ScreenRect(640, 92, 693, 116), new ScreenRect(724, 92, 784, 116), new ScreenRect(693, 92, 724, 116)],
    };

    /// <summary>
    /// The click goes to exactly the pixel the cards were let go on, on every size of desktop: Windows takes places in 65,536ths and cuts off what
    /// is left, so a place rounded down lands on the pixel before, which is the character before.
    /// </summary>
    /// <param name="size">The width of all screens together.</param>
    /// <param name="origin">Where the leftmost screen begins; negative when one stands left of the main one.</param>
    [Theory]
    [InlineData(800, 0)]
    [InlineData(1366, 0)]
    [InlineData(1600, 0)]
    [InlineData(1920, 0)]
    [InlineData(2560, -2560)]
    [InlineData(3840, 0)]
    [InlineData(5760, -1920)]
    [InlineData(11520, -3840)]
    public void TheClick_GoesToThePixel(int size, int origin)
    {
        for (int pixel = 0; pixel < size; pixel++)
        {
            var (x, y) = PointerClick.Share(new ScreenPoint(origin + pixel, origin + pixel), new ScreenPoint(origin, origin), size, size);
            Assert.Equal((pixel, pixel), ((int)((long)x * size / 65536), (int)((long)y * size / 65536)));
        }

        Assert.Equal((0, 0), PointerClick.Share(new ScreenPoint(5, 5), default, 0, 0));
    }

    /// <summary>
    /// The pointer goes back to the user's hand after the click: with a mouse to where it was and as much further as the hand has gone, from the click's
    /// place on. A tablet or a virtual machine has put it right itself by then, and going further would take it away from the hand.
    /// </summary>
    /// <param name="nowX">Where the pointer is after the click.</param>
    /// <param name="nowY">Where the pointer is after the click.</param>
    /// <param name="backX">Where it goes; -1 for nowhere.</param>
    /// <param name="backY">Where it goes; -1 for nowhere.</param>
    [Theory]
    [InlineData(500, 100, 650, 175)]
    [InlineData(504, 97, 654, 172)]
    [InlineData(650, 175, -1, -1)]
    [InlineData(690, 195, -1, -1)]
    public void ThePointer_GoesBackToTheHand(int nowX, int nowY, int backX, int backY) =>
        Assert.Equal(
            backX < 0 ? null : new ScreenPoint(backX, backY),
            PointerClick.WayBack(before: new ScreenPoint(650, 175), at: new ScreenPoint(500, 100), now: new ScreenPoint(nowX, nowY)));

    /// <summary>
    /// The sign is made, stands where it is put and goes, and never gets the keyboard or a place in a list of windows. One that another program closed
    /// says so, and is let go without a fuss.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task TheSign_StandsAndGoes()
    {
        using var thread = new MessageWindowThread("BC-TEST sign", messageOnly: false, sta: true);
        var sign = await thread.InvokeAsync(() => new DropSign("BC-TEST here"));
        Assert.True(sign.Exists);
        Assert.False(IsWindowVisible(sign.Handle));

        // WS_EX_TOPMOST, WS_EX_TOOLWINDOW, WS_EX_LAYERED and WS_EX_NOACTIVATE; not WS_EX_TRANSPARENT, or the drag would go through it.
        const long wanted = 0x08080088;
        Assert.Equal(wanted, GetWindowLongPtr(sign.Handle, -20) & (wanted | 0x20));

        await thread.InvokeAsync(() => sign.Cover(new ScreenRect(Far, Far, Far + 40, Far + 20)));
        Assert.True(IsWindowVisible(sign.Handle));
        Assert.Equal([sign.Handle], WindowStack.At(new ScreenPoint(Far + 39, Far + 19)));
        Assert.Empty(WindowStack.At(new ScreenPoint(Far + 40, Far + 19)));
        Assert.NotEqual(sign.Handle, GetForegroundWindow());

        await thread.InvokeAsync(sign.Hide);
        Assert.False(IsWindowVisible(sign.Handle));

        // A second one beside it: the class of its window is there already.
        var second = await thread.InvokeAsync(() => new DropSign("BC-TEST here"));
        Assert.NotEqual(sign.Handle, second.Handle);

        // WM_CLOSE, as from a program that closes every window of this one.
        SendMessage(sign.Handle, 0x0010, 0, 0);
        Assert.False(sign.Exists);
        await thread.InvokeAsync(sign.Dispose);
        await thread.InvokeAsync(second.Dispose);
        Assert.False(second.Exists);
        Assert.Throws<ArgumentException>(() => new DropSign(" "));
    }

    /// <summary>The window a click went into keeps the keyboard's name unless one of its own family is in front: here none is.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task AWindowWithoutFamilyInFront_IsItself()
    {
        using var thread = new MessageWindowThread("BC-TEST family", messageOnly: false);
        Assert.Equal(thread.Handle, ForegroundHelper.InFrontOfFamily(thread.Handle));
        await Task.CompletedTask;
    }

    /// <summary>Makes a window.</summary>
    /// <param name="className">Its class.</param>
    /// <param name="style">Its style bits.</param>
    /// <param name="parent">Its parent, or 0.</param>
    /// <param name="x">Left edge.</param>
    /// <param name="y">Top edge.</param>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <param name="exStyle">Its extended style bits.</param>
    /// <returns>The window; its thread's end destroys it.</returns>
    private static nint Make(string className, uint style, nint parent, int x, int y, int width, int height, uint exStyle = 0)
    {
        nint window = CreateWindowEx(exStyle, className, "BC-TEST", style, x, y, width, height, parent, 0, 0, 0);
        Assert.NotEqual(0, window);
        return window;
    }

    /// <summary>Sends a message.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="msg">The message.</param>
    /// <param name="wParam">Its first number.</param>
    /// <param name="lParam">Its second one.</param>
    /// <returns>The answer.</returns>
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hWnd, uint msg, nint wParam, nint lParam);

    /// <summary>Makes a window.</summary>
    /// <param name="exStyle">Extended style bits.</param>
    /// <param name="className">Its class.</param>
    /// <param name="name">Its title or text.</param>
    /// <param name="style">Style bits.</param>
    /// <param name="x">Left edge.</param>
    /// <param name="y">Top edge.</param>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <param name="parent">Its parent.</param>
    /// <param name="menu">Its menu or id.</param>
    /// <param name="instance">Its module.</param>
    /// <param name="param">Unused.</param>
    /// <returns>The window, or 0.</returns>
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(
        uint exStyle, string className, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    /// <summary>Changes a window's place in the order of windows.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="after">Behind which one; 0 for the front.</param>
    /// <param name="x">Unused here.</param>
    /// <param name="y">Unused here.</param>
    /// <param name="width">Unused here.</param>
    /// <param name="height">Unused here.</param>
    /// <param name="flags">What to leave alone.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hWnd, nint after, int x, int y, int width, int height, uint flags);

    /// <summary>Leaves a value on a window under a name.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="name">The name.</param>
    /// <param name="data">The value.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [DllImport("user32.dll", EntryPoint = "SetPropW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProp(nint hWnd, string name, nint data);

    /// <summary>A window above another.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="which">Which one above it.</param>
    /// <returns>It.</returns>
    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hWnd, uint which);

    /// <summary>Whether a window counts as shown.</summary>
    /// <param name="hWnd">The window.</param>
    /// <returns>Whether it does.</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hWnd);

    /// <summary>A window's style bits.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="index">Which.</param>
    /// <returns>The bits.</returns>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hWnd, int index);

    /// <summary>The window in front.</summary>
    /// <returns>It, or 0.</returns>
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
}
