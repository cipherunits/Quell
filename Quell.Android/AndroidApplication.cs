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
