using System.Runtime.InteropServices;

namespace BetterClipboard.Windows.Interop;

/// <summary>
/// Declarations for Windows' text cursor settings (<see cref="Input.SystemCaret"/>): the caret the panel draws in its search
/// box while it leaves the keyboard with the app follows them (CLAUDE.md §2.74), as WinUI's own text boxes do.
/// </summary>
internal static partial class NativeMethods
{
    /// <summary>
    /// <c>SM_CARETBLINKINGENABLED</c>: nonzero while the caret may blink. Windows switches it off for a session that asks
    /// for it (a remote desktop that saves bandwidth); a Windows without the metric answers 0 with an error.
    /// </summary>
    internal const int SM_CARETBLINKINGENABLED = 0x2002;

    /// <summary>
    /// <c>SPI_GETCARETWIDTH</c>: the caret's width in physical pixels (Settings › Accessibility › Text cursor's thickness; 1
    /// by default).
    /// </summary>
    internal const uint SPI_GETCARETWIDTH = 0x2006;

    /// <summary>
    /// How long the caret stays on, and then off, in one blink (Control Panel's cursor blink rate): milliseconds,
    /// <c>INFINITE</c> (<see cref="uint.MaxValue"/>) when it does not blink, 0 on failure.
    /// </summary>
    /// <returns>The blink time.</returns>
    [LibraryImport("user32.dll")]
    internal static partial uint GetCaretBlinkTime();

    /// <summary>A system metric (<c>SM_*</c>).</summary>
    /// <param name="nIndex">The metric.</param>
    /// <returns>Its value; 0 for a metric this Windows does not know, with the last error set.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int GetSystemMetrics(int nIndex);

    /// <summary>Reads a system-wide parameter that is a single number (<c>SystemParametersInfoW</c> with a <c>DWORD</c>).</summary>
    /// <param name="uiAction">The parameter (<c>SPI_GET*</c>).</param>
    /// <param name="uiParam">Its extra argument (0 for the parameters read here).</param>
    /// <param name="pvParam">Receives the value.</param>
    /// <param name="fWinIni">0: nothing is written.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SystemParametersInfo(uint uiAction, uint uiParam, out uint pvParam, uint fWinIni);

    /// <summary>
    /// <c>LOCALE_IREADINGLAYOUT</c>: how a language's text is read — 0 left to right, 1 right to left (Hebrew, Arabic,
    /// Persian…), 2 and 3 vertical. Windows 7 and later.
    /// </summary>
    internal const uint LOCALE_IREADINGLAYOUT = 0x70;

    /// <summary><c>LOCALE_RETURN_NUMBER</c>: the answer comes back as a number (a <c>DWORD</c>), not as text.</summary>
    internal const uint LOCALE_RETURN_NUMBER = 0x20000000;

    /// <summary>
    /// A number Windows knows about a language (<c>GetLocaleInfoW</c> with <see cref="LOCALE_RETURN_NUMBER"/>): read into a
    /// <c>DWORD</c>, two characters of the call's buffer.
    /// </summary>
    /// <param name="Locale">The language (an LCID; a keyboard layout's low word is one).</param>
    /// <param name="LCType">What to read, with <see cref="LOCALE_RETURN_NUMBER"/>.</param>
    /// <param name="lpLCData">Receives the number.</param>
    /// <param name="cchData">The buffer's size in characters: 2 for a <c>DWORD</c>.</param>
    /// <returns>The characters written (2), or 0 on failure (an unknown language, with the last error set).</returns>
    [LibraryImport("kernel32.dll", EntryPoint = "GetLocaleInfoW", SetLastError = true)]
    internal static partial int GetLocaleInfoNumber(uint Locale, uint LCType, out uint lpLCData, int cchData);
}
