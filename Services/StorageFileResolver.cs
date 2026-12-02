using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace Quell.Services;

/// <summary>
/// Cross-platform helper for resolving Avalonia IStorageFile handles on Desktop and Android (content:// URIs).
/// </summary>
public static class StorageFileResolver
{
    public static async Task<string> ResolveReadableFilePathAsync(IStorageFile file, string cacheSubfolder)
    {
        string? localPath = file.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath))
        {
            return localPath;
        }

        string appLocal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(appLocal))
        {
            appLocal = Path.GetTempPath();
        }

        string targetDir = Path.Combine(appLocal, "Quell", cacheSubfolder);
        Directory.CreateDirectory(targetDir);

        string safeName = string.IsNullOrWhiteSpace(file.Name) ? $"picked_{Guid.NewGuid():N}" : Path.GetFileName(file.Name);
        string destPath = Path.Combine(targetDir, safeName);

        await using var sourceStream = await file.OpenReadAsync().ConfigureAwait(false);
        await using var destStream = File.Create(destPath);
        await sourceStream.CopyToAsync(destStream).ConfigureAwait(false);
        return destPath;
    }

    public static string ResolveWritableFilePath(IStorageFile file, string defaultFileName)
    {
        string? localPath = file.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(localPath))
        {
            return localPath;
        }

        string appLocal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(appLocal))
        {
            appLocal = Path.GetTempPath();
        }

        string exportDir = Path.Combine(appLocal, "Quell", "Exports");
        Directory.CreateDirectory(exportDir);
        string safeName = string.IsNullOrWhiteSpace(file.Name) ? defaultFileName : Path.GetFileName(file.Name);
        return Path.Combine(exportDir, safeName);
    }
}
