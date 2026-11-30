Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Prepare-BackupRecovery.ps1')
$checks = 0

# Secret olmadan ACL ve wrapper sertlerini yoxlayir.
function Assert-RecoveryCheck([bool] $Condition) {
    if (-not $Condition) { throw 'Recovery wrapper check failed.' }
    $script:checks += 1
}

$originalHome = $env:USERPROFILE
$temporary = Join-Path ([IO.Path]::GetTempPath()) ('ecafe-recovery-acl-test-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($temporary)
$private = $null
try {
    $env:USERPROFILE = $temporary
    $private = New-PrivateRecoveryDirectory
    Assert-RecoveryCheck ($private.StartsWith($temporary + [IO.Path]::DirectorySeparatorChar))
    $acl = Get-Acl -LiteralPath $private
    Assert-RecoveryCheck $acl.AreAccessRulesProtected
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    Assert-RecoveryCheck ($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -ceq $sid)
    $rules = $acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
    Assert-RecoveryCheck ($rules.Count -eq 2)
    foreach ($rule in $rules) {
        Assert-RecoveryCheck ($rule.IdentityReference.Value -in @($sid, 'S-1-5-18'))
        Assert-RecoveryCheck ($rule.AccessControlType -eq 'Allow')
    }
}
finally {
    $env:USERPROFILE = $originalHome
    # Yalniz testde yaranmis bos qovluqlari qeyri-rekursiv temizleyir.
    if ($private -and $private.StartsWith($temporary + [IO.Path]::DirectorySeparatorChar)) { [IO.Directory]::Delete($private) }
    [IO.Directory]::Delete($temporary)
}
$source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Prepare-BackupRecovery.ps1'))
$errors = $null
$tokens = $null
[void][Management.Automation.Language.Parser]::ParseInput($source, [ref]$tokens, [ref]$errors)
Assert-RecoveryCheck ($errors.Count -eq 0)
foreach ($guard in @('-AsSecureString', '$payload | & $python', '--identity $root', '--finish $root',
    'private_identity_on_server', 'read_key_on_server', 'backup_started', '2>$null')) {
    Assert-RecoveryCheck ($source.Contains($guard))
}
Write-Host "$checks recovery wrapper checks passed; private ACL tested in temporary directory, no keys or B2 calls."
