using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.Playback;

/// <summary>
/// 记录每首曲目的播放次数与权重，供"权重随机（伪真随机）"模式使用。
/// 每播放一次权重衰减（0.55×，下限 0.05），提前切歌额外衰减（0.7×）；
/// 当所有曲目权重都很低时整体放大（×4，上限 1.0），使权重分布持续循环而不枯竭。
/// </summary>
public sealed class PlaybackStatsService
{
    public const double InitialWeight = 1.0;
    public const double PlayDecay = 0.55;
    public const double SkipDecay = 0.7;
    public const double MinWeight = 0.05;
    public const double ResetThreshold = 0.10;
    public const double BoostFactor = 4.0;

    private readonly AppPaths _paths;
    private readonly object _gate = new();
    private readonly Dictionary<string, TrackStat> _stats;

    public event EventHandler? Changed;

    public PlaybackStatsService(AppPaths paths)
    {
        _paths = paths;
        _stats = JsonFile.Load(_paths.StatsFile, () => new Dictionary<string, TrackStat>())
                 ?? new Dictionary<string, TrackStat>();
    }

    public double GetWeight(string trackId)
    {
        lock (_gate)
        {
            return _stats.TryGetValue(trackId, out var stat) ? Math.Max(stat.Weight, 0.001) : InitialWeight;
        }
    }

    public TrackStat? GetStat(string trackId)
    {
        lock (_gate)
        {
            return _stats.TryGetValue(trackId, out var stat)
                ? new TrackStat { PlayCount = stat.PlayCount, EarlySkipCount = stat.EarlySkipCount, Weight = stat.Weight, LastPlayed = stat.LastPlayed }
                : null;
        }
    }

    /// <summary>开始播放某首曲目时调用：记录播放次数并衰减权重。</summary>
    public void RecordPlay(string trackId)
    {
        lock (_gate)
        {
            var stat = GetOrCreateLocked(trackId);
            stat.PlayCount++;
            stat.LastPlayed = DateTimeOffset.Now;
            stat.Weight = Math.Max(MinWeight, stat.Weight * PlayDecay);
            NormalizeWeightsLocked();
            SaveLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>曲目在播放早期（例如 30% 之前）被手动切走时调用。</summary>
    public void RecordEarlySkip(string trackId)
    {
        lock (_gate)
        {
            var stat = GetOrCreateLocked(trackId);
            stat.EarlySkipCount++;
            stat.Weight = Math.Max(MinWeight, stat.Weight * SkipDecay);
            NormalizeWeightsLocked();
            SaveLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private TrackStat GetOrCreateLocked(string trackId)
    {
        if (!_stats.TryGetValue(trackId, out var stat))
        {
            stat = new TrackStat();
            _stats[trackId] = stat;
        }

        return stat;
    }

    private void NormalizeWeightsLocked()
    {
        if (_stats.Count == 0)
        {
            return;
        }

        if (_stats.Values.Max(stat => stat.Weight) >= ResetThreshold)
        {
            return;
        }

        foreach (var stat in _stats.Values)
        {
            stat.Weight = Math.Min(InitialWeight, Math.Max(MinWeight, stat.Weight * BoostFactor));
        }
    }

    private void SaveLocked()
    {
        try
        {
            JsonFile.Save(_paths.StatsFile, _stats);
        }
        catch
        {
            // 统计写入失败不影响播放。
        }
    }
}
