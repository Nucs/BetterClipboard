using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// Whether the user is busy right now (CLAUDE.md §2.46): the silent restart waits for a short pause in keyboard and mouse
/// input, and never runs while a modifier key or a mouse button is held.
/// </summary>
public static class UserActivity
{
    /// <summary>The mouse buttons a click or a drag is made with.</summary>
    private static readonly int[] MouseButtons =
    [
        0x01, // VK_LBUTTON
        0x02, // VK_RBUTTON
        0x04, // VK_MBUTTON
    ];

    /// <summary>Modifier keys (a shortcut may be on its way) and mouse buttons (a drag may be in progress).</summary>
    private static readonly int[] HeldKeys =
    [
        0x10, // VK_SHIFT
        0x11, // VK_CONTROL
        0x12, // VK_MENU (Alt)
        0x5B, // VK_LWIN
        0x5C, // VK_RWIN
        .. MouseButtons,
    ];

    /// <summary>
    /// How long ago the session last received keyboard or mouse input (from any program, injected input included).
    /// </summary>
    /// <returns>The time since the last input; <see cref="TimeSpan.Zero"/> when Windows cannot tell, so a caller that waits
    /// for a pause keeps waiting rather than act during input.</returns>
    public static TimeSpan SinceLastInput()
    {
        var info = new LASTINPUTINFO { cbSize = 8 };
        if (!GetLastInputInfo(ref info))
        {
            return TimeSpan.Zero;
        }

        // Both are GetTickCount values: the unsigned difference stays right across the 49.7-day wrap.
        uint elapsed = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(elapsed);
    }

    /// <summary>Whether a modifier key (Shift, Ctrl, Alt, Win) or a mouse button is down right now.</summary>
    /// <returns><see langword="true"/> while one is held. Reads <see langword="false"/> while the session is locked (no input
    /// desktop), where nothing can be held.</returns>
    public static bool AnyModifierOrButtonHeld() => HeldKeys.Any(key => (GetAsyncKeyState(key) & 0x8000) != 0);

    /// <summary>
    /// Whether a mouse button is down right now, whichever window it was pressed in: a click or a drag that is not over yet
    /// (CLAUDE.md §2.94). A finger or a pen shows in none of them.
    /// </summary>
    /// <returns><see langword="true"/> while one is held.</returns>
    public static bool AnyButtonHeld() => MouseButtons.Any(button => (GetAsyncKeyState(button) & 0x8000) != 0);

    /// <summary>
    /// Whether Windows reports the user busy with something a restart must not disturb (CLAUDE.md §2.47): an app or game
    /// in full screen, Direct3D owning the screen, Windows' presentation settings, an app in Windows' full-screen app mode.
    /// For the Microsoft Store edition's switch into a waiting update, which is to wait while it is: for a second or two the
    /// tray icon is gone and Win+V falls back to Windows' own panel (<c>AppController.StoreUpdate.cs</c> asks it at every
    /// look for a quiet moment).
    /// </summary>
    /// <returns>
    /// <see langword="true"/> in those states, and also when Windows cannot tell (the switch then waits, which costs only
    /// time: the copy that runs works on). <see langword="false"/> otherwise, the locked screen and the screen saver
    /// included: nobody watches the screen then, the best moment for a switch.
    /// </returns>
    public static bool UserBusy()
    {
        if (SHQueryUserNotificationState(out int state) < 0)
        {
            return true;
        }

        return state is QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE or QUNS_APP;
    }
}
