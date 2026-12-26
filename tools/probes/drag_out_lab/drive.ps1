<#
.SYNOPSIS
  Drives drag_out_lab inside a claude-desktops desktop: drags its rows into other programs with the mouse, and collects what each
  target received, what the lab was asked for and when, and whether the list still takes a click afterwards.

.DESCRIPTION
  Every mode is tried with every kind of card and every target. One line per case goes to standard output and to
  FOLDER\results.txt; the logs of every case stay in FOLDER. It moves the mouse and starts programs, so it refuses to run anywhere
  but in a disposable desktop.

.PARAMETER Lab
  The built DragOutLab.exe.

.PARAMETER Out
  The folder for the logs, the pictures and the files that are dragged. Made when it is missing.

.PARAMETER Modes
  The ways to start a drag, as DragOutLab.cs lists them: W1 is WinUI's own, W2p the one the panel uses.

.PARAMETER Cards
  What the rows hold: file, files, text, mixed.

.PARAMETER Targets
  Where to drop: receiver (a window that takes everything and logs it), explorer, edge, notepad, paint; group (a button of the lab
  itself), nothing (a place that takes no drop), esc (given up with the key).

.PARAMETER Slow
  How long the lab takes to make its data, in milliseconds: a big picture that is written first.

.PARAMETER Hide
  Lets the lab hide its window the moment the drag ends, as the panel goes away after a drop.

.PARAMETER Flick
  Lets go at once behind the threshold, before WinUI has begun the drag.

.PARAMETER Jump
  Takes the mouse to the target in one step instead of gliding there.

.PARAMETER Refuse
  Lets the lab's button say what a drop would do without taking one, as the panel's group icons do.

.PARAMETER Guard
  Lets the lab refuse every activation of its window while a drag runs. It does not help: Windows does not ask.

.PARAMETER Pictures
  Saves a picture of the screen during and after every case.

.EXAMPLE
  powershell -File drive.ps1 -Lab DragOutLab.exe -Modes W1,W2p -Cards file,text -Targets explorer,edge
#>
param(
    [Parameter(Mandatory)] [string] $Lab,
    [string] $Out = 'C:\lab\drag',
    [string[]] $Modes = @('W1', 'W1b', 'W2', 'W2p'),
    [string[]] $Cards = @('file', 'files', 'text', 'mixed'),
    [string[]] $Targets = @('receiver', 'explorer', 'edge', 'notepad', 'group', 'nothing', 'esc'),
    [int] $Slow = 0,
    [switch] $Hide,
    [switch] $Flick,
    [switch] $Jump,
    [switch] $Refuse,
    [switch] $Guard,
    [switch] $Pictures
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path 'C:\ProgramData\claude-desktop')) { throw 'Not a claude-desktops desktop: this moves the mouse.' }
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

/// <summary>The mouse, the Esc key and other programs' windows.</summary>
public static class Hand
{
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public MOUSEINPUT mi; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    delegate bool Visit(IntPtr window, IntPtr state);
    [DllImport("user32.dll")] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visit visit, IntPtr state);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out RECT area);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);

    static void Mouse(int x, int y, uint flags)
    {
        int width = GetSystemMetrics(0), height = GetSystemMetrics(1);
        var input = new INPUT { type = 0 };
        input.mi.dx = (int)Math.Ceiling(x * 65536.0 / width);
        input.mi.dy = (int)Math.Ceiling(y * 65536.0 / height);
        input.mi.dwFlags = flags | 0x8000;
        SendInput(1, new[] { input }, Marshal.SizeOf(typeof(INPUT)));
    }

    public static void Move(int x, int y) { Mouse(x, y, 0x0001); }
    public static void Down(int x, int y) { Mouse(x, y, 0x0001 | 0x0002); }
    public static void Up(int x, int y) { Mouse(x, y, 0x0001 | 0x0004); }
    public static void Click(int x, int y) { Move(x, y); Thread.Sleep(60); Down(x, y); Thread.Sleep(40); Up(x, y); Thread.Sleep(60); }

    /// <summary>Moves in many small steps, as a hand does.</summary>
    public static void Glide(int fromX, int fromY, int toX, int toY, int steps, int pause)
    {
        for (int step = 1; step <= steps; step++)
        {
            Move(fromX + (toX - fromX) * step / steps, fromY + (toY - fromY) * step / steps);
            Thread.Sleep(pause);
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
    [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int width, int height, uint step, IntPtr brush, uint flags);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);

    /// <summary>Draws the mouse pointer as it looks now, which a picture of the screen leaves out.</summary>
    public static void DrawPointer(IntPtr dc)
    {
        var info = new CURSORINFO { cbSize = Marshal.SizeOf(typeof(CURSORINFO)) };
        ICONINFO icon;
        if (!GetCursorInfo(ref info) || info.hCursor == IntPtr.Zero || !GetIconInfo(info.hCursor, out icon)) return;
        DrawIconEx(dc, info.x - icon.xHotspot, info.y - icon.yHotspot, info.hCursor, 0, 0, 0, IntPtr.Zero, 3);
        DeleteObject(icon.hbmMask); DeleteObject(icon.hbmColor);
    }

    public static void Escape() { keybd_event(0x1B, 1, 0, UIntPtr.Zero); Thread.Sleep(80); keybd_event(0x1B, 1, 2, UIntPtr.Zero); }

    public static string Title(IntPtr window) { var text = new StringBuilder(600); GetWindowText(window, text, 600); return text.ToString(); }
    public static string Class(IntPtr window) { var text = new StringBuilder(200); GetClassName(window, text, 200); return text.ToString(); }

    /// <summary>The first visible window whose class and title contain these words.</summary>
    public static IntPtr Find(string windowClass, string title)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((window, state) =>
        {
            if (IsWindowVisible(window) && Class(window).IndexOf(windowClass, StringComparison.OrdinalIgnoreCase) >= 0
                && Title(window).IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0) { found = window; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Puts a window in its place and on top of all others that are not always on top.</summary>
    public static void Place(IntPtr window, int x, int y, int width, int height)
    {
        ShowWindow(window, 9);
        SetWindowPos(window, new IntPtr(-1), x, y, width, height, 0x0010);
        SetWindowPos(window, new IntPtr(-2), x, y, width, height, 0x0010);
    }

    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr window, Visit visit, IntPtr state);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wide, IntPtr small, uint flags, uint milliseconds, out IntPtr answer);

    /// <summary>How long the text of a window's edit control is (Notepad's), or -1 without one.</summary>
    public static int EditLength(IntPtr window)
    {
        int length = -1;
        EnumChildWindows(window, (child, state) =>
        {
            string name = Class(child);
            if (IsWindowVisible(child) && (name.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase) || name == "Edit"))
            {
                IntPtr answer;
                SendMessageTimeout(child, 0x000E, IntPtr.Zero, IntPtr.Zero, 2, 2000, out answer);
                length = answer.ToInt32();
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return length;
    }
}
'@
[void][Hand]::SetProcessDpiAwarenessContext([IntPtr](-4))
New-Item -ItemType Directory -Force $Out | Out-Null
$drop = Join-Path $Out 'BC-TEST-here'
New-Item -ItemType Directory -Force $drop | Out-Null
$results = Join-Path $Out 'results.txt'

# Where the targets stand: right of the lab's window.
$X = 470; $Y = 40; $W = 640; $H = 520

<#
.SYNOPSIS
  Waits until a condition holds, looking every 40 ms, so that no step depends on how fast the desktop is.
.PARAMETER Condition
  What to wait for: anything that counts as true ends the wait.
.PARAMETER Milliseconds
  The longest wait.
.OUTPUTS
  What the condition returned, or nothing when the time was up.
#>
function Wait-For([scriptblock] $Condition, [int] $Milliseconds = 8000) {
    $end = [DateTime]::UtcNow.AddMilliseconds($Milliseconds)
    while ([DateTime]::UtcNow -lt $end) { $found = & $Condition; if ($found) { return $found }; Start-Sleep -Milliseconds 40 }
    return $null
}
<#
.SYNOPSIS
  Waits for a top-level window to appear.
.PARAMETER Class
  How its class name begins.
.PARAMETER Title
  A part of its title; empty for any.
.PARAMETER Milliseconds
  The longest wait: a program's first start in a fresh desktop takes tens of seconds.
.OUTPUTS
  Its handle, or nothing when it did not come.
#>
function Get-Window([string] $Class, [string] $Title, [int] $Milliseconds = 12000) {
    Wait-For { $seen = [Hand]::Find($Class, $Title); if ($seen -ne [IntPtr]::Zero) { $seen } } $Milliseconds
}
<#
.SYNOPSIS
  Saves the whole screen with the pointer in it, which a screen copy leaves out and a drag is judged by.
.PARAMETER Name
  The picture's name in the output folder, without its extension.
#>
function Save-Screen([string] $Name) {
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object Drawing.Bitmap $b.Width, $b.Height
    $g = [Drawing.Graphics]::FromImage($picture)
    $g.CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $dc = $g.GetHdc(); [Hand]::DrawPointer($dc); $g.ReleaseHdc($dc)
    $picture.Save((Join-Path $Out "$Name.png")); $g.Dispose(); $picture.Dispose()
}

$windows = @{}
<#
.SYNOPSIS
  Starts a target the first time it is needed and puts it at its place beside the lab; later it is only put there again.
.PARAMETER Target
  The target's name, one of -Targets.
.OUTPUTS
  Its window's handle; nothing for a program this desktop does not have, whose cases are then skipped.
#>
function Open-Target([string] $Target) {
    if ($windows[$Target]) { [Hand]::Place($windows[$Target], $X, $Y, $W, $H); return $windows[$Target] }
    $shown = $null
    switch ($Target) {
        'receiver' {
            $script:receiverLog = Join-Path $Out 'receiver.log'
            Remove-Item $script:receiverLog -ErrorAction SilentlyContinue
            # An earlier round's receiver writes into that round's folder, and its window would be found first.
            Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -like '*receiver.ps1*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
            [void](Wait-For { [Hand]::Find('WindowsForms', 'BC-TEST receiver') -eq [IntPtr]::Zero } 3000)
            Start-Process powershell -WindowStyle Hidden -ArgumentList "-NoProfile -STA -ExecutionPolicy Bypass -File `"$here\receiver.ps1`" `"$script:receiverLog`" $X $Y $W $H"
            $shown = Get-Window 'WindowsForms' 'BC-TEST receiver' 60000
        }
        'explorer' { Start-Process explorer.exe $drop; $shown = Get-Window 'CabinetWClass' 'BC-TEST-here' 60000 }
        'edge' {
            $edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
            if (-not $edge) { return $null }
            $page = ([Uri](Join-Path $here 'drop_page.html')).AbsoluteUri
            Start-Process $edge "--app=$page --user-data-dir=`"$Out\edge`" --no-first-run --no-default-browser-check --disable-sync"
            $shown = Get-Window 'Chrome_WidgetWin' 'BC-TEST' 60000
        }
        'notepad' { Start-Process notepad.exe; $shown = Get-Window 'Notepad' '' 60000 }
        'paint' { Start-Process mspaint.exe -ErrorAction SilentlyContinue; $shown = Get-Window 'MSPaintApp' '' 60000 }
    }
    if ($shown) { [Hand]::Place($shown, $X, $Y, $W, $H); Start-Sleep -Milliseconds 700 }
    $windows[$Target] = $shown
    return $shown
}

# Everything else out of the way: a maximized browser would take what is meant for Explorer.
(New-Object -ComObject Shell.Application).MinimizeAll()
Start-Sleep -Milliseconds 800

foreach ($target in $Targets) {
    # The program that has the keyboard: the target itself, else Explorer's folder.
    $window = Open-Target $(if ($target -in 'group', 'nothing', 'esc') { 'receiver' } else { $target })
    foreach ($mode in $Modes) {
        foreach ($kind in $Cards) {
            $name = "$mode-$kind-$target"
            if (-not $window) { $line = "$name | no such program here"; $line; Add-Content $results $line; continue }
            Get-ChildItem $drop | Remove-Item -Force -Recurse
            $log = Join-Path $Out "$name.log"
            Remove-Item $log -ErrorAction SilentlyContinue
            $titleBefore = [Hand]::Title($window)
            $textBefore = if ($target -eq 'notepad') { [Hand]::EditLength($window) } else { 0 }
            $receiverBefore = if (Test-Path "$Out\receiver.log") { @(Get-Content "$Out\receiver.log").Count } else { 0 }
            [Hand]::Place($window, $X, $Y, $W, $H)
            [Hand]::Click($X + [int]($W / 2), $Y + 12)
            $front = [bool](Wait-For { [Hand]::GetForegroundWindow() -eq $window } 1500)
            $options = "--mode $mode --cards $kind --log `"$log`" --slow $Slow" + $(if ($target -eq 'esc') { ' --esc' } else { '' }) + $(if ($Hide) { ' --hide' } else { '' }) + $(if ($Refuse) { ' --refuse' } else { '' }) + $(if ($Guard) { ' --guard' } else { '' })
            $process = Start-Process $Lab $options -PassThru
            $ready = Wait-For { if ((Test-Path $log) -and (Select-String -Path $log -Pattern 'ready mode' -Quiet)) { $true } } 20000
            if (-not $ready) { $line = "$name | the lab did not start"; $line; Add-Content $results $line; Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue; continue }
            $places = @{}
            foreach ($hit in Select-String -Path $log -Pattern 'place (\w+ \d+) (-?\d+),(-?\d+)') { $places[$hit.Matches[0].Groups[1].Value] = @([int]$hit.Matches[0].Groups[2].Value, [int]$hit.Matches[0].Groups[3].Value) }
            $from = $places['row 2']
            $to = switch ($target) { 'group' { $places['group 1'] } 'nothing' { @(($places['row 5'][0]), ($places['row 5'][1])) } default { @(($X + [int]($W / 2)), ($Y + [int]($H / 2))) } }
            $mark = @(Get-Content $log).Count
            [Hand]::Move($from[0], $from[1]); Start-Sleep -Milliseconds 120
            if ($Flick) {
                # A quick hand: the button is up again before a picture can be drawn.
                [Hand]::Down($from[0], $from[1]); Start-Sleep -Milliseconds 30
                [Hand]::Glide($from[0], $from[1], $to[0], $to[1], 4, 4)
            } elseif ($Jump) {
                # Out of the window in one step: the list sees no move of this drag, then the hand rests over the target.
                [Hand]::Down($from[0], $from[1]); Start-Sleep -Milliseconds 60
                [Hand]::Move($to[0], $to[1]); Start-Sleep -Milliseconds 700
                [Hand]::Glide($to[0], $to[1], $to[0] + 12, $to[1] + 12, 4, 30); Start-Sleep -Milliseconds 200
            } else {
                [Hand]::Down($from[0], $from[1]); Start-Sleep -Milliseconds 90
                [Hand]::Glide($from[0], $from[1], $to[0], $to[1], 24, 16)
                Start-Sleep -Milliseconds 250
            }
            if ($Pictures) { Save-Screen "$name-during" }
            if ($target -eq 'esc') { [Hand]::Escape(); Start-Sleep -Milliseconds 400 }
            [Hand]::Up($to[0], $to[1])
            $ended = Wait-For { if (Select-String -Path $log -Pattern ' END ' -Quiet) { $true } } (5000 + $Slow)
            if ($target -eq 'explorer' -and (Select-String -Path $log -Pattern 'result=Copy|DropResult=Copy' -Quiet)) {
                # Explorer copies on its own time.
                [void](Wait-For { @(Get-ChildItem $drop).Count -gt 0 } 4000)
            }
            Start-Sleep -Milliseconds 700
            if ($Pictures) { Save-Screen "$name-after" }
            # The list must still take a click, whatever the drag did to the pointer.
            $other = $places['row 4']
            [Hand]::Click($other[0], $other[1]); Start-Sleep -Milliseconds 250
            $lines = @(Get-Content $log | Select-Object -Skip $mark)
            $after = [bool]($lines -match 'click row 4')
            $got = switch ($target) {
                'explorer' { 'files here: ' + ((Get-ChildItem $drop | ForEach-Object { $_.Name + ':' + $_.Length }) -join ', ') }
                'edge' { $t = [Hand]::Title($window); if ($t -eq $titleBefore) { 'title unchanged' } else { $t } }
                'notepad' { 'characters ' + $textBefore + ' -> ' + [Hand]::EditLength($window) + '; title ' + [Hand]::Title($window) }
                'paint' { [Hand]::Title($window) }
                default { (@(Get-Content "$Out\receiver.log" | Select-Object -Skip $receiverBefore) | ForEach-Object { $_.Substring(13) }) -join ' // ' }
            }
            $asked = ($lines | Where-Object { $_ -match 'asked for' } | ForEach-Object { ($_ -replace '^\s*(\d+) ms.*asked for (.+?); left button (\w+).*$', '$2@$1($3)') }) -join ' '
            $end = ($lines | Where-Object { $_ -match ' END ' } | ForEach-Object { $_ -replace '^.* END ', '' }) -join ' / '
            $begin = ($lines | Where-Object { $_ -match ' begin ' } | ForEach-Object { ($_.Trim() -split ' ')[0] }) -join ','
            $other = ($lines | Where-Object { $_ -match 'group \d|in front|window |UNHANDLED|FAILED|failed|Esc seen|pointer |picture |click ' } | ForEach-Object { $_.Substring(17).Trim() }) -join '; '
            $line = "$name | front=$front begin=$begin | $got | asked: $asked | $(if ($ended) { $end } else { 'NO END' }) | click after: $after | $other"
            $line
            Add-Content $results $line
            Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
            Start-Sleep -Milliseconds 200
        }
    }
}
