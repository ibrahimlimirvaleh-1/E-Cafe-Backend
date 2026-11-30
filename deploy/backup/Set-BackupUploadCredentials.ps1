# Run manually in your own PowerShell window. Never enter real keys in chat.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# SecureString deyerini yalniz SSH standart girisi ucun acir; BSTR yaddasini temizleyir.
function Get-PrivateText([Security.SecureString] $Value) {
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Value)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer).Trim() }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}

# Mexfi deyerleri komanda arqumentine deyil, mehdud JSON girisine yerlesdirir.
function New-UploadCredentialPayload([string] $KeyId, [string] $ApplicationKey) {
    if ($KeyId -cnotmatch '^[A-Za-z0-9_-]{8,256}$' -or $ApplicationKey -cnotmatch '^[A-Za-z0-9_+/=-]{16,512}$') {
        throw 'Acar deyerleri bos ve ya uygun formatda deyil. Deyerler gosterilmedi.'
    }
    return (@{
        version = 1
        bucket = 'ecafe-backups-2026-1130'
        endpoint = 'https://s3.us-east-005.backblazeb2.com'
        prefix = 'ecafe/'
        key_id = $KeyId
        application_key = $ApplicationKey
    } | ConvertTo-Json -Compress)
}

# Uzaq Python kodunu sirrsiz arqument kimi kodlayir; acar bu metne daxil edilmir.
function New-InstallerCommand([string] $Source) {
    $encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($Source))
    return "python3 -c 'import base64,sys;exec(base64.b64decode(sys.argv[1]))' $encoded"
}

# Yalniz gozlenilen ugurlu, sirrsiz server cavabini qebul edir.
function Confirm-InstallerResponse([string] $Response, [int] $ExitCode) {
    if ($ExitCode -ne 0) { throw 'SSH ve ya gizli faylin yaradilmasi alinmadi. Movcud fayl deyisdirilmedi.' }
    try { $result = $Response | ConvertFrom-Json }
    catch { throw 'Serverden gozlenilen tesdiq alinmadi. Ham cevab gosterilmedi.' }
    $names = @($result.PSObject.Properties.Name | Sort-Object)
    if (($names -join ',') -ne 'backup_started,directory_mode,mode,status' -or
        $result.status -ne 'stored' -or $result.mode -ne '0600' -or
        $result.directory_mode -ne '0700' -or $result.backup_started -isnot [bool] -or $result.backup_started -ne $false) {
        throw 'Serverin gizli fayl tesdiqi uygun deyil. Ham cavab gosterilmedi.'
    }
}

# Istifadecinin oz terminalinda gizli daxil edilen acar SSH ile servere gedir; diskde lokal nusxe yaranmir.
function Invoke-UploadCredentialSetup {
    $ssh = Join-Path $env:WINDIR 'System32\OpenSSH\ssh.exe'
    $identity = Join-Path $env:USERPROFILE '.ssh\ecafe_github_actions'
    $installer = Join-Path $PSScriptRoot 'install_upload_credentials.py'
    foreach ($file in @($ssh, $identity, $installer)) {
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw 'Lazim olan SSH ve ya installer fayli tapilmadi.' }
    }
    Write-Host 'B2 acarlari gizli daxil edilecek. Onlari cata yazmayin.'
    Write-Host 'Hedef: deploy@2.28.52.34, ecafe-backups-2026-1130, ecafe/'
    $keyId = $null
    $key = $null
    $payload = $null
    try {
        $keyId = Read-Host 'Backblaze keyID' -AsSecureString
        $key = Read-Host 'Backblaze applicationKey' -AsSecureString
        $payload = New-UploadCredentialPayload (Get-PrivateText $keyId) (Get-PrivateText $key)
        $command = New-InstallerCommand ([IO.File]::ReadAllText($installer))
        $response = $payload | & $ssh -o BatchMode=yes -o StrictHostKeyChecking=yes -o UpdateHostKeys=no `
            -o ConnectTimeout=10 -o ServerAliveInterval=10 -o ServerAliveCountMax=2 `
            -o RequestTTY=no -o LogLevel=ERROR -i $identity deploy@2.28.52.34 $command 2>$null
        $code = $LASTEXITCODE
        Confirm-InstallerResponse ($response -join "`n") $code
        Write-Host 'Hazirdir: serverde gizli fayl yaradildi (0600), qovluq 0700-dir.'
        Write-Host 'Backup baslamayib. Acarin B2 icazeleri hele tesdiqlenmeyib.'
    }
    finally {
        if ($null -ne $keyId) { $keyId.Dispose() }
        if ($null -ne $key) { $key.Dispose() }
        $payload = $null
        $keyId = $null
        $key = $null
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    try { Invoke-UploadCredentialSetup }
    catch {
        Write-Host 'Qurasdirma tamamlanmadi. Acarlari cata gondermeyin; yalniz xeta oldugunu bildirin.'
        exit 1
    }
}
