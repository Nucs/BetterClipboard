using System.Diagnostics;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Clipboard;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>What happened when BetterClipboard tried to paste into the window the user came from.</summary>
public enum PasteOutcome
{
    /// <summary>Ctrl+V was injected into the activated window.</summary>
    Pasted,

    /// <summary>There was no window to paste into (opened from the tray), or it is gone.</summary>
    NoTarget,

    /// <summary>
    /// The window did not become the foreground window in time, or another window came to the front while the paste waited
    /// for the window's input thread; nothing was injected.
    /// </summary>
    NotForeground,

    /// <summary>
    /// The window runs at a higher integrity level (as administrator) than BetterClipboard, so Windows would drop the
    /// keystrokes (UIPI): nothing was injected, the window was activated, and the item is on the clipboard for the user's
    /// own Ctrl+V.
    /// </summary>
    TargetElevated,

    /// <summary><c>SendInput</c> injected fewer events than asked (another app blocked input, e.g. a secure desktop).</summary>
    InjectionFailed,
}

/// <summary>
/// Pastes the current clipboard into a window, the way Win+V does after you pick an item: re-activate
/// the window the user came from, then inject Ctrl+V.
/// </summary>
/// <remarks>
/// Since 2026-11-17 (CLAUDE.md §2.54) the keys go in once the window's input thread answers after the settle time, and Ctrl
/// stays down until that thread took the V (<see cref="InputThreadWatch"/>). Before, one <c>SendInput</c> call sent Ctrl down, V down,
/// V up and Ctrl up together, and a window that took them late typed "v" when another program reset its key state in between
/// — the owner's report from an overloaded PC, reproduced in a test desktop.
/// </remarks>
public static class PasteInjector
{
    /// <summary>
    /// How long the target gets between its activation and the Ctrl+V: many apps (Chromium, Office) restore the focused
    /// control asynchronously after <c>WM_ACTIVATE</c>, and keys sent too early go nowhere.
    /// </summary>
    /// <remarks>
    /// Counted from the activation: whatever the caller does after activating the target counts toward it (CLAUDE.md §2.52).
    /// Waited with a high-resolution timer (<see cref="PreciseDelay"/>): <c>Task.Delay(40)</c> took 40 to 56 ms. Since
    /// 2026-11-17 the window's input thread is asked when it ends (<see cref="InputThreadWatch.WaitUntilReady(nint, TimeSpan, CancellationToken)"/>): a
    /// window that pumps its messages then gets the keys a ping's round trip later, one frozen at that moment once it pumps
    /// again.
    /// </remarks>
    public static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(40);

    /// <summary>
    /// How long the Ctrl+V waits at most for another program to close the clipboard. Reading a large screenshot takes one tenths of a
    /// second; one that never closes it must not end pasting.
    /// </summary>
    public static readonly TimeSpan ClipboardFreeTime = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Waits until no window has the clipboard open. Explorer and Windows' own clipboard history read every change of it, on a busy
    /// PC tenths of a second later, and an edit box that asks for the clipboard then is turned away and pastes nothing, without a
    /// word: 3 of 66 pastes met one in the QA of 2026-12-25. One that opens it only after the keys went in is still in the way.
    /// </summary>
    /// <param name="isOpen">Whether a window has it open.</param>
    /// <param name="elapsed">How long this has waited.</param>
    /// <param name="sleep">Waits a little.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    internal static void WaitForFreeClipboard(Func<bool> isOpen, Func<TimeSpan> elapsed, Action<TimeSpan> sleep, CancellationToken cancellationToken)
    {
        while (isOpen() && elapsed() < ClipboardFreeTime)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sleep(InputThreadWatch.PingInterval);
        }
    }

    /// <summary>
    /// How often the Ctrl+V goes into an edit box at most, when it pasted nothing: with one of eight pastes turned away, three
    /// lose one of five hundred.
    /// </summary>
    internal const int MostPresses = 3;

    /// <summary>
    /// Whether an edit box took a Ctrl+V and pasted nothing, so that it may go in once more (<see cref="EditBox"/>). Decided only once
    /// the box is at rest: a V that still waits in front of it would paste after all, and then twice.
    /// </summary>
    /// <param name="before">What the box held before the keys.</param>
    /// <param name="look">Looks at it again.</param>
    /// <param name="comesToRest">Waits until the box has dealt with everything, and says whether it has.</param>
    /// <param name="canStillPaste">Whether the box still has the keyboard, and the clipboard the same content, with text in it.</param>
    /// <returns><see langword="true"/> to press again.</returns>
    internal static bool PastedNothing(EditBox.State before, Func<EditBox.State?> look, Func<bool> comesToRest, Func<bool> canStillPaste) =>
        look() == before && canStillPaste() && comesToRest() && look() == before && canStillPaste();

    /// <summary>
    /// Activates <paramref name="target"/> and sends Ctrl+V to it.
    /// </summary>
    /// <remarks>
    /// Ctrl+V is the universal paste gesture on Windows (consoles and Windows Terminal included since
    /// Windows 10). The target gets <see cref="SettleTime"/> after its activation before the keys arrive, and Ctrl stays down
    /// until it took the V (<see cref="PasteIntoWithOutcomeAsync"/>).
    /// </remarks>
    /// <param name="target">Top-level window captured in <see cref="ForegroundContext.TargetWindow"/>.</param>
    /// <param name="cancellationToken">Cancels the wait for activation.</param>
    /// <returns><see langword="true"/> when the keystrokes were injected into the activated target.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task<bool> PasteIntoAsync(nint target, CancellationToken cancellationToken = default) =>
        await PasteIntoWithOutcomeAsync(target, cancellationToken: cancellationToken).ConfigureAwait(false) == PasteOutcome.Pasted;

    /// <summary>
    /// Sends Ctrl+V to <paramref name="target"/> once it is the foreground window, has had <see cref="SettleTime"/> since its
    /// activation and its input thread answers, keeping Ctrl down until that thread took the V — and reports what happened,
    /// so the caller can tell the user when Windows does not allow the paste.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A caller that activated the target itself passes when (<paramref name="activatedAt"/>), and only what is left of the
    /// settle time is waited. A target that is not in front (never activated, or its activation lost a race with another
    /// window) is activated here, and the settle time counts from then.
    /// </para>
    /// <para>
    /// <b>The order since 2026-11-17</b> (CLAUDE.md §2.54): when the settle time ends, the window's input thread is pinged,
    /// and the keys go in once it answers (<see cref="InputThreadWatch.WaitUntilReady(nint, TimeSpan, CancellationToken)"/>, at most a second beyond the settle
    /// time); a window still frozen then gets them anyway. Ctrl down, V down and V up go in one
    /// <c>SendInput</c> call, and Ctrl up once the thread answered that it took them (<see cref="InputThreadWatch.WaitUntilTaken(nint, CancellationToken)"/>,
    /// at most a second). The window must still be in front when the wait ends: a user who went elsewhere meanwhile gets no
    /// keys there (<see cref="PasteOutcome.NotForeground"/>).
    /// </para>
    /// <para>
    /// From the start until Ctrl is up again, <see cref="PasteKeyGuard"/> holds back the keys the user types and types them
    /// after the paste, in their order: a key typed meanwhile would otherwise land before the pasted text, or as Ctrl+key.
    /// </para>
    /// <para>
    /// An edit box, plain or rich, that took the keys and pasted nothing, because another program had the clipboard open at that moment, gets them
    /// again, <see cref="MostPresses"/> times at most (<see cref="EditBox"/> says how that shows and why only there).
    /// </para>
    /// <para>
    /// The integrity check comes after the activation, on purpose: the user lands in the elevated window, where their own
    /// Ctrl+V works (the item is on the clipboard already). It must come before the injection because UIPI drops the keys
    /// silently — <c>SendInput</c> reports them all as injected — so the old "injected fewer events" check never fired for an
    /// elevated target (found in the 2026-10-09 QA pass on a Windows 11 VM with UAC on).
    /// </para>
    /// <para>
    /// An elevated BetterClipboard (a test, or an installer started from an admin prompt that launched it directly) pastes
    /// into elevated windows normally: only a target above this process's level is refused.
    /// </para>
    /// </remarks>
    /// <param name="target">Top-level window captured in <see cref="ForegroundContext.TargetWindow"/>.</param>
    /// <param name="activatedAt">
    /// The <see cref="Stopwatch.GetTimestamp"/> at which the caller activated <paramref name="target"/>, or 0 when it did not.
    /// </param>
    /// <param name="timeline">
    /// The paste's timeline, which gets its "settle", "ready" and "sent" stages, how long Ctrl stayed down
    /// (<see cref="PasteTimeline.ControlHeld"/>) and how many keys typed meanwhile were held back
    /// (<see cref="PasteTimeline.KeysHeldBack"/>, added to what a caller's own guard counted); <see langword="null"/> for none.
    /// </param>
    /// <param name="series">
    /// The paste of several cards this Ctrl+V belongs to (CLAUDE.md §2.94): the caller has activated the target, and it is not
    /// brought to the front again when another program is there; <paramref name="activatedAt"/> is then what the settle time
    /// counts from. <see langword="null"/> for a paste of its own.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels the waits (activation, readiness, the hold); Ctrl is released on cancellation as on every other path.
    /// </param>
    /// <returns>The outcome; only <see cref="PasteOutcome.Pasted"/> means the keys went in.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task<PasteOutcome> PasteIntoWithOutcomeAsync(
        nint target, long activatedAt = 0, PasteTimeline? timeline = null, PasteSeries? series = null, CancellationToken cancellationToken = default)
    {
        if (target == 0 || !IsWindow(target))
        {
            return PasteOutcome.NoTarget;
        }

        // Keys the user types from now until Ctrl is up again are held back and typed after the paste, in their order
        // (CLAUDE.md §2.54): typed during the waits they would land before the pasted text — or, in a window that takes them
        // late, as Ctrl+key, since the paste holds Ctrl down — and typed during the hold as Ctrl+key. A caller that engaged
        // the guard earlier (AppController, from the Enter on) is joined. Without a guard (it could not start), the paste
        // goes on as before. None for a window that runs as administrator: the paste into it is refused below, and
        // Windows would drop the held keys typed into it again (UIPI), where the user's own keys reach it.
        var guard = ProcessIntegrity.IsAboveCurrent(target) ? null : PasteKeyGuard.TryGetShared();
        bool guarding = guard is not null && await guard.EngageAsync().ConfigureAwait(false);
        try
        {
            return await PasteGuardedAsync(target, activatedAt, timeline, series, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // After the paste's Ctrl is up (PasteGuardedAsync releases it on every path): the held keys follow it.
            if (guarding)
            {
                var release = await guard!.ReleaseAsync().ConfigureAwait(false);
                if (timeline is not null)
                {
                    timeline.KeysHeldBack += release.Held;
                }
            }
        }
    }

    /// <summary>
    /// The paste itself, while the caller's key guard holds the user's keys back: activation, settle time, readiness, Ctrl+V
    /// with Ctrl held until the window took the V (see <see cref="PasteIntoWithOutcomeAsync"/>).
    /// </summary>
    /// <param name="target">The window to paste into; it exists.</param>
    /// <param name="activatedAt">When the caller activated it, or 0.</param>
    /// <param name="timeline">The paste's timeline, or <see langword="null"/>.</param>
    /// <param name="series">The paste of several cards it belongs to, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the waits; Ctrl is released on every path.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    private static async Task<PasteOutcome> PasteGuardedAsync(
        nint target, long activatedAt, PasteTimeline? timeline, PasteSeries? series, CancellationToken cancellationToken)
    {
        for (int look = 1; ; look++)
        {
            if (series is not null)
            {
                if (!await series.WaitForWindowAsync(target, cancellationToken).ConfigureAwait(false))
                {
                    // Everyday, unlike below: the user went elsewhere between two cards, or the target opened a dialog.
                    AppLog.Info("Not pasted: another window is in front of the one the cards go to.");
                    return PasteOutcome.NotForeground;
                }

                activatedAt = Math.Max(activatedAt, series.ActivatedAt);
            }
            else if (activatedAt == 0 || !ForegroundHelper.IsForeground(target))
            {
                ForegroundHelper.Activate(target);
                activatedAt = Stopwatch.GetTimestamp();
            }

            if (series is null && !await ForegroundHelper.WaitForForegroundAsync(target, TimeSpan.FromMilliseconds(600), cancellationToken).ConfigureAwait(false))
            {
                AppLog.Warn("Paste target did not become foreground; item left on the clipboard only.");
                return PasteOutcome.NotForeground;
            }

            if (ProcessIntegrity.IsAboveCurrent(target))
            {
                AppLog.Info("Not pasted: the target window runs as administrator, and Windows drops keys sent to it from BetterClipboard. The item is on the clipboard.");
                return PasteOutcome.TargetElevated;
            }

            // Ctrl+V goes in once the settle time since the activation has passed (only what the clipboard write and the rest
            // have not had already) and the window's input thread answers a ping: a window frozen at that moment gets the keys
            // once it pumps again, with nothing pressed meanwhile (CLAUDE.md §2.54). Off the caller's thread: the waits block.
            var settleLeft = SettleTime - Stopwatch.GetElapsedTime(activatedAt);
            long settleEnd = Stopwatch.GetTimestamp() + Math.Max(0, (long)(settleLeft.TotalSeconds * Stopwatch.Frequency));
            nint keyboardWindow = InputThreadWatch.KeyboardWindow(target);
            await Task.Run(
                () =>
                {
                    InputThreadWatch.WaitUntilReady(keyboardWindow, settleLeft, cancellationToken);
                    long waiting = Stopwatch.GetTimestamp();
                    WaitForFreeClipboard(() => GetOpenClipboardWindow() != 0, () => Stopwatch.GetElapsedTime(waiting), PreciseDelay.Wait, cancellationToken);
                },
                cancellationToken).ConfigureAwait(false);
            timeline?.Mark("settle", settleEnd);
            timeline?.Mark("ready");

            // The readiness wait can last up to a second: a user who went to another window meanwhile must not get the keys there.
            // Asked cautiously: Windows reports no foreground window at all for a moment while a program attaches to the window's
            // thread — the very thing this wait guards against — and that is not the user leaving.
            if (!(series?.HasLostWindow(target) ?? ForegroundHelper.IsAnotherWindowInForeground(target)))
            {
                break;
            }

            // A series looks again, like between two cards: the user may have clicked in the pinned panel just now.
            if (series is null || look == PasteSeries.MaximumLooks)
            {
                AppLog.Info("Not pasted: another window came to the front while the paste waited for its window. The item is on the clipboard.");
                return PasteOutcome.NotForeground;
            }
        }

        series?.NoteWindow(target);
        KeyboardInput.ReleaseModifiers();
        for (int press = 1; ; press++)
        {
            // Of an edit box only: whether the keys did something to any other window, nobody can tell from outside.
            var before = EditBox.Look(InputThreadWatch.KeyboardWindow(target));
            nint owner = GetClipboardOwner();
            if (!await PressAsync(target, timeline, cancellationToken).ConfigureAwait(false))
            {
                AppLog.Warn("Ctrl+V injection was blocked (fewer events injected than sent).");
                return PasteOutcome.InjectionFailed;
            }

            if (before is not { } was || press == MostPresses
                || !await Task.Run(() => PastedNothingInto(was, target, owner, cancellationToken), cancellationToken).ConfigureAwait(false))
            {
                return PasteOutcome.Pasted;
            }

            if (series?.HasLostWindow(target) ?? ForegroundHelper.IsAnotherWindowInForeground(target))
            {
                AppLog.Info("Not pasted: an edit box was turned away at the clipboard, and another window is in front by now. The item is on the clipboard.");
                return PasteOutcome.NotForeground;
            }

            AppLog.Info("An edit box took the Ctrl+V and pasted nothing, most likely because another program had the clipboard open. It gets the keys again.");
        }
    }

    /// <summary><see cref="PastedNothing"/> for a real box; waits for the clipboard to be free when the keys are to go in again. Blocks.</summary>
    /// <param name="before">What the box held before the keys.</param>
    /// <param name="target">The window pasted into.</param>
    /// <param name="owner">Who the clipboard's content belonged to then: a copy by anybody else since must not be pasted.</param>
    /// <param name="cancellationToken">Ends the waits.</param>
    /// <returns><see langword="true"/> to press again.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    private static bool PastedNothingInto(EditBox.State before, nint target, nint owner, CancellationToken cancellationToken)
    {
        bool nothing = PastedNothing(
            before,
            () => EditBox.Look(before.Window),
            () => InputThreadWatch.WaitUntilTaken(before.Window, cancellationToken).AtRest,
            () => InputThreadWatch.KeyboardWindow(target) == before.Window && GetClipboardOwner() == owner && IsClipboardFormatAvailable(ClipboardFormatRegistry.CF_UNICODETEXT));
        if (nothing)
        {
            long waiting = Stopwatch.GetTimestamp();
            WaitForFreeClipboard(() => GetOpenClipboardWindow() != 0, () => Stopwatch.GetElapsedTime(waiting), PreciseDelay.Wait, cancellationToken);
        }

        return nothing;
    }

    /// <summary>Sends one Ctrl+V and holds Ctrl until the window took the V.</summary>
    /// <param name="target">The window to paste into; it is in front and answers.</param>
    /// <param name="timeline">The paste's timeline, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the hold; Ctrl is released on every path.</param>
    /// <returns>Whether the keys went in.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    private static async Task<bool> PressAsync(nint target, PasteTimeline? timeline, CancellationToken cancellationToken)
    {
        bool injected = false;
        try
        {
            injected = KeyboardInput.SendCtrlVHoldingCtrl();
            timeline?.Mark("sent");
            if (injected)
            {
                // Ctrl stays down until the window took the V: a key-state reset meanwhile (another program attaching to the
                // window's thread) then copies a Ctrl that is down. Asked again: the focus may have moved since the
                // readiness wait (a browser restoring it), and the keys went to the window that has it now.
                nint takenBy = InputThreadWatch.KeyboardWindow(target);
                var held = await Task.Run(() => InputThreadWatch.WaitUntilTaken(takenBy, cancellationToken), cancellationToken).ConfigureAwait(false);
                if (timeline is not null)
                {
                    timeline.ControlHeld = held.Waited;
                    timeline.ControlHeldUntilTaken = held.Done;
                }
            }
        }
        finally
        {
            // Every path releases Ctrl — a failed or partial injection, a cancelled hold: one left down would turn every key
            // the user types into Ctrl+key.
            KeyboardInput.ReleaseCtrl();
        }

        return injected;
    }
}
