using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DROPZONE.Models;
using DROPZONE.Services;

namespace DROPZONE.ViewModels;

public enum MiddleListMode
{
    NearbyDevices = 0,
    YourTransfers = 1
}

public partial class HomeViewModel : ObservableObject
{
    private readonly IFileService _fileService;
    private readonly IDatabaseService _databaseService;
    private readonly IFileTransferService _fileTransferService;

    public DeviceViewModel DevicesVm { get; }
    public TransferViewModel TransfersVm { get; }

    public ObservableCollection<QueuedFileItem> QueuedItems { get; } = new();

    [ObservableProperty]
    private string _availableStorageText = "Calculating...";

    [ObservableProperty]
    private bool _isSearchOpen;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private MiddleListMode _listMode = MiddleListMode.NearbyDevices;

    [ObservableProperty]
    private bool _isDragOver;

    [ObservableProperty]
    private bool _isSending;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public bool HasQueuedItems => QueuedItems.Count > 0;
    public bool HasSelectedRecipient => DevicesVm.SelectedDevice is not null;
    public Device? SelectedRecipient => DevicesVm.SelectedDevice;

    public bool IsDevicesMode => ListMode == MiddleListMode.NearbyDevices;
    public bool IsTransfersMode => ListMode == MiddleListMode.YourTransfers;

    public string SectionTitle => ListMode == MiddleListMode.NearbyDevices
        ? "NEARBY DEVICES"
        : "YOUR TRANSFERS";

    public bool HasRemotePeers => DevicesVm.Devices.Any(d => !d.IsLocalDevice);

    public string QueuedSummaryText
    {
        get
        {
            if (QueuedItems.Count == 0)
            {
                return string.Empty;
            }

            var totalFiles = QueuedItems.Sum(i => i.FileCount);
            var totalBytes = QueuedItems.Sum(i => i.SizeBytes);
            return totalFiles == 1
                ? $"1 item ready ({_fileService.FormatByteSize(totalBytes)})"
                : $"{totalFiles} items ready ({_fileService.FormatByteSize(totalBytes)})";
        }
    }

    public event EventHandler? OpenDeviceSelectionRequested;
    public event EventHandler? OpenTransfersRequested;

    public HomeViewModel(
        IFileService fileService,
        IDatabaseService databaseService,
        IFileTransferService fileTransferService,
        DeviceViewModel devicesVm,
        TransferViewModel transfersVm)
    {
        _fileService = fileService;
        _databaseService = databaseService;
        _fileTransferService = fileTransferService;
        DevicesVm = devicesVm;
        TransfersVm = transfersVm;

        DevicesVm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DeviceViewModel.SelectedDevice))
            {
                OnPropertyChanged(nameof(SelectedRecipient));
                OnPropertyChanged(nameof(HasSelectedRecipient));
            }
        };

        DevicesVm.Devices.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasRemotePeers));
        };

        QueuedItems.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasQueuedItems));
            OnPropertyChanged(nameof(QueuedSummaryText));
        };
    }

    public async Task RefreshStorageInfoAsync()
    {
        var settings = await _databaseService.GetSettingsAsync();
        AvailableStorageText = _fileService.GetAvailableSpaceFormatted(settings.ReceiveDirectory);
    }

    public void AddPaths(IEnumerable<string> paths)
    {
        var inspected = _fileService.InspectPaths(paths);
        foreach (var item in inspected)
        {
            if (QueuedItems.Any(q => string.Equals(q.FullPath, item.FullPath, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            QueuedItems.Add(item);
        }

        if (inspected.Count > 0)
        {
            StatusMessage = string.Empty;
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        if (ListMode == MiddleListMode.NearbyDevices)
        {
            DevicesVm.SearchText = value;
        }
        else
        {
            TransfersVm.SearchQuery = value;
        }
    }

    partial void OnListModeChanged(MiddleListMode value)
    {
        OnPropertyChanged(nameof(IsDevicesMode));
        OnPropertyChanged(nameof(IsTransfersMode));
        OnPropertyChanged(nameof(SectionTitle));

        if (value == MiddleListMode.NearbyDevices)
        {
            DevicesVm.SearchText = SearchText;
        }
        else
        {
            TransfersVm.SearchQuery = SearchText;
            _ = TransfersVm.LoadHistoryAsync();
        }
    }

    [RelayCommand]
    private void PickFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select files to send via DROPZONE",
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog() == true && dialog.FileNames.Length > 0)
        {
            AddPaths(dialog.FileNames);
        }
    }

    [RelayCommand]
    private void PickFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Select folder to send via DROPZONE",
            Multiselect = true
        };

        if (dialog.ShowDialog() == true && dialog.FolderNames.Length > 0)
        {
            AddPaths(dialog.FolderNames);
        }
    }

    [RelayCommand]
    private void RemoveQueuedItem(QueuedFileItem? item)
    {
        if (item is not null)
        {
            QueuedItems.Remove(item);
        }
    }

    [RelayCommand]
    private void ClearQueue()
    {
        QueuedItems.Clear();
    }

    [RelayCommand]
    private async Task RefreshListAsync()
    {
        if (ListMode == MiddleListMode.NearbyDevices)
        {
            await DevicesVm.RefreshCommand.ExecuteAsync(null);
        }
        else
        {
            await TransfersVm.LoadHistoryAsync();
        }
    }

    [RelayCommand]
    private void ToggleListMode()
    {
        ListMode = ListMode == MiddleListMode.NearbyDevices
            ? MiddleListMode.YourTransfers
            : MiddleListMode.NearbyDevices;
    }

    [RelayCommand]
    private void ToggleSearch()
    {
        IsSearchOpen = !IsSearchOpen;
        if (!IsSearchOpen)
        {
            SearchText = string.Empty;
        }
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        if (IsSending)
        {
            return;
        }

        if (QueuedItems.Count == 0)
        {
            PickFiles();
            if (QueuedItems.Count == 0)
            {
                return;
            }
        }

        var recipient = DevicesVm.SelectedDevice;
        if (recipient is null || !recipient.IsOnline || recipient.IsLocalDevice)
        {
            ListMode = MiddleListMode.NearbyDevices;
            if (DevicesVm.Devices.Any(d => !d.IsLocalDevice && d.IsOnline))
            {
                StatusMessage = "Select a recipient device below to send.";
                OpenDeviceSelectionRequested?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                StatusMessage = "No nearby DROPZONE devices online yet.";
            }
            return;
        }

        try
        {
            IsSending = true;
            StatusMessage = $"Connecting to {recipient.Name}...";
            var settings = await _databaseService.GetSettingsAsync();
            var itemsSnapshot = QueuedItems.ToList();
            var result = await _fileTransferService.SendAsync(recipient, itemsSnapshot, settings);

            if (result.Status == TransferStatus.Completed)
            {
                QueuedItems.Clear();
                StatusMessage = $"Sent {result.PrimaryItemName} to {recipient.Name}.";
            }
            else if (result.Status == TransferStatus.Rejected)
            {
                StatusMessage = $"{recipient.Name} declined the transfer.";
            }
            else if (result.Status == TransferStatus.Cancelled)
            {
                StatusMessage = "Transfer cancelled.";
            }
            else
            {
                StatusMessage = result.ErrorMessage ?? "Transfer failed.";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsSending = false;
            await RefreshStorageInfoAsync();
            await TransfersVm.LoadHistoryAsync();
        }
    }

    [RelayCommand]
    private void OpenFullTransfers()
    {
        OpenTransfersRequested?.Invoke(this, EventArgs.Empty);
    }
}
