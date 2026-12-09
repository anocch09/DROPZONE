using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DROPZONE.Models;
using DROPZONE.ViewModels;

namespace DROPZONE.Views;

public partial class DeviceSelectionView : UserControl
{
    public event EventHandler? BackRequested;

    public DeviceSelectionView()
    {
        InitializeComponent();
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnDeviceClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Device device } &&
            DataContext is DeviceViewModel vm)
        {
            vm.SelectDeviceCommand.Execute(device);
        }
    }
}
