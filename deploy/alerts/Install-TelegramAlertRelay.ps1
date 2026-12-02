param([string] $PythonPath)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$requestedPython = $PythonPath
. (Join-Path $PSScriptRoot '..\backup\Rotate-BackupUploadKey.ps1')

# Sirrler maskalanir; bot nonce ile yeniden tesdiqlenir; lokal credential fayli yaranmir.
function Install-TelegramAlertRelay([string] $RuntimePath) {
    $python = Find-BackupPython $RuntimePath
    $token = $null
    $secret = $null
    $payload = $null
    try {
        Write-Host 'Yalniz ayrica alert xidmeti qurulur. API/DB/Redis/backup restart edilmir.'
        Write-Host 'Tokeni, Client Secret-i ve bu pencerenin seklini cata gonderme.'
        $token = Read-Host 'ECafe Alerts Telegram bot tokeni' -AsSecureString
        $secret = Read-Host 'Sentry ECafe Telegram Alerts CLIENT SECRET (Auth Token/DSN deyil)' -AsSecureString
        $payload = @{ token = (Get-PrivateText $token); secret = (Get-PrivateText $secret) } | ConvertTo-Json -Compress
        $done = $false
        $payload | & $python -B (Join-Path $PSScriptRoot 'provision_relay.py') 2>$null | ForEach-Object {
            $item = $_ | ConvertFrom-Json
            if ($item.kind -ceq 'pairing' -and $item.code -cmatch '^ecafe-pair-[A-Za-z0-9_-]{32}$' -and $item.bot -ceq 'ecafe_ops_alerts_bot') {
                Write-Host 'Telegram-da yalniz @ecafe_ops_alerts_bot-a bu birdafelik kodu gonder:'
                Write-Host $item.code
            }
            elseif ($item.kind -ceq 'result' -and $item.status -ceq 'relay_ready' -and $item.existing_containers_unchanged -eq $true) {
                $done = $true
            }
            else { throw 'Activation not confirmed.' }
        }
        if ($LASTEXITCODE -ne 0 -or -not $done) { throw 'Activation not confirmed.' }
        Write-Host 'HAZIRDIR: ayrica xidmet ve HTTPS route isleyir; sirr fayli 0600, qovluq 0700.'
        Write-Host 'Movcud konteynerler deyismedi. Sentry alert qaydasi hele qurulmayib.'
    }
    finally {
        if ($null -ne $token) { $token.Dispose() }
        if ($null -ne $secret) { $secret.Dispose() }
        $payload = $null
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    try { Install-TelegramAlertRelay $requestedPython }
    catch {
        Write-Host 'Qurasdirma tesdiqlenmedi. Avtomatik tekrar etme; yalniz bu neticeni bildir. Sirr/log gonderme.'
        exit 1
    }
}
