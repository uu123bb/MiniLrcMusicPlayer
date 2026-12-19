using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.Playback;

/// <summary>
/// 播放队列与播放模式状态机（与音频/界面无关的纯逻辑，便于单元测试）。
/// <list type="bullet">
/// <item>Sequential：按列表顺序，末尾返回 null 表示播完停止。</item>
/// <item>Loop：按列表顺序，末尾回到第一首。</item>
/// <item>RepeatOne：始终返回当前曲目。</item>
/// <item>Shuffle（伪随机）：每轮 Fisher–Yates 洗牌，一轮内不重复，跨轮避免与上一首重复。</item>
/// <item>WeightedRandom（权重伪真随机）：每轮按权重无放回抽样（A-Res 指数竞赛），
/// 权重来自 <see cref="PlaybackStatsService"/>/调用方传入的 weightOf；同时保存历史以支持"上一首"。</item>
/// </list>
/// </summary>
public sealed class PlaybackQueue
{
    private readonly object _gate = new();
    private readonly Random _random;
    private readonly List<string> _tracks = [];
    private readonly List<string> _history = [];
    private readonly List<string> _order = [];
    private int _orderPos = -1;
    private PlayMode _mode = PlayMode.Loop;
    private string? _currentId;

    public PlaybackQueue(Random? random = null) => _random = random ?? Random.Shared;

    public PlayMode Mode
    {
        get { lock (_gate) return _mode; }
    }

    public IReadOnlyList<string> TrackIds
    {
        get { lock (_gate) return _tracks.ToArray(); }
    }

    public string? CurrentTrackId
    {
        get { lock (_gate) return _currentId; }
    }

    public int CurrentIndex
    {
        get { lock (_gate) return _currentId == null ? -1 : _tracks.IndexOf(_currentId); }
    }

    public IReadOnlyList<string> History
    {
        get { lock (_gate) return _history.ToArray(); }
    }

    /// <summary>切换播放模式；在随机模式之间切换时按新规则重建本轮顺序（当前曲目保持为第一位）。</summary>
    public void SetMode(PlayMode mode, Func<string, double>? weightOf = null)
    {
        lock (_gate)
        {
            if (_mode == mode)
            {
                return;
            }

            var wasRandom = _mode.IsRandom();
            var nowRandom = mode.IsRandom();
            _mode = mode;

            if (!wasRandom && nowRandom)
            {
                if (_currentId != null && _tracks.Contains(_currentId))
                {
                    _order.Clear();
                    _order.Add(_currentId);
                    _order.AddRange(BuildPermutationLocked(_tracks.Where(id => id != _currentId), weightOf));
                    _orderPos = 0;
                }
                else
                {
                    _order.Clear();
                    _orderPos = -1;
                }
            }
            else if (wasRandom && !nowRandom)
            {
                _order.Clear();
                _orderPos = -1;
                _history.Clear();
            }
            else if (wasRandom && nowRandom)
            {
                if (_currentId != null && _tracks.Contains(_currentId))
                {
                    _order.Clear();
                    _order.Add(_currentId);
                    _order.AddRange(BuildPermutationLocked(_tracks.Where(id => id != _currentId), weightOf));
                    _orderPos = 0;
                }
                else
                {
                    _order.Clear();
                    _orderPos = -1;
                }
            }
        }
    }

    /// <summary>设置新的播放上下文（音乐库或某个播放列表）并从指定曲目开始。</summary>
    public void SetContext(IEnumerable<string> trackIds, string? startTrackId, PlayMode mode, Func<string, double>? weightOf = null)
    {
        lock (_gate)
        {
            _tracks.Clear();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in trackIds)
            {
                if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
                {
                    _tracks.Add(id);
                }
            }

            _mode = mode;
            _history.Clear();
            _order.Clear();
            _orderPos = -1;

            _currentId = startTrackId != null && _tracks.Contains(startTrackId) ? startTrackId : null;

            if (_mode.IsRandom() && _currentId != null)
            {
                _order.Add(_currentId);
                _order.AddRange(BuildPermutationLocked(_tracks.Where(id => id != _currentId), weightOf));
                _orderPos = 0;
            }
        }
    }

    /// <summary>
    /// 前进到下一首并更新当前曲目。返回下一首曲目 Id；返回 null 表示顺序播放已到末尾。
    /// 返回值等于当前曲目 Id 表示应重新播放当前曲目（单曲循环 / 随机模式仅剩一首）。
    /// </summary>
    public string? MoveNext(Func<string, double> weightOf)
    {
        lock (_gate)
        {
            if (_tracks.Count == 0)
            {
                return null;
            }

            if (_currentId == null || !_tracks.Contains(_currentId))
            {
                if (_mode.IsRandom())
                {
                    BuildCycleLocked(weightOf, avoidFirst: null);
                    _orderPos = 0;
                    _currentId = _order[0];
                }
                else
                {
                    _currentId = _tracks[0];
                }

                return _currentId;
            }

            if (_mode == PlayMode.RepeatOne)
            {
                return _currentId;
            }

            if (_mode is PlayMode.Sequential or PlayMode.Loop)
            {
                var index = _tracks.IndexOf(_currentId);
                if (index + 1 < _tracks.Count)
                {
                    return AdvanceToLocked(_tracks[index + 1]);
                }

                if (_mode == PlayMode.Loop)
                {
                    return AdvanceToLocked(_tracks[0]);
                }

                return null;
            }

            // 随机模式
            if (_tracks.Count == 1)
            {
                return _currentId;
            }

            if (_order.Count == 0 || _orderPos < 0)
            {
                BuildCycleLocked(weightOf, _currentId);
                _orderPos = -1;
            }

            if (_orderPos + 1 < _order.Count)
            {
                var next = _order[_orderPos + 1];
                if (next != _currentId)
                {
                    _orderPos++;
                    return AdvanceToLocked(next);
                }

                // 当前曲目意外位于下一位（例如外部改动），跳过它
                _orderPos++;
            }

            BuildCycleLocked(weightOf, _currentId);
            _orderPos = 0; // _order[0] 已保证不同于当前曲目
            return AdvanceToLocked(_order[0]);
        }
    }

    /// <summary>后退到上一首；返回 null 或当前曲目 Id 表示应重新播放当前曲目。</summary>
    public string? MovePrevious()
    {
        lock (_gate)
        {
            if (_tracks.Count == 0 || _currentId == null)
            {
                return null;
            }

            if (_mode == PlayMode.RepeatOne)
            {
                return _currentId;
            }

            if (_mode is PlayMode.Sequential or PlayMode.Loop)
            {
                var index = _tracks.IndexOf(_currentId);
                if (index < 0)
                {
                    return null;
                }

                if (index == 0)
                {
                    return _mode == PlayMode.Loop ? AdvanceToLocked(_tracks[^1]) : _currentId;
                }

                return AdvanceToLocked(_tracks[index - 1]);
            }

            if (_history.Count == 0)
            {
                return _currentId;
            }

            var previous = _history[^1];
            _history.RemoveAt(_history.Count - 1);
            _currentId = previous;

            if (_order.Count > 0)
            {
                var pos = _order.IndexOf(previous);
                if (pos >= 0)
                {
                    _orderPos = pos;
                }
                else
                {
                    _order.Clear();
                    _orderPos = -1;
                }
            }

            return previous;
        }
    }

    /// <summary>曲目集合发生变化（例如从音乐库移除）时同步内部状态。</summary>
    public void SyncTracks(IEnumerable<string> validTrackIds)
    {
        lock (_gate)
        {
            var valid = new HashSet<string>(validTrackIds, StringComparer.Ordinal);
            _tracks.RemoveAll(id => !valid.Contains(id));
            _history.RemoveAll(id => !valid.Contains(id));
            _order.RemoveAll(id => !valid.Contains(id));

            if (_currentId != null && !valid.Contains(_currentId))
            {
                _currentId = null;
            }

            if (_currentId != null && _order.Count > 0)
            {
                var pos = _order.IndexOf(_currentId);
                if (pos >= 0)
                {
                    _orderPos = pos;
                }
                else
                {
                    _order.Clear();
                    _orderPos = -1;
                }
            }
            else if (_order.Count == 0)
            {
                _orderPos = -1;
            }
        }
    }

    private string AdvanceToLocked(string next)
    {
        if (_currentId != null && _currentId != next)
        {
            _history.Add(_currentId);
        }

        _currentId = next;
        return next;
    }

    /// <summary>新的一轮随机顺序：整表重排，并尽量避免与 <paramref name="avoidFirst"/>（刚播放的曲目）开头重复。</summary>
    private void BuildCycleLocked(Func<string, double> weightOf, string? avoidFirst)
    {
        var permutation = BuildPermutationLocked(_tracks, weightOf);
        if (permutation.Count > 1 && avoidFirst != null && permutation[0] == avoidFirst)
        {
            var swapIndex = _random.Next(1, permutation.Count);
            (permutation[0], permutation[swapIndex]) = (permutation[swapIndex], permutation[0]);
        }

        _order.Clear();
        _order.AddRange(permutation);
    }

    private List<string> BuildPermutationLocked(IEnumerable<string> items, Func<string, double>? weightOf)
    {
        var list = items.ToList();
        if (list.Count <= 1)
        {
            return list;
        }

        if (_mode == PlayMode.WeightedRandom && weightOf != null)
        {
            // A-Res（Efraimidis–Spirakis）：键 = ln(u) / w，按降序排列即得按权重无放回抽样顺序。
            var keyed = new List<(string Id, double Key, int Order)>(list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                var weight = Math.Max(weightOf(list[i]), 0.001);
                var u = 1.0 - _random.NextDouble(); // (0, 1]
                if (u <= 0)
                {
                    u = double.Epsilon;
                }

                keyed.Add((list[i], Math.Log(u) / weight, i));
            }

            return keyed
                .OrderByDescending(item => item.Key)
                .ThenBy(item => item.Order)
                .Select(item => item.Id)
                .ToList();
        }

        // 均匀随机：Fisher–Yates
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }
}
