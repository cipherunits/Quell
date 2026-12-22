using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

public class EditorViewModelTests
{
    [Fact]
    public void EditorTabItem_DocumentAndText_StaySynchronized()
    {
        var tab = new EditorTabItem("Query.sql", "SELECT 1;");

        Assert.Equal("Query.sql", tab.Title);
        Assert.Equal("SELECT 1;", tab.Text);
        Assert.Equal("SELECT 1;", tab.Document.Text);

        tab.SelectedText = "1";
        tab.Text = "SELECT 2;";

        Assert.Equal("SELECT 2;", tab.Document.Text);
        Assert.Equal(string.Empty, tab.SelectedText);
    }

    [Fact]
    public void EditorViewModel_InitializesWithTwoTabsAndSelectsFirst()
    {
        var vm = new EditorViewModel();

        Assert.Equal(2, vm.Tabs.Count);
        Assert.Same(vm.Tabs[0], vm.SelectedTab);
        Assert.True(vm.Tabs[0].IsActive);
        Assert.False(vm.Tabs[1].IsActive);
    }

    [Fact]
    public void SelectTab_AndAddTab_ManageActiveTabFlags()
    {
        var vm = new EditorViewModel();
        var second = vm.Tabs[1];

        vm.SelectTabCommand.Execute(second);
        Assert.Same(second, vm.SelectedTab);
        Assert.False(vm.Tabs[0].IsActive);
        Assert.True(second.IsActive);

        vm.AddTabCommand.Execute(null);
        Assert.Equal(3, vm.Tabs.Count);
        Assert.Same(vm.Tabs[2], vm.SelectedTab);
        Assert.True(vm.Tabs[2].IsActive);
        Assert.False(second.IsActive);
    }

    [Fact]
    public void CloseTab_CloseOtherTabs_AndCloseAllTabs_AlwaysKeepValidSelection()
    {
        var vm = new EditorViewModel();
        vm.AddTabCommand.Execute(null);
        var tab1 = vm.Tabs[0];
        var tab2 = vm.Tabs[1];
        var tab3 = vm.Tabs[2];

        vm.CloseTabCommand.Execute(tab2);
        Assert.Equal(2, vm.Tabs.Count);
        Assert.DoesNotContain(tab2, vm.Tabs);

        vm.CloseOtherTabsCommand.Execute(tab3);
        Assert.Single(vm.Tabs);
        Assert.Same(tab3, vm.SelectedTab);

        vm.CloseTabCommand.Execute(tab3);
        Assert.Single(vm.Tabs);
        Assert.NotNull(vm.SelectedTab);

        vm.AddTabCommand.Execute(null);
        vm.AddTabCommand.Execute(null);
        vm.CloseAllTabsCommand.Execute(null);
        Assert.Single(vm.Tabs);
        Assert.NotNull(vm.SelectedTab);
    }

    [Fact]
    public void GetQueryToExecute_FollowsExactPriorityOrder()
    {
        var vm = new EditorViewModel();
        vm.SelectedTab!.Text = "SELECT * FROM FullTab;";
        vm.SelectedTab.SelectedText = "SELECT * FROM SelectedProp;";
        vm.GetActiveSelection = () => "SELECT * FROM LiveEditorSelection;";

        Assert.Equal("SELECT * FROM LiveEditorSelection;", vm.GetQueryToExecute());

        vm.GetActiveSelection = () => "   ";
        Assert.Equal("SELECT * FROM SelectedProp;", vm.GetQueryToExecute());

        vm.SelectedTab.SelectedText = "";
        Assert.Equal("SELECT * FROM FullTab;", vm.GetQueryToExecute());

        vm.SelectedTab.Text = "   ";
        Assert.Equal("SELECT * FROM dbo.Users;", vm.GetQueryToExecute());
    }
}
