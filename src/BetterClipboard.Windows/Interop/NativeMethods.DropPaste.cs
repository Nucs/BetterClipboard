using System.Runtime.InteropServices;

namespace BetterClipboard.Windows.Interop;

/// <summary>
/// Declarations for cards let go over a place that takes a paste but no drop (CLAUDE.md §2.95): what a window under the pointer is
/// (<see cref="Input.DropPlaceFinder"/>), the window that says "Paste here" over it (<see cref="Input.DropSign"/>), the fields XAML draws, as
/// UI Automation tells of them (<see cref="Input.DrawnFields"/>), and the click before the paste (<see cref="Input.PointerClick"/>).
/// </summary>
internal static partial class NativeMethods
{
    /// <summary><c>GA_PARENT</c>: the window a window lies in; the desktop for a top-level one.</summary>
    internal const uint GA_PARENT = 1;

    /// <summary><c>GWL_EXSTYLE</c>: the extended style bits.</summary>
    internal const int GWL_EXSTYLE = -20;

    /// <summary><c>WS_EX_TRANSPARENT</c>: with <see cref="WS_EX_LAYERED"/>, the mouse goes through the window to what lies behind it.</summary>
    internal const int WS_EX_TRANSPARENT = 0x00000020;

    /// <summary><c>WS_EX_LAYERED</c>: the window as a whole can be made see-through.</summary>
    internal const int WS_EX_LAYERED = 0x00080000;

    /// <summary><c>WS_EX_TOPMOST</c>: above every window that has not got it.</summary>
    internal const int WS_EX_TOPMOST = 0x00000008;

    /// <summary><c>WS_EX_TOOLWINDOW</c>: not in Alt+Tab and not on the taskbar.</summary>
    internal const int WS_EX_TOOLWINDOW = 0x00000080;

    /// <summary><c>WS_EX_NOACTIVATE</c>: nothing done to the window gives it the keyboard.</summary>
    internal const int WS_EX_NOACTIVATE = 0x08000000;

    /// <summary><c>WS_POPUP</c>: a top-level window without a frame.</summary>
    internal const uint WS_POPUP = 0x80000000;

    /// <summary><c>LWA_ALPHA</c>: how much of a layered window shows is one number for all of it.</summary>
    internal const uint LWA_ALPHA = 0x2;

    /// <summary><c>HWND_TOPMOST</c>: above every window that is not always on top.</summary>
    internal const nint HWND_TOPMOST = -1;

    /// <summary><c>SWP_NOACTIVATE</c>: the window does not get the keyboard for being moved.</summary>
    internal const uint SWP_NOACTIVATE = 0x0010;

    /// <summary><c>SWP_SHOWWINDOW</c>.</summary>
    internal const uint SWP_SHOWWINDOW = 0x0040;

    /// <summary><c>DWMWA_CLOAKED</c>: why a window that counts as shown is not on the screen; 0 when it is.</summary>
    internal const uint DWMWA_CLOAKED = 14;

    /// <summary><c>WM_GETDLGCODE</c>: what a dialog asks each of its controls about itself. Answered by the control, or 0 by default.</summary>
    internal const uint WM_GETDLGCODE = 0x0087;

    /// <summary><c>DLGC_HASSETSEL</c>: the control is a field whose text can be selected (<c>EM_SETSEL</c>).</summary>
    internal const nint DLGC_HASSETSEL = 0x0008;

    /// <summary>The window property under which OLE keeps a window's drop target: there on every window that called <c>RegisterDragDrop</c>.</summary>
    internal const string DropTargetProperty = "OleDropTargetInterface";

    /// <summary><c>IDC_IBEAM</c>: the pointer over text.</summary>
    internal const int IDC_IBEAM = 32513;

    /// <summary><c>CURSOR_SHOWING</c>: the pointer is on the screen.</summary>
    internal const uint CURSOR_SHOWING = 0x1;

    /// <summary><c>MOUSEEVENTF_MOVE</c>.</summary>
    internal const uint MOUSEEVENTF_MOVE = 0x0001;

    /// <summary><c>MOUSEEVENTF_LEFTDOWN</c>: the button at the left of the mouse, whatever it is used for.</summary>
    internal const uint MOUSEEVENTF_LEFTDOWN = 0x0002;

    /// <summary><c>MOUSEEVENTF_LEFTUP</c>.</summary>
    internal const uint MOUSEEVENTF_LEFTUP = 0x0004;

    /// <summary><c>MOUSEEVENTF_RIGHTDOWN</c>: the button at the right of the mouse, whatever it is used for.</summary>
    internal const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;

    /// <summary><c>MOUSEEVENTF_RIGHTUP</c>.</summary>
    internal const uint MOUSEEVENTF_RIGHTUP = 0x0010;

    /// <summary><c>MOUSEEVENTF_VIRTUALDESK</c>: absolute places count over all screens, not only the main one.</summary>
    internal const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;

    /// <summary><c>MOUSEEVENTF_ABSOLUTE</c>: the place is given in 65,536ths of the desktop, not as a way to go.</summary>
    internal const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

    /// <summary><c>SM_XVIRTUALSCREEN</c>: the left edge of all screens together, in pixels.</summary>
    internal const int SM_XVIRTUALSCREEN = 76;

    /// <summary><c>SM_YVIRTUALSCREEN</c>: the top edge of all screens together.</summary>
    internal const int SM_YVIRTUALSCREEN = 77;

    /// <summary><c>SM_CXVIRTUALSCREEN</c>: the width of all screens together.</summary>
    internal const int SM_CXVIRTUALSCREEN = 78;

    /// <summary><c>SM_CYVIRTUALSCREEN</c>: the height of all screens together.</summary>
    internal const int SM_CYVIRTUALSCREEN = 79;

    /// <summary>The pointer as <see cref="GetCursorInfo"/> tells it (<c>CURSORINFO</c>).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CURSORINFO
    {
        /// <summary>Must be the size of this structure.</summary>
        public uint cbSize;

        /// <summary><see cref="CURSOR_SHOWING"/>, or another state in which there is none to see.</summary>
        public uint flags;

        /// <summary>Its shape; the same number in every program for one of Windows' own.</summary>
        public nint hCursor;

        /// <summary>Its place, in pixels of the screen.</summary>
        public POINT ptScreenPos;
    }

    /// <summary>What a window carries under a name; readable across programs.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="lpString">The name.</param>
    /// <returns>The value; 0 when it has none of that name.</returns>
    [LibraryImport("user32.dll", EntryPoint = "GetPropW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint GetProp(nint hWnd, string lpString);

    /// <summary>The part of a window its program draws into, in the window's own coordinates.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="lpRect">Receives it; its left and top are always 0.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetClientRect(nint hWnd, out RECT lpRect);

    /// <summary>Turns a rectangle of one window's coordinates into another's; right also in windows that read right to left.</summary>
    /// <param name="hWndFrom">The window it is in.</param>
    /// <param name="hWndTo">The window to express it in; 0 for the screen.</param>
    /// <param name="lpPoints">The rectangle.</param>
    /// <param name="cPoints">2: a rectangle, whose left and right are put in order again.</param>
    /// <returns>The way it was moved; 0 on failure, and when it was not moved.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int MapWindowPoints(nint hWndFrom, nint hWndTo, ref RECT lpPoints, uint cPoints);

    /// <summary>Goes through all top-level windows, from the front to the back.</summary>
    /// <param name="lpEnumFunc">Called for each of them; returns 0 to stop.</param>
    /// <param name="lParam">Handed on to it.</param>
    /// <returns>0 when it was stopped, or failed.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static unsafe partial int EnumWindows(delegate* unmanaged<nint, nint, int> lpEnumFunc, nint lParam);

    /// <summary>The pointer's shape and place, whichever program set it.</summary>
    /// <param name="pci">Receives them.</param>
    /// <returns><see langword="false"/> also while another desktop has the input.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorInfo(ref CURSORINFO pci);

    /// <summary>Whether a window takes clicks and keys. Windows blocks one while a dialog of its own is open.</summary>
    /// <param name="hWnd">The window.</param>
    /// <returns><see langword="false"/> also when it is gone.</returns>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowEnabled(nint hWnd);

    /// <summary>One of Windows' own pointer shapes; shared, so never to be destroyed.</summary>
    /// <param name="hInstance">0 for Windows' own.</param>
    /// <param name="lpCursorName">Its number (<c>IDC_*</c>).</param>
    /// <returns>The shape, or 0.</returns>
    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW", SetLastError = true)]
    internal static partial nint LoadCursor(nint hInstance, nint lpCursorName);

    /// <summary>Changes a window's size, place, and what it lies over.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="hWndInsertAfter">The window it goes behind, or <see cref="HWND_TOPMOST"/>.</param>
    /// <param name="X">Its left edge.</param>
    /// <param name="Y">Its top edge.</param>
    /// <param name="cx">Its width.</param>
    /// <param name="cy">Its height.</param>
    /// <param name="uFlags"><c>SWP_*</c>.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    /// <summary>How much of a layered window shows.</summary>
    /// <param name="hwnd">The window; it has <see cref="WS_EX_LAYERED"/>.</param>
    /// <param name="crKey">Unused without <c>LWA_COLORKEY</c>.</param>
    /// <param name="bAlpha">0 for nothing of it to 255 for all of it.</param>
    /// <param name="dwFlags"><see cref="LWA_ALPHA"/>.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetLayeredWindowAttributes(nint hwnd, uint crKey, byte bAlpha, uint dwFlags);

    /// <summary>What the desktop's composer knows of a window, where that is one number.</summary>
    /// <param name="hwnd">The window.</param>
    /// <param name="dwAttribute">Which (<see cref="DWMWA_CLOAKED"/>).</param>
    /// <param name="pvAttribute">Receives it.</param>
    /// <param name="cbAttribute">4.</param>
    /// <returns>An HRESULT.</returns>
    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(nint hwnd, uint dwAttribute, out int pvAttribute, int cbAttribute);

    // ───── UI Automation, by the places of its methods ─────

    /// <summary>The class <c>CUIAutomation8</c>, which knows the deadlines of <see cref="IID_IUIAutomation2"/>.</summary>
    internal static readonly Guid CLSID_CUIAutomation8 = new("e22ad333-b25f-460c-83d0-0581107395c9");

    /// <summary><c>IID_IUIAutomation2</c>: <c>IUIAutomation</c> and how long its questions may take.</summary>
    internal static readonly Guid IID_IUIAutomation2 = new("34723aff-0c9d-49d0-9896-7ab52df8cd8a");

    /// <summary><c>IID_IUIAutomationTextPattern</c>: what is selected in a field.</summary>
    internal static readonly Guid IID_IUIAutomationTextPattern = new("32eba289-3583-42c9-9c59-3b6d9a1e9b6a");

    /// <summary>The method slots of the interfaces of <c>UIAutomationClient.h</c> that <see cref="Input.FieldAccessibility"/> calls.</summary>
    internal static class UiaSlots
    {
        /// <summary><c>IUIAutomation::ElementFromHandle</c>.</summary>
        internal const int ElementFromHandle = 6;

        /// <summary><c>IUIAutomation::GetFocusedElementBuildCache</c>.</summary>
        internal const int GetFocusedElementBuildCache = 12;

        /// <summary><c>IUIAutomation::CreateCacheRequest</c>.</summary>
        internal const int CreateCacheRequest = 20;

        /// <summary><c>IUIAutomation::CreatePropertyCondition</c>.</summary>
        internal const int CreatePropertyCondition = 23;

        /// <summary><c>IUIAutomation::CreateOrConditionFromNativeArray</c>.</summary>
        internal const int CreateOrConditionFromNativeArray = 30;

        /// <summary><c>IUIAutomation2::put_ConnectionTimeout</c>.</summary>
        internal const int PutConnectionTimeout = 61;

        /// <summary><c>IUIAutomation2::put_TransactionTimeout</c>.</summary>
        internal const int PutTransactionTimeout = 63;

        /// <summary><c>IUIAutomationCacheRequest::AddProperty</c>.</summary>
        internal const int AddProperty = 3;

        /// <summary><c>IUIAutomationCacheRequest::AddPattern</c>.</summary>
        internal const int AddPattern = 4;

        /// <summary><c>IUIAutomationElement::FindAllBuildCache</c>.</summary>
        internal const int FindAllBuildCache = 8;

        /// <summary><c>IUIAutomationElement::GetCachedPropertyValue</c>.</summary>
        internal const int GetCachedPropertyValue = 12;

        /// <summary><c>IUIAutomationElement::GetCachedPatternAs</c>.</summary>
        internal const int GetCachedPatternAs = 15;

        /// <summary><c>IUIAutomationTextPattern::GetSelection</c>.</summary>
        internal const int GetSelection = 5;

        /// <summary><c>IUIAutomationTextRange::GetText</c>.</summary>
        internal const int GetText = 12;

        /// <summary><c>IUIAutomationElement::get_CachedBoundingRectangle</c>.</summary>
        internal const int CachedBoundingRectangle = 75;

        /// <summary><c>IUIAutomationElementArray::get_Length</c>, and that of <c>IUIAutomationTextRangeArray</c>.</summary>
        internal const int Length = 3;

        /// <summary><c>IUIAutomationElementArray::GetElement</c>, and that of <c>IUIAutomationTextRangeArray</c>.</summary>
        internal const int GetElement = 4;
    }

    /// <summary><c>UIA_BoundingRectanglePropertyId</c>.</summary>
    internal const int UIA_BoundingRectangle = 30001;

    /// <summary><c>UIA_ControlTypePropertyId</c>.</summary>
    internal const int UIA_ControlType = 30003;

    /// <summary><c>UIA_IsEnabledPropertyId</c>.</summary>
    internal const int UIA_IsEnabled = 30010;

    /// <summary><c>UIA_IsPasswordPropertyId</c>.</summary>
    internal const int UIA_IsPassword = 30019;

    /// <summary><c>UIA_IsOffscreenPropertyId</c>.</summary>
    internal const int UIA_IsOffscreen = 30022;

    /// <summary><c>UIA_IsValuePatternAvailablePropertyId</c>: whether a part has a text that can be asked for; without it <see cref="UIA_Value"/> is empty whatever it holds.</summary>
    internal const int UIA_HasValue = 30043;

    /// <summary><c>UIA_ValueValuePropertyId</c>: the text of a field.</summary>
    internal const int UIA_Value = 30045;

    /// <summary><c>UIA_TextPatternId</c>.</summary>
    internal const int UIA_TextPattern = 10014;

    /// <summary><c>UIA_ValueIsReadOnlyPropertyId</c>.</summary>
    internal const int UIA_ValueIsReadOnly = 30046;

    /// <summary><c>UIA_ButtonControlTypeId</c>.</summary>
    internal const int UIA_Button = 50000;

    /// <summary><c>UIA_EditControlTypeId</c>: a field for text.</summary>
    internal const int UIA_Edit = 50004;

    /// <summary><c>UIA_HyperlinkControlTypeId</c>.</summary>
    internal const int UIA_Hyperlink = 50005;

    /// <summary><c>UIA_SplitButtonControlTypeId</c>: a button with a menu, as each part of the path in File Explorer's address bar.</summary>
    internal const int UIA_SplitButton = 50031;

    /// <summary><c>TreeScope_Descendants</c>: everything inside an element.</summary>
    internal const int TreeScope_Descendants = 4;

    /// <summary><c>VT_BSTR</c>: a <c>VARIANT</c> that holds a text, which is the receiver's to free.</summary>
    internal const ushort VT_BSTR = 8;

    /// <summary><c>VT_BOOL</c>: a <c>VARIANT</c> that holds yes (−1) or no (0) in 16 bits.</summary>
    internal const ushort VT_BOOL = 11;
}
