using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Controls;

/// <summary>
/// 可滚动歌词列表：当前行高亮放大，其余行半透明缩小；行切换时平滑滚动到视图中央。
/// 每一行由 <see cref="LyricsLineView"/> 渲染（Ruby 注音、翻译、罗马音与 SC/JP 字体切换）。
/// </summary>
public partial class LyricsView : UserControl
{
    private const double InactiveOpacity = 0.42;
    private const double InactiveScale = 0.93;

    private readonly List<LyricsLineView> _views = [];
    private LyricsDocument? _document;
    private int _activeIndex = -1;
    private TimeSpan _lastPosition;

    private double _fontSize = 22;
    private bool _showRuby = true;
    private bool _showTranslation = true;
    private bool _showRomanization = true;
    private Brush _primaryBrush = Brushes.White;
    private Brush _secondaryBrush = Brushes.LightGray;

    public static readonly DependencyProperty AnimatedOffsetProperty = DependencyProperty.Register(
        nameof(AnimatedOffset), typeof(double), typeof(LyricsView),
        new PropertyMetadata(0.0, (d, e) => ((LyricsView)d).Scroller.ScrollToVerticalOffset((double)e.NewValue)));

    public double AnimatedOffset
    {
        get => (double)GetValue(AnimatedOffsetProperty);
        set => SetValue(AnimatedOffsetProperty, value);
    }

    public double BaseFontSize => _fontSize;

    public LyricsView()
    {
        InitializeComponent();
        ApplyBrushes();
        Loaded += (_, _) =>
        {
            if (_document != null)
            {
                ScheduleRefreshAfterLayout();
            }
        };
    }

    /// <summary>重新从应用资源读取主题画刷（主题切换后调用）。</summary>
    public void RefreshBrushes()
    {
        ApplyBrushes();
        foreach (var view in _views)
        {
            view.Foreground = _primaryBrush;
            view.SecondaryBrush = _secondaryBrush;
        }
    }

    public void Configure(double fontSize, bool showRuby, bool showTranslation, bool showRomanization)
    {
        fontSize = Math.Clamp(fontSize, 14, 40);
        if (Math.Abs(_fontSize - fontSize) < 0.01 &&
            _showRuby == showRuby && _showTranslation == showTranslation && _showRomanization == showRomanization)
        {
            return;
        }

        _fontSize = fontSize;
        _showRuby = showRuby;
        _showTranslation = showTranslation;
        _showRomanization = showRomanization;

        if (_document != null)
        {
            RebuildViews();
            ScheduleRefreshAfterLayout();
        }
    }

    public void SetDocument(LyricsDocument? document)
    {
        _document = document;
        _activeIndex = -1;
        RebuildViews();
        if (document != null)
        {
            ScheduleRefreshAfterLayout();
        }
    }

    public void UpdatePosition(TimeSpan position, double offsetMs = 0)
    {
        _lastPosition = position;
        if (_document == null || _views.Count == 0)
        {
            return;
        }

        var index = FindActiveIndex(position.TotalMilliseconds + offsetMs);
        if (index != _activeIndex)
        {
            ApplyActiveIndex(index, animated: true);
        }
    }

    private void ApplyBrushes()
    {
        _primaryBrush = TryFindResource("TextFillColorPrimaryBrush") as Brush ?? Brushes.White;
        _secondaryBrush = TryFindResource("TextFillColorSecondaryBrush") as Brush ?? Brushes.LightGray;
    }

    private void RebuildViews()
    {
        _views.Clear();
        if (_document == null || _document.Lines.Count == 0)
        {
            LinesHost.ItemsSource = null;
            return;
        }

        var views = new List<LyricsLineView>(_document.Lines.Count);
        foreach (var line in _document.Lines)
        {
            var view = new LyricsLineView
            {
                Line = line,
                BaseFontSize = _fontSize * InactiveScale,
                IsActive = false,
                ShowRuby = _showRuby,
                ShowTranslation = _showTranslation,
                ShowRomanization = _showRomanization,
                Foreground = _primaryBrush,
                SecondaryBrush = _secondaryBrush,
                Opacity = InactiveOpacity,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 7, 0, 7),
            };
            views.Add(view);
        }

        _views.AddRange(views);
        LinesHost.ItemsSource = views;
    }

    private int FindActiveIndex(double positionMs)
    {
        if (_document == null || _document.Lines.Count == 0)
        {
            return -1;
        }

        var lines = _document.Lines;
        var low = 0;
        var high = lines.Count - 1;
        var result = -1;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            if (lines[mid].StartTime.TotalMilliseconds <= positionMs)
            {
                result = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return result;
    }

    private void ScheduleRefreshAfterLayout()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_document == null || _views.Count == 0)
            {
                return;
            }

            var index = FindActiveIndex(_lastPosition.TotalMilliseconds);
            if (index < 0 && _lastPosition <= TimeSpan.Zero)
            {
                // 还未开始播放：把第一行滚动到视图中央附近
                ScrollToOffset(0, animated: false);
                return;
            }

            ApplyActiveIndex(index, animated: false);
        }), DispatcherPriority.Loaded);
    }

    private void ApplyActiveIndex(int index, bool animated)
    {
        if (_activeIndex >= 0 && _activeIndex < _views.Count && _activeIndex != index)
        {
            var old = _views[_activeIndex];
            old.IsActive = false;
            old.BaseFontSize = _fontSize * InactiveScale;
            old.Opacity = InactiveOpacity;
        }

        _activeIndex = index;
        if (index < 0 || index >= _views.Count)
        {
            return;
        }

        var current = _views[index];
        current.IsActive = true;
        current.BaseFontSize = _fontSize;
        current.Opacity = 1.0;
        ScrollToActive(animated);
    }

    private void ScrollToActive(bool animated)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_activeIndex < 0 || _activeIndex >= _views.Count)
            {
                return;
            }

            var view = _views[_activeIndex];
            try
            {
                var top = view.TransformToAncestor(LinesHost).Transform(new Point(0, 0)).Y;
                var target = top + view.ActualHeight / 2 - Scroller.ViewportHeight / 2;
                ScrollToOffset(target, animated);
            }
            catch
            {
                // 视图尚未完成布局时忽略，下次位置变化会再次尝试
            }
        }), DispatcherPriority.Loaded);
    }

    private void ScrollToOffset(double target, bool animated)
    {
        if (Scroller.ScrollableHeight <= 0)
        {
            AnimatedOffset = 0;
            return;
        }

        target = Math.Clamp(target, 0, Scroller.ScrollableHeight);
        var current = AnimatedOffset;
        BeginAnimation(AnimatedOffsetProperty, null);
        if (!animated || Math.Abs(target - current) < 1)
        {
            AnimatedOffset = target;
            Scroller.ScrollToVerticalOffset(target);
            return;
        }

        var animation = new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd,
        };
        BeginAnimation(AnimatedOffsetProperty, animation);
    }
}
