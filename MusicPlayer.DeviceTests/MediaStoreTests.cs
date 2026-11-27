using MusicPlayer.Models;
using MusicPlayer.Platforms.Android;
using MusicPlayer.Services;

namespace MusicPlayer.DeviceTests;

/// <summary>
/// <see cref="AndroidMediaStore"/> contra el indice de medios real con la biblioteca inventada. Lo que
/// escribe (etiquetas, borrado) pasa siempre por la confirmacion del sistema, y aqui se cancela: no se
/// cambia ni se borra nada del dispositivo.
/// </summary>
[Collection(DeviceCollection.Name)]
public sealed class MediaStoreTests
{
    private static AndroidMediaStore Store => (AndroidMediaStore)Demo.Service<IMediaStore>();

    [Fact]
    public void Query_devuelve_las_canciones_de_la_biblioteca_inventada_con_sus_columnas()
    {
        var rows = Store.Query(includeAllAudio: false).Where(r => Demo.IsDemo(r.Path)).ToList();

        Assert.True(rows.Count >= 20, $"Solo {rows.Count} canciones en {Demo.Folder}: falta copiar la biblioteca inventada.");
        var ferry = Assert.Single(rows, r => r.Title == "Morning Ferry");
        Assert.Equal(Demo.Artist, ferry.Artist);
        Assert.Equal(Demo.Album, ferry.Album);
        Assert.True(ferry.Id > 0);
        Assert.True(ferry.AlbumId > 0);
        Assert.InRange(ferry.DurationMs, 200_000, 230_000);
        Assert.True(ferry.Year is 0 or 2021); // el indice de la tablet no rellena el año de estos MP3
        Assert.StartsWith("content://media/external/audio/media/", ferry.ContentUri);

        // Con todo el audio salen las mismas (todas pasan de 30 s y no son tonos).
        var all = Store.Query(includeAllAudio: true).Where(r => Demo.IsDemo(r.Path)).Select(r => r.Id).ToHashSet();
        Assert.Superset(rows.Select(r => r.Id).ToHashSet(), all);
    }

    [Fact]
    public void Las_caratulas_del_disco_se_leen_y_un_disco_sin_caratula_no_falla()
    {
        var ferry = Demo.Song("Morning Ferry");

        Assert.True(Store.HasAlbumArt(ferry.AlbumId));
        using (var art = Store.OpenAlbumArt(ferry.AlbumId))
        {
            Assert.NotNull(art);
            Assert.True(art!.ReadByte() >= 0);
        }

        Assert.False(Store.HasAlbumArt(987_654_321));
        Assert.Null(Store.OpenAlbumArt(987_654_321));
    }

    [Fact]
    public async Task Borrar_sin_canciones_falla_y_con_canciones_pide_confirmacion_que_se_cancela()
    {
        Assert.Equal(DeleteOutcome.Failed, await Store.DeleteAsync([]));

        var ferry = Demo.Song("Morning Ferry");
        var outcome = await SystemDialog.CancelAsync(() => Store.DeleteAsync([ferry.Id]));

        Assert.Equal(DeleteOutcome.Cancelled, outcome);
        Assert.Contains(Store.Query(false), r => r.Id == ferry.Id); // sigue ahi
    }

    [Fact]
    public async Task Cambiar_etiquetas_pide_permiso_y_si_se_cancela_no_cambia_nada()
    {
        var ferry = Demo.Song("Salt on the Window");
        var tags = new SongTags(ferry.Title + " (prueba)", ferry.Artist, ferry.AlbumArtist, ferry.Album, ferry.Composer, ferry.Track, ferry.Year);

        var updated = await SystemDialog.CancelAsync(() => Store.TryUpdateTagsAsync(ferry.Id, tags));

        Assert.False(updated);
        Assert.Contains(Store.Query(false), r => r.Id == ferry.Id && r.Title == ferry.Title);
    }
}
