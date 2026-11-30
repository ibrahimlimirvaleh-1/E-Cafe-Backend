Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$runtime = 'C:\Program Files\WindowsApps\OpenAI.CodexPrimaryRuntime.v26-1123-915-0_26.1123.915.0_x64__3k8sg7r9htsxt\dependencies\python\python.exe'
. (Join-Path $PSScriptRoot 'Invoke-BackupRestoreTest.ps1') -PythonPath $runtime
$checks = 0

# Yalniz wrapper ve ACL sertlerini yoxlayir; native restore veya age isletmir.
function Assert-RestoreCheck([bool] $Condition) {
    if (-not $Condition) { throw 'Restore wrapper test failed.' }
    $script:checks += 1
}

Assert-RestoreCheck ($PythonPath -ceq $runtime)
Assert-RestoreCheck ((Find-BackupPython $PythonPath) -ceq $runtime)
$source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Invoke-BackupRestoreTest.ps1'))
$errors = $null
$tokens = $null
[void][Management.Automation.Language.Parser]::ParseInput($source, [ref]$tokens, [ref]$errors)
Assert-RestoreCheck ($errors.Count -eq 0)
foreach ($guard in @('PreflightOnly', 'PullImages', 'Cleanup', '--preflight', '--cleanup', '--pull-images',
    "New-PrivateRecoveryDirectory 'ECafe-RestoreTest'", 'production_touched', 'application_started', '2>$null')) {
    Assert-RestoreCheck ($source.Contains($guard))
}
Assert-RestoreCheck (-not $source.Contains('Read-Host'))
Assert-RestoreCheck (-not $source.Contains('ssh.exe'))
$originalHome = $env:USERPROFILE
$temporary = Join-Path ([IO.Path]::GetTempPath()) ('ecafe-restore-acl-test-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($temporary)
$private = $null
try {
    $env:USERPROFILE = $temporary
    $private = New-PrivateRecoveryDirectory 'ECafe-RestoreTest'
    Assert-RestoreCheck ([IO.Path]::GetFileName($private).StartsWith('ECafe-RestoreTest-'))
    Assert-RestoreCheck (Get-Acl -LiteralPath $private).AreAccessRulesProtected
    $rules = (Get-Acl -LiteralPath $private).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
    Assert-RestoreCheck ($rules.Count -eq 2)
}
finally {
    $env:USERPROFILE = $originalHome
    if ($private -and $private.StartsWith($temporary + [IO.Path]::DirectorySeparatorChar)) { [IO.Directory]::Delete($private) }
    [IO.Directory]::Delete($temporary)
}
Write-Host "$checks restore wrapper checks passed; no Docker, decryption, or production operations."
