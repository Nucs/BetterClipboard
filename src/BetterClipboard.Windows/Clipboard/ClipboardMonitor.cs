using System.ComponentModel;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Cli;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;
using BetterClipboard.Windows.Imaging;
using BetterClipboard.Windows.Interop;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Clipboard;

/// <summary>
/// Capture accounting since <see cref="ClipboardMonitor.Start()"/> — the evidence behind "did we miss a copy?".
/// </summary>
/// <remarks>
/// Once no notification is pending, every notification is accounted exactly once:
/// <c>Notifications == Read + SelfWrites + LockedOut − Recovered + Superseded</c>.
/// </remarks>
/// <param name="Notifications">Change notifications received (one per producer clipboard session).</param>
/// <param name="Read">Clipboard states read (captured, or skipped as private/empty), watchdog recoveries included.</param>
/// <param name="Captured">States raised as <see cref="ClipboardMonitor.Captured"/>.</param>
/// <param name="Superseded">
/// Changes replaced by a newer change before they could be read — the only way a copy can be lost. A
/// producer that updates one copy in stages (formats added in a second session) also lands here without
/// losing anything, so this is an upper bound on losses, not a count of them.
/// </param>
/// <param name="SelfWrites">
/// Notifications caused by our own <see cref="ClipboardMonitor.WriteAsync"/> and <see cref="ClipboardMonitor.OfferAsync"/>, or
/// by another program changing what they wrote without emptying the clipboard (ignored on purpose: the content is still ours).
/// </param>
/// <param name="LockedOut">
/// Changes given up because another application kept the clipboard open for <see cref="ClipboardMonitor.MaxLockWait"/>
/// (10 s; half a second until 2026-11-14).
/// </param>
/// <param name="Recovered">Changes found by the watchdog without any notification (the listener had silently stopped); each one re-registers the listener.</param>
public readonly record struct ClipboardMonitorStatistics(
    long Notifications, long Read, long Captured, long Superseded, long SelfWrites, long LockedOut, long Recovered);

/// <summary>
/// Watches the system clipboard (<c>AddClipboardFormatListener</c>) and turns every change into a
/// <see cref="ClipCapture"/>; also writes history items back to the clipboard for pasting.
/// </summary>
/// <remarks>
/// <para>
/// <b>Mechanism — the same one Win+V uses.</b> Windows' clipboard-history service (cbdhsvc), WinRT's
/// <c>Clipboard.ContentChanged</c> and Chromium's web <c>clipboardchange</c> event all sit on this
/// listener: an event per change, no polling. There is no user-mode API that hands out a snapshot of
/// <i>every</i> clipboard state — every consumer reads the clipboard <i>after</i> being told it changed.
/// The legacy viewer chain (<c>SetClipboardViewer</c>/<c>WM_DRAWCLIPBOARD</c>) is often believed to be
/// synchronous with the producer; measured on Windows 11 build 26200 it is not (the producer's
/// <c>CloseClipboard</c> returned in 0.01 ms while the viewer slept 150 ms), and in a 40-copy zero-delay
/// burst both mechanisms received 40 notifications yet read only 2 distinct states. The chain is also
/// fragile (a crashed member cuts off everyone after it), so it is not used. Details: CLAUDE.md.
/// </para>
/// <para>
/// <b>Minimizing the miss window.</b> What can be done is shrinking the time between a change and the read:
/// the change is read <b>immediately</b> in the notification handler (no debounce — the earlier 60 ms
/// debounce silently merged any two copies made within 60 ms), on a thread running at
/// <see cref="ThreadPriority.Highest"/> so it wakes promptly under load, and every notification is
/// accounted for in <see cref="Statistics"/> so a miss is visible instead of silent. Producers that update
/// one copy in stages are harmless: each stage carries the same text, hashes to the same entry, and the
/// history's "latest copy wins" merge keeps the final, complete set of formats.
/// </para>
/// <para>
/// <b>Retry.</b> If another consumer holds the clipboard open when we try to read, capture is retried on a
/// 10 ms timer 50 times (~0.5 s), then every 100 ms until <see cref="MaxLockWait"/> (10 s) has passed since the
/// first failed attempt. Timers, not sleeps, keep the message loop responsive, and a newer notification cancels the
/// retry and reads the newest state at once. The slow phase exists because Windows' own clipboard history service
/// (<c>cbdhsvc</c>, an OLE <c>CLIPBRDWNDCLASS</c> window in <c>svchost</c>) sometimes holds the clipboard longer than
/// half a second: until 2026-11-14 the retry gave up there, and the owner's PC lost 7 copies in 16 days ("Clipboard
/// stayed locked … not captured"). Nothing is lost by waiting longer: while a change is pending the clipboard still
/// holds exactly it, and a newer copy ends the wait anyway.
/// </para>
/// <para>
/// <b>Watchdog.</b> Every 2 s the monitor compares <c>GetClipboardSequenceNumber</c> (no clipboard access,
/// essentially free) with the last state it handled. A change that stays unhandled for a whole period with
/// no notification means the listener stopped delivering; the watchdog captures it, re-registers the
/// listener and logs a warning. <c>WM_TIMER</c> is only generated when no posted message is waiting, so a
/// queued notification always wins the race.
/// </para>
/// <para>
/// <b>Echo suppression.</b> After <see cref="WriteAsync"/> the clipboard sequence number is remembered; the
/// update notification caused by our own write carries that number and is ignored, so pasting from
/// history does not re-capture the item with BetterClipboard as its source app. A later change that leaves
/// this monitor's window the clipboard's owner is ignored too: only our own write makes it the owner, so such
/// a change did not empty the clipboard and the content is still ours. File Explorer's rename box changes the
/// clipboard that way at every paste into it.
/// </para>
/// <para>
/// <b>Threading.</b> Runs on its own STA message-window thread. <see cref="Captured"/> is raised on that
/// thread — subscribers must only enqueue (see <c>ClipHistoryService.TryEnqueueCapture</c>) and return,
/// because a slow handler widens the miss window for the next copy.
/// </para>
/// </remarks>
public sealed partial class ClipboardMonitor : IDisposable, IClipboardWriter
{
    private const nuint RetryTimerId = 1;
    private const nuint WatchdogTimerId = 2;

    /// <summary>The fast retries' pace: a consumer that reads quickly is waited for in 10 ms steps.</summary>
    private const uint RetryMilliseconds = 10;

    /// <summary>How many fast retries come first (~0.5 s); every later one waits <see cref="SlowRetryMilliseconds"/>.</summary>
    private const int FastOpenAttempts = 50;

    /// <summary>
    /// The slow retries' pace, once the clipboard has been held for half a second: a consumer that slow is busy for a
    /// while (a large or delay-rendered copy), and asking 10 times a second costs nothing.
    /// </summary>
    private const uint SlowRetryMilliseconds = 100;

    private const uint DefaultWatchdogMilliseconds = 2000;

    private readonly Func<CaptureOptions> optionsProvider;
    private readonly SourceAppResolver resolver;
    private readonly TimeProvider time;
    private MessageWindowThread? window;
    private uint lastHandledSequence;
    private uint selfWriteSequence;
    private int openAttempts;

    /// <summary><see cref="TimeProvider.GetTimestamp"/> of the first failed open for the change being read.</summary>
    private long lockWaitStarted;

    /// <summary>The window that held the clipboard at the latest failed open (for the log; 0 = unknown).</summary>
    private nint lastHolder;

    /// <summary>Reads that succeeded only after the fast retries (the clipboard was held for over ~0.5 s).</summary>
    private long lateReadCount;

    /// <summary>Notifications received whose state has not been settled yet (read, skipped or given up).</summary>
    private int pendingNotifications;

    /// <summary>An unhandled sequence number the watchdog saw on its previous tick (0 = none).</summary>
    private uint watchdogSuspect;

    // Statistics: written on the monitor thread only, read from any thread through Interlocked.
    private long notificationCount;
    private long readCount;
    private long capturedCount;
    private long supersededCount;
    private long selfWriteCount;
    private long lockedOutCount;
    private long recoveredCount;

    /// <summary>
    /// Producer attribution snapshotted when the update notification arrived. Resolving later (after a
    /// retry) is wrong for short-lived producers: a script that copies and exits takes its owner window
    /// with it, and the foreground fallback would then name whatever is in front by then (often us).
    /// </summary>
    private SourceAppInfo? pendingSource;

    /// <summary>Never carry an ignored or trusted source over to a replacement copy during a retry.</summary>
    private uint pendingSequence;

    /// <summary>OLE first advertises delayed formats, then normally publishes a second notification for the flush.</summary>
    private (nint Owner, uint? Sequence) olePublication;

    /// <summary>Allow a producer that flushes after pumping messages to finish without competing for the clipboard.</summary>
    private static readonly TimeSpan OleRenderGrace = TimeSpan.FromMilliseconds(300);

    /// <summary>Last producer, cached for a burst only while its original process still exists (PID reuse).</summary>
    private (uint Pid, nint Handle, SourceAppInfo? Source, bool NeedsLabel) producer;

    /// <summary>The clipboard state already present when capture resumed, even if its notification was delayed.</summary>
    private long excludedSequence = -1;

    /// <summary>Exclude the state copied during Pause before publishing the new capture rules.</summary>
    public void SkipCurrentOnResume() => Volatile.Write(ref excludedSequence, GetClipboardSequenceNumber());

    /// <summary>
    /// Creates a monitor. Nothing happens until <see cref="Start()"/>.
    /// </summary>
    /// <param name="optionsProvider">Returns the current capture options; called on the monitor thread per capture.</param>
    /// <param name="resolver">Resolves the producing application.</param>
    /// <param name="time">Clock for capture timestamps; defaults to the system clock.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public ClipboardMonitor(Func<CaptureOptions> optionsProvider, SourceAppResolver resolver, TimeProvider? time = null)
    {
        this.optionsProvider = optionsProvider ?? throw new ArgumentNullException(nameof(optionsProvider));
        this.resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>Raised on the monitor thread for every recordable clipboard change.</summary>
    public event EventHandler<ClipCapture>? Captured;

    /// <summary>A consistent-enough snapshot of the capture accounting (each counter is read atomically).</summary>
    public ClipboardMonitorStatistics Statistics => new(
        Interlocked.Read(ref notificationCount),
        Interlocked.Read(ref readCount),
        Interlocked.Read(ref capturedCount),
        Interlocked.Read(ref supersededCount),
        Interlocked.Read(ref selfWriteCount),
        Interlocked.Read(ref lockedOutCount),
        Interlocked.Read(ref recoveredCount));

    /// <summary>
    /// Tests only: a desktop in a private window station for the monitor thread, so tests exercise the real
    /// Win32 clipboard without touching the user's clipboard or Win+V history. Forces an MTA thread (see
    /// <see cref="MessageWindowThread"/>); production leaves it 0.
    /// </summary>
    internal nint IsolatedDesktop { get; init; }

    /// <summary>Tests only: watchdog period (production: 2 s).</summary>
    internal uint WatchdogMilliseconds { get; init; } = DefaultWatchdogMilliseconds;

    /// <summary>
    /// How long a change is waited for while another application keeps the clipboard open, counted from the first failed
    /// attempt, before it is given up (<see cref="ClipboardMonitorStatistics.LockedOut"/>). Tests shorten it.
    /// </summary>
    internal TimeSpan MaxLockWait { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Tests only: reads that succeeded only after the fast retries, i.e. the clipboard was held for over ~0.5 s. Each
    /// one was a lost copy before the slow retries existed.
    /// </summary>
    internal long LateReads => Interlocked.Read(ref lateReadCount);

    /// <summary>
    /// The clipboard sequence number of the last state this monitor handled (read, skipped, or its own write): what a
    /// silent restart hands to the next process (CLAUDE.md §2.46), so it can tell whether the clipboard changed in between.
    /// </summary>
    /// <remarks>Written on the monitor thread, read from any thread; a 32-bit read never tears.</remarks>
    public uint LastHandledSequence => Volatile.Read(ref lastHandledSequence);

    /// <summary>
    /// Creates the listener window and subscribes to clipboard updates. The content present at start is
    /// <b>not</b> captured (it was copied before we were watching; the Windows-history import covers it).
    /// </summary>
    /// <exception cref="Win32Exception">The listener window or subscription could not be created.</exception>
    /// <exception cref="InvalidOperationException">Already started.</exception>
    public void Start() => Start(previousSequence: null);

    /// <summary>
    /// Creates the listener window and subscribes to clipboard updates, taking over from a process that was watching until
    /// a moment ago (the silent restart, CLAUDE.md §2.46): when the clipboard changed since <paramref name="previousSequence"/>,
    /// that newest state is read at once, as if a notification had come. A copy made while neither process listened is
    /// then still recorded; the states before it are gone, as they are for every reader of a fast series of copies (§1.9).
    /// </summary>
    /// <param name="previousSequence">
    /// The old process's <see cref="LastHandledSequence"/>, or <see langword="null"/> for a plain start (the content present
    /// at start is then not captured, as <see cref="Start()"/> says).
    /// </param>
    /// <exception cref="Win32Exception">The listener window or subscription could not be created.</exception>
    /// <exception cref="InvalidOperationException">Already started.</exception>
    public void Start(uint? previousSequence)
    {
        if (window is not null)
        {
            throw new InvalidOperationException("The clipboard monitor is already running.");
        }

        var host = IsolatedDesktop == 0
            ? new MessageWindowThread("Clipboard", messageOnly: true, sta: true, priority: ThreadPriority.Highest)
            : new MessageWindowThread("Clipboard", messageOnly: true, sta: false, priority: ThreadPriority.Highest, desktop: IsolatedDesktop);
        window = host;
        host.MessageHandler = OnMessage;
        host.InvokeAsync(() =>
        {
            if (!AddClipboardFormatListener(host.Handle))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "AddClipboardFormatListener failed.");
            }

            uint current = GetClipboardSequenceNumber();
            lastHandledSequence = current;
            SetTimer(host.Handle, WatchdogTimerId, WatchdogMilliseconds, 0);

            // Taking over from a process that stopped listening a moment ago: a change in between gets the same path as a
            // live notification (posted, so it is read once this call has returned and the thread pumps again).
            if (previousSequence is { } previous && previous != current)
            {
                lastHandledSequence = previous;
                PostMessage(host.Handle, WM_CLIPBOARDUPDATE, 0, 0);
            }
        }).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Replaces the clipboard content with <paramref name="formats"/> (used to paste a history item).
    /// </summary>
    /// <remarks>
    /// Runs on the monitor thread and may block it for up to ~0.3 s while another app holds the clipboard.
    /// Formats are placed in list order (consumers treat earlier formats as more descriptive). A picture that was kept as its
    /// PNG alone gets its bitmap back first (<see cref="ImageCodec.WithBitmapAsync"/>), off this thread.
    /// </remarks>
    /// <param name="formats">Formats to place; privacy markers and GDI handle formats are skipped.</param>
    /// <returns>A task completing once the clipboard is closed again.</returns>
    /// <exception cref="InvalidOperationException">The monitor is not running.</exception>
    /// <exception cref="IOException">The clipboard stayed locked by another application.</exception>
    /// <exception cref="Win32Exception">Emptying the clipboard failed.</exception>
    /// <exception cref="OutOfMemoryException">A global memory block could not be allocated.</exception>
    public Task WriteAsync(IReadOnlyList<ClipFormatData> formats) => ReplaceAsync(formats, keptOutOfHistories: false);

    /// <summary>
    /// Replaces the clipboard content like <see cref="WriteAsync"/>, with something that is no copy the user would look for later:
    /// several cards in one, a text behind the line break of its paste (<see cref="Core.Content.PayloadStay.OutOfHistories"/>).
    /// Every program can paste it; Windows' history, other clipboard managers and this one at its next start are asked to leave it
    /// alone, by Windows' own marker.
    /// </summary>
    /// <param name="formats">Formats to place; privacy markers among them are skipped, for they belong to another copy.</param>
    /// <returns>A task completing once the clipboard is closed again.</returns>
    /// <exception cref="InvalidOperationException">The monitor is not running.</exception>
    /// <exception cref="IOException">The clipboard stayed locked by another application.</exception>
    /// <exception cref="Win32Exception">Emptying the clipboard failed.</exception>
    /// <exception cref="OutOfMemoryException">A global memory block could not be allocated.</exception>
    public Task WriteOutOfHistoriesAsync(IReadOnlyList<ClipFormatData> formats) => ReplaceAsync(formats, keptOutOfHistories: true);

    /// <summary>Completes the formats off the monitor's thread and places them on it, for both ways to write.</summary>
    /// <param name="formats">Formats to place.</param>
    /// <param name="keptOutOfHistories">Whether clipboard histories are asked to leave the copy alone.</param>
    /// <returns>A task completing once the clipboard is closed again.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="formats"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The monitor is not running.</exception>
    /// <exception cref="IOException">The clipboard stayed locked by another application.</exception>
    /// <exception cref="Win32Exception">Emptying the clipboard failed.</exception>
    /// <exception cref="OutOfMemoryException">A global memory block could not be allocated.</exception>
    private async Task ReplaceAsync(IReadOnlyList<ClipFormatData> formats, bool keptOutOfHistories)
    {
        ArgumentNullException.ThrowIfNull(formats);
        var host = window ?? throw new InvalidOperationException("The clipboard monitor is not running.");
        var complete = await ImageCodec.WithBitmapAsync(formats).ConfigureAwait(false);
        await host.InvokeAsync(() => WriteCore(host.Handle, complete, keptOutOfHistories)).ConfigureAwait(false);
    }

    /// <summary>Unsubscribes and destroys the listener window.</summary>
    public void Dispose()
    {
        var host = Interlocked.Exchange(ref window, null);
        if (host is null)
        {
            return;
        }

        host.Post(() =>
        {
            KillTimer(host.Handle, WatchdogTimerId);
            KillTimer(host.Handle, RetryTimerId);
            RemoveClipboardFormatListener(host.Handle);
            ReleaseProducer();
        });
        host.Dispose();
    }

    /// <summary>
    /// Tests only: silently unsubscribes the listener (as if Windows had stopped delivering), so the
    /// watchdog's recovery can be verified.
    /// </summary>
    /// <returns>A task completing once unsubscribed.</returns>
    /// <exception cref="InvalidOperationException">The monitor is not running.</exception>
    internal Task SimulateListenerLossAsync()
    {
        var host = window ?? throw new InvalidOperationException("The clipboard monitor is not running.");
        return host.InvokeAsync(() => RemoveClipboardFormatListener(host.Handle));
    }

    /// <summary>Monitor-thread message handler.</summary>
    /// <param name="msg">Message.</param>
    /// <param name="wParam">Parameter.</param>
    /// <param name="lParam">Parameter.</param>
    /// <returns>0 when handled, otherwise <see langword="null"/>.</returns>
    private nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        // Before the look at the window: Dispose lets go of it first, and a promise is kept while the window is destroyed.
        if (OnOfferMessage(msg, wParam) is { } answered)
        {
            return answered;
        }

        var host = window;
        if (host is null)
        {
            return null;
        }

        if (msg == WM_CLIPBOARDUPDATE)
        {
            Interlocked.Increment(ref notificationCount);
            pendingNotifications++;

            // A newer change makes a pending retry moot: read the newest state right now.
            KillTimer(host.Handle, RetryTimerId);
            CaptureNow(host.Handle, announced: true);
            return 0;
        }

        if (msg == WM_TIMER && (nuint)wParam == RetryTimerId)
        {
            KillTimer(host.Handle, RetryTimerId);
            CaptureNow(host.Handle);
            return 0;
        }

        if (msg == WM_TIMER && (nuint)wParam == WatchdogTimerId)
        {
            CheckWatchdog(host.Handle);
            return 0;
        }

        return null;
    }

    /// <summary>Reads the clipboard if it changed since the last capture and raises <see cref="Captured"/>.</summary>
    /// <param name="hwnd">Listener window (clipboard opener).</param>
    /// <param name="announced">A real notification, as opposed to a timer looking at the same publication.</param>
    private void CaptureNow(nint hwnd, bool announced = false)
    {
        // Cheap pre-check without opening the clipboard.
        uint sequence = GetClipboardSequenceNumber();
        if (sequence == lastHandledSequence)
        {
            // Every pending notification announced a state an earlier read had already overtaken (that
            // read saw the newer content): nothing new to read, but those intermediate states are gone.
            Interlocked.Add(ref supersededCount, pendingNotifications);
            pendingNotifications = 0;
            pendingSource = null;
            return;
        }

        // Our own write, or a change to it that left this window the clipboard's owner. Only our own write makes this window
        // the owner (EmptyClipboard gives the clipboard to the window that opened it), so a change that keeps it the owner
        // did not empty the clipboard: another program touched or added to what BetterClipboard put there, and the content
        // is still ours. File Explorer's rename box does that at every paste into it (one more sequence number, the same
        // owner and formats; measured 2026-11-20, CLAUDE.md §2.59): read as a copy, the item just pasted came back as a
        // copy "by BetterClipboard", counted twice. GetClipboardOwner needs no clipboard access.
        nint owner = GetClipboardOwner();
        if (sequence == selfWriteSequence || owner == hwnd)
        {
            lastHandledSequence = sequence;
            pendingSource = null;
            Settle(ref selfWriteCount);
            return;
        }

        var options = optionsProvider();
        if (options.Rules.IsPaused || sequence == Volatile.Read(ref excludedSequence))
        {
            Skip(sequence);
            return;
        }

        // Attribute before opening, retaining the identity if a short-lived producer exits during a retry.
        if (pendingSequence != sequence)
        {
            pendingSequence = sequence;
            pendingSource = null;
            openAttempts = 0;
        }

        var source = pendingSource ??= ResolveSource(owner);
        if (options.Rules.IsIgnored(source))
        {
            Skip(sequence);
            return;
        }

        // OLE publishes delayed formats before flushing them. A reader holding the clipboard while asking
        // the producer to render can deadlock its flush. Wait for that STA to pump, without holding anything.
        bool waitingForOwner = WaitForOlePublication(owner, sequence, announced);
        if (waitingForOwner || !TryOpenForRead(hwnd, openAttempts == 0))
        {
            // The first failure starts the clock. The holder is noted at every failure for the log; asking needs no
            // clipboard access.
            if (openAttempts++ == 0)
            {
                lockWaitStarted = time.GetTimestamp();
            }

            lastHolder = waitingForOwner ? owner : GetOpenClipboardWindow();
            var waited = time.GetElapsedTime(lockWaitStarted);
            if (waited < MaxLockWait)
            {
                // Fast at first (most holders read for milliseconds), then slower: Windows' own clipboard history service
                // sometimes holds the clipboard for seconds, and giving up after half a second lost those copies.
                SetTimer(hwnd, RetryTimerId, openAttempts < FastOpenAttempts ? RetryMilliseconds : SlowRetryMilliseconds, 0);
            }
            else
            {
                lastHandledSequence = sequence;
                openAttempts = 0;
                pendingSource = null;
                Settle(ref lockedOutCount);
                AppLog.Warn($"Clipboard stayed locked for {(long)waited.TotalMilliseconds} ms ({DescribeHolder(lastHolder)}); change #{sequence} not captured.");
            }

            return;
        }

        // Read before the counters reset below: whether this read needed the slow retries, and how long it waited.
        bool late = openAttempts >= FastOpenAttempts;
        long lateMilliseconds = late ? (long)time.GetElapsedTime(lockWaitStarted).TotalMilliseconds : 0;

        ClipboardReadResult result;
        try
        {
            // Authoritative number: nobody can change the clipboard while we hold it open (delayed renders
            // do not bump it), so this is exactly the state being read even if another change slipped in
            // after the pre-check.
            if (sequence != GetClipboardSequenceNumber())
            {
                // The next copy needs its own privacy and OLE checks. Its notification normally wins this timer.
                SetTimer(hwnd, RetryTimerId, RetryMilliseconds, 0);
                return;
            }

            result = ClipboardReader.Read(options);
        }
        finally
        {
            CloseClipboard();
        }

        lastHandledSequence = sequence;
        openAttempts = 0;
        pendingSource = null;
        Settle(ref readCount);
        if (late)
        {
            // Each of these was a lost copy before the slow retries: the log keeps how long the holder took (content-free).
            Interlocked.Increment(ref lateReadCount);
            AppLog.Info($"Clipboard change #{sequence} read after {lateMilliseconds} ms: {DescribeHolder(lastHolder)} kept the clipboard open until then.");
        }

        if (result.ExcludedByProducer)
        {
            AppLog.Info($"Skipped a copy marked private by '{source?.ProcessName ?? "unknown"}'.");
            return;
        }

        if (result.Formats.Count == 0)
        {
            return;
        }

        if (source is not null && ReferenceEquals(source, producer.Source) && producer.NeedsLabel)
        {
            source = resolver.WithDisplayName(source);
            producer.Source = source;
            producer.NeedsLabel = false;
        }

        Interlocked.Increment(ref capturedCount);
        Captured?.Invoke(this, new ClipCapture
        {
            Formats = result.Formats,
            CapturedAtUtc = time.GetUtcNow(),
            Source = source,
            Origin = ClipOrigin.Captured,
        });
    }

    /// <summary>
    /// Closes the books on the notifications received so far: the newest is accounted under
    /// <paramref name="outcome"/>, every older one was overwritten before it could be read.
    /// </summary>
    /// <param name="outcome">Counter for what happened to the state just handled.</param>
    private void Settle(ref long outcome)
    {
        olePublication = default;
        Interlocked.Increment(ref outcome);
        if (pendingNotifications > 1)
        {
            Interlocked.Add(ref supersededCount, pendingNotifications - 1);
        }

        pendingNotifications = 0;
    }

    /// <summary>Watchdog tick: recovers a change the listener never announced (monitor thread).</summary>
    /// <param name="hwnd">Listener window.</param>
    private void CheckWatchdog(nint hwnd)
    {
        // A retry is in flight, so the listener demonstrably works; the retry settles that change.
        if (pendingNotifications > 0)
        {
            watchdogSuspect = 0;
            return;
        }

        uint sequence = GetClipboardSequenceNumber();
        if (sequence == lastHandledSequence || sequence == selfWriteSequence)
        {
            watchdogSuspect = 0;
            return;
        }

        if (sequence != watchdogSuspect)
        {
            // First sighting: a producer may still hold the clipboard open (EmptyClipboard bumps the
            // number before CloseClipboard notifies), so give the listener one full period.
            watchdogSuspect = sequence;
            return;
        }

        watchdogSuspect = 0;
        Interlocked.Increment(ref recoveredCount);
        AppLog.Warn($"Clipboard change #{sequence} arrived without a notification; recovering it and re-registering the listener.");
        RemoveClipboardFormatListener(hwnd);
        if (!AddClipboardFormatListener(hwnd))
        {
            AppLog.Warn($"Re-registering the clipboard listener failed (error {Marshal.GetLastPInvokeError()}).");
        }

        openAttempts = 0;
        CaptureNow(hwnd);
    }

    /// <summary>
    /// Who made the current clipboard content: the process of the clipboard's owner window, or — for a copy without an
    /// owner window — the foreground window's, unless that is BetterClipboard's own (see
    /// <see cref="SourceAppResolver.ResolveForegroundGuess"/>).
    /// </summary>
    /// <param name="owner">Clipboard owner, or zero for an ownerless copy.</param>
    /// <returns>The source app, or <see langword="null"/> when it cannot be told (recorded as "Unknown app").</returns>
    private SourceAppInfo? ResolveSource(nint owner)
    {
        GetWindowThreadProcessId(owner != 0 ? owner : GetForegroundWindow(), out uint pid);
        if (pid == 0 || (owner == 0 && pid == (uint)Environment.ProcessId))
        {
            return null;
        }

        if (producer.Pid == pid && producer.Handle != 0 && WaitForSingleObject(producer.Handle, 0) == WAIT_TIMEOUT)
        {
            return producer.Source;
        }

        ReleaseProducer();
        // Pin this process before resolving its name. Reusing a PID must never reuse an ignore decision.
        producer = (pid, OpenProcess(SYNCHRONIZE, false, pid), null, true);
        producer.Source = SourceAppResolver.IdentifyProcess(pid);
        return producer.Source;
    }

    /// <summary>Release the one lifetime handle on producer change or monitor shutdown.</summary>
    private void ReleaseProducer()
    {
        if (producer.Handle != 0)
        {
            CloseHandle(producer.Handle);
        }

        producer = default;
    }

    /// <summary>Consume a private sequence without requesting any of the producer's formats.</summary>
    /// <param name="sequence">State excluded from both live history and watchdog catch-up.</param>
    private void Skip(uint sequence)
    {
        lastHandledSequence = sequence;
        pendingSource = null;
        openAttempts = 0;
        Settle(ref readCount);
    }

    /// <summary>Only OLE's delayed producer window needs a chance to finish its flush.</summary>
    /// <param name="owner">Window returned by GetClipboardOwner.</param>
    /// <returns>Whether to use the OLE handoff instead of an immediate read.</returns>
    private static unsafe bool IsOleOwner(nint owner)
    {
        if (owner == 0)
        {
            return false;
        }

        char* name = stackalloc char[32];
        return new ReadOnlySpan<char>(name, GetClassName(owner, name, 32)).Equals("CLIPBRDWNDCLASS", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A flush leaves the same OLE window, formats and owner in place. Its two sequence changes can
    /// happen before, around or after the first update is handled. The second update can be 0, 1 or 2 ahead.
    /// A different copy must start its own wait. A producer that never flushes gets a normal delayed read
    /// after a short grace period, once it is pumping. Non-OLE copies never use this timer.
    /// </summary>
    /// <param name="owner">Current clipboard owner.</param>
    /// <param name="sequence">Sequence being considered.</param>
    /// <param name="announced">Only a new notification can complete the pair.</param>
    /// <returns>Whether to yield to the producer without opening the clipboard.</returns>
    private bool WaitForOlePublication(nint owner, uint sequence, bool announced)
    {
        if (!IsOleOwner(owner))
        {
            olePublication = default;
            return false;
        }

        if (openAttempts == 0 || (announced && olePublication.Owner != 0))
        {
            olePublication = ObserveOlePublication(olePublication, owner, sequence, announced);
            return olePublication.Owner != 0;
        }

        // Once the flush was seen, any remaining retry is ordinary clipboard lock contention.
        return olePublication.Owner != 0 && (time.GetElapsedTime(lockWaitStarted) < OleRenderGrace || !OwnerPumping(owner));
    }

    /// <summary>Track the notification pair for one OleSetClipboard and OleFlushClipboard.</summary>
    /// <param name="pending">Owner and first announced sequence, if any.</param>
    /// <param name="owner">Current OLE owner.</param>
    /// <param name="sequence">Sequence observed by this notification or retry.</param>
    /// <param name="announced">Whether Windows sent a clipboard update.</param>
    /// <returns>The publication to wait for, or the default value when a flush was confirmed.</returns>
    internal static (nint Owner, uint? Sequence) ObserveOlePublication(
        (nint Owner, uint? Sequence) pending, nint owner, uint sequence, bool announced)
    {
        if (pending.Owner == owner && pending.Sequence is uint first && unchecked(sequence - first) <= 2)
        {
            // The first update can already see N+1. A timer can see it too, but only a second
            // real update confirms the flush. Keep the original announcement across retries.
            return announced ? default : pending;
        }

        // A timer that first sees a different publication must give it time to flush,
        // but cannot serve as its first notification.
        return (owner, announced ? sequence : null);
    }

    /// <summary>A pending flush must never wait behind our own GetClipboardData.</summary>
    /// <param name="owner">The OLE clipboard owner.</param>
    /// <returns>Whether the owner can service a render request now.</returns>
    private static bool OwnerPumping(nint owner) =>
        SendMessageTimeout(owner, WM_NULL, 0, (nint)0, SMTO_ABORTIFHUNG | 1 /* SMTO_BLOCK */, 2, out _) != 0;

    /// <summary>
    /// A short competing read can outlast a few spins. Let the holder run before falling back to the
    /// 10 ms timer, which can miss a whole burst. Only the first open of each publication has this budget.
    /// Never open on this path while a delayed OLE publication is still waiting for its flush.
    /// </summary>
    /// <param name="hwnd">Listener window.</param>
    /// <param name="first">Only the initial attempt gets a short retry budget.</param>
    /// <returns>True if the caller now owns the open clipboard and must close it.</returns>
    private static bool TryOpenForRead(nint hwnd, bool first)
    {
        if (OpenClipboard(hwnd))
        {
            return true;
        }

        if (first)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            while (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds < 1.25)
            {
                // The owner may need our processor to finish its read. Yield without a full timer tick.
                Thread.Yield();
                Thread.SpinWait(64);
                if (OpenClipboard(hwnd))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Names the window that kept the clipboard open, for the log: its handle, window class and process, never content.
    /// Windows' clipboard history service is named as such: its OLE window (<c>CLIPBRDWNDCLASS</c>) lives in a
    /// <c>svchost</c> and says nothing to someone reading the log.
    /// </summary>
    /// <param name="holder">The window <c>GetOpenClipboardWindow</c> reported, or 0.</param>
    /// <returns>For example "window 0x40D96 (CLIPBRDWNDCLASS of svchost: Windows' clipboard history service)".</returns>
    private unsafe string DescribeHolder(nint holder)
    {
        if (holder == 0)
        {
            return "a window that could not be told";
        }

        // A window that closed meanwhile has no class and no process any more; the handle alone still tells repeats apart.
        char* buffer = stackalloc char[128];
        int length = GetClassName(holder, buffer, 128);
        string windowClass = length > 0 ? new string(buffer, 0, length) : "a closed window";
        string? process = resolver.Resolve(holder)?.ProcessName;
        string service = string.Equals(windowClass, "CLIPBRDWNDCLASS", StringComparison.Ordinal)
                         && string.Equals(process, "svchost", StringComparison.OrdinalIgnoreCase)
            ? ": Windows' clipboard history service"
            : string.Empty;
        return $"window 0x{holder:X} ({windowClass}{(process is null ? string.Empty : " of " + process)}{service})";
    }

    /// <summary>Places formats on the clipboard (monitor thread).</summary>
    /// <param name="hwnd">Owner window for <c>EmptyClipboard</c>.</param>
    /// <param name="formats">Formats in placement order.</param>
    /// <param name="keptOutOfHistories">Whether clipboard histories are asked to leave the copy alone.</param>
    /// <exception cref="IOException">The clipboard stayed locked by another application.</exception>
    /// <exception cref="Win32Exception">Emptying the clipboard failed.</exception>
    /// <exception cref="OutOfMemoryException">A global memory block could not be allocated.</exception>
    private void WriteCore(nint hwnd, IReadOnlyList<ClipFormatData> formats, bool keptOutOfHistories)
    {
        OpenForWriting(hwnd);
        try
        {
            if (!EmptyClipboard())
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "EmptyClipboard failed.");
            }

            foreach (var format in formats)
            {
                uint id = IdToWrite(format);
                if (id != 0)
                {
                    Place(id, format);
                }
            }

            if (keptOutOfHistories)
            {
                // Zero is the documented "no" of this marker; the content itself is there for every program that pastes it.
                Place(ClipboardFormatRegistry.GetOrRegisterId(ClipFormatNames.CanIncludeInHistory), new ClipFormatData(ClipFormatNames.CanIncludeInHistory, new byte[4]));
            }
        }
        finally
        {
            CloseClipboard();
        }

        // After CloseClipboard, not before: closing bumps the number again (Windows adds its synthesized
        // formats), and the notification for this write carries the final value. Our own notification is
        // posted to this thread, so it cannot be handled before this assignment.
        selfWriteSequence = GetClipboardSequenceNumber();
    }

    /// <summary>
    /// The id under which a format goes back to the clipboard: not a privacy marker, which describes the copy it came with, and
    /// no format whose data is a handle of the program that made it.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <returns>The id, or 0 for a format to leave out.</returns>
    private static uint IdToWrite(ClipFormatData format)
    {
        if (ClipFormatNames.IsPrivacyMarker(format.Name))
        {
            return 0;
        }

        uint id = ClipboardFormatRegistry.GetOrRegisterId(format.Name);
        return ClipboardFormatRegistry.IsHandleFormat(id) ? 0 : id;
    }

    /// <summary>
    /// Copies one format's data to the clipboard, which is open: by this window for a write, by the reader for a promise.
    /// A format Windows refuses is logged and left out; the others still go.
    /// </summary>
    /// <param name="id">The format's id.</param>
    /// <param name="format">The format.</param>
    /// <exception cref="OutOfMemoryException">A global memory block could not be allocated.</exception>
    private static void Place(uint id, ClipFormatData format)
    {
        nint memory = GlobalAlloc(GMEM_MOVEABLE, (nuint)Math.Max(1, format.Data.Length));
        if (memory == 0)
        {
            throw new OutOfMemoryException($"GlobalAlloc failed for {format.Data.Length:N0} bytes ({format.Name}).");
        }

        nint pointer = GlobalLock(memory);
        if (pointer == 0)
        {
            GlobalFree(memory);
            throw new OutOfMemoryException($"GlobalLock failed ({format.Name}).");
        }

        try
        {
            Marshal.Copy(format.Data, 0, pointer, format.Data.Length);
        }
        finally
        {
            GlobalUnlock(memory);
        }

        // Ownership passes to the system only on success; on failure the block is still ours to free.
        if (SetClipboardData(id, memory) == 0)
        {
            int error = Marshal.GetLastPInvokeError(); // read before GlobalFree overwrites it
            GlobalFree(memory);
            AppLog.Warn($"SetClipboardData failed for '{format.Name}' (error {error}).");
        }
    }
}
