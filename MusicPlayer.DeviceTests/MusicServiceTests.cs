using System.Reflection;
using Android.App;
using Android.Content;
using Android.Media;
using Android.OS;
using Android.Support.V4.Media;
using Android.Support.V4.Media.Session;
using Android.Views;
using AndroidX.Core.Content;
using MusicPlayer.Platforms.Android;
using MusicPlayer.Services;

namespace MusicPlayer.DeviceTests;

/// <summary>
/// <see cref="MusicService"/> de verdad: se conecta como lo hace Android Auto (MediaBrowserCompat),
/// navega el arbol, manda ordenes por la sesion (MediaControllerCompat) y mira lo que publica: el
/// estado, los metadatos y la notificacion. Solo se reproducen canciones de la biblioteca inventada,
/// con el volumen de la musica a cero.
/// </summary>
[Collection(DeviceCollection.Name)]
[TestCaseOrderer("MusicPlayer.DeviceTests.ByNameOrderer", "MusicPlayer.DeviceTests")]
public sealed class MusicServiceTests : IClassFixture<MusicServiceTests.Connection>
{
    private readonly Connection _c;

    public MusicServiceTests(Connection connection) => _c = connection;

    private static Context Context => Android.App.Application.Context;

    private MediaControllerCompat.TransportControls Controls => _c.Controller.GetTransportControls();

    [Fact]
    public void T01_La_conexion_del_coche_llega_a_la_raiz_y_a_los_grupos()
    {
        Assert.Equal(BrowseTree.RootId, _c.Browser.Root);

        var root = _c.Children(BrowseTree.RootId);
        Assert.Equal([BrowseTree.FavoritesId, BrowseTree.ArtistsId, BrowseTree.PlaylistsId, BrowseTree.AllSongsId],
            root.Select(i => i.MediaId).ToArray());

        var artists = _c.Children(BrowseTree.ArtistsId);
        var amber = Assert.Single(artists, i => i.MediaId == BrowseTree.ArtistPrefix + Demo.Artist);
        Assert.True(amber.IsBrowsable);

        var songs = _c.Children(BrowseTree.ArtistPrefix + Demo.Artist);
        Assert.Equal(Demo.ArtistSongs, songs.Select(s => s.Description.Title?.ToString() ?? "").Order().ToArray());
        Assert.All(songs, s => Assert.True(s.IsPlayable));
        Assert.All(songs, s => Assert.NotNull(s.Description.IconUri)); // caratula copiada para el coche

        // Listas y favoritos (vacios en la app de pruebas) tambien contestan.
        Assert.NotNull(_c.Children(BrowseTree.PlaylistsId));
        Assert.NotNull(_c.Children(BrowseTree.FavoritesId));
    }

    [Fact]
    public void T02_Reproducir_desde_el_coche_publica_estado_metadatos_y_notificacion()
    {
        var ferry = Demo.Song("Morning Ferry");
        Controls.PlayFromMediaId(BrowseTree.SongMediaId(ferry.Id, BrowseTree.ArtistPrefix + Demo.Artist), null);

        Assert.True(Demo.WaitUntil(() => _c.State == PlaybackStateCompat.StatePlaying, 15), $"Estado {_c.State}, no reproduciendo.");
        Assert.True(Demo.WaitUntil(() => _c.Title == "Morning Ferry"), $"Titulo publicado: {_c.Title}");
        var metadata = _c.Controller.Metadata!;
        Assert.Equal(Demo.Artist, metadata.GetString(MediaMetadataCompat.MetadataKeyArtist));
        Assert.Equal(Demo.Album, metadata.GetString(MediaMetadataCompat.MetadataKeyAlbum));
        Assert.True(metadata.GetLong(MediaMetadataCompat.MetadataKeyDuration) > 200_000);
        // La caratula se carga en segundo plano y se vuelve a publicar al tenerla.
        Assert.True(Demo.WaitUntil(() => _c.Controller.Metadata?.GetBitmap(MediaMetadataCompat.MetadataKeyAlbumArt) is not null, 10),
            "No llega la caratula a los metadatos.");

        // Las acciones del coche: favorito, aleatorio y repetir.
        var actions = _c.Controller.PlaybackState!.CustomActions!.Select(a => a.Action).ToList();
        Assert.Contains(PlaybackEngine.FavoriteAction, actions);
        Assert.Contains(PlaybackEngine.ShuffleAction, actions);
        Assert.Contains(PlaybackEngine.RepeatAction, actions);

        // La notificacion de reproduccion con el titulo y en primer plano.
        Assert.True(Demo.WaitUntil(() => Notification() is not null, 10), "No sale la notificacion de reproduccion.");
        var notification = Notification()!;
        Assert.Equal("Morning Ferry", notification.Extras?.GetCharSequence(Android.App.Notification.ExtraTitle)?.ToString());
        Assert.True(notification.Flags.HasFlag(NotificationFlags.ForegroundService));
        Assert.Equal(3, notification.Actions?.Count);
        Assert.True(Demo.WaitUntil(() => PlaybackEngine.Instance?.Position > TimeSpan.Zero, 10));
    }

    [Fact]
    public void T03_Pausa_salto_y_volver_a_reproducir()
    {
        EnsurePlaying("Morning Ferry");

        Controls.Pause();
        Assert.True(Demo.WaitUntil(() => _c.State == PlaybackStateCompat.StatePaused), $"Estado {_c.State} tras pausar.");

        Controls.SeekTo(30_000);
        Assert.True(Demo.WaitUntil(() => _c.Controller.PlaybackState!.Position >= 29_000), "No ha saltado a 0:30.");

        Controls.Play();
        Assert.True(Demo.WaitUntil(() => _c.State == PlaybackStateCompat.StatePlaying), $"Estado {_c.State} tras reanudar.");

        var before = _c.Title;
        Controls.SkipToNext();
        Assert.True(Demo.WaitUntil(() => _c.Title != before && _c.State == PlaybackStateCompat.StatePlaying, 15), "Siguiente no cambia de cancion.");
        Assert.Contains(_c.Title, Demo.ArtistSongs);

        Controls.SkipToPrevious();
        Assert.True(Demo.WaitUntil(() => _c.Title == before, 15), "Anterior no vuelve a la cancion de antes.");
    }

    [Fact]
    public void T04_Aleatorio_repetir_y_favorito_desde_el_coche()
    {
        EnsurePlaying("Morning Ferry");

        Controls.SetShuffleMode(PlaybackStateCompat.ShuffleModeAll);
        Assert.True(Demo.WaitUntil(() => _c.Controller.ShuffleMode == PlaybackStateCompat.ShuffleModeAll));
        Controls.SetShuffleMode(PlaybackStateCompat.ShuffleModeNone);
        Assert.True(Demo.WaitUntil(() => _c.Controller.ShuffleMode == PlaybackStateCompat.ShuffleModeNone));

        foreach (var (mode, expected) in new[]
                 {
                     (PlaybackStateCompat.RepeatModeOne, PlaybackStateCompat.RepeatModeOne),
                     (PlaybackStateCompat.RepeatModeGroup, PlaybackStateCompat.RepeatModeAll),
                     (PlaybackStateCompat.RepeatModeNone, PlaybackStateCompat.RepeatModeNone),
                 })
        {
            Controls.SetRepeatMode(mode);
            Assert.True(Demo.WaitUntil(() => _c.Controller.RepeatMode == expected), $"Repetir {mode}: queda en {_c.Controller.RepeatMode}.");
        }

        // Los botones propios: aleatorio dos veces (vuelve como estaba) y favorito dos veces.
        Controls.SendCustomAction(PlaybackEngine.ShuffleAction, null);
        Assert.True(Demo.WaitUntil(() => _c.Controller.ShuffleMode == PlaybackStateCompat.ShuffleModeAll));
        Controls.SendCustomAction(PlaybackEngine.ShuffleAction, null);
        Assert.True(Demo.WaitUntil(() => _c.Controller.ShuffleMode == PlaybackStateCompat.ShuffleModeNone));

        var playlists = Demo.Service<IPlaylistService>();
        var ferry = Demo.Song("Morning Ferry");
        Controls.SendCustomAction(PlaybackEngine.FavoriteAction, null);
        Assert.True(Demo.WaitUntil(() => playlists.IsFavorite(ferry.Id)), "Favorito no marca la cancion.");
        Assert.Contains(_c.Children(BrowseTree.FavoritesId), i => i.Description.Title?.ToString() == "Morning Ferry");
        Controls.SendCustomAction(PlaybackEngine.FavoriteAction, null);
        Assert.True(Demo.WaitUntil(() => !playlists.IsFavorite(ferry.Id)), "Favorito no desmarca la cancion.");
    }

    [Fact]
    public void T05_El_foco_de_audio_pausa_baja_el_volumen_y_reanuda()
    {
        EnsurePlaying("Morning Ferry");
        var service = _c.Service;

        service.OnAudioFocusChange(AudioFocus.LossTransientCanDuck);
        Assert.Equal(PlaybackStateCompat.StatePlaying, _c.State); // solo baja el volumen
        service.OnAudioFocusChange(AudioFocus.Gain);

        service.OnAudioFocusChange(AudioFocus.LossTransient);
        Assert.True(Demo.WaitUntil(() => _c.State == PlaybackStateCompat.StatePaused), "Una llamada no pausa.");
        service.OnAudioFocusChange(AudioFocus.Gain);
        Assert.True(Demo.WaitUntil(() => _c.State == PlaybackStateCompat.StatePlaying), "Al colgar no reanuda.");

        service.OnAudioFocusChange((AudioFocus)12345); // desconocido: no hace nada
        Assert.Equal(PlaybackStateCompat.StatePlaying, _c.State);
    }

    [Fact]
    public void T06_Los_botones_de_medios_y_buscar_llegan_al_servicio()
    {
        EnsurePlaying("Morning Ferry");

        // Lo que llega de los auriculares o del volante: un intent de boton de medios al servicio.
        var pause = new Intent(Intent.ActionMediaButton).SetClass(Context, Java.Lang.Class.FromType(typeof(MusicService)))
            .PutExtra(Intent.ExtraKeyEvent, new KeyEvent(KeyEventActions.Down, Keycode.MediaPause));
        ContextCompat.StartForegroundService(Context, pause);
        Assert.True(Demo.WaitUntil(() => _c.State == PlaybackStateCompat.StatePaused), $"Estado {_c.State} tras la tecla de pausa.");

        // «Pon Velvet Hours»: el Asistente busca por texto.
        Controls.PlayFromSearch("Velvet Hours", null);
        Assert.True(Demo.WaitUntil(() => _c.Title == "Velvet Hours" && _c.State == PlaybackStateCompat.StatePlaying, 15),
            $"Buscar no reproduce: {_c.Title} / {_c.State}.");
    }

    [Fact]
    public void T07_Solo_navega_quien_puede()
    {
        var service = _c.Service;

        Assert.Null(service.OnGetRoot(null, 0, null));
        Assert.Null(service.OnGetRoot("com.socratic.no.instalado", 99999, null));
        Assert.NotNull(service.OnGetRoot("com.android.systemui", 1000, null)); // del sistema
    }

    [Fact]
    public void T08_Parar_quita_la_notificacion_y_el_servicio_se_cierra()
    {
        EnsurePlaying("Morning Ferry");

        Controls.Stop();
        Assert.True(Demo.WaitUntil(() => _c.State is PlaybackStateCompat.StateStopped or PlaybackStateCompat.StateNone, 10),
            $"Estado {_c.State} tras parar.");

        _c.Service.OnTaskRemoved(null);
        _c.Disconnect();
        Assert.True(Demo.WaitUntil(() => PlaybackEngine.Instance is null, 15), "El servicio no se ha destruido.");
        Assert.Null(Notification());
    }

    // ------------------------------------------------------------------ ayudas

    private void EnsurePlaying(string title)
    {
        if (_c.Title == title && _c.State == PlaybackStateCompat.StatePlaying)
            return;

        var song = Demo.Song(title);
        Controls.PlayFromMediaId(BrowseTree.SongMediaId(song.Id, BrowseTree.ArtistPrefix + Demo.Artist), null);
        Assert.True(Demo.WaitUntil(() => _c.Title == title && _c.State == PlaybackStateCompat.StatePlaying, 15),
            $"No llega a reproducir «{title}»: {_c.Title} / {_c.State}.");
    }

    private static Notification? Notification()
    {
        var manager = (NotificationManager)Context.GetSystemService(Context.NotificationService)!;
        return manager.GetActiveNotifications()?.FirstOrDefault(n => n.Id == 1)?.Notification;
    }

    /// <summary>
    /// La conexion al servicio, como la hace un coche, compartida por las pruebas de la clase (en
    /// orden). El volumen de la musica queda a cero mientras dure.
    /// </summary>
    public sealed class Connection : IDisposable
    {
        private readonly IDisposable _silence;
        private bool _connected;

        public MediaBrowserCompat Browser { get; }

        public MediaControllerCompat Controller { get; }

        public Connection()
        {
            _silence = Demo.Silence();
            Demo.Library(); // la biblioteca ya leida: el servicio la usa tal cual

            var connected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Browser = MainThread.InvokeOnMainThreadAsync(() =>
            {
                var browser = new MediaBrowserCompat(Context,
                    new ComponentName(Context, Java.Lang.Class.FromType(typeof(MusicService))),
                    new ConnectionCallback(connected), null);
                browser.Connect();
                return browser;
            }).GetAwaiter().GetResult();

            if (!connected.Task.Wait(TimeSpan.FromSeconds(20)) || !connected.Task.Result)
                throw new Xunit.Sdk.XunitException("MediaBrowserCompat no conecta con MusicService.");

            _connected = true;
            Controller = MainThread.InvokeOnMainThreadAsync(() => new MediaControllerCompat(Context, Browser.SessionToken))
                .GetAwaiter().GetResult();
        }

        public int State => Controller.PlaybackState?.State ?? PlaybackStateCompat.StateNone;

        public string? Title => Controller.Metadata?.GetString(MediaMetadataCompat.MetadataKeyTitle);

        /// <summary>El servicio vivo (el reproductor del motor).</summary>
        public MusicService Service =>
            (MusicService)(typeof(PlaybackEngine).GetField("_backend", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(PlaybackEngine.Instance ?? throw new Xunit.Sdk.XunitException("No hay servicio de medios.")))!;

        /// <summary>Los hijos de una carpeta del arbol, pedidos como el coche (Subscribe).</summary>
        public IReadOnlyList<MediaBrowserCompat.MediaItem> Children(string parentId)
        {
            var done = new TaskCompletionSource<IReadOnlyList<MediaBrowserCompat.MediaItem>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var callback = new ChildrenCallback(done);
            MainThread.InvokeOnMainThreadAsync(() => Browser.Subscribe(parentId, callback)).GetAwaiter().GetResult();
            try
            {
                if (!done.Task.Wait(TimeSpan.FromSeconds(30)))
                    throw new Xunit.Sdk.XunitException($"El arbol no contesta para {parentId}.");
                return done.Task.Result;
            }
            finally
            {
                MainThread.InvokeOnMainThreadAsync(() => Browser.Unsubscribe(parentId, callback)).GetAwaiter().GetResult();
            }
        }

        public void Disconnect()
        {
            if (!_connected)
                return;
            _connected = false;
            MainThread.InvokeOnMainThreadAsync(() => Browser.Disconnect()).GetAwaiter().GetResult();
        }

        public void Dispose()
        {
            try
            {
                if (_connected && PlaybackEngine.Instance is not null)
                    Controller.GetTransportControls().Stop();
                Disconnect();
            }
            finally
            {
                _silence.Dispose();
            }
        }

        private sealed class ConnectionCallback(TaskCompletionSource<bool> done) : MediaBrowserCompat.ConnectionCallback
        {
            public override void OnConnected() => done.TrySetResult(true);

            public override void OnConnectionFailed() => done.TrySetResult(false);
        }

        private sealed class ChildrenCallback(TaskCompletionSource<IReadOnlyList<MediaBrowserCompat.MediaItem>> done)
            : MediaBrowserCompat.SubscriptionCallback
        {
            public override void OnChildrenLoaded(string parentId, IList<MediaBrowserCompat.MediaItem> children) =>
                done.TrySetResult(children.ToList());

            public override void OnError(string parentId) =>
                done.TrySetException(new Xunit.Sdk.XunitException($"Error del arbol en {parentId}."));
        }
    }
}
