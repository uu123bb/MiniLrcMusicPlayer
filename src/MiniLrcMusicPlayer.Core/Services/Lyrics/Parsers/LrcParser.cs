using System.Globalization;
using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Parsers;

/// <summary>
/// LRC 歌词解析。支持 <c>[mm:ss]</c>、<c>[mm:ss.xx]</c>、<c>[mm:ss.xxx]</c>、<c>[mm:ss:xx]</c>，
/// 一行多个时间戳、<c>[offset:毫秒]</c> 偏移，以及增强型 LRC 的行内逐字标签 <c>&lt;mm:ss.xx&gt;</c>。
/// </summary>
public static class LrcParser
{
    public static IReadOnlyList<LyricLine> Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return [];
        }

        var entries = new List<(TimeSpan Start, string Text, IReadOnlyList<LyricWord> Words)>();
        var timestamps = new List<TimeSpan>();
        var offset = TimeSpan.Zero;

        foreach (var rawLine in content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            timestamps.Clear();
            var index = ReadLeadingTags(rawLine, timestamps, ref offset);
            if (timestamps.Count == 0)
            {
                continue;
            }

            var text = rawLine[index..].Trim();
            var (plain, words) = ParseEnhancedWords(text);

            foreach (var timestamp in timestamps)
            {
                var start = timestamp - offset;
                var shiftedWords = words.Count > 0
                    ? words.Select(w => new LyricWord(w.StartTime - offset, w.EndTime - offset, w.Text)).ToArray()
                    : (IReadOnlyList<LyricWord>)[];
                entries.Add((start, plain, shiftedWords));
            }
        }

        // 稳定排序：相同时间戳保持原始行序。
        return entries
            .Select((entry, order) => (entry, order))
            .OrderBy(item => item.entry.Start)
            .ThenBy(item => item.order)
            .Select(item => new LyricLine(item.entry.Start, TimeSpan.Zero, item.entry.Text, item.entry.Words))
            .ToArray();
    }

    private static int ReadLeadingTags(string line, List<TimeSpan> timestamps, ref TimeSpan offset)
    {
        var index = 0;
        while (index < line.Length && line[index] == '[')
        {
            var close = line.IndexOf(']', index + 1);
            if (close < 0)
            {
                break;
            }

            var tag = line.AsSpan(index + 1, close - index - 1);
            if (TryParseTimestamp(tag, out var timestamp))
            {
                timestamps.Add(timestamp);
                index = close + 1;
                continue;
            }

            // 已经读过时间戳后，后续方括号内容属于歌词正文（例如 [合唱]）。
            if (timestamps.Count > 0)
            {
                break;
            }

            ReadOffsetTag(tag, ref offset);
            index = close + 1;
        }

        return index;
    }

    private static void ReadOffsetTag(ReadOnlySpan<char> tag, ref TimeSpan offset)
    {
        var colon = tag.IndexOf(':');
        if (colon <= 0)
        {
            return;
        }

        if (!tag[..colon].Trim().Equals("offset", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (int.TryParse(tag[(colon + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms))
        {
            offset = TimeSpan.FromMilliseconds(ms);
        }
    }

    public static bool TryParseTimestamp(ReadOnlySpan<char> tag, out TimeSpan timestamp)
    {
        timestamp = TimeSpan.Zero;
        var colon = tag.IndexOf(':');
        if (colon <= 0 || !TryParseDigits(tag[..colon], out var minutes))
        {
            return false;
        }

        var rest = tag[(colon + 1)..];
        var fractionSeparator = rest.IndexOfAny('.', ':');
        var secondsSpan = fractionSeparator < 0 ? rest : rest[..fractionSeparator];
        if (!TryParseDigits(secondsSpan, out var seconds))
        {
            return false;
        }

        var milliseconds = 0;
        if (fractionSeparator >= 0 && !TryParseFraction(rest[(fractionSeparator + 1)..], out milliseconds))
        {
            return false;
        }

        timestamp = TimeSpan.FromMilliseconds(((long)minutes * 60 + seconds) * 1000 + milliseconds);
        return true;
    }

    private static bool TryParseDigits(ReadOnlySpan<char> value, out int result)
    {
        result = 0;
        if (value.IsEmpty)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }
        }

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
    }

    /// <summary>把小数秒换算为毫秒：<c>.5</c>、<c>.50</c>、<c>.500</c> 都等于 500ms。</summary>
    private static bool TryParseFraction(ReadOnlySpan<char> value, out int milliseconds)
    {
        milliseconds = 0;
        if (value.IsEmpty)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }
        }

        for (var i = 0; i < 3; i++)
        {
            milliseconds = milliseconds * 10 + (i < value.Length ? value[i] - '0' : 0);
        }

        return true;
    }

    /// <summary>解析增强型 LRC：<c>&lt;mm:ss.xx&gt;词&lt;mm:ss.xx&gt;词</c>，返回纯文本与逐字时间。</summary>
    private static (string Text, IReadOnlyList<LyricWord> Words) ParseEnhancedWords(string text)
    {
        if (!text.Contains('<'))
        {
            return (text, []);
        }

        var marks = new List<(int TagStart, int TagEnd, TimeSpan Time)>();
        var cursor = 0;
        while (cursor < text.Length)
        {
            var open = text.IndexOf('<', cursor);
            if (open < 0)
            {
                break;
            }

            var close = text.IndexOf('>', open + 1);
            if (close < 0)
            {
                break;
            }

            if (TryParseTimestamp(text.AsSpan(open + 1, close - open - 1), out var time))
            {
                marks.Add((open, close, time));
            }

            cursor = close + 1;
        }

        if (marks.Count == 0)
        {
            return (text, []);
        }

        var plain = new System.Text.StringBuilder();
        var words = new List<LyricWord>();
        var wordStarts = new List<(int PlainStart, TimeSpan Time)>();

        // 首个标签之前的文本没有时间信息：若为空则忽略，否则并入第一个词。
        var prefix = text[..marks[0].TagStart];
        if (!string.IsNullOrEmpty(prefix))
        {
            plain.Append(prefix);
        }

        for (var i = 0; i < marks.Count; i++)
        {
            var contentStart = marks[i].TagEnd + 1;
            var contentEnd = i + 1 < marks.Count ? marks[i + 1].TagStart : text.Length;
            var piece = text[contentStart..contentEnd];
            wordStarts.Add((plain.Length, marks[i].Time));
            plain.Append(piece);
        }

        for (var i = 0; i < wordStarts.Count; i++)
        {
            var startIndex = wordStarts[i].PlainStart;
            var endIndex = i + 1 < wordStarts.Count ? wordStarts[i + 1].PlainStart : plain.Length;
            var wordText = plain.ToString(startIndex, endIndex - startIndex);
            var endTime = i + 1 < wordStarts.Count ? wordStarts[i + 1].Time : wordStarts[i].Time;
            words.Add(new LyricWord(wordStarts[i].Time, endTime, wordText));
        }

        return (plain.ToString(), words);
    }
}
