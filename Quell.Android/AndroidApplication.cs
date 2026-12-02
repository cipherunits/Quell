using System;
using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Quell;

namespace Quell.Android;

[Application]
public class AndroidApplication : AvaloniaAndroidApplication<App>
{
    static AndroidApplication()
    {
        AppContext.SetSwitch("Switch.Microsoft.Data.SqlClient.DisablePerformanceCounters", true);
        AppContext.SetSwitch("Switch.Microsoft.Data.SqlClient.UseManagedNetworkingOnWindows", true);
        AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http3Support", false);
    }

    public AndroidApplication(IntPtr javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        var configured = base.CustomizeAppBuilder(builder)
            .WithInterFont();
        Quell.Services.HardwareGraphicsService.Instance.ConfigureAppBuilder(configured);
        return configured;
    }
}
