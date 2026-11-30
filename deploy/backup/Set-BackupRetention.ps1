param([string] $PythonPath, [switch] $Apply)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Rotate-BackupUploadKey.ps1') -PythonPath $PythonPath

# Master yalniz istifadecinin oz terminalindan lokal Python stdin-ine gedir; servere gonderilmir ve diskde saxlanmir.
function Invoke-BackupRetentionSetup {
    $python = Find-BackupPython $PythonPath
    Write-Host 'Acarlari/parolu cata ve ekran goruntusune daxil etmeyin.'
    Write-Host 'Gunluk: 30 gun. Ayliq: deqiq 6 teqvim ayi. Manual nusxeler toxunulmazdir.'
    if ($Apply) {
        Write-Host 'Tetbiq: yalniz daily B2 qaydasi ve monthly-prefix list/delete hesabi qurulacaq.'
        Write-Host 'Test ucun bir real sifreli backup ve ayliq nusxe yuklenecek; test email-i gonderilecek.'
    } else { Write-Host 'PLAN rejimi: hec bir bucket qaydasi/acar deyismir, backup baslamir.' }
    $keyId = $null; $key = $null; $payload = $null; $raw = $null
    try {
        $keyId = Read-Host 'B2 admin/master keyID' -AsSecureString
        $key = Read-Host 'B2 admin/master applicationKey' -AsSecureString
        $payload = New-UploadCredentialPayload (Get-PrivateText $keyId) (Get-PrivateText $key)
        $arguments = @('-B', (Join-Path $PSScriptRoot 'retention_policy.py'))
        if ($Apply) { $arguments += '--apply' }
        $raw = $payload | & $python @arguments 2>$null
        $result = ($raw -join "`n") | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0 -or $result.status -notin @('plan_only', 'verified_and_enabled')) {
            $phase = 'unknown'
            $safe = @('preflight', 'monthly_key_creation_result_unknown', 'monthly_key_installation_result_unknown',
                'daily_policy_update_or_verification', 'monthly_runtime_test_or_activation')
            if ($result.PSObject.Properties.Name -contains 'phase' -and $result.phase -cin $safe) { $phase = $result.phase }
            Write-Host "Tamamlanmadi. Merhele: $phase. Avtomatik tekrarlama; acar/loglari gonderme."
            return $false
        }
        if ($result.status -eq 'plan_only') {
            if ($result.manual_excluded -isnot [bool] -or -not $result.manual_excluded -or
                $result.daily_total_age_days -ne 30 -or $result.monthly_calendar_months -ne 6) { throw 'Unexpected plan.' }
            Write-Host 'PLAN HAZIRDIR. Gunluk 30 gun, ayliq 6 teqvim ayi; manual prefix qaydalardan kenardadir.'
        } else {
            if ($result.manual_excluded -isnot [bool] -or -not $result.manual_excluded -or
                $result.master_stored -isnot [bool] -or $result.master_stored -or
                $result.daily_total_age_days -ne 30 -or $result.monthly_calendar_months -ne 6 -or
                $result.monthly_key_prefix -cne 'ecafe/monthly/') { throw 'Unexpected apply receipt.' }
            Write-Host 'HAZIRDIR: gunluk 30 gun, ayliq deqiq 6 teqvim ayi, avtomatik temizleme aktivdir.'
            Write-Host 'Manual metadata deyismedi. Master saxlanmadi; ayliq hesab yalniz monthly prefixine mehduddur.'
        }
        return $true
    }
    finally {
        if ($null -ne $keyId) { $keyId.Dispose() }
        if ($null -ne $key) { $key.Dispose() }
        $keyId = $null; $key = $null; $payload = $null; $raw = $null
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    try { if (-not (Invoke-BackupRetentionSetup)) { exit 1 } }
    catch { Write-Host 'Retention hazirlanmadi. Acarlari/ham loglari gondermeyin.'; exit 1 }
}
