using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Quell.Services;

namespace Quell.ViewModels;

public sealed record SaveQueryFolderOption(string DisplayName, string FolderName, string DirectoryPath)
{
    public override string ToString() => DisplayName;
}

public sealed record SaveQueryRequest(
    int? SavedQueryId,
    string FileName,
    string FolderName,
    string DirectoryPath,
    string SqlContent,
    bool IsPinned,
    bool IsForActiveEditorTab);

public partial class SaveQueryModalViewModel : ViewModelBase
{
    public const string NoFolderDisplayName = "(No Folder / Custom Location)";

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullFilePathPreview))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private string _fileName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullFilePathPreview))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private string _directoryPath = string.Empty;

    public ObservableCollection<SaveQueryFolderOption> AvailableFolders { get; } = new();

    [ObservableProperty]
    private SaveQueryFolderOption? _selectedFolderOption;

    [ObservableProperty]
    private bool _isPinned;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    private string _validationError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private bool _isSubmitting;

    public int? EditingSavedQueryId { get; private set; }
    public string SqlContent { get; private set; } = string.Empty;
    public bool IsForActiveEditorTab { get; private set; } = true;

    private bool _suppressFolderDirectorySync;

    public string FullFilePathPreview
    {
        get
        {
            string dir = DirectoryPath?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(dir))
            {
                return string.Empty;
            }

            string baseName = WorkspaceFolderFileService.SanitizeFileSystemName(
                WorkspaceFolderFileService.StripSqlExtension(FileName),
                "query");
            string file = WorkspaceFolderFileService.EnsureSqlExtension(baseName);
            return Path.Combine(dir, file);
        }
    }

    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationError);

    public bool CanSave =>
        !IsSubmitting &&
        !string.IsNullOrWhiteSpace(FileName) &&
        !string.IsNullOrWhiteSpace(DirectoryPath);

    public Func<SaveQueryRequest, Task<(bool Success, string ErrorMessage)>>? SaveQueryCallback { get; set; }

    public Action<Action<string, string>>? RequestNewFolderCallback { get; set; }

    partial void OnFileNameChanged(string value)
    {
        if (HasValidationError)
        {
            ValidationError = string.Empty;
        }
    }

    partial void OnDirectoryPathChanged(string value)
    {
        if (HasValidationError)
        {
            ValidationError = string.Empty;
        }
    }

    partial void OnSelectedFolderOptionChanged(SaveQueryFolderOption? value)
    {
        if (_suppressFolderDirectorySync || value == null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(value.DirectoryPath))
        {
            DirectoryPath = value.DirectoryPath;
        }
    }

    public void Open(
        string sqlContent,
        string suggestedFileName,
        IEnumerable<SavedQueryFolderRecord> folders,
        string defaultDirectory,
        string? preselectedFolderName = null,
        string? existingFilePath = null,
        int? existingSavedQueryId = null,
        bool isPinned = false,
        bool isForActiveEditorTab = true)
    {
        SqlContent = sqlContent ?? string.Empty;
        EditingSavedQueryId = existingSavedQueryId;
        IsPinned = isPinned;
        IsForActiveEditorTab = isForActiveEditorTab;
        ValidationError = string.Empty;
        IsSubmitting = false;

        _suppressFolderDirectorySync = true;
        try
        {
            AvailableFolders.Clear();
            var noneOption = new SaveQueryFolderOption(NoFolderDisplayName, string.Empty, string.Empty);
            AvailableFolders.Add(noneOption);

            if (folders != null)
            {
                foreach (var folder in folders.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                {
                    AvailableFolders.Add(new SaveQueryFolderOption(
                        folder.Name,
                        folder.Name,
                        folder.DirectoryPath ?? string.Empty));
                }
            }

            FileName = WorkspaceFolderFileService.StripSqlExtension(suggestedFileName);

            SaveQueryFolderOption? matchedFolder = null;
            if (!string.IsNullOrWhiteSpace(preselectedFolderName))
            {
                matchedFolder = AvailableFolders.FirstOrDefault(f =>
                    string.Equals(f.FolderName, preselectedFolderName.Trim(), StringComparison.OrdinalIgnoreCase));
            }
            SelectedFolderOption = matchedFolder ?? noneOption;

            string? existingDir = null;
            if (!string.IsNullOrWhiteSpace(existingFilePath))
            {
                try
                {
                    existingDir = Path.GetDirectoryName(existingFilePath);
                }
                catch
                {
                    existingDir = null;
                }
            }

            if (!string.IsNullOrWhiteSpace(existingDir))
            {
                DirectoryPath = existingDir;
            }
            else if (matchedFolder != null && !string.IsNullOrWhiteSpace(matchedFolder.DirectoryPath))
            {
                DirectoryPath = matchedFolder.DirectoryPath;
            }
            else
            {
                DirectoryPath = string.IsNullOrWhiteSpace(defaultDirectory)
                    ? WorkspaceFolderFileService.GetDefaultRootDirectory(WorkspaceFolderKind.SavedQueries)
                    : defaultDirectory.Trim();
            }
        }
        finally
        {
            _suppressFolderDirectorySync = false;
        }

        IsOpen = true;
    }

    public void RefreshFoldersAndSelect(IEnumerable<SavedQueryFolderRecord> folders, string folderNameToSelect)
    {
        _suppressFolderDirectorySync = true;
        try
        {
            AvailableFolders.Clear();
            var noneOption = new SaveQueryFolderOption(NoFolderDisplayName, string.Empty, string.Empty);
            AvailableFolders.Add(noneOption);

            foreach (var folder in folders.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                AvailableFolders.Add(new SaveQueryFolderOption(
                    folder.Name,
                    folder.Name,
                    folder.DirectoryPath ?? string.Empty));
            }

            var target = AvailableFolders.FirstOrDefault(f =>
                string.Equals(f.FolderName, folderNameToSelect?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? noneOption;
            SelectedFolderOption = target;

            if (!string.IsNullOrWhiteSpace(target.DirectoryPath))
            {
                DirectoryPath = target.DirectoryPath;
            }
        }
        finally
        {
            _suppressFolderDirectorySync = false;
        }
    }

    [RelayCommand]
    public async Task BrowseDirectoryAsync(TopLevel? topLevel)
    {
        if (topLevel?.StorageProvider == null) return;

        try
        {
            IStorageFolder? startFolder = null;
            if (!string.IsNullOrWhiteSpace(DirectoryPath) && Directory.Exists(DirectoryPath))
            {
                try
                {
                    startFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(DirectoryPath);
                }
                catch
                {
                    startFolder = null;
                }
            }

            var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select Save Location",
                AllowMultiple = false,
                SuggestedStartLocation = startFolder
            });

            if (folders != null && folders.Count > 0)
            {
                string? localPath = folders[0].TryGetLocalPath();
                if (!string.IsNullOrWhiteSpace(localPath))
                {
                    DirectoryPath = localPath;
                }
            }
        }
        catch (Exception ex)
        {
            ValidationError = $"Could not open folder picker: {ex.Message}";
        }
    }

    [RelayCommand]
    public void NewFolder()
    {
        RequestNewFolderCallback?.Invoke((folderName, directoryPath) =>
        {
            var existing = AvailableFolders.FirstOrDefault(f =>
                string.Equals(f.FolderName, folderName, StringComparison.OrdinalIgnoreCase));
            if (existing == null)
            {
                existing = new SaveQueryFolderOption(folderName, folderName, directoryPath);
                AvailableFolders.Add(existing);
            }

            SelectedFolderOption = existing;
            if (!string.IsNullOrWhiteSpace(directoryPath))
            {
                DirectoryPath = directoryPath;
            }
        });
    }

    [RelayCommand]
    public async Task ConfirmAsync()
    {
        if (IsSubmitting) return;

        string strippedName = WorkspaceFolderFileService.StripSqlExtension(FileName);
        var validation = WorkspaceFolderFileService.ValidateFolderOrFileName(strippedName, "Query file name");
        if (!validation.IsValid)
        {
            ValidationError = validation.ErrorMessage;
            return;
        }

        string trimmedDir = DirectoryPath?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedDir))
        {
            ValidationError = "Please select a save location.";
            return;
        }

        IsSubmitting = true;
        ValidationError = string.Empty;

        try
        {
            var request = new SaveQueryRequest(
                SavedQueryId: EditingSavedQueryId,
                FileName: strippedName.Trim(),
                FolderName: SelectedFolderOption?.FolderName ?? string.Empty,
                DirectoryPath: trimmedDir,
                SqlContent: SqlContent,
                IsPinned: IsPinned,
                IsForActiveEditorTab: IsForActiveEditorTab);

            if (SaveQueryCallback != null)
            {
                var result = await SaveQueryCallback.Invoke(request);
                if (!result.Success)
                {
                    ValidationError = string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? "Failed to save query."
                        : result.ErrorMessage;
                    return;
                }
            }
            else
            {
                var writeResult = await WorkspaceFolderFileService.WriteQueryFileAsync(
                    trimmedDir,
                    strippedName,
                    SqlContent);
                if (!writeResult.Success)
                {
                    ValidationError = writeResult.ErrorMessage;
                    return;
                }
            }

            IsOpen = false;
        }
        catch (Exception ex)
        {
            ValidationError = $"Failed to save query: {ex.Message}";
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
        IsOpen = false;
    }
}
