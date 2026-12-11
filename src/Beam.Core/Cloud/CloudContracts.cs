using System.Security.Cryptography;

namespace Beam.Core.Cloud;

public sealed record CloudUploadResult(string Url, string ObjectKey, DateTimeOffset? ExpiresAt);

public enum CloudErrorKind
{
    NotConfigured,
    Unauthorized,
    RateLimited,
    Network,
    Server,
    InvalidResponse,
}

public sealed class CloudException(CloudErrorKind kind, string message, Exception? inner = null) : Exception(message, inner)
{
    public CloudErrorKind Kind { get; } = kind;
}

/// <summary>A configured remote image store (EXP-03..EXP-05). Implementations must use HTTPS only.</summary>
public interface ICloudProvider
{
    /// <summary>Stable name stored in history (e.g. "r2", "gateway").</summary>
    string Name { get; }

    /// <summary>Human-readable limitations shown before upload (e.g. link lifetime).</summary>
    CloudLinkPolicy LinkPolicy { get; }

    Task<CloudUploadResult> UploadAsync(byte[] png, CancellationToken cancellationToken);

    Task DeleteAsync(string objectKey, CancellationToken cancellationToken);

    Task TestConnectionAsync(CancellationToken cancellationToken);
}

public enum CloudLinkKind
{
    /// <summary>Presigned URL that stops working after <see cref="CloudLinkPolicy.LinkLifetime"/>.</summary>
    Presigned,

    /// <summary>Public custom-domain URL; expiry relies on a bucket lifecycle rule (approximate).</summary>
    PublicLifecycle,

    /// <summary>Gateway-controlled URL with exact server-enforced expiry.</summary>
    GatewayEnforced,
}

public sealed record CloudLinkPolicy(CloudLinkKind Kind, TimeSpan? LinkLifetime, bool ServerRateLimited);

public interface ICloudProviderFactory
{
    /// <summary>Returns null when cloud sharing is not configured (feature disabled until configured).</summary>
    ICloudProvider? Create();
}

public static class CloudObjectKeys
{
    /// <summary>Unguessable object key: 128 random bits, base64url (22 chars), under the "i/" prefix.</summary>
    public static string NewKey()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        return "i/" + Base64Url(bytes) + ".png";
    }

    public static string Base64Url(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>
/// Client-side upload throttle. This protects against accidental repeated uploads only;
/// it is NOT server-side rate limiting (see docs/adr/0007-cloud-sharing.md).
/// </summary>
public sealed class ClientUploadThrottle(Func<DateTimeOffset> now)
{
    private readonly Queue<DateTimeOffset> _recent = new();
    private readonly Lock _gate = new();

    public bool TryAcquire(int perMinute, out TimeSpan retryAfter)
    {
        lock (_gate)
        {
            var t = now();
            while (_recent.Count > 0 && t - _recent.Peek() >= TimeSpan.FromMinutes(1))
            {
                _recent.Dequeue();
            }

            if (_recent.Count >= Math.Max(1, perMinute))
            {
                retryAfter = TimeSpan.FromMinutes(1) - (t - _recent.Peek());
                return false;
            }

            _recent.Enqueue(t);
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }
}

public static class CredentialNames
{
    public const string Prefix = "Beam:";
    public const string R2SecretAccessKey = Prefix + "R2SecretAccessKey";
    public const string GatewayApiKey = Prefix + "GatewayApiKey";
}
