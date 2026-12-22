using Quell.Models;
using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Models;

public class ModelsTests
{
    [Fact]
    public void PropertyItem_DefaultsAndMutation_WorkCorrectly()
    {
        var item = new PropertyItem();

        Assert.Equal("General", item.Category);
        Assert.Equal(string.Empty, item.Name);
        Assert.Equal(string.Empty, item.Value);
        Assert.Null(item.Description);

        item.Category = "Connection";
        item.Name = "Timeout";
        item.Value = "30";
        item.Description = "Seconds before abort";

        Assert.Equal("Connection", item.Category);
        Assert.Equal("Timeout", item.Name);
        Assert.Equal("30", item.Value);
        Assert.Equal("Seconds before abort", item.Description);
    }

    [Fact]
    public void TableColumnItem_DefaultsAndMutation_WorkCorrectly()
    {
        var col = new TableColumnItem();

        Assert.Equal(0, col.Ordinal);
        Assert.Equal(string.Empty, col.Name);
        Assert.Equal("VARCHAR", col.DataType);
        Assert.Null(col.MaxLength);
        Assert.True(col.IsNullable);
        Assert.False(col.IsPrimaryKey);
        Assert.False(col.IsForeignKey);
        Assert.Null(col.DefaultValue);
        Assert.Null(col.Description);

        col.Ordinal = 1;
        col.Name = "UserId";
        col.DataType = "INT";
        col.MaxLength = 4;
        col.IsNullable = false;
        col.IsPrimaryKey = true;
        col.IsForeignKey = false;
        col.DefaultValue = "0";
        col.Description = "Primary identifier";

        Assert.Equal(1, col.Ordinal);
        Assert.Equal("UserId", col.Name);
        Assert.Equal("INT", col.DataType);
        Assert.Equal(4, col.MaxLength);
        Assert.False(col.IsNullable);
        Assert.True(col.IsPrimaryKey);
        Assert.Equal("0", col.DefaultValue);
        Assert.Equal("Primary identifier", col.Description);
    }

    [Fact]
    public void ShellProfile_DefaultsMenuTitleAndToString_WorkCorrectly()
    {
        var profile = new ShellProfile();

        Assert.Equal(string.Empty, profile.Id);
        Assert.Equal(string.Empty, profile.DisplayName);
        Assert.Equal(string.Empty, profile.ExecutablePath);
        Assert.Equal(string.Empty, profile.Arguments);
        Assert.Equal("Terminal", profile.IconKey);
        Assert.False(profile.IsDatabaseCli);
        Assert.Null(profile.DatabaseType);
        Assert.False(profile.IsDefault);

        profile.DisplayName = "PowerShell 7";
        profile.IsDatabaseCli = false;
        profile.DatabaseType = DatabaseType.PostgreSQL;

        Assert.Equal("PowerShell 7", profile.MenuTitle);
        Assert.Equal("PowerShell 7", profile.ToString());

        profile.IsDefault = true;
        Assert.Equal("PowerShell 7 (Default)", profile.MenuTitle);
    }

    [Fact]
    public void TerminalSettingsModel_HasExpectedDefaults()
    {
        var settings = new TerminalSettingsModel();

        Assert.Equal("default", settings.DefaultShellId);
        Assert.Equal("Cascadia Mono, Consolas, Courier New, monospace", settings.FontFamily);
        Assert.Equal(13.0, settings.FontSize);
        Assert.Equal("Block", settings.CursorStyle);
        Assert.True(settings.CursorBlink);
        Assert.Equal(5000, settings.MaxScrollback);
        Assert.Equal(string.Empty, settings.PsqlPath);
        Assert.Equal(string.Empty, settings.MySqlPath);
        Assert.Equal(string.Empty, settings.SqlitePath);
        Assert.Equal(string.Empty, settings.SqlCmdPath);
    }

    [Fact]
    public void CliLaunchInfo_InitializesCollectionsNonNull()
    {
        var info = new CliLaunchInfo();

        Assert.False(info.IsAvailable);
        Assert.Equal(string.Empty, info.ExecutablePath);
        Assert.NotNull(info.Arguments);
        Assert.Empty(info.Arguments);
        Assert.NotNull(info.EnvironmentVariables);
        Assert.Empty(info.EnvironmentVariables);
        Assert.Equal(string.Empty, info.MissingToolName);
        Assert.Equal(string.Empty, info.DownloadUrl);
        Assert.Equal(string.Empty, info.Instructions);
    }

    [Fact]
    public void UpdateReleaseModel_DefaultsAndMutation_WorkCorrectly()
    {
        var model = new UpdateReleaseModel();

        Assert.Equal(string.Empty, model.TagName);
        Assert.Equal(string.Empty, model.Name);
        Assert.Equal(string.Empty, model.Body);
        Assert.Equal(string.Empty, model.HtmlUrl);
        Assert.Equal(string.Empty, model.PublishedAt);
        Assert.Null(model.ParsedVersion);
        Assert.False(model.IsNewer);

        model.TagName = "v1.2.3";
        model.ParsedVersion = new Version(1, 2, 3);
        model.IsNewer = true;

        Assert.Equal("v1.2.3", model.TagName);
        Assert.Equal(new Version(1, 2, 3), model.ParsedVersion);
        Assert.True(model.IsNewer);
    }
}
