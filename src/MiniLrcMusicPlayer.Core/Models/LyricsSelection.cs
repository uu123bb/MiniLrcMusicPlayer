namespace MiniLrcMusicPlayer.Core.Models;

/// <summary>
/// 曲目上「手动歌词选择」的键格式（持久化在 <see cref="Track.LyricSelection"/>，null 表示自动）。
/// 约定：<c>embedded</c> 内嵌标签；<c>file</c> 同名歌词文件；<c>file:&lt;路径&gt;</c> 指定的本地歌词文件；
/// <c>online:&lt;providerId&gt;</c> 选定的在线来源候选（候选载荷保存在本机歌词缓存中）。
/// </summary>
public static class LyricsSelectionKey
{
    public const string Embedded = "embedded";
    public const string LocalFile = "file";
    public const string CustomFilePrefix = "file:";
    public const string OnlinePrefix = "online:";

    /// <summary>把任意输入规范化为合法键；无法识别或为空时返回 null（视为自动）。</summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var value = raw.Trim();
        if (value.Equals(Embedded, StringComparison.OrdinalIgnoreCase))
        {
            return Embedded;
        }

        if (value.Equals(LocalFile, StringComparison.OrdinalIgnoreCase))
        {
            return LocalFile;
        }

        if (value.StartsWith(CustomFilePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var path = value[CustomFilePrefix.Length..].Trim();
            return path.Length == 0 ? null : CustomFilePrefix + path;
        }

        if (value.StartsWith(OnlinePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var provider = value[OnlinePrefix.Length..].Trim().ToLowerInvariant();
            return provider is "qqmusic" or "kugou" or "netease" ? OnlinePrefix + provider : null;
        }

        return null;
    }

    public static string ForOnline(string providerId) => OnlinePrefix + providerId.Trim().ToLowerInvariant();

    public static string ForCustomFile(string filePath) => CustomFilePrefix + filePath.Trim();

    public static bool TryGetCustomFile(string? key, out string path)
    {
        path = string.Empty;
        var normalized = Normalize(key);
        if (normalized == null || !normalized.StartsWith(CustomFilePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        path = normalized[CustomFilePrefix.Length..];
        return path.Length > 0;
    }

    public static bool TryGetOnlineProvider(string? key, out string providerId)
    {
        providerId = string.Empty;
        var normalized = Normalize(key);
        if (normalized == null || !normalized.StartsWith(OnlinePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        providerId = normalized[OnlinePrefix.Length..];
        return providerId.Length > 0;
    }

    /// <summary>实际解析出的歌词来源是否与所选键一致（用于在回落自动来源时提示用户）。</summary>
    public static bool MatchesSource(string? key, LyricsSourceKind source)
    {
        var normalized = Normalize(key);
        if (normalized == null)
        {
            return true;
        }

        if (normalized == Embedded)
        {
            return source == LyricsSourceKind.EmbeddedTag;
        }

        if (normalized == LocalFile || TryGetCustomFile(normalized, out _))
        {
            return source == LyricsSourceKind.LocalFile;
        }

        if (TryGetOnlineProvider(normalized, out var providerId))
        {
            return providerId switch
            {
                "qqmusic" => source == LyricsSourceKind.QqMusic,
                "kugou" => source == LyricsSourceKind.Kugou,
                "netease" => source == LyricsSourceKind.Netease,
                _ => false,
            };
        }

        return false;
    }
}
