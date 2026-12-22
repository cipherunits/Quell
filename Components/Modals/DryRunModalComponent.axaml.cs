using Avalonia.Controls;
using Avalonia.Input;
using Quell.ViewModels;

namespace Quell.Components;

public partial class DryRunModalComponent : UserControl
{
    public DryRunModalComponent()
    {
        InitializeComponent();
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is DryRunModalViewModel vm)
        {
            vm.CancelCommand.Execute(null);
        }
    }
}
