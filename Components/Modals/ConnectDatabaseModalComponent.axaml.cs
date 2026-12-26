using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace Quell.Components;

public partial class ConnectDatabaseModalComponent : UserControl
{
    public ConnectDatabaseModalComponent()
    {
        InitializeComponent();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateResponsiveLayout(e.NewSize.Width);
    }

    public void UpdateResponsiveLayout(double width)
    {
        if (width <= 0) return;

        bool compact = width < 520;
        var grid = this.FindControl<UniformGrid>("EngineUniformGrid");
        if (grid != null)
        {
            grid.Columns = compact ? 2 : 4;
            grid.Rows = compact ? 2 : 1;
            return;
        }

        foreach (var descendant in this.GetVisualDescendants())
        {
            if (descendant is UniformGrid ug && ug.Name == "EngineUniformGrid")
            {
                ug.Columns = compact ? 2 : 4;
                ug.Rows = compact ? 2 : 1;
                break;
            }
        }
    }
}
