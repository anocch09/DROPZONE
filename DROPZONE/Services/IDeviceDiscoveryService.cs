using DROPZONE.Models;

namespace DROPZONE.Services;

public sealed class DeviceEventArgs : EventArgs
{
    public required Device Device { get; init; }
}

public interface IDeviceDiscoveryService : IDisposable
{
    event EventHandler<DeviceEventArgs>? DeviceDiscoveredOrUpdated;
    event EventHandler<DeviceEventArgs>? DeviceWentOffline;

    IReadOnlyList<Device> GetCurrentDevices();
    Device LocalDevice { get; }

    Task StartAsync(AppSettings settings, string certificateThumbprint, CancellationToken cancellationToken = default);
    Task RefreshAsync(CancellationToken cancellationToken = default);
    Task UpdateAvailabilityAsync(bool isAvailable);
    Task StopAsync();
}
