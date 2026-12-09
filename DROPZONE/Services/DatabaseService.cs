using System.IO;
using DROPZONE.Data;
using DROPZONE.Models;
using Microsoft.EntityFrameworkCore;

namespace DROPZONE.Services;

public sealed class DatabaseService : IDatabaseService
{
    private readonly DbContextOptions<DropzoneDbContext> _options;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public DatabaseService()
        : this(CreateDefaultOptions())
    {
    }

    public DatabaseService(DbContextOptions<DropzoneDbContext> options)
    {
        _options = options;
    }

    private static DbContextOptions<DropzoneDbContext> CreateDefaultOptions()
    {
        var appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DROPZONE");
        Directory.CreateDirectory(appDataDir);
        var dbPath = Path.Combine(appDataDir, "dropzone.db");

        return new DbContextOptionsBuilder<DropzoneDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;
    }

    private DropzoneDbContext CreateContext() => new(_options);

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = CreateContext();
            await db.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);

            var existing = await db.Settings.FirstOrDefaultAsync(s => s.Id == 1, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                var defaultReceiveDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Downloads",
                    "DROPZONE");
                Directory.CreateDirectory(defaultReceiveDir);

                db.Settings.Add(new AppSettings
                {
                    Id = 1,
                    DeviceId = Guid.NewGuid().ToString("N"),
                    DisplayName = Environment.MachineName,
                    ReceiveDirectory = defaultReceiveDir,
                    DiscoveryPort = 45820,
                    TransferPort = 45821,
                    OverwritePolicy = OverwritePolicy.AutoRename
                });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            else if (string.IsNullOrWhiteSpace(existing.ReceiveDirectory))
            {
                var defaultReceiveDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Downloads",
                    "DROPZONE");
                Directory.CreateDirectory(defaultReceiveDir);
                existing.ReceiveDirectory = defaultReceiveDir;
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<AppSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = CreateContext();
        var settings = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == 1, cancellationToken).ConfigureAwait(false);
        if (settings is not null)
        {
            return settings;
        }

        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var db2 = CreateContext();
        return await db2.Settings.AsNoTracking().FirstAsync(s => s.Id == 1, cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = CreateContext();
            var existing = await db.Settings.FirstOrDefaultAsync(s => s.Id == 1, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                settings.Id = 1;
                db.Settings.Add(settings);
            }
            else
            {
                existing.DisplayName = string.IsNullOrWhiteSpace(settings.DisplayName)
                    ? Environment.MachineName
                    : settings.DisplayName.Trim();
                existing.ReceiveDirectory = settings.ReceiveDirectory;
                existing.DiscoveryPort = settings.DiscoveryPort;
                existing.TransferPort = settings.TransferPort;
                existing.OverwritePolicy = settings.OverwritePolicy;
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<IReadOnlyList<Transfer>> GetTransfersAsync(
        string? search = null,
        TransferDirection? direction = null,
        CancellationToken cancellationToken = default)
    {
        await using var db = CreateContext();
        IQueryable<Transfer> query = db.Transfers
            .AsNoTracking()
            .Include(t => t.Files);

        if (direction.HasValue)
        {
            query = query.Where(t => t.Direction == direction.Value);
        }

        var list = await query
            .OrderByDescending(t => t.CreatedAtUtc)
            .Take(250)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            list = list.Where(t =>
                t.PeerDeviceName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                t.PrimaryItemName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                t.StatusLabel.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                t.Files.Any(f => f.FileName.Contains(term, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        return list;
    }

    public async Task SaveTransferAsync(Transfer transfer, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = CreateContext();
            db.Transfers.Add(transfer);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task UpdateTransferAsync(Transfer transfer, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = CreateContext();
            var existing = await db.Transfers
                .Include(t => t.Files)
                .FirstOrDefaultAsync(t => t.Id == transfer.Id, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                db.Transfers.Add(transfer);
            }
            else
            {
                existing.Status = transfer.Status;
                existing.BytesTransferred = transfer.BytesTransferred;
                existing.CompletedAtUtc = transfer.CompletedAtUtc;
                existing.ErrorMessage = transfer.ErrorMessage;
                existing.DestinationFolder = transfer.DestinationFolder;
                foreach (var updatedFile in transfer.Files)
                {
                    var match = existing.Files.FirstOrDefault(f => f.RelativePath == updatedFile.RelativePath);
                    if (match is not null)
                    {
                        match.BytesTransferred = updatedFile.BytesTransferred;
                        match.SavedFullPath = updatedFile.SavedFullPath;
                        match.Sha256 = updatedFile.Sha256;
                    }
                }
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task DeleteTransferAsync(string transferId, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = CreateContext();
            var existing = await db.Transfers.FirstOrDefaultAsync(t => t.Id == transferId, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                db.Transfers.Remove(existing);
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task ClearHistoryAsync(CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = CreateContext();
            await db.TransferFiles.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.Transfers.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<TrustedPeer?> GetTrustedPeerAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        await using var db = CreateContext();
        return await db.TrustedPeers
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.DeviceId == deviceId, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task TrustPeerAsync(TrustedPeer peer, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = CreateContext();
            var existing = await db.TrustedPeers.FirstOrDefaultAsync(p => p.DeviceId == peer.DeviceId, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                db.TrustedPeers.Add(peer);
            }
            else
            {
                existing.DeviceName = peer.DeviceName;
                existing.CertificateThumbprint = peer.CertificateThumbprint;
                existing.LastSeenUtc = DateTime.UtcNow;
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
