using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Media;
using Android.OS;
using Android.Support.V4.Media;
using Android.Support.V4.Media.Session;
using Android.Runtime;
using AndroidX.Core.Content;
using AndroidX.Media;
using AndroidX.Media.Session;
using Microsoft.Extensions.Logging;
using MusicPlayer.Helpers;
using MusicPlayer.Models;
using MusicPlayer.Services;
using AndroidUri = Android.Net.Uri;
using CoreNotification = AndroidX.Core.App.NotificationCompat;
using MediaNotification = AndroidX.Media.App.NotificationCompat;

// androidx.media (MediaSessionCompat, MediaBrowserServiceCompat, MediaStyle) esta marcada como
// obsoleta en favor de Media3. Se usa a proposito: es la interfaz que Android Auto sigue exigiendo
// para exponer una biblioteca navegable, y funciona desde API 21. La migracion a Media3 queda
// registrada como mejora futura (constitucion 21), no como deuda oculta.
#pragma warning disable CS0618 // Type or member is obsolete

namespace MusicPlayer.Platforms.Android;

/// <summary>
/// El <c>MediaBrowserService</c> que ve Android Auto y, dentro, el reproductor de Android.
/// </summary>
/// <remarks>
/// <para>Es deliberadamente una sola pieza. Android Auto, la notificacion, los botones del volante y
/// la interfaz de la aplicacion mandan sobre la MISMA sesion de medios, asi que hay un unico estado
/// de reproduccion: lo que se pausa en el coche queda pausado en el telefono, sin sincronizacion que
/// pueda desfasarse.</para>
///
/// <para>Que hacer con cada orden (la cola, el foco de audio, los botones del coche, el error sin
/// biblioteca) lo decide <see cref="PlaybackEngine"/>, que es codigo puro con sus pruebas. Aqui
/// solo queda lo que habla con Android: <c>MediaPlayer</c>, <c>AudioManager</c>, la sesion, la
/// notificacion y los elementos del arbol del coche.</para>
/// </remarks>
[Service(
    Exported = true,
    Enabled = true,
    ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
[IntentFilter(["android.media.browse.MediaBrowserService"])]
[IntentFilter([Intent.ActionMediaButton])]
public sealed class MusicService : MediaBrowserServiceCompat, AudioManager.IOnAudioFocusChangeListener, IPlayerBackend
{
    private const string ChannelId = "playback";
    private const int NotificationId = 1;

    /// <summary>
    /// Quienes han navegado la biblioteca (Android Auto, el Asistente, el Bluetooth del coche, la
    /// interfaz del sistema…). Se apuntan al abrirles la puerta en <see cref="OnGetRoot"/> porque
    /// hacen falta despues: las imagenes se sirven desde ficheros privados de la aplicacion y hay
    /// que darle permiso de lectura sobre cada una a <b>todos</b>. Antes se guardaba solo el
    /// ultimo, y como el Bluetooth y la interfaz del sistema se conectan despues que Auto, el
    /// permiso se le acababa dando a quien no lo necesitaba y al coche no le llegaba ninguno.
    /// </summary>
    private readonly HashSet<string> _navegantes = [];

    /// <summary>Copias de las imagenes que se le pueden enseñar a otra aplicacion.</summary>
    private const string AutoArtFolder = "auto-art";

    /// <summary>Lado maximo de la caratula que se copia para el coche. La pantalla no pide mas.</summary>
    private const int AutoArtSize = 512;

    private const string ErrorLabelExtra = "android.media.extras.ERROR_RESOLUTION_ACTION_LABEL";
    private const string ErrorIntentExtra = "android.media.extras.ERROR_RESOLUTION_ACTION_INTENT";
    private const string EmptyLibraryItemId = "empty-library";

    private MediaSessionCompat? _session;
    private MediaPlayer? _player;
    private AudioManager? _audioManager;
    private AudioFocusRequestClass? _focusRequest;
    private ILogger? _logger;
    private PlaybackEngine? _engine;
    private CarArt<AndroidUri>? _carArt;
    private bool _isForeground;

    /// <summary>Arranca el servicio en primer plano (lo pide el puente al mandar reproducir).</summary>
    public static void EnsureStarted()
    {
        var context = global::Android.App.Application.Context;
        var intent = new Intent(context, typeof(MusicService));
        ContextCompat.StartForegroundService(context, intent);
    }

    private Song? Current => _engine?.Current;

    bool IPlayerBackend.HasPlayer => _player is not null;

    public bool IsPlaying
    {
        get
        {
            try
            {
                return _player?.IsPlaying == true;
            }
            catch (Java.Lang.IllegalStateException)
            {
                return false;
            }
        }
    }

    public TimeSpan Position
    {
        get
        {
            try
            {
                return _player is null ? TimeSpan.Zero : TimeSpan.FromMilliseconds(_player.CurrentPosition);
            }
            catch (Java.Lang.IllegalStateException)
            {
                return TimeSpan.Zero;
            }
        }
    }

    // ==================================================================================
    //  Ciclo de vida del servicio
    // ==================================================================================

    public override void OnCreate()
    {
        base.OnCreate();

        _logger = ServiceHelper.GetService<ILoggerFactory>()?.CreateLogger(nameof(MusicService));
        _audioManager = (AudioManager?)GetSystemService(AudioService);
        _carArt = new CarArt<AndroidUri>(CarpetaParaElCoche, UriCompartida, GuardarCaratula, IconoDeRecurso, _logger);

        CreateNotificationChannel();

        _session = new MediaSessionCompat(this, nameof(MusicService));
        _session.SetCallback(new SessionCallback(this));
        _session.Active = true;
        SessionToken = _session.SessionToken;

        _engine = new PlaybackEngine(this, () => ServiceHelper.Services, _logger);
        PlaybackEngine.Instance = _engine;
        _engine.Initialize();

        // Los controladores conocidos que esten instalados reciben permiso sobre las imagenes
        // desde el principio, sin esperar a que naveguen la biblioteca: la interfaz del sistema
        // pinta la caratula de la notificacion leyendo la direccion de la sesion, y nunca llama
        // a OnGetRoot (se veia en el registro: "Permission Denial ... uid=1000").
        lock (_navegantes)
        {
            foreach (var paquete in BrowseTree.KnownCallers)
            {
                if (IsPackageInstalled(paquete))
                    _navegantes.Add(paquete);
            }
        }

        _engine.PublishState();
        _engine.RunPendingRequest();
    }

    /// <summary>El intent que abre la aplicacion en el movil, como accion de resolucion del error.</summary>
    private PendingIntent? OpenAppIntent()
    {
        var launch = PackageManager?.GetLaunchIntentForPackage(PackageName!);
        return launch is null ? null : PendingIntent.GetActivity(this, 1, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        // Los botones del volante y de los auriculares llegan como intents de boton de medios.
        if (_session is not null)
            MediaButtonReceiver.HandleIntent(_session, intent);

        // startForegroundService exige pasar a primer plano en 5 segundos, suene ya algo o no.
        EnterForeground();

        return StartCommandResult.Sticky;
    }

    public override void OnTaskRemoved(Intent? rootIntent)
    {
        // Cerrar la app desde recientes con la musica parada no debe dejar el servicio colgado.
        if (!IsPlaying)
            StopSelf();

        base.OnTaskRemoved(rootIntent);
    }

    public override void OnDestroy()
    {
        _engine?.Shutdown();

        _session?.SetCallback(null);
        _session?.Release();
        _session = null;

        if (ReferenceEquals(PlaybackEngine.Instance, _engine))
            PlaybackEngine.Instance = null;

        base.OnDestroy();
    }

    // ==================================================================================
    //  Arbol de navegacion de Android Auto
    // ==================================================================================

    public override BrowserRoot? OnGetRoot(string? clientPackageName, int clientUid, Bundle? rootHints)
    {
        if (clientPackageName is null || !IsCallerAllowed(clientPackageName))
        {
            _logger?.LogWarning("Browse request from {Package} was refused.", clientPackageName);
            return null;
        }

        lock (_navegantes)
            _navegantes.Add(clientPackageName);

        // Pistas de presentacion: los grupos se ven mejor como rejilla de fotos y las canciones
        // como lista. Android Auto las respeta; quien no las entienda las ignora sin romperse.
        var extras = new Bundle();
        extras.PutBoolean("android.media.browse.CONTENT_STYLE_SUPPORTED", true);
        extras.PutInt("android.media.browse.CONTENT_STYLE_BROWSABLE_HINT", 2);
        extras.PutInt("android.media.browse.CONTENT_STYLE_PLAYABLE_HINT", 1);

        return new BrowserRoot(BrowseTree.RootId, extras);
    }

    public override void OnLoadChildren(string? parentId, Result? result)
    {
        if (result is null)
            return;

        // Se contesta desde otro hilo: preparar las caratulas de una lista larga lleva su tiempo
        // (hay que copiarlas la primera vez) y Android llama a esto desde el hilo principal.
        result.Detach();

        Task.Run(() =>
        {
            var items = new List<MediaBrowserCompat.MediaItem>();

            try
            {
                if (_engine?.Browse(parentId) is { } browse)
                {
                    if (browse.EmptyNotice is { } notice)
                        items = [EmptyLibraryItem(notice.Title, notice.Subtitle)];
                    else if (browse.Library is { } library)
                        items = browse.Nodes.Select(node => ToMediaItem(node, library)).ToList();
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "The browse node {ParentId} could not be built.", parentId);
            }

            result.SendResult(new JavaList<MediaBrowserCompat.MediaItem>(items));
        });
    }

    /// <summary>Un unico elemento que explica que no hay musica, en vez de una pantalla vacia.</summary>
    private MediaBrowserCompat.MediaItem EmptyLibraryItem(string title, string subtitle)
    {
        var description = new MediaDescriptionCompat.Builder()
            .SetMediaId(EmptyLibraryItemId)!
            .SetTitle(title)!
            .SetSubtitle(subtitle)!
            .SetIconUri(IconoDeRecurso(Resource.Drawable.ic_auto_playlist))!
            .Build()!;
        return new MediaBrowserCompat.MediaItem(description, MediaBrowserCompat.MediaItem.FlagPlayable);
    }

    private MediaBrowserCompat.MediaItem ToMediaItem(BrowseNode node, IMusicLibraryService library)
    {
        var icon = _carArt?.ForNode(node, library);

        var builder = new MediaDescriptionCompat.Builder()
            .SetMediaId(node.MediaId)!
            .SetTitle(node.Title)!;
        if (node.Subtitle is not null)
            builder.SetSubtitle(node.Subtitle);
        if (icon is not null)
            builder.SetIconUri(icon);

        return new MediaBrowserCompat.MediaItem(builder.Build()!,
            node.Playable ? MediaBrowserCompat.MediaItem.FlagPlayable : MediaBrowserCompat.MediaItem.FlagBrowsable);
    }

    private static string CarpetaParaElCoche() => System.IO.Path.Combine(FileSystem.CacheDirectory, AutoArtFolder);

    /// <summary>
    /// Guarda la caratula del album reducida para el coche. <c>false</c> si el album no tiene.
    /// Sin la foto del grupo como reserva: la copia se comparte entre todas las canciones del album
    /// y en un recopilatorio la foto de un grupo no vale para las demas.
    /// </summary>
    private bool GuardarCaratula(Song song, string copia)
    {
        using var bitmap = LoadAlbumArt(song, fallbackToArtist: false);
        if (bitmap is null)
            return false;

        var scale = Math.Min(1f, (float)AutoArtSize / Math.Max(bitmap.Width, bitmap.Height));
        using var scaled = scale < 1f
            ? Bitmap.CreateScaledBitmap(bitmap, (int)(bitmap.Width * scale), (int)(bitmap.Height * scale), true)
            : null;

        using var stream = System.IO.File.Create(copia);
        (scaled ?? bitmap).Compress(Bitmap.CompressFormat.Jpeg!, 85, stream);
        return true;
    }

    /// <summary>Direccion del proveedor propio para un fichero de la cache, con permiso de lectura
    /// para todos los que han navegado la biblioteca.</summary>
    private AndroidUri? UriCompartida(string path)
    {
        var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(this, $"{PackageName}.fileProvider", new Java.IO.File(path));
        if (uri is null)
            return null;

        string[] navegantes;
        lock (_navegantes)
            navegantes = [.. _navegantes];

        foreach (var paquete in navegantes)
        {
            try
            {
                GrantUriPermission(paquete, uri, ActivityFlags.GrantReadUriPermission);
            }
            catch (Java.Lang.SecurityException)
            {
                // Un paquete que ya no esta o al que no se le puede dar permiso: se sigue con el resto.
            }
        }

        return uri;
    }

    /// <summary>Un icono de la propia aplicacion como direccion que el coche entiende.</summary>
    private AndroidUri? IconoDeRecurso(int drawable) =>
        AndroidUri.Parse($"android.resource://{PackageName}/{drawable}");

    private AndroidUri? IconoDeRecurso(CarIcon icon) => IconoDeRecurso(Drawable(icon));

    private static int Drawable(CarIcon icon) => icon switch
    {
        CarIcon.FavoriteOn => Resource.Drawable.ic_auto_favorite_on,
        CarIcon.Favorite => Resource.Drawable.ic_auto_favorite,
        CarIcon.ShuffleOn => Resource.Drawable.ic_auto_shuffle_on,
        CarIcon.Shuffle => Resource.Drawable.ic_auto_shuffle,
        CarIcon.RepeatOneOn => Resource.Drawable.ic_auto_repeat_one_on,
        CarIcon.RepeatOn => Resource.Drawable.ic_auto_repeat_on,
        CarIcon.Repeat => Resource.Drawable.ic_auto_repeat,
        CarIcon.Artist => Resource.Drawable.ic_auto_artist,
        CarIcon.Playlist => Resource.Drawable.ic_auto_playlist,
        _ => Resource.Drawable.ic_auto_song,
    };

    private bool IsPackageInstalled(string packageName)
    {
        try
        {
            PackageManager?.GetApplicationInfo(packageName, 0);
            return true;
        }
        catch (PackageManager.NameNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Decide si un llamante puede navegar la biblioteca.
    /// </summary>
    /// <remarks>
    /// <para><b>Por que no basta con el permiso.</b> Antes solo se aceptaba a quien tuviera
    /// concedido <c>MEDIA_CONTENT_CONTROL</c>. Suena razonable, pero <b>Android Auto no lo
    /// tiene</b>: es un permiso reservado a aplicaciones privilegiadas y Auto se instala desde
    /// Play como una mas. Comprobado en el movil —Auto instalado y sin ese permiso—, y por eso el
    /// coche no mostraba ni el icono: <c>OnGetRoot</c> devolvia null y para Auto la aplicacion
    /// sencillamente no existia.</para>
    ///
    /// <para><b>Como se valida ahora.</b> Por nombre de paquete conocido, pero exigiendo ademas
    /// que sea del sistema o que lo haya instalado Play. Un nombre de paquete a secas se lo puede
    /// poner cualquier APK de fuera; pasando por Play, no. Se mantiene el permiso como via
    /// alternativa para los controladores privilegiados de verdad.</para>
    ///
    /// <para><b>Por que no se fijan los certificados.</b> Es lo que hace el ejemplo oficial de
    /// Google, y es mas estricto, pero obliga a llevar escritas las huellas de cada controlador.
    /// Si una huella cambia o se copia mal, esto vuelve a fallar <i>en silencio</i> —exactamente el
    /// fallo que se esta arreglando— y solo se nota subiendose al coche. Se prefiere una
    /// comprobacion que no pueda quedarse obsoleta sin que nadie se entere.</para>
    /// </remarks>
    private bool IsCallerAllowed(string clientPackageName)
    {
        try
        {
            return BrowseTree.IsCallerAllowed(clientPackageName, PackageName ?? string.Empty,
                () => PackageManager?.CheckPermission(global::Android.Manifest.Permission.MediaContentControl,
                    clientPackageName) == Permission.Granted,
                () => IsSystemOrFromPlay(clientPackageName));
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "The caller {Package} could not be verified.", clientPackageName);
            return false;
        }
    }

    /// <summary>Del sistema, o instalado desde Play. Lo que un APK de fuera no puede fingir.</summary>
    private bool IsSystemOrFromPlay(string clientPackageName)
    {
        var manager = PackageManager;
        if (manager is null)
            return false;

        var info = manager.GetApplicationInfo(clientPackageName, 0);
        if (info.Flags.HasFlag(ApplicationInfoFlags.System) ||
            info.Flags.HasFlag(ApplicationInfoFlags.UpdatedSystemApp))
        {
            return true;
        }

        // GetInstallSourceInfo es de Android 11; por debajo queda el metodo antiguo, en desuso pero
        // el unico que hay. Sin instalador conocido (carga lateral) no se acepta.
        var installer = OperatingSystem.IsAndroidVersionAtLeast(30)
            ? manager.GetInstallSourceInfo(clientPackageName)?.InstallingPackageName
#pragma warning disable CS0618
            : manager.GetInstallerPackageName(clientPackageName);
#pragma warning restore CS0618

        return BrowseTree.IsPlayInstaller(installer);
    }

    // ==================================================================================
    //  Reproductor (IPlayerBackend)
    // ==================================================================================

    bool IPlayerBackend.Open(Song song)
    {
        try
        {
            _player = new MediaPlayer();
            _player.SetAudioAttributes(new AudioAttributes.Builder()
                .SetContentType(AudioContentType.Music)!
                .SetUsage(AudioUsageKind.Media)!
                .Build()!);
            _player.SetWakeMode(this, WakeLockFlags.Partial);

            _player.Prepared += OnPlayerPrepared;
            _player.Completion += OnPlayerCompletion;
            _player.Error += OnPlayerError;

            _player.SetDataSource(this, AndroidUri.Parse(song.ContentUri)!);
            _player.PrepareAsync();
            return true;
        }
        catch (Exception ex) when (ex is Java.IO.IOException or Java.Lang.IllegalArgumentException or Java.Lang.SecurityException)
        {
            _logger?.LogWarning(ex, "The file for song {SongId} could not be opened.", song.Id);
            return false;
        }
    }

    private void OnPlayerPrepared(object? sender, EventArgs e) => _engine?.OnPrepared();

    private void OnPlayerCompletion(object? sender, EventArgs e) => _engine?.OnCompletion();

    private void OnPlayerError(object? sender, MediaPlayer.ErrorEventArgs e)
    {
        _logger?.LogWarning("The player reported error {What}/{Extra}.", e.What, e.Extra);
        e.Handled = true;
        _engine?.OnError();
    }

    void IPlayerBackend.Release()
    {
        if (_player is null)
            return;

        _player.Prepared -= OnPlayerPrepared;
        _player.Completion -= OnPlayerCompletion;
        _player.Error -= OnPlayerError;

        try
        {
            _player.Stop();
        }
        catch (Java.Lang.IllegalStateException)
        {
            // Parar un reproductor que aun no habia empezado es normal; no hay nada que registrar.
        }

        _player.Release();
        _player.Dispose();
        _player = null;
    }

    bool IPlayerBackend.Start()
    {
        try
        {
            _player?.Start();
            return true;
        }
        catch (Java.Lang.IllegalStateException ex)
        {
            _logger?.LogWarning(ex, "Playback could not start.");
            return false;
        }
    }

    void IPlayerBackend.Pause()
    {
        try
        {
            _player?.Pause();
        }
        catch (Java.Lang.IllegalStateException ex)
        {
            _logger?.LogWarning(ex, "Playback could not be paused.");
        }
    }

    bool IPlayerBackend.Seek(TimeSpan position)
    {
        try
        {
            _player?.SeekTo((int)position.TotalMilliseconds);
            return true;
        }
        catch (Java.Lang.IllegalStateException ex)
        {
            _logger?.LogWarning(ex, "The player could not seek.");
            return false;
        }
    }

    void IPlayerBackend.SetVolume(float volume) => _player?.SetVolume(volume, volume);

    void IPlayerBackend.StopService() => StopSelf();

    void IPlayerBackend.NotifyChildrenChanged(string parentId) => NotifyChildrenChanged(parentId);

    // ==================================================================================
    //  Foco de audio
    // ==================================================================================

    bool IPlayerBackend.RequestAudioFocus()
    {
        if (_audioManager is null)
            return true;

        AudioFocusRequest granted;

        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            _focusRequest ??= new AudioFocusRequestClass.Builder(AudioFocus.Gain)!
                .SetAudioAttributes(new AudioAttributes.Builder()
                    .SetContentType(AudioContentType.Music)!
                    .SetUsage(AudioUsageKind.Media)!
                    .Build()!)!
                .SetOnAudioFocusChangeListener(this)!
                .Build();

            granted = _audioManager.RequestAudioFocus(_focusRequest!);
        }
        else
        {
#pragma warning disable CA1422 // La sobrecarga moderna no existe antes de Android 8.
            granted = _audioManager.RequestAudioFocus(this, global::Android.Media.Stream.Music, AudioFocus.Gain);
#pragma warning restore CA1422
        }

        return granted == AudioFocusRequest.Granted;
    }

    void IPlayerBackend.AbandonAudioFocus()
    {
        if (_audioManager is null)
            return;

        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            if (_focusRequest is not null)
                _audioManager.AbandonAudioFocusRequest(_focusRequest);
        }
        else
        {
#pragma warning disable CA1422
            _audioManager.AbandonAudioFocus(this);
#pragma warning restore CA1422
        }
    }

    public void OnAudioFocusChange(AudioFocus focusChange)
    {
        AudioFocusChange? change = focusChange switch
        {
            AudioFocus.Loss => AudioFocusChange.Loss,
            AudioFocus.LossTransient => AudioFocusChange.LossTransient,
            AudioFocus.LossTransientCanDuck => AudioFocusChange.LossTransientCanDuck,
            AudioFocus.Gain => AudioFocusChange.Gain,
            _ => null,
        };

        if (change is { } value)
            _engine?.OnAudioFocusChange(value);
    }

    // ==================================================================================
    //  Sesion de medios y notificacion
    // ==================================================================================

    void IPlayerBackend.PublishMetadata(Song song)
    {
        if (_session is null)
            return;

        var builder = new MediaMetadataCompat.Builder()
            .PutString(MediaMetadataCompat.MetadataKeyMediaId, song.Id.ToString())!
            .PutString(MediaMetadataCompat.MetadataKeyTitle, song.Title)!
            .PutString(MediaMetadataCompat.MetadataKeyDisplayTitle, song.Title)!
            .PutString(MediaMetadataCompat.MetadataKeyArtist, song.ResolveGroupName(preferComposer: false))!
            .PutString(MediaMetadataCompat.MetadataKeyDisplaySubtitle, song.ResolveGroupName(preferComposer: false))!
            .PutString(MediaMetadataCompat.MetadataKeyAlbum, song.Album)!
            .PutLong(MediaMetadataCompat.MetadataKeyDuration, (long)song.Duration.TotalMilliseconds)!;

        // La direccion, para quien sepa abrirla, y el mapa de bits, para quien no: el coche
        // lee el que le venga mejor. La sesion reduce el mapa de bits sola antes de enviarlo.
        // Como en el movil: sin caratula propia, la foto del grupo. Si aun no esta cargada, se
        // publica sin ella y se vuelve a publicar al tenerla.
        if (ArtFor(song) is { } art)
        {
            if (art.Uri is { } uri)
            {
                builder.PutString(MediaMetadataCompat.MetadataKeyAlbumArtUri, uri);
                builder.PutString(MediaMetadataCompat.MetadataKeyDisplayIconUri, uri);
            }

            if (art.Bitmap is { } bitmap)
            {
                builder.PutBitmap(MediaMetadataCompat.MetadataKeyAlbumArt, bitmap);
                builder.PutBitmap(MediaMetadataCompat.MetadataKeyDisplayIcon, bitmap);
            }
        }

        _session.SetMetadata(builder.Build());
    }

    private sealed record SongArt(long SongId, string? Uri, Bitmap? Bitmap);

    private SongArt? _songArt;
    private long _songArtLoading = -1;

    /// <summary>
    /// La caratula de la cancion que suena, para la sesion y la notificacion. Se carga una vez por
    /// cancion y en segundo plano: abrirla es una llamada al proveedor de medios que puede tardar
    /// segundos, y hacerla en el hilo principal (antes, en cada cambio de estado) dio ANR «Input
    /// dispatching timed out» en produccion (2026.11.03.0). Mientras carga devuelve <c>null</c>;
    /// al acabar se vuelven a publicar los metadatos y la notificacion.
    /// </summary>
    private SongArt? ArtFor(Song song)
    {
        if (_songArt?.SongId == song.Id)
            return _songArt;

        if (_songArtLoading == song.Id)
            return null;

        _songArtLoading = song.Id;
        _ = Task.Run(() =>
        {
            string? uri = null;
            Bitmap? bitmap = null;
            try
            {
                if (ServiceHelper.GetService<IMusicLibraryService>() is { } library)
                {
                    uri = _carArt?.ForSong(song, library)?.ToString();
                    bitmap = LoadAlbumArt(song);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "The art of song {SongId} could not be loaded.", song.Id);
            }

            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_songArtLoading != song.Id)
                    return;

                _songArtLoading = -1;
                _songArt = new SongArt(song.Id, uri, bitmap);
                if (_session is not null && Current?.Id == song.Id)
                {
                    ((IPlayerBackend)this).PublishMetadata(song);
                    UpdateNotification();
                }
            });
        });

        return null;
    }

    void IPlayerBackend.PublishState(PlaybackSnapshot snapshot)
    {
        if (_session is not null)
        {
            var state = new PlaybackStateCompat.Builder()
                .SetActions(
                    PlaybackStateCompat.ActionPlay |
                    PlaybackStateCompat.ActionPause |
                    PlaybackStateCompat.ActionPlayPause |
                    PlaybackStateCompat.ActionSkipToNext |
                    PlaybackStateCompat.ActionSkipToPrevious |
                    PlaybackStateCompat.ActionSeekTo |
                    PlaybackStateCompat.ActionStop |
                    PlaybackStateCompat.ActionPlayFromMediaId |
                    PlaybackStateCompat.ActionPlayFromSearch |
                    PlaybackStateCompat.ActionSetShuffleMode |
                    PlaybackStateCompat.ActionSetRepeatMode)!
                .SetState(snapshot.Status switch
                {
                    PlaybackStatus.Playing => PlaybackStateCompat.StatePlaying,
                    PlaybackStatus.Paused => PlaybackStateCompat.StatePaused,
                    PlaybackStatus.Error => PlaybackStateCompat.StateError,
                    _ => PlaybackStateCompat.StateStopped,
                }, (long)snapshot.Position.TotalMilliseconds, snapshot.Speed)!;

            foreach (var action in snapshot.Actions)
            {
                state.AddCustomAction(new PlaybackStateCompat.CustomAction.Builder(
                        action.Action, action.Label, Drawable(action.Icon))
                    .Build());
            }

            // Sin permiso o sin poder leer la biblioteca: el coche enseña este mensaje a pantalla
            // completa con un boton que abre la aplicacion en el movil.
            if (snapshot.ErrorMessage is not null)
            {
                state.SetErrorMessage(PlaybackStateCompat.ErrorCodeAppError, snapshot.ErrorMessage);
                var extras = new Bundle();
                extras.PutString(ErrorLabelExtra, snapshot.ErrorActionLabel);
                if (OpenAppIntent() is { } open)
                    extras.PutParcelable(ErrorIntentExtra, open);
                state.SetExtras(extras);
            }

            _session.SetPlaybackState(state.Build());
            _session.SetShuffleMode(snapshot.Shuffle
                ? PlaybackStateCompat.ShuffleModeAll
                : PlaybackStateCompat.ShuffleModeNone);
            _session.SetRepeatMode(snapshot.Repeat switch
            {
                RepeatMode.One => PlaybackStateCompat.RepeatModeOne,
                RepeatMode.All => PlaybackStateCompat.RepeatModeAll,
                _ => PlaybackStateCompat.RepeatModeNone,
            });
        }

        UpdateNotification();
    }

    private void CreateNotificationChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            return;

        var manager = (NotificationManager?)GetSystemService(NotificationService);
        if (manager is null || manager.GetNotificationChannel(ChannelId) is not null)
            return;

        var name = ServiceHelper.GetService<ILocalizationService>()?["NowPlayingTitle"] ?? "Now playing";
        var channel = new NotificationChannel(ChannelId, name, NotificationImportance.Low)
        {
            LockscreenVisibility = NotificationVisibility.Public,
        };
        channel.SetShowBadge(false);
        manager.CreateNotificationChannel(channel);
    }

    private Notification? BuildNotification()
    {
        var song = Current;
        if (song is null || _session is null)
            return null;

        var launchIntent = PackageManager?.GetLaunchIntentForPackage(PackageName!);
        var contentIntent = launchIntent is null
            ? null
            : PendingIntent.GetActivity(this, 0, launchIntent,
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        var builder = new CoreNotification.Builder(this, ChannelId)
            .SetContentTitle(song.Title)!
            .SetContentText(song.ResolveGroupName(preferComposer: false))!
            .SetSubText(song.Album)!
            .SetSmallIcon(ResolveNotificationIcon())!
            .SetLargeIcon(ArtFor(song)?.Bitmap)!
            .SetContentIntent(contentIntent)!
            .SetVisibility(CoreNotification.VisibilityPublic)!
            .SetOnlyAlertOnce(true)!
            .SetShowWhen(false)!
            .SetDeleteIntent(MediaButtonReceiver.BuildMediaButtonPendingIntent(this, PlaybackStateCompat.ActionStop))!;

        builder.AddAction(global::Android.Resource.Drawable.IcMediaPrevious, "previous",
            MediaButtonReceiver.BuildMediaButtonPendingIntent(this, PlaybackStateCompat.ActionSkipToPrevious));

        builder.AddAction(
            IsPlaying ? global::Android.Resource.Drawable.IcMediaPause : global::Android.Resource.Drawable.IcMediaPlay,
            "playpause",
            MediaButtonReceiver.BuildMediaButtonPendingIntent(this, PlaybackStateCompat.ActionPlayPause));

        builder.AddAction(global::Android.Resource.Drawable.IcMediaNext, "next",
            MediaButtonReceiver.BuildMediaButtonPendingIntent(this, PlaybackStateCompat.ActionSkipToNext));

        builder.SetStyle(new MediaNotification.MediaStyle()
            .SetMediaSession(_session.SessionToken)!
            .SetShowActionsInCompactView(0, 1, 2)!);

        return builder.Build();
    }

    /// <summary>
    /// Identificador del icono monocromo de la notificacion. Se resuelve por nombre para no
    /// depender de como se llame la clase de recursos generada; si faltara, se cae en el icono
    /// de reproduccion del sistema antes que dejar la notificacion sin icono (que no se muestra).
    /// </summary>
    private int ResolveNotificationIcon()
    {
        var id = Resources?.GetIdentifier("ic_notification", "drawable", PackageName) ?? 0;
        return id != 0 ? id : global::Android.Resource.Drawable.IcMediaPlay;
    }

    /// <summary>La foto del grupo como mapa de bits, para la notificacion y el coche.</summary>
    private static Bitmap? FotoDelGrupo(Song song, IMusicLibraryService library)
    {
        var name = song.ResolveGroupName(preferComposer: false);
        var path = name.Length > 0 ? library.FindArtist(name)?.ImagePath : null;
        return path is not null && System.IO.File.Exists(path) ? BitmapFactory.DecodeFile(path) : null;
    }

    /// <param name="fallbackToArtist">
    /// Sin caratula, la foto del grupo. Se apaga al preparar la copia por album para el coche:
    /// esa copia se comparte entre todas las canciones del album y en un recopilatorio la foto de
    /// un grupo no vale para las demas.
    /// </param>
    private Bitmap? LoadAlbumArt(Song song, bool fallbackToArtist = true)
    {
        var library = ServiceHelper.GetService<IMusicLibraryService>();
        if (library is null)
            return null;

        // La imagen puesta a mano manda, como en el movil.
        if (library.GetCustomArtPath(song) is { } propia && System.IO.File.Exists(propia))
            return BitmapFactory.DecodeFile(propia);

        var art = library.GetAlbumArtUri(song);
        if (art is null || ContentResolver is null)
            return fallbackToArtist ? FotoDelGrupo(song, library) : null;

        try
        {
            using var stream = ContentResolver.OpenInputStream(AndroidUri.Parse(art)!);
            if (stream is not null)
                return BitmapFactory.DecodeStream(stream);

            return fallbackToArtist ? FotoDelGrupo(song, library) : null;
        }
        catch (Exception ex) when (ex is Java.IO.FileNotFoundException or Java.Lang.SecurityException or Java.IO.IOException)
        {
            // Muchos albumes no tienen caratula: es lo normal, no un error.
            return fallbackToArtist ? FotoDelGrupo(song, library) : null;
        }
    }

    private void UpdateNotification()
    {
        var notification = BuildNotification();
        if (notification is null)
            return;

        var manager = (NotificationManager?)GetSystemService(NotificationService);
        manager?.Notify(NotificationId, notification);
    }

    public void EnterForeground()
    {
        var notification = BuildNotification() ?? BuildPlaceholderNotification();

        if (_isForeground)
        {
            var manager = (NotificationManager?)GetSystemService(NotificationService);
            manager?.Notify(NotificationId, notification);
            return;
        }

        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
                StartForeground(NotificationId, notification, ForegroundService.TypeMediaPlayback);
            else
                StartForeground(NotificationId, notification);

            _isForeground = true;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "The playback service could not enter the foreground.");
        }
    }

    public void LeaveForeground(bool removeNotification)
    {
        if (!_isForeground)
            return;

        // Detach deja la notificacion visible con los controles: pausar no debe hacerla desaparecer.
        StopForeground(removeNotification ? StopForegroundFlags.Remove : StopForegroundFlags.Detach);
        _isForeground = false;

        if (removeNotification)
        {
            var manager = (NotificationManager?)GetSystemService(NotificationService);
            manager?.Cancel(NotificationId);
        }
    }

    /// <summary>
    /// Notificacion minima para cumplir el plazo de 5 segundos que da Android tras
    /// <c>startForegroundService</c> cuando todavia no hay pista preparada.
    /// </summary>
    private Notification BuildPlaceholderNotification() =>
        new CoreNotification.Builder(this, ChannelId)
            .SetContentTitle(ServiceHelper.GetService<ILocalizationService>()?["AppName"] ?? "Music Player")!
            .SetSmallIcon(ResolveNotificationIcon())!
            .SetVisibility(CoreNotification.VisibilityPublic)!
            .SetShowWhen(false)!
            .Build()!;

    // ==================================================================================
    //  Ordenes que llegan de la sesion (Android Auto, volante, auriculares, notificacion)
    // ==================================================================================

    private sealed class SessionCallback : MediaSessionCompat.Callback
    {
        private readonly MusicService _service;

        public SessionCallback(MusicService service) => _service = service;

        private PlaybackEngine? Engine => _service._engine;

        public override void OnPlay() => Engine?.Resume();

        public override void OnPause() => Engine?.Pause();

        public override void OnStop() => Engine?.StopPlayback();

        public override void OnSkipToNext() => Engine?.Next();

        public override void OnSkipToPrevious() => Engine?.Previous();

        public override void OnSeekTo(long pos) => Engine?.SeekTo(TimeSpan.FromMilliseconds(pos));

        public override void OnPlayFromMediaId(string? mediaId, Bundle? extras) => Engine?.PlayFromMediaId(mediaId);

        public override void OnPlayFromSearch(string? query, Bundle? extras) => Engine?.PlayFromSearch(query);

        public override void OnCustomAction(string? action, Bundle? extras) => Engine?.HandleCustomAction(action);

        public override void OnSetShuffleMode(int shuffleMode) =>
            Engine?.SetShuffle(shuffleMode != PlaybackStateCompat.ShuffleModeNone);

        public override void OnSetRepeatMode(int repeatMode) =>
            Engine?.SetRepeat(repeatMode switch
            {
                PlaybackStateCompat.RepeatModeOne => RepeatMode.One,
                PlaybackStateCompat.RepeatModeAll or PlaybackStateCompat.RepeatModeGroup => RepeatMode.All,
                _ => RepeatMode.Off,
            });
    }
}

/// <summary>El arranque del servicio de medios que pide el puente <see cref="PlaybackService"/>.</summary>
public sealed class MusicServiceStarter : IMediaServiceStarter
{
    public void Start() => MusicService.EnsureStarted();
}
