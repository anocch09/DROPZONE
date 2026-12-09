using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DROPZONE.Models;

namespace DROPZONE.Services;

public sealed class FileTransferService : IFileTransferService
{
    private const int StreamBufferSize = 64 * 1024;
    private const int MaxControlMessageBytes = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IFileService _fileService;
    private readonly INetworkService _networkService;
    private readonly IDatabaseService _databaseService;
    private readonly INotificationService _notificationService;
    private readonly Func<IncomingTransferRequest, CancellationToken, Task<IncomingTransferDecision>>? _customApprovalHandler;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeTransfers = new(StringComparer.OrdinalIgnoreCase);

    private TcpListener? _listener;
    private CancellationTokenSource? _serverCts;
    private Task? _acceptLoopTask;
    private AppSettings? _settings;
    private X509Certificate2? _localCertificate;

    public event EventHandler<TransferProgressEventArgs>? TransferProgressChanged;
    public event EventHandler<Transfer>? TransferCompleted;

    public int ListeningPort { get; private set; }

    public FileTransferService(
        IFileService fileService,
        INetworkService networkService,
        IDatabaseService databaseService,
        INotificationService notificationService,
        Func<IncomingTransferRequest, CancellationToken, Task<IncomingTransferDecision>>? customApprovalHandler = null)
    {
        _fileService = fileService;
        _networkService = networkService;
        _databaseService = databaseService;
        _notificationService = notificationService;
        _customApprovalHandler = customApprovalHandler;
    }

    public Task StartServerAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        _settings = settings;
        _localCertificate = _networkService.GetOrCreateIdentityCertificate(
            settings.DeviceId,
            string.IsNullOrWhiteSpace(settings.DisplayName) ? Environment.MachineName : settings.DisplayName);

        _serverCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _listener = new TcpListener(IPAddress.Any, settings.TransferPort);
        _listener.Start();
        ListeningPort = ((IPEndPoint)_listener.LocalEndpoint).Port;

        _acceptLoopTask = Task.Run(() => AcceptLoopAsync(_serverCts.Token), _serverCts.Token);
        return Task.CompletedTask;
    }

    public async Task StopServerAsync()
    {
        foreach (var cts in _activeTransfers.Values)
        {
            try { cts.Cancel(); } catch { }
        }

        _serverCts?.Cancel();
        try { _listener?.Stop(); } catch { }

        if (_acceptLoopTask is not null)
        {
            try { await _acceptLoopTask.ConfigureAwait(false); } catch { }
        }

        _serverCts?.Dispose();
        _serverCts = null;
        _listener = null;
        _acceptLoopTask = null;
    }

    public bool CancelTransfer(string transferId)
    {
        if (_activeTransfers.TryGetValue(transferId, out var cts))
        {
            cts.Cancel();
            return true;
        }
        return false;
    }

    public async Task<Transfer> SendAsync(
        Device targetDevice,
        IReadOnlyList<QueuedFileItem> items,
        AppSettings localSettings,
        CancellationToken cancellationToken = default)
    {
        if (targetDevice.IsLocalDevice)
        {
            throw new InvalidOperationException("Cannot send files to this device itself.");
        }

        var expandedFiles = _fileService.ExpandQueuedItems(items);
        if (expandedFiles.Count == 0)
        {
            throw new InvalidOperationException("No readable files were found in the selected items.");
        }

        var localCert = _localCertificate ?? _networkService.GetOrCreateIdentityCertificate(
            localSettings.DeviceId,
            localSettings.DisplayName);
        var localThumbprint = _networkService.GetCertificateThumbprint(localCert);

        var transferId = Guid.NewGuid().ToString("N");
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _activeTransfers[transferId] = linkedCts;

        var totalBytes = expandedFiles.Sum(f => f.SizeBytes);
        var primaryName = items.Count == 1 ? items[0].Name : expandedFiles[0].FileName;

        var transfer = new Transfer
        {
            Id = transferId,
            PeerDeviceId = targetDevice.Id,
            PeerDeviceName = targetDevice.Name,
            PeerOsVersion = targetDevice.OsVersion,
            PeerIpAddress = targetDevice.IpAddress,
            Direction = TransferDirection.Sent,
            Status = TransferStatus.PendingApproval,
            PrimaryItemName = primaryName,
            TotalFilesCount = expandedFiles.Count,
            TotalBytes = totalBytes,
            BytesTransferred = 0,
            DestinationFolder = string.Empty,
            CreatedAtUtc = DateTime.UtcNow,
            Files = expandedFiles.Select(f => new TransferFile
            {
                TransferId = transferId,
                RelativePath = f.RelativePath,
                FileName = f.FileName,
                FileType = f.FileType,
                SizeBytes = f.SizeBytes
            }).ToList()
        };

        await _databaseService.SaveTransferAsync(transfer, CancellationToken.None).ConfigureAwait(false);

        try
        {
            var token = linkedCts.Token;
            RaiseProgress(transfer, primaryName, 0, 0, TimeSpan.Zero);

            using var tcpClient = new TcpClient();
            using var connectTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            connectTimeoutCts.CancelAfter(TimeSpan.FromSeconds(10));
            await tcpClient.ConnectAsync(targetDevice.IpAddress, targetDevice.TransferPort, connectTimeoutCts.Token).ConfigureAwait(false);

            string? remoteThumbprint = null;
            using var sslStream = new SslStream(
                tcpClient.GetStream(),
                leaveInnerStreamOpen: false,
                userCertificateValidationCallback: (_, certificate, _, _) =>
                {
                    if (certificate is null)
                    {
                        return false;
                    }

                    using var x509 = new X509Certificate2(certificate);
                    remoteThumbprint = _networkService.GetCertificateThumbprint(x509);
                    if (!string.IsNullOrWhiteSpace(targetDevice.CertificateThumbprint) &&
                        !string.Equals(remoteThumbprint, targetDevice.CertificateThumbprint, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    return true;
                });

            var clientAuthOptions = new SslClientAuthenticationOptions
            {
                TargetHost = targetDevice.Name,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificates = new X509CertificateCollection { localCert },
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            };

            await sslStream.AuthenticateAsClientAsync(clientAuthOptions, token).ConfigureAwait(false);

            var offer = new TransferOfferMessage
            {
                TransferId = transferId,
                SenderDeviceId = localSettings.DeviceId,
                SenderName = string.IsNullOrWhiteSpace(localSettings.DisplayName) ? Environment.MachineName : localSettings.DisplayName,
                SenderOsVersion = _networkService.GetWindowsVersionLabel(),
                SenderCertThumbprint = localThumbprint,
                TotalBytes = totalBytes,
                Files = expandedFiles.Select(f => new FileOfferEntry
                {
                    RelativePath = f.RelativePath,
                    FileName = f.FileName,
                    FileType = f.FileType,
                    SizeBytes = f.SizeBytes
                }).ToList()
            };

            await WriteMessageAsync(sslStream, offer, token).ConfigureAwait(false);

            var decision = await ReadMessageAsync<TransferDecisionMessage>(sslStream, token).ConfigureAwait(false);
            if (!decision.Accepted)
            {
                transfer.Status = TransferStatus.Rejected;
                transfer.CompletedAtUtc = DateTime.UtcNow;
                transfer.ErrorMessage = decision.Reason ?? "Transfer declined by recipient.";
                await _databaseService.UpdateTransferAsync(transfer, CancellationToken.None).ConfigureAwait(false);
                RaiseProgress(transfer, primaryName, 0, 0, TimeSpan.Zero);
                TransferCompleted?.Invoke(this, transfer);
                return transfer;
            }

            if (!string.IsNullOrWhiteSpace(remoteThumbprint))
            {
                await _databaseService.TrustPeerAsync(new TrustedPeer
                {
                    DeviceId = targetDevice.Id,
                    DeviceName = targetDevice.Name,
                    CertificateThumbprint = remoteThumbprint,
                    LastSeenUtc = DateTime.UtcNow
                }, CancellationToken.None).ConfigureAwait(false);
            }

            transfer.Status = TransferStatus.Transferring;
            await _databaseService.UpdateTransferAsync(transfer, CancellationToken.None).ConfigureAwait(false);

            var stopwatch = Stopwatch.StartNew();
            var lastReportMs = 0L;
            long totalTransferred = 0;
            var buffer = new byte[StreamBufferSize];

            for (var i = 0; i < expandedFiles.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var file = expandedFiles[i];

                await WriteMessageAsync(sslStream, new FileHeaderMessage
                {
                    RelativePath = file.RelativePath,
                    SizeBytes = file.SizeBytes
                }, token).ConfigureAwait(false);

                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var fs = new FileStream(
                    file.SourceFullPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    StreamBufferSize,
                    useAsync: true);

                long fileSent = 0;
                while (fileSent < file.SizeBytes)
                {
                    token.ThrowIfCancellationRequested();
                    var toRead = (int)Math.Min(buffer.Length, file.SizeBytes - fileSent);
                    var read = await fs.ReadAsync(buffer.AsMemory(0, toRead), token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        throw new EndOfStreamException($"Unexpected end of file while reading '{file.FileName}'.");
                    }

                    await sslStream.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    hasher.AppendData(buffer, 0, read);

                    fileSent += read;
                    totalTransferred += read;
                    transfer.BytesTransferred = totalTransferred;

                    var elapsedMs = stopwatch.ElapsedMilliseconds;
                    if (elapsedMs - lastReportMs >= 80 || fileSent == file.SizeBytes)
                    {
                        lastReportMs = elapsedMs;
                        var elapsedSec = Math.Max(0.05, stopwatch.Elapsed.TotalSeconds);
                        var speed = totalTransferred / elapsedSec;
                        var remainingBytes = Math.Max(0, totalBytes - totalTransferred);
                        var eta = speed > 1 ? TimeSpan.FromSeconds(remainingBytes / speed) : TimeSpan.Zero;
                        RaiseProgress(transfer, file.FileName, i, speed, eta);
                    }
                }

                await sslStream.FlushAsync(token).ConfigureAwait(false);
                var sha256 = Convert.ToHexString(hasher.GetHashAndReset());
                transfer.Files[i].BytesTransferred = fileSent;
                transfer.Files[i].Sha256 = sha256;

                await WriteMessageAsync(sslStream, new FileFooterMessage { Sha256 = sha256 }, token).ConfigureAwait(false);
            }

            var ack = await ReadMessageAsync<TransferCompleteAckMessage>(sslStream, token).ConfigureAwait(false);
            if (!ack.Success)
            {
                throw new IOException(ack.ErrorMessage ?? "Receiver failed to verify transfer.");
            }

            transfer.Status = TransferStatus.Completed;
            transfer.BytesTransferred = totalBytes;
            transfer.CompletedAtUtc = DateTime.UtcNow;
            await _databaseService.UpdateTransferAsync(transfer, CancellationToken.None).ConfigureAwait(false);
            RaiseProgress(transfer, primaryName, expandedFiles.Count, 0, TimeSpan.Zero);
            TransferCompleted?.Invoke(this, transfer);
            return transfer;
        }
        catch (OperationCanceledException)
        {
            transfer.Status = TransferStatus.Cancelled;
            transfer.CompletedAtUtc = DateTime.UtcNow;
            transfer.ErrorMessage = "Transfer cancelled.";
            await _databaseService.UpdateTransferAsync(transfer, CancellationToken.None).ConfigureAwait(false);
            RaiseProgress(transfer, primaryName, 0, 0, TimeSpan.Zero);
            TransferCompleted?.Invoke(this, transfer);
            return transfer;
        }
        catch (Exception ex)
        {
            transfer.Status = TransferStatus.Failed;
            transfer.CompletedAtUtc = DateTime.UtcNow;
            transfer.ErrorMessage = ex.Message;
            await _databaseService.UpdateTransferAsync(transfer, CancellationToken.None).ConfigureAwait(false);
            RaiseProgress(transfer, primaryName, 0, 0, TimeSpan.Zero);
            TransferCompleted?.Invoke(this, transfer);
            return transfer;
        }
        finally
        {
            _activeTransfers.TryRemove(transferId, out _);
        }
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listener is not null)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = Task.Run(() => HandleIncomingClientAsync(client, token), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                // Continue accepting connections.
            }
        }
    }

    private async Task HandleIncomingClientAsync(TcpClient client, CancellationToken serverToken)
    {
        using var clientScope = client;
        var remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "Unknown";
        Transfer? transfer = null;
        var tempFiles = new List<string>();

        try
        {
            var localCert = _localCertificate ?? throw new InvalidOperationException("Server certificate is not initialized.");
            string? clientThumbprint = null;

            using var sslStream = new SslStream(
                client.GetStream(),
                leaveInnerStreamOpen: false,
                userCertificateValidationCallback: (_, certificate, _, _) =>
                {
                    if (certificate is null)
                    {
                        return false;
                    }

                    using var x509 = new X509Certificate2(certificate);
                    clientThumbprint = _networkService.GetCertificateThumbprint(x509);
                    return !string.IsNullOrWhiteSpace(clientThumbprint);
                });

            var serverAuthOptions = new SslServerAuthenticationOptions
            {
                ServerCertificate = localCert,
                ClientCertificateRequired = true,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            };

            await sslStream.AuthenticateAsServerAsync(serverAuthOptions, serverToken).ConfigureAwait(false);

            var offer = await ReadMessageAsync<TransferOfferMessage>(sslStream, serverToken).ConfigureAwait(false);
            ValidateOffer(offer, clientThumbprint);

            var currentSettings = await _databaseService.GetSettingsAsync(serverToken).ConfigureAwait(false);
            var existingTrust = await _databaseService.GetTrustedPeerAsync(offer.SenderDeviceId, serverToken).ConfigureAwait(false);
            var isPreviouslyTrusted = existingTrust is not null &&
                                      string.Equals(existingTrust.CertificateThumbprint, clientThumbprint, StringComparison.OrdinalIgnoreCase);

            var defaultDir = string.IsNullOrWhiteSpace(currentSettings.ReceiveDirectory)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "DROPZONE")
                : currentSettings.ReceiveDirectory;

            var transferId = string.IsNullOrWhiteSpace(offer.TransferId)
                ? Guid.NewGuid().ToString("N")
                : offer.TransferId;

            using var transferCts = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
            _activeTransfers[transferId] = transferCts;
            var token = transferCts.Token;

            try
            {
                var primaryItem = offer.Files.Count == 1
                    ? offer.Files[0].FileName
                    : GetTopLevelFolderOrFileName(offer.Files);

                transfer = new Transfer
                {
                    Id = transferId,
                    PeerDeviceId = offer.SenderDeviceId,
                    PeerDeviceName = offer.SenderName,
                    PeerOsVersion = offer.SenderOsVersion,
                    PeerIpAddress = remoteIp,
                    Direction = TransferDirection.Received,
                    Status = TransferStatus.PendingApproval,
                    PrimaryItemName = primaryItem,
                    TotalFilesCount = offer.Files.Count,
                    TotalBytes = offer.TotalBytes,
                    BytesTransferred = 0,
                    DestinationFolder = defaultDir,
                    CreatedAtUtc = DateTime.UtcNow,
                    Files = offer.Files.Select(f => new TransferFile
                    {
                        TransferId = transferId,
                        RelativePath = _fileService.SanitizeRelativePath(f.RelativePath),
                        FileName = Path.GetFileName(f.FileName),
                        FileType = f.FileType,
                        SizeBytes = f.SizeBytes
                    }).ToList()
                };

                await _databaseService.SaveTransferAsync(transfer, CancellationToken.None).ConfigureAwait(false);

                var request = new IncomingTransferRequest(
                    transferId,
                    offer.SenderDeviceId,
                    offer.SenderName,
                    offer.SenderOsVersion,
                    remoteIp,
                    clientThumbprint ?? string.Empty,
                    isPreviouslyTrusted,
                    defaultDir,
                    offer.TotalBytes,
                    offer.Files.Select(f => new IncomingFileSummary(f.RelativePath, f.FileName, f.FileType, f.SizeBytes)).ToList());

                var decision = _customApprovalHandler is not null
                    ? await _customApprovalHandler(request, token).ConfigureAwait(false)
                    : await _notificationService.RequestIncomingTransferApprovalAsync(request, token).ConfigureAwait(false);

                if (!decision.Accepted)
                {
                    await WriteMessageAsync(sslStream, new TransferDecisionMessage
                    {
                        Accepted = false,
                        Reason = decision.RejectionReason ?? "Transfer rejected by receiver."
                    }, CancellationToken.None).ConfigureAwait(false);

                    transfer.Status = TransferStatus.Rejected;
                    transfer.CompletedAtUtc = DateTime.UtcNow;
                    transfer.ErrorMessage = decision.RejectionReason ?? "Rejected by user.";
                    await _databaseService.UpdateTransferAsync(transfer, CancellationToken.None).ConfigureAwait(false);
                    TransferCompleted?.Invoke(this, transfer);
                    return;
                }

                var destinationRoot = string.IsNullOrWhiteSpace(decision.DestinationFolder)
                    ? defaultDir
                    : decision.DestinationFolder;
                Directory.CreateDirectory(destinationRoot);
                transfer.DestinationFolder = destinationRoot;

                if (!string.IsNullOrWhiteSpace(clientThumbprint))
                {
                    await _databaseService.TrustPeerAsync(new TrustedPeer
                    {
                        DeviceId = offer.SenderDeviceId,
                        DeviceName = offer.SenderName,
                        CertificateThumbprint = clientThumbprint,
                        LastSeenUtc = DateTime.UtcNow
                    }, CancellationToken.None).ConfigureAwait(false);
                }

                await WriteMessageAsync(sslStream, new TransferDecisionMessage { Accepted = true }, token).ConfigureAwait(false);

                transfer.Status = TransferStatus.Transferring;
                await _databaseService.UpdateTransferAsync(transfer, CancellationToken.None).ConfigureAwait(false);

                var stopwatch = Stopwatch.StartNew();
                var lastReportMs = 0L;
                long totalReceived = 0;
                var buffer = new byte[StreamBufferSize];

                for (var i = 0; i < offer.Files.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var header = await ReadMessageAsync<FileHeaderMessage>(sslStream, token).ConfigureAwait(false);
                    var expectedEntry = offer.Files[i];

                    var safeRelative = _fileService.SanitizeRelativePath(header.RelativePath);
                    if (!string.Equals(safeRelative, _fileService.SanitizeRelativePath(expectedEntry.RelativePath), StringComparison.OrdinalIgnoreCase) ||
                        header.SizeBytes != expectedEntry.SizeBytes)
                    {
                        throw new InvalidDataException("Incoming file header does not match the approved offer metadata.");
                    }

                    var allowAutoRename = currentSettings.OverwritePolicy == OverwritePolicy.AutoRename;
                    var finalPath = _fileService.ResolveSafeDestinationPath(destinationRoot, safeRelative, allowAutoRename);
                    var finalDir = Path.GetDirectoryName(finalPath)!;
                    Directory.CreateDirectory(finalDir);

                    var tempPath = Path.Combine(finalDir, $".dropzone_{Guid.NewGuid():N}.part");
                    tempFiles.Add(tempPath);

                    using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    await using (var fs = new FileStream(
                        tempPath,
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None,
                        StreamBufferSize,
                        useAsync: true))
                    {
                        long fileReceived = 0;
                        while (fileReceived < header.SizeBytes)
                        {
                            token.ThrowIfCancellationRequested();
                            var toRead = (int)Math.Min(buffer.Length, header.SizeBytes - fileReceived);
                            var read = await sslStream.ReadAsync(buffer.AsMemory(0, toRead), token).ConfigureAwait(false);
                            if (read == 0)
                            {
                                throw new EndOfStreamException("Connection closed prematurely while receiving file data.");
                            }

                            await fs.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                            hasher.AppendData(buffer, 0, read);

                            fileReceived += read;
                            totalReceived += read;
                            transfer.BytesTransferred = totalReceived;

                            var elapsedMs = stopwatch.ElapsedMilliseconds;
                            if (elapsedMs - lastReportMs >= 80 || fileReceived == header.SizeBytes)
                            {
                                lastReportMs = elapsedMs;
                                var elapsedSec = Math.Max(0.05, stopwatch.Elapsed.TotalSeconds);
                                var speed = totalReceived / elapsedSec;
                                var remainingBytes = Math.Max(0, offer.TotalBytes - totalReceived);
                                var eta = speed > 1 ? TimeSpan.FromSeconds(remainingBytes / speed) : TimeSpan.Zero;
                                RaiseProgress(transfer, transfer.Files[i].FileName, i, speed, eta);
                            }
                        }
                    }

                    var footer = await ReadMessageAsync<FileFooterMessage>(sslStream, token).ConfigureAwait(false);
                    var computedHash = Convert.ToHexString(hasher.GetHashAndReset());
                    if (!string.Equals(computedHash, footer.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException($"Integrity check failed for '{transfer.Files[i].FileName}'.");
                    }

                    // Re-resolve destination right before moving to avoid TOCTOU overwrite.
                    finalPath = _fileService.ResolveSafeDestinationPath(destinationRoot, safeRelative, allowAutoRename);
                    File.Move(tempPath, finalPath, overwrite: false);
                    tempFiles.Remove(tempPath);

                    transfer.Files[i].BytesTransferred = header.SizeBytes;
                    transfer.Files[i].Sha256 = computedHash;
                    transfer.Files[i].SavedFullPath = finalPath;
                }

                await WriteMessageAsync(sslStream, new TransferCompleteAckMessage { Success = true }, token).ConfigureAwait(false);

                transfer.Status = TransferStatus.Completed;
                transfer.BytesTransferred = offer.TotalBytes;
                transfer.CompletedAtUtc = DateTime.UtcNow;
                await _databaseService.UpdateTransferAsync(transfer, CancellationToken.None).ConfigureAwait(false);
                RaiseProgress(transfer, primaryItem, offer.Files.Count, 0, TimeSpan.Zero);
                TransferCompleted?.Invoke(this, transfer);

                if (_customApprovalHandler is null)
                {
                    _notificationService.NotifyTransferCompleted(
                        "Transfer received",
                        $"{transfer.PrimaryItemName} saved from {transfer.PeerDeviceName}",
                        true);
                }
            }
            finally
            {
                _activeTransfers.TryRemove(transferId, out _);
            }
        }
        catch (OperationCanceledException)
        {
            CleanupTempFiles(tempFiles);
            if (transfer is not null)
            {
                transfer.Status = TransferStatus.Cancelled;
                transfer.CompletedAtUtc = DateTime.UtcNow;
                transfer.ErrorMessage = "Transfer cancelled.";
                await _databaseService.UpdateTransferAsync(transfer, CancellationToken.None).ConfigureAwait(false);
                RaiseProgress(transfer, transfer.PrimaryItemName, 0, 0, TimeSpan.Zero);
                TransferCompleted?.Invoke(this, transfer);
            }
        }
        catch (Exception ex)
        {
            CleanupTempFiles(tempFiles);
            if (transfer is not null)
            {
                transfer.Status = TransferStatus.Failed;
                transfer.CompletedAtUtc = DateTime.UtcNow;
                transfer.ErrorMessage = ex.Message;
                await _databaseService.UpdateTransferAsync(transfer, CancellationToken.None).ConfigureAwait(false);
                RaiseProgress(transfer, transfer.PrimaryItemName, 0, 0, TimeSpan.Zero);
                TransferCompleted?.Invoke(this, transfer);
            }
        }
    }

    private void ValidateOffer(TransferOfferMessage offer, string? authenticatedThumbprint)
    {
        if (string.IsNullOrWhiteSpace(offer.SenderDeviceId) || string.IsNullOrWhiteSpace(offer.SenderName))
        {
            throw new InvalidDataException("Sender identity metadata is missing.");
        }

        if (!string.IsNullOrWhiteSpace(offer.SenderCertThumbprint) &&
            !string.IsNullOrWhiteSpace(authenticatedThumbprint) &&
            !string.Equals(offer.SenderCertThumbprint, authenticatedThumbprint, StringComparison.OrdinalIgnoreCase))
        {
            throw new AuthenticationException("Sender certificate thumbprint mismatch.");
        }

        if (offer.Files is null || offer.Files.Count == 0)
        {
            throw new InvalidDataException("Transfer offer contains no files.");
        }

        long sum = 0;
        foreach (var file in offer.Files)
        {
            if (file.SizeBytes < 0)
            {
                throw new InvalidDataException($"Negative file size for '{file.FileName}'.");
            }

            _fileService.SanitizeRelativePath(file.RelativePath);
            sum += file.SizeBytes;
        }

        if (sum != offer.TotalBytes)
        {
            throw new InvalidDataException("Offer total byte count does not match file entries.");
        }
    }

    private static string GetTopLevelFolderOrFileName(IReadOnlyList<FileOfferEntry> files)
    {
        var firstRel = files[0].RelativePath.Replace('\\', '/');
        var slashIdx = firstRel.IndexOf('/');
        return slashIdx > 0 ? firstRel[..slashIdx] : files[0].FileName;
    }

    private static void CleanupTempFiles(List<string> tempFiles)
    {
        foreach (var path in tempFiles)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Ignore temp cleanup failure.
            }
        }
    }

    private void RaiseProgress(
        Transfer transfer,
        string currentFileName,
        int completedFiles,
        double bytesPerSecond,
        TimeSpan eta)
    {
        TransferProgressChanged?.Invoke(this, new TransferProgressEventArgs
        {
            TransferId = transfer.Id,
            PeerDeviceName = transfer.PeerDeviceName,
            Direction = transfer.Direction,
            Status = transfer.Status,
            PrimaryItemName = transfer.PrimaryItemName,
            CurrentFileName = currentFileName,
            CompletedFiles = completedFiles,
            TotalFiles = transfer.TotalFilesCount,
            BytesTransferred = transfer.BytesTransferred,
            TotalBytes = transfer.TotalBytes,
            BytesPerSecond = bytesPerSecond,
            EstimatedRemaining = eta,
            ErrorMessage = transfer.ErrorMessage
        });
    }

    private static async Task WriteMessageAsync<T>(Stream stream, T payload, CancellationToken token)
    {
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        var lengthHeader = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lengthHeader, jsonBytes.Length);
        await stream.WriteAsync(lengthHeader, token).ConfigureAwait(false);
        await stream.WriteAsync(jsonBytes, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    private static async Task<T> ReadMessageAsync<T>(Stream stream, CancellationToken token)
    {
        var lengthHeader = new byte[4];
        await ReadExactAsync(stream, lengthHeader, token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32BigEndian(lengthHeader);
        if (length <= 0 || length > MaxControlMessageBytes)
        {
            throw new InvalidDataException($"Invalid protocol message size: {length}.");
        }

        var payload = new byte[length];
        await ReadExactAsync(stream, payload, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(payload, JsonOptions)
               ?? throw new InvalidDataException("Failed to deserialize protocol message.");
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken token)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), token).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("Connection closed while reading protocol frame.");
            }
            offset += read;
        }
    }

    public void Dispose()
    {
        _serverCts?.Cancel();
        _listener?.Stop();
        _serverCts?.Dispose();
    }

    private sealed class TransferOfferMessage
    {
        public string TransferId { get; set; } = string.Empty;
        public string SenderDeviceId { get; set; } = string.Empty;
        public string SenderName { get; set; } = string.Empty;
        public string SenderOsVersion { get; set; } = string.Empty;
        public string SenderCertThumbprint { get; set; } = string.Empty;
        public long TotalBytes { get; set; }
        public List<FileOfferEntry> Files { get; set; } = new();
    }

    private sealed class FileOfferEntry
    {
        public string RelativePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string FileType { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
    }

    private sealed class TransferDecisionMessage
    {
        public bool Accepted { get; set; }
        public string? Reason { get; set; }
    }

    private sealed class FileHeaderMessage
    {
        public string RelativePath { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
    }

    private sealed class FileFooterMessage
    {
        public string Sha256 { get; set; } = string.Empty;
    }

    private sealed class TransferCompleteAckMessage
    {
        public bool Success { get; set; }
        public string? ErrorMessage { get; set; }
    }
}
