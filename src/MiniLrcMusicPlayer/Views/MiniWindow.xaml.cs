using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Services;
using Wpf.Ui.Controls;

namespace MiniLrcMusicPlayer.Views;

/// <summary>
/// 桌面小窗：置顶（可切换）、无边框可拖动 / 缩放；显示封面、曲名、歌手、当前歌词与翻译、进度时间轴。
/// 歌词行使用与主界面相同的 <see cref="Controls.LyricsLineView"/>（日文 Noto Sans JP / 中文 Noto Sans SC / Ruby）。
/// </summary>
public partial class MiniWindow : FluentWindow
{
    private readonly PlaybackService _playback;
    private readonly SettingsService _settings;
    private LyricsDocument? _document;
    private int _activeIndex = -1;
    private bool _isDraggingSlider;
    private bool _updatingSlider;
    private bool _allowClose;

    /// <summary>用户请求从主窗口隐藏小窗（返回主窗口 / 关闭小窗）。</summary>
    public event Action? ReturnToMainRequested;

    public bool AllowClose
    {
        get => _allowClose;
        set => _allowClose = value;
    }

    public MiniWindow(AppServices services)
    {
        _playback = services.Playback;
        _settings = services.Settings;
        InitializeComponent();
        DataContext = _playback;

        var mini = _settings.Settings.MiniWindow;
        Width = Math.Clamp(mini.Width, MinWidth, 900);
        Height = Math.Clamp(mini.Height, MinHeight, 520);
        Left = ClampToVirtualScreen(mini.Left, SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenWidth, Width);
        Top = ClampToVirtualScreen(mini.Top, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenHeight, Height);
        Topmost = mini.Topmost;
        UpdatePinIcon();

        _playback.PropertyChanged += OnPlaybackPropertyChanged;
        _playback.LyricsChanged += OnLyricsChanged;
        _playback.PositionChanged += OnPositionChanged;
        _playback.TrackChanged += OnTrackChanged;
        _playback.SettingsApplied += OnSettingsApplied;

        Loaded += (_, _) => RefreshAll();
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.MediaPlayPause:
                _playback.TogglePlayPause();
                e.Handled = true;
                break;
            case Key.MediaNextTrack:
                _playback.Next();
                e.Handled = true;
                break;
            case Key.MediaPreviousTrack:
                _playback.Previous();
                e.Handled = true;
                break;
            case Key.MediaStop:
                _playback.Pause();
                e.Handled = true;
                break;
        }
    }

    private static double ClampToVirtualScreen(double value, double screenStart, double screenSize, double size)
    {
        var min = screenStart - size + 120;
        var max = screenStart + screenSize - 120;
        if (max < min)
        {
            return screenStart + 40;
        }

        return Math.Clamp(value, min, max);
    }

    public void SavePlacement()
    {
        var left = Left;
        var top = Top;
        var width = Width;
        var height = Height;
        var topmost = Topmost;
        _settings.Update(s =>
        {
            s.MiniWindow.Left = left;
            s.MiniWindow.Top = top;
            s.MiniWindow.Width = width;
            s.MiniWindow.Height = height;
            s.MiniWindow.Topmost = topmost;
        });
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        SavePlacement();
        if (!_allowClose)
        {
            e.Cancel = true;
            ReturnToMainRequested?.Invoke();
        }
    }

    private void RefreshAll()
    {
        UpdatePlayPauseIcon();
        OnLyricsChanged();
        OnPositionChanged();
        DurationLabel.Text = _playback.DurationText;
        PositionText.Text = _playback.PositionText;
    }

    private void OnTrackChanged()
    {
        _activeIndex = -1;
        PositionText.Text = "00:00";
        UpdateTimelineBounds();
        OnLyricsChanged();
    }

    private void OnPlaybackPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlaybackService.IsPlaying))
        {
            UpdatePlayPauseIcon();
        }
        else if (e.PropertyName is nameof(PlaybackService.Duration) or nameof(PlaybackService.DurationSeconds))
        {
            UpdateTimelineBounds();
        }
    }

    private void ApplyLineStyle()
    {
        CurrentLine.BaseFontSize = 15;
        CurrentLine.IsActive = true;
        CurrentLine.ShowRuby = _settings.Settings.ShowRuby;
        CurrentLine.ShowTranslation = true;
        CurrentLine.ShowRomanization = false;
        CurrentLine.TextAlignment = TextAlignment.Left;
    }

    private void OnSettingsApplied()
    {
        ApplyLineStyle();
        if (_document != null)
        {
            UpdateCurrentLine(_playback.Position, force: true);
        }
    }

    private void OnLyricsChanged()
    {
        _document = _playback.Lyrics.Document;
        _activeIndex = -1;
        ApplyLineStyle();

        if (_document is { Lines.Count: > 0 })
        {
            CurrentLine.Visibility = Visibility.Visible;
            LyricsHint.Visibility = Visibility.Collapsed;
            UpdateCurrentLine(_playback.Position, force: true);
        }
        else
        {
            CurrentLine.Line = null;
            CurrentLine.Visibility = Visibility.Collapsed;
            LyricsHint.Visibility = Visibility.Visible;
            LyricsHint.Text = !_playback.HasTrack
                ? "未在播放"
                : _playback.IsLyricsLoading ? "歌词加载中…" : "♪ 暂无歌词";
        }
    }

    private void UpdateCurrentLine(TimeSpan position, bool force = false)
    {
        if (_document == null || _document.Lines.Count == 0)
        {
            return;
        }

        var ms = position.TotalMilliseconds + _settings.Settings.LyricOffsetMs;
        var lines = _document.Lines;
        var low = 0;
        var high = lines.Count - 1;
        var index = 0;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            if (lines[mid].StartTime.TotalMilliseconds <= ms)
            {
                index = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        if (force || index != _activeIndex)
        {
            _activeIndex = index;
            CurrentLine.Line = lines[index];
        }
    }

    private void OnPositionChanged()
    {
        var position = _playback.Position;
        if (!_isDraggingSlider)
        {
            _updatingSlider = true;
            try
            {
                var max = Math.Max(1, _playback.Duration.TotalSeconds);
                if (Math.Abs(ProgressSlider.Maximum - max) > 0.01)
                {
                    ProgressSlider.Maximum = max;
                }

                ProgressSlider.Value = Math.Clamp(position.TotalSeconds, 0, max);
                PositionText.Text = _playback.PositionText;
                DurationLabel.Text = _playback.DurationText;
            }
            finally
            {
                _updatingSlider = false;
            }

            UpdateCurrentLine(position);
        }
    }

    private void UpdateTimelineBounds()
    {
        _updatingSlider = true;
        try
        {
            ProgressSlider.Maximum = Math.Max(1, _playback.Duration.TotalSeconds);
            ProgressSlider.Value = Math.Clamp(_playback.Position.TotalSeconds, 0, ProgressSlider.Maximum);
            DurationLabel.Text = _playback.DurationText;
        }
        finally
        {
            _updatingSlider = false;
        }
    }

    private void UpdatePlayPauseIcon()
    {
        PlayPauseIcon.Symbol = _playback.IsPlaying ? SymbolRegular.Pause24 : SymbolRegular.Play24;
    }

    private void UpdatePinIcon()
    {
        PinIcon.Symbol = Topmost ? SymbolRegular.Pin24 : SymbolRegular.PinOff24;
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            e.Handled = true;
            ReturnToMainRequested?.Invoke();
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch
            {
                // 忽略拖拽期间的鼠标状态异常
            }
        }
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => _playback.Previous();

    private void PlayPause_Click(object sender, RoutedEventArgs e) => _playback.TogglePlayPause();

    private void Next_Click(object sender, RoutedEventArgs e) => _playback.Next();

    private void Topmost_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        UpdatePinIcon();
        SavePlacement();
    }

    private void BackToMain_Click(object sender, RoutedEventArgs e) => ReturnToMainRequested?.Invoke();

    private void ProgressSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingSlider = true;
    }

    private void ProgressSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingSlider)
        {
            return;
        }

        _isDraggingSlider = false;
        _playback.Seek(TimeSpan.FromSeconds(ProgressSlider.Value));
    }

    private void ProgressSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSlider || !_isDraggingSlider)
        {
            return;
        }

        var seconds = ProgressSlider.Value;
        PositionText.Text = seconds >= 3600
            ? $"{(int)(seconds / 3600)}:{((int)seconds % 3600) / 60:00}:{(int)seconds % 60:00}"
            : $"{(int)seconds / 60:00}:{(int)seconds % 60:00}";
    }
}
