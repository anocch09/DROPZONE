namespace DROPZONE.Models;

public class TransferFile
{
    public int Id { get; set; }
    public string TransferId { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string FileType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public long BytesTransferred { get; set; }
    public string? Sha256 { get; set; }
    public string? SavedFullPath { get; set; }

    public Transfer? Transfer { get; set; }
}
