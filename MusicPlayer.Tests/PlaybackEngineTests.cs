using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MusicPlayer.Models;
using MusicPlayer.Services;

namespace MusicPlayer.Tests;

/// <summary>
/// El motor de reproduccion que maneja el servicio de medios: lo que hace cada orden (de la app, del
/// coche, del volante o de la notificacion) sobre el reproductor, el foco de audio y el estado
/// publicado. El reproductor de Android es un doble que apunta las llamadas en orden.
/// </summary>
[Collection(AppStateCollection.Name)]
public sealed class PlaybackEngineTests : IDisposable
{
    private readonly TempAppData _data = new();
    private readonly FakeSettings _settings = new() { Language = "es" };
    private readonly LocalizationService _loc;
    private readonly PlaylistService _playlists;
    private readonly FakeMediaStore _store = new();
    private readonly FakeAccess _access = new();
    private readonly FakeToast _toast = new();
    private readonly MusicLibraryService _library;
    private readonly FakeBackend _backend = new();
    private readonly ServiceProvider _services;
    private readonly PlaybackEngine _engine;
    private readonly Song[] _songs = [Songs.Make(1, "Uno", "Grupo A"), Songs.Make(2, "Dos", "Grupo A"), Songs.Make(3, "Tres", "Grupo B")];

    public PlaybackEngineTests()
    {
        _loc = new LocalizationService(_settings, NullLogger<LocalizationService>.Instance);
        _playlists = new PlaylistService(NullLogger<PlaylistService>.Instance, _loc);
        _library = new MusicLibraryService(_store, _settings, _access, new FakeArtistInfo(), new FakeCustomArt(),
            new SongTagsService(NullLogger<SongTagsService>.Instance), NullLogger<MusicLibraryService>.Instance);
        _services = new ServiceCollection()
            .AddSingleton<ISettingsService>(_settings)
            .AddSingleton<ILocalizationService>(_loc)
            .AddSingleton<IPlaylistService>(_playlists)
            .AddSingleton<IMusicLibraryService>(_library)
            .AddSingleton<IMediaAccessService>(_access)
            .AddSingleton<IToastService>(_toast)
            .BuildServiceProvider();
        _engine = new PlaybackEngine(_backend, () => _services, NullLogger.Instance, new Random(7));
        PlaybackEngine.PendingRequest = null;
    }

    public void Dispose()
    {
        PlaybackEngine.Instance = null;
        PlaybackEngine.PendingRequest = null;
        _services.Dispose();
        _data.Dispose();
    }

    private void PlayPrepared(int index = 0)
    {
        _engine.PlayQueue(_songs, index);
        _engine.OnPrepared();
        _backend.Log.Clear();
    }

    [Fact]
    public void Reproducir_pide_el_foco_abre_la_pista_y_suena_al_estar_preparada()
    {
        _engine.PlayQueue(_songs, 1);

        Assert.Equal(["focus", "open 2"], _backend.Log);
        Assert.Same(_songs[1], _engine.Current);
        Assert.Equal(1, _engine.QueueIndex);
        Assert.Equal(2, _settings.LastSongId);
        Assert.Same(_songs[1], Assert.Single(_backend.Metadata));
        Assert.Equal(PlaybackStatus.Paused, _backend.LastState!.Status);

        _engine.OnPrepared();

        Assert.Equal(["focus", "open 2", "start", "foreground"], _backend.Log);
        Assert.True(_engine.IsPlaying);
        Assert.Equal(PlaybackStatus.Playing, _backend.LastState!.Status);
        Assert.Equal(1f, _backend.LastState.Speed);
        Assert.Equal(_songs[1].Duration, _engine.Duration);
    }

    [Fact]
    public void Preparar_en_pausa_no_pide_el_foco_ni_suena_solo()
    {
        _engine.PlayQueue(_songs, 0, autoPlay: false);
        _engine.OnPrepared();

        Assert.Equal(["open 1"], _backend.Log);
        Assert.False(_engine.IsPlaying);
        Assert.Equal(PlaybackStatus.Paused, _backend.LastState!.Status);

        // Al darle al play ya suena, con su foco.
        _engine.TogglePlayPause();
        Assert.Equal(["open 1", "focus", "start", "foreground"], _backend.Log);
        Assert.True(_engine.IsPlaying);
    }

    [Fact]
    public void Sin_foco_de_audio_no_se_abre_nada()
    {
        _backend.FocusGranted = false;

        _engine.PlayQueue(_songs, 0);

        Assert.Equal(["focus"], _backend.Log);
        Assert.Empty(_backend.Metadata);
        Assert.Equal(0, _settings.LastSongId);
    }

    [Fact]
    public void Un_fichero_que_no_se_abre_avisa_y_pasa_a_la_siguiente()
    {
        _backend.Unplayable.Add(1);

        _engine.PlayQueue(_songs, 0);

        Assert.Equal(L("PlaybackFailed"), Assert.Single(_toast.Messages));
        Assert.Same(_songs[1], _engine.Current);
        Assert.Contains("open 2", _backend.Log);
        Assert.Equal(2, _settings.LastSongId);
    }

    [Fact]
    public void Si_no_se_abre_ninguna_se_para_al_final_de_la_cola()
    {
        _backend.Unplayable.UnionWith([1, 2, 3]);

        _engine.PlayQueue(_songs, 0);

        Assert.Equal(3, _toast.Messages.Count);
        Assert.False(_engine.IsPlaying);
        Assert.Equal(PlaybackStatus.Paused, _backend.LastState!.Status);
        Assert.Equal(["pause", "background", "seek 0"], _backend.Log.TakeLast(3));
    }

    [Fact]
    public void Al_acabar_la_ultima_sin_repetir_se_para_y_vuelve_al_principio()
    {
        PlayPrepared(2);

        _engine.OnCompletion();

        Assert.Equal(["pause", "background", "seek 0"], _backend.Log);
        Assert.Same(_songs[2], _engine.Current);
        Assert.False(_engine.IsPlaying);
    }

    [Fact]
    public void Siguiente_pulsado_en_la_ultima_da_la_vuelta_aunque_no_se_repita()
    {
        PlayPrepared(2);

        _engine.Next();

        Assert.Same(_songs[0], _engine.Current);
        Assert.Equal(["focus", "release", "open 1"], _backend.Log);
    }

    [Fact]
    public void Siguiente_con_repetir_la_lista_vuelve_a_la_primera()
    {
        _engine.SetRepeat(RepeatMode.All);
        PlayPrepared(2);

        _engine.OnCompletion();

        Assert.Same(_songs[0], _engine.Current);
        Assert.Equal(["focus", "release", "open 1"], _backend.Log);
    }

    [Fact]
    public void Al_acabar_una_cancion_con_repetir_una_vuelve_a_sonar_la_misma()
    {
        _engine.SetRepeat(RepeatMode.One);
        PlayPrepared(1);
        _backend.Position = TimeSpan.FromSeconds(200);

        _engine.OnCompletion();

        Assert.Same(_songs[1], _engine.Current);
        Assert.Equal(["seek 0", "focus", "start", "foreground"], _backend.Log);
        Assert.Equal(TimeSpan.Zero, _engine.Position);
    }

    [Fact]
    public void Al_acabar_una_cancion_pasa_a_la_siguiente()
    {
        PlayPrepared(0);

        _engine.OnCompletion();

        Assert.Same(_songs[1], _engine.Current);
        Assert.Equal(["focus", "release", "open 2"], _backend.Log);
    }

    [Fact]
    public void Un_error_del_reproductor_avisa_y_sigue_con_la_siguiente()
    {
        PlayPrepared(0);

        _engine.OnError();

        Assert.Equal(L("PlaybackFailed"), _toast.Last);
        Assert.Same(_songs[1], _engine.Current);
    }

    [Fact]
    public void Anterior_pasados_tres_segundos_vuelve_al_principio_de_la_misma()
    {
        PlayPrepared(1);
        _backend.Position = TimeSpan.FromSeconds(10);

        _engine.Previous();

        Assert.Same(_songs[1], _engine.Current);
        Assert.Equal(["seek 0"], _backend.Log);
    }

    [Fact]
    public void Anterior_al_empezar_va_a_la_cancion_previa_y_desde_la_primera_a_la_ultima()
    {
        PlayPrepared(1);
        _backend.Position = TimeSpan.FromSeconds(1);

        _engine.Previous();
        Assert.Same(_songs[0], _engine.Current);

        _engine.Previous();
        Assert.Same(_songs[2], _engine.Current);
    }

    [Fact]
    public void Anterior_con_la_cola_vacia_no_hace_nada()
    {
        _engine.Previous();
        _engine.Next();
        Assert.Null(_engine.Current);
        Assert.Empty(_backend.Log);
    }

    [Fact]
    public void Reanudar_sin_reproductor_vuelve_a_cargar_la_pista_y_sin_pista_no_hace_nada()
    {
        _engine.Resume();
        Assert.Empty(_backend.Log);

        PlayPrepared(0);
        _backend.Release();
        _backend.Log.Clear();

        _engine.Resume();

        Assert.Equal(["focus", "open 1"], _backend.Log);
    }

    [Fact]
    public void Reanudar_sin_foco_o_con_el_reproductor_rechazandolo_no_publica_que_suena()
    {
        PlayPrepared(0);
        _engine.Pause();
        var published = _backend.States.Count;

        _backend.FocusGranted = false;
        _engine.Resume();
        Assert.DoesNotContain("start", _backend.Log);

        _backend.FocusGranted = true;
        _backend.StartWorks = false;
        _engine.Resume();
        Assert.Contains("start", _backend.Log);
        Assert.DoesNotContain("foreground", _backend.Log);
        Assert.Equal(published, _backend.States.Count);
    }

    [Fact]
    public void Si_no_arranca_tras_prepararse_no_pasa_a_primer_plano()
    {
        _backend.StartWorks = false;
        _engine.PlayQueue(_songs, 0);

        _engine.OnPrepared();

        Assert.DoesNotContain("foreground", _backend.Log);
        Assert.Equal(PlaybackStatus.Paused, _backend.LastState!.Status);
    }

    [Fact]
    public void Pausar_deja_la_notificacion_y_publica_el_estado()
    {
        PlayPrepared(0);

        _engine.TogglePlayPause();

        Assert.Equal(["pause", "background"], _backend.Log);
        Assert.Equal(PlaybackStatus.Paused, _backend.LastState!.Status);
        Assert.Equal(0f, _backend.LastState.Speed);
    }

    [Fact]
    public void Saltar_publica_la_posicion_y_si_el_reproductor_lo_rechaza_no()
    {
        PlayPrepared(0);
        var published = _backend.States.Count;

        _engine.SeekTo(TimeSpan.FromSeconds(42));
        Assert.Equal(published + 1, _backend.States.Count);
        Assert.Equal(TimeSpan.FromSeconds(42), _backend.LastState!.Position);

        _backend.SeekWorks = false;
        _engine.SeekTo(TimeSpan.FromSeconds(50));
        Assert.Equal(published + 1, _backend.States.Count);
    }

    [Fact]
    public void Parar_suelta_todo_quita_la_notificacion_y_detiene_el_servicio()
    {
        PlayPrepared(0);

        _engine.StopPlayback();

        Assert.Equal(["abandon", "release", "background remove", "stop service"], _backend.Log);
        Assert.Null(_engine.Current);
        Assert.Equal(PlaybackStatus.Stopped, _backend.LastState!.Status);
    }

    [Fact]
    public void Aleatorio_y_repetir_se_guardan_en_los_ajustes()
    {
        PlayPrepared(0);
        var published = _backend.States.Count;

        _engine.SetShuffle(true);
        Assert.True(_settings.Shuffle);
        Assert.True(_engine.Shuffle);
        Assert.Same(_songs[0], _engine.Current);
        Assert.Equal(published + 1, _backend.States.Count);

        // Pedir lo que ya esta no hace nada.
        _engine.SetShuffle(true);
        Assert.Equal(published + 1, _backend.States.Count);

        _engine.SetRepeat(RepeatMode.One);
        Assert.Equal((int)RepeatMode.One, _settings.RepeatMode);
        Assert.Equal(RepeatMode.One, _backend.LastState!.Repeat);
        Assert.True(_backend.LastState.Shuffle);
    }

    [Fact]
    public void Los_botones_del_coche_alternan_aleatorio_giran_repetir_y_marcan_favorita()
    {
        PlayPrepared(0);

        _engine.HandleCustomAction(PlaybackEngine.ShuffleAction);
        Assert.True(_engine.Shuffle);
        _engine.HandleCustomAction(PlaybackEngine.ShuffleAction);
        Assert.False(_engine.Shuffle);

        _engine.HandleCustomAction(PlaybackEngine.RepeatAction);
        Assert.Equal(RepeatMode.All, _engine.Repeat);
        _engine.HandleCustomAction(PlaybackEngine.RepeatAction);
        Assert.Equal(RepeatMode.One, _engine.Repeat);
        _engine.HandleCustomAction(PlaybackEngine.RepeatAction);
        Assert.Equal(RepeatMode.Off, _engine.Repeat);

        _engine.HandleCustomAction(PlaybackEngine.FavoriteAction);
        Assert.True(_playlists.IsFavorite(1));

        _engine.HandleCustomAction("otra cosa");
        Assert.True(_playlists.IsFavorite(1));
    }

    [Fact]
    public void Favorita_sin_cancion_no_hace_nada()
    {
        _engine.HandleCustomAction(PlaybackEngine.FavoriteAction);
        Assert.Empty(_playlists.Find(Playlist.FavoritesId)?.SongIds ?? []);
    }

    [Fact]
    public void Los_botones_del_coche_dicen_su_estado_en_el_icono_y_el_rotulo()
    {
        PlayPrepared(0);
        var off = _engine.Snapshot().Actions;
        Assert.Equal([PlaybackEngine.FavoriteAction, PlaybackEngine.ShuffleAction, PlaybackEngine.RepeatAction], off.Select(a => a.Action));
        Assert.Equal([CarIcon.Favorite, CarIcon.Shuffle, CarIcon.Repeat], off.Select(a => a.Icon));
        Assert.Equal([L("AutoFavoriteOff"), L("AutoShuffleOff"), L("AutoRepeatOff")], off.Select(a => a.Label));

        _playlists.ToggleFavorite(1);
        _engine.SetShuffle(true);
        _engine.SetRepeat(RepeatMode.All);
        var on = _engine.Snapshot().Actions;
        Assert.Equal([CarIcon.FavoriteOn, CarIcon.ShuffleOn, CarIcon.RepeatOn], on.Select(a => a.Icon));
        Assert.Equal([L("AutoFavoriteOn"), L("AutoShuffleOn"), L("AutoRepeatAll")], on.Select(a => a.Label));

        _engine.SetRepeat(RepeatMode.One);
        Assert.Equal(CarIcon.RepeatOneOn, _engine.Snapshot().Actions[2].Icon);
        Assert.Equal(L("AutoRepeatOne"), _engine.Snapshot().Actions[2].Label);
    }

    [Fact]
    public void Sin_servicios_de_la_app_los_rotulos_salen_en_ingles_y_no_falla()
    {
        // Android Auto puede arrancar el proceso antes que nada: sin contenedor todavia.
        var backend = new FakeBackend();
        var engine = new PlaybackEngine(backend, () => null);

        engine.Initialize();
        engine.PlayQueue(_songs, 0);
        engine.PlayFromMediaId("song|1|allsongs");
        engine.PlayFromSearch("Grupo A");
        engine.HandleCustomAction(PlaybackEngine.FavoriteAction);
        var browse = engine.Browse(BrowseTree.RootId);

        Assert.Empty(browse.Nodes);
        Assert.Null(browse.Library);
        Assert.Equal(["Add to favorites", "Shuffle: off", "AutoRepeatOff"], engine.Snapshot().Actions.Select(a => a.Label));
        backend.Unplayable.Add(2);
        engine.Next();
        Assert.Same(_songs[2], engine.Current);
    }

    [Fact]
    public void Perder_el_foco_para_siempre_pausa_y_al_recuperarlo_no_vuelve_a_sonar()
    {
        PlayPrepared(0);

        _engine.OnAudioFocusChange(AudioFocusChange.Loss);
        Assert.False(_engine.IsPlaying);

        _engine.OnAudioFocusChange(AudioFocusChange.Gain);
        Assert.False(_engine.IsPlaying);
        Assert.Equal(1f, _backend.Volume);
    }

    [Fact]
    public void Una_llamada_pausa_y_al_colgar_sigue_sonando()
    {
        PlayPrepared(0);

        _engine.OnAudioFocusChange(AudioFocusChange.LossTransient);
        Assert.False(_engine.IsPlaying);

        _engine.OnAudioFocusChange(AudioFocusChange.Gain);
        Assert.True(_engine.IsPlaying);

        // Solo una vez: otro Gain sin perdida entre medias no reanuda nada mas.
        _engine.Pause();
        _engine.OnAudioFocusChange(AudioFocusChange.Gain);
        Assert.False(_engine.IsPlaying);
    }

    [Fact]
    public void Una_llamada_con_la_musica_en_pausa_no_la_pone_a_sonar_al_colgar()
    {
        PlayPrepared(0);
        _engine.Pause();

        _engine.OnAudioFocusChange(AudioFocusChange.LossTransient);
        _engine.OnAudioFocusChange(AudioFocusChange.Gain);

        Assert.False(_engine.IsPlaying);
    }

    [Fact]
    public void Un_aviso_del_navegador_baja_el_volumen_sin_cortar()
    {
        PlayPrepared(0);

        _engine.OnAudioFocusChange(AudioFocusChange.LossTransientCanDuck);
        Assert.Equal(PlaybackEngine.DuckVolume, _backend.Volume);
        Assert.True(_engine.IsPlaying);

        _engine.OnAudioFocusChange(AudioFocusChange.Gain);
        Assert.Equal(1f, _backend.Volume);
    }

    [Fact]
    public void Al_crearse_recupera_aleatorio_y_repetir_y_escucha_listas_y_biblioteca()
    {
        _settings.Shuffle = true;
        _settings.RepeatMode = (int)RepeatMode.All;

        _engine.Initialize();

        Assert.True(_engine.Shuffle);
        Assert.Equal(RepeatMode.All, _engine.Repeat);

        _playlists.Create("Viaje");
        Assert.Equal([BrowseTree.PlaylistsId, BrowseTree.FavoritesId], _backend.ChildrenChanged);
        Assert.NotEmpty(_backend.States);

        _backend.ChildrenChanged.Clear();
        _library.ScanAsync().GetAwaiter().GetResult();
        Assert.Equal([BrowseTree.RootId], _backend.ChildrenChanged);
    }

    [Fact]
    public void Al_destruirse_deja_de_escuchar_y_suelta_foco_y_reproductor()
    {
        _engine.Initialize();
        PlayPrepared(0);

        _engine.Shutdown();

        Assert.Equal(["abandon", "release"], _backend.Log);
        var published = _backend.States.Count;
        _playlists.Create("Despues");
        _library.ScanAsync().GetAwaiter().GetResult();
        Assert.Equal(published, _backend.States.Count);
        Assert.Empty(_backend.ChildrenChanged);
    }

    [Fact]
    public void La_orden_que_llego_antes_del_servicio_se_recoge_al_crearse()
    {
        PlaybackEngine.PendingRequest = (_songs, 2, false);

        _engine.RunPendingRequest();
        _engine.RunPendingRequest();

        Assert.Null(PlaybackEngine.PendingRequest);
        Assert.Same(_songs[2], _engine.Current);
        Assert.Equal(["open 3"], _backend.Log);
    }

    [Fact]
    public void Sin_permiso_el_coche_ve_el_error_y_al_concederlo_se_quita()
    {
        _access.Granted = false;

        var denied = _engine.Browse(BrowseTree.RootId);

        Assert.Empty(denied.Nodes);
        Assert.Equal(L("AutoNoPermission"), _engine.BrowseError);
        Assert.Equal(PlaybackStatus.Error, _backend.LastState!.Status);
        Assert.Equal(L("AutoNoPermission"), _backend.LastState.ErrorMessage);
        Assert.Equal(L("AutoOpenOnPhone"), _backend.LastState.ErrorActionLabel);
        Assert.Equal(0f, _backend.LastState.Speed);

        _access.Granted = true;
        _store.Add(1, "Uno", "Grupo A");
        var granted = _engine.Browse(BrowseTree.RootId);

        Assert.Null(_engine.BrowseError);
        Assert.NotEqual(PlaybackStatus.Error, _backend.LastState!.Status);
        Assert.True(_library.HasScanned);
        Assert.Contains(granted.Nodes, n => n.MediaId == BrowseTree.ArtistsId);
        Assert.Same(_library, granted.Library);
    }

    [Fact]
    public void Un_escaneo_desde_el_movil_quita_el_error_del_coche()
    {
        _access.Granted = false;
        _engine.Initialize();
        _engine.Browse(BrowseTree.RootId);
        Assert.NotNull(_engine.BrowseError);

        _access.Granted = true;
        _library.ScanAsync().GetAwaiter().GetResult();

        Assert.Null(_engine.BrowseError);
    }

    [Fact]
    public void Sin_musica_la_raiz_del_coche_lo_explica_y_las_carpetas_no()
    {
        var root = _engine.Browse(BrowseTree.RootId);
        Assert.Equal((L("EmptyLibraryTitle"), L("AutoEmptyLibrary")), root.EmptyNotice);
        Assert.Empty(root.Nodes);

        var songs = _engine.Browse(BrowseTree.AllSongsId);
        Assert.Null(songs.EmptyNotice);
        Assert.Empty(songs.Nodes);
    }

    [Fact]
    public void El_coche_ve_las_carpetas_y_no_vuelve_a_explorar_si_ya_estaba_hecho()
    {
        _store.Add(1, "Uno", "Grupo A");
        _store.Add(2, "Dos", "Grupo B");

        var artists = _engine.Browse(BrowseTree.ArtistsId);
        _store.Add(3, "Tres", "Grupo C");
        var again = _engine.Browse(BrowseTree.ArtistsId);

        Assert.Equal(["Grupo A", "Grupo B"], artists.Nodes.Select(n => n.Title));
        Assert.Equal(2, again.Nodes.Count);
        Assert.Single(_store.Queries);
    }

    [Fact]
    public void Elegir_en_el_coche_o_pedir_por_voz_reproduce_lo_que_toca()
    {
        _store.Add(1, "Uno", "Grupo A");
        _store.Add(2, "Dos", "Grupo A");
        _store.Add(3, "Tres", "Grupo B");
        _library.ScanAsync().GetAwaiter().GetResult();

        _engine.PlayFromMediaId(BrowseTree.SongMediaId(2, BrowseTree.AllSongsId));
        Assert.Equal(2, _engine.Current!.Id);
        Assert.Equal(3, _engine.Queue.Count);

        _engine.PlayFromSearch("Grupo B");
        Assert.Equal(3, _engine.Current!.Id);

        _engine.PlayFromMediaId("no existe");
        _engine.PlayFromSearch("nada parecido zzz");
        Assert.Equal(3, _engine.Current!.Id);
    }

    [Theory]
    [InlineData(RepeatMode.Off, RepeatMode.All)]
    [InlineData(RepeatMode.All, RepeatMode.One)]
    [InlineData(RepeatMode.One, RepeatMode.Off)]
    public void Repetir_gira_en_tres_estados(RepeatMode from, RepeatMode to) =>
        Assert.Equal(to, PlaybackEngine.NextRepeat(from));

    [Fact]
    public void Cada_cambio_avisa_a_la_interfaz()
    {
        var count = 0;
        void Handler(object? s, EventArgs e) => count++;
        PlaybackEngine.StateChanged += Handler;
        try
        {
            PlayPrepared(0);
            Assert.True(count >= 2);
        }
        finally
        {
            PlaybackEngine.StateChanged -= Handler;
        }
    }

    private string L(string key) => _loc[key];
}

/// <summary>El puente de la interfaz con el motor: con el servicio vivo y antes de que exista.</summary>
[Collection(AppStateCollection.Name)]
public sealed class PlaybackServiceTests : IDisposable
{
    private readonly FakeSettings _settings = new();
    private readonly FakeStarter _starter = new();
    private readonly List<Action> _dispatched = [];
    private readonly PlaybackService _service;
    private readonly Song[] _songs = [Songs.Make(1, "Uno"), Songs.Make(2, "Dos")];

    public PlaybackServiceTests()
    {
        PlaybackEngine.Instance = null;
        PlaybackEngine.PendingRequest = null;
        _service = new PlaybackService(_settings, _starter, action => { _dispatched.Add(action); action(); });
    }

    public void Dispose()
    {
        PlaybackEngine.Instance = null;
        PlaybackEngine.PendingRequest = null;
    }

    [Fact]
    public void Sin_servicio_todo_esta_vacio_y_los_modos_van_a_los_ajustes()
    {
        Assert.Null(_service.Current);
        Assert.Empty(_service.Queue);
        Assert.Equal(-1, _service.QueueIndex);
        Assert.False(_service.IsPlaying);
        Assert.Equal(TimeSpan.Zero, _service.Position);
        Assert.Equal(TimeSpan.Zero, _service.Duration);

        _service.Shuffle = true;
        _service.Repeat = RepeatMode.One;
        Assert.True(_settings.Shuffle);
        Assert.Equal((int)RepeatMode.One, _settings.RepeatMode);
        Assert.True(_service.Shuffle);
        Assert.Equal(RepeatMode.One, _service.Repeat);

        // Las ordenes de transporte sin servicio no hacen nada (ni fallan).
        _service.TogglePlayPause();
        _service.Next();
        _service.Previous();
        _service.SeekTo(TimeSpan.FromSeconds(3));
        _service.Stop();
        Assert.Equal(0, _starter.Starts);
    }

    [Fact]
    public void Sin_servicio_la_orden_se_deja_preparada_y_se_arranca()
    {
        _service.Play(_songs, 1);
        Assert.Equal(1, _starter.Starts);
        Assert.Equal(1, PlaybackEngine.PendingRequest!.Value.Index);
        Assert.True(PlaybackEngine.PendingRequest.Value.AutoPlay);

        _service.Prepare(_songs, 0);
        Assert.False(PlaybackEngine.PendingRequest!.Value.AutoPlay);
        Assert.Equal(2, _starter.Starts);
    }

    [Fact]
    public void Una_cola_vacia_no_arranca_nada()
    {
        _service.Play([], 0);
        _service.Prepare([], 0);
        Assert.Equal(0, _starter.Starts);
        Assert.Null(PlaybackEngine.PendingRequest);
    }

    [Fact]
    public void Con_servicio_las_ordenes_van_al_motor()
    {
        var backend = new FakeBackend();
        var engine = new PlaybackEngine(backend, () => null);
        PlaybackEngine.Instance = engine;

        _service.Prepare(_songs, 1);
        Assert.Same(_songs[1], _service.Current);
        Assert.DoesNotContain("focus", backend.Log);

        // Recuperar la ultima cancion no pisa lo que ya esta cargado.
        _service.Prepare(_songs, 0);
        Assert.Same(_songs[1], _service.Current);

        _service.Play(_songs, 0);
        engine.OnPrepared();
        Assert.Same(_songs[0], _service.Current);
        Assert.True(_service.IsPlaying);
        Assert.Equal(2, _service.Queue.Count);
        Assert.Equal(0, _service.QueueIndex);
        Assert.Equal(_songs[0].Duration, _service.Duration);
        Assert.Equal(2, _starter.Starts);

        _service.SeekTo(TimeSpan.FromSeconds(30));
        Assert.Equal(TimeSpan.FromSeconds(30), _service.Position);
        _service.TogglePlayPause();
        Assert.False(_service.IsPlaying);
        _service.Next();
        Assert.Same(_songs[1], _service.Current);
        backend.Position = TimeSpan.Zero;
        _service.Previous();
        Assert.Same(_songs[0], _service.Current);

        _service.Shuffle = true;
        _service.Repeat = RepeatMode.All;
        Assert.True(engine.Shuffle);
        Assert.Equal(RepeatMode.All, engine.Repeat);
        Assert.True(_service.Shuffle);
        Assert.Equal(RepeatMode.All, _service.Repeat);
        Assert.False(_settings.Shuffle);

        _service.Stop();
        Assert.Null(_service.Current);
    }

    [Fact]
    public void Los_cambios_del_motor_llegan_a_la_interfaz_por_su_hilo()
    {
        var count = 0;
        _service.StateChanged += (_, _) => count++;
        var engine = new PlaybackEngine(new FakeBackend(), () => null);
        PlaybackEngine.Instance = engine;

        engine.PublishState();

        Assert.Equal(1, count);
        Assert.NotEmpty(_dispatched);
    }
}
