using Avalonia.Media;
using Quell.Models;
using Quell.Services;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class SettingsModalBugTests
{
    [Fact]
    public void ColorMakerHex_DirectAssignmentAndNoHashAndOutOfRangeRgb_WorkCorrectly()
    {
        var vm = new SettingsModalViewModel();

        // Direct binding write (two-way TextBox without '#') must sync RGB sliders and preview brush
        vm.ColorMakerHex = "10B981";
        Assert.Equal(16, (int)vm.ColorMakerR);
        Assert.Equal(185, (int)vm.ColorMakerG);
        Assert.Equal(129, (int)vm.ColorMakerB);

        var preview = Assert.IsType<SolidColorBrush>(vm.ColorMakerPreviewBrush);
        Assert.Equal(Color.Parse("#10B981"), preview.Color);

        // Out-of-range RGB values must clamp cleanly in ColorMakerRgbText
        vm.ColorMakerR = 300;
        vm.ColorMakerG = -10;
        Assert.Equal("RGB(255, 0, 129)", vm.ColorMakerRgbText);
    }

    [Fact]
    public void TableBackground_Change_NotifiesPreviewTableBackgroundBrush()
    {
        var vm = new SettingsModalViewModel();
        var props = new List<string?>();
        vm.PropertyChanged += (_, e) => props.Add(e.PropertyName);

        vm.TableBackground = "#1E293B";

        Assert.Contains(nameof(SettingsModalViewModel.PreviewTableMainRowBrush), props);
        Assert.Contains(nameof(SettingsModalViewModel.PreviewTableBackgroundBrush), props);
    }

    [Fact]
    public void TableShowGridLines_AndAlternatingRows_SyncModesWhenReEnabledFromNone()
    {
        var vm = new SettingsModalViewModel();

        vm.SetTableGridLinesModeCommand.Execute("None");
        Assert.False(vm.TableShowGridLines);
        Assert.Equal("None", vm.TableGridLinesMode);

        // Re-enabling TableShowGridLines checkbox MUST restore mode from "None" to "All"
        vm.TableShowGridLines = true;
        Assert.Equal("All", vm.TableGridLinesMode);

        // Disabling TableShowGridLines MUST set mode to "None"
        vm.TableShowGridLines = false;
        Assert.Equal("None", vm.TableGridLinesMode);

        vm.SetTableStripingModeCommand.Execute("None");
        Assert.False(vm.TableShowAlternatingRowColors);
        Assert.Equal("None", vm.TableStripingMode);

        // Re-enabling TableShowAlternatingRowColors checkbox MUST restore mode from "None" to "Rows"
        vm.TableShowAlternatingRowColors = true;
        Assert.Equal("Rows", vm.TableStripingMode);
    }

    [Fact]
    public void ApplyShortcutsFilter_CaseInsensitiveAll_AndNullFieldsDoNotCrash()
    {
        var vm = new SettingsModalViewModel();
        vm.Shortcuts.Add(new ShortcutItem
        {
            Id = "S1",
            Name = null!,
            Category = null!,
            Description = null!,
            CurrentGesture = null!
        });
        vm.Shortcuts.Add(new ShortcutItem
        {
            Id = "S2",
            Name = "Run Query",
            Category = "Query & Execution",
            Description = "Executes active SQL",
            CurrentGesture = "F5"
        });

        vm.SelectedShortcutCategory = "all";
        vm.ShortcutSearchFilter = "";
        Assert.Equal(2, vm.FilteredShortcuts.Count);

        vm.ShortcutSearchFilter = "run";
        Assert.Single(vm.FilteredShortcuts);
        Assert.Equal("S2", vm.FilteredShortcuts[0].Id);
    }

    [Fact]
    public void ApplyColorMakerToTarget_TableTarget_DoesNotClobberAlternatingRowColorViaPanelPreview()
    {
        var vm = new SettingsModalViewModel();
        vm.TableBackground = "#111111";

        int panelAppliedCount = 0;
        void OnPanelChanged(object? s, PanelCustomizationRecord _) => panelAppliedCount++;
        ThemeService.Instance.PanelCustomizationChanged += OnPanelChanged;

        try
        {
            vm.SetColorMakerHexCommand.Execute("#223344");
            vm.ColorMakerSelectedTarget = "Table: Alternating Row";
            vm.ApplyColorMakerToTargetCommand.Execute(null);

            Assert.Equal("#223344", vm.TableAlternatingRowColor);
            // Applying a Table target MUST NOT run LivePreviewPanelCustomization afterwards and overwrite AppTableAltColBackgroundBrush
            Assert.Equal(0, panelAppliedCount);
        }
        finally
        {
            ThemeService.Instance.PanelCustomizationChanged -= OnPanelChanged;
        }
    }
}
