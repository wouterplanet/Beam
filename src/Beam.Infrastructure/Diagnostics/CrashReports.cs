using System.Net.Http.Json;
using System.Text.Json;
using Beam.Core.Diagnostics;
using Beam.Core.Platform;
using Beam.Core.Serialization;
using Microsoft.Extensions.Logging;

namespace Beam.Infrastructure.Diagnostics;

/// <summary>Sanitized crash reports kept locally until the user decides to send or discard them (SEC-02).</summary>
public sealed class FileCrashReportStore : ICrashReportStore
{
    private readonly string _directory;
    private readonly ILogger<FileCrashReportStore> _logger;

    public FileCrashReportStore(IAppPaths paths, ILogger<FileCrashReportStore> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _directory = paths.CrashDirectory;
        _logger = logger;
    }

    public void SavePending(CrashReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        Directory.CreateDirectory(_directory);
        File.WriteAllBytes(PathFor(report.Id), JsonSerializer.SerializeToUtf8Bytes(report, BeamJsonContext.Default.CrashReport));
    }

    public IReadOnlyList<CrashReport> GetPending()
    {
        if (!Directory.Exists(_directory))
        {
            return [];
        }

        var list = new List<CrashReport>();
        foreach (var file in Directory.EnumerateFiles(_directory, "crash-*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize(File.ReadAllBytes(file), BeamJsonContext.Default.CrashReport) is { } report)
                {
                    list.Add(report);
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                _logger.LogWarning(ex, "Discarding unreadable crash report");
                TryDelete(file);
            }
        }

        return [.. list.OrderBy(r => r.Timestamp)];
    }

    public void Delete(string id) => TryDelete(PathFor(id));

    public void DeleteAll()
    {
        if (Directory.Exists(_directory))
        {
            foreach (var file in Directory.EnumerateFiles(_directory, "crash-*.json"))
            {
                TryDelete(file);
            }
        }
    }

    private string PathFor(string id) => Path.Combine(_directory, "crash-" + Path.GetFileName(id) + ".json");

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Posts a crash report as JSON to the configured HTTPS endpoint. No endpoint is configured by default.</summary>
public sealed class HttpCrashReportSubmitter : ICrashReportSubmitter
{
    private readonly HttpClient _http;

    public HttpCrashReportSubmitter(HttpClient http)
    {
        _http = http;
    }

    public async Task SubmitAsync(CrashReport report, Uri endpoint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (endpoint.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("Crash reports are only sent over HTTPS.", nameof(endpoint));
        }

        using var response = await _http.PostAsJsonAsync(endpoint, report, BeamJsonContext.Default.CrashReport, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
