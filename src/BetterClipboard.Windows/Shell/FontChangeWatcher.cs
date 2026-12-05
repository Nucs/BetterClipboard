using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Interop;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Shell;

/// <summary>
/// Tells when fonts were added to or removed from Windows (CLAUDE.md §2.79): the owner's "register to win message about font
/// update/sync". Settings' list of fonts is read again, and a picked font that came or went is drawn or replaced by the
/// default.
/// </summary>
/// <remarks>
/// <para>
/// <b>How.</b> Windows broadcasts <c>WM_FONTCHANGE</c> to every top-level window when a font is installed or removed
/// (Settings › Personalization › Fonts, File Explorer's <i>Install</i>, a program's <c>AddFontResource</c> followed by the
/// broadcast). Broadcasts skip message-only windows, so the watcher has a hidden top-level window of its own on a thread of
/// its own (<see cref="MessageWindowThread"/> with <c>messageOnly: false</c>, like the tray icon's, which must hear
/// <c>TaskbarCreated</c>): a broadcast sent with <c>SendMessage</c> waits for every window, and this one answers at once.
/// </para>
/// <para>
/// <b>One event per burst.</b> Installing a dozen fonts broadcasts a dozen times; <see cref="Changed"/> is raised once, when
/// no broadcast came for <see cref="QuietTime"/>, on a thread-pool thread. Nothing is polled: a font that changes without a
/// broadcast (a program that forgets to send it) is seen at the next read, when Settings opens.
/// </para>
/// </remarks>
public sealed class FontChangeWatcher : IDisposable
{
    /// <summary>How long after the last broadcast <see cref="Changed"/> is raised: a burst of installs reads the fonts once.</summary>
    public static readonly TimeSpan QuietTime = TimeSpan.FromMilliseconds(500);

    /// <summary>The hidden top-level window that hears the broadcasts.</summary>
    private readonly MessageWindowThread window;

    /// <summary>Raises <see cref="Changed"/> once the broadcasts went quiet.</summary>
    private readonly Timer quiet;

    /// <summary>1 once disposed: a timer that fires during the dispose raises nothing.</summary>
    private int disposed;

    /// <summary>Starts listening: creates the hidden window and its thread.</summary>
    /// <exception cref="System.ComponentModel.Win32Exception">The window could not be created.</exception>
    public FontChangeWatcher()
    {
        quiet = new Timer(_ => Raise(), null, Timeout.Infinite, Timeout.Infinite);
        window = new MessageWindowThread("Fonts", messageOnly: false)
        {
            // Set once the window exists: a broadcast in the microseconds before is missed, as one before the start would be.
            MessageHandler = OnMessage,
        };
    }

    /// <summary>
    /// Raised on a thread-pool thread when fonts were added to or removed from Windows: once per burst of broadcasts,
    /// <see cref="QuietTime"/> after the last. A handler that throws is logged; the watcher keeps listening.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>The hidden window's handle: tests send it the broadcast's message directly, so no other program sees it.</summary>
    internal nint WindowHandle => window.Handle;

    /// <summary>Stops listening: removes the window and its thread, and raises nothing afterwards.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            window.Dispose();
            quiet.Dispose();
        }
    }

    /// <summary>The window's messages (on its thread): a font change (re)starts the quiet time; everything else falls through.</summary>
    /// <param name="message">The message.</param>
    /// <param name="wParam">Its first parameter (unused).</param>
    /// <param name="lParam">Its second parameter (unused).</param>
    /// <returns><see langword="null"/>: Windows' default handling for every message, <c>WM_FONTCHANGE</c> included (it expects no answer).</returns>
    private nint? OnMessage(uint message, nint wParam, nint lParam)
    {
        if (message == WM_FONTCHANGE && Volatile.Read(ref disposed) == 0)
        {
            try
            {
                quiet.Change(QuietTime, Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException)
            {
                // Disposed between the check and the change: nothing more to tell.
            }
        }

        return null;
    }

    /// <summary>Raises <see cref="Changed"/> (a thread-pool thread), unless disposed meanwhile; a handler's failure is logged.</summary>
    private void Raise()
    {
        if (Volatile.Read(ref disposed) != 0)
        {
            return;
        }

        AppLog.Info("Windows' fonts changed (WM_FONTCHANGE): the fonts are read again.");
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Following a change of Windows' fonts failed: {ex.Message}");
        }
    }
}
