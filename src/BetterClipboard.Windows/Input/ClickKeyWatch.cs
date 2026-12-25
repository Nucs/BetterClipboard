using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// Notes when Ctrl and Shift go down and up while another program has the keyboard, for the clicks on a pinned panel that has left its
/// keys to that program (CLAUDE.md §2.94).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> A click counts with the keys held when it was made, and a busy panel gets to it only after they were let go
/// (<see cref="ClickKeyChanges"/>). While the panel takes its keys its hook notes them (<see cref="FocuslessPanelInput"/>), and while
/// it has the keyboard it does so itself. A pinned panel between two uses has neither: right after a paste, busy with its list, it
/// took a Ctrl+click for a plain one, and the card the user meant to select was pasted (1 pair of clicks in 12 on an overloaded PC,
/// in the QA of 2026-12-25).
/// </para>
/// <para>
/// <b>Why not the hook.</b> A panel can stay pinned for hours. A hook would be asked about every key typed into the app meanwhile, and
/// every key would wait for its answer. Raw input is a copy that Windows sends along behind the key: nobody waits for it. It cannot
/// take a key either, which is why it is no replacement for the hook.
/// </para>
/// <para>
/// <b>Privacy.</b> The copy holds every key. Only Ctrl and Shift are looked at, and of them only that they went down or up; nothing of
/// any other key is kept, logged or handed on.
/// </para>
/// <para>
/// Lives on one message window's thread: everything but the constructor is called there. It does not refer to the window's owner, so
/// setting <see cref="OnMessage"/> as that window's handler keeps nobody else alive.
/// </para>
/// </remarks>
internal sealed class ClickKeyWatch
{
    /// <summary>The right Shift's scan code: both Shift keys have the same virtual key and no flag that tells them apart.</summary>
    private const ushort RightShiftScanCode = 0x36;

    /// <summary>Where the changes go; <see langword="null"/> while nothing is watched.</summary>
    private ClickKeyChanges? changes;

    /// <summary>The sides of both keys that are down, as far as is known.</summary>
    private bool leftCtrl, rightCtrl, leftShift, rightShift;

    /// <summary>Whether a failure to start was logged: it would fail the same way at every paste.</summary>
    private bool failureLogged;

    /// <summary>Whether Ctrl and Shift are being noted. From any thread, for the tests.</summary>
    public bool IsRunning => Volatile.Read(ref changes) is not null;

    /// <summary>
    /// Starts noting, or goes on with other notes. Does nothing where Windows refuses, or where another part of this process
    /// already gets the keyboard this way: a click then counts with the keys as they are when the panel gets to it.
    /// </summary>
    /// <param name="window">The message window whose handler <see cref="OnMessage"/> is.</param>
    /// <param name="notes">Where the changes go.</param>
    /// <returns>Whether they are noted now.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="notes"/> is <see langword="null"/>.</exception>
    public bool Start(nint window, ClickKeyChanges notes)
    {
        ArgumentNullException.ThrowIfNull(notes);

        // Windows knows one window per kind of device in a process: taken over, that other part would never get a key again.
        if (IsTakenByAnother(window) || !Register(RIDEV_INPUTSINK, window))
        {
            if (!failureLogged)
            {
                failureLogged = true;
                AppLog.Info($"Ctrl and Shift are not followed while the pinned panel waits (error {Marshal.GetLastPInvokeError()}).");
            }

            return false;
        }

        leftCtrl = FocuslessPanelInput.IsPhysicallyDown(VK_LCONTROL);
        rightCtrl = FocuslessPanelInput.IsPhysicallyDown(VK_RCONTROL);
        leftShift = FocuslessPanelInput.IsPhysicallyDown(VK_LSHIFT);
        rightShift = FocuslessPanelInput.IsPhysicallyDown(VK_RSHIFT);
        Volatile.Write(ref changes, notes);
        return true;
    }

    /// <summary>Stops noting: the panel is gone, or notes the keys another way again. Does nothing when nothing is noted.</summary>
    public void Stop()
    {
        if (changes is not null)
        {
            Volatile.Write(ref changes, null);
            Register(RIDEV_REMOVE, window: 0);
        }
    }

    /// <summary>The message window's handler.</summary>
    /// <param name="message">The message.</param>
    /// <param name="wParam">Its first parameter.</param>
    /// <param name="lParam">Its second one: for <see cref="WM_INPUT"/>, the event.</param>
    /// <returns>Always <see langword="null"/>: Windows frees the event in the default handler, which must see the message too.</returns>
    public nint? OnMessage(uint message, nint wParam, nint lParam)
    {
        if (message == WM_INPUT && changes is { } notes && Read(lParam) is { } input && input.ExtraInformation != (uint)KeyboardInput.OwnInjectionMarker
            && KeyOf(input.VKey, input.MakeCode, input.Flags) is { } key)
        {
            Follow(notes, key.Key, key.IsRight, down: (input.Flags & RI_KEY_BREAK) == 0);
        }

        return null;
    }

    /// <summary>Which of the two keys an event is about, and which side of the keyboard.</summary>
    /// <param name="virtualKey">The event's virtual key.</param>
    /// <param name="scanCode">Its scan code.</param>
    /// <param name="flags">Its <c>RI_KEY_*</c> flags.</param>
    /// <returns>The key; <see langword="null"/> for every other one.</returns>
    internal static (ClickKey Key, bool IsRight)? KeyOf(ushort virtualKey, ushort scanCode, ushort flags) => (uint)virtualKey switch
    {
        VK_CONTROL => (ClickKey.Ctrl, (flags & RI_KEY_E0) != 0),
        VK_SHIFT => (ClickKey.Shift, scanCode == RightShiftScanCode),
        _ => null,
    };

    /// <summary>Notes a change of a key: not a repeat, and not one side while the other is still down.</summary>
    /// <param name="notes">Where to.</param>
    /// <param name="key">The key.</param>
    /// <param name="isRight">Its side.</param>
    /// <param name="down">Whether it went down.</param>
    private void Follow(ClickKeyChanges notes, ClickKey key, bool isRight, bool down)
    {
        ref bool side = ref (key == ClickKey.Ctrl ? ref (isRight ? ref rightCtrl : ref leftCtrl) : ref (isRight ? ref rightShift : ref leftShift));
        bool before = key == ClickKey.Ctrl ? leftCtrl || rightCtrl : leftShift || rightShift;
        side = down;
        bool after = key == ClickKey.Ctrl ? leftCtrl || rightCtrl : leftShift || rightShift;
        if (before != after)
        {
            notes.Note(key, after, ClickKeyChanges.Now);
        }
    }

    /// <summary>Reads the event of a <see cref="WM_INPUT"/>.</summary>
    /// <param name="handle">Its handle.</param>
    /// <returns>The key's event; <see langword="null"/> when it cannot be read or is no key's.</returns>
    private static unsafe RAWKEYBOARDINPUT? Read(nint handle)
    {
        // Room for the largest kind Windows knows of a fixed size (a mouse's), aligned for the pointers in the header.
        nint* room = stackalloc nint[8];
        uint size = 8 * (uint)sizeof(nint);
        uint read = GetRawInputData(handle, RID_INPUT, room, &size, (uint)((2 * sizeof(uint)) + (2 * sizeof(nint))));
        var input = (RAWKEYBOARDINPUT*)room;
        return read != uint.MaxValue && read >= sizeof(RAWKEYBOARDINPUT) && input->dwType == RIM_TYPEKEYBOARD ? *input : null;
    }

    /// <summary>Registers for the keyboard's raw input, or ends that.</summary>
    /// <param name="flags"><see cref="RIDEV_INPUTSINK"/> or <see cref="RIDEV_REMOVE"/>.</param>
    /// <param name="window">The window; 0 to end it.</param>
    /// <returns>Whether Windows did it.</returns>
    private static unsafe bool Register(uint flags, nint window)
    {
        var device = new RAWINPUTDEVICE { usUsagePage = HID_USAGE_PAGE_GENERIC, usUsage = HID_USAGE_GENERIC_KEYBOARD, dwFlags = flags, hwndTarget = window };
        return RegisterRawInputDevices(&device, 1, (uint)sizeof(RAWINPUTDEVICE));
    }

    /// <summary>Whether another window of this process gets the keyboard's raw input.</summary>
    /// <param name="window">The window that is to get it.</param>
    /// <returns><see langword="true"/> when it would take it away from another one.</returns>
    private static unsafe bool IsTakenByAnother(nint window)
    {
        uint count = 0;
        if (GetRegisteredRawInputDevices(null, &count, (uint)sizeof(RAWINPUTDEVICE)) == uint.MaxValue || count == 0)
        {
            return false;
        }

        var devices = new RAWINPUTDEVICE[count];
        fixed (RAWINPUTDEVICE* first = devices)
        {
            uint written = GetRegisteredRawInputDevices(first, &count, (uint)sizeof(RAWINPUTDEVICE));
            return written != uint.MaxValue && devices.Take((int)written).Any(
                device => device is { usUsagePage: HID_USAGE_PAGE_GENERIC, usUsage: HID_USAGE_GENERIC_KEYBOARD } && device.hwndTarget != window);
        }
    }
}
