using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Quell.Services;
using Quell.ViewModels;

namespace Quell.Views;

public partial class MainView : UserControl
{
    private const double CompactViewportThreshold = 768.0;

    private GridLength _lastSidebarWidth = new(300, GridUnitType.Pixel);
    private GridLength _lastFooterHeight = new(220, GridUnitType.Pixel);
    private MainViewModel? _viewModel;
    private bool _isCompactViewport;

    public bool IsCompactViewport => _isCompactViewport;

    public MainView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;

        if (SidebarSplitter != null)
        {
            SidebarSplitter.DragCompleted += OnSidebarSplitterDragCompleted;
        }

        if (FooterSplitter != null)
        {
            FooterSplitter.DragCompleted += OnFooterSplitterDragCompleted;
        }

        if (CenterGrid != null)
        {
            CenterGrid.AddHandler(PointerPressedEvent, (s, e) =>
            {
                if (_viewModel?.Sidebar != null && !_viewModel.Sidebar.IsPinned && _viewModel.Sidebar.IsDockExpanded)
                {
                    _viewModel.Sidebar.IsDockExpanded = false;
                }
            }, RoutingStrategies.Tunnel);
        }

        UpdateGpuModeClass();
        HardwareGraphicsService.Instance.RenderingModeChanged += (s, e) =>
            Dispatcher.UIThread.Post(UpdateGpuModeClass);
    }

    public void UpdateGpuModeClass()
    {
        bool isGpu = HardwareGraphicsService.Instance.IsGpuMotionActive;
        if (isGpu)
        {
            if (!Classes.Contains("gpu-mode"))
            {
                Classes.Add("gpu-mode");
            }
        }
        else
        {
            Classes.Remove("gpu-mode");
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        PropagateDataContextToSingleViewTopLevel();
    }

    private void PropagateDataContextToSingleViewTopLevel()
    {
        if (TopLevel.GetTopLevel(this) is TopLevel topLevel && topLevel is not Window && DataContext != null)
        {
            topLevel.DataContext = DataContext;
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateResponsiveViewport(e.NewSize.Width, e.NewSize.Height);
    }

    public void UpdateResponsiveViewport(double width, double height)
    {
        if (width <= 0) return;

        bool compact = width < CompactViewportThreshold;
        bool changed = compact != _isCompactViewport;
        _isCompactViewport = compact;

        Classes.Set("compact-viewport", compact);

        if (changed || compact)
        {
            UpdateSidebarLayout(width);
            UpdateFooterLayout(height);
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel != null)
        {
            _viewModel.Sidebar.PropertyChanged -= OnSidebarPropertyChanged;
            _viewModel.Footer.PropertyChanged -= OnFooterPropertyChanged;
        }

        _viewModel = DataContext as MainViewModel;
        PropagateDataContextToSingleViewTopLevel();

        if (_viewModel != null)
        {
            _viewModel.Sidebar.PropertyChanged += OnSidebarPropertyChanged;
            _viewModel.Footer.PropertyChanged += OnFooterPropertyChanged;
            UpdateSidebarLayout(Bounds.Width);
            UpdateFooterLayout(Bounds.Height);
        }
    }

    private void OnSidebarPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SidebarViewModel.IsVisible) ||
            e.PropertyName == nameof(SidebarViewModel.IsPinned) ||
            e.PropertyName == nameof(SidebarViewModel.IsDockExpanded) ||
            e.PropertyName == nameof(SidebarViewModel.IsExpanded))
        {
            UpdateSidebarLayout(Bounds.Width);
        }
    }

    private void OnFooterPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FooterViewModel.IsVisible) ||
            e.PropertyName == nameof(FooterViewModel.IsMaximized))
        {
            UpdateFooterLayout(Bounds.Height);
        }
    }

    private void OnSidebarBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_viewModel?.Sidebar != null)
        {
            _viewModel.Sidebar.IsDockExpanded = false;
            _viewModel.Sidebar.IsPinned = false;
        }
        e.Handled = true;
    }

    private void OnSidebarSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        if (MainGrid == null || MainGrid.ColumnDefinitions.Count < 3 || _isCompactViewport) return;

        var col0 = MainGrid.ColumnDefinitions[0];
        if (col0.Width.IsAbsolute && col0.Width.Value >= 220)
        {
            _lastSidebarWidth = col0.Width;
        }

        MainGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
    }

    private void OnFooterSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        if (CenterGrid == null || CenterGrid.RowDefinitions.Count < 3) return;

        var row2 = CenterGrid.RowDefinitions[2];
        if (row2.Height.IsAbsolute && row2.Height.Value >= 80)
        {
            _lastFooterHeight = row2.Height;
        }

        CenterGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
    }

    public void UpdateSidebarLayout(double viewportWidth = 0)
    {
        if (_viewModel == null || MainGrid == null || MainGrid.ColumnDefinitions.Count < 3) return;
        double effectiveWidth = viewportWidth > 0 ? viewportWidth : Bounds.Width;
        bool compact = effectiveWidth > 0 && effectiveWidth < CompactViewportThreshold;

        var col = MainGrid.ColumnDefinitions[0];
        double railWidth = compact ? 48 : 56;

        if (_viewModel.Sidebar.IsVisible)
        {
            if (compact)
            {
                // On phone/compact screens: keep column at compact rail width and float drawer over workspace
                col.MinWidth = railWidth;
                col.MaxWidth = railWidth;
                col.Width = new GridLength(railWidth, GridUnitType.Pixel);

                if (SidebarSplitter != null) SidebarSplitter.IsVisible = false;

                if (_viewModel.Sidebar.IsExpanded)
                {
                    double drawerWidth = effectiveWidth > 0
                        ? Math.Clamp(effectiveWidth - 40, 260, 340)
                        : 300;
                    if (MainSidebar != null)
                    {
                        Grid.SetColumn(MainSidebar, 0);
                        Grid.SetColumnSpan(MainSidebar, 3);
                        MainSidebar.HorizontalAlignment = HorizontalAlignment.Left;
                        MainSidebar.Width = drawerWidth;
                    }
                    if (SidebarOverlayBackdrop != null) SidebarOverlayBackdrop.IsVisible = true;
                }
                else
                {
                    if (MainSidebar != null)
                    {
                        Grid.SetColumn(MainSidebar, 0);
                        Grid.SetColumnSpan(MainSidebar, 1);
                        MainSidebar.HorizontalAlignment = HorizontalAlignment.Stretch;
                        MainSidebar.Width = double.NaN;
                    }
                    if (SidebarOverlayBackdrop != null) SidebarOverlayBackdrop.IsVisible = false;
                }
            }
            else
            {
                if (MainSidebar != null)
                {
                    Grid.SetColumn(MainSidebar, 0);
                    Grid.SetColumnSpan(MainSidebar, 1);
                    MainSidebar.HorizontalAlignment = HorizontalAlignment.Stretch;
                    MainSidebar.Width = double.NaN;
                }
                if (SidebarOverlayBackdrop != null) SidebarOverlayBackdrop.IsVisible = false;

                col.MinWidth = railWidth;
                col.MaxWidth = 450;
                if (_viewModel.Sidebar.IsExpanded)
                {
                    col.MinWidth = 220;
                    double w = _lastSidebarWidth.Value >= 220 ? _lastSidebarWidth.Value : 300;
                    if (effectiveWidth > 0) w = Math.Min(w, Math.Max(220, effectiveWidth * 0.42));
                    col.Width = new GridLength(w, GridUnitType.Pixel);
                    if (SidebarSplitter != null) SidebarSplitter.IsVisible = true;
                }
                else
                {
                    col.Width = new GridLength(railWidth, GridUnitType.Pixel);
                    if (SidebarSplitter != null) SidebarSplitter.IsVisible = false;
                }
            }
        }
        else
        {
            if (SidebarOverlayBackdrop != null) SidebarOverlayBackdrop.IsVisible = false;
            if (MainSidebar != null)
            {
                Grid.SetColumn(MainSidebar, 0);
                Grid.SetColumnSpan(MainSidebar, 1);
                MainSidebar.HorizontalAlignment = HorizontalAlignment.Stretch;
                MainSidebar.Width = double.NaN;
            }
            col.MinWidth = 0;
            col.MaxWidth = 450;
            col.Width = new GridLength(0, GridUnitType.Pixel);
            if (SidebarSplitter != null) SidebarSplitter.IsVisible = false;
        }

        MainGrid.ColumnDefinitions[2].MinWidth = compact ? 120 : 260;
        MainGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
    }

    public void UpdateFooterLayout(double viewportHeight = 0)
    {
        if (_viewModel == null || CenterGrid == null || CenterGrid.RowDefinitions.Count < 3) return;
        double effectiveHeight = viewportHeight > 0 ? viewportHeight : Bounds.Height;
        bool compact = _isCompactViewport || (effectiveHeight > 0 && effectiveHeight < 650);

        var row = CenterGrid.RowDefinitions[2];

        if (_viewModel.Footer.IsVisible)
        {
            if (_viewModel.Footer.IsMaximized)
            {
                CenterGrid.RowDefinitions[0].MinHeight = 0;
                CenterGrid.RowDefinitions[0].Height = new GridLength(0, GridUnitType.Pixel);
                CenterGrid.RowDefinitions[1].Height = new GridLength(0, GridUnitType.Pixel);
                if (FooterSplitter != null) FooterSplitter.IsVisible = false;

                row.MinHeight = 0;
                row.MaxHeight = double.PositiveInfinity;
                row.Height = new GridLength(1, GridUnitType.Star);
            }
            else
            {
                double minEditor = compact ? 96 : 160;
                double minFooter = compact ? 90 : 120;
                double maxFooter = effectiveHeight > 0 ? Math.Max(minFooter, effectiveHeight * 0.65) : 700;

                CenterGrid.RowDefinitions[0].MinHeight = minEditor;
                CenterGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
                CenterGrid.RowDefinitions[1].Height = GridLength.Auto;
                if (FooterSplitter != null) FooterSplitter.IsVisible = true;

                row.MinHeight = minFooter;
                row.MaxHeight = maxFooter;
                double h = _lastFooterHeight.Value;
                if (compact && effectiveHeight > 0)
                {
                    h = Math.Clamp(effectiveHeight * 0.35, minFooter, Math.Min(260, maxFooter));
                }
                else
                {
                    h = Math.Clamp(h < minFooter ? 220 : h, minFooter, maxFooter);
                }
                row.Height = new GridLength(h, GridUnitType.Pixel);
            }
        }
        else
        {
            if (row.Height.IsAbsolute && row.Height.Value >= 90)
            {
                _lastFooterHeight = row.Height;
            }
            row.MinHeight = 0;
            row.Height = new GridLength(0, GridUnitType.Pixel);
            CenterGrid.RowDefinitions[0].MinHeight = compact ? 96 : 160;
            CenterGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
            if (FooterSplitter != null) FooterSplitter.IsVisible = false;
        }
    }
}
