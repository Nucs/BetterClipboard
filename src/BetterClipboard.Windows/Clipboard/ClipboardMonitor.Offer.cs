using System.ComponentModel;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;
using BetterClipboard.Windows.Imaging;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Clipboard;

/// <summary>
/// The payloads that only pass through the clipboard, one paste of several after the other (CLAUDE.md §2.94): promised instead
/// of written, so that their being read shows (<see cref="ClipboardOffer"/>), and marked so that Windows' history and other
/// clipboard managers leave them alone.
/// </summary>
public sealed partial class ClipboardMonitor
{
    /// <summary>
    /// How often a write tries to open the clipboard while a promise is out (~3 s): the program that is being pasted into may
    /// keep the clipboard open while it copies a big picture, and giving up would end the paste between two cards.
    /// </summary>
    private const int OpenAttemptsWhilePromised = 200;

    /// <summary>
    /// The markers of a payload in passing, all with the value 0: Windows' history and its cloud leave it out for the first,
    /// third and fourth, other clipboard managers for the first or the second.
    /// </summary>
    private static readonly ClipFormatData[] PassingMarkers =
    [
        new(ClipFormatNames.ExcludeFromMonitor, new byte[4]),
        new(ClipFormatNames.ViewerIgnore, new byte[4]),
        new(ClipFormatNames.CanIncludeInHistory, new byte[4]),
        new(ClipFormatNames.CanUploadToCloud, new byte[4]),
    ];

    /// <summary>The payload that is on the clipboard as a promise, or <see langword="null"/> (monitor thread only).</summary>
    private ClipboardOffer? offer;

    /// <summary>
    /// The window that made <see cref="offer"/> (monitor thread only): the promise is still kept while that window goes, when
    /// <see cref="window"/> is no longer there to ask.
    /// </summary>
    private nint offerWindow;

    /// <summary>Tells which processes get nothing of a payload in passing, given the paste's target. Set by tests, whose clipboard has no shell.</summary>
    internal Func<nint, Func<uint, bool>> BystandersOf { get; init; } =
        static target => ClipboardOffer.BystandersOf(target, GetShellWindow(), SourceAppResolver.TryGetImagePath);

    /// <summary>
    /// Puts a payload on the clipboard that is there for one paste only, and tells when it has been read. The payload that stays there after
    /// the paste goes with <see cref="WriteAsync"/>, instead or, in a terminal, behind it: a promise dies with this process, and the
    /// markers would keep it out of the user's other clipboard managers.
    /// </summary>
    /// <remarks>
    /// Runs on the monitor thread like <see cref="WriteAsync"/>, with the same formats left out and the same order. The data is
    /// kept until it is asked for or the next payload comes.
    /// </remarks>
    /// <param name="formats">The payload.</param>
    /// <param name="target">The top-level window it will be pasted into: only for one of its own windows does the shell get it.</param>
    /// <returns>The offer, once the clipboard is closed again.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="formats"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The monitor is not running.</exception>
    /// <exception cref="IOException">The clipboard stayed locked by another application.</exception>
    /// <exception cref="Win32Exception">Emptying the clipboard failed.</exception>
    /// <exception cref="OutOfMemoryException">A global memory block could not be allocated.</exception>
    public async Task<ClipboardOffer> OfferAsync(IReadOnlyList<ClipFormatData> formats, nint target)
    {
        ArgumentNullException.ThrowIfNull(formats);
        var host = window ?? throw new InvalidOperationException("The clipboard monitor is not running.");
        var complete = await ImageCodec.WithBitmapAsync(formats).ConfigureAwait(false);
        var isBystander = BystandersOf(target);
        return await host.InvokeAsync(() => OfferCore(host.Handle, complete, isBystander)).ConfigureAwait(false);
    }

    /// <summary>Promises formats to the clipboard (monitor thread).</summary>
    /// <param name="hwnd">The window that owns the clipboard from now on, and is asked for the data.</param>
    /// <param name="formats">Formats in placement order.</param>
    /// <param name="isBystander">Whether a process gets nothing of it.</param>
    /// <returns>The offer.</returns>
    /// <exception cref="IOException">The clipboard stayed locked by another application.</exception>
    /// <exception cref="Win32Exception">Emptying the clipboard failed.</exception>
    /// <exception cref="OutOfMemoryException">A global memory block could not be allocated.</exception>
    private ClipboardOffer OfferCore(nint hwnd, IReadOnlyList<ClipFormatData> formats, Func<uint, bool> isBystander)
    {
        var made = new ClipboardOffer(isBystander);
        OpenForWriting(hwnd);
        try
        {
            if (!EmptyClipboard())
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "EmptyClipboard failed.");
            }

            // Only now: emptying the clipboard tells the owner before that its data is no longer wanted. That may be this very
            // window with the offer before, and its message must not end the new one.
            offer = made;
            offerWindow = hwnd;
            foreach (var format in formats)
            {
                uint id = IdToWrite(format);
                if (id == 0)
                {
                    continue;
                }

                made.Owe(id, format);
                SetClipboardData(id, 0);

                // A promise has no handle to return, so the call answers 0 whether it worked or not.
                if (!IsClipboardFormatAvailable(id))
                {
                    int error = Marshal.GetLastPInvokeError();
                    made.Withdraw(id);
                    AppLog.Warn($"Promising '{format.Name}' to the clipboard failed (error {error}).");
                }
            }

            // Written, not promised: whoever honors them looks at their value and must not count as a reader.
            foreach (var marker in PassingMarkers)
            {
                Place(ClipboardFormatRegistry.GetOrRegisterId(marker.Name), marker);
            }
        }
        finally
        {
            CloseClipboard();
        }

        // As after WriteCore: closing moves the number on, and the notification carries the final one.
        selfWriteSequence = GetClipboardSequenceNumber();
        return made;
    }

    /// <summary>Answers the three messages a promise brings (monitor thread).</summary>
    /// <param name="msg">Message.</param>
    /// <param name="wParam">For <c>WM_RENDERFORMAT</c>, the format.</param>
    /// <returns>0 when it was one of them, otherwise <see langword="null"/>.</returns>
    private nint? OnOfferMessage(uint msg, nint wParam)
    {
        switch (msg)
        {
            case WM_RENDERFORMAT:
                HandOver((uint)wParam);
                return 0;
            case WM_RENDERALLFORMATS:
                HandOverTheRest();
                return 0;
            case WM_DESTROYCLIPBOARD:
                offer?.End();
                offer = null;
                return 0;
            default:
                return null;
        }
    }

    /// <summary>
    /// Hands a promised format to the program that asks for it, and notes who that is. The clipboard is open, by the reader:
    /// it must not be opened here.
    /// </summary>
    /// <param name="format">The format's id.</param>
    private void HandOver(uint format)
    {
        if (offer is not { } current || !current.TryGetOwed(format, out var data))
        {
            return;
        }

        // Asked now, while the reader waits and has the clipboard open. Without a window (OpenClipboard(NULL)) nobody is named.
        uint process = 0;
        nint reader = GetOpenClipboardWindow();
        if (reader != 0)
        {
            _ = GetWindowThreadProcessId(reader, out process);
        }

        if (process != 0 && current.IsBystander(process))
        {
            // Not answered: the reader gets nothing, and Windows asks again when the target comes for it.
            return;
        }

        try
        {
            Place(format, data);
        }
        finally
        {
            // Also when the memory was missing: somebody came for the payload, and the wait counts on hearing of it.
            current.NoteRead(format, process);

            // Whatever the number did, the content is still this window's own: the reader has the clipboard open, so nobody
            // else can have changed it meanwhile.
            selfWriteSequence = GetClipboardSequenceNumber();
        }
    }

    /// <summary>
    /// Writes what is still only promised, because the window goes away (the app ends during a paste): the user's last Ctrl+V
    /// may still be on its way to the target.
    /// </summary>
    private void HandOverTheRest()
    {
        if (offer is not { } current)
        {
            return;
        }

        if (!OpenClipboard(offerWindow))
        {
            AppLog.Warn($"A payload on its way could not be left on the clipboard (error {Marshal.GetLastPInvokeError()}).");
            return;
        }

        try
        {
            // Between the message and the opening another program may have copied something: that must stay.
            if (GetClipboardOwner() == offerWindow)
            {
                foreach (var (format, data) in current.Owed())
                {
                    Place(format, data);
                }
            }
        }
        finally
        {
            CloseClipboard();
        }

        current.End();
        offer = null;
    }

    /// <summary>
    /// Opens the clipboard to write to it, waiting for a program that has it open (monitor thread, which it blocks meanwhile).
    /// </summary>
    /// <remarks>
    /// While a promise is out, the program that has the clipboard open may be the one that waits for it: its call returns only
    /// once this thread has answered <c>WM_RENDERFORMAT</c>, which a sleeping thread does not. Both would wait for each other
    /// until the attempts run out. So sent messages are answered between two attempts, and only then: without a promise there
    /// is nothing to answer.
    /// </remarks>
    /// <param name="hwnd">The window that opens it.</param>
    /// <exception cref="IOException">The clipboard stayed locked by another application.</exception>
    private void OpenForWriting(nint hwnd)
    {
        bool opened = false;
        int attempts = offer is null ? 20 : OpenAttemptsWhilePromised;
        for (int attempt = 0; attempt < attempts && !(opened = OpenClipboard(hwnd)); attempt++)
        {
            if (offer is not null)
            {
                // Hands every sent message to the window procedure; posted ones stay where they are, so nothing else of the
                // monitor runs inside a write.
                PeekMessage(out _, 0, 0, 0, PM_NOREMOVE | PM_QS_SENDMESSAGE);
            }

            Thread.Sleep(15);
        }

        if (!opened)
        {
            throw new IOException($"The clipboard is locked by another application (window 0x{GetOpenClipboardWindow():X}).");
        }
    }
}
