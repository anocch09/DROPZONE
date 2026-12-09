using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DROPZONE.Services;

namespace DROPZONE.ViewModels;

public enum AppViewPage
{
    Home = 0,
    Devices = 1,
    Transfers = 2,
    Settings = 3
}

public partial class MainViewModel : ObservableObject
{
    private readonly IDatabaseService _databaseService;
    private readonly INetworkService _networkService;
    private readonly IDeviceDiscoveryService _discoveryService;
    private readonly IFileTransferService _fileTransferService;

    public HomeViewModel HomeVm { get; }
    public DeviceViewModel DeviceVm { get; }
    public TransferViewModel TransferVm { get; }
    public SettingsViewModel SettingsVm { get; }

    [ObservableProperty]
    private AppViewPage _currentPage = AppViewPage.Home;

    [ObservableProperty]
    private string _bannerMessage = string.Empty;

    public bool IsHomePage => CurrentPage == AppViewPage.Home;
    public bool IsDevicesPage => CurrentPage == AppViewPage.Devices;
    public bool IsTransfersPage => CurrentPage == AppViewPage.Transfers;
    public bool IsSettingsPage => CurrentPage == AppViewPage.Settings;

    public MainViewModel(
        IDatabaseService databaseService,
        INetworkService networkService,
        IDeviceDiscoveryService discoveryService,
        IFileTransferService fileTransferService,
        HomeViewModel homeVm,
        DeviceViewModel deviceVm,
        TransferViewModel transferVm,
        SettingsViewModel settingsVm)
    {
        _databaseService = databaseService;
        _networkService = networkService;
        _discoveryService = discoveryService;
        _fileTransferService = fileTransferService;
        HomeVm = homeVm;
        DeviceVm = deviceVm;
        TransferVm = transferVm;
        SettingsVm = settingsVm;

        _discoveryService.DeviceDiscoveredOrUpdated += (_, _) =>
        {
            Application.Current?.Dispatcher.InvokeAsync(DeviceVm.SyncFromService);
        };

        _discoveryService.DeviceWentOffline += (_, _) =>
        {
            Application.Current?.Dispatcher.InvokeAsync(DeviceVm.SyncFromService);
        };

        _fileTransferService.TransferProgressChanged += (_, e) =>
        {
            Application.Current?.Dispatcher.InvokeAsync(() => TransferVm.HandleProgress(e));
        };

        _fileTransferService.TransferCompleted += (_, _) =>
        {
            Application.Current?.Dispatcher.InvokeAsync(async () =>
            {
                await TransferVm.LoadHistoryAsync();
                await HomeVm.RefreshStorageInfoAsync();
            });
        };

        HomeVm.OpenDeviceSelectionRequested += (_, _) => CurrentPage = AppViewPage.Devices;
        HomeVm.OpenTransfersRequested += (_, _) => CurrentPage = AppViewPage.Transfers;
        DeviceVm.RecipientConfirmed += (_, _) => CurrentPage = AppViewPage.Home;
        SettingsVm.BackRequested += (_, _) => CurrentPage = AppViewPage.Home;
        SettingsVm.SettingsSaved += (_, _) =>
        {
            _ = HomeVm.RefreshStorageInfoAsync();
            DeviceVm.SyncFromService();
            CurrentPage = AppViewPage.Home;
        };
    }

    partial void OnCurrentPageChanged(AppViewPage value)
    {
        OnPropertyChanged(nameof(IsHomePage));
        OnPropertyChanged(nameof(IsDevicesPage));
        OnPropertyChanged(nameof(IsTransfersPage));
        OnPropertyChanged(nameof(IsSettingsPage));

        if (value == AppViewPage.Transfers)
        {
            _ = TransferVm.LoadHistoryAsync();
        }
        else if (value == AppViewPage.Settings)
        {
            _ = SettingsVm.LoadAsync();
        }
    }

    public async Task InitializeAsync()
    {
        await _databaseService.InitializeAsync();
        var settings = await _databaseService.GetSettingsAsync();

        var cert = _networkService.GetOrCreateIdentityCertificate(settings.DeviceId, settings.DisplayName);
        var thumbprint = _networkService.GetCertificateThumbprint(cert);

        try
        {
            await _fileTransferService.StartServerAsync(settings);
        }
        catch (System.Net.Sockets.SocketException)
        {
            // Fallback to an ephemeral TCP port if the configured port is occupied.
            var fallback = new Models.AppSettings
            {
                Id = settings.Id,
                DeviceId = settings.DeviceId,
                DisplayName = settings.DisplayName,
                ReceiveDirectory = settings.ReceiveDirectory,
                DiscoveryPort = settings.DiscoveryPort,
                TransferPort = 0,
                OverwritePolicy = settings.OverwritePolicy
            };
            await _fileTransferService.StartServerAsync(fallback);
            settings.TransferPort = _fileTransferService.ListeningPort;
        }

        try
        {
            await _discoveryService.StartAsync(settings, thumbprint);
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            HomeVm.StatusMessage = $"Discovery port {settings.DiscoveryPort} unavailable: {ex.Message}";
        }

        DeviceVm.SyncFromService();
        await HomeVm.RefreshStorageInfoAsync();
        await TransferVm.LoadHistoryAsync();
    }

    public async Task ShutdownAsync()
    {
        await _discoveryService.StopAsync();
        await _fileTransferService.StopServerAsync();
    }

    [RelayCommand]
    private void Navigate(string page)
    {
        if (Enum.TryParse<AppViewPage>(page, ignoreCase: true, out var parsed))
        {
            CurrentPage = parsed;
        }
    }
}
