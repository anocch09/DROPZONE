using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DROPZONE.Models;
using DROPZONE.Services;

namespace DROPZONE.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly IDatabaseService _databaseService;
    private readonly INetworkService _networkService;
    private readonly IDeviceDiscoveryService _discoveryService;

    private AppSettings _currentSettings = new();

    [ObservableProperty]
    private string _displayName = Environment.MachineName;

    [ObservableProperty]
    private string _receiveDirectory = string.Empty;

    [ObservableProperty]
    private int _discoveryPort = 45820;

    [ObservableProperty]
    private int _transferPort = 45821;

    [ObservableProperty]
    private bool _autoRenameOnConflict = true;

    [ObservableProperty]
    private string _certificateFingerprint = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public event EventHandler<AppSettings>? SettingsSaved;
    public event EventHandler? BackRequested;

    public SettingsViewModel(
        IDatabaseService databaseService,
        INetworkService networkService,
        IDeviceDiscoveryService discoveryService)
    {
        _databaseService = databaseService;
        _networkService = networkService;
        _discoveryService = discoveryService;
    }

    public async Task LoadAsync()
    {
        _currentSettings = await _databaseService.GetSettingsAsync();
        DisplayName = _currentSettings.DisplayName;
        ReceiveDirectory = _currentSettings.ReceiveDirectory;
        DiscoveryPort = _currentSettings.DiscoveryPort;
        TransferPort = _currentSettings.TransferPort;
        AutoRenameOnConflict = _currentSettings.OverwritePolicy == OverwritePolicy.AutoRename;

        var cert = _networkService.GetOrCreateIdentityCertificate(_currentSettings.DeviceId, _currentSettings.DisplayName);
        var fp = _networkService.GetCertificateThumbprint(cert);
        CertificateFingerprint = string.Join(":", Enumerable.Range(0, Math.Min(16, fp.Length / 2)).Select(i => fp.Substring(i * 2, 2)));
        StatusMessage = string.Empty;
    }

    [RelayCommand]
    private void BrowseReceiveFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose default DROPZONE receive folder",
            InitialDirectory = Directory.Exists(ReceiveDirectory)
                ? ReceiveDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            ReceiveDirectory = dialog.FolderName;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (string.IsNullOrWhiteSpace(ReceiveDirectory))
        {
            StatusMessage = "Please select a valid receive folder.";
            return;
        }

        Directory.CreateDirectory(ReceiveDirectory);

        _currentSettings.DisplayName = string.IsNullOrWhiteSpace(DisplayName)
            ? Environment.MachineName
            : DisplayName.Trim();
        _currentSettings.ReceiveDirectory = ReceiveDirectory.Trim();
        _currentSettings.DiscoveryPort = Math.Clamp(DiscoveryPort, 1024, 65535);
        _currentSettings.TransferPort = Math.Clamp(TransferPort, 1024, 65535);
        _currentSettings.OverwritePolicy = AutoRenameOnConflict
            ? OverwritePolicy.AutoRename
            : OverwritePolicy.Prompt;

        await _databaseService.SaveSettingsAsync(_currentSettings);
        var cert = _networkService.GetOrCreateIdentityCertificate(_currentSettings.DeviceId, _currentSettings.DisplayName);
        var thumbprint = _networkService.GetCertificateThumbprint(cert);
        await _discoveryService.StartAsync(_currentSettings, thumbprint);

        StatusMessage = "Settings saved.";
        SettingsSaved?.Invoke(this, _currentSettings);
    }

    [RelayCommand]
    private void GoBack()
    {
        BackRequested?.Invoke(this, EventArgs.Empty);
    }
}
