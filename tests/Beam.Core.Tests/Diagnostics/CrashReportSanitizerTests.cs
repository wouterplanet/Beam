using Beam.Core.Diagnostics;

namespace Beam.Core.Tests.Diagnostics;

public class CrashReportSanitizerTests
{
    [Fact]
    public void StackFrames_KeepOnlySourceFileName()
    {
        const string frame = @"   at Beam.Core.Capture.CaptureEditor.Commit() in C:\Users\jane\src\Beam\src\Beam.Core\Capture\CaptureEditor.cs:line 42";

        Assert.Equal("   at Beam.Core.Capture.CaptureEditor.Commit() in CaptureEditor.cs:line 42", CrashReportSanitizer.Sanitize(frame));
    }

    [Fact]
    public void StackFrames_WithSpacesInPath_KeepOnlySourceFileName()
    {
        const string frame = @"   at Beam.App.Run() in C:\Users\Jane Doe\My Projects\Beam\App.cs:line 7";

        Assert.Equal("   at Beam.App.Run() in App.cs:line 7", CrashReportSanitizer.Sanitize(frame));
    }

    [Fact]
    public void FilePaths_AreRedactedIncludingFileName()
    {
        var result = CrashReportSanitizer.Sanitize(@"Could not find file 'C:\Users\jane\Pictures\Beam\invoice-2026.png'.");

        Assert.StartsWith("Could not find file '[redacted]", result, StringComparison.Ordinal);
        Assert.DoesNotContain("jane", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("invoice", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Pictures", result, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(@"Could not find a part of the path 'C:\Users\Jane Doe\Pictures\Q3 salary review.png'.")]
    [InlineData(@"Access to the path ""D:\Shared Docs\Jane Doe\salary review.png"" is denied.")]
    [InlineData(@"The process cannot access the file '\\fileserver\Jane Doe\salary review.png' because it is being used by another process.")]
    public void QuotedPathsWithSpaces_AreFullyRedacted(string message)
    {
        var result = CrashReportSanitizer.Sanitize(message);

        Assert.DoesNotContain("Jane", result, StringComparison.Ordinal);
        Assert.DoesNotContain("Doe", result, StringComparison.Ordinal);
        Assert.DoesNotContain("salary", result, StringComparison.Ordinal);
        Assert.DoesNotContain("fileserver", result, StringComparison.Ordinal);
        Assert.Contains("[redacted]", result, StringComparison.Ordinal);
    }

    [Fact]
    public void UncPaths_AreRedacted()
    {
        var result = CrashReportSanitizer.Sanitize(@"Network error at \\fileserver\share\jane\report.png now");

        Assert.Equal("Network error at [redacted] now", result);
    }

    [Fact]
    public void UrlsAndEmails_AreRedacted()
    {
        var result = CrashReportSanitizer.Sanitize("POST https://gateway.example.com/api/v1/images?user=jane failed; contact jane.doe@example.org");

        Assert.Equal("POST [redacted] failed; contact [redacted]", result);
    }

    [Theory]
    [InlineData("ghp_0123456789abcdefghijABCDEFGHIJklmnopqr")]
    [InlineData("wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY")]
    [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    [InlineData("3f2504e04f8911d39a0c0305e82c3301")]
    public void TokensAndSecrets_AreRedacted(string secret)
    {
        var result = CrashReportSanitizer.Sanitize($"Request rejected (key {secret}).");

        Assert.Equal("Request rejected (key [redacted]).", result);
    }

    [Fact]
    public void CurrentUserName_IsReplaced()
    {
        var user = Environment.UserName;
        var result = CrashReportSanitizer.Sanitize($"Profile for {user.ToUpperInvariant()} could not be loaded");

        if (user.Length >= 3)
        {
            Assert.Equal("Profile for [user] could not be loaded", result);
        }
    }

    [Theory]
    [InlineData("Value cannot be null. (Parameter 'image')")]
    [InlineData("Index was outside the bounds of the array.")]
    [InlineData("Specified argument was out of the range of valid values. (Parameter 'width')\r\nActual value was -1.")]
    public void OrdinaryMessages_AreUnchanged(string message)
    {
        Assert.Equal(message, CrashReportSanitizer.Sanitize(message));
    }

    [Fact]
    public void FromException_SanitizesMessageAndStackOfWholeChain()
    {
        Exception captured;
        try
        {
            ThrowNested();
            throw new InvalidOperationException("unreachable");
        }
        catch (InvalidOperationException ex)
        {
            captured = ex;
        }

        var now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var report = CrashReportSanitizer.FromException(captured, "1.2.3", "Windows 10.0.26100", "X64", now);

        Assert.Equal(typeof(InvalidOperationException).FullName, report.ExceptionType);
        Assert.Equal("Saving failed / Could not find file '[redacted]'", report.Message);
        Assert.Equal(("1.2.3", "Windows 10.0.26100", "X64", now), (report.AppVersion, report.OsVersion, report.Architecture, report.Timestamp));
        Assert.Matches("^[0-9a-f]{32}$", report.Id);
        Assert.Contains("--- inner ---", report.StackTrace, StringComparison.Ordinal);
        Assert.Contains(typeof(FileNotFoundException).FullName!, report.StackTrace, StringComparison.Ordinal);
        Assert.Contains(nameof(ThrowNested), report.StackTrace, StringComparison.Ordinal);
        Assert.DoesNotContain(@":\", report.StackTrace, StringComparison.Ordinal);
    }

    private static void ThrowNested()
    {
        try
        {
            throw new FileNotFoundException(@"Could not find file 'C:\Users\Jane Doe\Desktop\secret.png'");
        }
        catch (FileNotFoundException inner)
        {
            throw new InvalidOperationException("Saving failed", inner);
        }
    }
}
