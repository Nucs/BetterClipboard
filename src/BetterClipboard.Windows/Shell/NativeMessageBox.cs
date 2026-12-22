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
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static void ShowError(string title, string text)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(text);

        // Without an owner window it could open behind the one in front, where nobody would look for it.
        _ = MessageBox(0, text, title, MB_OK | MB_ICONERROR | MB_SETFOREGROUND);
    }
}
