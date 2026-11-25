using Microsoft.Extensions.Logging;
using MusicPlayer.Helpers;
using MusicPlayer.Pages;
using MusicPlayer.Services;

namespace MusicPlayer;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        // Gestor global de excepciones (constitucion General 6.12): un error inesperado se registra
        // y se avisa en el idioma elegido en la app, sin cerrarla.
        SocShared.CrashGuard.Install("Music Player", language: () =>
            IPlatformApplication.Current?.Services.GetService<ILocalizationService>()?.CurrentLanguage);

        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        // Servicios (constitucion 5 y 7: la logica vive aqui, las paginas solo la orquestan).
        builder.Services.AddSingleton<ISettingsService, SettingsService>();
        builder.Services.AddSingleton<ILocalizationService, LocalizationService>();
        builder.Services.AddSingleton<IArtistInfoService, ArtistInfoService>();
        builder.Services.AddSingleton<ISongLookupService, SongLookupService>();
        builder.Services.AddSingleton<IPlaylistService, PlaylistService>();
        builder.Services.AddSingleton<ISongTagsService, SongTagsService>();

        // Imagenes puestas a mano por el usuario. Manda sobre la caratula del fichero y
        // sobre lo que se descargue: es una decision suya.
        builder.Services.AddSingleton<ICustomArtService>(_ =>
            new CustomArtService(new HttpClient { Timeout = TimeSpan.FromSeconds(20) }));
        builder.Services.AddSingleton<UpdateService>();

        // Biblioteca, reproduccion, letras y mantenimiento: la logica es comun y lo que toca el
        // sistema (indice de medios, ficheros, servicio de medios) entra por sus puertos de abajo.
        builder.Services.AddSingleton<IMusicLibraryService, MusicLibraryService>();
        builder.Services.AddSingleton<IPlaybackService, PlaybackService>();
        builder.Services.AddSingleton<ILyricsService, LyricsService>();
        builder.Services.AddSingleton<ILibraryMaintenanceService, LibraryMaintenanceService>();

#if ANDROID
        builder.Services.AddSingleton<IToastService, Platforms.Android.ToastService>();
        builder.Services.AddSingleton<IMediaAccessService, Platforms.Android.MediaAccessService>();
        builder.Services.AddSingleton<IMediaStore, Platforms.Android.AndroidMediaStore>();
        builder.Services.AddSingleton<IMediaFiles, Platforms.Android.AndroidMediaFiles>();
        builder.Services.AddSingleton<IMediaServiceStarter, Platforms.Android.MusicServiceStarter>();
#endif

        // Paginas: se resuelven por el contenedor cuando la navegacion lo permite y, si no, por su
        // constructor sin parametros, que pide lo mismo al mismo contenedor (ver ServiceHelper).
        builder.Services.AddTransient<LibraryPage>();
        builder.Services.AddTransient<NowPlayingPage>();
        builder.Services.AddTransient<ArtistPage>();
        builder.Services.AddTransient<PlaylistPage>();
        builder.Services.AddTransient<SettingsPage>();
        builder.Services.AddTransient<AboutPage>();

#if DEBUG
        builder.Services.AddLogging(logging => logging.AddDebug());
#endif

        var app = builder.Build();
        ServiceHelper.Initialize(app.Services);
        return app;
    }
}
