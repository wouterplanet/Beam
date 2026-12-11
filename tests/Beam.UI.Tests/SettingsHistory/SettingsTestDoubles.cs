using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Beam.Core.Capture;
using Beam.Core.Cloud;
using Beam.Core.Diagnostics;
using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.UI.Services;
using Beam.UI.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.UI.Tests.SettingsHistory;

/// <summary>Real settings/hotkey/cloud/crash services wired to in-memory fakes, as the DI container would.</summary>
internal sealed class SettingsTestHost : IAsyncDisposable
{
    public SettingsTestHost(BeamSettings? initial = null)
    {
        Store = new SettingsMemoryStore(initial ?? new BeamSettings());
        Settings = new SettingsService(Store, NullLogger<SettingsService>.Instance) { SaveDelay = TimeSpan.FromMilliseconds(1) };
        HotkeyManager = new HotkeyManager(Hotkeys, Settings, Launcher, Notifications, NullLogger<HotkeyManager>.Instance);
        History = new HistoryService(new HistoryMemoryStore(Path.Combine(AppContext.BaseDirectory, "SettingsHistoryTestData", "unused")), Settings, Clock, NullLogger<HistoryService>.Instance);
        Cloud = new CloudShareService(CloudFactory, History, Clipboard, Settings, Clock);
        CrashHandler = new CrashHandler(CrashReports, CrashSubmitter, Settings, Dialogs, Clock, NullLogger<CrashHandler>.Instance);
    }

    public SettingsMemoryStore Store { get; }

    public SettingsService Settings { get; }

    public SettingsFakeHotkeyService Hotkeys { get; } = new();

    public HotkeyManager HotkeyManager { get; }

    public SettingsFakeCredentialStore Credentials { get; } = new();

    public SettingsFakeCloudProviderFactory CloudFactory { get; } = new();

    public HistoryService History { get; }

    public CloudShareService Cloud { get; }

    public SettingsFakeDesktopShortcut Shortcut { get; } = new();

    public SettingsFakeDialogService Dialogs { get; } = new();

    public SettingsFakeWindowManager Windows { get; } = new();

    public SettingsFakeFileLauncher Files { get; } = new();

    public SettingsFakeAppPaths Paths { get; } = new(Path.Combine(AppContext.BaseDirectory, "SettingsHistoryTestData", "paths"));

    public SettingsFakeClock Clock { get; } = new();

    public SettingsFakeCrashReportStore CrashReports { get; } = new();

    public SettingsFakeCrashReportSubmitter CrashSubmitter { get; } = new();

    public CrashHandler CrashHandler { get; }

    public SettingsFakeCaptureLauncher Launcher { get; } = new();

    public SettingsFakeNotifications Notifications { get; } = new();

    public SettingsFakeClipboard Clipboard { get; } = new();

    public SettingsViewModel CreateViewModel(ILogger<SettingsViewModel>? logger = null) => new(
        Settings,
        Credentials,
        Cloud,
        HotkeyManager,
        Shortcut,
        Dialogs,
        Windows,
        Files,
        Paths,
        CrashHandler,
        CrashReports,
        logger ?? NullLogger<SettingsViewModel>.Instance);

    public async ValueTask DisposeAsync()
    {
        await Settings.FlushAsync();
        HotkeyManager.Dispose();
        History.Dispose();
        Settings.Dispose();
    }
}

internal static class SettingsTestWait
{
    /// <summary>Waits (letting the dispatcher run) until <paramref name="condition"/> holds.</summary>
    public static async Task UntilAsync(Func<bool> condition, int timeoutMilliseconds = 5000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > timeoutMilliseconds)
            {
                Assert.Fail("The expected state was not reached in time.");
            }

            await Task.Delay(10);
        }
    }
}

internal sealed class SettingsMemoryStore(BeamSettings initial) : ISettingsStore
{
    private readonly ConcurrentQueue<BeamSettings> _saved = new();

    public string FilePath => "memory://settings.json";

    public IReadOnlyCollection<BeamSettings> Saved => _saved;

    public BeamSettings Load() => initial;

    public Task SaveAsync(BeamSettings settings, CancellationToken cancellationToken = default)
    {
        _saved.Enqueue(settings);
        return Task.CompletedTask;
    }
}

internal sealed class SettingsFakeHotkeyService : IHotkeyService
{
    public event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed
    {
        add { }
        remove { }
    }

    /// <summary>OS-level result per gesture text; anything not listed registers successfully.</summary>
    public Dictionary<string, HotkeyRegistrationStatus> Statuses { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int RegisterCalls { get; private set; }

    public int UnregisterCalls { get; private set; }

    public IReadOnlyDictionary<HotkeyAction, HotkeyGesture> Registered { get; private set; } = new Dictionary<HotkeyAction, HotkeyGesture>();

    public IReadOnlyList<HotkeyRegistrationResult> RegisterAll(IReadOnlyDictionary<HotkeyAction, HotkeyGesture> gestures)
    {
        RegisterCalls++;
        Registered = new Dictionary<HotkeyAction, HotkeyGesture>(gestures);
        return gestures.Select(g => new HotkeyRegistrationResult(g.Key, g.Value, Probe(g.Value))).ToList();
    }

    public void UnregisterAll()
    {
        UnregisterCalls++;
        Registered = new Dictionary<HotkeyAction, HotkeyGesture>();
    }

    public HotkeyRegistrationStatus Probe(HotkeyGesture gesture) =>
        Statuses.TryGetValue(gesture.ToString(), out var status) ? status : HotkeyRegistrationStatus.Registered;

    public void Dispose()
    {
    }
}

internal sealed class SettingsFakeCredentialStore : ICredentialStore
{
    public Dictionary<string, string> Secrets { get; } = new(StringComparer.Ordinal);

    public bool FailWrites { get; set; }

    public string? Read(string name) => Secrets.GetValueOrDefault(name);

    public void Write(string name, string secret)
    {
        if (FailWrites)
        {
            throw new InvalidOperationException("The credential store is unavailable.");
        }

        Secrets[name] = secret;
    }

    public void Delete(string name) => Secrets.Remove(name);

    public int DeleteAll()
    {
        var count = Secrets.Count;
        Secrets.Clear();
        return count;
    }
}

internal sealed class SettingsFakeCloudProvider : ICloudProvider
{
    private readonly ConcurrentQueue<byte[]> _uploads = new();
    private readonly ConcurrentQueue<string> _deleted = new();
    private int _testCalls;

    public string Name => "gateway";

    public CloudLinkPolicy LinkPolicy { get; set; } = new(CloudLinkKind.GatewayEnforced, TimeSpan.FromDays(7), ServerRateLimited: true);

    public string Url { get; set; } = "https://img.example.com/i/abc123.png";

    public string ObjectKey { get; set; } = "i/abc123.png";

    public DateTimeOffset? ExpiresAt { get; set; }

    public Exception? TestError { get; set; }

    public Exception? DeleteError { get; set; }

    /// <summary>When set, the connection test waits for it (to observe the busy state).</summary>
    public TaskCompletionSource? TestGate { get; set; }

    public IReadOnlyCollection<byte[]> Uploads => _uploads;

    public IReadOnlyCollection<string> Deleted => _deleted;

    public int TestCalls => Volatile.Read(ref _testCalls);

    public Task<CloudUploadResult> UploadAsync(byte[] png, CancellationToken cancellationToken)
    {
        _uploads.Enqueue(png);
        return Task.FromResult(new CloudUploadResult(Url, ObjectKey, ExpiresAt));
    }

    public Task DeleteAsync(string objectKey, CancellationToken cancellationToken)
    {
        if (DeleteError is { } error)
        {
            return Task.FromException(error);
        }

        _deleted.Enqueue(objectKey);
        return Task.CompletedTask;
    }

    public async Task TestConnectionAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _testCalls);
        if (TestGate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken);
        }

        if (TestError is { } error)
        {
            throw error;
        }
    }
}

internal sealed class SettingsFakeCloudProviderFactory : ICloudProviderFactory
{
    /// <summary>The configured provider, or null when cloud sharing is not configured.</summary>
    public ICloudProvider? Provider { get; set; }

    public ICloudProvider? Create() => Provider;
}

internal sealed class SettingsFakeDesktopShortcut : IDesktopShortcutService
{
    public bool Exists { get; set; }

    public bool FailCreate { get; set; }

    public void Create()
    {
        if (FailCreate)
        {
            throw new UnauthorizedAccessException("The desktop is not writable.");
        }

        Exists = true;
    }

    public void Remove() => Exists = false;
}

internal sealed class SettingsFakeDialogService : IDialogService
{
    public bool ConfirmResult { get; set; } = true;

    /// <summary>Whether the fake upload dialog presses "Upload" (runs the upload) or cancels.</summary>
    public bool RunUpload { get; set; } = true;

    public List<(string Title, string Message)> Confirmations { get; } = [];

    public int UploadDialogs { get; private set; }

    public CloudLinkPolicy? LastUploadPolicy { get; private set; }

    public Avalonia.PixelSize? LastPreviewSize { get; private set; }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText, Window? owner = null)
    {
        Confirmations.Add((title, message));
        return Task.FromResult(ConfirmResult);
    }

    public Task AlertAsync(string title, string message, Window? owner = null) => Task.CompletedTask;

    public async Task<HistoryEntry?> ConfirmUploadAsync(Bitmap preview, CloudLinkPolicy? policy, Func<CancellationToken, Task<HistoryEntry>> upload, Window? owner = null)
    {
        UploadDialogs++;
        LastUploadPolicy = policy;
        LastPreviewSize = preview.PixelSize;
        return RunUpload ? await upload(CancellationToken.None) : null;
    }
}

internal sealed class SettingsFakeWindowManager : IWindowManager
{
    public bool OverlayActive { get; set; }

    public List<SettingsSection> SettingsShown { get; } = [];

    public int HistoryShown { get; private set; }

    public int AboutShown { get; private set; }

    public void ShowSettings(SettingsSection section = SettingsSection.General) => SettingsShown.Add(section);

    public void ShowHistory() => HistoryShown++;

    public void ShowAbout() => AboutShown++;
}

internal sealed class SettingsFakeFileLauncher : IFileLauncher
{
    private readonly ConcurrentQueue<string> _selected = new();
    private readonly ConcurrentQueue<string> _folders = new();

    public bool Fail { get; set; }

    public IReadOnlyCollection<string> Selected => _selected;

    public IReadOnlyCollection<string> Folders => _folders;

    public void OpenFolderAndSelect(string filePath)
    {
        ThrowIfFailing();
        _selected.Enqueue(filePath);
    }

    public void OpenFolder(string folderPath)
    {
        ThrowIfFailing();
        _folders.Enqueue(folderPath);
    }

    public void OpenUrl(Uri url) => ThrowIfFailing();

    private void ThrowIfFailing()
    {
        if (Fail)
        {
            throw new IOException("Explorer is unavailable.");
        }
    }
}

internal sealed class SettingsFakeAppPaths(string root) : IAppPaths
{
    public bool IsPortable => false;

    public string ExecutableDirectory => root;

    public string SettingsFile => Path.Combine(root, "settings.json");

    public bool SettingsUseFallbackLocation => false;

    public string DataDirectory => Path.Combine(root, "data");

    public string HistoryDirectory => Path.Combine(root, "data", "history");

    public string LogsDirectory => Path.Combine(root, "data", "logs");

    public string CrashDirectory => Path.Combine(root, "data", "crash");

    public string TempDirectory => Path.Combine(root, "temp");

    public string DefaultSaveFolder => Path.Combine(root, "Pictures", "Beam");
}

internal sealed class SettingsFakeClock : IClock
{
    public DateTimeOffset Now { get; set; } = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
}

internal sealed class SettingsFakeCrashReportStore : ICrashReportStore
{
    private readonly ConcurrentDictionary<string, CrashReport> _reports = new(StringComparer.Ordinal);

    public void SavePending(CrashReport report) => _reports[report.Id] = report;

    public IReadOnlyList<CrashReport> GetPending() => _reports.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();

    public void Delete(string id) => _reports.TryRemove(id, out _);

    public void DeleteAll() => _reports.Clear();
}

internal sealed class SettingsFakeCrashReportSubmitter : ICrashReportSubmitter
{
    public ConcurrentQueue<(CrashReport Report, Uri Endpoint)> Submitted { get; } = new();

    public Task SubmitAsync(CrashReport report, Uri endpoint, CancellationToken cancellationToken)
    {
        Submitted.Enqueue((report, endpoint));
        return Task.CompletedTask;
    }
}

internal sealed class SettingsFakeCaptureLauncher : ICaptureLauncher
{
    public bool IsCaptureActive => false;

    public List<CaptureRequest> Started { get; } = [];

    public List<HistoryEntry> ReEdited { get; } = [];

    /// <summary>When set, re-editing waits for it (to observe the busy state).</summary>
    public TaskCompletionSource? ReEditGate { get; set; }

    public void StartCapture(CaptureRequest request) => Started.Add(request);

    public Task ReEditAsync(HistoryEntry entry)
    {
        ReEdited.Add(entry);
        return ReEditGate?.Task ?? Task.CompletedTask;
    }
}

internal sealed class SettingsFakeNotifications : INotificationService
{
    public ConcurrentQueue<(NotificationKind Kind, string Title, string Message)> Shown { get; } = new();

    public void Show(NotificationKind kind, string title, string message) => Shown.Enqueue((kind, title, message));
}

internal sealed class SettingsFakeClipboard : IClipboardService
{
    private volatile string? _text;

    public string? Text => _text;

    public PixelBuffer? Image { get; private set; }

    public byte[]? Png { get; private set; }

    public bool Unavailable { get; set; }

    public Task SetImageAsync(PixelBuffer image, byte[] png, CancellationToken cancellationToken = default)
    {
        ThrowIfUnavailable();
        Image = image;
        Png = png;
        return Task.CompletedTask;
    }

    public Task SetTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ThrowIfUnavailable();
        _text = text;
        return Task.CompletedTask;
    }

    private void ThrowIfUnavailable()
    {
        if (Unavailable)
        {
            throw new ClipboardUnavailableException("The clipboard is locked by another application.");
        }
    }
}

/// <summary>Captures formatted log output so tests can assert that secrets are never logged.</summary>
internal sealed class SettingsRecordingLogger<T> : ILogger<T>
{
    private readonly ConcurrentQueue<string> _lines = new();

    public IReadOnlyCollection<string> Lines => _lines;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        _lines.Enqueue(formatter(state, exception) + " " + exception);
    }
}
