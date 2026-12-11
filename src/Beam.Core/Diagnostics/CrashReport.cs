using System.Text;
using System.Text.RegularExpressions;

namespace Beam.Core.Diagnostics;

/// <summary>
/// Crash report (SEC-02). Contains only technical data the user can preview before consenting:
/// no screenshots, clipboard contents, file names, user names, URLs or secrets.
/// </summary>
public sealed record CrashReport
{
    public required string Id { get; init; }
    public DateTimeOffset Timestamp { get; init; }
    public string AppVersion { get; init; } = string.Empty;
    public string OsVersion { get; init; } = string.Empty;
    public string Architecture { get; init; } = string.Empty;
    public string ExceptionType { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string StackTrace { get; init; } = string.Empty;
}

public static partial class CrashReportSanitizer
{
    private const string Redacted = "[redacted]";

    public static CrashReport FromException(Exception exception, string appVersion, string osVersion, string architecture, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var root = exception;
        var sb = new StringBuilder();
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (sb.Length > 0)
            {
                sb.AppendLine("--- inner ---");
            }

            sb.Append(e.GetType().FullName).Append(": ").AppendLine(e.StackTrace);
            root = e;
        }

        return new CrashReport
        {
            Id = Guid.NewGuid().ToString("N"),
            Timestamp = now,
            AppVersion = appVersion,
            OsVersion = osVersion,
            Architecture = architecture,
            ExceptionType = exception.GetType().FullName ?? exception.GetType().Name,
            Message = Sanitize(root == exception ? exception.Message : exception.Message + " / " + root.Message),
            StackTrace = Truncate(Sanitize(sb.ToString()), 16_000),
        };
    }

    /// <summary>Remove paths, user profile names, URLs, e-mail addresses, GUID-like tokens and long secrets.</summary>
    public static string Sanitize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var s = UrlPattern().Replace(text, Redacted);
        s = EmailPattern().Replace(s, Redacted);

        // Quoted paths and stack-frame paths may contain spaces (e.g. "C:\Users\Jane Doe\..."); redact them whole.
        s = QuotedPathPattern().Replace(s, m => m.Groups[1].Value + RedactPath(m.Groups[2].Value) + m.Groups[1].Value);
        s = StackFramePathPattern().Replace(s, m => RedactPath(m.Value));
        s = WindowsPathPattern().Replace(s, m => RedactPath(m.Value));
        s = UncPathPattern().Replace(s, Redacted);
        s = SecretPattern().Replace(s, Redacted);
        var user = Environment.UserName;
        if (user.Length >= 3)
        {
            s = s.Replace(user, "[user]", StringComparison.OrdinalIgnoreCase);
        }

        return s;
    }

    private static string RedactPath(string path)
    {
        // Keep only the file name of source files in stack traces (e.g. "CaptureEditor.cs:line 42").
        var name = Path.GetFileName(path.TrimEnd('\\'));
        return name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? name : Redacted;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    [GeneratedRegex(@"\b[a-zA-Z][a-zA-Z0-9+.-]*://[^\s""'<>]+", RegexOptions.CultureInvariant)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"(['""])((?:[A-Za-z]:\\|\\\\)(?:(?!\1)[^\r\n])*)\1", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedPathPattern();

    [GeneratedRegex(@"(?<=\sin\s)(?:[A-Za-z]:\\|\\\\)[^\r\n]*?(?=:line\s\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex StackFramePathPattern();

    [GeneratedRegex(@"\b[A-Za-z]:\\[^\s:*?""<>|]*(?:\\[^\s:*?""<>|]*)*", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsPathPattern();

    [GeneratedRegex(@"\\\\[^\s\\]+\\[^\s]*", RegexOptions.CultureInvariant)]
    private static partial Regex UncPathPattern();

    [GeneratedRegex(@"\b[A-Za-z0-9_\-+/=]{32,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex SecretPattern();
}

public interface ICrashReportStore
{
    /// <summary>Persist a sanitized report locally for consent on next start.</summary>
    void SavePending(CrashReport report);

    IReadOnlyList<CrashReport> GetPending();

    void Delete(string id);

    void DeleteAll();
}

public interface ICrashReportSubmitter
{
    /// <summary>Submit to the configured HTTPS endpoint. Never called without explicit consent and an endpoint.</summary>
    Task SubmitAsync(CrashReport report, Uri endpoint, CancellationToken cancellationToken);
}
