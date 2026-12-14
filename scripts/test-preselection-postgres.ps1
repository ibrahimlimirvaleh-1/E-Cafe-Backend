param(
    [string]$Filter = 'FullyQualifiedName~PreselectionD',
    [string]$BrowserScript = '',
    [string]$ResultsDirectory = "$env:TEMP/ecafe-preselection-d-results",
    [string]$PostgresBin = (Join-Path $env:ProgramFiles 'PostgreSQL/16/bin')
)
$ErrorActionPreference = 'Stop'
$pgBin = [IO.Path]::GetFullPath($PostgresBin)
foreach ($binary in @('initdb.exe', 'pg_ctl.exe')) {
    if (-not (Test-Path -LiteralPath (Join-Path $pgBin $binary) -PathType Leaf)) {
        throw 'Provide -PostgresBin pointing to the installed PostgreSQL bin directory.'
    }
}
$runId = [Guid]::NewGuid().ToString('N')
$root = [IO.Path]::GetFullPath((Join-Path $env:TEMP ('ecafe-preselection-d-' + $runId)))
$data = Join-Path $root 'data'
$started = $false
New-Item -ItemType Directory -Path $root | Out-Null
[IO.File]::WriteAllText((Join-Path $root 'owner.txt'), $runId)
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$listener.Start()
$port = $listener.LocalEndpoint.Port
$listener.Stop()
if ($port -eq 5432) { throw 'Default database port is forbidden.' }
try {
    & (Join-Path $pgBin 'initdb.exe') -D $data -U postgres -A trust --no-locale --encoding=UTF8 *> (Join-Path $root 'initdb.log')
    if ($LASTEXITCODE) { throw 'Isolated initdb failed.' }
    $process = Start-Process -FilePath (Join-Path $pgBin 'pg_ctl.exe') -ArgumentList @('start', '-D', $data, '-l', (Join-Path $root 'server.log'), '-o', ('"-h 127.0.0.1 -p ' + $port + '"'), '-w') -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $root 'start.out') -RedirectStandardError (Join-Path $root 'start.err')
    $process.WaitForExit()
    if ($process.ExitCode) { throw 'Isolated PostgreSQL start failed.' }
    $started = $true
    $env:ECAFE_STOCK_TEST_CONNECTION = "Host=127.0.0.1;Port=$port;Database=postgres;Username=postgres;Pooling=false;Timeout=10"
    if ($BrowserScript) {
        $resolvedScript = (Resolve-Path -LiteralPath $BrowserScript).Path
        if ([IO.Path]::GetExtension($resolvedScript) -notin @('.mjs', '.cjs', '.js')) { throw 'Expected an explicit local browser runner.' }
        $env:ECAFE_D_BROWSER_SCRIPT = $resolvedScript
    }
    dotnet test tests/ECafe.Tests/ECafe.Tests.csproj -c Release --no-build --no-restore --nologo -v minimal --filter $Filter --logger 'trx;LogFileName=preselection-d.trx' --results-directory $ResultsDirectory -- xUnit.ParallelizeTestCollections=false
    if ($LASTEXITCODE) { throw 'Preselection test run failed; inspect TRX output.' }
}
finally {
    Remove-Item Env:ECAFE_STOCK_TEST_CONNECTION -ErrorAction SilentlyContinue
    Remove-Item Env:ECAFE_D_BROWSER_SCRIPT -ErrorAction SilentlyContinue
    if ($started -or (Test-Path -LiteralPath (Join-Path $data 'postmaster.pid'))) {
        & (Join-Path $pgBin 'pg_ctl.exe') stop -D $data -m fast -w *> (Join-Path $root 'stop.log')
        if ($LASTEXITCODE) { throw 'Owned PostgreSQL stop failed; cluster retained.' }
    }
    $tempBoundary = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    if (-not $root.StartsWith($tempBoundary, [StringComparison]::OrdinalIgnoreCase) -or [IO.File]::ReadAllText((Join-Path $root 'owner.txt')) -ne $runId) {
        throw 'Cleanup boundary or ownership mismatch.'
    }
    Remove-Item -LiteralPath $root -Recurse -Force
    Write-Output 'Stopped and cleaned only this run-owned loopback PostgreSQL cluster.'
}
