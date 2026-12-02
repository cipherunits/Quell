using Avalonia.Controls;

namespace Quell.Components;

public partial class StatusBarComponent : UserControl
{
    public StatusBarComponent()
    {
        InitializeComponent();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (e.NewSize.Width > 0)
        {
            Classes.Set("responsive-mobile", e.NewSize.Width < 520);
        }
    }
}
