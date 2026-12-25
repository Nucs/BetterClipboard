using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Diagnostics;

/// <summary>What <see cref="FrozenStackReader.Read"/> found: the stack, or why there is none. Exactly one is set.</summary>
/// <param name="Stack">The UI thread's frames, one per line (<c>   at Namespace.Type.Method(Args)</c>, a runtime frame as <c>   [Name]</c>).</param>
/// <param name="Problem">Why no stack could be read (English, for the report's message and the log).</param>
public sealed record FrozenStack(string? Stack, string? Problem)
{
    /// <summary>A stack.</summary>
    /// <param name="stack">The frames.</param>
    /// <returns>The result.</returns>
    public static FrozenStack Of(string stack) => new(stack, null);

    /// <summary>No stack, and why.</summary>
    /// <param name="problem">Why.</param>
    /// <returns>The result.</returns>
    public static FrozenStack Failed(string problem) => new(null, problem);
}

/// <summary>
/// Reads where a frozen BetterClipboard's UI thread stands, for its freeze report (CLAUDE.md §2.86): the .NET stack of the
/// process's first thread, which runs WinUI's message loop. Uses the .NET runtime's own debugging library
/// (<c>mscordaccore.dll</c>, "the DAC", the one SOS and Visual Studio use) through its <c>IXCLRDataProcess</c> interfaces,
/// with a minimal <c>ICLRDataTarget</c> of our own over the live process: no third-party library.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not ClrMD</b> (measured 2026-12-14): ClrMD 3.1 refuses .NET 10 ("the CLR debugging layer reported a version of
/// 10"); ClrMD 4.x needs Azure.Identity and MSAL (about 4 MB more in every install), and its live attach returned only the
/// runtime's bottom frame of a .NET 10 thread blocked in a lock or a P/Invoke. This reader returned the whole stack of both in
/// about 40 ms.
/// </para>
/// <para>
/// <b>Run in a process of its own</b> (<see cref="FrozenStackCommand"/>), never in the crash watcher: the debugging library is
/// native code reading another process's memory, and a fault in it must not take the watcher down with the frozen app it is
/// about to end and start again.
/// </para>
/// <para>
/// <b>What it trusts:</b> only the debugging library of the runtime the app runs on, and only when that runtime's folder is
/// this process's own (a self-contained copy: the reader is the same program as the app) or another version of the same shared
/// .NET installation (<see cref="IsTrustedRuntimeFolder"/>): a library is loaded into this process, so it is never taken from a
/// folder anybody else could have written.
/// </para>
/// <para>
/// <b>The app is held still while it is read</b> (<see cref="NtSuspendProcess"/>), for the few milliseconds the walk takes,
/// and always let go again: a read of a moving process could follow a pointer that has just changed.
/// </para>
/// </remarks>
public static unsafe class FrozenStackReader
{
    /// <summary>The most frames read: a UI thread's stack in BetterClipboard is 30 to 60 deep; a recursion stops here.</summary>
    public const int MaxFrames = 80;

    /// <summary><c>S_OK</c>.</summary>
    private const int S_OK = 0;

    /// <summary><c>E_NOTIMPL</c>: what the data target answers for what a read never needs (writes, thread-local values).</summary>
    private const int E_NOTIMPL = unchecked((int)0x80004001);

    /// <summary><c>E_NOINTERFACE</c>.</summary>
    private const int E_NOINTERFACE = unchecked((int)0x80004002);

    /// <summary><c>E_FAIL</c>.</summary>
    private const int E_FAIL = unchecked((int)0x80004005);

    /// <summary><c>HRESULT_FROM_WIN32(ERROR_PARTIAL_COPY)</c>: memory that cannot be read.</summary>
    private const int E_PARTIAL_COPY = unchecked((int)0x8007012B);

    /// <summary>
    /// Every kind of frame the walk reports (<c>CLRDATA_SIMPFRAME_UNRECOGNIZED | MANAGED_METHOD | RUNTIME_MANAGED_CODE |
    /// RUNTIME_UNMANAGED_CODE</c>): the runtime's own transition frames tell where managed code called out.
    /// </summary>
    private const uint AllFrames = 0xF;

    /// <summary><c>IMAGE_FILE_MACHINE_AMD64</c>.</summary>
    private const uint MachineAmd64 = 0x8664;

    /// <summary><c>IMAGE_FILE_MACHINE_ARM64</c>.</summary>
    private const uint MachineArm64 = 0xAA64;

    /// <summary>The size of an x64 <c>CONTEXT</c>, and where its <c>ContextFlags</c> sits.</summary>
    private const int Amd64ContextSize = 1232, Amd64FlagsOffset = 0x30;

    /// <summary>The size of an ARM64 <c>CONTEXT</c>, and where its <c>ContextFlags</c> sits (first).</summary>
    private const int Arm64ContextSize = 912, Arm64FlagsOffset = 0;

    /// <summary>The vtable slots used, from the runtime's <c>xclrdata.idl</c> (three for <c>IUnknown</c> first).</summary>
    private const int ReleaseSlot = 2,
        GetTaskByOSThreadIdSlot = 7,
        CreateStackWalkSlot = 11,
        StackWalkNextSlot = 5,
        StackWalkGetFrameSlot = 8,
        FrameGetCodeNameSlot = 10,
        FrameGetMethodInstanceSlot = 11,
        MethodGetNameSlot = 6;

    /// <summary><c>IID_IXCLRDataProcess</c>.</summary>
    private static readonly Guid IXCLRDataProcess = new("5c552ab6-fc09-4cb3-8e36-22fa03c798b7");

    /// <summary><c>IID_ICLRDataTarget</c>.</summary>
    private static readonly Guid ICLRDataTarget = new("3E11CCEE-D08B-43e5-AF01-32717A64DA03");

    /// <summary><c>IID_IUnknown</c>.</summary>
    private static readonly Guid IUnknown = new("00000000-0000-0000-C000-000000000046");

    /// <summary>
    /// Reads the UI thread's stack of a .NET 10 process of this program (see the class remarks). Never throws for what a
    /// process can be in: a problem is the answer's <see cref="FrozenStack.Problem"/>.
    /// </summary>
    /// <param name="processId">The frozen app's process id.</param>
    /// <param name="startTicks">Its start time (UTC ticks, <see cref="WatchedProcess.StartTicksOf"/>): a process that got its id since is not read.</param>
    /// <returns>The stack, or why there is none.</returns>
    public static FrozenStack Read(int processId, long startTicks)
    {
        nint process = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION | PROCESS_SUSPEND_RESUME, bInheritHandle: false, (uint)processId);
        if (process == 0)
        {
            return FrozenStack.Failed($"the app's process could not be opened (error {Marshal.GetLastPInvokeError()})");
        }

        try
        {
            if (WatchedProcess.StartTicksOf(process) != startTicks)
            {
                return FrozenStack.Failed("the process with that id is not the frozen app any more");
            }

            if (ReadModules(processId, out int moduleError) is not { } modules)
            {
                return FrozenStack.Failed($"the app's modules could not be listed (error {moduleError})");
            }

            if (TrustedDebuggingLibrary(modules) is not { } dacPath)
            {
                return FrozenStack.Failed("the app's .NET runtime is not this one's (its debugging library is not loaded from an unknown folder)");
            }

            if (FirstThreadOf(processId) is not { } uiThread)
            {
                return FrozenStack.Failed("the app's threads could not be listed");
            }

            return Walk(process, modules, dacPath, uiThread);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or IOException or UnauthorizedAccessException)
        {
            return FrozenStack.Failed($"the runtime's debugging library could not be used ({ex.GetType().Name}: {ex.Message})");
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>
    /// The modules of a process by file name (<c>coreclr.dll</c> → its base and path); the debugging library asks for the
    /// runtime's base by name.
    /// </summary>
    /// <param name="processId">The process.</param>
    /// <param name="error">Windows' error code of the last refusal; 0 when the list was read.</param>
    /// <returns>The modules, or <see langword="null"/> when Windows refused the list.</returns>
    private static Dictionary<string, (ulong Base, string Path)>? ReadModules(int processId, out int error)
    {
        // A snapshot taken while the process loads or unloads a module fails with ERROR_BAD_LENGTH, and one of a process whose
        // loader has not set up its module list yet with ERROR_PARTIAL_COPY: a frozen app does neither for long, but another of
        // its threads may load a module right now, so a few tries a moment apart.
        error = 0;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            nint snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE, (uint)processId);
            if (snapshot == INVALID_HANDLE_VALUE)
            {
                error = Marshal.GetLastPInvokeError();
                if (error is ERROR_BAD_LENGTH or ERROR_PARTIAL_COPY)
                {
                    Thread.Sleep(50);
                    continue;
                }

                return null;
            }

            error = 0;

            try
            {
                var modules = new Dictionary<string, (ulong, string)>(StringComparer.OrdinalIgnoreCase);
                var entry = new MODULEENTRY32W { dwSize = (uint)sizeof(MODULEENTRY32W) };
                for (bool more = Module32First(snapshot, ref entry); more; more = Module32Next(snapshot, ref entry))
                {
                    modules[new string(entry.szModule)] = ((ulong)entry.modBaseAddr, new string(entry.szExePath));
                }

                return modules;
            }
            finally
            {
                CloseHandle(snapshot);
            }
        }

        return null;
    }

    /// <summary>
    /// The debugging library of the app's runtime, when it may be loaded (see the class remarks and
    /// <see cref="IsTrustedRuntimeFolder"/>): beside the app's <c>coreclr.dll</c>, in this process's own runtime folder or in
    /// another version's folder of the same shared .NET installation.
    /// </summary>
    /// <param name="modules">The app's modules.</param>
    /// <returns>The library's path, or <see langword="null"/>.</returns>
    private static string? TrustedDebuggingLibrary(Dictionary<string, (ulong Base, string Path)> modules)
    {
        if (!modules.TryGetValue("coreclr.dll", out var runtime))
        {
            return null;
        }

        // This process's runtime folder is where its System.Private.CoreLib was loaded from: a self-contained copy's own folder
        // (every release), or the shared runtime's versioned folder of a framework-dependent build (...\dotnet\shared\
        // Microsoft.NETCore.App\10.0.1). A single-file build has no location at all, and then nothing is trusted.
        string? appRuntime = Path.GetDirectoryName(runtime.Path);
        string ownLocation = typeof(object).Assembly.Location;
        string? ownRuntime = string.IsNullOrEmpty(ownLocation) ? null : Path.GetDirectoryName(ownLocation);
        if (appRuntime is null || ownRuntime is null || !IsTrustedRuntimeFolder(appRuntime, ownRuntime))
        {
            return null;
        }

        string library = Path.Combine(appRuntime, "mscordaccore.dll");
        return File.Exists(library) ? library : null;
    }

    /// <summary>
    /// Whether this process may load the debugging library of the runtime in <paramref name="appRuntime"/>: it is this
    /// process's own runtime folder (a self-contained copy, as every release is, runs on the runtime in its own folder, and so
    /// does the helper that reads it, the same program), or another version's folder of the same shared .NET installation (a
    /// framework-dependent build: the tests, and the app started with <c>dotnet</c> from a build folder).
    /// </summary>
    /// <remarks>
    /// Only a folder named <c>Microsoft.NETCore.App</c> holds the versions of a shared installation, so a self-contained copy
    /// never accepts a folder beside its own (<c>%LOCALAPPDATA%\Programs\Other</c> next to <c>…\Programs\BetterClipboard</c>),
    /// which another program could have written: the library is loaded into this process. The first version of this check let
    /// any two folders with one parent pass; the release's self-contained layout showed that this is too wide (CLAUDE.md
    /// §2.86).
    /// </remarks>
    /// <param name="appRuntime">The folder the app's <c>coreclr.dll</c> was loaded from, as Windows lists it.</param>
    /// <param name="ownRuntime">The folder this process's <c>System.Private.CoreLib.dll</c> was loaded from.</param>
    /// <returns>
    /// <see langword="true"/> when the two are the same folder, or two version folders of one shared installation (case does not
    /// matter, as in Windows' paths); <see langword="false"/> for anything else, a drive's root included.
    /// </returns>
    internal static bool IsTrustedRuntimeFolder(string appRuntime, string ownRuntime)
    {
        string app = Path.TrimEndingDirectorySeparator(appRuntime);
        string own = Path.TrimEndingDirectorySeparator(ownRuntime);
        if (string.Equals(app, own, StringComparison.OrdinalIgnoreCase))
        {
            // A drive's root holds no runtime of ours; its parent would be null below anyway, so refuse it here too.
            return Path.GetDirectoryName(own) is not null;
        }

        string? appInstall = Path.GetDirectoryName(app);
        string? ownInstall = Path.GetDirectoryName(own);
        return appInstall is not null
            && ownInstall is not null
            && string.Equals(appInstall, ownInstall, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetFileName(ownInstall), "Microsoft.NETCore.App", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The thread a process made first: BetterClipboard's <c>Main</c> thread, on which WinUI runs its message loop.</summary>
    /// <param name="processId">The process.</param>
    /// <returns>The thread's id, or <see langword="null"/> when the threads could not be read.</returns>
    private static uint? FirstThreadOf(int processId)
    {
        nint snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
        if (snapshot == INVALID_HANDLE_VALUE)
        {
            return null;
        }

        try
        {
            uint? first = null;
            long firstStart = long.MaxValue;
            var entry = new THREADENTRY32 { dwSize = (uint)sizeof(THREADENTRY32) };
            for (bool more = Thread32First(snapshot, ref entry); more; more = Thread32Next(snapshot, ref entry))
            {
                if (entry.th32OwnerProcessID != (uint)processId)
                {
                    continue;
                }

                nint thread = OpenThread(THREAD_QUERY_LIMITED_INFORMATION, bInheritHandle: false, entry.th32ThreadID);
                if (thread == 0)
                {
                    continue;
                }

                try
                {
                    if (GetThreadTimes(thread, out long creation, out _, out _, out _) && creation < firstStart)
                    {
                        firstStart = creation;
                        first = entry.th32ThreadID;
                    }
                }
                finally
                {
                    CloseHandle(thread);
                }
            }

            return first;
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    /// <summary>Holds the app still, walks its UI thread's stack through the debugging library, and lets it go.</summary>
    /// <param name="process">The app's process (with the rights <see cref="Read"/> opened it with).</param>
    /// <param name="modules">Its modules.</param>
    /// <param name="dacPath">The debugging library.</param>
    /// <param name="threadId">The UI thread.</param>
    /// <returns>The stack, or why there is none.</returns>
    private static FrozenStack Walk(nint process, Dictionary<string, (ulong Base, string Path)> modules, string dacPath, uint threadId)
    {
        nint library = NativeLibrary.Load(dacPath);
        var create = (delegate* unmanaged[Stdcall]<Guid*, nint, nint*, int>)NativeLibrary.GetExport(library, "CLRDataCreateInstance");
        var target = new DataTarget(process, modules.ToDictionary(m => m.Key, m => m.Value.Base, StringComparer.OrdinalIgnoreCase));
        var handle = GCHandle.Alloc(target);

        // The data target as COM sees it: a pointer to its vtable, then the handle to the object the callbacks act on.
        var vtable = (nint*)NativeMemory.Alloc(14, (nuint)sizeof(nint));
        var self = (nint*)NativeMemory.Alloc(2, (nuint)sizeof(nint));
        FillVtable(vtable);
        self[0] = (nint)vtable;
        self[1] = GCHandle.ToIntPtr(handle);
        int suspended = NtSuspendProcess(process);
        try
        {
            if (suspended != 0)
            {
                return FrozenStack.Failed($"the app could not be held still (NTSTATUS 0x{suspended:X8})");
            }

            Guid iid = IXCLRDataProcess;
            nint dataProcess;
            int hr = create(&iid, (nint)self, &dataProcess);
            if (hr < 0 || dataProcess == 0)
            {
                return FrozenStack.Failed($"the runtime's debugging library refused the app (0x{hr:X8})");
            }

            try
            {
                return WalkThread(dataProcess, threadId);
            }
            finally
            {
                Release(dataProcess);
            }
        }
        finally
        {
            // Always let the app go, whatever happened: it is ended right after this read, and ending a held process works,
            // but a read that failed may be followed by the app answering again.
            if (suspended == 0)
            {
                NtResumeProcess(process);
            }

            NativeMemory.Free(self);
            NativeMemory.Free(vtable);
            handle.Free();

            // The library stays loaded: this process (FrozenStackCommand) ends right after, and a debugging library may keep
            // threads or callbacks that an unload would pull from under it.
        }
    }

    /// <summary>Walks one thread's stack and words each frame.</summary>
    /// <param name="dataProcess">The library's <c>IXCLRDataProcess</c>.</param>
    /// <param name="threadId">The thread.</param>
    /// <returns>The stack, or why there is none.</returns>
    private static FrozenStack WalkThread(nint dataProcess, uint threadId)
    {
        nint task;
        int hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(dataProcess, GetTaskByOSThreadIdSlot))(dataProcess, threadId, &task);
        if (hr < 0 || task == 0)
        {
            return FrozenStack.Failed($"the UI thread has no .NET state (0x{hr:X8})");
        }

        try
        {
            nint walk;
            hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(task, CreateStackWalkSlot))(task, AllFrames, &walk);
            if (hr < 0 || walk == 0)
            {
                return FrozenStack.Failed($"the UI thread's stack could not be walked (0x{hr:X8})");
            }

            try
            {
                var text = new StringBuilder();
                var name = new char[2048];
                int frames = 0;
                while (frames < MaxFrames)
                {
                    if (FrameText(walk, name) is { } line)
                    {
                        text.Append(line).Append('\n');
                        frames++;
                    }

                    // S_OK: another frame; S_FALSE (1): the end; an error: what was read so far is the stack.
                    if (((delegate* unmanaged[Stdcall]<nint, int>)Slot(walk, StackWalkNextSlot))(walk) != S_OK)
                    {
                        break;
                    }
                }

                return frames > 0 ? FrozenStack.Of(text.ToString().TrimEnd('\n')) : FrozenStack.Failed("the UI thread's stack held no frame");
            }
            finally
            {
                Release(walk);
            }
        }
        finally
        {
            Release(task);
        }
    }

    /// <summary>The current frame of a walk as a line: <c>   at Method(Args)</c> for a method, <c>   [Name]</c> for a runtime frame.</summary>
    /// <param name="walk">The walk.</param>
    /// <param name="name">A buffer for names.</param>
    /// <returns>The line, or <see langword="null"/> when the frame could not be named.</returns>
    private static string? FrameText(nint walk, char[] name)
    {
        nint frame;
        if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(walk, StackWalkGetFrameSlot))(walk, &frame) < 0 || frame == 0)
        {
            return null;
        }

        try
        {
            nint method;
            uint length = 0;
            fixed (char* buffer = name)
            {
                if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(frame, FrameGetMethodInstanceSlot))(frame, &method) == S_OK && method != 0)
                {
                    try
                    {
                        int hr = ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint*, char*, int>)Slot(method, MethodGetNameSlot))(method, 0, (uint)name.Length, &length, buffer);
                        return hr >= 0 && Text(buffer, length, name.Length) is { Length: > 0 } methodName ? "   at " + methodName : null;
                    }
                    finally
                    {
                        Release(method);
                    }
                }

                int code = ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint*, char*, int>)Slot(frame, FrameGetCodeNameSlot))(frame, 0, (uint)name.Length, &length, buffer);
                return code >= 0 && Text(buffer, length, name.Length) is { Length: > 0 } codeName ? "   [" + codeName + "]" : null;
            }
        }
        finally
        {
            Release(frame);
        }
    }

    /// <summary>A name the library wrote: its length counts the closing NUL, and is never trusted past the buffer.</summary>
    /// <param name="buffer">The buffer.</param>
    /// <param name="length">The length the library gave, NUL included.</param>
    /// <param name="capacity">The buffer's size.</param>
    /// <returns>The name, without line breaks.</returns>
    private static string Text(char* buffer, uint length, int capacity)
    {
        int count = (int)Math.Min(length, (uint)capacity);
        var text = new string(buffer, 0, count).TrimEnd('\0');
        return text.ReplaceLineEndings(" ");
    }

    /// <summary>A COM object's vtable entry.</summary>
    /// <param name="instance">The object.</param>
    /// <param name="slot">The slot.</param>
    /// <returns>The function.</returns>
    private static nint Slot(nint instance, int slot) => (*(nint**)instance)[slot];

    /// <summary>Releases a COM object the library handed out.</summary>
    /// <param name="instance">The object.</param>
    private static void Release(nint instance) => ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(instance, ReleaseSlot))(instance);

    /// <summary>Fills the data target's vtable, in <c>ICLRDataTarget</c>'s order (<c>clrdata.idl</c>).</summary>
    /// <param name="vtable">Fourteen entries.</param>
    private static void FillVtable(nint* vtable)
    {
        vtable[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&QueryInterface;
        vtable[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&AddRef;
        vtable[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&ReleaseTarget;
        vtable[3] = (nint)(delegate* unmanaged[Stdcall]<nint, uint*, int>)&GetMachineType;
        vtable[4] = (nint)(delegate* unmanaged[Stdcall]<nint, uint*, int>)&GetPointerSize;
        vtable[5] = (nint)(delegate* unmanaged[Stdcall]<nint, char*, ulong*, int>)&GetImageBase;
        vtable[6] = (nint)(delegate* unmanaged[Stdcall]<nint, ulong, byte*, uint, uint*, int>)&ReadVirtual;
        vtable[7] = (nint)(delegate* unmanaged[Stdcall]<nint, ulong, byte*, uint, uint*, int>)&WriteVirtual;
        vtable[8] = (nint)(delegate* unmanaged[Stdcall]<nint, uint, uint, ulong*, int>)&GetTlsValue;
        vtable[9] = (nint)(delegate* unmanaged[Stdcall]<nint, uint, uint, ulong, int>)&SetTlsValue;
        vtable[10] = (nint)(delegate* unmanaged[Stdcall]<nint, uint*, int>)&GetCurrentThreadId;
        vtable[11] = (nint)(delegate* unmanaged[Stdcall]<nint, uint, uint, uint, byte*, int>)&GetThreadContextOf;
        vtable[12] = (nint)(delegate* unmanaged[Stdcall]<nint, uint, uint, byte*, int>)&SetThreadContextOf;
        vtable[13] = (nint)(delegate* unmanaged[Stdcall]<nint, uint, uint, byte*, uint, byte*, int>)&Request;
    }

    /// <summary>The object behind a data target pointer (its second word holds the handle).</summary>
    /// <param name="self">The data target as COM sees it.</param>
    /// <returns>The object.</returns>
    private static DataTarget TargetOf(nint self) => (DataTarget)GCHandle.FromIntPtr(((nint*)self)[1]).Target!;

    /// <summary><c>IUnknown::QueryInterface</c>: the data target is an <c>ICLRDataTarget</c> and nothing more.</summary>
    /// <param name="self">This object.</param>
    /// <param name="iid">The interface asked for.</param>
    /// <param name="result">The object, or 0.</param>
    /// <returns><c>S_OK</c> or <c>E_NOINTERFACE</c>.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(nint self, Guid* iid, nint* result)
    {
        // The optional interfaces the library may ask for (ICLRDataTarget2, ICLRMetadataLocator, ICLRRuntimeLocator) are
        // refused: a live process has all its memory readable, which is all those would add.
        if (*iid == ICLRDataTarget || *iid == IUnknown)
        {
            *result = self;
            return S_OK;
        }

        *result = 0;
        return E_NOINTERFACE;
    }

    /// <summary><c>IUnknown::AddRef</c>: the object lives until the walk is over, whatever the library counts.</summary>
    /// <param name="self">This object.</param>
    /// <returns>A count (meaningless).</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(nint self) => 1;

    /// <summary><c>IUnknown::Release</c>: see <see cref="AddRef"/>.</summary>
    /// <param name="self">This object.</param>
    /// <returns>A count (meaningless).</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ReleaseTarget(nint self) => 1;

    /// <summary><c>GetMachineType</c>: this process's architecture, which is the app's (the same program).</summary>
    /// <param name="self">This object.</param>
    /// <param name="machine">The <c>IMAGE_FILE_MACHINE_*</c> value.</param>
    /// <returns><c>S_OK</c>, or <c>E_FAIL</c> on an architecture the app does not ship for.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetMachineType(nint self, uint* machine)
    {
        switch (RuntimeInformation.ProcessArchitecture)
        {
            case Architecture.X64:
                *machine = MachineAmd64;
                return S_OK;
            case Architecture.Arm64:
                *machine = MachineArm64;
                return S_OK;
            default:
                return E_FAIL;
        }
    }

    /// <summary><c>GetPointerSize</c>: 8 (the app ships 64-bit only).</summary>
    /// <param name="self">This object.</param>
    /// <param name="size">The size.</param>
    /// <returns><c>S_OK</c>.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetPointerSize(nint self, uint* size)
    {
        *size = (uint)sizeof(nint);
        return S_OK;
    }

    /// <summary><c>GetImageBase</c>: where a module of the app is loaded, by its file name (the library asks for the runtime's).</summary>
    /// <param name="self">This object.</param>
    /// <param name="imagePath">The module's name or path.</param>
    /// <param name="baseAddress">Its base.</param>
    /// <returns><c>S_OK</c>, or <c>E_FAIL</c> for a module the app has not loaded.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetImageBase(nint self, char* imagePath, ulong* baseAddress)
    {
        try
        {
            string name = Path.GetFileName(new string(imagePath));
            if (TargetOf(self).Modules.TryGetValue(name, out ulong found))
            {
                *baseAddress = found;
                return S_OK;
            }

            return E_FAIL;
        }
        catch (Exception)
        {
            // Nothing may leave a function the library calls: an exception through native frames ends this process.
            return E_FAIL;
        }
    }

    /// <summary><c>ReadVirtual</c>: reads the app's memory, as far as it can be read (page by page past a gap).</summary>
    /// <param name="self">This object.</param>
    /// <param name="address">Where.</param>
    /// <param name="buffer">Into.</param>
    /// <param name="size">How many bytes.</param>
    /// <param name="read">How many were read.</param>
    /// <returns><c>S_OK</c> when anything was read; an error when nothing could be.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ReadVirtual(nint self, ulong address, byte* buffer, uint size, uint* read)
    {
        try
        {
            nint process = TargetOf(self).Process;
            if (ReadProcessMemory(process, (nint)address, buffer, size, out nuint done))
            {
                *read = (uint)done;
                return S_OK;
            }

            // One unreadable page fails the whole read: the library often asks for more than it needs, so what can be read
            // is read, page by page, and the count says how far it got.
            uint total = 0;
            while (total < size)
            {
                ulong at = address + total;
                uint chunk = (uint)Math.Min(size - total, 0x1000 - (at & 0xFFF));
                if (!ReadProcessMemory(process, (nint)at, buffer + total, chunk, out done) || done == 0)
                {
                    break;
                }

                total += (uint)done;
            }

            *read = total;
            return total > 0 ? S_OK : E_PARTIAL_COPY;
        }
        catch (Exception)
        {
            *read = 0;
            return E_FAIL;
        }
    }

    /// <summary><c>WriteVirtual</c>: never (a read changes nothing in the app).</summary>
    /// <param name="self">This object.</param>
    /// <param name="address">Unused.</param>
    /// <param name="buffer">Unused.</param>
    /// <param name="size">Unused.</param>
    /// <param name="written">Unused.</param>
    /// <returns><c>E_NOTIMPL</c>.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int WriteVirtual(nint self, ulong address, byte* buffer, uint size, uint* written) => E_NOTIMPL;

    /// <summary><c>GetTLSValue</c>: not needed by a stack walk.</summary>
    /// <param name="self">This object.</param>
    /// <param name="threadId">Unused.</param>
    /// <param name="index">Unused.</param>
    /// <param name="value">Unused.</param>
    /// <returns><c>E_NOTIMPL</c>.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetTlsValue(nint self, uint threadId, uint index, ulong* value) => E_NOTIMPL;

    /// <summary><c>SetTLSValue</c>: never.</summary>
    /// <param name="self">This object.</param>
    /// <param name="threadId">Unused.</param>
    /// <param name="index">Unused.</param>
    /// <param name="value">Unused.</param>
    /// <returns><c>E_NOTIMPL</c>.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetTlsValue(nint self, uint threadId, uint index, ulong value) => E_NOTIMPL;

    /// <summary><c>GetCurrentThreadID</c>: a live process has no "current" thread for the library.</summary>
    /// <param name="self">This object.</param>
    /// <param name="threadId">Unused.</param>
    /// <returns><c>E_NOTIMPL</c>.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetCurrentThreadId(nint self, uint* threadId) => E_NOTIMPL;

    /// <summary><c>GetThreadContext</c>: a thread's registers, read while the app is held still.</summary>
    /// <param name="self">This object.</param>
    /// <param name="threadId">The thread.</param>
    /// <param name="contextFlags">Which registers (<c>ContextFlags</c>).</param>
    /// <param name="contextSize">The caller's buffer size.</param>
    /// <param name="context">The caller's buffer.</param>
    /// <returns><c>S_OK</c>, or <c>E_FAIL</c> when the thread could not be read.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetThreadContextOf(nint self, uint threadId, uint contextFlags, uint contextSize, byte* context)
    {
        try
        {
            (int size, int flagsOffset) = RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                ? (Arm64ContextSize, Arm64FlagsOffset)
                : (Amd64ContextSize, Amd64FlagsOffset);
            nint thread = OpenThread(THREAD_GET_CONTEXT, bInheritHandle: false, threadId);
            if (thread == 0)
            {
                return E_FAIL;
            }

            // GetThreadContext needs a 16-byte aligned CONTEXT, which the caller's buffer may not be.
            byte* aligned = (byte*)NativeMemory.AlignedAlloc((nuint)size, 16);
            try
            {
                new Span<byte>(aligned, size).Clear();
                *(uint*)(aligned + flagsOffset) = contextFlags;
                if (!GetThreadContext(thread, aligned))
                {
                    return E_FAIL;
                }

                Buffer.MemoryCopy(aligned, context, contextSize, Math.Min(contextSize, (uint)size));
                return S_OK;
            }
            finally
            {
                NativeMemory.AlignedFree(aligned);
                CloseHandle(thread);
            }
        }
        catch (Exception)
        {
            return E_FAIL;
        }
    }

    /// <summary><c>SetThreadContext</c>: never.</summary>
    /// <param name="self">This object.</param>
    /// <param name="threadId">Unused.</param>
    /// <param name="contextSize">Unused.</param>
    /// <param name="context">Unused.</param>
    /// <returns><c>E_NOTIMPL</c>.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetThreadContextOf(nint self, uint threadId, uint contextSize, byte* context) => E_NOTIMPL;

    /// <summary><c>Request</c>: no private requests are answered.</summary>
    /// <param name="self">This object.</param>
    /// <param name="requestCode">Unused.</param>
    /// <param name="inSize">Unused.</param>
    /// <param name="input">Unused.</param>
    /// <param name="outSize">Unused.</param>
    /// <param name="output">Unused.</param>
    /// <returns><c>E_NOTIMPL</c>.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Request(nint self, uint requestCode, uint inSize, byte* input, uint outSize, byte* output) => E_NOTIMPL;

    /// <summary>What the data target's functions act on: the app's process and where its modules are.</summary>
    /// <param name="process">The process handle (owned by <see cref="Read"/>).</param>
    /// <param name="modules">Module bases by file name.</param>
    private sealed class DataTarget(nint process, Dictionary<string, ulong> modules)
    {
        /// <summary>The process.</summary>
        public nint Process { get; } = process;

        /// <summary>Module bases by file name.</summary>
        public Dictionary<string, ulong> Modules { get; } = modules;
    }
}
