using System.Media;
using System.Windows;
using DROPZONE.Views;

namespace DROPZONE.Services;

public sealed class NotificationService : INotificationService
{
    public Task<IncomingTransferDecision> RequestIncomingTransferApprovalAsync(
        IncomingTransferRequest request,
        CancellationToken cancellationToken = default)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return Task.FromResult(new IncomingTransferDecision(false, request.DefaultDestinationFolder, "UI unavailable"));
        }

        return dispatcher.InvokeAsync(() =>
        {
            try
            {
                SystemSounds.Asterisk.Play();
            }
            catch
            {
                // Ignore audio errors when no audio device is present.
            }

            var dialog = new IncomingTransferWindow(request);
            if (Application.Current?.MainWindow is { IsLoaded: true } mainWindow)
            {
                dialog.Owner = mainWindow;
            }

            using var reg = cancellationToken.Register(() =>
            {
                dispatcher.InvokeAsync(() =>
                {
                    if (dialog.IsVisible)
                    {
                        dialog.DialogResult = false;
                        dialog.Close();
                    }
                });
            });

            var result = dialog.ShowDialog();
            if (result == true && dialog.Accepted)
            {
                return new IncomingTransferDecision(true, dialog.SelectedDestinationFolder);
            }

            return new IncomingTransferDecision(false, dialog.SelectedDestinationFolder, "Declined by receiver");
        }).Task;
    }

    public void NotifyTransferCompleted(string title, string message, bool isSuccess)
    {
        try
        {
            if (isSuccess)
            {
                SystemSounds.Exclamation.Play();
            }
            else
            {
                SystemSounds.Hand.Play();
            }
        }
        catch
        {
            // Ignore audio playback issues.
        }
    }
}
