using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics;

/// <summary>在线歌词结果的本地缓存（lyrics-cache/{trackId}.json），按曲目标题与时长校验有效性。</summary>
public sealed class LyricsCacheStore
{
    private readonly AppPaths _paths;

    public LyricsCacheStore(AppPaths paths) => _paths = paths;

    public sealed class Entry
    {
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string Album { get; set; } = string.Empty;
        public double DurationMs { get; set; }
        public LyricsFormat Format { get; set; }
        public LyricsSourceKind Source { get; set; }
        public string Content { get; set; } = string.Empty;
        public string? TranslationContent { get; set; }
        public string? RomanizationContent { get; set; }
        public string? ProviderItemId { get; set; }
        public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.Now;
    }

    /// <summary>
    /// 读取曲目的在线歌词缓存。<paramref name="validate"/> 为 true（自动流程）时校验标题与时长；
    /// 为 false（手动选择的在线歌词）时只校验文件存在与格式，直接使用保存的选中候选。
    /// </summary>
    public LyricsPayload? TryGet(Track track, out LyricsSourceKind source, bool validate = true)
    {
        source = default;
        var path = GetPath(track.Id);
        if (!File.Exists(path))
        {
            return null;
        }

        var entry = JsonFile.Load<Entry?>(path, () => null);
        if (entry == null || string.IsNullOrWhiteSpace(entry.Content))
        {
            return null;
        }

        if (validate)
        {
            // 标题/歌手变化或时长明显不符（文件被替换）时视为失效缓存。
            if (!string.Equals(
                    LyricsTextUtil.NormalizeComparable(entry.Title),
                    LyricsTextUtil.NormalizeComparable(track.DisplayTitle),
                    StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (entry.DurationMs > 0 && track.DurationMs > 0 && Math.Abs(entry.DurationMs - track.DurationMs) > 5000)
            {
                return null;
            }
        }

        if (entry.Format is not (LyricsFormat.Lrc or LyricsFormat.Qrc or LyricsFormat.Krc))
        {
            return null;
        }

        source = entry.Source;
        return new LyricsPayload(
            entry.Format,
            entry.Content,
            entry.TranslationContent,
            entry.RomanizationContent,
            entry.ProviderItemId);
    }

    public void Save(Track track, LyricsPayload payload, LyricsSourceKind source)
    {
        try
        {
            var entry = new Entry
            {
                Title = track.DisplayTitle,
                Artist = track.Artist,
                Album = track.Album,
                DurationMs = track.DurationMs,
                Format = payload.Format,
                Source = source,
                Content = payload.Content,
                TranslationContent = payload.TranslationContent,
                RomanizationContent = payload.RomanizationContent,
                ProviderItemId = payload.ProviderItemId,
                SavedAt = DateTimeOffset.Now,
            };
            JsonFile.Save(GetPath(track.Id), entry);
        }
        catch
        {
            // 缓存写入失败不影响歌词显示。
        }
    }

    public void Remove(string trackId)
    {
        try
        {
            var path = GetPath(trackId);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // ignore
        }
    }

    private string GetPath(string trackId) => Path.Combine(_paths.LyricsCacheDirectory, trackId + ".json");
}
