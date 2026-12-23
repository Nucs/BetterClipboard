using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Shell;

/// <summary>
/// Windows' own message box, for the one moment in which BetterClipboard has no window of its own: a start by hand that failed
/// (CLAUDE.md §2.88). It needs no XAML, no tray icon and no settings, whatever of them is missing.
/// </summary>
/// <remarks>
/// Everything else the app has to say goes into its windows or a notification: a message box takes the keyboard, and a start
/// in the background must never show one.
/// </remarks>
public static class NativeMessageBox
{
    /// <summary>
    /// Shows an error with an <em>OK</em> button and waits until it is closed. The calling thread keeps handling its window
    /// messages meanwhile, so the process still answers Windows.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="text">The message; line breaks are kept.</param>
    /// <param name="rightToLeft">
    /// Whether the message is in a language written right to left (<c>UiText.Current.IsRightToLeft</c>). It has no default on
    /// purpose: the marks in a Hebrew text are enough in the app's own windows, but not here (<see cref="ErrorStyle"/>).
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="title"/> or <paramref name="text"/> is <see langword="null"/>.</exception>
    public static void ShowError(string title, string text, bool rightToLeft)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(text);

        // Without an owner window it could open behind the one in front, where nobody would look for it.
        _ = MessageBox(0, text, title, ErrorStyle(rightToLeft));
    }

    /// <summary>
    /// The box's button, sign and behavior; in a language written right to left also the reading order and alignment that
    /// Windows gives such a program's boxes, mirrored: the sign at the right, the close button at the left.
    /// </summary>
    /// <remarks>
    /// Every window of the app keeps its left-to-right layout in Hebrew (CLAUDE.md §2.37), and its text carries its direction in
    /// a pair of marks. A message box orders each line it wraps on its own, so the marks hold for the first line only, and in
    /// the lines after it names, numbers and full stops change places. Only this style tells Windows the direction of every
    /// line, and it comes with the mirrored box.
    /// </remarks>
    /// <param name="rightToLeft">Whether the message is in a language written right to left.</param>
    /// <returns>The style for <c>MessageBox</c> (<c>MB_*</c>).</returns>
    internal static uint ErrorStyle(bool rightToLeft)
    {
        const uint Plain = MB_OK | MB_ICONERROR | MB_SETFOREGROUND;

        // Both or none: with the reading order alone, the mirrored box keeps its text at the left, away from the sign.
        return rightToLeft ? Plain | MB_RTLREADING | MB_RIGHT : Plain;
    }
}
