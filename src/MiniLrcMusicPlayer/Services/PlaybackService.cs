using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Core.Services.ClassLink;
using MiniLrcMusicPlayer.Core.Services.Lyrics;
using MiniLrcMusicPlayer.Core.Services.Playback;
using Windows.Media.Playback;

namespace MiniLrcMusicPlayer.Services;

/// <summary>
/// 播放编排中心：队列/模式、音频播放、歌词解析、SMTC 与 ClassLink 上报都由它协调。
/// 所有公开状态都在 UI 线程上变更，界面可直接绑定。
/// </summary>
public sealed class PlaybackService : ObservableObject, IDisposable
{
    private readonly SettingsService _settings;
    private readonly LibraryService _library;
    private readonly PlaybackStatsService _stats;
    private readonly LyricsService _lyrics;
    private readonly AudioPlayerService _audio;
    private readonly ClassLinkReporter _reporter;
    private readonly PlaybackQueue _queue = new();
    private readonly DispatcherTimer _timer;
    private readonly object _snapshotGate = new();
    private string _lyricsRouting = string.Empty;

    private Track? _currentTrack;
    private LyricsState _lyricsState = LyricsState.None;
    private CancellationTokenSource? _lyricsCts;
    private int _lyricsRequestVersion;
    private long _lyricsRevisionForClassLink;
    private bool _isPlaying;
    private TimeSpan _position;
    private TimeSpan _duration;
    private double _volume;
    private PlayMode _mode;
    private bool _ended;
    private int _consecutiveFailures;
    private DateTime _lastSmtcTimelineUpdate = DateTime.MinValue;
    private PlaybackSnapshot _snapshot = new(TimeSpan.Zero, false);
    private (bool Enabled, string Host, int Port, string Token) _appliedClassLink;
    private bool _initializedClassLink;
    private bool _disposed;

    public event Action? TrackChanged;
    public event Action? LyricsChanged;
    public event Action? PositionChanged;
    public event Action<string>? ToastRequested;
    public event Action<string>? ClassLinkStatusChanged;
    public event Action? SettingsApplied;

    public PlaybackService(
        SettingsService settings,
        LibraryService library,
        PlaybackStatsService stats,
        LyricsService lyrics,
        AudioPlayerService audio)
    {
        _settings = settings;
        _library = library;
        _stats = stats;
        _lyrics = lyrics;
        _audio = audio;

        _mode = PlayModeExtensions.ParseOrDefault(settings.Settings.PlayMode);
        _volume = Math.Clamp(settings.Settings.Volume, 0, 100);
        _audio.Volume = _volume;
        _queue.SetMode(_mode, _stats.GetWeight);
        _lyricsRouting = BuildLyricsRouting(settings.Settings.Lyrics);

        _reporter = new ClassLinkReporter();
        _reporter.SetSnapshotProvider(GetPlaybackSnapshot);
        _reporter.SetLyricOffset(settings.Settings.LyricOffsetMs);
        _reporter.StatusChanged += (_, status) => ClassLinkStatusChanged?.Invoke(status);
        ApplyClassLinkSettings();

        _audio.MediaOpened += duration => Dispatch(() => OnMediaOpened(duration));
        _audio.PlaybackEnded += () => Dispatch(OnPlaybackEnded);
        _audio.StateChanged += state => Dispatch(() => OnAudioStateChanged(state));
        _audio.Failed += message => Dispatch(() => OnAudioFailed(message));
        _audio.NextRequested += () => Dispatch(Next);
        _audio.PreviousRequested += () => Dispatch(Previous);
        _settings.Changed += (_, _) => Dispatch(OnSettingsChanged);
        _library.Changed += (_, _) => Dispatch(OnLibraryChanged);

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();

        RestoreLastTrack();
    }

    // ------------------------------------------------------------------ 可绑定状态

    public Track? CurrentTrack => _currentTrack;
    public bool HasTrack => _currentTrack != null;
    public string CurrentTitle => _currentTrack?.DisplayTitle ?? string.Empty;
    public string CurrentArtist => _currentTrack?.DisplayArtist ?? string.Empty;
    public string CurrentAlbum => _currentTrack?.DisplayAlbum ?? string.Empty;
    public string? CurrentCoverPath => _currentTrack?.CoverPath;

    public LyricsState Lyrics => _lyricsState;
    public bool HasLyrics => _lyricsState.HasLyrics;
    public bool IsLyricsLoading => _lyricsState.IsLoading;

    public string LyricsSourceText
    {
        get
        {
            if (_currentTrack == null)
            {
                return string.Empty;
            }

            if (_lyricsState.IsLoading)
            {
                return "歌词加载中…";
            }

            var doc = _lyricsState.Document;
            if (doc == null || doc.Lines.Count == 0)
            {
                return "暂无歌词";
            }

            var sourceName = doc.Source == LyricsSourceKind.LocalFile &&
                             LyricsSelectionKey.TryGetCustomFile(_currentTrack.LyricSelection, out _)
                ? "本地歌词文件"
                : doc.SourceDisplayName;
            var kind = doc.SyncMode == LyricsSyncMode.Word ? "逐字" : "逐行";
            return $"歌词来源：{sourceName} · {doc.Format.ShortName()}（{kind}）";
        }
    }

    public bool IsPlaying => _isPlaying;
    public TimeSpan Position => _position;
    public TimeSpan Duration => _duration;
    public bool IsEnded => _ended;

    // 供界面直接绑定的派生属性
    public double PositionSeconds => _position.TotalSeconds;
    public double DurationSeconds => _duration.TotalSeconds;
    public string PositionText => FormatTime(_position);
    public string DurationText => FormatTime(_duration);

    private static string FormatTime(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
        {
            time = TimeSpan.Zero;
        }

        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes:00}:{time.Seconds:00}";
    }

    public double Volume
    {
        get => _volume;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), 0, 100);
            if (Math.Abs(_volume - clamped) < 0.01)
            {
                return;
            }

            _volume = clamped;
            _audio.Volume = clamped;
            OnPropertyChanged();
            _settings.Update(s => s.Volume = clamped);
        }
    }

    public PlayMode Mode => _mode;
    public string ModeDisplayName => _mode.DisplayName();
    public string ModeDescription => _mode.Description();

    public string ClassLinkStatus => _reporter.Status;

    // ------------------------------------------------------------------ 播放控制

    public void TogglePlayPause()
    {
        if (_currentTrack == null)
        {
            var ids = _library.Tracks.Select(t => t.Id).ToList();
            if (ids.Count == 0)
            {
                ToastRequested?.Invoke("音乐库为空，先添加一些本地音乐吧");
                return;
            }

            PlayFromContext(ids, ids[0]);
            return;
        }

        if (_isPlaying)
        {
            Pause();
        }
        else
        {
            Play();
        }
    }

    public void Play()
    {
        if (_currentTrack == null)
        {
            TogglePlayPause();
            return;
        }

        if (_ended || (!_isPlaying && _duration > TimeSpan.Zero && _position >= _duration - TimeSpan.FromMilliseconds(300)))
        {
            _ended = false;
            _audio.Position = TimeSpan.Zero;
            SetPosition(TimeSpan.Zero);
            UpdateSnapshot();
            _reporter.NotifySeek();
        }

        _audio.Play();
    }

    public void Pause() => _audio.Pause();

    public void Seek(TimeSpan position)
    {
        if (_currentTrack == null)
        {
            return;
        }

        var clamped = position;
        if (clamped < TimeSpan.Zero)
        {
            clamped = TimeSpan.Zero;
        }
        else if (_duration > TimeSpan.Zero && clamped > _duration)
        {
            clamped = _duration;
        }

        _ended = false;
        _audio.Position = clamped;
        SetPosition(clamped);
        UpdateSnapshot();
        _reporter.NotifySeek();
    }

    /// <summary>以给定曲目顺序作为新的播放上下文并从 startTrackId 开始播放。</summary>
    public void PlayFromContext(IEnumerable<string> orderedTrackIds, string? startTrackId)
    {
        var ids = orderedTrackIds.Where(id => _library.GetById(id) != null).ToList();
        if (ids.Count == 0)
        {
            ToastRequested?.Invoke("没有可播放的曲目");
            return;
        }

        var startId = startTrackId != null && ids.Contains(startTrackId) ? startTrackId : ids[0];
        _queue.SetContext(ids, startId, _mode, _stats.GetWeight);
        var track = _library.GetById(startId);
        if (track != null)
        {
            _ended = false;
            StartTrack(track, autoPlay: true, countPlay: true);
        }
    }

    public void Next()
    {
        if (_currentTrack == null)
        {
            TogglePlayPause();
            return;
        }

        var current = _currentTrack;
        var nextId = _queue.MoveNext(_stats.GetWeight);
        if (nextId == null)
        {
            // 顺序播放已到最后一首
            Pause();
            ToastRequested?.Invoke("已是最后一首（顺序播放）");
            return;
        }

        if (nextId == current.Id)
        {
            // 单曲循环 / 仅剩一首的随机模式：重播当前
            Seek(TimeSpan.Zero);
            Play();
            return;
        }

        if (_duration > TimeSpan.Zero && _position < TimeSpan.FromMilliseconds(_duration.TotalMilliseconds * 0.3))
        {
            _stats.RecordEarlySkip(current.Id);
        }

        var next = _library.GetById(nextId);
        if (next == null)
        {
            _queue.SyncTracks(_library.Tracks.Select(t => t.Id));
            nextId = _queue.MoveNext(_stats.GetWeight);
            next = _library.GetById(nextId);
            if (next == null)
            {
                return;
            }
        }

        StartTrack(next, autoPlay: true, countPlay: true);
    }

    public void Previous()
    {
        if (_currentTrack == null)
        {
            return;
        }

        // 播放超过 3 秒时，"上一首"先回到本曲开头
        if (_position > TimeSpan.FromSeconds(3))
        {
            Seek(TimeSpan.Zero);
            return;
        }

        var prevId = _queue.MovePrevious();
        if (prevId == null || prevId == _currentTrack.Id)
        {
            Seek(TimeSpan.Zero);
            return;
        }

        var prev = _library.GetById(prevId);
        if (prev == null)
        {
            Seek(TimeSpan.Zero);
            return;
        }

        StartTrack(prev, autoPlay: true, countPlay: false);
    }

    /// <summary>切换到指定曲目（同一上下文内，供列表双击使用）。</summary>
    public void PlayTrackInCurrentContext(Track track)
    {
        if (_currentTrack?.Id == track.Id)
        {
            // 同一首：正在播则重播，暂停则继续
            if (_isPlaying)
            {
                Seek(TimeSpan.Zero);
                Play();
            }
            else
            {
                Play();
            }

            return;
        }

        var context = _queue.TrackIds.Where(id => _library.GetById(id) != null).ToList();
        if (!context.Contains(track.Id))
        {
            PlayFromContext([track.Id], track.Id);
            return;
        }

        _queue.SetContext(context, track.Id, _mode, _stats.GetWeight);
        _ended = false;
        StartTrack(track, autoPlay: true, countPlay: true);
    }

    public void CyclePlayMode() => SetPlayMode(_mode.Next());

    public void SetPlayMode(PlayMode mode)
    {
        if (_mode == mode)
        {
            return;
        }

        _mode = mode;
        _queue.SetMode(mode, _stats.GetWeight);
        _settings.Update(s => s.PlayMode = mode.ToString());
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(ModeDisplayName));
        OnPropertyChanged(nameof(ModeDescription));
        ToastRequested?.Invoke($"播放模式：{mode.DisplayName()}");
    }

    // ------------------------------------------------------------------ 内部流程

    private void RestoreLastTrack()
    {
        var lastId = _settings.Settings.LastTrackId;
        if (string.IsNullOrWhiteSpace(lastId))
        {
            return;
        }

        var track = _library.GetById(lastId);
        if (track == null || !File.Exists(track.FilePath))
        {
            return;
        }

        // 启动时恢复上次曲目（暂停状态、不自动播放、不计入播放次数），并加载其歌词。
        _queue.SetContext(_library.Tracks.Select(t => t.Id), track.Id, _mode, _stats.GetWeight);
        StartTrack(track, autoPlay: false, countPlay: false);
    }

    private void StartTrack(Track track, bool autoPlay, bool countPlay)
    {
        if (!File.Exists(track.FilePath))
        {
            ToastRequested?.Invoke($"找不到音频文件：{Path.GetFileName(track.FilePath)}");
            return;
        }

        _currentTrack = track;
        _ended = false;
        _lastSmtcTimelineUpdate = DateTime.MinValue;
        _duration = track.Duration;
        SetPosition(TimeSpan.Zero);
        OnPropertyChanged(nameof(CurrentTrack));
        OnPropertyChanged(nameof(HasTrack));
        OnPropertyChanged(nameof(CurrentTitle));
        OnPropertyChanged(nameof(CurrentArtist));
        OnPropertyChanged(nameof(CurrentAlbum));
        OnPropertyChanged(nameof(CurrentCoverPath));
        RaiseDurationChanged();
        OnPropertyChanged(nameof(LyricsSourceText));

        if (countPlay)
        {
            _stats.RecordPlay(track.Id);
        }

        // 歌词：先进入 loading，再异步解析（手动选择优先 → 内嵌标签 → 同名文件 → 缓存 → 在线）
        _ = BeginLyricsResolution(track);

        // ClassLink 当前曲目 + 封面
        var (coverBytes, coverMime) = CoverLoader.ReadBytes(track.CoverPath);
        _reporter.UpdateNowPlaying(track, coverBytes, coverMime);

        _settings.Update(s => s.LastTrackId = track.Id);

        _audio.Open(track.FilePath, autoPlay);

        UpdateSnapshot();
        TrackChanged?.Invoke();
    }

    private Task<LyricsDocument?> BeginLyricsResolution(Track track)
    {
        _lyricsCts?.Cancel();
        _lyricsCts?.Dispose();
        _lyricsCts = new CancellationTokenSource();
        var version = ++_lyricsRequestVersion;
        SetLyrics(new LyricsState(true, null));
        _reporter.UpdateLyrics(ClassLinkPayloadBuilder.BuildLyrics(null, true, ++_lyricsRevisionForClassLink));
        return ResolveLyricsAsync(track, version, _lyricsCts.Token);
    }

    private async Task<LyricsDocument?> ResolveLyricsAsync(Track track, int version, CancellationToken cancellationToken)
    {
        LyricsDocument? document = null;
        try
        {
            var duration = _duration > TimeSpan.Zero ? _duration : track.Duration;
            document = await _lyrics.ResolveAsync(track, _settings.Settings.Lyrics, duration, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            Log.Warn("歌词解析异常：" + ex.Message);
        }

        if (cancellationToken.IsCancellationRequested || version != _lyricsRequestVersion)
        {
            return null;
        }

        SetLyrics(document != null ? new LyricsState(false, document) : LyricsState.None);
        _reporter.UpdateLyrics(ClassLinkPayloadBuilder.BuildLyrics(document, false, ++_lyricsRevisionForClassLink));
        return document;
    }

    /// <summary>重新解析当前曲目的歌词（不改播放状态）；用于手动选择歌词与在线来源顺序变化。</summary>
    public Task<LyricsDocument?> ReloadLyricsAsync()
    {
        var track = _currentTrack;
        return track == null ? Task.FromResult<LyricsDocument?>(null) : BeginLyricsResolution(track);
    }

    /// <summary>
    /// 应用手动歌词选择（自动 / 内嵌标签 / 同名或指定本地文件 / 在线候选）：更新曲目选择并持久化，
    /// 选择的在线候选写入本地歌词缓存；自动选择会清除该曲目的在线缓存；随后立即重新解析并返回新文档。
    /// </summary>
    public async Task<LyricsDocument?> ApplyLyricsSelectionAsync(LyricsOption option)
    {
        var track = _currentTrack;
        if (track == null)
        {
            return null;
        }

        if (option.Kind == LyricsOptionKind.Auto)
        {
            _lyrics.ClearOnlineCache(track);
            track.LyricSelection = null;
        }
        else
        {
            if (option.Kind == LyricsOptionKind.Online && option.Payload != null)
            {
                _lyrics.SaveOnlineOption(track, option);
            }

            track.LyricSelection = LyricsSelectionKey.Normalize(option.Key);
        }

        _library.UpdateTrack(track);
        return await ReloadLyricsAsync();
    }

    private void SetLyrics(LyricsState state)
    {
        _lyricsState = state;
        OnPropertyChanged(nameof(Lyrics));
        OnPropertyChanged(nameof(HasLyrics));
        OnPropertyChanged(nameof(IsLyricsLoading));
        OnPropertyChanged(nameof(LyricsSourceText));
        LyricsChanged?.Invoke();
    }

    private void OnMediaOpened(TimeSpan naturalDuration)
    {
        var track = _currentTrack;
        if (track == null)
        {
            return;
        }

        _consecutiveFailures = 0;
        if (naturalDuration > TimeSpan.Zero)
        {
            _duration = naturalDuration;
            RaiseDurationChanged();
            if (Math.Abs(track.DurationMs - naturalDuration.TotalMilliseconds) > 500)
            {
                track.DurationMs = naturalDuration.TotalMilliseconds;
                _library.UpdateTrack(track);
                var (coverBytes, coverMime) = CoverLoader.ReadBytes(track.CoverPath);
                _reporter.UpdateNowPlaying(track, coverBytes, coverMime);
            }
        }

        _ = _audio.UpdateSmtcMetadataAsync(track.DisplayTitle, track.DisplayArtist, track.DisplayAlbum, _duration, track.CoverPath);
        _audio.UpdateSmtcTimeline(TimeSpan.Zero, _duration);
        _lastSmtcTimelineUpdate = DateTime.UtcNow;
        UpdateSnapshot();
    }

    private void OnAudioStateChanged(MediaPlaybackState state)
    {
        if (state is (MediaPlaybackState.Playing or MediaPlaybackState.Paused))
        {
            var playing = state == MediaPlaybackState.Playing;
            if (_isPlaying != playing)
            {
                _isPlaying = playing;
                OnPropertyChanged(nameof(IsPlaying));
            }

            _reporter.UpdatePlaybackState(playing);
        }

        UpdateSnapshot();
    }

    private void OnPlaybackEnded()
    {
        var track = _currentTrack;
        if (track == null)
        {
            return;
        }

        if (_mode == PlayMode.RepeatOne)
        {
            Seek(TimeSpan.Zero);
            Play();
            return;
        }

        var nextId = _queue.MoveNext(_stats.GetWeight);
        if (nextId == null)
        {
            // 顺序播放到末尾：停在最后一首的结尾
            _ended = true;
            _isPlaying = false;
            OnPropertyChanged(nameof(IsPlaying));
            SetPosition(_duration);
            _reporter.UpdatePlaybackState(false);
            UpdateSnapshot();
            return;
        }

        if (nextId == track.Id)
        {
            Seek(TimeSpan.Zero);
            Play();
            return;
        }

        var next = _library.GetById(nextId);
        if (next == null)
        {
            _queue.SyncTracks(_library.Tracks.Select(t => t.Id));
            next = _library.GetById(_queue.MoveNext(_stats.GetWeight));
            if (next == null)
            {
                return;
            }
        }

        StartTrack(next, autoPlay: true, countPlay: true);
    }

    private void OnAudioFailed(string message)
    {
        Log.Warn($"音频播放失败：{message}");
        ToastRequested?.Invoke($"播放失败：{message}");

        _isPlaying = false;
        OnPropertyChanged(nameof(IsPlaying));
        _reporter.UpdatePlaybackState(false);

        if (_consecutiveFailures >= 3)
        {
            return;
        }

        _consecutiveFailures++;
        var nextId = _queue.MoveNext(_stats.GetWeight);
        if (nextId == null || nextId == _currentTrack?.Id)
        {
            return;
        }

        var next = _library.GetById(nextId);
        if (next != null)
        {
            StartTrack(next, autoPlay: true, countPlay: false);
        }
    }

    private void OnTick()
    {
        if (_currentTrack == null)
        {
            return;
        }

        var pos = _audio.Position;
        if (pos < TimeSpan.Zero)
        {
            pos = TimeSpan.Zero;
        }

        if (pos != _position)
        {
            SetPosition(pos);
        }

        var now = DateTime.UtcNow;
        if (_isPlaying && (now - _lastSmtcTimelineUpdate).TotalMilliseconds >= 1000)
        {
            _lastSmtcTimelineUpdate = now;
            _audio.UpdateSmtcTimeline(pos);
        }

        UpdateSnapshot();
    }

    private void RaiseDurationChanged()
    {
        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(DurationSeconds));
        OnPropertyChanged(nameof(DurationText));
    }

    private void SetPosition(TimeSpan value)
    {
        if (_position == value)
        {
            return;
        }

        _position = value;
        OnPropertyChanged(nameof(Position));
        OnPropertyChanged(nameof(PositionSeconds));
        OnPropertyChanged(nameof(PositionText));
        PositionChanged?.Invoke();
    }

    private PlaybackSnapshot GetPlaybackSnapshot()
    {
        lock (_snapshotGate)
        {
            return _snapshot;
        }
    }

    private void UpdateSnapshot()
    {
        lock (_snapshotGate)
        {
            _snapshot = new PlaybackSnapshot(_position < TimeSpan.Zero ? TimeSpan.Zero : _position, _isPlaying);
        }
    }

    private void OnLibraryChanged()
    {
        _queue.SyncTracks(_library.Tracks.Select(t => t.Id));
    }

    private void OnSettingsChanged()
    {
        var settings = _settings.Settings;
        ApplyClassLinkSettings();
        _reporter.SetLyricOffset(settings.LyricOffsetMs);

        // 在线歌词开关 / 来源顺序 / 各来源启用状态变化后，重新解析当前曲目的歌词（手动选择的曲目仍优先使用手选来源）。
        var routing = BuildLyricsRouting(settings.Lyrics);
        var routingChanged = routing != _lyricsRouting;
        _lyricsRouting = routing;
        if (routingChanged && _currentTrack != null)
        {
            _ = ReloadLyricsAsync();
        }

        if (Math.Abs(_volume - settings.Volume) > 0.01)
        {
            _volume = Math.Clamp(settings.Volume, 0, 100);
            _audio.Volume = _volume;
            OnPropertyChanged(nameof(Volume));
        }

        var mode = PlayModeExtensions.ParseOrDefault(settings.PlayMode);
        if (mode != _mode)
        {
            _mode = mode;
            _queue.SetMode(mode, _stats.GetWeight);
            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(ModeDisplayName));
            OnPropertyChanged(nameof(ModeDescription));
        }

        SettingsApplied?.Invoke();
    }

    private static string BuildLyricsRouting(LyricsSettings lyrics) => string.Join(
        "|",
        lyrics.OnlineEnabled,
        string.Join(",", lyrics.ProviderOrder ?? []),
        lyrics.QqMusicEnabled,
        lyrics.KugouEnabled,
        lyrics.NeteaseEnabled);

    private void ApplyClassLinkSettings()
    {
        var cl = _settings.Settings.ClassLink;
        var config = (cl.Enabled, cl.Host, cl.Port, cl.Token);
        if (_initializedClassLink && _appliedClassLink == config)
        {
            return;
        }

        _initializedClassLink = true;
        _appliedClassLink = config;
        _reporter.Configure(cl.Enabled, cl.Host, cl.Port, cl.Token);
    }

    private static void Dispatch(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _lyricsCts?.Cancel();
        _lyricsCts?.Dispose();
        _audio.Dispose();
        try
        {
            _reporter.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(1.5));
        }
        catch
        {
            // ignore
        }
    }
}
