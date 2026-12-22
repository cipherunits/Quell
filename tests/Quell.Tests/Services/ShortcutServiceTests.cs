using Avalonia.Input;
using Quell.Services;

namespace Quell.Tests.Services;

[Collection("GlobalState")]
public class ShortcutServiceTests
{
    private static KeyEventArgs MakeKeyEvent(Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        new() { Key = key, KeyModifiers = modifiers };

    [Fact]
    public void ShortcutActions_AndDefaultDefinitions_AreConsistentAndUnique()
    {
        var defaults = ShortcutService.DefaultDefinitions;

        Assert.NotEmpty(defaults);
        var uniqueIds = defaults.Select(d => d.Id).Distinct(StringComparer.Ordinal).ToList();
        Assert.Equal(defaults.Count, uniqueIds.Count);
        Assert.Contains(defaults, d => d.Id == ShortcutActions.RunQuery);
        Assert.Contains(defaults, d => d.Id == ShortcutActions.ToggleSidebar);
        Assert.Contains(defaults, d => d.Id == ShortcutActions.ImportData);
    }

    [Fact]
    public void ShortcutItem_IsModifiedAndKeyTokens_UpdateWithCurrentGesture()
    {
        var item = new ShortcutItem
        {
            Id = "Test",
            DefaultGesture = "Ctrl+S",
            CurrentGesture = "Ctrl+S"
        };

        Assert.False(item.IsModified);
        Assert.Equal(["Ctrl", "S"], item.KeyTokens);

        var changedProps = new List<string?>();
        item.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        item.CurrentGesture = "Ctrl+Shift+S";

        Assert.True(item.IsModified);
        Assert.Equal(["Ctrl", "Shift", "S"], item.KeyTokens);
        Assert.Contains(nameof(ShortcutItem.IsModified), changedProps);
        Assert.Contains(nameof(ShortcutItem.KeyTokens), changedProps);

        item.CurrentGesture = "ctrl+s";
        Assert.False(item.IsModified);
    }

    [Theory]
    [InlineData("F5", Key.F5, true)]
    [InlineData("f11", Key.F11, true)]
    [InlineData("Enter", Key.Enter, true)]
    [InlineData("Return", Key.Enter, true)]
    [InlineData("Esc", Key.Escape, false)]
    [InlineData("Escape", Key.Escape, true)]
    [InlineData("Space", Key.Space, true)]
    [InlineData("Tab", Key.Tab, true)]
    [InlineData(",", Key.OemComma, true)]
    [InlineData("Comma", Key.OemComma, false)]
    [InlineData(".", Key.OemPeriod, true)]
    [InlineData("-", Key.OemMinus, true)]
    [InlineData("-", Key.Subtract, true)]
    [InlineData("+", Key.OemPlus, true)]
    [InlineData("+", Key.Add, true)]
    [InlineData("0", Key.D0, true)]
    [InlineData("0", Key.NumPad0, true)]
    [InlineData("5", Key.D5, true)]
    [InlineData("9", Key.NumPad9, true)]
    [InlineData("A", Key.A, true)]
    [InlineData("z", Key.Z, true)]
    [InlineData("UnknownKeyName", Key.A, false)]
    [InlineData("A", Key.B, false)]
    public void MatchesKey_HandlesAliasesDigitsLettersAndSpecialKeys(string keyStr, Key key, bool expected)
    {
        Assert.Equal(expected, ShortcutService.MatchesKey(keyStr, key));
    }

    [Theory]
    [InlineData("F5", Key.F5, KeyModifiers.None, true)]
    [InlineData("F5", Key.F5, KeyModifiers.Control, false)]
    [InlineData("Ctrl+S", Key.S, KeyModifiers.Control, true)]
    [InlineData("Ctrl+S", Key.S, KeyModifiers.None, false)]
    [InlineData("Control+Shift+E", Key.E, KeyModifiers.Control | KeyModifiers.Shift, true)]
    [InlineData("Ctrl+Alt+B", Key.B, KeyModifiers.Control | KeyModifiers.Alt, true)]
    [InlineData("Ctrl+,", Key.OemComma, KeyModifiers.Control, true)]
    [InlineData("Ctrl+-", Key.OemMinus, KeyModifiers.Control, true)]
    [InlineData("Ctrl+0", Key.D0, KeyModifiers.Control, true)]
    [InlineData("", Key.A, KeyModifiers.None, false)]
    [InlineData("   ", Key.A, KeyModifiers.None, false)]
    public void MatchesGesture_VerifiesModifiersAndKey(string gesture, Key key, KeyModifiers mods, bool expected)
    {
        Assert.Equal(expected, ShortcutService.MatchesGesture(gesture, MakeKeyEvent(key, mods)));
    }

    [Theory]
    [InlineData(Key.F5, KeyModifiers.None, "F5")]
    [InlineData(Key.S, KeyModifiers.Control, "Ctrl+S")]
    [InlineData(Key.E, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+E")]
    [InlineData(Key.B, KeyModifiers.Control | KeyModifiers.Alt, "Ctrl+Alt+B")]
    [InlineData(Key.OemComma, KeyModifiers.Control, "Ctrl+,")]
    [InlineData(Key.OemMinus, KeyModifiers.Control, "Ctrl+-")]
    [InlineData(Key.OemPlus, KeyModifiers.Control, "Ctrl++")]
    [InlineData(Key.D0, KeyModifiers.Control, "Ctrl+0")]
    [InlineData(Key.LeftCtrl, KeyModifiers.Control, "")]
    [InlineData(Key.LeftShift, KeyModifiers.Shift, "")]
    public void KeyEventArgsToGesture_FormatsExpectedGesture(Key key, KeyModifiers mods, string expected)
    {
        Assert.Equal(expected, ShortcutService.KeyEventArgsToGesture(MakeKeyEvent(key, mods)));
    }

    [Fact]
    public async Task InitializeSaveAndReset_PersistsViaDatabaseStorageService()
    {
        await DatabaseStorageService.Instance.InitializeAsync();
        var service = new ShortcutService();
        await service.InitializeAsync();

        var fired = 0;
        service.ShortcutsChanged += (_, _) => fired++;

        try
        {
            Assert.NotEmpty(service.Shortcuts);
            await service.SaveShortcutAsync(ShortcutActions.RunQuery, "Ctrl+Enter");

            Assert.Equal("Ctrl+Enter", service.GetGesture(ShortcutActions.RunQuery));
            Assert.True(service.IsMatch(ShortcutActions.RunQuery, MakeKeyEvent(Key.Enter, KeyModifiers.Control)));
            Assert.False(service.IsMatch(ShortcutActions.RunQuery, MakeKeyEvent(Key.F5)));
            Assert.True(fired >= 1);

            await service.ResetAllToDefaultsAsync();
            Assert.Equal("F5", service.GetGesture(ShortcutActions.RunQuery));
        }
        finally
        {
            await service.ResetAllToDefaultsAsync();
        }
    }

    [Fact]
    public void GetGesture_UnknownAction_ReturnsEmptyString()
    {
        var service = new ShortcutService();
        Assert.Equal(string.Empty, service.GetGesture("NonExistentAction_XYZ"));
        Assert.False(service.IsMatch("NonExistentAction_XYZ", MakeKeyEvent(Key.A)));
    }
}
