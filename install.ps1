<#
.SYNOPSIS
    Installs, updates or uninstalls BetterClipboard from its official GitHub releases.

.DESCRIPTION
    By default a per-user install, no administrator rights needed (-AllUsers, below, installs for every user):

      1. Resolves the release (latest, or -Version) through the GitHub API and picks the zip for this
         machine's architecture (x64 or ARM64 - detected from the OS, not from this PowerShell's bitness).
      2. Downloads it and verifies its SHA-256 against the release's SHA256SUMS.txt (and against GitHub's
         own asset digest when the API provides one). A mismatch aborts before anything is touched.
      3. Asks a running BetterClipboard to exit (it drains queued captures first), then swaps the new
         files in via a staging folder so a failed update leaves the previous version in place.
      4. Registers: Start menu shortcut, "Start with Windows" (the same Run entry the app's own
         setting uses) and an entry in Settings > Apps > Installed apps (uninstall button).
      5. Takes over Win+V: Explorer is told to stop registering it (HKCU ...\Explorer\Advanced\DisabledHotkeys
         gets 'V') and restarts once - the taskbar blinks and open folder windows close - so BetterClipboard
         registers Win+V directly, also over admin windows. -NoTakeOverWinV leaves Win+V to Windows, and
         -Hotkey picks your own shortcuts, taken over the same way.
      6. Optionally (-AddToPath) puts the install folder on your user PATH, so terminals can run bclip,
         BetterClipboard's command line for scripts and AI agents.

    The installer works from your temp folder, so it runs from any folder - also one you cannot write to - and
    puts your PowerShell back in the folder it came from when it is done.

    For every user of this PC (-AllUsers, in PowerShell as administrator): the app goes to Program Files, in a folder
    only administrators may change; the Start menu shortcut, the Installed-apps entry and "Start with Windows" are for
    every user. Each user who signs in gets BetterClipboard started (each can turn that off for themselves in its
    Settings) and keeps their own encrypted history. The installer picks this by itself when it is not the signed-in
    user who installs: when it runs as SYSTEM (Intune, an RMM agent), or with an administrator's credentials on
    another user's desktop - a copy in that account's own profile would be of no use to anyone who signs in here. Run
    as administrator on a PC that has a copy for every user, it updates that copy. Such a copy does not update or
    check for updates by itself: an administrator runs the installer again.

    Above Start and Search (-UIAccess, in PowerShell as administrator): Windows draws Start, Search and the notification
    center above every app window, and lets only a program with "UI access" (as its own clipboard history and the On-Screen
    Keyboard have) open above them. Windows grants it to a program in Program Files whose signature this PC trusts, so the
    installer puts BetterClipboard in Program Files and signs it with a certificate it makes for this PC alone: its private
    key never leaves memory and is thrown away once the program is signed, and only the certificate, which then signs
    nothing else, goes into this PC's trusted root certificates. Without it the panel opens beside Start and Search. The app's
    update button keeps it (each update asks for administrator rights once); -NoUIAccess takes it away again.

    Your clipboard history lives in %LOCALAPPDATA%\BetterClipboard (encrypted, bound to this PC and
    your Windows account) and is never touched by install or update; -Uninstall keeps it unless
    -RemoveData is given.

    Updates from inside the app: BetterClipboard 0.2.6 and newer ask GitHub once a day whether a newer release
    exists (a plain request for this project's public release list; nothing about you, your PC or your clipboard
    is sent) and light up an update button when one does. Nothing is downloaded until you approve it. Settings >
    Updates switches the daily question off, and so does installing with -NoUpdateCheck. Error reports (0.2.16 and
    newer): when BetterClipboard crashes or stops responding, it can send its developer a report (the error and where
    in its code it happened, never your clipboard), which becomes a public GitHub issue. It asks once before any is
    sent; Settings > Privacy changes the answer, and installing with -NoErrorReports answers "Don't send" for you.
    An approved update runs
    this script from the new release's own zip (as administrator, after Windows' consent prompt, for a copy in a folder only
    administrators may change, such as one with UI access) as:

      install.ps1 -Update -Package <zip> -PackageSha256 <hash> -InstallDir <folder> -ResultPath <file> -LogPath <file>

    That command line is a contract with every released BetterClipboard: later versions of this script must keep
    accepting it.

.PARAMETER Version
    Release to install: 'latest' (default) or a version such as 0.1.0 / v0.1.0.

.PARAMETER InstallDir
    Target folder. Default: the folder of the copy you installed before, so running the installer again updates it where
    it is; else %LOCALAPPDATA%\Programs\BetterClipboard, or Program Files\BetterClipboard with -UIAccess. For every user
    (-AllUsers): the folder of the copy already installed for every user, else Program Files\BetterClipboard. A relative
    path is relative to the folder you run the installer from. Installing your copy into another folder moves it: the
    folder of the copy it replaces is removed (your history and settings are elsewhere and stay).

    Name a folder for BetterClipboard alone: one that holds other files is refused. Files you put into BetterClipboard's
    folder later are yours: updates and the uninstall leave them alone.

.PARAMETER AllUsers
    Install (or with -Uninstall, remove) the copy for every user of this PC instead of one for you. Needs PowerShell as
    administrator. Picked by itself when the installer runs as SYSTEM or with an administrator's credentials on another
    user's desktop, and when an administrator's run finds a copy for every user to update. The options that set one
    person's things (-Hotkey, -TakeOverWinV, -NoTakeOverWinV) work only when the signed-in user installs; -AddToPath then
    changes the PATH of every user, and -NoUpdateCheck has nothing to do: a copy for every user never checks by itself.
    -NoErrorReports has nothing to do either: every user answers the error-report question for themselves.

.PARAMETER UIAccess
    Give BetterClipboard Windows' UI access, so its panel opens above Start and Search as Windows' own clipboard history
    does (without it, the panel opens beside them). Needs PowerShell as administrator and BetterClipboard 0.2.12 or
    newer. BetterClipboard goes to Program Files (Windows grants UI access nowhere else) - a copy of yours installed
    elsewhere moves there - and is signed with a certificate the installer makes for this PC alone and adds to its trusted
    root certificates (the certificate's private key is thrown away at once, so it signs nothing else). Updates keep it:
    the app's update button asks for administrator rights once per update, and running the installer again (as
    administrator) keeps it too.

.PARAMETER NoUIAccess
    Take Windows' UI access away from a copy that has it (-UIAccess): the panel opens beside Start and Search again, and
    the certificate leaves this PC's trusted root certificates. The copy stays in its folder.

.PARAMETER TakeOverWinV
    Kept for older command lines: taking over Win+V is what the installer does by default now. Given on an
    update whose shortcuts no longer include Win+V (removed in Settings > Shortcut), it adds Win+V back.

.PARAMETER NoTakeOverWinV
    Leave Win+V to Windows (its own clipboard history panel). BetterClipboard then opens with the -Hotkey
    shortcuts, or with Win+Alt+V when none are given. If Win+V was released from Explorer, it is given back
    (Explorer restarts once). Needs BetterClipboard 0.2.6 or newer.

.PARAMETER Hotkey
    One or more shortcuts that open BetterClipboard, e.g. -Hotkey Ctrl+Alt+F9 or -Hotkey Win+Alt+V, 'Ctrl+`'.
    Each is taken over like Win+V: a Win+letter or Win+digit shortcut is released from Explorer (Explorer
    restarts once), and one another app owns is intercepted by BetterClipboard's keyboard hook while it runs.
    Win+V stays the first shortcut unless -NoTakeOverWinV is given. They replace the shortcuts set before;
    Settings > Shortcut changes them later. Needs BetterClipboard 0.2.6 or newer.

.PARAMETER AddToPath
    Add the install folder to your user PATH so new terminals (and this PowerShell window) can run
    bclip. bclip still answers only after you turn on Settings > Command line in the app - it is off by
    default because, while on, any program running as you can read your clipboard history through it.
    -Uninstall removes the PATH entry again.

.PARAMETER NoStartup
    Do not start BetterClipboard when you sign in.

.PARAMETER NoShortcut
    Do not create the Start menu shortcut.

.PARAMETER NoLaunch
    Do not start BetterClipboard after installing.

.PARAMETER NoUpdateCheck
    Install with the automatic update check off: BetterClipboard then never asks GitHub for new versions by itself.
    Settings > Updates still has "Check now" for when you want to know, and the switch to turn the automatic check
    back on. Releases before 0.2.6 have no update check, so there the option changes nothing.

.PARAMETER NoErrorReports
    Install with error reports off: BetterClipboard then never sends a report of a crash or a freeze, and never asks
    whether it may. Settings > Privacy > Error reports changes the answer later. Releases before 0.2.16 send no error
    reports, so there the option changes nothing.

.PARAMETER Package
    Install from this release zip on disk (BetterClipboard-<version>-win-<arch>.zip) instead of downloading one:
    an offline install, or the app's own updater, which has downloaded and checked the zip already. The version is
    read from the file name unless -Version names it. The zip is verified against -PackageSha256 when given, else
    against a SHA256SUMS.txt in the same folder when there is one; without either it is installed unverified,
    with a warning. A relative path is relative to the folder you run the installer from.

.PARAMETER PackageSha256
    With -Package: the SHA-256 the zip must have (64 hex digits). A zip with another hash is not installed.

.PARAMETER Update
    Replace the files of the copy in -InstallDir and change nothing else - what the app's update button runs. The
    Start menu shortcut, "Start with Windows", your PATH and Explorer's shortcuts stay exactly as they are (no
    Explorer restart); the Installed-apps entry and installer.json only get the new version, and only when they
    belong to that folder. Only programs running from that folder are closed, and BetterClipboard is started
    again in the background when it was running. It cannot be combined with the options that change those things
    (-Hotkey, -TakeOverWinV, -NoTakeOverWinV, -AddToPath, -NoStartup, -NoShortcut, -NoUpdateCheck, -NoErrorReports,
    -UIAccess, -NoUIAccess); a copy with Windows' UI access keeps it.

.PARAMETER ResultPath
    Write the outcome to this file as JSON (version, ok, error, finishedUtc), before BetterClipboard is started
    again - how the app learns, at its next start, whether its update worked. With -Uninstall too (the version is
    then empty): how the Microsoft Store edition learns whether the copy it replaces was removed.

.PARAMETER LogPath
    Also write everything the installer prints to this file (a PowerShell transcript), for runs without a window:
    an update the app started, and the uninstall the Microsoft Store edition runs.

.PARAMETER Uninstall
    Remove BetterClipboard (files, shortcut, startup entry, Installed-apps entry). While BetterClipboard's Chocolatey
    package stays installed, the startup entry starts that copy instead of being removed. Win+V - and every other
    Win+ shortcut BetterClipboard released from Explorer - is given back to Windows (use -KeepWinVReleased
    to keep them released). With -AllUsers it removes the copy for every user (Settings > Apps runs it that way). For that
    copy, and for one in a folder only administrators may change (Program Files: a copy with UI access), it asks for
    administrator rights when it does not have them; the certificate that gave a copy UI access leaves this PC's trusted
    root certificates with it.

.PARAMETER RemoveData
    With -Uninstall: also delete the history, settings and logs folder, and the temporary pictures in
    %TEMP%\BetterClipboard. Irreversible.

.PARAMETER KeepWinVReleased
    With -Uninstall: leave Explorer's DisabledHotkeys as it is.

.PARAMETER KeepProcessId
    With -Uninstall: a BetterClipboard process that this run must not close. The Microsoft Store edition passes its own
    process id when it uninstalls this copy to take its place (it runs the install.ps1 it carries, not this copy's):
    an uninstall closes every BetterClipboard of the session first, and would otherwise end the program that asked.

.PARAMETER Repository
    GitHub repository to install from (owner/name), for forks. Default: Nucs/BetterClipboard.

.EXAMPLE
    irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex

    Installs or updates to the latest release and takes over Win+V.

.EXAMPLE
    & ([scriptblock]::Create((irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1))) -NoTakeOverWinV -Hotkey Win+Alt+V, Ctrl+Alt+F9

    Same, but Win+V stays with Windows: BetterClipboard opens with Win+Alt+V or Ctrl+Alt+F9 instead.

.EXAMPLE
    & ([scriptblock]::Create((irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1))) -AddToPath

    Installs or updates, and makes bclip runnable by name.

.EXAMPLE
    & ([scriptblock]::Create((irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1))) -AllUsers

    In PowerShell as administrator: installs or updates BetterClipboard for every user of this PC.

.EXAMPLE
    & ([scriptblock]::Create((irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1))) -UIAccess

    In PowerShell as administrator: installs or updates your copy in Program Files with Windows' UI access, so its panel
    opens above Start and Search.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\install.ps1 -Package .\BetterClipboard-0.2.6-win-x64.zip

    Installs from a release zip you downloaded (put SHA256SUMS.txt next to it and it is verified first).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall

    Removes the app but keeps the history.
#>
[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(ParameterSetName = 'Install')]
    [string] $Version = 'latest',

    # Empty means "the default of this run's scope" (one user, or every user), which is known only once the installer
    # has looked at who runs it (Resolve-InstallScope); the app's updater always passes the folder.
    [string] $InstallDir = '',

    # In both parameter sets: it picks the copy an install sets up and the copy an uninstall removes.
    [switch] $AllUsers,

    # Windows' UI access (CLAUDE.md section 2.63): given, taken away, or - with neither - kept as the installed copy has it.
    # Two switches rather than one that may be $false: under `irm ... | iex` nothing tells "-UIAccess:$false" from "not given".
    [Parameter(ParameterSetName = 'Install')]
    [switch] $UIAccess,

    [Parameter(ParameterSetName = 'Install')]
    [switch] $NoUIAccess,

    [Parameter(ParameterSetName = 'Install')]
    [switch] $TakeOverWinV,

    [Parameter(ParameterSetName = 'Install')]
    [switch] $NoTakeOverWinV,

    [Parameter(ParameterSetName = 'Install')]
    [Alias('Hotkeys')]
    [string[]] $Hotkey,

    [Parameter(ParameterSetName = 'Install')]
    [switch] $AddToPath,

    [Parameter(ParameterSetName = 'Install')]
    [switch] $NoStartup,

    [Parameter(ParameterSetName = 'Install')]
    [switch] $NoShortcut,

    [Parameter(ParameterSetName = 'Install')]
    [switch] $NoLaunch,

    [Parameter(ParameterSetName = 'Install')]
    [switch] $NoUpdateCheck,

    [Parameter(ParameterSetName = 'Install')]
    [switch] $NoErrorReports,

    [Parameter(ParameterSetName = 'Install')]
    [string] $Package,

    # No validation attributes in this block: `irm ... | iex` turns it into variable declarations and checks every
    # attribute against the empty value, so one [ValidatePattern] stops the README's command before it starts
    # (Windows PowerShell 5.1 and PowerShell 7). The hash is checked in the script body instead.
    [Parameter(ParameterSetName = 'Install')]
    [string] $PackageSha256,

    [Parameter(ParameterSetName = 'Install')]
    [switch] $Update,

    # In both parameter sets, like -InstallDir: an update reports through them to the app that asked for it, and so
    # does the uninstall the Microsoft Store edition runs when it takes this copy's place. As members of the install
    # set only, they made PowerShell refuse that uninstall's command line before the script's first line.
    [string] $ResultPath,

    [string] $LogPath,

    [Parameter(ParameterSetName = 'Uninstall', Mandatory = $true)]
    [switch] $Uninstall,

    [Parameter(ParameterSetName = 'Uninstall')]
    [switch] $RemoveData,

    [Parameter(ParameterSetName = 'Uninstall')]
    [switch] $KeepWinVReleased,

    [Parameter(ParameterSetName = 'Uninstall')]
    [int] $KeepProcessId = 0,

    [string] $Repository = 'Nucs/BetterClipboard'
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 renders Invoke-WebRequest's progress bar so slowly that it throttles downloads.
$ProgressPreference = 'SilentlyContinue'

$AppName = 'BetterClipboard'
$ExeName = 'BetterClipboard.exe'
$RunKeyPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$UninstallKeyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$AppName"
$ExplorerAdvancedPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
# HKCU subkey holding the user environment (the user PATH). A variable only so tests can point the PATH
# helpers at a scratch key instead of the real PATH.
$UserEnvironmentKey = 'Environment'
# An account without a profile of its own - SYSTEM, under Intune or an RMM agent - has no Start menu folder:
# GetFolderPath then answers '', and a Join-Path on it stopped every run as SYSTEM before its first step (found
# 2026-10-18, the first test as SYSTEM). Such a run installs for every user (Resolve-InstallScope), whose shortcut goes
# to every user's Start menu; '' here means "no shortcut of this account's own".
$UserProgramsFolder = [Environment]::GetFolderPath('Programs')
$ShortcutPath = if ($UserProgramsFolder) { Join-Path $UserProgramsFolder "$AppName.lnk" } else { '' }

# The install for every user of the PC (-AllUsers). Its registry entries live in HKEY_LOCAL_MACHINE and are read and
# written in the 64-bit view whatever PowerShell runs the installer (Open-MachineKey): a 32-bit one (an RMM agent's)
# would otherwise use WOW6432Node copies that the 64-bit app never reads. The hive and the prefix are variables only
# so tests can point every machine-wide key at a scratch key under HKEY_CURRENT_USER.
$MachineHive = [Microsoft.Win32.RegistryHive]::LocalMachine
$MachineKeyPrefix = ''
$MachineRunSubKey = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$MachineUninstallSubKey = "SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\$AppName"
$MachineEnvironmentSubKey = 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment'
$CommonProgramsFolder = [Environment]::GetFolderPath('CommonPrograms')
$AllUsersShortcutPath = if ($CommonProgramsFolder) { Join-Path $CommonProgramsFolder "$AppName.lnk" } else { '' }
# What the entry for every user adds to the command: the app then steps aside for a user who has an entry of their own
# or turned it off in its Settings (src/BetterClipboard.Core/Startup/SignInStartup.cs, which must agree).
$AllUsersStartupSwitch = '--all-users-startup'

# Who this run installs for, set by Resolve-InstallScope before anything else: every user of the PC, or the account
# that runs it; whether that account is the one whose desktop this session shows (only then may the installer change
# that person's own settings, release their shortcuts from Explorer or start the app); and why, for the messages.
$script:ForAllUsers = $false
$script:ForDesktopUser = $false
$script:ScopeReason = ''
# Whether -InstallDir was given, before the scope's default fills it in.
$script:InstallDirGiven = [bool] $InstallDir
# Every BetterClipboard that ran just before this run closed any (Get-RunningCopies): the copies it closes for other users
# - in their own sessions, or in this one under their own account - are started again for them from it once the new
# version is in place, or the old one is back (Restart-ClosedCopies). Empty until an install or update closes copies.
$script:CopiesBeforeClosing = @()
# What this run closed and has not started again yet: $null, or WasRunning (whether a copy of this session was among them)
# and Exe (the install folder's program). Set with the closing, taken back when BetterClipboard is started again - at the
# end of the run, by Undo-FailedSwap, or by the script's last catch, so that no failure in between leaves anybody without it.
$script:ToRestart = $null
# Whether the new version is in the install folder: from then on it is the one to start, also after a failure.
$script:NewVersionInPlace = $false

# The first release whose BetterClipboard.exe knows --set-hotkeys, which -Hotkey and -NoTakeOverWinV need. Older
# versions ignore unknown arguments and start normally (a plain start opens Settings), so they are never asked.
$HotkeyOptionsMinimumVersion = [version] '0.2.6'
# The first release that checks for updates by itself and whose BetterClipboard.exe knows --set-update-check, which
# -NoUpdateCheck runs. Older versions have no check to switch off (and would start normally on the unknown argument).
$UpdateCheckMinimumVersion = [version] '0.2.6'
# The first release that sends error reports (CLAUDE.md section 2.86) and whose BetterClipboard.exe knows --set-error-reports,
# which -NoErrorReports runs. Older versions send none (and would start normally on the unknown argument).
$ErrorReportsMinimumVersion = [version] '0.2.16'
# The first release whose app is safe with Windows' UI access: it lowers its integrity level to the user's normal one at
# start, opens its panel above Start and Search, and starts its own helpers and restarts the way such a program must
# (CLAUDE.md section 2.63). -UIAccess refuses older releases; a re-run of one over a copy with UI access installs it without.
$UiAccessMinimumVersion = [version] '0.2.12'
# The subject of the certificates this installer makes to sign BetterClipboard for UI access (New-UiAccessCertificate). Only
# this installer gives a certificate this subject, so it finds and removes its own by it and never touches another one.
$UiAccessCertificateSubject = 'CN=BetterClipboard UI access (this PC)'
# What the Start menu shortcut's tooltip says.
$ShortcutDescription = 'Persistent, searchable clipboard history (Win+V)'
# The list of BetterClipboard's own files, which the installer writes into the install folder (Write-FileList): updates and
# the uninstall remove these files and leave every other one alone. First written by the installer of 0.2.16.
$FileListName = 'BetterClipboard.files.txt'
# The files of a copy without that list - an older one, or a zip somebody extracted - that neither its own *.deps.json files
# nor the package being installed may name (Get-OwnFiles): the program's own, the Windows App SDK's, and the texts and pictures
# beside them, those of the What's new window included (CLAUDE.md section 2.96). As relative paths, for -match, which ignores
# case. LICENSE is left out: a file of that name is anybody's.
$OwnFilePattern = '^(?:(?:BetterClipboard|bclip)\.[\w.]+|Microsoft\.[\w.]+\.(?:dll|pri|winmd)|(?:CoreMessagingXP|DWriteCore|DwmSceneI|MRM|WinUIEdit|dcompi|dwmcorei|marshal|wuceffectsi|PushNotificationsLongRunningTask\.ProxyStub)\.dll|RestartAgent\.exe|THIRD-PARTY-NOTICES\.md|install\.ps1|Assets\\(?:AppIcon\d*\.png|BetterClipboard\.ico|WhatsNew\\\d+\.\d+\.\d+\\[\w.-]+\.png)|Microsoft\.UI\.Xaml\\Assets\\[^\\]+|[a-z]{2,3}(?:-[a-z0-9]+)*\\Microsoft\.ui\.xaml[\w.]*\.mui)$'
# The folders such a copy keeps these files in: pictures, those of the news one per version, and one per language.
$OwnFolderPattern = '^(?:Assets(?:\\WhatsNew(?:\\\d+\.\d+\.\d+)?)?|Microsoft\.UI\.Xaml(?:\\Assets)?|[a-z]{2,3}(?:-[a-z0-9]+)*)$'
# What -ResultPath reports: the version this run installs (known once the release or package is identified), and
# whether the outcome was written already - it must be on disk before BetterClipboard is started again.
$script:ResultVersion = ''
$script:ResultWritten = $false
# What BetterClipboard opens with when Win+V stays with Windows and no -Hotkey is given: free on a stock Windows 11,
# and no app expects it (Ctrl+Alt+V is Office's Paste Special). The app's canonical spelling of Win+Alt+V.
$AlternativeHotkey = 'Alt+Win+V'
# Named location stack, so leaving the temp folder pops exactly what entering it pushed.
$LocationStack = 'BetterClipboardInstaller'

# Same resolution as the app (AppPaths.ResolveDefault): the override variable exists so tests and dev
# runs never touch the real history - the installer honors it for the same reason.
$DataDir = if ($env:BETTERCLIPBOARD_DATA_DIR) { $env:BETTERCLIPBOARD_DATA_DIR } else { Join-Path $env:LOCALAPPDATA $AppName }
$StatePath = Join-Path $DataDir 'installer.json'

function Write-Step([string] $Message) { Write-Host "==> $Message" -ForegroundColor Cyan }
function Write-Note([string] $Message) { Write-Host "    $Message" }

function Confirm-RegistryKey([string] $Path) {
    <#
    .SYNOPSIS
        Creates the registry key $Path (and missing parents) when it does not exist; an existing key is left untouched.
    .DESCRIPTION
        Never "New-Item -Path <key> -Force" on a key that may exist: in the registry provider that deletes the existing
        key with every value and subkey in it and creates it empty (PowerShell 5.1 and 7 alike, verified 2026-10-03).
        Installers up to 0.2.5 did exactly that to HKCU\...\Run before adding their own value, which erased every other
        app's "start with Windows" entry, and the Win+V takeover did it to Explorer\Advanced (Explorer's settings).
    .PARAMETER Path
        A registry provider path such as HKCU:\Software\Microsoft\Windows\CurrentVersion\Run.
    #>
    if (-not (Test-Path -LiteralPath $Path)) {
        New-Item -Path $Path -Force | Out-Null
    }
}

function Resolve-FileSystemPath([string] $Path) {
    <#
    .SYNOPSIS
        Full file-system path of $Path, a relative one taken relative to the folder the installer was started from.
    .DESCRIPTION
        Called before the installer moves to the temp folder, so "-InstallDir .\Apps\BetterClipboard" still means the
        caller's folder. "Here" is PowerShell's current file-system location, not the process's current directory,
        which PowerShell does not keep in step - and when the caller sits in another provider (HKCU:\, Cert:\), the
        last file-system location PowerShell knows.
    .PARAMETER Path
        An absolute or relative path.
    .OUTPUTS
        System.String.
    #>
    if ([IO.Path]::IsPathRooted($Path)) {
        return [IO.Path]::GetFullPath($Path)
    }

    $here = (Get-Location -PSProvider FileSystem).ProviderPath
    return [IO.Path]::GetFullPath((Join-Path $here $Path))
}

function Enter-WorkingFolder {
    <#
    .SYNOPSIS
        Moves this PowerShell and the process's current directory to the temp folder for the rest of the run.
    .DESCRIPTION
        The installer never needs the caller's folder, and nothing it starts may depend on it: "irm | iex" runs in
        whatever folder the terminal is in, which can be one the user cannot write to (C:\Program Files, a folder of
        another account), a share that goes away, or the very install folder the uninstall deletes. Downloads and
        staging already use the temp folder; this makes the working folder of every process the installer starts
        (the app's --exit signal, its --set-hotkeys check, Explorer) one that exists and is writable too.
    #>
    $temp = [IO.Path]::GetTempPath()
    $script:CallerProcessDirectory = [Environment]::CurrentDirectory
    Push-Location -LiteralPath $temp -StackName $LocationStack
    [Environment]::CurrentDirectory = $temp
}

function Exit-WorkingFolder {
    <#
    .SYNOPSIS
        Puts this PowerShell back in the folder it was in before Enter-WorkingFolder.
    .DESCRIPTION
        "irm | iex" runs the installer inside the caller's own session, so a location left in the temp folder would
        stay there after the install. A folder that no longer exists (the uninstall deleted the install folder the
        caller was in) is skipped: the session then stays in the temp folder rather than in a deleted one.
    #>
    try {
        Pop-Location -StackName $LocationStack -ErrorAction Stop
    }
    catch {
        Write-Note 'Staying in the temp folder: the folder this installer was started from no longer exists.'
    }

    $previous = $script:CallerProcessDirectory
    if ($previous -and (Test-Path -LiteralPath $previous -PathType Container)) {
        [Environment]::CurrentDirectory = $previous
    }
}

function Get-OsArchitecture {
    # OSArchitecture reports the real OS even from an emulated x64 PowerShell on ARM64, where
    # PROCESSOR_ARCHITECTURE would say AMD64 and we would install the slower, emulated build.
    try {
        $arch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
    }
    catch {
        $arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
    }

    switch -Regex ($arch) {
        '^(Arm64|ARM64)$' { return 'arm64' }
        '^(X64|AMD64)$' { return 'x64' }
        default { throw "BetterClipboard supports 64-bit Windows on x64 or ARM64 only (this OS reports '$arch')." }
    }
}

function Get-Release([string] $Requested) {
    # TLS 1.2 is not enabled by default for .NET Framework 4.x on some Windows 10 builds; GitHub requires it.
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $headers = @{ 'User-Agent' = "$AppName-installer"; 'Accept' = 'application/vnd.github+json' }
    $uri = if ($Requested -eq 'latest') {
        "https://api.github.com/repos/$Repository/releases/latest"
    }
    else {
        "https://api.github.com/repos/$Repository/releases/tags/v$($Requested.TrimStart('v', 'V'))"
    }

    try {
        return Invoke-RestMethod -Uri $uri -Headers $headers -UseBasicParsing
    }
    catch {
        throw "Could not find release '$Requested' of $Repository ($uri): $($_.Exception.Message)"
    }
}

function Get-AssetSha256($Asset, [string] $SumsText) {
    # Expected hash from SHA256SUMS.txt ("<hex>  <file name>" per line, sha256sum format).
    foreach ($line in $SumsText -split "`r?`n") {
        if ($line -match '^\s*([0-9a-fA-F]{64})\s+\*?(.+?)\s*$' -and $Matches[2] -eq $Asset.name) {
            return $Matches[1].ToLowerInvariant()
        }
    }

    throw "SHA256SUMS.txt has no entry for $($Asset.name); refusing to install an unverified download."
}

function ConvertTo-ComparableVersion([string] $SemanticVersion) {
    <#
    .SYNOPSIS
        The x.y.z part of a release version as [version] (0.2.6-dev.abc and 0.2.6+sha compare as 0.2.6), or $null.
    .PARAMETER SemanticVersion
        A release version without the 'v' (the tag name, trimmed).
    .OUTPUTS
        System.Version, or $null when the text is not a version.
    #>
    $core = ($SemanticVersion -split '[-+]', 2)[0]
    $parsed = $null
    if ([version]::TryParse($core, [ref] $parsed)) { return $parsed }
    return $null
}

function Get-PackageInfo([string] $Path) {
    <#
    .SYNOPSIS
        The version and architecture a release zip's file name states, or $null for a name of another shape.
    .DESCRIPTION
        Release zips are named BetterClipboard-<version>-win-<arch>.zip by tools/release/package.ps1; -Package reads
        the version from that name, so an offline install needs no -Version.
    .PARAMETER Path
        Path or file name of the zip.
    .OUTPUTS
        PSCustomObject with Version (without 'v') and Architecture ('x64' or 'arm64'), or $null.
    #>
    $name = Split-Path -Leaf $Path
    if ($name -match "^$AppName-(\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?)-win-(x64|arm64)\.zip$") {
        return [pscustomobject]@{ Version = $Matches[1]; Architecture = $Matches[2].ToLowerInvariant() }
    }

    return $null
}

function Get-ZipFiles([string] $Path) {
    <#
    .SYNOPSIS
        The relative paths of the files in a zip, as they will be once it is extracted. Reads its directory only.
    .PARAMETER Path
        The zip.
    .OUTPUTS
        System.String[].
    #>
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        return @($archive.Entries | Where-Object { $_.Name } | ForEach-Object { $_.FullName.Replace('/', '\') })
    }
    finally {
        $archive.Dispose()
    }
}

function Write-InstallResult([bool] $Ok, [string] $Message) {
    <#
    .SYNOPSIS
        Writes this run's outcome to -ResultPath (once); does nothing without -ResultPath.
    .DESCRIPTION
        The app's updater starts this script and is then closed by it, so the file is how the outcome reaches the
        user: BetterClipboard reads it at its next start and says "updated" or why not. It is therefore written
        before BetterClipboard is started again, never after. A failure to write it only warns: the update itself
        must not fail over its report.
    .PARAMETER Ok
        Whether the new version is in place.
    .PARAMETER Message
        The error message when it is not; empty otherwise.
    #>
    if (-not $ResultPath -or $script:ResultWritten) {
        return
    }

    $script:ResultWritten = $true
    try {
        # Not New-Item: Windows PowerShell 5.1 refuses it for a drive's root (Switch-ToNewVersion).
        $folder = Split-Path -Parent $ResultPath
        if ($folder) { [void] [IO.Directory]::CreateDirectory($folder) }
        $result = [ordered]@{
            version     = $script:ResultVersion
            ok          = $Ok
            error       = $Message
            finishedUtc = (Get-Date).ToUniversalTime().ToString('o')
        }
        $result | ConvertTo-Json | Set-Content -LiteralPath $ResultPath -Encoding UTF8
    }
    catch {
        Write-Warning "The result could not be written to $ResultPath ($($_.Exception.Message))."
    }
}

function Get-InstalledProcess([string] $Folder) {
    <#
    .SYNOPSIS
        The BetterClipboard and bclip processes that run from $Folder - the ones that keep that folder from being replaced.
    .DESCRIPTION
        Matched by the path of each process's program, so another copy of BetterClipboard (a second install, a test
        instance in its own folder) is never among them. A process whose path cannot be read (another account's)
        is not ours to judge and is left out.
    .PARAMETER Folder
        The install folder.
    .OUTPUTS
        System.Diagnostics.Process objects, possibly none. PowerShell unrolls a returned array, so callers wrap the
        call in @() before counting.
    #>
    $prefix = $Folder.TrimEnd('\', '/') + '\'
    return @(Get-Process -Name $AppName, 'bclip' -ErrorAction SilentlyContinue | Where-Object {
            $path = $null
            try { $path = $_.Path } catch { $path = $null }
            $path -and $path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)
        })
}

function Stop-InstalledApp([string] $Exe) {
    <#
    .SYNOPSIS
        Closes the programs running from $Exe's folder (gracefully with --exit, forcibly after 20 s) and says whether
        BetterClipboard was among them. The -Update counterpart of Stop-RunningApp.
    .DESCRIPTION
        An update replaces one folder, so only what runs from that folder is closed - not every BetterClipboard of
        the session, as a fresh install does. --exit reaches the instance this script's environment names (the app
        that started the update hands its environment on, so that is the app itself); bclip ends by itself once the
        app it talks to is gone.
    .PARAMETER Exe
        The installed BetterClipboard.exe.
    .OUTPUTS
        $true when BetterClipboard was running from that folder (so it is started again afterwards), else $false.
    #>
    $running = @(Get-InstalledProcess (Split-Path -Parent $Exe))
    $apps = @($running | Where-Object { $_.ProcessName -eq $AppName })
    if ($running.Count -eq 0) {
        return $false
    }

    Write-Step 'Closing the running BetterClipboard (it saves queued copies first)'
    if ($apps.Count -gt 0) {
        Start-Process -FilePath $Exe -ArgumentList '--exit' -WindowStyle Hidden -Wait
    }

    $deadline = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $deadline -and @($running | Where-Object { -not $_.HasExited }).Count -gt 0) {
        Start-Sleep -Milliseconds 250
        $running | ForEach-Object { $_.Refresh() }
    }

    $stuck = @($running | Where-Object { -not $_.HasExited })
    if ($stuck.Count -gt 0) {
        Write-Warning 'BetterClipboard did not exit within 20 s; stopping it.'
        $stuck | Stop-Process -Force -ErrorAction SilentlyContinue
        # Stop-Process returns before the process is gone, and its files stay locked until it is.
        $stuck | ForEach-Object { try { [void] $_.WaitForExit(5000) } catch { } }
    }

    return ($apps.Count -gt 0)
}

function Test-ProcessRuns([System.Diagnostics.Process] $Process) {
    <#
    .SYNOPSIS
        Whether a process is still running, also when this script may not open it.
    .DESCRIPTION
        HasExited needs a handle to the process. For a process this script cannot open, PowerShell hands back
        nothing instead of an answer, and "-not nothing" reads as "still running" for ever. Two kinds of process
        cannot be opened: one that runs with more rights (as administrator, while the installer does not), and a
        process object that Windows keeps after a crash (the error-reporting copy of a crashed program can stay
        until the user signs out; it has no threads, and it can be neither asked to exit nor stopped).
        The process list needs no handle: a process that ended is not in it, and one that only left its object
        behind has no threads.
    .PARAMETER Process
        The process, as Get-Process returned it earlier.
    .OUTPUTS
        System.Boolean. $false also for a process id that another program got meanwhile.
    #>
    $now = Get-Process -Id $Process.Id -ErrorAction SilentlyContinue
    if (-not $now -or $now.ProcessName -ne $Process.ProcessName) {
        return $false
    }

    # Not @($now.Threads).Count: for a property PowerShell could not read, that would count the $null as one.
    $threads = $now.Threads
    return ($null -ne $threads -and $threads.Count -gt 0)
}

function Stop-RunningApp([string] $PreferredExe) {
    <#
    .SYNOPSIS
        Closes every BetterClipboard of this session (gracefully with --exit, forcibly after 15 s) and says whether one ran.
    .DESCRIPTION
        Only processes that really run count (Test-ProcessRuns). Until 2026-10-10 a leftover process object of a
        crashed BetterClipboard made every install fail here, after the running app had already been closed:
        the object never "exits", so the wait took the whole 15 s, and stopping it raised "Access is denied",
        which ended the script with the app closed and nothing installed.
        A copy that cannot be stopped (it runs as administrator) is not fatal either: when it runs from the install
        folder, the swap that follows fails, puts the previous version back and says why; when it runs from another
        folder, it does not stand in the way.
        The process named by -KeepProcessId is never closed: it is the Microsoft Store edition that runs this uninstall
        (it ignores the exit signal while it does). When it is the only BetterClipboard left, nothing is signalled at
        all: the exit signal goes to whichever copy is the running instance, and that would be the one that asked.
    .PARAMETER PreferredExe
        The exe to send --exit with; any copy works, since the running instance listens on a session-wide event.
    .OUTPUTS
        $true when an instance was running (so a failed update can start the previous version again), else $false.
    #>
    $session = (Get-Process -Id $PID).SessionId
    $running = @(Get-Process -Name $AppName -ErrorAction SilentlyContinue |
            Where-Object { $_.SessionId -eq $session -and $_.Id -ne $KeepProcessId -and (Test-ProcessRuns $_) })
    if ($running.Count -eq 0) {
        return $false
    }

    Write-Step 'Closing the running BetterClipboard (it saves queued copies first)'
    $signal = if ($PreferredExe -and (Test-Path $PreferredExe)) { $PreferredExe } else { $running[0].Path }
    if ($signal) {
        # --exit signals the running instance through its session-wide named event, from any copy of the exe.
        Start-Process -FilePath $signal -ArgumentList '--exit' -WindowStyle Hidden -Wait
    }

    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Date) -lt $deadline -and @($running | Where-Object { Test-ProcessRuns $_ }).Count -gt 0) {
        Start-Sleep -Milliseconds 250
    }

    foreach ($process in @($running | Where-Object { Test-ProcessRuns $_ })) {
        Write-Warning "BetterClipboard (process $($process.Id)) did not exit within 15 s; stopping it."
        try {
            Stop-Process -Id $process.Id -Force -ErrorAction Stop
        }
        catch {
            # The script stops at errors, and this one must not end it: the app is already closed, so ending here
            # would leave the user without a running BetterClipboard and without the new version.
            Write-Warning "It could not be stopped ($($_.Exception.Message)). If it runs as administrator, close it there."
        }
    }

    return $true
}

function Rename-WithRetry([string] $Path, [string] $NewName) {
    <#
    .SYNOPSIS
        Renames a folder, retrying for about 10 seconds while another process holds a file in it.
    .DESCRIPTION
        Right after BetterClipboard exits, its folder can stay locked for a moment: an antivirus scan of the exe that just
        ran, a helper process of the Cmd tab finishing, Explorer reading the icon. Found in the QA pass of 2026-10-09 on a
        Windows 11 VM: an update failed with "The process cannot access the file because it is being used by another
        process", and a moment later nothing held the folder.
    .PARAMETER Path
        The folder to rename.
    .PARAMETER NewName
        Its new leaf name.
    #>
    for ($attempt = 1; ; $attempt++) {
        try {
            Rename-Item -LiteralPath $Path -NewName $NewName -ErrorAction Stop
            return
        }
        catch {
            if ($attempt -ge 20) { throw }
            Start-Sleep -Milliseconds 500
        }
    }
}

function Get-OwnFiles([string] $Folder, [string[]] $PackageFiles = @()) {
    <#
    .SYNOPSIS
        Which files in a BetterClipboard folder are BetterClipboard's own; everything else in it is somebody else's.
    .DESCRIPTION
        Until 0.2.15 the installer took the whole folder for its own: installing into a folder that held other files
        renamed it to "<install>.old" and deleted it with everything in it, and so did every later update and the
        uninstall with files added since (found and reproduced on 2026-12-22: two files of somebody else's gone). Now
        only what this returns is ever deleted.

        The list the installer wrote into the folder ($FileListName) decides when there is one. A copy from before that
        list is told by three things together, which name every file of every release since 0.2.6: the files of the package
        being installed, what the copy's own *.deps.json files list, and the few kinds of files neither names
        ($OwnFilePattern).
    .PARAMETER Folder
        The folder; it exists.
    .PARAMETER PackageFiles
        The relative paths of the files of the package being installed; empty when there is none (an uninstall).
    .OUTPUTS
        Hashtable with two hashtables of relative paths, compared without regard to case: Files, the own files there are,
        and Folders, every folder that holds one.
    #>
    $names = @{}
    $list = Join-Path $Folder $FileListName
    $listed = Test-Path -LiteralPath $list -PathType Leaf
    if ($listed) {
        $names[$FileListName] = $true
        foreach ($line in @(Get-Content -LiteralPath $list -Encoding UTF8)) {
            if ($line -and -not $line.StartsWith('#')) { $names[$line.Trim()] = $true }
        }
    }
    else {
        foreach ($file in $PackageFiles) { $names[$file] = $true }
        foreach ($dependencies in @(Get-ChildItem -LiteralPath $Folder -Filter '*.deps.json' -File -Force -ErrorAction SilentlyContinue)) {
            if ($dependencies.Name -notmatch $OwnFilePattern) { continue }
            # Only next to a program of ours: a file of this name alone says nothing.
            $names['LICENSE'] = $true
            try {
                $targets = (Get-Content -LiteralPath $dependencies.FullName -Raw -Encoding UTF8 | ConvertFrom-Json).targets
                foreach ($library in @($targets.PSObject.Properties | ForEach-Object { $_.Value.PSObject.Properties } | ForEach-Object { $_.Value })) {
                    foreach ($kind in 'runtime', 'native', 'resources') {
                        if (-not $library.PSObject.Properties[$kind]) { continue }
                        foreach ($asset in $library.$kind.PSObject.Properties) {
                            # "lib/net10.0/Some.dll" is published as Some.dll, a language's resources as de\Some.dll.
                            $name = $asset.Name.Substring($asset.Name.LastIndexOf('/') + 1)
                            if ($kind -eq 'resources') { $name = "$($asset.Value.locale)\$name" }
                            $names[$name] = $true
                        }
                    }
                }
            }
            catch {
                # A damaged list names nothing: what only it knew stays in the folder, which costs room and nothing else.
                Write-Note "$($dependencies.Name) could not be read; files only it lists are left alone."
            }
        }
    }

    # The folders worth a look: the ones these files are in. Another one may hold a whole drive's worth of somebody's files.
    $folders = @{}
    foreach ($name in @($names.Keys)) {
        for ($parent = Split-Path -Parent $name; $parent; $parent = Split-Path -Parent $parent) { $folders[$parent] = $true }
    }

    $own = @{ Files = @{}; Folders = @{} }
    $prefix = $Folder.TrimEnd('\').Length + 1
    # Links are not followed: what is behind one is never BetterClipboard's.
    $pending = New-Object System.Collections.Queue
    $pending.Enqueue($Folder)
    while ($pending.Count -gt 0) {
        foreach ($item in @(Get-ChildItem -LiteralPath $pending.Dequeue() -Force -ErrorAction SilentlyContinue)) {
            $relative = $item.FullName.Substring($prefix)
            if ($item.PSIsContainer) {
                $isLink = [bool] ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)
                if (-not $isLink -and ($folders.ContainsKey($relative) -or (-not $listed -and $relative -match $OwnFolderPattern))) { $pending.Enqueue($item.FullName) }
            }
            elseif ($names.ContainsKey($relative) -or (-not $listed -and $relative -match $OwnFilePattern)) {
                $own.Files[$relative] = $true
                for ($parent = Split-Path -Parent $relative; $parent; $parent = Split-Path -Parent $parent) { $own.Folders[$parent] = $true }
            }
        }
    }

    return $own
}

function Get-OtherItems([string] $Folder, [hashtable] $Own, [string] $Below = '') {
    <#
    .SYNOPSIS
        What a BetterClipboard folder holds besides BetterClipboard: files, and folders with nothing of its in them as a
        whole.
    .PARAMETER Folder
        The folder.
    .PARAMETER Own
        Get-OwnFiles' answer for it.
    .PARAMETER Below
        The relative path of the subfolder to look into; for the function itself.
    .OUTPUTS
        System.String: relative paths. Wrap the call in @(): one or none is not an array.
    #>
    $here = if ($Below) { Join-Path $Folder $Below } else { $Folder }
    foreach ($item in @(Get-ChildItem -LiteralPath $here -Force)) {
        $relative = if ($Below) { "$Below\$($item.Name)" } else { $item.Name }
        if ($item.PSIsContainer -and $Own.Folders.ContainsKey($relative)) {
            Get-OtherItems -Folder $Folder -Own $Own -Below $relative
        }
        elseif ($item.PSIsContainer -or -not $Own.Files.ContainsKey($relative)) {
            $relative
        }
    }
}

function Move-OtherItems([string] $From, [string] $To, [string[]] $Items) {
    <#
    .SYNOPSIS
        Moves somebody else's files and folders into the new version's folder, to the same places, and returns the ones
        that could not be moved. Never overwrites and never deletes.
    .PARAMETER From
        The previous version's folder ("<install>.old").
    .PARAMETER To
        The new version's folder.
    .PARAMETER Items
        Relative paths (Get-OtherItems).
    .OUTPUTS
        System.String: the relative paths that are still in From. Wrap the call in @().
    #>
    foreach ($relative in $Items) {
        $source = Join-Path $From $relative
        $target = Join-Path $To $relative
        try {
            # .NET's own moves: Move-Item copies and deletes a folder in some cases, and follows a link inside it.
            [void] [IO.Directory]::CreateDirectory((Split-Path -Parent $target))
            if (Test-Path -LiteralPath $target) {
                # The new version ships a file of this name for the first time.
                $target = "$target.kept-$((Get-Date).ToString('yyyyMMddHHmmss'))"
                Write-Note "$relative was yours and is BetterClipboard's from this version on; yours is now $(Split-Path -Leaf $target)."
            }

            if (Test-Path -LiteralPath $source -PathType Container) { [IO.Directory]::Move($source, $target) } else { [IO.File]::Move($source, $target) }
        }
        catch {
            Write-Note "$relative could not be moved ($($_.Exception.Message))."
            $relative
        }
    }
}

function Remove-ProgramFolder([string] $Path, [string[]] $PackageFiles = @()) {
    <#
    .SYNOPSIS
        Deletes BetterClipboard from a folder: the whole folder when there is nothing else in it, else its own files alone.
        Every deletion of a program folder goes through here.
    .PARAMETER Path
        The folder.
    .PARAMETER PackageFiles
        See Get-OwnFiles.
    .OUTPUTS
        System.String: relative paths of what is somebody else's and stays. Wrap the call in @().
    .NOTES
        Throws at the first file that cannot be deleted, as Remove-Item does; the callers know what that means for them.
    #>
    $own = Get-OwnFiles -Folder $Path -PackageFiles $PackageFiles
    $others = @(Get-OtherItems -Folder $Path -Own $own)
    if ($others.Count -eq 0) {
        Remove-Item -LiteralPath $Path -Recurse -Force
        return
    }

    foreach ($file in @($own.Files.Keys)) { Remove-Item -LiteralPath (Join-Path $Path $file) -Force }
    # The deepest first, and only when nothing is left in it.
    foreach ($folder in @($own.Folders.Keys | Sort-Object -Property Length -Descending)) {
        $full = Join-Path $Path $folder
        if (@(Get-ChildItem -LiteralPath $full -Force).Count -eq 0) { Remove-Item -LiteralPath $full -Force }
    }

    return $others
}

function Test-ProgramFolder([string] $Path, [string[]] $PackageFiles = @()) {
    <#
    .SYNOPSIS
        Whether a folder may become (or is) BetterClipboard's: it does not exist, is empty, holds a BetterClipboard, or
        holds nothing but files of one (what an uninstall could not delete because a program had it open).
    .DESCRIPTION
        The folders the installer picks by itself count as BetterClipboard's whatever is in them: nobody else has a reason
        to use them, and refusing them would leave a user with a broken copy without a way to install again. What is
        somebody else's there is still kept.
    .PARAMETER Path
        The folder.
    .PARAMETER PackageFiles
        See Get-OwnFiles.
    .OUTPUTS
        System.Boolean.
    #>
    if (-not (Test-Path -LiteralPath $Path)) { return $true }
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) { return $false }
    foreach ($sign in $ExeName, $FileListName) {
        if (Test-Path -LiteralPath (Join-Path $Path $sign) -PathType Leaf) { return $true }
    }

    foreach ($default in (Join-Path $env:LOCALAPPDATA 'Programs\BetterClipboard'), (Join-Path (Get-ProgramFilesFolder) $AppName)) {
        if (Test-SamePath $Path $default) { return $true }
    }

    # Explorer's own two hidden files say nothing about whose folder it is.
    $others = @(Get-OtherItems -Folder $Path -Own (Get-OwnFiles -Folder $Path -PackageFiles $PackageFiles) | Where-Object { $_ -notin 'desktop.ini', 'Thumbs.db' })
    return $others.Count -eq 0
}

function Confirm-InstallFolder([string] $Path) {
    <#
    .SYNOPSIS
        Refuses an install folder that holds somebody else's files, or that is a whole drive, before anything is downloaded
        or closed.
    .DESCRIPTION
        BetterClipboard is about 480 files: in a folder of tools they would bury what is there, and an uninstall would have
        to pick them out again. Until 0.2.15 it was worse: the folder's other files were deleted (Get-OwnFiles says how).
    .PARAMETER Path
        The install folder.
    .NOTES
        Throws, naming a folder that works.
    #>
    $full = [IO.Path]::GetFullPath($Path)
    if ($full -eq [IO.Path]::GetPathRoot($full)) {
        throw "$Path is a whole drive, and BetterClipboard needs a folder of its own: use -InstallDir `"$(Join-Path $full $AppName)`" instead. Nothing was changed."
    }

    if (-not (Test-ProgramFolder $Path)) {
        throw "$Path holds other files, and BetterClipboard needs a folder of its own: use -InstallDir `"$(Join-Path $Path $AppName)`" instead. Nothing was changed."
    }
}

function Clear-SwapNames([string] $Staging, [string] $Previous, [string[]] $PackageFiles) {
    <#
    .SYNOPSIS
        Makes the two names of a swap free, "<install>.new" and "<install>.old", without losing a file of anybody's.
    .DESCRIPTION
        They are left by a run that was cut short. One that stopped between the swap's two renames has the only copy of the
        folder under "<install>.old": it gets its name back first. One that stopped right after the swap may still hold the
        files that are not BetterClipboard's, which had not been moved over yet: they go where they were meant to.
    .PARAMETER Staging
        "<install>.new".
    .PARAMETER Previous
        "<install>.old".
    .PARAMETER PackageFiles
        The files of the package being installed.
    .NOTES
        Throws when a folder of that name is not an earlier install's: it is not this installer's to delete.
    #>
    foreach ($leftover in $Staging, $Previous) {
        if (-not (Test-ProgramFolder $leftover -PackageFiles $PackageFiles)) {
            throw "$leftover is in the way: it is not from an earlier install. Move or rename it, then run the installer again. Nothing was changed."
        }
    }

    if ((Test-Path -LiteralPath $Previous) -and -not (Test-Path -LiteralPath $InstallDir)) {
        Rename-WithRetry -Path $Previous -NewName (Split-Path $InstallDir -Leaf)
    }

    if (Test-Path -LiteralPath $Previous) {
        $others = @(Get-OtherItems -Folder $Previous -Own (Get-OwnFiles -Folder $Previous -PackageFiles $PackageFiles))
        Restore-OtherItems -Previous $Previous -Items $others -PackageFiles $PackageFiles
    }

    foreach ($leftover in $Staging, $Previous) { Remove-Leftover $leftover }
}

function Restore-OtherItems([string] $Previous, [string[]] $Items, [string[]] $PackageFiles) {
    <#
    .SYNOPSIS
        Brings what is not BetterClipboard's from the previous version's folder into the new one. What cannot go there is
        kept in a folder of its own next to it, "<install>.kept-<time>", which no later run touches.
    .DESCRIPTION
        A folder only administrators may change (a copy for every user, one with UI access) takes nothing over: a file from
        a folder that ordinary users could write to before may be a program library planted there, which BetterClipboard
        would then load for every user or with UI access.
    .PARAMETER Previous
        "<install>.old".
    .PARAMETER Items
        What is not BetterClipboard's in it (Get-OtherItems).
    .PARAMETER PackageFiles
        See Get-OwnFiles.
    #>
    if ($Items.Count -eq 0) { return }
    $protected = $script:ForAllUsers -or (Test-UiAccessFolder $InstallDir)
    $left = @(if ($protected) { $Items } else { Move-OtherItems -From $Previous -To $InstallDir -Items $Items })
    if ($left.Count -eq 0) {
        Write-Note "Kept $($Items.Count) file(s) and folder(s) in $InstallDir that are not BetterClipboard's."
        return
    }

    $keptName = "$(Split-Path $InstallDir -Leaf).kept-$((Get-Date).ToString('yyyyMMddHHmmss'))"
    try {
        $null = @(Remove-ProgramFolder -Path $Previous -PackageFiles $PackageFiles)
    }
    catch {
        # An old file still in use: it stays beside the others, in a folder that is no longer the installer's.
        Write-Note "Some files of the previous version are still in use and stay there too ($($_.Exception.Message))."
    }

    Rename-WithRetry -Path $Previous -NewName $keptName
    Write-Warning "$($left.Count) file(s) and folder(s) in $InstallDir are not BetterClipboard's and could not stay there; they are kept in $(Join-Path (Split-Path -Parent $InstallDir) $keptName)."
}

function Write-FileList([string] $Folder) {
    <#
    .SYNOPSIS
        Writes the list of BetterClipboard's own files into its folder ($FileListName), which later updates and the uninstall
        go by (Get-OwnFiles).
    .PARAMETER Folder
        The folder with nothing but the extracted package in it ("<install>.new").
    .OUTPUTS
        System.String[]: the relative paths of the package's files.
    #>
    $prefix = $Folder.TrimEnd('\').Length + 1
    $files = @(Get-ChildItem -LiteralPath $Folder -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($prefix) } | Sort-Object)
    $lines = @('# The files BetterClipboard''s installer put into this folder. Updates and the uninstall remove these and leave every other file alone.') + $files
    [IO.File]::WriteAllLines((Join-Path $Folder $FileListName), [string[]] $lines)
    return $files
}

function Remove-Leftover([string] $Path, [switch] $BestEffort) {
    <#
    .SYNOPSIS
        Removes a folder an earlier install left next to the install folder ("<install>.new" or "<install>.old"); one
        that cannot be removed is renamed aside, so its name is free for this install.
    .DESCRIPTION
        Only for a folder that holds nothing but BetterClipboard's files: Clear-SwapNames and Restore-OtherItems see to that.

        A file of the previous version can stay in use long after that version closed. Found 2026-11-08 on the owner's
        PC: ShareX had loaded DWriteCore.dll from the install folder (Settings > Add bclip to PATH puts that folder on the
        user PATH, and Windows' DLL search falls back to the PATH), held it for days, and the update to 0.2.9 could not
        delete it from "<install>.old". Every later install and update then failed at its first step on that one file.
        Now the folder is renamed to "<install>.old-stale-<time>" - a loaded DLL does not keep its folder from being
        renamed; the update that left it had renamed the same folder - and a later run removes it once nothing holds it
        (Remove-StaleLeftovers).
    .PARAMETER Path
        The leftover folder.
    .PARAMETER BestEffort
        Never throw and say nothing (after a successful swap: the new version is in place, and the next run cleans up).
    .NOTES
        Without -BestEffort, throws when the folder can be neither removed nor renamed: a file in it is open without
        delete sharing, which would also keep the swap from working, so the message names what to close.
    #>
    if (-not (Test-Path -LiteralPath $Path)) { return }
    Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction SilentlyContinue
    if (-not (Test-Path -LiteralPath $Path)) { return }

    $asideName = "$(Split-Path -Leaf $Path)-stale-$((Get-Date).ToString('yyyyMMddHHmmss'))"
    try {
        Rename-Item -LiteralPath $Path -NewName $asideName -ErrorAction Stop
        if (-not $BestEffort) {
            Write-Note "A file of an earlier version is still in use by another program; its folder was set aside as $asideName and goes at a later install."
        }
    }
    catch {
        if ($BestEffort) { return }
        throw "The folder $Path from an earlier install is still in use by another program and can be neither removed nor renamed ($($_.Exception.Message)). Close that program (a terminal or File Explorer window open in it), then try again."
    }
}

function Remove-StaleLeftovers {
    <#
    .SYNOPSIS
        Removes the folders Remove-Leftover set aside earlier ("<install>.old-stale-<time>", "<install>.new-stale-<time>")
        where nothing holds them any more; silently, leaving the rest for a later run.
    #>
    $parent = Split-Path -Parent $InstallDir
    $leaf = Split-Path -Leaf $InstallDir
    if (-not $parent -or -not (Test-Path -LiteralPath $parent -PathType Container)) { return }
    foreach ($stale in @(Get-ChildItem -LiteralPath $parent -Directory -Filter "$leaf.*-stale-*" -ErrorAction SilentlyContinue)) {
        # An installer up to 0.2.15 set the whole old folder aside, with whatever else was in it: that stays.
        try { $null = @(Remove-ProgramFolder -Path $stale.FullName) } catch { continue }
    }
}

function Remove-TemporaryPictures {
    <#
    .SYNOPSIS
        With -RemoveData: deletes the pictures the app's "Save to temp and" wrote, %TEMP%\BetterClipboard (CLAUDE.md
        2.49), which are plain PNG files outside the history and which the app deletes only when it starts again.
    .DESCRIPTION
        Best effort: a file another program still holds open (a picture pasted into it as a file) stays, and the note
        says where; Windows' own clean-up of temporary files removes it later. This account's temporary folder only:
        other accounts' pictures are in their own profiles. The folder holds nothing but those pictures (an isolated
        instance's are in a subfolder of it); the installer's own staging folders have other names.
    #>
    $folder = Join-Path ([IO.Path]::GetTempPath()) $AppName
    if (-not (Test-Path -LiteralPath $folder)) { return }
    Write-Step "Deleting the temporary pictures in $folder"
    Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $folder) {
        Write-Note "Some temporary pictures are still open in another program and stay in $folder until Windows cleans up its temporary files."
    }
}

function Switch-ToNewVersion([string] $Staging, [string] $Previous, [string[]] $PackageFiles) {
    <#
    .SYNOPSIS
        Puts the new version into the install folder while BetterClipboard is closed: two renames, then what is not
        BetterClipboard's comes over from the old folder. A failure puts the previous version back and starts it again.
    .DESCRIPTION
        Everything that can fail between the closing and the new version being in place belongs into the try block here, with
        Undo-FailedSwap behind it. Until 0.2.16 the steps before the first rename stood in front of it, and one of them failed
        for every folder directly below a drive in Windows PowerShell 5.1, the one the app's update button uses: the install
        ended, and BetterClipboard stayed closed (found 2026-12-22). An install folder the account may not list did the same.
    .PARAMETER Staging
        The new version's folder ("<install>.new"), extracted and with its list of files (Write-FileList).
    .PARAMETER Previous
        The name the old folder gets meanwhile ("<install>.old"); free (Clear-SwapNames).
    .PARAMETER PackageFiles
        Write-FileList's answer.
    .NOTES
        Throws when the new version is not in place; the previous one is then where it was, and runs again if it ran.
    #>
    $renaming = $false
    try {
        # Not New-Item: Windows PowerShell 5.1 refuses it for a drive's root ("D:\", the parent of D:\BetterClipboard), also
        # with -Force and with nothing to make.
        [void] [IO.Directory]::CreateDirectory((Split-Path -Parent $InstallDir))
        # What somebody else put into the folder, by the list of the version that is there now: it goes along (below).
        $others = @(if (Test-Path -LiteralPath $InstallDir) { Get-OtherItems -Folder $InstallDir -Own (Get-OwnFiles -Folder $InstallDir -PackageFiles $PackageFiles) })
        # Each rename retries while another process briefly holds the folder.
        $renaming = $true
        if (Test-Path -LiteralPath $InstallDir) { Rename-WithRetry -Path $InstallDir -NewName (Split-Path -Leaf $Previous) }
        Rename-WithRetry -Path $Staging -NewName (Split-Path -Leaf $InstallDir)
    }
    catch {
        Undo-FailedSwap -Staging $Staging -Previous $Previous -Reason $_.Exception.Message -InUse $renaming
    }

    # A failure from here on starts the new version, except when the caller asked for no start at all: BetterClipboard is
    # installed, and -NoLaunch says that whoever runs this starts it.
    $script:NewVersionInPlace = $true
    if ($NoLaunch) { $script:ToRestart = $null }

    # What is not BetterClipboard's comes over first; then a file of the old version that another program still holds only
    # sets the old folder aside under a name of its own, so the next install or update does not trip over it
    # (Remove-Leftover). Neither is a reason to end the install: the old folder is then left as it is, with everything of
    # somebody else's still in it, and the next run brings it over (Clear-SwapNames).
    try {
        Restore-OtherItems -Previous $Previous -Items $others -PackageFiles $PackageFiles
        Remove-Leftover $Previous -BestEffort
    }
    catch {
        Write-Warning "What is not BetterClipboard's could not be brought over from the previous version's folder ($($_.Exception.Message)). It is still in $Previous, and the next install or update brings it over."
    }
}

function Undo-FailedSwap([string] $Staging, [string] $Previous, [string] $Reason, [bool] $InUse) {
    <#
    .SYNOPSIS
        Leaves the installed version as it was after a swap that failed, starts it again for everyone it was running for
        (Restart-AfterFailure), and throws.
    .PARAMETER Staging
        The new version's folder ("<install>.new"): removed.
    .PARAMETER Previous
        The old version's backup name ("<install>.old"): renamed back when the old folder was moved already.
    .PARAMETER Reason
        The error message of what failed, quoted in the thrown error.
    .PARAMETER InUse
        Whether it was a rename that failed for 10 seconds: a program holds the folder, and the message says what to close.
    #>
    if ((Test-Path -LiteralPath $Previous) -and -not (Test-Path -LiteralPath $InstallDir)) {
        try {
            Rename-WithRetry -Path $Previous -NewName (Split-Path -Leaf $InstallDir)
        }
        catch {
            # Its only copy, under the name the next run looks for first (Clear-SwapNames). Said instead of the bare error.
            $Reason = "$Reason The previous version is still in $Previous ($($_.Exception.Message)); the next run of the installer puts it back."
        }
    }

    Remove-Item -LiteralPath $Staging -Recurse -Force -ErrorAction SilentlyContinue

    $outcome = if (Test-Path -LiteralPath $InstallDir) { 'so it was not updated; the installed version is unchanged.' } else { 'so nothing was installed.' }
    if ($InUse) {
        $failure = "The install folder $InstallDir stayed in use by another program for 10 s, $outcome"
        # After the app's own update the way back is its update button, not an installer the user never ran.
        $retry = if ($Update) { 'then update again' } else { 'then run the installer again' }
        $advice = "Close programs that use that folder (a terminal or File Explorer window open in it), $retry. ($Reason)"
    }
    else {
        $failure = "BetterClipboard could not be put into $InstallDir, $outcome"
        $advice = "($Reason)"
    }

    # Before the app is started again: it reads the result at its start, to tell the user the update failed.
    Write-InstallResult $false "$failure $advice"
    throw "$failure$(Restart-AfterFailure) $advice"
}

function Restart-AfterFailure {
    <#
    .SYNOPSIS
        Starts BetterClipboard again for everyone this run closed it for, after something failed, and says so in a sentence
        for the error message. Does it once: a second call has nothing left to start.
    .DESCRIPTION
        An install or update stops the app, and leaving it stopped would leave the user without their clipboard history until
        their next sign-in. What comes back is what is there: the new version once it is in place, else the copy that ran,
        which an install may have closed in another folder than the one it installs into (-InstallDir on a PC with a copy in
        %LOCALAPPDATA%\Programs; until 0.2.16 only the install folder was looked at, and that copy stayed closed).

        After the app's own update it comes back the way it ran, in the background; after an install by a plain start, which
        opens Settings. Only this account's own copy is started here, and only when this account is the signed-in user's:
        from another account (SYSTEM, an administrator's credentials on a user's desktop) it would run as that account, on
        its history. Every other user whose copy this run closed gets theirs back too, whatever -NoLaunch says: it is what
        they ran (Restart-ClosedCopies).
    .OUTPUTS
        System.String: '' when nothing was started, else a sentence with a space in front.
    .NOTES
        Never throws: the caller is about to report the failure that matters.
    #>
    if ($null -eq $script:ToRestart) { return '' }
    $closed = $script:ToRestart
    $script:ToRestart = $null

    $restarted = $false
    $ownCopy = -not $script:ForAllUsers -or $script:ForDesktopUser
    try {
        $program = if ($closed.WasRunning -and $ownCopy) { Get-ProgramToRestart -Before $script:CopiesBeforeClosing -Exe $closed.Exe } else { '' }
        if ($program) {
            if ($Update) { Start-AppAfterUpdate $program } else { Start-AppUnelevated $program }
            $restarted = $true
        }
    }
    catch {
        Write-Warning "BetterClipboard was closed and could not be started again ($($_.Exception.Message)). Start it from the Start menu."
    }

    $forOthers = Restart-ClosedCopies -Before $script:CopiesBeforeClosing -Exe $closed.Exe
    if ($restarted -and $forOthers -gt 0) { return " BetterClipboard was started again, and for $forOthers other user(s)." }
    if ($restarted) { return ' BetterClipboard was started again.' }
    if ($forOthers -gt 0) { return " BetterClipboard was started again for $forOthers user(s)." }
    return ''
}

function Get-ProgramToRestart([object[]] $Before, [string] $Exe) {
    <#
    .SYNOPSIS
        Which BetterClipboard this account gets back after a run that closed it and then failed.
    .PARAMETER Before
        Get-RunningCopies' answer from before this run closed anything.
    .PARAMETER Exe
        The BetterClipboard.exe of the install folder; it need not exist.
    .OUTPUTS
        System.String: the full path of a program that is there, or '' when there is none to start: none was closed, it is
        gone, or it runs again already (a second start would only open its window).
    .NOTES
        A copy of the Microsoft Store edition is never named: started by its path it would run without its package, on
        another history (Restart-ClosedCopies). Its user finds it in the Start menu.
    #>
    $before = @($Before | Where-Object { $_ -and $_.Path })
    $now = @(Get-RunningCopies | Where-Object { $_ -and $_.Path })
    if ($Update -or $script:NewVersionInPlace -or $before.Count -eq 0) {
        # An update closes only what runs from its own folder. Once the new version is in place, it is the one to start. And
        # when Windows could not say what ran, the install folder's own is the best guess.
        $candidates = @($Exe)
    }
    else {
        $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        $session = (Get-Process -Id $PID).SessionId
        # Closed means that its process (the same id and start time) is gone: one that could not be stopped still runs.
        $closed = @($before | Where-Object {
                $copy = $_
                $copy.Session -eq $session -and $copy.Sid -eq $me -and $copy.Path -notlike '*\WindowsApps\*' -and
                    @($now | Where-Object { $_.Id -eq $copy.Id -and $_.Started -eq $copy.Started }).Count -eq 0
            } | ForEach-Object { [string] $_.Path })
        # Of several, the one in the folder this run is about: the others may be test copies with a data folder of their own.
        $candidates = @($closed | Where-Object { Test-SamePath $_ $Exe }) + @($closed | Where-Object { -not (Test-SamePath $_ $Exe) })
    }

    foreach ($candidate in $candidates) {
        if (@($now | Where-Object { Test-SamePath $_.Path $candidate }).Count -gt 0) { return '' }
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
    }

    return ''
}

function Restart-Explorer {
    $session = (Get-Process -Id $PID).SessionId
    $running = @(Get-Process -Name explorer -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $session })
    if ($running.Count -eq 0) {
        # No shell in this session (a remote or service session, a replaced shell): nothing to restart, and starting
        # one here would open a stray File Explorer window. Explorer reads the change whenever it next starts.
        Write-Note 'Explorer is not running in this session; the change applies when it next starts.'
        return
    }

    Write-Step 'Restarting Explorer so the change takes effect (the taskbar blinks once; open folder windows close)'
    $running | Stop-Process -Force

    # Winlogon restarts the shell by itself (AutoRestartShell); starting one too would open a stray
    # File Explorer window, so only start it if it did not come back.
    $deadline = (Get-Date).AddSeconds(6)
    while ((Get-Date) -lt $deadline) {
        if (Get-Process -Name explorer -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $session }) {
            return
        }

        Start-Sleep -Milliseconds 250
    }

    Start-Process explorer.exe
}

function Get-DisabledHotkeys {
    # StrictMode makes reading a missing registry value (or a property of $null) an error, hence the
    # explicit property check; an absent value means "Explorer registers every Win+<key> it knows".
    $item = Get-ItemProperty -Path $ExplorerAdvancedPath -ErrorAction SilentlyContinue
    if ($item -and $item.PSObject.Properties['DisabledHotkeys']) { return [string] $item.DisabledHotkeys }
    return ''
}

function Test-KeyReleased([char] $Key) {
    <#
    .SYNOPSIS
        Whether Explorer's DisabledHotkeys releases Win+$Key (case-insensitive, like Explorer).
    .PARAMETER Key
        A letter or digit.
    .OUTPUTS
        System.Boolean.
    #>
    return (Get-DisabledHotkeys).ToUpperInvariant().Contains([string] [char]::ToUpperInvariant($Key))
}

function Set-ExplorerHotkeysReleased([char[]] $Keys, [bool] $Release) {
    <#
    .SYNOPSIS
        Adds ($Release) or removes Win+<key> shortcuts in Explorer's DisabledHotkeys, keeping every other character.
    .DESCRIPTION
        Each character of the value disables one Win+<char> combination in Explorer; the user's other letters stay
        intact and in place, and a key already listed in either case is not added again - the same rules as the app's
        ExplorerHotkeys.WithKeys, so the two never fight over the value. Explorer reads it when it (re)starts.
    .PARAMETER Keys
        Letters or digits.
    .PARAMETER Release
        $true to release them from Explorer, $false to give them back.
    .OUTPUTS
        System.Boolean: whether the value changed (Explorer must restart to notice).
    #>
    $current = Get-DisabledHotkeys
    $upper = @($Keys | ForEach-Object { [char]::ToUpperInvariant($_) } | Select-Object -Unique)
    if ($Release) {
        $next = $current
        foreach ($key in $upper) {
            if (-not $next.ToUpperInvariant().Contains([string] $key)) { $next += $key }
        }
    }
    else {
        $next = -join ($current.ToCharArray() | Where-Object { $upper -notcontains [char]::ToUpperInvariant($_) })
    }

    if ($next -ceq $current) {
        return $false
    }

    if ($next.Length -eq 0) {
        Remove-ItemProperty -Path $ExplorerAdvancedPath -Name DisabledHotkeys -ErrorAction SilentlyContinue
    }
    else {
        # Explorer\Advanced holds every Explorer setting: only ever add the value (Confirm-RegistryKey says why).
        Confirm-RegistryKey $ExplorerAdvancedPath
        Set-ItemProperty -Path $ExplorerAdvancedPath -Name DisabledHotkeys -Value $next -Type String
    }

    return $true
}

function Get-ReleasableKey([string] $Shortcut) {
    <#
    .SYNOPSIS
        The key Explorer's DisabledHotkeys would need to free $Shortcut: its letter or digit when the shortcut is exactly
        Win plus one letter or digit; otherwise $null.
    .DESCRIPTION
        Only such shortcuts can be released from Explorer: the value names a character, not a set of modifiers (V freed
        Win+V alone - Win+Ctrl+V stayed with Windows). Every other shortcut someone owns is taken over by the app's
        keyboard hook. Accepts the spellings the app does for the Windows key, any case, spaces around '+'.
    .PARAMETER Shortcut
        A shortcut as written in settings or on the command line.
    .OUTPUTS
        System.Char, or $null.
    #>
    if ($Shortcut -match '^\s*(win|windows|meta|super|cmd)\s*\+\s*([a-z0-9])\s*$') {
        return [char]::ToUpperInvariant($Matches[2][0])
    }

    return $null
}

function Test-IsWinV([string] $Shortcut) {
    return (Get-ReleasableKey $Shortcut) -eq [char] 'V'
}

function Format-KeyNames([char[]] $Keys) {
    <#
    .SYNOPSIS
        "Win+V", "Win+V and Win+C", "Win+V, Win+C and Win+1" - for the installer's messages.
    .PARAMETER Keys
        Letters or digits.
    .OUTPUTS
        System.String.
    #>
    $names = @($Keys | ForEach-Object { "Win+$([char]::ToUpperInvariant($_))" })
    if ($names.Count -le 1) { return -join $names }
    return "$($names[0..($names.Count - 2)] -join ', ') and $($names[-1])"
}

function Get-ConfiguredHotkeys {
    <#
    .SYNOPSIS
        The shortcuts BetterClipboard's settings name (main one first), read without changing anything.
    .DESCRIPTION
        No settings file yet (a first install) means the app's default, Win+V. A file this PowerShell cannot read
        (the app's own reader also skips comments) gives $null - "unknown" - so nothing is taken over or given back
        on a guess.
    .OUTPUTS
        System.String[] (one array, never unrolled), or $null.
    #>
    $path = Join-Path $DataDir 'settings.json'
    if (-not (Test-Path -LiteralPath $path)) {
        return , @('Win+V')
    }

    try {
        $json = [IO.File]::ReadAllText($path) | ConvertFrom-Json
    }
    catch {
        return $null
    }

    $main = 'Win+V'
    if ($json.PSObject.Properties['OpenHotkey'] -and -not [string]::IsNullOrWhiteSpace([string] $json.OpenHotkey)) {
        $main = ([string] $json.OpenHotkey).Trim()
    }

    $list = @($main)
    if ($json.PSObject.Properties['ExtraOpenHotkeys'] -and $json.ExtraOpenHotkeys) {
        $list += @($json.ExtraOpenHotkeys | ForEach-Object { ([string] $_).Trim() } | Where-Object { $_ })
    }

    return , $list
}

function Get-RequestedHotkeys($Configured) {
    <#
    .SYNOPSIS
        The shortcuts this run must give BetterClipboard, or $null to keep the configured ones.
    .DESCRIPTION
        -Hotkey replaces the list (Win+V first unless -NoTakeOverWinV); -NoTakeOverWinV alone keeps the configured
        shortcuts except Win+V (Win+Alt+V when none is left); -TakeOverWinV adds Win+V back when the configured ones
        lack it. Whitespace is dropped from every shortcut: it never matters inside one, and an argument without spaces
        reaches BetterClipboard.exe unchanged on PowerShell 5.1 and 7 alike, which join -ArgumentList unquoted.
    .PARAMETER Configured
        Get-ConfiguredHotkeys' answer.
    .OUTPUTS
        System.String[] (one array, never unrolled), or $null.
    #>
    if ($Hotkey) {
        $list = @($Hotkey | ForEach-Object { ([string] $_) -replace '\s+', '' } | Where-Object { $_ })
        if ($list.Count -eq 0) {
            throw '-Hotkey names no shortcut. Example: -Hotkey Win+Alt+V, Ctrl+Alt+F9'
        }

        if (-not $NoTakeOverWinV) { $list = @('Win+V') + $list }
        return , $list
    }

    if ($NoTakeOverWinV) {
        $kept = @(@($Configured) | Where-Object { $_ -and -not (Test-IsWinV $_) } | ForEach-Object { $_ -replace '\s+', '' })
        if ($kept.Count -eq 0) { $kept = @($AlternativeHotkey) }
        return , $kept
    }

    if ($TakeOverWinV -and $null -ne $Configured -and @(@($Configured) | Where-Object { Test-IsWinV $_ }).Count -eq 0) {
        return , (@('Win+V') + @(@($Configured) | ForEach-Object { $_ -replace '\s+', '' }))
    }

    return $null
}

function Invoke-HotkeyCommand([string] $Exe, [string[]] $Shortcuts, [switch] $Validate) {
    <#
    .SYNOPSIS
        Runs "BetterClipboard.exe --set-hotkeys [--validate] <shortcuts>" and returns the canonical shortcuts it printed.
    .DESCRIPTION
        The app's own parser decides what a shortcut is and spells it canonically (win + alt + v -> Alt+Win+V); without
        -Validate the app's own settings store saves them (it refuses while that BetterClipboard runs). It is a GUI
        program, so the call operator would neither wait for it nor see its output: Start-Process redirects its
        standard output to a temp file instead.
    .PARAMETER Exe
        The BetterClipboard.exe to ask (the staging copy for -Validate, the installed one to save).
    .PARAMETER Shortcuts
        The shortcuts, main one first, without whitespace.
    .PARAMETER Validate
        Check only; save nothing.
    .OUTPUTS
        System.String[] (one array, never unrolled).
    #>
    $arguments = @('--set-hotkeys')
    if ($Validate) { $arguments += '--validate' }
    $arguments += $Shortcuts
    $outFile = [IO.Path]::GetTempFileName()
    try {
        $process = Start-Process -FilePath $Exe -ArgumentList $arguments -WorkingDirectory (Split-Path -Parent $Exe) -NoNewWindow -PassThru -RedirectStandardOutput $outFile
        # Windows PowerShell reports no exit code for a process whose handle was never taken while it ran.
        $null = $process.Handle
        if (-not $process.WaitForExit(60000)) {
            $process.Kill()
            throw "$ExeName did not answer within 60 s while checking the shortcuts."
        }

        $lines = @([IO.File]::ReadAllLines($outFile) | Where-Object { $_ })
        $code = $process.ExitCode
    }
    finally {
        Remove-Item -LiteralPath $outFile -Force -ErrorAction SilentlyContinue
    }

    if ($code -ne 0) {
        $reasons = @($lines | ForEach-Object { $_ -replace '^error:\s*', '' })
        if ($reasons.Count -eq 0) { $reasons = @("exit code $code") }
        throw ($reasons -join ' ')
    }

    return , $lines
}

function Read-InstallerState {
    <#
    .SYNOPSIS
        installer.json from an earlier run as an object, or $null when there is none or it cannot be read.
    .OUTPUTS
        PSCustomObject, or $null.
    #>
    if (-not (Test-Path $StatePath)) {
        return $null
    }

    try {
        # Named, since only Windows PowerShell's own files begin with a mark: PowerShell 7 writes it without one.
        return Get-Content -LiteralPath $StatePath -Raw -Encoding UTF8 | ConvertFrom-Json
    }
    catch {
        Write-Note 'Ignoring an unreadable installer.json from a previous install.'
        return $null
    }
}

function Get-RecordedReleasedKeys($State) {
    <#
    .SYNOPSIS
        The Win+<key> shortcuts earlier installer runs released from Explorer, as upper-case letters and digits.
    .DESCRIPTION
        installer.json's releasedKeys, plus V when only the older releasedWinV flag says so (installers before
        -Hotkey recorded nothing else).
    .PARAMETER State
        Read-InstallerState's answer.
    .OUTPUTS
        System.Char[] (one array, never unrolled).
    #>
    $keys = @()
    if ($State) {
        if ($State.PSObject.Properties['releasedKeys'] -and $State.releasedKeys) {
            $keys += @(([string] $State.releasedKeys).ToUpperInvariant().ToCharArray())
        }

        if ($State.PSObject.Properties['releasedWinV'] -and $State.releasedWinV) {
            $keys += [char] 'V'
        }
    }

    return , @($keys | Where-Object { $_ -match '^[A-Z0-9]$' } | Select-Object -Unique)
}

function Test-Reinstall($State, [string] $Folder) {
    <#
    .SYNOPSIS
        Whether this run installs over an earlier install of the same folder, whose installer.json names it.
    .DESCRIPTION
        Such a run is an update ("Running it again updates in place", README), so it keeps what was chosen in Settings
        since: Start with Windows turned off, a Win+letter shortcut given back to Windows. Until 2026-11-14 every re-run
        turned both back on. -Uninstall deletes installer.json, so an install after an uninstall is a fresh one, set up as
        usual; installer.json is written only at the end of a run, so it describes the earlier install throughout this one.
    .PARAMETER State
        Read-InstallerState's answer, or $null.
    .PARAMETER Folder
        The folder this run installs into (a full path).
    .OUTPUTS
        System.Boolean.
    #>
    if ($null -eq $State -or -not $State.PSObject.Properties['installDir'] -or -not $State.installDir) {
        return $false
    }

    return (Test-SamePath ([string] $State.installDir) $Folder)
}

function Get-KeysGivenBack($Wanted, $Recorded) {
    <#
    .SYNOPSIS
        The Win+<key> shortcuts a re-run leaves with Windows: an earlier install released them, and they are not released
        now, so they were given back to Windows in Settings (Shortcut > Release from Explorer > Give back).
    .DESCRIPTION
        While a copy stays installed, nothing but that button (or a hand edit of DisabledHotkeys) takes a key the installer
        released out of Explorer's list: a choice the re-run keeps. The caller asks only on a re-install (Test-Reinstall),
        and -TakeOverWinV still takes Win+V over again. A key no earlier install released is taken over as usual.
    .PARAMETER Wanted
        The keys of BetterClipboard's Win+letter shortcuts (Get-ReleasableKey).
    .PARAMETER Recorded
        Get-RecordedReleasedKeys' answer for the earlier install.
    .OUTPUTS
        System.Char[] (one array, never unrolled).
    #>
    return , @(@($Wanted) | Where-Object { @($Recorded) -contains $_ -and -not (Test-KeyReleased $_) })
}

# User PATH helpers - the same rules as the app's "Add bclip to PATH" button (Shell\UserPath.cs), so the
# two never disagree about whether the folder is listed.

function Get-UserPathEntries {
    # Raw value: reading it expanded and writing it back would freeze every %USERPROFILE%-style entry.
    # Callers wrap the result in @() - PowerShell unrolls a returned array (none -> $null, one -> a string).
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($UserEnvironmentKey)
    if (-not $key) { return @() }
    try {
        $raw = [string] $key.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
    }
    finally {
        $key.Dispose()
    }

    return @($raw -split ';' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}

function Test-SamePath([string] $Entry, [string] $Directory) {
    # Entries may be spelled with variables, other casing or a trailing slash; compare what they name.
    $a = [Environment]::ExpandEnvironmentVariables($Entry).TrimEnd('\', '/')
    return [string]::Equals($a, $Directory.TrimEnd('\', '/'), [StringComparison]::OrdinalIgnoreCase)
}

function Set-UserPathEntries([string[]] $Entries) {
    # REG_EXPAND_SZ like Windows' own value. [Environment]::SetEnvironmentVariable(..., 'User') would
    # write REG_SZ and silently stop every %VAR% entry from expanding.
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($UserEnvironmentKey)
    try {
        $key.SetValue('Path', ($Entries -join ';'), [Microsoft.Win32.RegistryValueKind]::ExpandString)
    }
    finally {
        $key.Dispose()
    }

    # Explorer re-reads the user environment only when told; without this, terminals started from it
    # would not see the change until the next sign-in.
    if (-not ('BetterClipboardInstaller.NativeMethods' -as [type])) {
        Add-Type -Namespace BetterClipboardInstaller -Name NativeMethods -MemberDefinition '[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);'
    }

    $ignored = [UIntPtr]::Zero
    # HWND_BROADCAST, WM_SETTINGCHANGE "Environment", SMTO_ABORTIFHUNG + 2 s: a hung window cannot stall us.
    [void] [BetterClipboardInstaller.NativeMethods]::SendMessageTimeout([IntPtr] 0xFFFF, 0x1A, [UIntPtr]::Zero, 'Environment', 2, 2000, [ref] $ignored)
}

function Test-InUserPath([string] $Directory) {
    return @(@(Get-UserPathEntries) | Where-Object { Test-SamePath $_ $Directory }).Count -gt 0
}

function Add-ToUserPath([string] $Directory) {
    $entries = @(Get-UserPathEntries)
    if (@($entries | Where-Object { Test-SamePath $_ $Directory }).Count -gt 0) {
        return $false
    }

    Set-UserPathEntries ($entries + $Directory.TrimEnd('\', '/'))
    return $true
}

function Remove-FromUserPath([string] $Directory) {
    $entries = @(Get-UserPathEntries)
    $kept = @($entries | Where-Object { -not (Test-SamePath $_ $Directory) })
    if ($kept.Count -eq $entries.Count) {
        return $false
    }

    Set-UserPathEntries $kept
    return $true
}

function Get-ChocolateyCopy {
    <#
    .SYNOPSIS
        BetterClipboard.exe of a Chocolatey install (the betterclipboard package), or $null without one.
    .DESCRIPTION
        Both copies use the same history, so neither may undo the other's "Start with Windows" entry or Win+V
        release; the package (packaging/chocolatey) applies the same rule the other way round.
    .OUTPUTS
        System.String, or $null.
    #>
    $root = if ($env:ChocolateyInstall) { $env:ChocolateyInstall } else { Join-Path $env:ProgramData 'chocolatey' }
    $exe = Join-Path $root 'lib\betterclipboard\tools\app\BetterClipboard.exe'
    if (Test-Path -LiteralPath $exe) { return $exe }
    return $null
}

function Get-StoreEditionData {
    <#
    .SYNOPSIS
        What BetterClipboard's Microsoft Store edition keeps for this account: its package's LocalState folder and whether
        it shares this installer's history folder, or $null when that edition is not installed here or was never opened.
    .DESCRIPTION
        Windows keeps a Store app's data in %LOCALAPPDATA%\Packages\<package family name> and removes that folder with
        the app, so the folder tells whether the edition is installed. The family name begins with the publisher's
        prefix, which this script does not know; the folder is recognized by "BetterClipboard" in its name and by what
        the edition writes into LocalState at its first start (docs/microsoft-store.md): data-folder.json, the record of
        where it keeps its history (since 2026-11-14), or the BetterClipboard folder of version 1.2.11.

        The record's "folder": "shared" means the edition uses %LOCALAPPDATA%\BetterClipboard, this installer's history
        folder (CLAUDE.md §2.47, "Share it"): both copies then show the same history, and deleting that folder with
        -Uninstall -RemoveData empties the Store edition's history too.

        No Appx cmdlet is used: loading that module takes seconds, Windows PowerShell and PowerShell 7 load it in
        different ways, and a look at one folder answers the question.

        Only one BetterClipboard is meant to be installed. The Store edition enforces that itself: while this
        installer's copy is installed it does not start with Windows, and opened by hand it offers to take the copy's
        place. This function only lets the installer say so beforehand.
    .OUTPUTS
        PSCustomObject with LocalState (System.String) and SharesHistory (System.Boolean), or $null.
    #>
    # An account without a profile of its own (SYSTEM in some contexts) has no such folder; Join-Path refuses ''.
    if (-not $env:LOCALAPPDATA) { return $null }
    $packages = Join-Path $env:LOCALAPPDATA 'Packages'
    if (-not (Test-Path -LiteralPath $packages)) { return $null }
    foreach ($folder in @(Get-ChildItem -LiteralPath $packages -Directory -Filter '*BetterClipboard*' -ErrorAction SilentlyContinue)) {
        $state = Join-Path $folder.FullName 'LocalState'
        $record = Join-Path $state 'data-folder.json'
        $shares = $false
        if (Test-Path -LiteralPath $record) {
            try {
                $shares = ((Get-Content -LiteralPath $record -Raw -ErrorAction Stop | ConvertFrom-Json).folder -eq 'shared')
            }
            catch {
                # An unreadable record is a record all the same: the edition is installed; whether it shares is unknown.
                $shares = $false
            }
        }
        elseif (-not (Test-Path -LiteralPath (Join-Path $state 'BetterClipboard'))) {
            continue
        }

        return [pscustomobject]@{ LocalState = $state; SharesHistory = $shares }
    }

    return $null
}

function Get-RunTarget {
    <#
    .SYNOPSIS
        Executable the "Start with Windows" value starts, or '' when there is none or it has another shape.
    .DESCRIPTION
        The value is '"<exe>" --background', the format of the app's own toggle and of this installer; the quoted
        path is returned.
    .OUTPUTS
        System.String.
    #>
    $item = Get-ItemProperty -Path $RunKeyPath -ErrorAction SilentlyContinue
    if ($item -and $item.PSObject.Properties[$AppName] -and ([string] $item.$AppName) -match '^\s*"([^"]+)"') {
        return $Matches[1]
    }

    return ''
}

function Test-Elevated {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-ProgramFilesFolder {
    <#
    .SYNOPSIS
        The 64-bit Program Files folder, also from a 32-bit PowerShell, where $env:ProgramFiles names the x86 one.
    .OUTPUTS
        System.String.
    #>
    if ($env:ProgramW6432) { return $env:ProgramW6432 }
    return $env:ProgramFiles
}

function Open-MachineKey {
    <#
    .SYNOPSIS
        Opens a key of the PC's registry in its 64-bit view (under $MachineKeyPrefix of $MachineHive), or returns $null
        when it does not exist.
    .PARAMETER SubKey
        Path under HKEY_LOCAL_MACHINE, e.g. SOFTWARE\Microsoft\Windows\CurrentVersion\Run.
    .PARAMETER Writable
        Open it for writing.
    .PARAMETER Create
        Create it when missing (implies -Writable). An existing key is opened as it is: CreateSubKey never empties a key,
        unlike "New-Item -Force" (Confirm-RegistryKey).
    .OUTPUTS
        Microsoft.Win32.RegistryKey - the caller disposes it - or $null.
    .NOTES
        Throws when the registry refuses the access (a write without administrator rights); callers say what failed.
    #>
    param([string] $SubKey, [switch] $Writable, [switch] $Create)
    $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey($MachineHive, [Microsoft.Win32.RegistryView]::Registry64)
    try {
        $path = $MachineKeyPrefix + $SubKey
        if ($Create) {
            return $base.CreateSubKey($path, $true)
        }

        return $base.OpenSubKey($path, [bool] $Writable)
    }
    finally {
        $base.Dispose()
    }
}

function Get-MachineValue([string] $SubKey, [string] $Name) {
    <#
    .SYNOPSIS
        A text value of the PC's registry (64-bit view), or '' when the key or value is missing or cannot be read.
    .PARAMETER SubKey
        Path under HKEY_LOCAL_MACHINE.
    .PARAMETER Name
        The value's name.
    .OUTPUTS
        System.String.
    #>
    try {
        $key = Open-MachineKey -SubKey $SubKey
        if (-not $key) { return '' }
        try {
            return [string] $key.GetValue($Name, '')
        }
        finally {
            $key.Dispose()
        }
    }
    catch {
        return ''
    }
}

function Get-MachineRunTarget {
    <#
    .SYNOPSIS
        Executable that the "Start with Windows" entry for every user starts, or '' without one.
    .DESCRIPTION
        The entry is '"<exe>" --background --all-users-startup', written by this installer for a copy for every user and
        by the Chocolatey package when someone other than the signed-in user installed it; the quoted path is returned.
    .OUTPUTS
        System.String.
    #>
    if ((Get-MachineValue $MachineRunSubKey $AppName) -match '^\s*"([^"]+)"') {
        return $Matches[1]
    }

    return ''
}

function Set-MachineRunEntry([string] $Exe) {
    <#
    .SYNOPSIS
        Writes the "Start with Windows" entry for every user of the PC: '"<exe>" --background --all-users-startup'.
    .DESCRIPTION
        Only this one value of the Run key is ever written: the key holds every other program's entry for every user.
        Windows starts it, unelevated, for each user who signs in; the app ends at once for a user who has an entry of
        their own or turned it off in its Settings.
    .PARAMETER Exe
        Full path of BetterClipboard.exe, in a folder every user may read.
    .NOTES
        Throws without administrator rights.
    #>
    $key = Open-MachineKey -SubKey $MachineRunSubKey -Create
    try {
        $key.SetValue($AppName, "`"$Exe`" --background $AllUsersStartupSwitch", [Microsoft.Win32.RegistryValueKind]::String)
    }
    finally {
        $key.Dispose()
    }
}

function Remove-MachineRunEntry {
    <#
    .SYNOPSIS
        Removes the "Start with Windows" entry for every user, and nothing else of the Run key. No entry is no error.
    .NOTES
        Throws without administrator rights.
    #>
    $key = Open-MachineKey -SubKey $MachineRunSubKey -Writable
    if (-not $key) { return }
    try {
        $key.DeleteValue($AppName, $false)
    }
    finally {
        $key.Dispose()
    }
}

function Get-AllUsersCopy {
    <#
    .SYNOPSIS
        Folder of the copy installed for every user (the PC's Installed-apps entry names it), or $null without one.
    .DESCRIPTION
        Only a folder that still holds BetterClipboard.exe counts: an entry left behind by a copy deleted by hand
        installs nothing anywhere.
    .OUTPUTS
        System.String, or $null.
    #>
    $location = (Get-MachineValue $MachineUninstallSubKey 'InstallLocation').Trim()
    if ($location -and (Test-Path -LiteralPath (Join-Path $location $ExeName))) {
        return $location
    }

    return $null
}

function Set-MachineUninstallEntry([hashtable] $Strings, [hashtable] $Numbers) {
    <#
    .SYNOPSIS
        Writes the PC's Installed-apps entry for the copy for every user (Settings > Apps lists it for every user).
    .PARAMETER Strings
        Text values by name (DisplayName, InstallLocation, UninstallString, ...).
    .PARAMETER Numbers
        DWORD values by name (NoModify, EstimatedSize, ...).
    .NOTES
        Throws without administrator rights.
    #>
    $key = Open-MachineKey -SubKey $MachineUninstallSubKey -Create
    try {
        foreach ($name in $Strings.Keys) { $key.SetValue($name, [string] $Strings[$name], [Microsoft.Win32.RegistryValueKind]::String) }
        foreach ($name in $Numbers.Keys) { $key.SetValue($name, [int] $Numbers[$name], [Microsoft.Win32.RegistryValueKind]::DWord) }
    }
    finally {
        $key.Dispose()
    }
}

function Remove-MachineUninstallEntry {
    <#
    .SYNOPSIS
        Deletes the PC's Installed-apps entry for BetterClipboard. No entry is no error.
    .NOTES
        Throws without administrator rights.
    #>
    $parent = Open-MachineKey -SubKey (Split-Path -Parent $MachineUninstallSubKey) -Writable
    if (-not $parent) { return }
    try {
        $parent.DeleteSubKeyTree((Split-Path -Leaf $MachineUninstallSubKey), $false)
    }
    finally {
        $parent.Dispose()
    }
}

function Get-DesktopUserSid {
    <#
    .SYNOPSIS
        SID of the user whose desktop (Explorer) runs in this process's Windows session, or $null without one.
    .DESCRIPTION
        Tells apart who runs the installer: the signed-in user (often elevated through the UAC consent prompt: the SID
        is theirs); an administrator whose credentials were typed in for a standard user (Explorer belongs to someone
        else, and %LOCALAPPDATA% and HKCU here are the administrator's); SYSTEM or a remote shell (no Explorer in the
        session). The Chocolatey package tells them apart the same way (Get-BetterClipboardDesktopSid).
    .OUTPUTS
        System.String (a SID such as S-1-5-21-...), or $null.
    .NOTES
        Never throws: an owner that cannot be read means "no desktop to act on".
    #>
    try {
        $session = (Get-Process -Id $PID).SessionId
        $shell = Get-CimInstance -ClassName Win32_Process -Filter "Name = 'explorer.exe' AND SessionId = $session" -ErrorAction Stop |
            Select-Object -First 1
        if (-not $shell) { return $null }
        return [string] (Invoke-CimMethod -InputObject $shell -MethodName GetOwnerSid -ErrorAction Stop).Sid
    }
    catch {
        return $null
    }
}

function Resolve-InstallScope {
    <#
    .SYNOPSIS
        Decides whether this run installs (or removes) the copy for every user of the PC or the copy of the account that
        runs it, and whether that account is the signed-in user of this desktop: sets $script:ForAllUsers,
        $script:ForDesktopUser and $script:ScopeReason.
    .DESCRIPTION
        For every user: with -AllUsers; as SYSTEM, which no one signs in as, so a copy in its profile would serve nobody;
        with administrator rights on another user's desktop (their credentials typed in for a standard user), where a
        copy in the administrator's profile would not serve the person at the PC either; and, for an install, when an
        administrator's run finds a copy for every user and was not given another folder - re-running the install
        command updates that copy instead of adding a second one. Otherwise for the account that runs it, as always:
        also from a remote shell, where nothing tells whether that account is the one who uses the PC. -Update never
        picks a scope by itself: the app's updater updates one known copy of one user.
    #>
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $desktop = Get-DesktopUserSid
    $script:ForDesktopUser = [bool] ($desktop -and $desktop -eq $identity.User.Value)
    $foreignDesktop = [bool] ($desktop -and -not $script:ForDesktopUser)
    $existing = if ($Uninstall -or $Update) { $null } else { Get-AllUsersCopy }

    if ($AllUsers) {
        $script:ForAllUsers = $true
        $script:ScopeReason = '-AllUsers'
    }
    elseif ($Update) {
        $script:ForAllUsers = $false
    }
    elseif ($identity.IsSystem) {
        $script:ForAllUsers = $true
        $script:ScopeReason = 'the installer runs as SYSTEM, which no one signs in as'
    }
    elseif ($foreignDesktop -and (Test-Elevated)) {
        $script:ForAllUsers = $true
        $script:ScopeReason = "the installer runs as $($identity.Name) on another user's desktop"
    }
    elseif ($existing -and (Test-Elevated) -and (-not $script:InstallDirGiven -or (Test-SamePath $InstallDir $existing))) {
        $script:ForAllUsers = $true
        $script:ScopeReason = "BetterClipboard is installed for every user of this PC in $existing, and that copy is updated"
    }
    else {
        $script:ForAllUsers = $false
    }
}

function Initialize-ShortcutFile {
    <#
    .SYNOPSIS
        Loads the code that writes and reads shortcuts (.lnk) through Windows' own Unicode interface (IShellLinkW), once per
        run.
    .DESCRIPTION
        Windows' scripting object for shortcuts (WScript.Shell) knows only the letters of one language. A folder with others in
        its name - every folder of a user called David in Hebrew letters - it refuses, and one it can come close to becomes
        another folder: Lukasz for a name that begins with the Polish L with a stroke. Found 2026-12-22: such an install ended
        at the Start menu shortcut, and an update with administrator rights left BetterClipboard closed.

        The program is named by its place in the shell's own terms (an item list), not by its path: a path with the name of a
        variable between two percent signs would be read as that variable's value.
    #>
    if ('BetterClipboardInstaller.ShortcutFile' -as [type]) {
        return
    }

    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace BetterClipboardInstaller
{
    /// <summary>Writes and reads shortcut files, whatever the letters in their names and targets.</summary>
    public static class ShortcutFile
    {
        // The order of the methods is the interface's own; the ones not used here keep the others in their places.
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLink
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, IntPtr findData, uint flags);
            void GetIDList(out IntPtr items);
            void SetIDList(IntPtr items);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int length);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int length);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int length);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int command);
            void SetShowCmd(int command);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHParseDisplayName(string name, IntPtr context, out IntPtr items, uint asked, IntPtr answered);

        private static IShellLink New()
        {
            return (IShellLink)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
        }

        /// <summary>Writes a shortcut in place of one that is there. The program must exist. Throws when it cannot be written.</summary>
        public static void Save(string path, string program, string arguments, string folder, string icon, string description)
        {
            IShellLink link = New();
            if (System.IO.File.Exists(path))
            {
                // What a user set on the one that is there (a key, the window's size) stays, as with the scripting object.
                try { ((IPersistFile)link).Load(path, 2); } catch (Exception) { link = New(); }
            }

            IntPtr items;
            SHParseDisplayName(program, IntPtr.Zero, out items, 0, IntPtr.Zero);
            try
            {
                link.SetIDList(items);
            }
            finally
            {
                Marshal.FreeCoTaskMem(items);
            }

            link.SetArguments(arguments);
            link.SetDescription(description);
            link.SetWorkingDirectory(folder);
            link.SetIconLocation(icon, 0);
            ((IPersistFile)link).Save(path, true);
        }

        /// <summary>The program a shortcut opens, or an empty text when it opens something else. Throws when it cannot be read.</summary>
        public static string GetTarget(string path)
        {
            IShellLink link = New();
            ((IPersistFile)link).Load(path, 0);
            StringBuilder target = new StringBuilder(32768);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            return target.ToString();
        }
    }
}
'@
}

function Save-Shortcut([string] $Path, [string] $Target, [string] $Arguments = '', [string] $Description = '') {
    <#
    .SYNOPSIS
        Writes a shortcut (.lnk) to a program, in place of one that is there, whatever the folders of both are called
        (Initialize-ShortcutFile says why that needs a word).
    .PARAMETER Path
        The shortcut file.
    .PARAMETER Target
        The program, which exists; its folder is the shortcut's working folder, its icon the shortcut's.
    .PARAMETER Arguments
        The program's arguments.
    .PARAMETER Description
        The text of the shortcut's tooltip.
    .NOTES
        Throws when the file cannot be written.
    #>
    $folder = Split-Path -Parent $Target
    # Plain English letters, digits and signs without a percent sign, as in most folders: the scripting object, which needs no
    # code of the installer's own and is there also where a policy forbids that.
    if ("$Path|$Target" -match '^[\x20-\x24\x26-\x7e]+$') {
        $link = (New-Object -ComObject WScript.Shell).CreateShortcut($Path)
        $link.TargetPath = $Target
        $link.Arguments = $Arguments
        $link.WorkingDirectory = $folder
        $link.IconLocation = "$Target,0"
        $link.Description = $Description
        $link.Save()
        return
    }

    Initialize-ShortcutFile
    # Windows would put a variable's value into these two; without them the program starts in its own folder, with its own icon.
    $plain = $Target -notlike '*%*'
    [BetterClipboardInstaller.ShortcutFile]::Save($Path, $Target, $Arguments, $(if ($plain) { $folder } else { '' }), $(if ($plain) { $Target } else { '' }), $Description)
}

function Get-ShortcutTarget([string] $Path) {
    <#
    .SYNOPSIS
        Target of a shortcut (.lnk), or '' when there is none or it cannot be read.
    .DESCRIPTION
        The Start menu shortcut for every user has the name the Chocolatey package uses for its own (it installs
        elevated into the same folder), so its target is checked before it is replaced or removed.
    .PARAMETER Path
        The shortcut file.
    .OUTPUTS
        System.String.
    #>
    # Test-Path refuses an empty path outright (an account without a Start menu folder has no shortcut path).
    if (-not $Path -or -not (Test-Path -LiteralPath $Path)) { return '' }
    try {
        Initialize-ShortcutFile
        return [BetterClipboardInstaller.ShortcutFile]::GetTarget($Path)
    }
    catch {
        # Where a policy keeps the installer's own code from loading, Windows' scripting object still reads most names.
        try { return [string] (New-Object -ComObject WScript.Shell).CreateShortcut($Path).TargetPath } catch { return '' }
    }
}

function Test-OtherCopy([string] $Target, [string] $Folder) {
    <#
    .SYNOPSIS
        Whether $Target names an existing BetterClipboard.exe outside $Folder: an entry or shortcut of another copy, which
        this installer neither takes over nor removes.
    .PARAMETER Target
        The program an entry or shortcut starts ('' allowed).
    .PARAMETER Folder
        This copy's install folder.
    .OUTPUTS
        System.Boolean.
    #>
    if (-not $Target -or -not (Test-Path -LiteralPath $Target -PathType Leaf)) { return $false }
    return -not (Test-SamePath (Split-Path -Parent $Target) $Folder)
}

function Set-AllUsersFolderSecurity([string] $Path) {
    <#
    .SYNOPSIS
        Gives a folder of the copy for every user the rights Program Files gives its folders, whatever its parent grants.
    .DESCRIPTION
        Every user's sign-in starts BetterClipboard.exe from this folder. A folder ordinary users could write to (one
        under C:\, whose subfolders give every signed-in user "Modify") would let any of them replace the program that
        then runs as every other user: so the folder's inherited rights are replaced by Administrators and SYSTEM (full
        control) and Users and app packages (read and run), inherited by everything extracted into it.
    .PARAMETER Path
        The folder (the staging folder, before the files are extracted into it).
    .NOTES
        Throws when the rights cannot be set; the install then stops before anything is replaced.
    #>
    $security = New-Object System.Security.AccessControl.DirectorySecurity
    # Protected, without the parent's entries: none of them may reach the program everyone runs.
    $security.SetAccessRuleProtection($true, $false)
    $inherit = [System.Security.AccessControl.InheritanceFlags] 'ContainerInherit, ObjectInherit'
    $propagation = [System.Security.AccessControl.PropagationFlags]::None
    # SIDs rather than names, which Windows translates: Administrators, SYSTEM, Users, ALL APPLICATION PACKAGES.
    foreach ($grant in @(@('S-1-5-32-544', 'FullControl'), @('S-1-5-18', 'FullControl'), @('S-1-5-32-545', 'ReadAndExecute'), @('S-1-15-2-1', 'ReadAndExecute'))) {
        $sid = New-Object System.Security.Principal.SecurityIdentifier $grant[0]
        $rule = New-Object System.Security.AccessControl.FileSystemAccessRule($sid, [System.Security.AccessControl.FileSystemRights] $grant[1], $inherit, $propagation, [System.Security.AccessControl.AccessControlType]::Allow)
        $security.AddAccessRule($rule)
    }

    Set-Acl -LiteralPath $Path -AclObject $security
}

function Stop-AllUsersCopyElsewhere([string] $Folder) {
    <#
    .SYNOPSIS
        Stops the BetterClipboard and bclip processes that run from $Folder in other users' sessions, and says how many.
    .DESCRIPTION
        A copy for every user may run in every signed-in user's session, and each one keeps the folder from being
        replaced. The graceful --exit reaches only the instance of this session (Stop-RunningApp), so the others are
        stopped; what they had queued but not saved is lost, which the message says. WMI gives the program's path of
        every process to an administrator, where Get-Process would not for another account's process.
    .PARAMETER Folder
        The install folder.
    .OUTPUTS
        System.Int32 - the number of processes stopped.
    #>
    $session = (Get-Process -Id $PID).SessionId
    $prefix = $Folder.TrimEnd('\', '/') + '\'
    $others = @(Get-CimInstance -ClassName Win32_Process -Filter "Name = '$ExeName' OR Name = 'bclip.exe'" -ErrorAction SilentlyContinue |
            Where-Object { $_.SessionId -ne $session -and $_.ExecutablePath -and ([string] $_.ExecutablePath).StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) })
    foreach ($process in $others) {
        try {
            Stop-Process -Id $process.ProcessId -Force -ErrorAction Stop
        }
        catch {
            # Not fatal here: if it keeps the folder, the swap fails and puts the previous version back (Undo-FailedSwap).
            Write-Warning "BetterClipboard (process $($process.ProcessId), session $($process.SessionId)) could not be stopped: $($_.Exception.Message)"
        }
    }

    # Stop-Process returns before a process is gone, and its files stay locked until it is.
    $deadline = (Get-Date).AddSeconds(5)
    while ((Get-Date) -lt $deadline -and @($others | Where-Object { Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue }).Count -gt 0) {
        Start-Sleep -Milliseconds 250
    }

    return $others.Count
}

function Get-RunningCopies {
    <#
    .SYNOPSIS
        Every BetterClipboard that runs now, in every Windows session: its process, session, owner and program. Taken
        before an install or update closes any, so that the copies it closes for other users can be started again for
        them afterwards (Restart-ClosedCopies).
    .DESCRIPTION
        Read through WMI, which gives an administrator and SYSTEM the program's path and the owner of every process,
        where Get-Process would not for another account's process. Left out: a process object that only stays behind
        after a crash (it has no threads, as Test-ProcessRuns tells), which runs nothing that could come back, and the
        process named by -KeepProcessId, which no run closes.
        Without administrator rights WMI hides other accounts' paths and owners; such a copy is listed without them, and
        nothing is ever started for it (a run without those rights could not have closed it either).
    .OUTPUTS
        PSCustomObject (Id, Session, Started, Path, Sid) per process, possibly none. PowerShell unrolls a returned
        array, so callers wrap the call in @().
    .NOTES
        Never throws: when WMI cannot be asked, the answer is no copies, and nothing is started again but what the
        install starts anyway.
    #>
    try {
        $processes = @(Get-CimInstance -ClassName Win32_Process -Filter "Name = '$ExeName'" -ErrorAction Stop)
    }
    catch {
        return @()
    }

    $copies = foreach ($process in $processes) {
        if ($process.ProcessId -eq $KeepProcessId -or $process.ThreadCount -eq 0) {
            continue
        }

        $sid = $null
        try {
            $owner = Invoke-CimMethod -InputObject $process -MethodName GetOwnerSid -ErrorAction Stop
            # 0: read; 2: access denied (another account's process, without administrator rights); the process may also
            # have ended between the query and this call.
            if ($owner.ReturnValue -eq 0 -and $owner.Sid) { $sid = [string] $owner.Sid }
        }
        catch {
            $sid = $null
        }

        [pscustomobject]@{
            Id      = [int] $process.ProcessId
            Session = [int] $process.SessionId
            Started = $process.CreationDate
            Path    = [string] $process.ExecutablePath
            Sid     = $sid
        }
    }

    return @($copies)
}

function Restart-ClosedCopies([object[]] $Before, [string] $Exe) {
    <#
    .SYNOPSIS
        Starts BetterClipboard again for every other user whose copy this run closed - in their own Windows session, or
        in this one under their own account - and says for how many users it did.
    .DESCRIPTION
        An install or update for every user closes the copies that run from its folder in every user's session
        (Stop-AllUsersCopyElsewhere), and an install closes every copy of its own session (Stop-RunningApp), which under
        an administrator's credentials typed in for a standard user includes that user's own copy. The install itself
        starts only the copy of the account that runs it, and only when that account is the signed-in user's
        (Start-AppUnelevated, Start-AppAfterUpdate). Every other copy it closed stayed closed until its user signed in
        again: run as SYSTEM, as Intune and RMM agents run installers, an update left every user without their clipboard
        history (found 2026-12-07 after the owner's report that BetterClipboard did not come back after updates). Now
        each one comes back for its user, in their session, in the notification area as it ran (Start-AppAsUser).

        A copy counts as closed when its process (the same id and start time) no longer runs. The copies of this account
        in this session are left to the install, which starts this account's own. One start per user: Windows' task
        scheduler runs it in a session of that user's it picks itself, so a user signed in twice with a copy in each gets
        one back; a user who runs a BetterClipboard again already (started meanwhile, or by their sign-in entry) gets
        none. A copy of this install folder comes back as the new version; one that ran from another folder (an
        administrator's install closed a user's own copy in their profile) from its own program, while that still exists.
        A copy of the Microsoft Store edition is not started (only its package may start it with arguments); its startup
        task does at the user's next sign-in, and the note says so.
        An isolated instance (BETTERCLIPBOARD_DATA_DIR) comes back as the user's regular instance: another process's
        environment cannot be read from here.
    .PARAMETER Before
        Get-RunningCopies' answer from before this run closed anything ($script:CopiesBeforeClosing).
    .PARAMETER Exe
        The installed BetterClipboard.exe.
    .OUTPUTS
        System.Int32 - the number of users BetterClipboard was started again for.
    .NOTES
        Never throws: a copy that does not come back is reported with a warning, and its user starts it at their next
        sign-in or from the Start menu, as before.
    #>
    $copies = @($Before | Where-Object { $_ -and $_.Sid -and $_.Path })
    if ($copies.Count -eq 0) {
        return 0
    }

    try {
        $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        $session = (Get-Process -Id $PID).SessionId
    }
    catch {
        return 0
    }

    $now = @(Get-RunningCopies)
    $closed = @($copies | Where-Object {
            $copy = $_
            -not ($copy.Session -eq $session -and $copy.Sid -eq $me) -and
                @($now | Where-Object { $_.Id -eq $copy.Id -and $_.Started -eq $copy.Started }).Count -eq 0
        })

    $folder = Split-Path -Parent $Exe
    $started = 0
    foreach ($group in @($closed | Group-Object -Property Sid)) {
        $theirs = @($group.Group)
        $sid = [string] $theirs[0].Sid
        $sessions = (@($theirs | ForEach-Object { $_.Session } | Sort-Object -Unique) -join ', ')
        $account = $sid
        try {
            $account = (New-Object Security.Principal.SecurityIdentifier $sid).Translate([Security.Principal.NTAccount]).Value
        }
        catch {
            # An account Windows cannot name (a deleted domain account) is named by its SID.
            $account = $sid
        }

        if (@($now | Where-Object { $_.Sid -eq $sid }).Count -gt 0) {
            Write-Note "BetterClipboard runs again for $account already."
            continue
        }

        # The Microsoft Store edition runs from its package: started by its path it would run without the package's
        # identity, on another history, and Windows hands a package's program arguments only through the package. Its
        # startup task starts it again at the user's next sign-in.
        $unpackaged = @($theirs | Where-Object { $_.Path -notlike '*\WindowsApps\*' })
        if ($unpackaged.Count -eq 0) {
            Write-Note "BetterClipboard (Microsoft Store edition) was closed for $account; it starts again at their next sign-in, or from the Start menu."
            continue
        }

        $program = $Exe
        if (@($unpackaged | Where-Object { Test-SamePath (Split-Path -Parent $_.Path) $folder }).Count -eq 0) {
            $elsewhere = @($unpackaged | Where-Object { Test-Path -LiteralPath $_.Path -PathType Leaf })
            if ($elsewhere.Count -gt 0) { $program = $elsewhere[0].Path }
        }

        Write-Step "Starting BetterClipboard again for $account, whose copy this run closed (session $sessions)"
        $problem = Start-AppAsUser -Exe $program -Sid $sid
        if ($problem) {
            Write-Warning "BetterClipboard was not started again for $account ($problem). It starts at their next sign-in, or from the Start menu."
        }
        else {
            $started++
        }
    }

    return $started
}

# Machine PATH helpers: the same rules as the user PATH helpers below (raw REG_EXPAND_SZ, entries compared by what they
# name), for the PATH every user gets - what -AddToPath changes for a copy for every user.

function Get-MachinePathEntries {
    <#
    .SYNOPSIS
        The folders on the PATH of every user, as written (variables not expanded).
    .DESCRIPTION
        Read raw: reading it expanded and writing it back would freeze every %SystemRoot%-style entry for good.
    .OUTPUTS
        System.String[] - PowerShell unrolls a returned array, so callers wrap the call in @().
    .NOTES
        Throws when the key cannot be read (it always can by any user); a missing key gives no entries.
    #>
    $key = Open-MachineKey -SubKey $MachineEnvironmentSubKey
    if (-not $key) { return @() }
    try {
        $raw = [string] $key.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
    }
    finally {
        $key.Dispose()
    }

    return @($raw -split ';' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}

function Set-MachinePathEntries([string[]] $Entries) {
    <#
    .SYNOPSIS
        Writes the PATH of every user (REG_EXPAND_SZ, like Windows' own) and tells running programs it changed.
    .PARAMETER Entries
        The folders, in order.
    .NOTES
        Throws without administrator rights.
    #>
    $key = Open-MachineKey -SubKey $MachineEnvironmentSubKey -Create
    try {
        $key.SetValue('Path', ($Entries -join ';'), [Microsoft.Win32.RegistryValueKind]::ExpandString)
    }
    finally {
        $key.Dispose()
    }

    Send-EnvironmentChange
}

function Send-EnvironmentChange {
    <#
    .SYNOPSIS
        Broadcasts WM_SETTINGCHANGE "Environment", so Explorer - and the terminals it starts - pick up a changed PATH now
        rather than at the next sign-in. A hung window cannot stall the installer (SMTO_ABORTIFHUNG, 2 s).
    #>
    if (-not ('BetterClipboardInstaller.NativeMethods' -as [type])) {
        Add-Type -Namespace BetterClipboardInstaller -Name NativeMethods -MemberDefinition '[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);'
    }

    $ignored = [UIntPtr]::Zero
    [void] [BetterClipboardInstaller.NativeMethods]::SendMessageTimeout([IntPtr] 0xFFFF, 0x1A, [UIntPtr]::Zero, 'Environment', 2, 2000, [ref] $ignored)
}

function Test-InMachinePath([string] $Directory) {
    <#
    .SYNOPSIS
        Whether the PATH of every user lists $Directory, in any spelling (variables, letter case, a trailing slash).
    .PARAMETER Directory
        The folder.
    .OUTPUTS
        System.Boolean.
    #>
    return @(@(Get-MachinePathEntries) | Where-Object { Test-SamePath $_ $Directory }).Count -gt 0
}

function Add-ToMachinePath([string] $Directory) {
    <#
    .SYNOPSIS
        Appends $Directory to the PATH of every user, unless it is listed already: what -AddToPath does for a copy for
        every user, so each user's terminals find bclip.
    .PARAMETER Directory
        The install folder.
    .OUTPUTS
        System.Boolean - whether it was added.
    .NOTES
        Throws without administrator rights.
    #>
    $entries = @(Get-MachinePathEntries)
    if (@($entries | Where-Object { Test-SamePath $_ $Directory }).Count -gt 0) {
        return $false
    }

    Set-MachinePathEntries ($entries + $Directory.TrimEnd('\', '/'))
    return $true
}

function Remove-FromMachinePath([string] $Directory) {
    <#
    .SYNOPSIS
        Takes every spelling of $Directory off the PATH of every user, leaving the other entries in their order.
    .DESCRIPTION
        Done by the uninstall of a copy for every user whoever added the folder: a PATH entry for a deleted folder would
        leave every shell of every user probing a missing directory.
    .PARAMETER Directory
        The install folder.
    .OUTPUTS
        System.Boolean - whether anything was removed.
    .NOTES
        Throws without administrator rights.
    #>
    $entries = @(Get-MachinePathEntries)
    $kept = @($entries | Where-Object { -not (Test-SamePath $_ $Directory) })
    if ($kept.Count -eq $entries.Count) {
        return $false
    }

    Set-MachinePathEntries $kept
    return $true
}

function Get-UninstallShell {
    <#
    .SYNOPSIS
        The PowerShell an Installed-apps entry uninstalls BetterClipboard with, as it stands in the entry's command.
    .DESCRIPTION
        Windows PowerShell, as always: it is part of Windows, so it is still there when somebody uses the entry a year from
        now. A PC without it (removed or locked away, with PowerShell 7 alone, whose program is pwsh.exe) gets the PowerShell
        that runs this installer, by its full path; the entry could not start anything there until 0.2.16.
    .OUTPUTS
        System.String: powershell.exe, or a full path in quotes.
    #>
    if (Test-Path -LiteralPath (Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe') -PathType Leaf) {
        return 'powershell.exe'
    }

    # Another program can host PowerShell and run this script (a management agent): its path would not take the arguments.
    $running = [string] (Get-Process -Id $PID).Path
    if ((Split-Path -Leaf $running) -like 'pwsh*.exe') { return "`"$running`"" }
    return 'pwsh.exe'
}

function Invoke-ElevatedUninstall {
    <#
    .SYNOPSIS
        Runs this very script again as administrator to remove the copy for every user, or a copy of one user in a folder
        only administrators may change, and waits for it.
    .DESCRIPTION
        Settings > Apps starts the uninstall command of an entry with the user's normal rights, and removing a Program
        Files folder (the copy for every user, or a copy with UI access), HKEY_LOCAL_MACHINE entries and a trusted root
        certificate needs an administrator: Windows asks for consent (or for an administrator's credentials) once. The same
        PowerShell (5.1 or 7) runs the elevated copy, with the same options. A copy of one user with UI access belongs to an
        administrator's account (only one may install it), so the consent prompt runs it as that same account, with the same
        records.
    .NOTES
        Throws when the script is no file (irm | iex), when the user declines the prompt, or when the elevated run fails.
    #>
    $what = if ($script:ForAllUsers) { 'BetterClipboard for every user' } else { "BetterClipboard from $InstallDir" }
    if (-not $PSCommandPath) {
        throw "Removing $what needs an administrator: run PowerShell as administrator and try again."
    }

    $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-Uninstall')
    if ($script:ForAllUsers) { $arguments += '-AllUsers' }
    $arguments += @('-InstallDir', "`"$InstallDir`"")
    if ($RemoveData) { $arguments += '-RemoveData' }
    if ($KeepWinVReleased) { $arguments += '-KeepWinVReleased' }
    if ($KeepProcessId) { $arguments += @('-KeepProcessId', "$KeepProcessId") }
    Write-Step "Asking for administrator rights to remove $what"
    try {
        $process = Start-Process -FilePath (Get-Process -Id $PID).Path -ArgumentList $arguments -Verb RunAs -PassThru
    }
    catch {
        throw "BetterClipboard was not removed: Windows did not give the uninstall administrator rights ($($_.Exception.Message))."
    }

    # Windows PowerShell reports no exit code for a process whose handle was never taken while it ran.
    $null = $process.Handle
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) {
        throw "The uninstall as administrator ended with exit code $($process.ExitCode); its window said why."
    }
}

function Start-AppUnelevated([string] $Exe) {
    <#
    .SYNOPSIS
        Starts BetterClipboard after an install with the user's normal (unelevated) rights, also from an elevated
        installer. A plain start: on a fresh install it opens Settings.
    .DESCRIPTION
        From an elevated prompt the app is started through Explorer, which gives it the rights and the environment of
        a program started at sign-in instead of the prompt's. An update does not use this (Start-AppAsBefore): there
        the app must come back exactly as it ran.
    .PARAMETER Exe
        The installed BetterClipboard.exe.
    #>
    if (Test-Elevated) {
        # An app started from an elevated prompt runs elevated; asking the shell to start it gives it the
        # normal (unelevated) token it gets at sign-in.
        Start-Process -FilePath explorer.exe -ArgumentList "`"$Exe`""
    }
    else {
        # Its own folder as the working folder, like the Start menu shortcut: the installer's is the temp folder.
        Start-Process -FilePath $Exe -WorkingDirectory (Split-Path -Parent $Exe)
    }
}

function Start-AppAsBefore([string] $Exe) {
    <#
    .SYNOPSIS
        Starts BetterClipboard in the notification area with the rights and the environment of the app that asked for
        the update: after an -Update, the app comes back the way it was running.
    .DESCRIPTION
        The app's updater starts this script, so the script has the app's rights and environment, and what it starts
        directly gets them too. That is on purpose, and why Explorer is not asked to start it (Start-AppUnelevated):
        Explorer gives a process its own environment, so an instance that runs with its own data folder
        (BETTERCLIPBOARD_DATA_DIR) would come back as the regular instance, on the regular history. Found in the first
        test of the update flow: the instance that had asked for the update never came back; another one did.

        One variable is not handed on: PSModulePath. PowerShell puts its own module folders into its process's
        environment, and an app that inherited them would pass them to every shell it starts (the Run tab), where
        another PowerShell version cannot load its modules from them. Without the variable each shell works out its
        own. It is removed from this process only while the app is started, through .NET rather than a cmdlet: a
        cmdlet from a module that is not loaded yet could not be found without the very variable that was removed.
    .PARAMETER Exe
        The installed BetterClipboard.exe.
    #>
    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $Exe
    $startInfo.Arguments = '--background'
    $startInfo.WorkingDirectory = Split-Path -Parent $Exe
    # Through the shell: the app then inherits no handles of this process (its console, its transcript).
    $startInfo.UseShellExecute = $true
    $modulePath = [Environment]::GetEnvironmentVariable('PSModulePath')
    try {
        [Environment]::SetEnvironmentVariable('PSModulePath', $null)
        $started = [System.Diagnostics.Process]::Start($startInfo)
        if ($started) { $started.Dispose() }
    }
    finally {
        [Environment]::SetEnvironmentVariable('PSModulePath', $modulePath)
    }
}

function Set-UpdateCheck([string] $Exe, [bool] $Enabled) {
    <#
    .SYNOPSIS
        Runs "BetterClipboard.exe --set-update-check on|off", which saves the choice in the app's own settings.
    .DESCRIPTION
        The app's settings store writes the file (it refuses while that BetterClipboard runs, so call this while the
        app is closed). It is a GUI program, so the call operator would neither wait for it nor see its output:
        Start-Process redirects its standard output to a temp file instead, as Invoke-HotkeyCommand does.
    .PARAMETER Exe
        The installed BetterClipboard.exe (0.2.6 or newer: older versions start normally on the unknown argument).
    .PARAMETER Enabled
        $true for "on", $false for "off".
    #>
    $value = if ($Enabled) { 'on' } else { 'off' }
    $outFile = [IO.Path]::GetTempFileName()
    try {
        $process = Start-Process -FilePath $Exe -ArgumentList @('--set-update-check', $value) -WorkingDirectory (Split-Path -Parent $Exe) -NoNewWindow -PassThru -RedirectStandardOutput $outFile
        # Windows PowerShell reports no exit code for a process whose handle was never taken while it ran.
        $null = $process.Handle
        if (-not $process.WaitForExit(60000)) {
            $process.Kill()
            throw "$ExeName did not answer within 60 s."
        }

        $lines = @([IO.File]::ReadAllLines($outFile) | Where-Object { $_ })
        $code = $process.ExitCode
    }
    finally {
        Remove-Item -LiteralPath $outFile -Force -ErrorAction SilentlyContinue
    }

    # An exit code of 0 with nothing printed means the program never ran the command.
    if ($code -ne 0 -or @($lines | Where-Object { $_ -eq "update-check: $value" }).Count -eq 0) {
        $reasons = @($lines | ForEach-Object { $_ -replace '^error:\s*', '' })
        if ($reasons.Count -eq 0) { $reasons = @("exit code $code") }
        throw ($reasons -join ' ')
    }
}

function Set-ErrorReports([string] $Exe, [string] $Answer) {
    <#
    .SYNOPSIS
        Runs "BetterClipboard.exe --set-error-reports off|ask|automatic", which saves the answer to the error-report
        question in the app's own settings, so the question never shows (CLAUDE.md section 2.86).
    .DESCRIPTION
        Like Set-UpdateCheck: the app's settings store writes the file (it refuses while that BetterClipboard runs, so
        call this while the app is closed), and Start-Process redirects the GUI program's standard output to a temp file.
    .PARAMETER Exe
        The installed BetterClipboard.exe (0.2.16 or newer: older versions start normally on the unknown argument).
    .PARAMETER Answer
        'off', 'ask' or 'automatic'.
    #>
    $outFile = [IO.Path]::GetTempFileName()
    try {
        $process = Start-Process -FilePath $Exe -ArgumentList @('--set-error-reports', $Answer) -WorkingDirectory (Split-Path -Parent $Exe) -NoNewWindow -PassThru -RedirectStandardOutput $outFile
        # Windows PowerShell reports no exit code for a process whose handle was never taken while it ran.
        $null = $process.Handle
        if (-not $process.WaitForExit(60000)) {
            $process.Kill()
            throw "$ExeName did not answer within 60 s."
        }

        $lines = @([IO.File]::ReadAllLines($outFile) | Where-Object { $_ })
        $code = $process.ExitCode
    }
    finally {
        Remove-Item -LiteralPath $outFile -Force -ErrorAction SilentlyContinue
    }

    # An exit code of 0 with nothing printed means the program never ran the command.
    if ($code -ne 0 -or @($lines | Where-Object { $_ -eq "error-reports: $Answer" }).Count -eq 0) {
        $reasons = @($lines | ForEach-Object { $_ -replace '^error:\s*', '' })
        if ($reasons.Count -eq 0) { $reasons = @("exit code $code") }
        throw ($reasons -join ' ')
    }
}

function Test-ElevatedOverUac {
    <#
    .SYNOPSIS
        Whether this run is elevated while UAC is on: the administrator's elevated token, which a program started from here
        would get too, instead of the user's normal one.
    .DESCRIPTION
        With UAC off (EnableLUA 0) an administrator's every program runs with the full token, the app included, so starting
        it directly changes nothing; with UAC on, only Explorer starts it with the user's normal rights (Start-AppThroughExplorer).
    .OUTPUTS
        System.Boolean.
    #>
    if (-not (Test-Elevated)) {
        return $false
    }

    $lua = Get-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -Name EnableLUA -ErrorAction SilentlyContinue
    return -not ($lua -and $lua.PSObject.Properties['EnableLUA'] -and [int] $lua.EnableLUA -eq 0)
}

function Test-FolderWritable([string] $Path) {
    <#
    .SYNOPSIS
        Whether this run may create files in $Path: a file with a name nothing else uses is created and deleted.
    .DESCRIPTION
        How the installer tells that a copy lives where only administrators may change it (Program Files, where a copy with
        UI access lives), the way the app's updater tells it (ScriptUpdateInstaller.NeedsAdministrator): its install, update
        and uninstall then need PowerShell as administrator. A folder that does not exist counts as writable: there is
        nothing to protect, and creating it says the rest.
    .PARAMETER Path
        The folder.
    .OUTPUTS
        System.Boolean. $false only when Windows denies the write.
    #>
    if (-not $Path -or -not (Test-Path -LiteralPath $Path -PathType Container)) {
        return $true
    }

    $probe = Join-Path $Path ".betterclipboard-write-probe-$([Guid]::NewGuid().ToString('N'))"
    try {
        $stream = [IO.File]::Open($probe, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        $stream.Dispose()
        Remove-Item -LiteralPath $probe -Force -ErrorAction SilentlyContinue
        return $true
    }
    catch [UnauthorizedAccessException] {
        return $false
    }
    catch {
        # Another failure (a full disk, a name in use) is not about rights: the install that follows says what is wrong.
        return $true
    }
}

function Test-UiAccessFolder([string] $Path) {
    <#
    .SYNOPSIS
        Whether Windows would grant UI access to a program in $Path: it must be in a secure folder (Program Files).
    .DESCRIPTION
        The security setting "Only elevate UIAccess applications that are installed in secure locations" is on by
        default, and refuses UI access to a program anywhere else, since anyone who may write its folder could put a DLL
        of their own next to it. Program Files (64-bit and 32-bit) is the secure place for an app; the Windows folder is the
        other, and no place for one.
    .PARAMETER Path
        The install folder.
    .OUTPUTS
        System.Boolean.
    #>
    if (-not $Path) {
        return $false
    }

    $full = [IO.Path]::GetFullPath($Path).TrimEnd('\') + '\'
    $roots = @((Get-ProgramFilesFolder), $env:ProgramFiles, ${env:ProgramFiles(x86)}) | Where-Object { $_ } | Select-Object -Unique
    foreach ($root in $roots) {
        if ($full.StartsWith($root.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }

    return $false
}

function Initialize-ManifestResource {
    <#
    .SYNOPSIS
        Compiles the small helper that reads and rewrites a program's own manifest (RT_MANIFEST #1) once per session.
    .DESCRIPTION
        The manifest says whether Windows starts the program with UI access (requestedExecutionLevel uiAccess). It is a
        resource inside BetterClipboard.exe, read with the module loaded as data only (no code of it runs) and rewritten with
        Windows' resource update calls, which keep every other resource and leave the file's code untouched (the .NET SDK
        writes the program's resources the same way when it builds it).
    #>
    if ('BetterClipboardInstaller.ManifestResource' -as [type]) {
        return
    }

    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace BetterClipboardInstaller
{
    /// <summary>Reads and writes a program's own application manifest (RT_MANIFEST, id 1).</summary>
    public static class ManifestResource
    {
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr FindResourceEx(IntPtr module, IntPtr type, IntPtr name, ushort language);
        [DllImport("kernel32.dll", SetLastError = true)] static extern uint SizeofResource(IntPtr module, IntPtr resource);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr LoadResource(IntPtr module, IntPtr resource);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr LockResource(IntPtr data);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool FreeLibrary(IntPtr module);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr BeginUpdateResource(string file, bool deleteExisting);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool UpdateResource(IntPtr update, IntPtr type, IntPtr name, ushort language, byte[] data, uint size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool EndUpdateResource(IntPtr update, bool discard);

        // RT_MANIFEST, and the id of a program's own manifest (CREATEPROCESS_MANIFEST_RESOURCE_ID).
        const int ManifestType = 24;
        const int ProgramManifestId = 1;

        // LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_AS_IMAGE_RESOURCE: the file is mapped for its resources; none of its code runs.
        const uint AsData = 0x00000002 | 0x00000020;

        /// <summary>The manifest's text and the language it is stored under (neutral, or US English).</summary>
        public static string Read(string path, out ushort language)
        {
            IntPtr module = LoadLibraryEx(path, IntPtr.Zero, AsData);
            if (module == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read " + path + ".");
            }

            try
            {
                foreach (ushort candidate in new ushort[] { 0, 1033 })
                {
                    IntPtr resource = FindResourceEx(module, (IntPtr)ManifestType, (IntPtr)ProgramManifestId, candidate);
                    if (resource == IntPtr.Zero)
                    {
                        continue;
                    }

                    uint size = SizeofResource(module, resource);
                    IntPtr data = LockResource(LoadResource(module, resource));
                    byte[] bytes = new byte[size];
                    Marshal.Copy(data, bytes, 0, (int)size);
                    language = candidate;
                    return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
                }

                throw new InvalidOperationException(path + " holds no application manifest.");
            }
            finally
            {
                FreeLibrary(module);
            }
        }

        /// <summary>Replaces the manifest (the file must not be running or loaded elsewhere).</summary>
        public static void Write(string path, ushort language, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            IntPtr update = BeginUpdateResource(path, false);
            if (update == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not open " + path + " to change its manifest.");
            }

            if (!UpdateResource(update, (IntPtr)ManifestType, (IntPtr)ProgramManifestId, language, bytes, (uint)bytes.Length))
            {
                int error = Marshal.GetLastWin32Error();
                EndUpdateResource(update, true);
                throw new Win32Exception(error, "Could not change the manifest of " + path + ".");
            }

            if (!EndUpdateResource(update, false))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not save the manifest of " + path + ".");
            }
        }
    }
}
'@
}

function Test-UiAccessProgram([string] $Exe) {
    <#
    .SYNOPSIS
        Whether $Exe's manifest asks Windows for UI access: a copy this installer gave UI access (-UIAccess).
    .DESCRIPTION
        The program itself is the record: an update or a re-run reads it before replacing the files and gives the new
        program UI access again (Grant-UiAccess). Never throws: a missing or unreadable program asks for nothing.
    .PARAMETER Exe
        A BetterClipboard.exe.
    .OUTPUTS
        System.Boolean.
    #>
    if (-not $Exe -or -not (Test-Path -LiteralPath $Exe -PathType Leaf)) {
        return $false
    }

    try {
        Initialize-ManifestResource
        $language = [uint16] 0
        $text = [BetterClipboardInstaller.ManifestResource]::Read($Exe, [ref] $language)
        return $text -match 'uiAccess\s*=\s*"true"'
    }
    catch {
        return $false
    }
}

function Set-UiAccessRequest([string] $Exe, [bool] $Enabled) {
    <#
    .SYNOPSIS
        Rewrites $Exe's manifest so that it asks Windows for UI access, or no longer does, and checks that it took.
    .DESCRIPTION
        Releases from 0.2.12 on declare requestedExecutionLevel asInvoker with uiAccess="false", so only that value changes;
        an older manifest without the element gets one. Changing the file removes any signature it had, so the caller
        signs it afterwards (Grant-UiAccess). A program that asks for UI access without a signature this PC trusts does not
        start at all, which is why Grant-UiAccess works on a copy and moves it into place only once it is signed.
    .PARAMETER Exe
        The program to change (not running).
    .PARAMETER Enabled
        $true to ask for UI access, $false to ask for none.
    #>
    Initialize-ManifestResource
    $language = [uint16] 0
    $text = [BetterClipboardInstaller.ManifestResource]::Read($Exe, [ref] $language)
    $value = if ($Enabled) { 'true' } else { 'false' }
    if ($text -match '<requestedExecutionLevel\b[^>]*\buiAccess\s*=') {
        $text = [regex]::Replace($text, '(<requestedExecutionLevel\b[^>]*\buiAccess\s*=\s*")[^"]*(")', "`${1}$value`${2}")
    }
    elseif ($text -match '<requestedExecutionLevel\b') {
        $text = ([regex] '<requestedExecutionLevel\b').Replace($text, "<requestedExecutionLevel uiAccess=`"$value`"", 1)
    }
    else {
        $trust = "  <trustInfo xmlns=`"urn:schemas-microsoft-com:asm.v3`">`r`n    <security>`r`n      <requestedPrivileges>`r`n" +
            "        <requestedExecutionLevel level=`"asInvoker`" uiAccess=`"$value`"/>`r`n      </requestedPrivileges>`r`n    </security>`r`n  </trustInfo>`r`n"
        $text = $text.Replace('</assembly>', "$trust</assembly>")
    }

    [BetterClipboardInstaller.ManifestResource]::Write($Exe, $language, $text)
    if ((Test-UiAccessProgram $Exe) -ne $Enabled) {
        throw "The manifest of $Exe did not take the change."
    }
}

function New-UiAccessCertificate {
    <#
    .SYNOPSIS
        Makes a self-signed code-signing certificate for this PC's copy of BetterClipboard, with a private key that exists
        only in this process's memory.
    .DESCRIPTION
        Windows grants UI access only to a program whose signature chains to a certificate this PC trusts. The key is never
        written to a certificate store or a file: once the program is signed and the key is gone (the caller disposes it),
        the certificate can sign nothing else, so trusting it trusts this one program and nothing more. Code signing is its
        only use, and it cannot issue other certificates. Valid for 50 years: a signature without a timestamp is valid as long
        as its certificate is.
    .OUTPUTS
        PSCustomObject with Certificate (an X509Certificate2 with its private key) and Key (the RSA key, to dispose).
    #>
    $x509 = 'System.Security.Cryptography.X509Certificates'
    $key = New-Object System.Security.Cryptography.RSACng 3072
    $request = New-Object "$x509.CertificateRequest" ($UiAccessCertificateSubject, $key, [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $usages = New-Object System.Security.Cryptography.OidCollection
    [void] $usages.Add((New-Object System.Security.Cryptography.Oid '1.3.6.1.5.5.7.3.3'))
    $request.CertificateExtensions.Add((New-Object "$x509.X509EnhancedKeyUsageExtension" ($usages, $true)))
    $request.CertificateExtensions.Add((New-Object "$x509.X509BasicConstraintsExtension" ($false, $false, 0, $true)))
    $request.CertificateExtensions.Add((New-Object "$x509.X509KeyUsageExtension" ([System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature, $true)))
    $certificate = $request.CreateSelfSigned([DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddYears(50))
    return [pscustomobject]@{ Certificate = $certificate; Key = $key }
}

function Get-UiAccessSigner([string] $Exe) {
    <#
    .SYNOPSIS
        The thumbprint of the certificate this installer signed $Exe with for UI access, or '' when it carries no such
        signature.
    .DESCRIPTION
        Each signing makes a certificate of its own (New-UiAccessCertificate), so the thumbprint names exactly the one to
        take out of the trusted roots when that program is replaced or removed - never the certificate of another copy with
        UI access, which would then no longer start at all. Read from the signature the program carries (Grant-UiAccess puts
        the certificate in it), so it works also when the certificate has left the trusted roots already. Never throws.
    .PARAMETER Exe
        A BetterClipboard.exe.
    .OUTPUTS
        System.String.
    #>
    if (-not $Exe -or -not (Test-Path -LiteralPath $Exe -PathType Leaf)) {
        return ''
    }

    try {
        $signer = (Get-AuthenticodeSignature -LiteralPath $Exe).SignerCertificate
        if ($signer -and $signer.Subject -eq $UiAccessCertificateSubject) {
            return $signer.Thumbprint
        }
    }
    catch {
        # A signature that cannot be read names no certificate of ours.
        return ''
    }

    return ''
}

function Remove-UiAccessCertificate([string] $Thumbprint) {
    <#
    .SYNOPSIS
        Takes one certificate this installer made for UI access out of this PC's trusted root certificates.
    .DESCRIPTION
        Only a certificate with this installer's subject ($UiAccessCertificateSubject) is removed, so a thumbprint that names
        anything else changes nothing. Needs administrator rights (the trusted roots are the PC's).
    .PARAMETER Thumbprint
        The certificate's thumbprint (Get-UiAccessSigner); '' removes nothing.
    .OUTPUTS
        System.Boolean: whether a certificate was removed.
    #>
    if (-not $Thumbprint) {
        return $false
    }

    $store = New-Object System.Security.Cryptography.X509Certificates.X509Store ('Root', 'LocalMachine')
    $store.Open('ReadWrite')
    try {
        $removed = $false
        foreach ($certificate in @($store.Certificates | Where-Object { $_.Thumbprint -eq $Thumbprint -and $_.Subject -eq $UiAccessCertificateSubject })) {
            $store.Remove($certificate)
            $removed = $true
        }

        return $removed
    }
    finally {
        $store.Close()
    }
}

function Grant-UiAccess([string] $Exe, [string] $Previous = '') {
    <#
    .SYNOPSIS
        Gives this PC's copy of BetterClipboard Windows' UI access: its panel then opens above Start and Search, as
        Windows' own clipboard history does (CLAUDE.md section 2.63).
    .DESCRIPTION
        In order, on a copy of the program next to it, so a failure leaves the installed program as it was:
          1. its manifest asks for UI access (Set-UiAccessRequest);
          2. a certificate made for it alone (New-UiAccessCertificate) goes into this PC's trusted roots, public part only;
          3. the copy is signed with it, the certificate inside the signature, and the signature checked (a program that
             asks for UI access without a valid signature would not start at all);
          4. the key is thrown away, the copy replaces the program, and the certificate of the program this one replaced
             leaves the trusted roots.
        Windows then starts the program with UI access from Program Files (Test-UiAccessFolder), through the shell, the
        Start menu or the startup entry. Needs administrator rights (the trusted roots are the PC's).
    .PARAMETER Exe
        The installed BetterClipboard.exe (not running).
    .PARAMETER Previous
        The thumbprint of the certificate the program this one replaced was signed with (Get-UiAccessSigner, read before
        the swap), taken out of the trusted roots once the new program is in place; '' for none.
    #>
    $work = "$Exe.uiaccess"
    Copy-Item -LiteralPath $Exe -Destination $work -Force
    $made = $null
    $added = ''
    try {
        Set-UiAccessRequest $work $true
        $made = New-UiAccessCertificate
        $trusted = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 (, $made.Certificate.RawData)
        $trusted.FriendlyName = 'BetterClipboard UI access'
        $store = New-Object System.Security.Cryptography.X509Certificates.X509Store ('Root', 'LocalMachine')
        $store.Open('ReadWrite')
        try {
            $store.Add($trusted)
        }
        finally {
            $store.Close()
        }

        $added = $trusted.Thumbprint

        # -IncludeChain All: the certificate travels inside the signature, so Get-UiAccessSigner can name it later without
        # the trusted roots.
        $signature = Set-AuthenticodeSignature -LiteralPath $work -Certificate $made.Certificate -HashAlgorithm SHA256 -IncludeChain All
        if ($signature.Status -ne 'Valid') {
            throw "the signature is not valid ($($signature.StatusMessage))"
        }

        Move-Item -LiteralPath $work -Destination $Exe -Force

        # The program in place needs this certificate from now on; the one of the program it replaced has no use left.
        $kept = $added
        $added = ''
        if ($Previous -and $Previous -ne $kept) {
            $null = Remove-UiAccessCertificate $Previous
        }
    }
    finally {
        if ($made) {
            $made.Certificate.Dispose()
            $made.Key.Dispose()
        }

        # A certificate of a program that was not put in place is of no use: it goes again.
        if ($added) {
            $null = Remove-UiAccessCertificate $added
        }

        Remove-Item -LiteralPath $work -Force -ErrorAction SilentlyContinue
    }
}

function Get-RecordedCopy {
    <#
    .SYNOPSIS
        The folder of this account's own copy that an earlier install recorded and that still holds BetterClipboard.exe,
        or ''.
    .DESCRIPTION
        installer.json's installDir first (not when it records an install for every user), else the Installed-apps entry's
        InstallLocation. A run without -InstallDir uses this folder, so running the installer again updates the copy where
        it is (a copy with UI access lives in Program Files, not in %LOCALAPPDATA%\Programs) and an uninstall removes it.
        Until 2026-11-21 such a run always used %LOCALAPPDATA%\Programs, and a copy installed with -InstallDir elsewhere got
        a second copy next to it.
    .OUTPUTS
        System.String: the folder without a trailing separator, or ''.
    #>
    $candidates = @()
    $state = Read-InstallerState
    if ($state -and $state.PSObject.Properties['installDir'] -and $state.installDir -and -not ($state.PSObject.Properties['allUsers'] -and $state.allUsers)) {
        $candidates += [string] $state.installDir
    }

    $entry = Get-ItemProperty -Path $UninstallKeyPath -ErrorAction SilentlyContinue
    if ($entry -and $entry.PSObject.Properties['InstallLocation'] -and $entry.InstallLocation) {
        $candidates += [string] $entry.InstallLocation
    }

    foreach ($candidate in $candidates) {
        $folder = $candidate.TrimEnd('\', '/')
        if ($folder -and (Test-Path -LiteralPath (Join-Path $folder $ExeName) -PathType Leaf)) {
            return $folder
        }
    }

    return ''
}

function Start-AppThroughExplorer([string] $Exe, [string] $Arguments) {
    <#
    .SYNOPSIS
        Starts BetterClipboard through Explorer with arguments, so it gets the user's normal rights and environment also
        from an elevated run - and, for a copy with UI access, Windows' AppInfo service gives it that access.
    .DESCRIPTION
        Explorer opens a temporary shortcut that holds the arguments (Explorer takes no arguments for a program itself).
        The shortcut is deleted once BetterClipboard runs, or after 20 s.
    .PARAMETER Exe
        The installed BetterClipboard.exe.
    .PARAMETER Arguments
        Its arguments (--background).
    #>
    $link = Join-Path ([IO.Path]::GetTempPath()) "BetterClipboard-start-$([Guid]::NewGuid().ToString('N')).lnk"
    $before = @(Get-Process -Name $AppName -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    Save-Shortcut -Path $link -Target $Exe -Arguments $Arguments
    try {
        Start-Process -FilePath explorer.exe -ArgumentList "`"$link`""
        $deadline = (Get-Date).AddSeconds(20)
        while ((Get-Date) -lt $deadline) {
            if (@(Get-Process -Name $AppName -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.Id }).Count -gt 0) {
                break
            }

            Start-Sleep -Milliseconds 250
        }
    }
    finally {
        Remove-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue
    }
}

function Start-AppAsUser([string] $Exe, [string] $Sid) {
    <#
    .SYNOPSIS
        Starts BetterClipboard in the notification area for another signed-in user, in their own Windows session and with
        their normal rights - what Restart-ClosedCopies does for every user whose copy this run closed. Answers '' when it
        runs for them, else why not.
    .DESCRIPTION
        What this run starts itself runs as this run's account (SYSTEM, the administrator), in this run's session, on that
        account's history; Windows starts a program in another user's session only on that user's behalf. So a one-shot
        scheduled task does it: registered to run as that user with their interactive token (no password: they are signed
        in), it opens a shortcut that carries --background through Explorer. Explorer hands it to the user's own shell,
        which starts BetterClipboard as the Start menu would: with the user's environment, and with Windows' UI access for
        a copy that has it (Windows starts such a program only through the shell, as Start-AppThroughExplorer says). The
        task and the shortcut go once BetterClipboard runs, or after 20 s; BetterClipboard runs on (no time limit is set,
        and the task's own process is only Explorer handing the shortcut on).
        Measured 2026-12-07 in a Windows 11 test desktop: from SYSTEM in session 0, BetterClipboard ran in the user's
        session 1, as that user, 0.8 s after the task started, and kept running after the task was deleted.

        The shortcut lies in a folder of its own under ProgramData, which only administrators and SYSTEM may change once
        Set-AllUsersFolderSecurity has run: a shortcut another user could change would start their program as this user.
        ProgramData lets every user add files to a new folder until its rights are set, so anything that appeared in the
        folder by then stops the start.
    .PARAMETER Exe
        The BetterClipboard.exe to start.
    .PARAMETER Sid
        The user to start it for (their SID), signed in on this PC.
    .OUTPUTS
        System.String - '' when BetterClipboard runs for that user, else the reason it does not.
    .NOTES
        Never throws: the caller warns with the reason, and the user starts BetterClipboard at their next sign-in or from
        the Start menu, as before this existed.
    #>
    $folder = Join-Path $env:ProgramData "$AppName-start-$([Guid]::NewGuid().ToString('N'))"
    $taskName = "$AppName start $([Guid]::NewGuid().ToString('N'))"
    $registered = $false
    try {
        try {
            New-Item -ItemType Directory -Path $folder -ErrorAction Stop | Out-Null
            Set-AllUsersFolderSecurity $folder
            if (@(Get-ChildItem -LiteralPath $folder -Force -ErrorAction Stop).Count -gt 0) {
                return 'another program put files into the folder of its shortcut'
            }

            $link = Join-Path $folder "$AppName.lnk"
            Save-Shortcut -Path $link -Target $Exe -Arguments '--background'

            $action = New-ScheduledTaskAction -Execute (Join-Path $env:SystemRoot 'explorer.exe') -Argument "`"$link`""
            # Interactive: the user's own token in their session, which needs no password and runs only while they are
            # signed in. Limited: their normal rights, also when they are an administrator.
            $principal = New-ScheduledTaskPrincipal -UserId $Sid -LogonType Interactive -RunLevel Limited
            $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)
            Register-ScheduledTask -TaskName $taskName -Action $action -Principal $principal -Settings $settings -Force -ErrorAction Stop | Out-Null
            $registered = $true

            $before = @(Get-RunningCopies | ForEach-Object { $_.Id })
            Start-ScheduledTask -TaskName $taskName -ErrorAction Stop
        }
        catch {
            return $_.Exception.Message
        }

        $deadline = (Get-Date).AddSeconds(20)
        while ((Get-Date) -lt $deadline) {
            if (@(Get-RunningCopies | Where-Object { $_.Sid -eq $Sid -and $before -notcontains $_.Id }).Count -gt 0) {
                return ''
            }

            Start-Sleep -Milliseconds 250
        }

        return 'it did not start within 20 s'
    }
    finally {
        if ($registered) {
            Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
        }

        Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Start-AppAfterUpdate([string] $Exe) {
    <#
    .SYNOPSIS
        Starts BetterClipboard again in the notification area after an -Update: the way it ran before.
    .DESCRIPTION
        Directly (Start-AppAsBefore: the rights and the environment of the app that asked) - except from an installer
        that runs as administrator while UAC is on, which the app starts for a copy in a folder only administrators may
        change (ScriptUpdateInstaller, CLAUDE.md section 2.63): what it starts directly would run as administrator too, so
        Explorer starts it with the user's normal rights, and with UI access for a copy that has it
        (Start-AppThroughExplorer). The environment is Explorer's then; the installer's own was the account's already
        (Windows gives an elevated program no other).
    .PARAMETER Exe
        The installed BetterClipboard.exe.
    #>
    if (Test-ElevatedOverUac) {
        Start-AppThroughExplorer $Exe '--background'
    }
    else {
        Start-AppAsBefore $Exe
    }
}

function Update-UiAccess([string] $Exe, [bool] $Give, [string] $Previous) {
    <#
    .SYNOPSIS
        After the new files are in place: gives the new program Windows' UI access, or takes the certificate of the program
        it replaced out of this PC's trusted roots when it is not to have UI access any more.
    .DESCRIPTION
        Runs before BetterClipboard is started again, and after every step that runs the new program directly
        (--set-hotkeys, --set-update-check): Windows refuses to start a program that asks for UI access that way (error 740,
        "the requested operation requires elevation"), and starts it only through the shell. A failure only warns: the new
        version is installed, and opens its panel beside Start and Search as one without UI access does.
    .PARAMETER Exe
        The installed BetterClipboard.exe (not running).
    .PARAMETER Give
        Whether it is to have UI access.
    .PARAMETER Previous
        The certificate of the program it replaced (Get-UiAccessSigner), or ''.
    .OUTPUTS
        System.Boolean: whether the program has UI access now.
    #>
    if ($Give) {
        Write-Step "Giving BetterClipboard Windows' UI access, so its panel opens above Start and Search"
        try {
            Grant-UiAccess -Exe $Exe -Previous $Previous
            return $true
        }
        catch {
            Write-Warning "BetterClipboard was installed without Windows' UI access ($($_.Exception.Message)): its panel opens beside Start and Search. Run the installer again with -UIAccess to try once more."
        }
    }

    # The program that certificate signed is gone, and nothing else may use it.
    if ($Previous) {
        try {
            if ((Remove-UiAccessCertificate $Previous) -and -not $Give) {
                Write-Note "BetterClipboard runs without Windows' UI access now; its certificate left this PC's trusted root certificates."
            }
        }
        catch {
            Write-Warning "The certificate that gave the previous version UI access could not be taken out of this PC's trusted root certificates ($($_.Exception.Message))."
        }
    }

    return $false
}

function Complete-Update([string] $Exe, [string] $Semver, [bool] $WasRunning) {
    <#
    .SYNOPSIS
        Finishes an -Update after the new files are in place: refreshes the version this install is recorded with,
        reports the outcome, and starts BetterClipboard again when it was running.
    .DESCRIPTION
        Nothing here may fail the update - the new version is already installed - so bookkeeping problems only warn.
        The Installed-apps entry and installer.json are touched only when they name this install folder: an update
        of one copy must not rewrite another copy's records. Everything else an install sets up (shortcut, startup
        entry, PATH, Explorer's shortcuts) is left exactly as the user has it. BetterClipboard comes back the way it ran
        (Start-AppAfterUpdate): through Explorer when this installer runs as administrator, which the app asks for to update
        a copy in Program Files.
    .PARAMETER Exe
        The installed BetterClipboard.exe.
    .PARAMETER Semver
        The version that was installed.
    .PARAMETER WasRunning
        Whether BetterClipboard ran from this folder before the update (Stop-InstalledApp's answer).
    #>
    try {
        $entry = Get-ItemProperty -Path $UninstallKeyPath -ErrorAction SilentlyContinue
        if ($entry -and $entry.PSObject.Properties['InstallLocation'] -and (Test-SamePath ([string] $entry.InstallLocation) $InstallDir)) {
            $sizeKb = [int] ((Get-ChildItem -Path $InstallDir -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1KB)
            Set-ItemProperty -Path $UninstallKeyPath -Name DisplayVersion -Value $Semver -Type String
            Set-ItemProperty -Path $UninstallKeyPath -Name EstimatedSize -Value $sizeKb -Type DWord
        }

        # The PC's entry of a copy for every user, when an administrator runs -Update on that folder by hand (the app's
        # updater never does: such a copy does not replace itself).
        if (Test-SamePath (Get-MachineValue $MachineUninstallSubKey 'InstallLocation') $InstallDir) {
            $sizeKb = [int] ((Get-ChildItem -Path $InstallDir -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1KB)
            Set-MachineUninstallEntry -Strings @{ DisplayVersion = $Semver } -Numbers @{ EstimatedSize = $sizeKb }
        }

        $state = Read-InstallerState
        if ($state -and $state.PSObject.Properties['installDir'] -and (Test-SamePath ([string] $state.installDir) $InstallDir)) {
            # Every recorded value stays (the keys released from Explorer above all); only the version moves.
            $newState = [ordered]@{}
            foreach ($property in $state.PSObject.Properties) { $newState[$property.Name] = $property.Value }
            $newState['version'] = $Semver
            $newState['installedUtc'] = (Get-Date).ToUniversalTime().ToString('o')
            $newState | ConvertTo-Json | Set-Content -Path $StatePath -Encoding UTF8
        }
    }
    catch {
        Write-Warning "BetterClipboard $Semver is installed, but its version record could not be refreshed ($($_.Exception.Message))."
    }

    # On disk before the app starts: it reads the result at its start.
    Write-InstallResult $true ''

    # From here on this function starts what the run closed; a failure in it must not start it twice.
    $script:ToRestart = $null
    if ($WasRunning -and -not $NoLaunch) {
        Write-Step 'Starting BetterClipboard'
        # The update is done and reported: a start that fails must not make a failed one of it.
        try { Start-AppAfterUpdate $Exe }
        catch { Write-Warning "BetterClipboard was updated and could not be started again ($($_.Exception.Message)). Start it from the Start menu." }
    }

    # A copy of this folder that runs under another account in this session (an administrator's own update of a copy a
    # user runs) was closed too; it comes back for that user (Restart-ClosedCopies; usually there is none).
    if (-not $NoLaunch) {
        $null = Restart-ClosedCopies -Before $script:CopiesBeforeClosing -Exe $Exe
    }

    Write-Host ''
    Write-Host "BetterClipboard was updated to $Semver." -ForegroundColor Green
}

function Install-BetterClipboard {
    if ($script:ForAllUsers) {
        # Every check about the scope before anything is downloaded or changed.
        if (-not (Test-Elevated)) {
            throw 'Installing BetterClipboard for every user of this PC (-AllUsers) needs an administrator: run PowerShell as administrator and try again.'
        }

        if ($Update) {
            throw '-Update replaces the files of one copy as the app''s update button asks; it does not go with -AllUsers. To update the copy for every user, run the installer as administrator without -Update.'
        }

        # One person's settings and Explorer's shortcuts, which only the signed-in user's own run may change.
        $personal = @()
        if ($Hotkey) { $personal += '-Hotkey' }
        if ($TakeOverWinV) { $personal += '-TakeOverWinV' }
        if ($NoTakeOverWinV) { $personal += '-NoTakeOverWinV' }
        if (-not $script:ForDesktopUser -and $personal.Count -gt 0) {
            throw "$($personal -join ', ') set the shortcuts of the account that runs the installer, and this install for every user is not that account's own ($script:ScopeReason). Install without them; each user picks shortcuts in BetterClipboard's Settings > Shortcut."
        }

        Write-Step "Installing for every user of this PC ($script:ScopeReason)"
    }
    elseif ((Test-Elevated) -and -not $Update -and -not $UIAccess -and -not (Test-UiAccessProgram (Join-Path $InstallDir $ExeName))) {
        # Not for an update: it runs with whatever rights the app has that asked for it, and changes nothing but that copy.
        # Nor for a copy with UI access, which only an administrator may install (-UIAccess).
        Write-Warning 'Running elevated. BetterClipboard installs per user; a normal (non-admin) PowerShell is recommended. To install it for every user of this PC instead, add -AllUsers.'
    }

    # Contradictions fail here, before anything is downloaded or changed.
    if ($TakeOverWinV -and $NoTakeOverWinV) {
        throw '-TakeOverWinV and -NoTakeOverWinV contradict each other; give one of them (taking over Win+V is the default).'
    }

    if ($UIAccess -and $NoUIAccess) {
        throw '-UIAccess and -NoUIAccess contradict each other; give one of them.'
    }

    # Windows' UI access (CLAUDE.md section 2.63): signing the program and trusting its certificate are the PC's business,
    # and Windows grants the access only in Program Files (Test-UiAccessFolder).
    if ($UIAccess -and -not (Test-Elevated)) {
        throw "Windows' UI access (-UIAccess) needs an administrator: run PowerShell as administrator and try again. The installer then puts BetterClipboard in Program Files and signs it with a certificate it adds to this PC's trusted ones."
    }

    if ($UIAccess -and -not (Test-UiAccessFolder $InstallDir)) {
        throw "Windows gives UI access only to a program in Program Files, and $InstallDir is not there. Leave -InstallDir out (BetterClipboard then goes to $(Join-Path (Get-ProgramFilesFolder) $AppName)), or name a folder in Program Files."
    }

    if ($NoTakeOverWinV -and @(@($Hotkey) | Where-Object { Test-IsWinV $_ }).Count -gt 0) {
        throw '-NoTakeOverWinV leaves Win+V to Windows, so Win+V cannot be one of the -Hotkey shortcuts too.'
    }

    if ($PackageSha256 -and -not $Package) {
        throw '-PackageSha256 is the checksum of a -Package; give the zip too.'
    }

    # Checked here rather than with [ValidatePattern] on the parameter, which breaks `irm ... | iex` (see the param
    # block). A malformed value fails before anything is downloaded or changed, and an update reports it in -ResultPath.
    if ($PackageSha256 -and $PackageSha256 -notmatch '^\s*[0-9a-fA-F]{64}\s*$') {
        throw '-PackageSha256 must be a SHA-256 checksum: 64 hexadecimal digits.'
    }

    if ($Update) {
        # An update replaces files and nothing else: the options that set up or change the install do not go with it.
        $given = @()
        if ($Hotkey) { $given += '-Hotkey' }
        if ($TakeOverWinV) { $given += '-TakeOverWinV' }
        if ($NoTakeOverWinV) { $given += '-NoTakeOverWinV' }
        if ($AddToPath) { $given += '-AddToPath' }
        if ($NoStartup) { $given += '-NoStartup' }
        if ($NoShortcut) { $given += '-NoShortcut' }
        if ($NoUpdateCheck) { $given += '-NoUpdateCheck' }
        if ($NoErrorReports) { $given += '-NoErrorReports' }
        if ($UIAccess) { $given += '-UIAccess' }
        if ($NoUIAccess) { $given += '-NoUIAccess' }
        if ($given.Count -gt 0) {
            throw "-Update only replaces the files of an installed copy, so it cannot be combined with $($given -join ', '). Run the installer without -Update for those."
        }

        if (-not (Test-Path -LiteralPath (Join-Path $InstallDir $ExeName))) {
            throw "There is no BetterClipboard in $InstallDir to update. Run the installer without -Update to install it."
        }
    }

    # A copy where only administrators may change files (Program Files: one with UI access) is installed and updated by
    # PowerShell as administrator; without it the run would stop halfway, at the first file it may not write.
    if (-not (Test-Elevated) -and -not (Test-FolderWritable (Split-Path -Parent $InstallDir))) {
        throw "$InstallDir is in a folder only administrators may change, and this PowerShell does not run as administrator. Run it as administrator (BetterClipboard's own update button asks for that by itself)."
    }

    $chocolateyCopy = Get-ChocolateyCopy
    # Not on an update: it replaces one known copy and registers nothing, so the other copy does not matter to it.
    if ($chocolateyCopy -and -not $Update) {
        Write-Warning "BetterClipboard is also installed with Chocolatey ($chocolateyCopy); 'choco upgrade betterclipboard' updates that copy. Both copies use the same history."
    }

    # A copy of one user next to the copy for every user works, but at this user's sign-in their own entry goes first.
    $allUsersCopy = if ($script:ForAllUsers -or $Update) { $null } else { Get-AllUsersCopy }
    if ($allUsersCopy) {
        Write-Warning "BetterClipboard is also installed for every user of this PC ($allUsersCopy). This installs a second copy, just for you, which starts instead of that one when you sign in; both use your history. To update the copy for every user, run the installer in PowerShell as administrator."
    }

    # The Microsoft Store edition wants to be the only BetterClipboard: said before anything is installed, so nobody is
    # surprised by its offer later. Not on an update, which installs nothing new.
    $storeEdition = if ($Update) { $null } else { Get-StoreEditionData }
    if ($storeEdition) {
        $histories = if ($storeEdition.SharesHistory) { 'Both use the same history, in %LOCALAPPDATA%\BetterClipboard.' } else { 'The two keep separate histories.' }
        Write-Warning "BetterClipboard's Microsoft Store edition is also installed for this account, and only one BetterClipboard is meant to be installed. While this copy is installed, the Store edition does not start with Windows, and the next time it is opened it offers to take this copy's place (it then uninstalls this copy). To keep this copy, uninstall the Store edition in Settings > Apps > Installed apps; to keep the Store edition, just open it. $histories"
    }

    # Windows' UI access (CLAUDE.md section 2.63): -UIAccess gives it, -NoUIAccess takes it away, and with neither the new
    # version keeps what the copy it replaces had. Read now, before the swap replaces the program that says so - with the
    # certificate that program was signed with, which leaves the trusted roots when it is replaced (Update-UiAccess).
    $exe = Join-Path $InstallDir $ExeName
    $hadUiAccess = Test-UiAccessProgram $exe
    $previousSigner = Get-UiAccessSigner $exe

    # This account's copy installed in another folder before (Get-RecordedCopy): this install takes its place, and its
    # folder goes once this one is set up - a move, to Program Files for UI access for one. Not on an update, which replaces
    # one known copy, and not for the copy for every user, which is not this account's own.
    $movedFrom = ''
    if (-not $Update -and -not $script:ForAllUsers) {
        $recordedCopy = Get-RecordedCopy
        if ($recordedCopy -and -not (Test-SamePath $recordedCopy $InstallDir)) {
            $movedFrom = $recordedCopy
        }
    }

    # Before anything is looked up, downloaded or closed (an update replaces a copy that is there, checked above).
    if (-not $Update) { Confirm-InstallFolder $InstallDir }

    $arch = Get-OsArchitecture
    if ($Package) {
        # A release zip on disk: nothing is looked up or downloaded.
        if (-not (Test-Path -LiteralPath $Package -PathType Leaf)) {
            throw "There is no package at $Package."
        }

        $zipName = Split-Path -Leaf $Package
        $named = Get-PackageInfo $Package
        if ($Version -ne 'latest') {
            $semver = $Version.TrimStart('v', 'V')
        }
        elseif ($named) {
            $semver = $named.Version
        }
        else {
            throw "$zipName is not named like a release zip ($AppName-<version>-win-<arch>.zip), so its version is unknown. Name it with -Version."
        }

        # An x64 package runs on an ARM64 PC (emulated); an ARM64 package cannot run on an x64 PC.
        if ($named -and $named.Architecture -eq 'arm64' -and $arch -ne 'arm64') {
            throw "$zipName is for ARM64 PCs, and this PC is $arch. Use the win-$arch zip."
        }

        $tag = "v$semver"
        Write-Step "Installing $tag from $Package"
    }
    else {
        Write-Step "Looking up $Repository release '$Version' for win-$arch"
        $release = Get-Release $Version
        $tag = [string] $release.tag_name
        $semver = $tag.TrimStart('v', 'V')
        $zipName = "$AppName-$semver-win-$arch.zip"
        $asset = @($release.assets | Where-Object { $_.name -eq $zipName }) | Select-Object -First 1
        $sumsAsset = @($release.assets | Where-Object { $_.name -eq 'SHA256SUMS.txt' }) | Select-Object -First 1
        if (-not $asset) { throw "Release $tag has no $zipName." }
        if (-not $sumsAsset) { throw "Release $tag has no SHA256SUMS.txt; refusing to install an unverified download." }
    }

    $script:ResultVersion = $semver

    # UI access only for a release whose app is safe with it ($UiAccessMinimumVersion); asked for, an older one is refused
    # before anything is downloaded, and kept from the copy it replaces, it is installed without.
    $giveUiAccess = [bool] ($UIAccess -or ($hadUiAccess -and -not $NoUIAccess))
    if ($giveUiAccess) {
        $comparableUiAccess = ConvertTo-ComparableVersion $semver
        if ($null -eq $comparableUiAccess -or $comparableUiAccess -lt $UiAccessMinimumVersion) {
            if ($UIAccess) {
                throw "-UIAccess needs BetterClipboard $UiAccessMinimumVersion or newer, and this release is $tag. Install a newer one, or leave -UIAccess out."
            }

            Write-Warning "BetterClipboard $tag cannot use Windows' UI access (it needs $UiAccessMinimumVersion or newer), so it is installed without: its panel opens beside Start and Search."
            $giveUiAccess = $false
        }
    }

    # The shortcuts this run sets, if any. Settings are read now, while the running app still owns them unchanged.
    $configured = Get-ConfiguredHotkeys
    $requested = Get-RequestedHotkeys $configured
    if ($null -ne $requested) {
        $comparable = ConvertTo-ComparableVersion $semver
        if ($null -eq $comparable -or $comparable -lt $HotkeyOptionsMinimumVersion) {
            throw "-Hotkey and -NoTakeOverWinV need BetterClipboard $HotkeyOptionsMinimumVersion or newer, and this release is $tag. Install it without them and pick shortcuts in Settings > Shortcut."
        }
    }

    $temp = Join-Path ([IO.Path]::GetTempPath()) "$AppName-install-$([Guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $temp | Out-Null
    $canonical = $null
    try {
        if ($Package) {
            $zip = $Package
            Write-Step 'Verifying SHA-256'
            $actual = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()

            # The caller's checksum first (the app's updater passes the one from the release); else the release's own
            # list when it sits next to the zip, which then must name the zip.
            $expected = ''
            $sumsPath = Join-Path (Split-Path -Parent $zip) 'SHA256SUMS.txt'
            if ($PackageSha256) {
                $expected = $PackageSha256.Trim().ToLowerInvariant()
            }
            elseif (Test-Path -LiteralPath $sumsPath -PathType Leaf) {
                $expected = Get-AssetSha256 ([pscustomobject]@{ name = $zipName }) ([IO.File]::ReadAllText($sumsPath))
            }

            if (-not $expected) {
                Write-Warning "$zipName was not verified: there is no -PackageSha256 and no SHA256SUMS.txt next to it. Its SHA-256 is $actual."
            }
            elseif ($actual -ne $expected) {
                throw "Checksum mismatch for $zipName (expected $expected, got $actual). Nothing was installed."
            }
            else {
                Write-Note "OK $actual"
            }
        }
        else {
            Write-Step "Downloading $zipName ($([Math]::Round($asset.size / 1MB, 1)) MB)"
            $zip = Join-Path $temp $zipName
            Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $zip -UseBasicParsing -Headers @{ 'User-Agent' = "$AppName-installer" }
            $sums = (Invoke-WebRequest -Uri $sumsAsset.browser_download_url -UseBasicParsing -Headers @{ 'User-Agent' = "$AppName-installer" }).Content
            if ($sums -is [byte[]]) { $sums = [Text.Encoding]::ASCII.GetString($sums) }

            Write-Step 'Verifying SHA-256'
            $actual = (Get-FileHash -Path $zip -Algorithm SHA256).Hash.ToLowerInvariant()
            $expected = Get-AssetSha256 $asset $sums
            if ($actual -ne $expected) {
                throw "Checksum mismatch for $zipName (expected $expected, got $actual). Nothing was installed."
            }

            # GitHub computes its own digest at upload time; when present it independently confirms the file.
            if ($asset.PSObject.Properties['digest'] -and $asset.digest -and $asset.digest -ne "sha256:$actual") {
                throw "GitHub's digest for $zipName ($($asset.digest)) does not match the download. Nothing was installed."
            }

            Write-Note "OK $actual"
        }

        $staging = "$InstallDir.new"
        $previous = "$InstallDir.old"

        # What earlier runs could not remove: gone now if nothing holds it any more. Then this run's two names must be
        # free; a leftover still in use is set aside instead of stopping the install (Remove-Leftover says why).
        Remove-StaleLeftovers
        Clear-SwapNames -Staging $staging -Previous $previous -PackageFiles (Get-ZipFiles $zip)

        if ($script:ForAllUsers) {
            # The rights first, so every extracted file inherits them: no ordinary user may replace what every user runs.
            New-Item -ItemType Directory -Path $staging -Force | Out-Null
            Set-AllUsersFolderSecurity $staging
        }

        # -LiteralPath: a -Package path is the caller's, and "[" or "]" in it would otherwise be read as a wildcard.
        Expand-Archive -LiteralPath $zip -DestinationPath $staging -Force
        Get-ChildItem -Path $staging -Recurse -File | Unblock-File
        if (-not (Test-Path (Join-Path $staging $ExeName))) {
            throw "The archive does not contain $ExeName at its root."
        }

        # While the folder holds nothing but the package: from now on it says which files are BetterClipboard's.
        $packageFiles = @(Write-FileList $staging)

        if ($null -ne $requested) {
            # Checked by the new version's own parser before the running app is closed: a typo fails with nothing changed.
            Write-Step "Checking the shortcuts: $($requested -join ', ')"
            try {
                $canonical = Invoke-HotkeyCommand -Exe (Join-Path $staging $ExeName) -Shortcuts $requested -Validate
            }
            catch {
                Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
                throw "Shortcuts not accepted: $($_.Exception.Message) Nothing was installed."
            }

            # An exit code of 0 with nothing printed means the program never ran the command (a build without it
            # starts normally instead): never save an empty list on that.
            if (@($canonical).Count -eq 0) {
                Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
                throw "$ExeName of $tag did not answer --set-hotkeys, so the shortcuts cannot be set. Nothing was installed."
            }

            if ($NoTakeOverWinV -and @($canonical | Where-Object { Test-IsWinV $_ }).Count -gt 0) {
                Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
                throw '-NoTakeOverWinV leaves Win+V to Windows, so Win+V cannot be one of the -Hotkey shortcuts too. Nothing was installed.'
            }
        }

        $exe = Join-Path $InstallDir $ExeName
        # Who runs BetterClipboard right now, in every session: the copies closed below for other users are started again
        # for them once the new version is in place, or the previous one is back (Restart-ClosedCopies).
        $script:CopiesBeforeClosing = @(Get-RunningCopies)
        # An update closes only what runs from the folder it replaces; an install closes every BetterClipboard of the
        # session, since it is about to register this copy as the one that runs.
        # Said before the closing, not after it: it closes one copy after the other, and may fail between two.
        $script:ToRestart = [pscustomobject]@{ WasRunning = $script:CopiesBeforeClosing.Count -gt 0; Exe = $exe }
        $wasRunning = if ($Update) { Stop-InstalledApp $exe } else { Stop-RunningApp $exe }
        $script:ToRestart = [pscustomobject]@{ WasRunning = $wasRunning; Exe = $exe }
        if ($script:ForAllUsers) {
            # The copy for every user may run in other users' sessions too, and each of those keeps the folder in use.
            $stoppedElsewhere = Stop-AllUsersCopyElsewhere $InstallDir
            if ($stoppedElsewhere -gt 0) {
                $comesBack = if ($NoLaunch) { 'it starts again at their next sign-in, or from the Start menu (-NoLaunch)' } else { 'it is started again for them once the new version is in place' }
                Write-Note "Closed BetterClipboard in other users' sessions ($stoppedElsewhere process(es)); $comesBack."
            }
        }

        Write-Step "Installing $tag to $InstallDir"
        # Swap via renames: if the new files cannot be moved in, the previous version is put back - and started again
        # when it ran before.
        Switch-ToNewVersion -Staging $staging -Previous $previous -PackageFiles $packageFiles
    }
    finally {
        Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue
    }

    if ($Update) {
        # The files are replaced, and that is all an update does: the shortcut, the startup entry, the PATH and
        # Explorer's shortcuts stay as the user has them. A copy with UI access keeps it: the new program gets it before
        # it starts (Complete-Update starts it).
        $null = Update-UiAccess -Exe $exe -Give $giveUiAccess -Previous $previousSigner
        Complete-Update -Exe $exe -Semver $semver -WasRunning $wasRunning
        return
    }

    # What BetterClipboard answers to from now on: the shortcuts just set, else the ones it already had.
    $effective = $configured
    if ($null -ne $canonical) {
        Write-Step "Setting the shortcuts that open BetterClipboard: $($canonical -join ', ')"
        try {
            $effective = Invoke-HotkeyCommand -Exe $exe -Shortcuts $canonical
        }
        catch {
            # The new version is in place; only the shortcuts stay as they were. Explorer is then left alone too.
            Write-Warning "The shortcuts were not changed ($($_.Exception.Message)). Set them in Settings > Shortcut."
        }
    }

    # The automatic update check, switched off on request while the app is still closed (it is on by default).
    $comparableVersion = ConvertTo-ComparableVersion $semver
    $hasUpdateCheck = $null -ne $comparableVersion -and $comparableVersion -ge $UpdateCheckMinimumVersion
    if ($NoUpdateCheck -and $script:ForAllUsers) {
        # The switch lives in each user's own settings; a copy for every user never uses it (UpdateInstallKind.AllUsers).
        Write-Note 'A copy for every user never checks for updates by itself, so -NoUpdateCheck has nothing to switch off.'
    }
    elseif ($NoUpdateCheck) {
        if (-not $hasUpdateCheck) {
            Write-Note "BetterClipboard $semver has no automatic update check, so there is nothing to switch off."
        }
        else {
            Write-Step 'Switching the automatic update check off'
            try {
                Set-UpdateCheck -Exe $exe -Enabled $false
            }
            catch {
                Write-Warning "The update check was not switched off ($($_.Exception.Message)). Switch it off in Settings > Updates."
            }
        }
    }

    # Error reports, answered "Don't send" on request while the app is still closed, so the question never shows.
    $hasErrorReports = $null -ne $comparableVersion -and $comparableVersion -ge $ErrorReportsMinimumVersion
    if ($NoErrorReports -and $script:ForAllUsers) {
        # The answer lives in each user's own settings, which an installation for every user does not write.
        Write-Note 'Every user of a copy for every user answers the error-report question for themselves, so -NoErrorReports has nothing to set.'
    }
    elseif ($NoErrorReports) {
        if (-not $hasErrorReports) {
            Write-Note "BetterClipboard $semver sends no error reports, so there is nothing to turn off."
        }
        else {
            Write-Step 'Turning error reports off'
            try {
                Set-ErrorReports -Exe $exe -Answer 'off'
            }
            catch {
                Write-Warning "Error reports were not turned off ($($_.Exception.Message)). Turn them off in Settings > Privacy > Error reports."
            }
        }
    }

    # After every step above that runs the new program directly, which Windows refuses for one that asks for UI access.
    $uiAccessGranted = Update-UiAccess -Exe $exe -Give $giveUiAccess -Previous $previousSigner

    if (-not $NoShortcut -and $script:ForAllUsers) {
        # Every user's Start menu, where the Chocolatey package (installed elevated) keeps its shortcut under this name.
        $shortcutTarget = Get-ShortcutTarget $AllUsersShortcutPath
        if (-not $AllUsersShortcutPath) {
            Write-Note 'Windows names no Start menu folder for every user here, so no shortcut was added.'
        }
        elseif (Test-OtherCopy $shortcutTarget $InstallDir) {
            Write-Note "The Start menu shortcut for every user stays with the other copy of BetterClipboard ($shortcutTarget)."
        }
        else {
            Write-Step 'Adding the Start menu shortcut for every user'
            try { Save-Shortcut -Path $AllUsersShortcutPath -Target $exe -Description $ShortcutDescription }
            catch { Write-Warning "The Start menu shortcut could not be added ($($_.Exception.Message)). BetterClipboard is in $InstallDir." }
        }
    }
    elseif (-not $NoShortcut -and -not $ShortcutPath) {
        Write-Note 'This account has no Start menu folder of its own, so no shortcut was added (-AllUsers adds one for every user).'
    }
    elseif (-not $NoShortcut) {
        Write-Step 'Adding the Start menu shortcut'
        # No reason to end here: what follows makes it start with Windows and lets it be uninstalled.
        try { Save-Shortcut -Path $ShortcutPath -Target $exe -Description $ShortcutDescription }
        catch { Write-Warning "The Start menu shortcut could not be added ($($_.Exception.Message)). BetterClipboard is in $InstallDir." }
    }

    # A re-run over this very copy is an update: it keeps what was chosen in Settings since the earlier install (Start with
    # Windows turned off, a Win+letter shortcut given back to Windows). See Test-Reinstall. So is a move of this account's
    # copy to another folder ($movedFrom): the same copy, somewhere else.
    $earlierState = Read-InstallerState
    $reinstall = (Test-Reinstall $earlierState $InstallDir) -or ($movedFrom -and (Test-Reinstall $earlierState $movedFrom))

    if (-not $NoStartup -and $script:ForAllUsers) {
        # The entry for every user. The one value is shared with the Chocolatey package's copy, which writes it when someone
        # else than the signed-in user installs it: never taken over from that copy while it exists.
        $machineTarget = Get-MachineRunTarget
        if (Test-OtherCopy $machineTarget $InstallDir) {
            Write-Note "Start with Windows for every user stays with the other copy of BetterClipboard ($machineTarget)."
        }
        else {
            Write-Step 'Starting with Windows for every user (each user can turn it off in Settings > Start with Windows)'
            Set-MachineRunEntry $exe
        }
    }
    elseif (-not $NoStartup) {
        $startupTarget = Get-RunTarget
        if ($startupTarget -and $chocolateyCopy -and [string]::Equals($startupTarget, $chocolateyCopy, [StringComparison]::OrdinalIgnoreCase)) {
            # One value for both copies: taking it over would leave no copy starting once this one is uninstalled.
            Write-Note "Start with Windows stays with the Chocolatey copy ($chocolateyCopy); both use the same history."
        }
        elseif ($reinstall -and -not $startupTarget) {
            # This copy was installed before and has no Run value: Start with Windows was turned off in Settings (or that
            # install had -NoStartup). An update keeps it off; until 2026-11-14 every re-run turned it back on.
            Write-Note 'Start with Windows stays off, as it was before this update (Settings > App > Start with Windows turns it on).'
        }
        else {
            Write-Step 'Starting with Windows (Settings > Start with Windows toggles this)'
            # Exactly the format StartupRegistration writes, so the app's own toggle shows it as on.
            # The Run key holds every other app's startup entry: only ever add ours (Confirm-RegistryKey says why).
            Confirm-RegistryKey $RunKeyPath
            Set-ItemProperty -Path $RunKeyPath -Name $AppName -Value "`"$exe`" --background" -Type String
        }
    }

    if ($script:ForAllUsers) {
        # The PC's entry, which every user sees; its uninstall command asks for administrator rights itself
        # (Invoke-ElevatedUninstall), since Settings > Apps starts it with the user's normal ones.
        Write-Step 'Registering in Settings > Apps > Installed apps, for every user'
        $sizeKb = [int] ((Get-ChildItem -Path $InstallDir -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1KB)
        $uninstallCommand = "$(Get-UninstallShell) -NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $InstallDir 'install.ps1')`" -Uninstall -AllUsers -InstallDir `"$InstallDir`""
        Set-MachineUninstallEntry -Strings @{
            DisplayName          = $AppName
            DisplayVersion       = $semver
            Publisher            = 'BetterClipboard contributors'
            DisplayIcon          = "$exe,0"
            InstallLocation      = $InstallDir
            UninstallString      = $uninstallCommand
            QuietUninstallString = $uninstallCommand
            URLInfoAbout         = "https://github.com/$Repository"
            HelpLink             = "https://github.com/$Repository/issues"
        } -Numbers @{ NoModify = 1; NoRepair = 1; EstimatedSize = $sizeKb }
    }
    else {
        Write-Step 'Registering in Settings > Apps > Installed apps'
        $sizeKb = [int] ((Get-ChildItem -Path $InstallDir -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1KB)
        Confirm-RegistryKey $UninstallKeyPath
        $uninstallCommand = "$(Get-UninstallShell) -NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $InstallDir 'install.ps1')`" -Uninstall -InstallDir `"$InstallDir`""
        $values = @{
            DisplayName          = $AppName
            DisplayVersion       = $semver
            Publisher            = 'BetterClipboard contributors'
            DisplayIcon          = "$exe,0"
            InstallLocation      = $InstallDir
            UninstallString      = $uninstallCommand
            QuietUninstallString = $uninstallCommand
            URLInfoAbout         = "https://github.com/$Repository"
            HelpLink             = "https://github.com/$Repository/issues"
        }
        foreach ($name in $values.Keys) { Set-ItemProperty -Path $UninstallKeyPath -Name $name -Value $values[$name] -Type String }
        Set-ItemProperty -Path $UninstallKeyPath -Name NoModify -Value 1 -Type DWord
        Set-ItemProperty -Path $UninstallKeyPath -Name NoRepair -Value 1 -Type DWord
        Set-ItemProperty -Path $UninstallKeyPath -Name EstimatedSize -Value $sizeKb -Type DWord
    }

    if ($AddToPath) {
        if ($script:ForAllUsers) {
            Write-Step 'Adding the install folder to the PATH of every user (for bclip, the command line)'
            if (-not (Add-ToMachinePath $InstallDir)) { Write-Note 'It was already on the PATH of every user.' }
        }
        else {
            Write-Step 'Adding the install folder to your user PATH (for bclip, the command line)'
            if (-not (Add-ToUserPath $InstallDir)) { Write-Note 'It was already on your PATH.' }
        }

        # This window too: "irm ... | iex" runs the installer inside the caller's own PowerShell process,
        # which keeps the PATH it started with - without this, bclip would only work in new terminals.
        if (@($env:Path -split ';' | Where-Object { $_ -and (Test-SamePath $_ $InstallDir) }).Count -eq 0) {
            $env:Path = "$($env:Path.TrimEnd(';'));$InstallDir"
        }
    }

    # The copy this one replaces (Get-RecordedCopy): closed with every other BetterClipboard of the session before the swap,
    # and no record names it any more - so its folder goes, the way an update replaces the folder it updates. The history
    # and settings are in the data folder and stay. A PATH entry for it moves to this copy, so bclip keeps working.
    if ($movedFrom) {
        Write-Step "Removing the copy this one replaces ($movedFrom)"
        $movedSigner = Get-UiAccessSigner (Join-Path $movedFrom $ExeName)
        try {
            $stays = @(Remove-ProgramFolder -Path $movedFrom -PackageFiles $packageFiles)
            if ($stays.Count -gt 0) { Write-Note "$($stays.Count) file(s) and folder(s) there are not BetterClipboard's and stay." }
        }
        catch {
            Write-Warning "Could not delete $movedFrom ($($_.Exception.Message)). Close any window or console open in that folder and delete it manually."
        }

        if ($movedSigner -and (Test-Elevated)) {
            try { $null = Remove-UiAccessCertificate $movedSigner } catch { Write-Warning "The certificate of the copy in $movedFrom stays in this PC's trusted root certificates ($($_.Exception.Message))." }
        }

        if (Remove-FromUserPath $movedFrom) {
            [void] (Add-ToUserPath $InstallDir)
            Write-Note "Your PATH names $InstallDir instead now (for bclip)."
        }
    }

    # Take over the Win+letter shortcuts BetterClipboard answers to (Win+V by default): Explorer stops registering
    # them, so BetterClipboard registers them directly. And with -NoTakeOverWinV, a released Win+V goes back to
    # Windows: no BetterClipboard shortcut uses it, so it would do nothing at all.
    $state = Read-InstallerState
    # Not wrapped in @(): the function returns its array as one object, and @() would nest it.
    $recorded = Get-RecordedReleasedKeys $state
    $released = @()
    $givenBack = @()
    if ($script:ForAllUsers -and -not $script:ForDesktopUser) {
        # Explorer's shortcuts are each user's own, and this account is not one who uses the PC: every user's BetterClipboard
        # takes Win+V over with its keyboard hook, and Settings > Shortcut releases it from Explorer for that user.
        Write-Note "Win+V is each user's own: BetterClipboard takes it over with its keyboard hook for everyone, and each user can release it from Explorer in Settings > Shortcut."
    }
    elseif ($null -eq $effective) {
        Write-Note "BetterClipboard's settings could not be read here, so Explorer's shortcuts were left as they are."
    }
    else {
        $wanted = @(@($effective) | ForEach-Object { Get-ReleasableKey $_ } | Where-Object { $null -ne $_ } | Select-Object -Unique)

        # An update keeps a key given back to Windows in Settings since the earlier install; only an explicit -TakeOverWinV
        # takes Win+V over again. Not wrapped in @(): the function returns its array as one object, and @() would nest it.
        $keptWithWindows = @()
        if ($reinstall) {
            $keptWithWindows = Get-KeysGivenBack $wanted $recorded
            if ($TakeOverWinV) {
                $keptWithWindows = @($keptWithWindows | Where-Object { $_ -ne [char] 'V' })
            }
        }

        if ($keptWithWindows.Count -gt 0) {
            $one = $keptWithWindows.Count -eq 1
            Write-Note ("$(Format-KeyNames $keptWithWindows) $(if ($one) { 'stays' } else { 'stay' }) with Windows, as $(if ($one) { 'it was' } else { 'they were' }) " +
                "given back in Settings > Shortcut$(if ($keptWithWindows -contains [char] 'V') { ' (-TakeOverWinV takes Win+V over again)' }).")
        }

        $released = @($wanted | Where-Object { -not (Test-KeyReleased $_) -and $keptWithWindows -notcontains $_ })
        $alreadyReleased = @($wanted | Where-Object { $keptWithWindows -notcontains $_ })
        if ($released.Count -gt 0) {
            Write-Step "Taking over $(Format-KeyNames $released): Explorer stops registering $(if ($released.Count -eq 1) { 'it' } else { 'them' }) (DisabledHotkeys)"
            Set-ExplorerHotkeysReleased $released $true | Out-Null
        }
        elseif ($alreadyReleased.Count -gt 0) {
            Write-Note "$(Format-KeyNames $alreadyReleased) $(if ($alreadyReleased.Count -eq 1) { 'was' } else { 'were' }) already released from Explorer."
        }

        if ($NoTakeOverWinV -and $wanted -notcontains [char] 'V' -and (Test-KeyReleased 'V')) {
            Write-Step 'Giving Win+V back to Windows (Explorer registers it again)'
            Set-ExplorerHotkeysReleased @([char] 'V') $false | Out-Null
            $givenBack = @([char] 'V')
        }
    }

    if ($released.Count -gt 0 -or $givenBack.Count -gt 0) {
        Restart-Explorer
    }

    # Record what was installed where (support/diagnostics; the app reads only installDir, InstalledCopy). Keys released
    # by an earlier run stay recorded across updates, so -Uninstall knows to give them back. Not for an install for every
    # user by another account (SYSTEM): it released nothing of anyone's, and its profile is nobody's who uses the app.
    if (-not $script:ForAllUsers -or $script:ForDesktopUser) {
        $releasedKeys = -join @(@($recorded) + @($released) | Where-Object { $givenBack -notcontains $_ } | Select-Object -Unique)
        [void] [IO.Directory]::CreateDirectory($DataDir)
        $newState = [ordered]@{
            version      = $semver
            installDir   = $InstallDir
            releasedWinV = $releasedKeys.Contains('V')
            releasedKeys = $releasedKeys
            onUserPath   = Test-InUserPath $InstallDir
            allUsers     = $script:ForAllUsers
            installedUtc = (Get-Date).ToUniversalTime().ToString('o')
        }
        $newState | ConvertTo-Json | Set-Content -Path $StatePath -Encoding UTF8
    }

    # Every other user whose copy this run closed (other sessions; the desktop user's under an administrator's
    # credentials) gets it back now, as it ran, in the notification area; -NoLaunch asks for no start at all. From here on
    # the run starts what it closed by itself, so the script's last catch must not start it a second time.
    $script:ToRestart = $null
    $restartedForOthers = if ($NoLaunch) { 0 } else { Restart-ClosedCopies -Before $script:CopiesBeforeClosing -Exe $exe }

    if (-not $NoLaunch -and $script:ForAllUsers -and -not $script:ForDesktopUser) {
        # Started from here it would run as this account (SYSTEM, the administrator), with that account's history.
        $atSignIn = [string]::Equals((Get-MachineRunTarget), $exe, [StringComparison]::OrdinalIgnoreCase)
        $next = if ($atSignIn) { "It starts at each user's next sign-in, or from the Start menu." } else { 'Users start it from the Start menu.' }
        if ($restartedForOthers -gt 0) {
            $rest = if ($atSignIn) { 'everyone else gets it at their next sign-in, or from the Start menu' } else { 'everyone else starts it from the Start menu' }
            Write-Note "BetterClipboard was started again for the $restartedForOthers user(s) whose running copy this install closed; $rest."
        }
        else {
            Write-Note "BetterClipboard was not started now: this install is not the signed-in user's own. $next"
        }
    }
    elseif (-not $NoLaunch) {
        Write-Step 'Starting BetterClipboard'
        Start-AppUnelevated $exe
    }

    if ($script:ForAllUsers) {
        Write-AllUsersSummary -Exe $exe -Semver $semver -Effective $effective
        if ($uiAccessGranted) {
            Write-Note "Its panel opens above Start and Search for every user (Windows' UI access)."
        }

        return
    }

    Write-Host ''
    Write-Host "BetterClipboard $semver is installed." -ForegroundColor Green
    $press = if ($null -ne $effective) { @($effective) -join ' or ' } else { 'your shortcut' }
    Write-Note "Press $press to open it. Your history is encrypted in:"
    Write-Note "  $DataDir"
    if ($null -ne $effective -and @(@($effective) | Where-Object { Test-IsWinV $_ }).Count -gt 0) {
        Write-Note 'To leave Win+V to Windows instead, re-run with -NoTakeOverWinV (and pick your own shortcuts with -Hotkey).'
    }
    elseif ($NoTakeOverWinV) {
        Write-Note 'Win+V stays with Windows. Settings > Shortcut adds or removes shortcuts any time.'
    }

    if ($uiAccessGranted) {
        Write-Note "Its panel opens above Start and Search (Windows' UI access). Its update button asks for administrator"
        Write-Note 'rights once per update; running the installer again with -NoUIAccess takes UI access away.'
    }

    if ($AddToPath) {
        Write-Note 'bclip is on your PATH. Turn it on in Settings > Command line (off by default), then: bclip help'
    }
    else {
        Write-Note 'Optional: re-run with -AddToPath to use bclip, the command line for scripts and AI agents.'
    }

    # The one request BetterClipboard makes by itself is announced where it is installed, with both ways to stop it
    # and where the whole privacy policy is.
    if ($hasUpdateCheck -and $NoUpdateCheck) {
        Write-Note 'The automatic update check is off. Settings > Updates > Check now asks GitHub when you want to know.'
    }
    elseif ($hasUpdateCheck) {
        Write-Note 'By default, BetterClipboard asks GitHub once a day whether a newer version exists (nothing about you,'
        Write-Note 'your PC or your clipboard is sent), and installs nothing without your approval. Settings > Updates'
        Write-Note 'switches that off; so does installing with -NoUpdateCheck.'
    }

    # The error reports, which go only with the user's answer: said where it is installed, with the way to turn them off.
    if ($hasErrorReports -and $NoErrorReports -and -not $script:ForAllUsers) {
        Write-Note 'Error reports are off: BetterClipboard never sends a report of a crash or a freeze, and never asks.'
    }
    elseif ($hasErrorReports) {
        Write-Note 'If BetterClipboard crashes or stops responding, it can send its developer a report (the error and where in'
        Write-Note 'its code it happened, never your clipboard), which becomes a public GitHub issue. It asks you once before'
        Write-Note 'any is sent; Settings > Privacy changes the answer, and installing with -NoErrorReports turns them off.'
    }

    if ($hasUpdateCheck -or $hasErrorReports) {
        Write-Note "Privacy: https://github.com/$Repository#privacy"
    }
}

function Write-AllUsersSummary([string] $Exe, [string] $Semver, $Effective) {
    <#
    .SYNOPSIS
        The closing words of an install for every user: what each user gets, what was done for the signed-in user, and
        how this copy is updated.
    .PARAMETER Exe
        The installed BetterClipboard.exe.
    .PARAMETER Semver
        The version that was installed.
    .PARAMETER Effective
        The shortcuts of the signed-in user (Get-ConfiguredHotkeys' answer, or the ones just set), or $null when unknown.
    #>
    Write-Host ''
    Write-Host "BetterClipboard $Semver is installed for every user of this PC." -ForegroundColor Green
    if ($script:ForDesktopUser) {
        $press = if ($null -ne $Effective) { @($Effective) -join ' or ' } else { 'your shortcut' }
        Write-Note "Press $press to open it. Your history is encrypted in:"
        Write-Note "  $DataDir"
    }

    Write-Note "Each user's history is kept, encrypted, in their own %LOCALAPPDATA%\$AppName."
    if (-not $NoStartup -and [string]::Equals((Get-MachineRunTarget), $Exe, [StringComparison]::OrdinalIgnoreCase)) {
        Write-Note 'It starts when anyone signs in; each user can turn that off in Settings > Start with Windows.'
    }

    if ($AddToPath) {
        Write-Note 'bclip is on the PATH of every user. Each user turns it on in Settings > Command line (off by default).'
    }

    # How this copy is updated: it neither replaces itself nor asks GitHub by itself (UpdateInstallKind.AllUsers).
    Write-Note 'This copy does not check for updates by itself. To update it, run in PowerShell as administrator:'
    Write-Note "  & ([scriptblock]::Create((irm https://raw.githubusercontent.com/$Repository/main/install.ps1))) -AllUsers"
    Write-Note "Settings > Updates > Check now asks GitHub when you want to know. Privacy: https://github.com/$Repository#privacy"
}

function Uninstall-BetterClipboard {
    $exe = Join-Path $InstallDir $ExeName

    # A copy in a folder only administrators may change (Program Files: one with UI access) is removed by this script run
    # again as administrator, as the copy for every user is: Settings > Apps starts the uninstall with normal rights.
    if (-not (Test-Elevated) -and -not (Test-FolderWritable (Split-Path -Parent $InstallDir))) {
        Invoke-ElevatedUninstall
        return
    }

    # Read before the folder goes: the certificate that signed this copy for UI access leaves the trusted roots with it.
    $uiAccessSigner = Get-UiAccessSigner $exe
    $null = Stop-RunningApp $exe

    Write-Step 'Removing the startup entry, shortcut and Installed-apps entry'
    # The startup entry stays when it starts another copy that still exists (the Chocolatey one). This copy's entry,
    # or a stale one pointing at a missing file, goes - or, while the Chocolatey copy stays installed, is handed to it:
    # both copies share one history, one settings file and this one value, so the user's choice to start
    # BetterClipboard with Windows carries over (the package's own uninstall hands it to this copy the same way).
    $startupTarget = Get-RunTarget
    $chocolateyCopy = Get-ChocolateyCopy
    if ($startupTarget -and -not $startupTarget.StartsWith($InstallDir, [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $startupTarget)) {
        Write-Note "Kept the startup entry: it starts the copy at $startupTarget."
    }
    elseif ($startupTarget -and $chocolateyCopy) {
        # The app's own format, so its Settings toggle shows the entry as on.
        Set-ItemProperty -Path $RunKeyPath -Name $AppName -Value "`"$chocolateyCopy`" --background" -Type String
        Write-Note "Start with Windows now starts the Chocolatey copy ($chocolateyCopy)."
    }
    else {
        Remove-ItemProperty -Path $RunKeyPath -Name $AppName -ErrorAction SilentlyContinue
    }

    # Remove-Item refuses an empty path outright: an account without a Start menu folder has no shortcut to remove.
    if ($ShortcutPath) { Remove-Item -Path $ShortcutPath -Force -ErrorAction SilentlyContinue }
    Remove-Item -Path $UninstallKeyPath -Recurse -Force -ErrorAction SilentlyContinue

    # The folder is about to disappear; a PATH entry for it (from -AddToPath or the app's "Add bclip to
    # PATH" button - either way) would leave every shell probing a missing directory.
    if (Remove-FromUserPath $InstallDir) {
        Write-Note "Removed $InstallDir from your user PATH."
    }

    # Without BetterClipboard, a released Win+<key> would do nothing at all - give back every one BetterClipboard used:
    # Win+V (what every version's installer and Settings release), the keys installer runs recorded, and the Win+letter
    # shortcuts in its settings (Settings > Release from Explorer releases those). Unless the Chocolatey copy remains:
    # it still uses them ($chocolateyCopy, read above with the startup entry).
    $configured = Get-ConfiguredHotkeys
    $recorded = Get-RecordedReleasedKeys (Read-InstallerState)
    $candidates = @([char] 'V') + @($recorded) + @(@($configured) | ForEach-Object { Get-ReleasableKey $_ } | Where-Object { $null -ne $_ })
    $toGiveBack = @($candidates | Select-Object -Unique | Where-Object { Test-KeyReleased $_ })
    if (-not $KeepWinVReleased -and $toGiveBack.Count -gt 0) {
        if ($chocolateyCopy) {
            Write-Note "$(Format-KeyNames $toGiveBack) $(if ($toGiveBack.Count -eq 1) { 'stays' } else { 'stay' }) released from Explorer: the Chocolatey copy ($chocolateyCopy) still uses $(if ($toGiveBack.Count -eq 1) { 'it' } else { 'them' })."
        }
        else {
            Write-Step "Giving $(Format-KeyNames $toGiveBack) back to Windows"
            Set-ExplorerHotkeysReleased $toGiveBack $false | Out-Null
            Restart-Explorer
        }
    }

    Write-Step "Removing $InstallDir"
    # The uninstall command runs this very script from the install folder (the script is already in
    # memory, so deleting its file is fine), and a console may have been opened there. Set-Location only
    # moves PowerShell's own location; the process's Win32 current directory is a separate open handle
    # that would keep the folder undeletable, so both are moved out.
    $neutral = [IO.Path]::GetTempPath()
    Set-Location $neutral
    [Environment]::CurrentDirectory = $neutral
    Remove-Item -Path $StatePath -Force -ErrorAction SilentlyContinue
    if (Test-Path $InstallDir) {
        try {
            $stays = @(Remove-ProgramFolder -Path $InstallDir)
            if ($stays.Count -gt 0) { Write-Note "$($stays.Count) file(s) and folder(s) there are not BetterClipboard's and stay." }
        }
        catch {
            # Everything else is already undone; only the files remain. Say so plainly instead of failing
            # with a raw sharing violation.
            Write-Warning "Could not delete $InstallDir ($($_.Exception.Message)). Close any window or console open in that folder and delete it manually."
        }
    }

    if ($uiAccessSigner) {
        try {
            if (Remove-UiAccessCertificate $uiAccessSigner) {
                Write-Note "The certificate that gave it UI access left this PC's trusted root certificates."
            }
        }
        catch {
            Write-Warning "The certificate that gave it UI access could not be taken out of this PC's trusted root certificates ($($_.Exception.Message))."
        }
    }

    # What updates left next to it: an interrupted swap's folders, and old versions set aside while another program held
    # a file of theirs (Remove-Leftover). Best effort: one still in use stays, as the install folder itself would.
    foreach ($leftover in @("$InstallDir.new", "$InstallDir.old")) {
        # Somebody else's folder of that name is left alone, and so is what an interrupted update had not moved back.
        if (-not (Test-Path -LiteralPath $leftover) -or -not (Test-ProgramFolder $leftover)) { continue }
        try { $null = @(Remove-ProgramFolder -Path $leftover) } catch { continue }
    }

    Remove-StaleLeftovers

    if ($RemoveData) {
        # The Microsoft Store edition may keep its history in this very folder (CLAUDE.md §2.47): -RemoveData was asked
        # for, so it goes, but nobody should learn afterwards that the other app's history went with it.
        $storeEdition = Get-StoreEditionData
        if ($storeEdition -and $storeEdition.SharesHistory -and $DataDir -eq (Join-Path $env:LOCALAPPDATA $AppName)) {
            Write-Warning "BetterClipboard's Microsoft Store edition uses this history too; deleting it empties that edition's history as well."
        }

        Write-Step "Deleting history, settings and logs in $DataDir"
        if (Test-Path $DataDir) { Remove-Item -Path $DataDir -Recurse -Force }
        Remove-TemporaryPictures
    }
    else {
        Write-Note "Your history was kept in $DataDir (use -RemoveData to delete it)."
    }

    # The copy for every user is another install, which this one leaves alone; say how it goes too.
    $allUsersCopy = Get-AllUsersCopy
    if ($allUsersCopy) {
        Write-Note "BetterClipboard is still installed for every user of this PC ($allUsersCopy); -Uninstall -AllUsers removes that copy."
    }

    Write-Host ''
    Write-Host 'BetterClipboard was uninstalled.' -ForegroundColor Green
}

function Restore-ExplorerHotkeysForThisUser([string] $OtherCopy) {
    <#
    .SYNOPSIS
        Gives back to Windows the Win+<key> shortcuts this account released from Explorer for BetterClipboard - Win+V,
        the keys installer runs recorded, and the Win+letter shortcuts in its settings - and restarts Explorer once.
    .DESCRIPTION
        The rule of the uninstall of a copy of one user (Uninstall-BetterClipboard), for the uninstall of the copy for
        every user run by the signed-in user: without BetterClipboard a released shortcut would do nothing at all. Not
        while another copy of BetterClipboard stays installed for this user, which still uses them, nor with
        -KeepWinVReleased.
    .PARAMETER OtherCopy
        Where another copy that stays installed for this user lives ('' for none).
    #>
    $configured = Get-ConfiguredHotkeys
    $recorded = Get-RecordedReleasedKeys (Read-InstallerState)
    $candidates = @([char] 'V') + @($recorded) + @(@($configured) | ForEach-Object { Get-ReleasableKey $_ } | Where-Object { $null -ne $_ })
    $toGiveBack = @($candidates | Select-Object -Unique | Where-Object { Test-KeyReleased $_ })
    if ($KeepWinVReleased -or $toGiveBack.Count -eq 0) {
        return
    }

    if ($OtherCopy) {
        Write-Note "$(Format-KeyNames $toGiveBack) $(if ($toGiveBack.Count -eq 1) { 'stays' } else { 'stay' }) released from Explorer: the copy at $OtherCopy still uses $(if ($toGiveBack.Count -eq 1) { 'it' } else { 'them' })."
        return
    }

    Write-Step "Giving $(Format-KeyNames $toGiveBack) back to Windows"
    Set-ExplorerHotkeysReleased $toGiveBack $false | Out-Null
    Restart-Explorer
}

function Uninstall-BetterClipboardForAllUsers {
    <#
    .SYNOPSIS
        Removes the copy for every user of the PC: its programs in every session, the startup entry, Start menu shortcut
        and Installed-apps entry for every user, its folder on the PATH of every user, and the folder. Each user's
        history stays in their own profile.
    .DESCRIPTION
        Needs an administrator; without one, it runs itself again as administrator (Invoke-ElevatedUninstall), which is
        how Settings > Apps starts it. The startup entry for every user is handed to the Chocolatey package's copy while
        that one stays installed (everyone can start it too, and the package's own uninstall hands it back the same
        way); an entry or shortcut that starts another existing copy is left alone. Explorer's shortcuts and the
        startup entries in a user's own registry are each user's: only the signed-in user's are given back or cleaned
        up, and only by that user's own run - another user who released Win+V in Settings removes V from Explorer's
        DisabledHotkeys value themselves, and an own entry of theirs for this copy stays behind, starting nothing.
    #>
    if (-not (Test-Elevated)) {
        Invoke-ElevatedUninstall
        return
    }

    $exe = Join-Path $InstallDir $ExeName
    # Read before the folder goes: the certificate that signed this copy for UI access leaves the trusted roots with it.
    $uiAccessSigner = Get-UiAccessSigner $exe
    # Only what runs from this folder: a copy of one user in this session is another install and keeps running.
    $null = Stop-InstalledApp $exe
    $stopped = Stop-AllUsersCopyElsewhere $InstallDir
    if ($stopped -gt 0) {
        Write-Note "Closed BetterClipboard in other users' sessions ($stopped process(es))."
    }

    Write-Step 'Removing the startup entry, shortcut and Installed-apps entry for every user'
    $machineTarget = Get-MachineRunTarget
    $chocolateyCopy = Get-ChocolateyCopy
    if (Test-OtherCopy $machineTarget $InstallDir) {
        Write-Note "Kept the startup entry for every user: it starts the copy at $machineTarget."
    }
    elseif ($machineTarget -and $chocolateyCopy) {
        Set-MachineRunEntry $chocolateyCopy
        Write-Note "Start with Windows for every user now starts the Chocolatey copy ($chocolateyCopy)."
    }
    elseif ($machineTarget) {
        # This copy's entry, or a stale one pointing at a missing file.
        Remove-MachineRunEntry
    }

    $shortcutTarget = Get-ShortcutTarget $AllUsersShortcutPath
    if ($shortcutTarget -and -not (Test-OtherCopy $shortcutTarget $InstallDir)) {
        Remove-Item -LiteralPath $AllUsersShortcutPath -Force -ErrorAction SilentlyContinue
    }

    # Only an entry for this folder: a copy for every user that someone installed elsewhere keeps its own.
    $registered = (Get-MachineValue $MachineUninstallSubKey 'InstallLocation').Trim()
    if (-not $registered -or (Test-SamePath $registered $InstallDir)) {
        Remove-MachineUninstallEntry
    }

    # The folder is about to disappear; a PATH entry for it would leave every user's shells probing a missing directory.
    if (Remove-FromMachinePath $InstallDir) {
        Write-Note "Removed $InstallDir from the PATH of every user."
    }

    if ($script:ForDesktopUser) {
        # This user's own entry for this copy - the app's switch writes one when the entry for every user is off - would
        # point at a deleted program: removed, or handed to the Chocolatey copy while that stays (as the uninstall of a
        # copy of one user does). Other users' own entries are in their own registry, out of this run's reach.
        $ownTarget = Get-RunTarget
        if ($ownTarget -and (Test-SamePath (Split-Path -Parent $ownTarget) $InstallDir)) {
            if ($chocolateyCopy) {
                Set-ItemProperty -Path $RunKeyPath -Name $AppName -Value "`"$chocolateyCopy`" --background" -Type String
                Write-Note "Your own Start with Windows entry now starts the Chocolatey copy ($chocolateyCopy)."
            }
            else {
                Remove-ItemProperty -Path $RunKeyPath -Name $AppName -ErrorAction SilentlyContinue
            }
        }

        # A copy of one user (install.ps1's or Chocolatey's) that stays installed for this user still needs them.
        $ownCopy = (Get-ItemProperty -Path $UninstallKeyPath -ErrorAction SilentlyContinue)
        $ownFolder = if ($ownCopy -and $ownCopy.PSObject.Properties['InstallLocation']) { [string] $ownCopy.InstallLocation } else { '' }
        $otherCopy = if ($ownFolder -and (Test-Path -LiteralPath (Join-Path $ownFolder $ExeName))) { $ownFolder } elseif ($chocolateyCopy) { $chocolateyCopy } else { '' }
        Restore-ExplorerHotkeysForThisUser $otherCopy
    }

    Write-Step "Removing $InstallDir"
    # As in Uninstall-BetterClipboard: the process's own current directory would keep the folder undeletable.
    $neutral = [IO.Path]::GetTempPath()
    Set-Location $neutral
    [Environment]::CurrentDirectory = $neutral
    $state = Read-InstallerState
    if ($state -and $state.PSObject.Properties['installDir'] -and (Test-SamePath ([string] $state.installDir) $InstallDir)) {
        Remove-Item -Path $StatePath -Force -ErrorAction SilentlyContinue
    }

    if (Test-Path $InstallDir) {
        try {
            $stays = @(Remove-ProgramFolder -Path $InstallDir)
            if ($stays.Count -gt 0) { Write-Note "$($stays.Count) file(s) and folder(s) there are not BetterClipboard's and stay." }
        }
        catch {
            Write-Warning "Could not delete $InstallDir ($($_.Exception.Message)). Close any window or console open in that folder and delete it manually."
        }
    }

    if ($uiAccessSigner) {
        try {
            if (Remove-UiAccessCertificate $uiAccessSigner) {
                Write-Note "The certificate that gave it UI access left this PC's trusted root certificates."
            }
        }
        catch {
            Write-Warning "The certificate that gave it UI access could not be taken out of this PC's trusted root certificates ($($_.Exception.Message))."
        }
    }

    if ($RemoveData) {
        Write-Step "Deleting history, settings and logs in $DataDir"
        if (Test-Path $DataDir) { Remove-Item -Path $DataDir -Recurse -Force }
        Remove-TemporaryPictures
        Write-Note "Other users' histories stay in their own %LOCALAPPDATA%\$AppName, and their temporary pictures in their own %TEMP%\$AppName."
    }
    else {
        Write-Note "Each user's history was kept in their own %LOCALAPPDATA%\$AppName."
    }

    Write-Host ''
    Write-Host 'BetterClipboard was uninstalled for every user of this PC.' -ForegroundColor Green
}

# Paths the caller typed are relative to the caller's folder, so they are resolved before the installer moves to the
# temp folder; the data folder override too (tests and dev runs pass relative ones). An empty -InstallDir means the
# default of this run's scope, filled in once the scope is known.
if ($InstallDir) { $InstallDir = Resolve-FileSystemPath $InstallDir }
$DataDir = Resolve-FileSystemPath $DataDir
$StatePath = Join-Path $DataDir 'installer.json'
if ($Package) { $Package = Resolve-FileSystemPath $Package }
if ($ResultPath) { $ResultPath = Resolve-FileSystemPath $ResultPath }
if ($LogPath) { $LogPath = Resolve-FileSystemPath $LogPath }

# Who this run is for (every user, or this account), then the folder that goes with it.
Resolve-InstallScope
if (-not $InstallDir) {
    # This account's copy installed before, wherever that was (Get-RecordedCopy): running the installer again updates it
    # where it is, and -Uninstall removes it.
    $recordedCopy = if ($script:ForAllUsers -or $Update) { '' } else { Get-RecordedCopy }
    $InstallDir = if ($script:ForAllUsers -and (Get-AllUsersCopy)) {
        # The copy for every user that exists already, wherever an administrator put it.
        Get-AllUsersCopy
    }
    elseif ($script:ForAllUsers) {
        Join-Path (Get-ProgramFilesFolder) $AppName
    }
    elseif ($UIAccess -and -not ($recordedCopy -and (Test-UiAccessFolder $recordedCopy))) {
        # Windows grants UI access only in Program Files: this account's copy goes there, and moves there from where it was.
        Join-Path (Get-ProgramFilesFolder) $AppName
    }
    elseif ($recordedCopy) {
        $recordedCopy
    }
    else {
        Join-Path $env:LOCALAPPDATA 'Programs\BetterClipboard'
    }
}

# -LogPath: a run without a window (the app's updater) leaves what it printed in a file. A transcript that cannot be
# started only warns: the install matters more than its log.
$transcribing = $false
if ($LogPath) {
    try {
        [void] [IO.Directory]::CreateDirectory((Split-Path -Parent $LogPath))
        Start-Transcript -LiteralPath $LogPath -Force | Out-Null
        $transcribing = $true
    }
    catch {
        Write-Warning "Nothing is logged to $LogPath ($($_.Exception.Message))."
    }
}

Enter-WorkingFolder
try {
    if ($Uninstall -and $script:ForAllUsers) {
        Uninstall-BetterClipboardForAllUsers
        Write-InstallResult $true ''
    }
    elseif ($Uninstall) {
        Uninstall-BetterClipboard
        # For the Microsoft Store edition, which runs this uninstall without a window and reads the outcome.
        Write-InstallResult $true ''
    }
    else {
        Install-BetterClipboard
        # An update wrote its result before it started the app again; this covers every other run with -ResultPath.
        Write-InstallResult $true ''
    }
}
catch {
    # The report first (the app that asked for this update reads it at its start), then the start this run still owes for
    # what it closed, then the error goes on to the caller.
    Write-InstallResult $false $_.Exception.Message
    $again = Restart-AfterFailure
    if ($again) { Write-Note $again.Trim() }
    if ($transcribing) {
        # PowerShell prints an uncaught error only after the script ended, which is after the transcript stopped.
        Write-Host "Failed: $($_.Exception.Message)"
    }

    throw
}
finally {
    Exit-WorkingFolder
    if ($transcribing) {
        try { Stop-Transcript | Out-Null } catch { }
    }
}
