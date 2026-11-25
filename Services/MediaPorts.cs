using MusicPlayer.Models;

namespace MusicPlayer.Services;

/// <summary>
/// Una fila del indice de medios del sistema tal y como sale, sin limpiar: los textos pueden venir
/// vacios, nulos o con el <c>&lt;unknown&gt;</c> con el que el indice rellena lo que no sabe.
/// </summary>
public sealed record MediaRow(
    long Id,
    string? ContentUri,
    string? Path,
    string? Title,
    string? Artist,
    string? AlbumArtist,
    string? Album,
    long AlbumId,
    string? Composer,
    long DurationMs,
    long Track,
    long Year);

/// <summary>
/// Lo unico de la biblioteca que es de Android: leer el indice de medios, abrir sus caratulas y
/// pedirle que cambie o borre. Todo lo que se hace con lo leido esta en <see cref="MusicLibraryService"/>.
/// </summary>
public interface IMediaStore
{
    /// <summary>
    /// Las pistas del indice. Con <paramref name="includeAllAudio"/>, todo el audio que no sea un tono;
    /// sin el, solo lo marcado como musica. Sin indice (o sin resolver) no devuelve nada.
    /// </summary>
    IEnumerable<MediaRow> Query(bool includeAllAudio);

    /// <summary>Si el album tiene caratula en el indice. Nunca lanza: sin caratula es lo normal.</summary>
    bool HasAlbumArt(long albumId);

    /// <summary>La caratula del album, o <c>null</c> si no se puede abrir.</summary>
    Stream? OpenAlbumArt(long albumId);

    /// <summary>
    /// Escribe las etiquetas en el indice para que las vean las demas aplicaciones. Devuelve si el
    /// sistema lo acepto (en Android 11+ pregunta al usuario). Nunca lanza.
    /// </summary>
    Task<bool> TryUpdateTagsAsync(long songId, SongTags tags);

    /// <summary>Borra las pistas del dispositivo; el sistema confirma con una sola pregunta.</summary>
    Task<DeleteOutcome> DeleteAsync(IReadOnlyList<long> songIds);
}

/// <summary>Las etiquetas que trae el propio fichero, sin limpiar.</summary>
public sealed record FileTags(
    string? Title,
    string? Artist,
    string? AlbumArtist,
    string? Album,
    string? Composer,
    string? Track,
    string? Year,
    string? Date);

/// <summary>
/// Acceso de Android a los ficheros de la biblioteca: volumenes, indexador, etiquetas e imagenes de
/// cada fichero. Los errores de lectura de la plataforma llegan como <see cref="IOException"/>.
/// </summary>
public interface IMediaFiles
{
    /// <summary>Raices de la memoria interna y de las tarjetas o discos montados.</summary>
    IReadOnlyList<string> VolumeRoots();

    /// <summary>Pide al indexador del sistema que recorra la ruta; termina cuando avisa.</summary>
    Task ScanPathAsync(string path);

    /// <summary>La imagen que lleva dentro el fichero, o <c>null</c>.</summary>
    byte[]? ReadEmbeddedPicture(Song song);

    /// <summary>Imagenes que el indice conoce bajo la carpeta (y sus subcarpetas): nombre e identificador.</summary>
    IReadOnlyList<(string DisplayName, long Id)> ImagesUnder(string folder);

    /// <summary>Abre una imagen del indice por su identificador.</summary>
    Stream? OpenImage(long imageId);

    /// <summary>Las etiquetas del propio fichero.</summary>
    FileTags ReadTags(Song song);

    /// <summary>El fichero de audio, para leerle la cabecera; <c>null</c> si no se puede abrir.</summary>
    Stream? OpenAudio(Song song);
}

/// <summary>Arranca el servicio de reproduccion de la plataforma (en Android, en primer plano).</summary>
public interface IMediaServiceStarter
{
    void Start();
}
