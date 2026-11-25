using Android.Content;
using Android.Database;
using Android.Provider;
using Microsoft.Extensions.Logging;
using MusicPlayer.Models;
using MusicPlayer.Services;
using AndroidUri = Android.Net.Uri;

namespace MusicPlayer.Platforms.Android;

/// <inheritdoc cref="IMediaStore"/>
/// <remarks>
/// Solo el cursor y las llamadas al proveedor de medios; lo que se hace con cada fila (limpiar los
/// textos, aplicar las correcciones, agrupar) esta en <see cref="MusicLibraryService"/>, que tiene
/// sus pruebas.
/// </remarks>
public sealed class AndroidMediaStore : IMediaStore
{
    /// <summary>Columnas presentes en todas las versiones de Android soportadas.</summary>
    private static readonly string[] BaseProjection =
    [
        "_id", "title", "artist", "album", "album_id", "composer", "duration", "track", "year", "_data",
    ];

    /// <summary>Solo pistas marcadas como musica: deja fuera tonos, notificaciones y grabaciones.</summary>
    private const string MusicOnlySelection = "is_music != 0";

    /// <summary>
    /// Todo el audio que no sea un tono: grabaciones, podcasts, audiolibros… de 30 segundos o mas,
    /// para dejar fuera los sonidos de notificacion que algunas apps guardan como audio.
    /// </summary>
    private const string AllAudioSelection =
        "is_ringtone = 0 AND is_notification = 0 AND is_alarm = 0 AND duration >= 30000";

    private const string TitleSortOrder = "title COLLATE NOCASE ASC";

    private readonly ILogger<AndroidMediaStore> _logger;

    public AndroidMediaStore(ILogger<AndroidMediaStore> logger) => _logger = logger;

    private static ContentResolver? Resolver => global::Android.App.Application.Context.ContentResolver;

    private static AndroidUri AlbumArtUri(long albumId) =>
        AndroidUri.Parse($"content://media/external/audio/albumart/{albumId}")!;

    public bool HasAlbumArt(long albumId)
    {
        try
        {
            using var stream = Resolver?.OpenInputStream(AlbumArtUri(albumId));
            return stream is not null;
        }
        catch (Exception ex) when (ex is Java.IO.FileNotFoundException or Java.Lang.SecurityException or Java.IO.IOException)
        {
            return false;
        }
    }

    public Stream? OpenAlbumArt(long albumId)
    {
        var uri = AlbumArtUri(albumId);
        try
        {
            return Resolver?.OpenInputStream(uri);
        }
        catch (Exception ex) when (ex is Java.IO.FileNotFoundException or Java.Lang.SecurityException or Java.IO.IOException)
        {
            _logger.LogDebug(ex, "The album art at {Uri} could not be opened.", uri);
            return null;
        }
    }

    /// <summary>
    /// Traslada la correccion al indice de medios para que la vean las demas aplicaciones. Desde
    /// Android 11 el fichero no es nuestro, asi que el sistema pide permiso de escritura al
    /// usuario; si lo niega no pasa nada grave: dentro de la aplicacion la correccion ya vale.
    /// </summary>
    public async Task<bool> TryUpdateTagsAsync(long songId, SongTags tags)
    {
        var resolver = Resolver;
        var collection = MediaStore.Audio.Media.ExternalContentUri;
        if (resolver is null || collection is null)
            return false;

        var uri = ContentUris.WithAppendedId(collection, songId);
        if (uri is null)
            return false;

        if (OperatingSystem.IsAndroidVersionAtLeast(30) && !await RequestWriteAccessAsync(resolver, uri).ConfigureAwait(false))
            return false;

        try
        {
            var values = new ContentValues();
            values.Put("title", tags.Title);
            values.Put("artist", tags.Artist);
            values.Put("album_artist", tags.AlbumArtist);
            values.Put("album", tags.Album);
            values.Put("composer", tags.Composer);
            values.Put("track", tags.Track);
            values.Put("year", tags.Year);

            return resolver.Update(uri, values, null, null) > 0;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The media index could not be updated for song {SongId}.", songId);
            return false;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
    private static async Task<bool> RequestWriteAccessAsync(ContentResolver resolver, AndroidUri uri)
    {
        var activity = MainActivity.Current;
        if (activity is null)
            return false;

        var request = MediaStore.CreateWriteRequest(resolver, new List<AndroidUri> { uri });
        if (request?.IntentSender is null)
            return false;

        return await activity.ConfirmSystemRequestAsync(request.IntentSender).ConfigureAwait(false);
    }

    public async Task<DeleteOutcome> DeleteAsync(IReadOnlyList<long> songIds)
    {
        var resolver = Resolver;
        if (resolver is null)
            return DeleteOutcome.Failed;

        var collection = MediaStore.Audio.Media.ExternalContentUri;
        if (collection is null)
            return DeleteOutcome.Failed;

        var uris = songIds
            .Select(id => ContentUris.WithAppendedId(collection, id))
            .OfType<AndroidUri>()
            .ToList();

        if (uris.Count == 0)
            return DeleteOutcome.Failed;

        return OperatingSystem.IsAndroidVersionAtLeast(30)
            ? await DeleteWithSystemConfirmationAsync(resolver, uris).ConfigureAwait(false)
            : DeleteDirectly(resolver, uris);
    }

    /// <summary>
    /// Android 11+: la confirmacion la pinta el sistema sobre la actividad. La aplicacion no puede
    /// borrar nada a espaldas del usuario, que es exactamente lo que queremos. El sistema admite
    /// varias URI en una sola peticion, asi que un lote se confirma de una vez.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
    private async Task<DeleteOutcome> DeleteWithSystemConfirmationAsync(ContentResolver resolver, IList<AndroidUri> uris)
    {
        var activity = MainActivity.Current;
        if (activity is null)
        {
            _logger.LogWarning("A delete was requested with no activity on screen; it was ignored.");
            return DeleteOutcome.Failed;
        }

        var request = MediaStore.CreateDeleteRequest(resolver, uris);
        if (request?.IntentSender is null)
            return DeleteOutcome.Failed;

        var confirmed = await activity.ConfirmSystemRequestAsync(request.IntentSender).ConfigureAwait(false);
        return confirmed ? DeleteOutcome.Deleted : DeleteOutcome.Cancelled;
    }

    /// <summary>
    /// Android 10 y anteriores: borrado directo, con el permiso de escritura del manifiesto. Se
    /// da por bueno si cae al menos una: el resto pueden ser pistas que ya no estaban.
    /// </summary>
    private static DeleteOutcome DeleteDirectly(ContentResolver resolver, IEnumerable<AndroidUri> uris) =>
        uris.Sum(uri => resolver.Delete(uri, null, null)) > 0 ? DeleteOutcome.Deleted : DeleteOutcome.Failed;

    // ==================================================================================
    //  Lectura del indice de medios
    // ==================================================================================

    public IEnumerable<MediaRow> Query(bool includeAllAudio)
    {
        var resolver = Resolver;
        var collection = MediaStore.Audio.Media.ExternalContentUri;
        if (resolver is null || collection is null)
            yield break;

        using var cursor = OpenCursor(resolver, collection, includeAllAudio ? AllAudioSelection : MusicOnlySelection);
        if (cursor is null)
            yield break;

        var idColumn = cursor.GetColumnIndex("_id");
        var titleColumn = cursor.GetColumnIndex("title");
        var artistColumn = cursor.GetColumnIndex("artist");
        var albumArtistColumn = cursor.GetColumnIndex("album_artist");
        var albumColumn = cursor.GetColumnIndex("album");
        var albumIdColumn = cursor.GetColumnIndex("album_id");
        var composerColumn = cursor.GetColumnIndex("composer");
        var durationColumn = cursor.GetColumnIndex("duration");
        var trackColumn = cursor.GetColumnIndex("track");
        var yearColumn = cursor.GetColumnIndex("year");
        var pathColumn = cursor.GetColumnIndex("_data");

        while (cursor.MoveToNext())
        {
            var id = ReadLong(cursor, idColumn);

            yield return new MediaRow(
                id,
                id > 0 ? ContentUris.WithAppendedId(collection, id)?.ToString() : null,
                ReadText(cursor, pathColumn),
                ReadText(cursor, titleColumn),
                ReadText(cursor, artistColumn),
                ReadText(cursor, albumArtistColumn),
                ReadText(cursor, albumColumn),
                ReadLong(cursor, albumIdColumn),
                ReadText(cursor, composerColumn),
                ReadLong(cursor, durationColumn),
                ReadLong(cursor, trackColumn),
                ReadLong(cursor, yearColumn));
        }
    }

    /// <summary>
    /// Abre el cursor con la columna de artista del album cuando la version de Android la
    /// garantiza, y sin ella en las anteriores: pedir una columna inexistente hace fallar la
    /// consulta entera, no solo esa columna.
    /// </summary>
    private ICursor? OpenCursor(ContentResolver resolver, AndroidUri collection, string selection)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            try
            {
                string[] extended = [.. BaseProjection, "album_artist"];
                return resolver.Query(collection, extended, selection, null, TitleSortOrder);
            }
            catch (Java.Lang.IllegalArgumentException ex)
            {
                _logger.LogWarning(ex, "This device does not expose the album_artist column; falling back.");
            }
        }

        return resolver.Query(collection, BaseProjection, selection, null, TitleSortOrder);
    }

    private static string? ReadText(ICursor cursor, int column) =>
        column < 0 || cursor.IsNull(column) ? null : cursor.GetString(column);

    private static long ReadLong(ICursor cursor, int column) =>
        column < 0 || cursor.IsNull(column) ? 0 : cursor.GetLong(column);
}
