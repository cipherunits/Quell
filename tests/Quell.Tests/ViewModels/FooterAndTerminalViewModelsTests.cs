using Quell.Models;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class FooterAndTerminalViewModelsTests
{
    [Fact]
    public void FooterViewModel_TabSelectionSwitchVisibilityAndClose_WorkCorrectly()
    {
        var vm = new FooterViewModel();
        var terminalActivations = 0;
        vm.TerminalTabActivated += () => terminalActivations++;

        Assert.True(vm.IsVisible);
        Assert.False(vm.IsMaximized);
        Assert.Equal("Results", vm.SelectedTab);
        Assert.True(vm.IsResultsTabSelected);
        Assert.False(vm.IsTerminalTabSelected);
        Assert.Equal(2, vm.TabItems.Count);

        vm.SelectTabCommand.Execute("Terminal");
        Assert.True(vm.IsTerminalTabSelected);
        Assert.Equal(1, terminalActivations);

        vm.SwitchTabCommand.Execute(null);
        Assert.True(vm.IsResultsTabSelected);

        vm.ToggleMaximizeCommand.Execute(null);
        Assert.True(vm.IsMaximized);
        Assert.True(vm.IsVisible);

        vm.ToggleVisibilityCommand.Execute(null);
        Assert.False(vm.IsVisible);
        Assert.False(vm.IsMaximized);

        vm.ToggleVisibilityCommand.Execute(null);
        Assert.True(vm.IsVisible);

        vm.SelectTabCommand.Execute("Results");

        vm.CloseOtherTabsCommand.Execute("Terminal");
        Assert.Single(vm.Tabs);
        Assert.Equal("Terminal", vm.SelectedTab);

        vm.CloseTabCommand.Execute("Terminal");
        Assert.Empty(vm.Tabs);
        Assert.False(vm.IsVisible);
    }

    [Fact]
    public async Task TerminalSessionViewModel_EventsStatusAndCopyCallback_WorkCorrectly()
    {
        var session = new TerminalSessionViewModel
        {
            Title = "PowerShell",
            IconKey = "PowerShell",
            ExecutablePath = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
            WorkingDirectory = @"C:\Projects"
        };

        Assert.Equal("Ready", session.StatusText);
        Assert.Equal("#94A3B8", session.StatusColor);
        Assert.Equal("PowerShell", session.ShellBadge);

        session.IsRunning = true;
        Assert.Equal("Running", session.StatusText);
        Assert.Equal("#10B981", session.StatusColor);

        string? sent = null;
        string? copied = null;
        var cleared = false;
        var killed = false;
        var focused = false;
        var closed = false;
        var restarted = false;

        session.SendTextRequested += t => sent = t;
        session.ClearScreenRequested += () => cleared = true;
        session.KillRequested += () => killed = true;
        session.FocusRequested += () => focused = true;
        session.CloseRequested += _ => closed = true;
        session.RestartRequested += () => restarted = true;
        session.CopyToClipboardRequested += t => { copied = t; return Task.CompletedTask; };

        session.SendText("echo hi");
        session.ClearScreen();
        session.Kill();
        session.Focus();
        session.CloseSessionCommand.Execute(null);
        session.RestartSessionCommand.Execute(null);
        await session.CopyWorkingDirectoryCommand.ExecuteAsync(null);

        Assert.Equal("echo hi", sent);
        Assert.True(cleared);
        Assert.True(killed);
        Assert.True(focused);
        Assert.True(closed);
        Assert.True(restarted);
        Assert.Equal(@"C:\Projects", copied);

        session.IsRunning = false;
        session.ExitCode = 2;
        Assert.Equal("Exited (2)", session.StatusText);
        Assert.Equal("#EF4444", session.StatusColor);
    }

    [Fact]
    public void TerminalViewModel_SessionManagementAndConnectionContext_WorkCorrectly()
    {
        var vm = new TerminalViewModel();
        vm.InitializeShells();

        Assert.NotEmpty(vm.AvailableShells);

        vm.UpdateConnectionContext(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.PostgreSQL,
            Server = "pg.local",
            Port = 5432,
            Database = "analytics"
        });
        Assert.True(vm.HasActiveConnection);
        Assert.Equal("PostgreSQL: analytics", vm.ActiveConnectionBadge);
        Assert.Contains("analytics", vm.ActiveConnectionName);

        vm.UpdateConnectionContext(null);
        Assert.False(vm.HasActiveConnection);
        Assert.Equal(string.Empty, vm.ActiveConnectionName);

        vm.NewSessionCommand.Execute(vm.AvailableShells[0]);
        vm.NewSessionCommand.Execute(vm.AvailableShells[0]);
        Assert.Equal(2, vm.Sessions.Count);

        var first = vm.Sessions[0];
        var second = vm.Sessions[1];
        vm.SelectSessionCommand.Execute(first);
        Assert.Same(first, vm.ActiveSession);

        string? received = null;
        first.SendTextRequested += t => received = t;
        vm.SendTextToActiveTerminal("SELECT 1;");
        Assert.Equal("SELECT 1;" + Environment.NewLine, received);

        vm.ClearActiveBufferCommand.Execute(null);
        Assert.Equal("\u000c", received);

        vm.CloseOtherSessionsCommand.Execute(second);
        Assert.Single(vm.Sessions);
        Assert.Same(second, vm.ActiveSession);

        vm.CloseSessionCommand.Execute(second);
        Assert.Empty(vm.Sessions);
        Assert.Null(vm.ActiveSession);
    }
}
