using Android.Media;
using MusicPlayer.Helpers;
using MusicPlayer.Models;
using MusicPlayer.Services;

namespace MusicPlayer.DeviceTests;

/// <summary>
/// La biblioteca inventada de la ficha (Mobile/GooglePlayConsole/MusicPlayer/biblioteca-demo), que el
/// script de la tanda copia a <c>/sdcard/Music/Demo</c>. Las pruebas solo leen, reproducen o piden
/// borrar (y cancelan) canciones de esa carpeta: el dispositivo puede tener musica personal.
/// </summary>
internal static class Demo
{
    public const string Folder = "/storage/emulated/0/Music/Demo";

    /// <summary>Un grupo de la biblioteca inventada con tres canciones.</summary>
    public const string Artist = "Amber Tidewalk";

    public const string Album = "Harbour Lights";

    public static readonly string[] ArtistSongs = ["Lighthouse Keeper", "Morning Ferry", "Salt on the Window"];

    public static bool IsDemo(string? path) =>
        path is not null && path.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase);

    public static T Service<T>() where T : notnull => ServiceHelper.GetRequiredService<T>();

    /// <summary>La biblioteca de la app ya leida del indice de medios.</summary>
    public static IMusicLibraryService Library()
    {
        var library = Service<IMusicLibraryService>();
        if (library.HasScanned && library.Songs.Any(s => IsDemo(s.FilePath)))
            return library;

        // Recien copiados por adb puede que el indice de medios aun no los tenga: se le piden.
        var files = Service<IMediaFiles>();
        if (!Service<IMediaStore>().Query(false).Any(r => IsDemo(r.Path)) && Directory.Exists(Folder))
        {
            foreach (var mp3 in Directory.GetFiles(Folder, "*.mp3"))
                files.ScanPathAsync(mp3).Wait(TimeSpan.FromSeconds(10));
        }

        library.ScanAsync().GetAwaiter().GetResult();
        return library;
    }

    public static IReadOnlyList<Song> Songs() => Library().Songs.Where(s => IsDemo(s.FilePath)).ToList();

    public static Song Song(string title) =>
        Songs().FirstOrDefault(s => s.Title == title)
        ?? throw new Xunit.Sdk.XunitException($"Falta «{title}» de la biblioteca inventada en {Folder}.");

    /// <summary>Espera a que se cumpla una condicion (comprobada cada 100 ms).</summary>
    public static bool WaitUntil(Func<bool> condition, double seconds = 10)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            if (condition())
                return true;
            Thread.Sleep(100);
        }

        return condition();
    }

    /// <summary>
    /// Baja a cero el volumen de la musica mientras dura la prueba y lo deja como estaba: la
    /// tablet de pruebas esta en una mesa y el audio inventado es un pitido.
    /// </summary>
    public static IDisposable Silence()
    {
        var audio = (AudioManager)global::Android.App.Application.Context.GetSystemService(global::Android.Content.Context.AudioService)!;
        var before = audio.GetStreamVolume(global::Android.Media.Stream.Music);
        audio.SetStreamVolume(global::Android.Media.Stream.Music, 0, VolumeNotificationFlags.RemoveSoundAndVibrate);
        return new Restore(() => audio.SetStreamVolume(global::Android.Media.Stream.Music, before, VolumeNotificationFlags.RemoveSoundAndVibrate));
    }

    private sealed class Restore(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
