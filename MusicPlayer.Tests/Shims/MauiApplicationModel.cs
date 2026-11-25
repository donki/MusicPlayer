// Cuñas de lo que la app toma de Microsoft.Maui.ApplicationModel y que en net10.0 (sin plataforma)
// lanza «not implemented in the portable version»: version instalada, navegador, hilo principal y
// portapapeles. Tapan a las de MAUI dentro del ensamblado de pruebas (aviso CS0436, silenciado).
namespace Microsoft.Maui.ApplicationModel
{

public enum BrowserLaunchMode { SystemPreferred, External }

public sealed class AppInfo
{
    public static AppInfo Current { get; } = new();
    public string VersionString => "0.0.0.0";
    public static string Name => "Music Player";
}

public sealed class Browser
{

    public static Browser Default { get; } = new();

    /// <summary>Lo que se ha pedido abrir en el navegador (lo usan las pruebas de paginas, que no van en paralelo).</summary>
    public static List<Uri> Opened { get; } = [];

    public Task<bool> OpenAsync(Uri uri, BrowserLaunchMode mode)
    {
        lock (Opened)
            Opened.Add(uri);
        return Task.FromResult(false);
    }
}

/// <summary>En las pruebas todo corre en el mismo hilo: se ejecuta en el acto.</summary>
public static class MainThread
{
    public static void BeginInvokeOnMainThread(Action action) => action();
}

}

namespace Microsoft.Maui.ApplicationModel.DataTransfer
{
public sealed class Clipboard
{
    public static Clipboard Default { get; } = new();

    public string? Text { get; private set; }

    public Task SetTextAsync(string? text)
    {
        Text = text;
        return Task.CompletedTask;
    }
}
}
