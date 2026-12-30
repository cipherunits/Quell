using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Quell.ViewModels;

namespace Quell.Components;

public partial class CreateFolderModalComponent : UserControl
{
    private CreateFolderModalViewModel? _currentVm;

    public CreateFolderModalComponent()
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

        _currentVm = DataContext as CreateFolderModalViewModel;
        if (_currentVm != null)
        {
            _currentVm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CreateFolderModalViewModel.IsOpen) && _currentVm?.IsOpen == true)
        {
            Dispatcher.UIThread.Post(() =>
            {
                FolderPathTextBox?.Focus();
                FolderPathTextBox?.SelectAll();
            }, DispatcherPriority.Input);
        }
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is CreateFolderModalViewModel vm && vm.CanConfirm)
        {
            e.Handled = true;
            vm.ConfirmCommand.Execute(null);
        }
    }
}
