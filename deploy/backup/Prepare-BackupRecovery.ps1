param([string] $PythonPath)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Rotate-BackupUploadKey.ps1') -PythonPath $PythonPath

# Repo ve OneDrive xaricinde yeni qovlugu birbasa yalniz cari istifadeci/SYSTEM DACL ile yaradir.
function New-PrivateRecoveryDirectory([ValidateSet('ECafe-Recovery', 'ECafe-RestoreTest')][string] $Prefix = 'ECafe-Recovery') {
    $name = $Prefix + '-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6)
    $path = Join-Path $env:USERPROFILE $name
    if (Test-Path -LiteralPath $path) { throw 'Existing directory not allowed.' }
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $system = New-Object Security.Principal.SecurityIdentifier('S-1-5-18')
    $acl = New-Object Security.AccessControl.DirectorySecurity
    $acl.SetOwner($sid)
    $acl.SetAccessRuleProtection($true, $false)
    $inherit = [Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit'
    foreach ($identity in @($sid, $system)) {
        $rule = New-Object Security.AccessControl.FileSystemAccessRule($identity, 'FullControl', $inherit, 'None', 'Allow')
        [void]$acl.AddAccessRule($rule)
    }
    [void][IO.Directory]::CreateDirectory($path, $acl)
    $actual = Get-Acl -LiteralPath $path
    if (-not $actual.AreAccessRulesProtected) { throw 'Private ACL not protected.' }
    $rules = $actual.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
    foreach ($rule in $rules) {
        if ($rule.IdentityReference.Value -notin @($sid.Value, 'S-1-5-18') -or $rule.AccessControlType -ne 'Allow') {
            throw 'Unexpected ACL.'
        }
    }
    return $path
}

# age parolu birbasa terminalda sorusur; B2 master acari ise SecureString ile lokal Python stdin-ine gedir.
function Invoke-RecoveryPreparation([string] $RuntimePath) {
    $python = Find-BackupPython $RuntimePath
    $script = Join-Path $PSScriptRoot 'prepare_recovery.py'
    $root = New-PrivateRecoveryDirectory
    Write-Host "Gizli berpa qovlugu: $root"
    Write-Host 'Bu qovlugu, acarlari ve ekran goruntulerini cata gondermeyin.'
    Write-Host 'Backup BASLAMIR. age sifreleme alati resmi menbeden SHA-256 yoxlamasi ile alinacaq.'
    Write-Host 'age parol sorusanda oz uzun, benzersiz parolunu yaz; bos buraxma. Parolu parol menecerinde saxla.'
    Write-Host 'Sonraki yoxlamalarda hemin parol yeniden sorusula biler.'
    $raw = & $python -B $script --identity $root 2>$null
    $code = $LASTEXITCODE
    $identityResult = ($raw -join "`n") | ConvertFrom-Json
    if ($code -ne 0 -or $identityResult.status -ne 'identity_prepared') { throw 'Identity preparation failed.' }
    Write-Host 'Parolla qorunan gizli sifreleme acari hazirdir. Indi B2 master acarini gizli daxil et.'
    $keyId = $null
    $key = $null
    $payload = $null
    try {
        $keyId = Read-Host 'B2 admin/master keyID' -AsSecureString
        $key = Read-Host 'B2 admin/master applicationKey' -AsSecureString
        $payload = New-UploadCredentialPayload (Get-PrivateText $keyId) (Get-PrivateText $key)
        $raw = $payload | & $python -B $script --finish $root 2>$null
        $code = $LASTEXITCODE
        $result = ($raw -join "`n") | ConvertFrom-Json
        if ($code -ne 0 -or $result.status -ne 'verified') {
            $phases = @('local_preflight', 'server_preflight', 'read_key_creation_or_verification',
                'read_key_encrypted_storage', 'read_key_recovery_check', 'public_server_configuration',
                'server_ciphertext_recovery_check')
            $phase = 'unknown'
            if ($result.PSObject.Properties.Name -contains 'phase' -and $result.phase -cin $phases) { $phase = $result.phase }
            Write-Host "Tamamlanmadi. Merhele: $phase. Yeniden isletme; yalniz merheleni bildir. Qovlugu silme."
            return $false
        }
        if (($result.read_capabilities -join ',') -cne 'listFiles,readFiles' -or
            $result.private_identity_on_server -isnot [bool] -or $result.private_identity_on_server -ne $false -or
            $result.read_key_on_server -isnot [bool] -or $result.read_key_on_server -ne $false -or
            $result.backup_started -isnot [bool] -or $result.backup_started -ne $false) { throw 'Unexpected receipt.' }
        $expires = [DateTimeOffset]::Parse($result.expires_at_utc).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss')
        Write-Host 'Hazirdir: age sifrelemesi ve acilma sinagi kecdi. Serverde yalniz public acar var.'
        Write-Host 'B2 berpa acari yoxlanildi: yalniz listFiles/readFiles, ecafe-backups-2026-1130, ecafe/.'
        Write-Host "Berpa acarinin bitme tarixi (UTC): $expires. Backup BASLAMAYIB."
        Write-Host 'Gizli identity ve B2 berpa acari lokal qovluqda sifrelenib; master saxlanmayib.'
        Write-Host 'Qovlugun nusxesini ayrica offline dasiyiciya saxla, age parolunu ise ayrica parol menecerinde saxla.'
        Write-Host 'Offline nusxe ve real melumatin berpa sinagi hele tesdiqlenmeyib.'
        return $true
    }
    finally {
        if ($null -ne $keyId) { $keyId.Dispose() }
        if ($null -ne $key) { $key.Dispose() }
        $keyId = $null
        $key = $null
        $payload = $null
        $raw = $null
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    try {
        if (-not (Invoke-RecoveryPreparation $PythonPath)) { exit 1 }
    }
    catch {
        Write-Host 'Hazirliq tamamlanmadi. Qovlugu silme, yeniden isletme ve acarlari gonderme; yalniz xeta oldugunu bildir.'
        exit 1
    }
}
