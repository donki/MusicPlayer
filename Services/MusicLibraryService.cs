using Microsoft.Extensions.Logging;
using MusicPlayer.Models;

namespace MusicPlayer.Services;

/// <inheritdoc cref="IMusicLibraryService"/>
/// <remarks>
/// Lee el indice de medios del sistema (MediaStore, a traves de <see cref="IMediaStore"/>) en vez de
/// recorrer el sistema de archivos: es lo unico que funciona con el almacenamiento con alcance de
/// Android moderno, ya trae las etiquetas leidas y no exige el permiso amplio de almacenamiento
/// (constitucion A.3). Aqui vive lo que se hace con cada fila; el cursor es de la plataforma.
/// </remarks>
public sealed class MusicLibraryService : IMusicLibraryService
{
    private readonly IMediaStore _store;
    private readonly ISettingsService _settings;
    private readonly IMediaAccessService _access;
    private readonly IArtistInfoService _artistInfo;
    private readonly ICustomArtService _customArt;
    private readonly ISongTagsService _tags;
    private readonly ILogger<MusicLibraryService> _logger;

    /// <summary>
    /// Tope de albumes cuya caratula se recuerda. Pasado el tope no se comprueba nada mas: el resto
    /// se pinta con la caratula si la hay y en blanco si no.
    /// </summary>
    public const int MaxCachedAlbumArt = 5000;

    private readonly Lock _albumArtGate = new();
    private readonly Dictionary<long, bool> _albumHasArt = [];

    // Albumes por comprobar. Comprobar si un album tiene caratula es una llamada al proveedor de
    // medios que puede tardar segundos (en algunos moviles extrae la imagen del fichero): nunca se
    // hace en el hilo de la interfaz, que es desde donde se piden las caratulas. Hacerlo ahi dio
    // ANR «Input dispatching timed out» en produccion (2026.11.03.0).
    private readonly HashSet<long> _pendingArt = [];
    private bool _artWorkerRunning;
    private int _artGeneration;
    private Task _artWorker = Task.CompletedTask;

    private IReadOnlyList<Song> _songs = [];
    private IReadOnlyList<ArtistGroup> _artists = [];
    private Dictionary<long, Song> _byId = [];

    public MusicLibraryService(
        IMediaStore store,
        ISettingsService settings,
        IMediaAccessService access,
        IArtistInfoService artistInfo,
        ICustomArtService customArt,
        ISongTagsService tags,
        ILogger<MusicLibraryService> logger)
    {
        _store = store;
        _settings = settings;
        _access = access;
        _artistInfo = artistInfo;
        _customArt = customArt;
        _tags = tags;
        _logger = logger;
    }

    public event EventHandler? LibraryChanged;

    public event EventHandler? AlbumArtChanged;

    /// <summary>La comprobacion de caratulas en curso (para las pruebas).</summary>
    public Task AlbumArtWork
    {
        get
        {
            lock (_albumArtGate)
                return _artWorker;
        }
    }

    public IReadOnlyList<Song> Songs => _songs;

    public IReadOnlyList<ArtistGroup> Artists => _artists;

    public bool HasScanned { get; private set; }

    public async Task<bool> ScanAsync(CancellationToken cancellationToken = default)
    {
        if (!await _access.IsGrantedAsync().ConfigureAwait(false))
            return false;

        var songs = await Task.Run(() => Query(cancellationToken), cancellationToken).ConfigureAwait(false);

        // Un album puede haber ganado o perdido la caratula desde el ultimo recorrido.
        lock (_albumArtGate)
        {
            _artGeneration++;
            _albumHasArt.Clear();
            _pendingArt.Clear();
        }

        _songs = songs;
        _byId = songs.ToDictionary(song => song.Id);
        _artists = Group(songs);
        HasScanned = true;

        // Las caratulas se comprueban ya, en segundo plano, para que al pintar las filas esten
        // todas sabidas; al acabar se avisa con AlbumArtChanged.
        QueueArtChecks(songs.Select(song => song.AlbumId));

        LibraryChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void QueueArtChecks(IEnumerable<long> albumIds)
    {
        lock (_albumArtGate)
        {
            var added = false;
            foreach (var albumId in albumIds)
            {
                if (albumId > 0 && !_albumHasArt.ContainsKey(albumId) && _pendingArt.Add(albumId))
                    added = true;
            }

            if (!added || _artWorkerRunning)
                return;

            _artWorkerRunning = true;
            _artWorker = Task.Run(CheckPendingArt);
        }
    }

    private void CheckPendingArt()
    {
        var learned = false;
        while (true)
        {
            long albumId;
            int generation;
            lock (_albumArtGate)
            {
                if (_pendingArt.Count == 0 || _albumHasArt.Count >= MaxCachedAlbumArt)
                {
                    _pendingArt.Clear();
                    _artWorkerRunning = false;
                    break;
                }

                albumId = _pendingArt.First();
                generation = _artGeneration;
            }

            bool hasArt;
            try
            {
                hasArt = _store.HasAlbumArt(albumId);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not check the album art of album {AlbumId}.", albumId);
                hasArt = false;
            }

            lock (_albumArtGate)
            {
                // Si entre tanto se ha vuelto a explorar, este resultado es de antes: se descarta.
                if (generation != _artGeneration)
                    continue;

                _pendingArt.Remove(albumId);
                _albumHasArt[albumId] = hasArt;
                learned = true;
            }
        }

        if (learned)
            AlbumArtChanged?.Invoke(this, EventArgs.Empty);
    }

    public Song? FindById(long id) => _byId.GetValueOrDefault(id);

    public IReadOnlyList<Song> FindByIds(IEnumerable<long> ids)
    {
        var result = new List<Song>();
        foreach (var id in ids)
        {
            if (_byId.TryGetValue(id, out var song))
                result.Add(song);
        }

        return result;
    }

    public ArtistGroup? FindArtist(string name) =>
        _artists.FirstOrDefault(artist => string.Equals(artist.Name, name, StringComparison.CurrentCultureIgnoreCase));

    public string? GetAlbumArtUri(Song song) =>
        song.AlbumId > 0 ? $"content://media/external/audio/albumart/{song.AlbumId}" : null;

    public string? GetCustomArtPath(Song song) => _customArt.ForSong(song.Id);

    public string? GetCustomArtPath(ArtistGroup artist) => _customArt.ForArtist(artist.Name);

    /// <summary>
    /// Caratula del album. MAUI no sabe abrir una URI <c>content://</c>, asi que se le da un
    /// origen de flujo que la resuelve por el proveedor de contenidos. Se cachea por album solo si
    /// tiene caratula o no, para no volver a intentar abrir lo que no existe cada vez que la lista
    /// se desplaza; el origen se crea nuevo en cada llamada porque MAUI cancela la carga en curso
    /// de un origen cuando otra imagen empieza a cargarlo, y las filas del mismo album, la tarjeta
    /// del grupo y el minirreproductor se quedaban vacias al compartirlo. Nunca consulta al
    /// proveedor de medios aqui (se llama desde el hilo de la interfaz): un album todavia sin
    /// comprobar sale sin caratula y se avisa con <see cref="AlbumArtChanged"/> al saberlo.
    /// </summary>
    public ImageSource? GetAlbumArt(Song song)
    {
        // Puesta a mano: manda sobre la del album, que puede no decir nada en un recopilatorio.
        if (_customArt.ForSong(song.Id) is { } propia)
            return ImageSource.FromFile(propia);

        if (song.AlbumId <= 0)
            return null;

        var albumId = song.AlbumId;

        bool hasArt;
        bool known;
        lock (_albumArtGate)
            known = _albumHasArt.TryGetValue(albumId, out hasArt);

        if (!known)
        {
            bool full;
            lock (_albumArtGate)
                full = _albumHasArt.Count >= MaxCachedAlbumArt;

            if (!full)
            {
                QueueArtChecks([albumId]);
                return null;
            }

            // Pasado el tope no se comprueba: se intenta pintar y, si no hay, queda en blanco.
            hasArt = true;
        }

        // MAUI abre el flujo en segundo plano, no en el hilo de la interfaz.
        return hasArt ? ImageSource.FromStream(() => _store.OpenAlbumArt(albumId)) : null;
    }

    public async Task<TagsOutcome> UpdateTagsAsync(Song song, SongTags tags)
    {
        // Primero la correccion propia: es la que hace que la busqueda y la agrupacion acierten, y
        // la unica que sobrevive a un reindexado del sistema.
        _tags.Save(song.Id, tags);

        var inSystem = await _store.TryUpdateTagsAsync(song.Id, tags).ConfigureAwait(false);
        await ScanAsync().ConfigureAwait(false);

        return inSystem ? TagsOutcome.Saved : TagsOutcome.SavedInAppOnly;
    }

    public async Task ResetTagsAsync(Song song)
    {
        _tags.Forget([song.Id]);
        await ScanAsync().ConfigureAwait(false);
    }

    public Task<DeleteOutcome> DeleteAsync(Song song) => DeleteAsync([song]);

    public ImageSource? GetArtistArt(ArtistGroup artist)
    {
        if (artist.ImagePath is not null)
            return ImageSource.FromFile(artist.ImagePath);

        // Se para en la primera que tenga caratula: el resultado esta cacheado por album, asi que
        // recorrer un grupo entero sin ninguna solo cuesta caro la primera vez.
        foreach (var song in artist.Songs)
        {
            if (GetAlbumArt(song) is { } art)
                return art;
        }

        return null;
    }

    public ImageSource? GetArtworkOrArtistArt(Song song)
    {
        if (GetAlbumArt(song) is { } own)
            return own;

        // Se busca por el nombre que se muestra, no por la etiqueta cruda: es el mismo con el que
        // se agrupa la biblioteca, asi que una cancion de un grupo renombrado sigue encontrandolo.
        var name = song.ResolveGroupName(preferComposer: false);
        if (name.Length == 0)
            return null;

        return FindArtist(name) is { } artist ? GetArtistArt(artist) : null;
    }

    public async Task<DeleteOutcome> DeleteAsync(IReadOnlyList<Song> songs)
    {
        if (songs.Count == 0)
            return DeleteOutcome.Failed;

        try
        {
            var outcome = await _store.DeleteAsync(songs.Select(song => song.Id).ToList()).ConfigureAwait(false);

            if (outcome == DeleteOutcome.Deleted)
            {
                _tags.Forget(songs.Select(song => song.Id).ToList());
                await ScanAsync().ConfigureAwait(false);
            }

            return outcome;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The {Count} selected songs could not be deleted.", songs.Count);
            return DeleteOutcome.Failed;
        }
    }

    // ==================================================================================
    //  Lectura del indice de medios
    // ==================================================================================

    private List<Song> Query(CancellationToken cancellationToken)
    {
        var songs = new List<Song>();

        foreach (var row in _store.Query(_settings.IncludeAllAudio))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (ToSong(row) is { } song)
                songs.Add(song);
        }

        return songs;
    }

    /// <summary>
    /// La cancion de una fila del indice, con la correccion del usuario ya aplicada, o <c>null</c>
    /// si la fila no vale (sin identificador o sin direccion con la que reproducirla).
    /// </summary>
    private Song? ToSong(MediaRow row)
    {
        if (row.Id <= 0)
            return null;

        var path = LibraryRules.CleanTag(row.Path);
        var title = LibraryRules.CleanTag(row.Title);
        if (title.Length == 0)
            title = Path.GetFileNameWithoutExtension(path);

        if (string.IsNullOrEmpty(row.ContentUri))
            return null;

        // La correccion del usuario manda sobre lo que diga el indice: es justo lo que se
        // pidio al editarla, y sin esto un reindexado la desharia.
        return _tags.Apply(new Song
        {
            Id = row.Id,
            ContentUri = row.ContentUri,
            FilePath = path,
            Title = title,
            Artist = LibraryRules.CleanTag(row.Artist),
            AlbumArtist = LibraryRules.CleanTag(row.AlbumArtist),
            Album = LibraryRules.CleanTag(row.Album),
            AlbumId = row.AlbumId,
            Composer = LibraryRules.CleanTag(row.Composer),
            Duration = TimeSpan.FromMilliseconds(row.DurationMs),
            // El numero de pista viene como DDD (disco * 1000 + pista) en discos multiples.
            Track = (int)(row.Track % 1000),
            Year = (int)row.Year,
        });
    }

    // ==================================================================================
    //  Agrupacion por grupo o compositor
    // ==================================================================================

    private List<ArtistGroup> Group(IReadOnlyList<Song> songs)
    {
        var groups = LibraryRules.Group(songs, _settings.PreferComposer);

        // La foto solo se pinta si ya estaba descargada: la rejilla no dispara consultas de red al
        // desplazarse. La puesta a mano manda sobre la descargada: es una decision del usuario y no
        // la puede pisar una busqueda posterior.
        foreach (var group in groups)
            group.ImagePath = _customArt.ForArtist(group.Name) ?? _artistInfo.GetCachedImagePath(group.Name);

        return groups;
    }
}
