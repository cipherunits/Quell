using Quell.Models;
using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class OtherModalViewModelsTests
{
    [Fact]
    public void UpdateModalViewModel_ApplyReleaseStepsAndDismiss_WorkCorrectly()
    {
        var vm = new UpdateModalViewModel();
        Assert.True(vm.IsStep1Available);

        vm.ApplyRelease(new UpdateReleaseModel
        {
            TagName = "v2.4.0",
            Name = "Quell 2.4",
            Body = "Release notes",
            HtmlUrl = "https://github.com/cipherunits/Quell/releases/tag/v2.4.0",
            PublishedAt = "2026-12-01",
            IsNewer = true
        });

        Assert.True(vm.IsUpdateAvailable);
        Assert.Equal("v2.4.0", vm.LatestVersion);
        Assert.Equal("Quell 2.4.0 is available", vm.ReleaseTitle);

        vm.OpenCommand.Execute(null);
        Assert.True(vm.IsOpen);

        vm.RunInBackgroundCommand.Execute(null);
        Assert.False(vm.IsOpen);

        vm.UpdateStep = 2;
        Assert.True(vm.IsStep2Downloading);
        vm.CancelDownloadCommand.Execute(null);
        Assert.True(vm.IsStep1Available);

        vm.DismissCommand.Execute(null);
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void ConnectDatabaseModalViewModel_BuildCurrentConfigAndEngineSwitching_WorkCorrectly()
    {
        var vm = new ConnectDatabaseModalViewModel();

        Assert.Equal(4, vm.EngineOptions.Count);
        Assert.True(vm.IsServerBased);
        Assert.False(vm.IsFileBased);

        vm.TogglePasswordVisibilityCommand.Execute(null);
        Assert.True(vm.IsPasswordRevealed);
        Assert.False(vm.IsPasswordHidden);

        vm.SelectEngineCommand.Execute(DatabaseType.PostgreSQL);
        Assert.Equal(5432, vm.Port);
        Assert.Equal("postgres", vm.Database);
        vm.Server = "pg.host";
        vm.Username = "alice";
        vm.Password = "secret";

        var pgCfg = vm.BuildCurrentConfig();
        Assert.Equal(DatabaseType.PostgreSQL, pgCfg.DatabaseType);
        Assert.Equal("pg.host", pgCfg.Server);
        Assert.Equal(5432, pgCfg.Port);

        vm.SelectEngineCommand.Execute(DatabaseType.SQLite);
        Assert.True(vm.IsFileBased);
        vm.UseInMemorySqliteCommand.Execute(null);
        var memCfg = vm.BuildCurrentConfig();
        Assert.Equal(":memory:", memCfg.FilePath);

        vm.OpenForEdit(new ConnectionRecord
        {
            Id = 12,
            DatabaseType = DatabaseType.MySQL,
            Server = "mysql.local",
            Port = 3307,
            DatabaseName = "shop",
            Username = "root"
        });
        Assert.True(vm.IsOpen);
        Assert.True(vm.IsEditMode);
        Assert.Equal(DatabaseType.MySQL, vm.SelectedDatabaseType);
        Assert.Equal("mysql.local", vm.Server);

        vm.CloseCommand.Execute(null);
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public async Task UserManagementModalViewModel_PresetsTabsValidationAndSqlPreview_WorkCorrectly()
    {
        var vm = new UserManagementModalViewModel();
        vm.SelectedConnection = new ConnectionSessionOption
        {
            Key = "k1",
            DisplayName = "Sales",
            DatabaseType = DatabaseType.PostgreSQL,
            Server = "localhost",
            Database = "sales"
        };

        vm.SelectEditorTabCommand.Execute("Permissions");
        Assert.True(vm.IsPermissionsTab);
        vm.SelectMobilePaneCommand.Execute("Users");
        Assert.True(vm.IsMobileUsersPane);

        vm.StartNewUserCommand.Execute(null);
        Assert.False(vm.IsEditMode);

        vm.Username = "dev_alice";
        vm.Password = "Pass!123";
        vm.ConfirmPassword = "Pass!123";
        vm.SelectPresetCommand.Execute("ReadWrite");
        Assert.True(vm.IsReadWritePreset);
        Assert.True(vm.AllowSelect);
        Assert.True(vm.AllowInsert);
        Assert.True(vm.AllowUpdate);

        vm.RebuildSqlPreview();
        Assert.Contains("dev_alice", vm.GeneratedSqlPreview);

        // Changing individual privilege switches to Custom
        vm.AllowDrop = true;
        Assert.True(vm.IsCustomPreset);

        // Password mismatch validation
        vm.ConfirmPassword = "DifferentPassword";
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.False(vm.IsStatusOk);

        // Editor callback
        string? sentSql = null;
        vm.OpenSqlInEditorCallback = (_, sql) => sentSql = sql;
        vm.OpenSqlInEditorCommand.Execute(null);
        Assert.Equal(vm.GeneratedSqlPreview, sentSql);

        vm.SelectScopeModeCommand.Execute("SpecificTables");
        Assert.True(vm.IsSpecificTablesScope);
        vm.SetHostPresetCommand.Execute("localhost");
        Assert.Equal("localhost", vm.Host);

        vm.CloseCommand.Execute(null);
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void SettingsModalViewModel_CategoriesColorMakerClampingShortcutsAndPresets_WorkCorrectly()
    {
        var vm = new SettingsModalViewModel();

        vm.SelectCategoryCommand.Execute("Shortcuts");
        Assert.True(vm.IsShortcutsCategory);

        vm.SelectThemeCommand.Execute("Dark");
        Assert.True(vm.IsDarkTheme);
        vm.SelectKeywordColorCommand.Execute("Cyan");
        Assert.True(vm.IsCyanKeyword);

        vm.SetColorMakerHexCommand.Execute("#FFFFFF");
        Assert.Equal((byte)255, vm.ColorMakerR);
        Assert.Equal((byte)255, vm.ColorMakerG);
        Assert.Equal((byte)255, vm.ColorMakerB);
        Assert.True(vm.ColorMakerIsDarkText);

        vm.SetColorMakerHexCommand.Execute("#000000");
        Assert.False(vm.ColorMakerIsDarkText);

        vm.ColorMakerSelectedTarget = vm.ColorMakerTargets[0];
        vm.ApplyColorMakerToTargetCommand.Execute(null);

        for (var i = 0; i < 30; i++)
            vm.IncreaseFontSizeCommand.Execute(null);
        Assert.Equal(24, vm.EditorFontSize);

        for (var i = 0; i < 30; i++)
            vm.DecreaseFontSizeCommand.Execute(null);
        Assert.Equal(9, vm.EditorFontSize);

        vm.SetTableRowHeightCommand.Execute(999d);
        Assert.Equal(50, vm.TableRowHeight);
        vm.SetTableRowHeightCommand.Execute(1d);
        Assert.Equal(18, vm.TableRowHeight);

        vm.SetTableHeaderHeightCommand.Execute(999d);
        Assert.Equal(45, vm.TableHeaderHeight);
        vm.SetTableGutterWidthCommand.Execute(999d);
        Assert.Equal(90, vm.TableGutterWidth);
        vm.SetTableCellFontSizeCommand.Execute(999d);
        Assert.Equal(18, vm.TableCellFontSize);

        vm.ApplyPanelBundleCommand.Execute("midnight");
        vm.ApplyPanelBundleCommand.Execute("default");
        vm.ApplyTableUiModelCommand.Execute("excelmodern");
        Assert.True(vm.IsExcelModernModel);
        vm.ApplyTablePresetCommand.Execute("compact");
        vm.ResetTableCustomizationCommand.Execute(null);
        Assert.True(vm.IsExcelClassicModel);

        var sc = new ShortcutItem { Id = "Test", Name = "Run", Category = "Query", DefaultGesture = "F5", CurrentGesture = "F5" };
        vm.Shortcuts.Add(sc);
        vm.ShortcutSearchFilter = "Run";
        Assert.Single(vm.FilteredShortcuts);

        vm.StartEditShortcutCommand.Execute(sc);
        Assert.True(sc.IsEditing);
        sc.EditingGesture = "Ctrl+Enter";
        vm.ApplyEditShortcutCommand.Execute(sc);
        Assert.Equal("Ctrl+Enter", sc.CurrentGesture);
        Assert.False(sc.IsEditing);

        vm.ResetShortcutCommand.Execute(sc);
        Assert.Equal("F5", sc.CurrentGesture);

        vm.SelectRenderingModeCommand.Execute("CPU");
        Assert.True(vm.IsCpuRenderingMode);
    }
}
