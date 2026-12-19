using System.Net;
using System.Net.Http.Headers;
using System.Text;
using MiniLrcMusicPlayer.Core.Services.Updates;

namespace MiniLrcMusicPlayer.Tests;

public class UpdateTests
{
    [Fact]
    public void SemanticVersion_OrdersPerSemVer()
    {
        var ordered = new[]
        {
            "1.0.0-1",
            "1.0.0-2",
            "1.0.0-11",
            "1.0.0-alpha",
            "1.0.0-alpha.1",
            "1.0.0-alpha.beta",
            "1.0.0-beta",
            "1.0.0-beta.2",
            "1.0.0-beta.11",
            "1.0.0-rc.1",
            "1.0.0",
            "1.0.1",
            "1.1.0",
            "1.10.0",
            "2.0.0",
        };

        for (var i = 0; i < ordered.Length - 1; i++)
        {
            var left = SemanticVersion.ParseOrDefault(ordered[i])!;
            var right = SemanticVersion.ParseOrDefault(ordered[i + 1])!;
            Assert.True(left.CompareTo(right) < 0, $"{ordered[i]} 应小于 {ordered[i + 1]}");
        }
    }

    [Fact]
    public void SemanticVersion_ParsesPrefixBuildMetadataAndEquality()
    {
        Assert.True(SemanticVersion.TryParse("v1.2.3+build.5", out var version));
        Assert.NotNull(version);
        Assert.Equal(1, version!.Major);
        Assert.Equal(2, version.Minor);
        Assert.Equal(3, version.Patch);
        Assert.Empty(version.PreRelease);
        Assert.Equal("build.5", version.BuildMetadata);
        Assert.Equal("1.2.3", version.ToString());
        Assert.Equal(version, SemanticVersion.ParseOrDefault("1.2.3+other"));

        var pre = SemanticVersion.ParseOrDefault("1.2.3-rc.1")!;
        Assert.Equal("1.2.3-rc.1", pre.ToString());
        Assert.True(pre.IsPreRelease);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("1.2.x")]
    [InlineData("v1.2.3-")]
    [InlineData("1.2.3+")]
    [InlineData("1.2.3-alpha..1")]
    public void SemanticVersion_RejectsInvalid(string text)
    {
        Assert.False(SemanticVersion.TryParse(text, out _));
    }

    [Fact]
    public void AssetSelector_SelectsAssetMatchingPackageKind()
    {
        var release = CreateRelease(
            "v1.2.0",
            ("MiniLrcMusicPlayer-v1.2.0-win-x64.zip", "https://example.test/app.zip", 100),
            ("MiniLrcMusicPlayer-v1.2.0-win-x64-single.exe", "https://example.test/app.exe", 200),
            ("SHA256SUMS.txt", "https://example.test/sums", 50));

        var single = UpdateAssetSelector.Select(release, PackageKind.SingleFile);
        Assert.Equal("MiniLrcMusicPlayer-v1.2.0-win-x64-single.exe", single?.Name);

        var folder = UpdateAssetSelector.Select(release, PackageKind.PortableFolder);
        Assert.Equal("MiniLrcMusicPlayer-v1.2.0-win-x64.zip", folder?.Name);
    }

    [Fact]
    public void AssetSelector_FallsBackToPatternAndIgnoresUnrelatedArchives()
    {
        var release = CreateRelease(
            "v1.2.0",
            ("MiniLrcMusicPlayer-1.2.0-win-x64.zip", "https://example.test/app.zip", 100),
            ("MiniLrcMusicPlayer-1.2.0-win-x64-single.exe", "https://example.test/app.exe", 200));

        Assert.Equal("MiniLrcMusicPlayer-1.2.0-win-x64-single.exe",
            UpdateAssetSelector.Select(release, PackageKind.SingleFile)?.Name);
        Assert.Equal("MiniLrcMusicPlayer-1.2.0-win-x64.zip",
            UpdateAssetSelector.Select(release, PackageKind.PortableFolder)?.Name);

        var sourceOnly = CreateRelease("v1.2.0", ("Source code (zip)", "https://example.test/src.zip", 1));
        Assert.Null(UpdateAssetSelector.Select(sourceOnly, PackageKind.PortableFolder));
        Assert.Null(UpdateAssetSelector.Select(sourceOnly, PackageKind.SingleFile));
    }

    [Fact]
    public void Evaluate_DetectsNewerEqualOlderAndPrerelease()
    {
        var release = CreateRelease(
            "v1.1.0",
            ("MiniLrcMusicPlayer-v1.1.0-win-x64.zip", "https://example.test/app.zip", 100),
            ("MiniLrcMusicPlayer-v1.1.0-win-x64-single.exe", "https://example.test/app.exe", 200));

        var newer = UpdateAssetSelector.Evaluate(release, PackageKind.SingleFile, "1.0.0");
        Assert.True(newer.IsUpdateAvailable);
        Assert.Equal("1.1.0", newer.LatestVersion);
        Assert.Equal("MiniLrcMusicPlayer-v1.1.0-win-x64-single.exe", newer.Asset?.Name);

        var equal = UpdateAssetSelector.Evaluate(release, PackageKind.PortableFolder, "1.1.0");
        Assert.False(equal.IsUpdateAvailable);
        Assert.Null(equal.Asset);

        var installedNewer = UpdateAssetSelector.Evaluate(release, PackageKind.PortableFolder, "1.2.0");
        Assert.False(installedNewer.IsUpdateAvailable);

        // 预发布版与正式版的先后：1.2.0-dev.1 < 1.2.0(正式版)，反之 1.2.0 > 1.2.0-rc.1
        var preInstalled = UpdateAssetSelector.Evaluate(CreateRelease("v1.2.0"), PackageKind.SingleFile, "1.2.0-dev.1");
        Assert.True(preInstalled.IsUpdateAvailable);
        var finalInstalled = UpdateAssetSelector.Evaluate(CreateRelease("v1.2.0-rc.1"), PackageKind.SingleFile, "1.2.0");
        Assert.False(finalInstalled.IsUpdateAvailable);
    }

    [Fact]
    public void Evaluate_ThrowsOnUnparsableTag()
    {
        var release = CreateRelease("nightly");
        Assert.Throws<FormatException>(() => UpdateAssetSelector.Evaluate(release, PackageKind.SingleFile, "1.0.0"));
    }

    [Fact]
    public void Evaluate_AvailableButNoAssetForPackageKind()
    {
        var release = CreateRelease("v2.0.0", ("MiniLrcMusicPlayer-v2.0.0-win-x64.zip", "https://example.test/app.zip", 100));
        var result = UpdateAssetSelector.Evaluate(release, PackageKind.SingleFile, "1.0.0");
        Assert.True(result.IsUpdateAvailable);
        Assert.Null(result.Asset);
    }

    [Fact]
    public async Task Checksums_ParsesFormatsAndComputesSha256()
    {
        const string text =
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad  MiniLrcMusicPlayer-v1.0.0-win-x64.zip\r\n" +
            "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD *MiniLrcMusicPlayer-v1.0.0-win-x64-single.exe\n" +
            "# comment\n" +
            "not-a-hash  file.zip\n" +
            "backup/hash  ./dir/third.zip\n";

        var parsed = UpdateChecksums.Parse(text);
        Assert.Equal(2, parsed.Count);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            parsed["MiniLrcMusicPlayer-v1.0.0-win-x64.zip"]);
        Assert.True(parsed.ContainsKey("MiniLrcMusicPlayer-v1.0.0-win-x64-single.exe"));
        Assert.Empty(UpdateChecksums.Parse(null));

        var temp = Path.Combine(Path.GetTempPath(), $"minilrc-hash-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(temp, "abc", new UTF8Encoding(false));
            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                UpdateChecksums.ComputeSha256(temp));
            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                await UpdateChecksums.ComputeSha256Async(temp));
        }
        finally
        {
            File.Delete(temp);
        }
    }

    [Fact]
    public async Task Client_GetLatestRelease_ParsesReleaseAndSendsHeaders()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHandler(request =>
        {
            captured = request;
            return JsonResponse(ReleaseJson);
        });
        var client = new GitHubReleaseClient(new HttpClient(handler));

        var release = await client.GetLatestReleaseAsync();

        Assert.NotNull(release);
        Assert.Equal("v1.3.0", release!.TagName);
        Assert.Equal("MiniLrcMusicPlayer v1.3.0", release.Name);
        Assert.Equal("https://github.com/uu123bb/MiniLrcMusicPlayer/releases/tag/v1.3.0", release.HtmlUrl);
        Assert.Equal("新功能\n- 自动更新", release.Body);
        Assert.False(release.IsPrerelease);
        Assert.Equal(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero), release.PublishedAt);
        Assert.Equal(2, release.Assets.Count);
        Assert.Equal("MiniLrcMusicPlayer-v1.3.0-win-x64.zip", release.Assets[0].Name);
        Assert.Equal(1234, release.Assets[0].Size);

        Assert.NotNull(captured);
        Assert.Equal("https://api.github.com/repos/uu123bb/MiniLrcMusicPlayer/releases/latest", captured!.RequestUri?.ToString());
        Assert.Contains("MiniLrcMusicPlayer", captured.Headers.UserAgent.ToString());
        Assert.Contains("application/vnd.github+json", captured.Headers.Accept.ToString());
    }

    [Fact]
    public async Task Client_GetLatestRelease_HandlesNotFoundAndApiErrors()
    {
        var notFound = new GitHubReleaseClient(new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))));
        Assert.Null(await notFound.GetLatestReleaseAsync());

        var rateLimited = new GitHubReleaseClient(new HttpClient(new StubHandler(_ =>
            JsonResponse("{\"message\":\"API rate limit exceeded\",\"documentation_url\":\"https://docs.github.com\"}",
                HttpStatusCode.Forbidden))));
        var error = await Assert.ThrowsAsync<UpdateException>(() => rateLimited.GetLatestReleaseAsync());
        Assert.Contains("403", error.Message);
        Assert.Contains("API rate limit exceeded", error.Message);
    }

    [Fact]
    public async Task Client_DownloadAsset_WritesFileAndReportsProgress()
    {
        var payload = Encoding.UTF8.GetBytes("single-file-payload-0123456789");
        HttpRequestMessage? captured = null;
        var handler = new StubHandler(request =>
        {
            captured = request;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload),
            };
            response.Content.Headers.ContentLength = payload.Length;
            return response;
        });
        var client = new GitHubReleaseClient(new HttpClient(handler));
        var destination = Path.Combine(Path.GetTempPath(), $"minilrc-dl-{Guid.NewGuid():N}", "app.exe");
        var progress = new List<UpdateDownloadProgress>();

        try
        {
            await client.DownloadAssetAsync(
                new ReleaseAssetInfo("app.exe", "https://example.test/download/app.exe", payload.Length),
                destination,
                new SyncProgress<UpdateDownloadProgress>(progress.Add));

            Assert.True(File.Exists(destination));
            Assert.False(File.Exists(destination + ".part"));
            Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
            Assert.NotEmpty(progress);
            Assert.Equal(payload.Length, progress[^1].BytesReceived);
            Assert.Equal(payload.Length, progress[^1].TotalBytes);
            Assert.Equal(100, progress[^1].Percent);
            Assert.Equal("https://example.test/download/app.exe", captured?.RequestUri?.ToString());
        }
        finally
        {
            var directory = Path.GetDirectoryName(destination)!;
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Client_DownloadAsset_FailsOnHttpErrorAndLeavesNoPartialFile()
    {
        var client = new GitHubReleaseClient(new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.BadGateway))));
        var destination = Path.Combine(Path.GetTempPath(), $"minilrc-dl-{Guid.NewGuid():N}", "app.exe");

        try
        {
            var error = await Assert.ThrowsAsync<UpdateException>(() =>
                client.DownloadAssetAsync(new ReleaseAssetInfo("app.exe", "https://example.test/app.exe", 10), destination));
            Assert.Contains("502", error.Message);
            Assert.False(File.Exists(destination));
            Assert.False(File.Exists(destination + ".part"));
        }
        finally
        {
            var directory = Path.GetDirectoryName(destination)!;
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Client_GetChecksums_ReadsChecksumAsset()
    {
        const string sums =
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad  MiniLrcMusicPlayer-v1.3.0-win-x64-single.exe\n";
        var release = CreateRelease(
            "v1.3.0",
            ("MiniLrcMusicPlayer-v1.3.0-win-x64-single.exe", "https://example.test/app.exe", 10),
            ("SHA256SUMS.txt", "https://example.test/SHA256SUMS.txt", (long)sums.Length));
        var client = new GitHubReleaseClient(new HttpClient(new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(sums, Encoding.UTF8, "text/plain"),
            };
            return response;
        })));

        var checksums = await client.GetChecksumsAsync(release);
        Assert.Single(checksums);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            checksums["MiniLrcMusicPlayer-v1.3.0-win-x64-single.exe"]);

        var noChecksumAsset = new GitHubReleaseClient(new HttpClient(new StubHandler(_ =>
            throw new InvalidOperationException("不应发起请求"))));
        Assert.Empty(await noChecksumAsset.GetChecksumsAsync(CreateRelease("v1.0.0")));
    }

    private const string ReleaseJson = """
    {
      "tag_name": "v1.3.0",
      "name": "MiniLrcMusicPlayer v1.3.0",
      "html_url": "https://github.com/uu123bb/MiniLrcMusicPlayer/releases/tag/v1.3.0",
      "body": "新功能\n- 自动更新",
      "published_at": "2026-12-19T12:00:00Z",
      "prerelease": false,
      "draft": false,
      "assets": [
        {
          "name": "MiniLrcMusicPlayer-v1.3.0-win-x64.zip",
          "browser_download_url": "https://github.com/uu123bb/MiniLrcMusicPlayer/releases/download/v1.3.0/MiniLrcMusicPlayer-v1.3.0-win-x64.zip",
          "size": 1234
        },
        {
          "name": "MiniLrcMusicPlayer-v1.3.0-win-x64-single.exe",
          "browser_download_url": "https://github.com/uu123bb/MiniLrcMusicPlayer/releases/download/v1.3.0/MiniLrcMusicPlayer-v1.3.0-win-x64-single.exe",
          "size": 4321
        }
      ]
    }
    """;

    private static ReleaseInfo CreateRelease(string tag, params (string Name, string Url, long Size)[] assets) =>
        new(tag, tag, $"https://example.test/{tag}", "notes", null, false,
            assets.Select(a => new ReleaseAssetInfo(a.Name, a.Url, a.Size)).ToList());

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
