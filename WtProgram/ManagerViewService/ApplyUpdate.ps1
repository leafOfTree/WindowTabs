$env:PSModulePath = Join-Path $PSHOME Modules
$ErrorActionPreference = 'Stop'
$exe = $env:WINDOWTABS_UPDATE_TARGET
$stage = $env:WINDOWTABS_UPDATE_STAGE
$backup = $stage + '.backup.exe'
$installed = $false
try {
    $parent = Get-Process -Id $env:WINDOWTABS_UPDATE_PID
    if ($parent.Path -ne $exe) { exit 1 }
    if ((Get-FileHash -LiteralPath $stage).Hash -ne $env:WINDOWTABS_UPDATE_HASH) { exit 1 }
    $expected = [version]$env:WINDOWTABS_UPDATE_VERSION
    $actual = [version][Diagnostics.FileVersionInfo]::GetVersionInfo($stage).ProductVersion
    if ($actual.ToString(3) -ne $expected.ToString(3) -or $actual.Revision -gt 0) { exit 1 }
    [Console]::WriteLine('ready')
    if (-not $parent.WaitForExit(60000)) { exit 1 }
    try {
        if ((Get-FileHash -LiteralPath $stage).Hash -ne $env:WINDOWTABS_UPDATE_HASH) { throw [IO.InvalidDataException]::new() }
        [IO.File]::Replace($stage, $exe, $backup)
        $installed = $true
        $updated = Start-Process -PassThru -FilePath $exe -WorkingDirectory ([IO.Path]::GetDirectoryName($exe))
    } catch {
        if ($installed) { [IO.File]::Replace($backup, $exe, $stage) }
        Start-Process -FilePath $exe -WorkingDirectory ([IO.Path]::GetDirectoryName($exe))
        Add-Type -AssemblyName System.Windows.Forms
        [Windows.Forms.MessageBox]::Show($env:WINDOWTABS_UPDATE_ERROR, 'WindowTabs') | Out-Null
        exit 1
    }
    try {
        if ($updated.WaitForInputIdle(30000) -and -not $updated.HasExited) {
            # The installed release may predate the update dialog. Use the updating copy's UI.
            Start-Process -FilePath $backup -ArgumentList @('--show-update-success',$expected.ToString(3)) -WorkingDirectory ([IO.Path]::GetDirectoryName($exe)) -Wait
        }
    } finally {
        [IO.File]::Delete($backup)
    }
} finally {
    [IO.File]::Delete($stage)
}
