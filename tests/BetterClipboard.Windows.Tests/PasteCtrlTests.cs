using System.Runtime.InteropServices;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The Ctrl a paste holds down is not the user's (<see cref="KeyboardInput.IsDownByTheUser(uint, Func{bool})"/>, CLAUDE.md §2.94):
/// a click on a card of the pinned panel meanwhile is a plain click. Alone with the other tests that send real keys.
/// </summary>
[Collection(PanelKeyboardHookCollection.Name)]
public sealed class PasteCtrlTests
{
    /// <summary>The Ctrl keys: the one without a side, the left and the right one.</summary>
    private static readonly uint[] CtrlKeys = [0x11, 0xA2, 0xA3];

    /// <summary>What the paste answers, one answer per question; the last one stays.</summary>
    private readonly Queue<bool> paste = new();

    /// <summary>
    /// With a paste's Ctrl down nobody holds Ctrl, also when the paste presses it or lets go of it between the questions. Without
    /// one the keyboard says how it is.
    /// </summary>
    [Fact]
    public void ThePastesCtrl_IsNotTheUsers()
    {
        foreach (uint key in CtrlKeys)
        {
            Assert.False(IsDown(key, down: true, true));
            Assert.False(IsDown(key, down: true, true, false));
            Assert.False(IsDown(key, down: true, false, true));
            Assert.True(IsDown(key, down: true, false));
            Assert.False(IsDown(key, down: false, false));
        }
    }

    /// <summary>Shift, Alt and the Windows key never belong to a paste, which lets go of them before its Ctrl+V.</summary>
    /// <param name="key">The key.</param>
    [Theory]
    [InlineData(0x10u)]
    [InlineData(0x12u)]
    [InlineData(0x5Bu)]
    public void OtherKeys_AreAskedAsTheyAre(uint key)
    {
        Assert.True(IsDown(key, down: true, true));
        Assert.False(IsDown(key, down: false, true));
    }

    /// <summary>
    /// The Ctrl+V waits for a program that has the clipboard open, as long as that takes but no longer than its patience, and at
    /// all only while somebody has: the everyday paste loses nothing.
    /// </summary>
    /// <param name="openFor">How long the clipboard stays open, in milliseconds; -1 for good.</param>
    /// <param name="waits">How long the paste waits.</param>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(35, 35)]
    [InlineData(-1, 250)]
    public void ThePaste_WaitsForAFreeClipboard(int openFor, int waits)
    {
        var waited = TimeSpan.Zero;
        PasteInjector.WaitForFreeClipboard(
            () => openFor < 0 || waited < TimeSpan.FromMilliseconds(openFor), () => waited, pause => waited += pause, TestContext.Current.CancellationToken);
        Assert.Equal(TimeSpan.FromMilliseconds(waits), waited);

        Assert.Throws<OperationCanceledException>(() => PasteInjector.WaitForFreeClipboard(() => true, () => TimeSpan.Zero, _ => { }, new CancellationToken(canceled: true)));
    }

    /// <summary>
    /// A paste says that it holds Ctrl from the moment it sends the V until Ctrl is up. Opt-in outside CI: real keys, a Ctrl+V
    /// that a hook of the test's own swallows before any window gets it.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task APaste_SaysWhenItHoldsCtrl()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" || Environment.GetEnvironmentVariable("BETTERCLIPBOARD_HOOK_TESTS") == "1",
            "Set BETTERCLIPBOARD_HOOK_TESTS=1 to send real keys here (CI runs it).");
        using var swallow = new KeySwallower();
        Assert.SkipUnless(await swallow.StartAsync(), "No low-level keyboard hook here (no interactive window station).");

        Assert.False(KeyboardInput.HoldsCtrl);
        try
        {
            Assert.True(KeyboardInput.SendCtrlVHoldingCtrl());
            Assert.True(KeyboardInput.HoldsCtrl);
            Assert.False(KeyboardInput.IsDownByTheUser(0x11, () => true));
        }
        finally
        {
            Assert.True(KeyboardInput.ReleaseCtrl());
        }

        Assert.False(KeyboardInput.HoldsCtrl);
        Assert.True(KeyboardInput.IsDownByTheUser(0x11, () => true));
        Assert.Equal(4, swallow.Swallowed);
    }

    /// <summary>Asks the rule.</summary>
    /// <param name="key">The key.</param>
    /// <param name="down">Whether it is down.</param>
    /// <param name="answers">What the paste answers, question after question.</param>
    /// <returns>Whether the user holds it.</returns>
    private bool IsDown(uint key, bool down, params bool[] answers)
    {
        paste.Clear();
        foreach (bool answer in answers)
        {
            paste.Enqueue(answer);
        }

        return KeyboardInput.IsDownByTheUser(key, () => down, () => paste.Count > 1 ? paste.Dequeue() : paste.Peek());
    }

    /// <summary>
    /// A keyboard hook that lets no key of BetterClipboard's own through: the test's Ctrl+V reaches no window of the desktop it
    /// runs on. The keys of others pass.
    /// </summary>
    private sealed class KeySwallower : IDisposable
    {
        /// <summary>The thread that owns the hook and pumps its messages.</summary>
        private readonly MessageWindowThread thread = new("BC-TEST keys", messageOnly: true);

        /// <summary>The hook's procedure, kept for as long as the hook is installed.</summary>
        private readonly NativeMethods.HookProc procedure;

        /// <summary>The hook, or 0.</summary>
        private nint hook;

        /// <summary>How many keys were swallowed.</summary>
        private int swallowed;

        /// <summary>Makes the hook's thread; nothing is hooked yet.</summary>
        public KeySwallower() => procedure = OnKey;

        /// <summary>How many keys were swallowed so far.</summary>
        public int Swallowed => Volatile.Read(ref swallowed);

        /// <summary>Installs the hook.</summary>
        /// <returns><see langword="false"/> when Windows allows none here.</returns>
        public Task<bool> StartAsync() => thread.InvokeAsync(() =>
        {
            hook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, Marshal.GetFunctionPointerForDelegate(procedure), NativeMethods.GetModuleHandle(null), 0);
            return hook != 0;
        });

        /// <summary>Removes the hook and ends its thread.</summary>
        public void Dispose()
        {
            thread.InvokeAsync(() => hook == 0 || NativeMethods.UnhookWindowsHookEx(hook)).Wait(TimeSpan.FromSeconds(5));
            thread.Dispose();
        }

        /// <summary>Swallows a key of BetterClipboard's own.</summary>
        /// <param name="code">The hook's code.</param>
        /// <param name="wParam">The message.</param>
        /// <param name="lParam">The key.</param>
        /// <returns>1 for a swallowed key, otherwise what the next hook says.</returns>
        private nint OnKey(int code, nint wParam, nint lParam)
        {
            if (code >= 0 && Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam).dwExtraInfo == (nuint)KeyboardInput.OwnInjectionMarker)
            {
                Interlocked.Increment(ref swallowed);
                return 1;
            }

            return NativeMethods.CallNextHookEx(hook, code, wParam, lParam);
        }
    }
}
