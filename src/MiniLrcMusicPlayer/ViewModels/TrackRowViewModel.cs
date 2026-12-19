using CommunityToolkit.Mvvm.ComponentModel;
using MiniLrcMusicPlayer.Converters;
using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.ViewModels;

/// <summary>曲目列表中的一行（音乐库 / 播放列表通用）。</summary>
public sealed class TrackRowViewModel : ObservableObject
{
    private bool _isCurrent;
    private bool _isChecked;

    public TrackRowViewModel(Track track, int index = 0)
    {
        Track = track;
        Index = index;
    }

    public Track Track { get; }

    /// <summary>在所属上下文中的序号（从 1 开始；0 表示不显示序号）。</summary>
    public int Index { get; }

    public string IndexText => Index > 0 ? Index.ToString("00") : string.Empty;

    public string Title => Track.DisplayTitle;
    public string Artist => Track.DisplayArtist;
    public string Album => Track.DisplayAlbum;
    public string DurationText => TimeToTextConverter.Format(Track.Duration);
    public string? CoverPath => Track.CoverPath;

    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }

    /// <summary>批量模式下的勾选状态；变化时由所属列表（音乐库 / 播放列表）维护已选集合。</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetProperty(ref _isChecked, value))
            {
                CheckedChanged?.Invoke(this);
            }
        }
    }

    public event Action<TrackRowViewModel>? CheckedChanged;
}
