<#
.SYNOPSIS
  Crashes or freezes the running BetterClipboard on purpose, then watches its crash recovery start it again (CLAUDE.md
  section 2.85). Made on 2026-12-09 so that the owner could try the dev build that brought crash recovery. It crashes and
  freezes the app the same ways as the live QA in a test desktop.

.DESCRIPTION
  Since crash recovery, a running BetterClipboard is two processes: the app, and its crash watcher (the same program,
  started with --watch-crashes). The watcher starts the app again about 2 s after a crash, or after a minute without an
  answer. At the fifth crash or freeze within ten minutes it gives up: a notification ("BetterClipboard keeps crashing")
  and an icon that starts it.

  The app comes back with its panel on screen only when the panel was on screen at the crash or freeze, and only at the
  first one within ten minutes; otherwise it comes back in the notification area. To see it, give -DelaySeconds and
  open the panel (Win+V) while the probe counts down: typing into this window meanwhile would type into the panel's
  search box instead (the panel takes the keys while it shows). Each comeback says which way it came.

  Modes:
    status  Read-only, and the default. It shows:
            - the app and its watcher: process ids, version, command lines with the watch token masked;
            - whether Settings > App > Restart after a crash is on;
            - the log's latest crash-recovery lines.
    crash   Ends the app as a crash would: a thread in it calls ExitProcess with -Code (0xC0000409 by default, a
            fail-fast crash's code). Then it waits for the app to come back, and prints the log's lines about it.
    freeze  Suspends every thread of the app (NtSuspendProcess), as a hang leaves it. The watcher ends it after a minute
            without an answer (exit code 0xE0BC0002) and starts it again. This mode waits for that, prints the log's
            lines, and resumes the app itself if nothing ended it in time.
            Meanwhile, when BetterClipboard holds a low-level keyboard hook (its way of taking a shortcut such as Win+V
            over from Windows, CLAUDE.md section 2.4), the whole PC feels the frozen hook: Windows waits for it up to
            its hook timeout (LowLevelHooksTimeout, at most 1 s) on the next key typed anywhere, then drops the hook,
            so the shortcut goes back to its owner (Win+V opens Windows' own panel) until BetterClipboard is back.
            Copies made meanwhile may not be recorded (section 2.85, Limits).
    resume  Resumes a suspended app (NtResumeProcess): the way out of a freeze when crash recovery is off.

  Safety:
    - It acts only on this account's BetterClipboard in this Windows session.
    - It acts only when a crash watcher watches that app: the app's --crash-watch hand-over names the watcher, or the
      watcher's --app names the app, and their tokens agree. Without a watcher (BetterClipboard 0.2.14 and older, or
      Restart after a crash switched off) a crash would leave BetterClipboard closed, so it refuses and changes nothing.
    - crash and freeze ask first; -Force skips the question.
    - It prints process ids, versions, command lines and the log's lines, which never hold clipboard content. The watch
      token is never printed: it is the secret between the app and its watcher.

  Why not Task Manager's End task, taskkill or Stop-Process: they end the app with code 1 or 0xFFFFFFFF. The watcher
  reads those as someone's choice and never starts it again, by design. To see that, run crash with -Code 1.

  Measured with the same calls in a test desktop on 2026-12-09 (CLAUDE.md section 5, "Crash recovery, live"):
    - each crash came back 2.3-2.4 s after the watcher's line;
    - a freeze was ended after 60 s without an answer;
    - the fifth within ten minutes gave up.

.PARAMETER Mode
  status (the default), crash, freeze or resume.

.PARAMETER Code
  For crash: the exit code in hexadecimal, C0000409 by default (C0000005 is an access violation's). How the watcher
  reads it:
    - codes from 80000000 up are crashes, which it starts again, except FFFFFFFF and C000013A;
    - 0, 1, FFFFFFFF, C000013A and other codes below 80000000 are ends someone chose, and it starts nothing.

.PARAMETER Times
  For crash and freeze: how many in a row, 1 to 5. Each waits for the comeback, then 8 s, before the next. -Times 5
  shows the give-up, unless a crash or freeze in the last ten minutes made the watcher give up sooner.

.PARAMETER TimeoutSeconds
  How long to wait for each comeback. 0 (the default) means 20 s for crash and 120 s for freeze.

.PARAMETER ProcessId
  Acts on this process instead of BetterClipboard, to try the probe itself on a stand-in. It skips the watcher check and
  the wait for a comeback, and crash prints the stand-in's exit code instead.

.PARAMETER DelaySeconds
  For crash and freeze: waits this many seconds (0 to 60, 0 by default) before each round, so the panel can be opened
  meanwhile (Win+V) to see it come back with BetterClipboard.

.PARAMETER Force
  Acts without asking first.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\probes\probe_crash_recovery.ps1
  Shows the app, its watcher and the log's latest crash-recovery lines. Changes nothing.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\probes\probe_crash_recovery.ps1 -Mode crash
  Crashes BetterClipboard once, and waits for it to come back.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\probes\probe_crash_recovery.ps1 -Mode crash -Times 5 -Force
  Five crashes in a row: four come back, and at the fifth the watcher gives up.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\probes\probe_crash_recovery.ps1 -Mode crash -DelaySeconds 10 -Force
  Counts down 10 s, then crashes BetterClipboard. Press Win+V during the countdown, and the app comes back with its panel
  on screen (the first crash within ten minutes).

.NOTES
  Runs in Windows PowerShell 5.1 or PowerShell 7, with the same architecture as BetterClipboard. crash takes
  ExitProcess's address from this process's own kernel32, which a process shares only with processes of its own
  architecture.

  A copy with Windows' UI access (section 2.63) keeps the High label of its start: run the probe from PowerShell as
  administrator for it.

  Exit codes:
    0  done, and BetterClipboard did what the watcher should;
    1  nothing done: no app, no watcher, or not confirmed;
    2  Windows refused, or a bad argument;
    3  done, but BetterClipboard did not do what was expected in time.
#>
param(
    [ValidateSet('status', 'crash', 'freeze', 'resume')]
    [string] $Mode = 'status',

    [string] $Code = 'C0000409',

    [ValidateRange(1, 5)]
    [int] $Times = 1,

    [ValidateRange(0, 600)]
    [int] $TimeoutSeconds = 0,

    [int] $ProcessId = 0,

    [ValidateRange(0, 60)]
    [int] $DelaySeconds = 0,

    [switch] $Force
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

# The watcher is the app's own program with this switch; the other switches start short-lived helpers of the same
# program (the Cmd tab's history reader, a portable update, the installer's settings commands), never the app.
$WatcherSwitch = '(^|\s)--watch-crashes(\s|$)'
$HelperSwitch = '(^|\s)--(read-console-history|apply-portable-update|set-hotkeys|set-update-check)(\s|$)'

# What each mode asks of the app's process, and no more.
#   crash:  CreateRemoteThread needs CREATE_THREAD, QUERY_INFORMATION, VM_OPERATION, VM_WRITE and VM_READ; SYNCHRONIZE
#           waits for the end.
#   freeze: SUSPEND_RESUME; SYNCHRONIZE and QUERY_LIMITED_INFORMATION wait for the watcher's end and read its code.
$CrashAccess = [uint32] 0x0010043A
$FreezeAccess = [uint32] 0x00101800
$ResumeAccess = [uint32] 0x00000800

# How long the probe waits, and how long it rests between two rounds. The rest lets the new app adopt its watcher and
# beat once: a freeze before the first beat is never ended (CLAUDE.md section 2.85, Limits).
$CrashTimeout = 20
$FreezeTimeout = 120
$PauseBetweenRounds = 8

try { $exitCode = [Convert]::ToUInt32(($Code -replace '^0[xX]', ''), 16) }
catch {
    # [uint32] 0xC0000409 would fail: PowerShell reads such a hex literal as a negative Int32.
    Write-Host "-Code must be a hexadecimal exit code such as C0000409; got '$Code'."
    exit 2
}

if (-not ('CrashRecoveryProbe.Native' -as [type])) {
    Add-Type -Namespace CrashRecoveryProbe -Name Native -MemberDefinition @'
[DllImport("kernel32.dll", SetLastError = true)]
public static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

[DllImport("kernel32.dll", SetLastError = true)]
public static extern bool CloseHandle(IntPtr handle);

[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern IntPtr GetModuleHandleW(string name);

[DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true, ExactSpelling = true)]
public static extern IntPtr GetProcAddress(IntPtr module, string name);

[DllImport("kernel32.dll", SetLastError = true)]
public static extern IntPtr CreateRemoteThread(IntPtr process, IntPtr attributes, UIntPtr stackSize, IntPtr start,
    IntPtr parameter, uint flags, out uint threadId);

[DllImport("kernel32.dll", SetLastError = true)]
public static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

[DllImport("kernel32.dll", SetLastError = true)]
public static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

[DllImport("ntdll.dll")]
public static extern int NtSuspendProcess(IntPtr process);

[DllImport("ntdll.dll")]
public static extern int NtResumeProcess(IntPtr process);
'@
}

function Format-Masked {
    <#
    .SYNOPSIS
        A command line fit to print: the watch token replaced by <token>.
    .PARAMETER CommandLine
        The command line as Windows reports it; may be empty when it could not be read.
    .OUTPUTS
        The masked command line, or a note when there is none.
    .NOTES
        The token names the two events between the app and its watcher, so a process that knows it could stop crash
        recovery. It appears after --token (the watcher) and --crash-watch (an app the watcher started again).
    #>
    param([string] $CommandLine)
    if (-not $CommandLine) { return '(its command line could not be read)' }
    return $CommandLine -replace '(--token\s+)[0-9a-fA-F]{32}', '$1<token>' -replace '(--crash-watch\s+)[0-9a-fA-F]{32}', '$1<token>'
}

function Get-OwnProcesses {
    <#
    .SYNOPSIS
        This account's BetterClipboard processes in this Windows session.
    .OUTPUTS
        One object per process: Id, Path, CommandLine (empty when unreadable).
    .NOTES
        Win32_Process gives command lines, which tell the app from its watcher. Another account's process in the same
        session (Run as another user) is left out by its owner's SID; a process whose owner cannot be read is left out
        too.

        The owner is asked per process, after the list was taken, so a process can end in between: the Cmd tab's history
        helper lives for a fraction of a second every 30 s. Its "not found" skips that process instead of ending the probe,
        which may be in the middle of a freeze.
    #>
    $session = [Diagnostics.Process]::GetCurrentProcess().SessionId
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    foreach ($p in @(Get-CimInstance Win32_Process -Filter "Name='BetterClipboard.exe'")) {
        if ($p.SessionId -ne $session) { continue }
        try { $owner = Invoke-CimMethod -InputObject $p -MethodName GetOwnerSid }
        catch { continue }
        # The result has no Sid when Windows refused to say; StrictMode would throw on reading a missing property.
        $sid = if ($owner.PSObject.Properties['Sid']) { $owner.Sid } else { $null }
        if ($sid -ne $me) { continue }
        [pscustomobject]@{ Id = [int] $p.ProcessId; Path = [string] $p.ExecutablePath; CommandLine = [string] $p.CommandLine }
    }
}

function Get-Copies {
    <#
    .SYNOPSIS
        This account's BetterClipboard processes in this session, split into apps and watchers.
    .OUTPUTS
        An object with Apps and Watchers, each an array (possibly empty).
    #>
    $all = @(Get-OwnProcesses)
    [pscustomobject]@{
        Apps     = @($all | Where-Object { $_.CommandLine -notmatch $WatcherSwitch -and $_.CommandLine -notmatch $HelperSwitch })
        Watchers = @($all | Where-Object { $_.CommandLine -match $WatcherSwitch })
    }
}

function Get-WatcherOf {
    <#
    .SYNOPSIS
        The crash watcher that watches an app, or $null.
    .PARAMETER App
        The app (from Get-Copies).
    .PARAMETER Watchers
        The watchers (from Get-Copies).
    .OUTPUTS
        The watcher's object, or $null when none watches the app.
    .NOTES
        A watcher's own command line names the app it was started for (--app <pid>:<ticks>), and never changes. After a
        crash, the app it starts again adopts it; that app's --crash-watch <token>:<watcher pid>:<ticks> then names the
        watcher. So the hand-over is asked first: when it names a watcher that is still there and whose token agrees,
        that is the one. Otherwise the watcher whose --app names this app: a watcher the app started itself, the
        replacement of a watcher that crashed, or one started after an adoption failed.
    #>
    param($App, [object[]] $Watchers)
    $handOver = [regex]::Match($App.CommandLine, '--crash-watch\s+([0-9a-fA-F]{32}):(\d+):')
    if ($handOver.Success) {
        foreach ($w in $Watchers) {
            $token = [regex]::Match($w.CommandLine, '--token\s+([0-9a-fA-F]{32})')
            if ($w.Id -eq [int] $handOver.Groups[2].Value -and $token.Success -and $token.Groups[1].Value -eq $handOver.Groups[1].Value) {
                return $w
            }
        }
    }
    foreach ($w in $Watchers) {
        if ($w.CommandLine -match "--app\s+$($App.Id):") { return $w }
    }
    return $null
}

function Get-LogFolder {
    <#
    .SYNOPSIS
        The folder of BetterClipboard's daily logs.
    .PARAMETER Watcher
        The app's watcher, or $null.
    .OUTPUTS
        The folder's path, or $null when the watcher does not name one.
    .NOTES
        The watcher's --logs names the app's own log folder, also for the Microsoft Store edition, whose data folder
        can be its package's. Without a watcher, the default data folder's logs are the best guess.
    #>
    param($Watcher)
    if ($Watcher) {
        $m = [regex]::Match($Watcher.CommandLine, '--logs\s+(?:"([^"]+)"|(\S+))')
        if ($m.Success) { if ($m.Groups[1].Success) { return $m.Groups[1].Value } else { return $m.Groups[2].Value } }
        return $null
    }
    $data = if ($env:BETTERCLIPBOARD_DATA_DIR) { $env:BETTERCLIPBOARD_DATA_DIR } else { Join-Path $env:LOCALAPPDATA 'BetterClipboard' }
    return (Join-Path $data 'logs')
}

function Read-LogLines {
    <#
    .SYNOPSIS
        The log's crash-recovery lines written since a moment.
    .PARAMETER Folder
        The log folder; nothing is read when it is $null or missing.
    .PARAMETER SinceUtc
        The earliest line to keep, in UTC.
    .PARAMETER Last
        When above 0, only the last this many lines.
    .OUTPUTS
        The lines, oldest first, one per output object (none when there are none): call it inside @() for an array.
    .NOTES
        Never throws for a missing or locked file: the lines are a report, and a probe that failed on them would leave
        a test half done.
        - The app writes one file per UTC day (betterclipboard-yyyyMMdd.log), so a wait across midnight UTC reads two.
        - Kept: the watcher's lines, the app's crash-recovery lines and its start lines ("starting (").
        - The files are opened with every sharing mode granted, as the app and its watcher write them.
        - The lines are written out one by one, not as one array: @() around a function that returns a whole array as
          one object nests it (CLAUDE.md section 4), and a count of the result would then always be 1.
    #>
    param([string] $Folder, [datetime] $SinceUtc, [int] $Last = 0)
    if (-not $Folder -or -not (Test-Path -LiteralPath $Folder)) { return }
    $days = @($SinceUtc.Date)
    if ([DateTime]::UtcNow.Date -gt $SinceUtc.Date) { $days += [DateTime]::UtcNow.Date }
    $pattern = 'Crash watcher|Crash recovery| starting \('
    $found = New-Object System.Collections.Generic.List[string]
    foreach ($day in $days) {
        # The app names its files with the invariant culture: a culture with another calendar would write another year.
        $path = Join-Path $Folder ('betterclipboard-{0}.log' -f $day.ToString('yyyyMMdd', [Globalization.CultureInfo]::InvariantCulture))
        if (-not (Test-Path -LiteralPath $path)) { continue }
        try {
            $stream = [IO.FileStream]::new($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
            try {
                $reader = [IO.StreamReader]::new($stream)
                while ($null -ne ($line = $reader.ReadLine())) {
                    if ($line -notmatch $pattern -or $line.Length -lt 24) { continue }
                    $stamp = [datetime]::MinValue
                    $styles = [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal
                    if ([datetime]::TryParseExact($line.Substring(0, 24), "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", [Globalization.CultureInfo]::InvariantCulture, $styles, [ref] $stamp) -and $stamp -ge $SinceUtc) {
                        $found.Add($line)
                    }
                }
            }
            finally { $stream.Dispose() }
        }
        catch [IO.IOException], [UnauthorizedAccessException] { continue }
    }
    $lines = @($found)
    if ($Last -gt 0 -and $lines.Count -gt $Last) { $lines = $lines[($lines.Count - $Last)..($lines.Count - 1)] }
    $lines
}

function Get-RestartSetting {
    <#
    .SYNOPSIS
        Whether Settings > App > Restart after a crash is on, read from settings.json.
    .PARAMETER DataFolder
        BetterClipboard's data folder.
    .OUTPUTS
        "on", "off", "on (the default)" or "unknown (...)".
    .NOTES
        Reads one value with a pattern: the file may hold comments that Windows PowerShell's JSON reader refuses, and
        nothing else of it is needed. A member that is missing means the default, on.
    #>
    param([string] $DataFolder)
    $path = Join-Path $DataFolder 'settings.json'
    if (-not (Test-Path -LiteralPath $path)) { return 'on (the default; there is no settings file)' }
    try { $text = [IO.File]::ReadAllText($path) }
    catch { return "unknown ($($_.Exception.Message))" }
    $m = [regex]::Match($text, '"RestartAfterCrash"\s*:\s*(true|false)')
    if (-not $m.Success) { return 'on (the default)' }
    if ($m.Groups[1].Value -eq 'true') { return 'on' } else { return 'off' }
}

function Get-Version {
    <#
    .SYNOPSIS
        A program's product version, or "unknown".
    .PARAMETER Path
        The program's path; may be empty.
    .OUTPUTS
        The version text.
    #>
    param([string] $Path)
    if (-not $Path) { return 'unknown' }
    try { return [Diagnostics.FileVersionInfo]::GetVersionInfo($Path).ProductVersion } catch { return 'unknown' }
}

function Get-ExpectedOutcome {
    <#
    .SYNOPSIS
        What the watcher does after an end with an exit code, mirroring CrashWatch.Classify.
    .PARAMETER ExitCode
        The exit code.
    .OUTPUTS
        An object: Restarts (whether it starts BetterClipboard again) and Meaning (the watcher's own words).
    .NOTES
        Kept in step with src/BetterClipboard.Core/Diagnostics/CrashWatch.cs (Classify, IsRestarted, Describe). Codes
        0xE0BC0001 (a failed start) and 0xE0BC0002 (a freeze the watcher ended) are BetterClipboard's own, and are started
        again like a crash.
    #>
    param([uint32] $ExitCode)
    if ($ExitCode -eq 0) { return [pscustomobject]@{ Restarts = $false; Meaning = 'ended on its own' } }
    if ($ExitCode -eq 1 -or $ExitCode -eq [uint32]::MaxValue -or $ExitCode -eq [Convert]::ToUInt32('C000013A', 16)) {
        return [pscustomobject]@{ Restarts = $false; Meaning = 'was ended from outside (Task Manager, taskkill or a script)' }
    }
    if ($ExitCode -eq [Convert]::ToUInt32('E0BC0001', 16)) { return [pscustomobject]@{ Restarts = $true; Meaning = 'could not start' } }
    if ($ExitCode -eq [Convert]::ToUInt32('E0BC0002', 16)) { return [pscustomobject]@{ Restarts = $true; Meaning = 'stopped responding and was ended' } }
    if ($ExitCode -lt [Convert]::ToUInt32('80000000', 16)) { return [pscustomobject]@{ Restarts = $false; Meaning = 'ended on its own' } }
    return [pscustomobject]@{ Restarts = $true; Meaning = 'crashed' }
}

function Confirm-Action {
    <#
    .SYNOPSIS
        Asks before the probe acts, unless -Force.
    .PARAMETER Question
        The question, without the [y/N].
    .OUTPUTS
        $true when the answer is yes.
    .NOTES
        A host that cannot ask (a non-interactive PowerShell) counts as no: nothing is done without a yes.
    #>
    param([string] $Question)
    if ($Force) { return $true }
    try { $answer = Read-Host "$Question [y/N]" }
    catch { return $false }
    return ($answer -match '^\s*(y|yes)\s*$')
}

function Open-Target {
    <#
    .SYNOPSIS
        Opens a process with the given rights.
    .PARAMETER Id
        The process id.
    .PARAMETER Access
        The rights.
    .OUTPUTS
        The handle, or [IntPtr]::Zero after printing why Windows refused.
    #>
    param([int] $Id, [uint32] $Access)
    $handle = [CrashRecoveryProbe.Native]::OpenProcess($Access, $false, $Id)
    if ($handle -eq [IntPtr]::Zero) {
        # Read the error before any other call can overwrite it.
        $err = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
        Write-Host "Windows refused to open process $Id (error $err). A copy with Windows' UI access keeps the High label of its start: run the probe from PowerShell as administrator."
    }
    return $handle
}

function Invoke-Crash {
    <#
    .SYNOPSIS
        Makes a process end with an exit code, as a crash would: a thread in it calls ExitProcess(code).
    .PARAMETER Handle
        The process, opened with $CrashAccess.
    .OUTPUTS
        $true when the thread was started.
    .NOTES
        ExitProcess takes the exit code as its only argument, which a remote thread receives as its parameter. kernel32
        lies at the same address in every process of one architecture during a boot, so this process's ExitProcess is
        the target's too. The process ends without a real fault: Windows Error Reporting writes no report for it, and
        the watcher sees only the code, as it would after a fail-fast.
    #>
    param([IntPtr] $Handle)
    $exitProcess = [CrashRecoveryProbe.Native]::GetProcAddress([CrashRecoveryProbe.Native]::GetModuleHandleW('kernel32.dll'), 'ExitProcess')
    [uint32] $threadId = 0
    $thread = [CrashRecoveryProbe.Native]::CreateRemoteThread($Handle, [IntPtr]::Zero, [UIntPtr]::Zero, $exitProcess, [IntPtr] [int64] $exitCode, 0, [ref] $threadId)
    if ($thread -eq [IntPtr]::Zero) {
        $err = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
        Write-Host "Windows refused the thread that ends it (error $err)."
        return $false
    }
    [void] [CrashRecoveryProbe.Native]::CloseHandle($thread)
    return $true
}

function Wait-End {
    <#
    .SYNOPSIS
        Waits for a process to end and reads its exit code.
    .PARAMETER Handle
        The process, opened with SYNCHRONIZE and a query right.
    .PARAMETER Seconds
        How long to wait.
    .PARAMETER Note
        When given, a line printed every 15 s of the wait (the freeze's progress).
    .OUTPUTS
        The exit code, or $null when it did not end in time, or the wait itself failed.
    #>
    param([IntPtr] $Handle, [int] $Seconds, [string] $Note = '')
    $started = [Diagnostics.Stopwatch]::StartNew()
    while ($started.Elapsed.TotalSeconds -lt $Seconds) {
        # Wait in slices so that the progress line can be printed; 15 s slices keep the output short.
        $slice = [Math]::Min(15000, [int] (($Seconds - $started.Elapsed.TotalSeconds) * 1000))
        $waited = [CrashRecoveryProbe.Native]::WaitForSingleObject($Handle, [uint32] [Math]::Max(1, $slice))
        if ($waited -eq 0) {
            [uint32] $code = 0
            [void] [CrashRecoveryProbe.Native]::GetExitCodeProcess($Handle, [ref] $code)
            return $code
        }
        if ($waited -eq [uint32]::MaxValue) {
            # WAIT_FAILED answers at once, every time: without this the loop would spin until the deadline.
            Write-Host ('Waiting for the process to end failed (error {0}).' -f [Runtime.InteropServices.Marshal]::GetLastWin32Error())
            return $null
        }
        if ($Note) { Write-Host ("  {0:0} s: {1}" -f $started.Elapsed.TotalSeconds, $Note) }
    }
    return $null
}

function Wait-Outcome {
    <#
    .SYNOPSIS
        Waits for what the watcher does after the app ended.
    .PARAMETER OldId
        The app that ended.
    .PARAMETER LogFolder
        The log folder.
    .PARAMETER SinceUtc
        When the probe acted, in UTC.
    .PARAMETER Seconds
        How long to wait.
    .OUTPUTS
        An object: Outcome ("back", "gave up", "not started again", "program gone" or "nothing in time") and App (the new
        app's object for "back").
    .NOTES
        The watcher writes its lines only while no app runs (at an end, before a restart, at a give-up), so its line is
        in the log before a new app starts. A new app is any app process with another id: the probe holds the old
        process's handle meanwhile, so Windows cannot give its id to another process.
    #>
    param([int] $OldId, [string] $LogFolder, [datetime] $SinceUtc, [int] $Seconds)
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        $back = @((Get-Copies).Apps | Where-Object { $_.Id -ne $OldId })
        if ($back.Count -gt 0) { return [pscustomobject]@{ Outcome = 'back'; App = $back[0] } }
        $lines = @(Read-LogLines -Folder $LogFolder -SinceUtc $SinceUtc)
        # The give-up names its count ("5 crashes or freezes within 10 minutes, so it is not started again", or "... so it
        # is not tried again" after failed starts); the program gone and an end someone chose say it otherwise.
        if (@($lines | Where-Object { $_ -match 'within \d+ minutes, so it is not (started|tried) again' }).Count -gt 0) {
            return [pscustomobject]@{ Outcome = 'gave up'; App = $null }
        }
        if (@($lines | Where-Object { $_ -match "program is gone" }).Count -gt 0) { return [pscustomobject]@{ Outcome = 'program gone'; App = $null } }
        if (@($lines | Where-Object { $_ -match '; it is not started again\.' }).Count -gt 0) {
            return [pscustomobject]@{ Outcome = 'not started again'; App = $null }
        }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $deadline)
    return [pscustomobject]@{ Outcome = 'nothing in time'; App = $null }
}

function Show-Lines {
    <#
    .SYNOPSIS
        Prints the log's crash-recovery lines since a moment, indented.
    .PARAMETER LogFolder
        The log folder.
    .PARAMETER SinceUtc
        The earliest line, in UTC.
    #>
    param([string] $LogFolder, [datetime] $SinceUtc)
    $lines = @(Read-LogLines -Folder $LogFolder -SinceUtc $SinceUtc)
    if ($lines.Count -eq 0) { Write-Host '  (no crash-recovery lines in the log yet)'; return }
    $lines | ForEach-Object { Write-Host "  $_" }
}

function Show-Status {
    <#
    .SYNOPSIS
        The status mode: the app, its watcher, the setting and the log's latest lines. Changes nothing.
    #>
    $copies = Get-Copies
    if ($copies.Apps.Count -eq 0) {
        Write-Host 'BetterClipboard is not running in this session.'
    }
    foreach ($app in $copies.Apps) {
        Write-Host ("BetterClipboard {0}: process {1}" -f (Get-Version $app.Path), $app.Id)
        Write-Host ("  {0}" -f (Format-Masked $app.CommandLine))
        $watcher = Get-WatcherOf -App $app -Watchers $copies.Watchers
        if ($watcher) { Write-Host ("  Its crash watcher: process {0}." -f $watcher.Id) }
        else { Write-Host '  No crash watcher watches it: it is not started again after a crash.' }
    }
    foreach ($w in $copies.Watchers) {
        # A watcher that watches none of the apps: one that gave up, or one whose app ended a moment ago.
        $watches = $false
        foreach ($a in $copies.Apps) { if (Get-WatcherOf -App $a -Watchers @($w)) { $watches = $true } }
        if ($watches) { continue }
        Write-Host ("Crash watcher without an app: process {0}. One that gave up keeps its notification-area icon for up to 24 hours; a click on it starts BetterClipboard." -f $w.Id)
        Write-Host ("  {0}" -f (Format-Masked $w.CommandLine))
    }
    $anyWatcher = if ($copies.Watchers.Count -gt 0) { $copies.Watchers[0] } else { $null }
    $logFolder = Get-LogFolder $anyWatcher
    if ($logFolder) {
        Write-Host ("Settings > App > Restart after a crash: {0}" -f (Get-RestartSetting (Split-Path -Parent $logFolder)))
        Write-Host "Log folder: $logFolder"
        Write-Host 'The log''s latest crash-recovery lines (today and yesterday, UTC):'
        $lines = @(Read-LogLines -Folder $logFolder -SinceUtc ([DateTime]::UtcNow.Date.AddDays(-1)) -Last 12)
        if ($lines.Count -eq 0) { Write-Host '  (none)' } else { $lines | ForEach-Object { Write-Host "  $_" } }
    }
}

if ($Mode -eq 'status') {
    Show-Status
    exit 0
}

if ($Mode -eq 'crash' -and -not [Environment]::Is64BitProcess) {
    Write-Host 'Run this in a 64-bit PowerShell: crash takes ExitProcess''s address from this process, and BetterClipboard is 64-bit.'
    exit 2
}

# A stand-in: act once, with no watcher check and no wait for a comeback.
if ($ProcessId -gt 0) {
    $standIn = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if (-not $standIn) { Write-Host "No process $ProcessId."; exit 1 }
    $what = @{ crash = ('end it with exit code 0x{0:X8}' -f $exitCode); freeze = 'suspend it'; resume = 'resume it' }[$Mode]
    # ${what}, not $what: a question mark is a legal character of a variable's name, so "$what?" names "what?".
    if (-not (Confirm-Action "Process $ProcessId ($($standIn.ProcessName)): ${what}?")) { Write-Host 'Nothing done.'; exit 1 }
    $access = @{ crash = $CrashAccess; freeze = $FreezeAccess; resume = $ResumeAccess }[$Mode]
    $handle = Open-Target -Id $ProcessId -Access $access
    if ($handle -eq [IntPtr]::Zero) { exit 2 }
    try {
        switch ($Mode) {
            'crash' {
                if (-not (Invoke-Crash -Handle $handle)) { exit 2 }
                $ended = Wait-End -Handle $handle -Seconds 10
                if ($null -eq $ended) { Write-Host "Process $ProcessId did not end within 10 s."; exit 3 }
                Write-Host ("Process {0} ended with exit code 0x{1:X8}." -f $ProcessId, $ended)
                if ($ended -ne $exitCode) { exit 3 }
            }
            'freeze' {
                $status = [CrashRecoveryProbe.Native]::NtSuspendProcess($handle)
                if ($status -ne 0) { Write-Host ('NtSuspendProcess failed (0x{0:X8}).' -f $status); exit 2 }
                Write-Host "Process $ProcessId is suspended; -Mode resume -ProcessId $ProcessId resumes it."
            }
            'resume' {
                $status = [CrashRecoveryProbe.Native]::NtResumeProcess($handle)
                if ($status -ne 0) { Write-Host ('NtResumeProcess failed (0x{0:X8}).' -f $status); exit 2 }
                Write-Host "Process $ProcessId is resumed."
            }
        }
    }
    finally { [void] [CrashRecoveryProbe.Native]::CloseHandle($handle) }
    exit 0
}

$copies = Get-Copies
if ($copies.Apps.Count -eq 0) {
    Write-Host 'BetterClipboard is not running in this session. A crash watcher alone does not count: one that gave up keeps its icon, which starts BetterClipboard.'
    exit 1
}
if ($copies.Apps.Count -gt 1) {
    Write-Host 'More than one BetterClipboard runs in this session (an isolated instance next to the installed app?):'
    $copies.Apps | ForEach-Object { Write-Host ("  process {0}: {1}" -f $_.Id, (Format-Masked $_.CommandLine)) }
    Write-Host 'Nothing was done.'
    exit 1
}
$app = $copies.Apps[0]

if ($Mode -eq 'resume') {
    # Resuming needs no watcher: it is the way out of a freeze that nothing ended.
    if (-not (Confirm-Action "Resume BetterClipboard (process $($app.Id))?")) { Write-Host 'Nothing done.'; exit 1 }
    $handle = Open-Target -Id $app.Id -Access $ResumeAccess
    if ($handle -eq [IntPtr]::Zero) { exit 2 }
    try {
        $status = [CrashRecoveryProbe.Native]::NtResumeProcess($handle)
        if ($status -ne 0) { Write-Host ('NtResumeProcess failed (0x{0:X8}).' -f $status); exit 2 }
        Write-Host "BetterClipboard (process $($app.Id)) is resumed."
    }
    finally { [void] [CrashRecoveryProbe.Native]::CloseHandle($handle) }
    exit 0
}

$version = Get-Version $app.Path
$watcher = Get-WatcherOf -App $app -Watchers $copies.Watchers
if (-not $watcher) {
    Write-Host ("No crash watcher watches BetterClipboard {0} (process {1})." -f $version, $app.Id)
    Write-Host 'Crash recovery came with 0.2.15 (dev builds from 0.2.15-dev.17), and Settings > App > Restart after a crash must be on.'
    Write-Host 'Without a watcher a crash would leave BetterClipboard closed, so nothing was done.'
    exit 1
}
$logFolder = Get-LogFolder $watcher
$expected = if ($Mode -eq 'freeze') { [pscustomobject]@{ Restarts = $true; Meaning = 'stopped responding' } } else { Get-ExpectedOutcome $exitCode }
# An end someone chose leaves BetterClipboard closed, so there is no second round to make.
$rounds = if ($expected.Restarts) { $Times } else { 1 }
$timeout = if ($TimeoutSeconds -gt 0) { $TimeoutSeconds } elseif ($Mode -eq 'freeze') { $FreezeTimeout } else { $CrashTimeout }

Write-Host ("BetterClipboard {0}: process {1}, watched by process {2}." -f $version, $app.Id, $watcher.Id)
if ($Mode -eq 'crash') {
    $question = "Crash it with exit code 0x{0:X8}, {1} time(s)? The watcher reads that code as: {2}." -f $exitCode, $rounds, $expected.Meaning
    if ($expected.Restarts) { $question += ' It should start BetterClipboard again about 2 s later; the fifth crash or freeze within ten minutes makes it give up.' }
    else { $question += ' It should not start BetterClipboard again: start it from the Start menu afterwards.' }
}
else {
    # The keyboard part is Windows' rule for a low-level hook whose thread stops answering: it waits up to
    # LowLevelHooksTimeout (at most 1 s) for it once, then removes the hook without a word. The frozen app's hook
    # (the one that takes Win+V over) is on one of the suspended threads, so the owner feels it in every app.
    $question = ("Freeze it, {0} time(s)? Each time it does not answer for about a minute: the next key you type anywhere may wait up to a second while Windows drops its keyboard hook, Win+V may then open Windows' own panel, and copies made meanwhile may not be recorded. Then the watcher should end it and start it again." -f $rounds)
}
if (-not (Confirm-Action $question)) { Write-Host 'Nothing done.'; exit 1 }

$result = 0
for ($round = 1; $round -le $rounds; $round++) {
    if ($round -gt 1) {
        Start-Sleep -Seconds $PauseBetweenRounds
        $copies = Get-Copies
        if ($copies.Apps.Count -ne 1) { Write-Host 'BetterClipboard is no longer the one app it was; stopping here.'; $result = 3; break }
        $app = $copies.Apps[0]
        $watcher = Get-WatcherOf -App $app -Watchers $copies.Watchers
        if (-not $watcher) { Write-Host "No crash watcher watches the new BetterClipboard (process $($app.Id)); stopping here."; $result = 3; break }
    }
    if ($DelaySeconds -gt 0) {
        # Time to set the scene (CLAUDE.md section 2.85): the panel opened now is what the watcher reads at the end. The
        # app stays the same meanwhile; one quit meanwhile makes the open below fail, which the probe reports.
        Write-Host ''
        Write-Host ("Acting in {0} s: open the panel now (Win+V) to see it come back with BetterClipboard, or leave it closed." -f $DelaySeconds)
        Start-Sleep -Seconds $DelaySeconds
    }
    Write-Host ''
    Write-Host ("Round {0} of {1}: {2} BetterClipboard (process {3})." -f $round, $rounds, $(if ($Mode -eq 'crash') { 'crashing' } else { 'freezing' }), $app.Id)
    $sinceUtc = [DateTime]::UtcNow
    $handle = Open-Target -Id $app.Id -Access $(if ($Mode -eq 'crash') { $CrashAccess } else { $FreezeAccess })
    if ($handle -eq [IntPtr]::Zero) { $result = 2; break }
    try {
        $started = [Diagnostics.Stopwatch]::StartNew()
        if ($Mode -eq 'crash') {
            if (-not (Invoke-Crash -Handle $handle)) { $result = 2; break }
            $ended = Wait-End -Handle $handle -Seconds 10
        }
        else {
            $status = [CrashRecoveryProbe.Native]::NtSuspendProcess($handle)
            if ($status -ne 0) { Write-Host ('NtSuspendProcess failed (0x{0:X8}).' -f $status); $result = 2; break }
            $ended = Wait-End -Handle $handle -Seconds $timeout -Note 'still frozen; the watcher ends it after a minute without an answer'
            if ($null -eq $ended) {
                # Nothing ended it: never leave the owner's clipboard manager suspended.
                [void] [CrashRecoveryProbe.Native]::NtResumeProcess($handle)
                Write-Host ("Nothing ended it within {0} s, so the probe resumed it. The log:" -f $timeout)
                Show-Lines -LogFolder $logFolder -SinceUtc $sinceUtc
                $result = 3
                break
            }
        }
        if ($null -eq $ended) { Write-Host 'It did not end within 10 s.'; $result = 3; break }
        Write-Host ("It ended with exit code 0x{0:X8} after {1:0.0} s." -f $ended, $started.Elapsed.TotalSeconds)
        $outcome = Wait-Outcome -OldId $app.Id -LogFolder $logFolder -SinceUtc $sinceUtc -Seconds $timeout
        switch ($outcome.Outcome) {
            'back' {
                Write-Host ("Back: BetterClipboard {0}, process {1}, {2:0.0} s after the probe acted." -f (Get-Version $outcome.App.Path), $outcome.App.Id, $started.Elapsed.TotalSeconds)
                # The watcher passes --restore-panel exactly when the panel comes back (CLAUDE.md section 2.85).
                if ($outcome.App.CommandLine -match '(^|\s)--restore-panel(\s|$)') {
                    Write-Host 'It came back with its panel on screen: the panel was on screen, and this was the first crash or freeze within ten minutes.'
                }
                else { Write-Host 'It came back in the notification area (the panel was closed, or this was not the first crash or freeze within ten minutes).' }
                # The new process is seen before it writes its start line and adopts the watcher (about a second later):
                # wait for its crash-recovery line, so the log below shows the whole hand-over.
                $deadline = (Get-Date).AddSeconds(10)
                while ((Get-Date) -lt $deadline -and @(Read-LogLines -Folder $logFolder -SinceUtc $sinceUtc | Where-Object { $_ -match '\] Crash recovery' }).Count -eq 0) {
                    Start-Sleep -Milliseconds 250
                }
            }
            'gave up' { Write-Host "The watcher gave up: a notification ""BetterClipboard keeps crashing"" and an icon in the notification area that starts it." }
            'not started again' { Write-Host 'The watcher did not start it again.' }
            'program gone' { Write-Host 'The watcher found BetterClipboard''s program gone, and did not start it again.' }
            default { Write-Host ("Neither a new BetterClipboard nor a line of the watcher within {0} s." -f $timeout) }
        }
        Write-Host 'The log:'
        Show-Lines -LogFolder $logFolder -SinceUtc $sinceUtc
        $asExpected = if ($expected.Restarts) { $outcome.Outcome -in 'back', 'gave up' } else { $outcome.Outcome -eq 'not started again' }
        if (-not $asExpected) { $result = 3; break }
        if ($outcome.Outcome -ne 'back') { break }
    }
    finally { [void] [CrashRecoveryProbe.Native]::CloseHandle($handle) }
}
exit $result
