namespace MusicPlayer.Helpers;

/// <summary>
/// Navegacion del Shell por ruta. Las paginas no llaman a <c>Shell.Current</c> directamente para
/// que las pruebas, que no tienen ventana ni Shell montado, puedan ver a donde se navega.
/// </summary>
public static class AppNavigation
{
    /// <summary>Lo que hace de verdad la navegacion; por defecto, el Shell de la ventana.</summary>
    public static Func<string, IDictionary<string, object>?, Task> Navigator { get; set; } = ShellNavigate;

    public static Task GoToAsync(string route, IDictionary<string, object>? parameters = null) =>
        Navigator(route, parameters);

    private static Task ShellNavigate(string route, IDictionary<string, object>? parameters) =>
        parameters is null ? Shell.Current.GoToAsync(route) : Shell.Current.GoToAsync(route, parameters);
}
