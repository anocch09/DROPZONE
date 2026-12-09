namespace DROPZONE.Models;

public sealed class QueuedFileItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string FullPath { get; init; }
    public required string Name { get; init; }
    public required bool IsFolder { get; init; }
    public required string FileType { get; init; }
    public required long SizeBytes { get; init; }
    public required int FileCount { get; init; }
    public required string FormattedSize { get; init; }
}
