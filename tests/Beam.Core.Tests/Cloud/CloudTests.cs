using System.Text;
using System.Text.RegularExpressions;
using Beam.Core.Cloud;
using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Settings;
using Beam.Core.Tests.TestDoubles;

namespace Beam.Core.Tests.Cloud;

/// <summary>Vectors from the AWS S3 "Signature Version 4 examples" documentation (header and query-string auth).</summary>
public class SigV4Tests
{
    private static readonly SigV4.Credentials Aws = new("AKIAIOSFODNN7EXAMPLE", "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", "us-east-1");
    private static readonly DateTimeOffset Now = new(2013, 5, 24, 0, 0, 0, TimeSpan.Zero);
    private const string Scope = "AKIAIOSFODNN7EXAMPLE/20130524/us-east-1/s3/aws4_request";

    private static string Signature(IReadOnlyDictionary<string, string> signed) =>
        Regex.Match(signed["authorization"], "Signature=([0-9a-f]{64})$").Groups[1].Value;

    [Fact]
    public void GetObject_WithRangeHeader_MatchesAwsExample()
    {
        var signed = SigV4.SignHeaders(
            "GET",
            new Uri("https://examplebucket.s3.amazonaws.com/test.txt"),
            new Dictionary<string, string> { ["Range"] = "bytes=0-9" },
            SigV4.EmptyPayloadHash,
            Aws,
            Now);

        Assert.Equal(
            "AWS4-HMAC-SHA256 Credential=" + Scope + ", SignedHeaders=host;range;x-amz-content-sha256;x-amz-date, Signature=f0e8bdb87c964420e857bd35b5d6ed310bd44f0170aba48dd91039c6036bdb41",
            signed["authorization"]);
        Assert.Equal("20130524T000000Z", signed["x-amz-date"]);
        Assert.Equal("examplebucket.s3.amazonaws.com", signed["host"]);
        Assert.Equal(SigV4.EmptyPayloadHash, signed["x-amz-content-sha256"]);
    }

    [Fact]
    public void GetObject_CanonicalRequestMatchesAwsExample()
    {
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = "examplebucket.s3.amazonaws.com",
            ["range"] = "bytes=0-9",
            ["x-amz-content-sha256"] = SigV4.EmptyPayloadHash,
            ["x-amz-date"] = "20130524T000000Z",
        };

        var canonical = SigV4.BuildCanonicalRequest("get", new Uri("https://examplebucket.s3.amazonaws.com/test.txt"), string.Empty, headers, "host;range;x-amz-content-sha256;x-amz-date", SigV4.EmptyPayloadHash);

        Assert.Equal(
            "GET\n/test.txt\n\nhost:examplebucket.s3.amazonaws.com\nrange:bytes=0-9\nx-amz-content-sha256:e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855\nx-amz-date:20130524T000000Z\n\nhost;range;x-amz-content-sha256;x-amz-date\ne3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            canonical);
    }

    [Fact]
    public void PutObject_MatchesAwsExample()
    {
        var payloadHash = SigV4.Sha256Hex("Welcome to Amazon S3."u8);
        var uri = new Uri("https://examplebucket.s3.amazonaws.com/test$file.text");
        var signed = SigV4.SignHeaders(
            "PUT",
            uri,
            new Dictionary<string, string>
            {
                ["Date"] = "Fri, 24 May 2013 00:00:00 GMT",
                ["x-amz-storage-class"] = "REDUCED_REDUNDANCY",
            },
            payloadHash,
            Aws,
            Now);

        Assert.Equal("44ce7dd67c959e0d3524ffac1771dfbba87d2b6b4b4e99e42034a8b803f8b072", payloadHash);
        Assert.Equal(
            "AWS4-HMAC-SHA256 Credential=" + Scope + ", SignedHeaders=date;host;x-amz-content-sha256;x-amz-date;x-amz-storage-class, Signature=98ad721746da40c64f1a55b78f14c238d841ea1380cd77a1b5971af0ece108bd",
            signed["authorization"]);

        var canonical = SigV4.BuildCanonicalRequest(
            "PUT",
            uri,
            string.Empty,
            new SortedDictionary<string, string>(signed.Where(kv => kv.Key != "authorization").ToDictionary(), StringComparer.Ordinal),
            "date;host;x-amz-content-sha256;x-amz-date;x-amz-storage-class",
            payloadHash);
        Assert.Contains("\n/test%24file.text\n", canonical, StringComparison.Ordinal);
        Assert.Equal("9e0e90d9c76de8fa5b200d8c849cd5b8dc7a3be3951ddb7f6a76b4158342019d", SigV4.Sha256Hex(Encoding.UTF8.GetBytes(canonical)));
    }

    [Fact]
    public void GetBucketLifecycle_MatchesAwsExample()
    {
        var signed = SigV4.SignHeaders("GET", new Uri("https://examplebucket.s3.amazonaws.com/?lifecycle"), new Dictionary<string, string>(), SigV4.EmptyPayloadHash, Aws, Now);

        Assert.Equal("fea454ca298b7da1c68078a5d1bdbfbbe0d65c699e0f91ac7a200a0136783543", Signature(signed));
    }

    [Fact]
    public void ListObjects_WithUnsortedQuery_MatchesAwsExample()
    {
        var signed = SigV4.SignHeaders("GET", new Uri("https://examplebucket.s3.amazonaws.com/?prefix=J&max-keys=2"), new Dictionary<string, string>(), SigV4.EmptyPayloadHash, Aws, Now);

        Assert.Equal("34b48302e7b5fa45bde8084f4b7868a86f0a534bc59db6670ed5711ef69dc6f7", Signature(signed));
    }

    [Fact]
    public void Presign_MatchesAwsQueryStringExample()
    {
        var url = SigV4.Presign("GET", new Uri("https://examplebucket.s3.amazonaws.com/test.txt"), Aws, Now, TimeSpan.FromSeconds(86400));

        Assert.Equal(
            "https://examplebucket.s3.amazonaws.com/test.txt?X-Amz-Algorithm=AWS4-HMAC-SHA256&X-Amz-Credential=AKIAIOSFODNN7EXAMPLE%2F20130524%2Fus-east-1%2Fs3%2Faws4_request&X-Amz-Date=20130524T000000Z&X-Amz-Expires=86400&X-Amz-SignedHeaders=host&X-Amz-Signature=aeeed9bbccd4d02ee5c0109b86d86835f995330da4c265957d157751f604d404",
            url.AbsoluteUri);
    }

    [Theory]
    [InlineData(30, "604800")]
    [InlineData(0, "1")]
    public void Presign_ClampsExpiryToS3Limits(double days, string expected)
    {
        var url = SigV4.Presign("GET", new Uri("https://examplebucket.s3.amazonaws.com/test.txt"), Aws, Now, TimeSpan.FromDays(days));

        Assert.Contains("&X-Amz-Expires=" + expected + "&", url.AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public void Signature_ChangesWithSecretAndTime()
    {
        var uri = new Uri("https://examplebucket.s3.amazonaws.com/test.txt");
        var headers = new Dictionary<string, string>();
        var baseline = Signature(SigV4.SignHeaders("GET", uri, headers, SigV4.EmptyPayloadHash, Aws, Now));

        Assert.NotEqual(baseline, Signature(SigV4.SignHeaders("GET", uri, headers, SigV4.EmptyPayloadHash, Aws with { SecretAccessKey = "other" }, Now)));
        Assert.NotEqual(baseline, Signature(SigV4.SignHeaders("GET", uri, headers, SigV4.EmptyPayloadHash, Aws, Now.AddSeconds(1))));
    }

    [Theory]
    [InlineData("a b/c~d", false, "a%20b/c~d")]
    [InlineData("a b/c~d", true, "a%20b%2Fc~d")]
    [InlineData("é+=*", true, "%C3%A9%2B%3D%2A")]
    [InlineData("AZaz09-_.~", true, "AZaz09-_.~")]
    public void UriEncode_FollowsRfc3986(string input, bool encodeSlash, string expected)
    {
        Assert.Equal(expected, SigV4.UriEncode(input, encodeSlash));
    }

    [Fact]
    public void NonDefaultPort_IsIncludedInHostHeader()
    {
        var signed = SigV4.SignHeaders("GET", new Uri("https://localhost:9000/b/k"), new Dictionary<string, string>(), SigV4.EmptyPayloadHash, Aws, Now);

        Assert.Equal("localhost:9000", signed["host"]);
    }
}

public class CloudObjectKeysTests
{
    [Fact]
    public void NewKey_IsUnguessableBase64UrlUnderPrefix()
    {
        var keys = Enumerable.Range(0, 200).Select(_ => CloudObjectKeys.NewKey()).ToList();

        Assert.All(keys, k => Assert.Matches("^i/[A-Za-z0-9_-]{22}\\.png$", k));
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Base64Url_ReplacesUnsafeCharactersAndPadding()
    {
        Assert.Equal("-_-_", CloudObjectKeys.Base64Url([0xFB, 0xFF, 0xBF]));
        Assert.Equal("AA", CloudObjectKeys.Base64Url([0]));
    }
}

public class ClientUploadThrottleTests
{
    [Fact]
    public void AllowsConfiguredCountPerSlidingMinute()
    {
        var clock = new FakeClock(DateTimeOffset.UnixEpoch);
        var throttle = new ClientUploadThrottle(() => clock.Now);

        Assert.True(throttle.TryAcquire(3, out _));
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(throttle.TryAcquire(3, out _));
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(throttle.TryAcquire(3, out _));

        Assert.False(throttle.TryAcquire(3, out var retryAfter));
        Assert.Equal(TimeSpan.FromSeconds(40), retryAfter);

        clock.Advance(TimeSpan.FromSeconds(39));
        Assert.False(throttle.TryAcquire(3, out retryAfter));
        Assert.Equal(TimeSpan.FromSeconds(1), retryAfter);

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(throttle.TryAcquire(3, out retryAfter));
        Assert.Equal(TimeSpan.Zero, retryAfter);
        Assert.False(throttle.TryAcquire(3, out _));
    }

    [Fact]
    public void DeniedAttemptsDoNotConsumeSlots()
    {
        var clock = new FakeClock(DateTimeOffset.UnixEpoch);
        var throttle = new ClientUploadThrottle(() => clock.Now);
        Assert.True(throttle.TryAcquire(1, out _));

        for (var i = 0; i < 5; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(10));
            Assert.False(throttle.TryAcquire(1, out _));
        }

        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(throttle.TryAcquire(1, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void NonPositiveLimit_IsTreatedAsOne(int perMinute)
    {
        var throttle = new ClientUploadThrottle(() => DateTimeOffset.UnixEpoch);

        Assert.True(throttle.TryAcquire(perMinute, out _));
        Assert.False(throttle.TryAcquire(perMinute, out _));
    }
}

public sealed class CloudShareServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeClipboard _clipboard = new();
    private readonly FakeCloudProvider _provider = new() { ExpiresAt = new DateTimeOffset(2026, 5, 8, 12, 0, 0, TimeSpan.Zero) };
    private readonly DirectoryHistoryStore _store;
    private readonly SettingsService _settings;
    private readonly HistoryService _history;

    public CloudShareServiceTests()
    {
        _store = new DirectoryHistoryStore(_temp.Path);
        _settings = TestServices.Settings(new BeamSettings { Cloud = new CloudSettings { ClientUploadsPerMinute = 2 } });
        _history = TestServices.History(_store, _settings, _clock);
    }

    public void Dispose()
    {
        _history.Dispose();
        _settings.Dispose();
        _temp.Dispose();
    }

    private CloudShareService Create(ICloudProvider? provider) =>
        new(new FakeCloudProviderFactory(provider), _history, _clipboard, _settings, _clock);

    [Fact]
    public async Task NotConfigured_ThrowsNotConfiguredForEveryOperation()
    {
        var service = Create(null);
        var linked = new HistoryEntry { Id = "x", FileName = "x.png", Cloud = new CloudLink { Provider = "fake", Url = "https://u", ObjectKey = "k" } };

        Assert.False(service.IsConfigured);
        Assert.Null(service.CurrentPolicy);
        Assert.Equal(CloudErrorKind.NotConfigured, (await Assert.ThrowsAsync<CloudException>(() => service.UploadNewAsync(Images.Gradient(4, 4), Guid.NewGuid()))).Kind);
        Assert.Equal(CloudErrorKind.NotConfigured, (await Assert.ThrowsAsync<CloudException>(() => service.TestConnectionAsync())).Kind);
        Assert.Equal(CloudErrorKind.NotConfigured, (await Assert.ThrowsAsync<CloudException>(() => service.DeleteRemoteAsync(linked))).Kind);
        Assert.Empty(await _store.GetEntriesAsync());
        Assert.Empty(_clipboard.Texts);
    }

    [Fact]
    public async Task UploadNew_RecordsLinkInHistoryAndCopiesUrl()
    {
        var service = Create(_provider);
        var image = Images.Gradient(12, 8, alpha: 200);

        var entry = await service.UploadNewAsync(image, Guid.NewGuid());

        Assert.True(service.IsConfigured);
        var uploaded = Assert.Single(_provider.Uploads);
        Assert.Equal(image.Data, PngCodec.Decode(uploaded).Data);
        Assert.Equal(new CloudLink { Provider = "fake", Url = "https://cdn.example.com/i/key1.png", ObjectKey = "i/key1.png", UploadedAt = _clock.Now, ExpiresAt = _provider.ExpiresAt }, entry.Cloud);
        Assert.Equal(entry, Assert.Single(await _store.GetEntriesAsync()));
        Assert.Equal(new[] { "https://cdn.example.com/i/key1.png" }, _clipboard.Texts);
    }

    [Fact]
    public async Task Throttle_RejectsUploadsBeyondLimitWithRateLimited()
    {
        var service = Create(_provider);

        await service.UploadNewAsync(Images.Gradient(4, 4), Guid.NewGuid());
        await service.UploadNewAsync(Images.Gradient(5, 4), Guid.NewGuid());
        var ex = await Assert.ThrowsAsync<CloudException>(() => service.UploadNewAsync(Images.Gradient(6, 4), Guid.NewGuid()));

        Assert.Equal(CloudErrorKind.RateLimited, ex.Kind);
        Assert.Contains("60 s", ex.Message, StringComparison.Ordinal);
        Assert.Equal(2, _provider.Uploads.Count);
        Assert.Equal(2, (await _store.GetEntriesAsync()).Count);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await service.UploadNewAsync(Images.Gradient(6, 4), Guid.NewGuid());
        Assert.Equal(3, _provider.Uploads.Count);
    }

    [Fact]
    public async Task UploadExisting_UploadsMetadataFreeReencodeAndUpdatesEntry()
    {
        var service = Create(_provider);
        var image = Images.Gradient(9, 9);
        var png = WithTextChunk(PngCodec.Encode(image), "Author", "Jane Doe");
        var entry = await _history.RecordAsync(Guid.NewGuid(), image, png, e => e);

        var updated = await service.UploadExistingAsync(entry);

        var uploaded = Assert.Single(_provider.Uploads);
        Assert.Contains("tEXt", PngCodec.ListChunks(File.ReadAllBytes(_store.GetImagePath(entry))));
        Assert.Equal(new[] { "IHDR", "IDAT", "IEND" }, PngCodec.ListChunks(uploaded));
        Assert.Equal(image.Data, PngCodec.Decode(uploaded).Data);
        Assert.Equal("i/key1.png", updated.Cloud?.ObjectKey);
        Assert.Equal(updated, Assert.Single(await _store.GetEntriesAsync()));
        Assert.Equal(new[] { "https://cdn.example.com/i/key1.png" }, _clipboard.Texts);
    }

    [Fact]
    public async Task DeleteRemote_DeletesObjectAndClearsLinkButKeepsLocalFile()
    {
        var service = Create(_provider);
        var entry = await service.UploadNewAsync(Images.Gradient(4, 4), Guid.NewGuid());

        var updated = await service.DeleteRemoteAsync(entry);

        Assert.Equal(new[] { "i/key1.png" }, _provider.Deletes);
        Assert.Null(updated.Cloud);
        Assert.Null(Assert.Single(await _store.GetEntriesAsync()).Cloud);
        Assert.True(File.Exists(_store.GetImagePath(entry)));
    }

    [Fact]
    public async Task DeleteRemote_WithoutLinkIsNoOp()
    {
        var service = Create(_provider);
        var entry = new HistoryEntry { Id = "local", FileName = "local.png" };

        Assert.Same(entry, await service.DeleteRemoteAsync(entry));
        Assert.Empty(_provider.Deletes);
        Assert.Equal(0, _store.UpdateCount);
    }

    private static byte[] WithTextChunk(byte[] png, string keyword, string text)
    {
        const int afterIhdr = 8 + 25;
        var data = Encoding.Latin1.GetBytes(keyword + "\0" + text);
        var chunk = new byte[12 + data.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
        "tEXt"u8.CopyTo(chunk.AsSpan(4));
        data.CopyTo(chunk, 8);
        return [.. png.AsSpan(0, afterIhdr), .. chunk, .. png.AsSpan(afterIhdr)];
    }
}
