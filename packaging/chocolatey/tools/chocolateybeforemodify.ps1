<#
.SYNOPSIS
    Chocolatey before-modify script of BetterClipboard: closes the app before an upgrade or an uninstall.

.DESCRIPTION
    Chocolatey runs the INSTALLED version's copy of this script before "choco upgrade" and "choco uninstall".
    An app left running would not block the upgrade - Chocolatey moves the package folder aside, a running exe
    included, and reports success - but the old version would keep running from that backup folder, which then
    cannot be deleted (docs/chocolatey.md section 3.3). So every BetterClipboard.exe started from this package
    is closed first:
      - gracefully with "BetterClipboard.exe --exit" (it saves the copies it has queued) when that cannot reach
        anything else: the command signals the single instance of this Windows session, so it is sent only when
        this package's copy is the only BetterClipboard running in the session;
      - otherwise, or if it is still running after 15 seconds, by stopping the process.
    A copy of this package's program that runs under another account, which only WMI shows an administrator (and
    SYSTEM), is stopped too: left running it would keep the old version from the backup folder.
    Then it writes the state file the next install script reads: "running" when it closed the app in this session
    (the upgrade starts it again), "stopped" otherwise. Its presence also marks the next install as an upgrade.
    And the relaunch file: the users whose copy it closed in another session, or in this one under their own
    account (an upgrade run by SYSTEM, as Intune and RMM agents do, or with an administrator's credentials typed in
    for a standard user), whom the install starts it again for (Start-BetterClipboardForUser). Until 2026-12-07 such
    an upgrade left every one of them without BetterClipboard until they signed in again.

    It never fails the operation: a copy it cannot close (another user's, without administrator rights) or any
    other problem is reported as a warning, and the state file is written regardless.
#>
$ErrorActionPreference = 'Stop'
$toolsDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
. (Join-Path $toolsDir 'helpers.ps1')
$exe = Join-Path (Join-Path $toolsDir $BetterClipboardAppFolderName) 'BetterClipboard.exe'
$state = 'stopped'
# Every copy of this package's program, in every session, with its owner: taken before anything is closed, so the
# relaunch file can name the users whose copy was closed.
$copiesBefore = @(Get-BetterClipboardCopy -Exe $exe)

try {
    $session = (Get-Process -Id $PID).SessionId
    $ours = @(Get-BetterClipboardProcess -Exe $exe)
    # Ids, not objects: two Get-Process calls return different objects for the same process.
    $ourIds = @($ours | ForEach-Object { $_.Id })
    $oursHere = @($ours | Where-Object { $_.SessionId -eq $session })
    $othersHere = @(Get-BetterClipboardProcess | Where-Object { $_.SessionId -eq $session -and $ourIds -notcontains $_.Id })
    if ($oursHere.Count -gt 0) {
        $state = 'running'
    }

    if ($oursHere.Count -gt 0 -and $othersHere.Count -eq 0) {
        Write-Host 'Closing BetterClipboard (it saves queued copies first).'
        try {
            # Piping to Out-Null makes PowerShell wait for the GUI process, which only signals and exits.
            & $exe --exit | Out-Null
        }
        finally {
            $global:LASTEXITCODE = 0
        }

        $deadline = (Get-Date).AddSeconds(15)
        while ((Get-Date) -lt $deadline -and @($ours | Where-Object { -not $_.HasExited }).Count -gt 0) {
            Start-Sleep -Milliseconds 250
        }
    }

    foreach ($process in @($ours | Where-Object { -not $_.HasExited })) {
        try {
            Write-Host "Stopping BetterClipboard (process $($process.Id)): it could not be asked to close without reaching another copy, or did not close in time."
            Stop-Process -Id $process.Id -Force
            $process.WaitForExit(5000) | Out-Null
        }
        catch {
            Write-Warning "BetterClipboard (process $($process.Id), session $($process.SessionId)) could not be closed: $($_.Exception.Message). It keeps running the old version until it exits."
        }
    }

    # Copies Get-Process could not read: another account's, which WMI shows an administrator. The exit signal reaches
    # only this session's instance, so they are stopped; what they had queued but not saved is lost.
    foreach ($copy in @($copiesBefore | Where-Object { $ourIds -notcontains $_.Id })) {
        # Gone meanwhile, or its id taken by another program: nothing to stop.
        $process = Get-Process -Id $copy.Id -ErrorAction SilentlyContinue
        if (-not $process -or $process.ProcessName -ne 'BetterClipboard') {
            continue
        }

        try {
            Write-Host "Stopping BetterClipboard (process $($copy.Id), session $($copy.Session)): it runs under another account."
            Stop-Process -Id $copy.Id -Force
        }
        catch {
            Write-Warning "BetterClipboard (process $($copy.Id), session $($copy.Session)) could not be closed: $($_.Exception.Message). It keeps running the old version until it exits."
            continue
        }

        # Stop-Process returns before the process is gone, and its files stay locked until it is. Waiting on the process
        # itself can be refused for another account's, so the process list is asked instead.
        $deadline = (Get-Date).AddSeconds(5)
        while ((Get-Date) -lt $deadline -and (Get-Process -Id $copy.Id -ErrorAction SilentlyContinue)) {
            Start-Sleep -Milliseconds 250
        }
    }
}
catch {
    Write-Warning "Could not close BetterClipboard before the change: $($_.Exception.Message)"
}

Set-Content -LiteralPath (Join-Path $toolsDir $BetterClipboardStateFileName) -Value $state -Encoding ASCII
Write-BetterClipboardRelaunchFile -Path (Join-Path $toolsDir $BetterClipboardRelaunchFileName) -Before $copiesBefore
