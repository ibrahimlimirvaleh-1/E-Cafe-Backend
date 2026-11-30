param([string] $PythonPath)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Set-BackupUploadCredentials.ps1')

# Gizli girisden evvel lokal Python-u tapir; internetden proqram endirmir.
function Find-BackupPython([string] $RequestedPath) {
    if ($RequestedPath) {
        if (-not [IO.Path]::IsPathRooted($RequestedPath) -or -not (Test-Path -LiteralPath $RequestedPath -PathType Leaf)) {
            throw 'Python absolute path required.'
        }
        return $RequestedPath
    }
    $runtimes = @(Get-AppxPackage -Name 'OpenAI.CodexPrimaryRuntime*' | Sort-Object Version -Descending)
    foreach ($runtime in $runtimes) {
        $candidate = Join-Path $runtime.InstallLocation 'dependencies\python\python.exe'
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
    }
    throw 'Python tapilmadi. -PythonPath ile lokal Python yolunu gosterin.'
}

# Admin acari yalniz lokal Python stdin-ine gedir; servere ancaq yeni mehdud acar gonderilir.
function Invoke-BackupKeyRotation([string] $RuntimePath) {
    $python = Find-BackupPython $RuntimePath
    $script = Join-Path $PSScriptRoot 'rotate_upload_key.py'
    Write-Host 'Bu emeliyyat backup baslatmir. Acarlari ve ekran goruntusunu cata gondermeyin.'
    Write-Host 'Kohne Write Only acarini deyil, acar yaratmaq/legv etmek selahiyyetli B2 admin/master acarini daxil edin.'
    Write-Host 'Admin acari yalniz bu komputerin yaddasinda istifade olunur, servere yazilmir.'
    $keyId = $null
    $key = $null
    $payload = $null
    try {
        $keyId = Read-Host 'B2 admin/master keyID' -AsSecureString
        $key = Read-Host 'B2 admin/master applicationKey' -AsSecureString
        $payload = New-UploadCredentialPayload (Get-PrivateText $keyId) (Get-PrivateText $key)
        $raw = $payload | & $python -B $script 2>$null
        $code = $LASTEXITCODE
        $result = ($raw -join "`n") | ConvertFrom-Json
        if ($code -ne 0 -or $result.status -ne 'verified') {
            $allowedPhases = @('preflight', 'creation_result_unknown', 'created_not_installed',
                'installation_result_unknown', 'installed_old_revocation_pending', 'old_revoked_final_check_pending')
            $phase = 'unknown'
            if ($result.PSObject.Properties.Name -contains 'phase' -and $result.phase -cin $allowedPhases) { $phase = $result.phase }
            Write-Host "Tamamlanmadi. Merhele: $phase. Avtomatik tekrar etmeyin; yalniz bu merheleni bildirin."
            return $false
        }
        if (($result.capabilities -join ',') -cne 'writeFiles' -or
            $result.old_key_revoked -isnot [bool] -or $result.old_key_revoked -ne $true -or
            $result.backup_started -isnot [bool] -or $result.backup_started -ne $false) { throw 'Unexpected receipt.' }
        $expires = [DateTimeOffset]::Parse($result.expires_at_utc).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss')
        Write-Host 'Hazirdir: yeni acar yoxlanildi, serverde evezlendi (0600), kohne acar legv edildi.'
        Write-Host 'Icaze: yalniz writeFiles. Bucket: ecafe-backups-2026-1130. Prefiks: ecafe/.'
        Write-Host "Bitme tarixi (UTC): $expires. Backup BASLAMAYIB."
        return $true
    }
    finally {
        if ($null -ne $keyId) { $keyId.Dispose() }
        if ($null -ne $key) { $key.Dispose() }
        $payload = $null
        $raw = $null
        $keyId = $null
        $key = $null
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    try {
        if (-not (Invoke-BackupKeyRotation $PythonPath)) { exit 1 }
    }
    catch {
        Write-Host 'Emeliyyat tamamlanmadi. Acarlari gondermeyin; yalniz xeta oldugunu bildirin. Yeniden isletmeyin.'
        exit 1
    }
}
