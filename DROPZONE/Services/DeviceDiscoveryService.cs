using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DROPZONE.Models;

namespace DROPZONE.Services;

public sealed class DeviceDiscoveryService : IDeviceDiscoveryService
{
    private static readonly IPAddress MulticastGroup = IPAddress.Parse("239.255.77.88");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly INetworkService _networkService;
    private readonly ConcurrentDictionary<string, Device> _peers = new(StringComparer.OrdinalIgnoreCase);

    private UdpClient? _listenerClient;
    private CancellationTokenSource? _cts;
    private Task? _listenTask;
    private Task? _heartbeatTask;
    private AppSettings? _settings;
    private string _certThumbprint = string.Empty;
    private bool _isAvailable = true;

    public event EventHandler<DeviceEventArgs>? DeviceDiscoveredOrUpdated;
    public event EventHandler<DeviceEventArgs>? DeviceWentOffline;

    public Device LocalDevice { get; private set; }

    public DeviceDiscoveryService(INetworkService networkService)
    {
        _networkService = networkService;
        LocalDevice = new Device
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = Environment.MachineName,
            OsVersion = _networkService.GetWindowsVersionLabel(),
            IpAddress = _networkService.GetPrimaryLocalIPv4()?.ToString() ?? "127.0.0.1",
            TransferPort = 45821,
            IsLocalDevice = true,
            IsOnline = true,
            IsAvailable = true,
            Kind = _networkService.DetectLocalDeviceKind()
        };
    }

    public IReadOnlyList<Device> GetCurrentDevices()
    {
        var list = new List<Device> { LocalDevice };
        list.AddRange(_peers.Values
            .OrderByDescending(d => d.IsOnline)
            .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase));
        return list;
    }

    public async Task StartAsync(AppSettings settings, string certificateThumbprint, CancellationToken cancellationToken = default)
    {
        await StopAsync().ConfigureAwait(false);

        _settings = settings;
        _certThumbprint = certificateThumbprint;

        LocalDevice = new Device
        {
            Id = settings.DeviceId,
            Name = string.IsNullOrWhiteSpace(settings.DisplayName) ? Environment.MachineName : settings.DisplayName,
            OsVersion = _networkService.GetWindowsVersionLabel(),
            IpAddress = _networkService.GetPrimaryLocalIPv4()?.ToString() ?? "127.0.0.1",
            TransferPort = settings.TransferPort,
            CertificateThumbprint = certificateThumbprint,
            IsLocalDevice = true,
            IsOnline = true,
            IsAvailable = _isAvailable,
            Kind = _networkService.DetectLocalDeviceKind()
        };

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        _listenerClient = new UdpClient(AddressFamily.InterNetwork);
        _listenerClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _listenerClient.EnableBroadcast = true;
        _listenerClient.Client.Bind(new IPEndPoint(IPAddress.Any, settings.DiscoveryPort));

        try
        {
            _listenerClient.JoinMulticastGroup(MulticastGroup);
        }
        catch
        {
            // Multicast join may fail on isolated adapters; broadcast fallback still works.
        }

        _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token), _cts.Token);
        _heartbeatTask = Task.Run(() => HeartbeatLoopAsync(_cts.Token), _cts.Token);

        await SendBeaconAsync("PROBE", _cts.Token).ConfigureAwait(false);
        await SendBeaconAsync("ANNOUNCE", _cts.Token).ConfigureAwait(false);
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_cts is null || _settings is null)
        {
            return;
        }

        await SendBeaconAsync("PROBE", cancellationToken).ConfigureAwait(false);
        await SendBeaconAsync("ANNOUNCE", cancellationToken).ConfigureAwait(false);
        PruneStalePeers();
    }

    public async Task UpdateAvailabilityAsync(bool isAvailable)
    {
        _isAvailable = isAvailable;
        LocalDevice.IsAvailable = isAvailable;
        if (_cts is not null)
        {
            await SendBeaconAsync("ANNOUNCE", _cts.Token).ConfigureAwait(false);
        }
    }

    public async Task StopAsync()
    {
        if (_cts is not null)
        {
            try
            {
                await SendBeaconAsync("GOODBYE", CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Ignore errors while shutting down.
            }

            _cts.Cancel();
        }

        try { _listenerClient?.Close(); } catch { }
        _listenerClient?.Dispose();
        _listenerClient = null;

        if (_listenTask is not null)
        {
            try { await _listenTask.ConfigureAwait(false); } catch { }
        }

        if (_heartbeatTask is not null)
        {
            try { await _heartbeatTask.ConfigureAwait(false); } catch { }
        }

        _cts?.Dispose();
        _cts = null;
        _listenTask = null;
        _heartbeatTask = null;
    }

    private async Task ListenLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listenerClient is not null)
        {
            try
            {
                var result = await _listenerClient.ReceiveAsync(token).ConfigureAwait(false);
                var json = Encoding.UTF8.GetString(result.Buffer);
                var beacon = JsonSerializer.Deserialize<DiscoveryBeacon>(json, JsonOptions);

                if (beacon is null ||
                    !string.Equals(beacon.Protocol, "DROPZONE/1", StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(beacon.DeviceId) ||
                    string.Equals(beacon.DeviceId, LocalDevice.Id, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var senderIp = result.RemoteEndPoint.Address.ToString();

                if (string.Equals(beacon.PacketType, "GOODBYE", StringComparison.OrdinalIgnoreCase))
                {
                    if (_peers.TryGetValue(beacon.DeviceId, out var departing))
                    {
                        departing.IsOnline = false;
                        departing.IsAvailable = false;
                        DeviceWentOffline?.Invoke(this, new DeviceEventArgs { Device = departing });
                    }
                    continue;
                }

                var isNew = false;
                var device = _peers.AddOrUpdate(
                    beacon.DeviceId,
                    _ =>
                    {
                        isNew = true;
                        return new Device
                        {
                            Id = beacon.DeviceId,
                            Name = string.IsNullOrWhiteSpace(beacon.DeviceName) ? senderIp : beacon.DeviceName,
                            OsVersion = string.IsNullOrWhiteSpace(beacon.OsVersion) ? "Windows" : beacon.OsVersion,
                            IpAddress = senderIp,
                            TransferPort = beacon.TransferPort > 0 ? beacon.TransferPort : 45821,
                            CertificateThumbprint = beacon.CertificateThumbprint ?? string.Empty,
                            IsLocalDevice = false,
                            IsOnline = true,
                            IsAvailable = beacon.IsAvailable,
                            Kind = beacon.Kind,
                            LastSeenUtc = DateTime.UtcNow
                        };
                    },
                    (_, existing) =>
                    {
                        existing.Name = string.IsNullOrWhiteSpace(beacon.DeviceName) ? senderIp : beacon.DeviceName;
                        existing.OsVersion = string.IsNullOrWhiteSpace(beacon.OsVersion) ? "Windows" : beacon.OsVersion;
                        existing.IpAddress = senderIp;
                        existing.TransferPort = beacon.TransferPort > 0 ? beacon.TransferPort : 45821;
                        existing.CertificateThumbprint = beacon.CertificateThumbprint ?? string.Empty;
                        existing.IsOnline = true;
                        existing.IsAvailable = beacon.IsAvailable;
                        existing.Kind = beacon.Kind;
                        existing.LastSeenUtc = DateTime.UtcNow;
                        return existing;
                    });

                DeviceDiscoveredOrUpdated?.Invoke(this, new DeviceEventArgs { Device = device });

                if (string.Equals(beacon.PacketType, "PROBE", StringComparison.OrdinalIgnoreCase) && isNew)
                {
                    await SendBeaconAsync("ANNOUNCE", token).ConfigureAwait(false);
                }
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
                // Ignore malformed UDP packets.
            }
        }
    }

    private async Task HeartbeatLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                await SendBeaconAsync("ANNOUNCE", token).ConfigureAwait(false);
                PruneStalePeers();
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    private void PruneStalePeers()
    {
        var now = DateTime.UtcNow;
        foreach (var kvp in _peers)
        {
            var age = now - kvp.Value.LastSeenUtc;
            if (age > TimeSpan.FromSeconds(12) && kvp.Value.IsOnline)
            {
                kvp.Value.IsOnline = false;
                kvp.Value.IsAvailable = false;
                DeviceWentOffline?.Invoke(this, new DeviceEventArgs { Device = kvp.Value });
            }
            else if (age > TimeSpan.FromSeconds(45))
            {
                _peers.TryRemove(kvp.Key, out _);
            }
        }
    }

    private async Task SendBeaconAsync(string packetType, CancellationToken token)
    {
        if (_settings is null)
        {
            return;
        }

        var beacon = new DiscoveryBeacon
        {
            Protocol = "DROPZONE/1",
            PacketType = packetType,
            DeviceId = LocalDevice.Id,
            DeviceName = LocalDevice.Name,
            OsVersion = LocalDevice.OsVersion,
            Kind = LocalDevice.Kind,
            TransferPort = _settings.TransferPort,
            CertificateThumbprint = _certThumbprint,
            IsAvailable = _isAvailable,
            TimestampUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };

        var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(beacon, JsonOptions));

        using var sender = new UdpClient(AddressFamily.InterNetwork);
        sender.EnableBroadcast = true;

        var targets = new HashSet<IPEndPoint>
        {
            new(MulticastGroup, _settings.DiscoveryPort)
        };

        foreach (var broadcast in _networkService.GetBroadcastAddresses())
        {
            targets.Add(new IPEndPoint(broadcast, _settings.DiscoveryPort));
        }

        foreach (var endpoint in targets)
        {
            try
            {
                await sender.SendAsync(payload, payload.Length, endpoint).ConfigureAwait(false);
            }
            catch
            {
                // Ignore unreachable interface broadcast errors.
            }
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _listenerClient?.Dispose();
        _cts?.Dispose();
    }

    private sealed class DiscoveryBeacon
    {
        public string Protocol { get; set; } = string.Empty;
        public string PacketType { get; set; } = string.Empty;
        public string DeviceId { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string OsVersion { get; set; } = string.Empty;
        public DeviceKind Kind { get; set; }
        public int TransferPort { get; set; }
        public string? CertificateThumbprint { get; set; }
        public bool IsAvailable { get; set; }
        public long TimestampUtc { get; set; }
    }
}
