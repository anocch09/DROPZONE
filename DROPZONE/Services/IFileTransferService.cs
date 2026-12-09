using DROPZONE.Models;

namespace DROPZONE.Services;

public sealed class TransferProgressEventArgs : EventArgs
{
    public required string TransferId { get; init; }
    public required string PeerDeviceName { get; init; }
    public required TransferDirection Direction { get; init; }
    public required TransferStatus Status { get; init; }
    public required string PrimaryItemName { get; init; }
    public required string CurrentFileName { get; init; }
    public required int CompletedFiles { get; init; }
    public required int TotalFiles { get; init; }
    public required long BytesTransferred { get; init; }
    public required long TotalBytes { get; init; }
    public required double BytesPerSecond { get; init; }
    public required TimeSpan EstimatedRemaining { get; init; }
    public string? ErrorMessage { get; init; }

    public double ProgressFraction => TotalBytes > 0
        ? Math.Clamp((double)BytesTransferred / TotalBytes, 0.0, 1.0)
        : (Status == TransferStatus.Completed ? 1.0 : 0.0);
}

public interface IFileTransferService : IDisposable
{
    event EventHandler<TransferProgressEventArgs>? TransferProgressChanged;
    event EventHandler<Transfer>? TransferCompleted;

    int ListeningPort { get; }

    Task StartServerAsync(AppSettings settings, CancellationToken cancellationToken = default);
    Task StopServerAsync();

    Task<Transfer> SendAsync(
        Device targetDevice,
        IReadOnlyList<QueuedFileItem> items,
        AppSettings localSettings,
        CancellationToken cancellationToken = default);

    bool CancelTransfer(string transferId);
}
