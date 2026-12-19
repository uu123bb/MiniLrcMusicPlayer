using System.Text;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Crypto;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics;

/// <summary>查找并读取与音频同名的本地歌词文件（.lrc / .qrc / .krc，优先级按此顺序）。</summary>
public static class LocalLyricsFile
{
    private static readonly string[] Extensions = [".lrc", ".qrc", ".krc"];
    private static int _codePagesRegistered;
    private const long MaxFileSize = 5 * 1024 * 1024;

    public static string? FindCompanion(string audioPath)
    {
        if (string.IsNullOrWhiteSpace(audioPath))
        {
            return null;
        }

        var directory = Path.GetDirectoryName(audioPath);
        var baseName = Path.GetFileNameWithoutExtension(audioPath);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(baseName))
        {
            return null;
        }

        foreach (var extension in Extensions)
        {
            var candidate = Path.Combine(directory, baseName + extension);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public static LyricsPayload? Read(string lyricsPath)
    {
        if (string.IsNullOrWhiteSpace(lyricsPath) || !File.Exists(lyricsPath))
        {
            return null;
        }

        var extension = Path.GetExtension(lyricsPath).ToLowerInvariant();
        if (!Extensions.Contains(extension))
        {
            return null;
        }

        byte[] bytes;
        try
        {
            var info = new FileInfo(lyricsPath);
            if (info.Length == 0 || info.Length > MaxFileSize)
            {
                return null;
            }

            bytes = File.ReadAllBytes(lyricsPath);
        }
        catch
        {
            return null;
        }

        var text = DecodeText(bytes);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var itemId = "file:" + Path.GetFileName(lyricsPath);
        switch (extension)
        {
            case ".lrc":
                return new LyricsPayload(LyricsFormat.Lrc, text, ProviderItemId: itemId);

            case ".qrc":
            {
                var content = QrcText.DecodePayload(text);
                return string.IsNullOrWhiteSpace(content)
                    ? null
                    : new LyricsPayload(LyricsFormat.Qrc, content, ProviderItemId: itemId);
            }

            case ".krc":
            {
                var trimmed = text.Trim();
                var decrypted = KrcDecrypter.Decrypt(trimmed);
                var content = string.IsNullOrWhiteSpace(decrypted) ? trimmed : decrypted;
                return new LyricsPayload(LyricsFormat.Krc, content, ProviderItemId: itemId);
            }

            default:
                return null;
        }
    }

    /// <summary>BOM 优先；否则严格 UTF-8；再否则回落 GB18030（兼容大量 GBK 编码的 .lrc）。</summary>
    public static string? DecodeText(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // 继续尝试 GB18030
        }

        try
        {
            if (Interlocked.Exchange(ref _codePagesRegistered, 1) == 0)
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            }

            return Encoding.GetEncoding("GB18030").GetString(bytes);
        }
        catch
        {
            return null;
        }
    }
}
