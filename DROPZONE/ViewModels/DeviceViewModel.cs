using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DROPZONE.Models;
using DROPZONE.Services;

namespace DROPZONE.ViewModels;

public partial class DeviceViewModel : ObservableObject
{
    private readonly IDeviceDiscoveryService _discoveryService;

    public ObservableCollection<Device> Devices { get; } = new();

    [ObservableProperty]
    private Device? _selectedDevice;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _isRefreshing;

    public event EventHandler<Device?>? RecipientConfirmed;

    public DeviceViewModel(IDeviceDiscoveryService discoveryService)
    {
        _discoveryService = discoveryService;
    }

    public void SyncFromService()
    {
        var current = _discoveryService.GetCurrentDevices();
        var filtered = string.IsNullOrWhiteSpace(SearchText)
            ? current
            : current.Where(d =>
                d.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase) ||
                d.OsVersion.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase) ||
                d.IpAddress.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

        var selectedId = SelectedDevice?.Id;

        Devices.Clear();
        foreach (var device in filtered)
        {
            device.IsSelected = !device.IsLocalDevice && string.Equals(device.Id, selectedId, StringComparison.OrdinalIgnoreCase);
            Devices.Add(device);
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        SyncFromService();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsRefreshing)
        {
            return;
        }

        try
        {
            IsRefreshing = true;
            await _discoveryService.RefreshAsync();
            SyncFromService();
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private void SelectDevice(Device? device)
    {
        if (device is null || device.IsLocalDevice || !device.IsOnline)
        {
            return;
        }

        foreach (var item in Devices)
        {
            item.IsSelected = ReferenceEquals(item, device);
        }

        SelectedDevice = device;
        RecipientConfirmed?.Invoke(this, device);
    }
}
