namespace DROPZONE.Services;

public sealed record IncomingFileSummary(
    string RelativePath,
    string FileName,
    string FileType,
    long SizeBytes);

public sealed record IncomingTransferRequest(
    string TransferId,
    string SenderDeviceId,
    string SenderName,
    string SenderOsVersion,
    string SenderIpAddress,
    string SenderCertThumbprint,
    bool IsPreviouslyTrusted,
    string DefaultDestinationFolder,
    long TotalBytes,
    IReadOnlyList<IncomingFileSummary> Files);

public sealed record IncomingTransferDecision(
    bool Accepted,
    string DestinationFolder,
    string? RejectionReason = null);

public interface INotificationService
{
    Task<IncomingTransferDecision> RequestIncomingTransferApprovalAsync(
        IncomingTransferRequest request,
        CancellationToken cancellationToken = default);

    void NotifyTransferCompleted(string title, string message, bool isSuccess);
}
