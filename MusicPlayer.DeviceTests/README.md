# MusicPlayer.DeviceTests: el banco del dispositivo

Segundo banco de Music Player (constitución General §8.6): lo que solo se ejecuta en Android
(`Platforms\Android`) probado en un dispositivo de verdad. Es una app de pruebas aparte,
`com.socratic.musicplayer.devicetests`, con el código de la app enlazado (no copiado) y xUnit dentro
de la app con el runner de **DeviceRunners** (MIT). La cobertura la mide **coverlet.console** (MIT,
herramienta local del repo, `dotnet-tools.json`). Nada de esto se distribuye con la app.

## Qué prueba

| Clase | Qué comprueba |
|---|---|
| `MediaStoreTests` | `AndroidMediaStore` contra el índice de medios real: las columnas de la biblioteca inventada, las carátulas del disco, y que borrar y cambiar etiquetas piden confirmación al sistema (se cancela: no se cambia ni se borra nada). |
| `MediaFilesTests` | `AndroidMediaFiles`: raíces de almacenamiento, escanear, etiquetas y carátula del propio MP3, abrir el audio, imágenes de carpeta, y `IOException` con lo que no existe. |
| `MusicServiceTests` | `MusicService` conectado como Android Auto (`MediaBrowserCompat`): árbol, reproducir desde el coche, estado, metadatos y notificación en primer plano, pausa/salto/siguiente/anterior, aleatorio/repetir/favorito, foco de audio, teclas de medios y búsqueda, quién puede navegar, y parar y cerrar el servicio. |
| `PlatformTests` | `MainActivity` (barras del sistema, resultados de otras peticiones), `MediaAccessService` y `ToastService`. |

Solo se usan canciones de la **biblioteca inventada** (`Mobile/GooglePlayConsole/MusicPlayer/biblioteca-demo/generar.py`,
General 1.6) en `/sdcard/Music/Demo`, con el volumen de la música a cero mientras suena: el
dispositivo puede tener música personal, que no se toca.

## Cómo se lanza

```powershell
# Solo las pruebas
pwsh MusicPlayer.DeviceTests/ejecutar-en-dispositivo.ps1 -Serial R8YL11Y2GHB -NoPackage   # tras dotnet build
# Pruebas y cobertura de toda la app con los dos bancos (script común Mobile/Shared/cobertura-app.py)
pwsh MusicPlayer.DeviceTests/cobertura-dispositivo.ps1 -Serial R8YL11Y2GHB [-Detalle]
```

`ejecutar-en-dispositivo.ps1` copia la biblioteca inventada si falta (y `cover.jpg`, la carátula de
uno de sus MP3), instala el APK con los permisos concedidos, lo abre, espera a `resultados/fin.txt`,
trae los resultados (`TestResults/`) y **desinstala** la app de pruebas. Necesita el dispositivo
desbloqueado.

Cómo sale la cobertura: `cobertura-dispositivo.ps1` compila, coverlet instrumenta el ensamblado de
`obj\...\android-arm64` y lanza el script anterior, que empaqueta sin recompilar. En Android no llega
`ProcessExit`, así que `CoverageResultChannel` lee al acabar los contadores del rastreador que
coverlet inyecta y los guarda con su formato; el script los deja donde coverlet los espera y coverlet
escribe el informe cobertura, que se junta con el del banco común (`--defines ANDROID`).
