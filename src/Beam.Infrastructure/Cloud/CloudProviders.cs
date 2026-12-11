using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Beam.Core.Cloud;
using Beam.Core.Platform;
using Beam.Core.Settings;

namespace Beam.Infrastructure.Cloud;

/// <summary>
/// Direct Cloudflare R2 upload over the S3 API with SigV4 (EXP-03 option A).
/// Links are presigned GET URLs (max 7 days) or, when configured, public custom-domain URLs whose lifetime
/// depends on a bucket lifecycle rule. Rate limiting is client-side only (see docs/adr/0007-cloud-sharing.md).
/// </summary>
public sealed partial class R2CloudProvider : ICloudProvider
{
    private readonly HttpClient _http;
    private readonly CloudSettings _settings;
    private readonly SigV4.Credentials _credentials;
    private readonly IClock _clock;

    public R2CloudProvider(HttpClient http, CloudSettings settings, string secretAccessKey, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!IsValidAccountId(settings.R2AccountId) || !IsValidBucket(settings.R2Bucket) || string.IsNullOrWhiteSpace(settings.R2AccessKeyId) || string.IsNullOrEmpty(secretAccessKey))
        {
            throw new CloudException(CloudErrorKind.NotConfigured, "R2 settings are incomplete or invalid.");
        }

        _http = http;
        _settings = settings;
        _clock = clock;
        _credentials = new SigV4.Credentials(settings.R2AccessKeyId, secretAccessKey, "auto");
    }

    public string Name => "r2";

    public CloudLinkPolicy LinkPolicy => string.IsNullOrEmpty(_settings.R2PublicBaseUrl)
        ? new CloudLinkPolicy(CloudLinkKind.Presigned, TimeSpan.FromDays(_settings.R2PresignedExpiryDays), ServerRateLimited: false)
        : new CloudLinkPolicy(CloudLinkKind.PublicLifecycle, null, ServerRateLimited: false);

    public static bool IsValidAccountId(string value) => AccountPattern().IsMatch(value);

    public static bool IsValidBucket(string value) => BucketPattern().IsMatch(value);

    public async Task<CloudUploadResult> UploadAsync(byte[] png, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(png);
        var key = CloudObjectKeys.NewKey();
        var now = _clock.Now;
        await PutAsync(key, png, "image/png", now, cancellationToken);
        if (!string.IsNullOrEmpty(_settings.R2PublicBaseUrl))
        {
            return new CloudUploadResult($"{_settings.R2PublicBaseUrl}/{key}", key, null);
        }

        var lifetime = TimeSpan.FromDays(Math.Clamp(_settings.R2PresignedExpiryDays, 1, CloudSettings.MaxPresignedExpiryDays));
        var url = SigV4.Presign("GET", ObjectUri(key), _credentials, now, lifetime);
        return new CloudUploadResult(url.AbsoluteUri, key, now + lifetime);
    }

    public async Task DeleteAsync(string objectKey, CancellationToken cancellationToken)
    {
        using var request = Sign(HttpMethod.Delete, ObjectUri(objectKey), SigV4.EmptyPayloadHash, null, _clock.Now);
        using var response = await SendAsync(request, cancellationToken);

        // S3 returns 204 for deletes, including for keys that no longer exist.
        await EnsureSuccessAsync(response);
    }

    public async Task TestConnectionAsync(CancellationToken cancellationToken)
    {
        var key = "beam-connection-test/" + Guid.NewGuid().ToString("N") + ".txt";
        await PutAsync(key, "Beam connection test"u8.ToArray(), "text/plain", _clock.Now, cancellationToken);
        await DeleteAsync(key, cancellationToken);
    }

    internal Uri ObjectUri(string key) =>
        new($"https://{_settings.R2AccountId}.r2.cloudflarestorage.com/{_settings.R2Bucket}/{SigV4.UriEncode(key, encodeSlash: false)}");

    private async Task PutAsync(string key, byte[] body, string contentType, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var hash = SigV4.Sha256Hex(body);
        using var request = Sign(HttpMethod.Put, ObjectUri(key), hash, contentType, now);
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        using var response = await SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response);
    }

    private HttpRequestMessage Sign(HttpMethod method, Uri uri, string payloadHash, string? contentType, DateTimeOffset now)
    {
        var headers = new Dictionary<string, string> { ["host"] = uri.Host };
        if (contentType is not null)
        {
            headers["content-type"] = contentType;
        }

        var signed = SigV4.SignHeaders(method.Method, uri, headers, payloadHash, _credentials, now);
        var request = new HttpRequestMessage(method, uri);
        foreach (var (name, value) in signed)
        {
            if (name is "host" or "content-type")
            {
                continue;
            }

            request.Headers.TryAddWithoutValidation(name, value);
        }

        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await _http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new CloudException(CloudErrorKind.Network, "Could not reach Cloudflare R2.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CloudException(CloudErrorKind.Network, "The request to Cloudflare R2 timed out.", ex);
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        // S3 error bodies contain a code but never secrets; keep only the code for diagnostics.
        var body = await response.Content.ReadAsStringAsync();
        var code = Regex.Match(body, "<Code>([A-Za-z]+)</Code>", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)).Groups[1].Value;
        var status = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
        throw response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new CloudException(CloudErrorKind.Unauthorized, $"R2 rejected the credentials ({status} {code})."),
            HttpStatusCode.TooManyRequests => new CloudException(CloudErrorKind.RateLimited, "R2 is rate limiting requests."),
            _ when (int)response.StatusCode >= 500 => new CloudException(CloudErrorKind.Server, $"R2 server error ({status})."),
            _ => new CloudException(CloudErrorKind.InvalidResponse, $"R2 request failed ({status} {code})."),
        };
    }

    [GeneratedRegex("^[a-zA-Z0-9]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex AccountPattern();

    [GeneratedRegex("^[a-z0-9][a-z0-9.-]{1,61}[a-z0-9]$", RegexOptions.CultureInvariant)]
    private static partial Regex BucketPattern();
}

/// <summary>
/// Beam upload gateway (EXP-03 option B, cloud/worker): server-side authentication, rate limiting and exact expiry.
/// </summary>
public sealed class GatewayCloudProvider : ICloudProvider
{
    private readonly HttpClient _http;
    private readonly Uri _baseUri;
    private readonly string _apiKey;

    public GatewayCloudProvider(HttpClient http, string gatewayUrl, string apiKey)
    {
        if (!SettingsValidator.IsHttpsUrl(gatewayUrl) || string.IsNullOrEmpty(apiKey))
        {
            throw new CloudException(CloudErrorKind.NotConfigured, "Gateway settings are incomplete or invalid.");
        }

        _http = http;
        _baseUri = new Uri(gatewayUrl.TrimEnd('/') + "/");
        _apiKey = apiKey;
    }

    public string Name => "gateway";

    public CloudLinkPolicy LinkPolicy => new(CloudLinkKind.GatewayEnforced, null, ServerRateLimited: true);

    public async Task<CloudUploadResult> UploadAsync(byte[] png, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_baseUri, "api/v1/images")) { Content = new ByteArrayContent(png) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using var response = await SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        string id, url;
        DateTimeOffset? expires;
        try
        {
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("id", out var idElement) || idElement.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("url", out var urlElement) || urlElement.ValueKind != JsonValueKind.String)
            {
                throw new CloudException(CloudErrorKind.InvalidResponse, "The gateway returned an unexpected response.");
            }

            id = idElement.GetString()!;
            url = urlElement.GetString()!;
            expires = root.TryGetProperty("expiresAt", out var e) && e.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(e.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;
        }
        catch (JsonException ex)
        {
            // Non-JSON bodies (e.g. a captive-portal or proxy HTML page) are a gateway contract violation, not a crash.
            throw new CloudException(CloudErrorKind.InvalidResponse, "The gateway returned an unexpected response.", ex);
        }

        if (id.Length == 0 || !SettingsValidator.IsHttpsUrl(url))
        {
            throw new CloudException(CloudErrorKind.InvalidResponse, "The gateway returned an unexpected response.");
        }

        return new CloudUploadResult(url, id, expires);
    }

    public async Task DeleteAsync(string objectKey, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri(_baseUri, "api/v1/images/" + Uri.EscapeDataString(objectKey)));
        using var response = await SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            await EnsureSuccessAsync(response);
        }
    }

    public async Task TestConnectionAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_baseUri, "api/v1/health"));
        using var response = await SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        try
        {
            return await _http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new CloudException(CloudErrorKind.Network, "Could not reach the upload gateway.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CloudException(CloudErrorKind.Network, "The request to the upload gateway timed out.", ex);
        }
    }

    private static Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return Task.CompletedTask;
        }

        var status = (int)response.StatusCode;
        throw response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new CloudException(CloudErrorKind.Unauthorized, "The gateway rejected the API key."),
            HttpStatusCode.TooManyRequests => new CloudException(CloudErrorKind.RateLimited,
                response.Headers.RetryAfter?.Delta is { } delta
                    ? $"Upload limit reached; retry in {Math.Ceiling(delta.TotalSeconds).ToString(CultureInfo.InvariantCulture)} s."
                    : "Upload limit reached; try again later."),
            HttpStatusCode.RequestEntityTooLarge => new CloudException(CloudErrorKind.InvalidResponse, "The image is larger than the gateway allows."),
            _ when status >= 500 => new CloudException(CloudErrorKind.Server, $"Gateway server error ({status.ToString(CultureInfo.InvariantCulture)})."),
            _ => new CloudException(CloudErrorKind.InvalidResponse, $"Gateway request failed ({status.ToString(CultureInfo.InvariantCulture)})."),
        };
    }
}

/// <summary>Builds the configured provider from settings plus credential-store secrets.</summary>
public sealed class CloudProviderFactory : ICloudProviderFactory
{
    private readonly SettingsService _settings;
    private readonly ICredentialStore _credentials;
    private readonly IClock _clock;
    private readonly HttpClient _http;

    public CloudProviderFactory(SettingsService settings, ICredentialStore credentials, IClock clock, HttpClient http)
    {
        _settings = settings;
        _credentials = credentials;
        _clock = clock;
        _http = http;
    }

    public ICloudProvider? Create()
    {
        var cloud = _settings.Current.Cloud;
        try
        {
            return cloud.Provider switch
            {
                CloudProviderKind.R2Direct when _credentials.Read(CredentialNames.R2SecretAccessKey) is { Length: > 0 } secret
                    => new R2CloudProvider(_http, cloud, secret, _clock),
                CloudProviderKind.Gateway when _credentials.Read(CredentialNames.GatewayApiKey) is { Length: > 0 } key
                    => new GatewayCloudProvider(_http, cloud.GatewayUrl, key),
                _ => null,
            };
        }
        catch (CloudException)
        {
            return null;
        }
    }

    /// <summary>HTTPS-only client with conservative timeouts and no automatic redirects to other schemes.</summary>
    public static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(90) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Beam/" + (typeof(CloudProviderFactory).Assembly.GetName().Version?.ToString(3) ?? "0.0.0"));
        return client;
    }
}
