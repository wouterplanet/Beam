using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.Core.Settings;

namespace Beam.Core.Cloud;

/// <summary>
/// Explicit, user-confirmed uploads (EXP-03..EXP-05, SEC-04). Never called automatically. Uploads only the
/// flattened, metadata-free PNG; the URL is copied to the clipboard and stored in history.
/// </summary>
public sealed class CloudShareService
{
    private readonly ICloudProviderFactory _factory;
    private readonly HistoryService _history;
    private readonly IClipboardService _clipboard;
    private readonly SettingsService _settings;
    private readonly IClock _clock;
    private readonly ClientUploadThrottle _throttle;

    public CloudShareService(ICloudProviderFactory factory, HistoryService history, IClipboardService clipboard, SettingsService settings, IClock clock)
    {
        _factory = factory;
        _history = history;
        _clipboard = clipboard;
        _settings = settings;
        _clock = clock;
        _throttle = new ClientUploadThrottle(() => clock.Now);
    }

    public bool IsConfigured => _factory.Create() is not null;

    public CloudLinkPolicy? CurrentPolicy => _factory.Create()?.LinkPolicy;

    /// <summary>Upload a freshly flattened capture after the user confirmed the preview.</summary>
    public async Task<HistoryEntry> UploadNewAsync(PixelBuffer image, Guid sessionId, CancellationToken cancellationToken = default)
    {
        var png = await Task.Run(() => PngCodec.Encode(image, PngCompression.Optimal), cancellationToken);
        var link = await UploadPngAsync(png, cancellationToken);
        var entry = await _history.RecordAsync(sessionId, image, png, e => e with { Cloud = link }, cancellationToken);
        await _clipboard.SetTextAsync(link.Url, cancellationToken);
        return entry;
    }

    /// <summary>Upload an existing history entry (HIS-04).</summary>
    public async Task<HistoryEntry> UploadExistingAsync(HistoryEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var png = await File.ReadAllBytesAsync(_history.Store.GetImagePath(entry), cancellationToken);

        // Re-encode so that only pixel data is uploaded, even if the file was modified externally.
        var clean = PngCodec.Encode(PngCodec.Decode(png), PngCompression.Optimal);
        var link = await UploadPngAsync(clean, cancellationToken);
        var updated = entry with { Cloud = link };
        await _history.UpdateAsync(updated, cancellationToken);
        await _clipboard.SetTextAsync(link.Url, cancellationToken);
        return updated;
    }

    /// <summary>Manually delete the remote copy (EXP-05). Does not touch local files.</summary>
    public async Task<HistoryEntry> DeleteRemoteAsync(HistoryEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Cloud is null)
        {
            return entry;
        }

        var provider = _factory.Create() ?? throw new CloudException(CloudErrorKind.NotConfigured, "Cloud sharing is not configured.");
        await provider.DeleteAsync(entry.Cloud.ObjectKey, cancellationToken);
        var updated = entry with { Cloud = null };
        await _history.UpdateAsync(updated, cancellationToken);
        return updated;
    }

    public async Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        var provider = _factory.Create() ?? throw new CloudException(CloudErrorKind.NotConfigured, "Cloud sharing is not configured.");
        await provider.TestConnectionAsync(cancellationToken);
    }

    private async Task<CloudLink> UploadPngAsync(byte[] png, CancellationToken cancellationToken)
    {
        var provider = _factory.Create() ?? throw new CloudException(CloudErrorKind.NotConfigured, "Cloud sharing is not configured.");
        if (!_throttle.TryAcquire(_settings.Current.Cloud.ClientUploadsPerMinute, out var retryAfter))
        {
            throw new CloudException(CloudErrorKind.RateLimited, $"Upload limit reached; retry in {Math.Ceiling(retryAfter.TotalSeconds)} s.");
        }

        var result = await provider.UploadAsync(png, cancellationToken);
        return new CloudLink
        {
            Provider = provider.Name,
            Url = result.Url,
            ObjectKey = result.ObjectKey,
            UploadedAt = _clock.Now,
            ExpiresAt = result.ExpiresAt,
        };
    }
}
