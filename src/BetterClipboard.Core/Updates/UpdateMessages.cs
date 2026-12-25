using System.Globalization;

namespace BetterClipboard.Core.Updates;

/// <summary>
/// Every sentence the update system words for a failure (the message of an <see cref="UpdateException"/> and
/// <see cref="UpdateProblem.Message"/>), as a composite format in English.
/// </summary>
/// <remarks>
/// <para>
/// One message serves two readers: the log keeps it in English, and the update dialog and Settings show it in the
/// interface language. So the messages are made only from these templates (<see cref="Format"/>), and the interface
/// translates a finished message back through <see cref="Templates"/>
/// (<see cref="Localization.UiText.TranslateFormatted(string?, IReadOnlyList{string})"/>). A message worded anywhere else
/// would show in English; a new template needs an entry in every catalog, which the tests check against this list.
/// </para>
/// <para>
/// What goes into a placeholder is not translated: file names, versions, numbers, a path, and text from outside the app
/// (the network stack's reason, the installer's own report, a file system error in Windows' language). The one
/// exception is a fragment that is itself in <see cref="Templates"/> (<see cref="TheReleaseList"/>).
/// </para>
/// </remarks>
public static class UpdateMessages
{
    /// <summary>What a request for the release list is called inside a sentence ("… the request for the release list …").</summary>
    public const string TheReleaseList = "the release list";

    /// <summary>The release list as the subject that starts a sentence ("The release list is larger than expected …").</summary>
    public const string ReleaseListSubject = "The release list";

    /// <summary>The release list arrived but is not one (a parse failure).</summary>
    public const string ReleaseListUnreadable = "The release list from the server could not be read.";

    /// <summary>{0}: a package whose stated size is beyond any update.</summary>
    public const string PackageTooLarge = "{0} is larger than an update can be.";

    /// <summary>{0}: a package whose announced length disagrees with the release.</summary>
    public const string PackageSizeDiffers = "{0} has another size on the server than the release states.";

    /// <summary>{0}: a package that kept coming past its stated size.</summary>
    public const string PackageLargerThanStated = "{0} is larger on the server than the release states.";

    /// <summary>{0}: the package; {1}, {2}: bytes received and expected (grouped digits).</summary>
    public const string DownloadEndedEarly = "The download of {0} ended early ({1:N0} of {2:N0} bytes).";

    /// <summary>{0}: a package whose download address is not one of the project's release downloads.</summary>
    public const string UntrustedAddress = "The release list names a download address for {0} that is not one of this project's release downloads, so it was not used.";

    /// <summary>{0}: the local time the rate limit ends (short time pattern).</summary>
    public const string RateLimitedUntil = "GitHub limits how often this network address may ask for releases. Try again after {0}.";

    /// <summary>A rate limit whose end GitHub did not say.</summary>
    public const string RateLimited = "GitHub limits how often this network address may ask for releases. Try again later.";

    /// <summary>{0}: what was asked for; {1}: the HTTP status (500 or above).</summary>
    public const string ServerUnavailable = "The server could not answer the request for {0} right now (error {1}).";

    /// <summary>{0}: what was asked for; {1}: the HTTP status (below 500).</summary>
    public const string ServerRefused = "The server refused the request for {0} (error {1}).";

    /// <summary>{0}: what was being read (<see cref="ReleaseListSubject"/> or a file name).</summary>
    public const string TooLargeToRead = "{0} is larger than expected and was not read.";

    /// <summary>{0}: what was asked for.</summary>
    public const string ServerTimedOut = "The server did not answer in time ({0}).";

    /// <summary>{0}: the network stack's innermost reason, without its final period.</summary>
    public const string ServerUnreachable = "The server could not be reached ({0}).";

    /// <summary>{0}: the file system's reason (in Windows' language).</summary>
    public const string NotSaved = "The update could not be saved on this PC: {0}";

    /// <summary>{0}: the package the checksum list does not list.</summary>
    public const string ChecksumMissing = "The release's checksum list has no entry for {0}, so the update cannot be verified. Nothing was installed.";

    /// <summary>{0}: the package whose two checksums disagree.</summary>
    public const string ChecksumsDisagree = "The release's two checksums for {0} disagree, so the update cannot be trusted. Nothing was installed.";

    /// <summary>The download was complete but its hash is not the release's.</summary>
    public const string DownloadMismatch = "The download does not match the release's checksum, so it was deleted. Nothing was installed. Try again; if it happens again, download the release from GitHub.";

    /// <summary>A bug inside a check.</summary>
    public const string CheckFailedUnexpectedly = "The check for updates failed unexpectedly. The log has the details.";

    /// <summary>{0}: the installer's time limit in minutes; {1}: its log.</summary>
    public const string InstallerTimedOut = "The installer did not finish in {0:0} minutes. Details: {1}";

    /// <summary>A bug inside an installation.</summary>
    public const string UpdateFailedUnexpectedly = "The update failed unexpectedly. The installed version is unchanged. The log has the details.";

    /// <summary>{0}: the installer's own report (English: it is a PowerShell script's).</summary>
    public const string InstallerReported = "The installer could not update BetterClipboard: {0}";

    /// <summary>{0}: the installer's exit code; {1}: its log.</summary>
    public const string InstallerEnded = "The installer ended without updating BetterClipboard (code {0}). The installed version is unchanged. Details: {1}";

    /// <summary>{0}: the installer's exit code (it never ran its first line: no log).</summary>
    public const string InstallerNeverStarted = "The installer ended before it could start (code {0}), so the installed version is unchanged. If this PC blocks PowerShell scripts, get the new version from the download page.";

    /// <summary>A local build was offered to a copy that reads no dev-builds folder (an offer it should never have had).</summary>
    public const string NoDevBuildsFolder = "This copy does not read a dev-builds folder, so the build cannot be installed from here. Nothing was installed.";

    /// <summary>{0}: the package a local build's checksum list does not list.</summary>
    public const string BuildChecksumMissing = "The build's checksum list has no entry for {0}, so the build cannot be verified. Nothing was installed.";

    /// <summary>The copy of a local build was complete but its hash is not the build's.</summary>
    public const string CopyMismatch = "The copy does not match the build's checksum, so it was deleted. Nothing was installed. Publish the build again.";

    /// <summary>{0}: a local build's checksum list (its file name), gone from the dev-builds folder.</summary>
    public const string BuildChecksumsGone = "The build's {0} is gone from the dev-builds folder, so the build cannot be verified. Nothing was installed.";

    /// <summary>{0}: a local build's checksum list that is too large to be one.</summary>
    public const string BuildChecksumsTooLarge = "The build's {0} is larger than a checksum list can be and was not read. Nothing was installed.";

    /// <summary>{0}: a local build's checksum list; {1}: the file system's reason (in Windows' language).</summary>
    public const string BuildChecksumsUnreadable = "The build's {0} could not be read ({1}). Nothing was installed.";

    /// <summary>{0}: a local build's package, gone from the dev-builds folder.</summary>
    public const string BuildPackageGone = "{0} is gone from the dev-builds folder. Publish the build again. Nothing was installed.";

    /// <summary>{0}: a local build's package that changed between the offer and the approval.</summary>
    public const string BuildPackageChangedSinceOffer = "{0} changed in the dev-builds folder after it was offered. Open the update dialog again. Nothing was installed.";

    /// <summary>{0}: a local build's package that changed while it was copied.</summary>
    public const string BuildPackageChangedWhileCopied = "{0} changed in the dev-builds folder while it was copied. Nothing was installed.";

    /// <summary>{0}: the file system's reason a local build could not be copied (in Windows' language).</summary>
    public const string BuildNotCopied = "The build could not be copied from the dev-builds folder: {0}";

    /// <summary>{0}: a local build's asset that is not a plain file in the dev-builds folder.</summary>
    public const string BuildAssetNotAFile = "{0} is not a file in the dev-builds folder, so it was not used. Nothing was installed.";

    /// <summary>{0}: why a portable copy's verified package could not be unpacked (the system's reason, in Windows' language).</summary>
    public const string PortablePackageUnreadable = "The update package could not be unpacked ({0}). The installed version is unchanged.";

    /// <summary>A portable copy's package without the program that applies it.</summary>
    public const string PortablePackageNoProgram = "The update package holds no BetterClipboard.exe, so this copy cannot update itself from it. The installed version is unchanged.";

    /// <summary>{0}: why the new version's program could not be started to apply a portable update (the system's reason).</summary>
    public const string PortableHelperNotStarted = "The new version could not be started to replace this copy's files ({0}). The installed version is unchanged.";

    /// <summary>{0}: the folder a portable update was asked to apply to, which holds no BetterClipboard.exe.</summary>
    public const string PortableNotAppFolder = "{0} is not a BetterClipboard folder, so nothing in it was replaced.";

    /// <summary>The running copy neither closed when asked nor could be ended, so its files stayed in use.</summary>
    public const string PortableAppDidNotClose = "BetterClipboard did not close, so its files could not be replaced. The installed version is unchanged.";

    /// <summary>{0}: the file (relative to the folder) that could not be replaced; {1}: the system's reason. Everything was put back.</summary>
    public const string PortableFileNotReplaced = "{0} could not be replaced ({1}). The previous version was put back.";

    /// <summary>
    /// {0}: the file that could not be replaced; {1}: the system's reason; {2}: the portable folder. Putting the previous
    /// version back failed too, so the folder holds a mix.
    /// </summary>
    public const string PortableRestoreIncomplete = "{0} could not be replaced ({1}), and the previous version could not be put back completely. Download the release again and extract it over {2}.";

    /// <summary>
    /// {0}: the version offered. The copy is in a folder only administrators may change, and that version's installer
    /// cannot run as administrator without leaving BetterClipboard running as one (<see cref="ElevatedUpdate"/>).
    /// </summary>
    public const string ElevatedUpdateTooOld = "BetterClipboard {0} cannot update a copy in a folder only administrators may change. Install it with the installer command, in PowerShell as administrator. The installed version is unchanged.";

    /// <summary>The copy is in a folder only administrators may change, and the user's account is not an administrator's.</summary>
    public const string NeedsAdministrator = "This copy is in a folder only administrators may change: an administrator installs the update with the installer command, in PowerShell as administrator. The installed version is unchanged.";

    /// <summary>The prompt for administrator rights the update needs was declined (or closed).</summary>
    public const string ElevationDeclined = "The update needs administrator rights for this copy's folder, and Windows did not get them (the prompt was declined). The installed version is unchanged.";

    /// <summary>
    /// {0}: the environment variable that gives an isolated instance its own data folder
    /// (<see cref="AppPaths.DataDirectoryVariable"/>). Windows starts an elevated program with its account's environment,
    /// so the installer would lose that folder; only tests and dev runs meet this.
    /// </summary>
    /// <remarks>Worded inline in the Windows installer until 2026-11-21, and so shown in English in every language.</remarks>
    public const string IsolatedInstanceNeedsAdministrator = "An isolated instance ({0}) cannot update a copy in a folder only administrators may change: the installer would run as administrator without its data folder. The installed version is unchanged.";

    /// <summary>{0}: the installer script's name the package should hold at its root (<c>install.ps1</c>).</summary>
    public const string PackageHoldsNoInstaller = "The update package holds no installer ({0}), so it cannot be installed from here. The installed version is unchanged.";

    /// <summary>{0}: the size, in bytes, the package states for its installer script: none, or beyond any script's size.</summary>
    public const string InstallerImplausibleSize = "The installer inside the update package has an implausible size ({0:N0} bytes). The installed version is unchanged.";

    /// <summary>The installer script inside the package held more bytes than its entry stated, so it is not run.</summary>
    public const string InstallerLargerThanClaimed = "The installer inside the update package is larger than it claims. The installed version is unchanged.";

    /// <summary>{0}: why the installer script could not be read out of the package (the system's reason: a damaged zip, a full disk).</summary>
    public const string InstallerNotTakenOut = "The installer could not be taken out of the update package ({0}). The installed version is unchanged.";

    /// <summary>{0}: where Windows PowerShell, which runs the installer, was looked for. PowerShell 7 would do and is missing too.</summary>
    public const string PowerShellMissing = "Windows PowerShell was not found ({0}), and the installer needs it. The installed version is unchanged.";

    /// <summary>Windows answered the installer's start without a running process.</summary>
    public const string InstallerProcessMissing = "Windows did not start the installer. The installed version is unchanged.";

    /// <summary>{0}: why Windows refused to start the installer (the system's reason).</summary>
    public const string InstallerNotStarted = "The installer could not be started ({0}). The installed version is unchanged.";

    /// <summary>
    /// A reason inside <see cref="PortableHelperNotStarted"/>: Windows answered the new version's start without a running
    /// process. Itself a template, so the interface translates it inside that sentence (as <see cref="TheReleaseList"/>).
    /// </summary>
    public const string NoProcess = "no process";

    /// <summary>
    /// A reason inside <see cref="PortableFileNotReplaced"/>: a folder has the name of a file the new version brings. Itself
    /// a template, so the interface translates it inside that sentence (as <see cref="TheReleaseList"/>).
    /// </summary>
    public const string FolderInTheWay = "a folder of that name is in the way";

    /// <summary>
    /// Every template above, for translating a finished message (and the fragments the messages carry inside them: the
    /// release list's two names, and the two reasons of a portable update that BetterClipboard words itself).
    /// </summary>
    public static IReadOnlyList<string> Templates { get; } =
    [
        ReleaseListUnreadable, PackageTooLarge, PackageSizeDiffers, PackageLargerThanStated, DownloadEndedEarly, UntrustedAddress,
        RateLimitedUntil, RateLimited, ServerUnavailable, ServerRefused, TooLargeToRead, ServerTimedOut, ServerUnreachable, NotSaved,
        ChecksumMissing, ChecksumsDisagree, DownloadMismatch, CheckFailedUnexpectedly, InstallerTimedOut, UpdateFailedUnexpectedly,
        InstallerReported, InstallerEnded, InstallerNeverStarted, TheReleaseList, ReleaseListSubject,
        NoDevBuildsFolder, BuildChecksumMissing, CopyMismatch, BuildChecksumsGone, BuildChecksumsTooLarge, BuildChecksumsUnreadable,
        BuildPackageGone, BuildPackageChangedSinceOffer, BuildPackageChangedWhileCopied, BuildNotCopied, BuildAssetNotAFile,
        PortablePackageUnreadable, PortablePackageNoProgram, PortableHelperNotStarted, PortableNotAppFolder, PortableAppDidNotClose,
        PortableFileNotReplaced, PortableRestoreIncomplete, ElevatedUpdateTooOld, NeedsAdministrator, ElevationDeclined,
        IsolatedInstanceNeedsAdministrator, PackageHoldsNoInstaller, InstallerImplausibleSize, InstallerLargerThanClaimed,
        InstallerNotTakenOut, PowerShellMissing, InstallerProcessMissing, InstallerNotStarted, NoProcess, FolderInTheWay,
    ];

    /// <summary>
    /// Words a message from one of the templates, in English, with numbers formatted the way the messages always were
    /// (the current culture, like the string interpolation it replaces).
    /// </summary>
    /// <param name="template">One of the constants above.</param>
    /// <param name="arguments">Its placeholders' values.</param>
    /// <returns>The message.</returns>
    /// <exception cref="FormatException">The template and the arguments do not fit (a bug the tests catch).</exception>
    public static string Format(string template, params object?[] arguments) => string.Format(CultureInfo.CurrentCulture, template, arguments);
}
