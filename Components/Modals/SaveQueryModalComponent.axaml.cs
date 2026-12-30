using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Quell.ViewModels;

namespace Quell.Components;

public partial class SaveQueryModalComponent : UserControl
{
    private SaveQueryModalViewModel? _currentVm;

    public SaveQueryModalComponent()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, System.EventArgs e)
    {
        if (_currentVm != null)
        {
            _currentVm.PropertyChanged -= OnVmPropertyChanged;
        }

        _currentVm = DataContext as SaveQueryModalViewModel;
        if (_currentVm != null)
        {
            _currentVm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SaveQueryModalViewModel.IsOpen) && _currentVm?.IsOpen == true)
        {
            Dispatcher.UIThread.Post(() =>
            {
                FileNameTextBox?.Focus();
                FileNameTextBox?.SelectAll();
            }, DispatcherPriority.Input);
        }
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is SaveQueryModalViewModel vm && vm.CanSave)
        {
            e.Handled = true;
            vm.ConfirmCommand.Execute(null);
        }
    }
}
