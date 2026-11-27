using System.Runtime.InteropServices;
using BetterClipboard.Core.Presentation;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// Windows' text cursor settings (Control Panel's cursor blink rate, Settings › Accessibility › Text cursor) and the
/// direction of the keyboard typing, read the way WinUI and RichEdit read them for their own text boxes: the caret the panel
/// draws in its search box while it leaves the keyboard with the app follows them (CLAUDE.md §2.74). The settings are read
/// each time the caret starts to show, so a change applies at the next summon; the keyboard's direction at every placement.
/// </summary>
public static class SystemCaret
{
    /// <summary>The widest caret Settings offers (its thickness slider goes from 1 to 20 pixels).</summary>
    private const uint MaxWidthPixels = 20;

    /// <summary>
    /// How the caret blinks now: Windows' blink time, honored while Windows allows blinking (<see cref="CaretBlink.FromSystem"/>).
    /// </summary>
    /// <remarks>
    /// WinUI's rule (<c>CTextBoxHelpers::GetCaretBlinkingPeriod</c>): <c>SM_CARETBLINKINGENABLED</c> answering 0 with an
    /// error set means this Windows does not know the metric, and the caret then blinks (it could not be switched off there).
    /// </remarks>
    public static CaretBlink Blink
    {
        get
        {
            // The marshaller clears the last error before the call, so an error read here is the metric's own.
            bool enabled = GetSystemMetrics(SM_CARETBLINKINGENABLED) != 0 || Marshal.GetLastPInvokeError() != 0;
            return CaretBlink.FromSystem(GetCaretBlinkTime(), enabled);
        }
    }

    /// <summary>
    /// The caret's width in physical pixels: 1 by default, up to 20 when Settings' text cursor thickness is raised; 1 when
    /// Windows does not answer.
    /// </summary>
    public static int WidthPixels =>
        SystemParametersInfo(SPI_GETCARETWIDTH, 0, out uint width, 0) && width > 0 ? (int)Math.Min(width, MaxWidthPixels) : 1;

    /// <summary>
    /// Whether the keyboard of the app in front writes right to left (a Hebrew, Arabic or Persian layout): the keyboard that
    /// types the panel's search while the panel leaves the keyboard with that app. It decides where a text box puts its caret
    /// at a change of text direction, and whether the caret carries its right-to-left flag (<see cref="SearchCaret"/>).
    /// </summary>
    /// <remarks>
    /// Read from the window in front's thread, as the panel's hook reads the layout it types with
    /// (<see cref="FocuslessPanelInput"/>); with nothing in front, the calling thread's. Each Windows language says how its
    /// text reads (<c>LOCALE_IREADINGLAYOUT</c>), so no list of languages is kept here.
    /// </remarks>
    public static bool KeyboardReadsRightToLeft
    {
        get
        {
            nint foreground = GetForegroundWindow();
            uint thread = foreground == 0 ? 0 : GetWindowThreadProcessId(foreground, out _);
            return LayoutReadsRightToLeft(GetKeyboardLayout(thread));
        }
    }

    /// <summary>
    /// Whether a keyboard layout types a language that reads right to left: its low word is the language, and Windows knows
    /// how that language reads (<c>LOCALE_IREADINGLAYOUT</c> 1).
    /// </summary>
    /// <param name="layout">The layout (<c>HKL</c>), as <c>GetKeyboardLayout</c> gives it.</param>
    /// <returns><see langword="true"/> for a right-to-left language; <see langword="false"/> otherwise, and for a layout or language Windows does not know.</returns>
    internal static bool LayoutReadsRightToLeft(nint layout)
    {
        uint language = (uint)(layout & 0xFFFF);
        return language != 0
            && GetLocaleInfoNumber(language, LOCALE_IREADINGLAYOUT | LOCALE_RETURN_NUMBER, out uint reading, 2) > 0
            && reading == 1;
    }
}
