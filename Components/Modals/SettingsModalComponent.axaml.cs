using Avalonia.Controls;
using Avalonia.Input;
using Quell.ViewModels;

namespace Quell.Components;

public partial class SettingsModalComponent : UserControl
{
    private const double CompactSettingsThreshold = 640.0;

    public SettingsModalComponent()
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
        if (width <= 0 || SettingsBodyGrid == null || SettingsCategoriesNav == null || SettingsContentScroll == null)
        {
            return;
        }

        bool isCompact = width < CompactSettingsThreshold;
        SettingsCategoriesNav.Classes.Set("compact-horizontal", isCompact);

        if (isCompact)
        {
            SettingsBodyGrid.ColumnDefinitions[0].Width = new GridLength(0, GridUnitType.Pixel);
            Grid.SetColumn(SettingsCategoriesNav, 0);
            Grid.SetColumnSpan(SettingsCategoriesNav, 2);
            Grid.SetRow(SettingsCategoriesNav, 0);
            Grid.SetRowSpan(SettingsCategoriesNav, 1);

            Grid.SetColumn(SettingsContentScroll, 0);
            Grid.SetColumnSpan(SettingsContentScroll, 2);
            Grid.SetRow(SettingsContentScroll, 1);
            Grid.SetRowSpan(SettingsContentScroll, 1);
        }
        else
        {
            SettingsBodyGrid.ColumnDefinitions[0].Width = new GridLength(190, GridUnitType.Pixel);
            Grid.SetColumn(SettingsCategoriesNav, 0);
            Grid.SetColumnSpan(SettingsCategoriesNav, 1);
            Grid.SetRow(SettingsCategoriesNav, 0);
            Grid.SetRowSpan(SettingsCategoriesNav, 2);

            Grid.SetColumn(SettingsContentScroll, 1);
            Grid.SetColumnSpan(SettingsContentScroll, 1);
            Grid.SetRow(SettingsContentScroll, 0);
            Grid.SetRowSpan(SettingsContentScroll, 2);
        }
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is SettingsModalViewModel vm)
        {
            vm.Close();
        }
    }
}
