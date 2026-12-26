using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Quell.Components;

public partial class WindowChromeControlsComponent : UserControl
{
    private Window? _hostWindow;

    public WindowChromeControlsComponent()
    {
        InitializeComponent();
    }

    private Window? GetHostWindow() => _hostWindow ?? VisualRoot as Window ?? TopLevel.GetTopLevel(this) as Window;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is Window win)
        {
            _hostWindow = win;
            win.PropertyChanged += OnWindowPropertyChanged;
            UpdateWindowState(win.WindowState);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_hostWindow != null)
        {
            _hostWindow.PropertyChanged -= OnWindowPropertyChanged;
            _hostWindow = null;
        }
        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty && e.NewValue is WindowState state)
        {
            UpdateWindowState(state);
        }
    }

    public void UpdateWindowState(WindowState state)
    {
        var isMaximized = state == WindowState.Maximized;
        var maxIcon = this.FindControl<PathIcon>("MaximizeIcon");
        var resIcon = this.FindControl<PathIcon>("RestoreIcon");
        if (maxIcon != null) maxIcon.IsVisible = !isMaximized;
        if (resIcon != null) resIcon.IsVisible = isMaximized;
    }

    private void OnMinimizeClicked(object? sender, RoutedEventArgs e)
    {
        var win = GetHostWindow();
        if (win != null)
        {
            win.WindowState = WindowState.Minimized;
        }
    }

    private void OnMaximizeClicked(object? sender, RoutedEventArgs e)
    {
        var win = GetHostWindow();
        if (win != null)
        {
            win.WindowState = win.WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        GetHostWindow()?.Close();
    }
}
