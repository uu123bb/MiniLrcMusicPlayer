using System.Text.Json;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Crypto;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Parsers;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Providers;

/// <summary>酷狗音乐歌词来源：歌曲搜索 → 歌词候选检索 → 下载并解密 KRC（逐字 + 翻译 + 罗马音 + [kana] 注音）。</summary>
public sealed class KugouLyricsProvider : ILyricsProvider
{
    private static readonly HttpClient Http = LyricsHttp.CreateClient();

    public string Id => "kugou";
    public string DisplayName => "酷狗音乐";

    private sealed record KugouSong(string Hash, string Title, string Artist, string Album, TimeSpan Duration);
    private sealed record KugouCandidate(string Id, string AccessKey);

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
        if (maxCount <= 0 || string.IsNullOrWhiteSpace(query.Title))
        {
            return results;
        }

        var minimum = LyricsCandidateScorer.MinimumScore(query.Duration);
        var candidates = new Dictionary<string, (KugouSong Song, int Score)>(StringComparer.Ordinal);

        foreach (var searchQuery in LyricsTextUtil.BuildSearchQueries(query.Title, query.Artist, query.Album))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var songs = await SearchSongsAsync(searchQuery, cancellationToken).ConfigureAwait(false);
            foreach (var song in songs)
            {
                var key = $"{song.Hash}|{song.Title}|{song.Artist}";
                var score = LyricsCandidateScorer.Score(
                    query.Title, query.Artist, query.Album, query.Duration,
                    song.Title, song.Artist, song.Album, song.Duration,
                    sourceBonus: string.IsNullOrWhiteSpace(song.Hash) ? 0 : 5);
                if (!candidates.TryGetValue(key, out var existing) || score > existing.Score)
                {
                    candidates[key] = (song, score);
                }
            }

            if (candidates.Values.Any(candidate => candidate.Score >= minimum))
            {
                break;
            }
        }

        var attempts = 0;
        var maxAttempts = Math.Max(maxCount * 2, 3);
        foreach (var (song, score) in candidates.Values.OrderByDescending(c => c.Score))
        {
            if (results.Count >= maxCount || attempts >= maxAttempts)
            {
                break;
            }

            cancellationToken.ThrowIfCancellationRequested();
            attempts++;

            LyricsPayload? payload = null;
            try
            {
                payload = await FetchKrcAsync(song, query, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                payload = null;
            }

            if (payload == null)
            {
                continue;
            }

            var document = LyricsDocumentBuilder.Build(payload, LyricsSourceKind.Kugou, query.Duration);
            if (document == null || LyricsService.IsInstrumentalPlaceholder(document))
            {
                continue;
            }

            results.Add(new LyricsCandidate(Id, song.Title, song.Artist, song.Album, song.Duration, score, payload));
        }

        return results;
    }

    private static async Task<IReadOnlyList<KugouSong>> SearchSongsAsync(string query, CancellationToken cancellationToken)
    {
        var url = $"https://songsearch.kugou.com/song_search_v2?keyword={Uri.EscapeDataString(query)}&page=1&pagesize=10";
        using var request = LyricsHttp.CreateRequest(HttpMethod.Get, url, "https://www.kugou.com/");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        using var document = await LyricsHttp.ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        var songs = new List<KugouSong>();
        if (document == null ||
            !document.RootElement.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Object)
        {
            return songs;
        }

        JsonElement lists;
        if ((!data.TryGetProperty("lists", out lists) || lists.ValueKind != JsonValueKind.Array) &&
            (!data.TryGetProperty("info", out lists) || lists.ValueKind != JsonValueKind.Array))
        {
            return songs;
        }

        foreach (var item in lists.EnumerateArray())
        {
            var title = LyricsHttp.ReadString(item, "SongName", "songname", "songname_original") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var hash = LyricsHttp.ReadString(item, "FileHash", "hash") ?? string.Empty;
            var artist = LyricsHttp.ReadString(item, "SingerName", "singername") ?? string.Empty;
            var album = LyricsHttp.ReadString(item, "AlbumName", "album_name") ?? string.Empty;
            var duration = TimeSpan.FromSeconds(LyricsHttp.ReadDouble(item, "Duration", "duration"));
            songs.Add(new KugouSong(hash, title, artist, album, duration));
        }

        return songs;
    }

    private static async Task<LyricsPayload?> FetchKrcAsync(KugouSong song, LyricsQuery query, CancellationToken cancellationToken)
    {
        var candidate = await SearchLyricCandidateAsync(song, query, cancellationToken).ConfigureAwait(false);
        if (candidate == null)
        {
            return null;
        }

        var url = $"https://lyrics.kugou.com/download?ver=1&client=pc&id={Uri.EscapeDataString(candidate.Id)}&accesskey={Uri.EscapeDataString(candidate.AccessKey)}&fmt=krc&charset=utf8";
        using var request = LyricsHttp.CreateRequest(HttpMethod.Get, url, "https://www.kugou.com/");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        using var document = await LyricsHttp.ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        var encrypted = document == null ? null : LyricsHttp.ReadString(document.RootElement, "content");
        if (string.IsNullOrWhiteSpace(encrypted))
        {
            return null;
        }

        var decrypted = KrcDecrypter.Decrypt(encrypted);
        if (string.IsNullOrWhiteSpace(decrypted) || KrcParser.Parse(decrypted).Count == 0)
        {
            return null;
        }

        return new LyricsPayload(LyricsFormat.Krc, decrypted, ProviderItemId: candidate.Id);
    }

    private static async Task<KugouCandidate?> SearchLyricCandidateAsync(KugouSong song, LyricsQuery query, CancellationToken cancellationToken)
    {
        var artist = string.IsNullOrWhiteSpace(query.Artist) ? song.Artist : query.Artist;
        var keyword = string.IsNullOrWhiteSpace(artist) ? song.Title : $"{artist} - {song.Title}";
        var durationMs = (int)(song.Duration > TimeSpan.Zero ? song.Duration.TotalMilliseconds : query.Duration.TotalMilliseconds);
        var url = $"https://lyrics.kugou.com/search?ver=1&man=yes&client=pc&keyword={Uri.EscapeDataString(keyword)}&duration={durationMs}&hash={Uri.EscapeDataString(song.Hash)}";
        using var request = LyricsHttp.CreateRequest(HttpMethod.Get, url, "https://www.kugou.com/");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        using var document = await LyricsHttp.ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        if (document == null ||
            !document.RootElement.TryGetProperty("candidates", out var candidatesNode) ||
            candidatesNode.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        KugouCandidate? best = null;
        var bestScore = int.MinValue;
        foreach (var item in candidatesNode.EnumerateArray())
        {
            var id = LyricsHttp.ReadString(item, "id") ?? string.Empty;
            var accessKey = LyricsHttp.ReadString(item, "accesskey") ?? string.Empty;
            if (id.Length == 0 || accessKey.Length == 0)
            {
                continue;
            }

            var candidateSong = LyricsHttp.ReadString(item, "song") ?? string.Empty;
            var candidateSinger = LyricsHttp.ReadString(item, "singer") ?? string.Empty;
            var candidateDurationMs = LyricsHttp.ReadDouble(item, "duration");

            var score = 0;
            if (song.Hash.Length > 0)
            {
                score += 20;
            }

            if (durationMs > 0 && candidateDurationMs > 0)
            {
                var diff = Math.Abs(durationMs - candidateDurationMs);
                score += diff switch
                {
                    <= 1000 => 40,
                    <= 3000 => 30,
                    <= 8000 => 15,
                    _ => -20,
                };
            }

            if (song.Title.Length > 0 && candidateSong.Contains(song.Title, StringComparison.OrdinalIgnoreCase))
            {
                score += 20;
            }

            if (artist.Length > 0 && candidateSinger.Contains(artist, StringComparison.OrdinalIgnoreCase))
            {
                score += 15;
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = new KugouCandidate(id, accessKey);
            }
        }

        return best;
    }
}
