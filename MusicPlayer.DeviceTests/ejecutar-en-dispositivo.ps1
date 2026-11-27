# Empaqueta, instala y pasa el banco del dispositivo (lo llama cobertura-dispositivo.ps1 como
# «target» de coverlet.console, con el ensamblado ya instrumentado). Se puede lanzar solo para pasar
# las pruebas sin cobertura.
#
#   pwsh MusicPlayer.DeviceTests/ejecutar-en-dispositivo.ps1 -Serial R8YL11Y2GHB [-Results <carpeta>]
#
# 1. Copia la biblioteca inventada (biblioteca-demo/generar.py) a /sdcard/Music/Demo si no esta, y
#    una imagen inventada (cover.jpg, la caratula de uno de sus MP3) para las caratulas de carpeta.
# 2. Empaqueta el APK sin recompilar (para no pisar el ensamblado instrumentado), lo instala con los
#    permisos concedidos (-g) y lo abre: el runner pasa las pruebas solo y cierra la app.
# 3. Espera a resultados/fin.txt, trae resultados.txt, fin.txt y los aciertos de coverlet (que deja
#    donde coverlet.console los espera), quita cover.jpg de la galeria y desinstala la app de pruebas.
#    La biblioteca inventada se queda en /sdcard/Music/Demo para la siguiente vez.
param(
    [Parameter(Mandatory)] [string]$Serial,
    [string]$Results = (Join-Path $PSScriptRoot 'TestResults'),
    [int]$TimeoutMinutes = 15,
    [switch]$NoPackage
)

$ErrorActionPreference = 'Stop'
$adb = Join-Path ($env:ANDROID_HOME ?? 'D:\dev\android-sdk') 'platform-tools\adb.exe'
$package = 'com.socratic.musicplayer.devicetests'
$project = Join-Path $PSScriptRoot 'MusicPlayer.DeviceTests.csproj'
$demoHost = 'D:\dev\tmp\musicplayer-demo'
$demoDevice = '/sdcard/Music/Demo'
New-Item -ItemType Directory -Force $Results | Out-Null

function Invoke-Adb { & $adb -s $Serial @args }

# Si la pantalla esta bloqueada (PIN) no se puede seguir: el runner necesita la actividad delante.
if ((Invoke-Adb shell dumpsys window) -match 'isKeyguardShowing=true') {
    throw "El dispositivo $Serial esta bloqueado: hay que desbloquearlo a mano."
}

# --- 1. Biblioteca inventada
if (-not (Test-Path (Join-Path $demoHost '*.mp3'))) {
    python (Join-Path $PSScriptRoot '..\..\GooglePlayConsole\MusicPlayer\biblioteca-demo\generar.py') $demoHost
}
$cover = Join-Path $demoHost 'cover.jpg'
if (-not (Test-Path $cover)) {
    $mp3 = (Get-ChildItem $demoHost -Filter *.mp3 | Select-Object -First 1).FullName
    $py = "import sys; sys.path.insert(0, r'D:\dev\pytools\mp3gen'); from mutagen.id3 import ID3; " +
          "open(sys.argv[2], 'wb').write(ID3(sys.argv[1]).getall('APIC')[0].data)"
    python -c $py $mp3 $cover
}
$onDevice = @(Invoke-Adb shell "ls $demoDevice 2>/dev/null")
$wanted = @(Get-ChildItem $demoHost -File | Where-Object { $_.Extension -in '.mp3', '.jpg' })
if ($onDevice.Count -lt $wanted.Count) {
    Invoke-Adb shell mkdir -p $demoDevice | Out-Null
    foreach ($f in $wanted) { Invoke-Adb push $f.FullName "$demoDevice/$($f.Name)" | Out-Null }
}

# --- 2. Paquete e instalacion
if (-not $NoPackage) {
    # Sin compilar: el ensamblado ya esta (instrumentado, si se viene de coverlet) en obj y bin.
    dotnet build $project -t:SignAndroidPackage --no-restore -m:1 -nodeReuse:false -p:UseSharedCompilation=false -v:q -nologo | Out-Host
    if ($LASTEXITCODE) { throw 'No se ha podido empaquetar el APK de pruebas.' }
}
$apk = Get-ChildItem (Join-Path $PSScriptRoot 'bin\Debug') -Recurse -Filter "$package-Signed.apk" | Select-Object -First 1
Invoke-Adb uninstall $package 2>$null | Out-Null
Invoke-Adb install -r -g $apk.FullName | Out-Host
if ($LASTEXITCODE) { throw "No se ha podido instalar $($apk.FullName)." }

Invoke-Adb logcat -c
$watch = [Diagnostics.Stopwatch]::StartNew()
Invoke-Adb shell monkey -p $package -c android.intent.category.LAUNCHER 1 | Out-Null

# --- 3. Resultados
$remote = 'files/resultados'
$done = $false
while ($watch.Elapsed.TotalMinutes -lt $TimeoutMinutes) {
    Start-Sleep -Seconds 5
    $fin = Invoke-Adb shell "run-as $package cat $remote/fin.txt 2>/dev/null"
    if ($fin) { $done = $true; break }
}
$watch.Stop()
Invoke-Adb logcat -d | Set-Content (Join-Path $Results 'logcat.txt')
if (-not $done) { throw "El banco no ha terminado en $TimeoutMinutes minutos (logcat en $Results)." }

foreach ($name in 'fin.txt', 'resultados.txt', 'hits-path.txt') {
    Invoke-Adb shell "run-as $package cat $remote/$name 2>/dev/null" | Set-Content (Join-Path $Results $name)
}

$hitsPath = (Get-Content (Join-Path $Results 'hits-path.txt') -Raw -ErrorAction SilentlyContinue)?.Trim()
if ($hitsPath) {
    # Binario: por exec-out para que no lo toque la consola.
    $psi = [Diagnostics.ProcessStartInfo]::new($adb, "-s $Serial exec-out run-as $package cat $remote/hits.bin")
    $psi.RedirectStandardOutput = $true
    $psi.UseShellExecute = $false
    $p = [Diagnostics.Process]::Start($psi)
    $buffer = [IO.MemoryStream]::new()
    $p.StandardOutput.BaseStream.CopyTo($buffer)
    $p.WaitForExit()
    [IO.File]::WriteAllBytes($hitsPath, $buffer.ToArray())
    "Aciertos de coverlet: {0:N0} bytes en {1}" -f $buffer.Length, $hitsPath
}

# La imagen de prueba sale de la galeria (el dispositivo es personal): fuera del indice y del disco.
Invoke-Adb shell "content delete --uri content://media/external/images/media --where `"_data LIKE '%/Music/Demo/cover.jpg'`"" | Out-Null
Invoke-Adb shell rm -f "$demoDevice/cover.jpg" | Out-Null
Invoke-Adb uninstall $package | Out-Null
"Tiempo del banco en el dispositivo: {0:N1} s" -f $watch.Elapsed.TotalSeconds
Get-Content (Join-Path $Results 'fin.txt')
if ((Get-Content (Join-Path $Results 'fin.txt') -TotalCount 1) -notmatch 'falladas=0 ') { exit 1 }
exit 0
