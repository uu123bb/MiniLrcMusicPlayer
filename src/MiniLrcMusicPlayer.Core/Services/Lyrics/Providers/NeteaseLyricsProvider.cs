using System.Text.Json;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Parsers;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Providers;

/// <summary>网易云音乐歌词来源：搜索接口 + /api/song/lyric（lrc + tlyric 翻译）。</summary>
public sealed class NeteaseLyricsProvider : ILyricsProvider
{
    private static readonly HttpClient Http = LyricsHttp.CreateClient();

    public string Id => "netease";
    public string DisplayName => "网易云音乐";

    public async Task<LyricsFetchResult?> FetchAsync(LyricsQuery query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query.Title))
        {
            return null;
        }

        var minimum = LyricsCandidateScorer.MinimumScore(query.Duration);
        (string Id, string Title, string Artist, string Album, TimeSpan Duration, int Score)? best = null;

        foreach (var searchQuery in LyricsTextUtil.BuildSearchQueries(query.Title, query.Artist, query.Album))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = await SearchAsync(searchQuery, query, cancellationToken).ConfigureAwait(false);
            if (candidate == null)
            {
                continue;
            }

            if (best == null || candidate.Value.Score > best.Value.Score)
            {
                best = candidate;
            }

            if (best.Value.Score >= minimum)
            {
                break;
            }
        }

        if (best == null)
        {
            return null;
        }

        var payload = await FetchLyricsAsync(best.Value.Id, cancellationToken).ConfigureAwait(false);
        if (payload == null)
        {
            return null;
        }

        return new LyricsFetchResult(
            payload with { ProviderItemId = best.Value.Id },
            best.Value.Score,
            best.Value.Title,
            best.Value.Artist);
    }

    private static async Task<(string Id, string Title, string Artist, string Album, TimeSpan Duration, int Score)?> SearchAsync(
        string searchQuery,
        LyricsQuery query,
        CancellationToken cancellationToken)
    {
        var url = $"https://music.163.com/api/search/get/web?s={Uri.EscapeDataString(searchQuery)}&type=1&limit=10&offset=0";
        using var request = LyricsHttp.CreateRequest(HttpMethod.Get, url, "https://music.163.com/");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        using var document = await LyricsHttp.ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        if (document == null ||
            document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("result", out var result) ||
            result.ValueKind != JsonValueKind.Object ||
            !result.TryGetProperty("songs", out var songs) ||
            songs.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        (string Id, string Title, string Artist, string Album, TimeSpan Duration, int Score)? best = null;
        foreach (var song in songs.EnumerateArray())
        {
            if (song.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = LyricsHttp.ReadString(song, "id");
            var title = LyricsHttp.ReadString(song, "name");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var artist = ReadArtists(song);
            var album = song.TryGetProperty("album", out var albumNode) ? LyricsHttp.ReadString(albumNode, "name") ?? string.Empty : string.Empty;
            var duration = TimeSpan.FromMilliseconds(LyricsHttp.ReadDouble(song, "duration"));
            var aliases = ReadStringArray(song, "alias").Concat(ReadStringArray(song, "transNames")).ToArray();
            var score = LyricsCandidateScorer.Score(
                query.Title, query.Artist, query.Album, query.Duration,
                title, artist, album, duration, aliases);

            if (best == null || score > best.Value.Score)
            {
                best = (id, title, artist, album, duration, score);
            }
        }

        return best;
    }

    private static async Task<LyricsPayload?> FetchLyricsAsync(string id, CancellationToken cancellationToken)
    {
        var url = $"https://music.163.com/api/song/lyric?id={Uri.EscapeDataString(id)}&lv=-1&kv=-1&tv=-1";
        using var request = LyricsHttp.CreateRequest(HttpMethod.Get, url, "https://music.163.com/");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        using var document = await LyricsHttp.ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        if (document == null)
        {
            return null;
        }

        var lyric = ReadNested(document.RootElement, "lrc");
        if (string.IsNullOrWhiteSpace(lyric) || LrcParser.Parse(lyric).Count == 0)
        {
            return null;
        }

        var translation = ReadNested(document.RootElement, "tlyric");
        return new LyricsPayload(
            LyricsFormat.Lrc,
            lyric,
            string.IsNullOrWhiteSpace(translation) ? null : translation);
    }

    private static string? ReadNested(JsonElement root, string propertyName)
    {
        return root.ValueKind == JsonValueKind.Object &&
               root.TryGetProperty(propertyName, out var container) &&
               container.ValueKind == JsonValueKind.Object &&
               container.TryGetProperty("lyric", out var lyric) &&
               lyric.ValueKind == JsonValueKind.String
            ? lyric.GetString()
            : null;
    }

    private static string ReadArtists(JsonElement song)
    {
        if (!song.TryGetProperty("artists", out var artists) || artists.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        return string.Join(
            " / ",
            artists.EnumerateArray()
                .Select(artist => LyricsHttp.ReadString(artist, "name"))
                .Where(name => !string.IsNullOrWhiteSpace(name)));
    }

    private static IEnumerable<string> ReadStringArray(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) || property.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var item in property.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
            {
                yield return item.GetString()!;
            }
        }
    }
}
