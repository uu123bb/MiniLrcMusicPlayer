using System.Globalization;
using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Parsers;

/// <summary>
/// QQ 音乐 QRC 歌词解析（逐字同步）。
/// 行格式：<c>[行开始毫秒,行时长毫秒]字(开始毫秒,时长毫秒)字(开始毫秒,时长毫秒)...</c>；
/// <c>[kana:...]</c> 行解析为 Ruby 注音。元数据行（如 <c>[ti:...]</c>）自动跳过。
/// </summary>
public static class QrcParser
{
    public static IReadOnlyList<LyricLine> Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return [];
        }

        var lines = new List<LyricLine>();
        string? kanaPayload = null;

        // QQ 有时把换行转义成字面量 "\n" 放在单个字符串里。
        var normalized = content
            .Replace("\\r\\n", "\n")
            .Replace("\\n", "\n")
            .Replace("\\r", "\n")
            .Replace("\r\n", "\n")
            .Replace('\r', '\n');

        foreach (var rawLine in normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kana = KanaRubyParser.ExtractPayload(rawLine);
            if (kana != null)
            {
                if (string.IsNullOrEmpty(kanaPayload) && kana.Length > 0)
                {
                    kanaPayload = kana;
                }

                continue;
            }

            if (!TryParseLineHeader(rawLine, out var lineStartMs, out var lineDurationMs, out var contentText))
            {
                continue;
            }

            var lineStart = TimeSpan.FromMilliseconds(lineStartMs);
            var words = ParseWords(contentText, lineStartMs, lineStartMs + lineDurationMs);
            var text = words.Count > 0
                ? string.Concat(words.Select(word => word.Text))
                : contentText.Trim();

            lines.Add(new LyricLine(
                lineStart,
                lineStart.Add(TimeSpan.FromMilliseconds(lineDurationMs)),
                text,
                words));
        }

        return KanaRubyParser.Attach(lines, kanaPayload);
    }

    private static bool TryParseLineHeader(string line, out int startMs, out int durationMs, out string content)
    {
        startMs = 0;
        durationMs = 0;
        content = string.Empty;

        if (line.Length < 5 || line[0] != '[')
        {
            return false;
        }

        var comma = line.IndexOf(',', 1);
        if (comma <= 1)
        {
            return false;
        }

        var close = line.IndexOf(']', comma + 1);
        if (close <= comma + 1)
        {
            return false;
        }

        if (!TryParseInt(line.AsSpan(1, comma - 1), out startMs) ||
            !TryParseInt(line.AsSpan(comma + 1, close - comma - 1), out durationMs))
        {
            return false;
        }

        content = line[(close + 1)..];
        return true;
    }

    private static IReadOnlyList<LyricWord> ParseWords(string content, int lineStartMs, int lineEndMs)
    {
        var words = new List<LyricWord>();
        var textStart = 0;
        var search = 0;

        while (search < content.Length)
        {
            var open = content.IndexOf('(', search);
            if (open < 0)
            {
                break;
            }

            var comma = content.IndexOf(',', open + 1);
            var close = comma >= 0 ? content.IndexOf(')', comma + 1) : -1;
            if (comma <= open + 1 || close <= comma + 1 ||
                !TryParseInt(content.AsSpan(open + 1, comma - open - 1), out var startMs) ||
                !TryParseInt(content.AsSpan(comma + 1, close - comma - 1), out var durationMs))
            {
                search = open + 1;
                continue;
            }

            var start = TimeSpan.FromMilliseconds(startMs);
            words.Add(new LyricWord(start, start.Add(TimeSpan.FromMilliseconds(durationMs)), content[textStart..open]));
            textStart = close + 1;
            search = textStart;
        }

        // 末尾残留的文本没有时间标签，挂到行尾。
        if (textStart < content.Length)
        {
            var tail = content[textStart..].Trim();
            if (tail.Length > 0)
            {
                words.Add(new LyricWord(
                    TimeSpan.FromMilliseconds(lineEndMs),
                    TimeSpan.FromMilliseconds(lineEndMs),
                    tail));
            }
        }

        return words;
    }

    private static bool TryParseInt(ReadOnlySpan<char> value, out int result) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
}
