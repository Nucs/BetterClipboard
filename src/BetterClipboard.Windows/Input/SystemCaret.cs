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
    /// The layout the app in front types with (<see cref="TypingLayout()"/>), the same one the panel's hook types the search
    /// with (<see cref="FocuslessPanelInput"/>), so the caret and the letters agree. Each Windows language says how its text
    /// reads (<c>LOCALE_IREADINGLAYOUT</c>), so no list of languages is kept here.
    /// </remarks>
    public static bool KeyboardReadsRightToLeft => LayoutReadsRightToLeft(TypingLayout());

    /// <summary>
    /// The keyboard layout the user types into the app in front with: the layout of the thread that holds that app's keyboard
    /// focus, which need not be the thread of its top-level window. The panel's hook asks it what a key types while the panel
    /// leaves the keyboard with that app (<see cref="FocuslessPanelInput"/>), and the drawn caret asks it which way the typing
    /// goes (<see cref="KeyboardReadsRightToLeft"/>).
    /// </summary>
    /// <returns>The layout (<c>HKL</c>); with no window in front, the calling thread's.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why the focus thread.</b> An app's text can live on another thread than its frame, the two threads' input attached:
    /// Windows 11's Notepad keeps its frame on one thread and its text (<c>RichEditD2DPT</c>) on another. Windows keeps a
    /// keyboard layout per thread, and a switch (Win+Space, Alt+Shift) changes the layout of the thread with the focus alone:
    /// the frame's thread stayed English while Notepad typed Hebrew, so Hebrew typed over Notepad reached the panel's search
    /// as Latin letters, and the drawn caret took the English direction [verified 2026-12-05 on Windows 11 26200 in a test
    /// desktop; CLAUDE.md §2.59, §2.74]. Until then both read the frame's thread.
    /// </para>
    /// <para>
    /// The focus comes from <c>GetGUIThreadInfo</c> on the frame's thread (<see cref="InputThreadWatch.KeyboardWindow"/>: the
    /// focus window, else the active window, else the frame itself), which attached threads share. In an app with one thread
    /// that is the frame's own thread, as before.
    /// </para>
    /// </remarks>
    public static nint TypingLayout() =>
        TypingLayout(GetForegroundWindow(), InputThreadWatch.KeyboardWindow, ThreadOf, GetKeyboardLayout);

    /// <summary>
    /// The rule of <see cref="TypingLayout()"/> over the three reads it makes, so a test can stand in for Windows: the layout of
    /// the thread that owns the window with the keyboard focus.
    /// </summary>
    /// <param name="foreground">The window in front, or 0 for none.</param>
    /// <param name="keyboardWindow">The window that gets the keys sent to a window's thread (<see cref="InputThreadWatch.KeyboardWindow"/>).</param>
    /// <param name="threadOf">The thread that owns a window, or 0 for a window that is gone.</param>
    /// <param name="layoutOf">A thread's keyboard layout (0: the calling thread's).</param>
    /// <returns>The layout.</returns>
    /// <exception cref="ArgumentNullException">A delegate is <see langword="null"/>.</exception>
    internal static nint TypingLayout(nint foreground, Func<nint, nint> keyboardWindow, Func<nint, uint> threadOf, Func<uint, nint> layoutOf)
    {
        ArgumentNullException.ThrowIfNull(keyboardWindow);
        ArgumentNullException.ThrowIfNull(threadOf);
        ArgumentNullException.ThrowIfNull(layoutOf);
        if (foreground == 0)
        {
            return layoutOf(0);
        }

        // The focus window can go between the two reads (its thread then answers 0): the frame's thread is the next best, as
        // before the focus was asked. A frame that is gone too leaves 0, the calling thread's layout.
        uint thread = threadOf(keyboardWindow(foreground));
        if (thread == 0)
        {
            thread = threadOf(foreground);
        }

        return layoutOf(thread);
    }

    /// <summary>The thread that owns a window.</summary>
    /// <param name="window">The window, or 0.</param>
    /// <returns>Its thread, or 0 for no window or one that is gone.</returns>
    private static uint ThreadOf(nint window) => window == 0 ? 0 : GetWindowThreadProcessId(window, out _);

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
