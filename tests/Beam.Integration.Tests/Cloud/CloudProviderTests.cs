using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Beam.Core.Cloud;
using Beam.Core.Settings;
using Beam.Infrastructure.Cloud;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.Integration.Tests.Cloud;

public sealed class R2CloudProviderTests
{
    private const string Secret = "wJalrXUtnFEMI-test-secret-K7MDENG";
    private static readonly DateTimeOffset Now = new(2024, 5, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeClock _clock = new(Now);

    private static CloudSettings Settings(int expiryDays = 3, string publicBase = "") => new()
    {
        Provider = CloudProviderKind.R2Direct,
        R2AccountId = "abc123",
        R2Bucket = "beam-shots",
        R2AccessKeyId = "AKIDEXAMPLE",
        R2PresignedExpiryDays = expiryDays,
        R2PublicBaseUrl = publicBase,
    };

    private R2CloudProvider Create(MockHttpMessageHandler handler, CloudSettings? settings = null, HttpClient? client = null) =>
        new(client ?? handler.CreateClient(), settings ?? Settings(), Secret, _clock);

    [Fact]
    public async Task Upload_PutsSignedObjectAndReturnsPresignedLink()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK);
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };

        var result = await Create(handler).UploadAsync(png, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal($"https://abc123.r2.cloudflarestorage.com/beam-shots/{result.ObjectKey}", request.Uri.AbsoluteUri);
        Assert.Matches("^i/[A-Za-z0-9_-]{22}\\.png$", result.ObjectKey);
        Assert.Equal("image/png", request.ContentType);
        Assert.Equal(png, request.Body);
        Assert.Equal("20240501T120000Z", request.Header("x-amz-date"));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(png)), request.Header("x-amz-content-sha256"));

        var authorization = request.Header("authorization");
        Assert.NotNull(authorization);
        Assert.StartsWith("AWS4-HMAC-SHA256 Credential=AKIDEXAMPLE/20240501/auto/s3/aws4_request, SignedHeaders=content-type;host;x-amz-content-sha256;x-amz-date, Signature=", authorization, StringComparison.Ordinal);
        Assert.Matches("Signature=[0-9a-f]{64}$", authorization);

        // Verify as the server would: re-sign what was actually sent and compare.
        var expected = SigV4.SignHeaders(
            request.Method.Method,
            request.Uri,
            new Dictionary<string, string> { ["host"] = request.Uri.Host, ["content-type"] = request.ContentType! },
            SigV4.Sha256Hex(request.Body),
            new SigV4.Credentials("AKIDEXAMPLE", Secret, "auto"),
            Now);
        Assert.Equal(expected["authorization"], authorization);

        Assert.StartsWith($"https://abc123.r2.cloudflarestorage.com/beam-shots/{result.ObjectKey}?", result.Url, StringComparison.Ordinal);
        Assert.Contains("X-Amz-Algorithm=AWS4-HMAC-SHA256", result.Url, StringComparison.Ordinal);
        Assert.Contains("X-Amz-Credential=AKIDEXAMPLE%2F20240501%2Fauto%2Fs3%2Faws4_request", result.Url, StringComparison.Ordinal);
        Assert.Contains("X-Amz-Expires=259200", result.Url, StringComparison.Ordinal);
        Assert.Matches("X-Amz-Signature=[0-9a-f]{64}", result.Url);
        Assert.Equal(Now.AddDays(3), result.ExpiresAt);
        Assert.DoesNotContain(Secret, result.Url, StringComparison.Ordinal);
        Assert.DoesNotContain(request.Headers.Values, v => v.Contains(Secret, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(30, 604800, 7)]
    [InlineData(0, 86400, 1)]
    public async Task Upload_ClampsPresignedLifetimeToOneToSevenDays(int configuredDays, int expectedSeconds, int expectedDays)
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK);

        var result = await Create(handler, Settings(configuredDays)).UploadAsync([1], CancellationToken.None);

        Assert.Contains($"X-Amz-Expires={expectedSeconds}", result.Url, StringComparison.Ordinal);
        Assert.Equal(Now.AddDays(expectedDays), result.ExpiresAt);
    }

    [Fact]
    public async Task Upload_WithPublicBaseUrl_ReturnsPublicLinkWithoutExpiry()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK);
        var provider = Create(handler, Settings(publicBase: "https://img.example.com"));

        var result = await provider.UploadAsync([1, 2], CancellationToken.None);

        Assert.Equal($"https://img.example.com/{result.ObjectKey}", result.Url);
        Assert.Null(result.ExpiresAt);
        Assert.Equal(CloudLinkKind.PublicLifecycle, provider.LinkPolicy.Kind);
        Assert.Equal(new CloudLinkPolicy(CloudLinkKind.Presigned, TimeSpan.FromDays(3), false), Create(handler).LinkPolicy);
    }

    [Fact]
    public async Task Delete_SendsSignedDeleteWithEmptyPayloadHash()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        await Create(handler).DeleteAsync("i/abc.png", CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.Equal("https://abc123.r2.cloudflarestorage.com/beam-shots/i/abc.png", request.Uri.AbsoluteUri);
        Assert.Equal(SigV4.EmptyPayloadHash, request.Header("x-amz-content-sha256"));
        Assert.Contains("SignedHeaders=host;x-amz-content-sha256;x-amz-date,", request.Header("authorization"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TestConnection_PutsAndDeletesAProbeObject()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK).Respond(HttpStatusCode.NoContent);

        await Create(handler).TestConnectionAsync(CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        var put = handler.Requests[0];
        var delete = handler.Requests[1];
        Assert.Equal(HttpMethod.Put, put.Method);
        Assert.Equal("text/plain", put.ContentType);
        Assert.StartsWith("/beam-shots/beam-connection-test/", put.Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(HttpMethod.Delete, delete.Method);
        Assert.Equal(put.Uri, delete.Uri);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, CloudErrorKind.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, CloudErrorKind.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests, CloudErrorKind.RateLimited)]
    [InlineData(HttpStatusCode.InternalServerError, CloudErrorKind.Server)]
    [InlineData(HttpStatusCode.ServiceUnavailable, CloudErrorKind.Server)]
    [InlineData(HttpStatusCode.BadRequest, CloudErrorKind.InvalidResponse)]
    [InlineData(HttpStatusCode.NotFound, CloudErrorKind.InvalidResponse)]
    public async Task ErrorStatuses_MapToCloudErrorKinds(HttpStatusCode status, CloudErrorKind expected)
    {
        var handler = new MockHttpMessageHandler().Respond(status, "<Error><Code>SomeCode</Code><Message>private detail</Message></Error>", "application/xml");

        var ex = await Assert.ThrowsAsync<CloudException>(() => Create(handler).UploadAsync([1], CancellationToken.None));

        Assert.Equal(expected, ex.Kind);
        Assert.DoesNotContain("private detail", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AuthErrors_KeepOnlyTheS3ErrorCode()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.Forbidden, "<Error><Code>SignatureDoesNotMatch</Code><Message>The request signature we calculated does not match</Message></Error>", "application/xml");

        var ex = await Assert.ThrowsAsync<CloudException>(() => Create(handler).DeleteAsync("i/x.png", CancellationToken.None));

        Assert.Equal(CloudErrorKind.Unauthorized, ex.Kind);
        Assert.Contains("403 SignatureDoesNotMatch", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("calculated", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TransportFailure_MapsToNetwork()
    {
        var handler = new MockHttpMessageHandler().Throw(new HttpRequestException("No such host is known."));

        var ex = await Assert.ThrowsAsync<CloudException>(() => Create(handler).UploadAsync([1], CancellationToken.None));

        Assert.Equal(CloudErrorKind.Network, ex.Kind);
        Assert.IsType<HttpRequestException>(ex.InnerException);
    }

    [Fact]
    public async Task Timeout_MapsToNetwork()
    {
        var handler = new MockHttpMessageHandler().Hang();
        using var client = handler.CreateClient(TimeSpan.FromMilliseconds(100));

        var ex = await Assert.ThrowsAsync<CloudException>(() => Create(handler, client: client).UploadAsync([1], CancellationToken.None));

        Assert.Equal(CloudErrorKind.Network, ex.Kind);
    }

    [Fact]
    public async Task CallerCancellation_IsNotReportedAsANetworkError()
    {
        var handler = new MockHttpMessageHandler().Hang();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create(handler).UploadAsync([1], cts.Token));

        Assert.True(cts.IsCancellationRequested);
        Assert.IsNotType<CloudException>(ex);
    }

    public static TheoryData<CloudSettings, string> InvalidConfigurations => new()
    {
        { Settings() with { R2AccountId = string.Empty }, Secret },
        { Settings() with { R2AccountId = "abc-123/evil" }, Secret },
        { Settings() with { R2AccountId = new string('a', 65) }, Secret },
        { Settings() with { R2Bucket = "UpperCase" }, Secret },
        { Settings() with { R2Bucket = "ab" }, Secret },
        { Settings() with { R2Bucket = "-leading" }, Secret },
        { Settings() with { R2Bucket = "bucket/../other" }, Secret },
        { Settings() with { R2AccessKeyId = "  " }, Secret },
        { Settings(), string.Empty },
    };

    [Theory]
    [MemberData(nameof(InvalidConfigurations))]
    public void InvalidSettings_AreReportedAsNotConfigured(CloudSettings settings, string secret)
    {
        using var http = new HttpClient();

        var ex = Assert.Throws<CloudException>(() => new R2CloudProvider(http, settings, secret, _clock));

        Assert.Equal(CloudErrorKind.NotConfigured, ex.Kind);
    }

    [Fact]
    public void ObjectUri_PercentEncodesKeysButKeepsSlashes()
    {
        var provider = Create(new MockHttpMessageHandler());

        Assert.Equal("https://abc123.r2.cloudflarestorage.com/beam-shots/i/a%20b%2Bc.png", provider.ObjectUri("i/a b+c.png").AbsoluteUri);
    }
}

public sealed class GatewayCloudProviderTests
{
    private static GatewayCloudProvider Create(MockHttpMessageHandler handler, string url = "https://gw.example.com/beam/") =>
        new(handler.CreateClient(), url, "key-123");

    [Theory]
    [InlineData("https://gw.example.com/beam/")]
    [InlineData("https://gw.example.com/beam")]
    public async Task Upload_PostsPngWithBearerKeyAndParsesResponse(string baseUrl)
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.Created, """{ "id": "abc", "url": "https://gw.example.com/i/abc.png", "expiresAt": "2024-05-02T12:00:00Z" }""");
        var png = new byte[] { 9, 8, 7 };

        var result = await Create(handler, baseUrl).UploadAsync(png, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://gw.example.com/beam/api/v1/images", request.Uri.AbsoluteUri);
        Assert.Equal("Bearer key-123", request.Header("authorization"));
        Assert.Equal("image/png", request.ContentType);
        Assert.Equal(png, request.Body);
        Assert.Equal(new CloudUploadResult("https://gw.example.com/i/abc.png", "abc", new DateTimeOffset(2024, 5, 2, 12, 0, 0, TimeSpan.Zero)), result);
    }

    [Fact]
    public async Task Upload_WithoutExpiry_ReturnsNullExpiresAt()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK, """{ "id": "abc", "url": "https://gw.example.com/i/abc.png" }""");

        var result = await Create(handler).UploadAsync([1], CancellationToken.None);

        Assert.Null(result.ExpiresAt);
    }

    [Theory]
    [InlineData("""{ "id": "abc" }""")]
    [InlineData("""{ "id": "", "url": "https://gw.example.com/i/x.png" }""")]
    [InlineData("""{ "id": "abc", "url": "http://gw.example.com/i/abc.png" }""")]
    [InlineData("""{ "id": "abc", "url": "javascript:alert(1)" }""")]
    [InlineData("""{ "id": 5, "url": "https://gw.example.com/i/abc.png" }""")]
    [InlineData("""{ "id": "abc", "url": null }""")]
    [InlineData("""[ "abc" ]""")]
    [InlineData("<html>proxy login</html>")]
    [InlineData("")]
    public async Task Upload_UnexpectedResponseBody_IsInvalidResponse(string body)
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK, body);

        var ex = await Assert.ThrowsAsync<CloudException>(() => Create(handler).UploadAsync([1], CancellationToken.None));

        Assert.Equal(CloudErrorKind.InvalidResponse, ex.Kind);
    }

    [Fact]
    public async Task RateLimit_ReportsRetryAfter()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.TooManyRequests, configure: r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30)));

        var ex = await Assert.ThrowsAsync<CloudException>(() => Create(handler).UploadAsync([1], CancellationToken.None));

        Assert.Equal(CloudErrorKind.RateLimited, ex.Kind);
        Assert.Contains("retry in 30 s", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, CloudErrorKind.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, CloudErrorKind.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests, CloudErrorKind.RateLimited)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, CloudErrorKind.InvalidResponse)]
    [InlineData(HttpStatusCode.BadGateway, CloudErrorKind.Server)]
    [InlineData(HttpStatusCode.BadRequest, CloudErrorKind.InvalidResponse)]
    public async Task ErrorStatuses_MapToCloudErrorKinds(HttpStatusCode status, CloudErrorKind expected)
    {
        var handler = new MockHttpMessageHandler().Respond(status);

        var ex = await Assert.ThrowsAsync<CloudException>(() => Create(handler).UploadAsync([1], CancellationToken.None));

        Assert.Equal(expected, ex.Kind);
    }

    [Fact]
    public async Task Delete_EscapesKey_AndTreatsNotFoundAsSuccess()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.NotFound);

        await Create(handler).DeleteAsync("i/abc.png", CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.Equal("https://gw.example.com/beam/api/v1/images/i%2Fabc.png", request.Uri.AbsoluteUri);
        Assert.Equal("Bearer key-123", request.Header("authorization"));
    }

    [Fact]
    public async Task Delete_ServerError_Throws()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.InternalServerError);

        var ex = await Assert.ThrowsAsync<CloudException>(() => Create(handler).DeleteAsync("abc", CancellationToken.None));

        Assert.Equal(CloudErrorKind.Server, ex.Kind);
    }

    [Fact]
    public async Task TestConnection_CallsHealthEndpoint()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK).Respond(HttpStatusCode.Unauthorized);
        var provider = Create(handler);

        await provider.TestConnectionAsync(CancellationToken.None);
        var ex = await Assert.ThrowsAsync<CloudException>(() => provider.TestConnectionAsync(CancellationToken.None));

        Assert.Equal(CloudErrorKind.Unauthorized, ex.Kind);
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal(HttpMethod.Get, r.Method);
            Assert.Equal("https://gw.example.com/beam/api/v1/health", r.Uri.AbsoluteUri);
        });
    }

    [Fact]
    public async Task TransportFailure_MapsToNetwork()
    {
        var handler = new MockHttpMessageHandler().Throw(new HttpRequestException("refused"));

        var ex = await Assert.ThrowsAsync<CloudException>(() => Create(handler).UploadAsync([1], CancellationToken.None));

        Assert.Equal(CloudErrorKind.Network, ex.Kind);
    }

    [Theory]
    [InlineData("http://gw.example.com", "key")]
    [InlineData("", "key")]
    [InlineData("not a url", "key")]
    [InlineData("https://gw.example.com", "")]
    public void InvalidSettings_AreReportedAsNotConfigured(string url, string key)
    {
        using var http = new HttpClient();

        var ex = Assert.Throws<CloudException>(() => new GatewayCloudProvider(http, url, key));

        Assert.Equal(CloudErrorKind.NotConfigured, ex.Kind);
    }
}

public sealed class CloudProviderFactoryTests : IDisposable
{
    private readonly InMemoryCredentialStore _credentials = new();
    private readonly HttpClient _http = new();
    private readonly FakeClock _clock = new(DateTimeOffset.UnixEpoch);

    public void Dispose() => _http.Dispose();

    private ICloudProvider? Create(CloudSettings cloud)
    {
        using var settings = new SettingsService(new InMemorySettingsStore(new BeamSettings { Cloud = cloud }), NullLogger<SettingsService>.Instance);
        return new CloudProviderFactory(settings, _credentials, _clock, _http).Create();
    }

    private static CloudSettings R2 => new()
    {
        Provider = CloudProviderKind.R2Direct,
        R2AccountId = "abc123",
        R2Bucket = "beam-shots",
        R2AccessKeyId = "AKID",
    };

    private static CloudSettings Gateway => new() { Provider = CloudProviderKind.Gateway, GatewayUrl = "https://gw.example.com" };

    [Fact]
    public void ProviderNone_ReturnsNullEvenWithSecrets()
    {
        _credentials.Write(CredentialNames.R2SecretAccessKey, "s");
        _credentials.Write(CredentialNames.GatewayApiKey, "k");

        Assert.Null(Create(new CloudSettings()));
    }

    [Fact]
    public void R2_WithSecret_CreatesR2Provider()
    {
        _credentials.Write(CredentialNames.R2SecretAccessKey, "s");

        Assert.IsType<R2CloudProvider>(Create(R2));
    }

    [Fact]
    public void Gateway_WithKey_CreatesGatewayProvider()
    {
        _credentials.Write(CredentialNames.GatewayApiKey, "k");

        Assert.IsType<GatewayCloudProvider>(Create(Gateway));
    }

    [Fact]
    public void MissingOrEmptySecret_ReturnsNull()
    {
        _credentials.Write(CredentialNames.GatewayApiKey, "for-the-other-provider");
        Assert.Null(Create(R2));

        _credentials.Write(CredentialNames.R2SecretAccessKey, string.Empty);
        Assert.Null(Create(R2));
    }

    [Fact]
    public void InvalidProviderSettings_ReturnNullInsteadOfThrowing()
    {
        _credentials.Write(CredentialNames.R2SecretAccessKey, "s");
        _credentials.Write(CredentialNames.GatewayApiKey, "k");

        Assert.Null(Create(R2 with { R2Bucket = "Not Valid" }));
        Assert.Null(Create(Gateway with { GatewayUrl = "http://gw.example.com" }));
    }
}
