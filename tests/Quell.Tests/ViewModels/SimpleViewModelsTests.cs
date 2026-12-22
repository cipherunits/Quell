using Avalonia.Controls;
using Quell;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class SimpleViewModelsTests
{
    [Fact]
    public void SplashScreenViewModel_HasExpectedDefaultsAndUpdates()
    {
        var vm = new SplashScreenViewModel();

        Assert.Equal("Initializing Quell...", vm.StatusText);
        Assert.Equal(0, vm.ProgressValue);
        Assert.Equal("Connecting to local storage engine...", vm.SubStatusText);
        Assert.Equal("v1.0.0 Developer Preview", vm.Version);

        vm.ProgressValue = 75;
        vm.StatusText = "Loading dialects...";
        Assert.Equal(75, vm.ProgressValue);
        Assert.Equal("Loading dialects...", vm.StatusText);
    }

    [Fact]
    public void ConfirmActionModalViewModel_ShowConfirmAndCancel_BehaveCorrectly()
    {
        var vm = new ConfirmActionModalViewModel();
        var confirmed = 0;

        vm.Show("Delete Table", "Drop table?", "Users", isDestructive: true, confirmText: "Drop", onConfirmed: () => confirmed++);

        Assert.True(vm.IsOpen);
        Assert.Equal("Delete Table", vm.Title);
        Assert.Equal("Drop table?", vm.Message);
        Assert.Equal("Users", vm.TargetName);
        Assert.True(vm.IsDestructive);
        Assert.Equal("Drop", vm.ConfirmButtonText);

        vm.ConfirmCommand.Execute(null);
        Assert.False(vm.IsOpen);
        Assert.Equal(1, confirmed);

        vm.Show("Reset", "Reset all?", isDestructive: false);
        vm.CancelCommand.Execute(null);
        Assert.False(vm.IsOpen);
        Assert.Equal(1, confirmed);
    }

    [Fact]
    public void SchemaPropertiesTableViewModel_LoadDemoColumns_PopulatesColumnsAndStatus()
    {
        var vm = new SchemaPropertiesTableViewModel();
        vm.LoadDemoColumns("Users");

        Assert.Equal("Users", vm.TableName);
        Assert.NotEmpty(vm.Columns);
    }

    [Fact]
    public void ViewLocator_MatchAndBuild_HandleViewModelAndMissingTypes()
    {
        var locator = new ViewLocator();

        Assert.True(locator.Match(new SplashScreenViewModel()));
        Assert.False(locator.Match("not a viewmodel"));
        Assert.False(locator.Match(null));

        Assert.Null(locator.Build(null));

        var missing = locator.Build(new ConfirmActionModalViewModel());
        var tb = Assert.IsType<TextBlock>(missing);
        Assert.StartsWith("Not Found: ", tb.Text);
    }

    [Fact]
    public void NavbarViewModel_CommandsAndStatus_WorkCorrectly()
    {
        var vm = new NavbarViewModel();

        Assert.Equal("Quell", vm.Title);
        Assert.NotEmpty(vm.MenuItems);
        Assert.Equal("#10B981", vm.ConnectionDotColor);

        vm.IsConnected = false;
        Assert.Equal("#94A3B8", vm.ConnectionDotColor);

        Assert.False(vm.IsNavMenuOpen);
        vm.ToggleNavMenuCommand.Execute(null);
        Assert.True(vm.IsNavMenuOpen);
        vm.ToggleNavMenuCommand.Execute(null);
        Assert.False(vm.IsNavMenuOpen);

        var updatesRequested = false;
        vm.RequestCheckForUpdates += () => updatesRequested = true;
        vm.CheckForUpdatesCommand.Execute(null);
        Assert.True(updatesRequested);

        vm.UpdateConnectionStatus();
        Assert.NotNull(vm.ConnectionStatusText);
    }
}
