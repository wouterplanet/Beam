using System.Text.Json;
using Beam.Core.Updates;
using Microsoft.Extensions.Logging;

namespace Beam.Infrastructure.Updates;

/// <summary>
/// Reads published GitHub releases (DST update notifications). Only notifies; never downloads or runs installers.
/// Draft releases are not visible to unauthenticated clients and are therefore never offered.
/// </summary>
public sealed class GitHubUpdateChecker : IUpdateChecker
{
    public const string Repository = "wouterplanet/Beam";
    private readonly HttpClient _http;
    private readonly ILogger<GitHubUpdateChecker> _logger;

    public GitHubUpdateChecker(HttpClient http, ILogger<GitHubUpdateChecker> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<UpdateInfo?> GetLatestAsync(bool includePrerelease, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases?per_page=20");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogInformation("Update check returned {Status}", (int)response.StatusCode);
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return SelectLatest(json.RootElement, includePrerelease);
    }

    internal static UpdateInfo? SelectLatest(JsonElement releases, bool includePrerelease)
    {
        if (releases.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        UpdateInfo? best = null;
        foreach (var r in releases.EnumerateArray())
        {
            if (Bool(r, "draft") || (!includePrerelease && Bool(r, "prerelease")))
            {
                continue;
            }

            if (!r.TryGetProperty("tag_name", out var tag) || !SemVersion.TryParse(tag.GetString(), out var version))
            {
                continue;
            }

            if (!r.TryGetProperty("html_url", out var html) || !Uri.TryCreate(html.GetString(), UriKind.Absolute, out var url)
                || url.Scheme != Uri.UriSchemeHttps || url.Host != "github.com")
            {
                continue;
            }

            var name = r.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } s ? s : version.ToString();
            if (best is null || version > best.Version)
            {
                best = new UpdateInfo(version, url, name);
            }
        }

        return best;
    }

    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
