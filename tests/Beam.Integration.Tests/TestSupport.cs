using System.Net;
using System.Text;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Microsoft.Win32;

namespace Beam.Integration.Tests;

/// <summary>Unique temporary directory removed on dispose.</summary>
public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "beam-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public string WriteFile(string relativePath, string content = "x")
    {
        var full = Combine(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

public sealed class FakeClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset Now { get; set; } = now;
}

public sealed class InMemorySettingsStore(BeamSettings initial) : ISettingsStore
{
    public string FilePath => "memory://settings.json";

    public BeamSettings Load() => initial;

    public Task SaveAsync(BeamSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class InMemoryCredentialStore : ICredentialStore
{
    public Dictionary<string, string> Secrets { get; } = new(StringComparer.Ordinal);

    public string? Read(string name) => Secrets.TryGetValue(name, out var s) ? s : null;

    public void Write(string name, string secret) => Secrets[name] = secret;

    public void Delete(string name) => Secrets.Remove(name);

    public int DeleteAll()
    {
        var count = Secrets.Count;
        Secrets.Clear();
        return count;
    }
}

public sealed class FakeShortcutService : IDesktopShortcutService
{
    public int RemoveCalls { get; private set; }

    public bool Exists => false;

    public void Create()
    {
    }

    public void Remove() => RemoveCalls++;
}

public sealed record RecordedRequest(HttpMethod Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, string? ContentType, byte[] Body)
{
    public string? Header(string name) => Headers.TryGetValue(name.ToLowerInvariant(), out var v) ? v : null;
}

/// <summary>Records requests (including bodies, captured before the caller disposes them) and replays queued responses.</summary>
public sealed class MockHttpMessageHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _responses = new();

    public List<RecordedRequest> Requests { get; } = [];

    public MockHttpMessageHandler Respond(HttpStatusCode status, string? body = null, string mediaType = "application/json", Action<HttpResponseMessage>? configure = null)
    {
        _responses.Enqueue((_, _) =>
        {
            var response = new HttpResponseMessage(status);
            if (body is not null)
            {
                response.Content = new StringContent(body, Encoding.UTF8, mediaType);
            }

            configure?.Invoke(response);
            return Task.FromResult(response);
        });
        return this;
    }

    public MockHttpMessageHandler Throw(Exception exception)
    {
        _responses.Enqueue((_, _) => Task.FromException<HttpResponseMessage>(exception));
        return this;
    }

    /// <summary>Never completes until the request is cancelled (simulates a hung server).</summary>
    public MockHttpMessageHandler Hang()
    {
        _responses.Enqueue(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("unreachable");
        });
        return this;
    }

    public HttpClient CreateClient(TimeSpan? timeout = null) => new(this, disposeHandler: false) { Timeout = timeout ?? TimeSpan.FromSeconds(30) };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, values) in request.Headers.NonValidated)
        {
            headers[name.ToLowerInvariant()] = values.ToString();
        }

        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        lock (Requests)
        {
            Requests.Add(new RecordedRequest(request.Method, request.RequestUri!, headers, request.Content?.Headers.ContentType?.MediaType, body));
        }

        if (!_responses.TryDequeue(out var next))
        {
            throw new InvalidOperationException("No response queued for " + request.RequestUri);
        }

        var response = await next(request, cancellationToken);
        response.RequestMessage = request;
        return response;
    }
}

/// <summary>Captures one HKCU value and restores it (or removes it) on dispose.</summary>
public sealed class RegistryValueSnapshot : IDisposable
{
    private readonly string _keyPath;
    private readonly string _valueName;
    private readonly object? _value;
    private readonly RegistryValueKind _kind;

    public RegistryValueSnapshot(string keyPath, string valueName)
    {
        _keyPath = keyPath;
        _valueName = valueName;
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        _value = key?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        _kind = _value is null ? RegistryValueKind.String : key!.GetValueKind(valueName);
    }

    public object? Current
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(_keyPath);
            return key?.GetValue(_valueName);
        }
    }

    public void Set(string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(_keyPath, writable: true);
        key.SetValue(_valueName, value, RegistryValueKind.String);
    }

    public void Dispose()
    {
        using var key = Registry.CurrentUser.CreateSubKey(_keyPath, writable: true);
        if (_value is null)
        {
            key.DeleteValue(_valueName, throwOnMissingValue: false);
        }
        else
        {
            key.SetValue(_valueName, _value, _kind);
        }
    }
}

/// <summary>Captures the values of one HKCU key (no subkeys) and restores the key exactly on dispose.</summary>
public sealed class RegistryKeySnapshot : IDisposable
{
    private readonly string _keyPath;
    private readonly List<(string Name, object Value, RegistryValueKind Kind)>? _values;

    public RegistryKeySnapshot(string keyPath)
    {
        _keyPath = keyPath;
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        if (key is not null)
        {
            _values = [.. key.GetValueNames().Select(n => (n, key.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames)!, key.GetValueKind(n)))];
        }
    }

    public bool Exists
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(_keyPath);
            return key is not null;
        }
    }

    public void Create(string valueName, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(_keyPath, writable: true);
        key.SetValue(valueName, value);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_keyPath, throwOnMissingSubKey: false);
        if (_values is null)
        {
            return;
        }

        using var key = Registry.CurrentUser.CreateSubKey(_keyPath, writable: true);
        foreach (var (name, value, kind) in _values)
        {
            key.SetValue(name, value, kind);
        }
    }
}

/// <summary>Tests that mutate shared per-user state (HKCU, clipboard, global hotkeys) run one at a time.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SharedUserStateCollection
{
    public const string Name = "Shared user state";
}
