<#
.SYNOPSIS
    Chocolatey install script of BetterClipboard: extracts the release archive for this PC and sets it up.

.DESCRIPTION
    Runs on "choco install" and, from the NEW version, on "choco upgrade" (after the installed version's
    chocolateyBeforeModify.ps1 closed the app). Steps:
      1. Refuses a Windows older than 10 version 2004 (build 19041), the app's minimum: Chocolatey asks packages
         to fail rather than warn, because a warning still reports the software as installed.
      2. Extracts the 7-Zip archive for the OS architecture into tools\app. Chocolatey's helpers would treat ARM64
         as 32-bit (Get-OSArchitectureWidth), so the archive is chosen here and passed as the only file.
      3. Marks the executables for Chocolatey's shims: a GUI shim for BetterClipboard.exe, a console shim for
         bclip.exe, none for the runtime's helpers (createdump.exe, RestartAgent.exe, ...).
      4. Fresh install only: the Start menu shortcut and the "Start with Windows" entry. An upgrade leaves both as
         the user left them (they point at the same exe path in every version). The entry is the user's own when the
         signed-in user installs; when someone else does - SYSTEM (Intune, an RMM agent), an administrator whose
         credentials were typed in for a standard user - or with /AllUsersStartup, it is the entry for every user of
         the PC, which each user can turn off for themselves in BetterClipboard's Settings.
      5. Starts the app again for every user whose copy the installed version's before-modify closed in another
         session, or in this one under their own account (an upgrade run by SYSTEM, as Intune and RMM agents do, or
         with an administrator's credentials typed in for a standard user): in the tray, as that user and in their
         session (Start-BetterClipboardForUser), from the relaunch file before-modify wrote. An upgrade from a version
         whose before-modify writes no such file (before 2026-12-07) has none, and those users start it themselves.
      6. Starts the app as the signed-in user: on a fresh install with a plain start (Settings opens, as with
         install.ps1), after an upgrade into the tray, and only if it was running before.

    Package parameters (choco install betterclipboard --params "'/NoStartup /NoShortcut'"):
      /NoStartup        no "Start with Windows" entry
      /AllUsersStartup  start BetterClipboard at every user's sign-in (the entry for every user), also when the
                        signed-in user installs it; chosen by itself when SYSTEM or another account installs it
      /NoShortcut       no Start menu shortcut
      /NoLaunch         do not start the app, for anyone (steps 5 and 6)
    The design and every verified Chocolatey behavior behind it: docs/chocolatey.md.
#>
$ErrorActionPreference = 'Stop'
$toolsDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
. (Join-Path $toolsDir 'helpers.ps1')
$appDir = Join-Path $toolsDir $BetterClipboardAppFolderName
$exe = Join-Path $appDir 'BetterClipboard.exe'
$pp = Get-PackageParameters

$build = [Environment]::OSVersion.Version.Build
if ($build -lt 19041) {
    throw "BetterClipboard needs Windows 10 version 2004 (build 19041) or later; this PC runs build $build."
}

# The real OS, even from an emulated x64 process on ARM64 (where PROCESSOR_ARCHITECTURE says AMD64). The
# variables are the fallback for a .NET Framework older than 4.7.1, which lacks RuntimeInformation.
try {
    $os = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
}
catch {
    $os = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
}

$arch = switch -Regex ($os) {
    '^(X64|AMD64)$' { 'x64' }
    '^(Arm64|ARM64)$' { 'arm64' }
    default { throw "BetterClipboard runs on 64-bit Windows on x64 or ARM64; this PC reports '$os'." }
}

if ($env:ChocolateyForceX86 -eq 'true') {
    Write-Warning 'BetterClipboard has no 32-bit build: --x86 is ignored and the 64-bit build is installed.'
}

$archive = @(Get-ChildItem -Path $toolsDir -Filter "BetterClipboard-*-win-$arch.7z")
if ($archive.Count -ne 1) {
    throw "This package carries no BetterClipboard archive for $arch (found $($archive.Count))."
}

# Written by the installed version's before-modify: present = this is an upgrade; "running" = restart the app.
$statePath = Join-Path $toolsDir $BetterClipboardStateFileName
$state = if (Test-Path -LiteralPath $statePath) { (Get-Content -LiteralPath $statePath -Raw).Trim() } else { '' }
Remove-Item -LiteralPath $statePath -Force -ErrorAction SilentlyContinue
$isUpgrade = [bool] $state -or [bool] $env:ChocolateyPreviousPackageVersion

# Also written by before-modify: the users whose copy it closed in another session, or in this one under their own
# account, who get it back at the end of this script.
$relaunchPath = Join-Path $toolsDir $BetterClipboardRelaunchFileName
$relaunchFor = @(Read-BetterClipboardRelaunchFile $relaunchPath)
Remove-Item -LiteralPath $relaunchPath -Force -ErrorAction SilentlyContinue

# The only file given, so the helper uses it on every architecture (passing it as the 64-bit file fails on ARM64).
Get-ChocolateyUnzip -FileFullPath $archive[0].FullName -Destination $appDir -PackageName $env:ChocolateyPackageName | Out-Null
# Both archives also stay inside the .nupkg Chocolatey keeps, so the extracted copies only cost disk space.
Remove-Item -Path (Join-Path $toolsDir '*.7z') -Force

# Chocolatey shims every .exe under the package folder; it does not detect GUI apps, and the runtime's helper
# executables have no business on the machine PATH (where another package's createdump.exe would collide).
New-Item -ItemType File -Force -Path "$exe.gui" | Out-Null
Get-ChildItem -Path $appDir -Filter *.exe -Recurse |
    Where-Object { $_.Name -ne 'BetterClipboard.exe' -and $_.Name -ne 'bclip.exe' } |
    ForEach-Object { New-Item -ItemType File -Force -Path "$($_.FullName).ignore" | Out-Null }

# The release zip's per-user installer; here Chocolatey installs, upgrades and uninstalls.
Remove-Item -LiteralPath (Join-Path $appDir 'install.ps1') -Force -ErrorAction SilentlyContinue

$me = [Security.Principal.WindowsIdentity]::GetCurrent()
$isDesktopUser = Test-BetterClipboardDesktopUser
# Someone else's Explorer in this session: an administrator's credentials were typed in for a standard user.
$foreignDesktop = (-not $isDesktopUser) -and [bool] (Get-BetterClipboardDesktopSid)

if (-not $isUpgrade -and -not $pp.NoShortcut) {
    # Elevated (the usual Chocolatey install): every user's Start menu; otherwise this user's own - where
    # install.ps1 keeps its shortcut under the same name, which is not taken over.
    $programs = if (Test-ProcessAdminRights) { [Environment]::GetFolderPath('CommonPrograms') } else { [Environment]::GetFolderPath('Programs') }
    $link = Join-Path $programs $BetterClipboardShortcutName
    $current = Get-BetterClipboardShortcutTarget $link
    if (Test-BetterClipboardOtherCopy $current $appDir) {
        Write-Host "Start menu shortcut not created: '$link' already opens another copy of BetterClipboard ($current)."
    }
    else {
        Install-ChocolateyShortcut -ShortcutFilePath $link -TargetPath $exe -WorkingDirectory $appDir -IconLocation $exe `
            -Description 'Persistent, searchable clipboard history (Win+V)'
    }
}

if (-not $isUpgrade -and -not $pp.NoStartup) {
    $current = Get-BetterClipboardRunTarget
    if ($pp.AllUsersStartup -or $me.IsSystem -or $foreignDesktop) {
        # Not the signed-in user's own install: HKCU here is SYSTEM's or the administrator's, and an entry there would
        # never start the app for anyone who uses this PC. The entry for every user starts it at each user's sign-in,
        # and a user who has an entry of their own or turns it off in Settings is left alone (--all-users-startup).
        $currentForEveryone = Get-BetterClipboardMachineRunTarget
        if (-not (Test-ProcessAdminRights)) {
            Write-Warning 'Not set to start for every user: that needs administrator rights. Each user can turn it on in BetterClipboard''s Settings.'
        }
        elseif (Test-BetterClipboardOtherCopy $currentForEveryone $appDir) {
            # One value for every user: taking it over would leave no copy starting once this package is uninstalled.
            Write-Host "'Start with Windows' for every user stays with the other copy of BetterClipboard ($currentForEveryone)."
        }
        else {
            try {
                Set-BetterClipboardMachineRunEntry -Exe $exe
                Write-Host 'BetterClipboard starts when any user of this PC signs in; each of them can turn that off in its Settings.'
            }
            catch {
                Write-Warning "Not set to start for every user: $($_.Exception.Message)"
            }
        }
    }
    elseif (Test-BetterClipboardOtherCopy $current $appDir) {
        # One value for both copies: taking it over would leave no copy starting once this package is uninstalled.
        Write-Host "'Start with Windows' stays with the other copy of BetterClipboard ($current); both use the same history."
    }
    else {
        # Only create the Run key when it is missing: New-Item -Force on an existing registry key deletes it with every
        # value in it and creates it empty, which would erase every other app's "start with Windows" entry.
        if (-not (Test-Path -LiteralPath $BetterClipboardRunKey)) {
            New-Item -Path $BetterClipboardRunKey -Force | Out-Null
        }

        Set-ItemProperty -Path $BetterClipboardRunKey -Name $BetterClipboardRunValue -Value "`"$exe`" --background" -Type String
    }
}

$otherCopy = Get-BetterClipboardOtherInstall
if ($otherCopy) {
    Write-Warning "BetterClipboard is also installed with install.ps1 at '$otherCopy'. Both use the same history; to keep only this copy, uninstall that one in Settings > Apps > Installed apps."
}

$allUsersCopy = Get-BetterClipboardAllUsersInstall
if ($allUsersCopy) {
    Write-Warning "BetterClipboard is also installed for every user with install.ps1 at '$allUsersCopy'. Each user's history is shared by both copies; to keep only this copy, uninstall that one in Settings > Apps > Installed apps."
}

# Every user whose copy before-modify closed elsewhere gets it back now, in the notification area as it ran, in their own
# session and as themselves (Start-BetterClipboardForUser); /NoLaunch asks for no start at all.
$relaunched = 0
if (-not $pp.NoLaunch) {
    foreach ($sid in $relaunchFor) {
        $account = $sid
        try {
            $account = (New-Object Security.Principal.SecurityIdentifier $sid).Translate([Security.Principal.NTAccount]).Value
        }
        catch {
            # An account Windows cannot name (a deleted domain account) is named by its SID.
            $account = $sid
        }

        if (@(Get-BetterClipboardCopy -Exe $exe | Where-Object { $_.Sid -eq $sid }).Count -gt 0) {
            Write-Host "BetterClipboard runs again for $account already."
            continue
        }

        Write-Host "Starting BetterClipboard again for $account, whose copy was closed for this change."
        $problem = Start-BetterClipboardForUser -Exe $exe -Sid $sid
        if ($problem) {
            Write-Warning "BetterClipboard was not started again for $account ($problem). It starts at their next sign-in, or from the Start menu."
        }
        else {
            $relaunched++
        }
    }
}

if (-not $pp.NoLaunch -and (-not $isUpgrade -or $state -eq 'running')) {
    if (-not $isDesktopUser) {
        # "At the next sign-in" only when an entry starts this copy: this account's own (the remote shell of the user
        # who installs), or the one for every user, which an install as SYSTEM or for another user's desktop writes.
        $atSignIn = [string]::Equals((Get-BetterClipboardRunTarget), $exe, [StringComparison]::OrdinalIgnoreCase) -or
            [string]::Equals((Get-BetterClipboardMachineRunTarget), $exe, [StringComparison]::OrdinalIgnoreCase)
        $next = if ($atSignIn) { 'It starts at the next sign-in, or from the Start menu.' } else { 'Start it from the Start menu.' }
        if ($relaunched -gt 0) {
            # The same two cases as $next, worded to finish this sentence.
            $rest = if ($atSignIn) { 'for anyone else it starts at the next sign-in, or from the Start menu' } else { 'anyone else starts it from the Start menu' }
            Write-Host "BetterClipboard was started again for the $relaunched user(s) whose copy was closed; $rest."
        }
        else {
            Write-Host "BetterClipboard was not started: this install does not run as the signed-in user. $next"
        }
    }
    elseif (@(Get-BetterClipboardProcess | Where-Object { $_.SessionId -eq (Get-Process -Id $PID).SessionId }).Count -gt 0) {
        # Another copy (install.ps1's) holds the session's single-instance lock: a start would only open its window.
        Write-Host 'BetterClipboard was not started: another copy of it is already running.'
    }
    else {
        $arguments = if ($isUpgrade) { '--background' } else { '' }
        if (-not (Start-BetterClipboardAsDesktopUser -Exe $exe -Arguments $arguments)) {
            Write-Warning 'BetterClipboard did not start within 10 seconds; start it from the Start menu.'
        }
    }
}

# The shortcuts in the settings the app reads (shared with an install.ps1 copy, which can set others than Win+V), and
# "while it runs": an install as SYSTEM or for another user's desktop starts nothing.
$configured = Get-BetterClipboardConfiguredHotkeys
$press = if ($null -ne $configured) { @($configured) -join ' or ' } else { 'your BetterClipboard shortcut' }
Write-Host "BetterClipboard is installed in $appDir. While it runs, $press opens it; your history is kept in %LOCALAPPDATA%\BetterClipboard."
