// The sign of the drop-paste lab: words of our own beside the pointer, where Windows would draw its "no".
using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.DragDrop.Core;
using Windows.Foundation;

namespace DropPasteLab;

/// <summary>
/// A nearly invisible window over a control that takes no drop. It says beside the pointer what letting go would do, through the
/// drop targets Windows has had since WinRT (<c>CoreDragDropManager</c>), and takes nothing: a window that takes a drop is put in
/// front, and the program behind it would lose the keyboard.
/// </summary>
internal sealed unsafe class Sign : ICoreDropOperationTarget
{
    /// <summary>The lab, for its log.</summary>
    private readonly LabApp lab;

    /// <summary>The words beside the pointer.</summary>
    private readonly string words;

    /// <summary>What it answers while the pointer is over it.</summary>
    private readonly DataPackageOperation answer;

    /// <summary>The window procedure; kept, because Windows holds only its address.</summary>
    private readonly WindowProcedure procedure = DefWindowProc;

    /// <summary>Windows' side of the drop target; kept with the window.</summary>
    private readonly CoreDragDropManager manager;

    /// <summary>The control it stands over; 0 while it is away.</summary>
    private nint over;

    /// <summary>Its handle.</summary>
    public nint Handle { get; }

    /// <summary>Creates the window, out of sight.</summary>
    /// <param name="lab">The lab.</param>
    /// <param name="words">The words beside the pointer.</param>
    /// <param name="answer">What it answers: None takes nothing, Copy takes the drop.</param>
    public Sign(LabApp lab, string words, DataPackageOperation answer)
    {
        this.lab = lab;
        this.words = words;
        this.answer = answer;
        nint name = Marshal.StringToHGlobalUni("BC-TEST sign");
        var description = new WNDCLASSEX { cbSize = (uint)sizeof(WNDCLASSEX), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procedure), hInstance = GetModuleHandle(0), lpszClassName = name };
        RegisterClassEx(ref description);
        Handle = CreateWindowEx(WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST, name, 0, WS_POPUP, 0, 0, 10, 10, 0, 0, description.hInstance, 0);
        SetLayeredWindowAttributes(Handle, 0, 1, LWA_ALPHA);
        var began = Stopwatch.StartNew();
        using var factory = WinRT.ActivationFactory.Get("Windows.ApplicationModel.DataTransfer.DragDrop.Core.CoreDragDropManager");
        Guid interop = new("5AD8CBA7-4C01-4DAC-9074-827894292D63"), wanted = new("7D56D344-8464-4FAF-AA49-37EA6E2D7BD1");
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(factory.ThisPtr, in interop, out nint forWindows));
        nint found;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)(*(nint**)forWindows)[6])(forWindows, Handle, &wanted, &found));
        manager = CoreDragDropManager.FromAbi(found);
        Marshal.Release(found);
        Marshal.Release(forWindows);
        manager.TargetRequested += (_, request) => request.SetTarget(this);
        lab.Log($"sign {Handle:X} made in {began.ElapsedMilliseconds} ms");
    }

    /// <summary>Stands over the control under the pointer when that takes no drop, and goes when the pointer leaves it.</summary>
    /// <param name="at">The pointer.</param>
    /// <param name="own">The lab's window, which it never covers.</param>
    public void Follow(POINT at, nint own)
    {
        nint under = Below(at);
        nint wanted = under != 0 && GetAncestor(under, GA_ROOT) != own && LabApp.TakesDrops(under) is "nobody" ? under : 0;
        if (wanted == over)
        {
            return;
        }

        over = wanted;
        if (wanted == 0)
        {
            ShowWindow(Handle, 0);
            return;
        }

        GetWindowRect(wanted, out var area);
        SetWindowPos(Handle, HWND_TOPMOST, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        lab.Log($"sign over {LabApp.Describe(wanted)}");
    }

    /// <summary>What lies at a point behind this window: looked for from the top down, since Windows would answer with this one.</summary>
    /// <param name="at">The point.</param>
    /// <returns>The innermost window there, or 0.</returns>
    private nint Below(POINT at)
    {
        nint first = WindowFromPoint(at);
        if (first != Handle)
        {
            return first;
        }

        nint found = 0;
        EnumWindows((window, _) =>
        {
            if (window == Handle || !IsWindowVisible(window) || (GetWindowLongPtr(window, GWL_EXSTYLE) & WS_EX_TRANSPARENT) != 0 || !GetWindowRect(window, out var area)
                || at.X < area.Left || at.X >= area.Right || at.Y < area.Top || at.Y >= area.Bottom
                || (DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0))
            {
                return true;
            }

            found = window;
            return false;
        }, 0);
        while (found != 0)
        {
            var inside = at;
            ScreenToClient(found, ref inside);
            nint child = ChildWindowFromPointEx(found, inside, 1 | 4);
            if (child == 0 || child == found)
            {
                break;
            }

            found = child;
        }

        return found;
    }

    /// <summary>Takes it off the screen.</summary>
    public void Hide()
    {
        over = 0;
        ShowWindow(Handle, 0);
    }

    /// <inheritdoc/>
    public IAsyncOperation<DataPackageOperation> EnterAsync(CoreDragInfo dragInfo, CoreDragUIOverride dragUIOverride)
    {
        lab.Log("sign: enter");
        dragUIOverride.Caption = words;
        dragUIOverride.IsCaptionVisible = true;
        dragUIOverride.IsGlyphVisible = answer != DataPackageOperation.None;
        return Task.FromResult(answer).AsAsyncOperation();
    }

    /// <inheritdoc/>
    public IAsyncOperation<DataPackageOperation> OverAsync(CoreDragInfo dragInfo, CoreDragUIOverride dragUIOverride) => Task.FromResult(answer).AsAsyncOperation();

    /// <inheritdoc/>
    public IAsyncAction LeaveAsync(CoreDragInfo dragInfo)
    {
        lab.Log($"sign: leave; left button {((GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0 ? "down" : "up")}");
        return Task.CompletedTask.AsAsyncAction();
    }

    /// <inheritdoc/>
    public IAsyncOperation<DataPackageOperation> DropAsync(CoreDragInfo dragInfo)
    {
        lab.Log("sign: DROP");
        return Task.FromResult(answer).AsAsyncOperation();
    }
}
