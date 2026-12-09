using System.IO;
using DROPZONE.Data;
using DROPZONE.Models;
using DROPZONE.Services;
using Microsoft.EntityFrameworkCore;

namespace DROPZONE.Tests;

public sealed class DatabaseServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly DatabaseService _db;

    public DatabaseServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"dropzone_db_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        var dbPath = Path.Combine(_tempDir, "test.db");
        var options = new DbContextOptionsBuilder<DropzoneDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;
        _db = new DatabaseService(options);
    }

    [Fact]
    public async Task InitializeAndPersistTransfers_QueriesBySearchAndDirection()
    {
        await _db.InitializeAsync();
        var settings = await _db.GetSettingsAsync();
        Assert.Equal(Environment.MachineName, settings.DisplayName);
        Assert.False(string.IsNullOrWhiteSpace(settings.ReceiveDirectory));

        await _db.SaveTransferAsync(new Transfer
        {
            Id = "t1",
            PeerDeviceId = "peer1",
            PeerDeviceName = "LAPTOP-HP",
            Direction = TransferDirection.Sent,
            Status = TransferStatus.Completed,
            PrimaryItemName = "Budget.xlsx",
            TotalFilesCount = 1,
            TotalBytes = 2048,
            BytesTransferred = 2048,
            Files =
            [
                new TransferFile
                {
                    TransferId = "t1",
                    RelativePath = "Budget.xlsx",
                    FileName = "Budget.xlsx",
                    FileType = "Document",
                    SizeBytes = 2048
                }
            ]
        });

        await _db.SaveTransferAsync(new Transfer
        {
            Id = "t2",
            PeerDeviceId = "peer2",
            PeerDeviceName = "STUDIO-PC",
            Direction = TransferDirection.Received,
            Status = TransferStatus.Completed,
            PrimaryItemName = "Photos",
            TotalFilesCount = 4,
            TotalBytes = 10240,
            BytesTransferred = 10240
        });

        var all = await _db.GetTransfersAsync();
        Assert.Equal(2, all.Count);

        var received = await _db.GetTransfersAsync(direction: TransferDirection.Received);
        Assert.Single(received);
        Assert.Equal("STUDIO-PC", received[0].PeerDeviceName);
        Assert.Equal(3, received[0].AdditionalFilesCount);

        var searchHit = await _db.GetTransfersAsync(search: "Budget");
        Assert.Single(searchHit);
        Assert.Equal("t1", searchHit[0].Id);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}
