using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services;

/// <summary>播放列表管理：增删改、曲目排序与封面（自定义图片 / 引用列表内曲目封面）。</summary>
public sealed class PlaylistService
{
    private readonly AppPaths _paths;
    private readonly object _gate = new();
    private List<Playlist> _playlists;

    public event EventHandler? Changed;

    public PlaylistService(AppPaths paths)
    {
        _paths = paths;
        _playlists = JsonFile.Load(_paths.PlaylistsFile, () => new List<Playlist>());
        _playlists = _playlists.Where(p => p != null && !string.IsNullOrWhiteSpace(p.Id)).ToList();
        foreach (var playlist in _playlists)
        {
            playlist.TrackIds ??= [];
            playlist.Cover ??= new PlaylistCover();
        }
    }

    public IReadOnlyList<Playlist> Playlists
    {
        get
        {
            lock (_gate)
            {
                return _playlists.ToArray();
            }
        }
    }

    public Playlist? GetById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        lock (_gate)
        {
            return _playlists.FirstOrDefault(p => p.Id == id);
        }
    }

    public Playlist Create(string? name = null)
    {
        Playlist playlist;
        lock (_gate)
        {
            playlist = new Playlist
            {
                Name = string.IsNullOrWhiteSpace(name) ? NextDefaultNameLocked() : name.Trim(),
            };
            _playlists.Add(playlist);
            SaveLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return playlist;
    }

    public bool Rename(string playlistId, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        bool changed;
        lock (_gate)
        {
            var playlist = _playlists.FirstOrDefault(p => p.Id == playlistId);
            if (playlist == null)
            {
                return false;
            }

            var trimmed = name.Trim();
            changed = playlist.Name != trimmed;
            playlist.Name = trimmed;
            if (changed)
            {
                SaveLocked();
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return changed;
    }

    public bool Delete(string playlistId)
    {
        string? customCover = null;
        bool removed = false;
        lock (_gate)
        {
            var playlist = _playlists.FirstOrDefault(p => p.Id == playlistId);
            if (playlist == null)
            {
                return false;
            }

            if (playlist.Cover.Mode == PlaylistCoverMode.Custom)
            {
                customCover = playlist.Cover.ImagePath;
            }

            _playlists.Remove(playlist);
            SaveLocked();
            removed = true;
        }

        if (removed)
        {
            TryDeleteFile(customCover);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    public bool AddTrack(string playlistId, string trackId) =>
        AddTracks(playlistId, [trackId]) > 0;

    public int AddTracks(string playlistId, IEnumerable<string> trackIds)
    {
        var added = 0;
        lock (_gate)
        {
            var playlist = _playlists.FirstOrDefault(p => p.Id == playlistId);
            if (playlist == null)
            {
                return 0;
            }

            foreach (var trackId in trackIds)
            {
                if (string.IsNullOrWhiteSpace(trackId) || playlist.TrackIds.Contains(trackId))
                {
                    continue;
                }

                playlist.TrackIds.Add(trackId);
                added++;
            }

            if (added > 0)
            {
                SaveLocked();
            }
        }

        if (added > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return added;
    }

    public bool RemoveTrack(string playlistId, string trackId) => RemoveTracks(playlistId, [trackId]) > 0;

    /// <summary>批量移出播放列表曲目（不删除音乐库曲目）；返回实际移除数量。</summary>
    public int RemoveTracks(string playlistId, IEnumerable<string> trackIds)
    {
        var ids = new HashSet<string>(
            trackIds.Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.Ordinal);
        if (ids.Count == 0)
        {
            return 0;
        }

        var removed = 0;
        lock (_gate)
        {
            var playlist = _playlists.FirstOrDefault(p => p.Id == playlistId);
            if (playlist == null)
            {
                return 0;
            }

            removed = playlist.TrackIds.RemoveAll(ids.Contains);
            if (removed == 0)
            {
                return 0;
            }

            // 被移除的曲目恰好是封面引用时，封面回退为默认占位图。
            if (playlist.Cover.Mode == PlaylistCoverMode.Track &&
                playlist.Cover.TrackId != null &&
                ids.Contains(playlist.Cover.TrackId))
            {
                playlist.Cover.Mode = PlaylistCoverMode.None;
                playlist.Cover.TrackId = null;
            }

            SaveLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return removed;
    }

    /// <summary>在列表内上移（delta = -1）或下移（delta = +1）一首曲目。</summary>
    public bool MoveTrack(string playlistId, string trackId, int delta)
    {
        if (delta == 0)
        {
            return false;
        }

        bool changed = false;
        lock (_gate)
        {
            var playlist = _playlists.FirstOrDefault(p => p.Id == playlistId);
            if (playlist == null)
            {
                return false;
            }

            var index = playlist.TrackIds.IndexOf(trackId);
            var target = index + Math.Sign(delta);
            if (index < 0 || target < 0 || target >= playlist.TrackIds.Count)
            {
                return false;
            }

            (playlist.TrackIds[index], playlist.TrackIds[target]) = (playlist.TrackIds[target], playlist.TrackIds[index]);
            SaveLocked();
            changed = true;
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return changed;
    }

    /// <summary>
    /// 批量上移（delta = -1）或下移（delta = +1）选中的曲目：每个选中项向相邻的未选中位置移动一格，
    /// 连续选中的块整体移动，已到边界的选中项不动；返回是否发生了移动。
    /// </summary>
    public bool MoveTracks(string playlistId, IEnumerable<string> trackIds, int delta)
    {
        var direction = Math.Sign(delta);
        var selected = new HashSet<string>(
            trackIds.Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.Ordinal);
        if (direction == 0 || selected.Count == 0)
        {
            return false;
        }

        var moved = false;
        lock (_gate)
        {
            var playlist = _playlists.FirstOrDefault(p => p.Id == playlistId);
            if (playlist == null)
            {
                return false;
            }

            var ids = playlist.TrackIds;
            if (direction < 0)
            {
                for (var i = 1; i < ids.Count; i++)
                {
                    if (selected.Contains(ids[i]) && !selected.Contains(ids[i - 1]))
                    {
                        (ids[i - 1], ids[i]) = (ids[i], ids[i - 1]);
                        moved = true;
                    }
                }
            }
            else
            {
                for (var i = ids.Count - 2; i >= 0; i--)
                {
                    if (selected.Contains(ids[i]) && !selected.Contains(ids[i + 1]))
                    {
                        (ids[i], ids[i + 1]) = (ids[i + 1], ids[i]);
                        moved = true;
                    }
                }
            }

            if (moved)
            {
                SaveLocked();
            }
        }

        if (moved)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return moved;
    }

    /// <summary>使用播放列表内某一首曲目的封面作为播放列表封面。</summary>
    public bool SetCoverFromTrack(string playlistId, string trackId)
    {
        bool changed = false;
        lock (_gate)
        {
            var playlist = _playlists.FirstOrDefault(p => p.Id == playlistId);
            if (playlist == null || !playlist.TrackIds.Contains(trackId))
            {
                return false;
            }

            var oldCustom = playlist.Cover.Mode == PlaylistCoverMode.Custom ? playlist.Cover.ImagePath : null;
            playlist.Cover = new PlaylistCover { Mode = PlaylistCoverMode.Track, TrackId = trackId };
            SaveLocked();
            changed = true;
            if (oldCustom != null)
            {
                TryDeleteFile(oldCustom);
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return changed;
    }

    /// <summary>把用户选择的图片复制到应用数据目录并设为封面。</summary>
    public bool SetCoverFromImage(string playlistId, string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        {
            return false;
        }

        var extension = Path.GetExtension(imagePath);
        if (!new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp" }.Contains(extension.ToLowerInvariant()))
        {
            return false;
        }

        bool changed = false;
        lock (_gate)
        {
            var playlist = _playlists.FirstOrDefault(p => p.Id == playlistId);
            if (playlist == null)
            {
                return false;
            }

            var oldCustom = playlist.Cover.Mode == PlaylistCoverMode.Custom ? playlist.Cover.ImagePath : null;
            var destination = Path.Combine(_paths.PlaylistCoversDirectory, $"{playlist.Id}{extension.ToLowerInvariant()}");
            try
            {
                Directory.CreateDirectory(_paths.PlaylistCoversDirectory);
                File.Copy(imagePath, destination, overwrite: true);
            }
            catch
            {
                return false;
            }

            playlist.Cover = new PlaylistCover { Mode = PlaylistCoverMode.Custom, ImagePath = destination };
            SaveLocked();
            changed = true;

            if (oldCustom != null && !string.Equals(oldCustom, destination, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(oldCustom);
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return changed;
    }

    public bool ClearCover(string playlistId)
    {
        bool changed = false;
        lock (_gate)
        {
            var playlist = _playlists.FirstOrDefault(p => p.Id == playlistId);
            if (playlist == null || playlist.Cover.Mode == PlaylistCoverMode.None)
            {
                return false;
            }

            var oldCustom = playlist.Cover.Mode == PlaylistCoverMode.Custom ? playlist.Cover.ImagePath : null;
            playlist.Cover = new PlaylistCover();
            SaveLocked();
            changed = true;
            if (oldCustom != null)
            {
                TryDeleteFile(oldCustom);
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return changed;
    }

    /// <summary>解析播放列表当前应显示的封面文件路径；没有则返回 null（界面显示默认占位图）。</summary>
    public static string? ResolveCoverPath(Playlist playlist, Func<string, Track?> trackResolver)
    {
        switch (playlist.Cover.Mode)
        {
            case PlaylistCoverMode.Custom:
                return !string.IsNullOrWhiteSpace(playlist.Cover.ImagePath) && File.Exists(playlist.Cover.ImagePath)
                    ? playlist.Cover.ImagePath
                    : null;

            case PlaylistCoverMode.Track:
                var track = trackResolver(playlist.Cover.TrackId ?? string.Empty);
                return !string.IsNullOrWhiteSpace(track?.CoverPath) && File.Exists(track.CoverPath)
                    ? track.CoverPath
                    : null;

            default:
                return null;
        }
    }

    /// <summary>当音乐库移除曲目时，清理播放列表中对应的引用。</summary>
    public void RemoveTrackFromAll(string trackId) => RemoveTracksFromAll([trackId]);

    /// <summary>批量清理多个曲目在所有播放列表中的引用（含封面引用）。</summary>
    public void RemoveTracksFromAll(IEnumerable<string> trackIds)
    {
        var ids = new HashSet<string>(
            trackIds.Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.Ordinal);
        if (ids.Count == 0)
        {
            return;
        }

        var changed = false;
        lock (_gate)
        {
            foreach (var playlist in _playlists)
            {
                if (playlist.TrackIds.RemoveAll(ids.Contains) > 0)
                {
                    changed = true;
                }

                if (playlist.Cover.Mode == PlaylistCoverMode.Track &&
                    playlist.Cover.TrackId != null &&
                    ids.Contains(playlist.Cover.TrackId))
                {
                    playlist.Cover = new PlaylistCover();
                    changed = true;
                }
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
    }

    private string NextDefaultNameLocked()
    {
        const string baseName = "新建播放列表";
        if (!_playlists.Any(p => p.Name == baseName))
        {
            return baseName;
        }

        for (var i = 2; ; i++)
        {
            var candidate = $"{baseName} {i}";
            if (!_playlists.Any(p => p.Name == candidate))
            {
                return candidate;
            }
        }
    }

    private void SaveLocked() => JsonFile.Save(_paths.PlaylistsFile, _playlists);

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
            // ignore
        }
    }
}
