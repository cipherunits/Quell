using Quell.Services;

namespace Quell.Tests.Services;

[Collection("GlobalState")]
public class ThemeServiceTests
{
    [Fact]
    public void Presets_ContainsSixExpectedPresets()
    {
        var presets = ThemeService.Presets;

        Assert.Equal(6, presets.Count);
        Assert.Contains(presets, p => p.Key == "Blue");
        Assert.Contains(presets, p => p.Key == "Green");
        Assert.Contains(presets, p => p.Key == "Purple");
        Assert.Contains(presets, p => p.Key == "Amber");
        Assert.Contains(presets, p => p.Key == "Rose");
        Assert.Contains(presets, p => p.Key == "Cyan");
    }

    [Theory]
    [InlineData("Blue", "Blue")]
    [InlineData("green", "Green")]
    [InlineData("PURPLE", "Purple")]
    [InlineData("unknown_preset", "Blue")]
    [InlineData(null, "Blue")]
    [InlineData("", "Blue")]
    public void GetPreset_ReturnsMatchingOrDefaultBluePreset(string? key, string expectedKey)
    {
        var svc = new ThemeService();
        Assert.Equal(expectedKey, svc.GetPreset(key).Key);
    }

    [Fact]
    public void ApplyTheme_UpdatesCurrentThemeAndIsDarkTheme()
    {
        var svc = new ThemeService();

        svc.ApplyTheme("Dark");
        Assert.Equal("Dark", svc.CurrentTheme);
        Assert.True(svc.IsDarkTheme());

        svc.ApplyTheme("Light");
        Assert.Equal("Light", svc.CurrentTheme);
        Assert.False(svc.IsDarkTheme());
    }

    [Fact]
    public void SetKeywordColor_UpdatesCurrentKeywordColorAndHasBrush()
    {
        var svc = new ThemeService();

        svc.SetKeywordColor("Amber");

        Assert.Equal("Amber", svc.CurrentKeywordColor);
        Assert.NotNull(svc.CurrentKeywordBrush);
    }

    [Fact]
    public void ApplyPanelCustomization_StoresRecord()
    {
        var svc = new ThemeService();

        var custom = new PanelCustomizationRecord
        {
            EditorBackground = "#1E293B",
            EditorForeground = "#F8FAFC",
            EditorFontSize = 15,
            EditorShowLineNumbers = false
        };

        svc.ApplyPanelCustomization(custom);

        Assert.Equal("#1E293B", svc.CurrentPanelCustomization.EditorBackground);
        Assert.Equal(15, svc.CurrentPanelCustomization.EditorFontSize);
        Assert.False(svc.CurrentPanelCustomization.EditorShowLineNumbers);
    }

    [Fact]
    public void ApplyAndResetTableCustomization_UpdatesRecord()
    {
        var svc = new ThemeService();

        var custom = new TableCustomizationRecord
        {
            UiModel = "CompactData",
            RowHeight = 28,
            HeaderHeight = 32,
            GutterWidth = 64,
            FontSize = 12,
            ShowGridLines = false,
            ShowAlternatingRowColors = false,
            ShowFormulaBar = false,
            StripingMode = "Columns",
            GridLinesMode = "Horizontal"
        };

        svc.ApplyTableCustomization(custom);
        Assert.Equal("CompactData", svc.CurrentTableCustomization.UiModel);
        Assert.Equal(28, svc.CurrentTableCustomization.RowHeight);

        svc.ResetTableCustomization();
        Assert.Equal("ExcelClassic", svc.CurrentTableCustomization.UiModel);
        Assert.Equal(20, svc.CurrentTableCustomization.RowHeight);
        Assert.True(svc.CurrentTableCustomization.ShowGridLines);
    }
}
