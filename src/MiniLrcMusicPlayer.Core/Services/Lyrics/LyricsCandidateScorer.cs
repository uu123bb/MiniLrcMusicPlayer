namespace MiniLrcMusicPlayer.Core.Services.Lyrics;

/// <summary>为在线歌词候选打分：标题、歌手、专辑、时长与版本词一致性。</summary>
public static class LyricsCandidateScorer
{
    private static readonly string[] VersionWords =
    [
        "live", "remix", "cover", "instrumental", "karaoke", "伴奏", "纯音乐", "现场",
    ];

    public static int Score(
        string queryTitle,
        string queryArtist,
        string? queryAlbum,
        TimeSpan queryDuration,
        string candidateTitle,
        string candidateArtist,
        string? candidateAlbum,
        TimeSpan candidateDuration,
        IEnumerable<string>? aliases = null,
        int sourceBonus = 0)
    {
        var score = sourceBonus;
        var infoTitle = LyricsTextUtil.NormalizeComparable(queryTitle);
        var infoArtist = LyricsTextUtil.NormalizeComparable(queryArtist);
        var infoAlbum = LyricsTextUtil.NormalizeComparable(queryAlbum);

        var candidateTitles = (aliases ?? [])
            .Append(candidateTitle)
            .Select(LyricsTextUtil.NormalizeComparable)
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var title = LyricsTextUtil.NormalizeComparable(candidateTitle);
        var artist = LyricsTextUtil.NormalizeComparable(candidateArtist);
        var album = LyricsTextUtil.NormalizeComparable(candidateAlbum);

        if (candidateTitles.Any(value => value.Equals(infoTitle, StringComparison.OrdinalIgnoreCase)))
        {
            score += 80;
        }
        else if (candidateTitles.Any(value =>
                     value.Contains(infoTitle, StringComparison.OrdinalIgnoreCase) ||
                     infoTitle.Contains(value, StringComparison.OrdinalIgnoreCase)))
        {
            score += 45;
        }
        else
        {
            score -= 70;
        }

        if (infoArtist.Length > 0 && artist.Length > 0)
        {
            var queryArtists = LyricsTextUtil.SplitArtists(queryArtist);
            var foundArtists = LyricsTextUtil.SplitArtists(candidateArtist);
            if (queryArtists.Any(a => foundArtists.Any(b =>
                    a.Equals(b, StringComparison.OrdinalIgnoreCase) ||
                    a.Contains(b, StringComparison.OrdinalIgnoreCase) ||
                    b.Contains(a, StringComparison.OrdinalIgnoreCase))))
            {
                score += foundArtists.Any(a => queryArtists.Any(b => a.Equals(b, StringComparison.OrdinalIgnoreCase))) ? 35 : 22;
            }
            else if (artist.Equals(infoArtist, StringComparison.OrdinalIgnoreCase))
            {
                score += 35;
            }
            else if (artist.Contains(infoArtist, StringComparison.OrdinalIgnoreCase) ||
                     infoArtist.Contains(artist, StringComparison.OrdinalIgnoreCase))
            {
                score += 22;
            }
        }

        if (infoAlbum.Length > 0 && album.Length > 0)
        {
            if (album.Equals(infoAlbum, StringComparison.OrdinalIgnoreCase))
            {
                score += 20;
            }
            else if (album.Contains(infoAlbum, StringComparison.OrdinalIgnoreCase) ||
                     infoAlbum.Contains(album, StringComparison.OrdinalIgnoreCase))
            {
                score += 12;
            }
        }

        if (queryDuration > TimeSpan.Zero && candidateDuration > TimeSpan.Zero)
        {
            var diffSeconds = Math.Abs((queryDuration - candidateDuration).TotalSeconds);
            score += diffSeconds switch
            {
                <= 2 => 45,
                <= 5 => 35,
                <= 10 => 25,
                <= 20 => 10,
                <= 45 => -10,
                _ => -35,
            };
        }

        if (!SameVersion(infoTitle, title))
        {
            score -= 25;
        }

        return score;
    }

    public static int MinimumScore(TimeSpan queryDuration) => queryDuration > TimeSpan.Zero ? 80 : 60;

    private static bool SameVersion(string queryTitle, string candidateTitle)
    {
        foreach (var word in VersionWords)
        {
            if (queryTitle.Contains(word, StringComparison.OrdinalIgnoreCase) !=
                candidateTitle.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }
}
