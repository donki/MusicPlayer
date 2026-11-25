using Microsoft.Extensions.Logging;
using MusicPlayer.Models;

namespace MusicPlayer.Services;

/// <summary>
/// Las imagenes que se le enseñan al coche, en ficheros que otra aplicacion pueda abrir.
/// </summary>
/// <remarks>
/// <para>Antes se pasaba un <c>file://</c> a la foto guardada. En el movil se veia —es la misma
/// aplicacion— y en el coche no: Android Auto corre en otro proceso y no puede leer un fichero
/// privado nuestro. Ahora se copian a una carpeta de la cache que el <c>FileProvider</c> de la
/// aplicacion tiene declarada y se sirven por el, con permiso de lectura para quien navega
/// (<typeparamref name="TUri"/> es la direccion de la plataforma; la da <c>share</c>).</para>
///
/// <para>La caratula del indice de medios tampoco la puede abrir el coche: desde Android 13 el
/// proveedor de medios exige el permiso de leer audio, y Android Auto no lo tiene. Nosotros si, asi
/// que la abrimos, la reducimos y la guardamos en la cache (<c>saveAlbumArt</c>).</para>
/// </remarks>
/// <typeparam name="TUri">La direccion que entiende el coche.</typeparam>
public sealed class CarArt<TUri> where TUri : class
{
    private readonly Func<string> _folder;
    private readonly Func<string, TUri?> _share;
    private readonly Func<Song, string, bool> _saveAlbumArt;
    private readonly Func<CarIcon, TUri?> _resource;
    private readonly ILogger? _logger;

    /// <summary>Albumes de los que ya se sabe que no tienen caratula, para no volver a abrirlos.</summary>
    private readonly HashSet<long> _albumesSinCaratula = [];

    /// <param name="folder">Carpeta de la cache donde van las copias (se crea si no existe).</param>
    /// <param name="share">Direccion compartida de un fichero de esa carpeta.</param>
    /// <param name="saveAlbumArt">Guarda en la ruta dada la caratula del album, reducida; <c>false</c> si no tiene.</param>
    /// <param name="resource">Icono propio de la aplicacion.</param>
    public CarArt(Func<string> folder, Func<string, TUri?> share, Func<Song, string, bool> saveAlbumArt,
        Func<CarIcon, TUri?> resource, ILogger? logger = null)
    {
        _folder = folder;
        _share = share;
        _saveAlbumArt = saveAlbumArt;
        _resource = resource;
        _logger = logger;
    }

    /// <summary>
    /// Imagen de un nodo del arbol. Como en el movil: su caratula, si no la foto del grupo, y si no
    /// un icono neutro (sin nada, el coche pinta un triangulo de aviso).
    /// </summary>
    public TUri? ForNode(BrowseNode node, IMusicLibraryService library) => node.Icon switch
    {
        BrowseIcon.Favorites => _resource(CarIcon.FavoriteOn),
        BrowseIcon.Artist => ForImage(node.Artist?.ImagePath)
            ?? FirstAlbumArt(node.Songs ?? [], library)
            ?? _resource(CarIcon.Artist),
        BrowseIcon.Playlist => FirstAlbumArt(node.Songs ?? [], library)
            ?? _resource(CarIcon.Playlist),
        BrowseIcon.Song => ForSong(node.Song!, library)
            ?? _resource(CarIcon.Song),
        _ => null,
    };

    /// <summary>La de la cancion que suena (metadatos): su caratula o, si no, la foto de su grupo.</summary>
    public TUri? ForSong(Song song, IMusicLibraryService library) =>
        AlbumArt(song, library) ?? GroupImage(song, library);

    /// <summary>Copia (si hace falta) una imagen guardada y devuelve su direccion compartida.</summary>
    public TUri? ForImage(string? imagePath)
    {
        if (string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath))
            return null;

        try
        {
            var copia = Path.Combine(Folder(), Path.GetFileName(imagePath));
            if (!File.Exists(copia) || File.GetLastWriteTimeUtc(copia) < File.GetLastWriteTimeUtc(imagePath))
                File.Copy(imagePath, copia, overwrite: true);

            return _share(copia);
        }
        catch (Exception ex)
        {
            // Sin imagen se ve el marcador generico, que es mucho mejor que quedarse sin lista.
            _logger?.LogWarning(ex, "No se pudo preparar la imagen de grupo para el coche.");
            return null;
        }
    }

    /// <summary>
    /// La caratula de una cancion. La imagen puesta a mano manda sobre la del album, igual que en el
    /// movil; la del album se prepara una vez y la comparten todas sus canciones.
    /// </summary>
    public TUri? AlbumArt(Song song, IMusicLibraryService library)
    {
        if (library.GetCustomArtPath(song) is { } propia)
            return ForImage(propia);

        if (song.AlbumId <= 0)
            return null;

        lock (_albumesSinCaratula)
        {
            if (_albumesSinCaratula.Contains(song.AlbumId))
                return null;
        }

        try
        {
            var copia = Path.Combine(Folder(), $"album-{song.AlbumId}.jpg");
            if (!File.Exists(copia) && !_saveAlbumArt(song, copia))
            {
                lock (_albumesSinCaratula)
                    _albumesSinCaratula.Add(song.AlbumId);
                return null;
            }

            return _share(copia);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "No se pudo preparar la caratula del album {AlbumId} para el coche.", song.AlbumId);
            return null;
        }
    }

    /// <summary>La caratula de la primera cancion que tenga una, o <c>null</c>.</summary>
    public TUri? FirstAlbumArt(IEnumerable<Song> songs, IMusicLibraryService library)
    {
        foreach (var song in songs)
        {
            if (AlbumArt(song, library) is { } art)
                return art;
        }

        return null;
    }

    /// <summary>La foto del grupo de la cancion, si el grupo tiene una puesta o descargada.</summary>
    public TUri? GroupImage(Song song, IMusicLibraryService library)
    {
        var name = song.ResolveGroupName(preferComposer: false);
        return name.Length > 0 ? ForImage(library.FindArtist(name)?.ImagePath) : null;
    }

    private string Folder()
    {
        var carpeta = _folder();
        Directory.CreateDirectory(carpeta);
        return carpeta;
    }
}
