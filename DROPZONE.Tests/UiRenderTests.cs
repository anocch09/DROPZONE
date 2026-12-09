using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DROPZONE.Data;
using DROPZONE.Services;
using DROPZONE.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace DROPZONE.Tests;

public sealed class UiRenderTests
{
    [Fact]
    public void MainWindow_RendersVisibleTextIconsAndGreenAccents()
    {
        Exception? threadEx = null;
        var brightTextPixels = 0;
        var greenAccentPixels = 0;
        var nonBgPixels = 0;
        var outPng = Path.Combine(Path.GetTempPath(), "dropzone_ui_render_verify.png");

        var thread = new Thread(() =>
        {
            try
            {
                var tempDir = Path.Combine(Path.GetTempPath(), $"dropzone_ui_{Guid.NewGuid():N}");
                Directory.CreateDirectory(tempDir);

                var dbOptions = new DbContextOptionsBuilder<DropzoneDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(tempDir, "ui.db")}")
                    .Options;
                var db = new DatabaseService(dbOptions);
                db.InitializeAsync().GetAwaiter().GetResult();
                var settings = db.GetSettingsAsync().GetAwaiter().GetResult();
                settings.DiscoveryPort = 0;
                settings.TransferPort = 0;
                db.SaveSettingsAsync(settings).GetAwaiter().GetResult();

                var net = new NetworkService(tempDir);
                var fs = new FileService();
                var notif = new NotificationService();
                using var disc = new DeviceDiscoveryService(net);
                using var xfer = new FileTransferService(fs, net, db, notif);

                var devVm = new DeviceViewModel(disc);
                var trVm = new TransferViewModel(db, xfer, fs);
                var homeVm = new HomeViewModel(fs, db, xfer, devVm, trVm);
                var setVm = new SettingsViewModel(db, net, disc);
                var mainVm = new MainViewModel(db, net, disc, xfer, homeVm, devVm, trVm, setVm);

                // Ensure Application resources from App.xaml are loaded once
                if (Application.Current is null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }

                devVm.SyncFromService();
                homeVm.RefreshStorageInfoAsync().GetAwaiter().GetResult();

                var window = new MainWindow(mainVm)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -3200,
                    Top = -3200,
                    ShowInTaskbar = false
                };

                window.Show();
                window.UpdateLayout();

                // Pump dispatcher so bindings and SizeChanged clip apply cleanly
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(350)
                };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    frame.Continue = false;
                };
                timer.Start();
                Dispatcher.PushFrame(frame);

                window.UpdateLayout();

                var width = Math.Max(1, (int)window.ActualWidth);
                var height = Math.Max(1, (int)window.ActualHeight);

                var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(window);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(rtb));
                using (var fsOut = File.Open(outPng, FileMode.Create))
                {
                    encoder.Save(fsOut);
                }

                var stride = width * 4;
                var pixels = new byte[height * stride];
                rtb.CopyPixels(pixels, stride, 0);

                for (var i = 0; i < pixels.Length; i += 4)
                {
                    var b = pixels[i];
                    var g = pixels[i + 1];
                    var r = pixels[i + 2];
                    var a = pixels[i + 3];

                    if (a < 200)
                    {
                        continue;
                    }

                    if (r > 200 && g > 200 && b > 200)
                    {
                        brightTextPixels++;
                    }

                    if (g > 180 && r < 180 && g > b + 15)
                    {
                        greenAccentPixels++;
                    }

                    if (Math.Abs(r - 23) > 8 || Math.Abs(g - 24) > 8 || Math.Abs(b - 23) > 8)
                    {
                        nonBgPixels++;
                    }
                }

                window.Close();
                try { Directory.Delete(tempDir, true); } catch { }
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(threadEx);
        Assert.True(File.Exists(outPng));
        Assert.True(brightTextPixels > 1000, $"Expected visible bright text/icons, found {brightTextPixels}");
        Assert.True(greenAccentPixels > 1500, $"Expected visible green accents, found {greenAccentPixels}");
        Assert.True(nonBgPixels > 20000, $"Expected rich UI surface pixels, found {nonBgPixels}");
    }
}
