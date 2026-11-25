using MusicPlayer.Models;

namespace MusicPlayer.Services;

/// <inheritdoc cref="IPlaybackService"/>
/// <remarks>
/// Puente entre la interfaz y el motor del servicio de medios (<see cref="PlaybackEngine"/>). No
/// reproduce nada por su cuenta: todo pasa por el servicio, que es el mismo que atiende a Android
/// Auto. Asi no hay dos reproductores que puedan discrepar sobre que esta sonando.
/// </remarks>
public sealed class PlaybackService : IPlaybackService
{
    private readonly ISettingsService _settings;
    private readonly IMediaServiceStarter _starter;
    private readonly Action<Action> _dispatch;

    public PlaybackService(ISettingsService settings, IMediaServiceStarter starter)
        : this(settings, starter, MainThread.BeginInvokeOnMainThread)
    {
    }

    /// <param name="dispatch">Como se vuelve al hilo de la interfaz para avisar de un cambio.</param>
    public PlaybackService(ISettingsService settings, IMediaServiceStarter starter, Action<Action> dispatch)
    {
        _settings = settings;
        _starter = starter;
        _dispatch = dispatch;

        // El evento es estatico porque el servicio va y viene: la interfaz sigue enterandose de los
        // cambios aunque el servicio se haya destruido y vuelto a crear entre medias.
        PlaybackEngine.StateChanged += OnEngineStateChanged;
    }

    public event EventHandler? StateChanged;

    private static PlaybackEngine? Engine => PlaybackEngine.Instance;

    public Song? Current => Engine?.Current;

    public IReadOnlyList<Song> Queue => Engine?.Queue ?? [];

    public int QueueIndex => Engine?.QueueIndex ?? -1;

    public bool IsPlaying => Engine?.IsPlaying ?? false;

    public TimeSpan Position => Engine?.Position ?? TimeSpan.Zero;

    public TimeSpan Duration => Engine?.Duration ?? TimeSpan.Zero;

    public bool Shuffle
    {
        get => Engine?.Shuffle ?? _settings.Shuffle;
        set
        {
            if (Engine is { } engine)
                engine.SetShuffle(value);
            else
                _settings.Shuffle = value;
        }
    }

    public RepeatMode Repeat
    {
        get => Engine?.Repeat ?? (RepeatMode)_settings.RepeatMode;
        set
        {
            if (Engine is { } engine)
                engine.SetRepeat(value);
            else
                _settings.RepeatMode = (int)value;
        }
    }

    public void Play(IReadOnlyList<Song> queue, int index)
    {
        if (queue.Count == 0)
            return;

        if (Engine is { } engine)
        {
            engine.PlayQueue(queue, index);
            _starter.Start();
            return;
        }

        // El servicio aun no existe: se deja la orden preparada y el se encarga al arrancar.
        PlaybackEngine.PendingRequest = (queue, index, true);
        _starter.Start();
    }

    public void Prepare(IReadOnlyList<Song> queue, int index)
    {
        if (queue.Count == 0)
            return;

        // Si ya hay algo cargado no se toca: recuperar la ultima cancion no puede pisar lo que el
        // usuario este escuchando ahora mismo.
        if (Engine is { Current: not null })
            return;

        if (Engine is { } engine)
        {
            engine.PlayQueue(queue, index, autoPlay: false);
            _starter.Start();
            return;
        }

        PlaybackEngine.PendingRequest = (queue, index, false);
        _starter.Start();
    }

    public void TogglePlayPause() => Engine?.TogglePlayPause();

    public void Next() => Engine?.Next();

    public void Previous() => Engine?.Previous();

    public void SeekTo(TimeSpan position) => Engine?.SeekTo(position);

    public void Stop() => Engine?.StopPlayback();

    private void OnEngineStateChanged(object? sender, EventArgs e) =>
        _dispatch(() => StateChanged?.Invoke(this, EventArgs.Empty));
}
