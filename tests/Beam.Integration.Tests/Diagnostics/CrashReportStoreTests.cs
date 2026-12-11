using System.Net;
using System.Text.Json;
using Beam.Core.Diagnostics;
using Beam.Infrastructure.Diagnostics;
using Beam.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.Integration.Tests.Diagnostics;

public sealed class FileCrashReportStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;
    private readonly FileCrashReportStore _store;

    public FileCrashReportStoreTests()
    {
        _paths = new AppPaths(Directory.CreateDirectory(_temp.Combine("exe")).FullName, _temp.Combine("profile"));
        _store = new FileCrashReportStore(_paths, NullLogger<FileCrashReportStore>.Instance);
    }

    public void Dispose() => _temp.Dispose();

    private static CrashReport Report(string id, int minute) => new()
    {
        Id = id,
        Timestamp = new DateTimeOffset(2024, 5, 1, 12, minute, 0, TimeSpan.Zero),
        AppVersion = "1.2.3",
        OsVersion = "Windows 11",
        Architecture = "X64",
        ExceptionType = "System.InvalidOperationException",
        Message = "boom",
        StackTrace = "at Beam.Foo()",
    };

    [Fact]
    public void GetPending_NoDirectory_ReturnsEmpty()
    {
        Assert.Empty(_store.GetPending());
        Assert.False(Directory.Exists(_paths.CrashDirectory));
    }

    [Fact]
    public void SavedReports_RoundTripOrderedByTimestamp()
    {
        var later = Report("later", 30);
        var earlier = Report("earlier", 5);

        _store.SavePending(later);
        _store.SavePending(earlier);

        Assert.Equal(new[] { earlier, later }, _store.GetPending());
    }

    [Fact]
    public void CorruptReport_IsSkippedAndDeleted()
    {
        _store.SavePending(Report("good", 1));
        var corrupt = Path.Combine(_paths.CrashDirectory, "crash-bad.json");
        File.WriteAllText(corrupt, "{ \"id\": ");

        var pending = _store.GetPending();

        Assert.Equal("good", Assert.Single(pending).Id);
        Assert.False(File.Exists(corrupt));
    }

    [Fact]
    public void ReportIdCannotEscapeTheCrashDirectory()
    {
        _store.SavePending(Report(@"..\..\escape", 1));

        Assert.True(File.Exists(Path.Combine(_paths.CrashDirectory, "crash-escape.json")));
        Assert.Empty(Directory.GetFiles(_paths.DataDirectory, "*.json", SearchOption.TopDirectoryOnly));
        Assert.Empty(Directory.GetFiles(_temp.Path, "*.json", SearchOption.TopDirectoryOnly));
    }

    [Fact]
    public void Delete_And_DeleteAll_RemoveOnlyCrashFiles()
    {
        _store.SavePending(Report("a", 1));
        _store.SavePending(Report("b", 2));
        _store.SavePending(Report("c", 3));
        var unrelated = Path.Combine(_paths.CrashDirectory, "notes.txt");
        File.WriteAllText(unrelated, "keep");

        _store.Delete("b");
        Assert.Equal(new[] { "a", "c" }, _store.GetPending().Select(r => r.Id));

        _store.DeleteAll();
        Assert.Empty(_store.GetPending());
        Assert.True(File.Exists(unrelated));
    }
}

public sealed class HttpCrashReportSubmitterTests
{
    private static readonly CrashReport Sample = new() { Id = "abc", Message = "boom", Timestamp = DateTimeOffset.UnixEpoch };

    [Fact]
    public async Task Submit_RefusesNonHttpsEndpointsWithoutSending()
    {
        var handler = new MockHttpMessageHandler();
        using var http = handler.CreateClient();
        var submitter = new HttpCrashReportSubmitter(http);

        await Assert.ThrowsAsync<ArgumentException>(() => submitter.SubmitAsync(Sample, new Uri("http://crash.example.com/report"), CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Submit_PostsCamelCaseJson()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.Accepted);
        using var http = handler.CreateClient();

        await new HttpCrashReportSubmitter(http).SubmitAsync(Sample, new Uri("https://crash.example.com/report"), CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://crash.example.com/report", request.Uri.AbsoluteUri);
        Assert.Equal("application/json", request.ContentType);
        using var doc = JsonDocument.Parse(request.Body);
        Assert.Equal("abc", doc.RootElement.GetProperty("id").GetString());
        Assert.Equal("boom", doc.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Submit_ServerErrorThrowsHttpRequestException()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.InternalServerError);
        using var http = handler.CreateClient();

        await Assert.ThrowsAsync<HttpRequestException>(() => new HttpCrashReportSubmitter(http).SubmitAsync(Sample, new Uri("https://crash.example.com/report"), CancellationToken.None));
    }
}
