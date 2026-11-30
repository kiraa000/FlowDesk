# Opus-only desktop run. -List returns before loading UIA, reading processes or writing files.
# Run against a disposable/test FlowDesk data set after backing up its data, never a working workspace.
[CmdletBinding()]
param(
    [switch]$List,
    [switch]$DesktopFree,
    [ValidateSet('Create','Layouts','Place','Open','ReadRects','All')][string]$Step = 'All',
    [string]$WorkspaceName = 'Editor live test',
    [string]$BrowserName = 'Microsoft Edge',
    [string]$CodeName = 'Visual Studio Code',
    [string]$ChatName = 'Discord'
)
$ErrorActionPreference = 'Stop'
if ($List) {
    'DRY RUN: no UIA, processes, input, windows, user data or files accessed.'
    'Prerequisites: desktop free; test build already open; disposable/backed-up FlowDesk data; two monitors; Edge, VS Code and Discord installed.'
    'Create: Workspaces -> Start empty (or New workspace dropdown -> Empty workspace); rename under Workspace settings.'
    'Layouts: choose Halves on each of two monitors. Screenshot the state after choosing only the first monitor.'
    'Place: zone 1/2 on monitor 1 = two separate Edge windows; monitor 2 zone 1 = VS Code, zone 2 = Discord.'
    'Open: Open workspace; wait for restore. ReadRects enumerates visible Edge/Code/Discord outer rects without reading titles.'
    'Manual follow-up: add Desktop 2, choose layouts and move an app there; test Ctrl+Left/Right, Tab/Enter, Delete/Undo and drag/drop.'
    'Manual follow-up: tray-hidden Discord restore; monitor disconnect/fold report; legacy Custom position; resize/text scaling; Dark and Light.'
    'Screenshots: empty workspace; one monitor without layout; two desktops; full zones/empty tray; 12+ tray apps; longest app name; missing monitor; flyout/drag/focus.'
    'Live invocation (Opus only): powershell -STA -NoProfile -File .\livetest-tools\lt-editor.ps1 -DesktopFree -Step All'
    'No browser is launched by the script itself; it only adds requested installed apps via the editor. Do not use your real browser session as a test fixture.'
    return
}
if (-not $DesktopFree) { throw 'Desktop access is not authorized. Use -List, or have Opus run with -DesktopFree when the desktop is free.' }
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class EditorLiveRects {
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
 delegate bool EnumProc(IntPtr h, IntPtr l);
 [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
 public static long[] Visible() { var a=new List<long>(); EnumWindows((h,l)=>{if(IsWindowVisible(h))a.Add(h.ToInt64()); return true;},IntPtr.Zero); return a.ToArray(); }
 public static int Pid(long h) { uint pid; GetWindowThreadProcessId(new IntPtr(h),out pid); return (int)pid; }
}
'@
$process = @(Get-Process -Name FlowDesk.App -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 })
if ($process.Count -ne 1) { throw 'Open exactly one test FlowDesk main window first.' }
$script:main = [System.Windows.Automation.AutomationElement]::FromHandle($process[0].MainWindowHandle)
function Find-Named([string]$Name, [string]$Type = '', [switch]$Last, [int]$Seconds = 10) {
    $until = [DateTime]::UtcNow.AddSeconds($Seconds)
    do {
        $all = $script:main.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,$Name))
        $found = @($all | Where-Object { -not $_.Current.IsOffscreen -and ($Type -eq '' -or $_.Current.ControlType.ProgrammaticName -eq "ControlType.$Type") })
        if ($found.Count) { if ($Last) { return $found[-1] } else { return $found[0] } }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $until)
    throw "UIA control not found: $Name ($Type). Stop and inspect the test app; no coordinate fallback is used."
}
function Invoke-Element($Element) {
    $pattern = $null
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern,[ref]$pattern)) { $pattern.Invoke(); return }
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern,[ref]$pattern)) { $pattern.Select(); return }
    throw "Control cannot be invoked: $($Element.Current.Name)"
}
function Invoke-Named([string]$Name, [string]$Type = '', [switch]$Last) {
    Invoke-Element (Find-Named $Name $Type -Last:$Last)
    Start-Sleep -Milliseconds 300
}
function Set-Value($Element,[string]$Value) {
    $pattern = $Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $pattern.SetValue($Value)
}
function Expand-Element($Element) {
    $pattern = $Element.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $pattern.Expand(); Start-Sleep -Milliseconds 200
}
function Create-Workspace {
    Invoke-Named 'Workspaces'
    try { Invoke-Named 'Start empty' 'Button' }
    catch {
        Expand-Element (Find-Named 'New workspace')
        Invoke-Named 'Empty workspace'
    }
    # The metadata editor is deliberately collapsed by default.
    Expand-Element (Find-Named 'Workspace settings')
    Set-Value (Find-Named 'Name' 'Edit') $WorkspaceName
    'Created test workspace. Screenshot the empty state before proceeding if running steps separately.'
}
function Choose-Layouts {
    # Each selection rebuilds the canvas, so always find fresh UIA elements.
    Invoke-Named 'Halves' 'Button'
    Invoke-Named 'Halves' 'Button'
    'Selected Halves on the two monitors. No real windows were moved.'
}
function Zone-Buttons {
    $all = $script:main.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
    return @($all | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and $_.Current.Name -match '^Desktop 1, .+, zone [12]:' })
}
function Add-ToZone([int]$Zone,[string]$AppName) {
    $zones = @(Zone-Buttons)
    if ($zones.Count -ne 4) { throw "Expected four zones on Desktop 1, found $($zones.Count). Choose Halves on exactly two monitors." }
    Invoke-Element $zones[$Zone]
    Invoke-Named 'Add app' 'Button' -Last
    Set-Value (Find-Named 'Find an app' 'Edit') $AppName
    Invoke-Named $AppName 'ListItem'
    Invoke-Named 'Add app' 'Button' -Last
}
function Place-Apps {
    Add-ToZone 0 $BrowserName
    Add-ToZone 1 $BrowserName
    Add-ToZone 2 $CodeName
    Add-ToZone 3 $ChatName
    'Placed two browser windows, VS Code and Discord as four separate items.'
}
function Open-Workspace {
    Invoke-Named 'Open workspace' 'Button'
    'Waiting 30 seconds for restore; inspect the status/report for failures.'
    Start-Sleep -Seconds 30
}
function Read-Rects {
    $result = foreach ($handle in [EditorLiveRects]::Visible()) {
        $app = Get-Process -Id ([EditorLiveRects]::Pid($handle)) -ErrorAction SilentlyContinue
        if ($null -eq $app -or $app.ProcessName -notin @('msedge','Code','Discord')) { continue }
        $rect = New-Object EditorLiveRects+Rect
        if ([EditorLiveRects]::GetWindowRect([IntPtr]$handle,[ref]$rect)) {
            [pscustomobject]@{ App=$app.ProcessName; Handle=$handle; X=$rect.Left; Y=$rect.Top; Width=$rect.Right-$rect.Left; Height=$rect.Bottom-$rect.Top }
        }
    }
    $result | Format-Table -AutoSize
    'Read-only observations, not a PASS: compare against monitor work areas and account for invisible resize borders. Other existing app windows may appear in this list.'
}
switch ($Step) {
    Create { Create-Workspace }
    Layouts { Choose-Layouts }
    Place { Place-Apps }
    Open { Open-Workspace }
    ReadRects { Read-Rects }
    All { Create-Workspace; Choose-Layouts; Place-Apps; Open-Workspace; Read-Rects }
}
