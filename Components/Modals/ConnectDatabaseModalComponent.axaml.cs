using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using Quell.ViewModels;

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
        if (e.NewSize.Width <= 0) return;

        bool compact = e.NewSize.Width < 520;
        foreach (var grid in this.GetVisualDescendants())
        {
            if (grid is UniformGrid ug && ug.Name == "EngineUniformGrid")
            {
                ug.Columns = compact ? 2 : 4;
                ug.Rows = compact ? 2 : 1;
                break;
            }
        }
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is ConnectDatabaseModalViewModel vm)
        {
            vm.CloseCommand.Execute(null);
        }
    }
}
