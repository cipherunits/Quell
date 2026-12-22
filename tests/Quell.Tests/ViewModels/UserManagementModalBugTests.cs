using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class UserManagementModalBugTests
{
    [Fact]
    public void EditMode_ProtectsHostAndAccountKind_AndMySqlRejectsRoleOnly()
    {
        var vm = new UserManagementModalViewModel
        {
            SelectedConnection = new ConnectionSessionOption
            {
                Key = "pg-1",
                DisplayName = "App",
                DatabaseType = DatabaseType.PostgreSQL,
                Database = "app"
            }
        };

        vm.IsEditMode = true;
        vm.Host = "%";
        vm.AccountKind = DatabaseAccountKind.UserWithLogin;

        vm.SetHostPresetCommand.Execute("localhost");
        Assert.Equal("%", vm.Host);

        vm.SelectAccountKindCommand.Execute("RoleOnly");
        Assert.Equal(DatabaseAccountKind.UserWithLogin, vm.AccountKind);

        // In create mode on MySQL (which does not support RoleOnly), RoleOnly must still be rejected
        vm.IsEditMode = false;
        vm.SelectedConnection = new ConnectionSessionOption
        {
            Key = "my-1",
            DisplayName = "Shop",
            DatabaseType = DatabaseType.MySQL,
            Database = "shop"
        };
        vm.SelectAccountKindCommand.Execute("RoleOnly");
        Assert.Equal(DatabaseAccountKind.UserWithLogin, vm.AccountKind);
    }

    [Fact]
    public void SelectPreset_Custom_PreservesPreviouslySelectedEngineRoles()
    {
        var vm = new UserManagementModalViewModel();
        vm.EngineRoleOptions.Add(new SelectableEngineRoleOption { Name = "db_datareader", IsSelected = true });
        vm.EngineRoleOptions.Add(new SelectableEngineRoleOption { Name = "db_datawriter", IsSelected = true });

        vm.SelectPresetCommand.Execute("Custom");

        Assert.True(vm.EngineRoleOptions[0].IsSelected);
        Assert.True(vm.EngineRoleOptions[1].IsSelected);
    }

    [Fact]
    public void SelectedConnection_ClearedToNull_ClearsStaleListsAndResetsPreview()
    {
        var vm = new UserManagementModalViewModel
        {
            SelectedConnection = new ConnectionSessionOption
            {
                Key = "ms-1",
                DisplayName = "Sales",
                DatabaseType = DatabaseType.MSSQL,
                Database = "Sales"
            }
        };

        vm.AllPrincipals.Add(new DatabasePrincipalInfo { Name = "alice" });
        vm.FilteredPrincipals.Add(new DatabasePrincipalInfo { Name = "alice" });
        vm.TargetDatabases.Add(new SelectableDatabaseOption { Name = "Sales", IsSelected = true });
        vm.AllTablePrivileges.Add(new TablePrivilegeItemViewModel { TableName = "dbo.Users", Select = true });
        vm.FilteredTablePrivileges.Add(vm.AllTablePrivileges[0]);

        vm.SelectedConnection = null;

        Assert.Empty(vm.AllPrincipals);
        Assert.Empty(vm.FilteredPrincipals);
        Assert.Empty(vm.TargetDatabases);
        Assert.Empty(vm.AllTablePrivileges);
        Assert.Empty(vm.FilteredTablePrivileges);
        Assert.Contains("Connect to a database server", vm.GeneratedSqlPreview);
    }

    [Fact]
    public async Task RequestDeletePrincipal_ConnectionSwitchedOrClearedBeforeConfirm_DoesNotCrash()
    {
        var vm = new UserManagementModalViewModel
        {
            SelectedConnection = new ConnectionSessionOption
            {
                Key = "missing-session-a",
                DisplayName = "ServerA",
                DatabaseType = DatabaseType.PostgreSQL,
                Database = "db_a"
            }
        };

        Action? capturedConfirm = null;
        vm.RequestConfirmationCallback = (_, _, _, onConfirm) => capturedConfirm = onConfirm;

        vm.RequestDeletePrincipalCommand.Execute(new DatabasePrincipalInfo { Name = "victim" });
        Assert.NotNull(capturedConfirm);

        // User clears or switches connection before clicking Confirm
        vm.SelectedConnection = null;

        // Invoking confirmation MUST NOT throw NullReferenceException on SelectedConnection.Key
        capturedConfirm!.Invoke();
        await Task.Delay(120);

        Assert.False(vm.IsExecuting);
        Assert.Equal(false, vm.IsStatusOk);
    }

    [Fact]
    public async Task ApplyAsync_WhenSessionClosed_HandlesFailureCleanlyWithoutStickingIsExecuting()
    {
        var vm = new UserManagementModalViewModel
        {
            SelectedConnection = new ConnectionSessionOption
            {
                Key = "closed-session-key",
                DisplayName = "Sales",
                DatabaseType = DatabaseType.MSSQL,
                Database = "Sales"
            },
            Username = "new_user",
            Password = "Strong!Password1",
            ConfirmPassword = "Strong!Password1"
        };

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.False(vm.IsExecuting);
        Assert.Equal(false, vm.IsStatusOk);
        Assert.False(string.IsNullOrWhiteSpace(vm.StatusMessage));
    }
}
