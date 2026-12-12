param([switch]$Checkout)
$ErrorActionPreference = 'Stop'

# Test binaries and logs belong to one checkout. Native focus is shared by the session.
$name = 'Local\WindowTabs.NativeRegressionTests'
$resource = 'native UI tests in this Windows session'
if ($Checkout) {
    $hash = [Security.Cryptography.SHA256]::Create()
    try {
        $path = [Text.Encoding]::UTF8.GetBytes($PSScriptRoot.ToUpperInvariant())
        $name += '.' + [BitConverter]::ToString($hash.ComputeHash($path))
    } finally { $hash.Dispose() }
    $resource = "test output in $PSScriptRoot"
}

$mutex = [Threading.Mutex]::new($false, $name)
$acquired = $false
try {
    $acquired = $mutex.WaitOne(0)
    if (-not $acquired) {
        Write-Host "Waiting for $resource..."
        # Short waits let PowerShell handle Ctrl+C while queued.
        do { $acquired = $mutex.WaitOne(500) } until ($acquired)
        Write-Host "Resuming after waiting for $resource."
    }
} catch [Threading.AbandonedMutexException] {
    # Windows transfers ownership when the previous runner exits unexpectedly.
    $acquired = $true
} finally {
    if (-not $acquired) { $mutex.Dispose() }
}
return $mutex
