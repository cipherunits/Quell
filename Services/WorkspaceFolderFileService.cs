using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Quell.Services;

public enum WorkspaceFolderKind
{
    SavedQueries,
    DatabaseConnections
}

public static class WorkspaceFolderFileService
{
    public const string ConnectionDescriptorExtension = ".quell-conn.json";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static string GetDefaultRootDirectory(WorkspaceFolderKind kind)
    {
        string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(baseDir))
        {
            baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }
        if (string.IsNullOrWhiteSpace(baseDir))
        {
            baseDir = AppDomain.CurrentDomain.BaseDirectory;
        }

        string subFolder = kind == WorkspaceFolderKind.SavedQueries ? "Queries" : "Databases";
        return Path.Combine(baseDir, "Quell", subFolder);
    }

    public static (bool IsValid, string ErrorMessage) ValidateFolderOrFileName(string? rawName, string label)
    {
        string effectiveLabel = string.IsNullOrWhiteSpace(label) ? "Name" : label.Trim();
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return (false, $"{effectiveLabel} cannot be empty.");
        }

        string trimmed = rawName.Trim();
        if (trimmed is "." or "..")
        {
            return (false, $"{effectiveLabel} cannot be '.' or '..'.");
        }

        if (trimmed.Contains('/') || trimmed.Contains('\\'))
        {
            return (false, $"{effectiveLabel} cannot contain path separators ('/' or '\\').");
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        if (trimmed.Any(c => Array.IndexOf(invalidChars, c) >= 0))
        {
            return (false, $"{effectiveLabel} contains invalid file system characters.");
        }

        if (trimmed.EndsWith('.') || trimmed.EndsWith(' '))
        {
            return (false, $"{effectiveLabel} cannot end with a period or space.");
        }

        string baseName = trimmed;
        int dotIndex = trimmed.IndexOf('.');
        if (dotIndex > 0)
        {
            baseName = trimmed[..dotIndex];
        }

        if (WindowsReservedNames.Contains(baseName))
        {
            return (false, $"{effectiveLabel} '{trimmed}' is a reserved system name.");
        }

        return (true, string.Empty);
    }

    public static string SanitizeFileSystemName(string? rawName, string fallback = "item")
    {
        string safeFallback = string.IsNullOrWhiteSpace(fallback) ? "item" : fallback.Trim();
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return safeFallback;
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(rawName.Length);
        foreach (char c in rawName.Trim())
        {
            if (c == '/' || c == '\\' || Array.IndexOf(invalidChars, c) >= 0)
            {
                sb.Append('_');
            }
            else
            {
                sb.Append(c);
            }
        }

        string sanitized = sb.ToString().Trim().TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(sanitized) || sanitized is "." or "..")
        {
            return safeFallback;
        }

        int dotIndex = sanitized.IndexOf('.');
        string baseName = dotIndex > 0 ? sanitized[..dotIndex] : sanitized;
        if (WindowsReservedNames.Contains(baseName))
        {
            sanitized = "_" + sanitized;
        }

        return sanitized;
    }

    public static string StripSqlExtension(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return string.Empty;
        }

        string trimmed = fileName.Trim();
        return trimmed.EndsWith(".sql", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }

    public static string EnsureSqlExtension(string? fileName)
    {
        string stripped = StripSqlExtension(fileName);
        if (string.IsNullOrWhiteSpace(stripped))
        {
            return "query.sql";
        }

        return stripped + ".sql";
    }

    public static string GetFolderDisplayName(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return string.Empty;
        }

        string candidate = directoryPath.Trim();
        try
        {
            candidate = Path.GetFullPath(candidate);
        }
        catch
        {
            // Keep trimmed input if Path.GetFullPath fails on malformed input
        }

        string trimmed = candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            string? root = Path.GetPathRoot(candidate);
            return string.IsNullOrWhiteSpace(root) ? candidate : root;
        }

        string leaf = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(leaf) ? trimmed : leaf;
    }

    public static string ResolveFolderPath(string parentLocation, string folderName)
    {
        string parent = (parentLocation ?? string.Empty).Trim();
        string safeFolder = SanitizeFileSystemName(folderName, "NewFolder");
        if (string.IsNullOrWhiteSpace(parent))
        {
            return safeFolder;
        }

        return Path.Combine(parent, safeFolder);
    }

    public static (bool Success, string NormalizedPath, string ErrorMessage) EnsureDirectoryExists(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return (false, string.Empty, "Directory path cannot be empty.");
        }

        try
        {
            string fullPath = Path.GetFullPath(directoryPath.Trim());
            Directory.CreateDirectory(fullPath);
            return (true, fullPath, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Failed to create directory: {ex.Message}");
        }
    }

    public static async Task<(bool Success, string FilePath, string ErrorMessage)> WriteQueryFileAsync(
        string directoryPath,
        string fileName,
        string sqlContent)
    {
        var dirResult = EnsureDirectoryExists(directoryPath);
        if (!dirResult.Success)
        {
            return (false, string.Empty, dirResult.ErrorMessage);
        }

        try
        {
            string baseName = SanitizeFileSystemName(StripSqlExtension(fileName), "query");
            string fullPath = Path.Combine(dirResult.NormalizedPath, EnsureSqlExtension(baseName));
            await File.WriteAllTextAsync(fullPath, sqlContent ?? string.Empty, Utf8NoBom).ConfigureAwait(false);
            return (true, fullPath, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Failed to write query file: {ex.Message}");
        }
    }

    public static string RenameQueryFile(string? existingFilePath, string newTitle)
    {
        if (string.IsNullOrWhiteSpace(existingFilePath))
        {
            return string.Empty;
        }

        try
        {
            if (!File.Exists(existingFilePath))
            {
                return existingFilePath;
            }

            string? dir = Path.GetDirectoryName(existingFilePath);
            if (string.IsNullOrWhiteSpace(dir))
            {
                return existingFilePath;
            }

            string safeBase = SanitizeFileSystemName(StripSqlExtension(newTitle), "query");
            string newPath = Path.Combine(dir, EnsureSqlExtension(safeBase));

            string existingFull = Path.GetFullPath(existingFilePath);
            string newFull = Path.GetFullPath(newPath);

            if (string.Equals(existingFull, newFull, StringComparison.Ordinal))
            {
                return existingFull;
            }

            // Case-only rename on case-insensitive file systems
            if (string.Equals(existingFull, newFull, StringComparison.OrdinalIgnoreCase))
            {
                string tempPath = Path.Combine(dir, $".quell_tmp_{Guid.NewGuid():N}.sql");
                File.Move(existingFull, tempPath);
                File.Move(tempPath, newFull);
                return newFull;
            }

            if (File.Exists(newFull))
            {
                return existingFull;
            }

            File.Move(existingFull, newFull);
            return newFull;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WorkspaceFolderFileService] RenameQueryFile error: {ex.Message}");
            return existingFilePath;
        }
    }

    public static async Task<string> MoveQueryFileAsync(
        string? existingFilePath,
        string targetDirectoryPath,
        string title,
        string sqlContent)
    {
        if (string.IsNullOrWhiteSpace(targetDirectoryPath))
        {
            return existingFilePath ?? string.Empty;
        }

        var dirResult = EnsureDirectoryExists(targetDirectoryPath);
        if (!dirResult.Success)
        {
            return existingFilePath ?? string.Empty;
        }

        try
        {
            string safeBase = SanitizeFileSystemName(StripSqlExtension(title), "query");
            string existingFull = !string.IsNullOrWhiteSpace(existingFilePath) && File.Exists(existingFilePath)
                ? Path.GetFullPath(existingFilePath)
                : string.Empty;

            string candidate = Path.Combine(dirResult.NormalizedPath, EnsureSqlExtension(safeBase));
            if (!string.IsNullOrEmpty(existingFull) &&
                string.Equals(existingFull, Path.GetFullPath(candidate), StringComparison.OrdinalIgnoreCase))
            {
                return existingFull;
            }

            string destination = GetNonCollidingFilePath(dirResult.NormalizedPath, safeBase, ".sql", existingFull);
            if (!string.IsNullOrEmpty(existingFull))
            {
                File.Move(existingFull, destination);
            }
            else
            {
                await File.WriteAllTextAsync(destination, sqlContent ?? string.Empty, Utf8NoBom).ConfigureAwait(false);
            }

            return destination;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WorkspaceFolderFileService] MoveQueryFileAsync error: {ex.Message}");
            return existingFilePath ?? string.Empty;
        }
    }

    public static async Task<string> ReadQueryFileIfExistsAsync(string? filePath, string fallbackSql)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return fallbackSql ?? string.Empty;
        }

        try
        {
            if (File.Exists(filePath))
            {
                return await File.ReadAllTextAsync(filePath, Utf8NoBom).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WorkspaceFolderFileService] ReadQueryFileIfExistsAsync error: {ex.Message}");
        }

        return fallbackSql ?? string.Empty;
    }

    public static string ReadQueryFileIfExists(string? filePath, string fallbackSql)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return fallbackSql ?? string.Empty;
        }

        try
        {
            if (File.Exists(filePath))
            {
                return File.ReadAllText(filePath, Utf8NoBom);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WorkspaceFolderFileService] ReadQueryFileIfExists error: {ex.Message}");
        }

        return fallbackSql ?? string.Empty;
    }

    public static List<(string Title, string FilePath, string SqlContent)> DiscoverSqlFilesInDirectory(
        string directoryPath,
        int maxFiles = 100,
        long maxBytes = 2 * 1024 * 1024)
    {
        var results = new List<(string Title, string FilePath, string SqlContent)>();
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return results;
        }

        try
        {
            var files = Directory.EnumerateFiles(directoryPath, "*.sql", SearchOption.TopDirectoryOnly)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Take(Math.Max(0, maxFiles));

            foreach (string file in files)
            {
                try
                {
                    var info = new FileInfo(file);
                    if (!info.Exists || info.Length > maxBytes)
                    {
                        continue;
                    }

                    string content = File.ReadAllText(file, Utf8NoBom);
                    string title = StripSqlExtension(info.Name);
                    results.Add((title, info.FullName, content));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[WorkspaceFolderFileService] Skipping SQL file '{file}': {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WorkspaceFolderFileService] DiscoverSqlFilesInDirectory error: {ex.Message}");
        }

        return results;
    }

    public static async Task<(bool Success, string FilePath, string ErrorMessage)> WriteConnectionFileAsync(
        string directoryPath,
        ConnectionRecord connection)
    {
        if (connection == null)
        {
            return (false, string.Empty, "Connection record cannot be null.");
        }

        var dirResult = EnsureDirectoryExists(directoryPath);
        if (!dirResult.Success)
        {
            return (false, string.Empty, dirResult.ErrorMessage);
        }

        try
        {
            string baseName = SanitizeFileSystemName(connection.DisplayTitle, $"connection_{connection.Id}");
            string fullPath = Path.Combine(dirResult.NormalizedPath, baseName + ConnectionDescriptorExtension);

            // Intentionally excludes Password to avoid persisting credentials in plain text on disk.
            var descriptor = new
            {
                connection.Id,
                connection.DisplayTitle,
                DatabaseType = connection.DatabaseType.ToString(),
                connection.Server,
                connection.Port,
                connection.DatabaseName,
                connection.AuthType,
                connection.Username,
                connection.FolderName,
                UpdatedAt = DateTime.UtcNow.ToString("O")
            };

            string json = JsonSerializer.Serialize(descriptor, JsonOptions);
            await File.WriteAllTextAsync(fullPath, json, Utf8NoBom).ConfigureAwait(false);
            return (true, fullPath, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Failed to write connection descriptor file: {ex.Message}");
        }
    }

    public static async Task<string> MoveConnectionFileAsync(
        string? existingFilePath,
        string targetDirectoryPath,
        ConnectionRecord connection)
    {
        if (string.IsNullOrWhiteSpace(targetDirectoryPath))
        {
            TryDeleteConnectionDescriptor(existingFilePath);
            return string.Empty;
        }

        var writeResult = await WriteConnectionFileAsync(targetDirectoryPath, connection).ConfigureAwait(false);
        if (!writeResult.Success)
        {
            return existingFilePath ?? string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(existingFilePath))
        {
            try
            {
                string existingFull = Path.GetFullPath(existingFilePath);
                string newFull = Path.GetFullPath(writeResult.FilePath);
                if (!string.Equals(existingFull, newFull, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteConnectionDescriptor(existingFull);
                }
            }
            catch
            {
                // Ignore comparison/cleanup errors
            }
        }

        return writeResult.FilePath;
    }

    public static void OpenInFileExplorer(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return;
        }

        try
        {
            string fullPath = Path.GetFullPath(directoryPath);
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{fullPath}\"")
                {
                    UseShellExecute = true
                });
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                Process.Start(new ProcessStartInfo("open", $"\"{fullPath}\"")
                {
                    UseShellExecute = true
                });
            }
            else
            {
                Process.Start(new ProcessStartInfo("xdg-open", $"\"{fullPath}\"")
                {
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WorkspaceFolderFileService] OpenInFileExplorer error: {ex.Message}");
        }
    }

    private static string GetNonCollidingFilePath(
        string directoryPath,
        string baseName,
        string extension,
        string existingFullPath)
    {
        string candidate = Path.Combine(directoryPath, baseName + extension);
        if (!File.Exists(candidate) ||
            (!string.IsNullOrEmpty(existingFullPath) &&
             string.Equals(Path.GetFullPath(candidate), existingFullPath, StringComparison.OrdinalIgnoreCase)))
        {
            return candidate;
        }

        for (int i = 2; i < 10_000; i++)
        {
            string numbered = Path.Combine(directoryPath, $"{baseName}_{i}{extension}");
            if (!File.Exists(numbered))
            {
                return numbered;
            }
        }

        return Path.Combine(directoryPath, $"{baseName}_{Guid.NewGuid():N}{extension}");
    }

    private static void TryDeleteConnectionDescriptor(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) ||
            !filePath.EndsWith(ConnectionDescriptorExtension, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WorkspaceFolderFileService] Failed to delete descriptor '{filePath}': {ex.Message}");
        }
    }
}
