Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Rotate-BackupUploadKey.ps1')
$checks = 0

# Sintetik test xetalarinda ham skript cavabi ve ya gizli deyer gosterilmir.
function Assert-RotationCheck([bool] $Condition) {
    if (-not $Condition) { throw 'Rotation wrapper check failed.' }
    $script:checks += 1
}

$python = Find-BackupPython ''
Assert-RotationCheck ([IO.Path]::IsPathRooted($python))
Assert-RotationCheck (Test-Path -LiteralPath $python -PathType Leaf)
Assert-RotationCheck ((Find-BackupPython $python) -ceq $python)
$rejected = $false
try { Find-BackupPython 'relative-python.exe' } catch { $rejected = $true }
Assert-RotationCheck $rejected
$source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Rotate-BackupUploadKey.ps1'))
foreach ($guard in @('-AsSecureString', '2>$null', '-B $script', '$payload | & $python',
    'installation_result_unknown', 'old_key_revoked', 'backup_started')) {
    Assert-RotationCheck ($source.Contains($guard))
}
$errors = $null
$tokens = $null
[void][Management.Automation.Language.Parser]::ParseInput($source, [ref]$tokens, [ref]$errors)
Assert-RotationCheck ($errors.Count -eq 0)
Write-Host "$checks rotation wrapper checks passed; no prompts, SSH, or B2 calls."
