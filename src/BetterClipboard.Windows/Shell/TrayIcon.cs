using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Interop;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Shell;

/// <summary>
/// One entry of the tray context menu.
/// </summary>
/// <param name="Text">Label (ignored for separators). Use <c>&amp;</c> for an access key.</param>
/// <param name="Invoke">Action run on the tray thread when chosen — marshal to the UI thread inside it.</param>
/// <param name="IsChecked">Show a check mark.</param>
/// <param name="IsEnabled">Allow choosing it.</param>
/// <param name="IsSeparator">Render a separator line instead of an item.</param>
public sealed record TrayMenuItem(string Text, Action? Invoke, bool IsChecked = false, bool IsEnabled = true, bool IsSeparator = false)
{
    /// <summary>A separator line.</summary>
    public static TrayMenuItem Separator { get; } = new(string.Empty, null, IsSeparator: true);
}

/// <summary>
/// A notification-area (tray) icon implemented directly on <c>Shell_NotifyIcon</c>, with a native popup
/// menu — no UI-framework dependency, so it keeps working even when no XAML window exists.
/// </summary>
/// <remarks>
/// <para>
/// Uses <c>NOTIFYICON_VERSION_4</c> callbacks: a left click arrives as <c>NIN_SELECT</c>, keyboard
/// activation as <c>NIN_KEYSELECT</c>, and the context menu as <c>WM_CONTEXTMENU</c> with the anchor point
/// packed in wParam.
/// </para>
/// <para>
/// The host window is a hidden <b>top-level</b> window (not message-only) because only top-level windows
/// receive the <c>TaskbarCreated</c> broadcast sent when Explorer restarts — without re-adding on that
/// message the icon would silently vanish after an Explorer crash or after "free Win+V" restarts it.
/// </para>
/// <para>
/// <b>Handing the icon to another process</b> (the silent restart, CLAUDE.md §2.46). An icon belongs to its window, and
/// two processes cannot share one, so the new process adds its own icon <b>hidden</b> (<c>NIS_HIDDEN</c>: registered, not
/// shown anywhere), and the old process, at the moment it lets go, reveals that icon and removes its own in two calls a
/// fraction of a millisecond apart (<see cref="HandOverTo"/>). Explorer handles both before it draws again, so the icon
/// stays in its place [verified on Windows 11 25H2 with the icon pinned to the taskbar: no frame changed]. Adding the
/// new icon visibly first showed two icons for about 60 ms; removing the old one first would leave a gap. Explorer
/// accepts the reveal from the old process although the icon's window belongs to the new one.
/// </para>
/// <para>
/// <b>Windows asking the app to close.</b> The host window is BetterClipboard's one hidden top-level window that exists
/// for the app's whole run, so it is where Windows' request to close the app arrives: <c>WM_QUERYENDSESSION</c>, then
/// <c>WM_ENDSESSION</c>, both with <c>ENDSESSION_CLOSEAPP</c>, before a package update or removal [verified on Windows 11
/// 26200: the request came as these two, and the app was gone half a second later] and from an installer through the
/// Restart Manager. A process that stays is ended by Windows about 30 s later, and the Microsoft Store files that as a hang
/// [verified: the running 1.2.13.0 was ended 35.8 s into an update, event "Application Hang" 1002]. A <c>WM_CLOSE</c> sent
/// to this window counts as the same request: another publisher reports Windows sending one to an app that does not exit
/// (WindowsAppSDK issue 6797), and a program that closes every window of a process sends one. <c>taskkill</c> without
/// <c>/F</c> closes only visible windows, which here is the panel: since 2026-12-13 the panel tells that close from the
/// user's and lets it go, and BetterClipboard exits (<see cref="WindowCloseWatch"/>) [verified on the Store edition
/// 1.2.16.0; before, the panel took it like Alt+F4 and the app stayed]. <see cref="CloseRequested"/> tells the app to
/// exit; the icon itself only reports.
/// </para>
/// <para>
/// <b>What the app heard of Windows' end.</b> The icon also keeps what its window heard of Windows ending the app or the
/// session (<see cref="EndSession"/>), for the clipboard panel: during a package update the panel's own window was closed
/// about 2 ms after this window had answered <c>WM_QUERYENDSESSION</c> [verified 2026-12-13 with the Store edition
/// 1.2.17.0], so the panel weighs this window's state with its own to tell Windows' close of it from another program's
/// (<see cref="WindowCloseWatch.Attribute"/>).
/// </para>
/// </remarks>
public sealed class TrayIcon : IDisposable
{
    /// <summary>The message Explorer sends the icon's window for clicks and notification events (internal: tests post it).</summary>
    internal const uint CallbackMessage = WM_APP + 0x40;

    /// <summary>
    /// The callback event of a click on a notification the icon showed (<c>NIN_BALLOONUSERCLICK</c>): Windows 10 and 11 send
    /// it for a click on the toast a <c>NIF_INFO</c> notification becomes (internal: tests post it).
    /// </summary>
    internal const uint NotificationClickEvent = WM_USER + 5;

    /// <summary>
    /// The callback event Windows sends when a notification the icon asked for appears on screen (<c>NIN_BALLOONSHOW</c>);
    /// only logged, to tell from the log when a notification really showed (it can wait behind others, or for the user).
    /// </summary>
    internal const uint NotificationShownEvent = WM_USER + 2;

    /// <summary>
    /// The callback event of a notification taken off the screen for a reason other than its time or a click, such as the
    /// icon going away (<c>NIN_BALLOONHIDE</c>); only logged.
    /// </summary>
    internal const uint NotificationHiddenEvent = WM_USER + 3;

    /// <summary>
    /// The callback event of a notification that timed out or that the user closed with its X (<c>NIN_BALLOONTIMEOUT</c>);
    /// only logged. A click on it can no longer come.
    /// </summary>
    internal const uint NotificationTimeoutEvent = WM_USER + 4;

    private const uint IconId = 1;
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_STATE = 0x8, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    private const uint NIS_HIDDEN = 0x1;

    /// <summary>
    /// The title of the icon's host window: <see cref="MessageWindowThread"/> titles its window "BetterClipboard {name}",
    /// and the name here is "Tray". Another process finds a BetterClipboard's icon window by it (its class name is made up
    /// per process); keep the two in step.
    /// </summary>
    private const string HostWindowTitle = "BetterClipboard Tray";
    private const uint NIIF_INFO = 0x1, NIIF_NOSOUND = 0x10;
    private const uint NOTIFYICON_VERSION_4 = 4;
    private const uint NIN_SELECT = WM_USER, NIN_KEYSELECT = WM_USER + 1;
    private const uint MF_STRING = 0x0, MF_GRAYED = 0x1, MF_CHECKED = 0x8, MF_SEPARATOR = 0x800;
    private const uint TPM_RIGHTBUTTON = 0x2, TPM_RETURNCMD = 0x100, TPM_NONOTIFY = 0x80;
    private const uint IMAGE_ICON = 1, LR_LOADFROMFILE = 0x10;
    private const int SM_CXSMICON = 49, SM_CYSMICON = 50;

    /// <summary>The timer that tries a refused add again (<see cref="ScheduleAddRetry"/>), on the tray window.</summary>
    private const nuint RetryAddTimerId = 0xB0C1;

    /// <summary>How many tries come at the short interval before the timer slows down (Explorer may be gone for a while).</summary>
    private const int FastAddRetries = 30;

    private readonly MessageWindowThread window;
    private readonly uint taskbarCreatedMessage;
    private readonly string iconPath;

    /// <summary>
    /// <c>Shell_NotifyIcon</c>, or a stand-in in tests: every call to Explorer goes through it, so a test can play an Explorer
    /// that answers late or not at all.
    /// </summary>
    private readonly Func<uint, NOTIFYICONDATAW, bool> notify;

    /// <summary>The short interval between tries of a refused add; the long one is fifteen times it.</summary>
    private readonly TimeSpan retryAddInterval;
    private nint icon;
    private string tooltip;
    private bool added;

    /// <summary>How many times in a row Explorer refused the icon; 0 while it is in place. Tray thread only.</summary>
    private int addRetries;

    /// <summary>The icon is registered but not shown (<c>NIS_HIDDEN</c>) until <see cref="Reveal"/>. Tray thread only.</summary>
    private bool hidden;

    /// <summary>
    /// The tag of the last notification shown (<see cref="ShowNotification"/>), raised by <see cref="NotificationClicked"/>
    /// when the user clicks it; <see langword="null"/> for a notification without one, and after its click. Tray thread only.
    /// </summary>
    /// <remarks>
    /// Not cleared when a notification times out: Windows reports the timeout of a notification a newer one replaced only
    /// after the newer one was shown, which would clear the newer one's tag. A notification that timed out cannot be clicked
    /// (Windows 11 does not keep these in its notification center), so a stale tag does no harm.
    /// </remarks>
    private string? shownTag;

    /// <summary>
    /// Whether this icon asked Windows for a notification since it was added: its removal then takes the notification down
    /// first (<see cref="ClearNotification"/>). Tray thread only.
    /// </summary>
    private bool notificationShown;

    /// <summary>
    /// A notification that came while the icon was not in the notification area, or hidden: shown the moment it is
    /// (<see cref="ShowPending"/>). Only the newest one waits. Tray thread only.
    /// </summary>
    private (string Title, string Text, string? Tag)? pendingNotification;

    /// <summary>
    /// The first close request Windows sent (<see cref="CloseRequested"/>'s argument), or <see langword="null"/> while none
    /// came. Written once on the tray thread, read from any thread (<see cref="CloseRequest"/>).
    /// </summary>
    private volatile string? closeRequest;

    /// <summary>
    /// <see cref="EndSession"/> as two bits (1 = <see cref="EndSessionState.Ending"/>, 2 = <see cref="EndSessionState.AppAlone"/>),
    /// so the UI thread can read it while the tray thread writes it. Written on the tray thread only.
    /// </summary>
    private int endSessionBits;

    /// <summary>
    /// Creates the tray icon: visible immediately, or registered but hidden (<paramref name="startHidden"/>) for a silent
    /// restart's new process, whose icon the old process reveals when it lets go of its own (<see cref="HandOverTo"/>).
    /// </summary>
    /// <param name="iconPath">Path of a multi-size <c>.ico</c> file.</param>
    /// <param name="tooltip">Hover text (max 127 chars).</param>
    /// <param name="startHidden">
    /// Register the icon hidden. Footgun: it stays invisible until someone reveals it (<see cref="Reveal"/>, or another
    /// process's <see cref="HandOverTo"/>); an Explorer restart meanwhile re-adds it hidden too.
    /// </param>
    /// <exception cref="System.ComponentModel.Win32Exception">The host window could not be created.</exception>
    public TrayIcon(string iconPath, string tooltip, bool startHidden = false)
        : this(iconPath, tooltip, startHidden, notify: null, retryAddInterval: null)
    {
    }

    /// <summary>
    /// Creates the tray icon with a stand-in for Explorer's <c>Shell_NotifyIcon</c>; tests play a busy or missing Explorer
    /// with it, without an icon ever reaching the real notification area.
    /// </summary>
    /// <param name="iconPath">Path of a multi-size <c>.ico</c> file (a missing one gives an icon without a picture).</param>
    /// <param name="tooltip">Hover text (max 127 chars).</param>
    /// <param name="startHidden">Register the icon hidden (see the public constructor).</param>
    /// <param name="notify">Replaces <c>Shell_NotifyIcon</c>; <see langword="null"/> for the real one. Called on the tray thread.</param>
    /// <param name="retryAddInterval">The short interval between tries of a refused add; <see langword="null"/> for 2 seconds.</param>
    /// <exception cref="System.ComponentModel.Win32Exception">The host window could not be created.</exception>
    internal TrayIcon(string iconPath, string tooltip, bool startHidden, Func<uint, NOTIFYICONDATAW, bool>? notify, TimeSpan? retryAddInterval)
    {
        this.iconPath = iconPath;
        this.tooltip = tooltip;
        this.notify = notify ?? ((message, data) => Shell_NotifyIcon(message, data));
        this.retryAddInterval = retryAddInterval ?? TimeSpan.FromSeconds(2);
        hidden = startHidden;
        taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        window = new MessageWindowThread("Tray", messageOnly: false);
        window.MessageHandler = OnMessage;
        window.InvokeAsync(() =>
        {
            icon = LoadIcon();
            Add();
        }).GetAwaiter().GetResult();
    }

    /// <summary>Raised on the tray thread on left click / keyboard activation.</summary>
    public event EventHandler? Invoked;

    /// <summary>
    /// Raised on the tray thread when the user clicks a notification shown with a tag (<see cref="ShowNotification"/>), with
    /// that tag: the history budget's warning opens Settings this way. Marshal to the UI thread inside the handler.
    /// </summary>
    public event EventHandler<string>? NotificationClicked;

    /// <summary>
    /// Raised on the tray thread when Windows asks BetterClipboard to close, with what it sent, for the log:
    /// <c>WM_ENDSESSION</c> for this app alone (<c>ENDSESSION_CLOSEAPP</c>: a package update or removal, an installer
    /// through the Restart Manager), or <c>WM_CLOSE</c> to the icon's hidden window (a program that closes every window of
    /// the process). Windows ends a process that stays about 30 s later. Raised once per icon.
    /// </summary>
    /// <remarks>
    /// Footgun: queue the exit to the UI thread and return at once. The exit disposes this icon, which waits for this thread,
    /// so a handler that waited for the exit would wait for itself. A request that came before anyone listened (to a silent
    /// restart's icon, CLAUDE.md §2.46) was raised to nobody: read <see cref="CloseRequest"/> right after subscribing.
    /// </remarks>
    public event EventHandler<string>? CloseRequested;

    /// <summary>
    /// What Windows' close request was (<see cref="CloseRequested"/>'s argument), or <see langword="null"/> while none came:
    /// the subscriber's check for a request that came before it listened.
    /// </summary>
    public string? CloseRequest => closeRequest;

    /// <summary>
    /// What the icon's window has heard of Windows ending this app or the session (any thread): Windows asked
    /// <c>WM_QUERYENDSESSION</c>, or announced the end, and has not called it off since. The clipboard panel weighs it with
    /// its own window's state when its window is closed (<see cref="WindowCloseWatch.Attribute"/>).
    /// </summary>
    /// <remarks>
    /// It follows the same rule as an <see cref="EndSessionWatch"/> (<see cref="EndSessionState.After"/>), noted before the
    /// icon answers, so a window Windows closes right after this one agreed already sees it. Unlike
    /// <see cref="CloseRequest"/>, it also records the end of the whole session (a sign-out, a shutdown), which raises no
    /// close request: a window closed then must not be refused either.
    /// </remarks>
    public EndSessionState EndSession
    {
        get
        {
            int now = Volatile.Read(ref endSessionBits);
            return new EndSessionState((now & 1) != 0, (now & 2) != 0);
        }
    }

    /// <summary>The icon's host window (internal: tests post Explorer's callback messages to it).</summary>
    internal nint HostWindow => window.Handle;

    /// <summary>
    /// Builds the context menu each time it opens (so check marks reflect current state). Called on the tray thread.
    /// </summary>
    public Func<IReadOnlyList<TrayMenuItem>>? MenuProvider { get; set; }

    /// <summary>
    /// Updates the hover text.
    /// </summary>
    /// <param name="text">New tooltip (truncated to 127 chars).</param>
    public void SetTooltip(string text) => window.Post(() =>
    {
        tooltip = text;
        if (added)
        {
            var data = CreateData(NIF_TIP | NIF_SHOWTIP);
            notify(NIM_MODIFY, data);
        }
    });

    /// <summary>
    /// Shows a short notification from the tray icon (Windows 10 and 11 show it as a toast, without a sound). For a message
    /// the user must see although no BetterClipboard window is open, such as "copied, but not pasted".
    /// </summary>
    /// <remarks>
    /// A notification asked for while the icon is not in the notification area yet (early sign-in, Explorer restarting) or
    /// still hidden (a silent restart's new process) waits, and shows the moment the icon does; only the newest waits.
    /// Nothing appears when the user turned off notifications for the app, so callers must not depend on it being seen.
    /// </remarks>
    /// <param name="title">The title (truncated to 63 characters).</param>
    /// <param name="text">The message (truncated to 255 characters).</param>
    /// <param name="tag">
    /// What a click on it means, handed to <see cref="NotificationClicked"/>; <see langword="null"/> for a notification a
    /// click does nothing for.
    /// </param>
    public void ShowNotification(string title, string text, string? tag = null) => window.Post(() =>
    {
        if (!added || hidden)
        {
            pendingNotification = (title, text, tag);
            return;
        }

        Show(title, text, tag);
    });

    /// <summary>
    /// Shows an icon created hidden; nothing happens for a visible one. Also right after another process revealed it
    /// (<see cref="HandOverTo"/>): Explorer shows it already, and this brings this object in line, so an Explorer restart
    /// later re-adds it visible.
    /// </summary>
    public void Reveal() => window.Post(() =>
    {
        if (!hidden)
        {
            return;
        }

        hidden = false;
        if (added)
        {
            var data = CreateData(NIF_STATE);
            data.dwState = 0;
            data.dwStateMask = NIS_HIDDEN;
            notify(NIM_MODIFY, data);
        }

        // A notification that waited for the icon to show (a silent restart's new process) goes out now.
        ShowPending();
    });

    /// <summary>
    /// Hands the notification-area icon to another BetterClipboard process that created its own hidden: reveals that icon
    /// and removes this one, back to back on the tray thread, so the notification area shows neither two icons nor none
    /// (see the class remarks). Afterwards this object has no icon; <see cref="Dispose"/> still ends its thread.
    /// </summary>
    /// <param name="processId">The other process (it must have created its icon with <c>startHidden</c>).</param>
    /// <returns>
    /// <see langword="true"/> when the other icon was revealed and this one removed. <see langword="false"/> when the other
    /// process has no icon window, or Explorer refused the reveal (no icon of that window yet, Explorer not running): this
    /// icon is then left as it was, and the caller removes it with <see cref="Dispose"/>, leaving a moment without an icon
    /// until the other process reveals its own.
    /// </returns>
    /// <exception cref="ObjectDisposedException">This icon was disposed.</exception>
    public bool HandOverTo(int processId)
    {
        nint other = FindHostWindow(processId);
        if (other == 0)
        {
            return false;
        }

        return window.InvokeAsync(() =>
        {
            // The other icon has the same id on its own window; only its state changes. Both calls go to Explorer within a
            // fraction of a millisecond, before its next layout pass.
            var reveal = CreateData(NIF_STATE);
            reveal.hWnd = other;
            reveal.dwState = 0;
            reveal.dwStateMask = NIS_HIDDEN;
            if (!notify(NIM_MODIFY, reveal))
            {
                return false;
            }

            if (added)
            {
                // This process is about to end: a notification of its own would be orphaned (see ClearNotification).
                ClearNotification();
                notify(NIM_DELETE, CreateData(0));
                added = false;
            }

            return true;
        }).GetAwaiter().GetResult();
    }

    /// <summary>Removes the icon and stops the tray thread.</summary>
    public void Dispose()
    {
        try
        {
            window.InvokeAsync(() =>
            {
                KillTimer(window.Handle, RetryAddTimerId);
                if (added)
                {
                    // The notification first: the delete alone leaves it on screen, orphaned (see ClearNotification).
                    ClearNotification();
                    notify(NIM_DELETE, CreateData(0));
                    added = false;
                }

                if (icon != 0)
                {
                    DestroyIcon(icon);
                    icon = 0;
                }
            }).Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException ex)
        {
            AppLog.Warn($"Removing the tray icon failed: {ex.InnerException?.Message}");
        }

        window.Dispose();
    }

    /// <summary>Tray-thread message handler.</summary>
    /// <param name="msg">Message.</param>
    /// <param name="wParam">Parameter.</param>
    /// <param name="lParam">Parameter.</param>
    /// <returns>
    /// The message's answer when handled (1 for <c>WM_QUERYENDSESSION</c>: BetterClipboard may close; 0 otherwise),
    /// otherwise <see langword="null"/>.
    /// </returns>
    private nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg == taskbarCreatedMessage && taskbarCreatedMessage != 0)
        {
            // Explorer restarted: the old icon is gone, add it again.
            added = false;
            Add();
            return 0;
        }

        if (msg is WM_QUERYENDSESSION or WM_ENDSESSION)
        {
            // Noted first, before the answer goes back: Windows may close the panel's window right after this one agreed (about
            // 2 ms later during a package update, CLAUDE.md §2.82), and the panel reads this state then (EndSession).
            NoteEndSession(msg, wParam, lParam);
        }

        if (msg == WM_QUERYENDSESSION)
        {
            // Agreed, and nothing closes yet: another app's answer can still call the end of a session off, and when only this
            // app is to close (ENDSESSION_CLOSEAPP), WM_ENDSESSION follows. The question is logged for that case alone, so a
            // package update's sequence can be read afterwards without a line at every sign-out.
            if ((lParam & ENDSESSION_CLOSEAPP) != 0)
            {
                AppLog.Info("Windows asks whether BetterClipboard may close (WM_QUERYENDSESSION for this app alone: a package update or removal, or an installer): yes.");
            }

            return 1;
        }

        if (msg == WM_ENDSESSION)
        {
            // wParam 0: the end was called off after all. Without ENDSESSION_CLOSEAPP the whole session ends (sign-out,
            // shutdown) and Windows ends every process itself once the handlers have answered: an exit started now would
            // not finish, so that case stays as it always was.
            if (wParam != 0 && (lParam & ENDSESSION_CLOSEAPP) != 0)
            {
                RaiseCloseRequested("WM_ENDSESSION for this app alone");
            }

            return 0;
        }

        if (msg == WM_CLOSE)
        {
            // Answered here, never by DefWindowProc, which would destroy the icon's window under a running app
            // (MessageWindowThread swallows it too, for windows without a handler).
            RaiseCloseRequested("WM_CLOSE");
            return 0;
        }

        if (msg == WM_TIMER && (nuint)wParam == RetryAddTimerId)
        {
            // A refused add, tried again (ScheduleAddRetry); Add stops the timer once the icon is in place.
            if (added)
            {
                StopAddRetry();
            }
            else
            {
                Add();
            }

            return 0;
        }

        if (msg != CallbackMessage)
        {
            return null;
        }

        uint trayEvent = (uint)(lParam & 0xFFFF);
        switch (trayEvent)
        {
            case NIN_SELECT:
            case NIN_KEYSELECT:
                Invoked?.Invoke(this, EventArgs.Empty);
                return 0;
            case WM_CONTEXTMENU:
                // Version 4 packs the anchor point into wParam as signed 16-bit coordinates.
                int x = (short)(wParam & 0xFFFF);
                int y = (short)((wParam >> 16) & 0xFFFF);
                ShowMenu(x, y);
                return 0;
            case NotificationClickEvent:
                // One click, one answer: the tag is spent, so a second click event for the same toast does nothing.
                var tag = shownTag;
                shownTag = null;
                AppLog.Info($"Tray: the notification was clicked ({DescribeTag(tag)}).");
                if (tag is not null)
                {
                    NotificationClicked?.Invoke(this, tag);
                }

                return 0;
            case NotificationShownEvent:
                // Logged so that a notification nobody could click shows in the log as shown late, or never shown at all.
                AppLog.Info($"Tray: Windows shows the notification ({DescribeTag(shownTag)}).");
                return 0;
            case NotificationHiddenEvent:
                AppLog.Info($"Tray: Windows took the notification off the screen ({DescribeTag(shownTag)}).");
                return 0;
            case NotificationTimeoutEvent:
                AppLog.Info($"Tray: the notification timed out or was closed ({DescribeTag(shownTag)}).");
                return 0;
        }

        return 0;
    }

    /// <summary>
    /// Whether icon data carries a notification's text: a <c>NIF_INFO</c> call with text shows a notification, one without
    /// takes the icon's notification down (<see cref="ClearNotification"/>). The tests' stand-in for Explorer tells the two
    /// apart with it (their project compiles no unsafe code).
    /// </summary>
    /// <param name="data">The data a <c>Shell_NotifyIcon</c> call carries (a copy: a fixed buffer is read in place only off a local).</param>
    /// <returns><see langword="true"/> when the text's first character is not the terminator.</returns>
    internal static unsafe bool HasInfoText(NOTIFYICONDATAW data) => data.szInfo[0] != '\0';

    /// <summary>A notification's tag as the log names it: the tag is a fixed word of the app's, never the notification's text.</summary>
    /// <param name="tag">The tag, or <see langword="null"/>.</param>
    /// <returns>For example <c>tag error-report</c>, or <c>no tag</c>.</returns>
    private static string DescribeTag(string? tag) => tag is null ? "no tag" : "tag " + tag;

    /// <summary>
    /// Updates <see cref="EndSession"/> for one end-session message (<see cref="EndSessionState.After"/>). Tray thread; the
    /// rule is arithmetic on two bits and never throws into the window procedure.
    /// </summary>
    /// <param name="msg"><c>WM_QUERYENDSESSION</c> or <c>WM_ENDSESSION</c>.</param>
    /// <param name="wParam">Its wParam (for <c>WM_ENDSESSION</c>: nonzero when the end goes ahead).</param>
    /// <param name="lParam">Its lParam (the <c>ENDSESSION_*</c> flags).</param>
    private void NoteEndSession(uint msg, nint wParam, nint lParam)
    {
        var next = EndSession.After(msg, wParam, lParam);
        Volatile.Write(ref endSessionBits, (next.Ending ? 1 : 0) | (next.AppAlone ? 2 : 0));
    }

    /// <summary>
    /// Records Windows' first close request and raises <see cref="CloseRequested"/> with it; a later one (WM_CLOSE after
    /// WM_ENDSESSION) changes nothing. Tray thread.
    /// </summary>
    /// <param name="reason">What Windows sent, for the log (content-free).</param>
    private void RaiseCloseRequested(string reason)
    {
        if (closeRequest is not null)
        {
            return;
        }

        // Recorded before it is raised, so no request falls between the two: a subscriber already there gets the event, one
        // that arrives later reads CloseRequest, and one that arrives in between may see both (it must take the request
        // once, as AppController does).
        closeRequest = reason;
        AppLog.Info($"Windows asked BetterClipboard to close ({reason}).");
        try
        {
            CloseRequested?.Invoke(this, reason);
        }
        catch (Exception ex)
        {
            // A handler's failure must not reach the window procedure; the exit it was to start is then up to Windows.
            AppLog.Error("Handling Windows' request to close BetterClipboard failed.", ex);
        }
    }

    /// <summary>Shows a notification now; the icon is in place and visible (tray thread).</summary>
    /// <param name="title">The title.</param>
    /// <param name="text">The text.</param>
    /// <param name="tag">What a click on it means, or <see langword="null"/>.</param>
    private void Show(string title, string text, string? tag)
    {
        var data = CreateData(NIF_INFO);
        data.dwInfoFlags = NIIF_INFO | NIIF_NOSOUND;
        SetInfoTexts(ref data, title, text);

        // Set before the call: Windows may report the click before Shell_NotifyIcon returns to this thread's next message.
        shownTag = tag;
        notificationShown = true;
        if (!notify(NIM_MODIFY, data))
        {
            // Nothing will show, and so nothing can be clicked: said in the log, since the caller cannot tell.
            AppLog.Warn($"Tray: Windows refused the notification ({DescribeTag(tag)}; Shell_NotifyIcon NIM_MODIFY failed).");
        }
    }

    /// <summary>
    /// Takes the icon's notification off the screen, and out of Windows' queue when Windows still holds it back (tray
    /// thread), before the icon goes: <c>NIM_MODIFY</c> with <c>NIF_INFO</c> and no text, the documented way. Nothing when
    /// the icon showed none or is not in place.
    /// </summary>
    /// <remarks>
    /// <b>Why:</b> deleting the icon alone does not do it on Windows 11. Its notification stays orphaned: it never times
    /// out, a click on it reaches no one (it only goes away), and every newer notification waits behind it until then. The
    /// review of 2026-12-21 clicked such orphans of copies that had exited and saw nothing happen; in a test desktop a
    /// clean exit's delete left one, and this call cleared even one Windows had not shown yet (its notification log:
    /// "Some toast notifications have been cleared"). A crash leaves no chance to call it (<see cref="RemoveLeftover"/>
    /// tries afterwards).
    /// </remarks>
    private void ClearNotification()
    {
        if (!notificationShown || !added)
        {
            return;
        }

        notificationShown = false;
        shownTag = null;

        // CreateData leaves every text empty: with NIF_INFO, an empty text is the request to remove the notification.
        notify(NIM_MODIFY, CreateData(NIF_INFO));
    }

    /// <summary>Shows the notification that waited for the icon, once the icon is in place and visible (tray thread).</summary>
    private void ShowPending()
    {
        if (pendingNotification is { } waiting && added && !hidden)
        {
            pendingNotification = null;
            Show(waiting.Title, waiting.Text, waiting.Tag);
        }
    }

    /// <summary>Shows the context menu and runs the chosen item.</summary>
    /// <param name="x">Screen X.</param>
    /// <param name="y">Screen Y.</param>
    private void ShowMenu(int x, int y)
    {
        var items = MenuProvider?.Invoke();
        if (items is null || items.Count == 0)
        {
            return;
        }

        nint menu = CreatePopupMenu();
        if (menu == 0)
        {
            return;
        }

        try
        {
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                uint flags = item.IsSeparator ? MF_SEPARATOR : MF_STRING | (item.IsChecked ? MF_CHECKED : 0) | (item.IsEnabled ? 0 : MF_GRAYED);
                AppendMenu(menu, flags, (nuint)(i + 1), item.IsSeparator ? null : item.Text);
            }

            // The owner must be foreground or the menu will not close when the user clicks elsewhere (KB135788).
            SetForegroundWindow(window.Handle);
            int chosen = TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY, x, y, window.Handle, 0);
            PostMessage(window.Handle, WM_NULL, 0, 0);
            if (chosen > 0 && chosen <= items.Count)
            {
                items[chosen - 1].Invoke?.Invoke();
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    /// <summary>
    /// The icon window of another BetterClipboard process (<see cref="FindHostWindow"/>), for the crash watcher (CLAUDE.md
    /// §2.85): it notes the window while the app runs, because a crashed app's window is gone and can no longer be found,
    /// while Explorer keeps showing its icon until the mouse passes over it.
    /// </summary>
    /// <param name="processId">The process.</param>
    /// <returns>The window, or 0 when that process has none (yet: the icon is made a moment after the start).</returns>
    internal static nint FindHostWindowOf(int processId) => FindHostWindow(processId);

    /// <summary>
    /// Removes the icon a crashed BetterClipboard left in the notification area: Explorer keys an icon by its window and id,
    /// and keeps one whose window is gone until the mouse passes over it, so a watcher that starts the app again would
    /// otherwise show two icons for a while, one of them dead.
    /// </summary>
    /// <param name="hostWindow">The crashed process's icon window as noted while it ran (<see cref="FindHostWindowOf"/>); the window itself is gone.</param>
    /// <returns><see langword="true"/> when Explorer removed an icon; <see langword="false"/> for 0, or when Explorer had none for that window.</returns>
    /// <remarks>
    /// <para>
    /// Called right after the process ended. Explorer removes only the icon with this window and this id
    /// (<see cref="IconId"/>), and Windows hands a destroyed window's handle to a new window only after many others (each
    /// handle carries a reuse count), so the noted handle names no other program's icon by then.
    /// </para>
    /// <para>
    /// The crashed copy's notification goes first, where Explorer still has the icon (see <see cref="ClearNotification"/>:
    /// a deleted icon's notification stays orphaned, and the restarted copy's waits behind it). On the Windows 11 of the
    /// test desktop (2026-12-21) Explorer had already dropped a killed copy's icon, refused both calls, and the orphan
    /// stayed: a crash can still leave one, which the user's click takes away, and a launch by hand opens the reports
    /// (CLAUDE.md §2.86).
    /// </para>
    /// </remarks>
    internal static unsafe bool RemoveLeftover(nint hostWindow)
    {
        if (hostWindow == 0)
        {
            return false;
        }

        // Only the window and the id identify the icon for a removal; no other member is read.
        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = hostWindow,
            uID = IconId,
        };

        // NIF_INFO with every text empty: the notification's removal. Its answer does not matter (no icon, no notification).
        var clear = data;
        clear.uFlags = NIF_INFO;
        Shell_NotifyIcon(NIM_MODIFY, clear);
        return Shell_NotifyIcon(NIM_DELETE, data);
    }

    /// <summary>
    /// Finds the icon window of another BetterClipboard process: a top-level window titled <see cref="HostWindowTitle"/>
    /// that belongs to <paramref name="processId"/>.
    /// </summary>
    /// <param name="processId">The process.</param>
    /// <returns>The window, or 0 when that process has none.</returns>
    private static nint FindHostWindow(int processId)
    {
        // Every BetterClipboard instance has one (an isolated one too): walk them all; a bound keeps a changing window list
        // from looping.
        nint candidate = 0;
        for (int i = 0; i < 64; i++)
        {
            candidate = FindWindowByTitle(0, candidate, 0, HostWindowTitle);
            if (candidate == 0)
            {
                return 0;
            }

            GetWindowThreadProcessId(candidate, out uint owner);
            if (owner == (uint)processId)
            {
                return candidate;
            }
        }

        return 0;
    }

    /// <summary>
    /// Adds the icon (hidden while <see cref="hidden"/>) and opts into version-4 callbacks; when Explorer refuses, finds out
    /// whether the icon is there anyway, and otherwise tries again on a timer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A refusal is not always one.</b> <c>Shell_NotifyIcon</c> waits only so long for Explorer, and a busy Explorer
    /// (a slow sign-in, a starved PC) may add the icon after the call already answered FALSE. Seen 2026-11-13 in a test
    /// desktop: such an icon showed, but without <c>NIM_SETVERSION</c> Explorer sent it the old callbacks
    /// (<c>WM_LBUTTONUP</c>, <c>WM_RBUTTONUP</c>), which this class does not handle, so clicks did nothing and the menu never
    /// opened; and every later call that checks <see cref="added"/> (tooltip, notifications, removal) was skipped. So a
    /// refused add asks with a harmless <c>NIM_MODIFY</c> (the tooltip again) whether the icon exists, and sets it up
    /// when it does.
    /// </para>
    /// <para>
    /// <b>A real refusal</b> (Explorer not running yet, early at sign-in, or hung) is tried again every
    /// <see cref="retryAddInterval"/> for <see cref="FastAddRetries"/> tries, then fifteen times less often, until it works
    /// or Explorer announces itself (<c>TaskbarCreated</c>, which also adds it).
    /// </para>
    /// </remarks>
    private void Add()
    {
        var data = CreateData(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP | (hidden ? NIF_STATE : 0));
        if (hidden)
        {
            data.dwState = NIS_HIDDEN;
            data.dwStateMask = NIS_HIDDEN;
        }

        added = notify(NIM_ADD, data);
        if (!added && notify(NIM_MODIFY, CreateData(NIF_TIP | NIF_SHOWTIP)))
        {
            added = true;
            AppLog.Info("Shell_NotifyIcon(NIM_ADD) reported a failure, but the icon is there (Explorer answered late); it is set up now.");
        }

        if (!added)
        {
            ScheduleAddRetry();
            return;
        }

        StopAddRetry();
        data.uTimeoutOrVersion = NOTIFYICON_VERSION_4;
        notify(NIM_SETVERSION, data);

        // A notification asked for while Explorer was not there yet (early at sign-in) goes out now.
        ShowPending();
    }

    /// <summary>Starts or slows the timer that tries a refused add again; logs the first refusal of an outage only.</summary>
    private void ScheduleAddRetry()
    {
        if (addRetries == 0)
        {
            AppLog.Warn("Shell_NotifyIcon(NIM_ADD) failed (Explorer not running or not answering); trying again every few seconds, and when Explorer restarts.");
        }

        addRetries++;
        var interval = addRetries <= FastAddRetries ? retryAddInterval : retryAddInterval * 15;

        // The same id replaces the running timer: one timer at a time, whatever called Add.
        SetTimer(window.Handle, RetryAddTimerId, (uint)Math.Clamp(interval.TotalMilliseconds, 10, int.MaxValue), 0);
    }

    /// <summary>Stops the retry timer once the icon is in place, and says how long it took.</summary>
    private void StopAddRetry()
    {
        if (addRetries == 0)
        {
            return;
        }

        KillTimer(window.Handle, RetryAddTimerId);
        AppLog.Info($"The tray icon is in the notification area now, after {addRetries} more tr{(addRetries == 1 ? "y" : "ies")}.");
        addRetries = 0;
    }

    /// <summary>Builds the notify-icon structure.</summary>
    /// <param name="flags">Valid-member flags.</param>
    /// <returns>The structure.</returns>
    private unsafe NOTIFYICONDATAW CreateData(uint flags)
    {
        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = window.Handle,
            uID = IconId,
            uFlags = flags,
            uCallbackMessage = CallbackMessage,
            hIcon = icon,
        };
        var text = tooltip.Length > 127 ? tooltip[..127] : tooltip;
        for (int i = 0; i < text.Length; i++)
        {
            data.szTip[i] = text[i];
        }

        data.szTip[text.Length] = '\0';
        return data;
    }

    /// <summary>Copies a notification's title and text into the structure's fixed buffers, NUL-terminated and truncated.</summary>
    /// <param name="data">The structure to fill.</param>
    /// <param name="title">The title (at most 63 characters are kept).</param>
    /// <param name="text">The text (at most 255 characters are kept).</param>
    private static unsafe void SetInfoTexts(ref NOTIFYICONDATAW data, string title, string text)
    {
        var shortTitle = title.Length > 63 ? title[..63] : title;
        for (int i = 0; i < shortTitle.Length; i++)
        {
            data.szInfoTitle[i] = shortTitle[i];
        }

        data.szInfoTitle[shortTitle.Length] = '\0';
        var shortText = text.Length > 255 ? text[..255] : text;
        for (int i = 0; i < shortText.Length; i++)
        {
            data.szInfo[i] = shortText[i];
        }

        data.szInfo[shortText.Length] = '\0';
    }

    /// <summary>Loads the small icon at the system DPI.</summary>
    /// <returns>The icon handle, or 0 when the file is missing/invalid.</returns>
    private nint LoadIcon()
    {
        uint dpi = GetDpiForSystem();
        int width = GetSystemMetricsForDpi(SM_CXSMICON, dpi);
        int height = GetSystemMetricsForDpi(SM_CYSMICON, dpi);
        nint handle = LoadImage(0, iconPath, IMAGE_ICON, width, height, LR_LOADFROMFILE);
        if (handle == 0)
        {
            AppLog.Warn($"Tray icon '{iconPath}' could not be loaded (error {Marshal.GetLastPInvokeError()}).");
        }

        return handle;
    }
}
