using Avalonia.Controls;
using Avalonia.Input;
using Quell.ViewModels;

namespace Quell.Components;

public partial class UserManagementModalComponent : UserControl
{
    private const double CompactThreshold = 680.0;

    public UserManagementModalComponent()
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
        if (width <= 0 || BodySplitGrid == null || UsersDirectoryPane == null || UserEditorPane == null)
        {
            return;
        }

        bool isCompact = width < CompactThreshold;
        if (DataContext is UserManagementModalViewModel vm)
        {
            vm.IsCompactLayout = isCompact;
        }

        if (isCompact)
        {
            BodySplitGrid.ColumnDefinitions[0].Width = new GridLength(0, GridUnitType.Pixel);
            Grid.SetColumn(UsersDirectoryPane, 0);
            Grid.SetColumnSpan(UsersDirectoryPane, 2);
            Grid.SetColumn(UserEditorPane, 0);
            Grid.SetColumnSpan(UserEditorPane, 2);
        }
        else
        {
            BodySplitGrid.ColumnDefinitions[0].Width = new GridLength(256, GridUnitType.Pixel);
            Grid.SetColumn(UsersDirectoryPane, 0);
            Grid.SetColumnSpan(UsersDirectoryPane, 1);
            Grid.SetColumn(UserEditorPane, 1);
            Grid.SetColumnSpan(UserEditorPane, 1);
        }
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is UserManagementModalViewModel vm)
        {
            vm.CloseCommand.Execute(null);
        }
    }
}
