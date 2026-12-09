using DROPZONE.Models;

namespace DROPZONE.Services;

public sealed record ExpandedTransferFile(
    string SourceFullPath,
    string RelativePath,
    string FileName,
    string FileType,
    long SizeBytes);

public interface IFileService
{
    string GetAvailableSpaceFormatted(string? path);
    long GetAvailableFreeSpaceBytes(string? path);
    string FormatByteSize(long bytes);
    string ClassifyFileType(string path, bool isFolder);
    IReadOnlyList<QueuedFileItem> InspectPaths(IEnumerable<string> paths);
    IReadOnlyList<ExpandedTransferFile> ExpandQueuedItems(IEnumerable<QueuedFileItem> items);
    string SanitizeRelativePath(string relativePath);
    string ResolveSafeDestinationPath(string destinationRoot, string relativePath, bool autoRenameOnConflict);
}
