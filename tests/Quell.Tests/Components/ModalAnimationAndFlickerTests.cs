using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Avalonia.Xaml.Interactivity;
using CommunityToolkit.Mvvm.Input;
using Quell.Behaviors;
using Quell.Components;
using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.Components;

/// <summary>
/// Regression tests verifying that modal opening, closing, and re-opening never suffer
/// from competing CSS/behavior animations (flicker/blink) and stay strictly GPU-gated.
/// </summary>
[Collection("GlobalState")]
public sealed class ModalAnimationAndFlickerTests : IDisposable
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
    public void ModalOverlayComponent_OpenCloseReopenCycles_KeepClassVisibilityAndOpacityClean()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var overlay = new ModalOverlayComponent
            {
                IsOpen = false,
                Content = new Border { Width = 300, Height = 160 }
            };

            overlay.ApplyTemplate();
            var card = overlay.DialogCardPart;
            Assert.NotNull(card);
            Assert.DoesNotContain(Interaction.GetBehaviors(card!), b => b is GpuModalEntranceBehavior);

            for (int cycle = 0; cycle < 5; cycle++)
            {
                Assert.False(overlay.IsVisible);
                Assert.DoesNotContain("modal-open", overlay.Classes);

                overlay.IsOpen = true;
                Assert.True(overlay.IsVisible);
                Assert.Contains("modal-open", overlay.Classes);
                Assert.Equal(1.0, card!.Opacity);

                overlay.IsOpen = false;
                Assert.False(overlay.IsVisible);
                Assert.DoesNotContain("modal-open", overlay.Classes);
            }
        });
    }

    [Fact]
    public void AllElevenModals_RapidOpenCloseReopen_StaySynchronizedWithoutBehaviorConflict()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new MainViewModel();
            var host = new ModalHostOverlayComponent { DataContext = vm };
            var panel = Assert.IsType<Panel>(host.Content);

            var modals = new (string Name, System.Action Open, System.Action Close, UserControl Control)[]
            {
                ("ConnectModal", () => vm.ConnectModal.IsOpen = true, () => vm.ConnectModal.CloseCommand.Execute(null), panel.Children.OfType<ConnectDatabaseModalComponent>().Single()),
                ("ConfirmModal", () => { vm.ConfirmModal.Title = "Confirm"; vm.ConfirmModal.Message = "Continue?"; vm.ConfirmModal.IsOpen = true; }, () => vm.ConfirmModal.CancelCommand.Execute(null), panel.Children.OfType<ConfirmActionModalComponent>().Single()),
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

            foreach (var (name, open, close, control) in modals)
            {
                var overlay = Assert.IsType<ModalOverlayComponent>(control.Content);

                // First open -> close -> second re-open -> close
                for (int pass = 1; pass <= 2; pass++)
                {
                    open();
                    Assert.True(control.IsVisible, $"{name} pass {pass}: modal UserControl not visible.");
                    Assert.True(overlay.IsVisible, $"{name} pass {pass}: ModalOverlayComponent not visible.");
                    Assert.Contains("modal-open", overlay.Classes);

                    RealizeTemplates(control);
                    Assert.NotNull(overlay.DialogCardPart);
                    Assert.NotNull(overlay.ContentPresenterPart?.Child);
                    Assert.DoesNotContain(Interaction.GetBehaviors(overlay.DialogCardPart!), b => b is GpuModalEntranceBehavior);

                    close();
                    Assert.False(control.IsVisible, $"{name} pass {pass}: modal UserControl stayed visible after close.");
                    Assert.False(overlay.IsVisible, $"{name} pass {pass}: ModalOverlayComponent stayed visible after close.");
                    Assert.DoesNotContain("modal-open", overlay.Classes);
                }
            }

            host.DataContext = null;
        });
    }

    [Fact]
    public void ModalAnimations_HaveSingleGpuGatedOwner_NoCompetingStyleOrBehaviorAnimations()
    {
        var root = FindRepoRoot();

        // 1. ModalOverlayComponent.axaml owns exactly 2 GPU-gated .modal-open animations (backdrop + dialog card)
        var overlayDoc = XDocument.Load(Path.Combine(root, "Components", "Modals", "ModalOverlayComponent.axaml"));
        var overlayAnimatedStyles = overlayDoc.Descendants()
            .Where(e => e.Name.LocalName == "Style" && e.Descendants().Any(d => d.Name.LocalName == "Animation"))
            .ToList();

        Assert.Equal(2, overlayAnimatedStyles.Count);
        foreach (var style in overlayAnimatedStyles)
        {
            string selector = style.Attribute("Selector")?.Value ?? string.Empty;
            Assert.Contains(":is(TopLevel).gpu-mode", selector, StringComparison.Ordinal);
            Assert.Contains(".modal-open", selector, StringComparison.Ordinal);
        }

        // 2. ClassicStyles.axaml must NOT attach competing Style.Animations to modal-backdrop or modal-dialog-card
        var classicDoc = XDocument.Load(Path.Combine(root, "Resources", "ClassicStyles.axaml"));
        var conflictingClassicModalAnimations = classicDoc.Descendants()
            .Where(e => e.Name.LocalName == "Style"
                        && e.Descendants().Any(d => d.Name.LocalName == "Animation")
                        && ((e.Attribute("Selector")?.Value ?? string.Empty).Contains("modal-dialog-card", StringComparison.Ordinal)
                            || (e.Attribute("Selector")?.Value ?? string.Empty).Contains("modal-backdrop", StringComparison.Ordinal)))
            .ToList();

        Assert.Empty(conflictingClassicModalAnimations);

        // 3. No modal AXAML file may stack GpuModalEntranceBehavior on top of ModalOverlayComponent
        var modalAxamls = Directory.EnumerateFiles(Path.Combine(root, "Components", "Modals"), "*.axaml", SearchOption.TopDirectoryOnly);
        foreach (var file in modalAxamls)
        {
            Assert.DoesNotContain("GpuModalEntranceBehavior", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ModalOverlayComponent_BusyLockBackdropDismissal_PreservesAndClearsModalOpenClass()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            bool closed = false;
            ModalOverlayComponent? overlay = null;
            overlay = new ModalOverlayComponent
            {
                IsOpen = true,
                CloseOnBackdropClick = false,
                CloseCommand = new RelayCommand(() =>
                {
                    closed = true;
                    overlay!.IsOpen = false;
                })
            };

            Assert.True(overlay.IsVisible);
            Assert.Contains("modal-open", overlay.Classes);

            // Blocked while busy (e.g., Import in progress)
            overlay.DismissFromBackdrop();
            Assert.False(closed);
            Assert.True(overlay.IsOpen);
            Assert.Contains("modal-open", overlay.Classes);

            // Allowed once unlocked
            overlay.CloseOnBackdropClick = true;
            overlay.DismissFromBackdrop();
            Assert.True(closed);
            Assert.False(overlay.IsOpen);
            Assert.False(overlay.IsVisible);
            Assert.DoesNotContain("modal-open", overlay.Classes);
        });
    }
}
