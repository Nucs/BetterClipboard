using System.Runtime.InteropServices;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Whether a Ctrl+V did anything to an edit box, plain or rich (<see cref="EditBox"/>, <see cref="PasteInjector.PastedNothing"/>, CLAUDE.md §2.54),
/// on real boxes that are never shown.
/// </summary>
public sealed class EditBoxTests
{
    /// <summary><c>EM_SETSEL</c>: selects a run of characters, or puts the caret somewhere.</summary>
    private const uint EM_SETSEL = 0x00B1;

    /// <summary><c>EM_REPLACESEL</c>: puts a text in place of the selection, as a paste does.</summary>
    private const uint EM_REPLACESEL = 0x00C2;

    /// <summary><c>EM_SETREADONLY</c>.</summary>
    private const uint EM_SETREADONLY = 0x00CF;

    /// <summary>
    /// A box looks the same until something is pasted into it, and different after that: also when the text took the place of one of the
    /// same length, for the caret stands behind it then.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task ABox_LooksDifferentAfterAPaste()
    {
        using var thread = new MessageWindowThread("BC-TEST edit box", messageOnly: false);
        nint box = await thread.InvokeAsync(() => Create("Edit", thread.Handle));
        Assert.Equal(new EditBox.State(box, 0, 0, 0), EditBox.Look(box));

        Paste(box, "BC-TEST abc");
        var full = EditBox.Look(box);
        Assert.Equal(new EditBox.State(box, 11, 11, 11), full);
        Assert.Equal(full, EditBox.Look(box));

        SendMessage(box, EM_SETSEL, 8, 11);
        var selected = EditBox.Look(box);
        Assert.Equal(new EditBox.State(box, 11, 8, 11), selected);
        Paste(box, "xyz");
        Assert.NotEqual(selected, EditBox.Look(box));
        Assert.Equal(full, EditBox.Look(box));
    }

    /// <summary>
    /// Windows Forms and others register the box under a name of their own, and it is still one. What is none, or takes no text, is not
    /// judged: then the keys go in once, as ever. A long text is, although the box tells only half of the caret's place then.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task OnlyPlainBoxes_AreJudged()
    {
        string own = "WindowsForms10.EDIT.BC-TEST." + Guid.NewGuid().ToString("N");
        using var thread = new MessageWindowThread("BC-TEST edit boxes", messageOnly: false);
        var (renamed, label, locked, huge) = await thread.InvokeAsync(() =>
        {
            Rename("Edit", 0, own);
            return (Create(own, thread.Handle), Create("Static", thread.Handle), Create("Edit", thread.Handle), Create("Edit", thread.Handle));
        });
        Assert.NotNull(EditBox.Look(renamed));
        Assert.Null(EditBox.Look(label));
        Assert.Null(EditBox.Look(0));

        Assert.NotNull(EditBox.Look(locked));
        SendMessage(locked, EM_SETREADONLY, 1, 0);
        Assert.Null(EditBox.Look(locked));

        // EM_SETLIMITTEXT: as much as there is memory for. The box holds 32,767 characters by itself.
        SendMessage(huge, 0x00C5, 0, 0);
        Paste(huge, new string('x', 70_000));
        var before = EditBox.Look(huge);
        Assert.Equal(70_000, before?.Length);
        Assert.Equal(before, EditBox.Look(huge));
        Paste(huge, "y");
        Assert.NotEqual(before, EditBox.Look(huge));
    }

    /// <summary>
    /// Windows' box for formatted text is turned away at the clipboard as the plain one is, and judged like it, also under the name a framework gives it: Notepad's and the one of
    /// Windows Forms are such boxes. A locked one is not.
    /// </summary>
    /// <param name="named">Whether a framework has given it a name of its own.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARichBox_IsJudgedLikeAPlainOne(bool named)
    {
        nint library = NativeLibrary.Load("msftedit.dll");
        string name = named ? "WindowsForms10.RichEdit20W.BC-TEST." + Guid.NewGuid().ToString("N") : "RICHEDIT50W";
        using var thread = new MessageWindowThread("BC-TEST rich box", messageOnly: false);
        nint box = await thread.InvokeAsync(() =>
        {
            if (named)
            {
                Rename("RICHEDIT50W", library, name);
            }

            return Create(name, thread.Handle);
        });
        Paste(box, "BC-TEST abc");
        var full = EditBox.Look(box);
        Assert.Equal(new EditBox.State(box, 11, 11, 11), full);

        SendMessage(box, EM_SETSEL, 8, 11);
        var selected = EditBox.Look(box);
        Assert.Equal(new EditBox.State(box, 11, 8, 11), selected);
        Assert.Equal(selected, EditBox.Look(box));
        Paste(box, "xyz");
        Assert.NotEqual(selected, EditBox.Look(box));

        SendMessage(box, EM_SETREADONLY, 1, 0);
        Assert.Null(EditBox.Look(box));
    }

    /// <summary>
    /// The keys go in again only when the box is as it was, both before and after it came to rest, and could paste: it still has the
    /// keyboard, and the clipboard still holds the text. A box that pastes late, while it is waited for, has pasted.
    /// </summary>
    [Fact]
    public void ThePaste_IsRepeatedOnlyWhenNothingHappened()
    {
        var before = new EditBox.State(7, 10, 4, 4);
        var after = new EditBox.State(7, 13, 7, 7);
        Assert.True(Again(before, before));
        Assert.False(Again(after, after));
        Assert.False(Again(before, after));
        Assert.False(Again(null, null));
        Assert.False(Again(before, before, comesToRest: false));
        Assert.False(Again(before, before, canPaste: false));

        // Everyday pastes do not wait for anything.
        Assert.False(PasteInjector.PastedNothing(before, () => after, () => throw new InvalidOperationException("waited"), () => true));

        bool Again(EditBox.State? first, EditBox.State? second, bool comesToRest = true, bool canPaste = true)
        {
            var looks = new Queue<EditBox.State?>([first, second]);
            return PasteInjector.PastedNothing(before, looks.Dequeue, () => comesToRest, () => canPaste);
        }
    }

    /// <summary>
    /// A field its program draws gets the keys again by the same rule: when text and selection are as before. The path of File Explorer's address bar pasted over itself changes only the
    /// selection, and has arrived; another field of the window has nothing to say about this one.
    /// </summary>
    [Fact]
    public void ADrawnField_GetsTheKeysAgain_OnlyWhenNothingHappened()
    {
        var bar = new ScreenRect(500, 40, 900, 70);
        var before = new DrawnFieldState(bar, @"C:\BC-TEST", @"C:\BC-TEST");
        Assert.True(Again(new DrawnFieldState(bar, @"C:\BC-TEST", @"C:\BC-TEST")));
        Assert.False(Again(before with { Text = "BC-TEST words", Selected = string.Empty }));
        Assert.False(Again(before with { Selected = string.Empty }));
        Assert.False(Again(before with { Place = new ScreenRect(910, 40, 1100, 70) }));
        Assert.False(Again(null));

        bool Again(DrawnFieldState? after) => PasteInjector.PastedNothing(before, () => after, () => true, () => true);
    }

    /// <summary>What a field holds never gets into a text about it, a log's or a failed test's: they are the user's own words.</summary>
    [Fact]
    public void ADrawnField_DoesNotTellWhatItHolds() =>
        Assert.Equal("7 characters, 2 selected", new DrawnFieldState(default, "BC-TEST", "BC").ToString());

    /// <summary>Registers a class of windows once more under another name, as frameworks do.</summary>
    /// <param name="className">The class.</param>
    /// <param name="module">Who registered it, or 0 for Windows itself.</param>
    /// <param name="name">The new name.</param>
    private static void Rename(string className, nint module, string name)
    {
        var info = new WNDCLASSEX { cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>() };
        Assert.True(GetClassInfoEx(module, className, ref info));
        nint text = Marshal.StringToHGlobalUni(name);
        try
        {
            info.lpszClassName = text;
            Assert.NotEqual(0, RegisterClassEx(ref info));
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }

    /// <summary>Makes a control that is never shown.</summary>
    /// <param name="className">Its class.</param>
    /// <param name="parent">Its parent.</param>
    /// <returns>The window.</returns>
    private static nint Create(string className, nint parent)
    {
        // WS_CHILD, ES_MULTILINE and ES_AUTOVSCROLL: a box of several lines takes everything.
        nint window = CreateWindowEx(0, className, "", 0x40000000 | 0x0004 | 0x0040, 0, 0, 100, 40, parent, 0, 0, 0);
        Assert.NotEqual(0, window);
        return window;
    }

    /// <summary>Puts a text in place of the selection, as a paste would.</summary>
    /// <param name="box">The box.</param>
    /// <param name="text">The text.</param>
    private static void Paste(nint box, string text) => SendMessage(box, EM_REPLACESEL, 1, text);

    /// <summary>Sends a message with two numbers.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="msg">The message.</param>
    /// <param name="wParam">Its first number.</param>
    /// <param name="lParam">Its second one.</param>
    /// <returns>The answer.</returns>
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hWnd, uint msg, nint wParam, nint lParam);

    /// <summary>Sends a message with a text.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="msg">The message.</param>
    /// <param name="wParam">Its number.</param>
    /// <param name="lParam">Its text.</param>
    /// <returns>The answer.</returns>
    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint hWnd, uint msg, nint wParam, string lParam);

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

    /// <summary>What Windows knows of a window class.</summary>
    /// <param name="instance">The module that registered it; 0 for Windows' own.</param>
    /// <param name="className">The class.</param>
    /// <param name="info">Receives it.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [DllImport("user32.dll", EntryPoint = "GetClassInfoExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClassInfoEx(nint instance, string className, ref WNDCLASSEX info);

    /// <summary>Registers a window class for this process.</summary>
    /// <param name="info">The class.</param>
    /// <returns>Its atom, or 0.</returns>
    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX info);

    /// <summary><c>WNDCLASSEXW</c>.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        /// <summary>The size of this structure.</summary>
        public uint cbSize;

        /// <summary>Style bits of the class.</summary>
        public uint style;

        /// <summary>The window procedure.</summary>
        public nint lpfnWndProc;

        /// <summary>Extra bytes of the class.</summary>
        public int cbClsExtra;

        /// <summary>Extra bytes of every window.</summary>
        public int cbWndExtra;

        /// <summary>The module.</summary>
        public nint hInstance;

        /// <summary>The icon.</summary>
        public nint hIcon;

        /// <summary>The pointer's shape.</summary>
        public nint hCursor;

        /// <summary>The background.</summary>
        public nint hbrBackground;

        /// <summary>The menu's name.</summary>
        public nint lpszMenuName;

        /// <summary>The class's name: a pointer, for the one Windows fills in is its own and must not be freed.</summary>
        public nint lpszClassName;

        /// <summary>The small icon.</summary>
        public nint hIconSm;
    }
}
