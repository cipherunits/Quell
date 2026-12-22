using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using Quell.Services;

namespace Quell.Tests.Services;

public class ContextMenuBuilderTests
{
    [Fact]
    public void ContextMenuBuilder_AddsItemsSeparatorsAndSubMenus()
    {
        var clicked = false;
        var cmd = new RelayCommand(() => { });

        var builder = new ContextMenuBuilder()
            .AddItem("Copy", command: cmd, commandParameter: "val", gesture: "Ctrl+C")
            .AddSeparator()
            .AddItem("Run", onClick: () => clicked = true, isEnabled: false, isVisible: true)
            .AddSubMenu("More", sub =>
            {
                sub.AddItem("Hidden", isVisible: false);
                sub.AddItem("Child");
            });

        Assert.Equal(4, builder.Entries.Count);

        var copy = Assert.IsType<ContextMenuItemDescriptor>(builder.Entries[0]);
        Assert.Equal("Copy", copy.Header);
        Assert.Same(cmd, copy.Command);
        Assert.Equal("val", copy.CommandParameter);
        Assert.Equal(KeyGesture.Parse("Ctrl+C"), copy.InputGesture);
        Assert.True(copy.IsEnabled);
        Assert.True(copy.IsVisible);

        Assert.IsType<ContextMenuSeparatorDescriptor>(builder.Entries[1]);

        var run = Assert.IsType<ContextMenuItemDescriptor>(builder.Entries[2]);
        Assert.False(run.IsEnabled);
        run.OnClick?.Invoke();
        Assert.True(clicked);

        var subMenu = Assert.IsType<ContextMenuItemDescriptor>(builder.Entries[3]);
        Assert.Equal("More", subMenu.Header);
        Assert.NotNull(subMenu.Children);
        Assert.Equal(2, subMenu.Children!.Count);
        Assert.False(((ContextMenuItemDescriptor)subMenu.Children[0]).IsVisible);
        Assert.True(((ContextMenuItemDescriptor)subMenu.Children[1]).IsVisible);
    }

    [Fact]
    public void GenericContextMenuBuilder_ResolvesContextSelectors()
    {
        var received = string.Empty;
        var builder = new ContextMenuBuilder<string>("Users");

        builder
            .AddItem(
                "Inspect",
                commandParameterSelector: ctx => ctx.ToUpperInvariant(),
                onClick: ctx => received = ctx,
                isEnabled: ctx => ctx == "Users",
                isVisible: ctx => !string.IsNullOrEmpty(ctx))
            .AddSeparator()
            .AddSubMenu(
                "Actions",
                sub => sub.AddItem("Drop", isEnabled: _ => false),
                isEnabled: ctx => ctx.Length > 0);

        Assert.Equal("Users", builder.Context);
        Assert.Equal(3, builder.Inner.Entries.Count);

        var inspect = Assert.IsType<ContextMenuItemDescriptor>(builder.Inner.Entries[0]);
        Assert.Equal("USERS", inspect.CommandParameter);
        Assert.True(inspect.IsEnabled);
        Assert.True(inspect.IsVisible);
        inspect.OnClick?.Invoke();
        Assert.Equal("Users", received);

        var subMenu = Assert.IsType<ContextMenuItemDescriptor>(builder.Inner.Entries[2]);
        Assert.Single(subMenu.Children!);
        Assert.False(((ContextMenuItemDescriptor)subMenu.Children![0]).IsEnabled);
    }
}
