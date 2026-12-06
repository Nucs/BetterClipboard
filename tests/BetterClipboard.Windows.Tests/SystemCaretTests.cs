using BetterClipboard.Windows.Input;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Windows' text cursor settings and the keyboard's direction, as the caret the panel draws in its search box reads them
/// (CLAUDE.md §2.74; <see cref="SystemCaret"/>): which keyboard layouts write right to left, by what Windows says of their
/// language; whose layout the app in front types with (the thread with its keyboard focus, CLAUDE.md §2.59); and that the
/// live reads answer on this PC.
/// </summary>
public sealed class SystemCaretTests
{
    /// <summary>English (US): the frame's thread in <see cref="TypingLayout_IsTheFocusThreads"/>.</summary>
    private const long English = 0x04090409;

    /// <summary>Hebrew: the layout the user switched the focus thread to.</summary>
    private const long Hebrew = 0x040D040D;

    /// <summary>
    /// Keyboard layouts (as <c>GetKeyboardLayout</c> gives them: the layout in the high word, the language in the low one)
    /// and whether they write right to left. Windows' own locale data decides (<c>LOCALE_IREADINGLAYOUT</c>, checked
    /// 2026-11-27): 1 for Hebrew, Arabic, Persian, Urdu, Syriac, Divehi, Pashto, Uyghur and Central Kurdish; 0 for English and
    /// German; 2 (vertical) for Japanese and Chinese, which are not right to left on a line.
    /// </summary>
    public static TheoryData<long, bool> Layouts => new()
    {
        { 0x04090409, false },
        { 0x04070407, false },
        { 0x040D040D, true },
        { 0xF03D040D, true },
        { 0x0002040D, true },
        { 0x04010401, true },
        { 0x0C010C01, true },
        { 0x04290429, true },
        { 0x04200420, true },
        { 0x045A045A, true },
        { 0x04650465, true },
        { 0x04630463, true },
        { 0x04800480, true },
        { 0x04920492, true },
        { 0x04110411, false },
        { 0x08040804, false },
        { 0x00000000, false },
        { 0x0000FFFF, false },
    };

    /// <summary>A layout writes right to left exactly when Windows says its language reads right to left.</summary>
    /// <param name="layout">The layout handle's value.</param>
    /// <param name="rightToLeft">Whether it writes right to left.</param>
    [Theory]
    [MemberData(nameof(Layouts))]
    public void LayoutReadsRightToLeft_FollowsWindowsLocaleData(long layout, bool rightToLeft) =>
        Assert.Equal(rightToLeft, SystemCaret.LayoutReadsRightToLeft((nint)layout));

    /// <summary>
    /// The live reads answer on this PC without throwing: a blink Windows' settings allow, a width Settings offers, and the
    /// direction and layout of whatever keyboard the window in front types with (whichever it is; a layout is never 0).
    /// </summary>
    [Fact]
    public void LiveReads_Answer()
    {
        var blink = SystemCaret.Blink;
        Assert.True(blink.Half >= TimeSpan.Zero && blink.BlinkFor >= TimeSpan.Zero);
        Assert.InRange(SystemCaret.WidthPixels, 1, 20);
        _ = SystemCaret.KeyboardReadsRightToLeft;
        Assert.NotEqual(0, SystemCaret.TypingLayout());
    }

    /// <summary>
    /// The case found in the QA of 2026-12-05 (Windows 11's Notepad): the frame (0x100, thread 10) and the text with the focus
    /// (0x200, thread 20) on two threads, and Win+Space switched the text's thread alone to Hebrew. The layout is the focus
    /// thread's, never the frame's. Each row: the focus window the frame's thread reports, and the layout expected.
    /// </summary>
    public static TheoryData<long, long> FocusWindows => new()
    {
        // The focus on another thread: that thread's layout (the frame's was used until 2026-12-05).
        { 0x200, Hebrew },

        // An app with one thread: the focus window is the frame's own thread, as before.
        { 0x300, English },

        // The focus window went between the two reads (its thread answers 0): the frame's thread is the next best.
        { 0x400, English },

        // No focus or active window to report: KeyboardWindow gives the frame itself.
        { 0x100, English },
    };

    /// <summary>The typing layout is the layout of the thread that owns the window with the keyboard focus.</summary>
    /// <param name="focus">The window <see cref="InputThreadWatch.KeyboardWindow"/> reports for the frame.</param>
    /// <param name="expected">The layout that must come back.</param>
    [Theory]
    [MemberData(nameof(FocusWindows))]
    public void TypingLayout_IsTheFocusThreads(long focus, long expected)
    {
        var threads = new Dictionary<nint, uint> { [0x100] = 10, [0x200] = 20, [0x300] = 10 };
        var layouts = new Dictionary<uint, nint> { [10] = (nint)English, [20] = (nint)Hebrew, [0] = 0x7777 };
        var asked = new List<nint>();
        nint layout = SystemCaret.TypingLayout(
            0x100,
            window =>
            {
                asked.Add(window);
                return (nint)focus;
            },
            window => threads.TryGetValue(window, out uint thread) ? thread : 0,
            thread => layouts[thread]);

        Assert.Equal((nint)expected, layout);
        Assert.Equal([(nint)0x100], asked);
    }

    /// <summary>With no window in front, nothing is asked of any window: the calling thread's layout (thread 0) answers.</summary>
    /// <exception cref="InvalidOperationException">The rule asked a window anyway (its two stand-ins refuse): the test fails.</exception>
    [Fact]
    public void TypingLayout_NothingInFront_IsTheCallingThreads()
    {
        uint askedThread = uint.MaxValue;
        nint layout = SystemCaret.TypingLayout(
            0,
            _ => throw new InvalidOperationException("No window may be asked."),
            _ => throw new InvalidOperationException("No window may be asked."),
            thread =>
            {
                askedThread = thread;
                return (nint)English;
            });

        Assert.Equal((nint)English, layout);
        Assert.Equal(0u, askedThread);
    }

    /// <summary>The reads are required.</summary>
    [Fact]
    public void TypingLayout_RefusesMissingReads()
    {
        Assert.Throws<ArgumentNullException>(() => SystemCaret.TypingLayout(1, null!, _ => 0, _ => 0));
        Assert.Throws<ArgumentNullException>(() => SystemCaret.TypingLayout(1, w => w, null!, _ => 0));
        Assert.Throws<ArgumentNullException>(() => SystemCaret.TypingLayout(1, w => w, _ => 0, null!));
    }
}
