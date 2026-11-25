using Microsoft.Extensions.Logging;
using MusicPlayer.Models;

namespace MusicPlayer.Services;

/// <summary>Cambio del foco de audio, sin tipos de Android.</summary>
public enum AudioFocusChange
{
    /// <summary>Otra aplicacion se queda el audio para siempre (otro reproductor).</summary>
    Loss,

    /// <summary>Se lo queda un rato (una llamada): al volver se sigue si estaba sonando.</summary>
    LossTransient,

    /// <summary>Un aviso corto (el navegador): basta con bajar el volumen.</summary>
    LossTransientCanDuck,

    Gain,
}

/// <summary>Estado que se publica en la sesion de medios.</summary>
public enum PlaybackStatus
{
    Stopped,
    Paused,
    Playing,

    /// <summary>El coche no puede enseñar la biblioteca: se muestra el motivo a pantalla completa.</summary>
    Error,
}

/// <summary>Los iconos que pinta el coche, propios de la aplicacion.</summary>
public enum CarIcon
{
    Favorite,
    FavoriteOn,
    Shuffle,
    ShuffleOn,
    Repeat,
    RepeatOn,
    RepeatOneOn,
    Artist,
    Playlist,
    Song,
}

/// <summary>Un boton propio de la sesion: Android Auto lo pinta junto a los de siempre.</summary>
public sealed record CarAction(string Action, string Label, CarIcon Icon);

/// <summary>Todo lo que la sesion de medios y la notificacion necesitan saber, ya decidido.</summary>
public sealed record PlaybackSnapshot(
    PlaybackStatus Status,
    TimeSpan Position,
    float Speed,
    IReadOnlyList<CarAction> Actions,
    bool Shuffle,
    RepeatMode Repeat,
    string? ErrorMessage,
    string? ErrorActionLabel);

/// <summary>Lo que el coche tiene que enseñar al abrir una carpeta.</summary>
/// <param name="Nodes">Los elementos, sin imagenes (las pone la plataforma).</param>
/// <param name="Library">La biblioteca con la que se han construido, para buscar sus imagenes.</param>
/// <param name="EmptyNotice">Si no hay musica: el aviso que sustituye a la pantalla vacia.</param>
public sealed record BrowseResult(
    IReadOnlyList<BrowseNode> Nodes,
    IMusicLibraryService? Library,
    (string Title, string Subtitle)? EmptyNotice);

/// <summary>
/// La parte de la plataforma que mueve el sonido: el reproductor, el foco de audio, el primer plano
/// del servicio y la sesion de medios. Los metodos no lanzan: lo que Android rechace se registra y
/// se informa con el valor devuelto.
/// </summary>
public interface IPlayerBackend
{
    bool HasPlayer { get; }

    bool IsPlaying { get; }

    TimeSpan Position { get; }

    /// <summary>Crea el reproductor y empieza a preparar la pista. <c>false</c> si el fichero no se puede abrir.</summary>
    bool Open(Song song);

    void Release();

    /// <summary>Arranca el sonido. <c>false</c> si el reproductor no estaba en estado de hacerlo.</summary>
    bool Start();

    void Pause();

    /// <summary>Salta a la posicion. <c>false</c> si el reproductor lo rechazo (sin reproductor, <c>true</c>).</summary>
    bool Seek(TimeSpan position);

    void SetVolume(float volume);

    bool RequestAudioFocus();

    void AbandonAudioFocus();

    void EnterForeground();

    void LeaveForeground(bool removeNotification);

    void PublishMetadata(Song song);

    /// <summary>Publica el estado en la sesion y repinta la notificacion.</summary>
    void PublishState(PlaybackSnapshot snapshot);

    /// <summary>Avisa al coche de que una carpeta ha cambiado.</summary>
    void NotifyChildrenChanged(string parentId);

    void StopService();
}

/// <summary>
/// Ordenes de reproduccion y lo que se publica de ellas, sin Android: la cola, el foco de audio, los
/// botones del coche, el error que se enseña cuando no hay biblioteca y la carpeta que pide el coche.
/// </summary>
/// <remarks>
/// Lo maneja <c>MusicService</c>, que es a la vez el servicio de medios que ve Android Auto: hay un
/// solo motor, y lo que se pausa en el coche queda pausado en el telefono. Los servicios de la
/// aplicacion se piden en cada uso porque Android Auto puede arrancar el proceso sin la interfaz.
/// </remarks>
public sealed class PlaybackEngine
{
    /// <summary>Las acciones propias que Android Auto pinta como botones.</summary>
    public const string ShuffleAction = "com.socratic.musicplayer.SHUFFLE";
    public const string RepeatAction = "com.socratic.musicplayer.REPEAT";
    public const string FavoriteAction = "com.socratic.musicplayer.FAVORITE";

    /// <summary>Volumen al que baja la musica cuando otra app pide foco temporal (un aviso del GPS).</summary>
    public const float DuckVolume = 0.2f;

    /// <summary>Antes de este punto, «anterior» va a la pista previa; despues, al principio de esta.</summary>
    public static readonly TimeSpan RestartThreshold = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Motor vivo. El puente <see cref="PlaybackService"/> lo usa para mandar ordenes sin tener que
    /// enlazarse al servicio: es el mismo proceso.
    /// </summary>
    public static PlaybackEngine? Instance { get; set; }

    /// <summary>Cambio de pista, de estado o de cola, venga de donde venga la orden.</summary>
    public static event EventHandler? StateChanged;

    /// <summary>
    /// Cola pedida antes de que el servicio existiera. Al pulsar una cancion con el servicio aun
    /// sin arrancar, la orden se deja aqui y el servicio la recoge al crearse.
    /// </summary>
    public static (IReadOnlyList<Song> Queue, int Index, bool AutoPlay)? PendingRequest { get; set; }

    private readonly IPlayerBackend _backend;
    private readonly Func<IServiceProvider?> _services;
    private readonly ILogger? _logger;

    /// <summary>Cola, orden, aleatorio y repeticion.</summary>
    private readonly PlaybackQueue _queue;

    private bool _wasPlayingBeforeFocusLoss;

    /// <summary>
    /// La pista se deja cargada y en pausa, sin sonar. Es lo que hace falta al abrir la aplicacion
    /// para recuperar la ultima cancion: aparece lista para darle al play, pero nadie quiere que un
    /// reproductor se ponga a sonar solo al abrirlo.
    /// </summary>
    private bool _startPaused;

    /// <summary>
    /// Lo que impide cargar la biblioteca ahora mismo, o null si no hay problema. Se publica en
    /// el estado de reproduccion como error con accion de resolucion, que es lo que Android Auto
    /// enseña en pantalla (con un boton que abre la aplicacion en el movil).
    /// </summary>
    /// <remarks>
    /// Google rechazo la 202608283 por «unable to load content on the Android Auto environment»
    /// (2026-09-14): el revisor abre Auto sin haber abierto nunca la aplicacion en el movil, el
    /// permiso de audio no esta concedido, la biblioteca no se puede leer y el coche veia cuatro
    /// carpetas vacias sin explicacion. Las Auto App Quality Guidelines piden justo esto: un
    /// mensaje claro y una forma de resolverlo desde el telefono.
    /// </remarks>
    private string? _browseError;

    public PlaybackEngine(IPlayerBackend backend, Func<IServiceProvider?> services, ILogger? logger = null, Random? random = null)
    {
        _backend = backend;
        _services = services;
        _logger = logger;
        _queue = new PlaybackQueue(random);
    }

    public bool Shuffle => _queue.Shuffle;

    public RepeatMode Repeat => _queue.Repeat;

    public IReadOnlyList<Song> Queue => _queue.Songs;

    public Song? Current => _queue.Current;

    public int QueueIndex => _queue.QueueIndex;

    public bool IsPlaying => _backend.IsPlaying;

    public TimeSpan Position => _backend.Position;

    public TimeSpan Duration => Current?.Duration ?? TimeSpan.Zero;

    /// <summary>El motivo por el que el coche no puede ver la biblioteca, o <c>null</c>.</summary>
    public string? BrowseError => _browseError;

    private T? Get<T>() where T : class => _services()?.GetService(typeof(T)) as T;

    // ==================================================================================
    //  Ciclo de vida
    // ==================================================================================

    /// <summary>Al crearse el servicio: modos guardados y escucha de listas y biblioteca.</summary>
    public void Initialize()
    {
        var settings = Get<ISettingsService>();
        if (settings is not null)
        {
            _queue.SetShuffle(settings.Shuffle);
            _queue.Repeat = (RepeatMode)settings.RepeatMode;
        }

        // El corazon del coche y sus listas tienen que reflejar lo que se marque en el movil.
        if (Get<IPlaylistService>() is { } playlists)
            playlists.PlaylistsChanged += OnPlaylistsChanged;

        // Y la biblioteca: si el coche estaba enseñando «sin permiso» o «sin musica» y en el movil
        // se concede el permiso o se explora, el arbol se rehace y el error se quita.
        if (Get<IMusicLibraryService>() is { } library)
            library.LibraryChanged += OnLibraryChanged;
    }

    /// <summary>Recoge la orden que llego antes de que el servicio existiera.</summary>
    public void RunPendingRequest()
    {
        if (PendingRequest is { } pending)
        {
            PendingRequest = null;
            PlayQueue(pending.Queue, pending.Index, pending.AutoPlay);
        }
    }

    /// <summary>Al destruirse el servicio: deja de escuchar, suelta el foco y el reproductor.</summary>
    public void Shutdown()
    {
        if (Get<IPlaylistService>() is { } playlists)
            playlists.PlaylistsChanged -= OnPlaylistsChanged;

        if (Get<IMusicLibraryService>() is { } library)
            library.LibraryChanged -= OnLibraryChanged;

        _backend.AbandonAudioFocus();
        _backend.Release();
    }

    private void OnPlaylistsChanged(object? sender, EventArgs e)
    {
        PublishState();
        _backend.NotifyChildrenChanged(BrowseTree.PlaylistsId);
        _backend.NotifyChildrenChanged(BrowseTree.FavoritesId);
    }

    private void OnLibraryChanged(object? sender, EventArgs e)
    {
        _browseError = null;
        PublishState();
        _backend.NotifyChildrenChanged(BrowseTree.RootId);
    }

    // ==================================================================================
    //  Lo que pide el coche
    // ==================================================================================

    /// <summary>
    /// La carpeta que pide el coche. Android Auto puede arrancar el proceso sin que la interfaz se
    /// haya abierto nunca: la biblioteca todavia esta vacia y hay que leerla aqui. Y si no se puede
    /// (sin permiso), se publica el error en vez de devolver carpetas vacias.
    /// </summary>
    public BrowseResult Browse(string? parentId)
    {
        var library = Get<IMusicLibraryService>();
        var localization = Get<ILocalizationService>();

        if (library is null || !CanBrowse(library, localization))
            return new BrowseResult([], library, null);

        if (parentId == BrowseTree.RootId && library.Songs.Count == 0)
        {
            return new BrowseResult([], library, (
                localization?["EmptyLibraryTitle"] ?? "No music found",
                localization?["AutoEmptyLibrary"] ?? "Copy audio files to the phone and open Music Player once."));
        }

        return new BrowseResult(BrowseTree.Children(parentId, library, Get<IPlaylistService>(), localization), library, null);
    }

    /// <summary>Comprueba permiso y contenido antes de construir el arbol; deja el motivo en <see cref="BrowseError"/>.</summary>
    private bool CanBrowse(IMusicLibraryService library, ILocalizationService? localization)
    {
        var access = Get<IMediaAccessService>();
        if (access is not null && !access.IsGrantedAsync().GetAwaiter().GetResult())
        {
            _browseError = localization?["AutoNoPermission"] ?? "Open Music Player on the phone and allow access to your music.";
            PublishState();
            return false;
        }

        // Si se concedio el permiso mientras el coche enseñaba el error, hay que retirarlo del
        // estado publicado: si no, Auto sigue con el aviso aunque el arbol ya se pueda cargar.
        var hadError = _browseError is not null;
        _browseError = null;
        if (hadError)
            PublishState();

        if (!library.HasScanned || hadError)
            library.ScanAsync().GetAwaiter().GetResult();

        return true;
    }

    // ==================================================================================
    //  Ordenes de reproduccion
    // ==================================================================================

    public void PlayQueue(IReadOnlyList<Song> queue, int index, bool autoPlay = true)
    {
        _queue.Load(queue, index);
        StartCurrent(autoPlay);
    }

    public void PlayFromMediaId(string? mediaId)
    {
        var library = Get<IMusicLibraryService>();
        if (library is not null && BrowseTree.QueueFor(mediaId, library, Get<IPlaylistService>()) is { } pick)
            PlayQueue(pick.Queue, pick.Index);
    }

    /// <summary>Reproduce lo que mejor case con lo que el usuario ha pedido por voz.</summary>
    public void PlayFromSearch(string? query)
    {
        var library = Get<IMusicLibraryService>();
        if (library is null)
            return;

        var queue = LibraryRules.ResolveVoiceQuery(library.Artists, library.Songs, query);
        if (queue.Count > 0)
            PlayQueue(queue, 0);
    }

    public void TogglePlayPause()
    {
        if (IsPlaying)
            Pause();
        else
            Resume();
    }

    public void Resume()
    {
        if (!_backend.HasPlayer)
        {
            if (Current is not null)
                StartCurrent();
            return;
        }

        if (!_backend.RequestAudioFocus())
            return;

        if (_backend.Start())
        {
            _backend.EnterForeground();
            PublishState();
        }
    }

    public void Pause()
    {
        _backend.Pause();
        _backend.LeaveForeground(removeNotification: false);
        PublishState();
    }

    public void Next() => Advance(userRequested: true);

    public void Previous()
    {
        // Si la cancion acaba de empezar se va a la anterior; si no, se vuelve a su principio.
        if (Position > RestartThreshold)
        {
            SeekTo(TimeSpan.Zero);
            return;
        }

        if (_queue.MovePrevious())
            StartCurrent();
    }

    public void SeekTo(TimeSpan position)
    {
        if (_backend.Seek(position))
            PublishState();
    }

    public void StopPlayback()
    {
        _backend.AbandonAudioFocus();
        _backend.Release();
        _queue.Stop();
        _backend.LeaveForeground(removeNotification: true);
        PublishState();
        _backend.StopService();
    }

    public void SetShuffle(bool enabled)
    {
        // Se rehace el orden dejando la cancion actual donde esta: cambiar el modo no debe cortar
        // lo que esta sonando.
        if (!_queue.SetShuffle(enabled))
            return;

        var settings = Get<ISettingsService>();
        if (settings is not null)
            settings.Shuffle = enabled;

        PublishState();
    }

    public void SetRepeat(RepeatMode mode)
    {
        _queue.Repeat = mode;

        var settings = Get<ISettingsService>();
        if (settings is not null)
            settings.RepeatMode = (int)mode;

        PublishState();
    }

    /// <summary>
    /// Los botones propios del coche. El de repetir <b>gira</b>: no repetir, la lista, esta
    /// cancion. Un boton no da para tres estados de otra manera, y es como funciona en
    /// cualquier reproductor.
    /// </summary>
    public void HandleCustomAction(string? action)
    {
        switch (action)
        {
            case ShuffleAction:
                SetShuffle(!Shuffle);
                break;

            case RepeatAction:
                SetRepeat(NextRepeat(Repeat));
                break;

            case FavoriteAction:
                // El cambio de lista dispara PlaylistsChanged y con el se repinta el corazon.
                if (Current is { } song)
                    Get<IPlaylistService>()?.ToggleFavorite(song.Id);
                break;
        }
    }

    /// <summary>El modo que sigue al pulsar repetir: no, la lista, esta cancion, y vuelta a empezar.</summary>
    public static RepeatMode NextRepeat(RepeatMode mode) => mode switch
    {
        RepeatMode.Off => RepeatMode.All,
        RepeatMode.All => RepeatMode.One,
        _ => RepeatMode.Off,
    };

    // ==================================================================================
    //  Motor
    // ==================================================================================

    private void StartCurrent(bool autoPlay = true)
    {
        var song = Current;
        if (song is null)
            return;

        // Cargando en pausa NO se pide el foco de audio: abrir Music Player no puede callar lo que
        // este sonando en otra aplicacion.
        if (autoPlay && !_backend.RequestAudioFocus())
            return;

        _startPaused = !autoPlay;

        _backend.Release();

        if (!_backend.Open(song))
        {
            // Formato no soportado o fichero desaparecido: se avisa y se pasa a la siguiente en vez
            // de dejar el reproductor mudo sin explicacion (constitucion 10).
            ReportPlaybackFailure();
            Advance(userRequested: false);
            return;
        }

        var settings = Get<ISettingsService>();
        if (settings is not null)
            settings.LastSongId = song.Id;

        _backend.PublishMetadata(song);
        PublishState();
    }

    /// <summary>El reproductor ya tiene la pista lista.</summary>
    public void OnPrepared()
    {
        if (_startPaused)
        {
            // Cargada y lista, pero muda hasta que el usuario pulse play.
            _startPaused = false;
            PublishState();
            return;
        }

        if (_backend.Start())
            _backend.EnterForeground();

        PublishState();
    }

    /// <summary>La pista ha terminado de sonar.</summary>
    public void OnCompletion()
    {
        if (Repeat == RepeatMode.One)
        {
            SeekTo(TimeSpan.Zero);
            Resume();
            return;
        }

        Advance(userRequested: false);
    }

    /// <summary>El reproductor no ha podido con la pista (ya registrado por la plataforma).</summary>
    public void OnError()
    {
        ReportPlaybackFailure();
        Advance(userRequested: false);
    }

    /// <summary>Pasa a la siguiente pista respetando el modo de repeticion.</summary>
    private void Advance(bool userRequested)
    {
        if (_queue.IsEmpty)
            return;

        if (!_queue.MoveNext(userRequested))
        {
            // Fin de la cola sin repeticion: se para, no se vuelve a empezar en silencio.
            Pause();
            SeekTo(TimeSpan.Zero);
            return;
        }

        StartCurrent();
    }

    private void ReportPlaybackFailure()
    {
        var message = Get<ILocalizationService>()?["PlaybackFailed"];
        if (!string.IsNullOrEmpty(message))
            Get<IToastService>()?.Show(message);
    }

    // ==================================================================================
    //  Foco de audio
    // ==================================================================================

    public void OnAudioFocusChange(AudioFocusChange change)
    {
        switch (change)
        {
            case AudioFocusChange.Loss:
                _wasPlayingBeforeFocusLoss = false;
                Pause();
                break;

            case AudioFocusChange.LossTransient:
                _wasPlayingBeforeFocusLoss = IsPlaying;
                Pause();
                break;

            case AudioFocusChange.LossTransientCanDuck:
                // Un aviso del navegador no tiene por que cortar la musica: basta con bajarla.
                _backend.SetVolume(DuckVolume);
                break;

            case AudioFocusChange.Gain:
                _backend.SetVolume(1f);
                if (_wasPlayingBeforeFocusLoss)
                {
                    _wasPlayingBeforeFocusLoss = false;
                    Resume();
                }

                break;
        }
    }

    // ==================================================================================
    //  Estado publicado
    // ==================================================================================

    /// <summary>Publica el estado en la sesion (y la notificacion) y avisa a la interfaz.</summary>
    public void PublishState()
    {
        _backend.PublishState(Snapshot());
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// El estado tal y como se publica.
    /// </summary>
    /// <remarks>
    /// <para>Aleatorio y repetir van como BOTONES. No basta con declarar las acciones de modo y
    /// llamar a SetShuffleMode / SetRepeatMode: eso le dice al coche en que modo estamos, pero
    /// Android Auto no dibuja ningun control por ello. Los unicos botones que pinta ademas de los de
    /// siempre son las ACCIONES PROPIAS de la sesion.</para>
    ///
    /// <para>El estado se cuenta en el icono y en el rotulo, porque un boton que no dice como esta
    /// obliga a probarlo para averiguarlo. Android Auto tiñe todos estos iconos de blanco
    /// —comprobado en el Desktop Head Unit—, asi que el color no vale para nada: el icono de
    /// "activado" lleva el glifo recortado sobre un disco lleno, que se distingue por forma.</para>
    ///
    /// <para>Orden: favorita, aleatorio, repetir. El coche los pinta de izquierda a derecha tal
    /// como se añaden.</para>
    /// </remarks>
    public PlaybackSnapshot Snapshot()
    {
        var textos = Get<ILocalizationService>();
        var playing = IsPlaying;

        // Favorita: corazon lleno si la cancion esta en la lista, vacio si no.
        var esFavorita = Current is { } sonando && (Get<IPlaylistService>()?.IsFavorite(sonando.Id) ?? false);

        var (repeatIcon, repeatKey) = Repeat switch
        {
            RepeatMode.One => (CarIcon.RepeatOneOn, "AutoRepeatOne"),
            RepeatMode.All => (CarIcon.RepeatOn, "AutoRepeatAll"),
            _ => (CarIcon.Repeat, "AutoRepeatOff"),
        };

        CarAction[] actions =
        [
            new(FavoriteAction,
                textos?[esFavorita ? "AutoFavoriteOn" : "AutoFavoriteOff"] ?? (esFavorita ? "Favorite" : "Add to favorites"),
                esFavorita ? CarIcon.FavoriteOn : CarIcon.Favorite),
            new(ShuffleAction,
                textos?[Shuffle ? "AutoShuffleOn" : "AutoShuffleOff"] ?? (Shuffle ? "Shuffle: on" : "Shuffle: off"),
                Shuffle ? CarIcon.ShuffleOn : CarIcon.Shuffle),
            new(RepeatAction, textos?[repeatKey] ?? repeatKey, repeatIcon),
        ];

        // Sin permiso o sin poder leer la biblioteca: el coche enseña este mensaje a pantalla
        // completa con un boton que abre la aplicacion en el movil. Es lo que pide Android
        // Auto en vez de una lista vacia.
        if (_browseError is not null)
        {
            return new PlaybackSnapshot(PlaybackStatus.Error, TimeSpan.Zero, 0f, actions, Shuffle, Repeat,
                _browseError, textos?["AutoOpenOnPhone"] ?? "Open on the phone");
        }

        var status = playing ? PlaybackStatus.Playing
            : Current is null ? PlaybackStatus.Stopped
            : PlaybackStatus.Paused;

        return new PlaybackSnapshot(status, Position, playing ? 1.0f : 0f, actions, Shuffle, Repeat, null, null);
    }
}
