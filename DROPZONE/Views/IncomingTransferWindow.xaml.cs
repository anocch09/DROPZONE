using System.IO;
using System.Windows;
using System.Windows.Input;
using DROPZONE.Services;

namespace DROPZONE.Views;

public partial class IncomingTransferWindow : Window
{
    public bool Accepted { get; private set; }
    public string SelectedDestinationFolder { get; private set; }

    public IncomingTransferWindow(IncomingTransferRequest request)
    {
        InitializeComponent();

        SelectedDestinationFolder = request.DefaultDestinationFolder;
        DestinationBox.Text = SelectedDestinationFolder;

        SenderNameText.Text = $"{request.SenderName} wants to send files";
        SenderDetailsText.Text = $"{request.SenderOsVersion}  ·  {request.SenderIpAddress}";

        var shortFp = request.SenderCertThumbprint.Length >= 12
            ? request.SenderCertThumbprint[..12]
            : request.SenderCertThumbprint;

        TrustBadgeText.Text = request.IsPreviouslyTrusted
            ? $"✓ Verified peer (TLS {shortFp})"
            : $"TLS Fingerprint: {shortFp}";

        var sizeFormatted = new FileService().FormatByteSize(request.TotalBytes);
        FilesSummaryText.Text = request.Files.Count == 1
            ? $"1 file · {sizeFormatted}"
            : $"{request.Files.Count} files · {sizeFormatted}";

        FilesList.ItemsSource = request.Files;
    }

    private void OnDragWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnBrowseDestination(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose destination folder for incoming transfer",
            InitialDirectory = Directory.Exists(SelectedDestinationFolder)
                ? SelectedDestinationFolder
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            SelectedDestinationFolder = dialog.FolderName;
            DestinationBox.Text = SelectedDestinationFolder;
        }
    }

    private void OnAcceptClick(object sender, RoutedEventArgs e)
    {
        Accepted = true;
        DialogResult = true;
        Close();
    }

    private void OnRejectClick(object sender, RoutedEventArgs e)
    {
        Accepted = false;
        DialogResult = false;
        Close();
    }
}
