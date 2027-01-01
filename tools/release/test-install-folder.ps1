<#
.SYNOPSIS
    Tests that install.ps1 never deletes a file that is not BetterClipboard's: which folder it accepts, which files it takes
    for its own, and what becomes of everything else in an update, a move and an uninstall. And that it gives back the
    BetterClipboard it closed when it fails.

.DESCRIPTION
    Until 0.2.15 the installer took the whole folder for its own. Installing into a folder that held other files renamed it
    and deleted it with everything in it, and so did every later update and the uninstall with files added since (found and
    reproduced on 2026-12-22).

    This script takes the functions that decide about files out of install.ps1 (with the constants they use), and those that
    make its shortcuts, and runs them on folders it makes under the temp folder. Nothing is installed, no registry value and no
    other folder is touched, so it is safe on any PC. CI runs it in Windows PowerShell 5.1 and in PowerShell 7: the installer must work in both.
    tools/release/test-update.ps1 covers the same in a whole update.

.EXAMPLE
    pwsh tools/release/test-install-folder.ps1
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools/release/test-install-folder.ps1
#>
[CmdletBinding()]
param()

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
$installer = Join-Path $PSScriptRoot '..\..\install.ps1'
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

function Get-Refusal([scriptblock] $Block) {
    <#
    .SYNOPSIS
        Runs a block and returns the message of the error it throws, or '' when it throws none.
    .PARAMETER Block
        What to run.
    .OUTPUTS
        System.String.
    #>
    try {
        & $Block | Out-Null
        return ''
    }
    catch {
        return $_.Exception.Message
    }
}

function New-Files([string] $Folder, [string[]] $Files) {
    <#
    .SYNOPSIS
        Makes files with their own relative path as their content, so a moved one can be told from any other.
    .PARAMETER Folder
        The folder; made when missing.
    .PARAMETER Files
        Relative paths.
    #>
    [void] [IO.Directory]::CreateDirectory($Folder)
    foreach ($file in $Files) {
        $path = Join-Path $Folder $file
        [void] [IO.Directory]::CreateDirectory((Split-Path -Parent $path))
        [IO.File]::WriteAllText($path, $file)
    }
}

function Get-Listing([string] $Folder) {
    <#
    .SYNOPSIS
        Every file below a folder as one sorted text of relative paths, without following links.
    .PARAMETER Folder
        The folder.
    .OUTPUTS
        System.String: '' for an empty or missing folder.
    #>
    if (-not (Test-Path -LiteralPath $Folder)) { return '' }
    $prefix = $Folder.TrimEnd('\').Length + 1
    $found = New-Object System.Collections.ArrayList
    $pending = New-Object System.Collections.Queue
    $pending.Enqueue($Folder)
    while ($pending.Count -gt 0) {
        foreach ($item in @(Get-ChildItem -LiteralPath $pending.Dequeue() -Force)) {
            if ($item.PSIsContainer -and -not ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { $pending.Enqueue($item.FullName) }
            else { [void] $found.Add($item.FullName.Substring($prefix)) }
        }
    }

    return (@($found) | Sort-Object) -join ' | '
}

# The functions under test and what they use, out of the script: running it whole would install BetterClipboard.
$parseErrors = $null
$tokens = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile((Resolve-Path $installer).Path, [ref] $tokens, [ref] $parseErrors)
if ($parseErrors.Count -gt 0) { throw "install.ps1 does not parse: $($parseErrors[0].Message)" }
$wanted = 'Write-Step', 'Write-Note', 'Test-SamePath', 'Get-ProgramFilesFolder', 'Test-UiAccessFolder', 'Rename-WithRetry', 'Get-ZipFiles', 'Get-OwnFiles', 'Get-OtherItems',
    'Move-OtherItems', 'Remove-ProgramFolder', 'Test-ProgramFolder', 'Confirm-InstallFolder', 'Clear-SwapNames', 'Restore-OtherItems', 'Write-FileList', 'Remove-Leftover', 'Remove-StaleLeftovers',
    'Write-InstallResult', 'Switch-ToNewVersion', 'Undo-FailedSwap', 'Restart-AfterFailure', 'Get-ProgramToRestart', 'Get-UninstallShell',
    'Initialize-ShortcutFile', 'Save-Shortcut', 'Get-ShortcutTarget', 'Read-InstallerState', 'Test-Reinstall'
$constants = 'AppName', 'ExeName', 'FileListName', 'OwnFilePattern', 'OwnFolderPattern'
$parts = @($ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -in $wanted }, $false) | ForEach-Object { $_.Extent.Text })
if ($parts.Count -ne $wanted.Count) { throw "Found $($parts.Count) of the $($wanted.Count) functions to test in install.ps1." }
$assignments = @($ast.EndBlock.Statements | Where-Object { $_ -is [System.Management.Automation.Language.AssignmentStatementAst] -and $_.Left.Extent.Text.TrimStart('$') -in $constants } | ForEach-Object { $_.Extent.Text })
if ($assignments.Count -ne $constants.Count) { throw "Found $($assignments.Count) of the $($constants.Count) constants to test in install.ps1." }
. ([scriptblock]::Create(($assignments + $parts) -join "`n`n"))

# What the script's own start sets, as for an install by hand of the signed-in user.
$script:ForAllUsers = $false
$script:ForDesktopUser = $true
$script:CopiesBeforeClosing = @()
$script:ToRestart = $null
$script:NewVersionInPlace = $false
$script:ResultWritten = $false
$script:ResultVersion = '9.9.9'
$ResultPath = ''
$Update = $false
$NoLaunch = $false

# Nothing is started and nobody's programs are looked at: these four stand in for the script's own.
$script:Started = @()
$script:RunningNow = @()
$script:OtherUsersStarted = 0

function Start-AppAfterUpdate([string] $Exe) {
    <#
    .SYNOPSIS
        Notes what an update would start again.
    .PARAMETER Exe
        The program.
    #>
    $script:Started += "background: $Exe"
}

function Start-AppUnelevated([string] $Exe) {
    <#
    .SYNOPSIS
        Notes what an install would start again.
    .PARAMETER Exe
        The program.
    #>
    $script:Started += "plain: $Exe"
}

function Get-RunningCopies {
    <#
    .SYNOPSIS
        The copies a test says are running at this moment.
    .OUTPUTS
        PSCustomObject (New-RunningCopy).
    #>
    return @($script:RunningNow)
}

function Restart-ClosedCopies([object[]] $Before, [string] $Exe) {
    <#
    .SYNOPSIS
        The number of other users a test says a copy was started again for.
    .PARAMETER Before
        Not looked at.
    .PARAMETER Exe
        Not looked at.
    .OUTPUTS
        System.Int32.
    #>
    return $script:OtherUsersStarted
}

# A small release: a program, a library, a language and a picture, and the lists .NET writes.
$package = 'Assets\BetterClipboard.ico', 'BetterClipboard.deps.json', 'BetterClipboard.dll', 'BetterClipboard.exe', 'LICENSE', 'de-DE\Microsoft.ui.xaml.dll.mui', 'install.ps1', 'new.dll'
$oldDependencies = '{ "targets": { ".NETCoreApp,Version=v10.0/win-x64": { "Some.Package/1.0.0": { "runtime": { "lib/net10.0/dropped.dll": { } }, "native": { "runtimes/win-x64/native/shared.dll": { } }, "resources": { "lib/net10.0/de/dropped.resources.dll": { "locale": "de" } } } } } }'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('BetterClipboard-folder-test-' + [Guid]::NewGuid().ToString('N'))

function New-OldCopy([string] $Folder) {
    <#
    .SYNOPSIS
        Makes a copy as an installer up to 0.2.15 left it: without a list of its files, and with files the next release
        no longer has, which only its own deps.json names. And with pictures of the What's new window, as a zip somebody
        extracted by hand has them, also without a list.
    .PARAMETER Folder
        The folder.
    #>
    New-Files $Folder @(@($package | Where-Object { $_ -ne 'new.dll' }) + 'dropped.dll', 'shared.dll', 'de\dropped.resources.dll', 'Microsoft.Something.winmd',
        'Assets\WhatsNew\0.2.14\back-before.png', 'Assets\WhatsNew\0.2.17\drop-card.zh-Hans.png', 'Assets\WhatsNew\0.2.17\several-1.zh-Hans.over.png')
    [IO.File]::WriteAllText((Join-Path $Folder 'BetterClipboard.deps.json'), $oldDependencies)
}

function Invoke-Swap([string[]] $PackageFiles) {
    <#
    .SYNOPSIS
        What Install-BetterClipboard does between extracting the package and starting the new version, in the same order.
    .PARAMETER PackageFiles
        The files of the "package".
    #>
    $staging = "$InstallDir.new"
    $previous = "$InstallDir.old"
    Clear-SwapNames -Staging $staging -Previous $previous -PackageFiles $PackageFiles
    New-Files $staging $PackageFiles
    $files = @(Write-FileList $staging)
    Switch-ToNewVersion -Staging $staging -Previous $previous -PackageFiles $files
}

function New-RunningCopy([string] $Path, [int] $Id = 11, [string] $Sid = '', [int] $Session = -1) {
    <#
    .SYNOPSIS
        A running BetterClipboard as Get-RunningCopies describes one; by default this account's, in this session.
    .PARAMETER Path
        Its program.
    .PARAMETER Id
        Its process id.
    .PARAMETER Sid
        Its account.
    .PARAMETER Session
        Its Windows session.
    .OUTPUTS
        PSCustomObject.
    #>
    [pscustomobject]@{
        Id      = $Id
        Session = if ($Session -ge 0) { $Session } else { (Get-Process -Id $PID).SessionId }
        Started = [datetime] '2026-12-22 10:00'
        Path    = $Path
        Sid     = if ($Sid) { $Sid } else { [Security.Principal.WindowsIdentity]::GetCurrent().User.Value }
    }
}

function Get-FailedRun([object[]] $Before, [object[]] $Now = @(), [scriptblock] $Run = $null) {
    <#
    .SYNOPSIS
        Lets a run fail that closed BetterClipboard first, and returns its message and what it started again.
    .PARAMETER Before
        The copies that ran before it (New-RunningCopy).
    .PARAMETER Now
        The copies that run at the time of the failure.
    .PARAMETER Run
        What fails; by default a swap whose folder another program holds, without the 10 seconds of trying.
    .OUTPUTS
        System.String: "<message> => <starts>".
    #>
    $script:CopiesBeforeClosing = $Before
    $script:RunningNow = $Now
    $script:Started = @()
    $script:NewVersionInPlace = $false
    $script:ToRestart = [pscustomobject]@{ WasRunning = $true; Exe = (Join-Path $InstallDir $ExeName) }
    if (-not $Run) {
        $Run = {
            # In this block's scope only: what the installer calls from here on finds this one first.
            Set-Item function:local:Rename-WithRetry { throw 'BC-TEST held.' }
            Switch-ToNewVersion -Staging "$InstallDir.new" -Previous "$InstallDir.old" -PackageFiles $package
        }
    }

    return "$(Get-Refusal $Run) => $($script:Started -join ', ')"
}

$installed = ((@($package) + $FileListName) | Sort-Object) -join ' | '
try {
    [void] [IO.Directory]::CreateDirectory($scratch)
    Write-Host "==> PowerShell $($PSVersionTable.PSVersion)"
    Write-Host '==> 1. Which folders it accepts'
    $InstallDir = Join-Path $scratch 'tools'
    Confirm-That 'a folder that does not exist' ((Get-Refusal { Confirm-InstallFolder $InstallDir }) -eq '')
    [void] [IO.Directory]::CreateDirectory($InstallDir)
    Confirm-That 'an empty folder' ((Get-Refusal { Confirm-InstallFolder $InstallDir }) -eq '')
    New-Files $InstallDir @('desktop.ini')
    Confirm-That 'a folder with nothing but Explorer''s desktop.ini' ((Get-Refusal { Confirm-InstallFolder $InstallDir }) -eq '')
    New-Files $InstallDir @('notes.txt')
    $refusal = Get-Refusal { Confirm-InstallFolder $InstallDir }
    Confirm-That 'not a folder with somebody else''s file, and the message names one that works' ($refusal -like "*holds other files*-InstallDir `"$InstallDir\BetterClipboard`"*Nothing was changed.") $refusal
    Confirm-That 'and the file is still there' ((Get-Listing $InstallDir) -eq 'desktop.ini | notes.txt') (Get-Listing $InstallDir)
    $InstallDir = Join-Path $scratch 'license'
    New-Files $InstallDir @('LICENSE')
    Confirm-That 'not a folder with a lone LICENSE, which may be anybody''s' ((Get-Refusal { Confirm-InstallFolder $InstallDir }) -ne '')
    $InstallDir = Join-Path $scratch 'folders'
    [void] [IO.Directory]::CreateDirectory((Join-Path $InstallDir 'empty folder'))
    Confirm-That 'not a folder with somebody else''s empty folder' ((Get-Refusal { Confirm-InstallFolder $InstallDir }) -ne '')
    $InstallDir = Join-Path $scratch 'rest'
    New-Files $InstallDir @('DWriteCore.dll', 'Microsoft.ui.xaml.dll')
    Confirm-That 'what an uninstall could not delete, because a program had it open' ((Get-Refusal { Confirm-InstallFolder $InstallDir }) -eq '')
    $InstallDir = Join-Path $scratch 'copy'
    New-OldCopy $InstallDir
    New-Files $InstallDir @('notes.txt')
    Confirm-That 'a folder with a BetterClipboard in it, whatever else is there' ((Get-Refusal { Confirm-InstallFolder $InstallDir }) -eq '')
    Confirm-That 'not a file' ((Get-Refusal { Confirm-InstallFolder (Join-Path $InstallDir 'notes.txt') }) -ne '')
    $root = [IO.Path]::GetPathRoot($scratch)
    $refusal = Get-Refusal { Confirm-InstallFolder $root }
    Confirm-That 'not a whole drive, and the message names a folder on it' ($refusal -like "*whole drive*-InstallDir `"$($root)BetterClipboard`"*") $refusal
    Confirm-That 'a folder directly below a drive, as that message proposes' ((Get-Refusal { Confirm-InstallFolder "$($root)BC-TEST-$([Guid]::NewGuid().ToString('N'))" }) -eq '')

    Write-Host '==> 2. An update of a copy from before the list: everything of somebody else''s stays, everything of the old version goes'
    $InstallDir = Join-Path $scratch 'old copy'
    New-OldCopy $InstallDir
    $outside = Join-Path $scratch 'outside'
    New-Files $outside @('behind a link.txt')
    New-Files $InstallDir @('notes.txt', 'Assets\my picture.png', 'Assets\WhatsNew\mine\photo.png', 'my tool\tool.exe', 'my tool\data\deep.txt', 'my tool\BetterClipboard.dll', '.hidden')
    [IO.File]::SetAttributes((Join-Path $InstallDir '.hidden'), [IO.FileAttributes]::Hidden)
    [void] [IO.Directory]::CreateDirectory((Join-Path $InstallDir 'my empty folder'))
    [void] (New-Item -ItemType Junction -Path (Join-Path $InstallDir 'link') -Target $outside)
    Invoke-Swap $package
    $expected = ((@($package) + $FileListName + 'notes.txt', 'Assets\my picture.png', 'Assets\WhatsNew\mine\photo.png', 'my tool\tool.exe', 'my tool\data\deep.txt', 'my tool\BetterClipboard.dll', '.hidden', 'link') | Sort-Object) -join ' | '
    Confirm-That 'the folder holds the new version and what was somebody else''s' ((Get-Listing $InstallDir) -eq $expected) (Get-Listing $InstallDir)
    Confirm-That 'the files kept their content' ([IO.File]::ReadAllText((Join-Path $InstallDir 'my tool\data\deep.txt')) -eq 'my tool\data\deep.txt')
    Confirm-That 'an empty folder stays too' (Test-Path -LiteralPath (Join-Path $InstallDir 'my empty folder'))
    Confirm-That 'what is behind a link was not touched' ((Get-Listing $outside) -eq 'behind a link.txt') (Get-Listing $outside)
    Confirm-That 'nothing is left next to it' (-not (Test-Path -LiteralPath "$InstallDir.old") -and -not (Test-Path -LiteralPath "$InstallDir.new"))

    Write-Host '==> 3. An update of a copy with the list goes by the list alone'
    New-Files $InstallDir @('Microsoft.Mine.dll', 'BetterClipboard.mine.txt', 'fr\Microsoft.ui.xaml.mine.mui')
    $next = @($package | Where-Object { $_ -ne 'new.dll' }) + 'later\file.bin', 'notes.txt'
    Invoke-Swap $next
    $listing = Get-Listing $InstallDir
    Confirm-That 'files only named like BetterClipboard''s stay' (($listing -split ' \| ') -contains 'Microsoft.Mine.dll' -and ($listing -split ' \| ') -contains 'BetterClipboard.mine.txt' -and ($listing -split ' \| ') -contains 'fr\Microsoft.ui.xaml.mine.mui') $listing
    Confirm-That 'a file this release no longer has is gone' (($listing -split ' \| ') -notcontains 'new.dll') $listing
    $renamed = @($listing -split ' \| ' | Where-Object { $_ -like 'notes.txt.kept-*' })
    Confirm-That 'a file of yours whose name the release now uses is kept under another name' ($renamed.Count -eq 1 -and [IO.File]::ReadAllText((Join-Path $InstallDir $renamed[0])) -eq 'notes.txt') $listing
    Invoke-Swap $package
    Confirm-That 'a folder a release brought goes with the release' (-not (Test-Path -LiteralPath (Join-Path $InstallDir 'later'))) (Get-Listing $InstallDir)

    Write-Host '==> 4. An uninstall, or the folder of a copy that moved'
    $stays = @(Remove-ProgramFolder -Path $InstallDir)
    $listing = Get-Listing $InstallDir
    Confirm-That 'only what is not BetterClipboard''s is left' (($listing -split ' \| ') -notcontains 'BetterClipboard.exe' -and ($listing -split ' \| ') -notcontains $FileListName -and ($listing -split ' \| ') -contains 'my tool\tool.exe' -and -not (Test-Path -LiteralPath (Join-Path $InstallDir 'de-DE'))) $listing
    Confirm-That 'and is what it names' ($stays -contains 'my tool' -and $stays -contains 'Assets\my picture.png' -and $stays -contains 'link') ($stays -join ', ')
    Confirm-That 'what is behind a link was not touched' ((Get-Listing $outside) -eq 'behind a link.txt') (Get-Listing $outside)
    $InstallDir = Join-Path $scratch 'plain copy'
    New-OldCopy $InstallDir
    Confirm-That 'a folder with nothing else in it goes as a whole' (@(Remove-ProgramFolder -Path $InstallDir).Count -eq 0 -and -not (Test-Path -LiteralPath $InstallDir))

    Write-Host '==> 5. A run that was cut short loses nobody''s files'
    $InstallDir = Join-Path $scratch 'interrupted'
    New-OldCopy "$InstallDir.old"
    New-Files "$InstallDir.old" @('notes.txt')
    New-Files "$InstallDir.new" @('Assets\BetterClipboard.ico', 'new.dll')
    Invoke-Swap $package
    Confirm-That 'stopped between the two renames' ((Get-Listing $InstallDir) -eq (((@($package) + $FileListName + 'notes.txt') | Sort-Object) -join ' | ')) (Get-Listing $InstallDir)
    New-OldCopy "$InstallDir.old"
    New-Files "$InstallDir.old" @('more notes.txt', 'my tool\tool.exe')
    Invoke-Swap $package
    Confirm-That 'stopped before the other files had been moved over' ((Get-Listing $InstallDir) -eq (((@($package) + $FileListName + 'notes.txt', 'more notes.txt', 'my tool\tool.exe') | Sort-Object) -join ' | ')) (Get-Listing $InstallDir)
    New-Files "$InstallDir.old" @('a folder of somebody else.txt')
    $refusal = Get-Refusal { Invoke-Swap $package }
    Confirm-That 'a folder of that name that is not from an install stops it' ($refusal -like '*interrupted.old is in the way*' -and (Test-Path -LiteralPath (Join-Path "$InstallDir.old" 'a folder of somebody else.txt'))) $refusal
    Remove-Item -LiteralPath "$InstallDir.old" -Recurse -Force
    New-OldCopy "$InstallDir.old-stale-20260101000000"
    New-Files "$InstallDir.old-stale-20260101000000" @('set aside with it.txt')
    Remove-StaleLeftovers
    Confirm-That 'a folder an older installer set aside loses BetterClipboard''s files only' ((Get-Listing "$InstallDir.old-stale-20260101000000") -eq 'set aside with it.txt') (Get-Listing "$InstallDir.old-stale-20260101000000")

    Write-Host '==> 6. What cannot stay in the folder is kept beside it'
    $InstallDir = Join-Path $scratch 'for every user'
    New-OldCopy $InstallDir
    New-Files $InstallDir @('version.dll')
    $script:ForAllUsers = $true
    Invoke-Swap $package 3> $null
    $script:ForAllUsers = $false
    $kept = @(Get-ChildItem -LiteralPath $scratch -Directory -Filter 'for every user.kept-*')
    Confirm-That 'a folder only administrators may change takes nothing over' ((Get-Listing $InstallDir) -eq $installed) (Get-Listing $InstallDir)
    Confirm-That 'its other files are in a folder of their own' ($kept.Count -eq 1 -and (Get-Listing $kept[0].FullName) -eq 'version.dll') "$($kept.Count) folder(s)"
    $InstallDir = Join-Path $scratch 'in use'
    New-OldCopy $InstallDir
    New-Files $InstallDir @('open.log', 'closed.log')
    # Shared for deleting, so that the folder can be renamed, but the file's new name is taken by a folder of the package.
    Invoke-Swap (@($package) + 'open.log\in the way.txt') 3> $null
    $listing = Get-Listing $InstallDir
    Confirm-That 'a file whose place the package needs is kept under another name' (@($listing -split ' \| ' | Where-Object { $_ -like 'open.log.kept-*' }).Count -eq 1 -and ($listing -split ' \| ') -contains 'closed.log') $listing

    Write-Host '==> 7. A run that fails after it closed BetterClipboard gives back the copy that ran'
    $ran = Join-Path $scratch 'where it ran\BetterClipboard.exe'
    New-Files (Split-Path -Parent $ran) @('BetterClipboard.exe')
    $InstallDir = Join-Path $scratch 'new place'
    $exe = Join-Path $InstallDir 'BetterClipboard.exe'
    $found = Get-FailedRun -Before @(New-RunningCopy $ran)
    Confirm-That 'one that ran in another folder than the new one' ($found -like "The install folder $InstallDir stayed in use by another program for 10 s, so nothing was installed. BetterClipboard was started again. *then run the installer again. (BC-TEST held.) => plain: $ran") $found
    $found = Get-FailedRun -Before @((New-RunningCopy $ran 11), (New-RunningCopy (Join-Path $scratch 'gone\BetterClipboard.exe') 12))
    Confirm-That 'one that is still there, not one that is gone' ($found -like "* => plain: $ran") $found
    New-OldCopy $InstallDir
    $found = Get-FailedRun -Before @((New-RunningCopy $ran 11), (New-RunningCopy $exe 12))
    Confirm-That 'of two, the one in the install folder' ($found -like "*so it was not updated; the installed version is unchanged. BetterClipboard was started again.* => plain: $exe") $found
    $found = Get-FailedRun -Before @(New-RunningCopy $ran)
    Confirm-That 'the one that ran, not an older one that lies in the install folder' ($found -like "* => plain: $ran") $found
    $found = Get-FailedRun -Before @()
    Confirm-That 'the install folder''s, when Windows could not say which one ran' ($found -like "* => plain: $exe") $found
    $found = Get-FailedRun -Before @(New-RunningCopy $ran) -Now @(New-RunningCopy $ran)
    Confirm-That 'nothing when it could not be closed and still runs' ($found -like '*(BC-TEST held.) => ' -and $found -notlike '*started again*') $found
    $found = Get-FailedRun -Before @(New-RunningCopy $ran 11) -Now @(New-RunningCopy $ran 99)
    Confirm-That 'nothing when somebody started it again meanwhile' ($found -like '* => ') $found
    $found = Get-FailedRun -Before @((New-RunningCopy $ran 11 'S-1-5-21-1-2-3-1001'), (New-RunningCopy $ran 12 '' 77), (New-RunningCopy 'C:\Program Files\WindowsApps\x\BetterClipboard.exe' 13))
    Confirm-That 'nothing of another user''s, of another session''s or of the Store edition''s' ($found -like '* => ') $found
    $script:OtherUsersStarted = 2
    $found = Get-FailedRun -Before @(New-RunningCopy $ran)
    Confirm-That 'and the message counts the other users who got theirs back' ($found -like '* BetterClipboard was started again, and for 2 other user(s). *') $found
    $script:OtherUsersStarted = 0
    $script:ForAllUsers = $true
    $script:ForDesktopUser = $false
    $found = Get-FailedRun -Before @(New-RunningCopy $ran)
    Confirm-That 'nothing from an account that is not the signed-in user''s' ($found -like '* => ') $found
    $script:ForAllUsers = $false
    $script:ForDesktopUser = $true
    $Update = $true
    $found = Get-FailedRun -Before @((New-RunningCopy $ran 11), (New-RunningCopy $exe 12)) -Now @(New-RunningCopy $ran 11)
    Confirm-That 'an update starts its own folder''s in the background, whatever else runs' ($found -like "*then update again.* => background: $exe") $found
    $Update = $false
    $found = Get-FailedRun -Before @(New-RunningCopy $exe) -Run {
        Set-Item function:local:Get-OtherItems { throw 'BC-TEST no access.' }
        New-Files "$InstallDir.new" $package
        Switch-ToNewVersion -Staging "$InstallDir.new" -Previous "$InstallDir.old" -PackageFiles $package
    }
    Confirm-That 'also after a failure that is not about the folder being in use' ($found -like "BetterClipboard could not be put into $InstallDir, so it was not updated; the installed version is unchanged. BetterClipboard was started again. (BC-TEST no access.) => plain: $exe") $found
    Confirm-That 'and the new version''s folder is gone again' (-not (Test-Path -LiteralPath "$InstallDir.new"))
    Confirm-That 'only once: the script''s last catch asks again' ((Restart-AfterFailure) -eq '' -and $script:Started.Count -eq 1) ($script:Started -join ', ')
    $lastTry = @($ast.EndBlock.Statements | Where-Object { $_ -is [System.Management.Automation.Language.TryStatementAst] })[-1]
    $lastCatch = $lastTry.CatchClauses[0].Body.Extent.Text
    Confirm-That 'that catch reports the failure first: the app reads the report at its start' ($lastCatch.IndexOf('Write-InstallResult $false') -ge 0 -and $lastCatch.IndexOf('Restart-AfterFailure') -gt $lastCatch.IndexOf('Write-InstallResult $false'))

    Write-Host '==> 8. A failure once the new version is in place'
    New-Files $InstallDir @('notes.txt')
    $failing = {
        Set-Item function:local:Restore-OtherItems { throw 'BC-TEST held.' }
        Invoke-Swap $package
    }
    $script:NewVersionInPlace = $false
    $script:Started = @()
    $script:ToRestart = [pscustomobject]@{ WasRunning = $true; Exe = $exe }
    # The warnings themselves, not how a console prints them: Windows PowerShell breaks a line at the window's width, which is
    # the middle of a path when the temp folder's own is as long as on GitHub's runners.
    $warnings = @(& $failing 3>&1 6> $null | Where-Object { $_ -is [System.Management.Automation.WarningRecord] } | ForEach-Object { $_.Message }) -join ' '
    Confirm-That 'files that cannot be brought over do not end the install, and are named' ($warnings -like "*still in $InstallDir.old*") $warnings
    Confirm-That 'the new version is in place, and the files wait in the old folder' ((Get-Listing $InstallDir) -eq $installed -and (Get-Listing "$InstallDir.old") -like '*notes.txt*') (Get-Listing $InstallDir)
    Confirm-That 'it is the new version that is started after a later failure' ((Restart-AfterFailure) -eq ' BetterClipboard was started again.' -and ($script:Started -join ', ') -eq "plain: $exe") ($script:Started -join ', ')
    $NoLaunch = $true
    $script:ToRestart = [pscustomobject]@{ WasRunning = $true; Exe = $exe }
    Invoke-Swap $package 6> $null
    Confirm-That 'and nothing at all with -NoLaunch' ($null -eq $script:ToRestart -and (Restart-AfterFailure) -eq '')
    $NoLaunch = $false
    Confirm-That 'the next run brings the files over' ((Get-Listing $InstallDir) -eq (((@($package) + $FileListName + 'notes.txt') | Sort-Object) -join ' | ') -and -not (Test-Path -LiteralPath "$InstallDir.old")) (Get-Listing $InstallDir)

    Write-Host '==> 9. An undo that fails too'
    $found = Get-FailedRun -Before @(New-RunningCopy $ran) -Run {
        # The old folder moves away, the new one does not get its place, and the old one cannot come back.
        Set-Item function:local:Rename-WithRetry { param([string] $Path, [string] $NewName) if ($Path -eq $InstallDir) { Rename-Item -LiteralPath $Path -NewName $NewName } else { throw 'BC-TEST held.' } }
        New-Files "$InstallDir.new" $package
        Switch-ToNewVersion -Staging "$InstallDir.new" -Previous "$InstallDir.old" -PackageFiles $package
    }
    Confirm-That 'says where the previous version is' ($found -like "*The previous version is still in $InstallDir.old (BC-TEST held.); the next run of the installer puts it back.) => plain: $ran") $found
    Invoke-Swap $package 6> $null
    Confirm-That 'and the next run does' ((Get-Listing $InstallDir) -eq (((@($package) + $FileListName + 'notes.txt') | Sort-Object) -join ' | ')) (Get-Listing $InstallDir)

    Write-Host '==> 10. The PowerShell in the Installed-apps entry'
    Confirm-That 'Windows'' own, where there is one' ((Get-UninstallShell) -eq 'powershell.exe') (Get-UninstallShell)
    $shell = & { Set-Item function:local:Test-Path { $false }; Get-UninstallShell }
    $expected = if ($PSVersionTable.PSEdition -eq 'Core') { "`"$((Get-Process -Id $PID).Path)`"" } else { 'pwsh.exe' }
    Confirm-That 'else PowerShell 7, by the full path of the one that runs' ($shell -eq $expected) $shell

    Write-Host '==> 11. Shortcuts, whatever the folders are called'
    # A user's folder is in their own language, and Windows' setting for old programs may be another one. Read by Explorer's own
    # object, which knows every name.
    $explorer = New-Object -ComObject Shell.Application
    foreach ($case in @(
            @('a plain name', 'Better Clip'),
            @('an accent', "Andr$([char] 0xE9)"),
            @('Hebrew', (-join [char[]] (0x5D3, 0x5D5, 0x5D3))),
            @('Cyrillic', (-join [char[]] (0x418, 0x432, 0x430, 0x43D))),
            @('Chinese', (-join [char[]] (0x5F20, 0x4F1F))),
            @('Polish', "$([char] 0x141)ukasz"),
            @('an emoji', [char]::ConvertFromUtf32(0x1F600)),
            @('a variable''s name', 'Better %TEMP%'))) {
        $place = Join-Path $scratch $case[1]
        New-Files $place @($ExeName)
        $target = Join-Path $place $ExeName
        $link = Join-Path $place 'BetterClipboard.lnk'
        $problem = Get-Refusal { Save-Shortcut -Path $link -Target $target -Arguments '--background' -Description 'BC-TEST' }
        $read = if (Test-Path -LiteralPath $link) { $explorer.NameSpace([string] $place).ParseName('BetterClipboard.lnk').GetLink } else { $null }
        Confirm-That "in and to a folder with $($case[0])" (-not $problem -and $read -and $read.Path -eq $target -and $read.Arguments -eq '--background' -and $read.Description -eq 'BC-TEST') "$problem$(if ($read) { "it opens $($read.Path)" })"
        Confirm-That '  and the installer reads it back' ((Get-ShortcutTarget $link) -eq $target) (Get-ShortcutTarget $link)
    }

    Save-Shortcut -Path $link -Target (Join-Path $scratch "Better Clip\$ExeName")
    Confirm-That 'one that is there is replaced as a whole' ((Get-ShortcutTarget $link) -eq (Join-Path $scratch "Better Clip\$ExeName") -and $explorer.NameSpace([string] $place).ParseName('BetterClipboard.lnk').GetLink.Arguments -eq '') (Get-ShortcutTarget $link)
    Confirm-That 'none is no error' ((Get-ShortcutTarget (Join-Path $scratch 'none.lnk')) -eq '' -and (Get-ShortcutTarget '') -eq '')
    # A re-run writes the shortcut again; the key and the window's size a user gave it are theirs.
    foreach ($folder in 'Better Clip', (-join [char[]] (0x5D3, 0x5D5, 0x5D3))) {
        $place = Join-Path $scratch $folder
        $link = Join-Path $place 'BetterClipboard.lnk'
        $own = $explorer.NameSpace([string] $place).ParseName('BetterClipboard.lnk').GetLink
        $own.Hotkey = 0x0642
        $own.ShowCommand = 3
        $own.Save()
        Save-Shortcut -Path $link -Target (Join-Path $place $ExeName) -Description 'BC-TEST'
        $read = $explorer.NameSpace([string] $place).ParseName('BetterClipboard.lnk').GetLink
        Confirm-That "a user's key and window size stay ($(if ($folder -match '^[\x20-\x7e]+$') { 'a plain name' } else { 'another alphabet' }))" ($read.Hotkey -eq 0x0642 -and $read.ShowCommand -eq 3 -and $read.Path -eq (Join-Path $place $ExeName)) "key $($read.Hotkey), size $($read.ShowCommand)"
    }

    Write-Host '==> 12. The record of an earlier install, whichever PowerShell wrote it'
    # PowerShell 7 writes UTF-8 without a mark at its start, which Windows PowerShell (the update button's) takes for old text.
    $StatePath = Join-Path $scratch 'installer.json'
    $folder = Join-Path $scratch "$(-join [char[]] (0x5D3, 0x5D5, 0x5D3))\BetterClipboard"
    foreach ($mark in $false, $true) {
        [IO.File]::WriteAllText($StatePath, (@{ version = '1.0.0'; installDir = $folder } | ConvertTo-Json), (New-Object System.Text.UTF8Encoding $mark))
        $state = Read-InstallerState
        Confirm-That "a re-run knows its own copy again ($(if ($mark) { 'Windows PowerShell' } else { 'PowerShell 7' }))" (Test-Reinstall $state $folder) $state.installDir
    }

    [IO.File]::WriteAllText($StatePath, 'not a record')
    Confirm-That 'a damaged record is none' ($null -eq (Read-InstallerState))
    [IO.File]::Delete($StatePath)
    Confirm-That 'and so is a missing one' ($null -eq (Read-InstallerState))
}
finally {
    # The link first, on its own: older versions of Remove-Item delete what is behind one.
    foreach ($link in @(Get-ChildItem -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint })) { [IO.Directory]::Delete($link.FullName) }
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:Failures -gt 0) {
    throw "$script:Failures check(s) failed."
}

Write-Host ''
Write-Host 'install.ps1 deletes nothing but BetterClipboard''s own files, and gives back what it closed.' -ForegroundColor Green
