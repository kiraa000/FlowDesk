# Repeatable desktop test. Run only when the desktop is free; -List never touches it.
# Input/foreground/rect patterns adapted from livetest-tools/hk-test.ps1, main HWND from lt.ps1.
# hk-window.ps1 is intentionally not launched: the required plain fixture is fd-noclose.exe.
[CmdletBinding()]
param(
    [switch]$List,
    [ValidateRange(1,100)][int]$Rounds = 1,
    [ValidateSet('Plain','Chrome','Code','Explorer','FlowDesk')][string[]]$Targets = @('Plain','Chrome','Code','Explorer','FlowDesk'),
    [ValidateRange(0,16)][int]$Monitor = 0,
    [ValidateRange(0,100)][int]$Tolerance = 12,
    [switch]$Manual
)
$ErrorActionPreference = 'Stop'
$keys = @('W','A','S','D','Left','Right','Up','Down')
if ($List) {
    'DRY RUN: no processes, input, files, hooks, or windows will be changed.'
    'Stop only Window-workspace-switching.ahk if running; restart it in finally (also on error/Ctrl+C).'
    "Monitor=$Monitor (0 chooses the second monitor when present, otherwise the first); tolerance=$Tolerance px; rounds=$Rounds"
    foreach ($target in $Targets) {
        $states = if ($target -eq 'Chrome') { 'normal + maximized' } else { 'normal' }
        "TARGET $target [$states]: Alt+W/A/S/D/Left/Right/Up/Down, each 4 presses: 1/2 -> 1/3 -> 2/3 -> 1/2. Reset before each key. Compare outer rect with work area."
    }
    'Fixtures: fd-noclose.exe; Chrome --user-data-dir; code --new-window --user-data-dir; Explorer temp folder; existing FlowDesk main HWND (not palette). Never Notepad or Edge.'
    'CSV: D:\Workspace\_tmp\lt-snap\results.csv; one PASS count per target; restore FlowDesk placement; close only opened windows.'
    'With -Manual: prompt for lock/unlock, sleep/resume, game mode on (expect no movement), game mode off; rerun the same key set after each.'
    return
}

$out = 'D:\Workspace\_tmp\lt-snap'
if (-not (Test-Path -LiteralPath (Split-Path $out))) { throw 'Missing temp parent.' }
[void](New-Item -ItemType Directory -Path $out -Force)
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Collections.Generic; using System.Text;
public static class SnapLive {
 [StructLayout(LayoutKind.Sequential)] public struct R { public int L,T,Ri,B; }
 [StructLayout(LayoutKind.Sequential)] public struct P { public int X,Y; }
 [StructLayout(LayoutKind.Sequential)] public struct Placement { public int Length,Flags,Show; public P Min,Max; public R Normal; }
 [StructLayout(LayoutKind.Sequential)] struct KI { public ushort Vk,Scan; public uint Flags,Time; public UIntPtr Extra; }
 [StructLayout(LayoutKind.Sequential)] struct MI { public int X,Y; public uint Data,Flags,Time; public UIntPtr Extra; }
 [StructLayout(LayoutKind.Explicit)] struct U { [FieldOffset(0)] public KI K; [FieldOffset(0)] public MI M; }
 [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public U Data; }
 delegate bool EnumProc(IntPtr h,IntPtr p);
 [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback,IntPtr p);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h,StringBuilder s,int n);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out R r);
 [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int height,bool repaint);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int cmd);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr h,uint msg,IntPtr w,IntPtr l);
 [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h,ref Placement p);
 [DllImport("user32.dll")] public static extern bool SetWindowPlacement(IntPtr h,ref Placement p);
 [DllImport("user32.dll")] static extern uint SendInput(uint n,Input[] input,int size);
 [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
 public static void Dpi() { SetThreadDpiAwarenessContext(new IntPtr(-4)); }
 public static Placement Save(IntPtr h) { var p=new Placement(); p.Length=Marshal.SizeOf<Placement>(); if(!GetWindowPlacement(h,ref p)) throw new Exception("Placement read failed"); return p; }
 public static long[] Windows() { var all=new List<long>(); EnumWindows((h,p)=>{ if(IsWindowVisible(h)) all.Add(h.ToInt64()); return true; },IntPtr.Zero); return all.ToArray(); }
 public static string Title(IntPtr h) { var s=new StringBuilder(256); GetWindowTextW(h,s,256); return s.ToString(); }
 public static int Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h,out p); return (int)p; }
 public static void Key(ushort vk,bool up) { var i=new Input[1]; i[0].Type=1; i[0].Data.K.Vk=vk; i[0].Data.K.Flags=(up?2u:0u)|((vk>=0x25&&vk<=0x28)?1u:0u); if(SendInput(1,i,Marshal.SizeOf<Input>())!=1) throw new Exception("SendInput failed (possibly UIPI)"); }
}
'@
[SnapLive]::Dpi()
$screens = @([System.Windows.Forms.Screen]::AllScreens)
if ($Monitor -eq 0) { $Monitor = [Math]::Min(2,$screens.Count) }
if ($Monitor -gt $screens.Count) { throw "Monitor $Monitor is not present." }
$area = $screens[$Monitor-1].WorkingArea
$results = [System.Collections.Generic.List[object]]::new()
$opened = [System.Collections.Generic.List[long]]::new()
$ownedProcesses = [System.Collections.Generic.List[object]]::new()
$ahkStopped = [System.Collections.Generic.List[object]]::new()
$main = [IntPtr]::Zero; $mainPlacement = $null
# Never attach to or later kill a profile process left open by an earlier/manual run.
$existingProfile = @(Get-CimInstance Win32_Process | Where-Object {
    $_.Name -in @('chrome.exe','Code.exe') -and $_.CommandLine -and
    ($_.CommandLine.Contains("$out\chrome") -or $_.CommandLine.Contains("$out\code"))
})
if ($existingProfile.Count) { throw 'A lt-snap Chrome/Code profile is already running. Close that test instance first.' }

function Send-Snap([string]$key) {
    $vk = switch ($key) { Left {0x25} Right {0x27} Up {0x26} Down {0x28} default {[int][char]$key} }
    try {
        [SnapLive]::Key(0x12,$false); Start-Sleep -Milliseconds 30
        [SnapLive]::Key($vk,$false); Start-Sleep -Milliseconds 40
        [SnapLive]::Key($vk,$true)
    } finally { [SnapLive]::Key(0x12,$true) }
    Start-Sleep -Milliseconds 450
}
function Read-Rect([IntPtr]$handle) {
    $r = New-Object SnapLive+R
    if (-not [SnapLive]::GetWindowRect($handle,[ref]$r)) { throw 'Window rectangle unavailable.' }
    return @($r.L,$r.T,$r.Ri,$r.B)
}
function Expected([string]$key,[int]$step) {
    $fraction = @(0.5,(1.0/3),(2.0/3))[$step % 3]
    $l=$area.Left; $t=$area.Top; $r=$area.Right; $b=$area.Bottom
    switch -Regex ($key) {
        '^(A|Left)$' { $r=$l+[Math]::Floor(($area.Width+8)*$fraction) }
        '^(D|Right)$' { $l=$l+[Math]::Floor(($area.Width+8)*(1-$fraction))-8 }
        '^(W|Up)$' { $b=$t+[Math]::Floor(($area.Height+8)*$fraction) }
        '^(S|Down)$' { $t=$t+[Math]::Floor(($area.Height+8)*(1-$fraction))-8 }
    }
    return @($l,$t,$r,$b)
}
function New-Target([string]$target) {
    $before = @([SnapLive]::Windows())
    $process = $null
    switch ($target) {
        Plain {
            $fixture='D:\Workspace\_tmp\livetest-122\fd-noclose.exe'
            if (-not (Test-Path -LiteralPath $fixture)) { throw "Missing $fixture" }
            $process=Start-Process -FilePath $fixture -PassThru; $ownedProcesses.Add($process)
        }
        Chrome {
            $chrome = @('D:\Program Files\Google\Chrome\Application\chrome.exe',"$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "${env:ProgramFiles(x86)}\Google\Chrome\Application\chrome.exe") | Where-Object { Test-Path -LiteralPath $_ }
            $chrome = @($chrome)[0]
            if (-not $chrome) { $chrome=(Get-Command chrome.exe -ErrorAction Stop).Source }
            $process=Start-Process -FilePath $chrome -ArgumentList "--user-data-dir=`"$out\chrome`" --no-first-run --no-default-browser-check --new-window about:blank" -PassThru
        }
        Code {
            $code=(Get-Command code -ErrorAction Stop).Source
            $process=Start-Process -FilePath $code -ArgumentList "--new-window --disable-extensions --skip-welcome --user-data-dir `"$out\code`" `"$out`"" -PassThru
        }
        Explorer { $process=Start-Process explorer.exe -ArgumentList "/n,`"$out`"" -PassThru }
        FlowDesk {
            $matches=@([SnapLive]::Windows() | Where-Object { [SnapLive]::Title([IntPtr]$_) -eq 'FlowDesk' -and (Get-Process -Id ([SnapLive]::Pid([IntPtr]$_))).ProcessName -like 'FlowDesk*' })
            if ($matches.Count -ne 1) { throw 'Open exactly one FlowDesk main window before testing.' }
            return [IntPtr]$matches[0]
        }
    }
    for ($i=0; $i -lt 80; $i++) {
        Start-Sleep -Milliseconds 250
        foreach ($candidate in [SnapLive]::Windows()) {
            if ($candidate -in $before) { continue }
            $p=Get-Process -Id ([SnapLive]::Pid([IntPtr]$candidate)) -ErrorAction SilentlyContinue
            $right = switch ($target) {
                Plain { $p -and $p.Id -eq $process.Id }
                Chrome { $p -and $p.ProcessName -eq 'chrome' -and (Get-CimInstance Win32_Process -Filter "ProcessId=$($p.Id)").CommandLine.Contains("$out\chrome") }
                Code { $p -and $p.ProcessName -eq 'Code' -and (Get-CimInstance Win32_Process -Filter "ProcessId=$($p.Id)").CommandLine.Contains("$out\code") }
                Explorer {
                    $found=$false
                    $shell=New-Object -ComObject Shell.Application
                    foreach ($w in $shell.Windows()) { if ($w.HWND -eq $candidate -and $w.Document.Folder.Self.Path -eq $out) { $found=$true } }
                    $found
                }
            }
            if ($right) { $opened.Add($candidate); return [IntPtr]$candidate }
        }
    }
    throw "$target did not open a new identifiable window. Existing windows will not be used."
}
function Run-Keys([string]$target,[IntPtr]$handle,[string]$phase,[bool]$blocked=$false) {
    foreach ($state in $(if ($target -eq 'Chrome') { @('normal','maximized') } else { @('normal') })) {
        for ($round=1; $round -le $Rounds; $round++) {
            foreach ($key in $keys) {
                [void][SnapLive]::ShowWindow($handle,9); Start-Sleep -Milliseconds 120
                [void][SnapLive]::MoveWindow($handle,$area.Left+80,$area.Top+80,[Math]::Min(800,$area.Width-160),[Math]::Min(600,$area.Height-160),$true)
                Start-Sleep -Milliseconds 150
                if ($state -eq 'maximized') { [void][SnapLive]::ShowWindow($handle,3); Start-Sleep -Milliseconds 200 }
                [SnapLive]::Key(0x12,$false); [SnapLive]::Key(0x12,$true)
                [void][SnapLive]::SetForegroundWindow($handle); Start-Sleep -Milliseconds 300
                for ($step=0; $step -lt 4; $step++) {
                    if (-not [SnapLive]::IsWindow($handle) -or [SnapLive]::GetForegroundWindow() -ne $handle) { throw "Lost $target foreground; refusing to send input to another window." }
                    $expected=if ($blocked) { Read-Rect $handle } else { Expected $key $step }
                    Send-Snap $key
                    $actual=Read-Rect $handle; $pass=$true
                    for ($n=0; $n -lt 4; $n++) { if ([Math]::Abs($expected[$n]-$actual[$n]) -gt $Tolerance) { $pass=$false } }
                    $results.Add([pscustomobject]@{Target=$target;State=$state;Phase=$phase;Round=$round;Key="Alt+$key";Step=$step;Pass=$pass;Expected=($expected -join ',');Actual=($actual -join ',');Monitor=$Monitor})
                }
            }
        }
    }
}

try {
    $ahkPath=Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'AutoHotkey\Window-workspace-switching.ahk'
    $ahk=@(Get-CimInstance Win32_Process | Where-Object { $_.Name -like 'AutoHotkey*' -and $_.CommandLine -and $_.CommandLine.IndexOf($ahkPath,[StringComparison]::OrdinalIgnoreCase) -ge 0 })
    foreach ($p in $ahk) {
        if (-not $p.ExecutablePath) { throw 'Cannot safely restart the matching AutoHotkey process; stopping before changing it.' }
        Stop-Process -Id $p.ProcessId -ErrorAction Stop
        $ahkStopped.Add($p)
    }
    foreach ($target in $Targets) {
        $handle=New-Target $target
        if ($target -eq 'FlowDesk') { $main=$handle; $mainPlacement=[SnapLive]::Save($main) }
        Run-Keys $target $handle 'baseline'
        if ($Manual) {
            foreach ($phase in 'Lock then unlock Windows','Sleep then resume Windows','Turn game mode on','Turn game mode off') {
                [void](Read-Host "$phase, then press Enter")
                Run-Keys $target $handle $phase ($phase -eq 'Turn game mode on')
            }
        }
    }
} finally {
    try {
    if ($main -ne [IntPtr]::Zero -and $null -ne $mainPlacement) { [void][SnapLive]::SetWindowPlacement($main,[ref]$mainPlacement) }
    foreach ($h in $opened) { if ([SnapLive]::IsWindow([IntPtr]$h)) { [void][SnapLive]::PostMessageW([IntPtr]$h,0x10,[IntPtr]::Zero,[IntPtr]::Zero) } }
    foreach ($p in $ownedProcesses) { if (-not $p.HasExited) { Stop-Process -Id $p.Id -ErrorAction SilentlyContinue } }
    # Browser/editor subprocesses are identified ONLY by our disposable profile, never all app processes.
    foreach ($p in Get-CimInstance Win32_Process) {
        if ($p.Name -in @('chrome.exe','Code.exe') -and $p.CommandLine -and
            ($p.CommandLine.Contains("$out\chrome") -or $p.CommandLine.Contains("$out\code"))) { Stop-Process -Id $p.ProcessId -ErrorAction SilentlyContinue }
    }
    } finally {
        foreach ($p in $ahkStopped) { Start-Process -FilePath $p.ExecutablePath -ArgumentList "`"$ahkPath`"" | Out-Null }
    }
    $results | Export-Csv -LiteralPath "$out\results.csv" -NoTypeInformation
    foreach ($group in $results | Group-Object Target) { $passed=@($group.Group | Where-Object Pass).Count; "{0}: PASS {1}/{2}; FAIL {3}" -f $group.Name,$passed,$group.Count,($group.Count-$passed) }
}
if (@($results | Where-Object { -not $_.Pass }).Count -gt 0) { exit 1 }
