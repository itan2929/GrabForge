using System.Net;
using System.Text.Json;
using GrabForge.Core;
using Xunit;

namespace GrabForge.Tests;

public sealed class ToolReleaseTests
{
    private const string Legacy = "ffmpeg-master-latest-win64-gpl.zip";
    private const string Numbered = "ffmpeg-N-130592-g2f9b44c128-win64-gpl.zip";
    private const string Shared = "ffmpeg-N-130592-g2f9b44c128-win64-gpl-shared.zip";
    private const string Arm = "ffmpeg-N-130592-g2f9b44c128-winarm64-gpl.zip";
    private const string Branch = "ffmpeg-n9.1-56-ge31618adba-win64-gpl-9.1.zip";
    private static readonly string Hash = new('a', 64);
    private static readonly ToolDefinition Ffmpeg = ToolManager.Definitions.Single(tool => tool.Id == "ffmpeg");

    [Theory]
    [InlineData(Legacy)]
    [InlineData(Numbered)]
    public async Task ResolvesWindowsX64StaticMasterAmongOtherBuilds(string name)
    {
        var release = await ResolveAsync(Shared, Arm, Branch, name);
        Assert.Equal(name, Path.GetFileName(release.DownloadUrl.AbsolutePath));
        Assert.Equal(Hash, release.Sha256);
        Assert.Equal("autobuild-test", release.Version);
    }

    [Fact]
    public async Task ReportsMissingCompatibleArchive()
    {
        var failure = await Assert.ThrowsAsync<IOException>(() => ResolveAsync(Shared, Arm, Branch));
        Assert.Contains("ffmpeg autobuild-test", failure.Message);
        Assert.Contains("Windows x64", failure.Message);
    }

    [Fact]
    public async Task RefusesAmbiguousBuilds()
    {
        var failure = await Assert.ThrowsAsync<IOException>(() =>
            ResolveAsync(Numbered, "ffmpeg-N-130591-g012345678a-win64-gpl.zip"));
        Assert.Contains("複数", failure.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("sha256:invalid")]
    public async Task RefusesBuildWithoutVerifiedDigest(string? digest)
    {
        using var http = Feed(digest, Numbered);
        var manager = new ToolManager(null!, http);
        var failure = await Assert.ThrowsAsync<IOException>(() => manager.LatestAsync(Ffmpeg));
        Assert.Contains("SHA-256", failure.Message);
    }

    private static async Task<ToolRelease> ResolveAsync(params string[] names)
    {
        using var http = Feed("sha256:" + Hash, names);
        return await new ToolManager(null!, http).LatestAsync(Ffmpeg);
    }

    private static HttpClient Feed(string? digest, params string[] names)
    {
        var body = JsonSerializer.Serialize(new
        {
            tag_name = "autobuild-test",
            assets = names.Select(name => new { name, browser_download_url = "https://example.com/" + name, digest })
        });
        return new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body)
        }));
    }
}
