using System.Globalization;
using System.IO;
using DROPZONE.Models;

namespace DROPZONE.Services;

public sealed class FileService : IFileService
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".svg", ".ico", ".tiff", ".raw"
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".mov", ".avi", ".wmv", ".webm", ".m4v", ".flv"
    };

    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md", ".rtf", ".csv", ".json", ".xml"
    };

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso"
    };

    public long GetAvailableFreeSpaceBytes(string? path)
    {
        try
        {
            var probePath = string.IsNullOrWhiteSpace(path)
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : path;

            var root = Path.GetPathRoot(Path.GetFullPath(probePath));
            if (string.IsNullOrEmpty(root))
            {
                return 0;
            }

            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.AvailableFreeSpace : 0;
        }
        catch
        {
            return 0;
        }
    }

    public string GetAvailableSpaceFormatted(string? path)
    {
        var bytes = GetAvailableFreeSpaceBytes(path);
        if (bytes <= 0)
        {
            return "Storage info unavailable";
        }

        return $"{FormatByteSize(bytes)} available";
    }

    public string FormatByteSize(long bytes)
    {
        if (bytes < 0)
        {
            bytes = 0;
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unitIndex = 0;

        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024.0;
            unitIndex++;
        }

        return unitIndex == 0
            ? $"{bytes} B"
            : $"{value.ToString("0.#", CultureInfo.CurrentCulture)} {units[unitIndex]}";
    }

    public string ClassifyFileType(string path, bool isFolder)
    {
        if (isFolder)
        {
            return "Folder";
        }

        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return "PDF";
        }

        if (ImageExtensions.Contains(ext))
        {
            return "Image";
        }

        if (VideoExtensions.Contains(ext))
        {
            return "Video";
        }

        if (DocumentExtensions.Contains(ext))
        {
            return "Document";
        }

        if (ArchiveExtensions.Contains(ext))
        {
            return "Archive";
        }

        return string.IsNullOrEmpty(ext)
            ? "File"
            : ext.TrimStart('.').ToUpperInvariant();
    }

    public IReadOnlyList<QueuedFileItem> InspectPaths(IEnumerable<string> paths)
    {
        var results = new List<QueuedFileItem>();
        foreach (var rawPath in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            if (File.Exists(rawPath))
            {
                var info = new FileInfo(rawPath);
                results.Add(new QueuedFileItem
                {
                    FullPath = info.FullName,
                    Name = info.Name,
                    IsFolder = false,
                    FileType = ClassifyFileType(info.FullName, isFolder: false),
                    SizeBytes = info.Length,
                    FileCount = 1,
                    FormattedSize = FormatByteSize(info.Length)
                });
            }
            else if (Directory.Exists(rawPath))
            {
                var dirInfo = new DirectoryInfo(rawPath);
                long totalSize = 0;
                var fileCount = 0;

                foreach (var file in EnumerateFilesSafe(dirInfo))
                {
                    totalSize += file.Length;
                    fileCount++;
                }

                results.Add(new QueuedFileItem
                {
                    FullPath = dirInfo.FullName,
                    Name = dirInfo.Name,
                    IsFolder = true,
                    FileType = "Folder",
                    SizeBytes = totalSize,
                    FileCount = fileCount,
                    FormattedSize = fileCount == 1
                        ? $"1 file · {FormatByteSize(totalSize)}"
                        : $"{fileCount} files · {FormatByteSize(totalSize)}"
                });
            }
        }

        return results;
    }

    public IReadOnlyList<ExpandedTransferFile> ExpandQueuedItems(IEnumerable<QueuedFileItem> items)
    {
        var expanded = new List<ExpandedTransferFile>();
        var usedRelativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            if (!item.IsFolder)
            {
                if (!File.Exists(item.FullPath))
                {
                    continue;
                }

                var info = new FileInfo(item.FullPath);
                var rel = MakeUniqueRelativePath(SanitizeRelativePath(info.Name), usedRelativePaths);
                expanded.Add(new ExpandedTransferFile(
                    info.FullName,
                    rel,
                    info.Name,
                    ClassifyFileType(info.FullName, false),
                    info.Length));
            }
            else
            {
                if (!Directory.Exists(item.FullPath))
                {
                    continue;
                }

                var rootDir = new DirectoryInfo(item.FullPath);
                var rootPrefix = rootDir.Name;

                foreach (var file in EnumerateFilesSafe(rootDir))
                {
                    var innerRelative = Path.GetRelativePath(rootDir.FullName, file.FullName);
                    var combinedRelative = Path.Combine(rootPrefix, innerRelative);
                    var sanitized = MakeUniqueRelativePath(SanitizeRelativePath(combinedRelative), usedRelativePaths);

                    expanded.Add(new ExpandedTransferFile(
                        file.FullName,
                        sanitized,
                        file.Name,
                        ClassifyFileType(file.FullName, false),
                        file.Length));
                }
            }
        }

        return expanded;
    }

    public string SanitizeRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new InvalidDataException("Relative file path cannot be empty.");
        }

        if (relativePath.Contains('\0'))
        {
            throw new InvalidDataException("Relative file path contains invalid null characters.");
        }

        var normalized = relativePath.Replace('\\', '/').Trim();
        if (normalized.StartsWith('/') || Path.IsPathRooted(normalized) || normalized.Contains(':'))
        {
            throw new InvalidDataException($"Absolute or rooted paths are not allowed: '{relativePath}'.");
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            throw new InvalidDataException("Relative file path contains no valid segments.");
        }

        var invalidFileChars = Path.GetInvalidFileNameChars();
        var cleanSegments = new List<string>(segments.Length);

        foreach (var segment in segments)
        {
            if (segment is "." or "..")
            {
                throw new InvalidDataException($"Directory traversal segment '{segment}' is not allowed.");
            }

            var cleaned = new string(segment.Select(ch => invalidFileChars.Contains(ch) ? '_' : ch).ToArray()).Trim();
            if (string.IsNullOrEmpty(cleaned) || cleaned is "." or "..")
            {
                throw new InvalidDataException($"Invalid path segment '{segment}'.");
            }

            cleanSegments.Add(cleaned);
        }

        return string.Join(Path.DirectorySeparatorChar, cleanSegments);
    }

    public string ResolveSafeDestinationPath(string destinationRoot, string relativePath, bool autoRenameOnConflict)
    {
        if (string.IsNullOrWhiteSpace(destinationRoot))
        {
            throw new ArgumentException("Destination root is required.", nameof(destinationRoot));
        }

        var fullRoot = Path.GetFullPath(destinationRoot);
        var sanitized = SanitizeRelativePath(relativePath);
        var candidate = Path.GetFullPath(Path.Combine(fullRoot, sanitized));

        var rootWithSeparator = fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;

        if (!candidate.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"Resolved path '{candidate}' escapes destination directory.");
        }

        if (!File.Exists(candidate))
        {
            return candidate;
        }

        if (!autoRenameOnConflict)
        {
            throw new IOException($"Destination file already exists: '{candidate}'.");
        }

        var directory = Path.GetDirectoryName(candidate)!;
        var baseName = Path.GetFileNameWithoutExtension(candidate);
        var extension = Path.GetExtension(candidate);

        var counter = 1;
        while (true)
        {
            var nextPath = Path.Combine(directory, $"{baseName} ({counter}){extension}");
            if (!File.Exists(nextPath))
            {
                return nextPath;
            }
            counter++;
        }
    }

    private static IEnumerable<FileInfo> EnumerateFilesSafe(DirectoryInfo root)
    {
        var stack = new Stack<DirectoryInfo>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            FileInfo[] files;
            try
            {
                files = current.GetFiles();
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                yield return file;
            }

            DirectoryInfo[] subDirs;
            try
            {
                subDirs = current.GetDirectories();
            }
            catch
            {
                continue;
            }

            foreach (var subDir in subDirs)
            {
                if ((subDir.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                stack.Push(subDir);
            }
        }
    }

    private static string MakeUniqueRelativePath(string relativePath, HashSet<string> used)
    {
        if (used.Add(relativePath))
        {
            return relativePath;
        }

        var dir = Path.GetDirectoryName(relativePath) ?? string.Empty;
        var baseName = Path.GetFileNameWithoutExtension(relativePath);
        var ext = Path.GetExtension(relativePath);
        var index = 1;
        while (true)
        {
            var candidate = string.IsNullOrEmpty(dir)
                ? $"{baseName} ({index}){ext}"
                : Path.Combine(dir, $"{baseName} ({index}){ext}");
            if (used.Add(candidate))
            {
                return candidate;
            }
            index++;
        }
    }
}
