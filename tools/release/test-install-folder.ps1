<#
.SYNOPSIS
    Tests that install.ps1 never deletes a file that is not BetterClipboard's: which folder it accepts, which files it takes
    for its own, and what becomes of everything else in an update, a move and an uninstall.

.DESCRIPTION
    Until 0.2.15 the installer took the whole folder for its own. Installing into a folder that held other files renamed it
    and deleted it with everything in it, and so did every later update and the uninstall with files added since (found and
    reproduced on 2026-12-22).

    This script takes the functions that decide about files out of install.ps1 (with the constants they use) and runs them on
    folders it makes under the temp folder. Nothing is installed, no registry value and no other folder is touched, so it is
    safe on any PC. CI runs it in Windows PowerShell 5.1 and in PowerShell 7: the installer must work in both.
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
    'Move-OtherItems', 'Remove-ProgramFolder', 'Test-ProgramFolder', 'Confirm-InstallFolder', 'Clear-SwapNames', 'Restore-OtherItems', 'Write-FileList', 'Remove-Leftover', 'Remove-StaleLeftovers'
$constants = 'AppName', 'ExeName', 'FileListName', 'OwnFilePattern', 'OwnFolderPattern'
$parts = @($ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -in $wanted }, $false) | ForEach-Object { $_.Extent.Text })
if ($parts.Count -ne $wanted.Count) { throw "Found $($parts.Count) of the $($wanted.Count) functions to test in install.ps1." }
$assignments = @($ast.EndBlock.Statements | Where-Object { $_ -is [System.Management.Automation.Language.AssignmentStatementAst] -and $_.Left.Extent.Text.TrimStart('$') -in $constants } | ForEach-Object { $_.Extent.Text })
if ($assignments.Count -ne $constants.Count) { throw "Found $($assignments.Count) of the $($constants.Count) constants to test in install.ps1." }
. ([scriptblock]::Create(($assignments + $parts) -join "`n`n"))
$script:ForAllUsers = $false

# A small release: a program, a library, a language and a picture, and the lists .NET writes.
$package = 'Assets\BetterClipboard.ico', 'BetterClipboard.deps.json', 'BetterClipboard.dll', 'BetterClipboard.exe', 'LICENSE', 'de-DE\Microsoft.ui.xaml.dll.mui', 'install.ps1', 'new.dll'
$oldDependencies = '{ "targets": { ".NETCoreApp,Version=v10.0/win-x64": { "Some.Package/1.0.0": { "runtime": { "lib/net10.0/dropped.dll": { } }, "native": { "runtimes/win-x64/native/shared.dll": { } }, "resources": { "lib/net10.0/de/dropped.resources.dll": { "locale": "de" } } } } } }'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('BetterClipboard-folder-test-' + [Guid]::NewGuid().ToString('N'))

function New-OldCopy([string] $Folder) {
    <#
    .SYNOPSIS
        Makes a copy as an installer up to 0.2.15 left it: without a list of its files, and with files the next release
        no longer has, which only its own deps.json names.
    .PARAMETER Folder
        The folder.
    #>
    New-Files $Folder @(@($package | Where-Object { $_ -ne 'new.dll' }) + 'dropped.dll', 'shared.dll', 'de\dropped.resources.dll', 'Microsoft.Something.winmd')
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
    $others = @(if (Test-Path -LiteralPath $InstallDir) { Get-OtherItems -Folder $InstallDir -Own (Get-OwnFiles -Folder $InstallDir -PackageFiles $files) })
    if (Test-Path -LiteralPath $InstallDir) { Rename-WithRetry -Path $InstallDir -NewName (Split-Path $previous -Leaf) }
    Rename-WithRetry -Path $staging -NewName (Split-Path $InstallDir -Leaf)
    Restore-OtherItems -Previous $previous -Items $others -PackageFiles $files
    Remove-Leftover $previous -BestEffort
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
    Confirm-That 'not a whole drive' ($refusal -like "*whole drive*-InstallDir `"$($root)Apps\BetterClipboard`"*") $refusal

    Write-Host '==> 2. An update of a copy from before the list: everything of somebody else''s stays, everything of the old version goes'
    $InstallDir = Join-Path $scratch 'old copy'
    New-OldCopy $InstallDir
    $outside = Join-Path $scratch 'outside'
    New-Files $outside @('behind a link.txt')
    New-Files $InstallDir @('notes.txt', 'Assets\my picture.png', 'my tool\tool.exe', 'my tool\data\deep.txt', 'my tool\BetterClipboard.dll', '.hidden')
    [IO.File]::SetAttributes((Join-Path $InstallDir '.hidden'), [IO.FileAttributes]::Hidden)
    [void] [IO.Directory]::CreateDirectory((Join-Path $InstallDir 'my empty folder'))
    [void] (New-Item -ItemType Junction -Path (Join-Path $InstallDir 'link') -Target $outside)
    Invoke-Swap $package
    $expected = ((@($package) + $FileListName + 'notes.txt', 'Assets\my picture.png', 'my tool\tool.exe', 'my tool\data\deep.txt', 'my tool\BetterClipboard.dll', '.hidden', 'link') | Sort-Object) -join ' | '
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
Write-Host 'install.ps1 deletes nothing but BetterClipboard''s own files.' -ForegroundColor Green
