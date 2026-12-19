using System.IO;
using System.Windows.Media.Imaging;

namespace MiniLrcMusicPlayer.Services;

/// <summary>封面读取：字节（供 SMTC / ClassLink 上传）与已冻结的 BitmapImage（供界面显示），带内存缓存。</summary>
public static class CoverLoader
{
    private sealed record CacheEntry(DateTime WriteTimeUtc, BitmapImage Image);

    private static readonly Dictionary<string, CacheEntry> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    public static (byte[]? Bytes, string? Mime) ReadBytes(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return (null, null);
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            var mime = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".webp" => "image/webp",
                _ => null,
            };
            return mime == null ? (null, null) : (bytes, mime);
        }
        catch
        {
            return (null, null);
        }
    }

    public static BitmapImage? Load(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0)
            {
                return null;
            }

            lock (Gate)
            {
                if (Cache.TryGetValue(path, out var cached) && cached.WriteTimeUtc == info.LastWriteTimeUtc)
                {
                    return cached.Image;
                }
            }

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelWidth = 720;
            image.UriSource = new Uri(Path.GetFullPath(path));
            image.EndInit();
            image.Freeze();

            lock (Gate)
            {
                Cache[path] = new CacheEntry(info.LastWriteTimeUtc, image);
            }

            return image;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>外部修改了封面文件（例如重新设置播放列表封面）后清除对应缓存。</summary>
    public static void Invalidate(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        lock (Gate)
        {
            Cache.Remove(path);
        }
    }
}
