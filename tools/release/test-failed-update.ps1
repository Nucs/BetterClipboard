<#
.SYNOPSIS
    Tests that install.ps1 -Update always leaves the user with a running BetterClipboard: the new version when the update
    works, the one that was there when it fails, wherever the copy is and in whichever PowerShell the installer runs.

.DESCRIPTION
    Until 0.2.16 an update that failed between closing BetterClipboard and swapping its folder left it closed. Two ways to
    get there: a copy directly below a drive (D:\BetterClipboard) in Windows PowerShell 5.1, which the app's update button
    uses, so every click closed BetterClipboard and changed nothing; and a folder the account may not list (both found on
    2026-12-22).

    This runs the installer the way the app does, with a stand-in for BetterClipboard: a small program of the same name
    that runs until another start of it says --exit, and that writes down every start with the version beside it, its
    arguments, and whether the installer's result was there already (the app reads it at its start). So the closing, the
    swap and the start are the real ones, and no BetterClipboard is needed.

    Safe on any PC: only the update mode runs, which closes nothing but what runs from the folder it replaces, and the
    data folder is a scratch one. The copy below a drive uses a free drive letter for a scratch folder (subst), which is
    taken back at the end. tools/release/test-update.ps1 runs the update mode on a real package.

.PARAMETER PowerShell
    The PowerShell the installer runs in: 'powershell' (Windows PowerShell 5.1, the app's first choice), 'pwsh'
    (PowerShell 7, its second), or both, the default.

.PARAMETER Installer
    The installer script under test; install.ps1 of this repository by default.

.EXAMPLE
    pwsh tools/release/test-failed-update.ps1
#>
[CmdletBinding()]
param(
    [ValidateSet('powershell', 'pwsh')]
    [string[]] $PowerShell = @('powershell', 'pwsh'),

    [string] $Installer = ''
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
if (-not $Installer) { $Installer = Join-Path $PSScriptRoot '..\..\install.ps1' }
$Installer = (Resolve-Path -LiteralPath $Installer).Path
$windowsPowerShell = Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
$script:Failures = 0

function Confirm-That([string] $What, [bool] $Condition, [string] $Detail = '') {
    <#
    .SYNOPSIS
        Records one check: prints PASS or FAIL with what was checked, and counts the failures.
    .PARAMETER What
        What must hold, as a statement.
    .PARAMETER Condition
        Whether it holds.
    .PARAMETER Detail
        What was found instead, printed for a failure.
    #>
    if ($Condition) {
        Write-Host "  PASS  $What"
    }
    else {
        $script:Failures++
        Write-Host "  FAIL  $What$(if ($Detail) { " ($Detail)" })" -ForegroundColor Red
    }
}

function New-StandIn([string] $Path) {
    <#
    .SYNOPSIS
        Compiles the program that stands in for BetterClipboard.exe.
    .DESCRIPTION
        By Windows PowerShell, whose Add-Type writes a program that runs by itself on every Windows (PowerShell 7's needs a
        .NET runtime beside it). A Windows program, so no console window shows.
    .PARAMETER Path
        The .exe to write.
    #>
    $source = @'
using System;
using System.IO;
using System.Threading;

static class StandIn
{
    static int Main(string[] args)
    {
        string folder = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        string parent = Path.GetDirectoryName(folder);
        string name = "BC-TEST-" + folder.ToLowerInvariant().Replace('\\', '/');
        if (args.Length > 0 && args[0] == "--exit")
        {
            EventWaitHandle running;
            if (EventWaitHandle.TryOpenExisting(name, out running))
            {
                running.Set();
                running.Dispose();
            }

            return 0;
        }

        bool created;
        using (var exit = new EventWaitHandle(false, EventResetMode.ManualReset, name, out created))
        {
            string version = File.ReadAllText(Path.Combine(folder, "version.txt")).Trim();
            string start = version + " [" + string.Join(" ", args) + "] result:" + File.Exists(Path.Combine(parent, "result.json"));
            File.AppendAllText(Path.Combine(parent, "starts.txt"), start + Environment.NewLine);
            exit.WaitOne(TimeSpan.FromMinutes(3));
        }

        return 0;
    }
}
'@
    $sourcePath = "$Path.cs"
    [IO.File]::WriteAllText($sourcePath, $source)
    $command = "`$ErrorActionPreference = 'Stop'; Add-Type -TypeDefinition ([IO.File]::ReadAllText('$sourcePath')) -OutputAssembly '$Path' -OutputType WindowsApplication"
    $modulePath = $env:PSModulePath
    try {
        # Windows PowerShell must not inherit PowerShell 7's module path, or it does not find Add-Type.
        Remove-Item Env:PSModulePath -ErrorAction SilentlyContinue
        & $windowsPowerShell -NoLogo -NoProfile -NonInteractive -Command $command
        if ($LASTEXITCODE -ne 0) { throw 'The stand-in for BetterClipboard did not compile.' }
    }
    finally {
        $env:PSModulePath = $modulePath
    }
}

function New-Copy([string] $Folder) {
    <#
    .SYNOPSIS
        An installed copy of the "old" version with a file of the user's own in it, and without anything of an earlier case.
    .PARAMETER Folder
        The install folder; its parent takes the result and the list of starts.
    #>
    $parent = Split-Path -Parent $Folder
    foreach ($old in $Folder, "$Folder.new", "$Folder.old", (Join-Path $parent 'starts.txt'), (Join-Path $parent 'result.json')) {
        if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Recurse -Force }
    }

    [void] [IO.Directory]::CreateDirectory($Folder)
    [IO.File]::Copy($standIn, (Join-Path $Folder 'BetterClipboard.exe'))
    [IO.File]::WriteAllText((Join-Path $Folder 'version.txt'), 'old')
    [IO.File]::WriteAllText((Join-Path $Folder 'notes.txt'), 'BC-TEST the user''s own')
    [IO.File]::WriteAllLines((Join-Path $Folder 'BetterClipboard.files.txt'), [string[]] @('# test', 'BetterClipboard.exe', 'version.txt'))
}

function Wait-Start([string] $Folder, [int] $Count) {
    <#
    .SYNOPSIS
        Waits until the stand-in of a folder was started a number of times (10 s at most) and returns the starts.
    .PARAMETER Folder
        The install folder.
    .PARAMETER Count
        How many starts there must be.
    .OUTPUTS
        System.String: every start, joined by ' | '.
    #>
    $path = Join-Path (Split-Path -Parent $Folder) 'starts.txt'
    $deadline = (Get-Date).AddSeconds(10)
    while ($true) {
        $starts = @(if (Test-Path -LiteralPath $path) { try { [IO.File]::ReadAllLines($path) } catch [IO.IOException] { } })
        if ($starts.Count -ge $Count -or (Get-Date) -gt $deadline) { return $starts -join ' | ' }
        Start-Sleep -Milliseconds 100
    }
}

function Start-Copy([string] $Folder) {
    <#
    .SYNOPSIS
        Starts the stand-in of a folder, as the user's BetterClipboard that is running when the update begins.
    .PARAMETER Folder
        The install folder.
    #>
    Start-Process -FilePath (Join-Path $Folder 'BetterClipboard.exe')
    $null = Wait-Start $Folder 1
}

function Stop-Copy([string] $Folder) {
    <#
    .SYNOPSIS
        Ends the stand-ins that run from a folder and waits until they are gone, so the next case can replace their files.
    .PARAMETER Folder
        The install folder.
    #>
    $exe = Join-Path $Folder 'BetterClipboard.exe'
    if (Test-Path -LiteralPath $exe) { Start-Process -FilePath $exe -ArgumentList '--exit' -Wait }
    $deadline = (Get-Date).AddSeconds(10)
    while (@(Get-Process -Name BetterClipboard -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }).Count -gt 0 -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 50
    }
}

function Invoke-Update([string] $Shell, [string] $Folder) {
    <#
    .SYNOPSIS
        Runs the installer on a folder the way the app's updater does, and returns its exit code, output and result.
    .PARAMETER Shell
        'powershell' or 'pwsh'.
    .PARAMETER Folder
        The install folder.
    .OUTPUTS
        PSCustomObject: ExitCode, Output, Ok and Error (the result file's; Ok is $null without one).
    #>
    $resultPath = Join-Path (Split-Path -Parent $Folder) 'result.json'
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = if ($Shell -eq 'pwsh') { (Get-Command pwsh.exe -CommandType Application | Select-Object -First 1).Source } else { $windowsPowerShell }
    $info.Arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$Installer`" -Update -Package `"$zip`" -PackageSha256 `"$hash`" -InstallDir `"$Folder`" -ResultPath `"$resultPath`" -LogPath `"$(Join-Path $data 'logs\update.log')`""
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.WorkingDirectory = [IO.Path]::GetTempPath()
    $info.EnvironmentVariables.Remove('PSModulePath')
    $info.EnvironmentVariables['BETTERCLIPBOARD_DATA_DIR'] = $data
    $process = [System.Diagnostics.Process]::Start($info)
    $errorTask = $process.StandardError.ReadToEndAsync()
    # Only the installer's own end counts: what it starts may keep its output open.
    $outputTask = $process.StandardOutput.ReadToEndAsync()
    if (-not $process.WaitForExit(180000)) {
        $process.Kill()
        throw 'The installer did not finish within 3 minutes.'
    }

    [void] [Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]] @($outputTask, $errorTask), 5000)
    $output = (@($outputTask, $errorTask) | Where-Object { $_.IsCompleted } | ForEach-Object { $_.Result }) -join ''
    $result = if (Test-Path -LiteralPath $resultPath) { Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json } else { $null }
    return [pscustomobject]@{
        ExitCode = $process.ExitCode
        Output   = $output
        Ok       = if ($result) { $result.ok } else { $null }
        Error    = if ($result) { [string] $result.error } else { '' }
    }
}

function Confirm-OldVersion([string] $Folder) {
    <#
    .SYNOPSIS
        Checks that a folder holds the old version as it was, and that nothing of the failed update is left beside it.
    .PARAMETER Folder
        The install folder.
    #>
    $files = @(Get-ChildItem -LiteralPath $Folder -File | ForEach-Object { $_.Name } | Sort-Object) -join ' | '
    Confirm-That 'the version that was there is unchanged' ([IO.File]::ReadAllText((Join-Path $Folder 'version.txt')) -eq 'old' -and $files -like 'BetterClipboard.exe | BetterClipboard.files.txt |*notes.txt | version.txt') $files
    Confirm-That 'nothing of the update is left beside it' (-not (Test-Path -LiteralPath "$Folder.new") -and -not (Test-Path -LiteralPath "$Folder.old"))
}

$scratch = Join-Path ([IO.Path]::GetTempPath()) ('BetterClipboard-failed-update-test-' + [Guid]::NewGuid().ToString('N'))
$data = Join-Path $scratch 'data'
$standIn = Join-Path $scratch 'stand-in.exe'
$zip = Join-Path $scratch 'BetterClipboard-9.9.9-win-x64.zip'
$letter = ''
$folders = @()
try {
    Write-Host "==> A stand-in for BetterClipboard, and a package with it"
    [void] [IO.Directory]::CreateDirectory((Join-Path $data 'logs'))
    New-StandIn $standIn
    $content = Join-Path $scratch 'package'
    [void] [IO.Directory]::CreateDirectory($content)
    [IO.File]::Copy($standIn, (Join-Path $content 'BetterClipboard.exe'))
    [IO.File]::WriteAllText((Join-Path $content 'version.txt'), 'new')
    [IO.File]::Copy($Installer, (Join-Path $content 'install.ps1'))
    Compress-Archive -Path (Join-Path $content '*') -DestinationPath $zip
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash

    # A drive of our own, so that a folder directly below one can be tried without touching a real drive's root.
    [void] [IO.Directory]::CreateDirectory((Join-Path $scratch 'drive'))
    $used = @([IO.DriveInfo]::GetDrives() | ForEach-Object { $_.Name.Substring(0, 1) })
    $letter = [string] (@('Q', 'R', 'S', 'T', 'U', 'V', 'W', 'X', 'Y', 'O', 'N', 'M') | Where-Object { $_ -notin $used } | Select-Object -First 1)
    if (-not $letter) { throw 'No drive letter is free for the test.' }
    subst "${letter}:" (Join-Path $scratch 'drive')
    if ($LASTEXITCODE -ne 0) { throw "subst could not make the drive ${letter}: for the test." }

    # A name with what a path may hold and a script may trip over.
    $inFolder = Join-Path $scratch "apps\Better 'Clip' & %TEMP% $([char] 0xE9)"
    $belowDrive = "${letter}:\BetterClipboard"
    $folders = @($inFolder, $belowDrive)
    foreach ($shell in $PowerShell) {
        foreach ($folder in $folders) {
            $where = if ($folder -eq $belowDrive) { 'a copy directly below a drive' } else { 'a copy in a folder with an odd name' }
            Write-Host "==> $shell, ${where}: an update that works"
            New-Copy $folder
            Start-Copy $folder
            $run = Invoke-Update $shell $folder
            $starts = Wait-Start $folder 2
            Confirm-That 'the installer succeeds and says so' ($run.ExitCode -eq 0 -and $run.Ok -eq $true) "exit code $($run.ExitCode), $($run.Error) $($run.Output)"
            Confirm-That 'the new version is in place, with the user''s own file' ([IO.File]::ReadAllText((Join-Path $folder 'version.txt')) -eq 'new' -and (Test-Path -LiteralPath (Join-Path $folder 'notes.txt')))
            Confirm-That 'it was started once, in the background, after the result was written' ($starts -eq 'old [] result:False | new [--background] result:True') $starts
            Stop-Copy $folder
        }

        # Not a likely one: it stands for every failure between the closing and the swap that nobody thought of.
        Write-Host "==> $shell, a folder this account may not list"
        New-Copy $inFolder
        Start-Copy $inFolder
        $rule = New-Object Security.AccessControl.FileSystemAccessRule([Security.Principal.WindowsIdentity]::GetCurrent().User, 'ListDirectory', 'Deny')
        $acl = Get-Acl -LiteralPath $inFolder
        $acl.AddAccessRule($rule)
        Set-Acl -LiteralPath $inFolder -AclObject $acl
        try {
            $run = Invoke-Update $shell $inFolder
        }
        finally {
            $acl.RemoveAccessRuleAll($rule)
            Set-Acl -LiteralPath $inFolder -AclObject $acl
        }

        $starts = Wait-Start $inFolder 2
        Confirm-That 'the installer fails and says why' ($run.ExitCode -ne 0 -and $run.Ok -eq $false -and $run.Error -like "BetterClipboard could not be put into $inFolder, so it was not updated; the installed version is unchanged. (*") $run.Error
        Confirm-OldVersion $inFolder
        Confirm-That 'it was started again, in the background, after the result was written' ($starts -eq 'old [] result:False | old [--background] result:True') $starts
        Stop-Copy $inFolder

        Write-Host "==> $shell, a file in the copy that another program holds"
        New-Copy $inFolder
        Start-Copy $inFolder
        $held = [IO.File]::Open((Join-Path $inFolder 'notes.txt'), 'Open', 'Read', 'Read')
        try { $run = Invoke-Update $shell $inFolder } finally { $held.Dispose() }
        $starts = Wait-Start $inFolder 2
        Confirm-That 'the installer fails and says why' ($run.ExitCode -ne 0 -and $run.Ok -eq $false -and $run.Error -like '*stayed in use by another program for 10 s, so it was not updated; the installed version is unchanged. Close programs that use that folder*then update again.*') $run.Error
        Confirm-OldVersion $inFolder
        Confirm-That 'it was started again, in the background, after the result was written' ($starts -eq 'old [] result:False | old [--background] result:True') $starts
        Stop-Copy $inFolder

        Write-Host "==> $shell, the same while BetterClipboard does not run"
        New-Copy $inFolder
        $held = [IO.File]::Open((Join-Path $inFolder 'notes.txt'), 'Open', 'Read', 'Read')
        try { $run = Invoke-Update $shell $inFolder } finally { $held.Dispose() }
        Confirm-That 'the installer fails and says why' ($run.ExitCode -ne 0 -and $run.Error -like '*stayed in use by another program*') $run.Error
        Confirm-OldVersion $inFolder
        Confirm-That 'nothing was started' (-not (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $inFolder) 'starts.txt')))
    }
}
finally {
    foreach ($folder in $folders) { Stop-Copy $folder }
    if ($letter) { subst "${letter}:" /D }
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:Failures -gt 0) {
    throw "$script:Failures check(s) failed."
}

Write-Host ''
Write-Host 'An update leaves a running BetterClipboard, whether it works or not.' -ForegroundColor Green
