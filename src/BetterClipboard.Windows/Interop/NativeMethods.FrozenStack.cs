using System.Runtime.InteropServices;

namespace BetterClipboard.Windows.Interop;

/// <summary>
/// Declarations for reading where a frozen BetterClipboard's UI thread stands (CLAUDE.md §2.86,
/// <c>FrozenStackReader</c>): the runtime's debugging library reads the app's memory and its thread's registers through these,
/// while the app is held still for the few milliseconds the read takes.
/// </summary>
internal static partial class NativeMethods
{
    /// <summary><c>PROCESS_SUSPEND_RESUME</c>: hold every thread of a process still, and let it go (<see cref="NtSuspendProcess"/>).</summary>
    internal const uint PROCESS_SUSPEND_RESUME = 0x0800;

    /// <summary><c>THREAD_GET_CONTEXT</c>: read a thread's registers (<see cref="GetThreadContext"/>).</summary>
    internal const uint THREAD_GET_CONTEXT = 0x0008;

    /// <summary><c>THREAD_QUERY_LIMITED_INFORMATION</c>: read a thread's times (<see cref="GetThreadTimes"/>).</summary>
    internal const uint THREAD_QUERY_LIMITED_INFORMATION = 0x0800;

    /// <summary><c>TH32CS_SNAPTHREAD</c>: include every thread of the system in a toolhelp snapshot.</summary>
    internal const uint TH32CS_SNAPTHREAD = 0x00000004;

    /// <summary><c>TH32CS_SNAPMODULE</c>: include the modules (DLLs and the program) of one process in a toolhelp snapshot.</summary>
    internal const uint TH32CS_SNAPMODULE = 0x00000008;

    /// <summary><c>ERROR_BAD_LENGTH</c>: a module snapshot taken while the process loads or unloads a module; try again.</summary>
    internal const int ERROR_BAD_LENGTH = 24;

    /// <summary>
    /// <c>ERROR_PARTIAL_COPY</c>: a module snapshot of a process whose loader has not set up its module list yet (just
    /// started), or of one this process cannot read in whole; try again a moment later.
    /// </summary>
    internal const int ERROR_PARTIAL_COPY = 299;

    /// <summary>One thread of a toolhelp snapshot.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct THREADENTRY32
    {
        /// <summary>Size of this struct; set before the first call.</summary>
        public uint dwSize;

        /// <summary>Unused (0).</summary>
        public uint cntUsage;

        /// <summary>The thread's id.</summary>
        public uint th32ThreadID;

        /// <summary>The id of the process the thread belongs to.</summary>
        public uint th32OwnerProcessID;

        /// <summary>Base priority.</summary>
        public int tpBasePri;

        /// <summary>Unused.</summary>
        public int tpDeltaPri;

        /// <summary>Unused.</summary>
        public uint dwFlags;
    }

    /// <summary>One module of a toolhelp snapshot.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal unsafe struct MODULEENTRY32W
    {
        /// <summary>Size of this struct; set before the first call.</summary>
        public uint dwSize;

        /// <summary>Unused (1).</summary>
        public uint th32ModuleID;

        /// <summary>The process the module is loaded in.</summary>
        public uint th32ProcessID;

        /// <summary>Unused.</summary>
        public uint GlblcntUsage;

        /// <summary>Unused.</summary>
        public uint ProccntUsage;

        /// <summary>Where the module is loaded in that process.</summary>
        public nint modBaseAddr;

        /// <summary>Its size in that process.</summary>
        public uint modBaseSize;

        /// <summary>The module's handle in that process (the same as its base).</summary>
        public nint hModule;

        /// <summary>The module's file name, NUL-terminated.</summary>
        public fixed char szModule[256];

        /// <summary>The module's full path, NUL-terminated.</summary>
        public fixed char szExePath[260];
    }

    /// <summary>First thread of a snapshot.</summary>
    /// <param name="hSnapshot">The snapshot (<see cref="TH32CS_SNAPTHREAD"/>).</param>
    /// <param name="lpte">Entry with <c>dwSize</c> set.</param>
    /// <returns><see langword="true"/> when an entry was returned.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Thread32First(nint hSnapshot, ref THREADENTRY32 lpte);

    /// <summary>Next thread of a snapshot.</summary>
    /// <param name="hSnapshot">The snapshot.</param>
    /// <param name="lpte">Entry with <c>dwSize</c> set.</param>
    /// <returns><see langword="true"/> when an entry was returned; <see langword="false"/> at the end.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Thread32Next(nint hSnapshot, ref THREADENTRY32 lpte);

    /// <summary>First module of a snapshot.</summary>
    /// <param name="hSnapshot">The snapshot (<see cref="TH32CS_SNAPMODULE"/>).</param>
    /// <param name="lpme">Entry with <c>dwSize</c> set.</param>
    /// <returns><see langword="true"/> when an entry was returned.</returns>
    [LibraryImport("kernel32.dll", EntryPoint = "Module32FirstW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Module32First(nint hSnapshot, ref MODULEENTRY32W lpme);

    /// <summary>Next module of a snapshot.</summary>
    /// <param name="hSnapshot">The snapshot.</param>
    /// <param name="lpme">Entry with <c>dwSize</c> set.</param>
    /// <returns><see langword="true"/> when an entry was returned; <see langword="false"/> at the end.</returns>
    [LibraryImport("kernel32.dll", EntryPoint = "Module32NextW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Module32Next(nint hSnapshot, ref MODULEENTRY32W lpme);

    /// <summary>Opens a thread.</summary>
    /// <param name="dwDesiredAccess">The rights (<see cref="THREAD_GET_CONTEXT"/>, <see cref="THREAD_QUERY_LIMITED_INFORMATION"/>).</param>
    /// <param name="bInheritHandle"><see langword="false"/>.</param>
    /// <param name="dwThreadId">The thread's id.</param>
    /// <returns>The handle (close with <see cref="CloseHandle"/>), or 0.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint OpenThread(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwThreadId);

    /// <summary>
    /// Reads a thread's registers. The thread must be held still (<see cref="NtSuspendProcess"/>), or the registers are of a
    /// moment already gone.
    /// </summary>
    /// <param name="hThread">The thread, opened with <see cref="THREAD_GET_CONTEXT"/>.</param>
    /// <param name="lpContext">A <c>CONTEXT</c>, aligned to 16 bytes, its <c>ContextFlags</c> saying which registers to read.</param>
    /// <returns>Whether they were read.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool GetThreadContext(nint hThread, void* lpContext);

    /// <summary>A thread's times (its start is <paramref name="creation"/>): the first thread a process made is its UI thread here.</summary>
    /// <param name="hThread">The thread, opened with <see cref="THREAD_QUERY_LIMITED_INFORMATION"/>.</param>
    /// <param name="creation">Its start, as a FILETIME.</param>
    /// <param name="exit">Its end.</param>
    /// <param name="kernel">Kernel time.</param>
    /// <param name="user">User time.</param>
    /// <returns>Whether they were read.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetThreadTimes(nint hThread, out long creation, out long exit, out long kernel, out long user);

    /// <summary>
    /// Holds every thread of a process still (one count more on each thread's suspension), the way a debugger stops a
    /// process; <see cref="NtResumeProcess"/> takes the count back. Native API, stable since Windows XP, which no documented
    /// call replaces for a whole process.
    /// </summary>
    /// <param name="processHandle">The process, opened with <see cref="PROCESS_SUSPEND_RESUME"/>.</param>
    /// <returns>An NTSTATUS: 0 for success.</returns>
    [LibraryImport("ntdll.dll")]
    internal static partial int NtSuspendProcess(nint processHandle);

    /// <summary>Lets a process held by <see cref="NtSuspendProcess"/> run again.</summary>
    /// <param name="processHandle">The process, opened with <see cref="PROCESS_SUSPEND_RESUME"/>.</param>
    /// <returns>An NTSTATUS: 0 for success.</returns>
    [LibraryImport("ntdll.dll")]
    internal static partial int NtResumeProcess(nint processHandle);
}
