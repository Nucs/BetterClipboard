using System.Diagnostics;
using System.Globalization;
using System.Text;
using BetterClipboard.Core;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Updates;
using BetterClipboard.Windows.Diagnostics;
using BetterClipboard.Windows.Shell;
using BetterClipboard.Windows.Updates;
using Microsoft.Win32.SafeHandles;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Packaging;

/// <summary>
/// What the Microsoft Store edition's update switch helper answered: its exit code (CLAUDE.md §2.47). The values are the
/// helper's own constants (<c>StoreUpdateHelper.cs</c>, <c>Helper.Activated</c> and the rest), which a test compares one by
/// one, so a helper that changes a number fails the build's tests instead of being misread here.
/// </summary>
public enum StoreUpdateHelperExit
{
    /// <summary>BetterClipboard runs again: it took its single-instance lock after the helper activated it.</summary>
    Activated = 0,

    /// <summary>
    /// The started BetterClipboard ended with code 0 without taking its lock: it stepped aside (another copy installed, the
    /// welcome not accepted). Nothing runs until the next start by hand or sign-in.
    /// </summary>
    SteppedAside = 1,

    /// <summary>
    /// Nothing was switched: the app called it off, ended or did not say go in time, did not exit in time, or its events or
    /// process were not the ones named. The app still runs (or ended for another reason), on the old version.
    /// </summary>
    NotSwitched = 2,

    /// <summary>Another BetterClipboard took the single-instance lock before the helper could start one.</summary>
    AnotherInstance = 3,

    /// <summary>
    /// BetterClipboard runs again, started through File Explorer (<c>shell:AppsFolder</c>) with its arguments in the marker
    /// file, after every activation failed.
    /// </summary>
    StartedThroughShell = 4,

    /// <summary>
    /// The PowerShell bootstrap could not compile the helper (<c>Add-Type</c>): a broken source, or PowerShell's constrained
    /// language mode. Nothing ran; the bootstrap wrote one line to the helper's log when it could.
    /// </summary>
    SetupFailed = 5,

    /// <summary>
    /// No way of starting BetterClipboard worked (the activations and File Explorer). BetterClipboard has exited and stays
    /// closed until the next start by hand or sign-in.
    /// </summary>
    NotStarted = 6,

    /// <summary>The helper failed with an exception it did not expect (logged as an error).</summary>
    Failed = 7,

    /// <summary>
    /// The helper ran with BetterClipboard's package identity, so it would have kept the package in use and the update
    /// pending; it did nothing.
    /// </summary>
    InsidePackage = 8,

    /// <summary>A dry run (<see cref="StoreUpdateDryRun.Activate"/>) went through to the activation, which it only logged.</summary>
    DryRunActivate = 9,

    /// <summary>A dry run (<see cref="StoreUpdateDryRun.Marker"/>) went through to the activation, then wrote the marker file.</summary>
    DryRunMarker = 10,

    /// <summary>The environment did not hold a valid setup (a missing or malformed variable); nothing was done.</summary>
    InvalidSetup = 11,
}

/// <summary>
/// How far a run of the update switch helper goes: for tests, which must never start BetterClipboard or end the process
/// that runs them.
/// </summary>
public enum StoreUpdateDryRun
{
    /// <summary>The real switch: the helper activates BetterClipboard once the app has exited.</summary>
    None,

    /// <summary>Everything up to the activation, which the helper only logs (exit code <see cref="StoreUpdateHelperExit.DryRunActivate"/>).</summary>
    Activate,

    /// <summary>
    /// Everything up to the activation, then the marker file written as the File Explorer fallback would write it (exit code
    /// <see cref="StoreUpdateHelperExit.DryRunMarker"/>).
    /// </summary>
    Marker,
}

/// <summary>What <see cref="StoreUpdateSwitch.WaitUntilReady"/> found.</summary>
public enum StoreUpdateReadiness
{
    /// <summary>The helper has checked this process and waits for go: the app may exit once it said go.</summary>
    Ready,

    /// <summary>
    /// The helper ended before it said ready (it could not be set up, found no valid setup, or failed): read its exit code
    /// (<see cref="StoreUpdateSwitch.HelperExitCode"/>) and its log.
    /// </summary>
    HelperExited,

    /// <summary>
    /// The helper neither said ready nor ended in time: Windows PowerShell or its compiler stalled. Call the switch off
    /// (<see cref="StoreUpdateSwitch.Dispose"/>); the helper then ends by itself.
    /// </summary>
    TimedOut,
}

/// <summary>
/// Everything the update switch helper needs to know, checked before anything starts (<see cref="Validate"/>). Make it with
/// <see cref="For"/>; tests change single members with a <c>with</c> expression.
/// </summary>
/// <remarks>
/// <para>
/// <b>Checked as the helper checks it, and stricter.</b> The helper refuses a setup it does not like with
/// <see cref="StoreUpdateHelperExit.InvalidSetup"/>, after the app has already started it. Its checks run on .NET Framework
/// (Windows PowerShell 5.1), whose path rules differ from .NET 10's: <see cref="IsFullPath"/> accepts only paths both agree
/// on, so a setup that passes here never fails there.
/// </para>
/// <para>
/// <b>No paths in <see cref="ToString"/>:</b> the log may name a setup, and a data folder's path names the user's account.
/// </para>
/// </remarks>
public sealed record StoreUpdateSwitchSetup
{
    /// <summary>
    /// The package manifest's application id (<c>&lt;Application Id="App"&gt;</c> in <c>packaging/msix/Package.appxmanifest</c>):
    /// the part after the <c>!</c> of the AUMID the helper activates. A test reads the manifest and compares, so renaming the
    /// application there without here fails before a release.
    /// </summary>
    public const string ApplicationId = "App";

    /// <summary>The longest path both .NET 10 and .NET Framework handle without long-path support (MAX_PATH less its NUL).</summary>
    internal const int MaxPathLength = 259;

    /// <summary>The longest name of one folder or file NTFS allows.</summary>
    internal const int MaxSegmentLength = 255;

    /// <summary>
    /// Characters refused in a path beyond the control characters: the ones Windows forbids in names, <c>/</c> (.NET
    /// Framework turns it into <c>\</c>, so the helper's comparison would fail), and <c>~</c> (.NET Framework expands an 8.3
    /// short name, as GitHub's runners have in their temp folder, so the helper's comparison would fail).
    /// </summary>
    private const string RefusedPathCharacters = "\"<>|*?/~";

    /// <summary>
    /// The AUMID the helper activates: <c>&lt;package family&gt;!App</c>. Activating it starts BetterClipboard with the newest
    /// registered version of the package, the update Windows deferred included.
    /// </summary>
    public required string AppUserModelId { get; init; }

    /// <summary>
    /// The package family name: the helper refuses to run with this identity (<see cref="StoreUpdateHelperExit.InsidePackage"/>)
    /// and waits until no other process of the family runs in the session before it activates.
    /// </summary>
    public required string PackageFamilyName { get; init; }

    /// <summary>
    /// The arguments the new BetterClipboard starts with (<see cref="StoreUpdateRestart.ArgumentsFor"/>): letters, digits,
    /// <c>.</c>, <c>_</c>, <c>-</c> and spaces only, so nothing in them needs quoting anywhere on the way.
    /// </summary>
    public required string Arguments { get; init; }

    /// <summary>
    /// The helper's own log (<see cref="StoreUpdateSwitch.LogFileName"/> in the app's log folder): the helper appends its
    /// lines there, and the next BetterClipboard copies them into its own log and deletes the file.
    /// </summary>
    public required string LogPath { get; init; }

    /// <summary>
    /// Where the File Explorer fallback leaves the new process's arguments (<see cref="StoreUpdateMarker.FileName"/> in the
    /// data folder): File Explorer starts an app without arguments, so the started app reads them from there.
    /// </summary>
    public required string MarkerPath { get; init; }

    /// <summary>
    /// The single-instance lock's name (<see cref="AppPaths.InstanceLockName"/>): the helper does not start a BetterClipboard
    /// while another one holds it, and knows the started one runs once it is taken.
    /// </summary>
    public required string InstanceLockName { get; init; }

    /// <summary>The app's process id: the helper waits for that process to exit after go.</summary>
    public int AppProcessId { get; init; } = Environment.ProcessId;

    /// <summary>
    /// The app's start time (<see cref="WatchedProcess.CurrentStartTicks"/>): with the id, it names the process beyond doubt,
    /// so a process that got the same id later is never taken for the app.
    /// </summary>
    public long AppStartTicks { get; init; } = WatchedProcess.CurrentStartTicks();

    /// <summary>How far the helper goes (<see cref="StoreUpdateDryRun.None"/> for the real switch).</summary>
    public StoreUpdateDryRun DryRun { get; init; } = StoreUpdateDryRun.None;

    /// <summary>
    /// Windows PowerShell 5.1 (<see cref="ScriptUpdateInstaller.DefaultPowerShellPath"/>): the program outside the package
    /// that compiles and runs the helper. PowerShell 7 would do as well, but is not on every PC.
    /// </summary>
    public string PowerShellPath { get; init; } = ScriptUpdateInstaller.DefaultPowerShellPath;

    /// <summary>
    /// The setup for this process: the package's AUMID, its paths, and this process's id and start time.
    /// </summary>
    /// <param name="paths">The app's folders (the log folder, the data folder, the instance lock's name).</param>
    /// <param name="packageFamilyName">The running package's family name (<see cref="PackageIdentity.FamilyName"/>).</param>
    /// <param name="arguments">The new process's arguments (<see cref="StoreUpdateRestart.ArgumentsFor"/>).</param>
    /// <returns>The setup, not yet checked: <see cref="StoreUpdateSwitch.Start(StoreUpdateSwitchSetup)"/> checks it.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static StoreUpdateSwitchSetup For(AppPaths paths, string packageFamilyName, string arguments)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(packageFamilyName);
        ArgumentNullException.ThrowIfNull(arguments);
        return new StoreUpdateSwitchSetup
        {
            AppUserModelId = packageFamilyName + "!" + ApplicationId,
            PackageFamilyName = packageFamilyName,
            Arguments = arguments,
            LogPath = Path.Combine(paths.LogDirectory, StoreUpdateSwitch.LogFileName),
            MarkerPath = Path.Combine(paths.DataDirectory, StoreUpdateMarker.FileName),
            InstanceLockName = paths.InstanceLockName,
        };
    }

    /// <summary>
    /// Checks every member as the helper will, and stricter (see the type's remarks): a setup that passes is one the helper
    /// accepts.
    /// </summary>
    /// <remarks>
    /// The exception names the member (its <see cref="ArgumentException.ParamName"/>), never the value: the value may be a
    /// path with the user's account in it, and the message goes to the log.
    /// </remarks>
    /// <exception cref="ArgumentException">A member is missing or malformed.</exception>
    public void Validate()
    {
        if (!IsSafe(PackageFamilyName, 64, "._-"))
        {
            throw new ArgumentException("The package family name is not one Windows makes.", nameof(PackageFamilyName));
        }

        // The AUMID must be this family's: an activation of another package's app would start something else entirely.
        if (!IsAppUserModelId(AppUserModelId) || !AppUserModelId.StartsWith(PackageFamilyName + "!", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The application's AUMID is malformed or not the package's.", nameof(AppUserModelId));
        }

        if (!IsSafe(Arguments, 1024, "._- "))
        {
            throw new ArgumentException("The arguments hold a character the helper does not pass on.", nameof(Arguments));
        }

        if (!IsLocalName(InstanceLockName))
        {
            throw new ArgumentException("The instance lock's name is not a Local\\ name of letters, digits, '.', '_' and '-'.", nameof(InstanceLockName));
        }

        if (!IsFullPath(LogPath, StoreUpdateSwitch.LogFileName))
        {
            throw new ArgumentException("The helper's log path is not a full drive path both .NET versions agree on.", nameof(LogPath));
        }

        if (!IsFullPath(MarkerPath, StoreUpdateMarker.FileName))
        {
            throw new ArgumentException("The marker path is not a full drive path both .NET versions agree on.", nameof(MarkerPath));
        }

        if (AppProcessId <= 0)
        {
            throw new ArgumentException("The app's process id must be positive.", nameof(AppProcessId));
        }

        // 0 is what WatchedProcess answers when Windows cannot tell: the helper could not name the app then.
        if (AppStartTicks <= 0)
        {
            throw new ArgumentException("The app's start time is unknown.", nameof(AppStartTicks));
        }

        if (!Enum.IsDefined(DryRun))
        {
            throw new ArgumentException("The dry-run mode is not one the helper knows.", nameof(DryRun));
        }

        if (string.IsNullOrEmpty(PowerShellPath) || !Path.IsPathFullyQualified(PowerShellPath))
        {
            throw new ArgumentException("Windows PowerShell's path must be a full path.", nameof(PowerShellPath));
        }
    }

    /// <summary>A description for the log that names no path (see the type's remarks).</summary>
    /// <returns>The AUMID, the app's process id and the dry-run mode.</returns>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"StoreUpdateSwitchSetup {{ {AppUserModelId}, app process {AppProcessId}, dry run {DryRun} }}");

    /// <summary>
    /// The helper's own check of a short value: not empty, at most <paramref name="maxLength"/> characters, and only ASCII
    /// letters, digits and the characters in <paramref name="extra"/>. Mirrors the helper's <c>IsSafe</c> exactly.
    /// </summary>
    /// <param name="text">The value; <see langword="null"/> is refused.</param>
    /// <param name="maxLength">The most characters allowed.</param>
    /// <param name="extra">The characters allowed besides ASCII letters and digits.</param>
    /// <returns>Whether the value passes.</returns>
    internal static bool IsSafe(string? text, int maxLength, string extra)
    {
        if (string.IsNullOrEmpty(text) || text.Length > maxLength)
        {
            return false;
        }

        foreach (char ch in text)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && !extra.Contains(ch, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The helper's check of an AUMID: a safe value with exactly one <c>!</c>, neither first nor last. Mirrors the helper's
    /// <c>IsAppUserModelId</c> exactly.
    /// </summary>
    /// <param name="text">The AUMID; <see langword="null"/> is refused.</param>
    /// <returns>Whether it passes.</returns>
    internal static bool IsAppUserModelId(string? text)
    {
        if (!IsSafe(text, 200, "._-!"))
        {
            return false;
        }

        int bang = text!.IndexOf('!', StringComparison.Ordinal);
        return bang > 0 && bang == text.LastIndexOf('!') && bang < text.Length - 1;
    }

    /// <summary>
    /// The helper's check of a kernel object's name: <c>Local\</c> and a safe name, so it stays in this session's namespace.
    /// Mirrors the helper's <c>IsLocalName</c> exactly.
    /// </summary>
    /// <param name="text">The name; <see langword="null"/> is refused.</param>
    /// <returns>Whether it passes.</returns>
    internal static bool IsLocalName(string? text)
    {
        const string Local = "Local\\";
        return text is not null && text.StartsWith(Local, StringComparison.Ordinal) && IsSafe(text[Local.Length..], 200, "._-");
    }

    /// <summary>
    /// Whether a path is a full drive path to a file named <paramref name="fileName"/> that .NET 10 and .NET Framework both
    /// take as written: stricter than the helper's own check, which compares the path with what .NET Framework's
    /// <c>Path.GetFullPath</c> makes of it.
    /// </summary>
    /// <param name="path">The path; <see langword="null"/> is refused.</param>
    /// <param name="fileName">The file name it must end in (compared without regard to case).</param>
    /// <returns>Whether the path passes.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why stricter.</b> The two runtimes normalize differently: .NET Framework turns <c>/</c> into <c>\</c>, trims a
    /// folder's trailing dots and spaces, expands 8.3 short names (a path with <c>~</c>) and can refuse paths of 260
    /// characters or more (where Windows' long paths are off), where .NET 10 keeps all of these. The helper refuses a path
    /// whose normalized form differs, so this check
    /// refuses each of them first: only drive paths (<c>X:\</c>), at most <see cref="MaxPathLength"/> characters, no control
    /// character and none of <see cref="RefusedPathCharacters"/>, <c>:</c> only after the drive letter, and every folder and
    /// file name not empty, at most <see cref="MaxSegmentLength"/> characters, without white space at either end or a dot at
    /// its end.
    /// </para>
    /// <para>
    /// <b>The cost:</b> a data folder whose path has a real <c>~</c> in a folder name is refused too, and the switch then
    /// never runs on that PC (the update still applies at the next start by hand or sign-in).
    /// </para>
    /// </remarks>
    internal static bool IsFullPath(string? path, string fileName)
    {
        if (string.IsNullOrEmpty(path) || path.Length < 4 || path.Length > MaxPathLength)
        {
            return false;
        }

        if (!char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\')
        {
            return false;
        }

        for (int i = 0; i < path.Length; i++)
        {
            char ch = path[i];
            if (ch < ' ' || RefusedPathCharacters.Contains(ch, StringComparison.Ordinal) || (ch == ':' && i != 1))
            {
                return false;
            }
        }

        foreach (string segment in path[3..].Split('\\'))
        {
            if (segment.Length == 0
                || segment.Length > MaxSegmentLength
                || char.IsWhiteSpace(segment[0])
                || char.IsWhiteSpace(segment[^1])
                || segment[^1] == '.')
            {
                return false;
            }
        }

        try
        {
            return Path.IsPathFullyQualified(path)
                && string.Equals(Path.GetFullPath(path), path, StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            // Whatever .NET 10 cannot normalize, .NET Framework would not either: refused.
            return false;
        }
    }
}

/// <summary>
/// The Microsoft Store edition's update switch (CLAUDE.md §2.47): starts the helper that restarts BetterClipboard into the
/// version Windows deferred, and tells it when to go. One instance per attempt.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a helper outside the package.</b> With <c>uap17:UpdateWhileInUse="defer"</c> in the package's manifest, an update of
/// a running BetterClipboard waits, registered but pending, until no process of the package runs. BetterClipboard cannot start
/// its next version itself, since anything it starts that keeps the package's identity keeps the package in use. Windows
/// PowerShell, another program, runs outside the package (CLAUDE.md §2.47); it compiles the helper (<c>Add-Type</c>), waits for
/// BetterClipboard to exit, waits for the package's last process to end, and activates the app's AUMID, which starts the
/// new version.
/// </para>
/// <para>
/// <b>Who starts it.</b> The app's side, <c>AppController.StoreUpdate.cs</c>, once Windows holds an update and the moment is
/// quiet (<see cref="StoreUpdateRules"/>); the manifest declares the defer, so without that side a running copy would stay on
/// its old version until the next sign-in. The tests start it only as a dry run.
/// </para>
/// <para>
/// <b>The protocol</b>, through three manual-reset events with a random token in their names (<see cref="CrashWatch.NewToken"/>):
/// the helper opens them, checks that the named process is this one (its id and start time), sets <i>Ready</i>, and waits up to
/// 120 s for <i>Go</i>, <i>Cancel</i> or this process's end. Go means "I exit now: start the new version"; Cancel and an end
/// without Go mean "stop". So the app exits only after the helper is known to wait for it, and a helper never starts a
/// BetterClipboard the app did not hand over to it.
/// </para>
/// <para>
/// <b>What the app is to do:</b> <see cref="Start(StoreUpdateSwitchSetup)"/> on the thread pool, then
/// <see cref="WaitUntilReady"/>; then, on the UI thread, a last look whether the moment is still quiet, and either
/// <see cref="Go"/> (and exit only when it answered <see langword="true"/>) or <see cref="Dispose"/>, which calls the switch off.
/// </para>
/// <para>
/// <b>Never ends the helper.</b> A helper left waiting ends by itself (at most 120 s for Go, 60 s for the exit, 60 s for the
/// package's processes, 60 s for the started app); ending it from here could leave BetterClipboard closed after the app had
/// already exited.
/// </para>
/// </remarks>
public sealed class StoreUpdateSwitch : IDisposable
{
    /// <summary>
    /// The helper's log file's name, in the app's log folder. Not <c>betterclipboard-*.log</c>-dated like the app's own: the
    /// next BetterClipboard copies its lines into its own log and deletes it.
    /// </summary>
    public const string LogFileName = "betterclipboard-store-update.log";

    /// <summary>The embedded resource holding the helper's C# source (the Windows project file names it so).</summary>
    internal const string HelperResourceName = "BetterClipboard.Windows.Packaging.StoreUpdateHelper.cs";

    /// <summary>
    /// The most characters the stripped source may have: it travels in one environment variable, whose value Windows limits
    /// to 32,767 characters with its NUL.
    /// </summary>
    internal const int MaxSourceLength = 32_766;

    /// <summary>The prefix of every environment variable the helper reads (the helper's own <c>Prefix</c>).</summary>
    internal const string VariablePrefix = "BETTERCLIPBOARD_SU_";

    /// <summary>
    /// The PowerShell script that compiles and runs the helper (passed as <c>-EncodedCommand</c>, so nothing in it needs
    /// quoting). Exit codes: 5 when <c>Add-Type</c> fails (with a line in the helper's log when its path looks right), 7 when
    /// the helper throws past its own catch, otherwise the helper's own answer.
    /// </summary>
    /// <remarks>
    /// <c>-IgnoreWarnings</c>: Windows PowerShell treats a compiler warning as an error otherwise, and a warning a future
    /// compiler adds must not stop the switch. The repository's compile check runs without it, so a warning is still seen
    /// there.
    /// </remarks>
    internal const string Bootstrap = """
        $ErrorActionPreference = 'Stop'
        try {
            Add-Type -TypeDefinition $env:BETTERCLIPBOARD_SU_SOURCE -IgnoreWarnings
        } catch {
            $e = $_
            try {
                $log = $env:BETTERCLIPBOARD_SU_LOG
                if ([IO.Path]::GetFileName($log) -eq 'betterclipboard-store-update.log') {
                    $m = $e.Exception.Message -replace '\s+', ' '
                    if ($m.Length -gt 400) { $m = $m.Substring(0, 400) }
                    $stamp = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss.fff', [Globalization.CultureInfo]::InvariantCulture)
                    [IO.File]::AppendAllText($log, $stamp + ' ERR The helper could not be set up: ' + $m + "`r`n", (New-Object Text.UTF8Encoding($false)))
                }
            } catch {}
            exit 5
        }
        try { $code = [BetterClipboardStoreUpdate.Helper]::Run() } catch { exit 7 }
        exit $code
        """;

    /// <summary>
    /// How long after the helper said ready the app may still say go. The helper stops waiting after
    /// <see cref="HelperGoWait"/>; a go after that would make the app exit with nobody left to start it again, so the app
    /// keeps a margin of half a minute.
    /// </summary>
    internal static readonly TimeSpan GoDeadline = TimeSpan.FromSeconds(90);

    /// <summary>How long the helper waits for go after it said ready (the helper's own <c>GoWait</c>; a test compares them).</summary>
    internal static readonly TimeSpan HelperGoWait = TimeSpan.FromMilliseconds(120_000);

    /// <summary>Guards <see cref="saidGo"/>, <see cref="calledOff"/>, <see cref="readySeenAt"/> and disposal.</summary>
    private readonly Lock gate = new();

    /// <summary>Set by the helper once it checked this process and waits for go.</summary>
    private readonly EventWaitHandle ready;

    /// <summary>Set by the app: "I exit now; start the new version once I am gone".</summary>
    private readonly EventWaitHandle go;

    /// <summary>Set by the app: "stop; this attempt is over".</summary>
    private readonly EventWaitHandle cancel;

    /// <summary>The helper's process handle (owned; closed with <see cref="helperWait"/>).</summary>
    private readonly SafeWaitHandle helperHandle;

    /// <summary>A wait handle over <see cref="helperHandle"/>: signaled once the helper's process ended.</summary>
    private readonly ProcessWaitHandle helperWait;

    /// <summary>Whether <see cref="Go"/> set the go event (after which nothing calls the switch off).</summary>
    private bool saidGo;

    /// <summary>Whether the cancel event was set (by <see cref="CallOff"/> or <see cref="Dispose"/>).</summary>
    private bool calledOff;

    /// <summary>When <see cref="WaitUntilReady"/> first saw the helper ready (a <see cref="Stopwatch"/> timestamp; 0 = not yet).</summary>
    private long readySeenAt;

    /// <summary>Whether <see cref="Dispose"/> ran.</summary>
    private volatile bool disposed;

    /// <summary>Wraps a started helper and the events it talks through.</summary>
    /// <param name="ready">The ready event (owned from now on).</param>
    /// <param name="go">The go event (owned from now on).</param>
    /// <param name="cancel">The cancel event (owned from now on).</param>
    /// <param name="helperHandle">The helper's process handle (owned from now on).</param>
    /// <param name="helperProcessId">The helper's process id.</param>
    private StoreUpdateSwitch(EventWaitHandle ready, EventWaitHandle go, EventWaitHandle cancel, SafeWaitHandle helperHandle, int helperProcessId)
    {
        this.ready = ready;
        this.go = go;
        this.cancel = cancel;
        this.helperHandle = helperHandle;
        helperWait = new ProcessWaitHandle(helperHandle);
        HelperProcessId = helperProcessId;
    }

    /// <summary>The helper's process id (Windows PowerShell's), for the log.</summary>
    public int HelperProcessId { get; }

    /// <summary>
    /// The helper's exit code once it ended (compare with <see cref="StoreUpdateHelperExit"/>); <see langword="null"/> while it
    /// runs, after <see cref="Dispose"/>, or when Windows cannot tell.
    /// </summary>
    public int? HelperExitCode
    {
        get
        {
            bool added = false;
            try
            {
                // The handle may be closed by a Dispose on another thread at any moment: holding a reference keeps the
                // number valid for the two calls.
                helperHandle.DangerousAddRef(ref added);
                nint process = helperHandle.DangerousGetHandle();
                return WaitForSingleObject(process, 0) == WAIT_OBJECT_0 && GetExitCodeProcess(process, out uint code) ? unchecked((int)code) : null;
            }
            catch (ObjectDisposedException)
            {
                return null;
            }
            finally
            {
                if (added)
                {
                    helperHandle.DangerousRelease();
                }
            }
        }
    }

    /// <summary>
    /// Starts the helper (see the type's remarks): checks the setup, creates the three events, and starts Windows PowerShell
    /// with the helper's source and the setup in its environment. Returns at once; the helper takes seconds to be ready.
    /// </summary>
    /// <param name="setup">What the helper needs (<see cref="StoreUpdateSwitchSetup.For"/>).</param>
    /// <returns>The switch; dispose it once the attempt is over (that calls it off unless it said go).</returns>
    /// <remarks>Not on the UI thread: it reads the embedded source and starts a process (milliseconds, but blocking).</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="setup"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The setup is malformed (<see cref="StoreUpdateSwitchSetup.Validate"/>).</exception>
    /// <exception cref="InvalidOperationException">
    /// The helper's source is missing or too long, or an event of this attempt's name exists already.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">An event's name is held by an object this account may not open.</exception>
    /// <exception cref="WaitHandleCannotBeOpenedException">An event's name is held by another kind of object.</exception>
    /// <exception cref="IOException">Windows could not create an event.</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">Windows could not start Windows PowerShell.</exception>
    public static StoreUpdateSwitch Start(StoreUpdateSwitchSetup setup) => Start(setup, null);

    /// <summary>
    /// <see cref="Start(StoreUpdateSwitchSetup)"/> with a chance to change the helper's environment before it starts: for
    /// tests that hand it a broken source or a missing variable.
    /// </summary>
    /// <param name="setup">What the helper needs.</param>
    /// <param name="editEnvironment">Changes the variables (by name, without regard to case) before the start; <see langword="null"/> for none.</param>
    /// <returns>The switch.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setup"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The setup is malformed, or the edit left a variable name Windows refuses.</exception>
    /// <exception cref="InvalidOperationException">
    /// The helper's source is missing or too long, or an event of this attempt's name exists already.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">An event's name is held by an object this account may not open.</exception>
    /// <exception cref="WaitHandleCannotBeOpenedException">An event's name is held by another kind of object.</exception>
    /// <exception cref="IOException">Windows could not create an event.</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">Windows could not start Windows PowerShell.</exception>
    internal static StoreUpdateSwitch Start(StoreUpdateSwitchSetup setup, Action<Dictionary<string, string>>? editEnvironment)
    {
        ArgumentNullException.ThrowIfNull(setup);
        setup.Validate();
        string source = StripSource(ReadHelperSource());
        string token = CrashWatch.NewToken();
        string readyName = EventName(token, "Ready");
        string goName = EventName(token, "Go");
        string cancelName = EventName(token, "Cancel");

        EventWaitHandle? ready = null;
        EventWaitHandle? go = null;
        EventWaitHandle? cancel = null;
        try
        {
            ready = CreateNew(readyName);
            go = CreateNew(goName);
            cancel = CreateNew(cancelName);

            Dictionary<string, string> environment = BuildEnvironment(setup, source, readyName, goName, cancelName);
            editEnvironment?.Invoke(environment);

            // The system folder as working folder: nothing of the user's or the package's is held open while it runs. No
            // console window: PowerShell and its compiler are console programs, and the user must not see either.
            using QuietProcess started = QuietProcess.Start(
                setup.PowerShellPath,
                BuildArguments(),
                Environment.SystemDirectory,
                noConsoleWindow: true,
                environment);
            int helperId = started.Id;

            // The handle leaves the QuietProcess for a SafeWaitHandle, so a wait can never outlive it (a SafeHandle stays
            // open while a wait holds it) and Dispose closes it exactly once.
            var handle = new SafeWaitHandle(started.DetachHandle(), ownsHandle: true);
            return new StoreUpdateSwitch(ready, go, cancel, handle, helperId);
        }
        catch
        {
            // Closing the events removes their names: a helper that started already then finds nothing to open, or finds
            // its own handles never signaled, and ends by itself without switching.
            cancel?.Dispose();
            go?.Dispose();
            ready?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Waits until the helper says it is ready (it checked this process and waits for go), ends, or the time runs out.
    /// </summary>
    /// <param name="timeout">How long to wait at most (<see cref="StoreUpdateRules.HelperReady"/>).</param>
    /// <param name="cancellationToken">Ends the wait early (the app's exit).</param>
    /// <returns>What happened (<see cref="StoreUpdateReadiness"/>).</returns>
    /// <remarks>Blocks: on the thread pool, never on the UI thread.</remarks>
    /// <exception cref="ObjectDisposedException">The switch was disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is negative (other than infinite) or too long.</exception>
    public StoreUpdateReadiness WaitUntilReady(TimeSpan timeout, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        int signaled = WaitHandle.WaitAny([ready, helperWait, cancellationToken.WaitHandle], timeout);
        switch (signaled)
        {
            case 0:
                NoteReady();
                return StoreUpdateReadiness.Ready;

            case 1:
                // WaitAny reports the lowest signaled index, so the ready event was not set when the helper's end was seen.
                // A ready set after that changes nothing: a helper that has ended can no longer wait for go, so it is no
                // switch to go on with whatever it said last.
                return StoreUpdateReadiness.HelperExited;

            case 2:
                throw new OperationCanceledException(cancellationToken);

            default:
                return StoreUpdateReadiness.TimedOut;
        }
    }

    /// <summary>Waits for the helper's process to end.</summary>
    /// <param name="timeout">How long to wait at most.</param>
    /// <returns>Whether it ended within the time.</returns>
    /// <remarks>For tests and for a caller that wants the helper's answer before going on; the app never waits for it.</remarks>
    /// <exception cref="ObjectDisposedException">The switch was disposed.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is negative (other than infinite) or too long.</exception>
    public bool WaitForHelperExit(TimeSpan timeout)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return helperWait.WaitOne(timeout);
    }

    /// <summary>
    /// Tells the helper to go: the app exits now, and the helper starts the new version once it is gone. Answers whether it
    /// was told: exit only on <see langword="true"/>.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when the go event is set (also on a second call); <see langword="false"/> when the helper is not
    /// known to wait for it: <see cref="WaitUntilReady"/> never answered <see cref="StoreUpdateReadiness.Ready"/>, more than
    /// <see cref="GoDeadline"/> passed since it did, or the helper's process ended. The caller then disposes the switch and
    /// stays.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The switch was disposed.</exception>
    /// <exception cref="InvalidOperationException">The switch was called off (<see cref="CallOff"/>).</exception>
    public bool Go()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (calledOff)
            {
                throw new InvalidOperationException("This Store update switch was called off; it cannot go any more.");
            }

            if (saidGo)
            {
                return true;
            }

            // Not seen ready: the helper may not have checked this process yet, and if the app exited now the helper would
            // find it gone and start nothing.
            if (readySeenAt == 0)
            {
                return false;
            }

            // Too late: the helper may have stopped waiting for go, and nobody would start BetterClipboard again.
            if (Stopwatch.GetElapsedTime(readySeenAt) > GoDeadline)
            {
                return false;
            }

            // The helper ended (it failed, or something ended it): nobody waits for this process's exit.
            if (helperWait.WaitOne(0))
            {
                return false;
            }

            saidGo = true;
            go.Set();
            return true;
        }
    }

    /// <summary>
    /// Calls the switch off: the helper stops waiting and ends without starting anything. Too late once go was said.
    /// </summary>
    /// <returns><see langword="true"/> when the switch is off (also when it already was); <see langword="false"/> when go was said.</returns>
    public bool CallOff()
    {
        lock (gate)
        {
            if (saidGo)
            {
                return false;
            }

            if (!calledOff && !disposed)
            {
                calledOff = true;
                cancel.Set();
            }

            return true;
        }
    }

    /// <summary>
    /// Ends this attempt on the app's side: calls the switch off unless go was said, and closes the events and the helper's
    /// handle. The helper keeps running until it is done; it is never ended from here (see the type's remarks).
    /// </summary>
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            // Before the handles close: a helper that waits must see Cancel, not merely an app that is still there. After go
            // nothing is set, and the helper's own handles keep the events alive for it.
            if (!saidGo && !calledOff)
            {
                calledOff = true;
                cancel.Set();
            }

            disposed = true;
            ready.Dispose();
            go.Dispose();
            cancel.Dispose();
            helperWait.Dispose();
        }
    }

    /// <summary>
    /// The words for a helper's exit code in the log: the helper's own (its <c>NameOf</c>, which a test compares), and the
    /// bootstrap's 5, which the helper never answers itself.
    /// </summary>
    /// <param name="code">The exit code (<see cref="HelperExitCode"/>).</param>
    /// <returns>A short phrase; "unknown" for a code no part of the switch answers.</returns>
    public static string DescribeExit(int code) => code switch
    {
        (int)StoreUpdateHelperExit.Activated => "activated",
        (int)StoreUpdateHelperExit.SteppedAside => "stepped aside",
        (int)StoreUpdateHelperExit.NotSwitched => "not switched",
        (int)StoreUpdateHelperExit.AnotherInstance => "another BetterClipboard runs",
        (int)StoreUpdateHelperExit.StartedThroughShell => "started through File Explorer",
        (int)StoreUpdateHelperExit.SetupFailed => "the helper could not be set up (PowerShell's Add-Type)",
        (int)StoreUpdateHelperExit.NotStarted => "not started",
        (int)StoreUpdateHelperExit.Failed => "failed",
        (int)StoreUpdateHelperExit.InsidePackage => "inside the package",
        (int)StoreUpdateHelperExit.DryRunActivate => "dry run (activation)",
        (int)StoreUpdateHelperExit.DryRunMarker => "dry run (marker)",
        (int)StoreUpdateHelperExit.InvalidSetup => "invalid setup",
        _ => "unknown",
    };

    /// <summary>
    /// Whether a helper's exit code means every later attempt of the same process would end the same way, so the app stops
    /// trying until its next start: a helper Windows PowerShell cannot compile (<see cref="StoreUpdateHelperExit.SetupFailed"/>,
    /// as under PowerShell's constrained language mode, which a policy keeps on), one that runs inside the package
    /// (<see cref="StoreUpdateHelperExit.InsidePackage"/>), and a setup the helper refuses
    /// (<see cref="StoreUpdateHelperExit.InvalidSetup"/>). Every other answer is worth another try at a later quiet moment.
    /// </summary>
    /// <param name="code">The exit code (<see cref="HelperExitCode"/>).</param>
    /// <returns><see langword="true"/> for the three lasting failures.</returns>
    public static bool IsLasting(int code) =>
        code is (int)StoreUpdateHelperExit.SetupFailed or (int)StoreUpdateHelperExit.InsidePackage or (int)StoreUpdateHelperExit.InvalidSetup;

    /// <summary>
    /// The helper's source as it travels: every line trimmed, lines that start with <c>//</c> (the documentation) and blank
    /// lines left out, joined with line feeds. A third of the size, so it fits one environment variable.
    /// </summary>
    /// <param name="source">The helper's source as embedded.</param>
    /// <returns>The stripped source.</returns>
    /// <remarks>
    /// Safe only because the helper has no multi-line string: trimming would change one. The repository's compile check
    /// (Windows PowerShell 5.1's <c>Add-Type</c> on the stripped text) and the dry-run tests prove the result compiles and runs.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The stripped source is longer than <see cref="MaxSourceLength"/>.</exception>
    internal static string StripSource(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var kept = new List<string>();
        foreach (string line in source.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            kept.Add(trimmed);
        }

        string stripped = string.Join('\n', kept);
        if (stripped.Length > MaxSourceLength)
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"The update switch helper's source has {stripped.Length:N0} characters without its comments; an environment variable holds at most {MaxSourceLength:N0}."));
        }

        return stripped;
    }

    /// <summary>Reads the helper's C# source from this assembly's resources.</summary>
    /// <returns>The source as written (UTF-8, its byte order mark taken off if it has one).</returns>
    /// <exception cref="InvalidOperationException">The resource is missing (a build that left it out).</exception>
    internal static string ReadHelperSource()
    {
        using Stream? stream = typeof(StoreUpdateSwitch).Assembly.GetManifestResourceStream(HelperResourceName);
        if (stream is null)
        {
            throw new InvalidOperationException("The update switch helper's source is missing from BetterClipboard.Windows.dll.");
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Windows PowerShell's arguments: no logo, profile or prompts, no execution policy (an encoded command is no script
    /// file anyway), and <see cref="Bootstrap"/> as UTF-16 in Base64.
    /// </summary>
    /// <returns>The arguments, ready to append after the quoted program.</returns>
    internal static string BuildArguments() =>
        "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand "
        + Convert.ToBase64String(Encoding.Unicode.GetBytes(Bootstrap));

    /// <summary>
    /// The helper's environment: every variable it reads set explicitly (an inherited value of the same name never takes
    /// effect), and Windows PowerShell's own module folders (see the remarks).
    /// </summary>
    /// <param name="setup">The checked setup.</param>
    /// <param name="source">The stripped source.</param>
    /// <param name="readyName">The ready event's name.</param>
    /// <param name="goName">The go event's name.</param>
    /// <param name="cancelName">The cancel event's name.</param>
    /// <returns>The variables to lay over this process's environment, by name without regard to case.</returns>
    /// <remarks>
    /// <b>The module path.</b> A <c>PSModulePath</c> inherited from PowerShell 7, or a user's own, makes Windows PowerShell
    /// load the wrong <c>Microsoft.PowerShell.Utility</c>, and then not even <c>Add-Type</c> is found (CLAUDE.md §4). The two
    /// folders Windows PowerShell ships with are set instead. <c>DRYRUN</c> is set empty for a real switch, so a variable left
    /// in the environment by a test can never make a real switch a dry run.
    /// </remarks>
    internal static Dictionary<string, string> BuildEnvironment(StoreUpdateSwitchSetup setup, string source, string readyName, string goName, string cancelName) =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            [VariablePrefix + "LOG"] = setup.LogPath,
            [VariablePrefix + "AUMID"] = setup.AppUserModelId,
            [VariablePrefix + "ARGS"] = setup.Arguments,
            [VariablePrefix + "READY"] = readyName,
            [VariablePrefix + "GO"] = goName,
            [VariablePrefix + "CANCEL"] = cancelName,
            [VariablePrefix + "FAMILY"] = setup.PackageFamilyName,
            [VariablePrefix + "MUTEX"] = setup.InstanceLockName,
            [VariablePrefix + "PID"] = setup.AppProcessId.ToString(CultureInfo.InvariantCulture),
            [VariablePrefix + "TICKS"] = setup.AppStartTicks.ToString(CultureInfo.InvariantCulture),
            [VariablePrefix + "DRYRUN"] = setup.DryRun switch
            {
                StoreUpdateDryRun.Activate => "activate",
                StoreUpdateDryRun.Marker => "marker",
                _ => string.Empty,
            },
            [VariablePrefix + "MARKER"] = setup.MarkerPath,
            [VariablePrefix + "SOURCE"] = source,
            [ScriptUpdateInstaller.ModulePathVariable] =
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsPowerShell", "Modules")
                + ";" + Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "Modules"),
        };

    /// <summary>An event's name for this attempt: in this session's namespace, with the attempt's random token.</summary>
    /// <param name="token">The token (<see cref="CrashWatch.NewToken"/>).</param>
    /// <param name="purpose">"Ready", "Go" or "Cancel".</param>
    /// <returns>The name.</returns>
    private static string EventName(string token, string purpose) => $@"Local\BetterClipboard.StoreUpdate.{token}.{purpose}";

    /// <summary>Creates a manual-reset event that must not exist yet.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>The event, not set.</returns>
    /// <exception cref="InvalidOperationException">An event of that name exists already: someone else holds this attempt's name.</exception>
    /// <exception cref="UnauthorizedAccessException">The name is held by an object this account may not open.</exception>
    /// <exception cref="WaitHandleCannotBeOpenedException">The name is held by another kind of object.</exception>
    /// <exception cref="IOException">Windows could not create it.</exception>
    private static EventWaitHandle CreateNew(string name)
    {
        var handle = new EventWaitHandle(false, EventResetMode.ManualReset, name, out bool createdNew);
        if (!createdNew)
        {
            // A random token makes this a sign of something wrong: never talk through an event another process made.
            handle.Dispose();
            throw new InvalidOperationException("A Store update switch event of this attempt's name exists already.");
        }

        return handle;
    }

    /// <summary>Notes the first moment the helper was seen ready (for <see cref="GoDeadline"/>).</summary>
    private void NoteReady()
    {
        lock (gate)
        {
            if (readySeenAt == 0)
            {
                readySeenAt = Stopwatch.GetTimestamp();
            }
        }
    }

    /// <summary>A wait handle over a process handle: signaled once the process ended.</summary>
    private sealed class ProcessWaitHandle : WaitHandle
    {
        /// <summary>Wraps the handle; disposing this wait handle closes it.</summary>
        /// <param name="handle">The process handle (with <c>SYNCHRONIZE</c> access).</param>
        public ProcessWaitHandle(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }
}
