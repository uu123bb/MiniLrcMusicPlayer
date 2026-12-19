using System.Globalization;
using System.Text;
using System.Text.Json;
using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Parsers;

/// <summary>
/// 酷狗 KRC 歌词解析（逐字同步）。
/// 行格式：<c>[行开始毫秒,行时长毫秒]&lt;相对开始毫秒,时长毫秒,0&gt;字...</c>；
/// <c>[language:base64]</c> 提供翻译（type=1）与罗马音（type=0），<c>[kana:...]</c> 提供 Ruby 注音。
/// </summary>
public static class KrcParser
{
    private const string LanguageTag = "[language:";
    private const int RomanizationType = 0;
    private const int TranslationType = 1;
    private const string EmptyMarker = "//";

    public static IReadOnlyList<LyricLine> Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return [];
        }

        var lines = new List<LyricLine>();
        // 翻译/罗马音按"带时间标签的行"索引（即使该行没有解析出词也要占位）。
        var timedLineIndexes = new List<int>();
        var timedLineCount = 0;
        string? kanaPayload = null;

        foreach (var rawLine in content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            var kana = KanaRubyParser.ExtractPayload(trimmed);
            if (kana != null)
            {
                if (string.IsNullOrEmpty(kanaPayload) && kana.Length > 0)
                {
                    kanaPayload = kana;
                }

                continue;
            }

            if (!TryParseLineHeader(trimmed, out var lineStartMs, out var wordsStart))
            {
                continue;
            }

            var timedLineIndex = timedLineCount++;
            var words = ParseWords(trimmed.AsSpan(wordsStart), lineStartMs);
            if (words.Count == 0)
            {
                continue;
            }

            lines.Add(new LyricLine(
                words[0].StartTime,
                words[^1].EndTime,
                string.Concat(words.Select(word => word.Text)),
                words));
            timedLineIndexes.Add(timedLineIndex);
        }

        AttachLanguageBlocks(lines, timedLineIndexes, content);
        return KanaRubyParser.Attach(lines, kanaPayload);
    }

    private static bool TryParseLineHeader(string line, out int lineStartMs, out int wordsStart)
    {
        lineStartMs = 0;
        wordsStart = 0;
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

        if (!TryParseInt(line.AsSpan(1, comma - 1), out lineStartMs) ||
            !TryParseInt(line.AsSpan(comma + 1, close - comma - 1), out _))
        {
            return false;
        }

        wordsStart = close + 1;
        return true;
    }

    private static IReadOnlyList<LyricWord> ParseWords(ReadOnlySpan<char> content, int lineStartMs)
    {
        var words = new List<LyricWord>();
        var index = 0;
        while (index < content.Length)
        {
            var open = content[index..].IndexOf('<');
            if (open < 0)
            {
                break;
            }

            open += index;
            var close = content[open..].IndexOf('>');
            if (close < 0)
            {
                break;
            }

            close += open;
            if (!TryParseTiming(content[(open + 1)..close], out var offsetMs, out var durationMs))
            {
                index = open + 1;
                continue;
            }

            var textStart = close + 1;
            var next = content[textStart..].IndexOf('<');
            var textEnd = next < 0 ? content.Length : textStart + next;

            var start = TimeSpan.FromMilliseconds(lineStartMs + offsetMs);
            words.Add(new LyricWord(
                start,
                start.Add(TimeSpan.FromMilliseconds(durationMs)),
                content[textStart..textEnd].ToString()));
            index = textEnd;
        }

        return words;
    }

    private static bool TryParseTiming(ReadOnlySpan<char> timing, out int offsetMs, out int durationMs)
    {
        offsetMs = 0;
        durationMs = 0;
        var first = timing.IndexOf(',');
        if (first <= 0 || !TryParseInt(timing[..first], out offsetMs))
        {
            return false;
        }

        var rest = timing[(first + 1)..];
        var second = rest.IndexOf(',');
        return TryParseInt(second < 0 ? rest : rest[..second], out durationMs);
    }

    private static bool TryParseInt(ReadOnlySpan<char> value, out int result) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);

    private static void AttachLanguageBlocks(List<LyricLine> lines, List<int> timedLineIndexes, string content)
    {
        if (lines.Count == 0)
        {
            return;
        }

        var start = content.IndexOf(LanguageTag, StringComparison.Ordinal);
        if (start < 0)
        {
            return;
        }

        start += LanguageTag.Length;
        var end = content.IndexOf(']', start);
        if (end <= start)
        {
            return;
        }

        byte[] jsonBytes;
        try
        {
            jsonBytes = Convert.FromBase64String(content[start..end].Trim());
        }
        catch (FormatException)
        {
            return;
        }

        IReadOnlyList<string>? translations;
        IReadOnlyList<string>? romanizations;
        try
        {
            using var document = JsonDocument.Parse(jsonBytes);
            translations = ReadBlock(document.RootElement, TranslationType, ReadTranslationRow);
            romanizations = ReadBlock(document.RootElement, RomanizationType, ReadRomanizationRow);
        }
        catch (JsonException)
        {
            return;
        }

        Apply(lines, timedLineIndexes, translations, static (line, text) => line with { Translation = text });
        Apply(lines, timedLineIndexes, romanizations, static (line, text) => line with { Romanization = text });
    }

    private static IReadOnlyList<string>? ReadBlock(JsonElement root, int type, Func<JsonElement, string> readRow)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("content", out var blocks) ||
            blocks.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var block in blocks.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object ||
                !block.TryGetProperty("type", out var typeNode) ||
                !typeNode.TryGetInt32(out var value) ||
                value != type ||
                !block.TryGetProperty("lyricContent", out var rows) ||
                rows.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var result = rows.EnumerateArray().Select(readRow).ToArray();
            if (result.Length > 0)
            {
                return result;
            }
        }

        return null;
    }

    private static string ReadTranslationRow(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() == 0 || row[0].ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        return Normalize(row[0].GetString());
    }

    private static string ReadRomanizationRow(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var cell in row.EnumerateArray())
        {
            if (cell.ValueKind == JsonValueKind.String)
            {
                builder.Append(cell.GetString());
            }
        }

        return Normalize(builder.ToString());
    }

    private static string Normalize(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        return trimmed == EmptyMarker ? string.Empty : trimmed;
    }

    private static void Apply(
        List<LyricLine> lines,
        List<int> timedLineIndexes,
        IReadOnlyList<string>? values,
        Func<LyricLine, string, LyricLine> attach)
    {
        if (values == null)
        {
            return;
        }

        for (var i = 0; i < lines.Count; i++)
        {
            var timedIndex = timedLineIndexes[i];
            if (timedIndex >= values.Count)
            {
                break;
            }

            var value = values[timedIndex];
            if (!string.IsNullOrWhiteSpace(value))
            {
                lines[i] = attach(lines[i], value);
            }
        }
    }
}
