# Cobertura de toda la app con los dos bancos (General 8.6): el de net10.0 (MusicPlayer.Tests) y el
# del dispositivo (este), juntados por el script comun Mobile/Shared/cobertura-app.py.
#
#   pwsh MusicPlayer.DeviceTests/cobertura-dispositivo.ps1 -Serial R8YL11Y2GHB [-Detalle] [-SinBancoComun]
#
# El del dispositivo: se compila el APK de pruebas, coverlet.console (MIT, herramienta local del
# repo) instrumenta su ensamblado en obj (donde lo recoge el empaquetado de Android) y lanza
# ejecutar-en-dispositivo.ps1, que empaqueta sin recompilar, pasa el banco en el dispositivo y deja
# los aciertos donde coverlet los espera. coverlet escribe el informe cobertura y restaura el
# ensamblado sin instrumentar.
param(
    [Parameter(Mandatory)] [string]$Serial,
    [switch]$Detalle,
    [switch]$SinBancoComun
)

$ErrorActionPreference = 'Stop'
$bench = $PSScriptRoot
$repo = Split-Path $bench
$results = Join-Path $bench 'TestResults'
if (Test-Path $results) { Remove-Item $results -Recurse -Force }
New-Item -ItemType Directory -Force $results | Out-Null

dotnet build (Join-Path $bench 'MusicPlayer.DeviceTests.csproj') -m:1 -nodeReuse:false -p:UseSharedCompilation=false -v:q -nologo | Out-Host
if ($LASTEXITCODE) { exit $LASTEXITCODE }

$dll = Get-ChildItem (Join-Path $bench 'obj\Debug') -Recurse -Filter 'MusicPlayer.DeviceTests.dll' |
    Where-Object { $_.Directory.Name -eq 'android-arm64' } | Select-Object -First 1
$report = Join-Path $results 'coverage.android.cobertura.xml'
$runner = Join-Path $bench 'ejecutar-en-dispositivo.ps1'

Push-Location $repo
try {
    dotnet tool restore | Out-Null
    dotnet coverlet $dll.FullName --include-test-assembly --include '[MusicPlayer.DeviceTests]*' `
        --exclude-by-file '**/MusicPlayer.DeviceTests/**/*.cs' --exclude-by-file '**/Mobile/Shared/*.cs' `
        --exclude-by-attribute GeneratedCodeAttribute --exclude-by-attribute CompilerGeneratedAttribute `
        --target pwsh --targetargs "-NoProfile -File `"$runner`" -Serial $Serial -Results `"$results`"" `
        --format cobertura --output $report | Out-Host
    $code = $LASTEXITCODE
} finally { Pop-Location }

$reports = @('--report', $report, '--defines', 'ANDROID')
if (-not $SinBancoComun) {
    # El banco comun con su propio script; su informe se junta con el del dispositivo.
    pwsh -NoProfile -File (Join-Path $repo 'MusicPlayer.Tests\cobertura.ps1') | Out-Host
    $common = Get-ChildItem (Join-Path $repo 'MusicPlayer.Tests\TestResults') -Recurse -Filter coverage.cobertura.xml | Select-Object -First 1
    $reports = @('--report', $common.FullName, '--defines', '') + $reports
}

$pyArgs = @('--app', $repo) + $reports
if ($Detalle) { $pyArgs += '--detalle' }
python (Join-Path $repo '..\Shared\cobertura-app.py') @pyArgs
exit $code
