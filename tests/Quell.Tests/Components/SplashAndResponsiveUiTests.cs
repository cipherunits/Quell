using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Quell.Components;
using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;
using Quell.Views;

namespace Quell.Tests.Components;

/// <summary>
/// Runtime & asset verification tests for the new Splash Screen artwork/layout,
/// cross-platform full-bleed dock/taskbar icons, Navbar/Sidebar sub-components,
/// and mobile-viewport modal clamping without horizontal overflow.
/// </summary>
[Collection("GlobalState")]
public sealed class SplashAndResponsiveUiTests : IDisposable
{
    public void Dispose()
    {
        DatabaseMetadataService.Instance.ClearAllCaches();
        DatabaseSessionService.Instance.DisconnectAllAsync().GetAwaiter().GetResult();
        SqlKeywordsService.Instance.ClearActiveTables();
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Quell.csproj")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Quell.csproj root directory.");
    }

    private static void RealizeTemplates(Control root)
    {
        if (root is TemplatedControl tc)
        {
            tc.ApplyTemplate();
        }
        if (root is ContentControl cc)
        {
            cc.Presenter?.UpdateChild();
        }
        if (root is ModalOverlayComponent moc)
        {
            moc.ContentPresenterPart?.UpdateChild();
        }
        if (root is ScrollViewer sv)
        {
            sv.Presenter?.UpdateChild();
        }
        foreach (var child in root.GetVisualChildren().OfType<Control>().ToList())
        {
            RealizeTemplates(child);
        }
    }

    [Fact]
    public void SplashScreenWindow_LoadsNewArtwork_UpdatesProgress_AndKeepsFooterCompact()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var splashWin = new SplashScreenWindow();

            Assert.Equal(720, splashWin.Width);
            Assert.Equal(400, splashWin.Height);
            Assert.True(splashWin.ShowInTaskbar);
            Assert.NotNull(splashWin.Icon);
            Assert.NotNull(splashWin.Background);

            var card = Assert.IsType<SplashScreenCardComponent>(splashWin.Content);
            card.DataContext = splashWin.ViewModel;

            // Update progress and verify ViewModel + visual bindings update synchronously
            splashWin.UpdateProgress(64, "Loading workspace...", "Caching SQL metadata");
            Assert.Equal(64, splashWin.ViewModel.ProgressValue);
            Assert.Equal("Loading workspace...", splashWin.ViewModel.StatusText);
            Assert.Equal("Caching SQL metadata", splashWin.ViewModel.SubStatusText);

            RealizeTemplates(card);
            card.Measure(new Size(720, 400));
            card.Arrange(new Rect(0, 0, 720, 400));

            // Artwork image must load cleanly from avares://Quell/Assets/Images/quell_splash.jpg
            var artwork = card.FindControl<Image>("SplashArtworkImage");
            Assert.NotNull(artwork);
            Assert.NotNull(artwork!.Source);
            Assert.True(artwork.Bounds.Width >= 716, $"Expected splash artwork width >= 716, got {artwork.Bounds.Width}");
            Assert.True(artwork.Bounds.Height >= 396, $"Expected splash artwork height >= 396, got {artwork.Bounds.Height}");

            // Progress bar reflects bound value
            var progressBar = card.GetVisualDescendants().OfType<ProgressBar>().Single();
            Assert.Equal(64, progressBar.Value);

            // Bottom loading overlay stays compact (< 95px) so center logo & brand text remain unobstructed
            var outerGrid = card.GetVisualDescendants().OfType<Grid>().First();
            var loadingFooter = outerGrid.Children.OfType<Border>().Single();
            Assert.True(loadingFooter.Bounds.Height > 20 && loadingFooter.Bounds.Height < 95,
                $"Expected compact splash loading strip (< 95px), got {loadingFooter.Bounds.Height}px.");
        });
    }

    [Fact]
    public void CrossPlatformIcons_AreHighResolution_AndTightlyFramedForLargerDockPresence()
    {
        var root = FindRepoRoot();

        // 1. Assets/quell_icon.png must be 512x512 RGBA PNG with >= 94% vertical fill
        var appPngPath = Path.Combine(root, "Assets", "quell_icon.png");
        AssertPngDimensionsAndTightFill(appPngPath, expectedWidth: 512, expectedHeight: 512, minVerticalFillRatio: 0.94);

        // 2. Linux hicolor 256x256 & 512x512 must be tightly framed (>= 94% vertical fill)
        AssertPngDimensionsAndTightFill(
            Path.Combine(root, "packaging", "icons", "hicolor", "256x256", "apps", "quell.png"),
            expectedWidth: 256, expectedHeight: 256, minVerticalFillRatio: 0.94);
        AssertPngDimensionsAndTightFill(
            Path.Combine(root, "packaging", "icons", "hicolor", "512x512", "apps", "quell.png"),
            expectedWidth: 512, expectedHeight: 512, minVerticalFillRatio: 0.94);

        // 3. macOS iconset 256x256 & 1024x1024 must be tightly framed (>= 93% vertical fill)
        AssertPngDimensionsAndTightFill(
            Path.Combine(root, "packaging", "icons", "macos", "quell.iconset", "icon_256x256.png"),
            expectedWidth: 256, expectedHeight: 256, minVerticalFillRatio: 0.93);
        AssertPngDimensionsAndTightFill(
            Path.Combine(root, "packaging", "icons", "macos", "quell.iconset", "icon_512x512@2x.png"),
            expectedWidth: 1024, expectedHeight: 1024, minVerticalFillRatio: 0.93);

        // 4. Windows ICO 256x256 embedded PNG frame must also be tightly framed (>= 94% vertical fill)
        var icoBytes = File.ReadAllBytes(Path.Combine(root, "Assets", "quell_icon.ico"));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.AsSpan(4, 2));
        byte[]? png256 = null;
        for (int i = 0; i < count; i++)
        {
            int off = 6 + (i * 16);
            int w = icoBytes[off] == 0 ? 256 : icoBytes[off];
            if (w == 256)
            {
                int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(icoBytes.AsSpan(off + 8, 4));
                int imgOff = (int)BinaryPrimitives.ReadUInt32LittleEndian(icoBytes.AsSpan(off + 12, 4));
                png256 = icoBytes.AsSpan(imgOff, size).ToArray();
                break;
            }
        }

        Assert.NotNull(png256);
        AvaloniaUiTestHost.Run(() =>
        {
            using var ms = new MemoryStream(png256!);
            using var bmp = new Bitmap(ms);
            Assert.Equal(256, bmp.PixelSize.Width);
            Assert.Equal(256, bmp.PixelSize.Height);
            double verticalFill = MeasureVerticalAlphaFillRatio(bmp);
            Assert.True(verticalFill >= 0.94, $"Expected Windows ICO 256px vertical fill >= 94%, got {verticalFill:P1}");
        });
    }

    [Fact]
    public void AllElevenModals_FitInsideMobileViewport_WithoutHorizontalOverflow()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new MainViewModel();
            var host = new ModalHostOverlayComponent { DataContext = vm };
            var panel = Assert.IsType<Panel>(host.Content);

            var openActions = new (string Name, Action Open, Action Close, UserControl Modal)[]
            {
                ("ConnectModal", () => vm.ConnectModal.IsOpen = true, () => vm.ConnectModal.CloseCommand.Execute(null), panel.Children.OfType<ConnectDatabaseModalComponent>().Single()),
                ("ConfirmModal", () => { vm.ConfirmModal.Title = "Confirm"; vm.ConfirmModal.Message = "Proceed?"; vm.ConfirmModal.IsOpen = true; }, () => vm.ConfirmModal.CancelCommand.Execute(null), panel.Children.OfType<ConfirmActionModalComponent>().Single()),
                ("ExportModal", () => vm.ExportModal.IsOpen = true, () => vm.ExportModal.CloseCommand.Execute(null), panel.Children.OfType<ExportDataModalComponent>().Single()),
                ("SettingsModal", () => vm.SettingsModal.IsOpen = true, () => vm.SettingsModal.CloseCommand.Execute(null), panel.Children.OfType<SettingsModalComponent>().Single()),
                ("EditCellModal", () => vm.SampleQueryResult.EditCellModal.IsOpen = true, () => vm.SampleQueryResult.EditCellModal.CancelCommand.Execute(null), panel.Children.OfType<EditCellModalComponent>().Single()),
                ("DiagramModal", () => vm.DiagramModal.IsOpen = true, () => vm.DiagramModal.CloseCommand.Execute(null), panel.Children.OfType<DatabaseDiagramModalComponent>().Single()),
                ("UpdateModal", () => vm.UpdateModal.IsOpen = true, () => vm.UpdateModal.DismissCommand.Execute(null), panel.Children.OfType<UpdateModalComponent>().Single()),
                ("ImportModal", () => vm.ImportModal.IsOpen = true, () => vm.ImportModal.CloseCommand.Execute(null), panel.Children.OfType<ImportDataModalComponent>().Single()),
                ("ForeignKeyInspectorModal", () => vm.SampleQueryResult.ForeignKeyInspectorModal.IsOpen = true, () => vm.SampleQueryResult.ForeignKeyInspectorModal.CloseCommand.Execute(null), panel.Children.OfType<ForeignKeyInspectorModalComponent>().Single()),
                ("UserManagementModal", () => vm.UserManagementModal.IsOpen = true, () => vm.UserManagementModal.CloseCommand.Execute(null), panel.Children.OfType<UserManagementModalComponent>().Single()),
                ("DryRunModal", () => vm.DryRunModal.IsOpen = true, () => vm.DryRunModal.CancelCommand.Execute(null), panel.Children.OfType<DryRunModalComponent>().Single())
            };

            const double mobileWidth = 390.0;
            const double mobileHeight = 844.0;

            foreach (var (name, open, close, modal) in openActions)
            {
                open();
                var overlay = Assert.IsType<ModalOverlayComponent>(modal.Content);
                RealizeTemplates(modal);
                modal.Measure(new Size(mobileWidth, mobileHeight));
                modal.Arrange(new Rect(0, 0, mobileWidth, mobileHeight));

                Assert.NotNull(overlay.DialogCardPart);
                Assert.True(overlay.DialogCardPart!.Bounds.Width > 200 && overlay.DialogCardPart.Bounds.Width <= mobileWidth,
                    $"{name} overflowed or collapsed on 390px mobile viewport: width={overlay.DialogCardPart.Bounds.Width}px");
                Assert.True(overlay.DialogCardPart.Bounds.Height > 80 && overlay.DialogCardPart.Bounds.Height <= mobileHeight,
                    $"{name} height out of bounds on 844px mobile viewport: height={overlay.DialogCardPart.Bounds.Height}px");

                close();
            }

            host.DataContext = null;
        });
    }

    [Fact]
    public void NavbarHamburger_SwitcherFlyout_AndSidebarRailLayout_OperateCleanly()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new MainViewModel();

            // 1. Navbar hamburger toggles menu-open class & exposes DatabaseSwitcher flyout + 20x20 brand logo
            var navbar = new NavbarComponent { DataContext = vm.Navbar };
            RealizeTemplates(navbar);
            navbar.Measure(new Size(1280, 36));
            navbar.Arrange(new Rect(0, 0, 1280, 36));

            var menuContainer = navbar.FindControl<Border>("NavMenuContainer")!;
            Assert.DoesNotContain("menu-open", menuContainer.Classes);

            navbar.OnHamburgerClicked(null, new Avalonia.Interactivity.RoutedEventArgs());
            Assert.True(vm.Navbar.IsNavMenuOpen);
            Assert.Contains("menu-open", menuContainer.Classes);

            navbar.OnHamburgerClicked(null, new Avalonia.Interactivity.RoutedEventArgs());
            Assert.False(vm.Navbar.IsNavMenuOpen);
            Assert.DoesNotContain("menu-open", menuContainer.Classes);

            var switcher = navbar.FindControl<NavbarDatabaseSwitcherComponent>("DatabaseSwitcher")!;
            var switcherBtn = switcher.FindControl<Button>("DatabaseSwitcherButton")!;
            Assert.NotNull(switcherBtn.Flyout);

            var logoImg = navbar.GetVisualDescendants().OfType<Image>().FirstOrDefault();
            Assert.NotNull(logoImg);
            Assert.Equal(20, logoImg!.Width);
            Assert.Equal(20, logoImg.Height);

            // 2. Sidebar rail renders at 56px width alongside expanded drawer panel
            vm.Sidebar.IsVisible = true;
            vm.Sidebar.IsDockExpanded = true;
            var sidebar = new SidebarComponent { DataContext = vm.Sidebar };
            RealizeTemplates(sidebar);
            sidebar.Measure(new Size(320, 720));
            sidebar.Arrange(new Rect(0, 0, 320, 720));

            var iconRail = sidebar.GetVisualDescendants().OfType<SidebarIconRailComponent>().Single();
            var explorerPanel = sidebar.FindControl<SidebarExplorerPanelComponent>("ExplorerPanel")!;
            Assert.Equal(56, iconRail.Bounds.Width);
            Assert.True(explorerPanel.IsVisible);
            Assert.True(explorerPanel.Bounds.Width > 240, $"Expected Explorer drawer width > 240, got {explorerPanel.Bounds.Width}");

            navbar.DataContext = null;
            sidebar.DataContext = null;
        });
    }

    private static void AssertPngDimensionsAndTightFill(string path, int expectedWidth, int expectedHeight, double minVerticalFillRatio)
    {
        Assert.True(File.Exists(path), $"Icon file missing: {path}");
        AvaloniaUiTestHost.Run(() =>
        {
            using var bmp = new Bitmap(path);
            Assert.Equal(expectedWidth, bmp.PixelSize.Width);
            Assert.Equal(expectedHeight, bmp.PixelSize.Height);
            double fill = MeasureVerticalAlphaFillRatio(bmp);
            Assert.True(fill >= minVerticalFillRatio,
                $"Expected {Path.GetFileName(path)} vertical fill >= {minVerticalFillRatio:P0}, got {fill:P1}");
        });
    }

    private static double MeasureVerticalAlphaFillRatio(Bitmap bitmap)
    {
        int w = bitmap.PixelSize.Width;
        int h = bitmap.PixelSize.Height;
        int stride = w * 4;
        var buffer = new byte[stride * h];
        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(0, 0, w, h), handle.AddrOfPinnedObject(), buffer.Length, stride);
        }
        finally
        {
            handle.Free();
        }

        int minY = h;
        int maxY = -1;
        for (int y = 0; y < h; y++)
        {
            int rowStart = y * stride;
            for (int x = 0; x < w; x++)
            {
                byte alpha = buffer[rowStart + (x * 4) + 3];
                if (alpha > 10)
                {
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                    break;
                }
            }
        }

        if (maxY < minY) return 0.0;
        return (double)(maxY - minY + 1) / h;
    }
}
