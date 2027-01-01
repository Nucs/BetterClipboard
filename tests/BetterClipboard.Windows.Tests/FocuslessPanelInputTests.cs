using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Runs alone: its tests install a real low-level keyboard hook that takes the session's keys for a moment, and inject keys
/// (F24, which no keyboard has, and the mask key), which a hook of another test running beside them would see.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PanelKeyboardHookCollection
{
    /// <summary>The collection's name.</summary>
    public const string Name = "Panel keyboard hook (takes the session's keys for a moment)";
}

/// <summary>
/// The panel that shows without taking the keyboard from the app the user types in (CLAUDE.md §2.59): which keys its hook
/// takes and which of them may type (<see cref="FocuslessKeyRules"/>), and — opt-in outside CI, since it takes the
/// session's keys — the hook itself (<see cref="FocuslessPanelInput"/>).
/// </summary>
[Collection(PanelKeyboardHookCollection.Name)]
public sealed class FocuslessPanelInputTests
{
    /// <summary>The variable that lets the tests install a real low-level keyboard hook outside CI.</summary>
    private const string HookTestsVariable = "BETTERCLIPBOARD_HOOK_TESTS";

    /// <summary>F24 (<c>VK_F24</c>): a key the panel takes, which no keyboard has and no app acts on when it passes.</summary>
    private const uint F24 = 0x87;

    /// <summary>The A key (<c>0x41</c>): with Ctrl, the panel's "select the whole search", or the app's "select all".</summary>
    private const uint KeyA = 0x41;

    /// <summary>
    /// The mask key, which the panel's hook always lets pass: typed after the keys under test, it shows that their fate is
    /// decided (low-level hooks see events in order), so a key that never reached the observer was taken.
    /// </summary>
    private const uint Sentinel = KeyboardInput.MaskKey;

    /// <summary>
    /// Keys, the modifiers held, and whether the panel takes the key-down: nearly everything, so that no key the user means for
    /// the panel lands in the control they want to paste into — but never the modifiers, anything with Win, Windows' own
    /// switches, the lock, media and input-method keys, or the mask key.
    /// </summary>
    public static TheoryData<uint, HotkeyModifiers, bool> Takes => new()
    {
        // Letters, digits, Enter, Tab, Delete, F5 (which would refresh File Explorer and end a rename), a Unicode character
        // another program typed (VK_PACKET), and the panel's own Alt shortcuts.
        { 0x41, HotkeyModifiers.None, true },
        { 0x41, HotkeyModifiers.Shift, true },
        { 0x41, HotkeyModifiers.Control, true },
        { 0x41, HotkeyModifiers.Control | HotkeyModifiers.Alt, true },
        { 0x37, HotkeyModifiers.None, true },
        { 0x0D, HotkeyModifiers.None, true },
        { 0x09, HotkeyModifiers.None, true },
        { 0x09, HotkeyModifiers.Shift, true },
        { 0x2E, HotkeyModifiers.None, true },
        { 0x08, HotkeyModifiers.Control, true },
        { 0x74, HotkeyModifiers.None, true },
        { 0x87, HotkeyModifiers.None, true },
        { FocuslessKeyRules.PacketKey, HotkeyModifiers.None, true },
        { 0x43, HotkeyModifiers.Alt, true },
        { 0x1B, HotkeyModifiers.None, true },
        { 0x1B, HotkeyModifiers.Shift, true },

        // The keys of selected cards (CLAUDE.md §2.94): Ctrl+Space; Shift with Up, Down, Page Up and Page Down, also with Ctrl;
        // Shift+Enter; Ctrl+C, Ctrl+P and Del. Let through, Ctrl+C would copy in the app and Shift+Down select its text.
        { 0x20, HotkeyModifiers.Control, true },
        { 0x26, HotkeyModifiers.Shift, true },
        { 0x28, HotkeyModifiers.Shift, true },
        { 0x21, HotkeyModifiers.Shift, true },
        { 0x22, HotkeyModifiers.Shift, true },
        { 0x28, HotkeyModifiers.Control | HotkeyModifiers.Shift, true },
        { 0x0D, HotkeyModifiers.Shift, true },
        { 0x0D, HotkeyModifiers.Control, true },
        { 0x43, HotkeyModifiers.Control, true },
        { 0x50, HotkeyModifiers.Control, true },
        { 0x2E, HotkeyModifiers.Shift, true },

        // Windows' switches: Alt+Tab (also Ctrl+Alt+Tab), Alt+Esc, Ctrl+Esc, Ctrl+Shift+Esc.
        { 0x09, HotkeyModifiers.Alt, false },
        { 0x09, HotkeyModifiers.Alt | HotkeyModifiers.Control, false },
        { 0x1B, HotkeyModifiers.Alt, false },
        { 0x1B, HotkeyModifiers.Control, false },
        { 0x1B, HotkeyModifiers.Control | HotkeyModifiers.Shift, false },

        // Anything with a Windows key held: Win+V is the panel's own shortcut, handled by its shortcut service.
        { 0x56, HotkeyModifiers.Win, false },
        { 0x44, HotkeyModifiers.Win | HotkeyModifiers.Shift, false },

        // The modifiers themselves, either side.
        { 0x10, HotkeyModifiers.None, false },
        { 0xA0, HotkeyModifiers.None, false },
        { 0xA3, HotkeyModifiers.Control, false },
        { 0xA5, HotkeyModifiers.Alt, false },
        { 0x5B, HotkeyModifiers.None, false },

        // Caps Lock, Num Lock, Scroll Lock, Print Screen, Sleep, browser, volume, media and launch keys.
        { 0x14, HotkeyModifiers.None, false },
        { 0x90, HotkeyModifiers.None, false },
        { 0x91, HotkeyModifiers.None, false },
        { 0x2C, HotkeyModifiers.None, false },
        { 0x5F, HotkeyModifiers.None, false },
        { 0xA6, HotkeyModifiers.None, false },
        { 0xAF, HotkeyModifiers.None, false },
        { 0xB3, HotkeyModifiers.None, false },
        { 0xB7, HotkeyModifiers.None, false },

        // Input-method keys (Kana/Hangul, Hanja/Kanji, Convert, a key an input method took, Hankaku/Zenkaku) and the mask key.
        { 0x15, HotkeyModifiers.None, false },
        { 0x19, HotkeyModifiers.None, false },
        { 0x1C, HotkeyModifiers.None, false },
        { 0xE5, HotkeyModifiers.None, false },
        { 0xF3, HotkeyModifiers.None, false },
        { KeyboardInput.MaskKey, HotkeyModifiers.None, false },
    };

    /// <summary>
    /// Keys, the modifiers held, whether the search is empty, and whether the panel takes the key-down (CLAUDE.md §2.74):
    /// Ctrl+A is the panel's while there is search text to select, and the app's while there is none; every other key is
    /// taken or let pass whatever the search holds.
    /// </summary>
    public static TheoryData<uint, HotkeyModifiers, bool, bool> TakesBySearch => new()
    {
        { 0x41, HotkeyModifiers.Control, false, true },
        { 0x41, HotkeyModifiers.Control, true, false },

        // Only Ctrl+A exactly: Ctrl+Shift+A, AltGr+A (Ctrl+Alt, which types a letter on some layouts), a plain A and Ctrl+B
        // stay the panel's with an empty search too.
        { 0x41, HotkeyModifiers.Control | HotkeyModifiers.Shift, true, true },
        { 0x41, HotkeyModifiers.Control | HotkeyModifiers.Alt, true, true },
        { 0x41, HotkeyModifiers.None, true, true },
        { 0x42, HotkeyModifiers.Control, true, true },

        // Win and the mask key pass whatever the search holds.
        { 0x41, HotkeyModifiers.Control | HotkeyModifiers.Win, false, false },
        { 0x41, HotkeyModifiers.Control | HotkeyModifiers.Win, true, false },
        { KeyboardInput.MaskKey, HotkeyModifiers.None, true, false },
    };

    /// <summary>Keys and modifiers, and whether they are Ctrl+A exactly (the panel's "select the whole search").</summary>
    public static TheoryData<uint, HotkeyModifiers, bool> SelectAlls => new()
    {
        { 0x41, HotkeyModifiers.Control, true },
        { 0x41, HotkeyModifiers.Control | HotkeyModifiers.Shift, false },
        { 0x41, HotkeyModifiers.Control | HotkeyModifiers.Alt, false },
        { 0x41, HotkeyModifiers.Control | HotkeyModifiers.Win, false },
        { 0x41, HotkeyModifiers.None, false },
        { 0x42, HotkeyModifiers.Control, false },
    };

    /// <summary>
    /// Keys, the modifiers held, and whether the layout is asked what they type: plain, with Shift, or with AltGr (Ctrl+Alt,
    /// which types € or @ on many layouts) — never with Ctrl alone, Alt alone or Win, which are shortcuts.
    /// </summary>
    public static TheoryData<uint, HotkeyModifiers, bool> Typing => new()
    {
        { 0x41, HotkeyModifiers.None, true },
        { 0x41, HotkeyModifiers.Shift, true },
        { 0x45, HotkeyModifiers.Control | HotkeyModifiers.Alt, true },
        { 0x45, HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, true },
        { 0x41, HotkeyModifiers.Control, false },
        { 0x41, HotkeyModifiers.Alt, false },
        { 0x41, HotkeyModifiers.Win, false },
        { 0x41, HotkeyModifiers.Control | HotkeyModifiers.Shift, false },

        // Enter may be asked: the layout answers a carriage return, which is not printable, so nothing is typed.
        { 0x0D, HotkeyModifiers.None, true },
        { 0x10, HotkeyModifiers.Shift, false },
        { 0x14, HotkeyModifiers.None, false },
        { KeyboardInput.MaskKey, HotkeyModifiers.None, false },
    };

    /// <summary>What a layout answered for a key, and the printable part the panel searches for (<see langword="null"/>: none).</summary>
    public static TheoryData<string, string?> Printables => new()
    {
        { "a", "a" },
        { "", null },
        { "\r", null },
        { "\u001B", null },
        { "\u0000", null },
        { "a\tb", "ab" },
        { "€", "€" },
        { "\U0001F600", "\U0001F600" },
        { "´x", "´x" },
    };

    /// <summary>The modifier keys are exactly Shift, Ctrl, Alt and the Windows keys, side-less or either side.</summary>
    [Fact]
    public void IsModifier_KnowsTheModifierKeys()
    {
        foreach (uint key in new uint[] { 0x10, 0x11, 0x12, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C })
        {
            Assert.True(FocuslessKeyRules.IsModifier(key), $"0x{key:X2} is a modifier.");
        }

        foreach (uint key in new uint[] { 0x41, 0x0D, 0x14, 0x5D, 0x9F, 0xA6, KeyboardInput.MaskKey })
        {
            Assert.False(FocuslessKeyRules.IsModifier(key), $"0x{key:X2} is not a modifier.");
        }
    }

    /// <summary>Which key-downs the panel takes from the app.</summary>
    /// <param name="virtualKey">The key.</param>
    /// <param name="held">The modifiers held.</param>
    /// <param name="expected">Whether the panel takes it.</param>
    [Theory]
    [MemberData(nameof(Takes))]
    public void Takes_NearlyEverything_ButWindowsKeys(uint virtualKey, HotkeyModifiers held, bool expected) =>
        Assert.Equal(expected, FocuslessKeyRules.Takes(virtualKey, held));

    /// <summary>Ctrl+A goes to the app while the search is empty, and is the panel's while it holds text.</summary>
    /// <param name="virtualKey">The key.</param>
    /// <param name="held">The modifiers held.</param>
    /// <param name="searchIsEmpty">Whether the search box is empty.</param>
    /// <param name="expected">Whether the panel takes it.</param>
    [Theory]
    [MemberData(nameof(TakesBySearch))]
    public void Takes_CtrlA_OnlyWithSearchText(uint virtualKey, HotkeyModifiers held, bool searchIsEmpty, bool expected) =>
        Assert.Equal(expected, FocuslessKeyRules.Takes(virtualKey, held, searchIsEmpty));

    /// <summary>The panel's "select the whole search" is Ctrl+A exactly.</summary>
    /// <param name="virtualKey">The key.</param>
    /// <param name="held">The modifiers held.</param>
    /// <param name="expected">Whether it selects the whole search.</param>
    [Theory]
    [MemberData(nameof(SelectAlls))]
    public void IsSelectAll_IsCtrlAExactly(uint virtualKey, HotkeyModifiers held, bool expected) =>
        Assert.Equal(expected, FocuslessKeyRules.IsSelectAll(virtualKey, held));

    /// <summary>Which taken keys the keyboard layout is asked to type.</summary>
    /// <param name="virtualKey">The key.</param>
    /// <param name="held">The modifiers held.</param>
    /// <param name="expected">Whether it may type.</param>
    [Theory]
    [MemberData(nameof(Typing))]
    public void MayType_PlainShiftOrAltGr(uint virtualKey, HotkeyModifiers held, bool expected) =>
        Assert.Equal(expected, FocuslessKeyRules.MayType(virtualKey, held));

    /// <summary>The printable part of what a key typed.</summary>
    /// <param name="typed">What the layout answered.</param>
    /// <param name="expected">The printable characters, or <see langword="null"/>.</param>
    [Theory]
    [MemberData(nameof(Printables))]
    public void Printable_LeavesControlCharactersOut(string typed, string? expected) =>
        Assert.Equal(expected, FocuslessKeyRules.Printable(typed));

    /// <summary>
    /// A modifier down while the hook is installed can be released on the previous chain. Use Ctrl and the
    /// paste helper's tagged release to put Windows in exactly that state without opening the Start menu.
    /// The hook ignores its own injection, so its first observed event is the F24 press.
    /// </summary>
    /// <param name="released">Whether the modifier went up unseen before the first key.</param>
    /// <returns>A task completing when the first key has passed through the real hook chain.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstPanelKey_UsesModifiersAtHandoff(bool released)
    {
        SkipUnlessHooksAllowed();
        using var observer = await KeyObserver.StartAsync(F24);
        Assert.SkipUnless(observer is not null, "No interactive keyboard hook.");
        var keys = new ConcurrentQueue<PanelKey>();
        using var input = new FocuslessPanelInput(keys.Enqueue, (_, _) => { });
        Type(NativeMethods.VK_LCONTROL, up: false);
        try
        {
            Assert.True(SpinWait.SpinUntil(() => FocuslessPanelInput.IsPhysicallyDown(NativeMethods.VK_LCONTROL), 3000));
            Assert.True(await input.EngageAsync(0, 0));
            if (released)
            {
                Assert.True(KeyboardInput.ReleaseCtrl());
                Assert.True(SpinWait.SpinUntil(() => !FocuslessPanelInput.IsPhysicallyDown(NativeMethods.VK_LCONTROL), 3000));
            }

            Type(F24, up: false);
            Type(F24, up: true);
            Type(Sentinel, up: false);
            Type(Sentinel, up: true);
            Assert.True(observer.WaitFor(Sentinel, up: true, count: 1));
            var key = Assert.Single(keys);
            Assert.Equal(F24, key.VirtualKey);
            Assert.Equal(released ? HotkeyModifiers.None : HotkeyModifiers.Control, key.Modifiers);
        }
        finally
        {
            Type(NativeMethods.VK_LCONTROL, up: true);
        }
    }

    /// <summary>
    /// The panel can take its keys while a paste holds its own Ctrl down, for cards picked in a pinned panel while the last ones still
    /// go in (CLAUDE.md §2.94). That Ctrl is not the user's, or the letters of a search would count as Ctrl+letter from then on; the
    /// one the user holds, which the paste's guard keeps from everybody else, is theirs, until they let go of it. Opt-in outside CI:
    /// it takes the session's keys for a moment, and the V of the paste's Ctrl+V is swallowed before a window gets it.
    /// </summary>
    /// <param name="usersToo">Whether the user holds a Ctrl of their own.</param>
    /// <returns>A task completing when the keys have passed through the real hook chain.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstPanelKey_KnowsWhoseCtrlItIs_DuringAPaste(bool usersToo)
    {
        SkipUnlessHooksAllowed();
        const uint letterV = 0x56;
        using var observer = await KeyObserver.StartAsync(F24, letterV);
        Assert.SkipUnless(observer is not null, "No interactive keyboard hook.");
        var guard = PasteKeyGuard.TryGetShared();
        Assert.SkipUnless(guard is not null && await guard.EngageAsync(), "No low-level keyboard hook here (no interactive window station).");
        var keys = new ConcurrentQueue<PanelKey>();
        using var input = new FocuslessPanelInput(keys.Enqueue, (_, _) => { });
        try
        {
            if (usersToo)
            {
                TypeAsTheUser(NativeMethods.VK_RCONTROL, up: false);
                Assert.True(SpinWait.SpinUntil(() => PasteKeyGuard.SidesHeldNow is { RightCtrl: true }, 3000));
            }

            Assert.True(KeyboardInput.SendCtrlVHoldingCtrl());
            Assert.True(SpinWait.SpinUntil(() => FocuslessPanelInput.IsPhysicallyDown(NativeMethods.VK_LCONTROL), 3000));
            Assert.True(await input.EngageAsync(0, 0));
            Type(F24, up: false);
            Type(F24, up: true);
            Assert.True(KeyboardInput.ReleaseCtrl());
            TypeAsTheUser(NativeMethods.VK_RCONTROL, up: true);
            Type(F24, up: false);
            Type(F24, up: true);
            Assert.True(SpinWait.SpinUntil(() => keys.Count == 2, 3000), $"The panel got {keys.Count} keys, not 2.");
            Assert.Equal([usersToo ? HotkeyModifiers.Control : HotkeyModifiers.None, HotkeyModifiers.None], keys.Select(key => key.Modifiers));
        }
        finally
        {
            KeyboardInput.ReleaseCtrl();
            await input.DisengageAsync();
            await guard.ReleaseAsync();
        }

        Assert.Null(PasteKeyGuard.SidesHeldNow);

        // Without the mark of the guard's own replays, which it lets pass.
        static void TypeAsTheUser(uint virtualKey, bool up) => Assert.Equal(1u, NativeMethods.SendInput(
            1,
            [new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                u = new NativeMethods.InputUnion
                {
                    ki = new NativeMethods.KEYBDINPUT { wVk = (ushort)virtualKey, dwFlags = NativeMethods.KEYEVENTF_EXTENDEDKEY | (up ? NativeMethods.KEYEVENTF_KEYUP : 0) },
                },
            }],
            Marshal.SizeOf<NativeMethods.INPUT>()));
    }

    /// <summary>
    /// Recreate the two-hook Win+V handoff with F24 as a harmless stand-in for the held main key.
    /// Its repeat after the modifiers are released must not type into search or strand its key-up.
    /// </summary>
    /// <returns>A task completing once both separate presses have fired.</returns>
    [Fact]
    public async Task HeldShortcut_RepeatThroughTheNewPanelHook_DoesNotSuppressNextSummon()
    {
        SkipUnlessHooksAllowed();
        using var observer = await KeyObserver.StartAsync(F24);
        Assert.SkipUnless(observer is not null, "No interactive keyboard hook.");
        using var shortcuts = new HotkeyService();
        var presses = new SemaphoreSlim(0);
        shortcuts.Pressed += (_, _) => presses.Release();
        await shortcuts.HoldWithHookAsync([new HotkeyGesture(HotkeyModifiers.None, F24)]);
        var keys = new ConcurrentQueue<PanelKey>();
        using var input = new FocuslessPanelInput(keys.Enqueue, (_, _) => { });
        var cancellation = TestContext.Current.CancellationToken;
        Type(F24, up: false);
        try
        {
            Assert.True(await presses.WaitAsync(TimeSpan.FromSeconds(3), cancellation));
            Assert.True(await input.EngageAsync(0, 0, shortcutService: shortcuts));
            Type(F24, up: false);
        }
        finally
        {
            Type(F24, up: true);
        }

        Type(Sentinel, up: false);
        Type(Sentinel, up: true);
        Assert.True(observer.WaitFor(Sentinel, up: true, count: 1));
        Assert.DoesNotContain(keys, key => key.VirtualKey == F24);
        Assert.False(shortcuts.OwnsPress(F24));
        await input.DisengageAsync();
        Type(F24, up: false);
        Type(F24, up: true);
        Assert.True(await presses.WaitAsync(TimeSpan.FromSeconds(3), cancellation));
        Assert.Equal(0, observer.Count(F24, up: true));
    }

    /// <summary>
    /// While engaged, the hook takes a key the panel acts on, with its key-up, and hands the key-down over once, numbered;
    /// stopped, it lets keys pass to the app again. Opt-in outside CI: it takes the session's keys for a moment.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Engaged_TakesTheKeyWithItsKeyUp_AndStoppedLetsKeysPass()
    {
        SkipUnlessHooksAllowed();

        // Installed first, so Windows calls it after the panel's hook: it sees only what the panel's hook let pass.
        using var observer = await KeyObserver.StartAsync();
        Assert.SkipUnless(observer is not null, "No low-level keyboard hook here (no interactive window station).");
        var keys = new ConcurrentQueue<PanelKey>();
        using var input = new FocuslessPanelInput(keys.Enqueue, (_, _) => { });
        Assert.SkipUnless(await input.EngageAsync(0, 0), "No low-level keyboard hook here (no interactive window station).");
        Assert.True(input.IsEngaged);
        Assert.True(input.IsTaking);

        Type(F24, up: false);
        Type(F24, up: true);
        Type(Sentinel, up: false);
        Type(Sentinel, up: true);
        Assert.True(observer.WaitFor(Sentinel, up: true, count: 1), "The sentinel key never reached the observer.");
        Assert.Equal(0, observer.Count(F24, up: false));
        Assert.Equal(0, observer.Count(F24, up: true));
        var key = Assert.Single(keys);
        Assert.Equal(F24, key.VirtualKey);
        Assert.False(key.IsRepeat);
        Assert.Null(key.Text);
        Assert.Equal(1, key.Sequence);
        input.Acknowledge(key.Sequence);

        // Stopped: the same key reaches the app, both halves, and nothing more is handed to the panel.
        input.StopTaking();
        Assert.False(input.IsTaking);
        Type(F24, up: false);
        Type(F24, up: true);
        Type(Sentinel, up: false);
        Type(Sentinel, up: true);
        Assert.True(observer.WaitFor(Sentinel, up: true, count: 2), "The second sentinel never reached the observer.");
        Assert.Equal(1, observer.Count(F24, up: false));
        Assert.Equal(1, observer.Count(F24, up: true));
        Assert.Single(keys);
    }

    /// <summary>
    /// While the panel is out of sight, because cards dragged out of it were let go and a program still works on them (CLAUDE.md §2.95), what is typed reaches the app.
    /// The key-up of a key taken before is still the panel's, its keys come to it again afterwards, and a new use of it begins with them. Opt-in outside CI: it takes
    /// the session's keys for a moment.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task WhileThePanelIsOutOfSight_KeysReachTheApp()
    {
        SkipUnlessHooksAllowed();
        using var observer = await KeyObserver.StartAsync();
        Assert.SkipUnless(observer is not null, "No low-level keyboard hook here (no interactive window station).");
        var keys = new ConcurrentQueue<PanelKey>();
        using var input = new FocuslessPanelInput(keys.Enqueue, (_, _) => { });
        Assert.SkipUnless(await input.EngageAsync(0, 0), "No low-level keyboard hook here (no interactive window station).");

        // Down in the panel's time, up while it is out of sight.
        Type(F24, up: false);
        Assert.True(SpinWait.SpinUntil(() => !keys.IsEmpty, TimeSpan.FromSeconds(5)), "The panel never got its key.");
        input.LetsKeysPass = true;
        Type(F24, up: true);
        Type(Sentinel, up: false);
        Type(Sentinel, up: true);
        Assert.True(observer.WaitFor(Sentinel, up: true, count: 1), "The sentinel key never reached the observer.");
        Assert.Equal(0, observer.Count(F24, up: true));

        // It still counts as the one that has the keys: the shortcut and the header ask for that.
        Assert.True(input.IsTaking);
        Type(F24, up: false);
        Type(F24, up: true);
        Type(Sentinel, up: false);
        Type(Sentinel, up: true);
        Assert.True(observer.WaitFor(Sentinel, up: true, count: 2), "The second sentinel never reached the observer.");
        Assert.Equal((1, 1), (observer.Count(F24, up: false), observer.Count(F24, up: true)));
        Assert.Single(keys);

        input.LetsKeysPass = false;
        Type(F24, up: false);
        Type(F24, up: true);
        Type(Sentinel, up: false);
        Type(Sentinel, up: true);
        Assert.True(observer.WaitFor(Sentinel, up: true, count: 3), "The third sentinel never reached the observer.");
        Assert.Equal((1, 1), (observer.Count(F24, up: false), observer.Count(F24, up: true)));
        Assert.Equal(2, keys.Count);

        input.LetsKeysPass = true;
        Assert.True(await input.EngageAsync(0, 0));
        Assert.False(input.LetsKeysPass);
    }

    /// <summary>
    /// The hook notes when Ctrl goes down and up, for the clicks a busy panel gets to later (CLAUDE.md §2.94): a moment while it
    /// was down is told right although it is up by now, a repeat of the held key changes nothing, and Shift did nothing. Opt-in
    /// outside CI: it takes the session's keys for a moment.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Engaged_NotesCtrl_ForAClickHandledLater()
    {
        SkipUnlessHooksAllowed();

        // Installed first, so it sees an event after the panel's hook has noted it.
        using var observer = await KeyObserver.StartAsync();
        Assert.SkipUnless(observer is not null, "No low-level keyboard hook here (no interactive window station).");
        using var input = new FocuslessPanelInput(_ => { }, (_, _) => { });
        var changes = new ClickKeyChanges();
        Assert.SkipUnless(await input.EngageAsync(0, 0, clickKeyChanges: changes), "No low-level keyboard hook here (no interactive window station).");

        long before = ClickKeyChanges.Now;
        long held;
        Type(NativeMethods.VK_LCONTROL, up: false);
        try
        {
            Assert.True(observer.WaitFor(NativeMethods.VK_LCONTROL, up: false, count: 1), "Ctrl never reached the observer.");
            held = ClickKeyChanges.Now;
            Type(NativeMethods.VK_LCONTROL, up: false);
            Assert.True(observer.WaitFor(NativeMethods.VK_LCONTROL, up: false, count: 2), "Ctrl's repeat never reached the observer.");
        }
        finally
        {
            Type(NativeMethods.VK_LCONTROL, up: true);
        }

        Assert.True(observer.WaitFor(NativeMethods.VK_LCONTROL, up: true, count: 1), "Ctrl's release never reached the observer.");
        Assert.False(changes.WasHeld(ClickKey.Ctrl, before, heldNow: false));
        Assert.True(changes.WasHeld(ClickKey.Ctrl, held, heldNow: false));
        Assert.False(changes.WasHeld(ClickKey.Ctrl, ClickKeyChanges.Now, heldNow: false));
        Assert.False(changes.WasHeld(ClickKey.Shift, held, heldNow: false));
    }

    /// <summary>
    /// Raw key events as the watch of a pinned panel gets them (<c>RI_KEY_*</c>: 1 for up, 2 for the extended key): the virtual key,
    /// the scan code, the flags, and what they say.
    /// </summary>
    public static TheoryData<int, int, int, ClickKey?, bool> RawKeys => new()
    {
        // The left and the right Ctrl, down and up.
        { 0x11, 0x1D, 0, ClickKey.Ctrl, false },
        { 0x11, 0x1D, 1, ClickKey.Ctrl, false },
        { 0x11, 0x1D, 2, ClickKey.Ctrl, true },
        { 0x11, 0x1D, 3, ClickKey.Ctrl, true },

        // The left and the right Shift; an injected one comes without a scan code.
        { 0x10, 0x2A, 0, ClickKey.Shift, false },
        { 0x10, 0x36, 1, ClickKey.Shift, true },
        { 0x10, 0, 0, ClickKey.Shift, false },

        // Nothing else is looked at: a letter, Alt, the numpad's keys that fake a Shift.
        { 0x41, 0x1E, 0, null, false },
        { 0x12, 0x38, 2, null, false },
        { 0xFF, 0x2A, 2, null, false },
    };

    /// <summary>Of all keys only Ctrl and Shift mean something to the watch, each with its side.</summary>
    /// <param name="virtualKey">The virtual key.</param>
    /// <param name="scanCode">The scan code.</param>
    /// <param name="flags">The flags.</param>
    /// <param name="key">The key, or <see langword="null"/> for one that is passed over.</param>
    /// <param name="isRight">Its side.</param>
    [Theory]
    [MemberData(nameof(RawKeys))]
    public void Watch_LooksAtCtrlAndShiftOnly(int virtualKey, int scanCode, int flags, ClickKey? key, bool isRight) =>
        Assert.Equal(key is { } which ? (which, isRight) : null, ClickKeyWatch.KeyOf((ushort)virtualKey, (ushort)scanCode, (ushort)flags));

    /// <summary>
    /// A pinned panel that has left its keys to the app still learns when Ctrl and Shift go down and up, without a hook in the way of
    /// what is typed there; the Ctrl of a paste is not the user's, and one side going up lets nothing go while the other is down. It
    /// ends with the next engagement and with the panel. Opt-in outside CI: real keys, of which the V of a paste is swallowed.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task DisengagedForAPinnedPanel_StillNotesCtrlAndShift()
    {
        SkipUnlessHooksAllowed();
        const uint letterV = 0x56;
        using var observer = await KeyObserver.StartAsync(letterV);
        Assert.SkipUnless(observer is not null, "No interactive keyboard hook.");
        using var input = new FocuslessPanelInput(_ => { }, (_, _) => { });
        var changes = new ClickKeyChanges();
        Assert.True(await input.EngageAsync(0, 0, clickKeyChanges: changes));
        Assert.False(input.NotesClickKeysWithoutHook);
        await input.DisengageAsync(notesClickKeys: true);
        Assert.False(input.IsEngaged);
        Assert.SkipUnless(input.NotesClickKeysWithoutHook, "Windows sends no raw input here.");

        // The paste's own Ctrl first. The user's Shift behind it says when the watch has seen both: events come in their order.
        long before = ClickKeyChanges.Now;
        Assert.True(KeyboardInput.SendCtrlVHoldingCtrl());
        Assert.True(KeyboardInput.ReleaseCtrl());
        Type(NativeMethods.VK_LSHIFT, up: false);
        try
        {
            WaitFor(() => !changes.WasHeld(ClickKey.Shift, before, heldNow: true), "Shift down");
        }
        finally
        {
            Type(NativeMethods.VK_LSHIFT, up: true);
        }

        Assert.True(changes.WasHeld(ClickKey.Ctrl, before, heldNow: true), "The paste's Ctrl was noted as the user's.");

        long pressed = ClickKeyChanges.Now;
        Type(NativeMethods.VK_LCONTROL, up: false);
        WaitFor(() => !changes.WasHeld(ClickKey.Ctrl, pressed, heldNow: true), "Ctrl down");
        long clicked = ClickKeyChanges.Now;
        Type(NativeMethods.VK_RCONTROL, up: false);
        Type(NativeMethods.VK_RCONTROL, up: true);
        Type(NativeMethods.VK_LCONTROL, up: true);
        WaitFor(() => changes.WasHeld(ClickKey.Ctrl, clicked, heldNow: false), "Ctrl up");
        Assert.False(changes.WasHeld(ClickKey.Ctrl, pressed, heldNow: false));
        Assert.False(changes.WasHeld(ClickKey.Ctrl, ClickKeyChanges.Now, heldNow: false));

        // The hook notes them again, and the panel's end ends it for good.
        Assert.True(await input.EngageAsync(0, 0, clickKeyChanges: changes));
        Assert.False(input.NotesClickKeysWithoutHook);
        await input.DisengageAsync(notesClickKeys: true);
        Assert.True(input.NotesClickKeysWithoutHook);
        await input.DisengageAsync();
        Assert.False(input.NotesClickKeysWithoutHook);
        await input.DisengageAsync(notesClickKeys: true);
        Assert.False(input.NotesClickKeysWithoutHook, "There was no engagement whose notes could go on.");

        static void WaitFor(Func<bool> condition, string what) => Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(20)), $"{what} was never noted.");
    }

    /// <summary>
    /// The key-up of a key the panel took is taken too after taking stopped, and disengaging waits for it before the hooks go:
    /// the app never sees half a key. Opt-in outside CI: it takes the session's keys for a moment.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Disengage_WaitsForTheKeyUpOfATakenKey_AndTakesIt()
    {
        SkipUnlessHooksAllowed();
        using var observer = await KeyObserver.StartAsync();
        Assert.SkipUnless(observer is not null, "No low-level keyboard hook here (no interactive window station).");
        var keys = new ConcurrentQueue<PanelKey>();
        using var input = new FocuslessPanelInput(keys.Enqueue, (_, _) => { });
        Assert.SkipUnless(await input.EngageAsync(0, 0), "No low-level keyboard hook here (no interactive window station).");

        Type(F24, up: false);
        Assert.True(SpinWait.SpinUntil(() => !keys.IsEmpty, TimeSpan.FromSeconds(10)), "The panel was never handed F24.");

        // The panel goes away while F24 is still down: taking stops at once, the hooks stay for its key-up. Held a little longer,
        // the key repeats: that is still the press the panel took, and Windows must not think it went down, for it would never
        // hear that it came up (found in the QA of 2026-12-25 with a held Del and its question).
        var disengaging = input.DisengageAsync();
        Assert.False(input.IsTaking);
        Type(F24, up: false);
        Type(F24, up: false);
        Type(F24, up: true);
        await disengaging;
        Assert.False(input.IsEngaged);
        Assert.Single(keys);
        Assert.False(FocuslessPanelInput.IsPhysicallyDown(F24));

        Type(Sentinel, up: false);
        Type(Sentinel, up: true);
        Assert.True(observer.WaitFor(Sentinel, up: true, count: 1), "The sentinel key never reached the observer.");
        Assert.Equal(0, observer.Count(F24, up: false));
        Assert.Equal(0, observer.Count(F24, up: true));
    }

    /// <summary>
    /// A key knows of the click on the panel that was made before it, whichever the panel comes to first, and a click elsewhere is
    /// none (<see cref="PanelKey.AfterClick"/>). Opt-in outside CI: it clicks on a small window of its own and takes the session's
    /// keys for a moment.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task AKey_KnowsOfTheClickBeforeIt()
    {
        SkipUnlessHooksAllowed();
        using var window = new MessageWindowThread("BC-TEST clicked panel", messageOnly: false);
        nint panel = await window.InvokeAsync(() =>
        {
            // Shown first and then put above all others, which Windows ignored in one call; never the active window (SWP_SHOWWINDOW,
            // SWP_NOACTIVATE, SWP_NOSIZE and SWP_NOMOVE).
            Assert.True(SetWindowPos(window.Handle, 0, 40, 40, 200, 120, 0x0040 | 0x0010));
            Assert.True(SetWindowPos(window.Handle, -1, 0, 0, 0, 0, 0x0010 | 0x0001 | 0x0002));
            return window.Handle;
        });
        var keys = new ConcurrentQueue<PanelKey>();
        using var input = new FocuslessPanelInput(keys.Enqueue, (_, _) => { });
        Assert.SkipUnless(await input.EngageAsync(panel, 0), "No low-level keyboard hook here (no interactive window station).");
        Assert.SkipUnless(NativeMethods.GetCursorPos(out var before), "No mouse here (no interactive window station).");
        try
        {
            Assert.Equal(0, (await TypeF24Async()).AfterClick);

            Assert.True(SetCursorPos(140, 100));
            Assert.True(NativeMethods.GetCursorPos(out var place));
            Assert.SkipUnless(NativeMethods.WindowFromPoint(place) == panel, "Another window lies over the test's own: a click would go there.");
            long start = ClickKeyChanges.Now;
            Click();
            long clicked = ClickKeyChanges.Now;
            var behind = await TypeF24Async();
            Assert.InRange(behind.AfterClick, start, clicked + 1_000_000);

            // The next key knows of the same click: whether it is dealt with by then, the panel knows.
            Assert.Equal(behind.AfterClick, (await TypeF24Async()).AfterClick);
        }
        finally
        {
            SetCursorPos(before.X, before.Y);
        }

        async Task<PanelKey> TypeF24Async()
        {
            int had = keys.Count;
            Type(F24, up: false);
            Type(F24, up: true);
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
            while (keys.Count == had && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5, TestContext.Current.CancellationToken);
            }

            Assert.Equal(had + 1, keys.Count);
            var key = keys.Last();
            input.Acknowledge(key.Sequence);
            return key;
        }

        // As the user's hand would: the button that clicks, down and up.
        static void Click() => Assert.Equal(2u, NativeMethods.SendInput(2, [Button(0x0002), Button(0x0004)], Marshal.SizeOf<NativeMethods.INPUT>()));

        static NativeMethods.INPUT Button(uint flags) => new()
        {
            type = NativeMethods.INPUT_MOUSE,
            u = new NativeMethods.InputUnion { mi = new NativeMethods.MOUSEINPUT { dwFlags = flags } },
        };
    }

    /// <summary>
    /// A panel whose thread takes none of the keys it was handed for <see cref="FocuslessPanelInput.UnresponsiveAfter"/> loses
    /// them: the next key reaches the app, the panel is told why, and the hook stops taking keys. Opt-in outside CI: it takes
    /// the session's keys for about two seconds.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task APanelThatDoesNotAnswer_GetsNoMoreKeys()
    {
        SkipUnlessHooksAllowed();
        using var observer = await KeyObserver.StartAsync();
        Assert.SkipUnless(observer is not null, "No low-level keyboard hook here (no interactive window station).");
        var keys = new ConcurrentQueue<PanelKey>();
        var leaves = new ConcurrentQueue<FocuslessLeave>();
        using var input = new FocuslessPanelInput(keys.Enqueue, (leave, _) => leaves.Enqueue(leave));
        Assert.SkipUnless(await input.EngageAsync(0, 0), "No low-level keyboard hook here (no interactive window station).");

        // F24 now and then, never acknowledged, until the hook gives up on the panel (or a generous deadline passes).
        var deadline = DateTime.UtcNow + FocuslessPanelInput.UnresponsiveAfter + TimeSpan.FromSeconds(13);
        while (!leaves.Contains(FocuslessLeave.Unresponsive) && DateTime.UtcNow < deadline)
        {
            Type(F24, up: false);
            Type(F24, up: true);
            await Task.Delay(100);
        }

        Assert.Contains(FocuslessLeave.Unresponsive, leaves);
        Assert.False(input.IsTaking);
        Assert.NotEmpty(keys);

        // The key that found the panel unresponsive went on to the app.
        Type(Sentinel, up: false);
        Type(Sentinel, up: true);
        Assert.True(observer.WaitFor(Sentinel, up: true, count: 1), "The sentinel key never reached the observer.");
        Assert.True(observer.Count(F24, up: false) >= 1, "No F24 reached the app after the panel stopped answering.");
    }

    /// <summary>
    /// Ctrl+A through the real hook (CLAUDE.md §2.74): taken and handed to the panel while the search holds text; let pass to
    /// the app while it is empty; and taken again while a key the panel was handed is not acknowledged yet, since that key
    /// may be the letter that makes the search non-empty. The observer swallows Ctrl and A after the panel's hook, so the
    /// Ctrl+A that passes never reaches the window in front. Opt-in outside CI: it takes the session's keys for a moment.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task CtrlA_IsThePanelsOnlyWhileTheSearchHoldsText()
    {
        SkipUnlessHooksAllowed();
        using var observer = await KeyObserver.StartAsync(NativeMethods.VK_LCONTROL, KeyA);
        Assert.SkipUnless(observer is not null, "No low-level keyboard hook here (no interactive window station).");
        var keys = new ConcurrentQueue<PanelKey>();
        using var input = new FocuslessPanelInput(keys.Enqueue, (_, _) => { });
        Assert.SkipUnless(await input.EngageAsync(0, 0), "No low-level keyboard hook here (no interactive window station).");
        try
        {
            // Text in the search: the panel takes Ctrl+A, both halves, and is handed it as Ctrl+A that types nothing.
            input.SearchIsEmpty = false;
            TypeCtrlA();
            Assert.True(observer.WaitFor(Sentinel, up: true, count: 1), "The first sentinel never reached the observer.");
            Assert.Equal(0, observer.Count(KeyA, up: false));
            Assert.Equal(0, observer.Count(KeyA, up: true));
            var key = Assert.Single(keys);
            Assert.Equal(KeyA, key.VirtualKey);
            Assert.Equal(HotkeyModifiers.Control, key.Modifiers);
            Assert.Null(key.Text);
            input.Acknowledge(key.Sequence);

            // An empty search, every key acknowledged: Ctrl+A goes on to the app (here, the observer), both halves.
            input.SearchIsEmpty = true;
            TypeCtrlA();
            Assert.True(observer.WaitFor(Sentinel, up: true, count: 2), "The second sentinel never reached the observer.");
            Assert.Equal(1, observer.Count(KeyA, up: false));
            Assert.Equal(1, observer.Count(KeyA, up: true));
            Assert.Single(keys);

            // An empty search, but a key the panel was handed is still unanswered: Ctrl+A is the panel's again.
            Type(F24, up: false);
            Type(F24, up: true);
            TypeCtrlA();
            Assert.True(observer.WaitFor(Sentinel, up: true, count: 3), "The third sentinel never reached the observer.");
            Assert.Equal(1, observer.Count(KeyA, up: false));
            Assert.Equal(3, keys.Count);
        }
        finally
        {
            // Ctrl never stays down for the panel's hook, whatever failed above.
            Type(NativeMethods.VK_LCONTROL, up: true);
        }
    }

    /// <summary>
    /// An engaged input that nothing refers to any more keeps its hooks working through a full garbage collection and still
    /// takes a key afterwards: its hook procedures stay alive while the hooks are installed, so a panel that loses track of
    /// one (the crash of 2026-12-12, two instances made by a re-entrant summon) can no longer end the process with "a callback
    /// was made on a garbage collected delegate". Once disposed, nothing keeps it, and a collection takes it. Opt-in outside
    /// CI: it takes the session's keys for a moment.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Settled before each collection.</b> Right after an <c>await</c> the frames and queued continuations of the input's
    /// own asynchronous steps (its engage, its disengage) may still refer to it for a moment: measured in a probe, an input
    /// that nothing kept survived a collection made at once and had no root a moment later. Collected unsettled, an engaged
    /// input could survive without its own handle, and this test would not notice the regression it is for.
    /// </para>
    /// <para>
    /// Were the input collected while hooked, the next key event would end the test process: a regression shows as a failed
    /// assertion here, and as a crash of the run at the next key any test types, which is what it would be for the app too.
    /// </para>
    /// </remarks>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task AnEngagedInputNothingRefersTo_KeepsItsHooksThroughACollection()
    {
        SkipUnlessHooksAllowed();
        using var observer = await KeyObserver.StartAsync();
        Assert.SkipUnless(observer is not null, "No low-level keyboard hook here (no interactive window station).");
        var keys = new ConcurrentQueue<PanelKey>();
        var weak = await EngageUnreferencedAsync(keys);
        Assert.SkipUnless(weak is not null, "No low-level keyboard hook here (no interactive window station).");

        // Only the input's own handle may keep it now, through several full collections.
        await SettleAsync();
        for (int round = 0; round < 3; round++)
        {
            CollectEverything();
            Assert.True(IsAlive(weak), "The engaged input was collected while its hooks were installed.");
            await SettleAsync();
        }

        // Its keyboard hook still answers after the collection: the key is taken and handed over, its key-up taken too.
        Type(F24, up: false);
        Type(F24, up: true);
        Type(Sentinel, up: false);
        Type(Sentinel, up: true);
        Assert.True(observer.WaitFor(Sentinel, up: true, count: 1), "The sentinel key never reached the observer.");
        Assert.Equal(0, observer.Count(F24, up: false));
        Assert.Equal(0, observer.Count(F24, up: true));
        Assert.Contains(keys, key => key.VirtualKey == F24);

        // Disposed: its hooks are out and its handle freed, so nothing keeps it any more and a collection takes it (no leak).
        // Also the control for the check above: what kept it alive there was its handle, not the test's own references.
        Assert.True(DisposeIfAlive(weak));
        Assert.True(await IsCollectedSoonAsync(weak), "The input stayed alive after its hooks were removed.");
    }

    /// <summary>
    /// The crash of 2026-12-12 as it happened, with the panel's own way of getting its input
    /// (<see cref="FocuslessPanelInput.Shared(ref FocuslessPanelInput?, Action{PanelKey}, Action{FocuslessLeave, nint})"/>):
    /// Win+V pressed again while the first summon is still creating the input. Both summons engage what they got, and
    /// afterwards exactly one input is engaged, the one the panel's field holds; every other input made was never engaged.
    /// The Microsoft Store's crash report for 1.2.15.0 of 2026-12-19 is most likely this crash (reproduced 2026-12-21 with
    /// 0.2.13, 0.2.15 and the Store's own 1.2.15.0 package). Opt-in outside CI: it installs real low-level hooks.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Where the second summon runs.</b> In the app it is dispatched by the UI thread's wait inside the first input's
    /// constructor, which waits for its hook thread's window: the crash's dump held two <c>FocuslessPanelInput</c> threads,
    /// and a worker test desktop made it with two presses 3 to 15 ms apart on an idle PC and up to 300 ms apart on a busy one.
    /// A unit test cannot make Windows slow enough for that wait to pump (measured: on an idle PC the hook thread's window
    /// exists before the wait blocks, so nothing is dispatched), so the second summon starts at that same point, inside the
    /// first creation, before it returns to the panel's helper.
    /// </para>
    /// <para>
    /// <b>What failed before.</b> With the panel's <c>field ??= new FocuslessPanelInput(…)</c> (0.2.12 to 0.2.15) the first
    /// summon stored its input over the one the second summon had engaged. That one stayed engaged with nothing referring to
    /// it, and the next full collection (the panel's memory cleanup) and the next key or mouse move ended the process with
    /// .NET's FailFast "a callback was made on a garbage collected delegate". The test holds every input it made until its
    /// end, so that failure shows here as an assertion, never as a crash of the test run.
    /// </para>
    /// </remarks>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task ASecondSummonDuringTheInputsCreation_LeavesOneEngagedInput_TheOneThePanelHolds()
    {
        SkipUnlessHooksAllowed();
        var made = new List<FocuslessPanelInput>();
        FocuslessPanelInput? field = null;
        bool secondPressed = false;
        Task<bool>? secondSummon = null;

        // What the panel's summon does with its input: get the panel's one input, then engage it over the app in front.
        Task<bool> Summon() => FocuslessPanelInput.Shared(ref field, Create).EngageAsync(0, 0);

        // The input's creation, as the panel's helper runs it; the first one lets the second Win+V's summon run inside it.
        FocuslessPanelInput Create()
        {
            var input = new FocuslessPanelInput(_ => { }, (_, _) => { });
            made.Add(input);
            if (!secondPressed)
            {
                secondPressed = true;
                secondSummon = Summon();
            }

            return input;
        }

        try
        {
            bool firstEngaged = await Summon();
            Assert.NotNull(secondSummon);
            bool secondEngaged = await secondSummon;
            Assert.SkipUnless(firstEngaged && secondEngaged, "No low-level keyboard hook here (no interactive window station).");

            // Nothing of the session's typing is taken while the test looks: the hooks stay in, the keys pass.
            foreach (var input in made)
            {
                input.StopTaking();
            }

            // Two summons made two inputs: the second one really ran while the first one's input was being created.
            Assert.Equal(2, made.Count);
            Assert.NotNull(field);
            Assert.Contains(field, made);
            Assert.True(field.IsEngaged, "The input the panel holds is not engaged.");
            var lost = made.Where(input => !ReferenceEquals(input, field) && input.IsEngaged).ToList();
            Assert.True(
                lost.Count == 0,
                "An input the panel no longer holds is engaged: its hooks outlive every reference to it, and after the next full "
                + "garbage collection the next key or click ends the app (the crash of 2026-12-12; the Store's 1.2.15.0 report).");
        }
        finally
        {
            // Every input made, engaged or not, goes with the test: no hook of it outlives the run. (The panel's helper also
            // disposes the one it discarded, on the pool; a second disposal only logs, and the log is off in tests.)
            foreach (var input in made)
            {
                input.Dispose();
            }
        }
    }

    /// <summary>
    /// Lets the asynchronous steps that just ended unwind: their frames and queued continuations may refer to the input for a
    /// moment after an <c>await</c> returned (see the test's remarks).
    /// </summary>
    /// <returns>A task completing a little later, on a fresh stack.</returns>
    /// <exception cref="OperationCanceledException">The test run was cancelled.</exception>
    private static async Task SettleAsync()
    {
        await Task.Delay(100, TestContext.Current.CancellationToken);
        await Task.Yield();
    }

    /// <summary>
    /// Collects until the input behind <paramref name="weak"/> is gone, for at most three seconds: what still refers to it
    /// for a moment after its disposal (the steps that ended it) lets go on its own.
    /// </summary>
    /// <param name="weak">The weak reference to the disposed input; it never keeps the input alive itself.</param>
    /// <returns><see langword="true"/> once it was collected; <see langword="false"/> when it was still alive after three seconds.</returns>
    /// <exception cref="OperationCanceledException">The test run was cancelled.</exception>
    private static async Task<bool> IsCollectedSoonAsync(WeakReference<FocuslessPanelInput> weak)
    {
        long deadline = Environment.TickCount64 + 3000;
        while (true)
        {
            await SettleAsync();
            CollectEverything();
            if (!IsAlive(weak))
            {
                return true;
            }

            if (Environment.TickCount64 > deadline)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Engages an input over no window and keeps no reference to it, only the weak reference returned: what keeps it alive
    /// from then on is the input itself, as for an instance its panel lost.
    /// </summary>
    /// <param name="keys">Where its taken keys go.</param>
    /// <returns>The weak reference, or <see langword="null"/> when no low-level hook can be installed here (the input is disposed then).</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference<FocuslessPanelInput>?> EngageUnreferencedAsync(ConcurrentQueue<PanelKey> keys)
    {
        var input = new FocuslessPanelInput(keys.Enqueue, (_, _) => { });
        if (!await input.EngageAsync(0, 0))
        {
            input.Dispose();
            return null;
        }

        return new WeakReference<FocuslessPanelInput>(input);
    }

    /// <summary>Whether the input behind a weak reference still exists (in a frame of its own, so no local keeps it alive).</summary>
    /// <param name="weak">The weak reference.</param>
    /// <returns><see langword="true"/> while it exists.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAlive(WeakReference<FocuslessPanelInput> weak) => weak.TryGetTarget(out _);

    /// <summary>Disposes the input behind a weak reference when it still exists (in a frame of its own, as <see cref="IsAlive"/>).</summary>
    /// <param name="weak">The weak reference.</param>
    /// <returns><see langword="true"/> when it existed and was disposed.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool DisposeIfAlive(WeakReference<FocuslessPanelInput> weak)
    {
        if (!weak.TryGetTarget(out var input))
        {
            return false;
        }

        input.Dispose();
        return true;
    }

    /// <summary>A full, blocking and compacting collection, then the finalizers, then another collection for what they freed.</summary>
    private static void CollectEverything()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    /// <summary>Types Ctrl+A (left Ctrl down, A down and up, Ctrl up), then the sentinel key, which marks that their fate is decided.</summary>
    private static void TypeCtrlA()
    {
        Type(NativeMethods.VK_LCONTROL, up: false);
        Type(KeyA, up: false);
        Type(KeyA, up: true);
        Type(NativeMethods.VK_LCONTROL, up: true);
        Type(Sentinel, up: false);
        Type(Sentinel, up: true);
    }

    /// <summary>
    /// Skips a test that installs a real low-level keyboard hook unless it runs in CI or <see cref="HookTestsVariable"/> is 1:
    /// on a developer's PC the panel's hook would take the keys typed meanwhile.
    /// </summary>
    private static void SkipUnlessHooksAllowed() =>
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" || Environment.GetEnvironmentVariable(HookTestsVariable) == "1",
            $"Set {HookTestsVariable}=1 to install a real keyboard hook here (CI runs it).");

    /// <summary>Moves a window, sizes it and shows it.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="hWndInsertAfter">Its place among the windows; -1 for above all others.</param>
    /// <param name="x">Left edge, in pixels.</param>
    /// <param name="y">Top edge.</param>
    /// <param name="cx">Width.</param>
    /// <param name="cy">Height.</param>
    /// <param name="flags"><c>SWP_*</c>.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    /// <summary>Puts the mouse somewhere.</summary>
    /// <param name="x">The place, in pixels.</param>
    /// <param name="y">The place, in pixels.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    /// <summary>Types one key event as another program would (not stamped as BetterClipboard's own, which the hook lets pass).</summary>
    /// <param name="virtualKey">The key.</param>
    /// <param name="up">Whether it is the key-up.</param>
    private static void Type(uint virtualKey, bool up) =>
        Assert.Equal(1, KeyboardInput.TypeAgain([new HeldKey(virtualKey, 0, up ? NativeMethods.LLKHF_UP : 0)]));

    /// <summary>
    /// A low-level keyboard hook of the test's own, installed before the panel's: Windows calls the newest hook first, so this
    /// one sees only the key events the panel's hook let pass on. It passes them on too, except the keys it was told to
    /// swallow: a shortcut a test lets through the panel (Ctrl+A) must not reach the window in front.
    /// </summary>
    private sealed class KeyObserver : IDisposable
    {
        /// <summary>The thread whose message loop runs the hook (a low-level hook is called on the thread that installed it).</summary>
        private readonly MessageWindowThread thread = new("KeyObserver", messageOnly: true, priority: ThreadPriority.Highest);

        /// <summary>The hook procedure, kept alive while the hook is installed.</summary>
        private readonly NativeMethods.HookProc procedure;

        /// <summary>Every event seen, oldest first.</summary>
        private readonly ConcurrentQueue<(uint Key, bool Up)> seen = new();

        /// <summary>The keys recorded and then taken, so no app sees them (read on the hook thread; never changed after the start).</summary>
        private readonly HashSet<uint> swallowed;

        /// <summary>The installed hook, or 0.</summary>
        private nint hook;

        /// <summary>Creates the thread; <see cref="StartAsync"/> installs the hook.</summary>
        /// <param name="swallowed">The keys to take after recording them.</param>
        private KeyObserver(HashSet<uint> swallowed)
        {
            this.swallowed = swallowed;
            procedure = Callback;
        }

        /// <summary>Starts an observer.</summary>
        /// <param name="swallow">Keys to record and then take, so they never reach the window in front; none by default.</param>
        /// <returns>The observer, or <see langword="null"/> when no low-level hook can be installed here.</returns>
        public static async Task<KeyObserver?> StartAsync(params uint[] swallow)
        {
            var observer = new KeyObserver([.. swallow]);
            bool installed = await observer.thread.InvokeAsync(() =>
            {
                observer.hook = NativeMethods.SetWindowsHookEx(
                    NativeMethods.WH_KEYBOARD_LL, Marshal.GetFunctionPointerForDelegate(observer.procedure), NativeMethods.GetModuleHandle(null), 0);
                return observer.hook != 0;
            });
            if (!installed)
            {
                observer.Dispose();
                return null;
            }

            return observer;
        }

        /// <summary>How many events of a key, going down or up, reached the observer.</summary>
        /// <param name="virtualKey">The key.</param>
        /// <param name="up">Key-ups rather than key-downs.</param>
        /// <returns>The count.</returns>
        public int Count(uint virtualKey, bool up) => seen.Count(e => e.Key == virtualKey && e.Up == up);

        /// <summary>Waits until at least <paramref name="count"/> such events have reached the observer (at most 10 s).</summary>
        /// <param name="virtualKey">The key.</param>
        /// <param name="up">Key-ups rather than key-downs.</param>
        /// <param name="count">How many to wait for.</param>
        /// <returns><see langword="true"/> when they came.</returns>
        public bool WaitFor(uint virtualKey, bool up, int count) =>
            SpinWait.SpinUntil(() => Count(virtualKey, up) >= count, TimeSpan.FromSeconds(10));

        /// <summary>Removes the hook and stops the thread.</summary>
        public void Dispose()
        {
            thread.InvokeAsync(() =>
            {
                if (hook != 0)
                {
                    NativeMethods.UnhookWindowsHookEx(hook);
                    hook = 0;
                }
            }).Wait(TimeSpan.FromSeconds(5));
            thread.Dispose();
        }

        /// <summary>Records a key event and passes it on, unless it is one of the keys to swallow.</summary>
        /// <param name="nCode">Hook code.</param>
        /// <param name="wParam">Key message.</param>
        /// <param name="lParam">Pointer to the event's <see cref="NativeMethods.KBDLLHOOKSTRUCT"/>.</param>
        /// <returns>1 for a swallowed key, otherwise the next hook's result.</returns>
        private nint Callback(int nCode, nint wParam, nint lParam)
        {
            if (nCode >= 0)
            {
                var data = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                seen.Enqueue((data.vkCode, (data.flags & NativeMethods.LLKHF_UP) != 0));
                if (swallowed.Contains(data.vkCode))
                {
                    return 1;
                }
            }

            return NativeMethods.CallNextHookEx(0, nCode, wParam, lParam);
        }
    }
}
