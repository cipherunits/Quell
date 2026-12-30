using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Quell.Components;
using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;
using Quell.Views;

namespace Quell.Tests.Components;

/// <summary>
/// Single-threaded STA Avalonia host initialized once by <see cref="QuellTestFramework"/>
/// so UI controls can be instantiated and laid out deterministically without running an
/// unsolicited background Dispatcher.Post pump during headless service tests.
/// </summary>
internal static class AvaloniaUiTestHost
{
    private sealed record WorkItem(Action Action, ManualResetEventSlim Done)
    {
        public ExceptionDispatchInfo? Error { get; set; }
    }

    private static readonly BlockingCollection<WorkItem> Queue = new();
    private static readonly Lazy<bool> Initialized = new(StartUiThread, LazyThreadSafetyMode.ExecutionAndPublication);

    private static bool StartUiThread()
    {
        var ready = new ManualResetEventSlim(false);
        ExceptionDispatchInfo? initError = null;

        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current == null)
                {
                    Program.BuildAvaloniaApp().SetupWithoutStarting();
                }
            }
            catch (Exception ex)
            {
                initError = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                ready.Set();
            }

            if (initError != null) return;

            foreach (var item in Queue.GetConsumingEnumerable())
            {
                try
                {
                    item.Action();
                }
                catch (Exception ex)
                {
                    item.Error = ExceptionDispatchInfo.Capture(ex);
                }
                finally
                {
                    item.Done.Set();
                }
            }
        })
        {
            IsBackground = true,
            Name = "Quell.AvaloniaUiTestHost"
        };

        if (OperatingSystem.IsWindows())
        {
            SetWindowsSta(thread);
        }

        thread.Start();
        ready.Wait();
        initError?.Throw();
        return true;
    }

    [SupportedOSPlatform("windows")]
    private static void SetWindowsSta(Thread thread)
    {
        thread.SetApartmentState(ApartmentState.STA);
    }

    public static void EnsureInitialized()
    {
        _ = Initialized.Value;
    }

    public static void Shutdown()
    {
        Queue.CompleteAdding();
    }

    public static void Run(Action action)
    {
        _ = Initialized.Value;
        using var done = new ManualResetEventSlim(false);
        var item = new WorkItem(action, done);
        Queue.Add(item);
        done.Wait();
        item.Error?.Throw();
    }
}

/// <summary>
/// Runtime Avalonia UI instantiation, modal overlay, sidebar composition, navbar controls,
/// and responsive layout tests ensuring refactored components render and behave safely.
/// </summary>
[Collection("GlobalState")]
public sealed class UiComponentRuntimeTests : IDisposable
{
    public void Dispose()
    {
        DatabaseMetadataService.Instance.ClearAllCaches();
        DatabaseSessionService.Instance.DisconnectAllAsync().GetAwaiter().GetResult();
        SqlKeywordsService.Instance.ClearActiveTables();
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

    private static void InvalidateTree(Control root)
    {
        root.InvalidateMeasure();
        root.InvalidateArrange();
        foreach (var child in root.GetVisualChildren().OfType<Control>())
        {
            InvalidateTree(child);
        }
    }

    [Fact]
    public void AllRefactoredViewsAndComponents_InstantiateCleanly_WithRealViewModels()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new MainViewModel();

            // Shells & Splash
            var mainWindow = new MainWindow { DataContext = vm };
            var mainView = new MainView { DataContext = vm };
            var splash = new SplashScreenWindow();
            Assert.NotNull(mainWindow.FindControl<Grid>("MainGrid"));
            Assert.NotNull(mainView.FindControl<Grid>("MainGrid"));
            Assert.Equal(720, splash.Width);

            // Navigation components
            var navbar = new NavbarComponent { DataContext = vm.Navbar };
            var switcher = new NavbarDatabaseSwitcherComponent { DataContext = vm.Navbar };
            var chrome = new WindowChromeControlsComponent { DataContext = vm.Navbar };
            var statusBar = new StatusBarComponent { DataContext = vm };
            var header = new ToolWindowHeaderComponent { Title = "OUTPUT" };
            Assert.NotNull(navbar.FindControl<NavbarDatabaseSwitcherComponent>("DatabaseSwitcher"));
            Assert.NotNull(navbar.FindControl<WindowChromeControlsComponent>("WindowChromeControls"));
            Assert.NotNull(switcher.FindControl<Button>("DatabaseSwitcherButton"));
            Assert.NotNull(chrome.FindControl<Button>("MinimizeButton"));
            Assert.NotNull(statusBar);
            Assert.NotNull(header);

            // Modular Sidebar components
            var sidebar = new SidebarComponent { DataContext = vm.Sidebar };
            var rail = new SidebarIconRailComponent { DataContext = vm.Sidebar };
            var explorer = new SidebarExplorerPanelComponent { DataContext = vm.Sidebar };
            var savedQueries = new SidebarSavedQueriesPanelComponent { DataContext = vm.Sidebar };
            var history = new SidebarHistoryPanelComponent { DataContext = vm.Sidebar };
            var connections = new SidebarConnectionsPanelComponent { DataContext = vm.Sidebar };
            Assert.NotNull(sidebar.FindControl<SidebarExplorerPanelComponent>("ExplorerPanel"));
            Assert.NotNull(sidebar.FindControl<SidebarSavedQueriesPanelComponent>("SavedQueriesPanel"));
            Assert.NotNull(sidebar.FindControl<SidebarHistoryPanelComponent>("HistoryPanel"));
            Assert.NotNull(sidebar.FindControl<SidebarConnectionsPanelComponent>("ConnectionsPanel"));
            Assert.NotNull(rail);
            Assert.NotNull(explorer);
            Assert.NotNull(savedQueries);
            Assert.NotNull(history);
            Assert.NotNull(connections);

            // Editor, Tables, Footer & Terminal
            var editor = new EditorComponent { DataContext = vm.Editor };
            var tabStrip = new EditorTabStripComponent { DataContext = vm.Editor };
            var footer = new FooterComponent { DataContext = vm.Footer };
            var table = new QueryResultTableComponent { DataContext = vm.SampleQueryResult };
            var schemaTable = new SchemaPropertiesTableComponent { DataContext = vm.SampleSchema };
            var impact = new ImpactPreviewComponent { DataContext = vm.ImpactPreview };
            var terminal = new TerminalComponent { DataContext = vm.Terminal };
            Assert.NotNull(editor);
            Assert.NotNull(tabStrip);
            Assert.NotNull(footer);
            Assert.NotNull(table.FindControl<DataGrid>("ResultsDataGrid"));
            Assert.NotNull(schemaTable);
            Assert.NotNull(impact);
            Assert.NotNull(terminal);

            // Centralized Modal Host + All 11 Modals + UserManagement Tabs
            var modalHost = new ModalHostOverlayComponent { DataContext = vm };
            var userIdentityTab = new UserIdentityTabComponent { DataContext = vm.UserManagementModal };
            var userPermissionsTab = new UserPermissionsTabComponent { DataContext = vm.UserManagementModal };
            var userSqlTab = new UserSqlPreviewTabComponent { DataContext = vm.UserManagementModal };
            Assert.NotNull(modalHost);
            Assert.NotNull(userIdentityTab);
            Assert.NotNull(userPermissionsTab);
            Assert.NotNull(userSqlTab);

            // Detach DataContexts cleanly
            mainWindow.DataContext = null;
            mainView.DataContext = null;
            table.DataContext = null;
            modalHost.DataContext = null;
        });
    }

    [Fact]
    public void ModalOverlayComponent_VisibilityAndBackdropDismissal_WorkAsExpected()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            int closeInvocations = 0;
            var overlay = new ModalOverlayComponent
            {
                IsOpen = false,
                DialogMaxWidth = 640,
                DialogMaxHeight = 500,
                UseSurfaceBackground = true,
                CloseCommand = new RelayCommand(() => closeInvocations++)
            };

            Assert.False(overlay.IsVisible);
            Assert.DoesNotContain("modal-open", overlay.Classes);

            overlay.IsOpen = true;
            Assert.True(overlay.IsVisible);
            Assert.Contains("modal-open", overlay.Classes);

            overlay.ApplyTemplate();
            var card = overlay.DialogCardPart;
            Assert.NotNull(card);
            Assert.Equal(640, card!.MaxWidth);
            Assert.Equal(500, card.MaxHeight);
            Assert.Contains("surface-card", card.Classes);
            // Regression guard: DialogCard must not run a conflicting GpuModalEntranceBehavior alongside CSS animation
            var attachedBehaviors = Avalonia.Xaml.Interactivity.Interaction.GetBehaviors(card);
            Assert.DoesNotContain(attachedBehaviors, b => b is Quell.Behaviors.GpuModalEntranceBehavior);

            // Backdrop dismissal blocked when CloseOnBackdropClick is false (e.g., Import in progress)
            overlay.CloseOnBackdropClick = false;
            overlay.DismissFromBackdrop();
            Assert.Equal(0, closeInvocations);

            // Backdrop dismissal invokes CloseCommand when enabled
            overlay.CloseOnBackdropClick = true;
            overlay.DismissFromBackdrop();
            Assert.Equal(1, closeInvocations);

            // Fallback without CloseCommand sets IsOpen = false directly
            overlay.CloseCommand = null;
            overlay.DismissFromBackdrop();
            Assert.False(overlay.IsOpen);
            Assert.False(overlay.IsVisible);
        });
    }

    [Fact]
    public void ModalHostOverlayComponent_BindsAllElevenModals_AndTogglesVisibility()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new MainViewModel();
            var host = new ModalHostOverlayComponent { DataContext = vm };

            var panel = Assert.IsType<Panel>(host.Content);
            Assert.Equal(13, panel.Children.Count);

            // Initially all modals are hidden
            foreach (var child in panel.Children)
            {
                Assert.False(child.IsVisible);
            }

            // Opening/closing ALL 13 modals must make both the modal and its inner ModalOverlayComponent
            // visible AND materialize real dialog content inside PART_ContentPresenter (never blank/empty).
            var modalOpenActions = new (string Name, Action Open, Action Close, Control ModalControl)[]
            {
                ("ConnectModal", () => vm.ConnectModal.IsOpen = true, () => vm.ConnectModal.CloseCommand.Execute(null), panel.Children.OfType<ConnectDatabaseModalComponent>().Single()),
                ("ConfirmModal", () => { vm.ConfirmModal.Title = "Delete Table"; vm.ConfirmModal.Message = "Are you sure you want to delete this table?"; vm.ConfirmModal.IsOpen = true; }, () => vm.ConfirmModal.CancelCommand.Execute(null), panel.Children.OfType<ConfirmActionModalComponent>().Single()),
                ("ExportModal", () => vm.ExportModal.IsOpen = true, () => vm.ExportModal.CloseCommand.Execute(null), panel.Children.OfType<ExportDataModalComponent>().Single()),
                ("SettingsModal", () => vm.SettingsModal.IsOpen = true, () => vm.SettingsModal.CloseCommand.Execute(null), panel.Children.OfType<SettingsModalComponent>().Single()),
                ("EditCellModal", () => vm.SampleQueryResult.EditCellModal.IsOpen = true, () => vm.SampleQueryResult.EditCellModal.CancelCommand.Execute(null), panel.Children.OfType<EditCellModalComponent>().Single()),
                ("DiagramModal", () => vm.DiagramModal.IsOpen = true, () => vm.DiagramModal.CloseCommand.Execute(null), panel.Children.OfType<DatabaseDiagramModalComponent>().Single()),
                ("UpdateModal", () => vm.UpdateModal.IsOpen = true, () => vm.UpdateModal.DismissCommand.Execute(null), panel.Children.OfType<UpdateModalComponent>().Single()),
                ("ImportModal", () => vm.ImportModal.IsOpen = true, () => vm.ImportModal.CloseCommand.Execute(null), panel.Children.OfType<ImportDataModalComponent>().Single()),
                ("ForeignKeyInspectorModal", () => vm.SampleQueryResult.ForeignKeyInspectorModal.IsOpen = true, () => vm.SampleQueryResult.ForeignKeyInspectorModal.CloseCommand.Execute(null), panel.Children.OfType<ForeignKeyInspectorModalComponent>().Single()),
                ("UserManagementModal", () => vm.UserManagementModal.IsOpen = true, () => vm.UserManagementModal.CloseCommand.Execute(null), panel.Children.OfType<UserManagementModalComponent>().Single()),
                ("DryRunModal", () => vm.DryRunModal.IsOpen = true, () => vm.DryRunModal.CancelCommand.Execute(null), panel.Children.OfType<DryRunModalComponent>().Single()),
                ("SaveQueryModal", () => vm.SaveQueryModal.IsOpen = true, () => vm.SaveQueryModal.CancelCommand.Execute(null), panel.Children.OfType<SaveQueryModalComponent>().Single()),
                ("CreateFolderModal", () => vm.CreateFolderModal.IsOpen = true, () => vm.CreateFolderModal.CancelCommand.Execute(null), panel.Children.OfType<CreateFolderModalComponent>().Single())
            };

            foreach (var (name, open, close, modalControl) in modalOpenActions)
            {
                open();
                Assert.True(modalControl.IsVisible, $"{name} did not become visible when opened.");

                var modalUserControl = (UserControl)modalControl;
                var overlay = Assert.IsType<ModalOverlayComponent>(modalUserControl.Content);
                Assert.True(overlay.IsOpen, $"{name}: ModalOverlayComponent.IsOpen was false.");
                Assert.True(overlay.IsVisible, $"{name}: ModalOverlayComponent.IsVisible was false.");
                Assert.NotNull(overlay.Content);

                RealizeTemplates(modalUserControl);
                Assert.NotNull(overlay.DialogCardPart);
                Assert.NotNull(overlay.ContentPresenterPart);
                Assert.NotNull(overlay.ContentPresenterPart!.Child);

                // Measure & Arrange full modal at desktop viewport to guarantee non-zero visible geometry
                modalUserControl.Measure(new Size(1200, 750));
                modalUserControl.Arrange(new Rect(0, 0, 1200, 750));
                Assert.True(overlay.DialogCardPart!.Bounds.Width > 250,
                    $"{name}: DialogCard rendered width too small ({overlay.DialogCardPart.Bounds.Width}px).");
                Assert.True(overlay.DialogCardPart.Bounds.Height > 100,
                    $"{name}: DialogCard rendered height too small ({overlay.DialogCardPart.Bounds.Height}px).");
                Assert.True(overlay.ContentPresenterPart.Child!.Bounds.Width > 250,
                    $"{name}: Modal content width was {overlay.ContentPresenterPart.Child.Bounds.Width}px.");
                Assert.True(overlay.ContentPresenterPart.Child.Bounds.Height > 100,
                    $"{name}: Modal content height was {overlay.ContentPresenterPart.Child.Bounds.Height}px.");

                // Backdrop click / close command must close cleanly
                overlay.DismissFromBackdrop();
                Assert.False(modalControl.IsVisible, $"{name} did not close on backdrop dismissal.");
                close();
                Assert.False(modalControl.IsVisible, $"{name} remained visible after close.");
            }

            // Re-opening a modal a second time must keep content visible and non-empty
            vm.ConnectModal.IsOpen = true;
            var connectAgain = panel.Children.OfType<ConnectDatabaseModalComponent>().Single();
            var connectOverlayAgain = Assert.IsType<ModalOverlayComponent>(connectAgain.Content);
            Assert.True(connectAgain.IsVisible);
            Assert.True(connectOverlayAgain.IsVisible);
            Assert.NotNull(connectOverlayAgain.ContentPresenterPart?.Child);
            vm.ConnectModal.CloseCommand.Execute(null);
            Assert.False(connectAgain.IsVisible);

            host.DataContext = null;
        });
    }

    [Fact]
    public void MainWindow_FullVisualLayout_RendersNavbarSidebarAndModalsCleanly()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new MainViewModel();
            var window = new MainWindow { DataContext = vm };

            // Open ConnectModal via command (exact user flow from menu/toolbar/sidebar)
            vm.ConnectModal.OpenCommand.Execute(null);
            Assert.True(vm.ConnectModal.IsOpen);

            var rootGrid = window.FindControl<Grid>("WindowRootGrid");
            Assert.NotNull(rootGrid);

            RealizeTemplates(rootGrid!);
            rootGrid.Measure(new Size(1200, 750));
            rootGrid.Arrange(new Rect(0, 0, 1200, 750));

            // Navbar renders at full width & 36px height
            var navbar = window.FindControl<NavbarComponent>("MainNavbar")!;
            Assert.Equal(1200, navbar.Bounds.Width);
            Assert.Equal(36, navbar.Bounds.Height);

            // ModalHostOverlayComponent covers full window viewport and renders ConnectModal card
            var modalHost = rootGrid.Children.OfType<ModalHostOverlayComponent>().Single();
            Assert.Equal(1200, modalHost.Bounds.Width);
            Assert.Equal(750, modalHost.Bounds.Height);

            var connectModal = modalHost.GetVisualDescendants().OfType<ConnectDatabaseModalComponent>().Single();
            Assert.True(connectModal.IsVisible);
            var connectOverlay = Assert.IsType<ModalOverlayComponent>(connectModal.Content);
            Assert.True(connectOverlay.IsVisible);
            Assert.True(connectOverlay.DialogCardPart!.Bounds.Width > 300,
                $"ConnectModal width was {connectOverlay.DialogCardPart.Bounds.Width}px (Card={connectOverlay.DialogCardPart.Bounds}, Overlay={connectOverlay.Bounds}, Modal={connectModal.Bounds})");
            Assert.True(connectOverlay.DialogCardPart.Bounds.Height > 150,
                $"ConnectModal height was {connectOverlay.DialogCardPart.Bounds.Height}px (Card={connectOverlay.DialogCardPart.Bounds}, Overlay={connectOverlay.Bounds}, Modal={connectModal.Bounds}, ContentChild={connectOverlay.ContentPresenterPart?.Child?.Bounds})");

            // Close and verify SettingsModal opens cleanly too
            vm.ConnectModal.CloseCommand.Execute(null);
            Assert.False(connectModal.IsVisible);

            vm.SettingsModal.IsOpen = true;
            var settingsModal = modalHost.GetVisualDescendants().OfType<SettingsModalComponent>().Single();
            Assert.True(settingsModal.IsVisible);
            RealizeTemplates(settingsModal);
            InvalidateTree(rootGrid);
            rootGrid.Measure(new Size(1200, 750));
            rootGrid.Arrange(new Rect(0, 0, 1200, 750));
            var settingsOverlay = Assert.IsType<ModalOverlayComponent>(settingsModal.Content);
            Assert.True(settingsOverlay.DialogCardPart!.Bounds.Width > 500,
                $"SettingsModal width was {settingsOverlay.DialogCardPart.Bounds.Width}px");
            Assert.True(settingsOverlay.DialogCardPart.Bounds.Height > 300,
                $"SettingsModal height was {settingsOverlay.DialogCardPart.Bounds.Height}px");

            vm.SettingsModal.CloseCommand.Execute(null);
            window.DataContext = null;
        });
    }

    [Fact]
    public void SidebarComponent_SwitchesVisibilityAcrossDecomposedPanels()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new SidebarViewModel();
            var sidebar = new SidebarComponent { DataContext = vm };

            var explorer = sidebar.FindControl<SidebarExplorerPanelComponent>("ExplorerPanel")!;
            var savedQueries = sidebar.FindControl<SidebarSavedQueriesPanelComponent>("SavedQueriesPanel")!;
            var history = sidebar.FindControl<SidebarHistoryPanelComponent>("HistoryPanel")!;
            var connections = sidebar.FindControl<SidebarConnectionsPanelComponent>("ConnectionsPanel")!;

            vm.SelectedTab = "Explorer";
            Assert.True(explorer.IsVisible);
            Assert.False(savedQueries.IsVisible);
            Assert.False(history.IsVisible);
            Assert.False(connections.IsVisible);

            vm.SelectedTab = "SavedQueries";
            Assert.False(explorer.IsVisible);
            Assert.True(savedQueries.IsVisible);
            Assert.False(history.IsVisible);
            Assert.False(connections.IsVisible);

            vm.SelectedTab = "History";
            Assert.False(explorer.IsVisible);
            Assert.False(savedQueries.IsVisible);
            Assert.True(history.IsVisible);
            Assert.False(connections.IsVisible);

            vm.SelectedTab = "Databases";
            Assert.False(explorer.IsVisible);
            Assert.False(savedQueries.IsVisible);
            Assert.False(history.IsVisible);
            Assert.True(connections.IsVisible);

            sidebar.DataContext = null;
        });
    }

    [Fact]
    public void UserManagementModalComponent_SwitchesModularTabs_AndAdaptsResponsively()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new UserManagementModalViewModel();
            var modal = new UserManagementModalComponent { DataContext = vm };

            var identityTab = modal.FindControl<UserIdentityTabComponent>("IdentityTabView")!;
            var permissionsTab = modal.FindControl<UserPermissionsTabComponent>("PermissionsTabView")!;
            var sqlPreviewTab = modal.FindControl<UserSqlPreviewTabComponent>("SqlPreviewTabView")!;

            vm.SelectEditorTabCommand.Execute("Identity");
            Assert.True(identityTab.IsVisible);
            Assert.False(permissionsTab.IsVisible);
            Assert.False(sqlPreviewTab.IsVisible);

            vm.SelectEditorTabCommand.Execute("Permissions");
            Assert.False(identityTab.IsVisible);
            Assert.True(permissionsTab.IsVisible);
            Assert.False(sqlPreviewTab.IsVisible);

            vm.SelectEditorTabCommand.Execute("SqlPreview");
            Assert.False(identityTab.IsVisible);
            Assert.False(permissionsTab.IsVisible);
            Assert.True(sqlPreviewTab.IsVisible);

            // Responsive compact vs desktop split layout
            modal.UpdateResponsiveLayout(390);
            Assert.True(vm.IsCompactLayout);
            Assert.False(vm.ShowUsersPane);

            modal.UpdateResponsiveLayout(960);
            Assert.False(vm.IsCompactLayout);
            Assert.True(vm.ShowUsersPane);
            Assert.True(vm.ShowEditorPane);

            modal.DataContext = null;
        });
    }

    [Fact]
    public void NavbarAndWindowChromeControls_AdaptBreakpoints_AndSyncMaximizeIcons()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new NavbarViewModel();
            var navbar = new NavbarComponent { DataContext = vm };

            navbar.UpdateResponsiveLayout(1300);
            Assert.DoesNotContain("responsive-medium", navbar.Classes);
            Assert.DoesNotContain("responsive-mobile", navbar.Classes);

            navbar.UpdateResponsiveLayout(900);
            Assert.Contains("responsive-medium", navbar.Classes);
            Assert.Contains("responsive-compact", navbar.Classes);
            Assert.DoesNotContain("responsive-mobile", navbar.Classes);

            navbar.UpdateResponsiveLayout(390);
            Assert.Contains("responsive-minimal", navbar.Classes);
            Assert.Contains("responsive-mobile", navbar.Classes);

            var chrome = navbar.FindControl<WindowChromeControlsComponent>("WindowChromeControls")!;
            var maxIcon = chrome.FindControl<PathIcon>("MaximizeIcon")!;
            var resIcon = chrome.FindControl<PathIcon>("RestoreIcon")!;

            chrome.UpdateWindowState(WindowState.Normal);
            Assert.True(maxIcon.IsVisible);
            Assert.False(resIcon.IsVisible);

            chrome.UpdateWindowState(WindowState.Maximized);
            Assert.False(maxIcon.IsVisible);
            Assert.True(resIcon.IsVisible);

            navbar.DataContext = null;
        });
    }

    [Fact]
    public void SettingsConnectAndMainView_ResponsiveBreakpoints_WorkWithoutClipping()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new MainViewModel();

            // SettingsModal responsive category bar
            var settingsModal = new SettingsModalComponent { DataContext = vm.SettingsModal };
            settingsModal.UpdateResponsiveLayout(390);
            Assert.Contains("compact-horizontal", settingsModal.SettingsCategoriesNav.Classes);
            settingsModal.UpdateResponsiveLayout(820);
            Assert.DoesNotContain("compact-horizontal", settingsModal.SettingsCategoriesNav.Classes);

            // ConnectDatabaseModal 2x2 vs 1x4 engine grid (realize full nested template tree)
            vm.ConnectModal.IsOpen = true;
            var connectModal = new ConnectDatabaseModalComponent { DataContext = vm.ConnectModal };
            var connectOverlay = Assert.IsType<ModalOverlayComponent>(connectModal.Content);
            RealizeTemplates(connectModal);
            connectModal.Measure(new Size(800, 700));
            connectModal.Arrange(new Rect(0, 0, 800, 700));
            Assert.True(connectOverlay.DialogCardPart!.Bounds.Width > 300,
                $"ConnectModal width was {connectOverlay.DialogCardPart.Bounds.Width}px (Card={connectOverlay.DialogCardPart.Bounds}, Overlay={connectOverlay.Bounds}, Modal={connectModal.Bounds})");
            Assert.True(connectOverlay.DialogCardPart.Bounds.Height > 150,
                $"ConnectModal height was {connectOverlay.DialogCardPart.Bounds.Height}px (Card={connectOverlay.DialogCardPart.Bounds}, Overlay={connectOverlay.Bounds}, Modal={connectModal.Bounds}, ContentChild={connectOverlay.ContentPresenterPart?.Child?.Bounds})");
            var engineItemsControl = connectModal.GetVisualDescendants().OfType<ItemsControl>().FirstOrDefault(ic => ic.ItemsPanel != null);
            Assert.NotNull(engineItemsControl);
            var panelInstance = engineItemsControl!.ItemsPanel!.Build();
            var builtGrid = Assert.IsType<UniformGrid>(panelInstance);
            Assert.Equal("EngineUniformGrid", builtGrid.Name);
            connectModal.UpdateResponsiveLayout(390);
            connectModal.UpdateResponsiveLayout(640);
            vm.ConnectModal.IsOpen = false;

            // MainView compact mobile overlay drawer
            var mainView = new MainView { DataContext = vm };
            mainView.UpdateResponsiveViewport(390, 844);
            Assert.True(mainView.IsCompactViewport);
            Assert.Contains("compact-viewport", mainView.Classes);

            vm.Sidebar.IsVisible = true;
            vm.Sidebar.IsDockExpanded = true;
            mainView.UpdateSidebarLayout(390);
            Assert.True(mainView.SidebarOverlayBackdrop.IsVisible);
            Assert.Equal(3, Grid.GetColumnSpan(mainView.MainSidebar));

            vm.Sidebar.IsDockExpanded = false;
            vm.Sidebar.IsPinned = false;
            mainView.UpdateSidebarLayout(390);
            Assert.False(mainView.SidebarOverlayBackdrop.IsVisible);
            Assert.Equal(1, Grid.GetColumnSpan(mainView.MainSidebar));

            mainView.UpdateResponsiveViewport(960, 1200);
            Assert.False(mainView.IsCompactViewport);

            settingsModal.DataContext = null;
            connectModal.DataContext = null;
            mainView.DataContext = null;
        });
    }
}
