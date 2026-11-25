# Pruebas con cobertura (constitucion General 8.6). Uso, desde cualquier carpeta:
#   pwsh MusicPlayer.Tests/cobertura.ps1 [-Detalle]
# Compila y pasa el banco (net10.0: modelos, servicios, motor de reproduccion, paginas, controles y
# Shell) con coverlet y da las dos cifras: cobertura de lo instrumentado (lo que compila el banco) y
# cobertura de toda la app, que cuenta solo codigo ejecutable (General 8.6, 2026-11-25) con el script
# comun Mobile/Shared/cobertura-app.py; lo que ningun banco compila (Platforms\Android, bloques
# #if ANDROID) entra estimado y cuenta como no cubierto.
param([switch]$Detalle)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$bench = $PSScriptRoot
$results = Join-Path $bench 'TestResults'
if (Test-Path $results) { Remove-Item $results -Recurse -Force }

# Hay otros agentes compilando en el mismo PC: sin nodos reutilizables ni compilador compartido.
dotnet build $bench -m:1 -nodeReuse:false -p:UseSharedCompilation=false -v:q -nologo | Out-Host
if ($LASTEXITCODE) { exit $LASTEXITCODE }

$watch = [Diagnostics.Stopwatch]::StartNew()
dotnet test $bench --no-build -s (Join-Path $bench 'coverlet.runsettings') --collect:"XPlat Code Coverage" --results-directory $results -nologo | Out-Host
$code = $LASTEXITCODE
$watch.Stop()
"Tiempo del banco de pruebas (dotnet test --no-build): {0:N1} s" -f $watch.Elapsed.TotalSeconds

$xml = (Get-ChildItem $results -Recurse -Filter coverage.cobertura.xml | Select-Object -First 1).FullName
$report = [xml](Get-Content $xml)
"Cobertura de lo instrumentado: {0} de {1} lineas = {2:N1} %" -f $report.coverage.'lines-covered', $report.coverage.'lines-valid', ([double]$report.coverage.'line-rate' * 100)

$pyArgs = @('--app', $repo, '--report', $xml, '--defines', '')
if ($Detalle) { $pyArgs += '--detalle' }
python (Join-Path $repo '..\Shared\cobertura-app.py') @pyArgs
exit $code
