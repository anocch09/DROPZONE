using DROPZONE.Models;

namespace DROPZONE.Services;

public interface IDatabaseService
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<AppSettings> GetSettingsAsync(CancellationToken cancellationToken = default);
    Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Transfer>> GetTransfersAsync(string? search = null, TransferDirection? direction = null, CancellationToken cancellationToken = default);
    Task SaveTransferAsync(Transfer transfer, CancellationToken cancellationToken = default);
    Task UpdateTransferAsync(Transfer transfer, CancellationToken cancellationToken = default);
    Task DeleteTransferAsync(string transferId, CancellationToken cancellationToken = default);
    Task ClearHistoryAsync(CancellationToken cancellationToken = default);

    Task<TrustedPeer?> GetTrustedPeerAsync(string deviceId, CancellationToken cancellationToken = default);
    Task TrustPeerAsync(TrustedPeer peer, CancellationToken cancellationToken = default);
}
