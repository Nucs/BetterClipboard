using System.Diagnostics;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The guard that holds back the keys a person types while a paste keeps Ctrl down, and types them after it (CLAUDE.md §2.54):
/// which key events it holds, how it types them again, and — opt-in, since it hooks the session's keyboard — its hook.
/// </summary>
public sealed class PasteKeyGuardTests
{
    /// <summary>The variable that lets the tests install a real low-level keyboard hook outside CI.</summary>
    private const string HookTestsVariable = "BETTERCLIPBOARD_HOOK_TESTS";

    /// <summary>
    /// Key events and whether the guard holds them: every key but BetterClipboard's own injections and the guard's own
    /// replays — a remapper's or a macro's keys are held like the person's.
    /// </summary>
    public static TheoryData<uint, long, bool> Events => new()
    {
        // A key the person pressed.
        { 0u, 0L, true },

        // A key-up the person released.
        { NativeMethods.LLKHF_UP, 0L, true },

        // Not injected: whatever a device puts into its extra info, it is the person's key.
        { 0u, (long)KeyboardInput.OwnInjectionMarker, true },

        // Another program's key (a remapper, a macro).
        { NativeMethods.LLKHF_INJECTED, 0L, true },

        // BetterClipboard's own Ctrl, V, mask key and modifier releases.
        { NativeMethods.LLKHF_INJECTED, (long)KeyboardInput.OwnInjectionMarker, false },
        { NativeMethods.LLKHF_INJECTED | NativeMethods.LLKHF_UP, (long)KeyboardInput.OwnInjectionMarker, false },

        // The guard's own replays of held keys.
        { NativeMethods.LLKHF_INJECTED, (long)KeyboardInput.ReplayMarker, false },
    };

    /// <summary>Each event of <see cref="Events"/> is held or let pass as listed.</summary>
    /// <param name="flags">The event's <c>LLKHF_*</c> flags.</param>
    /// <param name="extraInfo">The event's extra info.</param>
    /// <param name="holds">Whether the guard must hold it back.</param>
    [Theory]
    [MemberData(nameof(Events))]
    public void Holds_EveryKeyButBetterClipboards(uint flags, long extraInfo, bool holds) =>
        Assert.Equal(holds, PasteKeyGuard.Holds(flags, (nint)extraInfo));

    /// <summary>
    /// Held keys are typed again in their order, and a key typed while they go in follows them in a second round — the
    /// person's order, whatever the timing.
    /// </summary>
    [Fact]
    public void Drain_TypesHeldKeysInOrder_ThenThoseTypedMeanwhile()
    {
        var held = new List<HeldKey> { Key(0x41), Key(0x41, up: true) };
        var batches = new List<HeldKey[]>();
        var release = PasteKeyGuard.Drain(held, batch =>
        {
            batches.Add([.. batch]);
            if (batches.Count == 1)
            {
                // The hook runs inside the injection: an Enter typed now is held, after the batch.
                held.Add(Key(0x0D));
            }

            return batch.Count;
        });

        Assert.Equal(2, batches.Count);
        Assert.Equal([Key(0x41), Key(0x41, up: true)], batches[0]);
        Assert.Equal([Key(0x0D)], batches[1]);
        Assert.Equal(new HeldKeysRelease(3, 3), release);
        Assert.Empty(held);
    }

    /// <summary>Keys Windows refused to type again (UIPI) are counted apart, and the list is empty afterwards anyway.</summary>
    [Fact]
    public void Drain_CountsKeysWindowsRefused()
    {
        var held = new List<HeldKey> { Key(0x41), Key(0x41, up: true) };
        Assert.Equal(new HeldKeysRelease(2, 0), PasteKeyGuard.Drain(held, _ => 0));
        Assert.Empty(held);

        // Nothing held: nothing is typed, not even an empty batch.
        int calls = 0;
        Assert.Equal(default, PasteKeyGuard.Drain(held, _ => ++calls));
        Assert.Equal(0, calls);
    }

    /// <summary>The left Windows key.</summary>
    private const uint Win = NativeMethods.VK_LWIN;

    /// <summary>The left Shift key.</summary>
    private const uint Shift = NativeMethods.VK_LSHIFT;

    /// <summary>
    /// Modifiers that were down before the keys were held back, the keys held since, the modifiers still down, and those to press again.
    /// Of a Win+V begun just before a paste the V came alone and stood in the document (15 of 15 in the QA of 2026-12-25).
    /// </summary>
    public static TheoryData<uint[], int[], uint[], uint[]> ModifiersBefore => new()
    {
        // The Win of a Win+V, let go after the V.
        { [Win], [0x56, -0x56, -(int)Win], [], [Win] },

        // Still held when the paste is over.
        { [Win, Shift], [0x56], [], [Win, Shift] },

        // Shift+Enter pastes as text: the two key-ups, and a letter typed after them, which is a small one.
        { [Shift], [-0x0D, -(int)Shift], [], [] },
        { [Shift], [-0x0D, -(int)Shift, 0x41, -0x41], [], [] },

        // Held on for a capital letter.
        { [Shift], [-0x0D, 0x41, -0x41, -(int)Shift], [], [Shift] },

        // The held key repeats, so its press is among the held ones already.
        { [Shift], [(int)Shift, 0x41], [], [] },

        // Nothing was typed with it; and the paste has not let go of it.
        { [Win], [], [], [] },
        { [Win], [0x56], [Win], [] },
        { [], [0x56], [], [] },
    };

    /// <summary>Each case of <see cref="ModifiersBefore"/>.</summary>
    /// <param name="before">The modifiers that were down.</param>
    /// <param name="held">The keys held back since, a key-up as a negative number.</param>
    /// <param name="down">The modifiers that are down all the same.</param>
    /// <param name="again">Those to press again, in this order.</param>
    [Theory]
    [MemberData(nameof(ModifiersBefore))]
    public void AModifierFromBefore_IsPressedAgain_ForTheKeysTypedWithIt(uint[] before, int[] held, uint[] down, uint[] again)
    {
        HeldKey[] were = [.. before.Select(key => Key(key))];
        HeldKey[] keys = [.. held.Select(key => Key((uint)Math.Abs(key), up: key < 0))];
        Assert.Equal(again, PasteKeyGuard.PressedBefore(were, keys, down.Contains).Select(key => key.VirtualKey));
    }

    /// <summary>
    /// What a paste lets go of before its Ctrl+V, on both sides of the keyboard: a key-up without a side is the left one's for Windows, and
    /// the right Shift of a Shift+Enter made Ctrl+Shift+V of it (found in the QA of 2026-12-25). The mask key goes first where the key-up
    /// alone would open Start or a menu.
    /// </summary>
    /// <param name="down">The keys that are down.</param>
    /// <param name="keys">The keys of the events, in their order.</param>
    [Theory]
    [InlineData(new uint[0], new uint[0])]
    [InlineData(new[] { NativeMethods.VK_RSHIFT }, new[] { NativeMethods.VK_RSHIFT })]
    [InlineData(new[] { NativeMethods.VK_LCONTROL, NativeMethods.VK_RCONTROL }, new[] { NativeMethods.VK_LCONTROL, NativeMethods.VK_RCONTROL })]
    [InlineData(new[] { NativeMethods.VK_RMENU }, new[] { (uint)KeyboardInput.MaskKey, (uint)KeyboardInput.MaskKey, NativeMethods.VK_RMENU })]
    [InlineData(new[] { NativeMethods.VK_LWIN, NativeMethods.VK_LSHIFT }, new[] { (uint)KeyboardInput.MaskKey, (uint)KeyboardInput.MaskKey, NativeMethods.VK_LSHIFT, NativeMethods.VK_LWIN })]
    public void ModifiersAreLetGoOf_OnBothSides(uint[] down, uint[] keys)
    {
        var events = KeyboardInput.ReleaseEvents(down.Contains);
        Assert.Equal(keys, events.Select(input => (uint)input.u.ki.wVk));

        // Key-ups of BetterClipboard's own, but for the press of the mask key; the right Ctrl, Alt and both Windows keys are extended ones.
        Assert.All(events, input => Assert.Equal(KeyboardInput.OwnInjectionMarker, input.u.ki.dwExtraInfo));
        Assert.All(events.Where(input => down.Contains(input.u.ki.wVk)), input => Assert.Equal(
            NativeMethods.KEYEVENTF_KEYUP | (input.u.ki.wVk is 0xA3 or 0xA5 or 0x5B or 0x5C ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0), input.u.ki.dwFlags));
    }

    /// <summary>
    /// Both together, with real keys: the right Ctrl is down, a paste begins and lets go of it, a key is pressed, and Ctrl comes up. The
    /// programs see that key between Ctrl's going down and its coming up. Opt-in outside CI, and with F24, which no program asks for.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task AChordBegunBeforeAPaste_ArrivesWhole()
    {
        SkipUnlessHooksAllowed();
        const uint f24 = 0x87;
        var seen = new List<(uint Key, bool Up)>();
        NativeMethods.HookProc record = Record;
        using var thread = new MessageWindowThread("BC-TEST keys seen", messageOnly: true);
        nint hook = await thread.InvokeAsync(() => NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_KEYBOARD_LL, Marshal.GetFunctionPointerForDelegate(record), NativeMethods.GetModuleHandle(null), 0));
        Assert.SkipUnless(hook != 0, "No low-level keyboard hook here (no interactive window station).");
        try
        {
            using var guard = new PasteKeyGuard();
            Press(NativeMethods.VK_RCONTROL, up: false);
            try
            {
                Assert.True(SpinWait.SpinUntil(() => FocuslessPanelInput.IsPhysicallyDown(NativeMethods.VK_RCONTROL), TimeSpan.FromSeconds(30)));
                Assert.True(await guard.EngageAsync());
                KeyboardInput.ReleaseModifiers();
                Assert.True(SpinWait.SpinUntil(() => !FocuslessPanelInput.IsPhysicallyDown(NativeMethods.VK_RCONTROL), TimeSpan.FromSeconds(30)), "The right Ctrl stayed down.");
                Press(f24, up: false);
                Press(f24, up: true);
            }
            finally
            {
                Press(NativeMethods.VK_RCONTROL, up: true);
            }

            Assert.True(SpinWait.SpinUntil(() => guard.KeysAt(ClickKeyChanges.Now) == (false, false), TimeSpan.FromSeconds(30)));
            Assert.Equal(new HeldKeysRelease(3, 3), await guard.ReleaseAsync());
            Assert.True(SpinWait.SpinUntil(() => !FocuslessPanelInput.IsPhysicallyDown(NativeMethods.VK_RCONTROL), TimeSpan.FromSeconds(30)));
        }
        finally
        {
            await thread.InvokeAsync(() => NativeMethods.UnhookWindowsHookEx(hook));
        }

        Assert.Equal([(NativeMethods.VK_RCONTROL, false), (f24, false), (f24, true), (NativeMethods.VK_RCONTROL, true)], seen);
        GC.KeepAlive(record);

        // Only what the guard types again.
        nint Record(int code, nint message, nint data)
        {
            var key = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(data);
            if (code >= 0 && (nint)key.dwExtraInfo == KeyboardInput.ReplayMarker)
            {
                seen.Add((key.vkCode, (key.flags & NativeMethods.LLKHF_UP) != 0));
            }

            return NativeMethods.CallNextHookEx(0, code, message, data);
        }

        // A key as the user's or another program's would come: without BetterClipboard's mark.
        static void Press(uint key, bool up)
        {
            uint flags = (up ? NativeMethods.KEYEVENTF_KEYUP : 0) | (key == NativeMethods.VK_RCONTROL ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0);
            NativeMethods.INPUT[] inputs = [new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                u = new NativeMethods.InputUnion { ki = new NativeMethods.KEYBDINPUT { wVk = (ushort)key, dwFlags = flags } },
            }];
            Assert.Equal(1u, NativeMethods.SendInput(1, inputs, Marshal.SizeOf<NativeMethods.INPUT>()));
        }
    }

    /// <summary>
    /// A held key is typed again as it was: its virtual key, scan code, key-up and extended flags — and a character another
    /// program typed as Unicode, as Unicode — each stamped as a replay, so the guard lets it pass.
    /// </summary>
    [Fact]
    public void ReplayEvents_KeepEachKeyAsItWas_MarkedAsReplays()
    {
        var keys = new[]
        {
            new HeldKey(0x58, 0x2D, 0),
            new HeldKey(0xA3, 0x1D, NativeMethods.LLKHF_EXTENDED | NativeMethods.LLKHF_UP),
            new HeldKey(NativeMethods.VK_PACKET, 0xE9, NativeMethods.LLKHF_INJECTED),
        };

        var events = KeyboardInput.ReplayEvents(keys);

        Assert.Equal(3, events.Length);
        Assert.All(events, input =>
        {
            Assert.Equal(NativeMethods.INPUT_KEYBOARD, input.type);
            Assert.Equal(KeyboardInput.ReplayMarker, input.u.ki.dwExtraInfo);
            Assert.False(PasteKeyGuard.Holds(NativeMethods.LLKHF_INJECTED, input.u.ki.dwExtraInfo));
        });

        // An x down.
        Assert.Equal((ushort)0x58, events[0].u.ki.wVk);
        Assert.Equal((ushort)0x2D, events[0].u.ki.wScan);
        Assert.Equal(0u, events[0].u.ki.dwFlags);

        // The right Ctrl up: an extended key.
        Assert.Equal((ushort)0xA3, events[1].u.ki.wVk);
        Assert.Equal(NativeMethods.KEYEVENTF_KEYUP | NativeMethods.KEYEVENTF_EXTENDEDKEY, events[1].u.ki.dwFlags);

        // An é another program typed as Unicode: no virtual key, the character in the scan code.
        Assert.Equal((ushort)0, events[2].u.ki.wVk);
        Assert.Equal((ushort)0xE9, events[2].u.ki.wScan);
        Assert.Equal(NativeMethods.KEYEVENTF_UNICODE, events[2].u.ki.dwFlags);
        Assert.Equal(0, KeyboardInput.TypeAgain([]));
    }

    /// <summary>
    /// The hook goes in with the first engagement and out with the last release, and a release with nothing engaged does
    /// nothing. Opt-in outside CI: it hooks the session's keyboard (keys typed meanwhile are held and typed again).
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task EngageAndRelease_InstallAndRemoveTheHook()
    {
        SkipUnlessHooksAllowed();
        using var guard = new PasteKeyGuard();
        Assert.SkipUnless(await guard.EngageAsync(), "No low-level keyboard hook here (no interactive window station).");
        Assert.True(guard.IsEngaged);

        // A second paste joins the engagement; the hook goes with the last release only.
        Assert.True(await guard.EngageAsync());
        Assert.Equal(default, await guard.ReleaseAsync());
        Assert.True(guard.IsEngaged);

        var release = await guard.ReleaseAsync();
        Assert.False(guard.IsEngaged);
        Assert.Equal(release.Held, release.Typed);
        Assert.Equal(default, await guard.ReleaseAsync());
    }

    /// <summary>
    /// An engagement nobody releases (a paste that died) ends by itself, so the guard cannot keep the keyboard. Opt-in outside
    /// CI: it hooks the session's keyboard for a moment.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Watchdog_ReleasesAnEngagementNobodyReleased()
    {
        SkipUnlessHooksAllowed();
        using var guard = new PasteKeyGuard(TimeSpan.FromMilliseconds(50));
        Assert.SkipUnless(await guard.EngageAsync(), "No low-level keyboard hook here (no interactive window station).");

        // Waited for by condition: the watchdog releases on the guard's own thread.
        Assert.True(SpinWait.SpinUntil(() => !guard.IsEngaged, TimeSpan.FromSeconds(30)), "The watchdog did not release the guard.");
        Assert.Equal(default, await guard.ReleaseAsync());
    }

    /// <summary>
    /// Several cards are pasted within one engagement (CLAUDE.md §2.94): every paste that joins starts its time anew, so what
    /// the user types comes after the last card however long they take. Once nobody joins any more it ends by itself all the
    /// same. Opt-in outside CI: it hooks the session's keyboard for some seconds.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task APasteThatJoins_KeepsTheEngagementAlive()
    {
        SkipUnlessHooksAllowed();
        var longest = TimeSpan.FromSeconds(1);
        using var guard = new PasteKeyGuard(longest);
        Assert.SkipUnless(await guard.EngageAsync(), "No low-level keyboard hook here (no interactive window station).");

        long start = Stopwatch.GetTimestamp();
        long joined = start;
        while (Stopwatch.GetElapsedTime(start) < longest * 2.5)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            await guard.EngageAsync();
            var gap = Stopwatch.GetElapsedTime(joined);
            joined = Stopwatch.GetTimestamp();
            await guard.ReleaseAsync();
            Assert.SkipUnless(gap < longest * 0.9, "This PC was too busy to join in time, which proves nothing.");
            Assert.True(guard.IsEngaged, "The guard let go between two pastes of one engagement.");
        }

        Assert.True(SpinWait.SpinUntil(() => !guard.IsEngaged, TimeSpan.FromSeconds(30)), "The watchdog did not release the guard.");
    }

    /// <summary>
    /// Skips a test that installs a real low-level keyboard hook unless it runs in CI or <see cref="HookTestsVariable"/> is 1:
    /// on a developer's PC it would hold the keys typed meanwhile.
    /// </summary>
    private static void SkipUnlessHooksAllowed() =>
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" || Environment.GetEnvironmentVariable(HookTestsVariable) == "1",
            $"Set {HookTestsVariable}=1 to install a real keyboard hook here (CI runs it).");

    /// <summary>A held key event.</summary>
    /// <param name="virtualKey">The virtual key.</param>
    /// <param name="up">Whether it is a key-up.</param>
    /// <returns>The event.</returns>
    private static HeldKey Key(uint virtualKey, bool up = false) => new(virtualKey, 0, up ? NativeMethods.LLKHF_UP : 0);
}
