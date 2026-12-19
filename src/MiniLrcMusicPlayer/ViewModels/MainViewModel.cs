using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Services;

namespace MiniLrcMusicPlayer.ViewModels;

public enum AppSection
{
    NowPlaying,
    Library,
    Playlist,
    Settings,
}

/// <summary>主窗口视图模型：导航、音乐库/播放列表数据与各类操作。</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly AppServices _services;
    private AppSection _section = AppSection.NowPlaying;
    private string? _currentPlaylistId;
    private string _searchText = string.Empty;

    public event Action<string>? ToastRequested;

    public MainViewModel(AppServices services)
    {
        _services = services;
        Settings = new SettingsViewModel(services.Settings, services.Playback);

        _services.Playlists.Changed += (_, _) =>
        {
            RefreshPlaylists();
            RefreshCurrentPlaylist();
        };
        _services.Library.Changed += (_, _) =>
        {
            RefreshLibrary();
            RefreshPlaylists();
            RefreshCurrentPlaylist();
        };
        _services.Playback.PropertyChanged += OnPlaybackPropertyChanged;
        _services.Playback.SettingsApplied += () => Settings.Reload();
        _services.Playback.ToastRequested += message => ToastRequested?.Invoke(message);

        RefreshLibrary();
        RefreshPlaylists();
    }

    public void Notify(string message) => ToastRequested?.Invoke(message);

    public AppServices Services => _services;
    public PlaybackService Playback => _services.Playback;
    public SettingsViewModel Settings { get; }

    public ObservableCollection<PlaylistItemViewModel> Playlists { get; } = [];
    public ObservableCollection<TrackRowViewModel> LibraryRows { get; } = [];
    public ObservableCollection<TrackRowViewModel> PlaylistRows { get; } = [];

    // ------------------------------------------------------------------ 导航

    public AppSection Section
    {
        get => _section;
        private set
        {
            if (!SetProperty(ref _section, value))
            {
                return;
            }


            if (value != AppSection.Playlist)
            {
                _currentPlaylistId = null;
                PlaylistRows.Clear();
                NotifyCurrentPlaylist();
            }
        }
    }

    public void Navigate(AppSection section) => Section = section;

    // ------------------------------------------------------------------ 音乐库

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                RefreshLibrary();
            }
        }
    }

    public bool LibraryHasRows => LibraryRows.Count > 0;
    public bool LibraryIsEmpty => LibraryRows.Count == 0;

    public string LibraryCountText
    {
        get
        {
            var total = _services.Library.Count;
            if (total == 0)
            {
                return "音乐库还是空的，点击「添加文件」或「添加文件夹」导入本地音乐。";
            }

            return string.IsNullOrWhiteSpace(_searchText)
                ? $"共 {total} 首曲目"
                : $"找到 {LibraryRows.Count} 首（共 {total} 首）";
        }
    }

    private void RefreshLibrary()
    {
        var query = _searchText.Trim();
        var tracks = _services.Library.Tracks.Where(track =>
            query.Length == 0 ||
            track.DisplayTitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            track.DisplayArtist.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            track.DisplayAlbum.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        var currentId = _services.Playback.CurrentTrack?.Id;
        LibraryRows.Clear();
        foreach (var track in tracks)
        {
            LibraryRows.Add(new TrackRowViewModel(track) { IsCurrent = track.Id == currentId });
        }

        OnPropertyChanged(nameof(LibraryHasRows));
        OnPropertyChanged(nameof(LibraryIsEmpty));
        OnPropertyChanged(nameof(LibraryCountText));
    }

    // ------------------------------------------------------------------ 播放列表

    public Playlist? CurrentPlaylist =>
        _currentPlaylistId == null ? null : _services.Playlists.GetById(_currentPlaylistId);

    public bool HasCurrentPlaylist => CurrentPlaylist != null;
    public bool CurrentPlaylistEmpty => CurrentPlaylist != null && PlaylistRows.Count == 0;
    public string CurrentPlaylistName => CurrentPlaylist?.Name ?? string.Empty;
    public string CurrentPlaylistMeta => $"播放列表 · {PlaylistRows.Count} 首曲目";

    public string? CurrentPlaylistCoverPath
    {
        get
        {
            var playlist = CurrentPlaylist;
            return playlist == null ? null : PlaylistService.ResolveCoverPath(playlist, id => _services.Library.GetById(id));
        }
    }

    private void RefreshPlaylists()
    {
        Playlists.Clear();
        foreach (var playlist in _services.Playlists.Playlists)
        {
            var cover = PlaylistService.ResolveCoverPath(playlist, id => _services.Library.GetById(id));
            Playlists.Add(new PlaylistItemViewModel(playlist, cover));
        }
    }

    private void RefreshCurrentPlaylist()
    {
        if (_currentPlaylistId != null)
        {
            var playlist = _services.Playlists.GetById(_currentPlaylistId);
            if (playlist == null)
            {
                _currentPlaylistId = null;
                PlaylistRows.Clear();
            }
            else
            {
                var currentId = _services.Playback.CurrentTrack?.Id;
                PlaylistRows.Clear();
                var index = 1;
                foreach (var trackId in playlist.TrackIds)
                {
                    var track = _services.Library.GetById(trackId);
                    if (track == null)
                    {
                        continue;
                    }

                    PlaylistRows.Add(new TrackRowViewModel(track, index++) { IsCurrent = track.Id == currentId });
                }
            }
        }
        else
        {
            PlaylistRows.Clear();
        }

        NotifyCurrentPlaylist();
    }

    private void NotifyCurrentPlaylist()
    {
        OnPropertyChanged(nameof(CurrentPlaylist));
        OnPropertyChanged(nameof(HasCurrentPlaylist));
        OnPropertyChanged(nameof(CurrentPlaylistEmpty));
        OnPropertyChanged(nameof(CurrentPlaylistName));
        OnPropertyChanged(nameof(CurrentPlaylistMeta));
        OnPropertyChanged(nameof(CurrentPlaylistCoverPath));
    }

    public void OpenPlaylist(string playlistId)
    {
        if (_services.Playlists.GetById(playlistId) == null)
        {
            return;
        }

        _currentPlaylistId = playlistId;
        RefreshCurrentPlaylist();
        Section = AppSection.Playlist;
    }

    public void CreatePlaylist()
    {
        var playlist = _services.Playlists.Create();
        RefreshPlaylists();
        OpenPlaylist(playlist.Id);
        ToastRequested?.Invoke($"已创建「{playlist.Name}」");
    }

    public void RenameCurrentPlaylist(string name)
    {
        if (_currentPlaylistId != null && !string.IsNullOrWhiteSpace(name))
        {
            _services.Playlists.Rename(_currentPlaylistId, name);
        }
    }

    public void DeleteCurrentPlaylist()
    {
        if (_currentPlaylistId == null)
        {
            return;
        }

        var name = CurrentPlaylist?.Name ?? "播放列表";
        var id = _currentPlaylistId;
        _currentPlaylistId = null;
        _services.Playlists.Delete(id);
        PlaylistRows.Clear();
        NotifyCurrentPlaylist();
        Section = AppSection.Library;
        ToastRequested?.Invoke($"已删除「{name}」");
    }

    public void AddTracksToPlaylist(string playlistId, IEnumerable<string> trackIds)
    {
        var added = _services.Playlists.AddTracks(playlistId, trackIds);
        ToastRequested?.Invoke(added > 0 ? $"已添加 {added} 首曲目到播放列表" : "所选曲目已在播放列表中");
    }

    public void AddTrackToNewPlaylist(string trackId)
    {
        var playlist = _services.Playlists.Create();
        _services.Playlists.AddTrack(playlist.Id, trackId);
        ToastRequested?.Invoke($"已创建「{playlist.Name}」并添加 1 首曲目");
    }

    public void RemovePlaylistTrack(TrackRowViewModel row)
    {
        if (_currentPlaylistId != null)
        {
            _services.Playlists.RemoveTrack(_currentPlaylistId, row.Track.Id);
        }
    }

    public void MovePlaylistTrack(TrackRowViewModel row, int delta)
    {
        if (_currentPlaylistId != null)
        {
            _services.Playlists.MoveTrack(_currentPlaylistId, row.Track.Id, delta);
        }
    }

    public void SetPlaylistCoverFromTrack(string trackId)
    {
        if (_currentPlaylistId != null && _services.Playlists.SetCoverFromTrack(_currentPlaylistId, trackId))
        {
            ToastRequested?.Invoke("已将所选曲目的封面设为播放列表封面");
        }
    }

    public void SetPlaylistCoverFromImage(string imagePath)
    {
        if (_currentPlaylistId == null)
        {
            return;
        }

        if (_services.Playlists.SetCoverFromImage(_currentPlaylistId, imagePath))
        {
            ToastRequested?.Invoke("已设置播放列表封面");
        }
        else
        {
            ToastRequested?.Invoke("无法读取所选图片");
        }
    }

    public void ClearPlaylistCover()
    {
        if (_currentPlaylistId != null && _services.Playlists.ClearCover(_currentPlaylistId))
        {
            ToastRequested?.Invoke("已恢复默认封面");
        }
    }

    // ------------------------------------------------------------------ 播放操作

    public void PlayLibraryRow(TrackRowViewModel row)
    {
        var ids = LibraryRows.Select(r => r.Track.Id).ToList();
        Playback.PlayFromContext(ids, row.Track.Id);
    }

    public void PlayAllLibrary()
    {
        var ids = LibraryRows.Select(r => r.Track.Id).ToList();
        if (ids.Count == 0)
        {
            ToastRequested?.Invoke("音乐库为空，先添加一些本地音乐吧");
            return;
        }

        Playback.PlayFromContext(ids, ids[0]);
    }

    public void PlayPlaylistRow(TrackRowViewModel row)
    {
        var ids = PlaylistRows.Select(r => r.Track.Id).ToList();
        Playback.PlayFromContext(ids, row.Track.Id);
    }

    public void PlayAllCurrentPlaylist()
    {
        var ids = PlaylistRows.Select(r => r.Track.Id).ToList();
        if (ids.Count == 0)
        {
            ToastRequested?.Invoke("播放列表为空，先从音乐库添加曲目吧");
            return;
        }

        Playback.PlayFromContext(ids, ids[0]);
    }

    public void AddFiles(IReadOnlyList<string> paths)
    {
        var added = _services.Library.AddFiles(paths);
        ToastRequested?.Invoke(added.Count > 0
            ? $"已添加 {added.Count} 首曲目"
            : "没有新增曲目（文件不受支持或已在音乐库中）");
    }

    public void AddFolder(string folder)
    {
        var added = _services.Library.AddFolder(folder);
        ToastRequested?.Invoke(added.Count > 0
            ? $"已从文件夹添加 {added.Count} 首曲目"
            : "该文件夹中没有新增的音频文件");
    }

    public void RemoveFromLibrary(TrackRowViewModel row)
    {
        var title = row.Title;
        _services.Playlists.RemoveTrackFromAll(row.Track.Id);
        if (_services.Library.Remove(row.Track.Id))
        {
            ToastRequested?.Invoke($"已从音乐库移除「{title}」");
        }
    }

    private void OnPlaybackPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PlaybackService.CurrentTrack))
        {
            return;
        }

        var currentId = _services.Playback.CurrentTrack?.Id;
        foreach (var row in LibraryRows)
        {
            row.IsCurrent = row.Track.Id == currentId;
        }

        foreach (var row in PlaylistRows)
        {
            row.IsCurrent = row.Track.Id == currentId;
        }
    }
}
