<#
.SYNOPSIS
Try grouped badges on an existing pair of combined windows using this checkout's Debug build.
.DESCRIPTION
Activate either member within five seconds. Unless -Check is set, this replaces the
running WindowTabs instance. Start WindowTabs normally to end the experiment.

The taskbar shows the native overlay. The tab dot uses unread markers in the title
or accessible controls. When only the group count is visible, the source is a guess.
On a count increase the app can check recent toast metadata for the pair in the
Windows event log. No elevation, persistent settings or trace session are required.
#>
param([Int64]$Window = 0, [switch]$Check)
$ErrorActionPreference = 'Stop'
$dir = Join-Path (Split-Path $PSScriptRoot -Parent) 'WtProgram\bin\Debug'
$exe = Join-Path $dir 'WindowTabs.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Build WindowTabs.sln in Debug first.' }
Add-Type -Path (Join-Path $dir 'Win32.dll')
$session = (Get-Process -Id $PID).SessionId
$active = @(Get-Process -Name WindowTabs -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $session })
if ($active.Count -ne 1) { throw 'Start WindowTabs and combine two windows first.' }
$wtid = $active[0].Id

function Get-GroupButton([IntPtr]$Handle) {
    # A combined window is owned by its preview, which is owned by the button.
    foreach ($level in 1..2) {
        $Handle = [Bemo.WinUserApi]::GetWindow($Handle, 4)
        if ($Handle -eq [IntPtr]::Zero -or [Bemo.Win32Helper]::GetWindowProcessId($Handle) -ne $wtid) {
            return [IntPtr]::Zero
        }
    }
    return $Handle
}

if (-not $Window) {
    Write-Host 'Activate either tab in a two-window group within five seconds.'
    Start-Sleep -Seconds 5
    $Window = [Bemo.WinUserApi]::GetForegroundWindow().ToInt64()
}
$group = Get-GroupButton ([IntPtr]$Window)
if ($group -eq [IntPtr]::Zero) { throw 'Choose a group with combined taskbar buttons.' }
$members = @([Bemo.Win32Helper]::GetWindowsInZOrder() | Where-Object {
    [Bemo.Win32Helper]::GetWindowProcessId($_) -ne $wtid -and (Get-GroupButton $_) -eq $group
})
if ($members.Count -ne 2 -or [IntPtr]$Window -notin $members) { throw 'Choose exactly two combined windows.' }
if ($Check) { Write-Host 'Found a combined pair.'; return }

$ids = $members | ForEach-Object { "$($_.ToInt64())/$([Bemo.Win32Helper]::GetWindowProcessId($_))" }
$start = [Diagnostics.ProcessStartInfo]::new($exe)
$start.WorkingDirectory = $dir
$start.UseShellExecute = $false
$start.EnvironmentVariables['WINDOWTABS_BADGE_PAIR'] = $ids -join ';'
$next = [Diagnostics.Process]::Start($start)
$wtid = $next.Id
for ($i = 0; $i -lt 50; $i++) {
    Start-Sleep -Milliseconds 240
    if ($next.HasExited) { throw 'WindowTabs exited before the group was restored.' }
    $button = Get-GroupButton $members[0]
    if ($button -eq [IntPtr]::Zero -or (Get-GroupButton $members[1]) -ne $button) { continue }
    $id = [Bemo.Win32Helper]::GetWindowAppId($button)
    if ($id -and [Bemo.Win32Helper]::GetWindowAppId($members[0]) -eq $id -and
        [Bemo.Win32Helper]::GetWindowAppId($members[1]) -eq $id) {
        Write-Host 'Grouped badges enabled for this pair.'
        return
    }
}
throw 'Could not enable badges. Start WindowTabs normally to end the experiment.'
