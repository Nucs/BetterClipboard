<#
.SYNOPSIS
    Replays the settings lock, clipboard contention, fast paste, Ctrl+F and burst checks in a disposable Windows Fleet VM.
.DESCRIPTION
    Run under Windows PowerShell 5.1 with -STA, once per case in a new shell. The app directory needs the
    unpackaged Windows release and bclip.exe. Paste and CtrlF need the separate published tools/e2e/PasteTarget.cs.
    Every run creates a fresh BC-TEST profile. The VM clipboard is replaced with synthetic text. The script
    does not stop an existing instance. Dispose of the test VM after collecting the results.
.PARAMETER Case
    Pause holds settings.json for slightly over five minutes. Ole checks delayed rendering with and without
    a message pump. Burst counts distinct cards in the CLI. Paste tests which of two similar cards reaches
    the target. See audit.md for the controls and interpretation.
.PARAMETER AppDir
    Directory containing the two unpackaged executables.
.PARAMETER PasteTarget
    Absolute path of the test-only PasteTarget executable. Used for Paste and CtrlF.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Pause','Ole','Burst','Paste','CtrlF')][string]$Case,
    [string]$AppDir='C:\QA\rc',
    [string]$PasteTarget='C:\QA\probes\PasteTarget.exe'
)
$ErrorActionPreference='Stop'
if (!(Test-Path -LiteralPath 'C:\ProgramData\claude-desktop') -or [Threading.Thread]::CurrentThread.ApartmentState -ne 'STA'){
    throw 'Requires a disposable Windows Fleet VM and Windows PowerShell -STA.'
}
if (Get-Process BetterClipboard -ErrorAction SilentlyContinue){throw 'Start on an idle test desktop.'}
$app=(Resolve-Path -LiteralPath (Join-Path $AppDir BetterClipboard.exe)).Path
$cli=(Resolve-Path -LiteralPath (Join-Path $AppDir bclip.exe)).Path
$data=Join-Path $env:TEMP ('BC-TEST-'+[guid]::NewGuid().ToString('N'))
$env:BETTERCLIPBOARD_DATA_DIR=$data
$env:BETTERCLIPBOARD_RUNMRU_KEY='Software\BC-TEST\RunMRU'
foreach($folder in 'SHAREX','SCREENSHOTS','CLAUDE','CODEX','NOTEPADPP','PSREADLINE'){
    [Environment]::SetEnvironmentVariable("BETTERCLIPBOARD_${folder}_DIR",(Join-Path $data $folder))
}
New-Item -ItemType Directory -Path $data|Out-Null
& $app --set-update-check off | Out-Null
if ($LASTEXITCODE -ne 0){throw 'Could not prepare profile'}
$file=Join-Path $data 'settings.json'
$s=Get-Content -LiteralPath $file -Raw|ConvertFrom-Json
$s.LanguageChosen=$true
$s.EnableCommandLine=$true
$s.ImportWindowsHistoryOnStartup=$false
$s.IsCapturePaused=($Case -eq 'Pause')
if($s.PSObject.Properties['ErrorReports']){$s.ErrorReports='off'}
[IO.File]::WriteAllText($file,($s|ConvertTo-Json -Depth 12))
"case=$Case version=$((Get-Item -LiteralPath $app).VersionInfo.ProductVersion)"
$primary=$null
$target=$null
function Start-TestInstance {
    $script:primary=Start-Process $app -ArgumentList '--background' -PassThru
}
function Stop-TestInstance {
    & $app --exit |Out-Null
    if($script:primary -and !$script:primary.WaitForExit(17500)){throw 'Exit timeout'}
}
function Get-Hits([string]$query){
    $r=& $cli search $query -n 1000 --json | ConvertFrom-Json
    if(!$r -or (!$r.ok -and $r.errorCode -ne 'not_found')){throw 'Search failed'}
    return @($r.items|Where-Object{$_}).Count
}
function Wait-TestInstance {
    $end=(Get-Date).AddSeconds(35)
    do{
        if($primary.HasExited){throw 'Startup failed'}
        Start-Sleep -Milliseconds 500
        # PowerShell 5.1 promotes a native stderr line to an error even with 2>$null.
        # During the transition out of fallback, the pipe is deliberately closed.
        try {
            $response=& $cli status --json 2>&1
            if($LASTEXITCODE -ne 0){continue}
        } catch [System.Management.Automation.RemoteException] {
            continue
        }
        $status=($response | ConvertFrom-Json).status
        if($status -and $status.capturePaused -eq ($Case -eq 'Pause')){return}
    }while((Get-Date) -lt $end)
    throw 'Timed out waiting for command line and settings'
}
Add-Type -TypeDefinition @"
using System;
using System.Diagnostics;
using System.Threading;
using System.Runtime.InteropServices;
public static class BCKeys {
 [DllImport("user32.dll")] static extern void keybd_event(byte k,byte scan,int flags,UIntPtr extra);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int cloaked,int len);
 [DllImport("user32.dll")] static extern bool EnumWindows(WP cb,IntPtr p);
 [DllImport("user32.dll")] static extern int GetWindowText(IntPtr h,System.Text.StringBuilder s,int c);
 delegate bool WP(IntPtr h,IntPtr p);
 public static bool Open(int pid){
   bool shown=false;
   EnumWindows(delegate(IntPtr h,IntPtr p){
      uint owner; GetWindowThreadProcessId(h,out owner); if(owner!=pid)return true;
      var s=new System.Text.StringBuilder(90); GetWindowText(h,s,90);int mask;
      if(s.ToString()=="BetterClipboard" && DwmGetWindowAttribute(h,14,out mask,4)==0 && mask==0)shown=true;
      return true;
   },IntPtr.Zero);
   return shown;
 }
 public static void Tap(byte k,byte mod){
    if(mod!=0)keybd_event(mod,0,0,UIntPtr.Zero);
    keybd_event(k,0,0,UIntPtr.Zero); keybd_event(k,0,2,UIntPtr.Zero);
    if(mod!=0)keybd_event(mod,0,2,UIntPtr.Zero);
 }

 [DllImport("user32.dll")]static extern bool OpenClipboard(IntPtr a);
 [DllImport("user32.dll")]static extern bool CloseClipboard();
 [DllImport("user32.dll")]static extern bool EmptyClipboard();
 [DllImport("user32.dll")]static extern IntPtr SetClipboardData(uint fmt,IntPtr mem);
 [DllImport("kernel32.dll")]static extern IntPtr GlobalAlloc(uint f,UIntPtr s);
 [DllImport("kernel32.dll")]static extern IntPtr GlobalLock(IntPtr mem);
 [DllImport("kernel32.dll")]static extern bool GlobalUnlock(IntPtr mem);
 public static void Copy(string value){
   var b=System.Text.Encoding.Unicode.GetBytes(value+"\0");
   IntPtr mem=GlobalAlloc(2,(UIntPtr)b.Length);var p=GlobalLock(mem);Marshal.Copy(b,0,p,b.Length);GlobalUnlock(mem);
   int i=0;while(!OpenClipboard(IntPtr.Zero)){if(++i>200)throw new Exception("Clipboard held");Thread.Sleep(2);}
   try{if(!EmptyClipboard() || SetClipboardData(13,mem)==IntPtr.Zero)throw new Exception("Copy failed");}finally{CloseClipboard();}
 }
 public static double Fire(int delay){
    var sw=Stopwatch.StartNew();Tap(86,91);
    while(sw.Elapsed.TotalMilliseconds<delay)Thread.SpinWait(30);
    var actual=sw.Elapsed.TotalMilliseconds;Tap(81,0);return actual;
 }
}
"@

# Use a direct write. A failing OLE flush in a clipboard writer would confound the paused-capture case.
function Invoke-PauseCheck {
    $handle=[IO.File]::Open($file,'Open','ReadWrite','None')
    try{
        Start-TestInstance
        $watch=[Diagnostics.Stopwatch]::StartNew()
        do{
            if($primary.HasExited){throw 'Unexpected early exit'}
            Start-Sleep 1
            $log=Get-ChildItem "$data\logs\*.log" -ErrorAction SilentlyContinue | Get-Content
            if($log -match 'running on the defaults'){break}
        }while($watch.Elapsed.TotalSeconds -lt 307)
        Start-Sleep 3
        "elapsed before locked copy in seconds=$([int]$watch.Elapsed.TotalSeconds) reported fallback=$([bool]($log -match 'running on the defaults'))"
        [BCKeys]::Copy('BC-TEST-HeldMarker')
        Start-Sleep 3
    }finally{$handle.Dispose()}
    # Give the five-second settings read timer a full tick before polling the pipe.
    Start-Sleep -Seconds 6
    Wait-TestInstance
    [BCKeys]::Copy('BC-TEST-UnlockedMarker')
    Start-Sleep 2
    "paused=True heldHits=$(Get-Hits HeldMarker) controlHits=$(Get-Hits UnlockedMarker)"
    Stop-TestInstance
    Start-TestInstance
    Wait-TestInstance
    "after restart paused=True heldHits=$(Get-Hits HeldMarker) controlHits=$(Get-Hits UnlockedMarker)"
}
# SetDataObject(false) installs a delayed producer. Compare flushing while the listener
# holds the clipboard against servicing queued render requests before flushing.
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @"
using System;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
public class BCObserve {
 [DllImport("user32")] static extern IntPtr GetOpenClipboardWindow();
 [DllImport("user32")] static extern IntPtr GetClipboardOwner();
 [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
 [DllImport("user32")] static extern int GetClassName(IntPtr h,StringBuilder buf,int len);
 [DllImport("ole32.dll")] static extern int OleFlushClipboard();
 public static void Check(int bc,bool pump){
    int held=0,failures=0,recovered=0;
    for(int i=0;i<20;i++){
      Clipboard.SetDataObject("BC-TEST-render-"+bc+"-"+pump+"-"+i,false);
      var sw=Stopwatch.StartNew();
      do{
        uint id;IntPtr h=GetOpenClipboardWindow();
        if(h!=IntPtr.Zero && GetWindowThreadProcessId(h,out id)!=0 && id==bc){
          held++;break;
        }
        Thread.Sleep(1);
      }while(sw.ElapsedMilliseconds<50);
      if(pump){for(int j=0;j<10;j++){Application.DoEvents();Thread.Sleep(3);}}
      int hr=OleFlushClipboard();
      if(hr!=0){
        failures++;
        for(int j=0;j<10;j++){Application.DoEvents();Thread.Sleep(3);}
        var hr2=OleFlushClipboard();
        if(hr2==0)recovered++;
        if(failures==1)Console.WriteLine("first hr={0:X8} retry={1:X8}",hr,hr2);
      }
      Application.DoEvents();Thread.Sleep(30);
    }
    Console.WriteLine("BCpid={0} pumpBefore={1} n=20 opensByBC={2} failedFlush={3} retrySucceededAfterPumping={4}",bc,pump,held,failures,recovered);
 }
}
"@

function Invoke-OleCheck {
    [BCObserve]::Check(0,$false)
    foreach($pause in $false,$true){
        $s=Get-Content -LiteralPath $file -Raw|ConvertFrom-Json
        $s.IsCapturePaused=$pause
        [IO.File]::WriteAllText($file,($s|ConvertTo-Json -Depth 14))
        Start-TestInstance
        Start-Sleep -Seconds 5
        $status=(& $cli status --json|ConvertFrom-Json).status
        if(!$status -or $status.capturePaused -ne $pause){throw 'Unexpected capture state'}
        "pid=$($primary.Id) paused=$($status.capturePaused)"
        [BCObserve]::Check($primary.Id,$false)
        [BCObserve]::Check($primary.Id,$true)
        Stop-TestInstance
    }
}

# Count only unique text markers, using the last marker as a queue completion check.
function Send-Batch([string]$tag,[int]$amount,[int]$gap){
    $t=[Diagnostics.Stopwatch]::StartNew()
    $min=100000
    $last=-1
    for($i=1;$i -le $amount;$i++){
        $text="BC-TEST-$tag-$($i.ToString('D4'))"
        while($last -ge 0 -and $t.Elapsed.TotalMilliseconds-$last -lt $gap){[Threading.Thread]::SpinWait(20)}
        $now=$t.Elapsed.TotalMilliseconds
        if($last -ge 0){$min=[Math]::Min([double]$min,[double]($now-$last))}
        [BCKeys]::Copy($text)
        $last=$t.Elapsed.TotalMilliseconds
    }
    $elapsed=$t.ElapsedMilliseconds
    $limit=(Get-Date).AddSeconds(20)
    do{Start-Sleep -Milliseconds 350;$tail=Get-Hits "$tag-$($amount.ToString('D4'))"}until($tail -or (Get-Date) -gt $limit)
    "$tag sent=$amount stored=$(Get-Hits $tag) gapMs=$gap minMs=$([math]::Round($min,3)) elapsedMs=$elapsed last=$tail"
}

# Guard each round. A checked target must own the keyboard before any input begins.
function Confirm-Target { if([BCKeys]::GetForegroundWindow() -ne $target.MainWindowHandle){throw 'Lost target'} }
function Wait-Panel([bool]$want){
    $sw=[diagnostics.stopwatch]::StartNew()
    while([BCKeys]::Open($primary.Id) -ne $want){if($sw.ElapsedMilliseconds -gt 2500){throw "panel expected $want"}; Start-Sleep -Milliseconds 10}
}
function Clear-Target{
    Confirm-Target
    [BCKeys]::Tap(65,17);[BCKeys]::Tap(8,0)
}

function Invoke-PasteCheck {
    foreach($delay in 100,0,2,5,15,50){
        foreach($i in 1..4){
            Wait-Panel $false;Clear-Target
            [BCKeys]::Copy("BC-TEST qpine intended")
            Start-Sleep -Milliseconds 150
            [BCKeys]::Copy("BC-TEST pine decoy")
            Start-Sleep -Milliseconds 200;Confirm-Target
            $ms=[BCKeys]::Fire($delay);Wait-Panel $true
            Start-Sleep -Milliseconds 85
            foreach($k in 80,73,78,69,13){[BCKeys]::Tap($k,0); Start-Sleep -Milliseconds 24}
            Wait-Panel $false;Start-Sleep -Milliseconds 580
            $s=$null
            foreach($n in 1..10){try{$s=[IO.File]::ReadAllText($mirror);break}catch [IO.IOException]{Start-Sleep -Milliseconds 12}}
            if($null -eq $s){throw 'No target read'}
            "delay=$delay actual=$([Math]::Round($ms,2)) round=$i correct=$($s -ceq 'BC-TEST qpine intended') decoy=$($s.Contains('decoy')) leakedQ=$($s.StartsWith('q')) targetLength=$($s.Length)"
        }
    }
}

function Invoke-CtrlFCheck {
    $delays=@(150,0,0,5,15,30,60)
    foreach($i in 1..35){
        $lag=$delays[($i-1)%$delays.Count]
        Wait-Panel $false;Clear-Target;Start-Sleep -Milliseconds 120;Confirm-Target
        [BCKeys]::Tap(86,91);Wait-Panel $true;Start-Sleep -Milliseconds 180
        Confirm-Target
        [BCKeys]::Tap(70,17)
        $sw=[Diagnostics.Stopwatch]::StartNew()
        while($sw.Elapsed.TotalMilliseconds -lt $lag){[Threading.Thread]::SpinWait(20)}
        foreach($key in 66,85,82){[BCKeys]::Tap($key,0)}
        Start-Sleep -Milliseconds 560
        $s=$null
        foreach($n in 1..10){try{$s=[IO.File]::ReadAllText($mirror);break}catch [IO.IOException]{Start-Sleep -Milliseconds 12}}
        if($null -eq $s){throw 'No target read'}
        $targetHasFocus=([BCKeys]::GetForegroundWindow() -eq $target.MainWindowHandle)
        "round=$i lag=$lag targetFocus=$targetHasFocus targetLength=$($s.Length) suffixBUR=$($s.EndsWith('bur'))"
        [BCKeys]::Tap(27,0);Start-Sleep -Milliseconds 170
        if([BCKeys]::Open($primary.Id)){[BCKeys]::Tap(27,0)}
        Start-Sleep -Milliseconds 180
        if([BCKeys]::Open($primary.Id)){"Stuck after two Esc";break}
    }
}

try{
    switch($Case){
        'Pause' { Invoke-PauseCheck }
        'Ole' { Invoke-OleCheck }
        'Burst' {
            Start-TestInstance
            Wait-TestInstance
            foreach($j in 1..2){
                Send-Batch "highFreq12_$j" 150 12
                Send-Batch "highFreq5_$j" 250 5
                Send-Batch "highFreq2_$j" 250 2
                Send-Batch "highFreq0_$j" 250 0
            }
        }
        default {
            if(Get-Process PasteTarget -ErrorAction SilentlyContinue){throw 'Close the previous test target first'}
            Start-TestInstance
            Wait-TestInstance
            [BCKeys]::Copy('BC-TEST initial card')
            Start-Sleep -Seconds 4
            $mirror=Join-Path $data 'pasted.txt'
            $target=Start-Process -FilePath $PasteTarget -ArgumentList ('"'+$mirror+'" 240') -PassThru
            $limit=(Get-Date).AddSeconds(20)
            do{
                Start-Sleep -Milliseconds 200
                $target.Refresh()
            }until(((Test-Path $mirror) -and $target.MainWindowHandle -ne 0 -and [BCKeys]::GetForegroundWindow() -eq $target.MainWindowHandle) -or (Get-Date) -gt $limit)
            if($target.MainWindowHandle -eq 0){throw 'No target window'}
            Confirm-Target
            if($Case -eq 'Paste'){Invoke-PasteCheck}else{Invoke-CtrlFCheck}
        }
    }
}finally{
    if($target -and !$target.HasExited){[void]$target.CloseMainWindow()}
    if($primary -and !$primary.HasExited){Stop-TestInstance}
}
