using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Crypto;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics;

/// <summary>处理 QRC 常见封装：明文 / hex 密文 / XML 包裹（LyricContent 属性）。</summary>
public static partial class QrcText
{
    /// <summary>
    /// 把一段可能是密文、XML 包裹或明文 QRC 的文本统一解码为 <c>[start,dur]...</c> 歌词正文。
    /// </summary>
    public static string? DecodePayload(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (QrcDecrypter.LooksLikeHex(value) && HasLongHexRun(value))
        {
            var decrypted = QrcDecrypter.Decrypt(value);
            if (string.IsNullOrWhiteSpace(decrypted))
            {
                return null;
            }

            return ExtractLyricContent(decrypted) ?? decrypted;
        }

        return ExtractLyricContent(value) ?? value.Trim();
    }

    /// <summary>如果文本是 QRC XML（含 Lyric_1 节点），取出 LyricContent 属性原始文本并还原 HTML 实体。</summary>
    public static string? ExtractLyricContent(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.Contains("<Lyric_1", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var elementStart = text.IndexOf("<Lyric_1", StringComparison.OrdinalIgnoreCase);
        var attrIndex = text.IndexOf("LyricContent", elementStart + 8, StringComparison.OrdinalIgnoreCase);
        var tagEnd = text.IndexOf('>', elementStart + 8);
        if (attrIndex < 0 || tagEnd < 0 || attrIndex > tagEnd)
        {
            return null;
        }

        var valueStart = attrIndex + "LyricContent".Length;
        while (valueStart < text.Length && char.IsWhiteSpace(text[valueStart]))
        {
            valueStart++;
        }

        if (valueStart >= text.Length || text[valueStart] != '=')
        {
            return null;
        }

        valueStart++;
        while (valueStart < text.Length && char.IsWhiteSpace(text[valueStart]))
        {
            valueStart++;
        }

        if (valueStart >= text.Length || text[valueStart] != '"')
        {
            return null;
        }

        valueStart++;
        for (var end = valueStart; end < text.Length; end++)
        {
            if (text[end] != '"')
            {
                continue;
            }

            // 确认这是标签属性的结束引号（后面只跟空白与 > 或 />）
            var probe = end + 1;
            while (probe < text.Length && char.IsWhiteSpace(text[probe]))
            {
                probe++;
            }

            if ((probe < text.Length && text[probe] == '>') ||
                (probe + 1 < text.Length && text[probe] == '/' && text[probe + 1] == '>') ||
                (probe + 1 < text.Length && text[probe] == '/' && text[probe + 1] == '>'))
            {
                // XML 属性中的换行会被规范化成空格，这里直接取原文并解码实体以保留换行。
                return WebUtility.HtmlDecode(text[valueStart..end]);
            }
        }

        // 退路：按标准 XML 解析
        try
        {
            var document = XDocument.Parse(text, LoadOptions.None);
            var node = document.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("Lyric_1", StringComparison.OrdinalIgnoreCase));
            var content = node?.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals("LyricContent", StringComparison.OrdinalIgnoreCase))?.Value;
            return string.IsNullOrWhiteSpace(content) ? null : content;
        }
        catch
        {
            return null;
        }
    }

    private static bool HasLongHexRun(string value)
    {
        var count = 0;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch))
            {
                continue;
            }

            if (ch is not ((>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F')))
            {
                return false;
            }

            count++;
        }

        return count >= 32 && count % 2 == 0;
    }
}
