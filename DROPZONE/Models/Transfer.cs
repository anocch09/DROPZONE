namespace DROPZONE.Models;

public enum TransferDirection
{
    Sent = 0,
    Received = 1
}

public enum TransferStatus
{
    PendingApproval = 0,
    Transferring = 1,
    Completed = 2,
    Rejected = 3,
    Cancelled = 4,
    Failed = 5
}

public class Transfer
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string PeerDeviceId { get; set; } = string.Empty;
    public string PeerDeviceName { get; set; } = string.Empty;
    public string PeerOsVersion { get; set; } = string.Empty;
    public string PeerIpAddress { get; set; } = string.Empty;
    public TransferDirection Direction { get; set; }
    public TransferStatus Status { get; set; }
    public string PrimaryItemName { get; set; } = string.Empty;
    public int TotalFilesCount { get; set; }
    public long TotalBytes { get; set; }
    public long BytesTransferred { get; set; }
    public string DestinationFolder { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
    public string? ErrorMessage { get; set; }

    public List<TransferFile> Files { get; set; } = new();

    public int AdditionalFilesCount => Math.Max(0, TotalFilesCount - 1);
    public bool HasAdditionalFiles => AdditionalFilesCount > 0;
    public string AdditionalFilesLabel => AdditionalFilesCount == 1
        ? "+1 file"
        : $"+{AdditionalFilesCount} files";

    public string DirectionLabel => Direction == TransferDirection.Sent ? "Sent" : "Received";

    public string StatusLabel => Status switch
    {
        TransferStatus.PendingApproval => "Waiting",
        TransferStatus.Transferring => "Transferring",
        TransferStatus.Completed => "Completed",
        TransferStatus.Rejected => "Rejected",
        TransferStatus.Cancelled => "Cancelled",
        TransferStatus.Failed => "Failed",
        _ => Status.ToString()
    };
}
