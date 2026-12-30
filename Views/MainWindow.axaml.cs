using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Quell.Services;
using Quell.ViewModels;

namespace Quell.Views;

public partial class MainWindow : Window
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const uint WsCaption = 0x00C00000;
    private const uint WsSysMenu = 0x00080000;
    private const long WsExLayered = 0x00080000L;
    private const uint LwaAlpha = 0x00000002;
    private const uint WmStyleChanging = 0x007C;
    private const uint WmNcCalcSize = 0x0083;
    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const int DwmwaTransitionsForceDisabled = 3;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private const double CloseAnimationDurationMs = 170.0;

    [StructLayout(LayoutKind.Sequential)]
    private struct StyleStruct
    {
        public uint StyleOld;
        public uint StyleNew;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int CbSize;
        public Win32Rect RcMonitor;
        public Win32Rect RcWork;
        public uint DwFlags;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MonitorInfo lpmi);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
        => IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        => IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));

    private GridLength _lastSidebarWidth = new(320, GridUnitType.Pixel);
    private GridLength _lastFooterHeight = new(320, GridUnitType.Pixel);
    private MainViewModel? _viewModel;
    private IntPtr _windowHandle;
    private Win32Properties.CustomWndProcHookCallback? _wndProcHook;
    private bool _allowImmediateClose;
    private bool _isClosingAnimationRunning;

    public MainWindow()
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
            CenterGrid.AddHandler(PointerEnteredEvent, (s, e) =>
            {
                if (_viewModel?.Sidebar != null && !_viewModel.Sidebar.IsPinned && _viewModel.Sidebar.IsDockExpanded)
                {
                    _viewModel.Sidebar.IsDockExpanded = false;
                }
            }, RoutingStrategies.Tunnel);

            CenterGrid.AddHandler(PointerPressedEvent, (s, e) =>
            {
                if (_viewModel?.Sidebar != null && !_viewModel.Sidebar.IsPinned && _viewModel.Sidebar.IsDockExpanded)
                {
                    _viewModel.Sidebar.IsDockExpanded = false;
                }
            }, RoutingStrategies.Tunnel);
        }

        // Global Tunneling Key Handler: intercepts application shortcuts (Ctrl+B, F5, Ctrl+J, etc.)
        // at the Window root level before any child control (e.g. AvaloniaEdit TextEditor) can swallow them!
        AddHandler(KeyDownEvent, OnWindowKeyDownTunnel, RoutingStrategies.Tunnel);

        UpdateGpuModeClass();
        HardwareGraphicsService.Instance.RenderingModeChanged += (s, e) => Avalonia.Threading.Dispatcher.UIThread.Post(UpdateGpuModeClass);
        Closing += (_, _) =>
        {
            try
            {
                Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.DisconnectAllAsync().GetAwaiter().GetResult();
            }
            catch { }
        };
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

        UpdateDwmTransitions(disableNativeTransitions: !isGpu);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        InitializeNativeWindowTransitions();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (OperatingSystem.IsWindows() && _wndProcHook != null)
        {
            Win32Properties.RemoveWndProcHookCallback(this, _wndProcHook);
            _wndProcHook = null;
        }

        _windowHandle = IntPtr.Zero;
        base.OnClosed(e);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);

        if (e.Cancel || _allowImmediateClose)
        {
            return;
        }

        // Skip custom close motion in CPU mode, when minimized/hidden, or during OS/app shutdown.
        bool shouldAnimate = HardwareGraphicsService.Instance.IsGpuMotionActive &&
                             IsVisible &&
                             WindowState != WindowState.Minimized &&
                             e.CloseReason is not (WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown);

        if (!shouldAnimate)
        {
            return;
        }

        e.Cancel = true;

        if (_isClosingAnimationRunning)
        {
            return;
        }

        _isClosingAnimationRunning = true;
        _ = RunCloseAnimationAndCloseAsync();
    }

    private void InitializeNativeWindowTransitions()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        _windowHandle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (_windowHandle == IntPtr.Zero)
        {
            return;
        }

        // Avalonia 12's WindowDecorations="BorderOnly" strips WS_DLGFRAME and WS_SYSMENU
        // both initially and whenever WindowState changes, which disables native DWM
        // minimize/restore/maximize animations. Preserve those flags via WM_STYLECHANGING
        // while handling WM_NCCALCSIZE so no 8px non-client border hides the bottom rounded corners.
        if (_wndProcHook == null)
        {
            _wndProcHook = OnWin32WndProcHook;
            Win32Properties.AddWndProcHookCallback(this, _wndProcHook);
        }

        EnsureCaptionAndSysMenuStyles(_windowHandle);
        ApplyRoundedWindowCorners(_windowHandle);
        UpdateDwmTransitions(disableNativeTransitions: !HardwareGraphicsService.Instance.IsGpuMotionActive);
        SetWindowPos(
            _windowHandle,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    private static void ApplyRoundedWindowCorners(IntPtr hwnd)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return;
        }

        int cornerPreference = DwmwcpRound;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPreference, sizeof(int));
    }

    private IntPtr OnWin32WndProcHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmStyleChanging && wParam.ToInt64() == GwlStyle && lParam != IntPtr.Zero)
        {
            var styleStruct = Marshal.PtrToStructure<StyleStruct>(lParam);
            uint updated = styleStruct.StyleNew | WsCaption | WsSysMenu;
            if (updated != styleStruct.StyleNew)
            {
                styleStruct.StyleNew = updated;
                Marshal.StructureToPtr(styleStruct, lParam, false);
            }
        }
        else if (msg == WmNcCalcSize && wParam != IntPtr.Zero && lParam != IntPtr.Zero)
        {
            // Removing the non-client frame aligns the rendered surface flush with the DWM rounded
            // window bounds on all four corners. When maximized, clamp rgrc[0] to rcWork so nothing
            // clips off-screen or covers the taskbar.
            if (IsZoomed(hWnd))
            {
                IntPtr monitor = MonitorFromWindow(hWnd, MonitorDefaultToNearest);
                var info = new MonitorInfo { CbSize = Marshal.SizeOf<MonitorInfo>() };
                if (monitor != IntPtr.Zero && GetMonitorInfoW(monitor, ref info))
                {
                    Marshal.StructureToPtr(info.RcWork, lParam, false);
                }
            }

            handled = true;
            return IntPtr.Zero;
        }

        return IntPtr.Zero;
    }

    private static void EnsureCaptionAndSysMenuStyles(IntPtr hwnd)
    {
        long currentStyle = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
        long targetStyle = currentStyle | WsCaption | WsSysMenu;
        if (targetStyle != currentStyle)
        {
            SetWindowLongPtr(hwnd, GwlStyle, new IntPtr(targetStyle));
        }
    }

    private void UpdateDwmTransitions(bool disableNativeTransitions)
    {
        if (!OperatingSystem.IsWindows() || _windowHandle == IntPtr.Zero)
        {
            return;
        }

        int value = disableNativeTransitions ? 1 : 0;
        _ = DwmSetWindowAttribute(_windowHandle, DwmwaTransitionsForceDisabled, ref value, sizeof(int));
    }

    private async Task RunCloseAnimationAndCloseAsync()
    {
        try
        {
            Control? root = WindowRootGrid ?? Content as Control;
            ScaleTransform? scaleTransform = null;
            TranslateTransform? translateTransform = null;

            if (root != null)
            {
                root.IsHitTestVisible = false;
                root.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
                scaleTransform = new ScaleTransform(1.0, 1.0);
                translateTransform = new TranslateTransform(0.0, 0.0);
                var group = new TransformGroup();
                group.Children.Add(scaleTransform);
                group.Children.Add(translateTransform);
                root.RenderTransform = group;
            }

            bool useWin32LayeredFade = OperatingSystem.IsWindows() && _windowHandle != IntPtr.Zero;
            if (useWin32LayeredFade)
            {
                // Apply WS_EX_LAYERED transiently only during close so DXGI swap chain latency
                // is completely unaffected during normal editing sessions.
                long exStyle = GetWindowLongPtr(_windowHandle, GwlExStyle).ToInt64();
                if ((exStyle & WsExLayered) == 0)
                {
                    SetWindowLongPtr(_windowHandle, GwlExStyle, new IntPtr(exStyle | WsExLayered));
                }
                SetLayeredWindowAttributes(_windowHandle, 0, 255, LwaAlpha);
            }

            var stopwatch = Stopwatch.StartNew();
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool animationFinished = false;

            void Step(TimeSpan _)
            {
                if (animationFinished || (useWin32LayeredFade && _windowHandle == IntPtr.Zero))
                {
                    return;
                }

                double progress = Math.Clamp(stopwatch.Elapsed.TotalMilliseconds / CloseAnimationDurationMs, 0.0, 1.0);
                double eased = progress * progress; // Quadratic ease-in for a crisp exit

                if (useWin32LayeredFade)
                {
                    byte alpha = (byte)Math.Round(255.0 * (1.0 - eased));
                    SetLayeredWindowAttributes(_windowHandle, 0, alpha, LwaAlpha);
                }
                else if (root != null)
                {
                    root.Opacity = 1.0 - eased;
                }

                if (scaleTransform != null && translateTransform != null)
                {
                    double scale = 1.0 - (0.035 * eased);
                    scaleTransform.ScaleX = scale;
                    scaleTransform.ScaleY = scale;
                    translateTransform.Y = 12.0 * eased;
                }

                if (progress >= 1.0)
                {
                    animationFinished = true;
                    tcs.TrySetResult();
                }
                else
                {
                    RequestAnimationFrame(Step);
                }
            }

            RequestAnimationFrame(Step);

            // Guarantee completion even if vsync stops firing (e.g., monitor sleep / headless)
            using (var timeoutCts = new System.Threading.CancellationTokenSource())
            {
                var delayTask = Task.Delay((int)CloseAnimationDurationMs + 220, timeoutCts.Token);
                await Task.WhenAny(tcs.Task, delayTask);
                timeoutCts.Cancel();
            }

            animationFinished = true;

            if (useWin32LayeredFade && _windowHandle != IntPtr.Zero)
            {
                SetLayeredWindowAttributes(_windowHandle, 0, 0, LwaAlpha);
                // Prevent DWM from playing a second native close animation after fading to zero
                UpdateDwmTransitions(disableNativeTransitions: true);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainWindow] Close animation error: {ex.Message}");
        }
        finally
        {
            _allowImmediateClose = true;
            _isClosingAnimationRunning = false;
            Dispatcher.UIThread.Post(Close);
        }
    }

    private void OnWindowKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        HandleApplicationShortcut(e);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel != null)
        {
            _viewModel.Sidebar.PropertyChanged -= OnSidebarPropertyChanged;
            _viewModel.Footer.PropertyChanged -= OnFooterPropertyChanged;
        }

        _viewModel = DataContext as MainViewModel;

        if (_viewModel != null)
        {
            _viewModel.Sidebar.PropertyChanged += OnSidebarPropertyChanged;
            _viewModel.Footer.PropertyChanged += OnFooterPropertyChanged;
            UpdateSidebarLayout();
            UpdateFooterLayout();
        }
    }

    private void OnSidebarPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SidebarViewModel.IsVisible) ||
            e.PropertyName == nameof(SidebarViewModel.IsPinned) ||
            e.PropertyName == nameof(SidebarViewModel.IsDockExpanded) ||
            e.PropertyName == nameof(SidebarViewModel.IsExpanded))
        {
            UpdateSidebarLayout();
        }
    }

    private void OnFooterPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FooterViewModel.IsVisible) || e.PropertyName == nameof(FooterViewModel.IsMaximized))
        {
            UpdateFooterLayout();
        }
    }

    private void OnSidebarSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        if (MainGrid == null || MainGrid.ColumnDefinitions.Count < 3) return;

        var col0 = MainGrid.ColumnDefinitions[0];
        if (col0.Width.IsAbsolute && col0.Width.Value >= 220)
        {
            _lastSidebarWidth = col0.Width;
        }

        // Always ensure center workspace remains Star (*) so it dynamically fills space!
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

        // Always ensure document editor remains Star (*) so it dynamically fills space!
        CenterGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
    }

    public void UpdateSidebarLayout()
    {
        if (_viewModel == null || MainGrid == null || MainGrid.ColumnDefinitions.Count < 3) return;
        var col = MainGrid.ColumnDefinitions[0];

        if (_viewModel.Sidebar.IsVisible)
        {
            col.MinWidth = 56;
            col.MaxWidth = 450;
            if (_viewModel.Sidebar.IsExpanded)
            {
                col.MinWidth = 220;
                col.MaxWidth = 450;
                double w = _lastSidebarWidth.Value >= 220 ? _lastSidebarWidth.Value : 320;
                if (w > 450) w = 450;
                col.Width = new GridLength(w, GridUnitType.Pixel);
                if (SidebarSplitter != null) SidebarSplitter.IsVisible = true;
            }
            else
            {
                col.MinWidth = 56;
                col.MaxWidth = 450;
                col.Width = new GridLength(56, GridUnitType.Pixel);
                if (SidebarSplitter != null) SidebarSplitter.IsVisible = false;
            }
        }
        else
        {
            if (col.Width.IsAbsolute && col.Width.Value >= 160)
            {
                _lastSidebarWidth = col.Width;
            }
            col.MinWidth = 0;
            col.Width = new GridLength(0, GridUnitType.Pixel);
        }

        // Ensure center workspace takes all remaining horizontal space
        MainGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
    }

    public void UpdateFooterLayout()
    {
        if (_viewModel == null || CenterGrid == null || CenterGrid.RowDefinitions.Count < 3) return;
        var row = CenterGrid.RowDefinitions[2];

        if (_viewModel.Footer.IsVisible)
        {
            if (_viewModel.Footer.IsMaximized)
            {
                // Maximize Footer / Excel to fill entire workspace height
                CenterGrid.RowDefinitions[0].MinHeight = 0;
                CenterGrid.RowDefinitions[0].Height = new GridLength(0, GridUnitType.Pixel);
                CenterGrid.RowDefinitions[1].Height = new GridLength(0, GridUnitType.Pixel);
                if (FooterSplitter != null)
                {
                    FooterSplitter.IsVisible = false;
                }

                row.MinHeight = 0;
                row.MaxHeight = double.PositiveInfinity;
                row.Height = new GridLength(1, GridUnitType.Star);
            }
            else
            {
                // Restore standard split workspace layout
                CenterGrid.RowDefinitions[0].MinHeight = 180;
                CenterGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
                CenterGrid.RowDefinitions[1].Height = GridLength.Auto;
                if (FooterSplitter != null)
                {
                    FooterSplitter.IsVisible = true;
                }

                row.MinHeight = 120;
                row.MaxHeight = 850;
                double h = _lastFooterHeight.Value;
                if (h < 120) h = 320;
                if (h > 850) h = 850;
                row.Height = new GridLength(h, GridUnitType.Pixel);
            }
        }
        else
        {
            if (row.Height.IsAbsolute && row.Height.Value >= 100)
            {
                _lastFooterHeight = row.Height;
            }
            row.MinHeight = 0;
            row.Height = new GridLength(0, GridUnitType.Pixel);
            CenterGrid.RowDefinitions[0].MinHeight = 180;
            CenterGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
            if (FooterSplitter != null)
            {
                FooterSplitter.IsVisible = false;
            }
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        HandleApplicationShortcut(e);
    }

    private void HandleApplicationShortcut(KeyEventArgs e)
    {
        if (e.Handled || _viewModel == null) return;

        // If a modal dialog is open, do not execute workspace shortcuts (except Escape)
        if (_viewModel.SettingsModal.IsOpen || _viewModel.ConnectModal.IsOpen || _viewModel.ConfirmModal.IsOpen || _viewModel.ExportModal.IsOpen || _viewModel.DiagramModal.IsOpen || _viewModel.ImportModal.IsOpen || _viewModel.UserManagementModal.IsOpen || _viewModel.DryRunModal.IsOpen || _viewModel.SaveQueryModal.IsOpen || _viewModel.CreateFolderModal.IsOpen)
        {
            if (e.Key == Key.Escape)
            {
                if (_viewModel.CreateFolderModal.IsOpen)
                {
                    _viewModel.CreateFolderModal.CancelCommand.Execute(null);
                    e.Handled = true;
                }
                else if (_viewModel.SaveQueryModal.IsOpen)
                {
                    _viewModel.SaveQueryModal.CancelCommand.Execute(null);
                    e.Handled = true;
                }
                else if (_viewModel.DryRunModal.IsOpen)
                {
                    _viewModel.DryRunModal.CancelCommand.Execute(null);
                    e.Handled = true;
                }
                else if (_viewModel.UserManagementModal.IsOpen)
                {
                    _viewModel.UserManagementModal.IsOpen = false;
                    e.Handled = true;
                }
                else if (_viewModel.DiagramModal.IsOpen)
                {
                    _viewModel.DiagramModal.IsOpen = false;
                    e.Handled = true;
                }
                else if (_viewModel.ImportModal.IsOpen)
                {
                    _viewModel.ImportModal.IsOpen = false;
                    e.Handled = true;
                }
                else if (_viewModel.ConnectModal.IsOpen)
                {
                    _viewModel.ConnectModal.IsOpen = false;
                    e.Handled = true;
                }
                else if (_viewModel.ConfirmModal.IsOpen)
                {
                    _viewModel.ConfirmModal.IsOpen = false;
                    e.Handled = true;
                }
                else if (_viewModel.ExportModal.IsOpen)
                {
                    _viewModel.ExportModal.IsOpen = false;
                    e.Handled = true;
                }
                else if (_viewModel.SettingsModal.IsOpen)
                {
                    _viewModel.SettingsModal.CloseCommand.Execute(null);
                    e.Handled = true;
                }
                else if (_viewModel.Sidebar.IsExpanded)
                {
                    _viewModel.Sidebar.CollapseDock();
                    e.Handled = true;
                }
            }

            return;
        }

        // Toggle Application Menu Strip in Navbar (Alt+M or F10)
        if ((e.Key == Key.M && (e.KeyModifiers == KeyModifiers.Alt || e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Alt))) || e.Key == Key.F10)
        {
            _viewModel.Navbar.ToggleNavMenu();
            e.Handled = true;

        }

        // Toggle or Close Explorer Sidebar (Ctrl+B)
        if (ShortcutService.Instance.IsMatch(ShortcutActions.ToggleSidebar, e) || 
            (e.Key == Key.B && e.KeyModifiers == KeyModifiers.Control))
        {
            _viewModel.ToggleSidebarCommand.Execute(null);
            e.Handled = true;

        }

        // Toggle Fullscreen Table/Footer
        if (ShortcutService.Instance.IsMatch(ShortcutActions.ToggleFullscreen, e) ||
            e.Key == Key.F11 || (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Key == Key.F))
        {
            _viewModel.ToggleFooterMaximizedCommand.Execute(null);
            e.Handled = true;

        }

        // Dry Run / Preview Impact (Shift+F5) — opens safe isolated Dry Run modal (checked before plain F5)
        if (ShortcutService.Instance.IsMatch(ShortcutActions.DryRunQuery, e) ||
            (e.Key == Key.F5 && e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
        {
            _viewModel.OpenDryRunModalCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // Run active SQL query
        if (ShortcutService.Instance.IsMatch(ShortcutActions.RunQuery, e) || e.Key == Key.F5)
        {
            _viewModel.ExecuteQueryCommand.Execute(null);
            e.Handled = true;

        }

        // Save current query
        if (ShortcutService.Instance.IsMatch(ShortcutActions.SaveQuery, e) || (e.Key == Key.S && e.KeyModifiers == KeyModifiers.Control))
        {
            _viewModel.SaveQueryCommand.Execute(null);
            e.Handled = true;

        }

        // New query tab
        if (ShortcutService.Instance.IsMatch(ShortcutActions.NewTab, e) || (e.Key == Key.N && e.KeyModifiers == KeyModifiers.Control))
        {
            _viewModel.Editor.AddTabCommand.Execute(null);
            e.Handled = true;

        }

        // Close query tab
        if (ShortcutService.Instance.IsMatch(ShortcutActions.CloseTab, e) || (e.Key == Key.W && e.KeyModifiers == KeyModifiers.Control))
        {
            if (_viewModel.Editor.SelectedTab != null)
            {
                _viewModel.Editor.CloseTabCommand.Execute(_viewModel.Editor.SelectedTab);
                e.Handled = true;
    
            }
        }

        // Connect Database
        if (ShortcutService.Instance.IsMatch(ShortcutActions.ConnectDatabase, e) || (e.Key == Key.O && e.KeyModifiers == KeyModifiers.Control))
        {
            _viewModel.ConnectModal.IsOpen = true;
            e.Handled = true;

        }

        // Toggle Footer
        if (ShortcutService.Instance.IsMatch(ShortcutActions.ToggleFooter, e) || (e.Key == Key.J && e.KeyModifiers == KeyModifiers.Control))
        {
            _viewModel.ToggleFooterCommand.Execute(null);
            e.Handled = true;

        }

        // Toggle Terminal (Ctrl+` or Ctrl+Tilde)
        if (ShortcutService.Instance.IsMatch(ShortcutActions.ToggleTerminal, e) || 
            (e.KeyModifiers == KeyModifiers.Control && (e.Key == Key.Oem3 || e.Key == Key.OemTilde)))
        {
            _viewModel.ToggleTerminalCommand.Execute(null);
            e.Handled = true;

        }

        // Run in Terminal (Ctrl+Shift+Enter)
        if (ShortcutService.Instance.IsMatch(ShortcutActions.RunInTerminal, e) || 
            (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.Enter))
        {
            _viewModel.RunSelectionInTerminalCommand.Execute(null);
            e.Handled = true;

        }

        // Export Data
        if (ShortcutService.Instance.IsMatch(ShortcutActions.ExportData, e) || (e.Key == Key.E && e.KeyModifiers == KeyModifiers.Control))
        {
            _viewModel.OpenExportResultsModalCommand.Execute(null);
            e.Handled = true;

        }

        // Import Data (Ctrl+I)
        if (ShortcutService.Instance.IsMatch(ShortcutActions.ImportData, e) || (e.Key == Key.I && e.KeyModifiers == KeyModifiers.Control))
        {
            _viewModel.OpenImportModalCommand.Execute(null);
            e.Handled = true;

        }

        // Open Settings
        if (ShortcutService.Instance.IsMatch(ShortcutActions.OpenSettings, e) || (e.Key == Key.OemComma && e.KeyModifiers == KeyModifiers.Control))
        {
            _viewModel.SettingsModal.OpenCommand.Execute(null);
            e.Handled = true;

        }

        // Zoom In SQL Editor Text
        if (ShortcutService.Instance.IsMatch(ShortcutActions.ZoomIn, e) || (e.KeyModifiers.HasFlag(KeyModifiers.Control) && (e.Key is Key.OemPlus or Key.Add)))
        {
            MainEditor?.ZoomIn();
            e.Handled = true;

        }

        // Zoom Out SQL Editor Text
        if (ShortcutService.Instance.IsMatch(ShortcutActions.ZoomOut, e) || (e.KeyModifiers.HasFlag(KeyModifiers.Control) && (e.Key is Key.OemMinus or Key.Subtract)))
        {
            MainEditor?.ZoomOut();
            e.Handled = true;

        }

        // Reset SQL Editor Zoom
        if (ShortcutService.Instance.IsMatch(ShortcutActions.ResetZoom, e) || (e.KeyModifiers.HasFlag(KeyModifiers.Control) && (e.Key is Key.D0 or Key.NumPad0)))
        {
            MainEditor?.ResetZoom();
            e.Handled = true;

        }

        // Escape: close navbar menu if open, or restore footer if maximized
        if (e.Key == Key.Escape)
        {
            if (_viewModel.Navbar.IsNavMenuOpen)
            {
                _viewModel.Navbar.IsNavMenuOpen = false;
                e.Handled = true;
    
            }

            if (_viewModel.Footer.IsMaximized)
            {
                _viewModel.Footer.IsMaximized = false;
                e.Handled = true;
            }
        }
    }
}
