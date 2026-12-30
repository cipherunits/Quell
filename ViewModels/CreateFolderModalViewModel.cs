using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Quell.Services;

namespace Quell.ViewModels;

public partial class CreateFolderModalViewModel : ViewModelBase
{
    private string _suggestedStartDirectory = string.Empty;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsQueryFolder))]
    [NotifyPropertyChangedFor(nameof(ModalTitle))]
    [NotifyPropertyChangedFor(nameof(ModalSubtitle))]
    private WorkspaceFolderKind _folderKind = WorkspaceFolderKind.SavedQueries;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DerivedFolderName))]
    [NotifyPropertyChangedFor(nameof(HasSelectedFolder))]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    private string _selectedDirectoryPath = string.Empty;

    [ObservableProperty]
    private bool _importExistingSqlFiles = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    private string _validationError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    private bool _isSubmitting;

    public bool IsQueryFolder => FolderKind == WorkspaceFolderKind.SavedQueries;

    public string ModalTitle => IsQueryFolder
        ? "Add Query Folder"
        : "Add Database Folder";

    public string ModalSubtitle => IsQueryFolder
        ? "Select an existing folder on your computer to link and store SQL query files"
        : "Select an existing folder on your computer to organize your database files";

    public string DerivedFolderName => WorkspaceFolderFileService.GetFolderDisplayName(SelectedDirectoryPath);

    public bool HasSelectedFolder => !string.IsNullOrWhiteSpace(SelectedDirectoryPath);

    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationError);

    public bool CanConfirm =>
        !IsSubmitting &&
        !string.IsNullOrWhiteSpace(SelectedDirectoryPath);

    public Func<WorkspaceFolderKind, string, string, bool, Task<(bool Success, string ErrorMessage)>>? CreateFolderCallback { get; set; }

    public Action<string, string>? FolderCreatedCallback { get; set; }

    partial void OnSelectedDirectoryPathChanged(string value)
    {
        if (HasValidationError)
        {
            ValidationError = string.Empty;
        }
    }

    public void Open(
        WorkspaceFolderKind kind,
        string suggestedStartDirectory,
        Action<string, string>? onSelected = null)
    {
        FolderKind = kind;
        SelectedDirectoryPath = string.Empty;
        _suggestedStartDirectory = suggestedStartDirectory?.Trim() ?? string.Empty;
        ImportExistingSqlFiles = true;
        ValidationError = string.Empty;
        IsSubmitting = false;
        FolderCreatedCallback = onSelected;
        IsOpen = true;
    }

    [RelayCommand]
    public async Task BrowseLocationAsync(TopLevel? topLevel)
    {
        if (topLevel?.StorageProvider == null) return;

        try
        {
            IStorageFolder? startFolder = null;
            string preferredStart = !string.IsNullOrWhiteSpace(SelectedDirectoryPath) && Directory.Exists(SelectedDirectoryPath)
                ? SelectedDirectoryPath
                : (!string.IsNullOrWhiteSpace(_suggestedStartDirectory) && Directory.Exists(_suggestedStartDirectory)
                    ? _suggestedStartDirectory
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));

            if (!string.IsNullOrWhiteSpace(preferredStart) && Directory.Exists(preferredStart))
            {
                try
                {
                    startFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(preferredStart);
                }
                catch
                {
                    startFolder = null;
                }
            }

            var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select Existing Folder",
                AllowMultiple = false,
                SuggestedStartLocation = startFolder
            });

            if (folders != null && folders.Count > 0)
            {
                string? localPath = folders[0].TryGetLocalPath();
                if (!string.IsNullOrWhiteSpace(localPath))
                {
                    SelectedDirectoryPath = localPath;
                }
            }
        }
        catch (Exception ex)
        {
            ValidationError = $"Could not open folder picker: {ex.Message}";
        }
    }

    [RelayCommand]
    public async Task ConfirmAsync()
    {
        if (IsSubmitting) return;

        string rawPath = SelectedDirectoryPath?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            ValidationError = "Please select an existing folder.";
            return;
        }

        string normalizedPath;
        try
        {
            normalizedPath = Path.GetFullPath(rawPath);
        }
        catch (Exception ex)
        {
            ValidationError = $"Invalid folder path: {ex.Message}";
            return;
        }

        if (!Directory.Exists(normalizedPath))
        {
            ValidationError = "The selected folder does not exist. Please choose an existing folder.";
            return;
        }

        string derivedName = WorkspaceFolderFileService.GetFolderDisplayName(normalizedPath);
        if (string.IsNullOrWhiteSpace(derivedName))
        {
            ValidationError = "Could not determine a name from the selected folder path.";
            return;
        }

        IsSubmitting = true;
        ValidationError = string.Empty;

        try
        {
            if (CreateFolderCallback != null)
            {
                var result = await CreateFolderCallback.Invoke(
                    FolderKind,
                    derivedName,
                    normalizedPath,
                    ImportExistingSqlFiles);

                if (!result.Success)
                {
                    ValidationError = string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? "Failed to add folder."
                        : result.ErrorMessage;
                    return;
                }
            }

            var callback = FolderCreatedCallback;
            FolderCreatedCallback = null;
            IsOpen = false;
            callback?.Invoke(derivedName, normalizedPath);
        }
        catch (Exception ex)
        {
            ValidationError = $"Failed to add folder: {ex.Message}";
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    public void Cancel()
    {
        ValidationError = string.Empty;
        FolderCreatedCallback = null;
        IsOpen = false;
    }
}
