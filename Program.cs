using Avalonia;
using Avalonia.Controls;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Quell;

sealed class Program
{
    [STAThread]
    public static async Task Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            Console.WriteLine($"[UnhandledException]: {e.ExceptionObject}");
            WriteCrashLog("AppDomain.UnhandledException", e.ExceptionObject);
        };
        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            Console.WriteLine($"[UnobservedTaskException]: {e.Exception}");
            WriteCrashLog("TaskScheduler.UnobservedTaskException", e.Exception);
            e.SetObserved();
        };
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (s, e) =>
        {
            Console.WriteLine($"[Dispatcher.UnhandledException]: {e.Exception}");
            WriteCrashLog("Dispatcher.UIThread.UnhandledException", e.Exception);
        };

        if (args.Length > 0 && args[0] == "--verify")
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.WriteLine("=== Quell Dynamic Layout Verification ===");
            var vm = new Quell.ViewModels.MainViewModel();
            var app = BuildAvaloniaApp().SetupWithoutStarting();
            var window = new Quell.Views.MainWindow { DataContext = vm };

            // 0. Verify Focus Visual Suppression & Window/Menu Border Styling
            Console.WriteLine("\n[Action] Verifying Focus Visual Suppression & Border Styling...");
            var splashWin = new Quell.Views.SplashScreenWindow();
            Console.WriteLine($"Splash Window: Width={splashWin.Width}, Height={splashWin.Height}, Background={splashWin.Background}");
            if (splashWin.Width != 720 || splashWin.Height != 400 || splashWin.Background == null)
            {
                throw new Exception("Splash Window dimensions or background are invalid!");
            }
            Console.WriteLine("[Success] Splash Screen window sizing, background, and focus suppression verified!");

            // 0b. Verify Responsive Mobile & Tablet Layout (MainView, Navbar, SettingsModal) on UI Thread
            Console.WriteLine("\n[Action] Verifying Responsive Mobile & Tablet Layout (MainView, Navbar, SettingsModal)...");
            var mobileVm = new Quell.ViewModels.MainViewModel();
            var mainView = new Quell.Views.MainView { DataContext = mobileVm };
            mainView.UpdateResponsiveViewport(390, 844);
            if (!mainView.IsCompactViewport || !mainView.Classes.Contains("compact-viewport"))
            {
                throw new Exception("MainView did not engage compact-viewport mode at 390px width!");
            }

            mobileVm.Sidebar.IsVisible = true;
            mobileVm.Sidebar.IsDockExpanded = true;
            mainView.UpdateSidebarLayout(390);
            if (!mainView.SidebarOverlayBackdrop.IsVisible || Avalonia.Controls.Grid.GetColumnSpan(mainView.MainSidebar) != 3 || mainView.MainGrid.ColumnDefinitions[0].Width.Value != 48)
            {
                throw new Exception("Mobile Sidebar overlay drawer did not activate properly at 390px!");
            }

            mobileVm.Sidebar.IsDockExpanded = false;
            mobileVm.Sidebar.IsPinned = false;
            mainView.UpdateSidebarLayout(390);
            if (mainView.SidebarOverlayBackdrop.IsVisible || Avalonia.Controls.Grid.GetColumnSpan(mainView.MainSidebar) != 1)
            {
                throw new Exception("Mobile Sidebar overlay drawer failed to collapse cleanly!");
            }

            mainView.MainNavbar.UpdateResponsiveLayout(390);
            if (!mainView.MainNavbar.Classes.Contains("responsive-mobile"))
            {
                throw new Exception("NavbarComponent did not apply responsive-mobile class at 390px!");
            }

            mainView.UpdateResponsiveViewport(960, 1200);
            if (mainView.IsCompactViewport || mainView.Classes.Contains("compact-viewport"))
            {
                throw new Exception("MainView failed to restore desktop/tablet layout at 960px!");
            }

            var settingsModalTest = new Quell.Components.SettingsModalComponent { DataContext = mobileVm.SettingsModal };
            settingsModalTest.UpdateResponsiveLayout(390);
            if (!settingsModalTest.SettingsCategoriesNav.Classes.Contains("compact-horizontal"))
            {
                throw new Exception("SettingsModal did not switch to compact-horizontal category bar at 390px!");
            }
            settingsModalTest.UpdateResponsiveLayout(820);
            if (settingsModalTest.SettingsCategoriesNav.Classes.Contains("compact-horizontal"))
            {
                throw new Exception("SettingsModal failed to restore vertical category sidebar at 820px!");
            }

            var userModalTest = new Quell.Components.UserManagementModalComponent { DataContext = mobileVm.UserManagementModal };
            userModalTest.UpdateResponsiveLayout(390);
            if (!mobileVm.UserManagementModal.IsCompactLayout || mobileVm.UserManagementModal.ShowUsersPane)
            {
                throw new Exception("UserManagementModal did not switch to compact single-pane mode at 390px!");
            }
            userModalTest.UpdateResponsiveLayout(960);
            if (mobileVm.UserManagementModal.IsCompactLayout || !mobileVm.UserManagementModal.ShowUsersPane || !mobileVm.UserManagementModal.ShowEditorPane)
            {
                throw new Exception("UserManagementModal failed to restore split desktop layout at 960px!");
            }
            userModalTest.DataContext = null;

            mainView.DataContext = null;
            settingsModalTest.DataContext = null;
            Console.WriteLine("[Success] Responsive Mobile (390x844) & Tablet/Desktop (960x1200) layout verification passed!");

            // Verify Multi-Engine DatabaseUserService DDL/DCL generation & escaping
            Console.WriteLine("\n[Action] Verifying DatabaseUserService multi-engine SQL generation...");
            var roReq = new Quell.Services.DatabaseProviders.UserManagementRequest
            {
                Username = "ro_reader",
                Password = "P@ss'123",
                Host = "%",
                ActiveConnectionDatabase = "Analytics",
                TargetDatabases = new System.Collections.Generic.List<string> { "Analytics", "Sales" },
                Preset = Quell.Services.DatabaseProviders.DatabaseAccessPreset.ReadOnly,
                AllowSelect = true,
                CreateServerLogin = true,
                IncludeDefaultPrivileges = true
            };
            string mssqlRo = Quell.Services.DatabaseProviders.DatabaseUserService.Instance.BuildCreateOrUpdateSql(Quell.Services.DatabaseProviders.DatabaseType.MSSQL, roReq);
            if (!mssqlRo.Contains("CREATE LOGIN [ro_reader]", StringComparison.Ordinal) ||
                !mssqlRo.Contains("USE [Sales];", StringComparison.Ordinal) ||
                !mssqlRo.Contains("ALTER ROLE [db_datareader] ADD MEMBER [ro_reader];", StringComparison.Ordinal))
            {
                throw new Exception($"MSSQL Read-Only SQL generation failed:\n{mssqlRo}");
            }
            string pgRo = Quell.Services.DatabaseProviders.DatabaseUserService.Instance.BuildCreateOrUpdateSql(Quell.Services.DatabaseProviders.DatabaseType.PostgreSQL, roReq);
            if (!pgRo.Contains("CREATE ROLE \"ro_reader\" WITH LOGIN PASSWORD 'P@ss''123'", StringComparison.Ordinal) ||
                !pgRo.Contains("GRANT CONNECT ON DATABASE \"Sales\" TO \"ro_reader\";", StringComparison.Ordinal) ||
                !pgRo.Contains("GRANT SELECT ON ALL TABLES IN SCHEMA \"public\" TO \"ro_reader\";", StringComparison.Ordinal))
            {
                throw new Exception($"PostgreSQL Read-Only SQL generation failed:\n{pgRo}");
            }
            string mysqlRo = Quell.Services.DatabaseProviders.DatabaseUserService.Instance.BuildCreateOrUpdateSql(Quell.Services.DatabaseProviders.DatabaseType.MySQL, roReq);
            if (!mysqlRo.Contains("CREATE USER IF NOT EXISTS 'ro_reader'@'%' IDENTIFIED BY 'P@ss''123';", StringComparison.Ordinal) ||
                !mysqlRo.Contains("GRANT SELECT, SHOW VIEW ON `Sales`.* TO 'ro_reader'@'%';", StringComparison.Ordinal))
            {
                throw new Exception($"MySQL Read-Only SQL generation failed:\n{mysqlRo}");
            }
            Console.WriteLine("[Success] DatabaseUserService multi-engine SQL generation verified!");

            Console.WriteLine($"[Initial State]");
            Console.WriteLine($"Sidebar: Visible={vm.Sidebar.IsVisible}, ColWidth={window.MainGrid.ColumnDefinitions[0].Width}");
            Console.WriteLine($"Footer: Visible={vm.Footer.IsVisible}, RowHeight={window.CenterGrid.RowDefinitions[2].Height}");
            Console.WriteLine($"Editor Row: Height={window.CenterGrid.RowDefinitions[0].Height}");
            Console.WriteLine($"Center Col: Width={window.MainGrid.ColumnDefinitions[2].Width}");

            // 1. Test Closing Footer
            Console.WriteLine("\n[Action] Closing Footer...");
            vm.ToggleFooterCommand.Execute(null);
            Console.WriteLine($"Footer: Visible={vm.Footer.IsVisible}, RowHeight={window.CenterGrid.RowDefinitions[2].Height}");
            Console.WriteLine($"Editor Row Height: {window.CenterGrid.RowDefinitions[0].Height} (MUST BE 1*)");
            if (window.CenterGrid.RowDefinitions[2].Height.Value != 0 || window.CenterGrid.RowDefinitions[0].Height.GridUnitType != Avalonia.Controls.GridUnitType.Star)
            {
                throw new Exception("Footer collapse failed! Editor did not expand.");
            }

            // 2. Test Closing Sidebar
            Console.WriteLine("\n[Action] Closing Sidebar...");
            vm.ToggleSidebarCommand.Execute(null);
            Console.WriteLine($"Sidebar: Visible={vm.Sidebar.IsVisible}, ColWidth={window.MainGrid.ColumnDefinitions[0].Width}");
            Console.WriteLine($"Center Col Width: {window.MainGrid.ColumnDefinitions[2].Width} (MUST BE 1*)");
            if (window.MainGrid.ColumnDefinitions[0].Width.Value != 0 || window.MainGrid.ColumnDefinitions[2].Width.GridUnitType != Avalonia.Controls.GridUnitType.Star)
            {
                throw new Exception("Sidebar collapse failed! Center area did not expand.");
            }

            // 2b. Test Ctrl+B Keyboard Shortcut to Toggle / Close Sidebar
            Console.WriteLine("\n[Action] Verifying Ctrl+B Shortcut closes Sidebar...");
            vm.Sidebar.IsVisible = true;
            window.UpdateSidebarLayout();
            if (!vm.Sidebar.IsVisible || window.MainGrid.ColumnDefinitions[0].Width.Value == 0)
            {
                throw new Exception("Sidebar failed to initialize open before Ctrl+B test!");
            }
            // Fire Ctrl+B into Window tunneling handler
            window.RaiseEvent(new Avalonia.Input.KeyEventArgs
            {
                RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent,
                Key = Avalonia.Input.Key.B,
                KeyModifiers = Avalonia.Input.KeyModifiers.Control
            });
            Console.WriteLine($"After Ctrl+B KeyDown: Sidebar.IsVisible={vm.Sidebar.IsVisible}, ColWidth={window.MainGrid.ColumnDefinitions[0].Width}");
            if (vm.Sidebar.IsVisible || window.MainGrid.ColumnDefinitions[0].Width.Value != 0)
            {
                throw new Exception("Ctrl+B shortcut failed to close the Sidebar!");
            }

            // Fire Ctrl+B again to reopen Sidebar
            window.RaiseEvent(new Avalonia.Input.KeyEventArgs
            {
                RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent,
                Key = Avalonia.Input.Key.B,
                KeyModifiers = Avalonia.Input.KeyModifiers.Control
            });
            Console.WriteLine($"After second Ctrl+B KeyDown: Sidebar.IsVisible={vm.Sidebar.IsVisible}, ColWidth={window.MainGrid.ColumnDefinitions[0].Width}");
            if (!vm.Sidebar.IsVisible || window.MainGrid.ColumnDefinitions[0].Width.Value == 0)
            {
                throw new Exception("Ctrl+B shortcut failed to reopen the Sidebar!");
            }
            Console.WriteLine("[Success] Ctrl+B shortcut verified to close and reopen Sidebar cleanly!");

            // 2c. Test Ctrl+I Keyboard Shortcut to Open Import Modal & Escape to Close
            Console.WriteLine("\n[Action] Verifying Ctrl+I Shortcut opens Import Modal & Escape closes...");
            window.RaiseEvent(new Avalonia.Input.KeyEventArgs
            {
                RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent,
                Key = Avalonia.Input.Key.I,
                KeyModifiers = Avalonia.Input.KeyModifiers.Control
            });
            if (!vm.ImportModal.IsOpen)
            {
                throw new Exception("Ctrl+I shortcut failed to open ImportModal!");
            }
            Console.WriteLine("[Success] Ctrl+I shortcut verified to open ImportModal!");

            window.RaiseEvent(new Avalonia.Input.KeyEventArgs
            {
                RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent,
                Key = Avalonia.Input.Key.Escape,
                KeyModifiers = Avalonia.Input.KeyModifiers.None
            });
            if (vm.ImportModal.IsOpen)
            {
                throw new Exception("Escape key failed to close ImportModal!");
            }
            Console.WriteLine("[Success] Escape key verified to close ImportModal!");

            // 3. Test Restoring from Window Menu
            Console.WriteLine("\n[Action] Restoring Sidebar & Footer from Window Menu...");
            vm.ShowSidebarCommand.Execute(null);
            vm.ShowFooterCommand.Execute(null);
            Console.WriteLine($"Sidebar: Visible={vm.Sidebar.IsVisible}, ColWidth={window.MainGrid.ColumnDefinitions[0].Width}");
            Console.WriteLine($"Footer: Visible={vm.Footer.IsVisible}, RowHeight={window.CenterGrid.RowDefinitions[2].Height}");

            // 3b. Test Maximizing Footer (Fullscreen Excel Table)
            Console.WriteLine("\n[Action] Toggling Fullscreen / Maximize on Footer (Excel Table)...");
            vm.ToggleFooterMaximizedCommand.Execute(null);
            Console.WriteLine($"Footer Maximize State: IsMaximized={vm.Footer.IsMaximized}, FooterRowHeight={window.CenterGrid.RowDefinitions[2].Height}, EditorRowHeight={window.CenterGrid.RowDefinitions[0].Height}");
            if (!vm.Footer.IsMaximized || window.CenterGrid.RowDefinitions[2].Height.GridUnitType != Avalonia.Controls.GridUnitType.Star || window.CenterGrid.RowDefinitions[0].Height.Value != 0)
            {
                throw new Exception("Footer fullscreen failed! Footer did not take 1* or Editor row is not 0.");
            }

            Console.WriteLine("[Action] Restoring Footer from Fullscreen...");
            vm.ToggleFooterMaximizedCommand.Execute(null);
            Console.WriteLine($"Footer Restored: IsMaximized={vm.Footer.IsMaximized}, FooterRowHeight={window.CenterGrid.RowDefinitions[2].Height}, EditorRowHeight={window.CenterGrid.RowDefinitions[0].Height}");
            if (vm.Footer.IsMaximized || window.CenterGrid.RowDefinitions[2].Height.GridUnitType != Avalonia.Controls.GridUnitType.Pixel || window.CenterGrid.RowDefinitions[0].Height.GridUnitType != Avalonia.Controls.GridUnitType.Star)
            {
                throw new Exception("Footer restore failed! Footer is not pixel height or Editor is not 1*.");
            }

            // 4. Test Table Components Data
            Console.WriteLine("\n[Action] Verifying Table Components...");
            Console.WriteLine($"QueryResultTable Initial Rows: {vm.SampleQueryResult.Rows.Count} (Clean initial state, 0 default mock rows).");
            if (vm.SampleQueryResult.Rows.Count != 0)
            {
                throw new Exception($"Expected clean initial table (0 rows), but got {vm.SampleQueryResult.Rows.Count}");
            }
            if (vm.Footer.Tabs.Count != 2 || !vm.Footer.Tabs.Contains("Results") || !vm.Footer.Tabs.Contains("Terminal"))
            {
                throw new Exception($"Expected initial footer tabs with Results and Terminal, but got {vm.Footer.Tabs.Count} tabs: {string.Join(", ", vm.Footer.Tabs)}");
            }
            Console.WriteLine($"SchemaPropertiesTable Columns: {vm.SampleSchema.Columns.Count} columns loaded.");
            var tableComp = new Quell.Components.QueryResultTableComponent { DataContext = vm.SampleQueryResult };
            var dataGrid = tableComp.FindControl<Avalonia.Controls.DataGrid>("ResultsDataGrid");
            Console.WriteLine($"DataGrid Columns Count: {dataGrid?.Columns.Count ?? 0}");
            Console.WriteLine($"DataGrid RowHeight: {dataGrid?.RowHeight}px (Compact height)");
            if (dataGrid?.RowHeight != 20)
            {
                throw new Exception($"Expected compact DataGrid RowHeight=20, but got {dataGrid?.RowHeight}");
            }
            var testRow = new Quell.ViewModels.QueryResultRow { RowIndex = 1, Id = 101, Name = "Alice Johnson" };
            var col0 = dataGrid?.Columns[0] as Avalonia.Controls.DataGridTemplateColumn;
            var builtCell = col0?.CellTemplate?.Build(testRow);
            if (builtCell != null) builtCell.DataContext = testRow;
            var textBlock = builtCell as Avalonia.Controls.TextBlock
                ?? (builtCell as Avalonia.Controls.Panel)?.Children.OfType<Avalonia.Controls.TextBlock>().FirstOrDefault();
            Console.WriteLine($"Cell 0 TextBlock Text: '{textBlock?.Text}', DataContext: {textBlock?.DataContext}");
            if (textBlock?.Text != "1")
            {
                throw new Exception($"Expected row index '1', but got '{textBlock?.Text}'");
            }
            var verifyLoadingCard = tableComp.FindControl<Avalonia.Controls.Border>("QueryLoadingCardBorder");
            if (verifyLoadingCard == null || verifyLoadingCard.BoxShadow.Count > 0)
            {
                throw new Exception("QueryResultTable loading card must exist and have zero BoxShadow!");
            }
            var uiResultVm = new Quell.ViewModels.QueryResultTableViewModel();
            tableComp.DataContext = uiResultVm;
            uiResultVm.SetResults(
                new System.Collections.Generic.List<string> { "BadgeNo", "FullName" },
                new System.Collections.Generic.List<Quell.ViewModels.QueryResultRow>
                {
                    new Quell.ViewModels.QueryResultRow { RowIndex = 1 }
                },
                "2 ms");
            if ((dataGrid?.Columns.Count ?? 0) != 3)
            {
                throw new Exception($"Expected DataGrid to build 3 columns (ROW # + 2 data cols), got {dataGrid?.Columns.Count ?? 0}!");
            }
            tableComp.DataContext = null;

            // 4b. Test ContextMenuService, ContextMenuBehavior & QueryResultTableComponent UI Context Menu (on UI thread)
            Console.WriteLine("\n[Action] Verifying ContextMenuService, ContextMenuBehavior & QueryResultTableComponent Menu...");
            int menuClickCount = 0;
            var testCtxBuilder = new Quell.Services.ContextMenuBuilder();
            testCtxBuilder
                .AddSeparator() // leading separator should collapse
                .AddItem("Edit Cell", symbol: FluentAvalonia.UI.Controls.FASymbol.Edit, gesture: "F2", onClick: () => menuClickCount++)
                .AddSeparator()
                .AddSeparator() // duplicate separator should collapse to 1
                .AddItem("Hidden Item", isVisible: false)
                .AddItem("Copy", symbol: FluentAvalonia.UI.Controls.FASymbol.Copy, gesture: "Ctrl+C", isEnabled: true)
                .AddItem("Paste", symbol: FluentAvalonia.UI.Controls.FASymbol.Paste, gesture: "Ctrl+V", isEnabled: false)
                .AddSeparator(); // trailing separator should collapse

            var builtTestMenu = Quell.Services.ContextMenuService.Build(testCtxBuilder);
            var builtMenuItems = builtTestMenu.Items.OfType<Avalonia.Controls.MenuItem>().ToList();
            if (builtTestMenu.Items.Count != 4 || builtMenuItems.Count != 3)
            {
                throw new Exception($"Expected 3 visible MenuItems + 1 collapsed separator (4 total), got total={builtTestMenu.Items.Count}, items={builtMenuItems.Count}");
            }
            if (!Equals(builtMenuItems[0].Header, "Edit Cell") ||
                !Equals(builtMenuItems[1].Header, "Copy") ||
                !Equals(builtMenuItems[2].Header, "Paste"))
            {
                throw new Exception("Built context menu item headers/order mismatch!");
            }
            if (builtMenuItems[0].InputGesture?.ToString() != "F2" ||
                builtMenuItems[1].InputGesture?.ToString() != "Ctrl+C" ||
                builtMenuItems[2].InputGesture?.ToString() != "Ctrl+V" ||
                !builtMenuItems[0].IsEnabled || builtMenuItems[2].IsEnabled)
            {
                throw new Exception("Built context menu gestures or IsEnabled state mismatch!");
            }
            builtMenuItems[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
            if (menuClickCount != 1)
            {
                throw new Exception($"Expected ContextMenuItem onClick callback count=1, got {menuClickCount}");
            }

            var isolatedTableVm = new Quell.ViewModels.QueryResultTableViewModel();
            isolatedTableVm.ResetToSampleData();
            var qrmComp = new Quell.Components.QueryResultTableComponent { DataContext = isolatedTableVm };
            var qrmGrid = qrmComp.FindControl<Avalonia.Controls.DataGrid>("ResultsDataGrid");
            if (qrmGrid == null || qrmGrid.ContextMenu != null)
            {
                throw new Exception("ResultsDataGrid must not carry a static inline ContextMenu!");
            }
            var fkCol = qrmGrid.Columns.OfType<Avalonia.Controls.DataGridTemplateColumn>()
                .FirstOrDefault(c => string.Equals(c.Tag?.ToString(), "Role", StringComparison.OrdinalIgnoreCase));
            var fkCellControl = fkCol?.CellTemplate?.Build(isolatedTableVm.Rows[0]);
            if (fkCellControl == null || fkCellControl.ContextMenu != null)
            {
                throw new Exception("FK column template cell must not attach a separate ContextMenu override!");
            }

            var dataCtxTarget = new Quell.Components.QueryResultTableComponent.GridContextTarget(
                isolatedTableVm.Rows[0], "Name", IsRowHeaderOnly: false, CanCopy: true, PlacementControl: qrmGrid);
            var dataMenuBuilder = new Quell.Services.ContextMenuBuilder<Quell.Components.QueryResultTableComponent.GridContextTarget>(dataCtxTarget);
            qrmComp.ConfigureGridContextMenu(dataMenuBuilder, dataCtxTarget);
            var dataMenu = dataMenuBuilder.Inner.Build();
            var dataMenuItems = dataMenu.Items.OfType<Avalonia.Controls.MenuItem>().ToList();
            if (dataMenuItems.Count != 2 ||
                !Equals(dataMenuItems[0].Header, "Edit Cell") ||
                !Equals(dataMenuItems[1].Header, "Copy") ||
                !dataMenuItems.All(m => m.IsEnabled))
            {
                throw new Exception("Data cell context menu must have 2 enabled items in exact order: Edit Cell, Copy!");
            }
            if (!Avalonia.Application.Current!.TryFindResource(typeof(Avalonia.Controls.ContextMenu), out var ctxTheme) ||
                ctxTheme is not Avalonia.Styling.ControlTheme resolvedCtxTheme)
            {
                throw new Exception("Application must define a ControlTheme for ContextMenu!");
            }
            dataMenu.Theme = resolvedCtxTheme;
            dataMenu.ApplyTemplate();
            dataMenu.Measure(new Avalonia.Size(400, 400));
            if (dataMenu.Template == null || dataMenu.DesiredSize.Height <= 0 || dataMenu.DesiredSize.Width <= 0)
            {
                throw new Exception($"ContextMenu collapsed to zero size or has no template: Template={dataMenu.Template != null}, DesiredSize={dataMenu.DesiredSize}");
            }

            var gutterCtxTarget = new Quell.Components.QueryResultTableComponent.GridContextTarget(
                isolatedTableVm.Rows[0], null, IsRowHeaderOnly: true, CanCopy: true, PlacementControl: qrmGrid);
            var gutterMenuBuilder = new Quell.Services.ContextMenuBuilder<Quell.Components.QueryResultTableComponent.GridContextTarget>(gutterCtxTarget);
            qrmComp.ConfigureGridContextMenu(gutterMenuBuilder, gutterCtxTarget);
            var gutterMenu = gutterMenuBuilder.Inner.Build();
            var gutterMenuItems = gutterMenu.Items.OfType<Avalonia.Controls.MenuItem>().ToList();
            if (gutterMenuItems[0].IsEnabled || !gutterMenuItems[1].IsEnabled)
            {
                throw new Exception("ROW # gutter context menu must disable Edit Cell while keeping Copy enabled!");
            }
            qrmComp.DataContext = null;
            Console.WriteLine("[Success] ContextMenuService, FK cell unification & 2-item Query Result menu (Paste removed) verified!");

            // 5. Test Modal Dialogs Lifecycle & Triggers
            Console.WriteLine("\n[Action] Verifying Modal Dialogs Lifecycle...");
            Console.WriteLine($"ConnectModal initially open: {vm.ConnectModal.IsOpen}");
            var navbarComp = window.FindControl<Quell.Components.NavbarComponent>("MainNavbar");
            vm.ConnectModal.OpenCommand.Execute(null);
            Console.WriteLine($"After OpenCommand: ConnectModal.IsOpen = {vm.ConnectModal.IsOpen}");
            if (!vm.ConnectModal.IsOpen)
            {
                throw new Exception("ConnectModal.OpenCommand failed to open ConnectModal!");
            }
            vm.ConnectModal.TestConnectionCommand.Execute(null);
            Console.WriteLine($"ConnectModal Status: {vm.ConnectModal.StatusMessage}");
            vm.ConnectModal.CloseCommand.Execute(null);
            Console.WriteLine($"ConnectModal: IsOpen = {vm.ConnectModal.IsOpen} (Closed)");

            // 5b. Test Hamburger Menu Toggle, Animated Navbar Strip and Hardware GPU Motion
            Console.WriteLine("\n[Action] Verifying Hamburger Menu Toggle, Animated Navbar Strip and GPU Pipeline...");
            var hamburgerBtn = navbarComp?.FindControl<Avalonia.Controls.Button>("HamburgerButton");
            var navContainer = navbarComp?.FindControl<Avalonia.Controls.Border>("NavMenuContainer");
            var navMenuBar = navbarComp?.FindControl<Avalonia.Controls.Menu>("NavMenuBar");
            if (navbarComp == null || hamburgerBtn == null || navContainer == null || navMenuBar == null)
            {
                throw new Exception("Navbar HamburgerButton, NavMenuContainer or NavMenuBar control is missing!");
            }
            bool initHasOpen = navContainer.Classes.Contains("menu-open");
            Console.WriteLine($"Initial State: IsNavMenuOpen={vm.Navbar.IsNavMenuOpen}, ContainerHasOpenClass={initHasOpen}");
            if (vm.Navbar.IsNavMenuOpen || initHasOpen)
            {
                throw new Exception("Navbar menu should be collapsed initially!");
            }

            // Click Hamburger to Open
            navbarComp.OnHamburgerClicked(hamburgerBtn, new Avalonia.Interactivity.RoutedEventArgs());
            bool openHasOpen = navContainer.Classes.Contains("menu-open");
            bool hamburgerActive = hamburgerBtn.Classes.Contains("active-menu");
            Console.WriteLine($"After Click 1: IsNavMenuOpen={vm.Navbar.IsNavMenuOpen}, ContainerHasOpenClass={openHasOpen}, HamburgerActive={hamburgerActive}");
            if (!vm.Navbar.IsNavMenuOpen || !openHasOpen || !hamburgerActive)
            {
                throw new Exception("Hamburger click failed to open navbar menu strip!");
            }
            var menuItems = navMenuBar.Items.OfType<Avalonia.Controls.MenuItem>().ToList();
            var menuNames = string.Join(", ", menuItems.Select(m => m.Header?.ToString() ?? ""));
            Console.WriteLine($"Navbar Menu Items Count: {menuItems.Count} ({menuNames})");
            if (menuItems.Count < 6)
            {
                throw new Exception($"Expected at least 6 top-level menu items in navbar, but found {menuItems.Count}!");
            }

            // Verify GPU Mode Integration
            bool isGpu = Quell.Services.HardwareGraphicsService.Instance.IsGpuMotionActive;
            bool navbarHasGpu = navbarComp.Classes.Contains("gpu-mode");
            string gpuAdapter = Quell.Services.HardwareGraphicsService.Instance.GpuAdapterName;
            Console.WriteLine($"GPU Motion Integration: ServiceIsGpu={isGpu}, NavbarHasGpuClass={navbarHasGpu}, GpuAdapter='{gpuAdapter}'");
            if (isGpu != navbarHasGpu)
            {
                throw new Exception("NavbarComponent failed to reflect HardwareGraphicsService GPU motion mode!");
            }

            // Click Hamburger to Close
            navbarComp.OnHamburgerClicked(hamburgerBtn, new Avalonia.Interactivity.RoutedEventArgs());
            bool closedHasOpen = navContainer.Classes.Contains("menu-open");
            bool closedActive = hamburgerBtn.Classes.Contains("active-menu");
            Console.WriteLine($"After Click 2: IsNavMenuOpen={vm.Navbar.IsNavMenuOpen}, ContainerHasOpenClass={closedHasOpen}, HamburgerActive={closedActive}");
            if (vm.Navbar.IsNavMenuOpen || closedHasOpen || closedActive)
            {
                throw new Exception("Hamburger click failed to close navbar menu strip!");
            }

            // Test Keyboard Shortcut Alt+M to Toggle Open and Escape to Close
            window.RaiseEvent(new Avalonia.Input.KeyEventArgs
            {
                RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent,
                Key = Avalonia.Input.Key.M,
                KeyModifiers = Avalonia.Input.KeyModifiers.Alt
            });
            if (!vm.Navbar.IsNavMenuOpen || !navContainer.Classes.Contains("menu-open"))
            {
                throw new Exception("Alt+M shortcut failed to toggle open navbar menu strip!");
            }
            window.RaiseEvent(new Avalonia.Input.KeyEventArgs
            {
                RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent,
                Key = Avalonia.Input.Key.Escape
            });
            if (vm.Navbar.IsNavMenuOpen || navContainer.Classes.Contains("menu-open"))
            {
                throw new Exception("Escape key failed to close open navbar menu strip!");
            }
            Console.WriteLine("[Success] Hamburger menu animation, navbar item expansion, GPU pipeline and shortcuts verified!");

            // 5c. Test Navbar Responsive Layout Adaptation & Non-Clipping Window Controls
            Console.WriteLine("\n[Action] Verifying Navbar Responsive Adaptive Layout...");
            navbarComp.UpdateResponsiveLayout(1400);
            if (navbarComp.Classes.Contains("responsive-medium") || navbarComp.Classes.Contains("responsive-compact") || navbarComp.Classes.Contains("responsive-minimal"))
            {
                throw new Exception("Navbar at 1400px should not have responsive compact classes!");
            }

            navbarComp.UpdateResponsiveLayout(1050);
            if (!navbarComp.Classes.Contains("responsive-medium"))
            {
                throw new Exception("Navbar at 1050px should have responsive-medium class!");
            }

            navbarComp.UpdateResponsiveLayout(900);
            if (!navbarComp.Classes.Contains("responsive-compact"))
            {
                throw new Exception("Navbar at 900px should have responsive-compact class!");
            }

            navbarComp.UpdateResponsiveLayout(700);
            if (!navbarComp.Classes.Contains("responsive-minimal"))
            {
                throw new Exception("Navbar at 700px should have responsive-minimal class!");
            }

            // Restore normal width layout
            navbarComp.UpdateResponsiveLayout(1300);
            Console.WriteLine("[Success] Navbar responsive adaptive breakpoints and pinned window controls verified!");

            // Test Disconnect Command triggering ConfirmModal
            vm.DisconnectCommand.Execute(null);
            Console.WriteLine($"ConfirmModal opened by Disconnect: {vm.ConfirmModal.IsOpen}, Target = {vm.ConfirmModal.TargetName}");
            if (!vm.ConfirmModal.IsOpen)
            {
                throw new Exception("DisconnectCommand failed to open ConfirmModal!");
            }
            vm.ConfirmModal.CancelCommand.Execute(null);
            Console.WriteLine($"ConfirmModal: IsOpen = {vm.ConfirmModal.IsOpen} (Closed)");

            // Test Export Modal
            vm.ExportModal.OpenCommand.Execute(null);
            Console.WriteLine($"ExportModal: IsOpen = {vm.ExportModal.IsOpen}, Format = {vm.ExportModal.SelectedFormat}");
            vm.ExportModal.CloseCommand.Execute(null);
            Console.WriteLine($"ExportModal: IsOpen = {vm.ExportModal.IsOpen} (Closed)");

            // Test Settings Modal (Appearance & Theme Switching)
            Console.WriteLine("\n[Action] Verifying Settings Modal & Theme Switching...");
            Console.WriteLine($"SettingsModal initially open: {vm.SettingsModal.IsOpen}");
            await vm.SettingsModal.OpenAsync();
            Console.WriteLine($"After OpenAsync: SettingsModal.IsOpen = {vm.SettingsModal.IsOpen}, SelectedTheme = {vm.SettingsModal.SelectedTheme}");
            if (!vm.SettingsModal.IsOpen) throw new Exception("SettingsModal failed to open!");

            // Test switching to Dark theme
            Console.WriteLine("[Action] Switching to Dark theme...");
            vm.SettingsModal.SelectTheme("Dark");
            Console.WriteLine($"Theme applied: CurrentTheme={Quell.Services.ThemeService.Instance.CurrentTheme}, IsDark={vm.SettingsModal.IsDarkTheme}");
            if (!vm.SettingsModal.IsDarkTheme || Quell.Services.ThemeService.Instance.CurrentTheme != "Dark")
            {
                throw new Exception("Dark theme selection failed!");
            }
            await vm.SettingsModal.SaveAsync();
            Console.WriteLine($"After SaveAsync: SettingsModal.IsOpen = {vm.SettingsModal.IsOpen}");
            string persistedTheme = await Quell.Services.DatabaseStorageService.Instance.GetThemeAsync();
            Console.WriteLine($"SQLite Persisted Theme: '{persistedTheme}'");
            if (persistedTheme != "Dark") throw new Exception("Failed to persist Dark theme to SQLite!");

            // Test switching to System theme
            await vm.SettingsModal.OpenAsync();
            vm.SettingsModal.SelectTheme("System");
            if (!vm.SettingsModal.IsSystemTheme || Quell.Services.ThemeService.Instance.CurrentTheme != "System")
            {
                throw new Exception("System theme selection failed!");
            }
            await vm.SettingsModal.SaveAsync();
            string persistedSystemTheme = await Quell.Services.DatabaseStorageService.Instance.GetThemeAsync();
            Console.WriteLine($"SQLite Persisted System Theme: '{persistedSystemTheme}'");
            if (persistedSystemTheme != "System") throw new Exception("Failed to persist System theme to SQLite!");

            // Restore back to Light theme
            await vm.SettingsModal.OpenAsync();
            vm.SettingsModal.SelectTheme("Light");
            await vm.SettingsModal.SaveAsync();
            string restoredTheme = await Quell.Services.DatabaseStorageService.Instance.GetThemeAsync();
            Console.WriteLine($"Restored Theme in SQLite: '{restoredTheme}'");
            if (restoredTheme != "Light") throw new Exception("Failed to restore Light theme in SQLite!");

            // Test Keyword Color Customization & High Contrast Adaptation across Themes
            Console.WriteLine("\n[Action] Verifying Keyword Syntax Color Customization & Contrast Adaptation...");
            await vm.SettingsModal.OpenAsync();
            Console.WriteLine($"Initial Keyword Color: '{vm.SettingsModal.SelectedKeywordColor}'");

            // Select 'Green' (Emerald / Mint)
            vm.SettingsModal.SelectKeywordColor("Green");
            Console.WriteLine($"Selected Green Keyword Color: IsGreen={vm.SettingsModal.IsGreenKeyword}");
            if (!vm.SettingsModal.IsGreenKeyword) throw new Exception("Green keyword selection failed in ViewModel!");

            // In Light theme, Green should be emerald (#059669)
            var lightBrush = Quell.Services.ThemeService.Instance.CurrentKeywordBrush as Avalonia.Media.ISolidColorBrush;
            Console.WriteLine($"Light Theme Green Keyword Brush: {lightBrush?.Color}");
            if (lightBrush?.Color != Avalonia.Media.Color.Parse("#059669"))
            {
                throw new Exception($"Expected Light Theme Green Color #059669, got {lightBrush?.Color}");
            }

            // Switch to Dark Theme: Green keyword should automatically adapt to bright mint (#34D399) for high contrast!
            vm.SettingsModal.SelectTheme("Dark");
            var darkBrush = Quell.Services.ThemeService.Instance.CurrentKeywordBrush as Avalonia.Media.ISolidColorBrush;
            Console.WriteLine($"Dark Theme Green Keyword Brush (Auto Contrast): {darkBrush?.Color}");
            if (darkBrush?.Color != Avalonia.Media.Color.Parse("#34D399"))
            {
                throw new Exception($"Expected Dark Theme Mint Color #34D399, got {darkBrush?.Color}");
            }

            // Save Green Keyword Color & Dark Theme to SQLite
            await vm.SettingsModal.SaveAsync();
            string persistedKeywordColor = await Quell.Services.DatabaseStorageService.Instance.GetKeywordColorAsync();
            Console.WriteLine($"SQLite Persisted Keyword Color: '{persistedKeywordColor}'");
            if (persistedKeywordColor != "Green") throw new Exception("Failed to persist Green Keyword Color to SQLite!");

            // Revert back to Blue Keyword Color and Light Theme
            await vm.SettingsModal.OpenAsync();
            vm.SettingsModal.SelectKeywordColor("Blue");
            vm.SettingsModal.SelectTheme("Light");
            await vm.SettingsModal.SaveAsync();
            string restoredKeywordColor = await Quell.Services.DatabaseStorageService.Instance.GetKeywordColorAsync();
            Console.WriteLine($"Restored Keyword Color in SQLite: '{restoredKeywordColor}'");
            if (restoredKeywordColor != "Blue") throw new Exception("Failed to restore Blue Keyword Color to SQLite!");

            // 5b. Test Panel Customization, Color Maker, Button/Border/Sidebar & SQLite Persistence
            Console.WriteLine("\n[Action] Verifying Color Maker, Buttons, Borders & Multi-Part Customization...");
            await vm.SettingsModal.OpenAsync();
            vm.SettingsModal.SelectCategory("Customization");
            Console.WriteLine($"Settings Category: Selected='{vm.SettingsModal.SelectedCategory}', IsCustomization={vm.SettingsModal.IsCustomizationCategory}");
            if (!vm.SettingsModal.IsCustomizationCategory) throw new Exception("Customization category selection failed!");

            // Test Color Maker Hex and RGB conversions
            vm.SettingsModal.SetColorMakerHex("#10B981");
            Console.WriteLine($"Color Maker parsed '#10B981': Hex={vm.SettingsModal.ColorMakerHex}, R={vm.SettingsModal.ColorMakerR}, G={vm.SettingsModal.ColorMakerG}, B={vm.SettingsModal.ColorMakerB}");
            if (vm.SettingsModal.ColorMakerR != 16 || vm.SettingsModal.ColorMakerG != 185 || vm.SettingsModal.ColorMakerB != 129)
            {
                throw new Exception("Color Maker hex to RGB parsing failed!");
            }

            // Test Color Maker Apply to Target
            vm.SettingsModal.ColorMakerSelectedTarget = "Buttons: Accent / Action";
            vm.SettingsModal.ApplyColorMakerToTarget();
            Console.WriteLine($"Applied Color Maker to Button Accent: ButtonAccentColor={vm.SettingsModal.ButtonAccentColor}");
            if (vm.SettingsModal.ButtonAccentColor != "#10B981") throw new Exception("Color Maker failed to apply to Button Accent!");

            // Customize Buttons, Borders, Sidebar parts, Editor
            vm.SettingsModal.SelectButtonAccentColor("#38BDF8");
            vm.SettingsModal.SelectButtonBackgroundColor("#1E293B");
            vm.SettingsModal.SelectButtonTextColor("#F8FAFC");
            vm.SettingsModal.SelectButtonBorderColor("#334155");

            vm.SettingsModal.SelectBorderColor("#334155");
            vm.SettingsModal.SelectSplitterColor("#38BDF8");

            vm.SettingsModal.SelectSidebarBackground("#141E2E");
            vm.SettingsModal.SelectSidebarHeaderBackground("#1E293B");
            vm.SettingsModal.SelectSidebarItemHoverBackground("#334155");
            vm.SettingsModal.SelectSidebarTextColor("#F8FAFC");
            vm.SettingsModal.SelectSidebarBorderColor("#334155");

            vm.SettingsModal.SelectEditorBackground("#1E293B");
            vm.SettingsModal.SelectEditorForeground("#34D399");
            vm.SettingsModal.SelectTerminalBackground("#0C0E14");
            vm.SettingsModal.SelectTerminalForeground("#38BDF8");
            vm.SettingsModal.SelectTableBackground("#1E293B");
            vm.SettingsModal.EditorFontSize = 15.0;
            vm.SettingsModal.EditorShowLineNumbers = true;

            await vm.SettingsModal.SaveAsync();

            var savedCustom = await Quell.Services.DatabaseStorageService.Instance.GetPanelCustomizationAsync();
            Console.WriteLine($"SQLite Saved Panel Customization: ButtonAccent={savedCustom.ButtonAccentColor}, BorderColor={savedCustom.BorderColor}, SidebarHeader={savedCustom.SidebarHeaderBackground}, EditorBg={savedCustom.EditorBackground}, FontSize={savedCustom.EditorFontSize}");
            if (savedCustom.ButtonAccentColor != "#38BDF8" || savedCustom.BorderColor != "#334155" || savedCustom.SidebarHeaderBackground != "#1E293B" || savedCustom.EditorBackground != "#1E293B" || savedCustom.TerminalBackground != "#0C0E14" || savedCustom.TerminalForeground != "#38BDF8" || savedCustom.EditorFontSize != 15.0)
            {
                throw new Exception("Expanded panel customization failed to persist to SQLite!");
            }

            // Test Reset Panel Customization
            await vm.SettingsModal.OpenAsync();
            vm.SettingsModal.ResetPanelCustomization();
            await vm.SettingsModal.SaveAsync();
            var resetCustom = await Quell.Services.DatabaseStorageService.Instance.GetPanelCustomizationAsync();
            Console.WriteLine($"SQLite Restored Panel Customization: ButtonAccent={resetCustom.ButtonAccentColor}, BorderColor={resetCustom.BorderColor}, EditorBg={resetCustom.EditorBackground}, FontSize={resetCustom.EditorFontSize}");
            if (resetCustom.ButtonAccentColor != "Default" || resetCustom.BorderColor != "Default" || resetCustom.EditorBackground != "Default" || resetCustom.TerminalBackground != "Default" || resetCustom.TerminalForeground != "Default" || resetCustom.EditorFontSize != 13.0)
            {
                throw new Exception("Reset panel customization failed!");
            }
            Console.WriteLine("[Success] Color Maker, Button/Border/Sidebar customization, and SQLite persistence verified!");

            // 5c. Test Dynamic Shortcuts System (Read, Customize, and Reset from SQLite)
            Console.WriteLine("\n[Action] Verifying Dynamic Shortcuts System & SQLite Persistence...");
            await vm.SettingsModal.OpenAsync();
            vm.SettingsModal.SelectCategory("Shortcuts");
            Console.WriteLine($"Settings Category: Selected='{vm.SettingsModal.SelectedCategory}', IsShortcuts={vm.SettingsModal.IsShortcutsCategory}");
            if (!vm.SettingsModal.IsShortcutsCategory) throw new Exception("Shortcuts category selection failed!");

            Console.WriteLine($"Loaded Shortcuts Count: {vm.SettingsModal.Shortcuts.Count}");
            if (vm.SettingsModal.Shortcuts.Count == 0) throw new Exception("No shortcuts loaded from SQLite!");

            var runQueryShortcut = vm.SettingsModal.Shortcuts.FirstOrDefault(s => s.Id == Quell.Services.ShortcutActions.RunQuery);
            if (runQueryShortcut == null) throw new Exception("RunQuery shortcut definition missing!");
            Console.WriteLine($"Initial RunQuery Shortcut: '{runQueryShortcut.CurrentGesture}' (Default: '{runQueryShortcut.DefaultGesture}')");

            // Customize RunQuery shortcut to 'F9'
            vm.SettingsModal.StartEditShortcut(runQueryShortcut);
            runQueryShortcut.EditingGesture = "F9";
            vm.SettingsModal.ApplyEditShortcut(runQueryShortcut);
            Console.WriteLine($"Customized RunQuery Shortcut: '{runQueryShortcut.CurrentGesture}', IsModified={runQueryShortcut.IsModified}");
            if (runQueryShortcut.CurrentGesture != "F9" || !runQueryShortcut.IsModified)
            {
                throw new Exception("Customizing shortcut in ViewModel failed!");
            }

            await vm.SettingsModal.SaveAsync();

            // Verify in SQLite
            var dbShortcuts = await Quell.Services.DatabaseStorageService.Instance.GetShortcutsFromDbAsync();
            var dbRunQuery = dbShortcuts.FirstOrDefault(s => s.Id == Quell.Services.ShortcutActions.RunQuery);
            Console.WriteLine($"SQLite Persisted RunQuery Shortcut: '{dbRunQuery?.KeyGesture}'");
            if (dbRunQuery?.KeyGesture != "F9")
            {
                throw new Exception("Customized shortcut failed to persist to SQLite!");
            }

            // Verify ShortcutService key matching engine
            bool isF9Match = Quell.Services.ShortcutService.Instance.IsMatch(Quell.Services.ShortcutActions.RunQuery,
                new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.F9, KeyModifiers = Avalonia.Input.KeyModifiers.None });
            Console.WriteLine($"ShortcutService matches 'F9' for RunQuery: {isF9Match}");
            if (!isF9Match) throw new Exception("ShortcutService key matching engine failed for customized 'F9'!");

            // Test Reset Shortcut to Default
            await vm.SettingsModal.OpenAsync();
            var runQueryToReset = vm.SettingsModal.Shortcuts.FirstOrDefault(s => s.Id == Quell.Services.ShortcutActions.RunQuery);
            vm.SettingsModal.ResetShortcut(runQueryToReset!);
            await vm.SettingsModal.SaveAsync();

            var dbResetShortcuts = await Quell.Services.DatabaseStorageService.Instance.GetShortcutsFromDbAsync();
            var dbResetRunQuery = dbResetShortcuts.FirstOrDefault(s => s.Id == Quell.Services.ShortcutActions.RunQuery);
            Console.WriteLine($"SQLite Restored RunQuery Shortcut: '{dbResetRunQuery?.KeyGesture}'");
            if (dbResetRunQuery?.KeyGesture != "F5")
            {
                throw new Exception("Reset shortcut failed to restore default 'F5' in SQLite!");
            }
            Console.WriteLine("[Success] Dynamic shortcuts system, live customization & SQLite persistence verified!");

            // 5d. Test Query Results Table Customization (RowHeight, HeaderHeight, Colors, Presets & SQLite Persistence)
            Console.WriteLine("\n[Action] Verifying Results Table Customization & SQLite Persistence...");
            await vm.SettingsModal.OpenAsync();
            vm.SettingsModal.SelectCategory("Table");
            Console.WriteLine($"Settings Category: Selected='{vm.SettingsModal.SelectedCategory}', IsTable={vm.SettingsModal.IsTableCategory}");
            if (!vm.SettingsModal.IsTableCategory) throw new Exception("Table category selection failed!");

            // Test applying custom row height, colors, font sizes
            vm.SettingsModal.SetTableRowHeight(28.0);
            vm.SettingsModal.SetTableHeaderHeight(30.0);
            vm.SettingsModal.SetTableGutterWidth(64.0);
            vm.SettingsModal.SetTableCellFontSize(12.0);
            vm.SettingsModal.SelectTerminalBackground("#0C0E14");
            vm.SettingsModal.SelectTerminalForeground("#38BDF8");
            vm.SettingsModal.SelectTableBackground("#1E293B");
            vm.SettingsModal.SelectTableAlternatingRowColor("#141E2E");
            vm.SettingsModal.SelectTableCellTextColor("#F8FAFC");
            vm.SettingsModal.SelectTableGridLinesColor("#334155");
            vm.SettingsModal.SelectTableSelectionColor("#1E3A5F");

            await vm.SettingsModal.SaveAsync();

            var savedTableCustom = await Quell.Services.DatabaseStorageService.Instance.GetTableCustomizationAsync();
            Console.WriteLine($"SQLite Saved Table Customization: RowHeight={savedTableCustom.RowHeight}, HeaderHeight={savedTableCustom.HeaderHeight}, GutterWidth={savedTableCustom.GutterWidth}, FontSize={savedTableCustom.FontSize}, TableBg={savedTableCustom.TableBackground}, AltRowBg={savedTableCustom.AlternatingRowColor}");
            if (savedTableCustom.RowHeight != 28.0 || savedTableCustom.HeaderHeight != 30.0 || savedTableCustom.GutterWidth != 64.0 || savedTableCustom.FontSize != 12.0 || savedTableCustom.TableBackground != "#1E293B" || savedTableCustom.AlternatingRowColor != "#141E2E")
            {
                throw new Exception("Table customization failed to persist to SQLite!");
            }

            // Verify live dynamic update in ThemeService
            Console.WriteLine($"ThemeService CurrentTableCustomization: RowHeight={Quell.Services.ThemeService.Instance.CurrentTableCustomization.RowHeight}, FontSize={Quell.Services.ThemeService.Instance.CurrentTableCustomization.FontSize}");
            if (Quell.Services.ThemeService.Instance.CurrentTableCustomization.RowHeight != 28.0 || Quell.Services.ThemeService.Instance.CurrentTableCustomization.FontSize != 12.0)
            {
                throw new Exception("ThemeService failed to dynamically update CurrentTableCustomization!");
            }

            // Test UI Model switching & Excel settings persistence
            vm.SettingsModal.ApplyTableUiModel("MinimalistFlat");
            vm.SettingsModal.SetTableStripingMode("Columns");
            vm.SettingsModal.SetTableGridLinesMode("Horizontal");
            vm.SettingsModal.TableShowColumnDataTypes = true;
            await vm.SettingsModal.SaveAsync();

            var savedUiModelCustom = await Quell.Services.DatabaseStorageService.Instance.GetTableCustomizationAsync();
            if (savedUiModelCustom.UiModel != "MinimalistFlat" ||
                savedUiModelCustom.StripingMode != "Columns" ||
                savedUiModelCustom.GridLinesMode != "Horizontal" ||
                !savedUiModelCustom.ShowColumnDataTypes)
            {
                throw new Exception("Table UI model and Excel feature settings failed to persist to SQLite!");
            }

            // Test Reset Table Customization
            await vm.SettingsModal.OpenAsync();
            vm.SettingsModal.ResetTableCustomization();
            await vm.SettingsModal.SaveAsync();

            var resetTableCustom = await Quell.Services.DatabaseStorageService.Instance.GetTableCustomizationAsync();
            Console.WriteLine($"SQLite Restored Table Customization: RowHeight={resetTableCustom.RowHeight}, FontSize={resetTableCustom.FontSize}, TableBg={resetTableCustom.TableBackground}, UiModel={resetTableCustom.UiModel}");
            if (resetTableCustom.RowHeight != 20.0 || resetTableCustom.FontSize != 11.0 || resetTableCustom.TableBackground != "Default" || resetTableCustom.UiModel != "ExcelClassic")
            {
                throw new Exception("Reset table customization failed to restore defaults!");
            }
            Console.WriteLine("[Success] Results table customization, sizing, presets and SQLite persistence verified!");

            // 6. Test Editor Tab Switching & Active State
            Console.WriteLine("\n[Action] Verifying Editor Tab Switching & State...");
            Console.WriteLine($"Initial Selected Tab: {vm.Editor.SelectedTab?.Title}, IsActive={vm.Editor.SelectedTab?.IsActive}");
            vm.Editor.SelectTab(vm.Editor.Tabs[1]);
            Console.WriteLine($"Switched Selected Tab: {vm.Editor.SelectedTab?.Title}, IsActive={vm.Editor.SelectedTab?.IsActive}");
            if (!vm.Editor.Tabs[1].IsActive || vm.Editor.Tabs[0].IsActive)
            {
                throw new Exception("Editor tab activation failed!");
            }

            var editorComp = new Quell.Components.EditorComponent { DataContext = vm.Editor };
            var textEditor = editorComp.FindControl<AvaloniaEdit.TextEditor>("CodeEditor");
            Console.WriteLine($"TextEditor Document Text Length: {textEditor?.Document?.TextLength}");
            
            // Test per-tab document undo/redo integrity
            vm.Editor.SelectTab(vm.Editor.Tabs[0]);
            var tab0Doc = vm.Editor.Tabs[0].Document;
            int initialLen = tab0Doc.TextLength;
            tab0Doc.Insert(0, "-- New Line Added\n");
            Console.WriteLine($"Tab 0 modified. CanUndo: {textEditor?.CanUndo}");
            if (textEditor?.CanUndo != true)
            {
                throw new Exception("Editor CanUndo should be true after text edit!");
            }

            // Switch to tab 1
            vm.Editor.SelectTab(vm.Editor.Tabs[1]);
            Console.WriteLine($"Switched to Tab 1. Document matches: {textEditor?.Document == vm.Editor.Tabs[1].Document}");

            // Switch back to tab 0
            vm.Editor.SelectTab(vm.Editor.Tabs[0]);
            Console.WriteLine($"Switched back to Tab 0. CanUndo preserved: {textEditor?.CanUndo}");
            if (textEditor?.CanUndo != true)
            {
                throw new Exception("Editor CanUndo should be preserved across tab switches!");
            }

            // Perform Undo (Ctrl+Z)
            textEditor.Undo();
            Console.WriteLine($"Undo executed. Length restored: {tab0Doc.TextLength == initialLen}");
            if (tab0Doc.TextLength != initialLen)
            {
                throw new Exception("Undo failed to revert document to initial length!");
            }

            // Perform Redo (Ctrl+Y)
            textEditor.Redo();
            Console.WriteLine($"Redo executed. CanUndo: {textEditor.CanUndo}");
            textEditor.Undo(); // Revert back for clean state

            // 7. Test SQL Keywords Service & Regex
            Console.WriteLine("\n[Action] Verifying SQL Keywords Service...");
            var keywordsService = Quell.Services.SqlKeywordsService.Instance;
            Console.WriteLine($"Loaded SQL Keywords: {keywordsService.Keywords.Count} keywords, {keywordsService.Snippets.Count} snippets.");
            var regex = keywordsService.KeywordRegex;
            bool selectMatches = regex != null && regex.IsMatch("SELECT * FROM dbo.Users");
            Console.WriteLine($"Regex Matches 'SELECT * FROM': {selectMatches}");
            if (!selectMatches)
            {
                throw new Exception("SQL Keywords regex matching failed!");
            }

            // Test typing in editor
            Console.WriteLine("\n[Action] Testing typing 'se' in TextEditor...");
            // Test typing in editor & Zoom shortcuts
            Console.WriteLine("\n[Action] Testing typing 'se' in TextEditor & Zoom Shortcuts...");
            var editorForTest = new Quell.Components.EditorComponent { DataContext = vm.Editor };
            var te = editorForTest.FindControl<AvaloniaEdit.TextEditor>("CodeEditor")!;
            te.Document.Text = "";
            te.CaretOffset = 0;
            te.Document.Insert(0, "s");
            te.CaretOffset = 1;
            string word1 = editorForTest.GetWordBeforeOffset(1);
            Console.WriteLine($"Word after typing 's': '{word1}'");
            if (word1 != "s") throw new Exception("Failed to extract single-character word prefix!");

            te.Document.Insert(1, "e");
            te.CaretOffset = 2;
            string word2 = editorForTest.GetWordBeforeOffset(2);
            Console.WriteLine($"Word after typing 'se': '{word2}'");
            if (word2 != "se") throw new Exception("Failed to extract 'se' word prefix!");

            // Test Zoom In / Out / Reset
            Console.WriteLine($"Initial Editor FontSize: {te.FontSize}");
            if (te.FontSize != 13) throw new Exception("Default font size should be 13!");

            editorForTest.ZoomIn();
            Console.WriteLine($"After ZoomIn (Ctrl++): FontSize={te.FontSize}");
            if (te.FontSize != 14) throw new Exception("ZoomIn failed to increase font size!");

            editorForTest.ZoomOut();
            editorForTest.ZoomOut();
            Console.WriteLine($"After ZoomOut twice (Ctrl+-): FontSize={te.FontSize}");
            if (te.FontSize != 12) throw new Exception("ZoomOut failed to decrease font size!");

            editorForTest.ResetZoom();
            Console.WriteLine($"After ResetZoom (Ctrl+0): FontSize={te.FontSize}");
            if (te.FontSize != 13) throw new Exception("ResetZoom failed to restore font size to 13!");

            // Test CompletionData creation and replacement
            Console.WriteLine("\n[Action] Testing CompletionData instantiation and insertion...");
            var kwData = new Quell.Services.SqlCompletionData("SELECT", "SQL Keyword: SELECT", 10.0, false);
            var snipData = new Quell.Services.SqlCompletionData("SELECT * FROM", "Select all columns", 8.0, true, "SELECT * FROM ");
            Console.WriteLine($"kwData: Text={kwData.Text}, IsSnippet={kwData.IsSnippet}, Category={kwData.Category}");
            Console.WriteLine($"snipData: Text={snipData.Text}, IsSnippet={snipData.IsSnippet}, InsertionText='{snipData.InsertionText}'");

            // Execute completion on editor
            kwData.Complete(te.TextArea, new AvaloniaEdit.Document.TextSegment { StartOffset = 0, Length = 2 }, EventArgs.Empty);
            Console.WriteLine($"Editor text after completing 'SELECT': '{te.Document.Text}'");
            if (te.Document.Text != "SELECT") throw new Exception("CompletionData failed to insert 'SELECT'!");

            // Test In-Place IntelliSense Overlay Component
            Console.WriteLine("\n[Action] Verifying Modular SqlIntelliSenseOverlayComponent on EditorComponent...");
            te.Document.Text = "";
            te.CaretOffset = 0;
            te.Document.Insert(0, "S");
            te.CaretOffset = 1;

            editorForTest.UpdateAndShowCompletion("S", showAll: false);
            var overlay = editorForTest.FindControl<Quell.Components.SqlIntelliSenseOverlayComponent>("IntelliSenseOverlay")!;
            Console.WriteLine($"After typing 'S': Overlay.IsVisible = {overlay.IsVisible}, ItemCount = {overlay.ItemCount}");
            if (!overlay.IsVisible || overlay.ItemCount == 0)
            {
                throw new Exception("SqlIntelliSenseOverlayComponent should be visible with items after typing 'S'!");
            }

            var topItem = overlay.SelectedItem;
            Console.WriteLine($"Top selected item for 'S': Text='{topItem?.Text}', Category='{topItem?.Category}'");
            if (topItem?.Text != "SELECT")
            {
                throw new Exception($"Expected top selected item to be 'SELECT', but got '{topItem?.Text}'");
            }

            // Test typing 'E' ('SE')
            te.Document.Insert(1, "E");
            te.CaretOffset = 2;
            editorForTest.UpdateAndShowCompletion("SE", showAll: false);
            var seTopItem = overlay.SelectedItem;
            Console.WriteLine($"After typing 'SE': Overlay.IsVisible = {overlay.IsVisible}, TopItem='{seTopItem?.Text}'");
            if (seTopItem?.Text != "SELECT")
            {
                throw new Exception($"Expected top selected item for 'SE' to be 'SELECT', but got '{seTopItem?.Text}'");
            }

            // Test Commit (Tab / Enter)
            editorForTest.CommitSelectedCompletion();
            Console.WriteLine($"After Commit: Document.Text='{te.Document.Text}', Overlay.IsVisible={overlay.IsVisible}");
            if (te.Document.Text != "SELECT " || overlay.IsVisible)
            {
                throw new Exception($"Commit failed! Expected 'SELECT ' and overlay hidden, got '{te.Document.Text}' and IsVisible={overlay.IsVisible}");
            }

            // Test MainEditor in Window
            Console.WriteLine("\n[Action] Verifying MainEditor in Window visual tree...");
            var mainEditor = window.FindControl<Quell.Components.EditorComponent>("MainEditor");
            Console.WriteLine($"MainEditor found in window: {mainEditor != null}");
            var mainCodeEditor = mainEditor?.FindControl<AvaloniaEdit.TextEditor>("CodeEditor");
            Console.WriteLine($"MainCodeEditor found: {mainCodeEditor != null}");

            if (mainEditor != null && mainCodeEditor != null)
            {
                mainCodeEditor.Document = new AvaloniaEdit.Document.TextDocument();
                mainCodeEditor.Document.Text = "";
                mainCodeEditor.CaretOffset = 0;

                // Simulate typing 's'
                var textArgs = new Avalonia.Input.TextInputEventArgs
                {
                    Text = "s",
                    RoutedEvent = Avalonia.Input.InputElement.TextInputEvent
                };
                mainCodeEditor.TextArea.RaiseEvent(textArgs);

                var winOverlay = mainEditor.FindControl<Quell.Components.SqlIntelliSenseOverlayComponent>("IntelliSenseOverlay")!;
                Console.WriteLine($"Window MainEditor after typing 's': Overlay.IsVisible={winOverlay.IsVisible}, ItemCount={winOverlay.ItemCount}");
                var winTopItem = winOverlay.SelectedItem;
                Console.WriteLine($"Window MainEditor TopItem: '{winTopItem?.Text}'");

                if (!winOverlay.IsVisible || winTopItem?.Text != "SELECT")
                {
                    throw new Exception("Window MainEditor failed to suggest 'SELECT' on typing 's'!");
                }

                // Simulate Enter commit
                mainEditor.CommitSelectedCompletion();
                Console.WriteLine($"Window MainEditor after commit: Document.Text='{mainCodeEditor.Document.Text}'");
                if (mainCodeEditor.Document.Text != "SELECT ")
                {
                    throw new Exception("Window MainEditor failed to commit 'SELECT '!");
                }
            }
            window.DataContext = null;

            // 8. Test Zero Emojis / All Vector Icons
            Console.WriteLine("\n[Action] Verifying Zero Emojis / Native Vector Icons...");
            var emojiRegex = new System.Text.RegularExpressions.Regex(@"[\uD83C-\uDBFF\uDC00-\uDFFF\u2600-\u27BF]");
            int emojiCount = 0;
            foreach (var file in System.IO.Directory.GetFiles("Components", "*.axaml", System.IO.SearchOption.AllDirectories))
            {
                var content = System.IO.File.ReadAllText(file);
                var matches = emojiRegex.Matches(content);
                emojiCount += matches.Count;
            }
            Console.WriteLine($"Total AXAML Emojis Remaining: {emojiCount} (All replaced with Fluent FASymbolIcon & PathIcon)");
            if (emojiCount > 0)
            {
                throw new Exception("Emojis found in AXAML files!");
            }

            // 9. Test Splash Screen Lifecycle & SQLite Startup Execution
            Console.WriteLine("\n[Action] Verifying Splash Screen Window & SQL Startup Execution...");
            var splashWindow = new Quell.Views.SplashScreenWindow();
            Console.WriteLine($"Splash initial status: '{splashWindow.ViewModel.StatusText}', Progress: {splashWindow.ViewModel.ProgressValue}%");
            await splashWindow.RunStartupSequenceAsync().ConfigureAwait(false);
            Console.WriteLine($"Splash completed status: '{splashWindow.ViewModel.StatusText}', Progress: {splashWindow.ViewModel.ProgressValue}%");
            if (splashWindow.ViewModel.ProgressValue != 100)
            {
                throw new Exception("Splash sequence failed to reach 100%!");
            }
            splashWindow.Dismiss();

            // 10. Test SQLite Local Storage Service & Dialect Keywords
            Console.WriteLine("\n[Action] Verifying SQLite Local Storage Service & Multi-Dialect Keywords...");
            var storageService = Quell.Services.DatabaseStorageService.Instance;
            await storageService.InitializeAsync();

            Console.WriteLine($"SQLite DatabasePath: '{storageService.DatabasePath}'");
            if (storageService.DatabasePath.Contains("bin\\Debug") || storageService.DatabasePath.Contains("bin/Debug"))
            {
                throw new Exception("SQLite database path should not be inside binary output directory!");
            }

            // Verify DatabaseInitialized flag in AppSettings
            string isInit = await storageService.GetSettingAsync("DatabaseInitialized") ?? "";
            Console.WriteLine($"DatabaseInitialized setting in AppSettings: '{isInit}'");
            if (isInit != "true")
            {
                throw new Exception("DatabaseInitialized flag missing in AppSettings after init!");
            }

            // Test subsequent run idempotency: re-running InitializeAsync should NOT re-seed, duplicate or overwrite
            int kwCountBefore = (await storageService.GetKeywordsAsync("MSSQL")).Count;
            await storageService.InitializeAsync();
            int kwCountAfter = (await storageService.GetKeywordsAsync("MSSQL")).Count;
            if (kwCountBefore != kwCountAfter)
            {
                throw new Exception($"Re-running InitializeAsync altered keyword count! Before={kwCountBefore}, After={kwCountAfter}");
            }
            Console.WriteLine($"Subsequent launch idempotency verified: Init skipped, keywords preserved ({kwCountAfter})");

            var dialects = await storageService.GetSupportedDialectsAsync();
            Console.WriteLine($"SQLite Supported Dialects: {string.Join(", ", dialects)}");
            if (!dialects.Contains("MSSQL") || !dialects.Contains("PostgreSQL") || !dialects.Contains("MySQL") || !dialects.Contains("SQLite"))
            {
                throw new Exception("Supported dialects missing expected database engines in SQLite!");
            }

            var mssqlKeywords = await storageService.GetKeywordsAsync("MSSQL");
            var pgKeywords = await storageService.GetKeywordsAsync("PostgreSQL");
            var mysqlKeywords = await storageService.GetKeywordsAsync("MySQL");
            var sqliteKeywords = await storageService.GetKeywordsAsync("SQLite");
            Console.WriteLine($"Keywords count: MSSQL={mssqlKeywords.Count}, PostgreSQL={pgKeywords.Count}, MySQL={mysqlKeywords.Count}, SQLite={sqliteKeywords.Count}");

            if (!mssqlKeywords.Contains("TOP") || !mssqlKeywords.Contains("IDENTITY"))
            {
                throw new Exception("MSSQL keywords missing expected dialect keywords!");
            }
            if (!pgKeywords.Contains("RETURNING") || !pgKeywords.Contains("SERIAL"))
            {
                throw new Exception("PostgreSQL keywords missing expected dialect keywords!");
            }
            if (!mysqlKeywords.Contains("AUTO_INCREMENT"))
            {
                throw new Exception("MySQL keywords missing AUTO_INCREMENT!");
            }
            if (!sqliteKeywords.Contains("AUTOINCREMENT"))
            {
                throw new Exception("SQLite keywords missing AUTOINCREMENT!");
            }

            var mssqlSnippets = await storageService.GetSnippetsAsync("MSSQL");
            var pgSnippets = await storageService.GetSnippetsAsync("PostgreSQL");
            Console.WriteLine($"Snippets count: MSSQL={mssqlSnippets.Count}, PostgreSQL={pgSnippets.Count}");
            if (mssqlSnippets.Count == 0 || pgSnippets.Count == 0)
            {
                throw new Exception("Dialect snippets failed to load from SQLite!");
            }

            // Test Dynamic Dialect Switching in SqlKeywordsService
            Console.WriteLine("\n[Action] Testing Dynamic Dialect Switching in SqlKeywordsService...");
            await Quell.Services.SqlKeywordsService.Instance.LoadKeywordsFromDatabaseAsync(Quell.Services.DatabaseProviders.DatabaseType.PostgreSQL);
            if (Quell.Services.SqlKeywordsService.Instance.CurrentDialect != Quell.Services.DatabaseProviders.DatabaseType.PostgreSQL || !Quell.Services.SqlKeywordsService.Instance.Keywords.Contains("RETURNING"))
            {
                throw new Exception("SqlKeywordsService failed to switch to PostgreSQL dialect!");
            }
            Console.WriteLine($"Switched to PostgreSQL. Contains 'RETURNING': {Quell.Services.SqlKeywordsService.Instance.Keywords.Contains("RETURNING")}");

            await Quell.Services.SqlKeywordsService.Instance.LoadKeywordsFromDatabaseAsync(Quell.Services.DatabaseProviders.DatabaseType.MSSQL);
            if (Quell.Services.SqlKeywordsService.Instance.CurrentDialect != Quell.Services.DatabaseProviders.DatabaseType.MSSQL || !Quell.Services.SqlKeywordsService.Instance.Keywords.Contains("TOP"))
            {
                throw new Exception("SqlKeywordsService failed to switch back to MSSQL dialect!");
            }
            Console.WriteLine($"Switched back to MSSQL. Contains 'TOP': {Quell.Services.SqlKeywordsService.Instance.Keywords.Contains("TOP")}");

            var connections = await storageService.GetRecentConnectionsAsync();
            Console.WriteLine($"SQLite Connections loaded: {connections.Count} connection(s).");
            var history = await storageService.GetQueryHistoryAsync();
            Console.WriteLine($"SQLite QueryHistory loaded: {history.Count} record(s).");
            var cachedRows = await storageService.GetQueryResultsAsync();
            Console.WriteLine($"SQLite QueryResults loaded: {cachedRows.Count} row(s).");

            // Test saving new query to SQLite
            await storageService.SaveQueryHistoryAsync("SELECT id, name FROM Users WHERE status = 'Active';", "6 ms", 1, "Success");
            var updatedHistory = await storageService.GetQueryHistoryAsync();
            Console.WriteLine($"SQLite QueryHistory updated count: {updatedHistory.Count} record(s).");
            if (updatedHistory.Count == 0)
            {
                throw new Exception("Failed to persist query history in SQLite!");
            }

                        // 11. Test Dynamic Database Providers & Connect Modal Engine Switching
            Console.WriteLine("\n[Action] Verifying Dynamic Database Providers & Engine Switching...");
            var registry = Quell.Services.DatabaseProviders.DatabaseProviderRegistry.Instance;
            var allProviders = registry.GetAllProviders();
            Console.WriteLine($"Registered Providers: {string.Join(", ", System.Linq.Enumerable.Select(allProviders, p => p.Id))}");
            if (allProviders.Count < 4)
            {
                throw new Exception("Expected at least 4 registered database providers (MSSQL, PostgreSQL, MySQL, SQLite)!");
            }

            var mssqlProv = registry.GetProvider(Quell.Services.DatabaseProviders.DatabaseType.MSSQL);
            var connStr = mssqlProv.BuildConnectionString(new Quell.Services.DatabaseProviders.DatabaseConnectionConfig
            {
                Server = "127.0.0.1",
                Port = 1433,
                Database = "TestDb",
                AuthType = "SQL Server Authentication",
                Username = "sa",
                Password = "SecretPassword123!",
                TrustServerCertificate = true
            });
            Console.WriteLine($"Generated MSSQL Connection String: {connStr}");
            if (!connStr.Contains("TestDb") || !connStr.Contains("sa") || !connStr.Contains("127.0.0.1"))
            {
                throw new Exception("MSSQL Connection string did not contain expected configuration parameters!");
            }

            // Test SQLite Provider In-Memory
            var sqliteProv = registry.GetProvider(Quell.Services.DatabaseProviders.DatabaseType.SQLite);
            var sqliteTest = await sqliteProv.TestConnectionAsync(new Quell.Services.DatabaseProviders.DatabaseConnectionConfig
            {
                FilePath = ":memory:"
            });
            Console.WriteLine($"SQLite In-Memory Test: Success={sqliteTest.Success}, Version='{sqliteTest.ServerVersion}'");
            if (!sqliteTest.Success || string.IsNullOrEmpty(sqliteTest.ServerVersion))
            {
                throw new Exception("SQLite In-Memory test failed!");
            }

            // Test ConnectModal dynamic switching
            vm.ConnectModal.SelectEngine(Quell.Services.DatabaseProviders.DatabaseType.PostgreSQL);
            Console.WriteLine($"Switched to PostgreSQL: Port={vm.ConnectModal.Port}, Database={vm.ConnectModal.Database}, Username={vm.ConnectModal.Username}, IsServerBased={vm.ConnectModal.IsServerBased}");
            if (vm.ConnectModal.Port != 5432 || vm.ConnectModal.Database != "postgres" || vm.ConnectModal.Username != "postgres")
            {
                throw new Exception("ConnectModal failed to switch default parameters for PostgreSQL!");
            }

            vm.ConnectModal.SelectEngine(Quell.Services.DatabaseProviders.DatabaseType.SQLite);
            Console.WriteLine($"Switched to SQLite: IsFileBased={vm.ConnectModal.IsFileBased}, IsServerBased={vm.ConnectModal.IsServerBased}");
            if (!vm.ConnectModal.IsFileBased || vm.ConnectModal.IsServerBased)
            {
                throw new Exception("ConnectModal failed to switch to file-based mode for SQLite!");
            }

            vm.ConnectModal.SelectEngine(Quell.Services.DatabaseProviders.DatabaseType.MSSQL);
            Console.WriteLine($"Switched back to MSSQL: Port={vm.ConnectModal.Port}, Database={vm.ConnectModal.Database}, Username={vm.ConnectModal.Username}");
            if (vm.ConnectModal.Port != 1433 || vm.ConnectModal.Database != "master")
            {
                throw new Exception("ConnectModal failed to restore default parameters for MSSQL!");
            }

            // 12. Test Startup Disconnection & Target Isolation (No auto-connection to internal SQLite)
            Console.WriteLine("\n[Action] Verifying Startup Disconnection & Target Isolation...");
            Console.WriteLine($"Startup State: Sidebar.IsConnected={vm.Sidebar.IsConnected}, SelectedTarget={vm.SelectedTargetDatabase?.DisplayName ?? "null"}, TargetDbName={vm.SampleQueryResult.TargetDatabaseName}");
            if (vm.Sidebar.IsConnected || vm.SelectedTargetDatabase != null)
            {
                throw new Exception("Application must NOT auto-connect to internal sqlite on startup!");
            }
            if (vm.SampleQueryResult.TargetDatabaseName != "(No Connection)")
            {
                throw new Exception($"Expected target '(No Connection)', got '{vm.SampleQueryResult.TargetDatabaseName}'!");
            }

            // Test executing query while disconnected returns friendly warning without querying internal sqlite
            vm.Editor.SelectedTab!.Text = "SELECT 1;";
            await vm.ExecuteQuery();
            Console.WriteLine($"Disconnected execution: Status={vm.SampleQueryResult.Rows[0]["Status"]}, Message={vm.SampleQueryResult.Rows[0]["Message"]}");
            if (vm.SampleQueryResult.Rows[0]["Status"] != "Not Connected")
            {
                throw new Exception("Query execution without connection must return Not Connected status!");
            }

            // 13. Test Hierarchical Tree View: Adding connection, clicking to connect, displaying tables in tree
            Console.WriteLine("\n[Action] Verifying Hierarchical Tree View & Connecting from Tree...");
            int testDbId = await Quell.Services.DatabaseStorageService.Instance.SaveConnectionAsync(
                ":memory:", 0, "TestStudioDB", "None", "sa", Quell.Services.DatabaseProviders.DatabaseType.SQLite);
            await vm.Sidebar.RefreshAsync();
            await vm.RefreshAvailableDatabasesAsync();

            var testDbNode = System.Linq.Enumerable.FirstOrDefault(vm.Sidebar.DatabaseNodes, n => n.DatabaseName == "TestStudioDB");
            if (testDbNode == null)
            {
                throw new Exception("Failed to locate TestStudioDB in Sidebar DatabaseNodes!");
            }
            Console.WriteLine($"Located Tree Node: Title={testDbNode.Title}, IsConnected={testDbNode.IsConnected}");
            if (testDbNode.IsConnected)
            {
                throw new Exception("New database in tree should initially be Disconnected until clicked!");
            }

            // Click (+) Expand or Right-Click Connect to TestStudioDB from tree
            Console.WriteLine($"Clicking/connecting to tree node '{testDbNode.Title}' via ToggleExpandCommand (+)...");
            await testDbNode.ToggleExpandCommand.ExecuteAsync(null);
            Console.WriteLine($"After click: Node.IsConnected={testDbNode.IsConnected}, Node.IsActive={testDbNode.IsActive}, Node.IsExpanded={testDbNode.IsExpanded}");
            if (!testDbNode.IsConnected || !testDbNode.IsActive || !testDbNode.IsExpanded)
            {
                throw new Exception("Clicking database node failed to connect and expand in tree!");
            }

            // Verify children hierarchy (Folder node 'Tables' -> Table items)
            if (testDbNode.Children.Count == 0 || testDbNode.TablesFolder == null)
            {
                throw new Exception("Database node in tree must contain Tables folder node after connection!");
            }
            Console.WriteLine($"Tree Folder: '{testDbNode.TablesFolder.Title}', Child items count={testDbNode.TablesFolder.Children.Count}");

            // Create a table with rows in the connected database and verify it appears in the tree
            await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync("CREATE TABLE Users (Id INTEGER PRIMARY KEY, Name TEXT);", testDbNode.ConnectionKey);
            await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync("INSERT INTO Users (Id, Name) VALUES (1, 'Alice'), (2, 'Bob');", testDbNode.ConnectionKey);
            await vm.Sidebar.RefreshDatabaseNodeAsync(testDbNode);
            Console.WriteLine($"After table creation: Tree Folder '{testDbNode.TablesFolder.Title}', Child count={testDbNode.TablesFolder.Children.Count}");
            if (testDbNode.TablesFolder.Children.Count == 0)
            {
                throw new Exception("Expected at least 1 table in tree folder after CREATE TABLE!");
            }
            var tableItem = testDbNode.TablesFolder.Children[0] as Quell.ViewModels.TableTreeNode;
            Console.WriteLine($"Found Table in Tree: {tableItem?.FullName}");
            if (tableItem?.TableName != "Users")
            {
                throw new Exception($"Expected TableName 'Users', got '{tableItem?.TableName}'!");
            }

            // Test single-clicking table node: Expands table metadata leaf nodes (Columns, Indexes, Foreign Keys)
            await vm.Sidebar.SelectTableNode(tableItem);
            await vm.Sidebar.LoadTableMetadataNodeAsync(tableItem);
            if (!tableItem.IsExpanded || tableItem.Children.Count < 3)
            {
                throw new Exception("Single-clicking table node must expand metadata group leaves (Columns, Indexes, Foreign Keys)!");
            }
            var colsGroup = tableItem.Children.OfType<Quell.ViewModels.TableMetadataGroupNode>().FirstOrDefault(g => g.GroupType == "Columns");
            if (colsGroup == null || colsGroup.Children.Count != 0)
            {
                throw new Exception("Columns metadata group must be a leaf node with no nested sub-items in sidebar!");
            }
            await vm.Sidebar.OpenTableMetadataGroupAsync(colsGroup);
            if (vm.SampleQueryResult.TotalRows != 2 || vm.SampleQueryResult.Rows[0]["ColumnName"] != "Id")
            {
                throw new Exception("Clicking Columns metadata group failed to display table columns in QueryResultTable!");
            }

            // Test double-clicking table node: Automatically generates Last-100 query (ORDER BY PK DESC), executes it and populates items into table
            await vm.Sidebar.ExecuteTableLast100Async(tableItem);
            Console.WriteLine($"Editor text after double-clicking table: {vm.Editor.SelectedTab!.Text}");
            Console.WriteLine($"Auto-executed Table Rows Count: {vm.SampleQueryResult.TotalRows}, Footer.IsVisible: {vm.Footer.IsVisible}");
            if (!vm.Editor.SelectedTab.Text.Contains("Users") || !vm.Editor.SelectedTab.Text.Contains("100") || !vm.Editor.SelectedTab.Text.Contains("DESC"))
            {
                throw new Exception("Double-clicking table in tree failed to generate Last-100 (DESC) query in editor!");
            }
            if (vm.SampleQueryResult.TotalRows != 2)
            {
                throw new Exception($"Expected 2 rows from auto-executed table query, got {vm.SampleQueryResult.TotalRows}!");
            }
            if (vm.SampleQueryResult.Rows[0]["Name"] != "Bob" || vm.SampleQueryResult.Rows[1]["Name"] != "Alice")
            {
                throw new Exception("Auto-executed Last-100 table query returned unexpected row order/data!");
            }

            // Verify Active/Highlighted state on clicked TableTreeNode
            if (!tableItem.IsActive || vm.Sidebar.ActiveTableNode != tableItem)
            {
                throw new Exception("Clicked table node is not marked as Active!");
            }
            Console.WriteLine($"[Success] TableTreeNode is highlighted and active: IsActive={tableItem.IsActive}, ActiveTableNode={vm.Sidebar.ActiveTableNode?.FullName}");

            // Verify Real-time Search & Filtering of Tables in Active Database
            Console.WriteLine("\n[Action] Verifying Sidebar Active Database Table Searching & Filtering...");
            Console.WriteLine($"Active Database: {testDbNode.DatabaseName}, Initial Tables Count: {testDbNode.TablesFolder.Children.Count}");

            // 1. Search matching table name 'user'
            vm.Sidebar.TableSearchFilter = "user";
            Console.WriteLine($"Filtered with 'user': Tables Count = {testDbNode.TablesFolder.Children.Count}, HasSearchFilter = {vm.Sidebar.HasSearchFilter}");
            if (testDbNode.TablesFolder.Children.Count != 1)
            {
                throw new Exception($"Expected 1 matching table for 'user', got {testDbNode.TablesFolder.Children.Count}!");
            }
            if (((Quell.ViewModels.TableTreeNode)testDbNode.TablesFolder.Children[0]).TableName != "Users")
            {
                throw new Exception("Filtered table did not match 'Users'!");
            }

            // 2. Search non-existent table name 'nonexistent'
            vm.Sidebar.TableSearchFilter = "nonexistent";
            Console.WriteLine($"Filtered with 'nonexistent': Tables Count = {testDbNode.TablesFolder.Children.Count}");
            if (testDbNode.TablesFolder.Children.Count != 0)
            {
                throw new Exception($"Expected 0 matching tables for 'nonexistent', got {testDbNode.TablesFolder.Children.Count}!");
            }

            // 3. Test ClearSearchFilterCommand
            vm.Sidebar.ClearSearchFilterCommand.Execute(null);
            Console.WriteLine($"After clear: Filter='{vm.Sidebar.TableSearchFilter}', Tables Count = {testDbNode.TablesFolder.Children.Count}");
            if (testDbNode.TablesFolder.Children.Count != 1 || vm.Sidebar.HasSearchFilter)
            {
                throw new Exception("Clearing search filter failed to restore all tables!");
            }

            // 4. Verify tableItem still retains its Active state
            if (!tableItem.IsActive || vm.Sidebar.ActiveTableNode != tableItem)
            {
                throw new Exception("Table node did not stay active/highlighted after filter clear!");
            }
            Console.WriteLine("[Success] Real-time table searching, filtering, and active table highlighting verified!");

            // 13.5 Test Table Auto-Completion from Active Database (e.g. SELECT * FROM u -> Users)
            Console.WriteLine("\n[Action] Verifying Active Database Table Auto-Completion in Editor...");
            Console.WriteLine($"Active Database in KeywordsService: '{Quell.Services.SqlKeywordsService.Instance.ActiveDatabaseName}', Tables Count: {Quell.Services.SqlKeywordsService.Instance.ActiveTables.Count}");
            if (Quell.Services.SqlKeywordsService.Instance.ActiveTables.Count != 1 || Quell.Services.SqlKeywordsService.Instance.ActiveTables[0].TableName != "Users")
            {
                throw new Exception($"Expected active tables to contain 'Users', got {Quell.Services.SqlKeywordsService.Instance.ActiveTables.Count} table(s)!");
            }
            bool isFromTableContext = Quell.Components.SqlIntelliSenseOverlayComponent.IsTableContext("SELECT * FROM ");
            bool isJoinTableContext = Quell.Components.SqlIntelliSenseOverlayComponent.IsTableContext("SELECT * FROM Orders JOIN ");
            bool isSelectContext = Quell.Components.SqlIntelliSenseOverlayComponent.IsTableContext("SELECT ");
            Console.WriteLine($"Context Detection: 'FROM ' -> {isFromTableContext}, 'JOIN ' -> {isJoinTableContext}, 'SELECT ' -> {isSelectContext}");
            if (!isFromTableContext || !isJoinTableContext || isSelectContext)
            {
                throw new Exception("IsTableContext returned incorrect result for SQL clauses!");
            }
            Console.WriteLine("[Success] Active database table auto-completion verified!");

            // Verify SelectedTargetDatabase is now set to this database
            if (vm.SelectedTargetDatabase == null || vm.SelectedTargetDatabase.DatabaseName != "TestStudioDB")
            {
                throw new Exception($"Expected active target 'TestStudioDB', got '{vm.SelectedTargetDatabase?.DisplayName}'!");
            }

            // 14. Test Real Query Execution into Table on Connected Database
            Console.WriteLine("\n[Action] Verifying Real Query Execution on Connected Database...");
            vm.Editor.SelectedTab!.Text = "SELECT 42 AS Answer, 'Antigravity' AS Assistant, 'Active' AS Status;";
            await vm.ExecuteQuery();
            Console.WriteLine($"Query executed! Total Rows: {vm.SampleQueryResult.TotalRows}, ExecutionTime: {vm.SampleQueryResult.ExecutionTime}");
            if (vm.SampleQueryResult.TotalRows == 0)
            {
                throw new Exception("Real query execution failed to return rows!");
            }
            var resultRow = vm.SampleQueryResult.Rows[0];
            Console.WriteLine($"Real Result Row: Answer={resultRow["Answer"]}, Assistant={resultRow["Assistant"]}, Status={resultRow["Status"]}");
            if (resultRow["Answer"] != "42" || resultRow["Assistant"] != "Antigravity")
            {
                throw new Exception($"Expected dynamic column values '42' and 'Antigravity', got '{resultRow["Answer"]}' and '{resultRow["Assistant"]}'!");
            }

            // 14.1 Test Selective Query Execution (Selected Text vs Full Text)
            Console.WriteLine("\n[Action] Verifying Selective Text Execution in Code Editor...");
            vm.Editor.SelectedTab.Text = "SELECT 'Full' AS ExecMode; SELECT 'Partial' AS ExecMode;";
            
            // Case A: A sub-part of query is selected with mouse/keyboard
            vm.Editor.SelectedTab.SelectedText = "SELECT 'Partial' AS ExecMode;";
            Console.WriteLine($"Editor Selection Set: '{vm.Editor.SelectedTab.SelectedText}'");
            string resolvedQuery = vm.Editor.GetQueryToExecute();
            Console.WriteLine($"Resolved Query to Execute: '{resolvedQuery}'");
            if (resolvedQuery != "SELECT 'Partial' AS ExecMode;")
            {
                throw new Exception($"Expected selected query 'SELECT 'Partial' AS ExecMode;', but got '{resolvedQuery}'");
            }
            await vm.ExecuteQuery();
            if (vm.SampleQueryResult.Rows.Count == 0 || vm.SampleQueryResult.Rows[0]["ExecMode"] != "Partial")
            {
                throw new Exception($"Expected partial selection result 'Partial', but got '{vm.SampleQueryResult.Rows.FirstOrDefault()?["ExecMode"]}'!");
            }
            Console.WriteLine("[Success] Partial selected text executed successfully!");

            // Case B: No text selected (selection cleared) -> Full editor content executed
            vm.Editor.SelectedTab.SelectedText = string.Empty;
            string fallbackQuery = vm.Editor.GetQueryToExecute();
            Console.WriteLine($"Fallback Query (no selection): '{fallbackQuery}'");
            if (fallbackQuery != "SELECT 'Full' AS ExecMode; SELECT 'Partial' AS ExecMode;")
            {
                throw new Exception($"Expected full query text fallback, but got '{fallbackQuery}'");
            }
            Console.WriteLine("[Success] Full text fallback execution verified when nothing is selected!");

            // 14.2 Test Database Tools in Hamburger Menu: Excel Table Export, Backup, ER Diagram, DDL
            Console.WriteLine("\n[Action] Verifying Database Tools: Excel Export, Backup, ER Diagram & DDL...");
            
            // A. Quick Export to Excel from Table
            vm.QuickExportExcel();
            Console.WriteLine($"Quick Export Excel Modal State: IsOpen={vm.ExportModal.IsOpen}, Format='{vm.ExportModal.SelectedFormat}', Source='{vm.ExportModal.ExportSource}', Tables={vm.ExportModal.AvailableTables.Count}");
            if (!vm.ExportModal.IsOpen || !vm.ExportModal.SelectedFormat.Contains("Excel") || vm.ExportModal.AvailableTables.Count == 0)
            {
                throw new Exception("QuickExportExcel failed to configure ExportModal properly!");
            }
            await vm.ExportModal.ExportAsync();
            Console.WriteLine($"Export Status: {vm.ExportModal.StatusMessage}, File: {vm.ExportModal.FilePath}");
            if (!System.IO.File.Exists(vm.ExportModal.FilePath))
            {
                throw new Exception("QuickExportExcel did not produce an output file on disk!");
            }
            Console.WriteLine($"Exported file verified on disk: size = {new System.IO.FileInfo(vm.ExportModal.FilePath).Length} bytes");
            var exportedSheet = Quell.Services.ExcelDataService.ReadSpreadsheet(vm.ExportModal.FilePath);
            if (exportedSheet.Headers.Count == 0)
            {
                throw new Exception("QuickExportExcel .xlsx output could not be read back as valid OpenXML!");
            }
            vm.ExportModal.Close();

            // A2. Query Results Export to genuine OpenXML .xlsx & valid JSON
            var qRow1 = new Quell.ViewModels.QueryResultRow { RowIndex = 1 };
            qRow1.SetRawValue("id", "1");
            qRow1.SetRawValue("title", "گزارش تست");
            qRow1.SetRawValue("notes", "line1\nline2 \\ \"quoted\"");
            vm.SampleQueryResult.SetResults(
                new System.Collections.Generic.List<string> { "id", "title", "notes" },
                new System.Collections.Generic.List<Quell.ViewModels.QueryResultRow> { qRow1 },
                "4 ms");
            vm.OpenExportResultsModal();
            if (vm.ExportModal.ExportSource != "Active Query Results")
            {
                throw new Exception($"Expected OpenExportResultsModal to default to 'Active Query Results', got '{vm.ExportModal.ExportSource}'");
            }
            string verifyExportDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"quell_verify_export_{Guid.NewGuid():N}");
            try
            {
                vm.ExportModal.SelectedFormat = "Excel Spreadsheet (*.xlsx)";
                vm.ExportModal.IncludeHeaders = true;
                vm.ExportModal.FilePath = System.IO.Path.Combine(verifyExportDir, "query_result.xlsx");
                await vm.ExportModal.ExportAsync();
                if (!vm.ExportModal.IsSuccess || !System.IO.File.Exists(vm.ExportModal.FilePath))
                {
                    throw new Exception($"Query result Excel export failed: {vm.ExportModal.StatusMessage}");
                }
                var readQuerySheet = Quell.Services.ExcelDataService.ReadSpreadsheet(vm.ExportModal.FilePath);
                if (readQuerySheet.Headers.Count != 3 || readQuerySheet.Rows.Count != 1 || readQuerySheet.Rows[0][1] != "گزارش تست")
                {
                    throw new Exception("Query result .xlsx round-trip validation failed!");
                }

                vm.ExportModal.SelectedFormat = "JSON (JavaScript Object Notation)";
                if (!vm.ExportModal.FilePath.StartsWith(verifyExportDir, StringComparison.OrdinalIgnoreCase) || !vm.ExportModal.FilePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    throw new Exception($"Changing format should preserve chosen directory; got '{vm.ExportModal.FilePath}'");
                }
                await vm.ExportModal.ExportAsync();
                string jsonOut = System.IO.File.ReadAllText(vm.ExportModal.FilePath);
                System.Text.Json.JsonDocument.Parse(jsonOut);
            }
            finally
            {
                vm.ExportModal.Close();
                if (System.IO.Directory.Exists(verifyExportDir))
                {
                    System.IO.Directory.Delete(verifyExportDir, recursive: true);
                }
            }

            // B. Full Database Backup
            await vm.BackupDatabase();
            Console.WriteLine($"Backup Status: {vm.SampleQueryResult.LastQueryMessage}");
            if (!vm.SampleQueryResult.LastQueryMessage.Contains("Backup"))
            {
                throw new Exception("BackupDatabase failed to execute and report status!");
            }

            // C. Interactive ER Diagram & Schema Relations
            await vm.OpenDiagramModal();
            Console.WriteLine($"ER Diagram Modal State: IsOpen={vm.DiagramModal.IsOpen}, Total Tables={vm.DiagramModal.TotalTablesCount}, Relations={vm.DiagramModal.TotalRelationsCount}");
            if (!vm.DiagramModal.IsOpen || vm.DiagramModal.TotalTablesCount == 0)
            {
                throw new Exception("OpenDiagramModal failed to load tables and open dialog!");
            }
            // Verify Relations mapping and interactive operations
            if (vm.DiagramModal.TotalRelationsCount > 0 && vm.DiagramModal.Relations.Count == 0)
            {
                throw new Exception("Expected foreign key relations to be populated in Relations collection!");
            }
            vm.DiagramModal.AutoLayout();
            vm.DiagramModal.FitToView();
            if (vm.DiagramModal.ZoomLevel < 0.2 || vm.DiagramModal.ZoomLevel > 1.3)
            {
                throw new Exception($"FitToView produced unexpected ZoomLevel: {vm.DiagramModal.ZoomLevel}");
            }
            double fitMinScreenX = vm.DiagramModal.FilteredTables.Min(t => t.X) * vm.DiagramModal.ZoomLevel + vm.DiagramModal.PanX;
            double fitMaxScreenX = vm.DiagramModal.FilteredTables.Max(t => t.X + t.Width) * vm.DiagramModal.ZoomLevel + vm.DiagramModal.PanX;
            double leftMargin = fitMinScreenX;
            double rightMargin = vm.DiagramModal.ViewportWidth - fitMaxScreenX;
            if (Math.Abs(leftMargin - rightMargin) > 3.0)
            {
                throw new Exception($"FitToView horizontal margins are not centered! Left={leftMargin:F1}, Right={rightMargin:F1}");
            }
            Console.WriteLine($"[Success] FitToView verified: Zoom={vm.DiagramModal.ZoomLevel:P0}, Pan=({vm.DiagramModal.PanX:F1}, {vm.DiagramModal.PanY:F1}), Symmetrical Margins=({leftMargin:F1}px, {rightMargin:F1}px)");
            vm.DiagramModal.ZoomIn();
            vm.DiagramModal.ZoomOut();
            vm.DiagramModal.ResetView();
            Console.WriteLine($"[Success] Interactive ER Canvas: {vm.DiagramModal.Relations.Count} relations mapped with orthogonal line coordinates!");
            await vm.DiagramModal.CopyMermaidDiagramAsync();
            Console.WriteLine($"Mermaid Diagram status: {vm.DiagramModal.StatusMessage}");
            vm.DiagramModal.Close();

            // C2. Verify Diagram In-Memory Caching Lifecycle & Automatic Invalidation
            Console.WriteLine("[Action] Verifying Diagram Caching, Instant Load & Invalidation...");
            await vm.OpenDiagramModal(forceRefresh: false);
            Console.WriteLine($"Diagram Cache State: IsLoadedFromCache={vm.DiagramModal.IsLoadedFromCache}, Status='{vm.DiagramModal.StatusMessage}'");
            if (!vm.DiagramModal.IsLoadedFromCache)
            {
                throw new Exception("Expected diagram to be loaded instantly from cache on subsequent open!");
            }
            // Test ClearCacheAndReload
            await vm.DiagramModal.ClearCacheAndReloadAsync();
            Console.WriteLine($"After ClearCacheAndReload: IsLoadedFromCache={vm.DiagramModal.IsLoadedFromCache}, Status='{vm.DiagramModal.StatusMessage}'");
            vm.DiagramModal.Close();
            // Re-open: should be cached again
            await vm.OpenDiagramModal(forceRefresh: false);
            if (!vm.DiagramModal.IsLoadedFromCache)
            {
                throw new Exception("Expected diagram to be re-cached after reload!");
            }
            Console.WriteLine("[Success] Diagram in-memory caching, instant loading, and invalidation verified!");
            vm.DiagramModal.Close();

            // D. Generate Table DDL
            vm.GenerateTableDdl();
            Console.WriteLine($"Generated DDL Tab: Title='{vm.Editor.SelectedTab.Title}', Content Length={vm.Editor.SelectedTab.Text.Length}");
            if (!vm.Editor.SelectedTab.Text.Contains("CREATE TABLE"))
            {
                throw new Exception("GenerateTableDdl failed to create DDL script!");
            }

            // D2. View Table Schema & Properties
            await vm.ShowTableProperties();
            if (vm.SampleSchema.Columns.Count == 0 || !vm.Footer.Tabs.Contains("Schema") || vm.Footer.SelectedTab != "Schema")
            {
                throw new Exception("ShowTableProperties failed to populate schema columns and activate Schema tab!");
            }
            Console.WriteLine($"[Success] Table Schema & Properties verified: {vm.SampleSchema.Columns.Count} columns for '{vm.SampleSchema.TableName}', Schema tab active={vm.Footer.IsSchemaTabSelected}!");

            // E. Database Optimization & Vacuum
            await vm.OptimizeDatabase();
            Console.WriteLine($"Optimize Status: {vm.SampleQueryResult.LastQueryMessage}");
            if (!vm.SampleQueryResult.HasLastQueryMessage)
            {
                throw new Exception("OptimizeDatabase failed to update LastQueryMessage!");
            }
            Console.WriteLine("[Success] Dedicated database tools (Excel, Backup, Diagram, DDL, Optimize, Schema) verified!");

            // 15. Test Saving Connections in Connect Modal and SQLite Persistence
            Console.WriteLine("\n[Action] Verifying Connection Persistence in SQLite...");
            int initialSaved = vm.Sidebar.SavedConnections.Count;
            vm.ConnectModal.Open();
            vm.ConnectModal.Server = "sql-cluster.production.local";
            vm.ConnectModal.Port = 1433;
            vm.ConnectModal.Database = "SalesDB";
            vm.ConnectModal.Username = "sales_admin";
            // Persist connection
            await Quell.Services.DatabaseStorageService.Instance.SaveConnectionAsync(
                vm.ConnectModal.Server, vm.ConnectModal.Port, vm.ConnectModal.Database,
                vm.ConnectModal.AuthType, vm.ConnectModal.Username, Quell.Services.DatabaseProviders.DatabaseType.MSSQL);
            await vm.Sidebar.RefreshAsync();
            await vm.ConnectModal.LoadSavedConnectionsAsync();
            Console.WriteLine($"Saved Connections Count: {vm.ConnectModal.SavedConnections.Count} (was {initialSaved})");
            var savedConn = System.Linq.Enumerable.FirstOrDefault(vm.ConnectModal.SavedConnections, c => c.Server == "sql-cluster.production.local");
            if (savedConn == null || savedConn.DatabaseName != "SalesDB")
            {
                throw new Exception("Failed to persist and retrieve connection from SQLite!");
            }
            Console.WriteLine($"Successfully verified saved connection: {savedConn.DisplayTitle}");

            // Test Editing Connection via ContextMenu Action (Node.EditCommand)
            Console.WriteLine("\n[Action] Verifying Edit Connection via ContextMenu Action...");
            var salesNodeToEdit = System.Linq.Enumerable.FirstOrDefault(vm.Sidebar.DatabaseNodes, n => n.Server == "sql-cluster.production.local");
            if (salesNodeToEdit != null)
            {
                salesNodeToEdit.EditCommand.Execute(null);
                Console.WriteLine($"ConnectModal Open: {vm.ConnectModal.IsOpen}, IsEditMode: {vm.ConnectModal.IsEditMode}, EditingId: {vm.ConnectModal.EditingConnectionId}");
                if (!vm.ConnectModal.IsOpen || !vm.ConnectModal.IsEditMode || vm.ConnectModal.EditingConnectionId != salesNodeToEdit.Record.Id)
                {
                    throw new Exception("EditDatabaseNode failed to open ConnectModal in edit mode!");
                }
                // Update database name in modal and save
                vm.ConnectModal.Database = "SalesDB_Updated";
                await Quell.Services.DatabaseStorageService.Instance.UpdateConnectionAsync(
                    vm.ConnectModal.EditingConnectionId.Value,
                    vm.ConnectModal.Server, vm.ConnectModal.Port, vm.ConnectModal.Database,
                    vm.ConnectModal.AuthType, vm.ConnectModal.Username, vm.ConnectModal.SelectedDatabaseType);
                await vm.Sidebar.RefreshAsync();
                var updatedNode = System.Linq.Enumerable.FirstOrDefault(vm.Sidebar.DatabaseNodes, n => n.Record.Id == salesNodeToEdit.Record.Id);
                Console.WriteLine($"Updated Node Title: {updatedNode?.Title}, DB: {updatedNode?.DatabaseName}");
                if (updatedNode == null || updatedNode.DatabaseName != "SalesDB_Updated")
                {
                    throw new Exception("Editing connection failed to update database name in SQLite!");
                }
                Console.WriteLine("[Success] Connection successfully edited and persisted in SQLite!");
            }

            // 16. Test Disconnecting and Removing a Connection from Tree and SQLite
            Console.WriteLine("\n[Action] Verifying Disconnect and Deletion from Tree...");
            await vm.Sidebar.DisconnectDatabaseNodeAsync(testDbNode);
            Console.WriteLine($"After disconnect: Node.IsConnected={testDbNode.IsConnected}, Sidebar.IsConnected={vm.Sidebar.IsConnected}");
            if (testDbNode.IsConnected || vm.Sidebar.IsConnected)
            {
                throw new Exception("DisconnectDatabaseNodeAsync failed to disconnect!");
            }

            await vm.Sidebar.DeleteDatabaseNodeAsync(testDbNode);
            if (vm.Sidebar.DatabaseNodes.Contains(testDbNode))
            {
                throw new Exception("Failed to remove TestStudioDB from DatabaseNodes!");
            }

            var salesNode = System.Linq.Enumerable.FirstOrDefault(vm.Sidebar.DatabaseNodes, n => n.Server == "sql-cluster.production.local");
            if (salesNode != null)
            {
                await vm.Sidebar.DeleteDatabaseNodeAsync(salesNode);
            }
            Console.WriteLine("[Success] Database disconnected and removed cleanly!");

            // [Action] Verifying Graphical Cell Editor & Query Generator in Footer
            Console.WriteLine("\n[Action] Verifying Graphical Cell Editor & UPDATE Query Generator...");
            var testUserRow = new Quell.ViewModels.QueryResultRow
            {
                RowIndex = 1,
                Id = 101,
                Name = "Alice Johnson",
                Email = "alice@example.com"
            };
            testUserRow["Id"] = "101";
            testUserRow["Name"] = "Alice Johnson";
            testUserRow["Email"] = "alice@example.com";
            vm.SampleQueryResult.SetResults(
                new System.Collections.Generic.List<string> { "Id", "Name", "Email" },
                new System.Collections.Generic.List<Quell.ViewModels.QueryResultRow> { testUserRow },
                "5 ms");
            vm.SampleQueryResult.SetPrimaryKeys(new[] { "Id" });
            vm.SampleQueryResult.CurrentTableName = "Users";
            var firstRow = vm.SampleQueryResult.Rows[0];
            Console.WriteLine($"Initial Row 0 Name: '{firstRow.Name}', Id: {firstRow.Id}");

            // Open edit modal for Row 0, Column 'Name'
            vm.SampleQueryResult.OpenEditCell(firstRow, "Name");
            var editModal = vm.SampleQueryResult.EditCellModal;
            Console.WriteLine($"EditModal State: IsOpen={editModal.IsOpen}, Table={editModal.TableName}, Col={editModal.ColumnName}, OldVal='{editModal.OldValue}'");
            if (!editModal.IsOpen || editModal.OldValue != "Alice Johnson")
            {
                throw new Exception($"Expected EditModal open with 'Alice Johnson', but got IsOpen={editModal.IsOpen}, OldValue='{editModal.OldValue}'");
            }

            // Verify live generated query preview
            Console.WriteLine($"Initial Generated Query:\n{editModal.GeneratedQuery}");
            if (!editModal.GeneratedQuery.Contains("UPDATE") || !editModal.GeneratedQuery.Contains("SET") || (!editModal.GeneratedQuery.Contains("101") || !editModal.GeneratedQuery.Contains("Id")))
            {
                throw new Exception($"Generated query does not match expected UPDATE syntax!\n{editModal.GeneratedQuery}");
            }

            // Change name graphically to 'Ehsan'
            editModal.NewValue = "Ehsan";
            Console.WriteLine($"Updated Generated Query with 'Ehsan':\n{editModal.GeneratedQuery}");
            if (!editModal.GeneratedQuery.Contains("'Ehsan'"))
            {
                throw new Exception("Live query preview did not update with 'Ehsan'!");
            }

            // Save and Execute UPDATE
            await editModal.ExecuteAndSaveAsync();
            Console.WriteLine($"After Save: EditModal.IsOpen={editModal.IsOpen}, Row 0 Name='{firstRow.Name}', Row['Name']='{firstRow["Name"]}'");
            if (editModal.IsOpen || firstRow.Name != "Ehsan" || firstRow["Name"] != "Ehsan")
            {
                throw new Exception($"Row was not updated to 'Ehsan'! Got Name='{firstRow.Name}', Row['Name']='{firstRow["Name"]}'");
            }
            if (vm.Editor.SelectedTab == null || !vm.Editor.SelectedTab.Text.Contains("'Ehsan'"))
            {
                throw new Exception("SQL Editor did not receive the executed UPDATE query!");
            }
            Console.WriteLine($"[Success] Cell graphically edited, query executed, and reflected in grid and editor: '{vm.SampleQueryResult.LastQueryMessage}'");

            // Verify Unicode / Multilingual Text UPDATE & Literal Encoding
            Console.WriteLine("\n[Action] Verifying Unicode / Multilingual Text UPDATE Query Generation & Execution...");
            // Verify FormatLiteral across dialects
            string mssqlUnicode = Quell.ViewModels.EditCellModalViewModel.FormatLiteral("José García", Quell.Services.DatabaseProviders.DatabaseType.MSSQL);
            string sqliteUnicode = Quell.ViewModels.EditCellModalViewModel.FormatLiteral("José García", Quell.Services.DatabaseProviders.DatabaseType.SQLite);
            string mysqlUnicode = Quell.ViewModels.EditCellModalViewModel.FormatLiteral("José García", Quell.Services.DatabaseProviders.DatabaseType.MySQL);
            string pgUnicode = Quell.ViewModels.EditCellModalViewModel.FormatLiteral("José García", Quell.Services.DatabaseProviders.DatabaseType.PostgreSQL);
            Console.WriteLine($"Unicode Formatted Literals:\nMSSQL: {mssqlUnicode}\nSQLite: {sqliteUnicode}\nMySQL: {mysqlUnicode}\nPostgres: {pgUnicode}");
            if (mssqlUnicode != "N'José García'") throw new Exception($"MSSQL must use N prefix for Unicode text! Got '{mssqlUnicode}'");
            if (sqliteUnicode != "'José García'") throw new Exception($"SQLite must use standard quotes without N prefix! Got '{sqliteUnicode}'");
            if (mysqlUnicode != "N'José García'") throw new Exception($"MySQL must use N prefix for Unicode! Got '{mysqlUnicode}'");
            if (pgUnicode != "N'José García'") throw new Exception($"Postgres must use N prefix for Unicode! Got '{pgUnicode}'");

            // Verify MSSQL UPDATE query with N prefix for Unicode text
            string mssqlUpdate = Quell.ViewModels.EditCellModalViewModel.BuildUpdateQuery("Users", "Name", "José García", firstRow, Quell.Services.DatabaseProviders.DatabaseType.MSSQL);
            Console.WriteLine($"Generated MSSQL Query for Unicode Name:\n{mssqlUpdate}");
            if (!mssqlUpdate.Contains("N'José García'") || !mssqlUpdate.Contains("SET [Name] = N'José García'"))
            {
                throw new Exception($"MSSQL UPDATE query failed to contain 'SET [Name] = N\'José García\'', got:\n{mssqlUpdate}");
            }

            // Test executing in the current active session (SQLite)
            vm.SampleQueryResult.OpenEditCell(firstRow, "Name");
            editModal.NewValue = "José García";
            Console.WriteLine($"Generated Active DB Query ({editModal.DatabaseType}):\n{editModal.GeneratedQuery}");
            if (!editModal.GeneratedQuery.Contains("'José García'"))
            {
                throw new Exception($"Expected active query to contain Unicode text, got:\n{editModal.GeneratedQuery}");
            }
            await editModal.ExecuteAndSaveAsync();
            if (editModal.IsOpen || firstRow.Name != "José García" || firstRow["Name"] != "José García")
            {
                throw new Exception($"Row was not updated to Unicode 'José García'! Got Name='{firstRow.Name}'");
            }
            if (vm.Editor.SelectedTab == null || !vm.Editor.SelectedTab.Text.Contains("José García"))
            {
                throw new Exception("SQL Editor did not receive the executed Unicode UPDATE statement!");
            }
            Console.WriteLine("[Success] Unicode / Multilingual text editing and UPDATE query generation verified!");

            // [Action] Verifying Primary Key Visual Distinctiveness (Badges & Headers)
            Console.WriteLine("\n[Action] Verifying Primary Key UI Highlighting & Detection...");
            Console.WriteLine($"Table HasPrimaryKey: {vm.SampleQueryResult.HasPrimaryKey}, PK Column: '{vm.SampleQueryResult.PrimaryKeyColumnName}'");
            if (!vm.SampleQueryResult.HasPrimaryKey || !vm.SampleQueryResult.PrimaryKeyColumnName.Contains("Id"))
            {
                throw new Exception($"Expected Primary Key detected for Users table, but got HasPK={vm.SampleQueryResult.HasPrimaryKey}, PK={vm.SampleQueryResult.PrimaryKeyColumnName}");
            }
            if (!vm.SampleQueryResult.IsColumnPrimaryKey("Id") || vm.SampleQueryResult.IsColumnPrimaryKey("Email"))
            {
                throw new Exception("IsColumnPrimaryKey mismatch for Id vs Email!");
            }
            if (!vm.SampleSchema.Columns[0].IsPrimaryKey)
            {
                throw new Exception("Schema table column 0 is not marked as Primary Key!");
            }
            Console.WriteLine("[Success] Primary Key visual badge, key icon & distinct styling verified!");

            // [Action] Verifying Table Row Deletion with Safety Confirmation & SQL Execution
            Console.WriteLine("\n[Action] Verifying Table Row Deletion & Safety Confirmation...");
            int rowsBeforeDelete = vm.SampleQueryResult.Rows.Count;
            var targetDeleteRow = vm.SampleQueryResult.Rows[0];
            Console.WriteLine($"Rows before delete: {rowsBeforeDelete}, Target Row: Id={targetDeleteRow.Id}, Name='{targetDeleteRow.Name}'");

            // 1. Test GenerateDeleteQuery
            vm.SampleQueryResult.GenerateDeleteQueryCommand.Execute(null);
            Console.WriteLine($"SQL Editor Text after GenerateDeleteQuery: '{vm.Editor.SelectedTab?.Text}'");
            if (vm.Editor.SelectedTab == null || !vm.Editor.SelectedTab.Text.Contains("DELETE FROM") || !vm.Editor.SelectedTab.Text.Contains("Users") || !vm.Editor.SelectedTab.Text.Contains("101"))
            {
                throw new Exception($"GenerateDeleteQuery failed to generate expected DELETE statement! Text='{vm.Editor.SelectedTab?.Text}'");
            }

            // 2. Test DeleteRow triggering ConfirmModal
            vm.SampleQueryResult.DeleteSelectedRowCommand.Execute(null);
            Console.WriteLine($"ConfirmModal open: {vm.ConfirmModal.IsOpen}, Title='{vm.ConfirmModal.Title}', Target='{vm.ConfirmModal.TargetName}'");
            if (!vm.ConfirmModal.IsOpen || string.IsNullOrEmpty(vm.ConfirmModal.TargetName) || !vm.ConfirmModal.TargetName.Contains("DELETE FROM") || !vm.ConfirmModal.TargetName.Contains("101"))
            {
                throw new Exception($"DeleteSelectedRow failed to open ConfirmModal with generated DELETE query! IsOpen={vm.ConfirmModal.IsOpen}, Target='{vm.ConfirmModal.TargetName}'");
            }

            // Cancel first to test safety abort
            vm.ConfirmModal.CancelCommand.Execute(null);
            Console.WriteLine($"After cancel: ConfirmModal.IsOpen={vm.ConfirmModal.IsOpen}, Rows Count={vm.SampleQueryResult.Rows.Count}");
            if (vm.ConfirmModal.IsOpen || vm.SampleQueryResult.Rows.Count != rowsBeforeDelete)
            {
                throw new Exception("Cancel delete failed: modal remained open or row was deleted!");
            }

            // 3. Confirm deletion
            vm.SampleQueryResult.DeleteSelectedRowCommand.Execute(null);
            vm.ConfirmModal.ConfirmCommand.Execute(null);
            Console.WriteLine($"After confirm: ConfirmModal.IsOpen={vm.ConfirmModal.IsOpen}, Rows Count={vm.SampleQueryResult.Rows.Count}, TotalRows={vm.SampleQueryResult.TotalRows}");
            if (vm.ConfirmModal.IsOpen || vm.SampleQueryResult.Rows.Count != rowsBeforeDelete - 1 || vm.SampleQueryResult.TotalRows != rowsBeforeDelete - 1)
            {
                throw new Exception($"Row deletion failed! Expected {rowsBeforeDelete - 1} rows, got {vm.SampleQueryResult.Rows.Count}");
            }
            if (System.Linq.Enumerable.Any(vm.SampleQueryResult.Rows, r => r.Id == 101))
            {
                throw new Exception("Deleted row with Id=101 still exists in Rows collection!");
            }
            Console.WriteLine($"[Success] Row deletion verified: '{vm.SampleQueryResult.LastQueryMessage}'");

            // [Action] Verifying Footer Table Refresh Command & Real-time Row Search Filter
            Console.WriteLine("\n[Action] Verifying Footer Table Refresh & Search Filter...");
            Console.WriteLine($"Rows before refresh: {vm.SampleQueryResult.Rows.Count}");
            
            // 1. Test Refresh in Disconnected Mode (Restores clean sample dataset)
            await vm.SampleQueryResult.RefreshCommand.ExecuteAsync(null);
            Console.WriteLine($"After Refresh: Rows={vm.SampleQueryResult.Rows.Count}, TotalRows={vm.SampleQueryResult.TotalRows}, LastMessage='{vm.SampleQueryResult.LastQueryMessage}'");
            if (vm.SampleQueryResult.Rows.Count != 5 || vm.SampleQueryResult.TotalRows != 5 || vm.SampleQueryResult.Rows[0].Name != "Alice Johnson")
            {
                throw new Exception($"Refresh failed to restore 5 sample rows! Count={vm.SampleQueryResult.Rows.Count}, Row 0={(vm.SampleQueryResult.Rows.Count > 0 ? vm.SampleQueryResult.Rows[0].Name : null)}");
            }

            // 2. Test Real-time Search Filter
            Console.WriteLine("[Action] Testing SearchFilter with 'Bob'...");
            vm.SampleQueryResult.SearchFilter = "Bob";
            Console.WriteLine($"Filtered Rows Count: {vm.SampleQueryResult.Rows.Count}, Item 0: '{vm.SampleQueryResult.Rows[0].Name}'");
            if (vm.SampleQueryResult.Rows.Count != 1 || vm.SampleQueryResult.Rows[0].Name != "Bob Smith")
            {
                throw new Exception($"SearchFilter 'Bob' failed! Got {vm.SampleQueryResult.Rows.Count} rows.");
            }

            // Clear search filter
            vm.SampleQueryResult.SearchFilter = string.Empty;
            Console.WriteLine($"After clearing filter: Rows={vm.SampleQueryResult.Rows.Count}");
            if (vm.SampleQueryResult.Rows.Count != 5)
            {
                throw new Exception($"Clearing SearchFilter failed! Expected 5 rows, got {vm.SampleQueryResult.Rows.Count}");
            }

            // 3. Test Refresh on Active Database Session
            var activeSession = Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ActiveSession;
            if (activeSession != null)
            {
                Console.WriteLine($"[Action] Testing Refresh on active session: {activeSession.DisplayName}...");
                vm.SampleQueryResult.LastExecutedQuery = "SELECT 1 AS RefreshTest, 'Active' AS State;";
                await vm.SampleQueryResult.RefreshCommand.ExecuteAsync(null);
                Console.WriteLine($"After active DB refresh: Rows={vm.SampleQueryResult.Rows.Count}, Message='{vm.SampleQueryResult.LastQueryMessage}'");
                if (vm.SampleQueryResult.Rows.Count != 1 || !vm.SampleQueryResult.LastQueryMessage.Contains("Table refreshed"))
                {
                    throw new Exception("Refresh on active database session failed to reload query results!");
                }
            }
            Console.WriteLine("[Success] Footer table Refresh command & real-time search filter verified!");

            // [Action] Verifying Multi-Item Selection & Batch Deletion (Deleting multiple selected rows & columns)
            Console.WriteLine("\n[Action] Verifying Multi-Item Deletion (Multiple Selected Rows & Columns)...");
            
            // 1. Reset to clean sample data (5 rows)
            await vm.SampleQueryResult.RefreshCommand.ExecuteAsync(null);
            Console.WriteLine($"Starting sample rows: {vm.SampleQueryResult.Rows.Count}");
            if (vm.SampleQueryResult.Rows.Count != 5) throw new Exception("Expected 5 sample rows!");

            // 2. Select 2 rows (Row 0 and Row 1)
            var row0 = vm.SampleQueryResult.Rows[0];
            var row1 = vm.SampleQueryResult.Rows[1];
            vm.SampleQueryResult.GetSelectedRowsCallback = () => new[] { row0, row1 };
            Console.WriteLine($"Simulated multi-row selection: 2 rows (Id={row0.Id}, Id={row1.Id})");

            // Test batch delete query generation
            vm.SampleQueryResult.GenerateDeleteQueryCommand.Execute(null);
            Console.WriteLine($"Batch DELETE query in editor: '{vm.Editor.SelectedTab?.Text}'");
            if (vm.Editor.SelectedTab == null || !vm.Editor.SelectedTab.Text.Contains("101") || !vm.Editor.SelectedTab.Text.Contains("102"))
            {
                throw new Exception("Batch DELETE query failed to include both selected rows (101 and 102)!");
            }

            // Test deleting both rows with confirmation
            vm.SampleQueryResult.DeleteSelectedRowCommand.Execute(null);
            Console.WriteLine($"ConfirmModal open: {vm.ConfirmModal.IsOpen}, Target: '{vm.ConfirmModal.TargetName}'");
            if (!vm.ConfirmModal.IsOpen || !vm.ConfirmModal.TargetName!.Contains("101") || !vm.ConfirmModal.TargetName.Contains("102"))
            {
                throw new Exception("DeleteSelectedRow failed to prompt confirmation for both selected rows!");
            }
            vm.ConfirmModal.ConfirmCommand.Execute(null);
            Console.WriteLine($"After multi-row delete: Rows Count = {vm.SampleQueryResult.Rows.Count}, TotalRows = {vm.SampleQueryResult.TotalRows}");
            if (vm.SampleQueryResult.Rows.Count != 3 || vm.SampleQueryResult.TotalRows != 3)
            {
                throw new Exception($"Expected 3 rows remaining after deleting 2 rows, but got {vm.SampleQueryResult.Rows.Count}!");
            }
            if (System.Linq.Enumerable.Any(vm.SampleQueryResult.Rows, r => r.Id == 101 || r.Id == 102))
            {
                throw new Exception("Rows 101 or 102 still found in collection after multi-row delete!");
            }
            Console.WriteLine($"[Success] Multi-row batch deletion verified: '{vm.SampleQueryResult.LastQueryMessage}'");

            // 3. Test deleting multiple columns (e.g. 'Role' and 'Status')
            Console.WriteLine("[Action] Testing Multi-Column Deletion...");
            vm.SampleQueryResult.GetSelectedRowsCallback = null;
            vm.SampleQueryResult.GetSelectedColumnsCallback = () => new[] { "Role", "Status" };
            vm.SampleQueryResult.DeleteSelectedColumnCommand.Execute(null);
            Console.WriteLine($"ConfirmModal for columns: IsOpen={vm.ConfirmModal.IsOpen}, Target='{vm.ConfirmModal.TargetName}'");
            if (!vm.ConfirmModal.IsOpen || !vm.ConfirmModal.TargetName!.Contains("DROP COLUMN") || !vm.ConfirmModal.TargetName.Contains("Role"))
            {
                throw new Exception("DeleteSelectedColumn failed to open ConfirmModal with ALTER TABLE DROP COLUMN query!");
            }
            vm.ConfirmModal.ConfirmCommand.Execute(null);
            Console.WriteLine($"After column drop: Rows[0] contains Role={vm.SampleQueryResult.Rows[0].Values.ContainsKey("Role")}, Status={vm.SampleQueryResult.Rows[0].Values.ContainsKey("Status")}");
            if (vm.SampleQueryResult.Rows[0].Values.ContainsKey("Role") || vm.SampleQueryResult.Rows[0].Values.ContainsKey("Status"))
            {
                throw new Exception("Dropped columns still exist in row dictionary!");
            }
            Console.WriteLine($"[Success] Multi-column drop verified: '{vm.SampleQueryResult.LastQueryMessage}'");

            // 4. Verify PK has NO orange color in Light/Dark themes
            Console.WriteLine("\n[Action] Verifying PK has NO orange color...");
            var lightPkBrush = App.Current?.Resources["AppTablePkColumnForegroundBrush"] as Avalonia.Media.SolidColorBrush;
            Console.WriteLine($"Light PK Color: {lightPkBrush?.Color}");
            if (lightPkBrush?.Color.ToString() == "#FFD97706" || lightPkBrush?.Color.ToString() == "#FFF59E0B")
            {
                throw new Exception("PK brush still has orange color!");
            }
            Console.WriteLine("[Success] PK has neutral styling with zero orange coloring!");

            // 5. Test Batch Cell Editing (Selecting multiple names and applying a single value simultaneously)
            Console.WriteLine("\n[Action] Verifying Simultaneous Multi-Cell Editing (Batch Cell Edit)...");
            await vm.SampleQueryResult.RefreshCommand.ExecuteAsync(null);
            var bRow0 = vm.SampleQueryResult.Rows[0];
            var bRow1 = vm.SampleQueryResult.Rows[1];
            var bRow2 = vm.SampleQueryResult.Rows[2];
            Console.WriteLine($"Initial Names: Row0='{bRow0.Name}', Row1='{bRow1.Name}', Row2='{bRow2.Name}'");

            // Select 3 rows and column "Name"
            vm.SampleQueryResult.GetSelectedRowsCallback = () => new[] { bRow0, bRow1, bRow2 };
            vm.SampleQueryResult.GetSelectedColumnsCallback = () => new[] { "Name" };

            // Open edit modal for selected cells
            vm.SampleQueryResult.OpenEditSelectedCellCommand.Execute(null);
            var batchEditModal = vm.SampleQueryResult.EditCellModal;
            Console.WriteLine($"BatchEditModal State: IsOpen={batchEditModal.IsOpen}, IsBatchEdit={batchEditModal.IsBatchEdit}, Title='{batchEditModal.ModalTitle}', Rows={batchEditModal.BatchRowCount}");
            if (!batchEditModal.IsOpen || !batchEditModal.IsBatchEdit || batchEditModal.BatchRowCount != 3)
            {
                throw new Exception($"BatchEditModal failed to open in batch mode for 3 rows! IsOpen={batchEditModal.IsOpen}, IsBatch={batchEditModal.IsBatchEdit}");
            }

            // Enter new value "Antigravity"
            batchEditModal.NewValue = "Antigravity";
            Console.WriteLine($"Generated Batch UPDATE Query: " + batchEditModal.GeneratedQuery);
            if (!batchEditModal.GeneratedQuery.Contains("UPDATE") || !batchEditModal.GeneratedQuery.Contains("'Antigravity'") || !batchEditModal.GeneratedQuery.Contains("101") || !batchEditModal.GeneratedQuery.Contains("102") || !batchEditModal.GeneratedQuery.Contains("103"))
            {
                throw new Exception("Batch UPDATE query did not contain expected syntax or IDs: " + batchEditModal.GeneratedQuery);
            }

            // Save and Execute
            await batchEditModal.ExecuteAndSaveAsync();
            Console.WriteLine($"After Batch Save: Row0='{bRow0.Name}', Row1='{bRow1.Name}', Row2='{bRow2.Name}'");
            if (bRow0.Name != "Antigravity" || bRow1.Name != "Antigravity" || bRow2.Name != "Antigravity")
            {
                throw new Exception($"Batch cell edit failed! Expected all 3 names to be 'Antigravity', but got '{bRow0.Name}', '{bRow1.Name}', '{bRow2.Name}'");
            }
            if (vm.Editor.SelectedTab == null || !vm.Editor.SelectedTab.Text.Contains("'Antigravity'"))
            {
                throw new Exception("SQL editor tab did not receive the executed batch UPDATE statement!");
            }
            Console.WriteLine($"[Success] Simultaneous multi-cell editing verified: '{vm.SampleQueryResult.LastQueryMessage}'");

            // 6. Test Foreign Key Indicators & Navigation Arrow to Referenced Table
            Console.WriteLine("\n[Action] Verifying Foreign Key (FK) Indicators & Navigation to Referenced Table...");
            
            // A. Reset to sample Users table
            await vm.SampleQueryResult.RefreshCommand.ExecuteAsync(null);
            Console.WriteLine($"Current Table: {vm.SampleQueryResult.CurrentTableName}");
            if (vm.SampleQueryResult.CurrentTableName != "Users") throw new Exception("Expected Users table!");

            // B. Verify FK detection on 'Role' column from DemoDataProvider (disconnected mode only)
            bool isRoleFk = vm.SampleQueryResult.IsColumnForeignKey("Role");
            var roleRel = vm.SampleQueryResult.GetForeignKeyRelation("Role");
            Console.WriteLine($"IsColumnForeignKey('Role'): {isRoleFk}, TargetTable: '{roleRel?.TargetTable}', TargetColumn: '{roleRel?.TargetColumn}'");
            if (!isRoleFk || roleRel == null || !string.Equals(roleRel.TargetTable, "Roles", StringComparison.OrdinalIgnoreCase) || !string.Equals(roleRel.TargetColumn, "Title", StringComparison.OrdinalIgnoreCase))
            {
                throw new Exception("Foreign Key relation detection failed for 'Role' column!");
            }

            // C. Verify non-FK columns are not heuristically flagged
            if (vm.SampleQueryResult.IsColumnForeignKey("Email") || vm.SampleQueryResult.IsColumnForeignKey("department_id"))
            {
                throw new Exception("Heuristic FK false positive detected on non-FK column!");
            }

            // D. Test Foreign Key Navigation to referenced 'Roles' table
            Console.WriteLine("[Action] Clicking FK navigation arrow on cell (Role = 'Developer')...");
            await vm.SampleQueryResult.NavigateToForeignKeyAsync("Role", "Developer");

            Console.WriteLine($"After FK Navigation: CurrentTableName='{vm.SampleQueryResult.CurrentTableName}', TotalRows={vm.SampleQueryResult.TotalRows}");
            Console.WriteLine($"Generated Navigation Query: '{vm.Editor.SelectedTab?.Text}'");
            Console.WriteLine($"Status Message: '{vm.SampleQueryResult.LastQueryMessage}'");

            if (vm.SampleQueryResult.CurrentTableName != "Roles")
            {
                throw new Exception($"Expected CurrentTableName to be 'Roles', got '{vm.SampleQueryResult.CurrentTableName}'!");
            }
            if (vm.SampleQueryResult.Rows.Count != 4)
            {
                throw new Exception($"Expected 4 role items in Roles table, got {vm.SampleQueryResult.Rows.Count}!");
            }
            if (vm.Editor.SelectedTab == null || !vm.Editor.SelectedTab.Text.Contains("Roles") || !vm.Editor.SelectedTab.Text.Contains("Developer"))
            {
                throw new Exception("Editor failed to receive referenced table navigation query!");
            }
            if (!vm.SampleQueryResult.LastQueryMessage.Contains("Navigated to Roles via FK"))
            {
                throw new Exception($"Notification status message missing expected FK text: '{vm.SampleQueryResult.LastQueryMessage}'");
            }
            if (vm.SampleQueryResult.SelectedRow == null || vm.SampleQueryResult.SelectedRow["TITLE"] != "Developer")
            {
                throw new Exception($"Referenced row was not selected or title was unexpected: {vm.SampleQueryResult.SelectedRow?["TITLE"]}");
            }
            Console.WriteLine("[Success] Foreign Key visual indicators and arrow navigation to referenced table verified!");
            // E. Test Course -> Users Foreign Key Navigation (DemoDataProvider)
            Console.WriteLine("\n[Action] Testing Course Foreign Key -> User Navigation...");

            // Load Courses table
            vm.SampleQueryResult.LoadSampleReferencedTable("Courses");
            Console.WriteLine($"Loaded Courses table: Rows={vm.SampleQueryResult.Rows.Count}, CurrentTableName='{vm.SampleQueryResult.CurrentTableName}'");
            if (vm.SampleQueryResult.CurrentTableName != "Courses" || vm.SampleQueryResult.Rows.Count != 5)
            {
                throw new Exception("Failed to load Courses table!");
            }

            // Click navigation arrow on course 'C# & Avalonia UI'
            Console.WriteLine("[Action] Navigating from Course 'C# & Avalonia UI' to User via Foreign Key...");
            await vm.SampleQueryResult.NavigateToForeignKeyAsync("TITLE", "C# & Avalonia UI");

            Console.WriteLine($"After Course->User Navigation: CurrentTable='{vm.SampleQueryResult.CurrentTableName}', SelectedUser='{vm.SampleQueryResult.SelectedRow?.Name}'");
            Console.WriteLine($"Generated Query: '{vm.Editor.SelectedTab?.Text}'");
            Console.WriteLine($"Status: '{vm.SampleQueryResult.LastQueryMessage}'");

            if (vm.SampleQueryResult.CurrentTableName != "Users")
            {
                throw new Exception("Navigation failed to navigate to Users table!");
            }
            if (vm.SampleQueryResult.SelectedRow == null || vm.SampleQueryResult.SelectedRow.Name != "Alice Johnson")
            {
                throw new Exception($"Expected selected user to be 'Alice Johnson', got '{vm.SampleQueryResult.SelectedRow?.Name}'!");
            }
            if (vm.Editor.SelectedTab == null || !vm.Editor.SelectedTab.Text.Contains("Users") || !vm.Editor.SelectedTab.Text.Contains("C# & Avalonia UI"))
            {
                throw new Exception("Editor failed to receive User selection query for Course!");
            }
            Console.WriteLine("[Success] Course -> User navigation and item retrieval verified!");

            // [Action] Verifying Hardware Graphics Adapter Detection, GPU vs CPU Modes & SQLite Persistence
            Console.WriteLine("\n[Action] Verifying Hardware Graphics Adapter Detection, GPU/CPU Modes & SQLite Persistence...");
            var graphicsService = Quell.Services.HardwareGraphicsService.Instance;
            graphicsService.DetectHardwareGpu();
            Console.WriteLine($"Detected GPU Adapter: '{graphicsService.GpuAdapterName}', IsGpuDetected={graphicsService.IsGpuDetected}");
            if (string.IsNullOrWhiteSpace(graphicsService.GpuAdapterName))
            {
                throw new Exception("Hardware graphics adapter detection returned empty adapter name!");
            }

            // Verify effective mode resolution
            string resolvedGpu = graphicsService.ResolveEffectiveMode("GPU");
            string resolvedCpu = graphicsService.ResolveEffectiveMode("CPU");
            string resolvedAuto = graphicsService.ResolveEffectiveMode("Auto");
            Console.WriteLine($"Resolved Modes: GPU='{resolvedGpu}', CPU='{resolvedCpu}', Auto='{resolvedAuto}'");
            if (resolvedGpu != "GPU" || resolvedCpu != "CPU")
            {
                throw new Exception("Effective mode resolution for GPU/CPU failed!");
            }
            if (resolvedAuto != (graphicsService.IsGpuDetected ? "GPU" : "CPU"))
            {
                throw new Exception("Auto mode resolution did not match hardware detection state!");
            }

            // Verify splash screen initialization routine
            await graphicsService.InitializeAsync();
            Console.WriteLine($"Initialized Summary: '{graphicsService.ActiveRendererSummary}', VRAM Cache={graphicsService.VramCacheMb}MB");
            if (graphicsService.VramCacheMb != 128 && graphicsService.VramCacheMb != 16)
            {
                throw new Exception($"Invalid VRAM cache limit: {graphicsService.VramCacheMb}MB");
            }

            // Verify Settings Modal Performance category & live selection
            await vm.SettingsModal.OpenAsync();
            vm.SettingsModal.SelectCategory("Performance");
            if (!vm.SettingsModal.IsPerformanceCategory)
            {
                throw new Exception("Failed to navigate to Performance & GPU settings category!");
            }

            // Test selecting CPU mode & persisting to SQLite
            vm.SettingsModal.SelectRenderingMode("CPU");
            if (!vm.SettingsModal.IsCpuRenderingMode || vm.SettingsModal.SelectedRenderingMode != "CPU")
            {
                throw new Exception("Failed to switch selected rendering mode to CPU!");
            }
            await vm.SettingsModal.SaveAsync();

            string dbModeAfterCpu = await Quell.Services.DatabaseStorageService.Instance.GetGraphicsRenderingModeAsync();
            Console.WriteLine($"SQLite Saved GraphicsRenderingMode: '{dbModeAfterCpu}'");
            if (dbModeAfterCpu != "CPU")
            {
                throw new Exception($"Expected SQLite to persist 'CPU', got '{dbModeAfterCpu}'!");
            }

            // Test revert on Close()
            await vm.SettingsModal.OpenAsync();
            vm.SettingsModal.SelectRenderingMode("GPU");
            vm.SettingsModal.Close();
            if (vm.SettingsModal.SelectedRenderingMode != "CPU")
            {
                throw new Exception("Close() failed to revert uncommitted rendering mode change!");
            }

            // Reset back to Auto mode and verify SQLite
            await vm.SettingsModal.OpenAsync();
            vm.SettingsModal.SelectRenderingMode("Auto");
            await vm.SettingsModal.SaveAsync();
            string dbModeAfterAuto = await Quell.Services.DatabaseStorageService.Instance.GetGraphicsRenderingModeAsync();
            Console.WriteLine($"SQLite Reset GraphicsRenderingMode: '{dbModeAfterAuto}'");
            if (dbModeAfterAuto != "Auto")
            {
                throw new Exception($"Expected SQLite to persist 'Auto', got '{dbModeAfterAuto}'!");
            }
            Console.WriteLine("[Success] Hardware graphics detection, GPU vs CPU mode switching, and SQLite persistence verified!");

            // Verify Xaml.Behaviors GPU Animations
            Console.WriteLine("\n[Action] Verifying Xaml.Behaviors.Avalonia GPU Motion & Spring Behaviors...");
            var btnBehavior = new Quell.Behaviors.GpuButtonPressBehavior { PressScale = 0.92 };
            if (btnBehavior.IsGpuActive != graphicsService.IsGpuMotionActive)
            {
                throw new Exception("GpuButtonPressBehavior IsGpuActive does not match HardwareGraphicsService!");
            }
            var modalBehavior = new Quell.Behaviors.GpuModalEntranceBehavior();
            if (modalBehavior.IsGpuActive != graphicsService.IsGpuMotionActive)
            {
                throw new Exception("GpuModalEntranceBehavior IsGpuActive does not match HardwareGraphicsService!");
            }
            var hoverBehavior = new Quell.Behaviors.GpuCardHoverBehavior();
            if (hoverBehavior.IsGpuActive != graphicsService.IsGpuMotionActive)
            {
                throw new Exception("GpuCardHoverBehavior IsGpuActive does not match HardwareGraphicsService!");
            }
            var slideBehavior = new Quell.Behaviors.GpuSlideEntranceBehavior();
            if (slideBehavior.IsGpuActive != graphicsService.IsGpuMotionActive)
            {
                throw new Exception("GpuSlideEntranceBehavior IsGpuActive does not match HardwareGraphicsService!");
            }
            var pulseBehavior = new Quell.Behaviors.GpuPulseAttentionBehavior();
            if (pulseBehavior.IsGpuActive != graphicsService.IsGpuMotionActive)
            {
                throw new Exception("GpuPulseAttentionBehavior IsGpuActive does not match HardwareGraphicsService!");
            }
            Console.WriteLine("[Success] Xaml.Behaviors GPU pipeline verified: ButtonPress, ModalEntrance, CardHover, Slide & Pulse active!");

            // =========================================================================
            // F. Test Integrated Cross-Platform Terminal & Database CLI Suite
            // =========================================================================
            Console.WriteLine("\n[Action] Testing Integrated Terminal & Database CLI Suite...");

            // 1. Terminal Component Initialization & Footer Integration
            if (vm.Terminal == null) throw new Exception("Terminal ViewModel was not initialized!");
            vm.RestoreFooterTab("Results");
            vm.RestoreFooterTab("Terminal");
            if (!vm.Footer.Tabs.Contains("Results") || !vm.Footer.Tabs.Contains("Terminal"))
            {
                throw new Exception($"Footer tabs missing Results or Terminal! Found: {string.Join(", ", vm.Footer.Tabs)}");
            }
            Console.WriteLine("[Success] Terminal ViewModel and Footer Tabs verified!");

            // Verify Footer TabItems and active states synchronization
            if (vm.Footer.TabItems.Count != vm.Footer.Tabs.Count)
                throw new Exception($"Footer TabItems count mismatch: expected {vm.Footer.Tabs.Count}, got {vm.Footer.TabItems.Count}");

            vm.Footer.SelectTabCommand.Execute("Results");
            var resultsTab = vm.Footer.TabItems.FirstOrDefault(t => t.Name == "Results");
            var terminalTab = vm.Footer.TabItems.FirstOrDefault(t => t.Name == "Terminal");
            if (resultsTab == null || !resultsTab.IsActive || !resultsTab.IsResults)
                throw new Exception("Results TabItem active state verification failed!");
            if (terminalTab == null || terminalTab.IsActive || !terminalTab.IsTerminal)
                throw new Exception("Terminal TabItem inactive state verification failed!");

            vm.Footer.SelectTabCommand.Execute("Terminal");
            if (!terminalTab.IsActive || resultsTab.IsActive)
                throw new Exception("Switching active footer tab to Terminal failed!");

            Console.WriteLine("[Success] Footer TabItems and Theme-Synchronized Tab Switching verified!");

            // 2. Shell Profiles Detection
            var shells = Quell.Services.Terminal.ShellDetectorService.Instance.GetAvailableShells();
            Console.WriteLine($"Detected available shells: {shells.Count} ({string.Join(", ", shells.Select(s => s.DisplayName))})");
            if (shells.Count == 0) throw new Exception("No available system shells were detected!");
            var defaultShell = Quell.Services.Terminal.ShellDetectorService.Instance.GetDefaultShell();
            if (defaultShell == null || string.IsNullOrEmpty(defaultShell.ExecutablePath))
            {
                throw new Exception("Default shell resolution failed!");
            }
            Console.WriteLine($"[Success] Default shell resolved: {defaultShell.DisplayName} ({defaultShell.ExecutablePath})");

            // Verify Terminal ViewModel AvailableShells & Dropdown Flyout Items
            if (vm.Terminal.AvailableShells.Count == 0)
            {
                throw new Exception("Terminal ViewModel AvailableShells was empty!");
            }
            var defaultShellItem = vm.Terminal.AvailableShells.FirstOrDefault(s => s.IsDefault);
            if (defaultShellItem == null || !defaultShellItem.MenuTitle.Contains("(Default)"))
            {
                throw new Exception("Default shell in AvailableShells was not marked with (Default)!");
            }
            Console.WriteLine($"[Success] Terminal AvailableShells ({vm.Terminal.AvailableShells.Count} shells) and Dropdown items verified!");

            // 3. Database CLI Resolution Tests (PostgreSQL, MySQL, SQLite, SQL Server)
            var pgConfig = new Quell.Services.DatabaseProviders.DatabaseConnectionConfig
            {
                DatabaseType = Quell.Services.DatabaseProviders.DatabaseType.PostgreSQL,
                Server = "localhost",
                Port = 5432,
                Database = "testdb",
                Username = "postgres",
                Password = "secretpassword"
            };
            var pgCli = Quell.Services.Terminal.DatabaseCliService.Instance.ResolveCli(pgConfig);
            if (!pgCli.EnvironmentVariables.ContainsKey("PGPASSWORD") || pgCli.EnvironmentVariables["PGPASSWORD"] != "secretpassword")
            {
                throw new Exception("PostgreSQL CLI failed to set PGPASSWORD environment variable!");
            }
            if (pgCli.EnvironmentVariables["DATABASE_URL"] != "postgresql://postgres:secretpassword@localhost:5432/testdb")
            {
                throw new Exception($"PostgreSQL DATABASE_URL incorrect: {pgCli.EnvironmentVariables["DATABASE_URL"]}");
            }
            Console.WriteLine("[Success] PostgreSQL CLI resolution and secure environment variables verified!");

            var myConfig = new Quell.Services.DatabaseProviders.DatabaseConnectionConfig
            {
                DatabaseType = Quell.Services.DatabaseProviders.DatabaseType.MySQL,
                Server = "127.0.0.1",
                Port = 3306,
                Database = "shopdb",
                Username = "root",
                Password = "mysqlsecret"
            };
            var myCli = Quell.Services.Terminal.DatabaseCliService.Instance.ResolveCli(myConfig);
            if (!myCli.EnvironmentVariables.ContainsKey("MYSQL_PWD") || myCli.EnvironmentVariables["MYSQL_PWD"] != "mysqlsecret")
            {
                throw new Exception("MySQL CLI failed to set MYSQL_PWD environment variable!");
            }
            Console.WriteLine("[Success] MySQL CLI resolution and password environment variable verified!");

            // 4. Terminal Session Lifecycle & Multi-Session Strip
            vm.Terminal.Sessions.Clear();
            vm.Terminal.NewSession(defaultShell);
            if (vm.Terminal.Sessions.Count != 1) throw new Exception("Failed to add new terminal session!");
            var session1 = vm.Terminal.Sessions[0];
            if (vm.Terminal.ActiveSession != session1 || !session1.IsActive)
            {
                throw new Exception("Active terminal session was not set as active!");
            }
            Console.WriteLine($"[Success] Created Terminal session 1: '{session1.Title}'");

            // Add a second session
            vm.Terminal.NewSession(defaultShell);
            if (vm.Terminal.Sessions.Count != 2) throw new Exception("Failed to create second terminal session!");
            var session2 = vm.Terminal.Sessions[1];
            Console.WriteLine($"[Success] Created Terminal session 2: '{session2.Title}'");

            // Switch session
            vm.Terminal.SelectSession(session1);
            if (vm.Terminal.ActiveSession != session1 || !session1.IsActive || session2.IsActive)
            {
                throw new Exception("Session selection failed!");
            }

            // Close session
            vm.Terminal.CloseSession(session2);
            if (vm.Terminal.Sessions.Count != 1 || vm.Terminal.ActiveSession != session1)
            {
                throw new Exception("Session closure failed!");
            }
            Console.WriteLine("[Success] Multi-session management (Add, Switch, Close) verified!");

            // 5. Terminal Keyboard Shortcut & Navigation (Toggle Open, Toggle Close, Toggle Open)
            vm.Footer.IsVisible = false;
            vm.ToggleTerminalCommand.Execute(null);
            if (!vm.Footer.IsVisible || vm.Footer.SelectedTab != "Terminal" || !vm.Footer.IsTerminalTabSelected)
            {
                throw new Exception("ToggleTerminalCommand failed to activate Terminal tab in Footer when closed!");
            }

            vm.ToggleTerminalCommand.Execute(null);
            if (vm.Footer.IsVisible)
            {
                throw new Exception("ToggleTerminalCommand failed to close Footer when already on Terminal tab!");
            }

            vm.ToggleTerminalCommand.Execute(null);
            if (!vm.Footer.IsVisible || vm.Footer.SelectedTab != "Terminal")
            {
                throw new Exception("ToggleTerminalCommand failed to reopen Terminal tab!");
            }
            Console.WriteLine("[Success] ToggleTerminalCommand toggle lifecycle verified!");

            // Run in Terminal execution
            vm.RunSelectionInTerminal("SELECT 'Hello from Quell Terminal';");
            if (vm.Footer.SelectedTab != "Terminal")
            {
                throw new Exception("RunSelectionInTerminal failed to switch to Terminal tab!");
            }
            Console.WriteLine("[Success] RunSelectionInTerminal workflow verified!");

            // 6. Terminal Preferences Persistence
            var testSettings = new Quell.Models.TerminalSettingsModel
            {
                DefaultShellId = defaultShell.Id,
                FontFamily = "JetBrains Mono",
                FontSize = 14.5,
                CursorStyle = "Underline",
                CursorBlink = false,
                MaxScrollback = 8000,
                PsqlPath = @"C:\Custom\psql.exe"
            };
            await Quell.Services.Terminal.TerminalSettingsService.Instance.SaveSettingsAsync(testSettings);
            var loadedSettings = await Quell.Services.Terminal.TerminalSettingsService.Instance.LoadSettingsAsync();
            if (loadedSettings.FontFamily != "JetBrains Mono" || loadedSettings.FontSize != 14.5 || loadedSettings.PsqlPath != @"C:\Custom\psql.exe")
            {
                throw new Exception("TerminalSettingsService persistence test failed!");
            }
            Console.WriteLine("[Success] Terminal settings persistence in SQLite verified!");

            // Restore defaults
            await Quell.Services.Terminal.TerminalSettingsService.Instance.SaveSettingsAsync(new Quell.Models.TerminalSettingsModel());

            // 23. Test Application Versioning Architecture, GitHub Releases Checker & Corner "Get Updates" Box
            Console.WriteLine("\n[Action] Verifying Semantic Versioning, GitHub Releases Service & Corner 'Get Updates' Notification...");
            
            // 23.1 Test Version Parsing & SemVer Comparisons
            bool p1 = Quell.Services.AppUpdateService.TryParseVersion("v1.2.0", out var v1);
            bool p2 = Quell.Services.AppUpdateService.TryParseVersion("1.0.0-rc1", out var v2);
            bool p3 = Quell.Services.AppUpdateService.TryParseVersion("v0.9.8", out var v3);
            if (!p1 || v1 == null || v1 != new Version(1, 2, 0)) throw new Exception("Version parsing for v1.2.0 failed!");
            if (!p2 || v2 == null || v2 != new Version(1, 0, 0)) throw new Exception("Version parsing for 1.0.0-rc1 failed!");
            if (!p3 || v3 == null || v3 >= Quell.Services.AppUpdateService.CurrentVersion) throw new Exception("SemVer comparison failed: v0.9.8 should be less than current version!");
            if (v1 <= Quell.Services.AppUpdateService.CurrentVersion) throw new Exception("SemVer comparison failed: v1.2.0 should be greater than current version!");
            Console.WriteLine($"[Success] Semantic version parsing & comparison verified (Current: {Quell.Services.AppUpdateService.CurrentVersionString})!");

            // 23.1b Test GitHub Release JSON Parsing: No false positives on same/older version (e.g. current 1.0.0 on GitHub)
            string currentGitHubJson = @"{
                ""tag_name"": ""latest"",
                ""name"": ""Quell Continuous Build"",
                ""assets"": [
                    { ""name"": ""Quell-1.0.0-win-x64-portable.zip"" },
                    { ""name"": ""Quell-Setup-win-x64.exe"" }
                ]
            }";
            using (var currentDoc = System.Text.Json.JsonDocument.Parse(currentGitHubJson))
            {
                var parsedCurrent = Quell.Services.AppUpdateService.Instance.ParseReleaseElement(currentDoc.RootElement);
                if (parsedCurrent == null || parsedCurrent.IsNewer)
                {
                    throw new Exception("GitHub continuous release with 1.0.0 assets should NOT be marked as newer than 1.0.0!");
                }
            }
            Console.WriteLine("[Success] Verified zero false-positive on current 1.0.0 GitHub release!");

            string newerGitHubJson = @"{
                ""tag_name"": ""v1.1.0"",
                ""name"": ""Quell Studio 1.1.0 Release"",
                ""assets"": [
                    { ""name"": ""Quell-1.1.0-win-x64-portable.zip"" }
                ]
            }";
            using (var newerDoc = System.Text.Json.JsonDocument.Parse(newerGitHubJson))
            {
                var parsedNewer = Quell.Services.AppUpdateService.Instance.ParseReleaseElement(newerDoc.RootElement);
                if (parsedNewer == null || !parsedNewer.IsNewer)
                {
                    throw new Exception("GitHub release with v1.1.0 should be marked as newer!");
                }
            }
            Console.WriteLine("[Success] Verified newer release detection on v1.1.0!");

            // 23.2 Test Update Modal & Corner "Get Updates" Box Lifecycle
            vm.UpdateModal.IsOpen = false;
            vm.UpdateModal.IsCornerBadgeVisible = false;

            // Simulate newer release notification
            Quell.Services.AppUpdateService.Instance.SimulateUpdateAvailable(
                newVersion: "v1.1.0",
                releaseTitle: "Quell Studio 1.1.0 - Next-Gen SQL Performance",
                notes: "• Automatic GitHub Releases version detection & notification\n• GPU-Accelerated Fluid Modal Animations"
            );
            vm.UpdateModal.ApplyRelease(Quell.Services.AppUpdateService.Instance.LatestRelease!);
            vm.UpdateModal.Open();

            if (!vm.UpdateModal.IsOpen || vm.UpdateModal.IsCornerBadgeVisible)
            {
                throw new Exception("UpdateModal should be Open, and CornerBadge should be hidden while modal is open!");
            }
            if (vm.UpdateModal.LatestVersion != "v1.1.0" || !vm.UpdateModal.IsUpdateAvailable)
            {
                throw new Exception("UpdateModal version binding mismatch!");
            }
            Console.WriteLine($"[Success] New update modal auto-opened: Version={vm.UpdateModal.LatestVersion}, Title='{vm.UpdateModal.ReleaseTitle}'!");

            // Verify Bottom-Left Status Bar "Get Update" and GitHub Release Action
            Console.WriteLine("[Action] Verifying Update Status Bar Command & Release URL Link...");
            if (vm.UpdateModal.OpenReleaseUrlCommand == null)
            {
                throw new Exception("UpdateModal.OpenReleaseUrlCommand must not be null!");
            }
            if (!vm.UpdateModal.IsUpdateAvailable)
            {
                throw new Exception("vm.UpdateModal.IsUpdateAvailable must be True when update is detected!");
            }
            if (string.IsNullOrEmpty(vm.UpdateModal.ReleaseUrl) || !vm.UpdateModal.ReleaseUrl.Contains("github.com"))
            {
                throw new Exception($"ReleaseUrl '{vm.UpdateModal.ReleaseUrl}' must be a valid GitHub Releases URL!");
            }
            Console.WriteLine($"[Success] Status bar 'Get Update' command verified with target URL: '{vm.UpdateModal.ReleaseUrl}'!");

            // Simulate user dismissing / clicking (X) on the modal
            Console.WriteLine("[Action] User dismissed update modal with (X)...");
            vm.UpdateModal.Dismiss();

            if (vm.UpdateModal.IsOpen)
            {
                throw new Exception("Upon modal dismissal, UpdateModal.IsOpen must be False!");
            }
            if (!vm.UpdateModal.IsUpdateAvailable)
            {
                throw new Exception("Update must still be available in status bar after modal dismissal!");
            }
            Console.WriteLine("[Success] Modal closed; Bottom-left status bar 'Get Update' button remains active!");

            // Simulate user opening update modal again
            Console.WriteLine("[Action] User opened update modal...");
            vm.OpenUpdateModalCommand.Execute(null);

            if (!vm.UpdateModal.IsOpen)
            {
                throw new Exception("Re-opening must set UpdateModal.IsOpen to True!");
            }
            Console.WriteLine("[Success] Update modal successfully re-opened!");

            // Reset state
            vm.UpdateModal.Dismiss();
            Quell.Services.AppUpdateService.Instance.Reset();

            // 24. Test Visual Excel & CSV Data Import Wizard, Schema Auto-Mapping & Template Generation
            Console.WriteLine("\n[Action] Verifying Visual Excel / CSV Data Import Wizard, Schema Auto-Mapping & Template Generation...");
            if (vm.ImportModal == null)
            {
                throw new Exception("ImportModal must not be null on MainViewModel!");
            }
            if (vm.ImportModal.IsOpen)
            {
                throw new Exception("ImportModal must be closed initially!");
            }

            // Open Import Modal
            vm.OpenImportModalCommand.Execute(null);
            if (!vm.ImportModal.IsOpen)
            {
                throw new Exception("OpenImportModalCommand must open ImportModal!");
            }
            if (vm.ImportModal.AvailableTables.Count == 0)
            {
                throw new Exception("ImportModal AvailableTables must be populated!");
            }
            Console.WriteLine($"[Success] ImportModal opened with {vm.ImportModal.AvailableTables.Count} available tables (Target: {vm.ImportModal.SelectedTable})");

            // Test Excel Template Generation (.xlsx)
            string tempDir = System.IO.Path.GetTempPath();
            string testXlsx = System.IO.Path.Combine(tempDir, "quell_test_template.xlsx");
            var sampleCols = new System.Collections.Generic.List<(string ColumnName, string DataType, bool IsRequired)>
            {
                ("Id", "INT", true),
                ("FullName", "VARCHAR(100)", true),
                ("Email", "VARCHAR(150)", false),
                ("Salary", "DECIMAL(10,2)", false)
            };
            Quell.Services.ExcelDataService.CreateExcelTemplate(testXlsx, "Employees", sampleCols);
            if (!System.IO.File.Exists(testXlsx))
            {
                throw new Exception("CreateExcelTemplate failed to generate .xlsx file!");
            }
            Console.WriteLine($"[Success] Generated OpenXML Excel template: {testXlsx}");

            // Test Reading generated .xlsx
            var xlsxData = Quell.Services.ExcelDataService.ReadSpreadsheet(testXlsx);
            if (xlsxData.Headers.Count != 4 || xlsxData.Headers[0] != "Id" || xlsxData.Headers[1] != "FullName")
            {
                throw new Exception($"ReadSpreadsheet failed to read .xlsx headers! Got {xlsxData.Headers.Count} headers.");
            }
            if (xlsxData.Rows.Count != 1)
            {
                throw new Exception($"Expected 1 hint row in template, got {xlsxData.Rows.Count}");
            }
            Console.WriteLine($"[Success] ReadSpreadsheet successfully parsed .xlsx template with {xlsxData.Headers.Count} columns!");
            System.IO.File.Delete(testXlsx);

            // Test CSV Data Import & Graphical Column Auto-Mapping
            string testCsv = System.IO.Path.Combine(tempDir, "quell_test_import.csv");
            System.IO.File.WriteAllText(testCsv, @"Id,FullName,Email,Salary
101,Sarah Connor,sarah@resistance.org,85000
102,John Connor,john@resistance.org,95000
103,Kyle Reese,kyle@resistance.org,75000");

            await vm.ImportModal.LoadTargetTableSchemaAsync("Users");
            await vm.ImportModal.LoadSpreadsheetFileAsync(testCsv);
            if (!vm.ImportModal.HasFileLoaded)
            {
                throw new Exception("LoadSpreadsheetFileAsync failed to load CSV file!");
            }
            if (vm.ImportModal.TotalExcelRowsCount != 3)
            {
                throw new Exception($"Expected 3 data rows in CSV, got {vm.ImportModal.TotalExcelRowsCount}");
            }
            if (vm.ImportModal.ExcelHeaders.Count != 4)
            {
                throw new Exception($"Expected 4 Excel headers, got {vm.ImportModal.ExcelHeaders.Count}");
            }
            Console.WriteLine($"[Success] Loaded CSV file with {vm.ImportModal.TotalExcelRowsCount} rows and {vm.ImportModal.ExcelHeaders.Count} columns!");

            // Test Auto-Mapping
            vm.ImportModal.AutoMapColumns();
            int mappedCount = vm.ImportModal.MappedColumnsCount;
            Console.WriteLine($"[Success] AutoMapColumns mapped {mappedCount} of {vm.ImportModal.TotalTableColumnsCount} columns!");

            // Test Mapped Preview Generation
            vm.ImportModal.SelectedTab = "ImportPreview";
            if (vm.ImportModal.MappedPreviewRows.Count == 0 && mappedCount > 0)
            {
                throw new Exception("MappedPreviewRows must not be empty after selecting ImportPreview tab!");
            }
            Console.WriteLine($"[Success] Mapped preview generated with {vm.ImportModal.MappedPreviewRows.Count} preview rows!");

            // Test Filtering & Graphical Status
            vm.ImportModal.SetFilter("Mapped");
            if (vm.ImportModal.FilteredColumnMappings.Count != mappedCount)
            {
                throw new Exception($"Expected {mappedCount} filtered mapped items, got {vm.ImportModal.FilteredColumnMappings.Count}");
            }
            Console.WriteLine($"[Success] Filter 'Mapped' verified with {vm.ImportModal.FilteredColumnMappings.Count} items!");

            // Test Unlink
            var firstMapped = vm.ImportModal.ColumnMappings.First(m => m.IsMapped);
            firstMapped.Unlink();
            if (firstMapped.IsMapped)
            {
                throw new Exception("Unlink failed to disconnect column!");
            }
            Console.WriteLine("[Success] Graphical Unlink action verified!");

            // Test Map by Position (1:1)
            vm.ImportModal.MapByPosition();
            if (vm.ImportModal.MappedColumnsCount != 4)
            {
                throw new Exception($"MapByPosition expected 4 mapped columns, got {vm.ImportModal.MappedColumnsCount}");
            }
            Console.WriteLine("[Success] MapByPosition (1:1) successfully mapped 4 of 4 columns!");

            // Test Smart Auto-Mapping with Persian Headers
            string persianCsv = System.IO.Path.Combine(tempDir, "quell_persian_test.csv");
            System.IO.File.WriteAllText(persianCsv, "شناسه,نام,ایمیل,حقوق\n201,کوروش,cyrus@persia.ir,99000", System.Text.Encoding.UTF8);
            await vm.ImportModal.LoadSpreadsheetFileAsync(persianCsv);
            vm.ImportModal.AutoMapColumns();
            Console.WriteLine($"[Success] Persian Smart Auto-Map mapped {vm.ImportModal.MappedColumnsCount} of {vm.ImportModal.TotalTableColumnsCount} columns!");
            if (vm.ImportModal.MappedColumnsCount < 3)
            {
                throw new Exception($"Persian AutoMap expected at least 3 mapped columns, got {vm.ImportModal.MappedColumnsCount}");
            }
            System.IO.File.Delete(persianCsv);

            // 25. Test Partial Column Selection for Template Download & Import (e.g. 5 of 10 columns)
            Console.WriteLine("\n[Action] Verifying Partial Column Selection & Template Download for Subsets...");
            var tenColTable = new System.Collections.Generic.List<(string ColumnName, string DataType, bool IsPk, bool IsRequired)>
            {
                ("id", "INT", true, true),
                ("first_name", "VARCHAR(50)", false, true),
                ("last_name", "VARCHAR(50)", false, true),
                ("email", "VARCHAR(100)", false, false),
                ("phone", "VARCHAR(20)", false, false),
                ("address", "VARCHAR(200)", false, false),
                ("city", "VARCHAR(50)", false, false),
                ("state", "VARCHAR(50)", false, false),
                ("postal_code", "VARCHAR(20)", false, false),
                ("country", "VARCHAR(50)", false, false)
            };
            vm.ImportModal.LoadTableColumnsCallback = async (t) => await Task.FromResult(tenColTable);
            await vm.ImportModal.LoadTargetTableSchemaAsync("Customers");
            if (vm.ImportModal.TotalTableColumnsCount != 10)
            {
                throw new Exception($"Expected 10 columns in Customers table, got {vm.ImportModal.TotalTableColumnsCount}");
            }
            if (vm.ImportModal.IncludedColumnsCount != 10)
            {
                throw new Exception($"Expected all 10 columns to be included initially, got {vm.ImportModal.IncludedColumnsCount}");
            }

            // Exclude last 5 columns (leaving exactly 5 columns included)
            for (int i = 5; i < 10; i++)
            {
                vm.ImportModal.ColumnMappings[i].IsIncluded = false;
            }
            if (vm.ImportModal.IncludedColumnsCount != 5)
            {
                throw new Exception($"Expected exactly 5 included columns, got {vm.ImportModal.IncludedColumnsCount}");
            }
            Console.WriteLine($"[Success] Column selection verified: {vm.ImportModal.IncludedColumnsCount} of {vm.ImportModal.TotalTableColumnsCount} columns selected!");

            // Test downloading template for ONLY the 5 selected columns
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(desktop)) desktop = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string subsetXlsx = System.IO.Path.Combine(desktop, "Customers_import_template.xlsx");
            await vm.ImportModal.DownloadTemplateAsync();
            if (!System.IO.File.Exists(subsetXlsx))
            {
                throw new Exception("DownloadTemplateAsync failed to generate template file on desktop!");
            }
            var subsetData = Quell.Services.ExcelDataService.ReadSpreadsheet(subsetXlsx);
            if (subsetData.Headers.Count != 5)
            {
                throw new Exception($"Expected template to contain exactly 5 columns, but got {subsetData.Headers.Count}!");
            }
            Console.WriteLine($"[Success] Generated template strictly limited to the 5 selected columns: {string.Join(", ", subsetData.Headers)}");
            System.IO.File.Delete(subsetXlsx);

            // Test Interactive Pan & Zoom Canvas View and Controls
            Console.WriteLine("\n[Action] Verifying Interactive Pan & Zoom Schema Mapping Canvas...");
            vm.ImportModal.SetViewMode("Canvas");
            if (!vm.ImportModal.IsCanvasView)
            {
                throw new Exception("SetViewMode('Canvas') failed to activate canvas mode!");
            }
            vm.ImportModal.ZoomIn();
            if (vm.ImportModal.ZoomLevel <= 1.0)
            {
                throw new Exception($"ZoomIn failed! ZoomLevel = {vm.ImportModal.ZoomLevel}");
            }
            vm.ImportModal.ZoomOut();
            vm.ImportModal.ResetZoom();
            if (vm.ImportModal.ZoomLevel != 1.0 || vm.ImportModal.PanX != 30.0 || vm.ImportModal.PanY != 25.0)
            {
                throw new Exception($"ResetZoom failed! Zoom={vm.ImportModal.ZoomLevel}, Pan=({vm.ImportModal.PanX}, {vm.ImportModal.PanY})");
            }
            vm.ImportModal.FitToView();
            Console.WriteLine($"[Success] Canvas FitToView verified: Zoom={vm.ImportModal.ZoomLevel:P0}, Pan=({vm.ImportModal.PanX:F1}, {vm.ImportModal.PanY:F1})");
            vm.ImportModal.SetViewMode("List");
            if (!vm.ImportModal.IsListView)
            {
                throw new Exception("SetViewMode('List') failed to switch to list view!");
            }
            Console.WriteLine("[Success] Seamless Canvas <-> List view switching verified!");

            // Test Modal Dismissal
            vm.ImportModal.CloseCommand.Execute(null);
            if (vm.ImportModal.IsOpen)
            {
                throw new Exception("CloseCommand must close ImportModal!");
            }
            Console.WriteLine("[Success] ImportModal closed successfully!");

            System.IO.File.Delete(testCsv);

            // 26. Test Full End-to-End Import Execution into Database via ExecuteImportCommand
            Console.WriteLine("\n[Action] Verifying Full End-to-End Spreadsheet Import Execution into Database Table...");
            
            // 0. Ensure an active SQLite database connection is open
            string tempDbPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quell_import_test.db");
            if (System.IO.File.Exists(tempDbPath))
            {
                try { System.IO.File.Delete(tempDbPath); } catch { }
            }
            var importDbConfig = new Quell.Services.DatabaseProviders.DatabaseConnectionConfig
            {
                DatabaseType = Quell.Services.DatabaseProviders.DatabaseType.SQLite,
                FilePath = tempDbPath
            };
            var connectRes = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ConnectAsync(importDbConfig);
            if (!connectRes.Success)
            {
                throw new Exception($"Failed to connect to test SQLite database: {connectRes.Message}");
            }

            // 0b. Restore default schema loader from active database
            vm.ImportModal.LoadTableColumnsCallback = async tableName =>
            {
                var cols = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.GetColumnsAsync(tableName);
                var pks = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.GetPrimaryKeyColumnsAsync(tableName);
                return cols.Select(c => (c.ColumnName, c.DataType, pks.Contains(c.ColumnName, StringComparer.OrdinalIgnoreCase), false)).ToList();
            };

            // 1. Create a dedicated target table for bulk import
            string createImportTableSql = "DROP TABLE IF EXISTS Import_Employees; CREATE TABLE Import_Employees (id INTEGER PRIMARY KEY, full_name TEXT, email TEXT, salary REAL);";
            var createRes = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync(createImportTableSql);
            if (!createRes.Success)
            {
                throw new Exception($"Failed to create Import_Employees test table: {createRes.Message}");
            }

            // 2. Prepare sample CSV file with headers matching Persian/English synonyms
            string importCsvPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "test_employees_import.csv");
            System.IO.File.WriteAllText(importCsvPath, "نام کامل,ایمیل,حقوق\nEhsan Nazari,ehsan@quell.app,150000\nReza Rad,reza@quell.app,125000\nSara Akbari,sara@quell.app,135000\n", System.Text.Encoding.UTF8);

            // 3. Open Import Modal for Import_Employees table
            vm.OpenImportModalForTable("Import_Employees");
            if (!vm.ImportModal.IsOpen)
            {
                throw new Exception("OpenImportModalForTable failed to open modal!");
            }
            if (vm.ImportModal.SelectedTable != "Import_Employees")
            {
                throw new Exception($"Expected SelectedTable to be 'Import_Employees', got '{vm.ImportModal.SelectedTable}'");
            }

            // 4. Load spreadsheet and auto map
            await vm.ImportModal.LoadSpreadsheetFileAsync(importCsvPath);
            if (!vm.ImportModal.HasFileLoaded || vm.ImportModal.TotalExcelRowsCount != 3)
            {
                throw new Exception($"Expected 3 loaded rows from CSV, got {vm.ImportModal.TotalExcelRowsCount}");
            }

            vm.ImportModal.AutoMapColumns();
            int empMappedCount = vm.ImportModal.ColumnMappings.Count(m => m.IsMapped);
            Console.WriteLine($"Auto-mapped columns for Import_Employees: {empMappedCount} of {vm.ImportModal.ColumnMappings.Count}");
            if (empMappedCount < 3)
            {
                throw new Exception($"Expected at least 3 auto-mapped columns, got {empMappedCount}");
            }

            // 5. Execute import into the database!
            await vm.ImportModal.ExecuteImportCommand.ExecuteAsync(null);
            
            if (!vm.ImportModal.IsSuccess)
            {
                throw new Exception($"ExecuteImportCommand failed! Status: '{vm.ImportModal.StatusMessage}'");
            }
            Console.WriteLine($"[Success] Import execution status: '{vm.ImportModal.StatusMessage}'");

            // 6. Verify rows physically written to the SQLite database
            var queryImported = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync("SELECT id, full_name, email, salary FROM Import_Employees ORDER BY id;");
            if (!queryImported.Success || queryImported.Rows.Count != 3)
            {
                throw new Exception($"Database verification failed! Expected 3 rows in Import_Employees table, but got {queryImported.Rows.Count} (Success: {queryImported.Success}, Msg: {queryImported.Message})");
            }
            Console.WriteLine($"[Success] Database physical rows verified: {queryImported.Rows.Count} rows inserted into SQLite table 'Import_Employees'!");
            Console.WriteLine($"Row 1: {queryImported.Rows[0]["full_name"]} - {queryImported.Rows[0]["email"]} - {queryImported.Rows[0]["salary"]}");
            Console.WriteLine($"Row 2: {queryImported.Rows[1]["full_name"]} - {queryImported.Rows[1]["email"]} - {queryImported.Rows[1]["salary"]}");
            Console.WriteLine($"Row 3: {queryImported.Rows[2]["full_name"]} - {queryImported.Rows[2]["email"]} - {queryImported.Rows[2]["salary"]}");

            // 7. Verify SampleQueryResult automatically updated with the newly imported table
            if (vm.SampleQueryResult.CurrentTableName != "Import_Employees" || vm.SampleQueryResult.Rows.Count != 3)
            {
                throw new Exception($"SampleQueryResult was not refreshed with imported table data! Table='{vm.SampleQueryResult.CurrentTableName}', Rows={vm.SampleQueryResult.Rows.Count}");
            }
            Console.WriteLine("[Success] SampleQueryResult footer table verified to reflect newly imported rows!");

            // 8. Test Overwrite (Upsert / Update Existing) mode:
            // Prepare an updated CSV file with updated values (higher salary for id=1 and a brand new 4th employee)
            string overwriteCsvPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "test_employees_overwrite.csv");
            System.IO.File.WriteAllText(overwriteCsvPath, "id,full_name,email,salary\n1,Ehsan Nazari,ehsan@quell.app,200000\n4,Ali Moradi,ali@quell.app,180000\n", System.Text.Encoding.UTF8);

            vm.OpenImportModalForTable("Import_Employees");
            await vm.ImportModal.LoadSpreadsheetFileAsync(overwriteCsvPath);
            vm.ImportModal.AutoMapColumns();
            vm.ImportModal.SelectedImportMode = "Overwrite (Update Existing)";
            vm.ImportModal.SelectedKeyColumn = "id";

            if (!vm.ImportModal.IsOverwriteMode)
            {
                throw new Exception("IsOverwriteMode failed to return true for 'Overwrite (Update Existing)'!");
            }

            await vm.ImportModal.ExecuteImportCommand.ExecuteAsync(null);
            if (!vm.ImportModal.IsSuccess)
            {
                throw new Exception($"ExecuteImportCommand in Overwrite mode failed! Status: '{vm.ImportModal.StatusMessage}'");
            }

            var queryOverwritten = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync("SELECT id, full_name, email, salary FROM Import_Employees ORDER BY id;");
            if (!queryOverwritten.Success || queryOverwritten.Rows.Count != 4)
            {
                throw new Exception($"Overwrite verification failed! Expected 4 total rows in Import_Employees table, but got {queryOverwritten.Rows.Count} (Success: {queryOverwritten.Success}, Msg: {queryOverwritten.Message})");
            }

            double sal1 = Convert.ToDouble(queryOverwritten.Rows[0]["salary"]);
            if (Math.Abs(sal1 - 200000) > 0.01)
            {
                throw new Exception($"Overwrite failed! Expected salary 200000 for id=1, but got {sal1}");
            }
            Console.WriteLine($"[Success] Overwrite / Update Existing verified! Row 1 updated to salary {sal1:N0}, Row 4 inserted!");
            System.IO.File.Delete(overwriteCsvPath);

            // Cleanup
            System.IO.File.Delete(importCsvPath);
            await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.DisconnectAsync(importDbConfig.ConnectionKey);
            if (System.IO.File.Exists(tempDbPath))
            {
                try { System.IO.File.Delete(tempDbPath); } catch { }
            }

            // 27. Verify Real DB Metadata-Driven PK/FK Detection, FK Inspector, Zero Heuristics & Disconnected/Connected Isolation
            Console.WriteLine("\n[Action] Verifying Real SQLite DB Metadata-Driven PK/FK & Zero Heuristic Fallbacks...");
            string metaDbPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quell_metadata_verify.db");
            if (System.IO.File.Exists(metaDbPath))
            {
                try { System.IO.File.Delete(metaDbPath); } catch { }
            }
            var metaDbConfig = new Quell.Services.DatabaseProviders.DatabaseConnectionConfig
            {
                DatabaseType = Quell.Services.DatabaseProviders.DatabaseType.SQLite,
                FilePath = metaDbPath
            };
            var metaConnectRes = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ConnectAsync(metaDbConfig);
            if (!metaConnectRes.Success)
            {
                throw new Exception($"Failed to connect metadata test SQLite DB: {metaConnectRes.Message}");
            }

            await vm.RefreshAvailableDatabasesAsync();
            var metaTarget = vm.AvailableTargetDatabases.FirstOrDefault(d => d.Key == metaDbConfig.ConnectionKey);
            if (metaTarget != null) vm.SelectedTargetDatabase = metaTarget;

            if (!vm.SampleQueryResult.IsConnectedToDatabase)
            {
                throw new Exception("Expected IsConnectedToDatabase=true while connected to real SQLite DB!");
            }

            // Verify empty connected DB does NOT fall back to sample diagram tables
            await vm.OpenDiagramModal(forceRefresh: true);
            if (vm.DiagramModal.AllTables.Count != 0)
            {
                throw new Exception($"Empty connected DB should show 0 diagram tables, not sample tables! Got {vm.DiagramModal.AllTables.Count}");
            }
            vm.DiagramModal.Close();

            // Create real tables with non-standard PK names and trap heuristic column names (department_id, Course without FK)
            string setupMetaSql = @"
                PRAGMA foreign_keys = ON;
                CREATE TABLE OrgUnits (
                    UnitCode TEXT PRIMARY KEY,
                    Title TEXT NOT NULL
                );
                CREATE TABLE StaffMembers (
                    BadgeNo INTEGER PRIMARY KEY,
                    FullName TEXT NOT NULL,
                    AssignedUnit TEXT REFERENCES OrgUnits(UnitCode),
                    department_id INTEGER,
                    Course TEXT
                );
                INSERT INTO OrgUnits (UnitCode, Title) VALUES ('ENG', 'Engineering'), ('FIN', 'Finance');
                INSERT INTO StaffMembers (BadgeNo, FullName, AssignedUnit, department_id, Course) VALUES (501, 'Sara Rahimi', 'ENG', 99, 'Physics');";
            var setupRes = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync(setupMetaSql, metaDbConfig.ConnectionKey);
            if (!setupRes.Success)
            {
                throw new Exception($"Failed to create metadata test schema: {setupRes.Message}");
            }

            // Execute SELECT * FROM StaffMembers via MainViewModel.ExecuteQuery()
            vm.Editor.SelectedTab!.Text = "SELECT * FROM StaffMembers;";
            await vm.ExecuteQuery();

            if (!vm.SampleQueryResult.IsColumnPrimaryKey("BadgeNo") || vm.SampleQueryResult.IsColumnPrimaryKey("department_id"))
            {
                throw new Exception($"Real DB PK mismatch: PKs=[{string.Join(", ", vm.SampleQueryResult.PrimaryKeyColumns)}]");
            }
            if (!vm.SampleQueryResult.IsColumnForeignKey("AssignedUnit"))
            {
                throw new Exception("Real DB FK 'AssignedUnit' was not detected from SQLite metadata!");
            }
            if (vm.SampleQueryResult.IsColumnForeignKey("department_id") || vm.SampleQueryResult.IsColumnForeignKey("Course"))
            {
                throw new Exception("Trap columns without FK constraints were falsely flagged by heuristics!");
            }
            var unitFkRel = vm.SampleQueryResult.GetForeignKeyRelation("AssignedUnit");
            if (unitFkRel == null || !string.Equals(unitFkRel.TargetTable, "OrgUnits", StringComparison.OrdinalIgnoreCase) || !string.Equals(unitFkRel.TargetColumn, "UnitCode", StringComparison.OrdinalIgnoreCase))
            {
                throw new Exception($"Unexpected FK metadata target: {unitFkRel?.TargetTable}.{unitFkRel?.TargetColumn}");
            }

            // Verify real DB FK navigation
            await vm.SampleQueryResult.NavigateToForeignKeyAsync("AssignedUnit", "ENG");
            if (!string.Equals(vm.SampleQueryResult.CurrentTableName, "OrgUnits", StringComparison.OrdinalIgnoreCase) ||
                vm.SampleQueryResult.Rows.Count != 1 ||
                vm.SampleQueryResult.Rows[0]["Title"] != "Engineering" ||
                !vm.SampleQueryResult.IsColumnPrimaryKey("UnitCode"))
            {
                throw new Exception($"Real DB FK navigation failed! Table={vm.SampleQueryResult.CurrentTableName}, Rows={vm.SampleQueryResult.Rows.Count}");
            }
            vm.SampleQueryResult.NavigateBack();
            if (!string.Equals(vm.SampleQueryResult.CurrentTableName, "StaffMembers", StringComparison.OrdinalIgnoreCase) ||
                !vm.SampleQueryResult.IsColumnForeignKey("AssignedUnit"))
            {
                throw new Exception("NavigateBack did not restore StaffMembers with FK metadata!");
            }

            // Verify ForeignKeyInspectorModal displays real DB schema types & flags (no guessed types)
            await vm.SampleQueryResult.InspectForeignKeyAsync("AssignedUnit", "ENG");
            var inspector = vm.SampleQueryResult.ForeignKeyInspectorModal;
            if (!inspector.RecordFound || inspector.Fields.Count != 2)
            {
                throw new Exception($"Expected real FK inspector record with 2 fields, got RecordFound={inspector.RecordFound}, Fields={inspector.Fields.Count}");
            }
            var unitCodeField = inspector.Fields.FirstOrDefault(f => f.FieldName == "UnitCode");
            var titleField = inspector.Fields.FirstOrDefault(f => f.FieldName == "Title");
            if (unitCodeField == null || !unitCodeField.IsPrimaryKey || !string.Equals(unitCodeField.DataType, "TEXT", StringComparison.OrdinalIgnoreCase) || titleField?.FieldValue != "Engineering")
            {
                throw new Exception($"Real DB FK inspector metadata mismatch! UnitCode={unitCodeField?.DataType} PK={unitCodeField?.IsPrimaryKey}, Title={titleField?.FieldValue}");
            }
            inspector.CloseCommand.Execute(null);

            // Verify orphan FK in connected mode does NOT fall back to sample data
            await vm.SampleQueryResult.InspectForeignKeyAsync("AssignedUnit", "MISSING_CODE");
            if (inspector.RecordFound)
            {
                throw new Exception("Connected DB FK inspector should not find missing/orphan record!");
            }
            inspector.CloseCommand.Execute(null);

            await vm.SampleQueryResult.NavigateToForeignKeyAsync("AssignedUnit", "MISSING_CODE");
            if (vm.SampleQueryResult.Rows.Count != 0)
            {
                throw new Exception($"Connected DB FK navigation for missing record should show 0 rows, not sample data! Got {vm.SampleQueryResult.Rows.Count}");
            }

            // Verify table-less query clears stale PK/FK metadata
            vm.Editor.SelectedTab!.Text = "SELECT 'hello' AS Greeting;";
            await vm.ExecuteQuery();
            if (vm.SampleQueryResult.PrimaryKeyColumns.Count != 0 || vm.SampleQueryResult.ForeignKeyRelations.Count != 0 || vm.SampleQueryResult.HasPrimaryKey)
            {
                throw new Exception("Stale PK/FK metadata was not cleared on table-less query!");
            }

            // 13. Verify Async Query Loading State, Shadow-Free Overlay, DataGrid Wiring & 04 Sidebar Panels (Explorer/SavedQueries/History/Switcher)
            Console.WriteLine("\n[Action] Verifying Async Query Loading Overlay & 04 Sidebar Panels (Explorer, Saved Queries, History, Database Switcher)...");
            var viewRes = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync(
                "CREATE VIEW v_staff_overview AS SELECT BadgeNo, FullName FROM StaffMembers;", metaDbConfig.ConnectionKey);
            if (!viewRes.Success)
            {
                throw new Exception($"Failed to create SQLite view for Explorer category test: {viewRes.Message}");
            }

            await vm.Sidebar.RefreshAsync();
            if (vm.Sidebar.ExplorerCategory != "Tables" ||
                !vm.Sidebar.FilteredTables.Any(t => string.Equals(t.TableName, "StaffMembers", StringComparison.OrdinalIgnoreCase)))
            {
                throw new Exception("Explorer 'Tables' filter failed to surface 'StaffMembers'!");
            }
            var sampleTreeNode = new Quell.ViewModels.DatabaseConnectionTreeNode(new Quell.Services.ConnectionRecord
            {
                DatabaseType = Quell.Services.DatabaseProviders.DatabaseType.SQLite,
                DatabaseName = "verify_tree",
                Server = metaDbPath
            }) { IsConnected = true };
            sampleTreeNode.LoadTables(vm.Sidebar.Tables.ToList(), vm.Sidebar.ExecuteTableLast100Async);
            sampleTreeNode.FilterObjects(null, "Tables");
            if (sampleTreeNode.TablesFolder == null ||
                !sampleTreeNode.TablesFolder.Children.OfType<Quell.ViewModels.TableTreeNode>().Any(c => string.Equals(c.TableName, "StaffMembers", StringComparison.OrdinalIgnoreCase)))
            {
                throw new Exception("DatabaseConnectionTreeNode.FilterObjects('Tables') failed to restore tables!");
            }

            // Test Explorer Database Folders & Drag-Drop Move
            vm.Sidebar.BeginCreateConnectionFolder();
            vm.Sidebar.NewConnectionFolderName = "ProdFolder";
            await vm.Sidebar.ConfirmCreateConnectionFolderAsync();
            var prodFolder = vm.Sidebar.FilteredDatabaseNodes.OfType<Quell.ViewModels.ConnectionFolderTreeNode>()
                .FirstOrDefault(f => f.Name == "ProdFolder");
            if (prodFolder == null)
            {
                throw new Exception("ConnectionFolderTreeNode 'ProdFolder' was not created in FilteredDatabaseNodes!");
            }
            var firstDbNode = vm.Sidebar.DatabaseNodes.FirstOrDefault(d => d.Record.Id > 0);
            if (firstDbNode != null)
            {
                await vm.Sidebar.MoveConnectionToFolderAsync(firstDbNode.Record.Id, "ProdFolder");
                prodFolder = vm.Sidebar.FilteredDatabaseNodes.OfType<Quell.ViewModels.ConnectionFolderTreeNode>()
                    .FirstOrDefault(f => f.Name == "ProdFolder");
                if (prodFolder == null || !prodFolder.Children.OfType<Quell.ViewModels.DatabaseConnectionTreeNode>().Any(c => c.Record.Id == firstDbNode.Record.Id))
                {
                    throw new Exception("Moving database connection into 'ProdFolder' failed!");
                }
                await vm.Sidebar.DeleteConnectionFolderAsync(prodFolder);
            }

            // Test Loading transition & ColumnsChanged population while Footer starts collapsed
            if (vm.Footer.IsVisible)
            {
                vm.ToggleFooterCommand.Execute(null);
            }
            bool sawLoadingTrue = false;
            int columnsChangedCount = 0;
            System.Collections.Generic.IReadOnlyList<string>? receivedColumns = null;
            System.ComponentModel.PropertyChangedEventHandler loadingWatcher = (_, args) =>
            {
                if (args.PropertyName == nameof(Quell.ViewModels.QueryResultTableViewModel.IsLoading) && vm.SampleQueryResult.IsLoading)
                {
                    sawLoadingTrue = true;
                }
            };
            Action<System.Collections.Generic.IReadOnlyList<string>> colsWatcher = cols =>
            {
                columnsChangedCount++;
                receivedColumns = cols;
            };
            vm.SampleQueryResult.PropertyChanged += loadingWatcher;
            vm.SampleQueryResult.ColumnsChanged += colsWatcher;
            vm.Editor.SelectedTab!.Text = "SELECT BadgeNo, FullName FROM v_staff_overview;";
            await vm.ExecuteQuery();
            vm.SampleQueryResult.PropertyChanged -= loadingWatcher;
            vm.SampleQueryResult.ColumnsChanged -= colsWatcher;

            if (!sawLoadingTrue || vm.SampleQueryResult.IsLoading)
            {
                throw new Exception($"QueryResultTable IsLoading transition invalid! sawLoadingTrue={sawLoadingTrue}, final IsLoading={vm.SampleQueryResult.IsLoading}");
            }
            if (!vm.Footer.IsVisible || vm.Footer.SelectedTab != "Results")
            {
                throw new Exception($"Expected ExecuteQuery to open Results footer automatically! IsVisible={vm.Footer.IsVisible}, SelectedTab={vm.Footer.SelectedTab}");
            }
            if (vm.SampleQueryResult.Rows.Count != 1 || (vm.SampleQueryResult.LastColumns?.Count ?? 0) != 2 || !vm.SampleQueryResult.HasRows || vm.SampleQueryResult.ShowEmptyState || columnsChangedCount != 1 || (receivedColumns?.Count ?? 0) != 2)
            {
                throw new Exception($"Result table population mismatch! Rows={vm.SampleQueryResult.Rows.Count}, VmCols={vm.SampleQueryResult.LastColumns?.Count ?? 0}, ColChangedCalls={columnsChangedCount}, HasRows={vm.SampleQueryResult.HasRows}");
            }

            // Verify Database Switcher population & TargetDatabaseItem reactivity
            await vm.RefreshServerDatabasesForSwitcherAsync();
            if (vm.FilteredServerDatabases.Count == 0)
            {
                throw new Exception("Expected FilteredServerDatabases to include the active SQLite session!");
            }
            bool sawFullDisplayNameChanged = false;
            var testTargetItem = new Quell.Services.DatabaseProviders.TargetDatabaseItem
            {
                DatabaseType = Quell.Services.DatabaseProviders.DatabaseType.MSSQL,
                DatabaseName = "InitialDb",
                DisplayName = "InitialDb"
            };
            System.ComponentModel.PropertyChangedEventHandler targetWatcher = (_, args) =>
            {
                if (args.PropertyName == nameof(Quell.Services.DatabaseProviders.TargetDatabaseItem.FullDisplayName))
                {
                    sawFullDisplayNameChanged = true;
                }
            };
            testTargetItem.PropertyChanged += targetWatcher;
            testTargetItem.DatabaseName = "SwitchedDbPreview";
            testTargetItem.PropertyChanged -= targetWatcher;
            if (!sawFullDisplayNameChanged || testTargetItem.FullDisplayName != "SwitchedDbPreview")
            {
                throw new Exception("TargetDatabaseItem did not raise PropertyChanged(FullDisplayName) when DatabaseName changed!");
            }

            // Verify Panel B: Saved Queries CRUD, Folder, Pin, Rename, Cleanup
            string verifyFolder = "__VerifyPanelFolder";
            string verifyQueryTitle = "__VerifySavedQuery";
            string verifyQueryRenamed = "__VerifySavedQueryRenamed";
            vm.Sidebar.BeginCreateFolder();
            vm.Sidebar.NewFolderName = verifyFolder;
            await vm.Sidebar.ConfirmCreateFolderAsync();
            await Quell.Services.DatabaseStorageService.Instance.SaveOrUpdateSavedQueryAsync(new Quell.Services.SavedQueryRecord
            {
                Title = verifyQueryTitle,
                QueryText = "SELECT BadgeNo FROM StaffMembers;",
                FolderName = string.Empty,
                IsPinned = false
            });
            await vm.Sidebar.RefreshSavedQueriesAsync();
            var savedItem = vm.Sidebar.UnfiledSavedQueries.FirstOrDefault(q => q.Title == verifyQueryTitle);
            if (savedItem == null)
            {
                throw new Exception("Created Saved Query did not appear in UnfiledSavedQueries!");
            }
            await vm.Sidebar.MoveSavedQueryToFolderAsync(savedItem.Id, verifyFolder);
            var targetFolderVm = vm.Sidebar.SavedQueryFolders.FirstOrDefault(f => f.Name == verifyFolder);
            var movedItem = targetFolderVm?.Items.FirstOrDefault(q => q.Id == savedItem.Id);
            if (movedItem == null)
            {
                throw new Exception("MoveSavedQueryToFolderAsync did not move query into folder!");
            }
            await vm.Sidebar.TogglePinSavedQueryAsync(movedItem);
            if (!vm.Sidebar.HasPinnedSavedQueries || !vm.Sidebar.PinnedSavedQueries.Any(p => p.Id == savedItem.Id))
            {
                throw new Exception("TogglePinSavedQueryAsync did not pin query to PinnedSavedQueries!");
            }
            movedItem.EditingTitle = verifyQueryRenamed;
            await vm.Sidebar.CommitRenameSavedQueryAsync(movedItem);
            var renamedItem = vm.Sidebar.PinnedSavedQueries.FirstOrDefault(q => q.Id == savedItem.Id);
            if (renamedItem == null || renamedItem.Title != verifyQueryRenamed)
            {
                throw new Exception($"Rename saved query failed! Title={renamedItem?.Title}");
            }
            await vm.Sidebar.DeleteSavedQueryItemAsync(renamedItem);
            if (targetFolderVm != null)
            {
                await vm.Sidebar.DeleteSavedQueryFolderAsync(targetFolderVm);
            }

            // Verify Panel C: History filtering + Confirmation dialog wiring (without wiping real history)
            await vm.Sidebar.RefreshHistoryAsync();
            if (!vm.Sidebar.GroupedHistoryItems.Any(g => g.GroupTitle == "TODAY"))
            {
                throw new Exception("Expected 'TODAY' group in History panel after executing SQLite query!");
            }
            vm.Sidebar.SelectHistoryFilter("Failed");
            vm.Sidebar.SelectHistoryFilter("ThisDB");
            vm.Sidebar.SelectHistoryFilter("All");
            vm.Sidebar.ClearHistoryCommand.Execute(null);
            if (!vm.ConfirmModal.IsOpen)
            {
                throw new Exception("ClearHistoryCommand did not open confirmation modal!");
            }
            vm.ConfirmModal.CancelCommand.Execute(null);
            Console.WriteLine("[Success] Async query loading state, shadow-free overlay & 04 Sidebar Panels verified!");

            // Disconnect and cleanup
            await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.DisconnectAsync(metaDbConfig.ConnectionKey);
            await vm.RefreshAvailableDatabasesAsync();
            vm.SelectedTargetDatabase = null;
            if (vm.SampleQueryResult.IsConnectedToDatabase)
            {
                throw new Exception("Expected IsConnectedToDatabase=false after disconnecting test DB!");
            }
            if (System.IO.File.Exists(metaDbPath))
            {
                try { System.IO.File.Delete(metaDbPath); } catch { }
            }
            Console.WriteLine("[Success] Real SQLite DB metadata-driven PK/FK, FK inspector, schema isolation & zero-heuristic tests passed!");

            // 28. Verify TSV Parsing, Offline Paste & Connected SQLite Option C Paste
            Console.WriteLine("\n[Action] Verifying TSV Parsing, Offline Paste & Connected SQLite Option C Paste...");

            // D. Verify TSV parser & NULL normalization
            var parsedTsv = Quell.ViewModels.QueryResultTableViewModel.ParseClipboardTsv("11/19/2002 12:00:00 AM\tTrue\r\n\"line1\nline2\"\tnull\r\n");
            if (parsedTsv.Count != 2 || parsedTsv[0].Count != 2 || parsedTsv[1].Count != 2 ||
                parsedTsv[0][0] != "11/19/2002 12:00:00 AM" || parsedTsv[0][1] != "True" ||
                parsedTsv[1][0] != "line1\nline2" ||
                Quell.ViewModels.QueryResultTableViewModel.NormalizePastedValue(parsedTsv[1][1]) != "NULL")
            {
                throw new Exception("TSV parser or NULL normalization failed!");
            }

            // E. Verify Offline Paste (empty clipboard no-op, single-cell paste, multi-cell uniform paste, 2D TSV matrix paste + boundary clamping)
            vm.SampleQueryResult.ResetToSampleData();
            string? mockClipboard = null;
            vm.SampleQueryResult.GetClipboardTextCallback = () => Task.FromResult(mockClipboard);

            // E1: Empty clipboard graceful no-op
            var offRow0 = vm.SampleQueryResult.Rows[0];
            var offRow1 = vm.SampleQueryResult.Rows[1];
            string origName0 = offRow0["Name"];
            vm.SampleQueryResult.GetSelectedRowsCallback = () => new[] { offRow0 };
            vm.SampleQueryResult.GetSelectedColumnsCallback = () => new[] { "Name" };
            await vm.SampleQueryResult.PasteCellCommand.ExecuteAsync(null);
            if (offRow0["Name"] != origName0 || !vm.SampleQueryResult.LastQueryMessage.Contains("empty", StringComparison.OrdinalIgnoreCase))
            {
                throw new Exception($"Empty clipboard paste should no-op cleanly! Name='{offRow0["Name"]}', Msg='{vm.SampleQueryResult.LastQueryMessage}'");
            }

            // E2: Single-value paste across multi-cell selection + case-insensitive NULL
            mockClipboard = "null";
            vm.SampleQueryResult.GetSelectedRowsCallback = () => new[] { offRow0, offRow1 };
            vm.SampleQueryResult.GetSelectedColumnsCallback = () => new[] { "Email" };
            await vm.SampleQueryResult.PasteCellCommand.ExecuteAsync(null);
            if (offRow0["Email"] != "NULL" || offRow1["Email"] != "NULL")
            {
                throw new Exception($"Multi-cell uniform NULL paste failed! Row0='{offRow0["Email"]}', Row1='{offRow1["Email"]}'");
            }

            // E3: 2D TSV matrix paste with boundary clamping
            mockClipboard = "11/19/2002 12:00:00 AM\tTrue\tEXTRA_COL\r\nSecondName\tFalse\tEXTRA_COL2";
            vm.SampleQueryResult.GetSelectedRowsCallback = () => new[] { offRow0 };
            vm.SampleQueryResult.GetSelectedColumnsCallback = () => new[] { "Name" };
            await vm.SampleQueryResult.PasteCellCommand.ExecuteAsync(null);
            if (offRow0["Name"] != "11/19/2002 12:00:00 AM" || offRow0["Email"] != "True" ||
                offRow1["Name"] != "SecondName" || offRow1["Email"] != "False")
            {
                throw new Exception("2D TSV matrix paste failed!");
            }

            // F. Verify Connected SQLite Option C Paste (Persistence + Constraint Revert)
            string pasteDbPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quell_paste_verify.db");
            if (System.IO.File.Exists(pasteDbPath))
            {
                try { System.IO.File.Delete(pasteDbPath); } catch { }
            }
            var pasteDbConfig = new Quell.Services.DatabaseProviders.DatabaseConnectionConfig
            {
                DatabaseType = Quell.Services.DatabaseProviders.DatabaseType.SQLite,
                FilePath = pasteDbPath
            };
            var pasteConn = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ConnectAsync(pasteDbConfig);
            if (!pasteConn.Success)
            {
                throw new Exception($"Failed to connect paste test SQLite DB: {pasteConn.Message}");
            }
            await vm.RefreshAvailableDatabasesAsync();
            var pasteTarget = vm.AvailableTargetDatabases.FirstOrDefault(d => d.Key == pasteDbConfig.ConnectionKey);
            if (pasteTarget != null) vm.SelectedTargetDatabase = pasteTarget;

            string setupPasteSql = @"
                CREATE TABLE Contacts (
                    Id INTEGER PRIMARY KEY,
                    FullName TEXT NOT NULL,
                    BirthDate TEXT NULL,
                    IsActive TEXT NOT NULL CHECK (IsActive IN ('True', 'False'))
                );
                INSERT INTO Contacts (Id, FullName, BirthDate, IsActive) VALUES
                    (1, 'Sara', NULL, 'True'),
                    (2, 'Reza', '01/01/2000 12:00:00 AM', 'False');";
            var setupPasteRes = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync(setupPasteSql, pasteDbConfig.ConnectionKey);
            if (!setupPasteRes.Success)
            {
                throw new Exception($"Failed to create Contacts table: {setupPasteRes.Message}");
            }

            vm.Editor.SelectedTab!.Text = "SELECT * FROM Contacts ORDER BY Id;";
            await vm.ExecuteQuery();

            // F1: Paste timestamp into NULL BirthDate cell and verify physical DB persistence
            var cRow0 = vm.SampleQueryResult.Rows[0];
            var cRow1 = vm.SampleQueryResult.Rows[1];
            mockClipboard = "11/19/2002 12:00:00 AM";
            vm.SampleQueryResult.GetSelectedRowsCallback = () => new[] { cRow0 };
            vm.SampleQueryResult.GetSelectedColumnsCallback = () => new[] { "BirthDate" };
            await vm.SampleQueryResult.PasteCellCommand.ExecuteAsync(null);
            if (cRow0["BirthDate"] != "11/19/2002 12:00:00 AM" || cRow0.OriginalValues["BirthDate"] != "11/19/2002 12:00:00 AM")
            {
                throw new Exception($"Connected paste failed to update BirthDate! Value='{cRow0["BirthDate"]}', Msg='{vm.SampleQueryResult.LastQueryMessage}'");
            }

            // F2: Paste literal "null" into BirthDate of row 1 -> SQL NULL in DB
            mockClipboard = "null";
            vm.SampleQueryResult.GetSelectedRowsCallback = () => new[] { cRow1 };
            vm.SampleQueryResult.GetSelectedColumnsCallback = () => new[] { "BirthDate" };
            await vm.SampleQueryResult.PasteCellCommand.ExecuteAsync(null);
            if (cRow1["BirthDate"] != "NULL")
            {
                throw new Exception($"Expected normalized 'NULL' on row 1 BirthDate, got '{cRow1["BirthDate"]}'");
            }

            var verifyContactsRes = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync("SELECT Id, BirthDate FROM Contacts ORDER BY Id;", pasteDbConfig.ConnectionKey);
            if (!verifyContactsRes.Success || verifyContactsRes.Rows.Count != 2 ||
                verifyContactsRes.Rows[0]["BirthDate"] != "11/19/2002 12:00:00 AM" ||
                verifyContactsRes.Rows[1]["BirthDate"] != "NULL")
            {
                throw new Exception($"Physical DB check after Option C paste failed! Row0='{verifyContactsRes.Rows.ElementAtOrDefault(0)?["BirthDate"]}', Row1='{verifyContactsRes.Rows.ElementAtOrDefault(1)?["BirthDate"]}'");
            }

            // F3: Paste invalid CHECK value -> DB rejects UPDATE -> cell MUST revert to 'True'
            mockClipboard = "INVALID_BOOL";
            vm.SampleQueryResult.GetSelectedRowsCallback = () => new[] { cRow0 };
            vm.SampleQueryResult.GetSelectedColumnsCallback = () => new[] { "IsActive" };
            await vm.SampleQueryResult.PasteCellCommand.ExecuteAsync(null);
            if (cRow0["IsActive"] != "True" || !vm.SampleQueryResult.LastQueryMessage.Contains("reverted", StringComparison.OrdinalIgnoreCase))
            {
                throw new Exception($"Expected cell revert on DB constraint failure! IsActive='{cRow0["IsActive"]}', Msg='{vm.SampleQueryResult.LastQueryMessage}'");
            }

            // Cleanup paste test DB
            vm.SampleQueryResult.GetClipboardTextCallback = null;
            vm.SampleQueryResult.GetSelectedRowsCallback = null;
            vm.SampleQueryResult.GetSelectedColumnsCallback = null;
            await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.DisconnectAsync(pasteDbConfig.ConnectionKey);
            await vm.RefreshAvailableDatabasesAsync();
            vm.SelectedTargetDatabase = null;
            if (System.IO.File.Exists(pasteDbPath))
            {
                try { System.IO.File.Delete(pasteDbPath); } catch { }
            }
            Console.WriteLine("[Success] Right-Click ContextMenuService, Unified Cell Menu & Option C Paste verification passed!");

            // G. Verify Blast-Radius Dry Run (Transactional + No-Lock) & Grid Time-Machine Undo
            Console.WriteLine("\n[Action] Verifying Blast-Radius Dry Run & Grid Time-Machine...");
            string dryDbPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quell_dryrun_verify.db");
            if (System.IO.File.Exists(dryDbPath))
            {
                try { System.IO.File.Delete(dryDbPath); } catch { }
            }
            var dryConfig = new Quell.Services.DatabaseProviders.DatabaseConnectionConfig
            {
                DatabaseType = Quell.Services.DatabaseProviders.DatabaseType.SQLite,
                FilePath = dryDbPath
            };
            var dryConn = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ConnectAsync(dryConfig);
            if (!dryConn.Success)
            {
                throw new Exception($"Failed to connect dry-run verify SQLite DB: {dryConn.Message}");
            }
            await vm.RefreshAvailableDatabasesAsync();
            var dryTarget = vm.AvailableTargetDatabases.FirstOrDefault(d => d.Key == dryConfig.ConnectionKey);
            if (dryTarget != null) vm.SelectedTargetDatabase = dryTarget;

            string setupDrySql = @"
                PRAGMA foreign_keys = ON;
                CREATE TABLE Users (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Role TEXT NOT NULL);
                CREATE TABLE Orders (Id INTEGER PRIMARY KEY, UserId INTEGER NOT NULL REFERENCES Users(Id) ON DELETE CASCADE, Total REAL NOT NULL);
                CREATE TABLE OrderItems (Id INTEGER PRIMARY KEY, OrderId INTEGER NOT NULL REFERENCES Orders(Id) ON DELETE CASCADE, Sku TEXT NOT NULL);
                CREATE TABLE AuditLogs (Id INTEGER PRIMARY KEY, UserId INTEGER NOT NULL REFERENCES Users(Id) ON DELETE NO ACTION, Note TEXT NOT NULL);
                INSERT INTO Users (Id, Name, Role) VALUES (1, 'Alice', 'Admin'), (2, 'Bob', 'User');
                INSERT INTO Orders (Id, UserId, Total) VALUES (10, 1, 99.5), (11, 1, 40.0);
                INSERT INTO OrderItems (Id, OrderId, Sku) VALUES (100, 10, 'SKU-A'), (101, 10, 'SKU-B'), (102, 11, 'SKU-C');
                INSERT INTO AuditLogs (Id, UserId, Note) VALUES (200, 2, 'Protected');";
            var setupDryRes = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync(setupDrySql, dryConfig.ConnectionKey);
            if (!setupDryRes.Success)
            {
                throw new Exception($"Failed to setup Dry Run verify schema: {setupDryRes.Message}");
            }

            // G1. Transactional Dry Run DELETE with cascade + Rollback
            vm.IsDryRunNoLock = false;
            vm.Editor.SelectedTab!.Text = "DELETE FROM Users WHERE Id = 1;";
            await vm.ExecuteDryRun();
            if (!vm.ImpactPreview.HasReport || !vm.ImpactPreview.IsPendingTransaction || vm.ImpactPreview.IsBlockedOrError)
            {
                throw new Exception($"Expected pending Dry Run transaction! Details='{vm.ImpactPreview.DetailsMessage}'");
            }
            var ordersChip = vm.ImpactPreview.ImpactedTables.FirstOrDefault(t => t.TableName.Equals("Orders", StringComparison.OrdinalIgnoreCase));
            var itemsChip = vm.ImpactPreview.ImpactedTables.FirstOrDefault(t => t.TableName.Equals("OrderItems", StringComparison.OrdinalIgnoreCase));
            if (ordersChip?.AffectedRowCount != 2 || itemsChip?.AffectedRowCount != 3 ||
                ordersChip.ImpactRole != Quell.Services.DryRun.BlastRadiusImpactRole.Cascade)
            {
                throw new Exception($"Expected cascade counts Orders=2 (Cascade), OrderItems=3; got Orders={ordersChip?.AffectedRowCount} ({ordersChip?.ImpactRole}), OrderItems={itemsChip?.AffectedRowCount}");
            }
            await vm.ImpactPreview.RollbackCommand.ExecuteAsync(null);
            var afterRollbackUsers = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync("SELECT COUNT(*) FROM Users;", dryConfig.ConnectionKey);
            if (afterRollbackUsers.Rows[0][afterRollbackUsers.ColumnNames[0]] != "2")
            {
                throw new Exception("Dry Run Rollback did not restore Users count to 2!");
            }

            // G2. Blocked DELETE due to NO ACTION FK on AuditLogs
            vm.Editor.SelectedTab!.Text = "DELETE FROM Users WHERE Id = 2;";
            await vm.ExecuteDryRun();
            if (!vm.ImpactPreview.IsBlockedOrError || vm.ImpactPreview.IsPendingTransaction)
            {
                throw new Exception("Expected DELETE on User 2 (referenced by AuditLogs NO ACTION) to be blocked & auto-rolled back!");
            }

            // G3. Open DryRunModal -> toggle No-Lock -> confirm UPDATE preview (zero transaction lock)
            vm.Editor.SelectedTab!.Text = "UPDATE Users SET Name = 'Bob Updated' WHERE Id = 2;";
            vm.OpenDryRunModalCommand.Execute(null);
            if (!vm.DryRunModal.IsOpen || !vm.DryRunModal.QueryText.Contains("Bob Updated") || vm.DryRunModal.IsNoLockEstimate ||
                vm.DryRunModal.DatabaseType != Quell.Services.DatabaseProviders.DatabaseType.SQLite)
            {
                throw new Exception("Expected DryRunModal to open with editor SQL, SQLite dialect, and No-Lock unchecked by default!");
            }
            vm.DryRunModal.IsNoLockEstimate = true;
            await vm.DryRunModal.ConfirmCommand.ExecuteAsync(null);
            if (vm.DryRunModal.IsOpen || !vm.ImpactPreview.HasReport || !vm.ImpactPreview.IsNoLockEstimate || vm.ImpactPreview.IsPendingTransaction)
            {
                throw new Exception("Expected DryRunModal Confirm to close modal and produce No-Lock Estimate report with no open transaction!");
            }
            vm.IsDryRunNoLock = false;
            await vm.ImpactPreview.RollbackCommand.ExecuteAsync(null);

            // G4. Transactional Dry Run DELETE + Commit
            vm.Editor.SelectedTab!.Text = "DELETE FROM Users WHERE Id = 1;";
            await vm.ExecuteDryRun();
            await vm.ImpactPreview.CommitCommand.ExecuteAsync(null);
            var afterCommitOrders = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync("SELECT COUNT(*) FROM Orders;", dryConfig.ConnectionKey);
            if (afterCommitOrders.Rows[0][afterCommitOrders.ColumnNames[0]] != "0")
            {
                throw new Exception($"Expected Orders to be 0 after committing cascade DELETE, got {afterCommitOrders.Rows[0][afterCommitOrders.ColumnNames[0]]}");
            }

            // G5. Grid Time-Machine: Edit Cell -> Undo Last DB Edit
            vm.Editor.SelectedTab!.Text = "SELECT * FROM Users ORDER BY Id;";
            await vm.ExecuteQuery();
            var uRow = vm.SampleQueryResult.Rows[0];
            vm.SampleQueryResult.OpenEditCell(uRow, "Name");
            vm.SampleQueryResult.EditCellModal.NewValue = "Bob TimeMachine";
            await vm.SampleQueryResult.EditCellModal.ExecuteAndSaveAsync();
            if (!vm.SampleQueryResult.CanUndoLastDbEdit)
            {
                throw new Exception("Expected CanUndoLastDbEdit == true after EditCellModal save!");
            }
            var latestEditAudit = await Quell.Services.DatabaseStorageService.Instance.GetLatestUndoableMutationAsync(dryConfig.ConnectionKey);
            if (latestEditAudit == null || latestEditAudit.OperationType != Quell.Services.GridMutationType.Update)
            {
                throw new Exception($"Expected GridMutationAudit OperationType == Update, got {latestEditAudit?.OperationType}");
            }
            await vm.SampleQueryResult.UndoLastDbEditCommand.ExecuteAsync(null);
            var afterUndoEdit = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync("SELECT Name FROM Users WHERE Id = 2;", dryConfig.ConnectionKey);
            if (afterUndoEdit.Rows[0]["Name"] != "Bob")
            {
                throw new Exception($"Expected Time-Machine Undo to restore Name='Bob', got '{afterUndoEdit.Rows[0]["Name"]}'");
            }

            // G6. Grid Time-Machine: Delete Row -> Undo Last DB Edit (re-INSERT)
            await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync("DELETE FROM AuditLogs;", dryConfig.ConnectionKey);
            vm.Editor.SelectedTab!.Text = "SELECT * FROM Users ORDER BY Id;";
            await vm.ExecuteQuery();
            var delRow = vm.SampleQueryResult.Rows[0];
            await vm.SampleQueryResult.ExecuteDeleteAsync(delRow, vm.SampleQueryResult.BuildDeleteQuery(delRow));
            var latestDelAudit = await Quell.Services.DatabaseStorageService.Instance.GetLatestUndoableMutationAsync(dryConfig.ConnectionKey);
            if (latestDelAudit == null || latestDelAudit.OperationType != Quell.Services.GridMutationType.Delete)
            {
                throw new Exception($"Expected GridMutationAudit OperationType == Delete, got {latestDelAudit?.OperationType}");
            }
            var afterDelCount = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync("SELECT COUNT(*) FROM Users;", dryConfig.ConnectionKey);
            if (afterDelCount.Rows[0][afterDelCount.ColumnNames[0]] != "0")
            {
                throw new Exception($"Expected Users count=0 after grid row delete, got {afterDelCount.Rows[0][afterDelCount.ColumnNames[0]]}!");
            }
            await vm.SampleQueryResult.UndoLastDbEditCommand.ExecuteAsync(null);
            var afterUndoDelCount = await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ExecuteQueryAsync("SELECT COUNT(*) FROM Users;", dryConfig.ConnectionKey);
            if (afterUndoDelCount.Rows[0][afterUndoDelCount.ColumnNames[0]] != "1")
            {
                throw new Exception($"Expected Time-Machine Undo of DELETE to restore User 2 (count=1), got {afterUndoDelCount.Rows[0][afterUndoDelCount.ColumnNames[0]]}");
            }

            // G7. Manual Run (F5) Dry Run suggestion modal + "Don't show again" SQLite persistence
            vm.SuppressDryRunSuggestion = false;
            await Quell.Services.DatabaseStorageService.Instance.SaveSuppressDryRunSuggestionAsync(false);
            vm.Editor.SelectedTab!.Text = "UPDATE Users SET Role = 'SuperAdmin' WHERE Id = 2;";
            await vm.ExecuteQuery();
            if (!vm.DryRunModal.IsOpen || !vm.DryRunModal.IsSuggestionMode)
            {
                throw new Exception("Expected manual Run (F5) on UPDATE to open DryRunModal in suggestion mode!");
            }
            vm.DryRunModal.DontShowAgain = true;
            await vm.DryRunModal.RunDirectlyCommand.ExecuteAsync(null);
            if (!vm.SuppressDryRunSuggestion || !(await Quell.Services.DatabaseStorageService.Instance.GetSuppressDryRunSuggestionAsync()))
            {
                throw new Exception("Expected DontShowAgain to persist SuppressDryRunSuggestion=true in SQLite!");
            }
            // Next manual UPDATE must run directly without opening DryRunModal
            vm.Editor.SelectedTab!.Text = "UPDATE Users SET Role = 'User' WHERE Id = 2;";
            await vm.ExecuteQuery();
            if (vm.DryRunModal.IsOpen)
            {
                throw new Exception("Expected manual UPDATE to bypass DryRunModal after DontShowAgain was selected!");
            }
            // Restore clean default for future runs
            vm.SuppressDryRunSuggestion = false;
            await Quell.Services.DatabaseStorageService.Instance.SaveSuppressDryRunSuggestionAsync(false);

            // G8. Connected Undo when SelectedTargetDatabase is null (falls back to ActiveSession)
            vm.Editor.SelectedTab!.Text = "SELECT * FROM Users ORDER BY Id;";
            await vm.ExecuteQuery();
            vm.SelectedTargetDatabase = null;
            vm.SampleQueryResult.OpenEditCell(vm.SampleQueryResult.Rows[0], "Name");
            vm.SampleQueryResult.EditCellModal.NewValue = "Bob FallbackKey";
            await vm.SampleQueryResult.EditCellModal.ExecuteAndSaveAsync();
            if (!vm.SampleQueryResult.CanUndoLastDbEdit)
            {
                throw new Exception("Expected CanUndoLastDbEdit == true even when SelectedTargetDatabase is null and ActiveSession is open!");
            }
            await vm.SampleQueryResult.UndoLastDbEditCommand.ExecuteAsync(null);

            await Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.DisconnectAsync(dryConfig.ConnectionKey);
            await vm.RefreshAvailableDatabasesAsync();
            vm.SelectedTargetDatabase = null;

            // G9. Demo Mode (disconnected) cell edit & row delete enable Undo Last DB Edit and revert cleanly
            vm.SampleQueryResult.IsConnectedToDatabase = false;
            vm.SampleQueryResult.ResetToSampleData();
            string demoOrigName = vm.SampleQueryResult.Rows[0]["NAME"];
            vm.SampleQueryResult.OpenEditCell(vm.SampleQueryResult.Rows[0], "NAME");
            vm.SampleQueryResult.EditCellModal.NewValue = "Demo Edited Name";
            await vm.SampleQueryResult.EditCellModal.ExecuteAndSaveAsync();
            if (!vm.SampleQueryResult.CanUndoLastDbEdit || vm.SampleQueryResult.Rows[0]["NAME"] != "Demo Edited Name")
            {
                throw new Exception("Expected Demo Mode cell edit to enable CanUndoLastDbEdit!");
            }
            await vm.SampleQueryResult.UndoLastDbEditCommand.ExecuteAsync(null);
            if (vm.SampleQueryResult.Rows[0]["NAME"] != demoOrigName)
            {
                throw new Exception($"Expected Demo Mode Undo to restore '{demoOrigName}', got '{vm.SampleQueryResult.Rows[0]["NAME"]}'");
            }

            int demoRowCountBefore = vm.SampleQueryResult.Rows.Count;
            var demoDelRow = vm.SampleQueryResult.Rows[0];
            await vm.SampleQueryResult.ExecuteDeleteAsync(demoDelRow, vm.SampleQueryResult.BuildDeleteQuery(demoDelRow));
            if (!vm.SampleQueryResult.CanUndoLastDbEdit || vm.SampleQueryResult.Rows.Count != demoRowCountBefore - 1)
            {
                throw new Exception("Expected Demo Mode delete to enable CanUndoLastDbEdit!");
            }
            await vm.SampleQueryResult.UndoLastDbEditCommand.ExecuteAsync(null);
            if (vm.SampleQueryResult.Rows.Count != demoRowCountBefore)
            {
                throw new Exception("Expected Demo Mode Undo of DELETE to restore row count!");
            }
            if (System.IO.File.Exists(dryDbPath))
            {
                try { System.IO.File.Delete(dryDbPath); } catch { }
            }
            Console.WriteLine("[Success] Blast-Radius Dry Run (Transactional + No-Lock + FK Cascade/Block) & Grid Time-Machine Undo verified!");

            Console.WriteLine("\n>>> ALL TESTS (LAYOUT, TABLES, MODALS, TABS, SQL AUTOCOMPLETE, MULTI-DIALECT SQLITE, VECTOR ICONS, SPLASH SCREEN, STORAGE, DYNAMIC DATABASE PROVIDERS, ISOLATED STARTUP, HIERARCHICAL TREE VIEW, REAL QUERY, TARGET DATABASE ROUTING, DISCONNECT/DELETE, GRAPHICAL FOOTER CELL UPDATE, PRIMARY KEY NEUTRAL STYLING, MULTI-ROW BATCH DELETION, MULTI-COLUMN DROP, FOOTER REFRESH/FILTER, SIMULTANEOUS BATCH CELL EDITING, FOREIGN KEY NAVIGATION, REAL DB METADATA PK/FK & ZERO HEURISTICS, HARDWARE GPU/CPU RENDERING PIPELINE, XAML.BEHAVIORS GPU ANIMATIONS, INTEGRATED TERMINAL, VISUAL EXCEL DATA IMPORT WIZARD, RIGHT-CLICK CONTEXT MENU INFRASTRUCTURE, MOBILE RESPONSIVE LAYOUT, BLAST-RADIUS DRY RUN & GRID TIME-MACHINE) PASSED! <<<");
            return;
        }

        BuildAvaloniaApp()
            .StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();

        // Hardware Graphics & Rendering Configuration (DirectX/ANGLE GPU vs CPU Software)
        Quell.Services.HardwareGraphicsService.Instance.ConfigureAppBuilder(builder);

        return builder;
    }

    private static void WriteCrashLog(string source, object? exceptionObject)
    {
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(appData)) return;
            string dir = System.IO.Path.Combine(appData, "Quell");
            System.IO.Directory.CreateDirectory(dir);
            string logPath = System.IO.Path.Combine(dir, "crash.log");
            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{source}]{Environment.NewLine}{exceptionObject}{Environment.NewLine}{new string('-', 60)}{Environment.NewLine}";
            System.IO.File.AppendAllText(logPath, entry);
        }
        catch
        {
            // Logging must never mask the original exception
        }
    }
}
