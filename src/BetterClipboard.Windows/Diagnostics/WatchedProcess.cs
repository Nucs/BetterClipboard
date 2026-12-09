using System.Runtime.InteropServices;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Diagnostics;

/// <summary>
/// A process the crash watcher follows (CLAUDE.md §2.85): the BetterClipboard it was started for, or one it started again.
/// Holds a handle to it, so its id cannot pass to another process while it is followed, and remembers which rights that
/// handle carries.
/// </summary>
/// <remarks>
/// <para>
/// <b>Opened by id and start time.</b> The app hands its id and its start time to the watcher; an id alone may already name
/// another process by the time the watcher opens it, so <see cref="Open"/> refuses a process whose creation time differs.
/// Once the handle is open, Windows keeps the process object (and with it the id) until the handle is closed, so the id is
/// safe from then on.
/// </para>
/// <para>
/// <b>Only while it runs.</b> <see cref="Open"/> also refuses a process that has already ended. Its object outlives it only
/// while some other program (a virus scanner, Windows Error Reporting) holds a handle to it, so taking it would make the
/// answer depend on that program: GitHub's runner once kept such an object, and a test that expected an ended watcher to be
/// refused saw it taken (CLAUDE.md §2.85). A process that ends after it was opened is followed as usual, through its handle.
/// </para>
/// <para>
/// <b>Two levels of rights.</b> It asks for waiting, the exit code, the debugger check and ending the process
/// (<see cref="FullRights"/>). A copy started with Windows' UI access keeps the High label of its start on its process object
/// although it lowers its token at once (CLAUDE.md §2.63), and a Medium watcher then gets only waiting and the limited query:
/// such a copy is followed and started again after a crash, but a freeze cannot be ended (<see cref="TryEnd"/> answers
/// <see langword="false"/>).
/// </para>
/// </remarks>
public sealed class WatchedProcess : IDisposable
{
    /// <summary>Everything the watcher does with the process: wait, exit code and start time, debugger check, end a freeze.</summary>
    private const uint FullRights = SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_QUERY_INFORMATION | PROCESS_TERMINATE;

    /// <summary>What every process of the same user grants, whatever its integrity label: wait, exit code and start time.</summary>
    private const uint LimitedRights = SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION;

    /// <summary>The handle; 0 once disposed.</summary>
    private nint handle;

    /// <summary>Wraps an open handle.</summary>
    /// <param name="handle">The handle (owned from now on).</param>
    /// <param name="id">The process id.</param>
    /// <param name="hasFullRights">Whether the handle was opened with <see cref="FullRights"/>.</param>
    private WatchedProcess(nint handle, int id, bool hasFullRights)
    {
        this.handle = handle;
        Id = id;
        HasFullRights = hasFullRights;
    }

    /// <summary>The process id.</summary>
    public int Id { get; }

    /// <summary>
    /// Whether the handle may end the process and ask whether a debugger is attached: <see langword="false"/> for a copy with
    /// UI access (see the class remarks).
    /// </summary>
    public bool HasFullRights { get; }

    /// <summary>The raw handle, for a wait on several objects at once; valid until <see cref="Dispose"/>.</summary>
    /// <exception cref="ObjectDisposedException">The process was disposed.</exception>
    public nint Handle
    {
        get
        {
            ObjectDisposedException.ThrowIf(handle == 0, this);
            return handle;
        }
    }

    /// <summary>Whether the process has ended (also <see langword="true"/> after <see cref="Dispose"/>).</summary>
    public bool HasExited => handle == 0 || WaitForSingleObject(handle, 0) == WAIT_OBJECT_0;

    /// <summary>
    /// Opens a running process by its id and checks that it is the one that started at <paramref name="startTicks"/> (see
    /// the class remarks). A process that already ended is refused, also while another program's handle still keeps it.
    /// </summary>
    /// <param name="processId">The id.</param>
    /// <param name="startTicks">Its start time, as UTC ticks of its creation time (<see cref="StartTicksOf"/>).</param>
    /// <returns>
    /// The process; <see langword="null"/> when no process has that id any more, another process has it, or it already ended.
    /// </returns>
    public static WatchedProcess? Open(int processId, long startTicks)
    {
        if (processId <= 0)
        {
            return null;
        }

        // The full rights first; the limited ones when the process's label refuses them (a copy with UI access).
        bool full = true;
        nint opened = OpenProcess(FullRights, bInheritHandle: false, (uint)processId);
        if (opened == 0)
        {
            full = false;
            opened = OpenProcess(LimitedRights, bInheritHandle: false, (uint)processId);
        }

        if (opened == 0)
        {
            return null;
        }

        if (StartTicksOf(opened) != startTicks)
        {
            // The id was free and went to another process: that one is none of the watcher's business.
            CloseHandle(opened);
            return null;
        }

        // Ended already: its object lives on only while another program holds a handle to it, so a process that ended before
        // this open is refused either way (see the class remarks). Both sets of rights carry SYNCHRONIZE; a wait that fails
        // anyway says nothing about an end, and the process is taken as before.
        if (WaitForSingleObject(opened, 0) == WAIT_OBJECT_0)
        {
            CloseHandle(opened);
            return null;
        }

        return new WatchedProcess(opened, processId, full);
    }

    /// <summary>
    /// Takes over the handle of a process this watcher just started (<c>QuietProcess.DetachHandle</c>), and opens it once more
    /// by id with <see cref="FullRights"/> while that handle still holds the process: the shell's handle to a program started
    /// through it need not carry the right to end it.
    /// </summary>
    /// <param name="startedHandle">The handle from the start (owned from now on: closed here when a better one is opened).</param>
    /// <param name="processId">The started process's id.</param>
    /// <returns>The process.</returns>
    /// <exception cref="ArgumentException"><paramref name="startedHandle"/> is 0.</exception>
    public static WatchedProcess Adopt(nint startedHandle, int processId)
    {
        if (startedHandle == 0)
        {
            throw new ArgumentException("No process handle to adopt.", nameof(startedHandle));
        }

        // The started handle keeps the process object, and so its id, from being reused while the id is opened again: the
        // new handle names the same process for certain.
        nint full = OpenProcess(FullRights, bInheritHandle: false, (uint)processId);
        if (full != 0)
        {
            CloseHandle(startedHandle);
            return new WatchedProcess(full, processId, hasFullRights: true);
        }

        // No better handle (a copy with UI access, whose object carries a higher label than this process): the started one
        // is kept. Which rights the shell put on it is not known; the debugger check and TryEnd simply try, and a handle
        // without them answers "unknown" and "refused".
        return new WatchedProcess(startedHandle, processId, hasFullRights: false);
    }

    /// <summary>
    /// A process's start time as UTC ticks of its creation time: what the app hands the watcher (and the watcher hands the
    /// app) to name a process beyond its id. Both sides read it this way, so the two numbers compare exactly.
    /// </summary>
    /// <param name="processHandle">The process, with at least <see cref="PROCESS_QUERY_LIMITED_INFORMATION"/>.</param>
    /// <returns>The ticks, or 0 when Windows cannot tell.</returns>
    public static long StartTicksOf(nint processHandle) =>
        GetProcessTimes(processHandle, out long creation, out _, out _, out _) && creation > 0
            ? DateTime.FromFileTimeUtc(creation).Ticks
            : 0;

    /// <summary>This process's own start time, in the form <see cref="StartTicksOf"/> gives (the app names itself with it).</summary>
    /// <returns>The ticks, or 0 when Windows cannot tell.</returns>
    public static long CurrentStartTicks() => StartTicksOf(GetCurrentProcess());

    /// <summary>
    /// The process's exit code once it ended: from this handle, or, should this handle lack the query right, from a new
    /// limited one (the object stays while this handle is held).
    /// </summary>
    /// <returns>The code, or <see langword="null"/> while it runs or when Windows cannot tell.</returns>
    public uint? ExitCode()
    {
        if (handle == 0 || WaitForSingleObject(handle, 0) != WAIT_OBJECT_0)
        {
            return null;
        }

        if (GetExitCodeProcess(handle, out uint code))
        {
            return code;
        }

        // A handle from the shell may carry only the right to wait. The ended process's object lives while this handle is
        // open, so the id still names it.
        nint limited = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, bInheritHandle: false, (uint)Id);
        if (limited == 0)
        {
            return null;
        }

        try
        {
            return GetExitCodeProcess(limited, out code) ? code : null;
        }
        finally
        {
            CloseHandle(limited);
        }
    }

    /// <summary>
    /// Whether a debugger is attached: a developer stopped at a breakpoint is no freeze, and is never ended.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> or <see langword="false"/>; <see langword="null"/> when it cannot be asked (the handle lacks
    /// the full query right, or it was disposed): the watcher then never ends the process.
    /// </returns>
    /// <remarks>
    /// Asked also when <see cref="HasFullRights"/> is <see langword="false"/>: a handle the shell gave may carry the right,
    /// and Windows' refusal is the answer when it does not.
    /// </remarks>
    public bool? IsDebuggerAttached() =>
        handle != 0 && CheckRemoteDebuggerPresent(handle, out bool present) ? present : null;

    /// <summary>
    /// Ends the process with <paramref name="exitCode"/> (a freeze: <c>CrashWatch.FrozenExitCode</c>). The end itself arrives
    /// a moment later, through a wait on <see cref="Handle"/>.
    /// </summary>
    /// <param name="exitCode">The code it ends with.</param>
    /// <param name="error">Windows' error code when it refused (5: access denied), else 0.</param>
    /// <returns>Whether Windows took the request.</returns>
    public bool TryEnd(uint exitCode, out int error)
    {
        if (handle == 0)
        {
            error = 0;
            return false;
        }

        // Tried also without the full rights: a handle the shell gave may carry the right after all.
        if (TerminateProcess(handle, exitCode))
        {
            error = 0;
            return true;
        }

        error = Marshal.GetLastPInvokeError();
        return false;
    }

    /// <summary>Closes the handle; the process itself is not touched.</summary>
    public void Dispose()
    {
        nint closing = Interlocked.Exchange(ref handle, 0);
        if (closing != 0)
        {
            CloseHandle(closing);
        }
    }
}
