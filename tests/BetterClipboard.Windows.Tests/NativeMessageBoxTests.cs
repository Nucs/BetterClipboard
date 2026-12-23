using BetterClipboard.Core.Localization;
using BetterClipboard.Windows.Shell;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The message box of a failed start (CLAUDE.md §2.88). No test shows one: it would open on the screen of whoever runs the
/// tests, with its sound, and wait for a click. What it looks like was checked on a test desktop.
/// </summary>
public sealed class NativeMessageBoxTests
{
    /// <summary>
    /// A language written right to left gets a box that reads and aligns so. Windows draws each line it wraps on its own, so
    /// the marks <see cref="UiText"/> puts round a Hebrew text hold only for its first line: without these flags the lines
    /// after it had their words in the wrong order.
    /// </summary>
    [Fact]
    public void ErrorStyle_RightToLeft_ReadsAndAlignsTheTextSo()
    {
        uint style = NativeMessageBox.ErrorStyle(rightToLeft: true);
        Assert.Equal(MB_RTLREADING, style & MB_RTLREADING);
        Assert.Equal(MB_RIGHT, style & MB_RIGHT);

        // Nothing else about the box changes with the language.
        Assert.Equal(NativeMessageBox.ErrorStyle(rightToLeft: false), style & ~(MB_RTLREADING | MB_RIGHT));
    }

    /// <summary>
    /// Every other language keeps the plain box: one button, the error sign, in front. Mirrored, its text would stand at the
    /// wrong side with its full stops in front.
    /// </summary>
    [Fact]
    public void ErrorStyle_LeftToRight_IsThePlainBox() =>
        Assert.Equal(MB_OK | MB_ICONERROR | MB_SETFOREGROUND, NativeMessageBox.ErrorStyle(rightToLeft: false));

    /// <summary>A missing text is the caller's mistake and never an empty box in front of the user.</summary>
    [Fact]
    public void ShowError_RefusesAMissingText()
    {
        Assert.Throws<ArgumentNullException>(() => NativeMessageBox.ShowError(null!, "BC-TEST", rightToLeft: false));
        Assert.Throws<ArgumentNullException>(() => NativeMessageBox.ShowError("BC-TEST", null!, rightToLeft: true));
    }
}
