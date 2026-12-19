using System.Text.RegularExpressions;
using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Parsers;

/// <summary>把翻译 / 罗马音等"第二条时间轴"按时间戳对齐到主歌词行上。</summary>
public static class SecondaryLyricsMerger
{
    private static readonly TimeSpan Tolerance = TimeSpan.FromMilliseconds(200);
    private const string EmptyMarker = "//";

    private static readonly Regex QrcLineRegex = new(@"^\[\d+,\d+\]", RegexOptions.Multiline | RegexOptions.Compiled);

    public static IReadOnlyList<LyricLine> Attach(
        IReadOnlyList<LyricLine> lines,
        string? secondaryContent,
        Func<LyricLine, string, LyricLine> attach)
    {
        if (lines.Count == 0 || string.IsNullOrWhiteSpace(secondaryContent))
        {
            return lines;
        }

        var secondary = ParseSecondary(secondaryContent);
        if (secondary.Count == 0)
        {
            return lines;
        }

        var ordered = secondary.OrderBy(line => line.StartTime).ToArray();
        var result = lines.ToArray();
        var next = 0;

        for (var i = 0; i < result.Length && next < ordered.Length; i++)
        {
            var start = result[i].StartTime;

            // 丢掉没有对应主歌词行的次要行
            while (next < ordered.Length && ordered[next].StartTime < start - Tolerance)
            {
                next++;
            }

            if (next >= ordered.Length || ordered[next].StartTime > start + Tolerance)
            {
                continue;
            }

            var text = ordered[next].Text?.Trim() ?? string.Empty;
            next++;
            if (text.Length > 0 && text != EmptyMarker)
            {
                result[i] = attach(result[i], text);
            }
        }

        return result;
    }

    /// <summary>次要时间轴可能是 QRC（逐字翻译/音译）也可能是普通 LRC。</summary>
    public static IReadOnlyList<LyricLine> ParseSecondary(string content)
    {
        var normalized = content.Replace("\\r\\n", "\n").Replace("\\n", "\n").Replace("\\r", "\n");
        if (QrcLineRegex.IsMatch(normalized))
        {
            var qrc = QrcParser.Parse(normalized);
            if (qrc.Count > 0)
            {
                return qrc;
            }
        }

        return LrcParser.Parse(normalized);
    }
}
