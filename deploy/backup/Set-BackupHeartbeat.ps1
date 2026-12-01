param([string] $PythonPath)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$requestedPythonPath = $PythonPath
. (Join-Path $PSScriptRoot 'Rotate-BackupUploadKey.ps1')

# Yeni heartbeat URL-ni maskalanmis daxil edir; argv, lokal fayl ve terminala sirr yazilmir.
function Set-BackupHeartbeat([string] $RuntimePath) {
    $python = Find-BackupPython $RuntimePath
    $secret = $null
    $payload = $null
    $raw = $null
    try {
        Write-Host 'Yalniz YENI HetrixTools heartbeat linkini daxil et. Linki cata gonderme ve brauzerde acma.'
        Write-Host 'Backup BASLAMIR ve ugur siqnali GONDERILMIR. Movcud gunluk cron saxlanir.'
        $secret = Read-Host 'Yeni Heartbeat URL' -AsSecureString
        $payload = @{ url = (Get-PrivateText $secret) } | ConvertTo-Json -Compress
        $raw = $payload | & $python -B (Join-Path $PSScriptRoot 'set_backup_heartbeat.py') 2>$null
        $code = $LASTEXITCODE
        $result = ($raw -join "`n") | ConvertFrom-Json
        if ($code -ne 0 -or $result.status -ne 'heartbeat_installed_waiting_for_fresh_upload' -or
                $result.backup_started -ne $false -or $result.signal_sent -ne $false -or
                $result.runtime_tests_passed -ne $true) {
            throw 'Heartbeat installation not confirmed.'
        }
        Write-Host 'HAZIRDIR: link serverde qorunur (0600); gunluk runtime testden kecdi ve yenilendi.'
        Write-Host 'Yeni backup BASLAMAYIB. Heartbeat hele ilk yeni ugurlu B2 upload-ini gozleyir.'
        Write-Host 'Movcud email ve disk xeberdarliqlari saxlanildi. Commit/push edilmeyib.'
    }
    finally {
        if ($null -ne $secret) { $secret.Dispose() }
        $secret = $null
        $payload = $null
        $raw = $null
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    try { Set-BackupHeartbeat $requestedPythonPath }
    catch {
        Write-Host 'Heartbeat qurasdirilmasi tesdiqlenmedi. Linki/loglari gonderme; yalniz bu neticeni bildir.'
        exit 1
    }
}
