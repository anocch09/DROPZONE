using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DROPZONE.Models;
using DROPZONE.ViewModels;

namespace DROPZONE.Views;

public partial class TransferView : UserControl
{
    public event EventHandler? BackRequested;

    public TransferView()
    {
        InitializeComponent();
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnTransferRowClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Transfer transfer } &&
            DataContext is TransferViewModel vm)
        {
            vm.OpenDestinationFolderCommand.Execute(transfer);
        }
    }
}
