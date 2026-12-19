namespace MiniLrcMusicPlayer.Core.Models;

/// <summary>权重随机模式使用的单曲统计。</summary>
public sealed class TrackStat
{
    public int PlayCount { get; set; }
    public int EarlySkipCount { get; set; }

    /// <summary>当前权重，基准为 1.0；播放一次衰减，长期未听时由整体归一化缓慢回升。</summary>
    public double Weight { get; set; } = 1.0;

    public DateTimeOffset? LastPlayed { get; set; }
}

public readonly record struct PlaybackSnapshot(TimeSpan Position, bool IsPlaying, double Speed = 1.0);
