using System.Text.RegularExpressions;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics;

/// <summary>搜索文本归一化与查询词构造（"标题 - 歌手" → "标题 歌手" → …）。</summary>
public static partial class LyricsTextUtil
{
    public static string NormalizeSpaces(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        return string.Join(
            " ",
            text.Replace('/', ' ').Replace('\\', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    public static string NormalizeComparable(string? text)
    {
        var value = NormalizeSpaces(text);
        foreach (var ch in new[] { '\u3000', '・', '-', '_', '(', ')', '[', ']', '【', '】', '「', '」', '『', '』' })
        {
            value = value.Replace(ch, ' ');
        }

        return NormalizeSpaces(value);
    }

    public static IEnumerable<string> BuildSearchQueries(string? title, string? artist, string? album)
    {
        var t = NormalizeSpaces(title);
        var a = NormalizeSpaces(artist);
        var al = NormalizeSpaces(album);
        if (t.Length == 0)
        {
            yield break;
        }

        var queries = new[]
        {
            a.Length > 0 ? $"{t} - {a}" : null,
            a.Length > 0 ? $"{t} {a}" : null,
            a.Length > 0 ? $"{a} - {t} {al}" : null,
            al.Length > 0 ? $"{t} {al}" : null,
            t,
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var query in queries)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                continue;
            }

            var normalized = NormalizeSpaces(query);
            if (normalized.Length > 0 && seen.Add(normalized))
            {
                yield return normalized;
            }
        }
    }

    public static IReadOnlyList<string> SplitArtists(string? artist)
    {
        if (string.IsNullOrWhiteSpace(artist))
        {
            return [];
        }

        return ArtistSeparatorRegex()
            .Split(artist)
            .Select(NormalizeComparable)
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    [GeneratedRegex(@"[,/&;、]| feat\.? | ft\.? | with ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtistSeparatorRegex();
}
