namespace MiniLrcMusicPlayer.Core.Models;

/// <summary>歌词语言判定：出现假名（平假名/片假名）即视为日文，否则按中文（SC）处理。</summary>
public static class LyricsLanguage
{
    public static bool IsJapanese(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (var ch in text)
        {
            if (ch is (>= '\u3041' and <= '\u3096')      // Hiragana
                or (>= '\u309D' and <= '\u309F')        // ゝゞゟ
                or (>= '\u30A1' and <= '\u30FA')        // Katakana
                or (>= '\u30FD' and <= '\u30FF')        // ヽヾヿ
                or (>= '\u31F0' and <= '\u31FF')        // Katakana phonetic extensions
                or (>= '\uFF66' and <= '\uFF9D'))       // Halfwidth katakana
            {
                return true;
            }
        }

        return false;
    }
}
