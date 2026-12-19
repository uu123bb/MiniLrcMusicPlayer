namespace MiniLrcMusicPlayer.Core.Models;

public enum PlayMode
{
    /// <summary>顺序播放：按列表顺序播放，播完最后一首停止。</summary>
    Sequential,

    /// <summary>列表循环：按列表顺序播放，播完最后一首回到第一首。</summary>
    Loop,

    /// <summary>单曲循环：始终重复当前曲目。</summary>
    RepeatOne,

    /// <summary>随机播放（伪随机）：每轮把列表洗牌后依次播放，一轮内不重复。</summary>
    Shuffle,

    /// <summary>权重随机（伪真随机）：每轮按权重无放回抽样，常听/刚听过的曲目权重降低。</summary>
    WeightedRandom,
}

public static class PlayModeExtensions
{
    public static string DisplayName(this PlayMode mode) => mode switch
    {
        PlayMode.Sequential => "顺序播放",
        PlayMode.Loop => "列表循环",
        PlayMode.RepeatOne => "单曲循环",
        PlayMode.Shuffle => "随机播放",
        PlayMode.WeightedRandom => "权重随机",
        _ => mode.ToString(),
    };

    public static string Description(this PlayMode mode) => mode switch
    {
        PlayMode.Sequential => "按列表顺序播放，播完最后一首后停止",
        PlayMode.Loop => "按列表顺序播放，播完最后一首后回到第一首",
        PlayMode.RepeatOne => "始终重复播放当前曲目",
        PlayMode.Shuffle => "随机洗牌后依次播放，一轮内不重复（伪随机）",
        PlayMode.WeightedRandom => "按曲目权重无放回抽样，刚听过/常听的曲目权重降低（权重伪真随机）",
        _ => string.Empty,
    };

    public static PlayMode Next(this PlayMode mode)
    {
        var values = Enum.GetValues<PlayMode>();
        var index = Array.IndexOf(values, mode);
        return values[(index + 1) % values.Length];
    }

    public static bool IsRandom(this PlayMode mode) =>
        mode is PlayMode.Shuffle or PlayMode.WeightedRandom;

    public static PlayMode ParseOrDefault(string? value) =>
        Enum.TryParse<PlayMode>(value, ignoreCase: true, out var mode) && Enum.IsDefined(mode)
            ? mode
            : PlayMode.Loop;
}
