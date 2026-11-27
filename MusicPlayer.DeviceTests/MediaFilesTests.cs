using MusicPlayer.Models;
using MusicPlayer.Platforms.Android;
using MusicPlayer.Services;

namespace MusicPlayer.DeviceTests;

/// <summary><see cref="AndroidMediaFiles"/> con los MP3 de la biblioteca inventada.</summary>
[Collection(DeviceCollection.Name)]
public sealed class MediaFilesTests
{
    private static AndroidMediaFiles Files => (AndroidMediaFiles)Demo.Service<IMediaFiles>();

    /// <summary>Una cancion que no existe en el indice de medios.</summary>
    private static readonly Song Missing = new()
    {
        Id = 987_654_321,
        ContentUri = "content://media/external/audio/media/987654321",
        Title = "No existe",
    };

    [Fact]
    public void Las_raices_incluyen_la_memoria_interna()
    {
        Assert.Contains("/storage/emulated/0", Files.VolumeRoots());
    }

    [Fact]
    public async Task Escanear_un_fichero_de_la_biblioteca_termina()
    {
        var scan = Files.ScanPathAsync(Demo.Song("Morning Ferry").FilePath);
        Assert.Same(scan, await Task.WhenAny(scan, Task.Delay(TimeSpan.FromSeconds(30))));
    }

    [Fact]
    public void Las_etiquetas_y_la_caratula_salen_del_propio_fichero()
    {
        var ferry = Demo.Song("Morning Ferry");

        var tags = Files.ReadTags(ferry);
        Assert.Equal("Morning Ferry", tags.Title);
        Assert.Equal(Demo.Artist, tags.Artist);
        Assert.Equal(Demo.Album, tags.Album);

        var picture = Files.ReadEmbeddedPicture(ferry);
        Assert.NotNull(picture);
        Assert.Equal(0xFF, picture![0]); // JPEG
        Assert.Equal(0xD8, picture[1]);
    }

    [Fact]
    public void El_audio_se_abre_y_un_fichero_que_no_esta_da_IOException()
    {
        using (var audio = Files.OpenAudio(Demo.Song("Velvet Hours")))
        {
            Assert.NotNull(audio);
            var head = new byte[3];
            Assert.Equal(3, audio!.Read(head, 0, 3));
            Assert.Equal("ID3", System.Text.Encoding.ASCII.GetString(head));
        }

        Assert.Throws<IOException>(() => Files.OpenAudio(Missing));
        Assert.Throws<IOException>(() => Files.ReadTags(Missing));
        Assert.Throws<IOException>(() => Files.ReadEmbeddedPicture(Missing));
    }

    /// <summary>
    /// La caratula de carpeta: una imagen inventada (<c>cover.jpg</c>, que deja el script de la
    /// tanda en la carpeta Demo) se encuentra por la carpeta y se abre por su id.
    /// </summary>
    [Fact]
    public async Task Las_imagenes_de_la_carpeta_se_encuentran_y_se_abren()
    {
        var cover = Path.Combine(Demo.Folder, "cover.jpg");
        Assert.True(File.Exists(cover), $"Falta {cover}: lo copia el script de la tanda.");
        await Files.ScanPathAsync(cover);

        var images = Files.ImagesUnder(Demo.Folder);
        var (name, id) = Assert.Single(images, i => i.DisplayName == "cover.jpg");
        using (var stream = Files.OpenImage(id))
        {
            Assert.NotNull(stream);
            Assert.Equal(0xFF, stream!.ReadByte());
        }

        Assert.Empty(Files.ImagesUnder(Demo.Folder + "/no-existe"));
        Assert.Throws<IOException>(() => Files.OpenImage(987_654_321));
        Assert.Equal("cover.jpg", name);
    }
}
