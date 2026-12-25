<#
.SYNOPSIS
    Replays the settings lock, clipboard contention, fast paste, Ctrl+F and burst checks in a disposable Windows Fleet VM.
    Fails on policy bypass, OLE errors, misdirected input, missed final copies or Settings behind a panel.
.DESCRIPTION
    Run under Windows PowerShell 5.1 with -STA, once per case in a new shell. The app directory needs the
    unpackaged Windows release and bclip.exe. Paste, Activation, Mirror, Summon and CtrlF need the separate published tools/e2e/PasteTarget.cs.
    Every run creates a fresh BC-TEST profile. The VM clipboard is replaced with synthetic text. The script
    does not stop an existing instance. Dispose of the test VM after collecting the results.
.PARAMETER Case
    Pause and Ignore each hold settings.json for slightly over five minutes. Ole checks delayed rendering with and without
    a message pump. Burst counts distinct cards in the CLI. Paste tests which of two similar cards reaches
    the target. Mirror checks the editor while a reader holds its output file open.
    Activation repeats the 5 ms focus-taking race and checks dismissal on an app switch.
    Summon reopens after a held shortcut repeats. CtrlF checks search after activation. Settings checks secondary activation.
.PARAMETER TakeFocus
    Repeat the Paste case with native foreground activation, instead of leaving the target focused.
.PARAMETER AppDir
    Directory containing the two unpackaged executables.
.PARAMETER PasteTarget
    Absolute path of the test-only PasteTarget executable. Used for Paste, Activation, Mirror, Summon and CtrlF.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Pause','Ignore','Ole','Burst','Paste','Activation','Mirror','Summon','CtrlF','Settings')][string]$Case,
    [string]$AppDir='C:\QA\rc',
    [switch]$TakeFocus,
    [string]$PasteTarget='C:\QA\probes\PasteTarget.exe'
)
$ErrorActionPreference='Stop'
if ($Case -eq 'Summon' -and [IntPtr]::Size -ne 8){throw 'The SendInput probe requires x64 PowerShell.'}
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
if($TakeFocus -and $Case -ne 'Paste'){throw 'TakeFocus applies only to Paste'}
$s.LeaveFocusInApp=(!$TakeFocus -and $Case -ne 'Activation')
$s.EnableCommandLine=$true
$s.ImportWindowsHistoryOnStartup=$false
$s.IsCapturePaused=($Case -eq 'Pause')
if($Case -eq 'Ignore'){$s.IgnoredApps=@('powershell.exe')}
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
function Wait-TestInstance([bool]$paused=($Case -eq 'Pause')) {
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
        if($status -and $status.capturePaused -eq $paused){return}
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
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 public static bool Open(int pid){ return Visible(pid).Length>0; }
 public static IntPtr[] Visible(int pid){
   var shown=new System.Collections.Generic.List<IntPtr>();
   EnumWindows(delegate(IntPtr h,IntPtr p){
      uint owner; GetWindowThreadProcessId(h,out owner); if(owner!=pid)return true;
      var s=new System.Text.StringBuilder(90); GetWindowText(h,s,90);int mask;
      if(IsWindowVisible(h) && s.ToString()=="BetterClipboard" && DwmGetWindowAttribute(h,14,out mask,4)==0 && mask==0)shown.Add(h);
      return true;
   },IntPtr.Zero);
   return shown.ToArray();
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
 public static void CompetingRead(){
    // Reopen as a second reader without publishing a new clipboard state.
    if(!OpenClipboard(IntPtr.Zero))return;
    try{var sw=Stopwatch.StartNew();while(sw.Elapsed.TotalMilliseconds<0.8)Thread.SpinWait(25);}
    finally{CloseClipboard();}
 }
 // A single SendInput call, as used by the Windows Fleet desktop agent. x64 QA guest.
 [StructLayout(LayoutKind.Explicit,Size=40)]
 struct Key {
   [FieldOffset(0)] public int type;
   [FieldOffset(8)] public ushort code;
   [FieldOffset(10)] public ushort scan;
   [FieldOffset(12)] public uint flags;
 }
 [DllImport("user32.dll")] static extern uint SendInput(uint count, Key[] keys, int size);
 [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint vk, uint mode);
 static Key Event(int code){
   uint k=(uint)Math.Abs(code);
   return new Key{type=1,code=(ushort)k,scan=(ushort)MapVirtualKeyW(k,0),flags=(k==91||k==92?1u:0u)|(code<0?2u:0u)};
 }
 public static void Events(params int[] codes) {
   Key[] input=Array.ConvertAll(codes,Event);
   if(SendInput((uint)input.Length,input,40)!=input.Length)throw new Exception("SendInput refused the test keys");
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
        if(!($log -match 'running on the defaults')){throw 'Fallback was not exercised'}
        if($Case -eq 'Ignore'){
            [Windows.Forms.Clipboard]::SetText('BC-TEST-HeldMarker')
        }else{
            [BCKeys]::Copy('BC-TEST-HeldMarker')
        }
        Start-Sleep 3
    }finally{$handle.Dispose()}
    # Give the five-second settings read timer a full tick before polling the pipe.
    Start-Sleep -Seconds 6
    Wait-TestInstance
    if($Case -eq 'Ignore'){
        [Windows.Forms.Clipboard]::SetText('BC-TEST-UnlockedMarker')
        Start-Sleep 2
        # The ownerless writer is attributed to the foreground test terminal.
        [BCKeys]::Copy('BC-TEST-AllowedMarker')
        Wait-Card AllowedMarker
    }else{
        [BCKeys]::Copy('BC-TEST-UnlockedMarker')
    }
    Start-Sleep 2
    "paused=$($Case -eq 'Pause') heldHits=$(Get-Hits HeldMarker) controlHits=$(Get-Hits UnlockedMarker) allowed=$(Get-Hits AllowedMarker)"
    if((Get-Hits HeldMarker) -or (Get-Hits UnlockedMarker)){throw 'Excluded text captured'}
    Stop-TestInstance
    Start-TestInstance
    Wait-TestInstance
    "after restart paused=$($Case -eq 'Pause') heldHits=$(Get-Hits HeldMarker) controlHits=$(Get-Hits UnlockedMarker) allowed=$(Get-Hits AllowedMarker)"
    if((Get-Hits HeldMarker) -or (Get-Hits UnlockedMarker)){throw 'Excluded text persisted'}
    if($Case -eq 'Ignore' -and (Get-Hits AllowedMarker) -ne 1){throw 'Allowed text missing after restart'}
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
 public static int Check(int bc,bool pump){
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
    return failures;
 }
}
"@

function Invoke-OleCheck {
    if([BCObserve]::Check(0,$false)){throw 'System clipboard control failed'}
    foreach($pause in $false,$true){
        $s=Get-Content -LiteralPath $file -Raw|ConvertFrom-Json
        $s.IsCapturePaused=$pause
        [IO.File]::WriteAllText($file,($s|ConvertTo-Json -Depth 14))
        Start-TestInstance
        Wait-TestInstance $pause
        "pid=$($primary.Id) paused=$pause"
        $errors=[BCObserve]::Check($primary.Id,$false)
        $errors+=[BCObserve]::Check($primary.Id,$true)
        if($errors){throw "OLE flush failures $errors"}
        $label="BC-TEST-regular-$pause"
        foreach($n in 1..60){
            [Windows.Forms.Clipboard]::SetText("$label-$n")
            Start-Sleep -Milliseconds 60
        }
        $deadline=(Get-Date).AddSeconds(12)
        do{$last=Get-Hits "$label-60"}until($pause -or $last -eq 1 -or (Get-Date) -gt $deadline)
        $count=Get-Hits $label
        "SetText writes=60 stored=$count last=$last"
        if(($pause -and $count) -or (!$pause -and !$last)){throw 'Wrong OLE capture state'}
        Stop-TestInstance
    }
}

# Count only unique text markers, using the last marker as a queue completion check.
function Send-Batch([string]$tag,[int]$amount,[int]$gap,[switch]$competing){
    $t=[Diagnostics.Stopwatch]::StartNew()
    $min=100000
    $last=-1
    for($i=1;$i -le $amount;$i++){
        $text="BC-TEST-$tag-$($i.ToString('D4'))"
        while($last -ge 0 -and $t.Elapsed.TotalMilliseconds-$last -lt $gap){[Threading.Thread]::SpinWait(20)}
        $now=$t.Elapsed.TotalMilliseconds
        if($last -ge 0){$min=[Math]::Min([double]$min,[double]($now-$last))}
        [BCKeys]::Copy($text)
        if($competing){[BCKeys]::CompetingRead()}
        $last=$t.Elapsed.TotalMilliseconds
    }
    $elapsed=$t.ElapsedMilliseconds
    $limit=(Get-Date).AddSeconds(20)
    do{Start-Sleep -Milliseconds 350;$tail=Get-Hits "$tag-$($amount.ToString('D4'))"}until($tail -or (Get-Date) -gt $limit)
    if(!$tail){throw "Missed final copy of $tag"}
    "$tag sent=$amount stored=$(Get-Hits $tag) gapMs=$gap minMs=$([math]::Round($min,3)) elapsedMs=$elapsed last=$tail"
}

# Guard each round. A checked target must own the keyboard before any input begins.
function Confirm-Target { if([BCKeys]::GetForegroundWindow() -ne $target.MainWindowHandle){throw 'Lost target'} }
function Wait-Panel([bool]$want){
    $sw=[diagnostics.stopwatch]::StartNew()
    while([BCKeys]::Open($primary.Id) -ne $want){if($sw.ElapsedMilliseconds -gt 6000){throw "panel expected $want"}; Start-Sleep -Milliseconds 10}
}
function Clear-Target{
    Confirm-Target
    [BCKeys]::Tap(65,17);[BCKeys]::Tap(8,0)
}

function Wait-Card([string]$query) {
    $limit=(Get-Date).AddSeconds(15)
    do{if((Get-Hits $query) -gt 0){return}}while((Get-Date) -lt $limit)
    throw 'Missing test card'
}
function Read-Target {
    $limit=(Get-Date).AddSeconds(4)
    do{
        try{return [IO.File]::ReadAllText($mirror)}catch [IO.IOException]{Start-Sleep -Milliseconds 12}
    }while((Get-Date) -lt $limit)
    throw 'No target read'
}
function Invoke-SummonCheck {
    # Hold V through the first opening and release Win. A repeat now looks like a search key
    # to the newly installed panel hook. The original shortcut hook still needs the release.
    [BCKeys]::Copy('BC-TEST-RichControl')
    Wait-Card RichControl
    foreach($round in 1..6){
        Wait-Panel $false;Clear-Target;Start-Sleep -Milliseconds 350;Confirm-Target
        if((Read-Target).Length){throw 'Test target did not clear'}
        [BCKeys]::Events(91,86,-91)
        try{
            Wait-Panel $true
            Start-Sleep -Milliseconds 560
            [BCKeys]::Events(86)
        }finally{[BCKeys]::Events(-86)}
        Start-Sleep -Milliseconds 200
        [BCKeys]::Tap(27,0);Start-Sleep -Milliseconds 250
        if([BCKeys]::Open($primary.Id)){[BCKeys]::Tap(27,0)}
        Wait-Panel $false;Start-Sleep -Milliseconds 350;Confirm-Target

        # On alternate trials an unassigned mask key suppresses Start, like a shortcut remapper.
        # Without the mask a stranded shortcut can open Start. Do not send text to that window.
        $masked=($round%2 -eq 1)
        if($masked){[BCKeys]::Events(91,86,-86,232,-232,-91)}else{[BCKeys]::Events(91,86,-86,-91)}
        Wait-Panel $true;Start-Sleep -Milliseconds 100;Confirm-Target
        foreach($letter in 'RICHCONTROL'.ToCharArray()){
            [BCKeys]::Tap([byte]$letter,0)
            Start-Sleep -Milliseconds 25
        }
        Start-Sleep -Milliseconds 320
        [BCKeys]::Tap(13,16)
        Wait-Panel $false
        $limit=(Get-Date).AddSeconds(3)
        do{Start-Sleep -Milliseconds 70;$value=Read-Target}until($value -or (Get-Date) -gt $limit)
        "round=$round masked=$masked correct=$($value -ceq 'BC-TEST-RichControl') targetLength=$($value.Length)"
        if($value -cne 'BC-TEST-RichControl'){throw 'Incorrect text after a held shortcut'}
    }
}

function Invoke-PasteCheck {
    [BCKeys]::Copy("BC-TEST qpine intended")
    Wait-Card qpine
    [BCKeys]::Copy("BC-TEST pine decoy")
    Wait-Card decoy
    $bad=0
    # The first letter can arrive during Activate. Windows may briefly return focus to the
    # target, deactivating the panel before it finishes showing. Exercise that interval repeatedly.
    $delays=if($Case -eq 'Activation'){5}else{100,0,2,5,15,50}
    $rounds=if($Case -eq 'Activation'){96}else{4}
    foreach($delay in $delays){
        foreach($i in 1..$rounds){
            Wait-Panel $false;Clear-Target
            $limit=(Get-Date).AddSeconds(3)
            do{Start-Sleep -Milliseconds 45;$empty=Read-Target}until(!$empty -or (Get-Date) -gt $limit)
            if($empty){throw 'Test target did not clear'}
            [BCKeys]::Copy("BC-TEST qpine intended")
            Start-Sleep -Milliseconds 150
            [BCKeys]::Copy("BC-TEST pine decoy")
            Start-Sleep -Milliseconds 200;Confirm-Target
            $ms=[BCKeys]::Fire($delay);Wait-Panel $true
            Start-Sleep -Milliseconds 85
            if($Case -eq 'Activation' -and [BCKeys]::Visible($primary.Id) -notcontains [BCKeys]::GetForegroundWindow()){
                throw "Activation lost before typing the rest of the query at round $i"
            }
            foreach($k in 80,73,78,69,13){[BCKeys]::Tap($k,0); Start-Sleep -Milliseconds 24}
            Wait-Panel $false
            $limit=(Get-Date).AddSeconds(3)
            do{Start-Sleep -Milliseconds 60;$s=Read-Target}until($s.Length -ge 18 -or (Get-Date) -gt $limit)
            if($s -cne 'BC-TEST qpine intended'){$bad++}
            "delay=$delay actual=$([Math]::Round($ms,2)) round=$i correct=$($s -ceq 'BC-TEST qpine intended') decoy=$($s.Contains('decoy')) leakedQ=$($s.StartsWith('q')) targetLength=$($s.Length)"
        }
    }
    if($bad){throw "Incorrect pastes $bad"}
    if($Case -eq 'Activation'){
        Confirm-Target
        [BCKeys]::Tap(86,91)
        Wait-Panel $true
        Start-Sleep -Milliseconds 250
        if([BCKeys]::Visible($primary.Id) -notcontains [BCKeys]::GetForegroundWindow()){throw 'Panel never took focus'}
        [BCKeys]::Tap(9,18) # A real Alt+Tab away must still dismiss the panel.
        Wait-Panel $false
        "Panel dismissed on app switch"
    }
}

function Invoke-CtrlFCheck {
    # Every shorter query and every permutation also matches the newer decoy. Only the
    # complete query, in order, selects the intended card. Check both sides of the handoff.
    $intended='BC-TEST bur intended'
    $decoy='BC-TEST br bu ur ru urb ubr bru rbu rub decoy'
    [BCKeys]::Copy($intended)
    Wait-Card intended
    $bad=0
    $delays=@(150,0,0,5,15,30,60)
    foreach($i in 1..35){
        $lag=$delays[($i-1)%$delays.Count]
        Wait-Panel $false;Clear-Target
        [BCKeys]::Copy($decoy)
        Wait-Card decoy
        Start-Sleep -Milliseconds 120;Confirm-Target
        if((Read-Target).Length){throw 'Test target did not clear'}
        [BCKeys]::Tap(86,91);Wait-Panel $true;Start-Sleep -Milliseconds 180
        Confirm-Target
        [BCKeys]::Tap(70,17)
        $sw=[Diagnostics.Stopwatch]::StartNew()
        while($sw.Elapsed.TotalMilliseconds -lt $lag){[Threading.Thread]::SpinWait(20)}
        foreach($key in 66,85,82){[BCKeys]::Tap($key,0)}
        Start-Sleep -Milliseconds 560
        $s=Read-Target
        $targetHasFocus=([BCKeys]::GetForegroundWindow() -eq $target.MainWindowHandle)
        [BCKeys]::Tap(13,0)
        $deadline=(Get-Date).AddSeconds(3)
        do{Start-Sleep -Milliseconds 50;$result=Read-Target}until($result.Length -ge $intended.Length -or (Get-Date) -gt $deadline)
        if($s.Length -or $result -cne $intended){$bad++}
        "round=$i lag=$lag targetFocus=$targetHasFocus targetLength=$($s.Length) correct=$($result -ceq $intended) decoy=$($result.Contains('decoy'))"
        if([BCKeys]::Open($primary.Id)){
            [BCKeys]::Tap(27,0);Start-Sleep -Milliseconds 170
            if([BCKeys]::Open($primary.Id)){[BCKeys]::Tap(27,0)}
        }
        Wait-Panel $false
    }
    if($bad){throw "Misdirected searches $bad"}
}

try{
    switch($Case){
        'Pause' { Invoke-PauseCheck }
        'Ignore' { Invoke-PauseCheck }
        'Ole' { Invoke-OleCheck }
        'Mirror' {
            # The polling reader sometimes overlapped the editor's 300 ms timer and killed PasteTarget.
            # Hold that state across several ticks. Its initially empty document must appear on release.
            $mirror=Join-Path $data 'pasted.txt'
            [IO.File]::WriteAllText($mirror,'BC-TEST waiting')
            $reader=[IO.File]::OpenRead($mirror)
            try {
                $target=Start-Process -FilePath $PasteTarget -ArgumentList ('"'+$mirror+'" 30') -PassThru
                $limit=(Get-Date).AddSeconds(10)
                do {
                    Start-Sleep -Milliseconds 100
                    $target.Refresh()
                }until($target.HasExited -or $target.MainWindowHandle -ne 0 -or (Get-Date) -gt $limit)
                if($target.HasExited -or $target.MainWindowHandle -eq 0){throw 'Test editor did not open'}
                if($target.WaitForExit(1200)){throw 'Test editor crashed while its mirror was being read'}
                if((Read-Target) -cne 'BC-TEST waiting'){throw 'Reader did not block mirror writes'}
            }finally{$reader.Dispose()}
            $limit=(Get-Date).AddSeconds(4)
            do {
                Start-Sleep -Milliseconds 100
                $value=Read-Target
            }until($value.Length -eq 0 -or (Get-Date) -gt $limit)
            if($target.HasExited -or $value.Length -ne 0){throw 'Test editor did not resume mirroring'}
            "Editor stayed open and resumed writing after the reader closed"
        }
        'Settings' {
            Start-TestInstance
            Wait-TestInstance
            & $app --show-flyout |Out-Null
            Wait-Panel $true
            $panel=[BCKeys]::Visible($primary.Id)
            if($panel.Count -ne 1){throw 'Expected a single visible panel'}
            & $app |Out-Null
            $end=(Get-Date).AddSeconds(12)
            do{
                Start-Sleep -Milliseconds 100
                $windows=[BCKeys]::Visible($primary.Id)
            }until(($windows.Count -eq 1 -and $windows[0] -ne $panel[0] -and [BCKeys]::GetForegroundWindow() -eq $windows[0]) -or (Get-Date) -gt $end)
            if($windows.Count -ne 1 -or $windows[0] -eq $panel[0] -or [BCKeys]::GetForegroundWindow() -ne $windows[0]){throw 'Settings did not replace the visible panel'}
            "Only Settings remains visible"
        }
        'Burst' {
            Start-TestInstance
            Wait-TestInstance
            foreach($j in 1..2){
                Send-Batch "highFreq12_$j" 150 12
                Send-Batch "highFreq5_$j" 250 5
                Send-Batch "highFreq2_$j" 250 2
                Send-Batch "highFreq0_$j" 250 0
                Send-Batch "briefHold_$j" 100 4 -competing
            }
            # A fixed timing guarantee is impossible. Compare the 200 contended writes with
            # the same machine's 500 ordinary 5 ms writes. Catch a collapse to timer-only reads.
            $ordinary=(Get-Hits highFreq5_1)+(Get-Hits highFreq5_2)
            $contended=(Get-Hits briefHold_1)+(Get-Hits briefHold_2)
            if($ordinary -eq 0 -or 5*$contended -lt $ordinary){throw 'Short competing reads lost over half the normal capture rate'}
        }
        default {
            if(Get-Process PasteTarget -ErrorAction SilentlyContinue){throw 'Close the previous test target first'}
            Start-TestInstance
            Wait-TestInstance
            [BCKeys]::Copy('BC-TEST initial card')
            Start-Sleep -Seconds 4
            $mirror=Join-Path $data 'pasted.txt'
            $lifetime=if($Case -eq 'Activation'){600}else{240}
            $target=Start-Process -FilePath $PasteTarget -ArgumentList ('"'+$mirror+'" '+$lifetime) -PassThru
            $limit=(Get-Date).AddSeconds(20)
            do{
                Start-Sleep -Milliseconds 200
                $target.Refresh()
            }until(((Test-Path $mirror) -and $target.MainWindowHandle -ne 0 -and [BCKeys]::GetForegroundWindow() -eq $target.MainWindowHandle) -or (Get-Date) -gt $limit)
            if($target.MainWindowHandle -eq 0){throw 'No target window'}
            Confirm-Target
            if($Case -in 'Paste','Activation'){Invoke-PasteCheck}
            elseif($Case -eq 'Summon'){Invoke-SummonCheck}
            else{Invoke-CtrlFCheck}
        }
    }
}finally{
    if($target -and !$target.HasExited){[void]$target.CloseMainWindow(); [void]$target.WaitForExit(5000)}
    if($primary -and !$primary.HasExited){Stop-TestInstance}
}
