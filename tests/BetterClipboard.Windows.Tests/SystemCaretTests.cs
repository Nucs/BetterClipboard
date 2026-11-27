using BetterClipboard.Windows.Input;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Windows' text cursor settings and the keyboard's direction, as the caret the panel draws in its search box reads them
/// (CLAUDE.md §2.74; <see cref="SystemCaret"/>): which keyboard layouts write right to left, by what Windows says of their
/// language, and that the live reads answer on this PC.
/// </summary>
public sealed class SystemCaretTests
{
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
    /// direction of whatever keyboard the window in front has (whichever it is).
    /// </summary>
    [Fact]
    public void LiveReads_Answer()
    {
        var blink = SystemCaret.Blink;
        Assert.True(blink.Half >= TimeSpan.Zero && blink.BlinkFor >= TimeSpan.Zero);
        Assert.InRange(SystemCaret.WidthPixels, 1, 20);
        _ = SystemCaret.KeyboardReadsRightToLeft;
    }
}
