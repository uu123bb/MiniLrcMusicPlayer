using System.Globalization;
using System.Text;
using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Parsers;

/// <summary>
/// 解析整首歌词共享的 <c>[kana:...]</c> 元数据（QRC / KRC），把假名读音按"基字符覆盖数"映射为每行的 Ruby 片段。
/// </summary>
/// <remarks>
/// 载荷是一段覆盖整首歌的流：每个 token 以一个数字字符（0-9）表示覆盖的基字符数量，后面紧跟读音文本；
/// 读音中形如 <c>(开始,时长)</c> 的时间标注会被忽略。token 本身不带行/列锚点，所以必须靠校验和
/// （所有 token 的覆盖数之和 == 全文基字符数）来确定生成端使用的"基字符"口径：
/// 汉字（CJK 统一表意文字及扩展 A）各算一个，连续数字串整体算一个，平假名/片假名/拉丁字母不算基字符。
/// 若四种口径（数字串是否成组 × 々〆是否算基字符）都无法让总数吻合，则放弃注音而不是错位显示。
/// </remarks>
public static class KanaRubyParser
{
    public readonly record struct KanaToken(int Cover, string Reading);

    private readonly record struct BasePosition(int LineIndex, int CharIndex, int CharLength);

    private static readonly (bool DigitRuns, bool IterationMarks)[] Candidates =
    [
        (true, false),
        (false, false),
        (true, true),
        (false, true),
    ];

    /// <summary>若该行是 <c>[kana:...]</c> 标签，返回其中的载荷文本。</summary>
    public static string? ExtractPayload(string line)
    {
        if (line.Length < 8 || !line.StartsWith("[kana:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var close = line.LastIndexOf(']');
        if (close <= 6)
        {
            return null;
        }

        return line[6..close];
    }

    public static IReadOnlyList<KanaToken> ParseTokens(string payload)
    {
        var tokens = new List<KanaToken>();
        var index = 0;
        while (index < payload.Length)
        {
            var ch = payload[index];
            if (ch is < '0' or > '9')
            {
                index++;
                continue;
            }

            var cover = ch - '0';
            index++;
            var reading = ReadReading(payload, ref index);
            tokens.Add(new KanaToken(cover, reading));
        }

        return tokens;
    }

    private static string ReadReading(string payload, ref int index)
    {
        var builder = new StringBuilder();
        while (index < payload.Length)
        {
            var ch = payload[index];
            if (ch is >= '0' and <= '9')
            {
                break;
            }

            if (ch == '(')
            {
                var close = payload.IndexOf(')', index + 1);
                if (close > index && IsTimingFragment(payload, index + 1, close))
                {
                    index = close + 1;
                    continue;
                }
            }

            builder.Append(ch);
            index++;
        }

        return builder.ToString();
    }

    private static bool IsTimingFragment(string payload, int start, int close)
    {
        var comma = payload.IndexOf(',', start, close - start);
        if (comma <= start)
        {
            return false;
        }

        return int.TryParse(payload.AsSpan(start, comma - start), NumberStyles.None, CultureInfo.InvariantCulture, out _) &&
               int.TryParse(payload.AsSpan(comma + 1, close - comma - 1), NumberStyles.None, CultureInfo.InvariantCulture, out _);
    }

    /// <summary>把整首 kana 载荷映射到各行，返回带 RubySpans 的新行列表；无法对齐时原样返回。</summary>
    public static IReadOnlyList<LyricLine> Attach(IReadOnlyList<LyricLine> lines, string? kanaPayload)
    {
        if (lines.Count == 0 || string.IsNullOrEmpty(kanaPayload))
        {
            return lines;
        }

        var tokens = ParseTokens(kanaPayload);
        if (tokens.Count == 0)
        {
            return lines;
        }

        var totalCover = tokens.Sum(token => Math.Max(0, token.Cover));
        var positions = ResolvePositions(lines, totalCover);
        if (positions == null)
        {
            return lines;
        }

        var spansByLine = new List<LyricRubySpan>?[lines.Count];
        var cursor = 0;
        foreach (var token in tokens)
        {
            if (token.Cover <= 0)
            {
                continue;
            }

            if (cursor + token.Cover > positions.Count)
            {
                break;
            }

            var start = positions[cursor];
            var end = positions[cursor + token.Cover - 1];
            cursor += token.Cover;

            if (start.LineIndex != end.LineIndex || string.IsNullOrEmpty(token.Reading))
            {
                continue;
            }

            var length = end.CharIndex + end.CharLength - start.CharIndex;
            if (length <= 0)
            {
                continue;
            }

            spansByLine[start.LineIndex] ??= [];
            spansByLine[start.LineIndex]!.Add(new LyricRubySpan(start.CharIndex, length, token.Reading));
        }

        if (spansByLine.All(spans => spans is not { Count: > 0 }))
        {
            return lines;
        }

        var result = lines.ToArray();
        for (var i = 0; i < result.Length; i++)
        {
            if (spansByLine[i] is { Count: > 0 } spans)
            {
                result[i] = result[i] with { RubySpans = spans };
            }
        }

        return result;
    }

    private static List<BasePosition>? ResolvePositions(IReadOnlyList<LyricLine> lines, int totalCover)
    {
        if (totalCover <= 0)
        {
            return null;
        }

        foreach (var (digitRuns, iterationMarks) in Candidates)
        {
            var positions = CollectPositions(lines, digitRuns, iterationMarks);
            if (positions.Count == totalCover)
            {
                return positions;
            }
        }

        return null;
    }

    private static List<BasePosition> CollectPositions(IReadOnlyList<LyricLine> lines, bool digitRuns, bool iterationMarks)
    {
        var positions = new List<BasePosition>();
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var text = lines[lineIndex].Text ?? string.Empty;
            var index = 0;
            while (index < text.Length)
            {
                var ch = text[index];
                if (IsIdeograph(ch) || (iterationMarks && ch is '々' or '〆'))
                {
                    positions.Add(new BasePosition(lineIndex, index, 1));
                    index++;
                    continue;
                }

                if (digitRuns && IsDigit(ch))
                {
                    var start = index;
                    while (index < text.Length && IsDigit(text[index]))
                    {
                        index++;
                    }

                    positions.Add(new BasePosition(lineIndex, start, index - start));
                    continue;
                }

                index++;
            }
        }

        return positions;
    }

    public static bool IsIdeograph(char value) =>
        value is (>= '\u4E00' and <= '\u9FFF') or (>= '\u3400' and <= '\u4DBF');

    private static bool IsDigit(char value) =>
        value is (>= '0' and <= '9') or (>= '\uFF10' and <= '\uFF19');
}
