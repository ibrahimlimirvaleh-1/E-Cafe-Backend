Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Set-BackupRetention.ps1')
$checks = 0

# Yalniz parser ve secret-handling sertleri yoxlanir; real acar ve API yoxdur.
function Assert-RetentionCheck([bool] $Condition) {
    if (-not $Condition) { throw 'Retention wrapper check failed.' }
    $script:checks += 1
}

$source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Set-BackupRetention.ps1'))
$errors = $null; $tokens = $null
[void][Management.Automation.Language.Parser]::ParseInput($source, [ref]$tokens, [ref]$errors)
Assert-RetentionCheck ($errors.Count -eq 0)
foreach ($guard in @('-AsSecureString', '$payload | & $python', '[switch] $Apply', '--apply', '2>$null',
    '$keyId.Dispose()', '$key.Dispose()', '$payload = $null', 'if ($MyInvocation.InvocationName')) {
    Assert-RetentionCheck ($source.Contains($guard))
}
foreach ($unsafe in @('Set-Content', 'Out-File', 'Start-Transcript', 'ssh.exe', 'Write-Host $payload')) {
    Assert-RetentionCheck (-not $source.Contains($unsafe))
}
Write-Host "$checks retention wrapper checks passed; no credentials, API or server changes."
