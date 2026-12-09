using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DROPZONE.Models;
using DROPZONE.ViewModels;

namespace DROPZONE.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
    }

    private HomeViewModel? ViewModel => DataContext as HomeViewModel;

    private void OnDeviceItemClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Device device } && ViewModel is not null)
        {
            ViewModel.DevicesVm.SelectDeviceCommand.Execute(device);
        }
    }

    private void OnDropZoneClick(object sender, MouseButtonEventArgs e)
    {
        ViewModel?.PickFilesCommand.Execute(null);
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        UpdateDragVisual(e, isOver: true);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        UpdateDragVisual(e, isOver: false);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        UpdateDragVisual(e, isOver: false);

        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] droppedPaths &&
            droppedPaths.Length > 0)
        {
            ViewModel?.AddPaths(droppedPaths);
        }

        e.Handled = true;
    }

    private void UpdateDragVisual(DragEventArgs e, bool isOver)
    {
        var hasFiles = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;

        var active = isOver && hasFiles;
        if (ViewModel is not null)
        {
            ViewModel.IsDragOver = active;
        }

        var targetScale = active ? 1.018 : 1.0;
        var anim = new DoubleAnimation(targetScale, TimeSpan.FromMilliseconds(140));
        DropZoneScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        DropZoneScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);

        DropZoneDashedBorder.Stroke = new SolidColorBrush(
            active ? Color.FromRgb(140, 245, 161) : Color.FromRgb(78, 107, 83));
        DropZoneDashedBorder.StrokeThickness = active ? 1.8 : 1.25;
    }
}
