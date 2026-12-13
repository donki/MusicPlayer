# Changelog — Music Player

Todas las versiones siguen el esquema de fecha `AAAA.MM.DD.N` (constitución 11).

## 2026.12.13.0 (2026121300)

### Cambiado
- **Código DEX reducido con R8** (aviso de Google Play del 2026-12-10: más de 10 MB de DEX sin
  optimizar, plazo 15-2-2027): `AndroidLinkTool=r8` en Release y reglas propias en
  `Platforms/Android/proguard.cfg`. El DEX pasa de 15,4 MB a 8,48 MB. Probada en un móvil real
  con Android 16 (biblioteca, permiso, reproducir, sesión multimedia en segundo plano, pausa por tecla, Reproduciendo, Configuración, releer etiquetas y carátulas, giro): sin cierres.
- El paquete lleva también 32 bits (`armeabi-v7a`), para los móviles con Android de 32 bits.

## 2026.12.06.1

- **Arreglado: la app podía quedarse colgada («no responde») al abrir la biblioteca o al cambiar de
  canción.** Play registró dos ANR en producción con la 2026.11.03.0 («Input dispatching timed
  out», en un Android 12): el hilo principal esperaba al proveedor de medios abriendo una carátula.
  Saber si un álbum tiene carátula se preguntaba al pintar cada fila, en el hilo de la interfaz, y
  en algunos móviles el sistema tarda segundos porque extrae la imagen del fichero; y el servicio
  de reproducción volvía a cargar la carátula en cada cambio de estado (cada play, pausa o
  notificación). Ahora las carátulas de la biblioteca se comprueban en segundo plano al explorar y
  las pantallas se repintan al saberlas (aviso `AlbumArtChanged`); el servicio carga la de la
  canción una sola vez y fuera del hilo principal, y vuelve a publicar los metadatos y la
  notificación al tenerla. Pruebas del banco adaptadas (comprobación en segundo plano y tope).
- **Arreglado: la letra puesta con la app abierta.** Si se ponía un `.lrc` al lado de una canción
  con la app abierta, la ficha seguía diciendo «sin letra» hasta reiniciarla, porque la letra se
  guardaba por canción la primera vez. Ahora se guarda también la fecha del `.lrc` (o que no había)
  y, al abrir la ficha, si el `.lrc` ha aparecido, cambiado o desaparecido, se vuelve a leer.
  Prueba nueva en el banco (422 pruebas).
- **Cobertura: la lógica de Android sale a código común con pruebas** (constitución General §8.6).
  Lo que decide qué hacer con cada orden de reproducción (cola, foco de audio, botones del coche,
  error sin permiso o sin música en Android Auto) pasa de `MusicService` a `PlaybackEngine`; lo que
  se hace con cada fila del índice de medios, a `MusicLibraryService` común sobre el puerto
  `IMediaStore`; el mantenimiento y las letras, a código común sobre `IMediaFiles`; las imágenes del
  coche, a `CarArt`; el puente con la interfaz (`PlaybackService`), también. En Android queda solo lo
  que habla con el sistema y se comporta igual. Las páginas se compilan en el banco y se prueban de
  verdad. Banco: de 218 a 421 pruebas; cobertura de toda la app (solo código ejecutable, medida común)
  del 35,1 % (1 880 de 5 358 líneas) al **82,8 %** (4 575 de 5 525). Script `MusicPlayer.Tests/cobertura.ps1`.
- **Segundo banco de pruebas, en el dispositivo** (General §8.6): `MusicPlayer.DeviceTests`, una app
  de pruebas aparte (`net10.0-android36.0`, runner DeviceRunners, MIT) con el código de Android
  enlazado: el índice de medios y los ficheros con la biblioteca inventada de la ficha, `MusicService`
  conectado como Android Auto (`MediaBrowserCompat`: árbol, reproducir, estado, metadatos,
  notificación, pausa, salto, aleatorio, repetir, favorito, foco de audio, teclas de medios, búsqueda,
  quién puede navegar, parar), la actividad y el permiso. Borrar y cambiar etiquetas se prueban
  cancelando la confirmación del sistema. Cobertura con coverlet.console (MIT) instrumentando el
  ensamblado del APK. 21 de 21 en la tablet de pruebas (Android 16) el 2026-11-27; cobertura de toda
  la app con los dos bancos: del 82,8 % al **95,0 %** (5 248 de 5 523 líneas ejecutables).
- **Arreglado: el servicio de reproducción, al destruirse, seguía escuchando los cambios de la
  biblioteca.** Solo dejaba de escuchar los de las listas; tras cerrarse, cada exploración seguía
  avisando al servicio muerto (y lo mantenía en memoria), y al volver a crearse había dos avisos por
  cambio. Lo encontró la prueba del motor que comprueba qué deja de escuchar al destruirse.
- **Arreglado: la letra de una canción cuyo fichero ya no se puede abrir.** Si el sistema contestaba
  con un error de Java que no era de permisos (el fichero ya no está), se escapaba de la lectura de la letra en
  vez de quedarse en «sin letra». Ahora los errores de Java del dispositivo llegan como errores de
  lectura y la ficha enseña «sin letra».

## 2026.11.03.0

- **Las carátulas ya no se quedan en blanco.** Con canciones recién añadidas, en la lista de canciones
  casi todas salían sin carátula y aparecía solo una más cada vez que se desplazaba la lista; la
  canción que sonaba la tenía en el minirreproductor pero no en su fila. Todas las canciones de un
  disco compartían la misma imagen, y cuando una empezaba a cargarla se cancelaba la carga de las
  demás. Ahora cada fila carga la suya. Además, al volver a recorrer la biblioteca se vuelve a mirar
  qué discos tienen carátula, por si alguno la ha ganado.
- **Móviles con Android de 32 bits.** El paquete solo llevaba arm64 y x64, y en esos móviles Play
  decía «tu dispositivo no es compatible con esta versión». Ahora lleva también armeabi-v7a.

*English:* album art no longer stays blank for newly added songs (rows of the same album shared one
image and cancelled each other's loading), and 32-bit Android phones can install the app again.

## 2026.10.02.0

- **Sustituye a la 2026.09.30.0**, que no llegó a publicarse en Play (había cambios en revisión).
- **Cobertura: la lógica sale del servicio de Android** (constitución General §8.6, mínimo 90 % de
  toda la app). El árbol de Android Auto (raíz, grupos, listas, canciones, qué cola suena al elegir
  una canción y quién puede navegar) pasa a `BrowseTree`, y la cola de reproducción (orden,
  aleatorio, repetición, siguiente y anterior) a `PlaybackQueue`; la comprobación de versión
  también se prueba. Se comportan igual. Banco: 218 pruebas; cobertura de toda la app del 34 % al
  37 % (con el método nuevo, que cuenta las líneas ejecutables de verdad; con el anterior salía un
  25 %).
- `appcast.json` anunciaba la 2026.08.27.0: ya anuncia esta versión.

*English:* the Android Auto browse tree and the playback queue move out of the Android service into
tested classes (same behaviour). 218 tests; whole-app coverage 34 % → 37 %.

## 2026.09.30.0

- **Un grupo ya no sale dos veces por una mayúscula.** «Queen» y «queen» formaban dos tarjetas, pero
  al abrir cualquiera de las dos se abría siempre la misma y las canciones de la otra no se podían
  alcanzar (tampoco desde el coche). Ahora es un solo grupo, con el nombre escrito como lo escriben
  más canciones.
- **Una red lenta ya no corta la búsqueda de fotos y fichas.** Cuando una consulta a MusicBrainz o
  Wikipedia agotaba su plazo, el error se tomaba por una cancelación y se escapaba: se paraba la
  descarga de fotos de la biblioteca y el botón de actualizar la ficha del grupo fallaba. Ahora se
  trata como «sin respuesta» y se sigue.
- **Pruebas automatizadas** (`MusicPlayer.Tests`, 181 pruebas). La cola, la agrupación y la
  búsqueda salen del código de Android a `QueueOrder` y `LibraryRules` para poder probarlas; se
  comportan igual.

*English:* a band no longer shows up twice because of a capital letter (the second card could not
be opened); a slow network no longer stops the artist photo and bio lookups. Automated tests added.

## 2026.09.28.0

- **Un error inesperado ya no cierra la aplicación** (constitución General §6.12): se apunta con su
  traza en `crash.log`, sale un aviso en tu idioma y la aplicación sigue abierta.
- **El botón de atrás del móvil, como se espera** (Mobile §7): en Android 16 cerraba la aplicación
  desde cualquier pantalla (el «atrás predictivo»). Ahora primero cierra el menú lateral o el diálogo abierto, sale del
  modo selección o vacía el buscador; desde un grupo o una lista vuelve a la biblioteca, y desde
  Reproduciendo, Configuración o Acerca de, también. En la biblioteca la aplicación se oculta sin
  cerrarse y **la música sigue sonando**.

*English:* an unexpected error no longer closes the app (it is logged and you get a notice in your
language). The back button now closes the side menu, an open dialog, selection mode or search first, goes back to
the library from any other screen, and on the library hides the app while the music keeps playing.

## 2026.09.14.1

- **Android Auto: el coche dice por qué no hay música.** Google rechazó la 202608283 («unable to
  load content on the Android Auto environment»): el revisor conecta el coche sin haber abierto
  nunca la aplicación en el móvil, el permiso de audio no está concedido y el coche veía cuatro
  carpetas vacías. Ahora, sin permiso, el coche enseña *Abre Music Player en el móvil y permite el
  acceso a tu música* (con la acción de resolución que abre la aplicación en el móvil); con permiso
  pero sin ficheros, una única entrada que explica que hay que copiar audio al móvil. En cuanto el
  móvil concede el permiso o explora, el árbol del coche se rehace solo (comprobado en el Desktop
  Head Unit).

## 2026.09.11.1

- **Favoritas**: corazón en *Reproduciendo* y opción en el menú de cualquier canción. Las
  favoritas son una lista más —siempre existe, va la primera y no se renombra ni se borra—, así que
  se reproduce y se navega como cualquier otra, en el móvil, en la tablet y en Android Auto, donde
  además está en la raíz y tiene su propio botón (corazón lleno o vacío según la canción).
- **Android Auto: los botones de aleatorio y repetir dicen cómo están.** El coche tiñe todos los
  iconos de blanco (comprobado en el Desktop Head Unit), así que el color no sirve: el icono de
  «activado» lleva el glifo recortado sobre un disco lleno. Orden de los botones, en el coche y en
  *Reproduciendo*: favorita, aleatorio, repetir.
- **Android Auto: sin más triángulos de aviso.** Una lista, un grupo o una canción sin imagen
  salía con el triángulo de «no se pudo cargar». Ahora una lista enseña la carátula de su primera
  canción, un grupo la de la suya, y cuando no hay ninguna, un icono neutro (lista, persona, nota).
- **Corregido: las carátulas no salían en el coche.** Dos causas. Desde Android 13 el proveedor de
  medios no deja que Android Auto lea las carátulas del sistema, así que ahora se copian reducidas a
  la caché y se sirven por el proveedor de la aplicación, como ya se hacía con las fotos de grupo.
  Y el permiso de lectura sobre esas copias se daba solo al último que había abierto la biblioteca
  —normalmente el Bluetooth o la interfaz del sistema, que se conectan después que Auto—; ahora se
  da a todos. La pantalla de reproducción recibe además la carátula como imagen, sin depender de
  direcciones.
- **Configuración › Biblioteca, tres trabajos nuevos**: *Buscar en todo el móvil* (pide al
  sistema que reindexe la memoria interna y las tarjetas y añade lo que aparezca), *Buscar
  carátulas* (saca la imagen que lleva dentro cada fichero sin carátula, o el cover.jpg de su
  carpeta) y *Releer etiquetas* (rellena título, grupo, álbum, compositor, año y pista desde el
  fichero cuando el índice los dejó vacíos; lo corregido a mano se respeta). Y un interruptor
  **Incluir todo el audio** para ver también grabaciones, podcasts y audiolibros.
- Los iconos de aleatorio y repetir del coche llevan ahora trazos redondeados, como los de la
  aplicación.
- La imagen puesta a mano a una canción sale también en la notificación y en el coche, y sin
  carátula ni imagen propia el coche enseña la foto del grupo, como el móvil.
- La lista de Android Auto se construye fuera del hilo principal: preparar 500 carátulas la primera
  vez ya no congela la aplicación.

## 2026.08.29.1

- **Ficha de la canción con letra**: nueva pantalla con los datos de la pista, la reseña del grupo y
  la **letra, que va marcando la línea que suena** cuando el fichero trae la letra sincronizada. Se
  llega desde el botón de información de *Reproduciendo* y desde el menú de la canción.
- La letra sale de los ficheros del propio usuario: etiqueta USLT/SYLT del MP3, comentarios Vorbis
  del FLAC o un `.lrc` con el mismo nombre. No se descarga ni se genera nada.
- **Buscar información** al editar una canción: rellena título, grupo, álbum, año y pista con lo
  que devuelve MusicBrainz. Respeta el interruptor de búsqueda en línea, que sigue apagado por
  defecto.
- **Al abrir la aplicación se recupera la última canción escuchada**, cargada y en pausa. Antes se
  guardaba en los ajustes y no la leía nadie.
- **Corregido**: al pasar a una canción sin carátula se quedaba viéndose la portada de la anterior,
  tanto en *Reproduciendo* como en el mini reproductor.

---

## 2026.08.28.1 — 2026-08-28

### Anadido
- **Seleccion multiple** en las tres listas de canciones (biblioteca, grupo y lista de
  reproduccion): se entra manteniendo pulsada una cancion y desde la barra contextual se puede
  reproducir la seleccion, anadirla a listas, quitarla de la lista que se esta viendo o borrarla
  del dispositivo con una sola confirmacion del sistema.
- **Edicion de la informacion de una cancion** (titulo, artista, artista del album, album,
  compositor, pista y ano) desde su menu, para que la busqueda y la agrupacion acierten. La
  correccion la guarda la aplicacion y, si el sistema lo permite, se escribe tambien en el indice
  de medios; el archivo de audio no se reescribe.

### Cambiado
- La imagen de un grupo o compositor sin foto descargada usa ahora la **caratula de su primera
  cancion** que tenga una, en vez del marcador generico.

## 2026.08.27.0 — Primera versión

Versión inicial de la aplicación.

### Reproducción
- Reproductor sobre `android.media.MediaPlayer`: MP3, AAC/M4A, FLAC, OGG Vorbis, Opus, WAV, MIDI,
  AMR y audio en MKV, sin incorporar códecs de terceros.
- Controles de anterior, reproducir/pausa y siguiente. «Anterior» vuelve al principio de la canción
  si ya han pasado más de 3 segundos.
- Barra de progreso arrastrable con tiempo reproducido y duración.
- Modos aleatorio (barajado de Fisher-Yates) y de repetición (ninguna / todas / una).
- Foco de audio: la música se pausa ante otra aplicación y baja el volumen ante un aviso corto.
- Servicio en primer plano con notificación de medios, para que siga sonando con la pantalla
  apagada.

### Biblioteca
- Escaneo del índice de medios del sistema (`MediaStore`) con permiso acotado `READ_MEDIA_AUDIO`.
- Agrupación por grupo, con el artista del álbum por delante del de la pista para que un disco de
  varios intérpretes no se rompa en una entrada por canción.
- Opción **Agrupar por compositor** para bibliotecas de música clásica.
- Búsqueda por grupo, canción, álbum y compositor.
- Borrado de canciones del dispositivo, con la confirmación del sistema en Android 11+.

### Listas de reproducción
- Crear, renombrar y eliminar listas, guardadas en el almacenamiento privado de la aplicación.
- Selector de **varias listas a la vez** desde el menú de cualquier canción.
- Al borrar una canción del dispositivo se retira de todas las listas.

### Android Auto
- `MediaBrowserService` con el árbol **Grupos / Listas / Canciones**.
- Reproducción desde el coche, botones del volante y búsqueda por voz.
- La navegación de la biblioteca se limita a la propia aplicación y a los controladores de medios
  del sistema, que son los que tienen concedido `MEDIA_CONTENT_CONTROL`.

### Información de grupos
- Búsqueda opcional de foto y reseña en MusicBrainz + Wikidata + Wikipedia.
- **Desactivada por defecto**: sin activarla, nada sale del dispositivo. Al activarla, lo único que
  se envía es el nombre del grupo.
- Caché en disco, con caducidad de 30 días para los grupos sin resultado, y botón para borrarla.

### Interfaz
- Paleta índigo unificada de las aplicaciones sOCratic, con tema claro y oscuro.
- Menú hamburguesa con logo, nombre, iconos por opción y versión en el pie.
- Botones con iconos vectoriales de línea, sin emoji.
- Diálogos propios (`ModernDialog`), nunca los del sistema.
- Español e inglés, cambiables en caliente desde Configuración y desde Acerca de.
- Pantalla «Acerca de» con la estructura canónica: cabecera, contacto, idioma, privacidad, licencia
  y aviso legal.

### Notas técnicas
- `AndroidX.Core.Core.Ktx` fijado a la misma versión que `AndroidX.Core` para evitar el fallo de
  empaquetado por duplicado de `androidx.core.animation.AnimatorKt`.
- `androidx.media` se usa a pesar de estar marcada como obsoleta: es la interfaz que Android Auto
  sigue exigiendo. La migración a Media3 queda anotada como mejora futura.
