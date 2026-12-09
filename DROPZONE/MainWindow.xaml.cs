using System.Windows;
using System.Windows.Media;
using DROPZONE.ViewModels;

namespace DROPZONE;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateInnerClip();
        await _viewModel.InitializeAsync();
    }

    private async void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        await _viewModel.ShutdownAsync();
    }

    private void OnSubViewBackRequested(object? sender, EventArgs e)
    {
        _viewModel.NavigateCommand.Execute("Home");
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnInnerContentSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateInnerClip();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            OuterShell.Margin = new Thickness(0);
            OuterShell.CornerRadius = new CornerRadius(0);
        }
        else
        {
            OuterShell.Margin = new Thickness(6);
            OuterShell.CornerRadius = new CornerRadius(26);
        }

        UpdateInnerClip();
    }

    private void UpdateInnerClip()
    {
        if (InnerContentGrid.ActualWidth <= 0 || InnerContentGrid.ActualHeight <= 0)
        {
            return;
        }

        var radius = WindowState == WindowState.Maximized ? 0.0 : 25.0;
        var clip = new RectangleGeometry(
            new Rect(0, 0, InnerContentGrid.ActualWidth, InnerContentGrid.ActualHeight),
            radius,
            radius);
        clip.Freeze();
        InnerContentGrid.Clip = clip;
    }
}
