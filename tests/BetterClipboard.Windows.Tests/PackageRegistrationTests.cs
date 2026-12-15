using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using BetterClipboard.Core.Updates;
using BetterClipboard.Windows.Packaging;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Asking Windows whether a deferred Store update waits (<see cref="PackageRegistration"/>, CLAUDE.md §2.47): what is refused
/// before Windows is asked (a malformed name, a relative library path, a Windows without deferred registrations), libraries
/// that cannot answer (missing, or without the export), which are never remembered so a repaired package is found again, and
/// the Windows App SDK's real library from the NuGet cache, which answers "nothing waits" for package names no PC has.
/// </summary>
/// <remarks>
/// Nothing here installs, registers or changes a package: the only question Windows is asked is about full names no package
/// has. The test folder holds no copy of the library (only the app's build has one), which is why the real one comes from the
/// NuGet cache, the very file the build copies next to <c>BetterClipboard.exe</c>.
/// </remarks>
public sealed class PackageRegistrationTests
{
    /// <summary>A package full name of the shape Windows writes that no package has (<see cref="StoreUpdateTestData.FromFullName"/>).</summary>
    private const string Unknown = StoreUpdateTestData.FromFullName;

    /// <summary>A second such name, a publisher id apart, so a remembered answer for the first could not pass for the second's.</summary>
    private const string OtherUnknown = "BetterClipboard.Tests_1.0.0.0_x64__0000000000001";

    /// <summary>The reason the tests that ask Windows skip below build 26100, which has no deferred registrations.</summary>
    private const string NoDeferredRegistrations =
        "This Windows is older than build 26100: it has no deferred registrations, and the class refuses to ask.";

    /// <summary>
    /// A missing name or library path, a name that is no package full name (also before a relative path, since the name is
    /// checked first) and a library path that is not fully qualified (it would be searched along the DLL search path, where
    /// another program's copy could answer) are refused before anything is loaded or asked, each naming its argument.
    /// </summary>
    [Fact]
    public void Refuses_BeforeAnythingIsAsked()
    {
        string library = Path.Combine(Environment.SystemDirectory, PackageRegistration.LibraryFileName);
        Assert.Equal("packageFullName", Assert.Throws<ArgumentNullException>(() => PackageRegistration.IsPending(null!)).ParamName);
        Assert.Equal("libraryPath", Assert.Throws<ArgumentNullException>(() => PackageRegistration.IsPending(Unknown, null!)).ParamName);
        Assert.Equal("packageFullName", Assert.Throws<ArgumentException>(() => PackageRegistration.IsPending(StoreUpdateTestData.Family, library)).ParamName);
        Assert.Equal("packageFullName", Assert.Throws<ArgumentException>(() => PackageRegistration.IsPending("not a name", "relative.dll")).ParamName);
        Assert.Equal("packageFullName", Assert.Throws<ArgumentException>(() => PackageRegistration.IsPending(Unknown + " --exit", library)).ParamName);
        Assert.Equal("libraryPath", Assert.Throws<ArgumentException>(() => PackageRegistration.IsPending(Unknown, PackageRegistration.LibraryFileName)).ParamName);
        Assert.Equal("libraryPath", Assert.Throws<ArgumentException>(() => PackageRegistration.IsPending(Unknown, @"C:" + PackageRegistration.LibraryFileName)).ParamName);
    }

    /// <summary>The app's own copy of the library is the one next to the program, where the self-contained build puts it.</summary>
    [Fact]
    public void DefaultLibrary_IsTheOneNextToTheProgram() =>
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Microsoft.Internal.FrameworkUdk.dll"), PackageRegistration.DefaultLibraryPath);

    /// <summary>
    /// The Windows App SDK's own library, the one the app ships, answers through its export that nothing waits for full names
    /// no package has, asked again and for another name: the call, its calling convention and the meaning of its answer are
    /// the ones the switch relies on.
    /// </summary>
    [Fact]
    public void TheWindowsAppSdksExport_AnswersNothingWaits_ForUnknownPackages()
    {
        Assert.SkipUnless(DefersRegistrations(), NoDeferredRegistrations);
        string? library = NuGetLibrary();
        Assert.SkipWhen(library is null, "The Windows App SDK's library is not in the NuGet cache (build the solution first).");

        Assert.False(PackageRegistration.IsPending(Unknown, library));
        Assert.False(PackageRegistration.IsPending(OtherUnknown, library));
        Assert.False(PackageRegistration.IsPending(Unknown, library));
    }

    /// <summary>
    /// A library that cannot be loaded is refused each time it is asked for, never remembered: a later call after the package
    /// was repaired finds the file again.
    /// </summary>
    [Fact]
    public void AMissingLibrary_IsRefusedEachTime()
    {
        Assert.SkipUnless(DefersRegistrations(), NoDeferredRegistrations);
        string missing = Path.Combine(AppContext.BaseDirectory, "no-such-folder-" + Guid.NewGuid().ToString("N"), PackageRegistration.LibraryFileName);
        Assert.Throws<DllNotFoundException>(() => PackageRegistration.IsPending(Unknown, missing));
        Assert.Throws<DllNotFoundException>(() => PackageRegistration.IsPending(Unknown, missing));
    }

    /// <summary>
    /// A library without the export (a Windows App SDK that renamed it; here Windows' own kernel32.dll) is refused each time
    /// too, and freed again after each look, since nothing of it is used.
    /// </summary>
    [Fact]
    public void ALibraryWithoutTheExport_IsRefusedEachTime()
    {
        Assert.SkipUnless(DefersRegistrations(), NoDeferredRegistrations);
        string kernel32 = Path.Combine(Environment.SystemDirectory, "kernel32.dll");
        Assert.Throws<EntryPointNotFoundException>(() => PackageRegistration.IsPending(Unknown, kernel32));
        Assert.Throws<EntryPointNotFoundException>(() => PackageRegistration.IsPending(Unknown, kernel32));
    }

    /// <summary>
    /// The public overload asks the program's own copy: in this test folder there is none, so it is refused as missing; where
    /// a build put one there, it answers like the NuGet copy.
    /// </summary>
    [Fact]
    public void ThePublicOverload_AsksTheProgramsOwnCopy()
    {
        Assert.SkipUnless(DefersRegistrations(), NoDeferredRegistrations);
        if (File.Exists(PackageRegistration.DefaultLibraryPath))
        {
            Assert.False(PackageRegistration.IsPending(Unknown));
        }
        else
        {
            Assert.Throws<DllNotFoundException>(() => PackageRegistration.IsPending(Unknown));
        }
    }

    /// <summary>
    /// Below build 26100 Windows is never asked: it has no deferred registrations, and what the export answers there is not
    /// known. Seen only on such a Windows (CI runs newer ones), so it skips everywhere else.
    /// </summary>
    [Fact]
    public void BelowBuild26100_WindowsIsNotAsked()
    {
        Assert.SkipWhen(DefersRegistrations(), "This Windows defers registrations (build 26100 or later): the refusal below it cannot be seen here.");
        Assert.Throws<PlatformNotSupportedException>(() => PackageRegistration.IsPending(Unknown, Path.Combine(Environment.SystemDirectory, "kernel32.dll")));
    }

    /// <summary>Whether this Windows defers registrations (build 26100 and later), the condition the class itself checks.</summary>
    /// <returns><see langword="true"/> from build 26100 on.</returns>
    private static bool DefersRegistrations() => OperatingSystem.IsWindowsVersionAtLeast(10, 0, StoreUpdateRules.MinimumBuild);

    /// <summary>
    /// The Windows App SDK's library for this process's architecture in the NuGet cache, at the version the repository's central
    /// package versions pin (the package that carries it, <c>Microsoft.WindowsAppSDK.InteractiveExperiences</c>): the file the
    /// app's build copies next to <c>BetterClipboard.exe</c>.
    /// </summary>
    /// <returns>Its path, or <see langword="null"/> when the tests do not run from a checkout, or the package was never restored.</returns>
    private static string? NuGetLibrary()
    {
        string? versions = StoreUpdateTestData.FindRepositoryFile("Directory.Packages.props");
        if (versions is null)
        {
            return null;
        }

        var pinned = Regex.Match(File.ReadAllText(versions), @"Include=""Microsoft\.WindowsAppSDK\.InteractiveExperiences"" Version=""([^""]+)""");
        string? architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "win-x64",
            Architecture.Arm64 => "win-arm64",
            Architecture.X86 => "win-x86",
            _ => null,
        };
        if (!pinned.Success || architecture is null)
        {
            return null;
        }

        // NUGET_PACKAGES moves the cache (CI runners may set it); otherwise it is the user's own.
        string root = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } moved
            ? moved
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        string path = Path.Combine(root, "microsoft.windowsappsdk.interactiveexperiences", pinned.Groups[1].Value.ToLowerInvariant(),
            "runtimes-framework", architecture, "native", PackageRegistration.LibraryFileName);
        return File.Exists(path) ? path : null;
    }
}
