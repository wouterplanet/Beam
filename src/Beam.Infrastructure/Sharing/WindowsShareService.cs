using Beam.Core.Platform;
using Microsoft.Extensions.Logging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;

namespace Beam.Infrastructure.Sharing;

/// <summary>Windows share sheet for a PNG file (EXP-01 "share"), anchored to a Beam window.</summary>
public sealed class WindowsShareService : IShareService
{
    private readonly ILogger<WindowsShareService> _logger;

    public WindowsShareService(ILogger<WindowsShareService> logger)
    {
        _logger = logger;
    }

    public bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    /// <summary>Must be called on the thread that owns <paramref name="ownerWindow"/>.</summary>
    public async Task<bool> ShareFileAsync(string filePath, nint ownerWindow, string title, CancellationToken cancellationToken = default)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(filePath));
            cancellationToken.ThrowIfCancellationRequested();
            var manager = DataTransferManagerInterop.GetForWindow(ownerWindow);
            TypedEventHandler<DataTransferManager, DataRequestedEventArgs>? handler = null;
            handler = (sender, args) =>
            {
                sender.DataRequested -= handler;
                args.Request.Data.Properties.Title = title;
                args.Request.Data.SetStorageItems([file], readOnly: true);
            };
            manager.DataRequested += handler;
            DataTransferManagerInterop.ShowShareUIForWindow(ownerWindow);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Opening the Windows share sheet failed");
            return false;
        }
    }
}
