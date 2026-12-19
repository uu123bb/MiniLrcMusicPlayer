using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace MiniLrcMusicPlayer.Core.Models;

/// <summary>一首本地音频曲目。所有字段都会持久化到 library.json。</summary>
public sealed class Track
{
    public string Id { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string Album { get; set; } = string.Empty;
    public double DurationMs { get; set; }

    /// <summary>从音频标签或同名图片提取出的封面缓存文件路径（绝对路径）。</summary>
    public string? CoverPath { get; set; }

    /// <summary>音频文件内嵌的歌词原文（ID3v2 USLT/SYLT、Vorbis LYRICS、MP4 ©lyr 等）。</summary>
    public string? EmbeddedLyrics { get; set; }

    /// <summary>内嵌歌词格式：lrc / qrc / krc。为空时按 lrc 处理。</summary>
    public string? EmbeddedLyricsFormat { get; set; }

    /// <summary>
    /// 手动选择的歌词来源（null 或为空 = 自动优先级）。格式见 <see cref="LyricsSelectionKey"/>：
    /// embedded / file / file:&lt;路径&gt; / online:&lt;providerId&gt;。
    /// </summary>
    public string? LyricSelection { get; set; }

    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.Now;

    [JsonIgnore]
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title)
        ? Path.GetFileNameWithoutExtension(FilePath)
        : Title.Trim();

    [JsonIgnore]
    public string DisplayArtist => string.IsNullOrWhiteSpace(Artist) ? "未知艺术家" : Artist.Trim();

    [JsonIgnore]
    public string DisplayAlbum => string.IsNullOrWhiteSpace(Album) ? "未知专辑" : Album.Trim();

    [JsonIgnore]
    public TimeSpan Duration => TimeSpan.FromMilliseconds(Math.Max(0, DurationMs));

    /// <summary>根据完整路径生成稳定 Id：路径 SHA-256 的前 16 字节（32 位十六进制）。</summary>
    public static string CreateId(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath).ToLowerInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash, 0, 16).ToLowerInvariant();
    }
}
