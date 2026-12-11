using System.Buffers;
using Beam.Core.Annotations;
using Microsoft.Extensions.Logging;

namespace Beam.Core.Settings;

public sealed record SettingsError(string Code, string? Detail = null);

public sealed record SettingsValidationResult(BeamSettings Normalized, IReadOnlyList<SettingsError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

public static class SettingsValidator
{
    public const string HotkeyInvalid = "HotkeyInvalid";
    public const string HotkeyDuplicate = "HotkeyDuplicate";
    public const string UrlNotHttps = "UrlNotHttps";
    public const string SaveFolderInvalid = "SaveFolderInvalid";
    public const string SaveFolderInvalidCharacters = "SaveFolderInvalidCharacters";
    public const string WatermarkColorInvalid = "WatermarkColorInvalid";

    // Characters Windows does not allow in folder names. The root is skipped: \\?\C:\ legitimately contains '?' and ':'.
    private static readonly SearchValues<char> InvalidFolderNameChars = SearchValues.Create(
        [.. Path.GetInvalidPathChars(), .. Enumerable.Range(0, 32).Select(c => (char)c), '<', '>', ':', '"', '|', '?', '*']);

    /// <summary>Clamp numeric ranges and report values that cannot be applied.</summary>
    public static SettingsValidationResult Validate(BeamSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var errors = new List<SettingsError>();

        var watermark = s.Watermark with
        {
            FontSize = Math.Clamp(double.IsFinite(s.Watermark.FontSize) ? s.Watermark.FontSize : 24, 8, 200),
            Opacity = Math.Clamp(double.IsFinite(s.Watermark.Opacity) ? s.Watermark.Opacity : 0.6, 0.05, 1),
            Text = s.Watermark.Text.Length > 200 ? s.Watermark.Text[..200] : s.Watermark.Text,
        };
        if (!ArgbColor.TryParse(watermark.Color, out _))
        {
            errors.Add(new SettingsError(WatermarkColorInvalid));
        }

        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            var text = s.Hotkeys.Get(action);
            if (!string.IsNullOrWhiteSpace(text) && !HotkeyGesture.TryParse(text, out _))
            {
                errors.Add(new SettingsError(HotkeyInvalid, action.ToString()));
            }
        }

        foreach (var conflict in HotkeyConflictDetector.FindInternalConflicts(s.Hotkeys.ToGestures()))
        {
            errors.Add(new SettingsError(HotkeyDuplicate, $"{conflict.First}/{conflict.Second}"));
        }

        foreach (var url in new[] { s.Cloud.R2PublicBaseUrl, s.Cloud.GatewayUrl, s.Privacy.CrashReportEndpoint })
        {
            if (!string.IsNullOrWhiteSpace(url) && !IsHttpsUrl(url))
            {
                errors.Add(new SettingsError(UrlNotHttps, url));
            }
        }

        if (!string.IsNullOrWhiteSpace(s.SaveFolder))
        {
            if (!Path.IsPathFullyQualified(s.SaveFolder))
            {
                errors.Add(new SettingsError(SaveFolderInvalid, s.SaveFolder));
            }
            else if (HasInvalidFolderNameChars(s.SaveFolder))
            {
                errors.Add(new SettingsError(SaveFolderInvalidCharacters, s.SaveFolder));
            }
        }

        var cloud = s.Cloud with
        {
            R2PresignedExpiryDays = Math.Clamp(s.Cloud.R2PresignedExpiryDays, 1, CloudSettings.MaxPresignedExpiryDays),
            ClientUploadsPerMinute = Math.Clamp(s.Cloud.ClientUploadsPerMinute, 1, 60),
            R2AccountId = s.Cloud.R2AccountId.Trim(),
            R2Bucket = s.Cloud.R2Bucket.Trim(),
            R2AccessKeyId = s.Cloud.R2AccessKeyId.Trim(),
            R2PublicBaseUrl = s.Cloud.R2PublicBaseUrl.Trim().TrimEnd('/'),
            GatewayUrl = s.Cloud.GatewayUrl.Trim().TrimEnd('/'),
        };

        var normalized = s with
        {
            SchemaVersion = BeamSettings.CurrentSchemaVersion,
            HistoryMaxCount = Math.Clamp(s.HistoryMaxCount, BeamSettings.MinHistoryMaxCount, BeamSettings.MaxHistoryMaxCount),
            Watermark = watermark,
            Cloud = cloud,
        };
        return new SettingsValidationResult(normalized, errors);
    }

    public static bool IsHttpsUrl(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(u.Host);

    private static bool HasInvalidFolderNameChars(string path)
    {
        var root = Path.GetPathRoot(path.AsSpan());
        return path.AsSpan(root.Length).IndexOfAny(InvalidFolderNameChars) >= 0;
    }
}

public interface ISettingsStore
{
    /// <summary>Full path of the settings file in use.</summary>
    string FilePath { get; }

    /// <summary>Load settings; returns defaults when missing and recovers from corrupt files.</summary>
    BeamSettings Load();

    Task SaveAsync(BeamSettings settings, CancellationToken cancellationToken = default);
}

public sealed class SettingsChangedEventArgs(BeamSettings previous, BeamSettings current) : EventArgs
{
    public BeamSettings Previous { get; } = previous;
    public BeamSettings Current { get; } = current;
}

/// <summary>Auto-applying settings (V3 default): validated changes take effect immediately and are saved in the background.</summary>
public sealed class SettingsService : IDisposable
{
    private readonly ISettingsStore _store;
    private readonly ILogger<SettingsService> _logger;
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly Lock _gate = new();
    private CancellationTokenSource? _pendingSave;
    private Task _lastSave = Task.CompletedTask;

    public SettingsService(ISettingsStore store, ILogger<SettingsService> logger)
    {
        _store = store;
        _logger = logger;
        Current = SettingsValidator.Validate(store.Load()).Normalized;
    }

    public event EventHandler<SettingsChangedEventArgs>? Changed;

    public BeamSettings Current { get; private set; }

    public TimeSpan SaveDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>Apply a change. Returns validation errors; when any exist the change is rejected.</summary>
    public IReadOnlyList<SettingsError> Update(Func<BeamSettings, BeamSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        BeamSettings previous;
        BeamSettings next;
        lock (_gate)
        {
            previous = Current;
            var result = SettingsValidator.Validate(change(previous));
            if (!result.IsValid)
            {
                return result.Errors;
            }

            next = result.Normalized;
            if (next == previous)
            {
                return [];
            }

            Current = next;
        }

        ScheduleSave();
        Changed?.Invoke(this, new SettingsChangedEventArgs(previous, next));
        return [];
    }

    public void ResetToDefaults() => Update(_ => new BeamSettings());

    public async Task FlushAsync()
    {
        CancellationTokenSource? pending;
        lock (_gate)
        {
            pending = _pendingSave;
            _pendingSave = null;
        }

        if (pending is not null)
        {
            await pending.CancelAsync();
            pending.Dispose();
            await SaveNowAsync(CancellationToken.None);
        }

        await _lastSave;
    }

    public void Dispose()
    {
        _pendingSave?.Dispose();
        _saveLock.Dispose();
    }

    private void ScheduleSave()
    {
        CancellationTokenSource cts;
        lock (_gate)
        {
            _pendingSave?.Cancel();
            _pendingSave?.Dispose();
            _pendingSave = cts = new CancellationTokenSource();
        }

        // Capture the token now: a later Update may dispose this source before the task starts.
        var token = cts.Token;
        _lastSave = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(SaveDelay, token);
                await SaveNowAsync(token);
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private async Task SaveNowAsync(CancellationToken token)
    {
        await _saveLock.WaitAsync(CancellationToken.None);
        try
        {
            await _store.SaveAsync(Current, token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Saving settings failed");
        }
        finally
        {
            _saveLock.Release();
        }
    }
}
