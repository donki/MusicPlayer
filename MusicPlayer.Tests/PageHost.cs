using System.Globalization;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Maui.Dispatching;
using MusicPlayer.Helpers;
using MusicPlayer.Models;
using MusicPlayer.Services;

namespace MusicPlayer.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PaginasCollection
{
    public const string Name = "Paginas";
}

/// <summary>
/// Las paginas de verdad (XAML compilado y code-behind) sin plataforma debajo: la App con sus estilos,
/// los servicios reales que no tocan Android (biblioteca, listas, etiquetas, idiomas) sobre un indice
/// de medios de mentira, el resto dobles, y un Dispatcher que ejecuta en el acto. Las pruebas pulsan
/// los controles como lo haria el usuario.
/// </summary>
public abstract class PageHost : IDisposable
{
    private readonly CultureInfo? _culture = CultureInfo.DefaultThreadCurrentCulture;
    private readonly CultureInfo? _uiCulture = CultureInfo.DefaultThreadCurrentUICulture;
    private readonly TempAppData _data = new();

    protected readonly FakeSettings Settings = new() { Language = "es" };
    protected readonly LocalizationService Loc;
    protected readonly FakeMediaStore Store = new();
    protected readonly FakeAccess Access = new();
    protected readonly FakeArtistInfo ArtistInfo = new();
    protected readonly FakeCustomArt CustomArt = new();
    protected readonly SongTagsService Tags = new(NullLogger<SongTagsService>.Instance);
    protected readonly MusicLibraryService Library;
    protected readonly PlaylistService Playlists;
    protected readonly FakePlayback Playback = new();
    protected readonly FakeToast Toast = new();
    protected readonly FakeLookup Lookup = new();
    protected readonly FakeLyrics Lyrics = new();
    protected readonly FakeMaintenance Maintenance = new();
    protected readonly TestDispatcher Dispatcher = new();
    protected readonly List<(string Route, IDictionary<string, object>? Parameters)> Navigations = [];
    protected string UpdateFeed = "{\"version\":\"2000.1.1.0\"}";
    protected readonly UpdateService Updates;

    protected PageHost()
    {
        Loc = new LocalizationService(Settings, NullLogger<LocalizationService>.Instance);
        ArtistInfo.EnabledBy = () => Settings.OnlineArtistInfo;
        Library = new MusicLibraryService(Store, Settings, Access, ArtistInfo, CustomArt, Tags, NullLogger<MusicLibraryService>.Instance);
        Playlists = new PlaylistService(NullLogger<PlaylistService>.Instance, Loc);
        // Sin red: la comprobacion de version recibe siempre «estas al dia» salvo que la prueba diga otra cosa.
        Updates = new UpdateService(Loc, NullLogger<UpdateService>.Instance, () => Task.FromResult(UpdateFeed), () => "2000.1.1.0", _ => Task.CompletedTask);

        var services = new ServiceCollection()
            .AddSingleton<ISettingsService>(Settings)
            .AddSingleton<ILocalizationService>(Loc)
            .AddSingleton<IMusicLibraryService>(Library)
            .AddSingleton<IPlaylistService>(Playlists)
            .AddSingleton<IPlaybackService>(Playback)
            .AddSingleton<IMediaAccessService>(Access)
            .AddSingleton<IArtistInfoService>(ArtistInfo)
            .AddSingleton<ICustomArtService>(CustomArt)
            .AddSingleton<ISongTagsService>(Tags)
            .AddSingleton<ISongLookupService>(Lookup)
            .AddSingleton<ILyricsService>(Lyrics)
            .AddSingleton<ILibraryMaintenanceService>(Maintenance)
            .AddSingleton<IToastService>(Toast)
            .AddSingleton(Updates)
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .BuildServiceProvider();
        ServiceHelper.Initialize(services);
        AppNavigation.Navigator = (route, parameters) =>
        {
            Navigations.Add((route, parameters));
            return Task.CompletedTask;
        };

        DispatcherProvider.SetCurrent(new TestDispatcherProvider(Dispatcher));
        Application.Current = new App();
        // Las animaciones (dialogos) buscan su gestor en la App: uno real, mil veces mas rapido, para
        // que terminen en el primer golpe de reloj.
        var context = new MauiContext(new ServiceCollection()
            .AddSingleton<Microsoft.Maui.Animations.IAnimationManager>(
                new Microsoft.Maui.Animations.AnimationManager(new Microsoft.Maui.Animations.Ticker()) { SpeedModifier = 1000 })
            .BuildServiceProvider());
        var handler = new TestAppHandler();
        handler.SetMauiContext(context);
        Application.Current.Handler = handler;
    }

    protected string L(string key) => Loc[key];

    /// <summary>Carga la biblioteca de mentira (la que veria la app tras explorar).</summary>
    protected async Task ScanAsync() => Assert.True(await Library.ScanAsync());

    /// <summary>Un control de la pagina por su x:Name.</summary>
    protected static T Named<T>(Element page, string name) where T : class =>
        page.FindByName(name) as T ?? throw new InvalidOperationException($"No hay {typeof(T).Name} '{name}'.");

    /// <summary>Pulsa un boton como el usuario: dispara su Clicked.</summary>
    protected static void Click(Element page, string name)
    {
        switch (page.FindByName(name))
        {
            case Button b: ((IButtonController)b).SendClicked(); break;
            case ImageButton i: ((IButtonController)i).SendClicked(); break;
            default: throw new InvalidOperationException($"'{name}' no es un boton.");
        }
    }

    /// <summary>Llama a un manejador privado del code-behind (toques sin control con nombre: filas, mapa).</summary>
    protected static object? Invoke(object target, string handler, params object?[] args) =>
        target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Single(m => m.Name == handler && m.GetParameters().Length == args.Length)
            .Invoke(target, args);

    /// <summary>Un elemento de la plantilla de una fila: lo que el manejador recibe como emisor.</summary>
    protected static BindableObject RowSender(object row) => new Label { BindingContext = row };

    /// <summary>Lo que hace la pagina al aparecer y desaparecer (el Shell llama a estos metodos).</summary>
    protected static void Appear(Page page) => Invoke(page, "OnAppearing");

    protected static void Disappear(Page page) => Invoke(page, "OnDisappearing");

    /// <summary>
    /// Deja la pagina como si estuviera abierta en modal: sin ventana, cada pagina lleva su propia pila,
    /// asi que se le apila una para que su «cerrar» (PopModalAsync) tenga que quitar. Cerrada = pila vacia.
    /// </summary>
    protected static async Task<T> Modal<T>(T page) where T : Page
    {
        await page.Navigation.PushModalAsync(new ContentPage());
        return page;
    }

    protected static bool Closed(Page page) => page.Navigation.ModalStack.Count == 0;

    /// <summary>La pagina que se ha abierto en modal encima de esta.</summary>
    protected static T Pushed<T>(Page page) where T : Page =>
        page.Navigation.ModalStack.OfType<T>().FirstOrDefault() ?? throw new InvalidOperationException($"No se ha abierto {typeof(T).Name}.");

    /// <summary>Las filas que pinta una lista de la pagina.</summary>
    protected static List<T> Rows<T>(Element page, string name) =>
        ((System.Collections.IEnumerable)Named<ItemsView>(page, name).ItemsSource).Cast<T>().ToList();

    /// <summary>
    /// Contesta el dialogo que la pagina tiene abierto (los de SocShared.ModernDialog son una capa
    /// dentro de la propia pagina) pulsando el boton con ese texto. Devuelve el texto del dialogo.
    /// </summary>
    protected static async Task<string> AnswerDialog(ContentPage page, string option, string? typed = null)
    {
        for (var i = 0; i < 200; i++)
        {
            var overlay = Overlay(page);
            if (overlay?.GetVisualTreeDescendants().OfType<Button>().FirstOrDefault(b => b.Text == option) is { } button)
            {
                if (typed is not null && overlay.GetVisualTreeDescendants().OfType<Entry>().FirstOrDefault() is { } entry)
                    entry.Text = typed;

                var text = string.Join(" | ", overlay.GetVisualTreeDescendants().OfType<Label>().Select(l => l.Text));
                ((IButtonController)button).SendClicked();
                await Settle();
                return text;
            }

            await Task.Delay(5);
        }

        throw new InvalidOperationException($"No hay dialogo con la opcion '{option}'.");
    }

    /// <summary>Las opciones (botones) del dialogo abierto.</summary>
    protected static List<string> DialogOptions(ContentPage page) =>
        Overlay(page)?.GetVisualTreeDescendants().OfType<Button>().Select(b => b.Text).ToList() ?? [];

    /// <summary>Hay un dialogo abierto en la pagina.</summary>
    protected static bool DialogOpen(ContentPage page) => Overlay(page) is not null;

    private static Grid? Overlay(ContentPage page) =>
        (page.Content as Grid)?.Children.OfType<Grid>().FirstOrDefault(g => g.StyleId == "__modernDialogOverlay");

    /// <summary>Deja correr lo que el code-behind lanzo sin esperar (async void).</summary>
    protected static async Task Settle()
    {
        for (var i = 0; i < 5; i++)
            await Task.Delay(10);
    }

    public virtual void Dispose()
    {
        Application.Current = null;
        CultureInfo.DefaultThreadCurrentCulture = _culture;
        CultureInfo.DefaultThreadCurrentUICulture = _uiCulture;
        _data.Dispose();
    }
}

/// <summary>Dispatcher de prueba: ejecuta en el acto; los temporizadores solo avanzan con <see cref="TickAll"/>.</summary>
public sealed class TestDispatcher : IDispatcher
{
    public List<TestTimer> Timers { get; } = new();

    public bool IsDispatchRequired => false;

    public bool Dispatch(Action action)
    {
        action();
        return true;
    }

    public bool DispatchDelayed(TimeSpan delay, Action action) => Dispatch(action);

    public IDispatcherTimer CreateTimer()
    {
        var timer = new TestTimer();
        Timers.Add(timer);
        return timer;
    }

    /// <summary>Un golpe de reloj en todos los temporizadores en marcha.</summary>
    public void TickAll()
    {
        foreach (var t in Timers.Where(t => t.IsRunning).ToList())
            t.Fire();
    }
}

public sealed class TestTimer : IDispatcherTimer
{
    public TimeSpan Interval { get; set; }
    public bool IsRepeating { get; set; } = true;
    public bool IsRunning { get; private set; }
    public event EventHandler? Tick;
    public void Start() => IsRunning = true;
    public void Stop() => IsRunning = false;
    public void Fire() => Tick?.Invoke(this, EventArgs.Empty);
}

/// <summary>Manejador de la App sin plataforma: solo aporta el MauiContext con el gestor de animaciones.</summary>
public sealed class TestAppHandler() : Microsoft.Maui.Handlers.ElementHandler<IApplication, object>(new PropertyMapper<IApplication, TestAppHandler>())
{
    protected override object CreatePlatformElement() => new();
}

public sealed class TestDispatcherProvider(IDispatcher dispatcher) : IDispatcherProvider
{
    public IDispatcher? GetForCurrentThread() => dispatcher;
}
