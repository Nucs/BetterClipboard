using System.Runtime.InteropServices;
using BetterClipboard.Core.Updates;

namespace BetterClipboard.Windows.Packaging;

/// <summary>
/// Asks Windows whether a newer version of a package waits to be registered until the package's processes have ended:
/// the state a Microsoft Store or winget update is in while a manifest's <c>uap17:UpdateWhileInUse</c> "defer" keeps
/// Windows from closing the running app (CLAUDE.md §2.47, §2.82). The fallback for the Windows App SDK's
/// <c>PackageDeploymentManager.IsPackageRegistrationPending</c>, calling the very function that method calls.
/// </summary>
/// <remarks>
/// <para>
/// <b>Who asks.</b> The app's side of the deferred update, <c>AppController.StoreUpdate.cs</c>, every ten minutes while no
/// update waits (on the thread pool).
/// </para>
/// <para>
/// <b>Why not through the Windows App SDK's class.</b> The app references the Windows App SDK's parts, not its deployment
/// component, and that WinRT class would have to be activated as a registration-free class of the self-contained build;
/// should it not activate in some build or on some PC, the switch into a waiting update would never happen, and the copy
/// that runs would stay the old version until the next sign-in. This class asks
/// <c>Microsoft.Internal.FrameworkUdk.dll</c>'s export <c>PackageManagement_IsPackageRegistrationPending</c> directly,
/// which is what the Windows App SDK does underneath (<c>PackageDeploymentManager::IsPackageRegistrationPendingForUser</c>:
/// <c>THROW_IF_FAILED(::PackageManagement_IsPackageRegistrationPending(userSid, packageFullName, &amp;isPending))</c>).
/// </para>
/// <para>
/// <b>The name to pass</b> is the full name of the package that runs (the old version), never the family name: Windows
/// answers whether a registration waits for that in-use package. The Windows App SDK's own tests do the same (an unknown
/// full name answers <see langword="false"/>, a full name whose newer version was added deferred answers
/// <see langword="true"/>).
/// </para>
/// <para>
/// <b>Lifetime footgun.</b> The library is loaded once per path and never freed: freeing a native library that another
/// part of the process may have loaded too (the Windows App SDK loads this one at the app's start) would pull it from
/// under that code. In the app it is the copy next to <c>BetterClipboard.exe</c>, loaded anyway.
/// </para>
/// <para>
/// <b>Only on Windows 11 24H2 and later</b> (<see cref="StoreUpdateRules.MinimumBuild"/>): older Windows has no deferred
/// registrations, and what the export answers there is not known, so <see cref="IsPending(string)"/> refuses to ask.
/// </para>
/// </remarks>
public static unsafe class PackageRegistration
{
    /// <summary>The Windows App SDK's internal library that holds the export; ships next to the program of every build.</summary>
    internal const string LibraryFileName = "Microsoft.Internal.FrameworkUdk.dll";

    /// <summary>The export <c>PackageDeploymentManager.IsPackageRegistrationPending</c> calls.</summary>
    internal const string ExportName = "PackageManagement_IsPackageRegistrationPending";

    /// <summary>Guards <see cref="Resolved"/>: two threads asking at once must not load or look up twice.</summary>
    private static readonly Lock Gate = new();

    /// <summary>
    /// The export's address per library path, once found. Paths whose library could not be loaded are not remembered:
    /// a later call tries again (the file may have been restored by a repair of the package).
    /// </summary>
    private static readonly Dictionary<string, nint> Resolved = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Where the app's own copy of the library lies: next to the program, which is where the Windows App SDK's
    /// self-contained build puts it (also inside the Store package's folder).
    /// </summary>
    public static string DefaultLibraryPath => Path.Combine(AppContext.BaseDirectory, LibraryFileName);

    /// <summary>
    /// Whether Windows holds a newer version of the package with the given full name, waiting to be registered until
    /// that package's processes have ended. Blocks for a call into Windows' deployment service (milliseconds), so never
    /// on a UI thread.
    /// </summary>
    /// <param name="packageFullName">The running package's full name (<see cref="PackageIdentity.FullName"/>), as
    /// <see cref="StoreUpdateRestart.IsValidFullName"/> accepts it.</param>
    /// <returns><see langword="true"/> while a newer registration waits for the package to stop running.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="packageFullName"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="packageFullName"/> is no package full name.</exception>
    /// <exception cref="PlatformNotSupportedException">Windows older than build 26100, which has no deferred
    /// registrations.</exception>
    /// <exception cref="DllNotFoundException">The library next to the program cannot be loaded (missing or damaged).</exception>
    /// <exception cref="EntryPointNotFoundException">The library has no such export (a Windows App SDK that renamed it).</exception>
    /// <exception cref="COMException">Windows answered with a failure HRESULT; some HRESULTs arrive as the exception .NET maps
    /// them to instead (<see cref="UnauthorizedAccessException"/> for access denied, <see cref="ArgumentException"/> for an
    /// invalid argument, <see cref="NotImplementedException"/>, …), since the HRESULT goes through
    /// <see cref="Marshal.GetExceptionForHR(int, nint)"/>.</exception>
    public static bool IsPending(string packageFullName) => IsPending(packageFullName, DefaultLibraryPath);

    /// <summary>
    /// <see cref="IsPending(string)"/> with the library at a given path: the tests' way to use a copy of the library from
    /// the NuGet cache, since a test's folder has none.
    /// </summary>
    /// <param name="packageFullName">The package full name to ask about.</param>
    /// <param name="libraryPath">The full path of a <c>Microsoft.Internal.FrameworkUdk.dll</c> for this process's
    /// architecture.</param>
    /// <returns><see langword="true"/> while a newer registration waits for the package to stop running.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="packageFullName"/> is no package full name, or
    /// <paramref name="libraryPath"/> is not a full path.</exception>
    /// <exception cref="PlatformNotSupportedException">Windows older than build 26100.</exception>
    /// <exception cref="DllNotFoundException">The library cannot be loaded from <paramref name="libraryPath"/>.</exception>
    /// <exception cref="EntryPointNotFoundException">The library has no <see cref="ExportName"/>.</exception>
    /// <exception cref="COMException">Windows answered with a failure HRESULT (or the exception .NET maps it to, as for
    /// <see cref="IsPending(string)"/>).</exception>
    internal static bool IsPending(string packageFullName, string libraryPath)
    {
        ArgumentNullException.ThrowIfNull(packageFullName);
        ArgumentNullException.ThrowIfNull(libraryPath);

        // Checked here and not only by the callers: a malformed name would reach Windows' deployment service, and a
        // relative library path would be searched along the DLL search path, where another program's copy could answer.
        if (!StoreUpdateRestart.IsValidFullName(packageFullName))
        {
            throw new ArgumentException("Not a package full name.", nameof(packageFullName));
        }

        if (!Path.IsPathFullyQualified(libraryPath))
        {
            throw new ArgumentException("The library's path must be a full path.", nameof(libraryPath));
        }

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, StoreUpdateRules.MinimumBuild))
        {
            throw new PlatformNotSupportedException(
                $"Windows defers package registrations from build {StoreUpdateRules.MinimumBuild} on; this is build {Environment.OSVersion.Version.Build}.");
        }

        var function = (delegate* unmanaged[Stdcall]<nint, char*, int*, int>)Resolve(libraryPath);
        int pending = 0;
        int result;
        fixed (char* name = packageFullName)
        {
            // A null user SID asks about the user this process runs as, as PackageDeploymentManager does. The string is
            // pinned for the call only: the export reads it and keeps no reference.
            result = function(0, name, &pending);
        }

        if (result < 0)
        {
            // -1 as the IErrorInfo: build the exception from the HRESULT alone, never from a stale error object another
            // COM call on this thread left behind (it would name an unrelated failure).
            throw Marshal.GetExceptionForHR(result, -1)!;
        }

        return pending != 0;
    }

    /// <summary>Loads the library at a path (once) and finds the export in it.</summary>
    /// <param name="libraryPath">The library's full path.</param>
    /// <returns>The export's address.</returns>
    /// <exception cref="DllNotFoundException">The library cannot be loaded.</exception>
    /// <exception cref="EntryPointNotFoundException">The library has no <see cref="ExportName"/>.</exception>
    private static nint Resolve(string libraryPath)
    {
        lock (Gate)
        {
            if (Resolved.TryGetValue(libraryPath, out nint known))
            {
                return known;
            }

            // TryLoad with a full path loads exactly that file (no search). A library already loaded from that path
            // (the Windows App SDK's own load in the app) comes back as the same module, its reference count raised once.
            if (!NativeLibrary.TryLoad(libraryPath, out nint library))
            {
                throw new DllNotFoundException($"{LibraryFileName} could not be loaded from the program's folder.");
            }

            if (!NativeLibrary.TryGetExport(library, ExportName, out nint export))
            {
                // Freed again: nothing of it is used, and only this call raised its count. Not remembered, so a later
                // call (after a repair of the package) looks again.
                NativeLibrary.Free(library);
                throw new EntryPointNotFoundException($"{LibraryFileName} has no export {ExportName}.");
            }

            Resolved[libraryPath] = export;
            return export;
        }
    }
}
