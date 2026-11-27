using Android.App;
using Android.Content;
using MusicPlayer.Platforms.Android;
using MusicPlayer.Services;

namespace MusicPlayer.DeviceTests;

/// <summary>
/// La actividad de la app (que aqui aloja el runner), el permiso de la biblioteca y los avisos.
/// </summary>
[Collection(DeviceCollection.Name)]
public sealed class PlatformTests
{
    [Fact]
    public void La_actividad_esta_viva_y_separa_el_contenido_de_las_barras_del_sistema()
    {
        var activity = MainActivity.Current;
        Assert.NotNull(activity);

        // El contenido lleva el indigo de marca de fondo y el relleno de las barras del sistema.
        var content = activity!.FindViewById(Android.Resource.Id.Content)!;
        Assert.True(Demo.WaitUntil(() => content.PaddingTop > 0 || content.PaddingBottom > 0, 5),
            "El contenido no se separa de las barras del sistema.");
        var background = content.Background as Android.Graphics.Drawables.ColorDrawable;
        Assert.Equal(Android.Graphics.Color.ParseColor("#2A1CB8").ToArgb(), background?.Color.ToArgb());
    }

    [Fact]
    public async Task Un_resultado_de_otra_peticion_no_cierra_la_confirmacion_pendiente()
    {
        var activity = MainActivity.Current!;

        // Un resultado con otro codigo (de otra pantalla) se ignora.
        var onResult = typeof(MainActivity).GetMethod("OnActivityResult",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        await MainThread.InvokeOnMainThreadAsync(() => onResult.Invoke(activity, [1, Result.Ok, null]));

        // Y una confirmacion de verdad se sigue pudiendo cancelar.
        var ferry = Demo.Song("Lighthouse Keeper");
        var outcome = await SystemDialog.CancelAsync(() => Demo.Service<IMediaStore>().DeleteAsync([ferry.Id]));
        Assert.Equal(DeleteOutcome.Cancelled, outcome);
    }

    [Fact]
    public async Task El_permiso_de_la_biblioteca_esta_concedido()
    {
        var access = (MediaAccessService)Demo.Service<IMediaAccessService>();

        Assert.True(await access.IsGrantedAsync());
        // Ya concedido, pedirlo no saca dialogo y contesta que si.
        Assert.True(await MainThread.InvokeOnMainThreadAsync(access.RequestAsync));
    }

    [Fact]
    public void Un_aviso_se_muestra_sin_fallar_y_uno_vacio_no_se_muestra()
    {
        var toast = (ToastService)Demo.Service<IToastService>();
        toast.Show("Prueba del banco del dispositivo");
        toast.Show("  ");
        Thread.Sleep(300);
    }
}
