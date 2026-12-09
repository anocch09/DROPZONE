using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DROPZONE.Models;
using DROPZONE.Services;

namespace DROPZONE.ViewModels;

public enum TransferFilterMode
{
    All = 0,
    Completed = 1,
    Received = 2,
    Sent = 3
}

public partial class ActiveTransferItemViewModel : ObservableObject
{
    public string TransferId { get; }
    public string PeerDeviceName { get; }
    public TransferDirection Direction { get; }

    [ObservableProperty]
    private string _primaryItemName;

    [ObservableProperty]
    private string _currentFileName;

    [ObservableProperty]
    private TransferStatus _status;

    [ObservableProperty]
    private int _completedFiles;

    [ObservableProperty]
    private int _totalFiles;

    [ObservableProperty]
    private long _bytesTransferred;

    [ObservableProperty]
    private long _totalBytes;

    [ObservableProperty]
    private double _progressPercentage;

    [ObservableProperty]
    private string _speedText = "Starting...";

    [ObservableProperty]
    private string _etaText = string.Empty;

    [ObservableProperty]
    private string? _errorMessage;

    public bool IsActive => Status is TransferStatus.PendingApproval or TransferStatus.Transferring;
    public string DirectionArrow => Direction == TransferDirection.Sent ? "↑ Sending to" : "↓ Receiving from";

    public ActiveTransferItemViewModel(TransferProgressEventArgs e)
    {
        TransferId = e.TransferId;
        PeerDeviceName = e.PeerDeviceName;
        Direction = e.Direction;
        _primaryItemName = e.PrimaryItemName;
        _currentFileName = e.CurrentFileName;
        _status = e.Status;
        _completedFiles = e.CompletedFiles;
        _totalFiles = e.TotalFiles;
        _bytesTransferred = e.BytesTransferred;
        _totalBytes = e.TotalBytes;
        _progressPercentage = e.ProgressFraction * 100.0;
    }

    public void Update(TransferProgressEventArgs e, IFileService fileService)
    {
        PrimaryItemName = e.PrimaryItemName;
        CurrentFileName = e.CurrentFileName;
        Status = e.Status;
        CompletedFiles = e.CompletedFiles;
        TotalFiles = e.TotalFiles;
        BytesTransferred = e.BytesTransferred;
        TotalBytes = e.TotalBytes;
        ProgressPercentage = e.ProgressFraction * 100.0;
        ErrorMessage = e.ErrorMessage;

        if (e.Status == TransferStatus.PendingApproval)
        {
            SpeedText = "Waiting for recipient approval...";
            EtaText = string.Empty;
        }
        else if (e.Status == TransferStatus.Transferring)
        {
            SpeedText = e.BytesPerSecond > 0
                ? $"{fileService.FormatByteSize((long)e.BytesPerSecond)}/s"
                : "Transferring...";

            EtaText = e.EstimatedRemaining.TotalSeconds >= 1
                ? $"{(int)e.EstimatedRemaining.TotalMinutes:D2}:{e.EstimatedRemaining.Seconds:D2} left"
                : "Almost done";
        }
        else
        {
            SpeedText = e.Status.ToString();
            EtaText = string.Empty;
        }

        OnPropertyChanged(nameof(IsActive));
    }
}

public partial class TransferViewModel : ObservableObject
{
    private readonly IDatabaseService _databaseService;
    private readonly IFileTransferService _fileTransferService;
    private readonly IFileService _fileService;

    public ObservableCollection<ActiveTransferItemViewModel> ActiveTransfers { get; } = new();
    public ObservableCollection<Transfer> History { get; } = new();

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private TransferFilterMode _filterMode = TransferFilterMode.All;

    [ObservableProperty]
    private bool _hasActiveTransfers;

    [ObservableProperty]
    private bool _isHistoryEmpty = true;

    public TransferViewModel(
        IDatabaseService databaseService,
        IFileTransferService fileTransferService,
        IFileService fileService)
    {
        _databaseService = databaseService;
        _fileTransferService = fileTransferService;
        _fileService = fileService;
    }

    public async Task LoadHistoryAsync()
    {
        TransferDirection? dir = FilterMode switch
        {
            TransferFilterMode.Received => TransferDirection.Received,
            TransferFilterMode.Sent => TransferDirection.Sent,
            _ => null
        };

        var items = await _databaseService.GetTransfersAsync(SearchQuery, dir);
        if (FilterMode == TransferFilterMode.Completed)
        {
            items = items.Where(t => t.Status == TransferStatus.Completed).ToList();
        }

        History.Clear();
        foreach (var item in items)
        {
            History.Add(item);
        }

        IsHistoryEmpty = History.Count == 0;
    }

    public void HandleProgress(TransferProgressEventArgs e)
    {
        var existing = ActiveTransfers.FirstOrDefault(a => a.TransferId == e.TransferId);
        if (existing is null)
        {
            existing = new ActiveTransferItemViewModel(e);
            ActiveTransfers.Insert(0, existing);
        }

        existing.Update(e, _fileService);

        if (!existing.IsActive)
        {
            ActiveTransfers.Remove(existing);
        }

        HasActiveTransfers = ActiveTransfers.Count > 0;
    }

    partial void OnSearchQueryChanged(string value) => _ = LoadHistoryAsync();

    partial void OnFilterModeChanged(TransferFilterMode value) => _ = LoadHistoryAsync();

    [RelayCommand]
    private void SetFilter(string mode)
    {
        if (Enum.TryParse<TransferFilterMode>(mode, ignoreCase: true, out var parsed))
        {
            FilterMode = parsed;
        }
    }

    [RelayCommand]
    private void CancelActiveTransfer(string? transferId)
    {
        if (!string.IsNullOrWhiteSpace(transferId))
        {
            _fileTransferService.CancelTransfer(transferId);
        }
    }

    [RelayCommand]
    private void OpenDestinationFolder(Transfer? transfer)
    {
        if (transfer is null || string.IsNullOrWhiteSpace(transfer.DestinationFolder))
        {
            return;
        }

        if (Directory.Exists(transfer.DestinationFolder))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = transfer.DestinationFolder,
                UseShellExecute = true
            });
        }
    }

    [RelayCommand]
    private async Task DeleteHistoryItemAsync(Transfer? transfer)
    {
        if (transfer is null)
        {
            return;
        }

        await _databaseService.DeleteTransferAsync(transfer.Id);
        await LoadHistoryAsync();
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        await _databaseService.ClearHistoryAsync();
        await LoadHistoryAsync();
    }
}
