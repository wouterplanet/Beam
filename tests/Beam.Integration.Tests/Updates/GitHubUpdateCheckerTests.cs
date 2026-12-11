using System.Net;
using System.Text.Json;
using Beam.Core.Updates;
using Beam.Infrastructure.Updates;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.Integration.Tests.Updates;

public sealed class GitHubUpdateCheckerTests
{
    private const string Releases = """
        [
          { "tag_name": "v2.0.0", "name": "Draft", "draft": true, "prerelease": false, "html_url": "https://github.com/wouterplanet/Beam/releases/tag/v2.0.0" },
          { "tag_name": "v1.3.0-beta.1", "name": "Beta", "draft": false, "prerelease": true, "html_url": "https://github.com/wouterplanet/Beam/releases/tag/v1.3.0-beta.1" },
          { "tag_name": "v1.1.0", "name": "Older", "draft": false, "prerelease": false, "html_url": "https://github.com/wouterplanet/Beam/releases/tag/v1.1.0" },
          { "tag_name": "v1.2.0", "name": "", "draft": false, "prerelease": false, "html_url": "https://github.com/wouterplanet/Beam/releases/tag/v1.2.0" },
          { "tag_name": "v9.0.0", "name": "Phish", "draft": false, "prerelease": false, "html_url": "https://evil.example.com/beam" },
          { "tag_name": "v8.0.0", "name": "Plain http", "draft": false, "prerelease": false, "html_url": "http://github.com/wouterplanet/Beam/releases/tag/v8.0.0" },
          { "tag_name": "nightly", "name": "Nightly", "draft": false, "prerelease": false, "html_url": "https://github.com/wouterplanet/Beam/releases/tag/nightly" },
          { "name": "No tag", "html_url": "https://github.com/wouterplanet/Beam/releases" }
        ]
        """;

    private static GitHubUpdateChecker Create(MockHttpMessageHandler handler) => new(handler.CreateClient(), NullLogger<GitHubUpdateChecker>.Instance);

    [Fact]
    public async Task RequestsTheReleasesFeedWithGitHubMediaType()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");

        Assert.Null(await Create(handler).GetLatestAsync(includePrerelease: false, CancellationToken.None));

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.github.com/repos/wouterplanet/Beam/releases?per_page=20", request.Uri.AbsoluteUri);
        Assert.Contains("application/vnd.github+json", request.Header("accept"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task StableChannel_PicksHighestPublishedStableRelease()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK, Releases);

        var latest = await Create(handler).GetLatestAsync(includePrerelease: false, CancellationToken.None);

        Assert.NotNull(latest);
        Assert.Equal("1.2.0", latest.Version.ToString());
        Assert.Equal("1.2.0", latest.Name);
        Assert.Equal(new Uri("https://github.com/wouterplanet/Beam/releases/tag/v1.2.0"), latest.ReleasePage);
    }

    [Fact]
    public async Task PrereleaseChannel_IncludesPrereleasesButNeverDrafts()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK, Releases);

        var latest = await Create(handler).GetLatestAsync(includePrerelease: true, CancellationToken.None);

        Assert.NotNull(latest);
        Assert.Equal("1.3.0-beta.1", latest.Version.ToString());
        Assert.Equal("Beta", latest.Name);
    }

    [Fact]
    public async Task OnlyUntrustedOrInvalidReleases_ReturnsNull()
    {
        const string body = """
            [
              { "tag_name": "v9.0.0", "html_url": "https://evil.example.com/beam" },
              { "tag_name": "latest", "html_url": "https://github.com/wouterplanet/Beam/releases/tag/latest" }
            ]
            """;
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK, body);

        Assert.Null(await Create(handler).GetLatestAsync(includePrerelease: true, CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task NonSuccessStatus_ReturnsNull(HttpStatusCode status)
    {
        var handler = new MockHttpMessageHandler().Respond(status, """{ "message": "API rate limit exceeded" }""");

        Assert.Null(await Create(handler).GetLatestAsync(includePrerelease: false, CancellationToken.None));
    }

    [Fact]
    public async Task NonArrayPayload_ReturnsNull()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK, """{ "message": "Not Found" }""");

        Assert.Null(await Create(handler).GetLatestAsync(includePrerelease: false, CancellationToken.None));
    }

    [Fact]
    public async Task MalformedJson_ThrowsJsonExceptionForTheCallerToReport()
    {
        // UpdateService catches every non-cancellation exception and reports UpdateCheckStatus.Failed.
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK, "[ { \"tag_name\": ");

        await Assert.ThrowsAnyAsync<JsonException>(() => Create(handler).GetLatestAsync(includePrerelease: false, CancellationToken.None));
    }

    [Fact]
    public async Task NewerReleaseIsOfferedOnlyWhenNewerThanCurrent()
    {
        var handler = new MockHttpMessageHandler().Respond(HttpStatusCode.OK, Releases).Respond(HttpStatusCode.OK, Releases);
        var checker = Create(handler);
        Assert.True(SemVersion.TryParse("1.1.5", out var current));
        Assert.True(SemVersion.TryParse("1.2.0", out var same));

        Assert.True(UpdatePolicy.IsNewer(current, await checker.GetLatestAsync(false, CancellationToken.None)));
        Assert.False(UpdatePolicy.IsNewer(same, await checker.GetLatestAsync(false, CancellationToken.None)));
    }
}
