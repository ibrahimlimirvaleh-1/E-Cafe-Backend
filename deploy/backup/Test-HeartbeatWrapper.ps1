Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$checks = 0

# Sintetik wrapper yoxlanisi hec bir gizli prompt, SSH, provider sorgusu ve ya backup baslatmir.
function Assert-HeartbeatCheck([bool] $Condition) {
    if (-not $Condition) { throw 'Heartbeat wrapper check failed.' }
    $script:checks += 1
}

$source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Set-BackupHeartbeat.ps1'))
foreach ($guard in @('-AsSecureString', '2>$null', '$payload | & $python -B', 'ConvertTo-Json -Compress',
    '$secret.Dispose()', '$payload = $null', '$raw = $null', '$requestedPythonPath = $PythonPath',
    'backup_started', 'signal_sent', 'runtime_tests_passed')) {
    Assert-HeartbeatCheck ($source.Contains($guard))
}
Assert-HeartbeatCheck (-not $source.Contains('https://'))
$errors = $null
$tokens = $null
[void][Management.Automation.Language.Parser]::ParseInput($source, [ref]$tokens, [ref]$errors)
Assert-HeartbeatCheck ($errors.Count -eq 0)
Write-Host "$checks heartbeat wrapper checks passed; no prompts, SSH, or provider calls."
