using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services;

/// <summary>音乐库：管理已添加的本地曲目并持久化到 library.json。</summary>
public sealed class LibraryService
{
    private readonly AppPaths _paths;
    private readonly MetadataService _metadata;
    private readonly object _gate = new();
    private List<Track> _tracks;

    public event EventHandler? Changed;

    public LibraryService(AppPaths paths, MetadataService metadata)
    {
        _paths = paths;
        _metadata = metadata;
        _tracks = JsonFile.Load(_paths.LibraryFile, () => new List<Track>());
        _tracks = _tracks.Where(t => t != null && !string.IsNullOrWhiteSpace(t.Id)).ToList();
    }

    public IReadOnlyList<Track> Tracks
    {
        get
        {
            lock (_gate)
            {
                return _tracks.ToArray();
            }
        }
    }

    public int Count => Tracks.Count;

    public Track? GetById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        lock (_gate)
        {
            return _tracks.FirstOrDefault(t => t.Id == id);
        }
    }

    /// <summary>添加若干音频文件，返回新加入（或刷新）的曲目。</summary>
    public IReadOnlyList<Track> AddFiles(IEnumerable<string> filePaths)
    {
        var added = new List<Track>();
        var changed = false;

        lock (_gate)
        {
            foreach (var rawPath in filePaths)
            {
                if (string.IsNullOrWhiteSpace(rawPath) || !File.Exists(rawPath) || !MetadataService.IsSupportedAudio(rawPath))
                {
                    continue;
                }

                var track = _metadata.ReadTrack(rawPath);
                if (track == null)
                {
                    continue;
                }

                var existingIndex = _tracks.FindIndex(t =>
                    t.Id == track.Id ||
                    string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));

                if (existingIndex >= 0)
                {
                    // 已在库中：仅当标签信息变化时刷新，不改变原有顺序。
                    var existing = _tracks[existingIndex];
                    track.AddedAt = existing.AddedAt;
                    track.LyricSelection = existing.LyricSelection;
                    if (!AreEquivalent(existing, track))
                    {
                        _tracks[existingIndex] = track;
                        changed = true;
                        added.Add(track);
                    }

                    continue;
                }

                _tracks.Add(track);
                added.Add(track);
                changed = true;
            }

            if (changed)
            {
                SaveLocked();
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return added;
    }

    /// <summary>扫描文件夹（默认包含子目录），添加所有受支持的音频文件。</summary>
    public IReadOnlyList<Track> AddFolder(string folder, bool recursive = true)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return [];
        }

        IEnumerable<string> files;
        try
        {
            var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            files = Directory.EnumerateFiles(folder, "*.*", option)
                .Where(MetadataService.IsSupportedAudio)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return [];
        }

        return AddFiles(files.ToList());
    }

    public bool Remove(string trackId) => RemoveMany([trackId]) > 0;

    /// <summary>批量从音乐库移除曲目（不删除本地音频文件），并清理对应的封面缓存；返回实际移除数量。</summary>
    public int RemoveMany(IEnumerable<string> trackIds)
    {
        var ids = new HashSet<string>(
            trackIds.Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.Ordinal);
        if (ids.Count == 0)
        {
            return 0;
        }

        var coversToDelete = new List<string?>();
        var removed = 0;
        lock (_gate)
        {
            for (var index = _tracks.Count - 1; index >= 0; index--)
            {
                var track = _tracks[index];
                if (!ids.Contains(track.Id))
                {
                    continue;
                }

                coversToDelete.Add(track.CoverPath);
                _tracks.RemoveAt(index);
                removed++;
            }

            if (removed > 0)
            {
                SaveLocked();
            }
        }

        if (removed > 0)
        {
            foreach (var cover in coversToDelete)
            {
                TryDeleteFile(cover);
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    /// <summary>
    /// 回写曲目信息（例如播放时由解码器补全的时长、手动选择的歌词来源）。
    /// <paramref name="updated"/> 通常是库内同一实例（调用方已就地修改字段），无法与旧值比较，因此找到后直接写回并保存。
    /// </summary>
    public void UpdateTrack(Track updated)
    {
        bool changed = false;
        lock (_gate)
        {
            var index = _tracks.FindIndex(t => t.Id == updated.Id);
            if (index >= 0)
            {
                _tracks[index] = updated;
                SaveLocked();
                changed = true;
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>是否存在任意一首曲目引用了该封面路径（删除封面时用于判断是否可安全清理）。</summary>
    public bool IsCoverInUse(string? coverPath)
    {
        if (string.IsNullOrWhiteSpace(coverPath))
        {
            return false;
        }

        lock (_gate)
        {
            return _tracks.Any(t => string.Equals(t.CoverPath, coverPath, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void SaveLocked() => JsonFile.Save(_paths.LibraryFile, _tracks);

    private static bool AreEquivalent(Track a, Track b) =>
        a.Title == b.Title &&
        a.Artist == b.Artist &&
        a.Album == b.Album &&
        Math.Abs(a.DurationMs - b.DurationMs) < 1 &&
        a.CoverPath == b.CoverPath &&
        a.EmbeddedLyrics == b.EmbeddedLyrics &&
        a.EmbeddedLyricsFormat == b.EmbeddedLyricsFormat &&
        a.LyricSelection == b.LyricSelection;

    private static void TryDeleteFile(string? path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 清理失败不影响功能。
        }
    }
}
