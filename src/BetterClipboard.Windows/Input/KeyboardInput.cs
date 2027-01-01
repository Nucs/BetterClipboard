using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// Synthetic keyboard helpers built on <c>SendInput</c>.
/// </summary>
/// <remarks>
/// <c>SendInput</c> is subject to UIPI: a non-elevated BetterClipboard cannot inject into an elevated
/// foreground window (e.g. an admin terminal) — the call reports 0 events injected and nothing happens.
/// Callers treat that as "copied but not pasted".
/// </remarks>
public static class KeyboardInput
{
    /// <summary>
    /// Unassigned virtual key (<c>0xE8</c>) used as a "mask" key: tapping it while Win or Alt is held
    /// makes the system see a chord, so releasing the modifier does not open Start or activate a menu bar.
    /// AutoHotkey uses the same key for the same purpose.
    /// </summary>
    public const ushort MaskKey = 0xE8;

    /// <summary>
    /// Value stamped into <c>dwExtraInfo</c> of every event BetterClipboard injects, so our own keyboard
    /// hook can recognize (and ignore) exactly its own synthetic keys — while still reacting to keys
    /// injected by remappers such as PowerToys Keyboard Manager or AutoHotkey (a user who maps
    /// CapsLock+V to Win+V must still get BetterClipboard).
    /// </summary>
    public const nint OwnInjectionMarker = 0x0B0C_C11B;

    /// <summary>
    /// Value stamped into <c>dwExtraInfo</c> of the keys <see cref="PasteKeyGuard"/> types again after a paste: the person's
    /// own keys, held back while the paste kept Ctrl down. Not <see cref="OwnInjectionMarker"/> on purpose — BetterClipboard's
    /// keyboard hook must treat them as the person's keys (a Win+V typed meanwhile still opens the panel), and only the guard
    /// itself lets them pass.
    /// </summary>
    public const nint ReplayMarker = 0x0B0C_C11C;

    private const ushort VK_SHIFT = 0x10;
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_MENU = 0x12;
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_RWIN = 0x5C;
    private const ushort VK_V = 0x56;
    private const ushort VK_ESCAPE = 0x1B;

    /// <summary>1 while a paste holds its Ctrl down (<see cref="HoldsCtrl"/>), otherwise 0.</summary>
    private static int holdsCtrl;

    /// <summary>When the last pastes held theirs (<see cref="HeldCtrlAt"/>).</summary>
    private static readonly PasteCtrlTimes CtrlTimes = new();

    /// <summary>
    /// Whether a Ctrl that was down at a moment that has passed was a paste's own, for a click that is handled later than it was
    /// made: by then <see cref="HoldsCtrl"/> may say no, and the panel has been told of a Ctrl going up.
    /// </summary>
    /// <param name="moment">The moment, on the clock of <see cref="ClickKeyChanges.Now"/>.</param>
    /// <returns><see langword="true"/> when a paste held it then.</returns>
    public static bool HeldCtrlAt(long moment) => CtrlTimes.Covers(moment);

    /// <summary>
    /// Whether the Ctrl that is down right now is a paste's own (<see cref="SendCtrlVHoldingCtrl"/>): for as long as the window
    /// needs to take the V, a second at most. The keys the user types are held back meanwhile (<see cref="PasteKeyGuard"/>), so a
    /// Ctrl of theirs shows nowhere, and what is down is never theirs.
    /// </summary>
    public static bool HoldsCtrl => Volatile.Read(ref holdsCtrl) != 0;

    /// <summary>
    /// Whether the user holds a key, for a program that asks the keyboard about a click: the Ctrl of a paste is not theirs.
    /// Taken for it, a click on a card of the pinned panel selected the card instead of pasting it, for as long as the window
    /// before it was busy with its paste (CLAUDE.md §2.94).
    /// </summary>
    /// <param name="virtualKey">The key.</param>
    /// <param name="isDown">Asks whether it is down, as the keyboard or a thread has it.</param>
    /// <returns><see langword="true"/> when it is down and not a paste's.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="isDown"/> is <see langword="null"/>.</exception>
    public static bool IsDownByTheUser(uint virtualKey, Func<bool> isDown)
    {
        ArgumentNullException.ThrowIfNull(isDown);
        return IsDownByTheUser(virtualKey, isDown, () => HoldsCtrl);
    }

    /// <summary>The rule of <see cref="IsDownByTheUser(uint, Func{bool})"/> over a seam, so that a test needs no paste.</summary>
    /// <param name="virtualKey">The key.</param>
    /// <param name="isDown">Asks whether it is down.</param>
    /// <param name="pasteHoldsCtrl">Asks whether a paste holds its Ctrl.</param>
    /// <returns>Whether the user holds it.</returns>
    internal static bool IsDownByTheUser(uint virtualKey, Func<bool> isDown, Func<bool> pasteHoldsCtrl)
    {
        if (virtualKey is not (VK_CONTROL or VK_LCONTROL or VK_RCONTROL))
        {
            return isDown();
        }

        // Asked before the key and after it: the paste may press or let go of its Ctrl in between.
        bool isThePastes = pasteHoldsCtrl();
        return isDown() && !isThePastes && !pasteHoldsCtrl();
    }

    /// <summary>The modifier keys, without a side and with each of them.</summary>
    private static readonly int[] ModifierKeys =
    [
        VK_SHIFT, VK_CONTROL, VK_MENU, (int)VK_LSHIFT, (int)VK_RSHIFT, (int)VK_LCONTROL, (int)VK_RCONTROL, (int)VK_LMENU, (int)VK_RMENU, VK_LWIN, VK_RWIN,
    ];

    /// <summary>
    /// Lets go of the modifier keys the calling thread has for held although the keyboard has them up. A thread that was joined to
    /// another one's input (<see cref="ForegroundHelper.Activate"/>) leaves with that one's keys as they are then, and of a release
    /// that is still on its way it may never hear.
    /// </summary>
    /// <remarks>
    /// Win+V a moment after a click that pasted: the paste held its Ctrl while the panel took the front, and from then on the panel's
    /// thread had Ctrl for held, in every use, until somebody pressed the key. A click on a card selected it instead of pasting it,
    /// and a letter was a shortcut (7 of 29 tries on a busy PC, QA of 2026-12-25). A key event that still waits in the thread's queue
    /// tells of the release itself, in its order with the clicks and letters: then nothing is changed.
    /// </remarks>
    /// <returns><see langword="true"/> when there was such a key, and it was let go.</returns>
    public static bool ForgetMissedReleases()
    {
        Span<byte> state = stackalloc byte[256];
        if (!GetKeyboardState(ref state[0]))
        {
            return false;
        }

        bool missed = false;
        foreach (int key in ModifierKeys)
        {
            // The low bit is another matter: whether the key is toggled.
            if ((state[key] & 0x80) != 0 && !IsDown(key))
            {
                state[key] &= 0x7F;
                missed = true;
            }
        }

        if (!missed || GetQueueStatus(QS_KEY) >> 16 != 0 || !SetKeyboardState(ref state[0]))
        {
            return false;
        }

        AppLog.Info("A modifier key whose release this thread was not told of was let go.");
        return true;
    }

    /// <summary>
    /// Reads which modifiers are currently down (asynchronous key state).
    /// </summary>
    /// <returns>The held modifiers.</returns>
    public static HotkeyModifiers GetHeldModifiers()
    {
        var modifiers = HotkeyModifiers.None;
        if (IsDown(VK_CONTROL)) modifiers |= HotkeyModifiers.Control;
        if (IsDown(VK_MENU)) modifiers |= HotkeyModifiers.Alt;
        if (IsDown(VK_SHIFT)) modifiers |= HotkeyModifiers.Shift;
        if (IsDown(VK_LWIN) || IsDown(VK_RWIN)) modifiers |= HotkeyModifiers.Win;
        return modifiers;
    }

    /// <summary>
    /// Taps <see cref="MaskKey"/> (down + up).
    /// </summary>
    /// <returns><see langword="true"/> when both events were injected.</returns>
    public static bool TapMaskKey() => Send([Key(MaskKey, up: false), Key(MaskKey, up: true)]) == 2;

    /// <summary>
    /// The modifier keys as a keyboard sends them, both sides of each. Always with a side: a key-up of <c>VK_SHIFT</c>, <c>VK_CONTROL</c> or
    /// <c>VK_MENU</c> is the left key's for Windows, and leaves the right one down.
    /// </summary>
    internal static readonly HeldKey[] Modifiers =
    [
        new(VK_LSHIFT, 0x2A, 0), new(VK_RSHIFT, 0x36, 0),
        new(VK_LCONTROL, 0x1D, 0), new(VK_RCONTROL, 0x1D, LLKHF_EXTENDED),
        new(VK_LMENU, 0x38, 0), new(VK_RMENU, 0x38, LLKHF_EXTENDED),
        new(VK_LWIN, 0x5B, LLKHF_EXTENDED), new(VK_RWIN, 0x5C, LLKHF_EXTENDED),
    ];

    /// <summary>
    /// Releases every held modifier with synthetic key-ups, tapping the mask key first when Win or Alt is
    /// down so the release does not open Start / focus a menu bar.
    /// </summary>
    /// <remarks>
    /// Needed before injecting Ctrl+V: if the user still holds Shift from Shift+Enter, the target app would
    /// otherwise receive Ctrl+Shift+V, which many apps map to something else.
    /// </remarks>
    public static void ReleaseModifiers()
    {
        var events = ReleaseEvents(key => IsDown((int)key));
        if (events.Length > 0)
        {
            Send(events);
        }
    }

    /// <summary>The events <see cref="ReleaseModifiers"/> injects, in their order (a seam for tests).</summary>
    /// <param name="isDown">Whether a key is down, by its virtual key.</param>
    /// <returns>A key-up per held modifier, behind the mask key where one is needed; none when no modifier is held.</returns>
    internal static INPUT[] ReleaseEvents(Func<uint, bool> isDown)
    {
        var down = Array.FindAll(Modifiers, key => isDown(key.VirtualKey));
        bool needsMask = down.Any(key => key.VirtualKey is VK_LWIN or VK_RWIN or VK_LMENU or VK_RMENU);
        INPUT[] mask = needsMask ? [Key(MaskKey, up: false), Key(MaskKey, up: true)] : [];
        return [.. mask, .. down.Select(key => Key((ushort)key.VirtualKey, up: true, key.IsExtended))];
    }

    /// <summary>
    /// Sends Ctrl+V to whatever window has keyboard focus, Ctrl released in the same call.
    /// </summary>
    /// <remarks>
    /// Not what a paste from the panel uses since 2026-11-17: a window that takes the keys late can see the V with Ctrl
    /// already up when another program resets its key state in between (<see cref="InputThreadWatch"/>), so the paste sends
    /// <see cref="SendCtrlVHoldingCtrl"/> and releases Ctrl once the window took the V (<see cref="ReleaseCtrl"/>).
    /// </remarks>
    /// <returns><see langword="true"/> when all four events were injected (UIPI can block them).</returns>
    public static bool SendCtrlV() =>
        Send([Key(VK_CONTROL, up: false), Key(VK_V, up: false), Key(VK_V, up: true), Key(VK_CONTROL, up: true)]) == 4;

    /// <summary>
    /// Sends Ctrl down, V down and V up to whatever window has keyboard focus, in one call, and leaves Ctrl down: the caller
    /// releases it with <see cref="ReleaseCtrl"/> once the window took the V (<see cref="InputThreadWatch.WaitUntilTaken(nint, CancellationToken)"/>).
    /// </summary>
    /// <remarks>
    /// One call, so nothing else the keyboard or another program types can come between the Ctrl and the V (Windows does not
    /// intersperse other input with the events of one <c>SendInput</c> call). Footgun: a caller must release Ctrl on every
    /// path, also when this reports fewer events injected — a Ctrl left down makes every key the user types Ctrl+key.
    /// </remarks>
    /// <returns><see langword="true"/> when all three events were injected (UIPI can block them).</returns>
    public static bool SendCtrlVHoldingCtrl()
    {
        // Before the key goes down: whoever sees it down also sees whose it is (HoldsCtrl, HeldCtrlAt).
        CtrlTimes.Begin(ClickKeyChanges.Now);
        Volatile.Write(ref holdsCtrl, 1);
        return Send([Key(VK_CONTROL, up: false), Key(VK_V, up: false), Key(VK_V, up: true)]) == 3;
    }

    /// <summary>
    /// Types keys again that <see cref="PasteKeyGuard"/> held back, in their order and with their scan codes and extended
    /// flags, stamped <see cref="ReplayMarker"/>.
    /// </summary>
    /// <remarks>
    /// They arrive as injected keys: a program that ignores injected input (some games, a remapper set up so) sees them so,
    /// and Windows drops them (UIPI) when a window running as administrator came to the front meanwhile.
    /// </remarks>
    /// <param name="keys">The held keys, oldest first.</param>
    /// <returns>How many of them were injected.</returns>
    public static int TypeAgain(IReadOnlyList<HeldKey> keys) => keys.Count == 0 ? 0 : (int)Send(ReplayEvents(keys));

    /// <summary>The events <see cref="TypeAgain"/> injects for held keys, in their order (a seam for tests).</summary>
    /// <param name="keys">The held keys, oldest first.</param>
    /// <returns>One keyboard event per key.</returns>
    internal static INPUT[] ReplayEvents(IReadOnlyList<HeldKey> keys)
    {
        var inputs = new INPUT[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            var key = keys[i];
            uint flags = (key.IsUp ? KEYEVENTF_KEYUP : 0) | (key.IsExtended ? KEYEVENTF_EXTENDEDKEY : 0);

            // A character another program typed as Unicode (VK_PACKET) carries its code unit in the scan code; it can only be
            // typed again the same way.
            bool unicode = key.VirtualKey == VK_PACKET;
            inputs[i] = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = unicode ? (ushort)0 : (ushort)key.VirtualKey,
                        wScan = (ushort)key.ScanCode,
                        dwFlags = flags | (unicode ? KEYEVENTF_UNICODE : 0),
                        dwExtraInfo = ReplayMarker,
                    },
                },
            };
        }

        return inputs;
    }

    /// <summary>
    /// Sends Esc (down and up) to whatever window has keyboard focus: how a summon closes Start, Search, Quick settings, the
    /// notification center or Task View before the panel opens (<see cref="ShellSurfaces.CloseAsync"/>, CLAUDE.md §2.61).
    /// </summary>
    /// <remarks>
    /// Stamped <see cref="OwnInjectionMarker"/>, so BetterClipboard's own keyboard hooks let it pass. Footgun: sent to an app
    /// instead of a shell surface, Esc cancels a dialog or a rename; the caller checks the surface is still in front first.
    /// </remarks>
    /// <returns><see langword="true"/> when both events were injected (UIPI can block them).</returns>
    public static bool SendEscape() => Send([Key(VK_ESCAPE, up: false), Key(VK_ESCAPE, up: true)]) == 2;

    /// <summary>Releases the Ctrl that <see cref="SendCtrlVHoldingCtrl"/> left down.</summary>
    /// <remarks>Harmless when Ctrl is up already: the window gets a key-up for a key it does not see down.</remarks>
    /// <returns><see langword="true"/> when the key-up was injected.</returns>
    public static bool ReleaseCtrl()
    {
        bool released = Send([Key(VK_CONTROL, up: true)]) == 1;

        // After the key went up, for the same reason as above.
        CtrlTimes.End(ClickKeyChanges.Now);
        Volatile.Write(ref holdsCtrl, 0);
        return released;
    }

    /// <summary>
    /// Injects a no-op mouse event. Counts as "the calling process received the last input event" for
    /// the foreground-lock rules, which lets a subsequent <c>SetForegroundWindow</c> succeed — the
    /// standard workaround (also used by PowerToys) for activating our own window from a background hook.
    /// </summary>
    /// <returns><see langword="true"/> when injected.</returns>
    public static bool SendNoOpMouseInput()
    {
        var input = new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwExtraInfo = OwnInjectionMarker } } };
        return Send([input]) == 1;
    }

    /// <summary>Whether a key is currently down.</summary>
    /// <param name="vk">Virtual key.</param>
    /// <returns><see langword="true"/> when down.</returns>
    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>Builds a keyboard event.</summary>
    /// <param name="vk">Virtual key.</param>
    /// <param name="up">Key-up (otherwise key-down).</param>
    /// <param name="extended">Whether it is one of the extended keys (<see cref="HeldKey.IsExtended"/>).</param>
    /// <returns>The event.</returns>
    private static INPUT Key(ushort vk, bool up, bool extended = false) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion
        {
            ki = new KEYBDINPUT { wVk = vk, dwFlags = (up ? KEYEVENTF_KEYUP : 0) | (extended ? KEYEVENTF_EXTENDEDKEY : 0), dwExtraInfo = OwnInjectionMarker },
        },
    };

    /// <summary>Injects events.</summary>
    /// <param name="inputs">Events.</param>
    /// <returns>Number of events injected.</returns>
    private static uint Send(INPUT[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
}
