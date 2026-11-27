namespace MusicPlayer.DeviceTests;

/// <summary>
/// Las confirmaciones del sistema (borrar o modificar ficheros de audio) las lanza
/// <see cref="MainActivity.ConfirmSystemRequestAsync"/> con un codigo de peticion propio. La prueba
/// deja que salga el dialogo y lo cierra como si el usuario pulsara «Cancelar»: Android devuelve
/// <c>RESULT_CANCELED</c> a la actividad. Nunca se acepta.
/// </summary>
internal static class SystemDialog
{
    /// <summary>El codigo que usa MainActivity (SystemRequestCode).</summary>
    private const int RequestCode = 4711;

    public static async Task<T> CancelAsync<T>(Func<Task<T>> request)
    {
        var activity = MainActivity.Current
            ?? throw new Xunit.Sdk.XunitException("No hay actividad: el runner tendria que estar en pantalla.");

        // Se lanza en el hilo principal sin esperar a que termine (espera al usuario).
        var started = new TaskCompletionSource<Task<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                started.SetResult(request());
            }
            catch (Exception ex)
            {
                started.SetException(ex);
            }
        });
        var task = await started.Task;

        // Lo que tarda el sistema en pintar el dialogo; luego se cierra con el resultado cancelado.
        await Task.Delay(2500);
        for (var i = 0; i < 10 && !task.IsCompleted; i++)
        {
            await MainThread.InvokeOnMainThreadAsync(() => activity.FinishActivity(RequestCode));
            await Task.WhenAny(task, Task.Delay(1000));
        }

        Assert.True(task.IsCompleted, "La confirmacion del sistema no se ha podido cancelar.");
        return await task;
    }
}
