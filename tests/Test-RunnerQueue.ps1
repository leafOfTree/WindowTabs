# Run outside the native suites, whose parent already holds both locks.
$ErrorActionPreference = 'Stop'
$helper = Join-Path $PSScriptRoot 'Enter-TestLock.ps1'
foreach ($checkout in @($true, $false)) {
    $job = $null
    try {
        $owner = & $helper -Checkout:$checkout
        try {
            # A named mutex is reentrant on the same thread. Use a real second process.
            $job = Start-Job -ArgumentList $helper,$checkout -ScriptBlock {
                param($helper, $checkout)
                $ErrorActionPreference = 'Stop'
                & $helper -Checkout:$checkout 6>&1 | ForEach-Object {
                    if ($_ -is [Threading.Mutex]) {
                        $_.ReleaseMutex()
                        $_.Dispose()
                        'acquired'
                    } else { $_.ToString() }
                }
            }
            $limit = [DateTime]::UtcNow.AddSeconds(15)
            while ($job.ChildJobs[0].Output.Count -eq 0 -and $job.State -eq 'Running' -and [DateTime]::UtcNow -lt $limit) {
                Start-Sleep -Milliseconds 100
            }
            $messages = @(Receive-Job $job -Keep)
            if (-not ($messages -like 'Waiting for *') -or $messages -contains 'acquired') {
                throw "A competing runner did not wait (checkout=$checkout)."
            }
        } finally { $owner.ReleaseMutex(); $owner.Dispose() }
        if (-not (Wait-Job $job -Timeout 15) -or (Receive-Job $job) -notcontains 'acquired') {
            throw "A queued runner did not resume (checkout=$checkout)."
        }
    } finally {
        if ($job) { Remove-Job $job -Force }
    }
}
Write-Host 'PASS: competing runners wait and resume for both checkout and session locks.'
