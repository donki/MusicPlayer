using Microsoft.Extensions.Logging;
using MusicPlayer.Models;

namespace MusicPlayer.Services;

/// <inheritdoc cref="ILibraryMaintenanceService"/>
/// <remarks>
/// Lo que toca el dispositivo (volumenes, indexador, abrir cada fichero) va por
/// <see cref="IMediaFiles"/>; aqui se decide que canciones se miran, que se guarda y como se cuenta.
/// </remarks>
public sealed class LibraryMaintenanceService : ILibraryMaintenanceService
{
    /// <summary>Nombres con los que se suele guardar la caratula al lado de las canciones.</summary>
    public static readonly IReadOnlyList<string> FolderArtNames =
        ["cover", "folder", "front", "album", "albumart", "albumartsmall", "caratula", "portada"];

    /// <summary>Cuanto se espera como maximo a que el sistema termine de reindexar un volumen.</summary>
    private readonly TimeSpan _scanTimeout;

    private readonly IMusicLibraryService _library;
    private readonly IMediaStore _store;
    private readonly IMediaFiles _files;
    private readonly ICustomArtService _customArt;
    private readonly ISongTagsService _tags;
    private readonly ILogger<LibraryMaintenanceService> _logger;

    private int _busy;

    public LibraryMaintenanceService(
        IMusicLibraryService library,
        IMediaStore store,
        IMediaFiles files,
        ICustomArtService customArt,
        ISongTagsService tags,
        ILogger<LibraryMaintenanceService> logger)
        : this(library, store, files, customArt, tags, logger, TimeSpan.FromMinutes(5))
    {
    }

    /// <param name="scanTimeout">Tope de espera por volumen; las pruebas lo acortan.</param>
    public LibraryMaintenanceService(
        IMusicLibraryService library,
        IMediaStore store,
        IMediaFiles files,
        ICustomArtService customArt,
        ISongTagsService tags,
        ILogger<LibraryMaintenanceService> logger,
        TimeSpan scanTimeout)
    {
        _library = library;
        _store = store;
        _files = files;
        _customArt = customArt;
        _tags = tags;
        _logger = logger;
        _scanTimeout = scanTimeout;
    }

    public bool IsBusy => Volatile.Read(ref _busy) != 0;

    private void Enter()
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0)
            throw new InvalidOperationException("Ya hay un trabajo de biblioteca en marcha.");
    }

    private void Leave() => Volatile.Write(ref _busy, 0);

    // ==================================================================================
    //  Reindexar el telefono entero
    // ==================================================================================

    public async Task<int> RescanDeviceAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        Enter();

        try
        {
            if (!_library.HasScanned)
                await _library.ScanAsync(cancellationToken).ConfigureAwait(false);
            var before = _library.Songs.Count;

            // Se le pide al indexador del sistema que recorra cada volumen desde la raiz. Es el
            // que sabe leer ficheros que la aplicacion no puede ni ver (almacenamiento acotado):
            // nosotros solo le decimos por donde, y despues leemos lo que haya apuntado.
            foreach (var root in _files.VolumeRoots())
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(root);

                // El indexador no avisa si el volumen desaparece a mitad: se espera con tope.
                await Task.WhenAny(_files.ScanPathAsync(root), Task.Delay(_scanTimeout, cancellationToken)).ConfigureAwait(false);
            }

            await _library.ScanAsync(cancellationToken).ConfigureAwait(false);
            return Math.Max(0, _library.Songs.Count - before);
        }
        finally
        {
            Leave();
        }
    }

    // ==================================================================================
    //  Caratulas que llevan los ficheros
    // ==================================================================================

    public async Task<int> ExtractEmbeddedArtAsync(IProgress<(int Done, int Total)>? progress = null, CancellationToken cancellationToken = default)
    {
        Enter();

        try
        {
            if (!_library.HasScanned)
                await _library.ScanAsync(cancellationToken).ConfigureAwait(false);

            // Solo las que no tienen nada: ni caratula en el indice ni imagen puesta a mano.
            var pending = _library.Songs
                .Where(song => _customArt.ForSong(song.Id) is null && !HasSystemArt(song))
                .ToList();

            var found = 0;
            var done = 0;

            // Las caratulas de carpeta se resuelven una vez por carpeta: en un album de doce
            // pistas no tiene sentido buscar el cover.jpg doce veces.
            var folderArt = new Dictionary<string, long?>(StringComparer.OrdinalIgnoreCase);

            // Abrir cada fichero bloquea: fuera del hilo principal.
            await Task.Run(async () =>
            {
                foreach (var song in pending)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        if (await SaveEmbeddedAsync(song, cancellationToken).ConfigureAwait(false) ||
                            await SaveFolderArtAsync(song, folderArt, cancellationToken).ConfigureAwait(false))
                        {
                            found++;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Un fichero corrupto o inaccesible no para el recorrido.
                        _logger.LogWarning(ex, "No se pudo leer la caratula de {Title}.", song.Title);
                    }

                    progress?.Report((++done, pending.Count));
                }
            }, cancellationToken).ConfigureAwait(false);

            if (found > 0)
                await _library.ScanAsync(cancellationToken).ConfigureAwait(false);

            return found;
        }
        finally
        {
            Leave();
        }
    }

    private bool HasSystemArt(Song song) => song.AlbumId > 0 && _store.HasAlbumArt(song.AlbumId);

    private async Task<bool> SaveEmbeddedAsync(Song song, CancellationToken cancellationToken)
    {
        var picture = _files.ReadEmbeddedPicture(song);
        if (picture is null || picture.Length == 0)
            return false;

        using var stream = new MemoryStream(picture);
        await _customArt.SetSongAsync(song.Id, stream, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Busca en el indice de imagenes del sistema un cover.jpg (o parecido) en la carpeta de la
    /// cancion. Se pregunta al indice y no al disco porque el disco, con el almacenamiento
    /// acotado, no se puede recorrer; el indice si sabe que imagenes hay en cada carpeta.
    /// </summary>
    private async Task<bool> SaveFolderArtAsync(Song song, Dictionary<string, long?> cache, CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(song.FilePath);
        if (string.IsNullOrEmpty(folder))
            return false;

        if (!cache.TryGetValue(folder, out var image))
        {
            image = FindFolderArt(folder);
            cache[folder] = image;
        }

        if (image is not { } imageId)
            return false;

        using var input = _files.OpenImage(imageId);
        if (input is null)
            return false;

        await _customArt.SetSongAsync(song.Id, input, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// La imagen de portada de la carpeta. El indice devuelve tambien las de las subcarpetas; solo
    /// valen las que tienen uno de los nombres de <see cref="FolderArtNames"/>.
    /// </summary>
    private long? FindFolderArt(string folder)
    {
        foreach (var (name, id) in _files.ImagesUnder(folder))
        {
            var stem = Path.GetFileNameWithoutExtension(name ?? string.Empty);
            if (FolderArtNames.Contains(stem, StringComparer.OrdinalIgnoreCase))
                return id;
        }

        return null;
    }

    // ==================================================================================
    //  Releer etiquetas
    // ==================================================================================

    public async Task<int> RefreshTagsAsync(IProgress<(int Done, int Total)>? progress = null, CancellationToken cancellationToken = default)
    {
        Enter();

        try
        {
            if (!_library.HasScanned)
                await _library.ScanAsync(cancellationToken).ConfigureAwait(false);

            // Lo corregido a mano se respeta: solo se miran las canciones sin correccion.
            var pending = _library.Songs.Where(song => _tags.Find(song.Id) is null).ToList();
            var changed = 0;
            var done = 0;

            await Task.Run(() =>
            {
                foreach (var song in pending)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        if (CompleteFromFile(song))
                            changed++;
                    }
                    catch (IOException ex)
                    {
                        _logger.LogWarning(ex, "No se pudieron leer las etiquetas de {Title}.", song.Title);
                    }

                    progress?.Report((++done, pending.Count));
                }
            }, cancellationToken).ConfigureAwait(false);

            if (changed > 0)
                await _library.ScanAsync(cancellationToken).ConfigureAwait(false);

            return changed;
        }
        finally
        {
            Leave();
        }
    }

    /// <summary>
    /// Rellena con lo que diga el fichero cada campo que el indice dejo vacio. Si el indice ya
    /// tenia algo, se deja: el indice y el fichero suelen coincidir, y cuando no, no hay forma de
    /// saber cual de los dos esta bien.
    /// </summary>
    private bool CompleteFromFile(Song song)
    {
        var file = _files.ReadTags(song);

        var tags = LibraryRules.CompleteTags(song,
            LibraryRules.CleanTag(file.Title),
            LibraryRules.CleanTag(file.Artist),
            LibraryRules.CleanTag(file.AlbumArtist),
            LibraryRules.CleanTag(file.Album),
            LibraryRules.CleanTag(file.Composer),
            LibraryRules.ParseLeadingNumber(file.Track),
            LibraryRules.ParseLeadingNumber(file.Year) ?? LibraryRules.ParseLeadingNumber(file.Date));

        if (tags == SongTags.From(song))
            return false;

        _tags.Save(song.Id, tags);
        return true;
    }
}
