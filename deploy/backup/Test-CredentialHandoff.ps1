Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Set-BackupUploadCredentials.ps1')
$checks = 0

# Yanlis neticede saxta acarlari da capa vermeden testi dayandirir.
function Assert-Check([bool] $Condition) {
    if (-not $Condition) { throw 'Credential handoff test failed.' }
    $script:checks += 1
}

# Gozlenilen redd cavabini yoxlayir; xeta metnini terminala yaymir.
function Assert-Rejected([scriptblock] $Action) {
    $rejected = $false
    try { & $Action } catch { $rejected = $true }
    Assert-Check $rejected
}

$secret = ConvertTo-SecureString 'synthetic-secret-not-for-live-use' -AsPlainText -Force
try { Assert-Check ((Get-PrivateText $secret) -ceq 'synthetic-secret-not-for-live-use') }
finally { $secret.Dispose() }
$payload = New-UploadCredentialPayload 'test-key-id-1234' 'synthetic-secret-not-for-live-use'
$record = $payload | ConvertFrom-Json
Assert-Check ($record.bucket -ceq 'ecafe-backups-2026-1130')
Assert-Check ($record.prefix -ceq 'ecafe/')
Assert-Check ($record.endpoint -ceq 'https://s3.us-east-005.backblazeb2.com')
Assert-Check ($record.version -eq 1)
Assert-Rejected { New-UploadCredentialPayload "bad`nkey" 'synthetic-secret-not-for-live-use' }
Assert-Rejected { New-UploadCredentialPayload 'test-key-id-1234' 'short' }
$source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'install_upload_credentials.py'))
$command = New-InstallerCommand $source
Assert-Check (-not $command.Contains('synthetic-secret-not-for-live-use'))
$encoded = $command.Substring($command.LastIndexOf(' ') + 1)
Assert-Check ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded)) -ceq $source)
$good = '{"status":"stored","mode":"0600","directory_mode":"0700","backup_started":false}'
Confirm-InstallerResponse $good 0
Assert-Check $true
Assert-Rejected { Confirm-InstallerResponse $good 1 }
Assert-Rejected { Confirm-InstallerResponse 'invalid-synthetic-data' 0 }
Assert-Rejected { Confirm-InstallerResponse ($good.Replace('0600', '0644')) 0 }
Assert-Rejected { Confirm-InstallerResponse ($good.Replace('false', 'true')) 0 }
Assert-Rejected { Confirm-InstallerResponse ($good.Replace('false', '"false"')) 0 }
Assert-Rejected { Confirm-InstallerResponse ($good.Replace('}', ',"application_key":"synthetic-secret"}')) 0 }
$wrapper = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Set-BackupUploadCredentials.ps1'))
foreach ($guard in @('StrictHostKeyChecking=yes', 'UpdateHostKeys=no', 'BatchMode=yes', 'RequestTTY=no', '-AsSecureString')) {
    Assert-Check ($wrapper.Contains($guard))
}
Write-Host "$checks credential handoff checks passed (synthetic data only, no SSH)."
