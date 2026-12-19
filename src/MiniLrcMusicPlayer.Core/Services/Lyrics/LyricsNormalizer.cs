using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics;

/// <summary>歌词文档规范化：排序、补全行/字结束时间、丢弃空行。</summary>
public static class LyricsNormalizer
{
    public static LyricsDocument Normalize(
        IReadOnlyList<LyricLine> rawLines,
        LyricsFormat format,
        LyricsSourceKind source,
        string? providerItemId,
        TimeSpan trackDuration)
    {
        var ordered = rawLines
            .Select(line => line with
            {
                StartTime = Clamp(line.StartTime),
                Words = line.Words
                    .Select(word => new LyricWord(Clamp(word.StartTime), Clamp(word.EndTime), word.Text ?? string.Empty))
                    .ToArray(),
            })
            .OrderBy(line => line.StartTime)
            .ToList();

        var count = ordered.Count;
        for (var i = 0; i < count; i++)
        {
            var line = ordered[i];
            var start = line.StartTime;

            TimeSpan? nextLaterStart = null;
            for (var j = i + 1; j < count; j++)
            {
                if (ordered[j].StartTime > start)
                {
                    nextLaterStart = ordered[j].StartTime;
                    break;
                }
            }

            // 补全逐字结束时间
            var words = line.Words.ToArray();
            for (var w = 0; w < words.Length; w++)
            {
                var word = words[w];
                if (word.EndTime > word.StartTime)
                {
                    continue;
                }

                var end = word.EndTime;
                if (w + 1 < words.Length && words[w + 1].StartTime > word.StartTime)
                {
                    end = words[w + 1].StartTime;
                }
                else if (line.EndTime > word.StartTime)
                {
                    end = line.EndTime;
                }
                else if (nextLaterStart.HasValue)
                {
                    end = nextLaterStart.Value;
                }

                if (end < word.StartTime)
                {
                    end = word.StartTime;
                }

                words[w] = word with { EndTime = end };
            }

            var lineEnd = line.EndTime;
            if (lineEnd <= start)
            {
                if (nextLaterStart.HasValue)
                {
                    lineEnd = nextLaterStart.Value;
                }
                else
                {
                    var lastWordEnd = words.Length > 0 ? words.Max(word => word.EndTime) : start;
                    var fallback = start + TimeSpan.FromSeconds(8);
                    if (trackDuration > start)
                    {
                        fallback = trackDuration;
                    }

                    lineEnd = lastWordEnd > fallback ? lastWordEnd : fallback;
                }
            }

            ordered[i] = line with { EndTime = lineEnd, Words = words };
        }

        var filtered = ordered
            .Where(line => !string.IsNullOrWhiteSpace(line.Text) || line.Words.Any(word => !string.IsNullOrWhiteSpace(word.Text)))
            .ToArray();

        var hasWordTiming = filtered.Any(line => line.Words.Any(word => word.EndTime > word.StartTime));
        var syncMode = hasWordTiming
            ? LyricsSyncMode.Word
            : filtered.Length > 0 ? LyricsSyncMode.Line : LyricsSyncMode.Unsynced;

        return new LyricsDocument(filtered, syncMode, format, source, providerItemId);
    }

    private static TimeSpan Clamp(TimeSpan value) => value < TimeSpan.Zero ? TimeSpan.Zero : value;
}
