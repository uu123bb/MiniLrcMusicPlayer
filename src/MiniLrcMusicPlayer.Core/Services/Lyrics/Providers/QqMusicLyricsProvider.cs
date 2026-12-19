using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Parsers;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Providers;

/// <summary>
/// QQ 音乐歌词来源：优先获取 QRC（逐字同步 + 翻译 + 罗马音 + [kana] 注音），失败则回退到普通 LRC 接口。
/// </summary>
public sealed partial class QqMusicLyricsProvider : ILyricsProvider
{
    private static readonly HttpClient Http = LyricsHttp.CreateClient();

    public string Id => "qqmusic";
    public string DisplayName => "QQ 音乐";

    internal sealed record QqSong(string Id, string Mid, string Title, string Artist, string Album, TimeSpan Duration, int Score);

    public async Task<LyricsFetchResult?> FetchAsync(LyricsQuery query, CancellationToken cancellationToken)
    {
        var candidates = await FetchCandidatesAsync(query, 1, cancellationToken).ConfigureAwait(false);
        if (candidates.Count == 0)
        {
            return null;
        }

        var first = candidates[0];
        return new LyricsFetchResult(first.Payload, first.Score, first.Title, first.Artist);
    }

    public async Task<IReadOnlyList<LyricsCandidate>> FetchCandidatesAsync(LyricsQuery query, int maxCount, CancellationToken cancellationToken)
    {
        var results = new List<LyricsCandidate>();
        if (string.IsNullOrWhiteSpace(query.Title) || maxCount <= 0)
        {
            return results;
        }

        var minimum = LyricsCandidateScorer.MinimumScore(query.Duration);
        var candidates = new Dictionary<string, QqSong>(StringComparer.Ordinal);
        var searchDeadline = DateTime.UtcNow + SearchBudget;

        foreach (var searchQuery in LyricsTextUtil.BuildSearchQueries(query.Title, query.Artist, query.Album))
        {
            var remaining = searchDeadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<QqSong> songs;
            using (var searchCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                searchCts.CancelAfter(remaining);
                try
                {
                    songs = await SearchSongsAsync(searchQuery, searchCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    break; // 搜索预算用完：使用已收集的候选（可能为空）
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    songs = [];
                }
            }

            foreach (var song in songs)
            {
                var key = song.Id.Length > 0 ? "id:" + song.Id : song.Mid.Length > 0 ? "mid:" + song.Mid : string.Empty;
                if (key.Length == 0)
                {
                    continue;
                }

                var score = LyricsCandidateScorer.Score(
                    query.Title, query.Artist, query.Album, query.Duration,
                    song.Title, song.Artist, song.Album, song.Duration);
                if (!candidates.TryGetValue(key, out var existing) || score > existing.Score)
                {
                    candidates[key] = song with { Score = score };
                }
            }

            if (candidates.Values.Any(candidate => candidate.Score >= minimum))
            {
                break;
            }
        }

        var ordered = candidates.Values.OrderByDescending(c => c.Score).ToList();
        if (ordered.Count == 0)
        {
            return results;
        }

        if (maxCount == 1)
        {
            // 自动解析只要最佳一条：按分数逐个尝试，成功即止（与单候选流程一致，避免多余请求）。
            var attempts = 0;
            foreach (var candidate in ordered)
            {
                if (attempts >= 4)
                {
                    break;
                }

                cancellationToken.ThrowIfCancellationRequested();
                attempts++;
                var fetched = await TryFetchCandidateAsync(candidate, query.Duration, cancellationToken).ConfigureAwait(false);
                if (fetched != null)
                {
                    results.Add(fetched);
                    break;
                }
            }

            return results;
        }

        // 选择歌词列表：并行下载前几个候选，避免逐个串行等待导致超时。
        var batch = ordered.Take(maxCount + 1).ToList();
        cancellationToken.ThrowIfCancellationRequested();
        var fetchedItems = await Task.WhenAll(
            batch.Select(candidate => TryFetchCandidateAsync(candidate, query.Duration, cancellationToken))).ConfigureAwait(false);
        foreach (var item in fetchedItems)
        {
            if (item != null && results.Count < maxCount)
            {
                results.Add(item);
            }
        }

        return results;
    }

    /// <summary>单个候选的歌词下载时限：慢候选直接丢弃，不拖累整批候选与其他来源。</summary>
    private static readonly TimeSpan CandidateFetchTimeout = TimeSpan.FromSeconds(6);

    /// <summary>搜索阶段（多个查询词 × 主/备搜索接口）的总时间预算，避免慢响应拖住候选列表与其它来源。</summary>
    private static readonly TimeSpan SearchBudget = TimeSpan.FromSeconds(4);

    private async Task<LyricsCandidate?> TryFetchCandidateAsync(QqSong candidate, TimeSpan trackDuration, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CandidateFetchTimeout);
        var token = timeout.Token;
        LyricsPayload? payload = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(candidate.Id))
            {
                payload = await FetchQrcAsync(candidate.Id, token).ConfigureAwait(false);
            }

            if (payload == null && !string.IsNullOrWhiteSpace(candidate.Mid))
            {
                payload = await FetchLrcAsync(candidate.Mid, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // 单个候选超时或请求失败：仅丢弃该候选。
            payload = null;
        }

        if (payload == null)
        {
            return null;
        }

        var itemId = candidate.Id.Length > 0 ? candidate.Id : candidate.Mid;
        var finalPayload = payload with { ProviderItemId = itemId };
        var document = LyricsDocumentBuilder.Build(finalPayload, LyricsSourceKind.QqMusic, trackDuration);
        if (document == null || LyricsService.IsInstrumentalPlaceholder(document))
        {
            return null;
        }

        return new LyricsCandidate(Id, candidate.Title, candidate.Artist, candidate.Album, candidate.Duration, candidate.Score, finalPayload);
    }

    // ----------------------------------------------------------------- 搜索

    private static async Task<IReadOnlyList<QqSong>> SearchSongsAsync(string query, CancellationToken cancellationToken)
    {
        // 首选 client_search_cp（返回完整曲目信息：id / mid / 时长 / 歌手 / 专辑）
        try
        {
            var list = await SearchClientSearchAsync(query, cancellationToken).ConfigureAwait(false);
            if (list.Count > 0)
            {
                return list;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // 继续尝试备用接口
        }

        try
        {
            return await SearchPrimaryAsync(query, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return [];
        }
    }

    private static async Task<IReadOnlyList<QqSong>> SearchClientSearchAsync(string query, CancellationToken cancellationToken)
    {
        var url = $"https://c.y.qq.com/soso/fcgi-bin/client_search_cp?format=json&w={Uri.EscapeDataString(query)}&n=10&p=1&cr=1&new_json=1";
        using var request = LyricsHttp.CreateRequest(HttpMethod.Get, url, "https://y.qq.com/");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var body = await LyricsHttp.ReadStringAsync(response, cancellationToken).ConfigureAwait(false);
        return ParseClientSearch(body);
    }

    internal static IReadOnlyList<QqSong> ParseClientSearch(string? body)
    {
        var songs = new List<QqSong>();
        if (string.IsNullOrWhiteSpace(body))
        {
            return songs;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("song", out var songNode) ||
                !songNode.TryGetProperty("list", out var list) ||
                list.ValueKind != JsonValueKind.Array)
            {
                return songs;
            }

            foreach (var item in list.EnumerateArray())
            {
                var id = LyricsHttp.ReadString(item, "id") ?? string.Empty;
                var mid = LyricsHttp.ReadString(item, "mid") ?? string.Empty;
                var title = LyricsHttp.ReadString(item, "title", "name") ?? string.Empty;
                var album = item.TryGetProperty("album", out var albumNode)
                    ? LyricsHttp.ReadString(albumNode, "name", "title") ?? string.Empty
                    : string.Empty;
                var artist = ReadSingers(item, "singer");
                var duration = TimeSpan.FromSeconds(LyricsHttp.ReadDouble(item, "interval"));
                if ((id.Length == 0 && mid.Length == 0) || title.Length == 0)
                {
                    continue;
                }

                songs.Add(new QqSong(id, mid, title, artist, album, duration, 0));
            }
        }
        catch (JsonException)
        {
            // ignore malformed payload
        }

        return songs;
    }

    private static async Task<IReadOnlyList<QqSong>> SearchPrimaryAsync(string query, CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object>
        {
            ["music.search.SearchCgiService"] = new
            {
                method = "DoSearchForQQMusicDesktop",
                module = "music.search.SearchCgiService",
                param = new
                {
                    num_per_page = 10,
                    page_num = 1,
                    query,
                    search_type = 0,
                },
            },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://u.y.qq.com/cgi-bin/musicu.fcg");
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        request.Headers.Referrer = new Uri("https://y.qq.com/");
        request.Headers.TryAddWithoutValidation("Origin", "https://y.qq.com");

        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        using var document = await LyricsHttp.ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        var songs = new List<QqSong>();
        if (document == null || document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return songs;
        }

        if ((!document.RootElement.TryGetProperty("music.search.SearchCgiService", out var service) &&
             !document.RootElement.TryGetProperty("req_1", out service)) ||
            !service.TryGetProperty("data", out var data) ||
            !data.TryGetProperty("body", out var body) ||
            !body.TryGetProperty("song", out var songNode) ||
            !songNode.TryGetProperty("list", out var list) ||
            list.ValueKind != JsonValueKind.Array)
        {
            return songs;
        }

        foreach (var item in list.EnumerateArray())
        {
            var id = LyricsHttp.ReadString(item, "id") ?? string.Empty;
            var mid = LyricsHttp.ReadString(item, "mid") ?? string.Empty;
            var title = LyricsHttp.ReadString(item, "title", "name") ?? string.Empty;
            var album = item.TryGetProperty("album", out var albumNode) ? LyricsHttp.ReadString(albumNode, "title", "name") ?? string.Empty : string.Empty;
            var artist = ReadSingers(item, "singer");
            var duration = TimeSpan.FromSeconds(LyricsHttp.ReadDouble(item, "interval"));
            if ((id.Length == 0 && mid.Length == 0) || title.Length == 0)
            {
                continue;
            }

            songs.Add(new QqSong(id, mid, title, artist, album, duration, 0));
        }

        return songs;
    }

    private static string ReadSingers(JsonElement item, string propertyName)
    {
        if (!item.TryGetProperty(propertyName, out var singers) || singers.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        return string.Join(
            " / ",
            singers.EnumerateArray()
                .Select(singer => LyricsHttp.ReadString(singer, "name"))
                .Where(name => !string.IsNullOrWhiteSpace(name)));
    }

    // ----------------------------------------------------------------- QRC

    private static async Task<LyricsPayload?> FetchQrcAsync(string musicId, CancellationToken cancellationToken)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["version"] = "15",
            ["miniversion"] = "82",
            ["lrctype"] = "4",
            ["musicid"] = musicId,
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://c.y.qq.com/qqmusic/fcgi-bin/lyric_download.fcg")
        {
            Content = content,
        };
        request.Headers.Referrer = new Uri("https://y.qq.com/");
        request.Headers.ConnectionClose = true;

        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var body = await LyricsHttp.ReadStringAsync(response, cancellationToken).ConfigureAwait(false);
        var (original, translation, romanization) = ParseQrcResponse(body);

        var qrcContent = QrcText.DecodePayload(original);
        if (string.IsNullOrWhiteSpace(qrcContent) || QrcParser.Parse(qrcContent).Count == 0)
        {
            return null;
        }

        return new LyricsPayload(
            LyricsFormat.Qrc,
            qrcContent,
            QrcText.DecodePayload(translation),
            QrcText.DecodePayload(romanization));
    }

    internal static (string? Original, string? Translation, string? Romanization) ParseQrcResponse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (null, null, null);
        }

        var xml = body.Trim();
        if (xml.StartsWith("<!--", StringComparison.Ordinal))
        {
            xml = xml[4..];
        }

        if (xml.EndsWith("-->", StringComparison.Ordinal))
        {
            xml = xml[..^3];
        }

        // QQ 偶尔返回空的 <tag attr=""/> 片段导致 XML 非法，先剔除。
        xml = MalformedEmptyTagRegex().Replace(xml, string.Empty);
        try
        {
            var document = XDocument.Parse(xml, LoadOptions.None);
            string? Read(string name) =>
                document.Descendants()
                    .FirstOrDefault(element => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?.Value is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

            return (Read("content"), Read("contentts"), Read("contentroma"));
        }
        catch (XmlException)
        {
            return (null, null, null);
        }
    }

    // ----------------------------------------------------------------- LRC

    private static async Task<LyricsPayload?> FetchLrcAsync(string mid, CancellationToken cancellationToken)
    {
        var url = $"https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid={Uri.EscapeDataString(mid)}&g_tk=5381&format=json&nobase64=1";
        using var request = LyricsHttp.CreateRequest(HttpMethod.Get, url, "https://y.qq.com/");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var body = await LyricsHttp.ReadStringAsync(response, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        var match = JsonpRegex().Match(body);
        var json = match.Success ? match.Groups[1].Value : body;
        try
        {
            using var document = JsonDocument.Parse(json);
            var lyric = LyricsHttp.ReadString(document.RootElement, "lyric");
            if (string.IsNullOrWhiteSpace(lyric) || LrcParser.Parse(lyric).Count == 0)
            {
                return null;
            }

            var translation = LyricsHttp.ReadString(document.RootElement, "trans");
            return new LyricsPayload(
                LyricsFormat.Lrc,
                lyric,
                string.IsNullOrWhiteSpace(translation) ? null : translation);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^[^{]*(\{.*\})[^}]*$", RegexOptions.Singleline)]
    private static partial Regex JsonpRegex();

    [GeneratedRegex("<[A-Za-z_][\\w:.-]*=\"[^\"]*\"\\s*/>")]
    private static partial Regex MalformedEmptyTagRegex();
}
