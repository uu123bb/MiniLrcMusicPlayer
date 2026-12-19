using System.IO;
using MiniLrcMusicPlayer.Services;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace MiniLrcMusicPlayer.Services;

/// <summary>
/// 基于 WinRT <see cref="MediaPlayer"/> 的音频播放服务，同时接入 Windows SMTC
/// （SystemMediaTransportControls）：系统媒体浮层的封面/曲名/歌手/时间轴与硬件媒体键都由它驱动。
/// </summary>
public sealed class AudioPlayerService : IDisposable
{
    private readonly MediaPlayer _player;
    private readonly SystemMediaTransportControls _smtc;
    private bool _disposed;

    public event Action<TimeSpan>? MediaOpened;
    public event Action? PlaybackEnded;
    public event Action<MediaPlaybackState>? StateChanged;
    public event Action<string>? Failed;

    /// <summary>来自系统媒体控制（硬件媒体键 / SMTC 按钮）的下一首、上一首请求。</summary>
    public event Action? NextRequested;
    public event Action? PreviousRequested;

    public AudioPlayerService()
    {
        _player = new MediaPlayer
        {
            AutoPlay = false,
            Volume = 0.8,
        };

        _player.MediaOpened += (_, _) => MediaOpened?.Invoke(_player.PlaybackSession.NaturalDuration);
        _player.MediaEnded += (_, _) => PlaybackEnded?.Invoke();
        _player.MediaFailed += (_, args) => Failed?.Invoke(string.IsNullOrWhiteSpace(args.ErrorMessage) ? args.Error.ToString() : args.ErrorMessage);
        _player.PlaybackSession.PlaybackStateChanged += (_, _) => StateChanged?.Invoke(_player.PlaybackSession.PlaybackState);

        _smtc = _player.SystemMediaTransportControls;
        _smtc.IsEnabled = true;
        _smtc.IsPlayEnabled = true;
        _smtc.IsPauseEnabled = true;
        _smtc.IsNextEnabled = true;
        _smtc.IsPreviousEnabled = true;
        _smtc.IsStopEnabled = false;
        _smtc.IsFastForwardEnabled = false;
        _smtc.IsRewindEnabled = false;
        _smtc.IsRecordEnabled = false;

        // CommandManager 让系统媒体键 / SMTC 按钮自动路由到本应用，并让 Windows 把本应用视为当前媒体会话。
        _player.CommandManager.IsEnabled = true;
        _player.CommandManager.PlayReceived += (_, args) =>
        {
            args.Handled = true;
            SafeInvoke(() => _player.Play());
        };
        _player.CommandManager.PauseReceived += (_, args) =>
        {
            args.Handled = true;
            SafeInvoke(() => _player.Pause());
        };
        _player.CommandManager.NextReceived += (_, args) =>
        {
            args.Handled = true;
            NextRequested?.Invoke();
        };
        _player.CommandManager.PreviousReceived += (_, args) =>
        {
            args.Handled = true;
            PreviousRequested?.Invoke();
        };
    }

    public bool IsPlaying => _player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing;

    public TimeSpan Position
    {
        get
        {
            try
            {
                return _player.PlaybackSession.Position;
            }
            catch
            {
                return TimeSpan.Zero;
            }
        }
        set
        {
            try
            {
                var duration = Duration;
                var clamped = value < TimeSpan.Zero ? TimeSpan.Zero : value;
                if (duration > TimeSpan.Zero && clamped > duration)
                {
                    clamped = duration;
                }

                _player.PlaybackSession.Position = clamped;
            }
            catch (Exception ex)
            {
                Log.Warn("跳转播放位置失败：" + ex.Message);
            }
        }
    }

    public TimeSpan Duration
    {
        get
        {
            try
            {
                return _player.PlaybackSession.NaturalDuration;
            }
            catch
            {
                return TimeSpan.Zero;
            }
        }
    }

    /// <summary>音量 0-100。</summary>
    public double Volume
    {
        get => _player.Volume * 100.0;
        set => _player.Volume = Math.Clamp(value / 100.0, 0.0, 1.0);
    }

    public void Open(string filePath, bool autoPlay)
    {
        _player.AutoPlay = autoPlay;
        _player.Source = MediaSource.CreateFromUri(new Uri(Path.GetFullPath(filePath)));
    }

    public void Play()
    {
        try
        {
            _player.Play();
        }
        catch (Exception ex)
        {
            Log.Warn("播放失败：" + ex.Message);
        }
    }

    public void Pause()
    {
        try
        {
            _player.Pause();
        }
        catch (Exception ex)
        {
            Log.Warn("暂停失败：" + ex.Message);
        }
    }

    /// <summary>更新 SMTC 的曲目信息（封面、曲名、歌手、专辑）与时间轴。</summary>
    public async Task UpdateSmtcMetadataAsync(string title, string artist, string album, TimeSpan duration, string? coverPath)
    {
        try
        {
            // 封面通过内存流提供给 SMTC（file:// URI 在部分系统版本上不会被 DisplayUpdater 接受）。
            RandomAccessStreamReference? thumbnail = null;
            var (coverBytes, _) = CoverLoader.ReadBytes(coverPath);
            if (coverBytes is { Length: > 0 })
            {
                try
                {
                    var stream = new InMemoryRandomAccessStream();
                    using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                    {
                        writer.WriteBytes(coverBytes);
                        await writer.StoreAsync();
                        await writer.FlushAsync();
                        writer.DetachStream();
                    }

                    stream.Seek(0);
                    thumbnail = RandomAccessStreamReference.CreateFromStream(stream);
                }
                catch (Exception ex)
                {
                    Log.Warn("创建 SMTC 封面流失败：" + ex.Message);
                }
            }

            var updater = _smtc.DisplayUpdater;
            updater.Type = MediaPlaybackType.Music;
            updater.MusicProperties.Title = title;
            updater.MusicProperties.Artist = artist;
            updater.MusicProperties.AlbumTitle = album;
            updater.MusicProperties.AlbumArtist = artist;
            updater.Thumbnail = thumbnail;
            updater.Update();
            UpdateSmtcTimeline(TimeSpan.Zero, duration);
        }
        catch (Exception ex)
        {
            Log.Warn("更新 SMTC 元数据失败：" + ex.Message);
        }
    }

    /// <summary>更新 SMTC 时间轴（系统媒体浮层里的进度与时长）。</summary>
    public void UpdateSmtcTimeline(TimeSpan position, TimeSpan? duration = null)
    {
        try
        {
            var total = duration ?? Duration;
            if (total <= TimeSpan.Zero)
            {
                return;
            }

            var pos = position < TimeSpan.Zero ? TimeSpan.Zero : position;
            if (pos > total)
            {
                pos = total;
            }

            _smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
            {
                StartTime = TimeSpan.Zero,
                EndTime = total,
                MinSeekTime = TimeSpan.Zero,
                MaxSeekTime = total,
                Position = pos,
            });
        }
        catch (Exception ex)
        {
            Log.Warn("更新 SMTC 时间轴失败：" + ex.Message);
        }
    }

    /// <summary>清空 SMTC 显示（例如停止播放且没有曲目时）。</summary>
    public void ClearSmtc()
    {
        try
        {
            var updater = _smtc.DisplayUpdater;
            updater.ClearAll();
            updater.Update();
        }
        catch
        {
            // ignore
        }
    }

    private static void SafeInvoke(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Warn("媒体键命令执行失败：" + ex.Message);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _smtc.IsEnabled = false;
        }
        catch
        {
            // ignore
        }

        try
        {
            _player.Dispose();
        }
        catch
        {
            // ignore
        }
    }
}
