using CommunityToolkit.Mvvm.ComponentModel;
using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.ViewModels;

/// <summary>侧边栏播放列表条目。</summary>
public sealed class PlaylistItemViewModel : ObservableObject
{
    public PlaylistItemViewModel(Playlist playlist, string? coverPath)
    {
        Playlist = playlist;
        CoverPath = coverPath;
    }

    public Playlist Playlist { get; }
    public string Id => Playlist.Id;
    public string Name => Playlist.Name;
    public string TrackCountText => $"{Playlist.TrackIds.Count} 首";
    public string? CoverPath { get; }
}
