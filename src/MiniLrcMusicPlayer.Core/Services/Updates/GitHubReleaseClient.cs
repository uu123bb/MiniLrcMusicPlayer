using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace MiniLrcMusicPlayer.Core.Services.Updates;

/// <summary>更新检查 / 下载期间的用户可读错误。</summary>
public sealed class UpdateException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// GitHub Latest Release 客户端：读取最新正式版信息、按打包方式挑选附件、下载附件并计算 / 校验 SHA-256。
/// 只依赖 <see cref="HttpClient"/>，便于测试注入假处理器。
/// </summary>
public sealed class GitHubReleaseClient
{
    public const string DefaultOwner = "uu123bb";
    public const string DefaultRepository = "MiniLrcMusicPlayer";
    public const string ApiVersion = "2022-11-28";
    public const string UserAgent = "MiniLrcMusicPlayer";

    private const int MaxReleaseJsonBytes = 4 * 1024 * 1024;
    private const int MaxChecksumTextBytes = 1024 * 1024;
    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(30);

    private readonly HttpClient _http;
    private readonly Uri _latestReleaseUri;

    public GitHubReleaseClient(HttpClient http, string owner = DefaultOwner, string repository = DefaultRepository)
    {
        _http = http;
        _latestReleaseUri = new Uri($"https://api.github.com/repos/{owner}/{repository}/releases/latest");
    }

    /// <summary>读取最新正式 Release（GitHub 的 /releases/latest 不包含草稿与预发布）。没有 Release 时返回 null。</summary>
    public async Task<ReleaseInfo?> GetLatestReleaseAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _latestReleaseUri);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", ApiVersion);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(MetadataTimeout);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new UpdateException("连接 GitHub 超时，请检查网络后重试");
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                var message = await ReadErrorMessageAsync(response, timeoutCts.Token).ConfigureAwait(false);
                throw new UpdateException($"GitHub 返回 {(int)response.StatusCode} {response.ReasonPhrase}：{message}");
            }

            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
                using var memory = new MemoryStream();
                await CopyLimitedAsync(stream, memory, MaxReleaseJsonBytes, timeoutCts.Token).ConfigureAwait(false);
                using var document = JsonDocument.Parse(memory.ToArray());
                return ParseRelease(document.RootElement);
            }
            catch (JsonException ex)
            {
                throw new UpdateException("无法解析 GitHub Release 数据", ex);
            }
        }
    }

    /// <summary>读取 Release 中的 SHA256SUMS.txt；不存在时返回空字典。</summary>
    public async Task<IReadOnlyDictionary<string, string>> GetChecksumsAsync(
        ReleaseInfo release,
        CancellationToken cancellationToken = default)
    {
        var checksumAsset = release.Assets.FirstOrDefault(asset =>
            string.Equals(asset.Name, UpdateAssetSelector.ChecksumAssetName, StringComparison.OrdinalIgnoreCase));
        if (checksumAsset == null)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        return UpdateChecksums.Parse(await DownloadTextAsync(checksumAsset, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>下载小体积文本附件（如 SHA256SUMS.txt）。</summary>
    public async Task<string> DownloadTextAsync(ReleaseAssetInfo asset, CancellationToken cancellationToken = default)
    {
        using var request = CreateAssetRequest(asset);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(MetadataTimeout);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new UpdateException($"下载 {asset.Name} 超时");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new UpdateException($"下载 {asset.Name} 失败：HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            using var memory = new MemoryStream();
            await CopyLimitedAsync(stream, memory, MaxChecksumTextBytes, timeoutCts.Token).ConfigureAwait(false);
            return Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
        }
    }

    /// <summary>下载附件到指定路径（先写 .part 再替换），按已接收字节数回报进度。</summary>
    public async Task DownloadAssetAsync(
        ReleaseAssetInfo asset,
        string destinationPath,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var partPath = destinationPath + ".part";
        using var request = CreateAssetRequest(asset);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(DownloadTimeout);

        try
        {
            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new UpdateException($"下载 {asset.Name} 超时");
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    var message = await ReadErrorMessageAsync(response, timeoutCts.Token).ConfigureAwait(false);
                    throw new UpdateException($"下载 {asset.Name} 失败：HTTP {(int)response.StatusCode} {response.ReasonPhrase}：{message}");
                }

                var total = response.Content.Headers.ContentLength ?? (asset.Size > 0 ? asset.Size : 0);
                await using var source = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
                await using (var target = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    var buffer = new byte[81920];
                    long received = 0;
                    var lastReportedBytes = 0L;
                    var lastReportedAt = Environment.TickCount64;
                    progress?.Report(new UpdateDownloadProgress(0, total));

                    while (true)
                    {
                        var read = await source.ReadAsync(buffer, timeoutCts.Token).ConfigureAwait(false);
                        if (read <= 0)
                        {
                            break;
                        }

                        await target.WriteAsync(buffer.AsMemory(0, read), timeoutCts.Token).ConfigureAwait(false);
                        received += read;

                        var now = Environment.TickCount64;
                        if (now - lastReportedAt >= 150 || received == total)
                        {
                            progress?.Report(new UpdateDownloadProgress(received, total));
                            lastReportedAt = now;
                            lastReportedBytes = received;
                        }
                    }

                    if (received != lastReportedBytes)
                    {
                        progress?.Report(new UpdateDownloadProgress(received, total));
                    }

                    if (total > 0 && received != total)
                    {
                        throw new UpdateException($"下载 {asset.Name} 不完整：已接收 {received} 字节，应为 {total} 字节");
                    }
                }
            }

            File.Move(partPath, destinationPath, overwrite: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryDelete(partPath);
            throw new UpdateException($"下载 {asset.Name} 超时");
        }
        catch
        {
            TryDelete(partPath);
            throw;
        }
    }

    public static ReleaseInfo ParseRelease(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new UpdateException("GitHub Release 数据格式不正确");
        }

        var tag = ReadString(root, "tag_name");
        if (string.IsNullOrWhiteSpace(tag))
        {
            throw new UpdateException("Release 数据缺少版本标签（tag_name）");
        }

        var assets = new List<ReleaseAssetInfo>();
        if (root.TryGetProperty("assets", out var assetsNode) && assetsNode.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in assetsNode.EnumerateArray())
            {
                var assetName = ReadString(item, "name");
                var url = ReadString(item, "browser_download_url");
                if (string.IsNullOrWhiteSpace(assetName) || string.IsNullOrWhiteSpace(url))
                {
                    continue;
                }

                var size = item.TryGetProperty("size", out var sizeNode) && sizeNode.TryGetInt64(out var parsedSize)
                    ? parsedSize
                    : 0;
                assets.Add(new ReleaseAssetInfo(assetName, url, size));
            }
        }

        DateTimeOffset? publishedAt = null;
        var published = ReadString(root, "published_at");
        if (!string.IsNullOrWhiteSpace(published) &&
            DateTimeOffset.TryParse(published, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var parsedPublished))
        {
            publishedAt = parsedPublished;
        }

        var prerelease = root.TryGetProperty("prerelease", out var preNode) && preNode.ValueKind == JsonValueKind.True;
        var name = ReadString(root, "name");
        var htmlUrl = ReadString(root, "html_url");
        var body = ReadString(root, "body");
        return new ReleaseInfo(
            tag.Trim(),
            string.IsNullOrWhiteSpace(name) ? tag.Trim() : name,
            htmlUrl ?? string.Empty,
            body ?? string.Empty,
            publishedAt,
            prerelease,
            assets);
    }

    private static HttpRequestMessage CreateAssetRequest(ReleaseAssetInfo asset)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        return request;
    }

    private static string? ReadString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(propertyName, out var node))
        {
            return null;
        }

        return node.ValueKind switch
        {
            JsonValueKind.String => node.GetString(),
            JsonValueKind.Null => null,
            _ => node.ToString(),
        };
    }

    private static async Task<string> ReadErrorMessageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
            {
                return "无详细信息";
            }

            // GitHub 错误响应通常是 {"message":"...","documentation_url":"..."}
            using var document = JsonDocument.Parse(text);
            var message = ReadString(document.RootElement, "message");
            return string.IsNullOrWhiteSpace(message) ? Truncate(text, 200) : message;
        }
        catch (Exception)
        {
            return response.ReasonPhrase ?? "请求失败";
        }
    }

    private static async Task CopyLimitedAsync(Stream source, Stream target, int maxBytes, CancellationToken cancellationToken)
    {
        var buffer = new byte[16384];
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                return;
            }

            if (target.Length + read > maxBytes)
            {
                throw new UpdateException("响应数据过大");
            }

            target.Write(buffer, 0, read);
        }
    }

    private static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..maxLength] + "…";

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 清理失败不影响主流程
        }
    }
}
