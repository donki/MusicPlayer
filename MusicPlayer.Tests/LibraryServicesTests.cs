using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using MusicPlayer.Models;
using MusicPlayer.Services;

namespace MusicPlayer.Tests;

/// <summary>
/// La biblioteca sobre el indice de medios: que se hace con cada fila que da Android, las caratulas,
/// las etiquetas corregidas y el borrado.
/// </summary>
public sealed class MusicLibraryServiceTests : IDisposable
{
    private readonly TempAppData _data = new();
    private readonly FakeSettings _settings = new();
    private readonly FakeMediaStore _store = new();
    private readonly FakeAccess _access = new();
    private readonly FakeArtistInfo _artistInfo = new();
    private readonly FakeCustomArt _customArt = new();
    private readonly SongTagsService _tags = new(NullLogger<SongTagsService>.Instance);
    private readonly MusicLibraryService _library;

    public MusicLibraryServiceTests() =>
        _library = new MusicLibraryService(_store, _settings, _access, _artistInfo, _customArt, _tags, NullLogger<MusicLibraryService>.Instance);

    public void Dispose() => _data.Dispose();

    [Fact]
    public async Task Sin_permiso_no_se_lee_el_indice()
    {
        _access.Granted = false;
        _store.Add(1, "Uno");

        Assert.False(await _library.ScanAsync());
        Assert.Empty(_store.Queries);
        Assert.False(_library.HasScanned);
        Assert.Empty(_library.Songs);
    }

    [Fact]
    public async Task Las_filas_del_indice_se_limpian_al_leerlas()
    {
        _store.Rows.Add(new MediaRow(7, "content://media/external/audio/media/7", " /sdcard/Music/Grupo - Tema.mp3 ",
            "  ", " <unknown> ", null, "  Disco  ", 12, "<UNKNOWN>", 185_000, 2005, 1999));
        _store.Rows.Add(new MediaRow(0, "content://x/0", "/a.mp3", "Sin id", "", "", "", 0, "", 1, 0, 0));
        _store.Rows.Add(new MediaRow(8, null, "/b.mp3", "Sin direccion", "", "", "", 0, "", 1, 0, 0));
        _store.Rows.Add(new MediaRow(9, "", "/c.mp3", "Direccion vacia", "", "", "", 0, "", 1, 0, 0));
        var changes = 0;
        _library.LibraryChanged += (_, _) => changes++;

        Assert.True(await _library.ScanAsync());

        var song = Assert.Single(_library.Songs);
        Assert.Equal(7, song.Id);
        Assert.Equal("/sdcard/Music/Grupo - Tema.mp3", song.FilePath);
        Assert.Equal("Grupo - Tema", song.Title);
        Assert.Equal(string.Empty, song.Artist);
        Assert.Equal(string.Empty, song.AlbumArtist);
        Assert.Equal("Disco", song.Album);
        Assert.Equal(string.Empty, song.Composer);
        Assert.Equal(12, song.AlbumId);
        Assert.Equal(TimeSpan.FromSeconds(185), song.Duration);
        Assert.Equal(5, song.Track);
        Assert.Equal(1999, song.Year);
        Assert.Equal(1, changes);
        Assert.True(_library.HasScanned);
    }

    [Fact]
    public async Task Se_pide_todo_el_audio_solo_si_el_usuario_lo_ha_activado()
    {
        await _library.ScanAsync();
        _settings.IncludeAllAudio = true;
        await _library.ScanAsync();

        Assert.Equal([false, true], _store.Queries);
    }

    [Fact]
    public async Task Explorar_con_la_orden_cancelada_no_cambia_nada()
    {
        _store.Add(1, "Uno");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _library.ScanAsync(cts.Token));
        Assert.False(_library.HasScanned);
    }

    [Fact]
    public async Task La_correccion_del_usuario_manda_sobre_el_indice()
    {
        _store.Add(1, "Titulo malo", "Grupo malo");
        _tags.Save(1, new SongTags("Titulo bueno", "Grupo bueno", "", "", "", 0, 0));

        await _library.ScanAsync();

        Assert.Equal("Titulo bueno", _library.Songs[0].Title);
        Assert.Equal("Grupo bueno", Assert.Single(_library.Artists).Name);
    }

    [Fact]
    public async Task Los_grupos_llevan_la_foto_puesta_a_mano_o_la_descargada()
    {
        _store.Add(1, "Uno", "Puesta");
        _store.Add(2, "Dos", "Descargada");
        _store.Add(3, "Tres", "Sin foto");
        _customArt.Artists["Puesta"] = "/art/puesta.jpg";
        _artistInfo.Cached["Puesta"] = "/cache/puesta.jpg";
        _artistInfo.Cached["Descargada"] = "/cache/descargada.jpg";

        await _library.ScanAsync();

        Assert.Equal("/art/puesta.jpg", _library.FindArtist("puesta")!.ImagePath);
        Assert.Equal("/cache/descargada.jpg", _library.FindArtist("DESCARGADA")!.ImagePath);
        Assert.Null(_library.FindArtist("Sin foto")!.ImagePath);
        Assert.Null(_library.FindArtist("Nadie"));
    }

    [Fact]
    public async Task Buscar_por_identificador_respeta_el_orden_y_salta_los_que_no_estan()
    {
        _store.Add(1, "Uno");
        _store.Add(2, "Dos");
        _store.Add(3, "Tres");
        await _library.ScanAsync();

        Assert.Equal("Dos", _library.FindById(2)!.Title);
        Assert.Null(_library.FindById(99));
        Assert.Equal([3, 1], _library.FindByIds([3, 99, 1]).Select(s => s.Id));
    }

    [Fact]
    public void Direccion_de_la_caratula_solo_si_hay_album()
    {
        Assert.Equal("content://media/external/audio/albumart/12", _library.GetAlbumArtUri(Songs.Make(1, albumId: 12)));
        Assert.Null(_library.GetAlbumArtUri(Songs.Make(1)));
    }

    [Fact]
    public void Rutas_de_las_imagenes_puestas_a_mano()
    {
        _customArt.Songs[5] = "/art/5.jpg";
        _customArt.Artists["Grupo"] = "/art/grupo.jpg";

        Assert.Equal("/art/5.jpg", _library.GetCustomArtPath(Songs.Make(5)));
        Assert.Null(_library.GetCustomArtPath(Songs.Make(6)));
        Assert.Equal("/art/grupo.jpg", _library.GetCustomArtPath(new ArtistGroup { Name = "grupo", Songs = [] }));
    }

    [Fact]
    public async Task La_caratula_se_comprueba_en_segundo_plano_una_vez_por_album_hasta_volver_a_explorar()
    {
        _store.AlbumsWithArt.Add(12);
        var a = Songs.Make(1, albumId: 12);
        var b = Songs.Make(2, albumId: 12);
        var sinArte = Songs.Make(3, albumId: 13);
        var avisos = 0;
        _library.AlbumArtChanged += (_, _) => Interlocked.Increment(ref avisos);

        // Sin comprobar todavia: no se bloquea al que pinta (el hilo de la interfaz), sale sin
        // caratula y se comprueba aparte.
        Assert.Null(_library.GetAlbumArt(a));
        Assert.Null(_library.GetAlbumArt(sinArte));
        await _library.AlbumArtWork;
        Assert.True(avisos >= 1);

        var first = _library.GetAlbumArt(a);
        var second = _library.GetAlbumArt(b);

        Assert.IsType<StreamImageSource>(first);
        Assert.NotSame(first, second);
        Assert.Null(_library.GetAlbumArt(sinArte));
        Assert.Null(_library.GetAlbumArt(sinArte));
        Assert.Null(_library.GetAlbumArt(Songs.Make(4)));
        await _library.AlbumArtWork;
        Assert.Equal([12, 13], _store.ArtChecks.Order());

        // El flujo se abre al pintar, con la caratula del album.
        var stream = await ((StreamImageSource)first!).Stream(CancellationToken.None);
        Assert.Equal(3, stream.Length);

        // Al explorar se olvida y se vuelven a comprobar en segundo plano los albumes de la biblioteca.
        _store.Add(1, "Uno", "Grupo", albumId: 12);
        await _library.ScanAsync();
        await _library.AlbumArtWork;
        Assert.IsType<StreamImageSource>(_library.GetAlbumArt(a));
        Assert.Equal(3, _store.ArtChecks.Count);
        Assert.Equal(12, _store.ArtChecks[^1]);
    }

    [Fact]
    public async Task Pasado_el_tope_de_caratulas_no_se_comprueba_nada_mas()
    {
        for (var album = 1; album <= MusicLibraryService.MaxCachedAlbumArt; album++)
            _library.GetAlbumArt(Songs.Make(album, albumId: album));
        await _library.AlbumArtWork;
        Assert.Equal(MusicLibraryService.MaxCachedAlbumArt, _store.ArtChecks.Count);

        // Uno nuevo ya no se comprueba: se intenta pintar y, si no hay, queda en blanco.
        Assert.IsType<StreamImageSource>(_library.GetAlbumArt(Songs.Make(99_999, albumId: 99_999)));
        await _library.AlbumArtWork;
        Assert.Equal(MusicLibraryService.MaxCachedAlbumArt, _store.ArtChecks.Count);
    }

    [Fact]
    public void La_imagen_puesta_a_mano_manda_sobre_la_del_album()
    {
        _store.AlbumsWithArt.Add(12);
        _customArt.Songs[1] = "/art/1.jpg";

        var art = Assert.IsType<FileImageSource>(_library.GetAlbumArt(Songs.Make(1, albumId: 12)));

        Assert.Equal("/art/1.jpg", art.File);
        Assert.Empty(_store.ArtChecks);
    }

    [Fact]
    public async Task La_imagen_del_grupo_es_su_foto_o_la_primera_caratula_de_sus_canciones()
    {
        _store.AlbumsWithArt.Add(20);
        _store.Add(1, "Uno", "Con caratula", albumId: 0);
        _store.Add(2, "Dos", "Con caratula", albumId: 20);
        _store.Add(3, "Tres", "Sin nada");
        _store.Add(4, "Cuatro", "Con foto");
        _artistInfo.Cached["Con foto"] = "/cache/foto.jpg";
        await _library.ScanAsync();

        Assert.IsType<StreamImageSource>(_library.GetArtistArt(_library.FindArtist("Con caratula")!));
        Assert.Null(_library.GetArtistArt(_library.FindArtist("Sin nada")!));
        Assert.Equal("/cache/foto.jpg", Assert.IsType<FileImageSource>(_library.GetArtistArt(_library.FindArtist("Con foto")!)).File);

        // Una cancion sin caratula se pinta con la de su grupo; sin grupo, nada.
        Assert.IsType<StreamImageSource>(_library.GetArtworkOrArtistArt(_library.FindById(1)!));
        Assert.IsType<FileImageSource>(_library.GetArtworkOrArtistArt(_library.FindById(4)!));
        Assert.Null(_library.GetArtworkOrArtistArt(Songs.Make(50, "Suelta")));
        Assert.Null(_library.GetArtworkOrArtistArt(Songs.Make(51, "Huerfana", "Grupo que no existe")));
        Assert.IsType<StreamImageSource>(_library.GetArtworkOrArtistArt(_library.FindById(2)!));
    }

    [Theory]
    [InlineData(true, TagsOutcome.Saved)]
    [InlineData(false, TagsOutcome.SavedInAppOnly)]
    public async Task Corregir_etiquetas_guarda_en_la_app_siempre_y_en_el_sistema_si_deja(bool accepted, TagsOutcome expected)
    {
        _store.Add(1, "Malo", "Grupo");
        await _library.ScanAsync();
        _store.UpdateAccepted = accepted;
        var tags = new SongTags("Bueno", "Grupo", "", "Disco", "", 3, 2001);

        Assert.Equal(expected, await _library.UpdateTagsAsync(_library.Songs[0], tags));

        Assert.Equal((1L, tags), Assert.Single(_store.Updates));
        Assert.Equal(tags, _tags.Find(1));
        Assert.Equal("Bueno", _library.Songs[0].Title);
        Assert.Equal(3, _library.Songs[0].Track);
    }

    [Fact]
    public async Task Deshacer_la_correccion_vuelve_a_lo_que_dice_el_indice()
    {
        _store.Add(1, "Del indice");
        _tags.Save(1, new SongTags("Corregido", "", "", "", "", 0, 0));
        await _library.ScanAsync();
        Assert.Equal("Corregido", _library.Songs[0].Title);

        await _library.ResetTagsAsync(_library.Songs[0]);

        Assert.Null(_tags.Find(1));
        Assert.Equal("Del indice", _library.Songs[0].Title);
    }

    [Fact]
    public async Task Borrar_quita_la_cancion_y_su_correccion()
    {
        _store.Add(1, "Uno");
        _store.Add(2, "Dos");
        _tags.Save(1, new SongTags("Uno bis", "", "", "", "", 0, 0));
        await _library.ScanAsync();

        Assert.Equal(DeleteOutcome.Deleted, await _library.DeleteAsync(_library.FindById(1)!));

        Assert.Equal([1L], Assert.Single(_store.Deletes));
        Assert.Null(_tags.Find(1));
        Assert.Equal([2L], _library.Songs.Select(s => s.Id));
    }

    [Fact]
    public async Task Borrar_cancelado_o_fallido_no_toca_nada()
    {
        _store.Add(1, "Uno");
        await _library.ScanAsync();
        var song = _library.Songs[0];

        _store.DeleteResult = DeleteOutcome.Cancelled;
        Assert.Equal(DeleteOutcome.Cancelled, await _library.DeleteAsync([song]));
        Assert.Single(_library.Songs);

        _store.DeleteThrows = new InvalidOperationException("Sin actividad");
        Assert.Equal(DeleteOutcome.Failed, await _library.DeleteAsync([song]));
        Assert.Single(_library.Songs);

        Assert.Equal(DeleteOutcome.Failed, await _library.DeleteAsync([]));
        Assert.Equal(2, _store.Deletes.Count);
    }
}

/// <summary>Los tres trabajos largos de Configuracion: reindexar, sacar caratulas y releer etiquetas.</summary>
public sealed class LibraryMaintenanceServiceTests : IDisposable
{
    private readonly TempAppData _data = new();
    private readonly FakeSettings _settings = new();
    private readonly FakeMediaStore _store = new();
    private readonly FakeMediaFiles _files = new();
    private readonly FakeCustomArt _customArt = new();
    private readonly SongTagsService _tags = new(NullLogger<SongTagsService>.Instance);
    private readonly MusicLibraryService _library;
    private readonly LibraryMaintenanceService _maintenance;

    public LibraryMaintenanceServiceTests()
    {
        _library = new MusicLibraryService(_store, _settings, new FakeAccess(), new FakeArtistInfo(), _customArt, _tags, NullLogger<MusicLibraryService>.Instance);
        _maintenance = new LibraryMaintenanceService(_library, _store, _files, _customArt, _tags,
            NullLogger<LibraryMaintenanceService>.Instance, TimeSpan.FromMilliseconds(200));
    }

    public void Dispose() => _data.Dispose();

    private sealed class Collect<T> : IProgress<T>
    {
        public List<T> Items { get; } = [];
        public void Report(T value) => Items.Add(value);
    }

    [Fact]
    public async Task Reindexar_recorre_cada_volumen_y_cuenta_las_canciones_nuevas()
    {
        _store.Add(1, "Ya estaba");
        _files.Roots.Add("/storage/1234-ABCD");
        _files.Scan = path =>
        {
            if (path == "/storage/1234-ABCD")
            {
                _store.Add(2, "De la tarjeta");
                _store.Add(3, "Otra de la tarjeta");
            }

            return Task.CompletedTask;
        };
        var progress = new Collect<string>();

        Assert.Equal(2, await _maintenance.RescanDeviceAsync(progress));

        Assert.Equal(["/storage/emulated/0", "/storage/1234-ABCD"], progress.Items);
        Assert.Equal(progress.Items, _files.Scanned);
        Assert.Equal(3, _library.Songs.Count);
        Assert.False(_maintenance.IsBusy);
    }

    [Fact]
    public async Task Un_volumen_que_no_contesta_no_cuelga_el_reindexado()
    {
        _files.Scan = _ => new TaskCompletionSource().Task;

        Assert.Equal(0, await _maintenance.RescanDeviceAsync());
        Assert.Single(_files.Scanned);
    }

    [Fact]
    public async Task No_se_lanzan_dos_trabajos_a_la_vez()
    {
        var gate = new TaskCompletionSource();
        _files.Scan = _ => gate.Task;

        var first = _maintenance.RescanDeviceAsync();
        Assert.True(_maintenance.IsBusy);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _maintenance.ExtractEmbeddedArtAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => _maintenance.RefreshTagsAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => _maintenance.RescanDeviceAsync());

        gate.SetResult();
        await first;
        Assert.False(_maintenance.IsBusy);
    }

    [Fact]
    public async Task Las_caratulas_salen_del_fichero_o_de_la_portada_de_su_carpeta()
    {
        _store.AlbumsWithArt.Add(50);
        _store.Add(1, "Con imagen dentro", path: "/m/a/1.mp3");
        _store.Add(2, "Portada de carpeta", path: "/m/b/2.mp3");
        _store.Add(3, "Misma carpeta", path: "/m/b/3.mp3");
        _store.Add(4, "Carpeta sin portada", path: "/m/c/4.mp3");
        _store.Add(5, "Ya tiene la del indice", path: "/m/d/5.mp3", albumId: 50);
        _store.Add(6, "Ya tiene una puesta", path: "/m/e/6.mp3");
        _store.Add(7, "Sin carpeta", path: "7.mp3");
        _customArt.Songs[6] = "/art/6.jpg";
        _files.Embedded[1] = [9, 9, 9];
        _files.Embedded[2] = [];
        _files.Images["/m/b"] = [("foto de la playa.jpg", 100), ("Cover.JPG", 101)];
        _files.Images["/m/c"] = [("otra.png", 200)];
        _files.ImageData[101] = [1, 2];
        var progress = new Collect<(int Done, int Total)>();

        Assert.Equal(3, await _maintenance.ExtractEmbeddedArtAsync(progress));

        Assert.Equal([1L, 2, 3], _customArt.SavedSongs);
        Assert.Equal([(1, 5), (2, 5), (3, 5), (4, 5), (5, 5)], progress.Items);
        // La portada de una carpeta se busca una sola vez para todas sus canciones.
        Assert.Equal(["/m/b", "/m/c"], _files.ImageQueries);
        Assert.False(_maintenance.IsBusy);
    }

    [Fact]
    public async Task Un_fichero_corrupto_no_para_el_recorrido_de_caratulas()
    {
        _store.Add(1, "Rota", path: "/m/a/1.mp3");
        _store.Add(2, "Buena", path: "/m/a/2.mp3");
        _files.Broken.Add(1);
        _files.Embedded[2] = [1];

        Assert.Equal(1, await _maintenance.ExtractEmbeddedArtAsync());
        Assert.Equal([2L], _customArt.SavedSongs);
    }

    [Fact]
    public async Task Sin_caratulas_nuevas_no_se_vuelve_a_explorar()
    {
        _store.Add(1, "Uno", path: "/m/a/1.mp3");
        _files.Images["/m/a"] = [("cover.jpg", 5)];

        Assert.Equal(0, await _maintenance.ExtractEmbeddedArtAsync());
        Assert.Single(_store.Queries);
    }

    [Fact]
    public async Task Releer_etiquetas_rellena_lo_vacio_y_respeta_lo_corregido()
    {
        _store.Add(1, "Tema", artist: "", album: "");
        _store.Add(2, "Corregida");
        _store.Add(3, "Igual que el fichero", artist: "Grupo");
        _store.Add(4, "Rota");
        _tags.Save(2, new SongTags("Corregida", "A mano", "", "", "", 0, 0));
        _files.Tags[1] = new FileTags("Otro titulo", " Grupo X ", "<unknown>", "Disco", "Autor", "3/12", null, "2024-05-01");
        _files.Tags[2] = new FileTags("Nada", "Nada", "", "", "", "", "", "");
        _files.Tags[3] = new FileTags("Igual que el fichero", "Grupo", null, null, null, null, null, null);
        _files.Broken.Add(4);
        var progress = new Collect<(int Done, int Total)>();

        Assert.Equal(1, await _maintenance.RefreshTagsAsync(progress));

        var completed = _tags.Find(1)!;
        Assert.Equal("Tema", completed.Title);
        Assert.Equal("Grupo X", completed.Artist);
        Assert.Equal("Disco", completed.Album);
        Assert.Equal("Autor", completed.Composer);
        Assert.Equal(3, completed.Track);
        Assert.Equal(2024, completed.Year);
        Assert.Equal("A mano", _tags.Find(2)!.Artist);
        Assert.Null(_tags.Find(3));
        Assert.Equal(3, progress.Items.Count);
        Assert.Equal("Grupo X", _library.FindById(1)!.Artist);
    }
}

/// <summary>La letra de la cancion: el .lrc de al lado, la etiqueta del fichero y la cache.</summary>
public sealed class LyricsServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mp-lyrics-" + Guid.NewGuid().ToString("N"));
    private readonly FakeMediaFiles _files = new();
    private readonly LyricsService _service;

    public LyricsServiceTests()
    {
        Directory.CreateDirectory(_folder);
        _service = new LyricsService(_files, NullLogger<LyricsService>.Instance);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static byte[] Id3Lyrics(string text)
    {
        byte[] content = [0, (byte)'s', (byte)'p', (byte)'a', 0, .. Encoding.Latin1.GetBytes(text)];
        byte[] frame = [.. "USLT"u8.ToArray(), (byte)(content.Length >> 24), (byte)(content.Length >> 16), (byte)(content.Length >> 8), (byte)content.Length, 0, 0, .. content];
        var body = frame.Concat(new byte[16]).ToArray();
        var size = body.Length;
        return [(byte)'I', (byte)'D', (byte)'3', 3, 0, 0, (byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F), .. body];
    }

    [Fact]
    public async Task El_lrc_de_al_lado_manda_sobre_la_etiqueta()
    {
        var path = Path.Combine(_folder, "tema.mp3");
        File.WriteAllText(Path.ChangeExtension(path, ".lrc"), "[00:01.00]Primera\n[00:05.00]Segunda");
        var song = Songs.Make(1, "Tema", path: path);
        _files.Audio[1] = Id3Lyrics("De la etiqueta");

        var lyrics = await _service.GetAsync(song);

        Assert.True(lyrics.IsSynced);
        Assert.Equal(["Primera", "Segunda"], lyrics.Lines.Select(l => l.Text));
        Assert.Equal("tema.lrc", lyrics.Source);
        Assert.Equal(0, _files.AudioOpens);
    }

    [Fact]
    public async Task Sin_lrc_se_lee_la_etiqueta_de_la_cabecera_y_se_recuerda()
    {
        var song = Songs.Make(2, "Tema", path: Path.Combine(_folder, "sin-lrc.mp3"));
        // Una cancion grande: solo se lee la cabecera.
        _files.Audio[2] = [.. Id3Lyrics("Linea uno\nLinea dos"), .. new byte[LyricsService.MaxHeaderBytes + 100_000]];

        var lyrics = await _service.GetAsync(song);
        var again = await _service.GetAsync(song);

        Assert.Equal(["Linea uno", "Linea dos"], lyrics.Lines.Select(l => l.Text));
        Assert.Equal("etiqueta", lyrics.Source);
        Assert.Same(lyrics, again);
        Assert.Equal(1, _files.AudioOpens);
    }

    [Fact]
    public async Task Un_lrc_puesto_o_cambiado_con_la_app_abierta_se_lee_sin_reiniciar()
    {
        var path = Path.Combine(_folder, "nueva.mp3");
        var lrc = Path.ChangeExtension(path, ".lrc");
        var song = Songs.Make(7, "Nueva", path: path);
        _files.Audio[7] = new byte[64];

        // Primero sin letra: se recuerda mientras no aparezca el .lrc.
        Assert.False((await _service.GetAsync(song)).HasLyrics);
        Assert.False((await _service.GetAsync(song)).HasLyrics);
        Assert.Equal(1, _files.AudioOpens);

        // El usuario pone el .lrc al lado con la app abierta: la ficha ya lo ve.
        File.WriteAllText(lrc, "[00:01.00]Recien puesta");
        var puesta = await _service.GetAsync(song);
        Assert.Equal(["Recien puesta"], puesta.Lines.Select(l => l.Text));
        Assert.Same(puesta, await _service.GetAsync(song));

        // Lo cambia: se relee.
        File.WriteAllText(lrc, "[00:01.00]Corregida");
        File.SetLastWriteTimeUtc(lrc, File.GetLastWriteTimeUtc(lrc).AddMinutes(1));
        Assert.Equal(["Corregida"], (await _service.GetAsync(song)).Lines.Select(l => l.Text));

        // Lo quita: vuelve a la etiqueta (aqui, sin letra).
        File.Delete(lrc);
        Assert.False((await _service.GetAsync(song)).HasLyrics);
    }

    [Fact]
    public async Task Un_flac_se_lee_como_flac()
    {
        var song = Songs.Make(3, "Tema", path: Path.Combine(_folder, "tema.flac"));
        _files.Audio[3] = Id3Lyrics("No es un FLAC");

        var lyrics = await _service.GetAsync(song);

        Assert.False(lyrics.HasLyrics);
        Assert.Equal(1, _files.AudioOpens);
    }

    [Fact]
    public async Task Sin_fichero_legible_no_hay_letra_y_no_falla()
    {
        Assert.Same(Lyrics.Empty, await _service.GetAsync(Songs.Make(4, "Sin ruta")));

        _files.Broken.Add(5);
        Assert.Same(Lyrics.Empty, await _service.GetAsync(Songs.Make(5, "Sin permiso", path: Path.Combine(_folder, "x.mp3"))));

        // Una ruta con caracteres que no valen en un nombre de fichero no tira la lectura del .lrc.
        Assert.False((await _service.GetAsync(Songs.Make(6, "Rara", path: "\0/raro.mp3"))).HasLyrics);
    }
}

/// <summary>Las imagenes que se le dan al coche: copias en la cache y direcciones compartidas.</summary>
public sealed class CarArtTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mp-carart-" + Guid.NewGuid().ToString("N"));
    private readonly string _cache;
    private readonly List<(long SongId, string Path)> _rendered = [];
    private readonly HashSet<long> _albumsWithArt = [];
    private readonly FakeCustomArt _customArt = new();
    private readonly FakeMediaStore _store = new();
    private readonly TempAppData _data = new();
    private readonly MusicLibraryService _library;
    private bool _shareThrows;
    private bool _renderThrows;
    private readonly CarArt<string> _art;

    public CarArtTests()
    {
        _cache = Path.Combine(_root, "cache", "auto-art");
        Directory.CreateDirectory(_root);
        _library = new MusicLibraryService(_store, new FakeSettings(), new FakeAccess(), new FakeArtistInfo(), _customArt,
            new SongTagsService(NullLogger<SongTagsService>.Instance), NullLogger<MusicLibraryService>.Instance);
        _art = new CarArt<string>(() => _cache,
            path => _shareThrows ? throw new ArgumentException("Fuera del proveedor") : "shared:" + Path.GetFileName(path),
            (song, path) =>
            {
                if (_renderThrows)
                    throw new IOException("Sin memoria para el mapa de bits");
                _rendered.Add((song.Id, path));
                if (!_albumsWithArt.Contains(song.AlbumId))
                    return false;
                File.WriteAllBytes(path, [1]);
                return true;
            },
            icon => "icon:" + icon);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        _data.Dispose();
    }

    private string Image(string name)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, [7, 7]);
        return path;
    }

    [Fact]
    public void Una_foto_se_copia_a_la_cache_y_se_comparte()
    {
        var foto = Image("grupo.jpg");

        Assert.Equal("shared:grupo.jpg", _art.ForImage(foto));
        Assert.True(File.Exists(Path.Combine(_cache, "grupo.jpg")));

        Assert.Null(_art.ForImage(null));
        Assert.Null(_art.ForImage(""));
        Assert.Null(_art.ForImage(Path.Combine(_root, "no-existe.jpg")));
    }

    [Fact]
    public void Una_foto_cambiada_se_vuelve_a_copiar()
    {
        var foto = Image("grupo.jpg");
        _art.ForImage(foto);
        var copia = Path.Combine(_cache, "grupo.jpg");
        File.SetLastWriteTimeUtc(copia, DateTime.UtcNow.AddDays(-1));
        File.WriteAllBytes(foto, [1, 2, 3, 4]);

        _art.ForImage(foto);

        Assert.Equal(4, new FileInfo(copia).Length);
    }

    [Fact]
    public void Si_no_se_puede_compartir_no_hay_imagen_y_no_falla()
    {
        _shareThrows = true;
        Assert.Null(_art.ForImage(Image("grupo.jpg")));

        _albumsWithArt.Add(9);
        Assert.Null(_art.AlbumArt(Songs.Make(1, albumId: 9), _library));
    }

    [Fact]
    public void La_caratula_del_album_se_prepara_una_vez_y_la_que_no_hay_se_recuerda()
    {
        _albumsWithArt.Add(9);
        var a = Songs.Make(1, albumId: 9);
        var b = Songs.Make(2, albumId: 9);
        var sin = Songs.Make(3, albumId: 10);

        Assert.Equal("shared:album-9.jpg", _art.AlbumArt(a, _library));
        Assert.Equal("shared:album-9.jpg", _art.AlbumArt(b, _library));
        Assert.Null(_art.AlbumArt(sin, _library));
        Assert.Null(_art.AlbumArt(sin, _library));
        Assert.Null(_art.AlbumArt(Songs.Make(4), _library));

        Assert.Equal([1L, 3], _rendered.Select(r => r.SongId));
    }

    [Fact]
    public void Un_fallo_al_preparar_la_caratula_deja_la_cancion_sin_imagen()
    {
        _renderThrows = true;
        Assert.Null(_art.AlbumArt(Songs.Make(1, albumId: 9), _library));
    }

    [Fact]
    public void La_imagen_puesta_a_mano_manda_sobre_la_del_album()
    {
        _albumsWithArt.Add(9);
        _customArt.Songs[1] = Image("propia.jpg");

        Assert.Equal("shared:propia.jpg", _art.AlbumArt(Songs.Make(1, albumId: 9), _library));
        Assert.Empty(_rendered);
    }

    [Fact]
    public async Task Cada_nodo_del_coche_lleva_su_imagen_o_un_icono_neutro()
    {
        _albumsWithArt.Add(9);
        _store.Add(1, "Con caratula", "Grupo A", albumId: 9);
        _store.Add(2, "Sin caratula", "Grupo B");
        _store.Add(3, "Suelta");
        await _library.ScanAsync();
        _library.FindArtist("Grupo B")!.ImagePath = Image("b.jpg");
        var a = _library.FindArtist("Grupo A")!;
        var b = _library.FindArtist("Grupo B")!;
        var conCaratula = _library.FindById(1)!;
        var sinCaratula = _library.FindById(2)!;
        var suelta = _library.FindById(3)!;

        Assert.Equal("icon:FavoriteOn", _art.ForNode(new BrowseNode("f", "F", null, false, BrowseIcon.Favorites), _library));
        Assert.Equal("shared:b.jpg", _art.ForNode(new BrowseNode("a", "B", null, false, BrowseIcon.Artist, b, b.Songs), _library));
        Assert.Equal("shared:album-9.jpg", _art.ForNode(new BrowseNode("a", "A", null, false, BrowseIcon.Artist, a, a.Songs), _library));
        Assert.Equal("icon:Artist", _art.ForNode(new BrowseNode("a", "?", null, false, BrowseIcon.Artist), _library));
        Assert.Equal("shared:album-9.jpg", _art.ForNode(new BrowseNode("p", "P", null, false, BrowseIcon.Playlist, Songs: [sinCaratula, conCaratula]), _library));
        Assert.Equal("icon:Playlist", _art.ForNode(new BrowseNode("p", "P", null, false, BrowseIcon.Playlist, Songs: [suelta]), _library));
        Assert.Equal("shared:album-9.jpg", _art.ForNode(new BrowseNode("s", "S", null, true, BrowseIcon.Song, Song: conCaratula), _library));
        Assert.Equal("shared:b.jpg", _art.ForNode(new BrowseNode("s", "S", null, true, BrowseIcon.Song, Song: sinCaratula), _library));
        Assert.Equal("icon:Song", _art.ForNode(new BrowseNode("s", "S", null, true, BrowseIcon.Song, Song: suelta), _library));
        Assert.Null(_art.ForNode(new BrowseNode("n", "N", null, false, BrowseIcon.None), _library));

        Assert.Equal("shared:b.jpg", _art.ForSong(sinCaratula, _library));
        Assert.Null(_art.ForSong(suelta, _library));
        Assert.Null(_art.GroupImage(Songs.Make(9, "Huerfana", "Nadie"), _library));
    }
}
