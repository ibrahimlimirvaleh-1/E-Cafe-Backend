param([string] $PythonPath)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$requestedPython = $PythonPath
. (Join-Path $PSScriptRoot '..\backup\Rotate-BackupUploadKey.ps1')

# Token maskalanmis daxil olur; private chat random challenge ile tesdiqlenir, yalniz test mesaji gonderilir.
function Test-TelegramAlertBot([string] $RuntimePath) {
    $python = Find-BackupPython $RuntimePath
    $secret = $null
    $payload = $null
    try {
        Write-Host 'Server/Sentry/backup DEYISMIR. Tokeni ve ekran goruntusunu cata gonderme.'
        $secret = Read-Host 'ECafe Alerts bot tokeni' -AsSecureString
        $payload = @{ token = (Get-PrivateText $secret) } | ConvertTo-Json -Compress
        $verified = $false
        $payload | & $python -B (Join-Path $PSScriptRoot 'verify_telegram_bot.py') 2>$null | ForEach-Object {
            $item = $_ | ConvertFrom-Json
            if ($item.kind -ceq 'pairing' -and $item.code -cmatch '^ecafe-pair-[A-Za-z0-9_-]{32}$' -and $item.bot -ceq 'ecafe_ops_alerts_bot') {
                Write-Host 'Telegram-da @ecafe_ops_alerts_bot chatina bu kodu oldugu kimi gonder (5 deqiqe vaxt var):'
                Write-Host $item.code
                Write-Host 'Kodu bu cata deyil, yalniz Telegram botuna gonder.'
            }
            elseif ($item.kind -ceq 'result' -and $item.status -ceq 'verified_test_message_sent' -and $item.credentials_saved -eq $false) {
                $verified = $true
            }
            else { throw 'Bot check not confirmed.' }
        }
        if ($LASTEXITCODE -ne 0 -or -not $verified) { throw 'Bot check not confirmed.' }
        Write-Host 'HAZIRDIR: bot ve sexsi chat yoxlanildi, TEST mesaji gonderildi.'
        Write-Host 'Token saxlanmadi. Sentry/server deyismedi; real xeta xeberdarliqlari hele aktiv deyil.'
    }
    finally {
        if ($null -ne $secret) { $secret.Dispose() }
        $payload = $null
        $secret = $null
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    try { Test-TelegramAlertBot $requestedPython }
    catch {
        Write-Host 'Bot yoxlamasi tesdiqlenmedi. Tokeni ve loglari gonderme; yalniz bu neticeni bildir.'
        exit 1
    }
}
