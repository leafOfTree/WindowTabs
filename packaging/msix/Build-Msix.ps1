[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Executable,

    [Parameter(Mandatory = $true)]
    [string]$Version,

    [ValidateSet('bundle', 'x64', 'arm64')]
    [string]$Architecture = 'bundle',

    [string]$OutputPath = ""
)

$ErrorActionPreference = "Stop"

# MSIX requires a 4-part numeric version: MAJOR.MINOR.BUILD.REVISION (each 0..65535).
$cleanVersion = ($Version -replace '^v', '') -replace '-.*$', ''
$parts = $cleanVersion.Split('.')
if ($parts.Count -eq 3) {
    $msixVersion = "$cleanVersion.0"
} elseif ($parts.Count -eq 4) {
    $msixVersion = $cleanVersion
} else {
    throw "Version '$Version' must be MAJOR.MINOR.PATCH or MAJOR.MINOR.PATCH.REVISION."
}

$exeFullPath = (Resolve-Path $Executable).Path
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $scriptDir "..\..")).Path

if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $outDir = Join-Path $repoRoot "artifacts\msix"
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $defaultName = if ($Architecture -eq 'bundle') { "WindowTabs-$msixVersion.msixbundle" } else { "WindowTabs-$msixVersion-$Architecture.msix" }
    $OutputPath = Join-Path $outDir $defaultName
} else {
    $outDir = Split-Path -Parent $OutputPath
    if ($outDir) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }
}

$sdkBinRoot = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
$makeAppx = Get-ChildItem -Path $sdkBinRoot -Filter "makeappx.exe" -Recurse -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\makeappx\.exe$' } |
    Sort-Object FullName -Descending |
    Select-Object -First 1

if (-not $makeAppx) {
    throw "makeappx.exe not found under '$sdkBinRoot'. Install the Windows 10/11 SDK."
}

$stagingDir = Join-Path ([System.IO.Path]::GetTempPath()) ("WindowTabs-MSIX-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $stagingDir | Out-Null

$manifestTemplate = Get-Content -Path (Join-Path $scriptDir "AppxManifest.xml") -Raw -Encoding UTF8

function Pack-Architecture([string]$arch, [string]$targetMsix) {
    $archDir = Join-Path $stagingDir $arch
    New-Item -ItemType Directory -Force -Path $archDir | Out-Null
    Copy-Item -Path $exeFullPath -Destination (Join-Path $archDir "WindowTabs.exe")
    Copy-Item -Path (Join-Path $scriptDir "Assets") -Destination (Join-Path $archDir "Assets") -Recurse

    $manifest = $manifestTemplate.Replace("__VERSION__", $msixVersion).Replace("__ARCHITECTURE__", $arch)
    [System.IO.File]::WriteAllText((Join-Path $archDir "AppxManifest.xml"), $manifest, (New-Object System.Text.UTF8Encoding($false)))

    Write-Host "Packing MSIX ($msixVersion, $arch) using $($makeAppx.FullName)..."
    & $makeAppx.FullName pack /d $archDir /p $targetMsix /o
    if ($LASTEXITCODE -ne 0) {
        throw "makeappx.exe pack ($arch) failed with exit code $LASTEXITCODE"
    }
}

try {
    if ($Architecture -eq 'bundle') {
        $bundleDir = Join-Path $stagingDir "bundle"
        New-Item -ItemType Directory -Force -Path $bundleDir | Out-Null
        Pack-Architecture 'x64' (Join-Path $bundleDir "WindowTabs-$msixVersion-x64.msix")
        Pack-Architecture 'arm64' (Join-Path $bundleDir "WindowTabs-$msixVersion-arm64.msix")

        Write-Host "Bundling MSIX ($msixVersion, x64 + arm64) using $($makeAppx.FullName)..."
        & $makeAppx.FullName bundle /d $bundleDir /p $OutputPath /bv $msixVersion /o
        if ($LASTEXITCODE -ne 0) {
            throw "makeappx.exe bundle failed with exit code $LASTEXITCODE"
        }
        Write-Host "Created MSIX bundle: $OutputPath"
    } else {
        Pack-Architecture $Architecture $OutputPath
        Write-Host "Created MSIX: $OutputPath"
    }
} finally {
    if (Test-Path $stagingDir) {
        Remove-Item -Path $stagingDir -Recurse -Force
    }
}
