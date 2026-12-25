using System.Runtime.InteropServices;

namespace BetterClipboard.Windows.Interop;

/// <summary>
/// Declarations for the copy of the keyboard's events that a pinned panel follows Ctrl and Shift by while another program has the
/// keyboard (<see cref="Input.ClickKeyWatch"/>, CLAUDE.md §2.94): Windows' "raw input".
/// </summary>
internal static partial class NativeMethods
{
    /// <summary><c>WM_INPUT</c>: raw input for a window that registered for it. Windows frees it in <c>DefWindowProc</c>, so it must get there.</summary>
    internal const uint WM_INPUT = 0x00FF;

    /// <summary><c>RIDEV_REMOVE</c>: ends a registration; the window of the entry must be 0 then.</summary>
    internal const uint RIDEV_REMOVE = 0x00000001;

    /// <summary><c>RIDEV_INPUTSINK</c>: the window gets the input also while another program is in front.</summary>
    internal const uint RIDEV_INPUTSINK = 0x00000100;

    /// <summary><c>RID_INPUT</c>: asks <see cref="GetRawInputData"/> for the event itself, not only for its header.</summary>
    internal const uint RID_INPUT = 0x10000003;

    /// <summary><c>RIM_TYPEKEYBOARD</c>: the event is a key's.</summary>
    internal const uint RIM_TYPEKEYBOARD = 1;

    /// <summary><c>RI_KEY_BREAK</c>: the key went up.</summary>
    internal const ushort RI_KEY_BREAK = 1;

    /// <summary><c>RI_KEY_E0</c>: the extended one of two keys with one scan code: the right Ctrl.</summary>
    internal const ushort RI_KEY_E0 = 2;

    /// <summary>The usage page of keyboards, mice and the like in <see cref="RAWINPUTDEVICE"/>.</summary>
    internal const ushort HID_USAGE_PAGE_GENERIC = 0x01;

    /// <summary>The usage of keyboards on that page.</summary>
    internal const ushort HID_USAGE_GENERIC_KEYBOARD = 0x06;

    /// <summary><c>RAWINPUTDEVICE</c>: which kind of device goes to which window.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct RAWINPUTDEVICE
    {
        /// <summary>The kind's usage page (<see cref="HID_USAGE_PAGE_GENERIC"/>).</summary>
        public ushort usUsagePage;

        /// <summary>Its usage on the page (<see cref="HID_USAGE_GENERIC_KEYBOARD"/>).</summary>
        public ushort usUsage;

        /// <summary><c>RIDEV_*</c> flags.</summary>
        public uint dwFlags;

        /// <summary>The window that gets the input.</summary>
        public nint hwndTarget;
    }

    /// <summary><c>RAWINPUT</c> of a keyboard event: the header every kind has, and the key.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct RAWKEYBOARDINPUT
    {
        /// <summary>The kind of device (<see cref="RIM_TYPEKEYBOARD"/>).</summary>
        public uint dwType;

        /// <summary>The size of the whole event.</summary>
        public uint dwSize;

        /// <summary>The device; 0 for keys that a program injected.</summary>
        public nint hDevice;

        /// <summary>The message's <c>wParam</c>.</summary>
        public nint wParam;

        /// <summary>The scan code; tells the two Shift keys apart. 0 for most injected keys.</summary>
        public ushort MakeCode;

        /// <summary><c>RI_KEY_*</c> flags.</summary>
        public ushort Flags;

        /// <summary>Always 0.</summary>
        public ushort Reserved;

        /// <summary>The virtual key, without its side.</summary>
        public ushort VKey;

        /// <summary>The window message the key would make.</summary>
        public uint Message;

        /// <summary>What the injecting program put into <c>dwExtraInfo</c>; 0 for a real keyboard.</summary>
        public uint ExtraInformation;
    }

    /// <summary>Registers for raw input, or ends a registration. One window per kind of device in the whole process: a later one takes it over.</summary>
    /// <param name="pRawInputDevices">The entries.</param>
    /// <param name="uiNumDevices">How many.</param>
    /// <param name="cbSize">The size of one.</param>
    /// <returns><see langword="false"/> on failure; the last error says why.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool RegisterRawInputDevices(RAWINPUTDEVICE* pRawInputDevices, uint uiNumDevices, uint cbSize);

    /// <summary>Tells the registrations of this process.</summary>
    /// <param name="pRawInputDevices">Where they go; <see langword="null"/> to learn how many there are.</param>
    /// <param name="puiNumDevices">Room for how many; receives how many there are.</param>
    /// <param name="cbSize">The size of one.</param>
    /// <returns>How many were written, or <see cref="uint.MaxValue"/> on failure.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static unsafe partial uint GetRegisteredRawInputDevices(RAWINPUTDEVICE* pRawInputDevices, uint* puiNumDevices, uint cbSize);

    /// <summary>Reads the event a <see cref="WM_INPUT"/> stands for.</summary>
    /// <param name="hRawInput">The message's <c>lParam</c>.</param>
    /// <param name="uiCommand"><see cref="RID_INPUT"/>.</param>
    /// <param name="pData">Where it goes.</param>
    /// <param name="pcbSize">The room there; receives the size.</param>
    /// <param name="cbSizeHeader">The size of the header.</param>
    /// <returns>How many bytes were written, or <see cref="uint.MaxValue"/> on failure.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static unsafe partial uint GetRawInputData(nint hRawInput, uint uiCommand, void* pData, uint* pcbSize, uint cbSizeHeader);
}
