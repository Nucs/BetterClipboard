using System.ComponentModel;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Shell;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The Windows pieces of the silent restart (CLAUDE.md §2.46): the quiet start of the new process, the user-activity
/// reads its timing rests on, and the shortcut hold's argument rules. The hold itself installs a keyboard hook, which a
/// test must not (it would see the whole session's keystrokes), so it is verified live (CLAUDE.md §5).
/// </summary>
public sealed class SilentRestartTests
{
    /// <summary>
    /// A program started quietly runs, gets its own id, and its end is seen through the handle: a console program with
    /// <c>noConsoleWindow</c>, so no window flashes on the test machine either.
    /// </summary>
    [Fact]
    public void QuietProcess_StartsAndEnds()
    {
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        using var process = QuietProcess.Start(cmd, "/d /c exit 7", Path.GetTempPath(), noConsoleWindow: true);

        Assert.True(process.Id > 0);
        Assert.True(process.WaitForExit(TimeSpan.FromSeconds(10)), "cmd.exe did not end within 10 s");
        Assert.True(process.HasExited);

        // Disposing closes the handle once; a second dispose and a read afterwards are harmless.
        process.Dispose();
        process.Dispose();
        Assert.True(process.HasExited);
    }

    /// <summary>A program that does not exist is refused with Windows' own error, and empty paths before any call.</summary>
    [Fact]
    public void QuietProcess_RefusesWhatCannotStart()
    {
        string missing = Path.Combine(Path.GetTempPath(), $"bc-test-missing-{Guid.NewGuid():N}.exe");
        Assert.Throws<Win32Exception>(() => QuietProcess.Start(missing, string.Empty, Path.GetTempPath()));
        Assert.ThrowsAny<ArgumentException>(() => QuietProcess.Start(string.Empty, string.Empty, Path.GetTempPath()));
        Assert.ThrowsAny<ArgumentException>(() => QuietProcess.Start(Path.Combine(Environment.SystemDirectory, "cmd.exe"), string.Empty, string.Empty));
    }

    /// <summary>
    /// The shell's start on a thread of its own (the silent restart of a copy with UI access, CLAUDE.md §2.63): a program
    /// that does not exist comes back as the shell's own <see cref="Win32Exception"/> through the task, and empty paths are
    /// refused at once, before any thread starts. The successful start is not run
    /// here: the shell shows the program it starts (a console window would flash on the test machine), and the start itself
    /// is <see cref="QuietProcess.StartThroughShell"/>, unchanged, which the silent restart of a copy with UI access ran live
    /// (CLAUDE.md §2.63).
    /// </summary>
    /// <returns>A task completing when the test is done.</returns>
    [Fact]
    public async Task QuietProcess_ShellStartOnItsOwnThread_CarriesTheRefusal()
    {
        string missing = Path.Combine(Path.GetTempPath(), $"bc-test-missing-{Guid.NewGuid():N}.exe");

        // Synchronous: a programming error surfaces in the caller, not inside the task.
        Assert.ThrowsAny<ArgumentException>(() => { _ = QuietProcess.StartThroughShellAsync(string.Empty, string.Empty, Path.GetTempPath()); });
        Assert.ThrowsAny<ArgumentException>(() => { _ = QuietProcess.StartThroughShellAsync(missing, string.Empty, string.Empty); });

        var start = QuietProcess.StartThroughShellAsync(missing, string.Empty, Path.GetTempPath());

        // Bounded: a thread that never ran would leave the task pending for good.
        var refusal = await Assert.ThrowsAsync<Win32Exception>(
            () => start.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        Assert.NotEqual(0, refusal.NativeErrorCode);
        Assert.True(start.IsFaulted);
    }

    /// <summary>
    /// The time since the last input is never negative and never more than the time Windows has been running (the tick
    /// count it is measured against); the held-key read and the busy read (Windows' "do not disturb" state, which the
    /// Microsoft Store edition's switch into a waiting update is to wait on, CLAUDE.md §2.47) run anywhere, also without an
    /// input desktop. What the busy read answers depends on the machine (a CI runner has no full-screen app, a developer's
    /// PC may), so only that it answers without throwing is checked.
    /// </summary>
    [Fact]
    public void UserActivity_ReadsSensibly()
    {
        var since = UserActivity.SinceLastInput();
        Assert.True(since >= TimeSpan.Zero);
        Assert.True(since <= TimeSpan.FromMilliseconds(Environment.TickCount64) + TimeSpan.FromSeconds(1), $"since last input {since}");
        _ = UserActivity.AnyModifierOrButtonHeld();
        _ = UserActivity.UserBusy();
    }

    /// <summary>Holding nothing is refused before any hook is installed, like applying nothing.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task HoldWithHook_RefusesAnEmptyList()
    {
        using var service = new HotkeyService();
        await Assert.ThrowsAsync<ArgumentException>(() => service.HoldWithHookAsync(Array.Empty<HotkeyGesture>()));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.HoldWithHookAsync(null!));
        Assert.Empty(service.Registrations);
    }
}
