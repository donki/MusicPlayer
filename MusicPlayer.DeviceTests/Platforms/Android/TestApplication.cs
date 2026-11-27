using Android.App;
using Android.Runtime;

namespace MusicPlayer.DeviceTests;

/// <summary>La aplicacion de pruebas: en vez de la de Music Player arranca el runner de xUnit.</summary>
[Application]
public class TestApplication : MauiApplication
{
    public TestApplication(IntPtr handle, JniHandleOwnership ownership)
        : base(handle, ownership)
    {
    }

    protected override MauiApp CreateMauiApp() => DeviceTestsProgram.CreateMauiApp();
}
