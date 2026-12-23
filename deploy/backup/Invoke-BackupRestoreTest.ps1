param(
    [string] $RecipientSha256 = '3d373d60f448646259e72165d9099fbec69b2816844d964dc5e372d3ed5db87a',
    [string] $BackupPath = 'C:\Users\mirvaleh.ibrahimli\Downloads\ecafe_manual_20261130T123845Z-18554ffe_backup.tar.gz.age',
    [string] $IdentityPath = 'C:\Users\mirvaleh.ibrahimli\ECafe-Recovery-20261130T115312Z-31148d\recovery-identity.age',
    [string] $ApprovedReceiptPath,
    [string] $ApprovedReceiptSha256,
    [string] $PythonPath,
    [string] $DockerPath = 'C:\Program Files\Docker\Docker\resources\bin\docker.exe',
    [switch] $PreflightOnly,
    [switch] $PullImages,
    [switch] $Cleanup
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Prepare-BackupRecovery.ps1') -PythonPath $PythonPath

# Parol parametr deyil: age terminalinda gizli daxil edilir; sadece lokal Docker Desktop istifade olunur.
function Invoke-IsolatedRestoreTest {
    $python = Find-BackupPython $PythonPath
    foreach ($file in @($BackupPath, $IdentityPath, $DockerPath)) {
        if (-not [IO.Path]::IsPathRooted($file) -or -not (Test-Path -LiteralPath $file -PathType Leaf)) {
            throw 'Required local file missing.'
        }
    }
    $arguments = @('-B', (Join-Path $PSScriptRoot 'restore_local.py'), '--docker', $DockerPath,
        '--backup', $BackupPath, '--identity', $IdentityPath, '--recipient-sha256', $RecipientSha256)
    if ($ApprovedReceiptPath -or $ApprovedReceiptSha256) {
        if (-not [IO.Path]::IsPathRooted($ApprovedReceiptPath) -or
            -not (Test-Path -LiteralPath $ApprovedReceiptPath -PathType Leaf) -or
            $ApprovedReceiptSha256 -cnotmatch '^[0-9a-f]{64}$') { throw 'Approved receipt and its trusted SHA-256 are required.' }
        $arguments += @('--receipt', $ApprovedReceiptPath, '--receipt-sha256', $ApprovedReceiptSha256)
    }
    $work = $null
    if ($PreflightOnly) {
        $arguments += '--preflight'
    } else {
        $work = New-PrivateRecoveryDirectory 'ECafe-RestoreTest'
        $arguments += @('--work', $work)
        if ($PullImages) { $arguments += '--pull-images' }
        if ($Cleanup) { $arguments += '--cleanup' }
    }
    Write-Host 'Canli servere baglanti yoxdur. SSH, canli DB ve B2 write istifade edilmir.'
    if (-not $PreflightOnly) {
        Write-Host 'age sorusanda secilmis recovery kimliyinin parolunu gizli daxil et. Parolu cata yazma.'
        Write-Host 'Bu sifreli arxivden yalniz DB ve obyektler lokal private test qovluguna acilacaq.'
        Write-Host 'Server konfiqurasiyasi, roles.sql ve gizli acarlar ise salinmayacaq.'
        Write-Host "Test hesabat qovlugu: $work"
    }
    $raw = & $python @arguments 2>$null
    $code = $LASTEXITCODE
    $result = ($raw -join "`n") | ConvertFrom-Json
    if ($code -ne 0 -or $result.status -notin @('restore_verified', 'preflight_verified')) {
        $phase = 'local_preflight'
        $phases = @('local_preflight', 'decrypting_and_validating_archive', 'restoring_isolated_postgres', 'restoring_isolated_minio')
        if ($result.PSObject.Properties.Name -contains 'phase' -and $result.phase -cin $phases) { $phase = $result.phase }
        Write-Host "BERPA TESDIQLENMEDI. Merhele: $phase. Parolu veya ham loglari gonderme."
        if ($result.PSObject.Properties.Name -contains 'error_code') {
            switch ($result.error_code) {
                'local_docker_command_failed' { Write-Host 'Docker Desktop-u ac, Linux engine islediyine emin ol. Image yoxlamasi da alinmamis ola biler.' }
                'approved_image_not_cached' { Write-Host 'Tesdiqlenmis image lokalda yoxdur. -PullImages ile yalniz resmi registry-den almaq mumkundur; alinmasa dayanacaq.' }
                'local_docker_required' { Write-Host 'Uzaq Docker context redd edildi. Yalniz bu komputerin Docker Desktop-u qebul edilir.' }
                'docker_environment_override_not_allowed' { Write-Host 'DOCKER_HOST/DOCKER_CONTEXT override-i var. Script hedefi ozbasina deyismir; lokal context-i yoxla.' }
                'ciphertext_hash_mismatch' { Write-Host 'Backup hash-i uygun deyil. Davam etme.' }
                'wrong_backup_file' { Write-Host 'Backup fayli/yolu ve ya olcusu uygun deyil.' }
                'approved_receipt_hash_mismatch' { Write-Host 'Tesdiq faylinin hash-i uygun deyil. Davam etme.' }
            }
        }
        return $false
    }
    if ($PreflightOnly) {
        Write-Host 'LOKAL HAZIRLIQ UGURLUDUR. Konteyner yaranmayib, parol sorusulmayib.'
    } else {
        if ($result.production_touched -isnot [bool] -or $result.production_touched -ne $false -or
            $result.application_started -isnot [bool] -or $result.application_started -ne $false) { throw 'Unexpected receipt.' }
        Write-Host 'BERPA SINAGI UGURLUDUR. Canli sisteme toxunulmadi.'
        Write-Host ('Berpa olunan cedveller: ' + [int]$result.database.table_count)
        Write-Host ('Butovluyu yoxlanilan obyektler: ' + [int]$result.object_checksums_verified)
        if ($Cleanup -and $result.cleanup_completed) {
            Write-Host 'Yalniz bu sinaqda yaradilmis konteyner/volume ve acilmis test fayllari temizlendi.'
        } else {
            Write-Host 'Test resurslari dayandirilib saxlanib. Onlarda berpa olunmus mexfi melumat ola biler.'
        }
    }
    return $true
}

if ($MyInvocation.InvocationName -ne '.') {
    try {
        if (-not (Invoke-IsolatedRestoreTest)) { exit 1 }
    } catch {
        Write-Host 'Sinag tamamlanmadi. Canli sisteme emr gonderilmedi. Parolu/ham loglari gonderme.'
        exit 1
    }
}
