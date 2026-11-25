using MusicPlayer.Models;
using MusicPlayer.Services;

namespace MusicPlayer.Tests;

/// <summary>
/// El indice de medios del sistema, en memoria. Las filas van tal y como las daria Android (con
/// <c>&lt;unknown&gt;</c>, nulos y pistas DDD) para probar que la biblioteca las limpia.
/// </summary>
public sealed class FakeMediaStore : IMediaStore
{
    public List<MediaRow> Rows { get; } = [];
    public HashSet<long> AlbumsWithArt { get; } = [];
    public List<bool> Queries { get; } = [];
    public List<long> ArtChecks { get; } = [];
    public List<(long SongId, SongTags Tags)> Updates { get; } = [];
    public List<IReadOnlyList<long>> Deletes { get; } = [];
    public bool UpdateAccepted { get; set; } = true;
    public DeleteOutcome DeleteResult { get; set; } = DeleteOutcome.Deleted;
    public Exception? DeleteThrows { get; set; }

    /// <summary>Añade una fila limpia para una cancion de prueba.</summary>
    public MediaRow Add(long id, string title, string artist = "", string album = "", long albumId = 0,
        string albumArtist = "", string composer = "", string? path = null, long durationMs = 200_000, long track = 0, long year = 0)
    {
        var row = new MediaRow(id, $"content://media/external/audio/media/{id}", path ?? $"/sdcard/Music/{id}.mp3",
            title, artist, albumArtist, album, albumId, composer, durationMs, track, year);
        Rows.Add(row);
        return row;
    }

    public IEnumerable<MediaRow> Query(bool includeAllAudio)
    {
        Queries.Add(includeAllAudio);
        return Rows.ToList();
    }

    public bool HasAlbumArt(long albumId)
    {
        ArtChecks.Add(albumId);
        return AlbumsWithArt.Contains(albumId);
    }

    public Stream? OpenAlbumArt(long albumId) => AlbumsWithArt.Contains(albumId) ? new MemoryStream([1, 2, 3]) : null;

    public Task<bool> TryUpdateTagsAsync(long songId, SongTags tags)
    {
        Updates.Add((songId, tags));
        return Task.FromResult(UpdateAccepted);
    }

    public Task<DeleteOutcome> DeleteAsync(IReadOnlyList<long> songIds)
    {
        Deletes.Add(songIds);
        if (DeleteThrows is not null)
            throw DeleteThrows;

        if (DeleteResult == DeleteOutcome.Deleted)
            Rows.RemoveAll(row => songIds.Contains(row.Id));

        return Task.FromResult(DeleteResult);
    }
}

/// <summary>Los ficheros del dispositivo, en memoria: imagenes, etiquetas y cabeceras por cancion.</summary>
public sealed class FakeMediaFiles : IMediaFiles
{
    public List<string> Roots { get; } = ["/storage/emulated/0"];
    public List<string> Scanned { get; } = [];
    public Func<string, Task> Scan { get; set; } = _ => Task.CompletedTask;
    public Dictionary<long, byte[]> Embedded { get; } = [];
    public Dictionary<string, List<(string, long)>> Images { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ImageQueries { get; } = [];
    public Dictionary<long, byte[]> ImageData { get; } = [];
    public Dictionary<long, FileTags> Tags { get; } = [];
    public Dictionary<long, byte[]> Audio { get; } = [];
    public HashSet<long> Broken { get; } = [];
    public int AudioOpens { get; private set; }

    public IReadOnlyList<string> VolumeRoots() => Roots;

    public Task ScanPathAsync(string path)
    {
        Scanned.Add(path);
        return Scan(path);
    }

    public byte[]? ReadEmbeddedPicture(Song song)
    {
        if (Broken.Contains(song.Id))
            throw new IOException("Fichero corrupto");
        return Embedded.GetValueOrDefault(song.Id);
    }

    public IReadOnlyList<(string DisplayName, long Id)> ImagesUnder(string folder)
    {
        // En Windows Path.GetDirectoryName cambia las barras: se comparan como en Android.
        var key = folder.Replace('\\', '/');
        ImageQueries.Add(key);
        return Images.GetValueOrDefault(key) ?? [];
    }

    public Stream? OpenImage(long imageId) =>
        ImageData.TryGetValue(imageId, out var data) ? new MemoryStream(data) : null;

    public FileTags ReadTags(Song song)
    {
        if (Broken.Contains(song.Id))
            throw new IOException("Fichero corrupto");
        return Tags.GetValueOrDefault(song.Id) ?? new FileTags(null, null, null, null, null, null, null, null);
    }

    public Stream? OpenAudio(Song song)
    {
        AudioOpens++;
        if (Broken.Contains(song.Id))
            throw new IOException("Sin permiso");
        return Audio.TryGetValue(song.Id, out var data) ? new MemoryStream(data) : null;
    }
}

public sealed class FakeAccess : IMediaAccessService
{
    public bool Granted { get; set; } = true;
    public bool GrantOnRequest { get; set; } = true;
    public int Requests { get; private set; }
    public int SettingsOpened { get; private set; }

    public Task<bool> IsGrantedAsync() => Task.FromResult(Granted);

    public Task<bool> RequestAsync()
    {
        Requests++;
        Granted = GrantOnRequest;
        return Task.FromResult(Granted);
    }

    public void OpenSystemSettings() => SettingsOpened++;
}

public sealed class FakeToast : IToastService
{
    public List<string> Messages { get; } = [];
    public string? Last => Messages.LastOrDefault();
    public void Show(string message) => Messages.Add(message);
}

public sealed class FakeArtistInfo : IArtistInfoService
{
    private bool _enabled;

    /// <summary>Si se da, el interruptor lo decide (como el ajuste de busqueda en linea en la app).</summary>
    public Func<bool>? EnabledBy { get; set; }

    public bool IsEnabled { get => EnabledBy?.Invoke() ?? _enabled; set => _enabled = value; }
    public Dictionary<string, ArtistInfo> Info { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Cached { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(string Name, bool Force)> Requests { get; } = [];
    public int Cleared { get; private set; }

    public Task<ArtistInfo> GetAsync(string artistName, bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        Requests.Add((artistName, forceRefresh));
        return Task.FromResult(Info.GetValueOrDefault(artistName) ?? new ArtistInfo(null, null));
    }

    public string? GetCachedImagePath(string artistName) => Cached.GetValueOrDefault(artistName);

    public void ClearCache() => Cleared++;
}

public sealed class FakeCustomArt : ICustomArtService
{
    public Dictionary<string, string> Artists { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<long, string> Songs { get; } = [];
    public Dictionary<string, byte[]> Downloads { get; } = [];
    public List<long> SavedSongs { get; } = [];

    public string? ForArtist(string artistName) => Artists.GetValueOrDefault(artistName);

    public string? ForSong(long songId) => Songs.GetValueOrDefault(songId);

    public Task<string> SetArtistAsync(string artistName, Stream image, CancellationToken cancellationToken = default)
    {
        var path = $"/data/art/artist-{artistName}.jpg";
        Artists[artistName] = path;
        return Task.FromResult(path);
    }

    public Task<string> SetSongAsync(long songId, Stream image, CancellationToken cancellationToken = default)
    {
        using var copy = new MemoryStream();
        image.CopyTo(copy);
        var path = $"/data/art/song-{songId}.jpg";
        Songs[songId] = path;
        SavedSongs.Add(songId);
        return Task.FromResult(path);
    }

    public Task<byte[]> DownloadAsync(string url, CancellationToken cancellationToken = default) =>
        Downloads.TryGetValue(url, out var data)
            ? Task.FromResult(data)
            : throw new HttpRequestException("No es una imagen");

    public void ClearArtist(string artistName) => Artists.Remove(artistName);

    public void ClearSong(long songId) => Songs.Remove(songId);
}

public sealed class FakeLookup : ISongLookupService
{
    public bool IsEnabled { get; set; } = true;
    public SongLookupResult Result { get; set; } = SongLookupResult.None;
    public bool Cancel { get; set; }
    public List<SongTags> Requests { get; } = [];

    public Task<SongLookupResult> LookupAsync(SongTags tags, CancellationToken cancellationToken = default)
    {
        Requests.Add(tags);
        if (Cancel)
            throw new OperationCanceledException();
        return Task.FromResult(Result);
    }
}

public sealed class FakeLyrics : ILyricsService
{
    public Lyrics Result { get; set; } = Lyrics.Empty;
    public Task<Lyrics> GetAsync(Song song, CancellationToken cancellationToken = default) => Task.FromResult(Result);
}

public sealed class FakeMaintenance : ILibraryMaintenanceService
{
    public bool IsBusy { get; set; }
    public int Result { get; set; } = 3;
    public Exception? Throws { get; set; }
    public List<string> Calls { get; } = [];

    public Task<int> RescanDeviceAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        Calls.Add("rescan");
        progress?.Report("/storage/emulated/0");
        return Finish();
    }

    public Task<int> ExtractEmbeddedArtAsync(IProgress<(int Done, int Total)>? progress = null, CancellationToken cancellationToken = default)
    {
        Calls.Add("art");
        progress?.Report((1, 2));
        return Finish();
    }

    public Task<int> RefreshTagsAsync(IProgress<(int Done, int Total)>? progress = null, CancellationToken cancellationToken = default)
    {
        Calls.Add("tags");
        progress?.Report((2, 2));
        return Finish();
    }

    private Task<int> Finish() => Throws is not null ? Task.FromException<int>(Throws) : Task.FromResult(Result);
}

/// <summary>Reproduccion de mentira: apunta las ordenes y deja el estado que se le ponga.</summary>
public sealed class FakePlayback : IPlaybackService
{
    public event EventHandler? StateChanged;

    public Song? Current { get; set; }
    public IReadOnlyList<Song> Queue { get; set; } = [];
    public int QueueIndex { get; set; } = -1;
    public bool IsPlaying { get; set; }
    public TimeSpan Position { get; set; }
    public TimeSpan Duration { get; set; }
    public bool Shuffle { get; set; }
    public RepeatMode Repeat { get; set; }
    public List<string> Calls { get; } = [];
    public (IReadOnlyList<Song> Queue, int Index)? LastPlay { get; private set; }
    public (IReadOnlyList<Song> Queue, int Index)? LastPrepare { get; private set; }
    public TimeSpan? LastSeek { get; private set; }

    public void Play(IReadOnlyList<Song> queue, int index)
    {
        Calls.Add("play");
        LastPlay = (queue.ToList(), index);
        Queue = queue;
        QueueIndex = index;
        Current = queue[index];
    }

    public void Prepare(IReadOnlyList<Song> queue, int index)
    {
        Calls.Add("prepare");
        LastPrepare = (queue.ToList(), index);
    }

    public void TogglePlayPause() { Calls.Add("toggle"); IsPlaying = !IsPlaying; }
    public void Next() => Calls.Add("next");
    public void Previous() => Calls.Add("previous");
    public void SeekTo(TimeSpan position) { Calls.Add("seek"); LastSeek = position; }
    public void Stop() => Calls.Add("stop");
    public void Raise() => StateChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>El reproductor de Android, de mentira: apunta cada llamada en orden.</summary>
public sealed class FakeBackend : IPlayerBackend
{
    public List<string> Log { get; } = [];
    public bool HasPlayer { get; set; }
    public bool IsPlaying { get; set; }
    public TimeSpan Position { get; set; }
    public bool FocusGranted { get; set; } = true;
    public bool StartWorks { get; set; } = true;
    public bool SeekWorks { get; set; } = true;
    public HashSet<long> Unplayable { get; } = [];
    public float Volume { get; private set; } = 1f;
    public List<PlaybackSnapshot> States { get; } = [];
    public List<Song> Metadata { get; } = [];
    public List<string> ChildrenChanged { get; } = [];
    public PlaybackSnapshot? LastState => States.LastOrDefault();

    public bool Open(Song song)
    {
        HasPlayer = true;
        Log.Add($"open {song.Id}");
        return !Unplayable.Contains(song.Id);
    }

    public void Release()
    {
        if (HasPlayer)
            Log.Add("release");
        HasPlayer = false;
        IsPlaying = false;
    }

    public bool Start()
    {
        Log.Add("start");
        if (StartWorks && HasPlayer)
            IsPlaying = true;
        return StartWorks;
    }

    public void Pause()
    {
        Log.Add("pause");
        IsPlaying = false;
    }

    public bool Seek(TimeSpan position)
    {
        Log.Add($"seek {position.TotalSeconds}");
        if (SeekWorks)
            Position = position;
        return SeekWorks;
    }

    public void SetVolume(float volume) { Volume = volume; Log.Add($"volume {volume}"); }
    public bool RequestAudioFocus() { Log.Add("focus"); return FocusGranted; }
    public void AbandonAudioFocus() => Log.Add("abandon");
    public void EnterForeground() => Log.Add("foreground");
    public void LeaveForeground(bool removeNotification) => Log.Add(removeNotification ? "background remove" : "background");
    public void PublishMetadata(Song song) => Metadata.Add(song);
    public void PublishState(PlaybackSnapshot snapshot) => States.Add(snapshot);
    public void NotifyChildrenChanged(string parentId) => ChildrenChanged.Add(parentId);
    public void StopService() => Log.Add("stop service");
}

public sealed class FakeStarter : IMediaServiceStarter
{
    public int Starts { get; private set; }
    public void Start() => Starts++;
}

public static class Songs
{
    public static Song Make(long id, string title = "", string artist = "", string album = "", long albumId = 0,
        string albumArtist = "", string composer = "", string path = "", int seconds = 200, int track = 0, int year = 0) => new()
    {
        Id = id,
        ContentUri = $"content://media/external/audio/media/{id}",
        FilePath = path,
        Title = title,
        Artist = artist,
        Album = album,
        AlbumId = albumId,
        AlbumArtist = albumArtist,
        Composer = composer,
        Duration = TimeSpan.FromSeconds(seconds),
        Track = track,
        Year = year,
    };
}
