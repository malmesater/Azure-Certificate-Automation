using System.Net;

using AutoCert.App.Services;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class UpdateCheckServiceTests
{
    [Theory]
    [InlineData("1.0.1", "1.0.0", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("1.0.0", "1.0.1", false)]
    [InlineData("0.2.0", "0.1.2", true)]
    [InlineData("0.1.2.1", "0.1.2", true)]
    [InlineData("0.1.2", "0.1.2.1", false)]
    public void IsNewer_ComparesSemanticVersions(string latestVersion, string currentVersion, bool expected)
    {
        Assert.Equal(expected, UpdateCheckService.IsNewer(latestVersion, currentVersion));
    }

    [Fact]
    public void IsNewer_WithVPrefixOnLatest_StillCompares()
    {
        Assert.True(UpdateCheckService.IsNewer("v1.0.1", "1.0.0"));
    }

    [Fact]
    public void IsNewer_WithGitShaMetadataOnCurrent_IgnoresMetadata()
    {
        Assert.False(UpdateCheckService.IsNewer("1.0.0", "1.0.0+4285b34edff8f4d557a549408988bd646f8fcd19"));
    }

    [Fact]
    public void IsNewer_WithUnparsableLatestVersion_ReturnsFalse()
    {
        Assert.False(UpdateCheckService.IsNewer("not-a-version", "1.0.0"));
    }

    [Fact]
    public void IsNewer_WithUnparsableCurrentVersion_TreatsAnyLatestAsNewer()
    {
        Assert.True(UpdateCheckService.IsNewer("1.0.0", "not-a-version"));
    }

    [Theory]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData("v1.0.0", "1.0.0")]
    [InlineData("1.0.0+abc123", "1.0.0")]
    [InlineData("V1.0.0+abc123", "1.0.0")]
    public void ParseVersion_NormalizesVAndMetadata(string input, string expected)
    {
        Assert.Equal(Version.Parse(expected), UpdateCheckService.ParseVersion(input));
    }

    [Fact]
    public void ParseVersion_WithInvalidValue_ReturnsNull()
    {
        Assert.Null(UpdateCheckService.ParseVersion("not-a-version"));
    }

    [Fact]
    public async Task ReadGitHubLatestRelease_ReadsTheLatestReleaseTagWithAUserAgent()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHandler(request =>
        {
            captured = request;

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"tag_name": "v1.3.0", "name": "1.3.0", "html_url": "https://github.com/owner/repo/releases/tag/v1.3.0"}""") };
        });

        var release = await UpdateCheckService.ReadGitHubLatestReleaseAsync(new HttpClient(handler), "owner/repo", TestContext.Current.CancellationToken);

        Assert.Equal("v1.3.0", release?.Version);
        Assert.Equal("https://github.com/owner/repo/releases/tag/v1.3.0", release?.ReleaseUrl);
        Assert.Equal("https://api.github.com/repos/owner/repo/releases/latest", captured?.RequestUri?.ToString());
        Assert.NotEmpty(captured!.Headers.UserAgent);
    }

    [Fact]
    public async Task ReadGitHubLatestRelease_WithNoReleaseYet_Throws()
    {
        // 404 is what a repository without any release answers; CheckAsync logs it as a skipped check.
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        await Assert.ThrowsAsync<HttpRequestException>(
            () => UpdateCheckService.ReadGitHubLatestReleaseAsync(new HttpClient(handler), "owner/repo", TestContext.Current.CancellationToken));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
