using System.Security.Cryptography;

namespace MiniLrcMusicPlayer.Core.Services.Updates;

/// <summary>SHA256SUMS.txt 解析与文件哈希计算（与 sha256sum / certutil 兼容）。</summary>
public static class UpdateChecksums
{
    /// <summary>解析每行 <c>&lt;sha256&gt;  &lt;文件名&gt;</c>（也兼容 <c>*文件名</c> 与 CRLF），键为文件名（不含目录）。</summary>
    public static IReadOnlyDictionary<string, string> Parse(string? text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var separator = line.IndexOfAny([' ', '\t']);
            if (separator <= 0)
            {
                continue;
            }

            var hash = line[..separator].Trim().ToLowerInvariant();
            var name = line[(separator + 1)..].Trim();
            if (name.StartsWith('*'))
            {
                name = name[1..];
            }

            name = name.Replace('\\', '/');
            var slash = name.LastIndexOf('/');
            if (slash >= 0)
            {
                name = name[(slash + 1)..];
            }

            if (hash.Length == 64 && name.Length > 0 && IsHex(hash))
            {
                result[name] = hash;
            }
        }

        return result;
    }

    public static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public static async Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static bool IsHex(string text)
    {
        foreach (var ch in text)
        {
            if (ch is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }
}
