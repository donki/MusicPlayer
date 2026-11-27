# Music Player

Reproductor de música para Android hecho en .NET MAUI. Reproduce la música guardada en el
dispositivo, la agrupa por grupo o compositor, permite hacer listas de reproducción y funciona en
Android Auto.

Forma parte de las aplicaciones **sOCratic** y cumple la [constitución del repositorio](../../CONSTITUCION.md),
la [de móvil](../CONSTITUCION-MOBILE.md) y el submódulo de gobernanza `constitution/`.

---

## Dónde conseguirla

- **Google Play:** https://play.google.com/store/apps/details?id=com.socratic.musicplayer
- **Releases de GitHub** (APK / EXE / MSIX de cada versión): https://github.com/donki/MusicPlayer/releases

## Qué hace

| Función | Detalle |
|---|---|
| **Reproducción** | Todos los formatos que soporta Android: MP3, AAC/M4A, FLAC, OGG Vorbis, Opus, WAV, MIDI, AMR y audio en MKV. |
| **Controles** | Anterior, reproducir/pausa y siguiente, con barra de progreso arrastrable y tiempo reproducido / duración. |
| **Biblioteca** | Escanea el índice de medios del sistema y agrupa las canciones por grupo (o por compositor, opcional). |
| **Fotos de grupo** | Busca la foto y una reseña del grupo en internet. **Desactivado por defecto** (ver *Privacidad*). |
| **Listas** | Crear, renombrar y borrar listas; desde una canción se puede marcar en varias listas a la vez. |
| **Borrar canciones** | Elimina el fichero del dispositivo con la confirmación del sistema. |
| **Android Auto** | La biblioteca completa —grupos, listas y todas las canciones— navegable en el coche, con los controles del volante y por voz. |
| **Idiomas** | Español e inglés, cambiables en caliente. |
| **Temas** | Claro y oscuro, siguiendo al sistema. |

## Arquitectura

```
MusicPlayer/
├── Models/          Song, ArtistGroup, Playlist, RepeatMode y los modelos de fila
├── Services/        Contratos e implementaciones independientes de plataforma: biblioteca,
│                    motor de reproducción (PlaybackEngine), puente con la interfaz
│                    (PlaybackService), letras, mantenimiento, imágenes del coche (CarArt)
├── Helpers/         Utilidades puras (formato de tiempo, menú de canción, acceso al contenedor)
├── Pages/           Interfaces XAML con code-behind delgado
├── Controls/        MiniPlayerView, la barra de reproducción compartida
├── Resources/       Iconos SVG, estilos, splash e icono de aplicación
└── Platforms/Android/
    ├── MusicService.cs          MediaPlayer, foco de audio, sesión, notificación y MediaBrowserService (Android Auto)
    ├── AndroidMediaStore.cs     Cursor del MediaStore, carátulas, escritura y borrado (IMediaStore)
    ├── AndroidMediaFiles.cs     Volúmenes, indexador, etiquetas e imágenes de cada fichero (IMediaFiles)
    ├── MediaAccessService.cs    Permiso de lectura de audio
    └── Resources/xml/automotive_app_desc.xml
```

**Una sola reproducción.** El coche, la notificación, los botones del volante y la interfaz de la
aplicación mandan sobre la misma `MediaSessionCompat`. No hay dos reproductores que puedan
discrepar sobre qué está sonando.

## Privacidad

- La música y las listas **no salen del dispositivo**. Las listas se guardan en `playlists.json`,
  dentro del almacenamiento privado de la aplicación.
- No hay cuentas, ni anuncios, ni analítica.
- La búsqueda de fotos y reseñas de grupos está **apagada por defecto**. Al activarla en
  *Configuración*, lo único que sale del dispositivo es **el nombre del grupo**, que se consulta en
  MusicBrainz (para identificarlo) y en Wikidata/Wikipedia (para la foto y el texto). Ni títulos de
  canción, ni nombres de fichero, ni identificadores.
- La única otra salida de red es la comprobación de versión al arrancar (constitución 15).

## Permisos

| Permiso | Para qué |
|---|---|
| `READ_MEDIA_AUDIO` | Leer los archivos de audio del dispositivo. Es la función principal. |
| `READ_EXTERNAL_STORAGE` (`maxSdkVersion=32`) | Lo mismo en Android 12 y anteriores, donde el permiso acotado no existe. |
| `WRITE_EXTERNAL_STORAGE` (`maxSdkVersion=28`) | Borrar canciones en Android 9 y anteriores. Desde Android 10 lo gestiona MediaStore sin permiso. |
| `FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_MEDIA_PLAYBACK` | Seguir sonando con la pantalla apagada y en el coche. |
| `POST_NOTIFICATIONS` | La notificación con los controles de reproducción. |
| `WAKE_LOCK` | Mantener la CPU despierta mientras suena la música. |
| `INTERNET`, `ACCESS_NETWORK_STATE` | Comprobación de versión y, si el usuario la activa, la búsqueda de fotos de grupo. |

## Compilar

```powershell
# APK de depuración
dotnet build MusicPlayer.csproj -c Debug -f net10.0-android36.0

# AAB de release firmado (la contraseña se pasa por CLI, nunca va en el repositorio)
dotnet publish MusicPlayer.csproj -c Release -f net10.0-android36.0 `
  -p:AndroidPackageFormat=aab `
  -p:AndroidSigningStorePass=<pass> -p:AndroidSigningKeyPass=<pass>
```

## Probar

```powershell
# Genera pistas sintéticas con etiquetas ID3 (nunca música real, constitución A.8.2)
..\..\testing\MusicPlayer\make_test_audio.ps1

# Instala y lanza en MuMu Player
.\install_mumu.ps1 -BuildFirst -Launch -PushTestAudio
```

### Pruebas automatizadas

**421 + 21 pruebas** (xUnit), todas pasan, en dos bancos · sobre toda la app **95,0 %** (5 248 de
5 523 líneas ejecutables de C#, medida común de `Mobile/Shared/cobertura-app.py` juntando los dos
bancos) · medido el 2026-11-27. Mínimo de la constitución: 90 %.

- `MusicPlayer.Tests` (`net10.0`, sin dispositivo): 421 pruebas, **98,8 %** de lo que compila (4 575
  de 4 632 líneas), ~25 s (las búsquedas en línea respetan el límite de una petición por segundo de
  MusicBrainz y las páginas van una detrás de otra).
- `MusicPlayer.DeviceTests` (`net10.0-android36.0`, en un dispositivo): 21 pruebas de lo que solo
  existe en Android —índice de medios, ficheros, `MusicService` conectado como Android Auto con su
  sesión y su notificación, la actividad— con la biblioteca inventada de la ficha; ~25 s en la tablet
  de pruebas más el empaquetado. Runner DeviceRunners (MIT) y coverlet.console (MIT). Ver
  [`MusicPlayer.DeviceTests/README.md`](MusicPlayer.DeviceTests/README.md).

```powershell
dotnet test MusicPlayer.Tests
# con cobertura: compila, pasa el banco y da las dos cifras (-Detalle: fichero a fichero)
pwsh MusicPlayer.Tests/cobertura.ps1 -Detalle
# los dos bancos y la cobertura de toda la app (dispositivo desbloqueado por adb)
pwsh MusicPlayer.DeviceTests/cobertura-dispositivo.ps1 -Serial <serie adb> -Detalle
```

El banco compila todo lo que no es de Android, XAML incluido: las pruebas crean las páginas de
verdad (sin plataforma debajo, con un Dispatcher síncrono) y pulsan sus botones, contestan sus
diálogos y comprueban lo que pintan. Lo de Android entra por puertos que en el banco son dobles:
`IMediaStore` (índice de medios), `IMediaFiles` (volúmenes, indexador, etiquetas e imágenes de cada
fichero) e `IPlayerBackend` (MediaPlayer, foco de audio, primer plano y sesión).

Se prueban el motor de reproducción (`PlaybackEngine`: qué hace cada orden de la app, del coche, del
volante o de la notificación sobre el reproductor, el foco de audio —llamadas, avisos del
navegador—, los botones propios del coche y el error que ve Android Auto sin permiso o sin música),
la cola (orden, aleatorio, siguiente/anterior con cada repetición), la biblioteca sobre el índice
(limpieza de cada fila, carátulas, etiquetas corregidas, borrado), los tres trabajos de
mantenimiento, las imágenes que se le dan al coche, la agrupación por grupo o compositor, la
búsqueda (buscador y voz), las listas y favoritas, las letras (LRC, ID3v2 USLT/SYLT, FLAC), las
carátulas propias, los ajustes, los idiomas, las búsquedas en línea (MusicBrainz, iTunes, Deezer,
Wikidata, Wikipedia) contra un servidor de mentira (ninguna prueba sale a la red), el árbol de
Android Auto, la comprobación de versión y todas las páginas (Biblioteca, Grupo, Lista, Selector de
listas, Reproduciendo, Ficha y Edición de canción, Configuración, Acerca de, menú lateral,
selección múltiple y minirreproductor).

### Probar Android Auto

Android Auto no funciona en MuMu. Para validarlo hace falta un dispositivo real con la aplicación
*Android Auto* instalada y su **Desktop Head Unit** (DHU), o un coche compatible:

1. Activar las opciones de desarrollador de Android Auto y marcar *Unknown sources*.
2. `adb forward tcp:5277 tcp:5277` y arrancar el DHU.
3. Music Player debe aparecer en la lista de aplicaciones de medios con tres carpetas: **Grupos**,
   **Listas** y **Canciones**.

## Limitaciones conocidas

- Las listas de Android Auto se acotan a 500 elementos por nodo: el coche no pagina y una lista
  enorme se corta sola.
- El identificador de medios usa `|` como separador; un grupo con `|` en el nombre se reproduce
  igual, pero la cola se arma con toda la biblioteca en vez de con la del grupo.
- `androidx.media` está marcada como obsoleta en favor de Media3. Se usa a propósito porque sigue
  siendo la interfaz que Android Auto exige; la migración a Media3 está anotada como mejora futura.

## Licencia

MIT. Ver [LICENSE](LICENSE) y [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
