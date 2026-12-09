using System.Runtime.InteropServices;

namespace BetterClipboard.Windows.Interop;

/// <summary>
/// Declarations for crash recovery's watcher (CLAUDE.md §2.85): waiting on the app, its events and a close request at once,
/// ending an app that stopped responding, and the clocks and checks that keep a sleeping PC, a debugger or Windows' crash
/// report from being taken for a freeze.
/// </summary>
internal static partial class NativeMethods
{
    /// <summary><c>PROCESS_TERMINATE</c>: the right to end a process (<see cref="TerminateProcess"/>).</summary>
    internal const uint PROCESS_TERMINATE = 0x0001;

    /// <summary>
    /// <c>PROCESS_QUERY_INFORMATION</c>: the full query right; <see cref="CheckRemoteDebuggerPresent"/> needs it (the limited
    /// one is not enough), and a process whose object carries a higher integrity label than the caller does not grant it.
    /// </summary>
    internal const uint PROCESS_QUERY_INFORMATION = 0x0400;

    /// <summary><c>WAIT_ABANDONED_0</c>: the first of the wait results for an abandoned mutex (none of the waited objects is one).</summary>
    internal const uint WAIT_ABANDONED_0 = 0x00000080;

    /// <summary><c>WAIT_FAILED</c>: the wait itself failed (a closed or invalid handle); <c>GetLastError</c> says why.</summary>
    internal const uint WAIT_FAILED = 0xFFFFFFFF;

    /// <summary><c>WM_POWERBROADCAST</c>: power events to every top-level window; the watcher reads the resume ones.</summary>
    internal const uint WM_POWERBROADCAST = 0x0218;

    /// <summary><c>PBT_APMRESUMESUSPEND</c>: the PC resumed from sleep because of the user (a key, the lid).</summary>
    internal const nint PBT_APMRESUMESUSPEND = 0x0007;

    /// <summary><c>PBT_APMRESUMEAUTOMATIC</c>: the PC resumed from sleep, for any reason (sent before the user's resume).</summary>
    internal const nint PBT_APMRESUMEAUTOMATIC = 0x0012;

    /// <summary>
    /// <c>SM_SHUTTINGDOWN</c>: non-zero while the session is ending (sign-out, restart, shutdown). The watcher neither ends
    /// nor starts anything then: Windows is ending every process itself.
    /// </summary>
    internal const int SM_SHUTTINGDOWN = 0x2000;

    /// <summary>
    /// Waits for one of several objects (any of them, with <paramref name="bWaitAll"/> false): the lowest index wins when
    /// several are signaled, which is how the watcher puts the stop event before the process's end.
    /// </summary>
    /// <param name="nCount">How many handles (at most 64).</param>
    /// <param name="lpHandles">The handles (pinned).</param>
    /// <param name="bWaitAll"><see langword="false"/>: return when any is signaled.</param>
    /// <param name="dwMilliseconds">How long to wait at most.</param>
    /// <returns>
    /// <see cref="WAIT_OBJECT_0"/> + the index of the first signaled object, <see cref="WAIT_TIMEOUT"/>, or
    /// <see cref="WAIT_FAILED"/>.
    /// </returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static unsafe partial uint WaitForMultipleObjects(uint nCount, nint* lpHandles, [MarshalAs(UnmanagedType.Bool)] bool bWaitAll, uint dwMilliseconds);

    /// <summary>Ends a process at once, with an exit code of the caller's choice; nothing of the process runs any more.</summary>
    /// <param name="hProcess">The process, opened with <see cref="PROCESS_TERMINATE"/>.</param>
    /// <param name="uExitCode">The exit code it ends with.</param>
    /// <returns><see langword="true"/> when Windows took the request (the process ends a moment later; wait for it).</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TerminateProcess(nint hProcess, uint uExitCode);

    /// <summary>Whether a debugger is attached to another process (a developer stopped at a breakpoint is no freeze).</summary>
    /// <param name="hProcess">The process, opened with <see cref="PROCESS_QUERY_INFORMATION"/>.</param>
    /// <param name="pbDebuggerPresent">Whether a debugger is attached.</param>
    /// <returns><see langword="true"/> when the answer could be read.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CheckRemoteDebuggerPresent(nint hProcess, [MarshalAs(UnmanagedType.Bool)] out bool pbDebuggerPresent);

    /// <summary>
    /// The interrupt time without the time the PC spent asleep or hibernating, in 100-ns units: the watcher's clock for a
    /// freeze, so a night of sleep is never a minute without a beat.
    /// </summary>
    /// <param name="UnbiasedTime">The time.</param>
    /// <returns><see langword="true"/> on success (always, on supported Windows).</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryUnbiasedInterruptTime(out ulong UnbiasedTime);
}
