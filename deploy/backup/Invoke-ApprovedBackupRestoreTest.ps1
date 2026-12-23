param(
    [string] $RecipientSha256 = '3d373d60f448646259e72165d9099fbec69b2816844d964dc5e372d3ed5db87a',
    [Parameter(Mandatory = $true)][string] $ReceiptPath,
    [Parameter(Mandatory = $true)][string] $ReceiptSha256,
    [string] $RecoveryDirectory = 'C:\Users\mirvaleh.ibrahimli\ECafe-Recovery-20261130T115312Z-31148d',
    [string] $PythonPath,
    [string] $DockerPath = 'C:\Program Files\Docker\Docker\resources\bin\docker.exe',
    [switch] $PreflightOnly,
    [switch] $Cleanup
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Prepare-BackupRecovery.ps1') -PythonPath $PythonPath

try {
    $python = Find-BackupPython $PythonPath
    if (-not [IO.Path]::IsPathRooted($ReceiptPath) -or $ReceiptSha256 -cnotmatch '^[0-9a-f]{64}$') {
        throw 'Trusted receipt path and hash are required.'
    }
    $identity = Join-Path $RecoveryDirectory 'recovery-identity.age'
    $credentials = Join-Path $RecoveryDirectory 'b2-read-credentials.age'
    $arguments = @('-B', (Join-Path $PSScriptRoot 'download_approved_backup.py'), '--receipt', $ReceiptPath,
        '--receipt-sha256', $ReceiptSha256, '--recipient-sha256', $RecipientSha256, '--identity', $identity, '--credentials', $credentials, '--docker', $DockerPath)
    $raw = & $python @arguments --preflight 2>$null
    $code = $LASTEXITCODE
    $ready = ($raw -join "`n") | ConvertFrom-Json
    if ($code -ne 0 -or $ready.status -cne 'download_preflight_verified') { throw 'Preflight failed.' }
    if ($PreflightOnly) {
        Write-Host 'LOKAL HAZIRLIQ UGURLUDUR. Receipt, sifreli acar fayllari, lokal Docker ve image-ler yoxlanildi.'
        Write-Host 'Parol sorusulmadi; B2/SSH sorgusu, konteyner yaratma ve berpa olmadi.'
        exit 0
    }
    $privateDownload = New-PrivateRecoveryDirectory 'ECafe-RestoreTest'
    $downloadedBackup = Join-Path $privateDownload 'backup.tar.gz.age'
    Write-Host 'Yalniz tesdiqlenmis B2 versiyasi endirilir; upload/delete/SSH ve canli DB emri yoxdur.'
    Write-Host 'age sorusanda sifreleme parolunu gizli daxil et. Parolu cata yazma.'
    $raw = & $python @arguments --output $downloadedBackup 2>$null
    $code = $LASTEXITCODE
    $download = ($raw -join "`n") | ConvertFrom-Json
    if ($code -ne 0 -or $download.status -cne 'download_verified') {
        $phases = @('local_preflight', 'decrypting_read_credential', 'verify_read_only_authority', 'downloading_exact_version')
        if ($download.PSObject.Properties.Name -contains 'phase' -and $download.phase -cin $phases) {
            Write-Host ('Endirme tesdiqlenmedi. Merhele: ' + $download.phase)
        }
        throw 'Download not verified.'
    }
    Write-Host 'B2 NUSXESI TESDIQLENDI: exact versiya, olcu, SHA-1 ve SHA-256 uygundur.'
    Write-Host 'Indi izolasiya olunmus lokal DB/fayl berpa sinagi. age eyni parolu yeniden sorusa biler.'
    . (Join-Path $PSScriptRoot 'Invoke-BackupRestoreTest.ps1') -BackupPath $downloadedBackup -IdentityPath $identity `
        -ApprovedReceiptPath $ReceiptPath -ApprovedReceiptSha256 $ReceiptSha256 -RecipientSha256 $RecipientSha256 -PythonPath $python `
        -DockerPath $DockerPath -Cleanup:$Cleanup
    if (-not (Invoke-IsolatedRestoreTest)) { exit 1 }
} catch {
    Write-Host 'Yoxlama tamamlanmadi. Canli sisteme toxunulmadi. Parolu/acarlari/ham loglari gonderme.'
    exit 1
}
