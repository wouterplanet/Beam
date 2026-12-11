using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Beam.Core.Cloud;

/// <summary>AWS Signature Version 4 for S3-compatible APIs (Cloudflare R2 uses region "auto", service "s3").</summary>
public static class SigV4
{
    public const string Algorithm = "AWS4-HMAC-SHA256";
    public const string UnsignedPayload = "UNSIGNED-PAYLOAD";
    public const string EmptyPayloadHash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    public sealed record Credentials(string AccessKeyId, string SecretAccessKey, string Region, string Service = "s3");

    public static string Sha256Hex(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    /// <summary>Sign a request with an Authorization header. <paramref name="headers"/> must contain host; x-amz-date and x-amz-content-sha256 are added.</summary>
    public static IReadOnlyDictionary<string, string> SignHeaders(string method, Uri uri, IReadOnlyDictionary<string, string> headers, string payloadHash, Credentials credentials, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(credentials);
        var amzDate = FormatAmzDate(now);
        var all = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in headers)
        {
            all[k.ToLowerInvariant()] = v;
        }

        all.TryAdd("host", HostHeader(uri));
        all["x-amz-date"] = amzDate;
        all["x-amz-content-sha256"] = payloadHash;

        var signedHeaders = string.Join(';', all.Keys);
        var canonical = BuildCanonicalRequest(method, uri, CanonicalQuery(uri), all, signedHeaders, payloadHash);
        var scope = Scope(now, credentials);
        var signature = Sign(canonical, amzDate, scope, credentials, now);
        var result = new Dictionary<string, string>(all, StringComparer.Ordinal)
        {
            ["authorization"] = $"{Algorithm} Credential={credentials.AccessKeyId}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}",
        };
        return result;
    }

    /// <summary>Presigned URL (query-string authentication). S3 caps expiry at 7 days.</summary>
    public static Uri Presign(string method, Uri uri, Credentials credentials, DateTimeOffset now, TimeSpan expires)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(credentials);
        var seconds = (long)Math.Clamp(expires.TotalSeconds, 1, TimeSpan.FromDays(7).TotalSeconds);
        var amzDate = FormatAmzDate(now);
        var scope = Scope(now, credentials);
        var query = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in ParseQuery(uri.Query))
        {
            query[k] = v;
        }

        query["X-Amz-Algorithm"] = Algorithm;
        query["X-Amz-Credential"] = $"{credentials.AccessKeyId}/{scope}";
        query["X-Amz-Date"] = amzDate;
        query["X-Amz-Expires"] = seconds.ToString(CultureInfo.InvariantCulture);
        query["X-Amz-SignedHeaders"] = "host";
        var canonicalQuery = JoinQuery(query);
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["host"] = HostHeader(uri) };
        var canonical = BuildCanonicalRequest(method, uri, canonicalQuery, headers, "host", UnsignedPayload);
        var signature = Sign(canonical, amzDate, scope, credentials, now);
        var builder = new UriBuilder(uri) { Query = canonicalQuery + "&X-Amz-Signature=" + signature };
        return builder.Uri;
    }

    /// <summary>RFC 3986 encoding as required by SigV4 (unreserved characters kept).</summary>
    public static string UriEncode(string value, bool encodeSlash)
    {
        ArgumentNullException.ThrowIfNull(value);
        var sb = new StringBuilder(value.Length * 2);
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            var c = (char)b;
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '~' || (c == '/' && !encodeSlash))
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return sb.ToString();
    }

    internal static string BuildCanonicalRequest(string method, Uri uri, string canonicalQuery, SortedDictionary<string, string> headers, string signedHeaders, string payloadHash)
    {
        var sb = new StringBuilder();
        sb.Append(method.ToUpperInvariant()).Append('\n');
        sb.Append(UriEncode(Uri.UnescapeDataString(uri.AbsolutePath), encodeSlash: false)).Append('\n');
        sb.Append(canonicalQuery).Append('\n');
        foreach (var (k, v) in headers)
        {
            sb.Append(k).Append(':').Append(string.Join(' ', v.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries))).Append('\n');
        }

        sb.Append('\n').Append(signedHeaders).Append('\n').Append(payloadHash);
        return sb.ToString();
    }

    private static string Sign(string canonicalRequest, string amzDate, string scope, Credentials credentials, DateTimeOffset now)
    {
        var stringToSign = $"{Algorithm}\n{amzDate}\n{scope}\n{Sha256Hex(Encoding.UTF8.GetBytes(canonicalRequest))}";
        var key = HMACSHA256.HashData(Encoding.UTF8.GetBytes("AWS4" + credentials.SecretAccessKey), Encoding.UTF8.GetBytes(FormatDate(now)));
        key = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(credentials.Region));
        key = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(credentials.Service));
        key = HMACSHA256.HashData(key, "aws4_request"u8);
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(stringToSign)));
    }

    private static string Scope(DateTimeOffset now, Credentials c) => $"{FormatDate(now)}/{c.Region}/{c.Service}/aws4_request";

    private static string FormatAmzDate(DateTimeOffset now) => now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string FormatDate(DateTimeOffset now) => now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string HostHeader(Uri uri) => uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port.ToString(CultureInfo.InvariantCulture)}";

    private static string CanonicalQuery(Uri uri)
    {
        var sorted = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in ParseQuery(uri.Query))
        {
            sorted[k] = v;
        }

        return JoinQuery(sorted);
    }

    private static string JoinQuery(SortedDictionary<string, string> query)
    {
        // Sort by encoded key as required by SigV4.
        return string.Join('&', query
            .Select(kv => (Key: UriEncode(kv.Key, true), Value: UriEncode(kv.Value, true)))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key + "=" + kv.Value));
    }

    private static IEnumerable<KeyValuePair<string, string>> ParseQuery(string query)
    {
        if (string.IsNullOrEmpty(query) || query == "?")
        {
            yield break;
        }

        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=', StringComparison.Ordinal);
            var key = Uri.UnescapeDataString(eq < 0 ? part : part[..eq]);
            var value = eq < 0 ? string.Empty : Uri.UnescapeDataString(part[(eq + 1)..]);
            yield return new KeyValuePair<string, string>(key, value);
        }
    }
}
