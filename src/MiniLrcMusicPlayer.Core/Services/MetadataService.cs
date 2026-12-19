using System.Text;
using MiniLrcMusicPlayer.Core.Models;
namespace MiniLrcMusicPlayer.Core.Services;

/// <summary>用 TagLibSharp 读取曲目元数据、封面与内嵌歌词。</summary>
public sealed class MetadataService
{
    private readonly AppPaths _paths;

    public MetadataService(AppPaths paths) => _paths = paths;

    public static readonly string[] SupportedExtensions =
    [
        ".mp3", ".flac", ".wav", ".m4a", ".aac", ".wma", ".ogg", ".opus", ".aiff", ".aif",
    ];

    public static bool IsSupportedAudio(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>读取单个音频文件。文件不存在返回 null；标签损坏时仍返回基于文件名的基本信息。</summary>
    public Track? ReadTrack(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        var fullPath = Path.GetFullPath(filePath);
        var track = new Track
        {
            Id = Track.CreateId(fullPath),
            FilePath = fullPath,
            Title = Path.GetFileNameWithoutExtension(fullPath),
        };

        try
        {
            using var file = TagLib.File.Create(fullPath);
            var tag = file.Tag;

            if (!string.IsNullOrWhiteSpace(tag.Title))
            {
                track.Title = tag.Title.Trim();
            }

            var performers = (tag.Performers ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
            track.Artist = performers.Length > 0
                ? string.Join(" / ", performers.Select(p => p.Trim()))
                : (tag.FirstPerformer ?? string.Empty).Trim();

            track.Album = (tag.Album ?? string.Empty).Trim();
            track.DurationMs = file.Properties?.Duration.TotalMilliseconds ?? 0;

            var (lyrics, format) = ReadEmbeddedLyrics(file, tag);
            track.EmbeddedLyrics = lyrics;
            track.EmbeddedLyricsFormat = format;

            track.CoverPath = SaveCover(track.Id, tag.Pictures);
        }
        catch
        {
            // 标签损坏或格式不受 TagLib 支持：保留文件名、路径等基本信息，播放阶段再尝试解码。
            track.DurationMs = 0;
        }

        return track;
    }

    private static (string? Lyrics, string? Format) ReadEmbeddedLyrics(TagLib.File file, TagLib.Tag tag)
    {
        // 1) ID3v2 SYLT（同步歌词）优先于 USLT（非同步文本）
        try
        {
            if (file.GetTag(TagLib.TagTypes.Id3v2, false) is TagLib.Id3v2.Tag id3)
            {
                var synced = id3.GetFrames<TagLib.Id3v2.SynchronisedLyricsFrame>()
                    .FirstOrDefault(frame => frame.Text is { Length: > 0 });
                if (synced != null)
                {
                    var builder = new StringBuilder();
                    foreach (var item in synced.Text)
                    {
                        var ms = Math.Max(0, item.Time);
                        builder.Append('[')
                            .Append(TimeSpan.FromMilliseconds(ms).ToString(@"mm\:ss\.ff"))
                            .Append(']')
                            .Append(item.Text)
                            .Append('\n');
                    }

                    if (builder.Length > 0)
                    {
                        return (builder.ToString(), "lrc");
                    }
                }
            }
        }
        catch
        {
            // 忽略损坏的 SYLT 帧，继续尝试其他来源。
        }

        // 2) 通用 Tag.Lyrics（USLT / Vorbis LYRICS / MP4 ©lyr）
        string? text = Clean(tag.Lyrics);

        // 3) FLAC / OGG 的 XiphComment 字段兜底
        if (string.IsNullOrWhiteSpace(text))
        {
            try
            {
                if (file.GetTag(TagLib.TagTypes.Xiph, false) is TagLib.Ogg.XiphComment xiph)
                {
                    foreach (var field in new[] { "LYRICS", "UNSYNCEDLYRICS", "LYRIC", "LYRICS-XXX" })
                    {
                        var values = xiph.GetField(field);
                        if (values is { Length: > 0 } && !string.IsNullOrWhiteSpace(values[0]))
                        {
                            text = Clean(values[0]);
                            break;
                        }
                    }
                }
            }
            catch
            {
                // ignore
            }
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return (null, null);
        }

        return (text, DetectFormat(text));
    }

    private static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var cleaned = text.Replace("\0", string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    /// <summary>按内容特征猜测内嵌歌词格式，供解析器选择。</summary>
    public static string DetectFormat(string content)
    {
        if (content.Contains("[kana:", StringComparison.OrdinalIgnoreCase) ||
            content.Contains("<Lyric_1", StringComparison.OrdinalIgnoreCase))
        {
            return "qrc";
        }

        if (content.Contains("[language:", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(content, @"^\[\d+,\d+\]<\d+,\d+", System.Text.RegularExpressions.RegexOptions.Multiline))
        {
            return "krc";
        }

        return "lrc";
    }

    private string? SaveCover(string trackId, TagLib.IPicture[]? pictures)
    {
        var picture = pictures?.FirstOrDefault(p => p.Data?.Data is { Length: > 0 });
        if (picture?.Data?.Data is not { Length: > 0 } bytes)
        {
            return null;
        }

        var extension = DetectImageExtension(picture.MimeType, bytes);
        if (extension == null)
        {
            return null;
        }

        try
        {
            var path = Path.Combine(_paths.CoversDirectory, $"{trackId}{extension}");
            foreach (var existing in Directory.EnumerateFiles(_paths.CoversDirectory, $"{trackId}.*"))
            {
                if (!string.Equals(existing, path, StringComparison.OrdinalIgnoreCase))
                {
                    System.IO.File.Delete(existing);
                }
            }

            System.IO.File.WriteAllBytes(path, bytes);
            return path;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>只接受 WPF 能直接解码的位图格式（jpeg / png / bmp / gif）。</summary>
    public static string? DetectImageExtension(string? mimeType, byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return ".jpg";
        }

        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return ".png";
        }

        if (bytes.Length >= 2 && bytes[0] == 0x42 && bytes[1] == 0x4D)
        {
            return ".bmp";
        }

        if (bytes.Length >= 6 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46)
        {
            return ".gif";
        }

        return mimeType?.ToLowerInvariant() switch
        {
            "image/jpeg" or "image/jpg" => ".jpg",
            "image/png" => ".png",
            _ => null,
        };
    }
}
