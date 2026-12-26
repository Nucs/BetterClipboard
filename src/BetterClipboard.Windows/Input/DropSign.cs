using System.ComponentModel;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.DragDrop.Core;
using Windows.Foundation;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// Says "Paste here" beside the cards in the user's hand where Windows would say "no" (CLAUDE.md §2.95): a window nobody can see, that stands
/// exactly over a place whose program takes no drop.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a window.</b> The words beside a drag are the target's to choose, and nobody else's. So for as long as the pointer is over the place this
/// window is the target.
/// </para>
/// <para>
/// <b>Why it takes nothing.</b> Windows puts the window that takes a drop in front, whatever its style says, and the program behind it would lose the
/// keyboard: a rename in File Explorer ends at that very moment. So it answers "nothing", the drag ends without a target, and the panel, which knows
/// where that was, pastes there.
/// </para>
/// <para>
/// <b>Why Windows' newer way</b> (<c>CoreDragDropManager</c>). Under a target of the old kind (<c>IDropTarget</c>) the words did not show: a WinRT drag, as
/// WinUI's is, shows only "Copy" there. A target of the new kind may name its words and leave the "no" out, also when it takes nothing. Both were tried
/// with <c>tools/probes/drop_paste_lab</c>.
/// </para>
/// <para>
/// Made on a thread with a message loop, used and disposed there: the panel's. It catches the mouse while it stands somewhere, so it must be gone
/// (<see cref="Hide"/>) before anything is clicked.
/// </para>
/// </remarks>
public sealed unsafe partial class DropSign : ICoreDropOperationTarget, IDisposable
{
    /// <summary>The name of its window's class.</summary>
    private const string ClassName = "BetterClipboard.DropSign";

    /// <summary>
    /// How much of the window shows, of 255: as little as there is. At 0 the mouse would go through it, and with it the drag.
    /// </summary>
    private const byte Unseen = 1;

    /// <summary><c>IDragDropManagerInterop</c>: gives a window without XAML its drop targets of the newer kind.</summary>
    private static readonly Guid IID_IDragDropManagerInterop = new("5AD8CBA7-4C01-4DAC-9074-827894292D63");

    /// <summary><c>ICoreDragDropManager</c>.</summary>
    private static readonly Guid IID_ICoreDragDropManager = new("7D56D344-8464-4FAF-AA49-37EA6E2D7BD1");

    /// <summary>The words beside the cards.</summary>
    private readonly string words;

    /// <summary>What asks for the target when a drag comes over the window. Kept: nothing else holds it, and the question would go nowhere.</summary>
    private readonly CoreDragDropManager manager;

    /// <summary>Whether it is on the screen.</summary>
    private bool stands;

    /// <summary>Makes the window; it stands nowhere yet.</summary>
    /// <param name="words">What letting go will do, in the interface language: a word or two.</param>
    /// <exception cref="ArgumentException"><paramref name="words"/> is empty.</exception>
    /// <exception cref="Win32Exception">Windows did not make the window.</exception>
    /// <exception cref="COMException">Windows did not give it a drop target. Without one it would only be in the way, so none is made.</exception>
    public DropSign(string words)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(words);
        this.words = words;
        Handle = CreateWindow();
        try
        {
            manager = ManagerOf(Handle);
            manager.TargetRequested += OnTargetRequested;
        }
        catch
        {
            DestroyWindow(Handle);
            throw;
        }
    }

    /// <summary>Its window.</summary>
    public nint Handle { get; }

    /// <summary>
    /// Whether its window still exists. Another program may have closed it, as some do with every window of a process; a new sign is needed
    /// then.
    /// </summary>
    public bool Exists => IsWindow(Handle);

    /// <summary>Stands over a place, on top of everything, without taking the keyboard from anybody.</summary>
    /// <param name="area">The place, in pixels of the screen.</param>
    public void Cover(ScreenRect area)
    {
        stands = SetWindowPos(Handle, HWND_TOPMOST, area.Left, area.Top, area.Width, area.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        if (!stands)
        {
            AppLog.Warn($"The sign of a drop could not be put up (error {Marshal.GetLastPInvokeError()}).");
        }
    }

    /// <summary>Goes out of the way: from the moment this returns the mouse reaches what it stood over.</summary>
    public void Hide()
    {
        if (stands)
        {
            stands = false;
            _ = ShowWindow(Handle, SW_HIDE);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        manager.TargetRequested -= OnTargetRequested;
        DestroyWindow(Handle);
    }

    /// <summary>The cards came over it: names the words, and takes nothing (class remarks).</summary>
    /// <param name="dragInfo">The drag.</param>
    /// <param name="dragUIOverride">How it looks.</param>
    /// <returns>Nothing, at once.</returns>
    public IAsyncOperation<DataPackageOperation> EnterAsync(CoreDragInfo dragInfo, CoreDragUIOverride dragUIOverride)
    {
        try
        {
            dragUIOverride.Caption = words;
            dragUIOverride.IsCaptionVisible = true;

            // Of what a drag does, this one does nothing, and the glyph would be the "no".
            dragUIOverride.IsGlyphVisible = false;

            // The card would lie over the very text the user is aiming at.
            dragUIOverride.IsContentVisible = false;
        }
        catch (Exception ex)
        {
            // Without the words the paste still comes; Windows shows its "no" until then.
            AppLog.Warn($"The words of a drop could not be shown ({ex.GetType().Name} 0x{ex.HResult:X8}).");
        }

        return Nothing();
    }

    /// <summary>The cards moved over it.</summary>
    /// <param name="dragInfo">The drag.</param>
    /// <param name="dragUIOverride">How it looks; as said when they came.</param>
    /// <returns>Nothing, at once.</returns>
    public IAsyncOperation<DataPackageOperation> OverAsync(CoreDragInfo dragInfo, CoreDragUIOverride dragUIOverride) => Nothing();

    /// <summary>The cards went on, or were let go: for a target that takes nothing both look the same, and the panel tells them apart by the button.</summary>
    /// <param name="dragInfo">The drag.</param>
    /// <returns>Done, at once.</returns>
    public IAsyncAction LeaveAsync(CoreDragInfo dragInfo) => Task.CompletedTask.AsAsyncAction();

    /// <summary>Never asked of a target that takes nothing.</summary>
    /// <param name="dragInfo">The drag.</param>
    /// <returns>Nothing, at once.</returns>
    public IAsyncOperation<DataPackageOperation> DropAsync(CoreDragInfo dragInfo) => Nothing();

    /// <summary>The answer to everything.</summary>
    /// <returns>That no drop is taken.</returns>
    private static IAsyncOperation<DataPackageOperation> Nothing() => Task.FromResult(DataPackageOperation.None).AsAsyncOperation();

    /// <summary>A drag comes over the window, and Windows asks who deals with it.</summary>
    /// <param name="sender">The window's manager.</param>
    /// <param name="request">The question.</param>
    private void OnTargetRequested(CoreDragDropManager sender, CoreDropOperationTargetRequestedEventArgs request)
    {
        try
        {
            request.SetTarget(this);
        }
        catch (Exception ex)
        {
            // Nothing may leave a call of Windows'. Its "no" shows then, and the paste still comes.
            AppLog.Warn($"The sign of a drop could not answer for its place ({ex.GetType().Name} 0x{ex.HResult:X8}).");
        }
    }

    /// <summary>Makes the window: without a frame, never in front, never with the keyboard, and in no list of windows.</summary>
    /// <returns>Its handle.</returns>
    /// <exception cref="Win32Exception">Windows did not make it.</exception>
    private static nint CreateWindow()
    {
        nint module = GetModuleHandle(null);
        nint name = Marshal.StringToHGlobalUni(ClassName);
        try
        {
            // Windows' own procedure, by its address: no code of .NET runs for a message, so none can fail or be collected under the window.
            var description = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW"),
                hInstance = module,
                lpszClassName = name,
            };

            // Registered once for the process; the second sign finds the class there.
            if (RegisterClassEx(in description) == 0 && Marshal.GetLastPInvokeError() is var error && error != ErrorClassAlreadyExists)
            {
                throw new Win32Exception(error);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(name);
        }

        nint window = CreateWindowEx(
            WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST, ClassName, string.Empty, WS_POPUP, 0, 0, 1, 1, 0, 0, module, 0);
        if (window == 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        if (!SetLayeredWindowAttributes(window, 0, Unseen, LWA_ALPHA))
        {
            // It would be a black box over the user's field.
            var failure = new Win32Exception(Marshal.GetLastPInvokeError());
            DestroyWindow(window);
            throw failure;
        }

        return window;
    }

    /// <summary>What gives a window drop targets of the newer kind.</summary>
    /// <param name="window">A window of this thread.</param>
    /// <returns>The manager; the window's for as long as the window exists.</returns>
    /// <exception cref="COMException">Windows has none for it.</exception>
    private static CoreDragDropManager ManagerOf(nint window)
    {
        using var factory = WinRT.ActivationFactory.Get("Windows.ApplicationModel.DataTransfer.DragDrop.Core.CoreDragDropManager");
        nint interop = 0;
        nint found = 0;
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(factory.ThisPtr, in IID_IDragDropManagerInterop, out interop));

            // GetForWindow, its only method, after the six every WinRT interface begins with.
            var getForWindow = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)(*(nint**)interop)[6];
            fixed (Guid* wanted = &IID_ICoreDragDropManager)
            {
                Marshal.ThrowExceptionForHR(getForWindow(interop, window, wanted, &found));
            }

            return CoreDragDropManager.FromAbi(found);
        }
        finally
        {
            foreach (nint pointer in (ReadOnlySpan<nint>)[found, interop])
            {
                if (pointer != 0)
                {
                    Marshal.Release(pointer);
                }
            }
        }
    }

    /// <summary><c>ERROR_CLASS_ALREADY_EXISTS</c>.</summary>
    private const int ErrorClassAlreadyExists = 1410;
}
