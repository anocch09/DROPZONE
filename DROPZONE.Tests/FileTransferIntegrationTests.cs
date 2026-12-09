using System.IO;
using System.Text;
using DROPZONE.Data;
using DROPZONE.Models;
using DROPZONE.Services;
using Microsoft.EntityFrameworkCore;

namespace DROPZONE.Tests;

public sealed class FileTransferIntegrationTests : IDisposable
{
    private readonly string _tempRoot;

    public FileTransferIntegrationTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"dropzone_xfer_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public async Task SendAsync_OverTlsLoopback_TransfersNestedFolderAndPreservesExistingFiles()
    {
        var senderDb = CreateDb("sender.db");
        var receiverDb = CreateDb("receiver.db");
        await senderDb.InitializeAsync();
        await receiverDb.InitializeAsync();

        var senderNet = new NetworkService(Path.Combine(_tempRoot, "sender_cert"));
        var receiverNet = new NetworkService(Path.Combine(_tempRoot, "receiver_cert"));
        var fileService = new FileService();
        var noopNotify = new StubNotificationService();

        var receiverDir = Path.Combine(_tempRoot, "receiver_downloads");
        Directory.CreateDirectory(receiverDir);

        var senderSettings = new AppSettings
        {
            DeviceId = "sender-device-01",
            DisplayName = "SENDER-PC",
            ReceiveDirectory = Path.Combine(_tempRoot, "sender_downloads"),
            TransferPort = 0
        };

        var receiverSettings = new AppSettings
        {
            DeviceId = "receiver-device-02",
            DisplayName = "RECEIVER-PC",
            ReceiveDirectory = receiverDir,
            TransferPort = 0,
            OverwritePolicy = OverwritePolicy.AutoRename
        };
        await receiverDb.SaveSettingsAsync(receiverSettings);

        var receiverCert = receiverNet.GetOrCreateIdentityCertificate(receiverSettings.DeviceId, receiverSettings.DisplayName);
        var receiverThumbprint = receiverNet.GetCertificateThumbprint(receiverCert);

        using var receiverService = new FileTransferService(
            fileService,
            receiverNet,
            receiverDb,
            noopNotify,
            (req, _) => Task.FromResult(new IncomingTransferDecision(true, receiverDir)));

        await receiverService.StartServerAsync(receiverSettings);

        using var senderService = new FileTransferService(
            fileService,
            senderNet,
            senderDb,
            noopNotify);

        // Prepare source folder with nested file
        var srcFolder = Path.Combine(_tempRoot, "Payload");
        var nestedDir = Path.Combine(srcFolder, "Sub");
        Directory.CreateDirectory(nestedDir);
        var content = new string('D', 200_000);
        await File.WriteAllTextAsync(Path.Combine(nestedDir, "data.txt"), content, Encoding.UTF8);

        // Pre-populate an existing file at destination to verify no silent overwrite
        var preExistingDir = Path.Combine(receiverDir, "Payload", "Sub");
        Directory.CreateDirectory(preExistingDir);
        var preExistingPath = Path.Combine(preExistingDir, "data.txt");
        await File.WriteAllTextAsync(preExistingPath, "DO_NOT_OVERWRITE", Encoding.UTF8);

        var items = fileService.InspectPaths([srcFolder]);
        var targetDevice = new Device
        {
            Id = receiverSettings.DeviceId,
            Name = receiverSettings.DisplayName,
            OsVersion = "Windows 11",
            IpAddress = "127.0.0.1",
            TransferPort = receiverService.ListeningPort,
            CertificateThumbprint = receiverThumbprint,
            IsOnline = true,
            IsAvailable = true
        };

        var result = await senderService.SendAsync(targetDevice, items, senderSettings);

        Assert.Equal(TransferStatus.Completed, result.Status);
        Assert.Equal("DO_NOT_OVERWRITE", await File.ReadAllTextAsync(preExistingPath, Encoding.UTF8));

        var autoRenamedPath = Path.Combine(preExistingDir, "data (1).txt");
        Assert.True(File.Exists(autoRenamedPath));
        Assert.Equal(content, await File.ReadAllTextAsync(autoRenamedPath, Encoding.UTF8));

        var receiverHistory = await receiverDb.GetTransfersAsync();
        Assert.Single(receiverHistory);
        Assert.Equal(TransferStatus.Completed, receiverHistory[0].Status);

        await receiverService.StopServerAsync();
    }

    [Fact]
    public async Task SendAsync_WhenReceiverRejects_DoesNotWriteFilesAndRecordsRejected()
    {
        var senderDb = CreateDb("sender_rej.db");
        var receiverDb = CreateDb("receiver_rej.db");
        await senderDb.InitializeAsync();
        await receiverDb.InitializeAsync();

        var senderNet = new NetworkService(Path.Combine(_tempRoot, "sender_rej_cert"));
        var receiverNet = new NetworkService(Path.Combine(_tempRoot, "receiver_rej_cert"));
        var fileService = new FileService();
        var noopNotify = new StubNotificationService();

        var receiverDir = Path.Combine(_tempRoot, "receiver_rej_downloads");
        Directory.CreateDirectory(receiverDir);

        var receiverSettings = new AppSettings
        {
            DeviceId = "receiver-rej-02",
            DisplayName = "RECEIVER-REJ",
            ReceiveDirectory = receiverDir,
            TransferPort = 0
        };
        await receiverDb.SaveSettingsAsync(receiverSettings);

        var receiverCert = receiverNet.GetOrCreateIdentityCertificate(receiverSettings.DeviceId, receiverSettings.DisplayName);
        var receiverThumbprint = receiverNet.GetCertificateThumbprint(receiverCert);

        using var receiverService = new FileTransferService(
            fileService,
            receiverNet,
            receiverDb,
            noopNotify,
            (req, _) => Task.FromResult(new IncomingTransferDecision(false, receiverDir, "Declined in test")));

        await receiverService.StartServerAsync(receiverSettings);

        using var senderService = new FileTransferService(
            fileService,
            senderNet,
            senderDb,
            noopNotify);

        var srcFile = Path.Combine(_tempRoot, "secret.txt");
        await File.WriteAllTextAsync(srcFile, "hello");

        var result = await senderService.SendAsync(
            new Device
            {
                Id = receiverSettings.DeviceId,
                Name = receiverSettings.DisplayName,
                IpAddress = "127.0.0.1",
                TransferPort = receiverService.ListeningPort,
                CertificateThumbprint = receiverThumbprint
            },
            fileService.InspectPaths([srcFile]),
            new AppSettings { DeviceId = "sender-rej-01", DisplayName = "SENDER-REJ" });

        Assert.Equal(TransferStatus.Rejected, result.Status);
        Assert.False(File.Exists(Path.Combine(receiverDir, "secret.txt")));

        await receiverService.StopServerAsync();
    }

    private DatabaseService CreateDb(string fileName)
    {
        var dbPath = Path.Combine(_tempRoot, fileName);
        var options = new DbContextOptionsBuilder<DropzoneDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;
        return new DatabaseService(options);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch { }
    }

    private sealed class StubNotificationService : INotificationService
    {
        public Task<IncomingTransferDecision> RequestIncomingTransferApprovalAsync(
            IncomingTransferRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new IncomingTransferDecision(false, request.DefaultDestinationFolder));

        public void NotifyTransferCompleted(string title, string message, bool isSuccess) { }
    }
}
