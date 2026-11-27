using DeviceRunners.VisualRunners;
using Microsoft.Extensions.Logging;
using MusicPlayer.Helpers;
using MusicPlayer.Services;

namespace MusicPlayer.DeviceTests;

/// <summary>
/// Arranque del banco: el runner visual de DeviceRunners (MIT) con xUnit, que empieza solo y cierra
/// la app al acabar, y los servicios de Music Player registrados como en <c>MauiProgram</c> (con los
/// de Android de verdad), para que el servicio de medios y los puertos trabajen como en la app.
/// </summary>
public static class DeviceTestsProgram
{
    /// <summary>Carpeta privada donde quedan los resultados y la cobertura para el PC.</summary>
    public static string ResultsFolder => Path.Combine(FileSystem.AppDataDirectory, "resultados");

    public static MauiApp CreateMauiApp()
    {
        var results = ResultsFolder;
        Directory.CreateDirectory(results);
        foreach (var old in Directory.GetFiles(results))
            File.Delete(old);

        var builder = MauiApp.CreateBuilder();
        builder.UseVisualTestRunner(conf => conf
            .AddTestAssembly(typeof(DeviceTestsProgram).Assembly)
            .AddXunit()
            .EnableAutoStart(autoTerminate: true)
            .AddConsoleResultChannel()
            .AddFileResultChannel(new FileResultChannelOptions
            {
                FilePath = Path.Combine(results, "resultados.txt"),
                Formatter = new TextResultChannelFormatter(),
            })
            .AddResultChannel(_ => new CoverageResultChannel(results)));

        RegisterMusicPlayer(builder.Services);

        var app = builder.Build();
        ServiceHelper.Initialize(app.Services);
        return app;
    }

    /// <summary>Lo mismo que registra <c>MauiProgram</c> de la app (sin las paginas).</summary>
    internal static void RegisterMusicPlayer(IServiceCollection services)
    {
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IArtistInfoService, ArtistInfoService>();
        services.AddSingleton<ISongLookupService, SongLookupService>();
        services.AddSingleton<IPlaylistService, PlaylistService>();
        services.AddSingleton<ISongTagsService, SongTagsService>();
        services.AddSingleton<ICustomArtService>(_ => new CustomArtService(new HttpClient { Timeout = TimeSpan.FromSeconds(20) }));
        services.AddSingleton<IMusicLibraryService, MusicLibraryService>();
        services.AddSingleton<IPlaybackService, PlaybackService>();
        services.AddSingleton<ILyricsService, LyricsService>();
        services.AddSingleton<ILibraryMaintenanceService, LibraryMaintenanceService>();
        services.AddSingleton<IToastService, Platforms.Android.ToastService>();
        services.AddSingleton<IMediaAccessService, Platforms.Android.MediaAccessService>();
        services.AddSingleton<IMediaStore, Platforms.Android.AndroidMediaStore>();
        services.AddSingleton<IMediaFiles, Platforms.Android.AndroidMediaFiles>();
        services.AddSingleton<IMediaServiceStarter, Platforms.Android.MusicServiceStarter>();
        services.AddLogging(logging => logging.AddDebug());
    }
}
