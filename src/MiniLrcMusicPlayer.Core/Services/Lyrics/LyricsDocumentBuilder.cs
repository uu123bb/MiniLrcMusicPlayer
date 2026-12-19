using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Parsers;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics;

/// <summary>把歌词载荷（LRC/QRC/KRC，可附带翻译与罗马音时间轴）解析为规范化文档。</summary>
public static class LyricsDocumentBuilder
{
    public static LyricsDocument? Build(LyricsPayload payload, LyricsSourceKind source, TimeSpan trackDuration)
    {
        try
        {
            IReadOnlyList<LyricLine> lines = payload.Format switch
            {
                LyricsFormat.Lrc => LrcParser.Parse(payload.Content),
                LyricsFormat.Qrc => QrcParser.Parse(payload.Content),
                LyricsFormat.Krc => KrcParser.Parse(payload.Content),
                _ => [],
            };

            if (lines.Count == 0)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(payload.TranslationContent))
            {
                lines = SecondaryLyricsMerger.Attach(lines, payload.TranslationContent, static (line, text) => line with { Translation = text });
            }

            if (!string.IsNullOrWhiteSpace(payload.RomanizationContent))
            {
                lines = SecondaryLyricsMerger.Attach(lines, payload.RomanizationContent, static (line, text) => line with { Romanization = text });
            }

            var document = LyricsNormalizer.Normalize(lines, payload.Format, source, payload.ProviderItemId, trackDuration);
            return document.Lines.Count == 0 ? null : document;
        }
        catch
        {
            return null;
        }
    }
}
