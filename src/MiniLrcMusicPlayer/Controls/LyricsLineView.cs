using System.Globalization;
using System.Windows;
using System.Windows.Media;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Services;

namespace MiniLrcMusicPlayer.Controls;

/// <summary>
/// 单行歌词渲染控件：支持逐字/整行文本、振假名（Ruby，注音绘制在基字符上方）、翻译与罗马音；
/// 根据行内容自动选择字体——日文行（含假名或带注音）使用 Noto Sans JP，其余使用 Noto Sans SC。
/// 文字按可用宽度自动换行，Ruby 片段作为整体不拆分。
/// </summary>
public sealed class LyricsLineView : FrameworkElement
{
    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(
        nameof(Line), typeof(LyricLine), typeof(LyricsLineView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnVisualPropertyChanged));

    public static readonly DependencyProperty BaseFontSizeProperty = DependencyProperty.Register(
        nameof(BaseFontSize), typeof(double), typeof(LyricsLineView),
        new FrameworkPropertyMetadata(20.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnVisualPropertyChanged));

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(LyricsLineView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnVisualPropertyChanged));

    public static readonly DependencyProperty ShowRubyProperty = DependencyProperty.Register(
        nameof(ShowRuby), typeof(bool), typeof(LyricsLineView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnVisualPropertyChanged));

    public static readonly DependencyProperty ShowTranslationProperty = DependencyProperty.Register(
        nameof(ShowTranslation), typeof(bool), typeof(LyricsLineView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnVisualPropertyChanged));

    public static readonly DependencyProperty ShowRomanizationProperty = DependencyProperty.Register(
        nameof(ShowRomanization), typeof(bool), typeof(LyricsLineView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnVisualPropertyChanged));

    public static readonly DependencyProperty TextAlignmentProperty = DependencyProperty.Register(
        nameof(TextAlignment), typeof(TextAlignment), typeof(LyricsLineView),
        new FrameworkPropertyMetadata(TextAlignment.Center, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualPropertyChanged));

    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(
        nameof(Foreground), typeof(Brush), typeof(LyricsLineView),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnVisualPropertyChanged));

    public static readonly DependencyProperty SecondaryBrushProperty = DependencyProperty.Register(
        nameof(SecondaryBrush), typeof(Brush), typeof(LyricsLineView),
        new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnVisualPropertyChanged));

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((LyricsLineView)d).InvalidateLayout();

    public LyricLine? Line
    {
        get => (LyricLine?)GetValue(LineProperty);
        set => SetValue(LineProperty, value);
    }

    public double BaseFontSize
    {
        get => (double)GetValue(BaseFontSizeProperty);
        set => SetValue(BaseFontSizeProperty, value);
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public bool ShowRuby
    {
        get => (bool)GetValue(ShowRubyProperty);
        set => SetValue(ShowRubyProperty, value);
    }

    public bool ShowTranslation
    {
        get => (bool)GetValue(ShowTranslationProperty);
        set => SetValue(ShowTranslationProperty, value);
    }

    public bool ShowRomanization
    {
        get => (bool)GetValue(ShowRomanizationProperty);
        set => SetValue(ShowRomanizationProperty, value);
    }

    public TextAlignment TextAlignment
    {
        get => (TextAlignment)GetValue(TextAlignmentProperty);
        set => SetValue(TextAlignmentProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public Brush SecondaryBrush
    {
        get => (Brush)GetValue(SecondaryBrushProperty);
        set => SetValue(SecondaryBrushProperty, value);
    }

    // ------------------------------------------------------------------ 布局缓存

    private sealed class Cluster
    {
        public double X;
        public double Width;
        public FormattedText Base = null!;
        public FormattedText? Ruby;
        public double RubyHeight;
    }

    private sealed class Row
    {
        public readonly List<Cluster> Clusters = [];
        public double Width;
        public double Height;
        public double Top;
        public double RubyAreaHeight;
        public double BaseHeight;
    }

    private sealed class Layout
    {
        public readonly List<Row> Rows = [];
        public FormattedText? Translation;
        public FormattedText? Romanization;
        public double TranslationTop;
        public double RomanizationTop;
        public double TextBoxWidth;
        public double TotalWidth;
        public double TotalHeight;
    }

    private Layout? _layout;
    private double _layoutWidth = -1;

    private void InvalidateLayout()
    {
        _layout = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = availableSize.Width;
        if (double.IsInfinity(width) || double.IsNaN(width) || width <= 0)
        {
            width = 640;
        }

        EnsureLayout(width);
        if (_layout == null)
        {
            return new Size(0, 0);
        }

        return new Size(Math.Min(width, Math.Max(1, _layout.TotalWidth)), _layout.TotalHeight);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (_layout == null)
        {
            return;
        }

        var width = ActualWidth;
        if (width <= 0)
        {
            return;
        }

        foreach (var row in _layout.Rows)
        {
            var rowX = AlignmentOffset(row.Width, width);
            foreach (var cluster in row.Clusters)
            {
                var x = rowX + cluster.X;
                var baseX = x + (cluster.Width - cluster.Base.WidthIncludingTrailingWhitespace) / 2;
                var baseY = row.Top + row.RubyAreaHeight + (row.BaseHeight - cluster.Base.Height) / 2;
                if (cluster.Ruby != null)
                {
                    var rubyX = x + (cluster.Width - cluster.Ruby.WidthIncludingTrailingWhitespace) / 2;
                    var rubyY = row.Top + (row.RubyAreaHeight - cluster.Ruby.Height);
                    drawingContext.DrawText(cluster.Ruby, new Point(rubyX, rubyY));
                }

                drawingContext.DrawText(cluster.Base, new Point(baseX, baseY));
            }
        }

        if (_layout.Translation != null)
        {
            var boxX = AlignmentOffset(_layout.TextBoxWidth, width);
            drawingContext.DrawText(_layout.Translation, new Point(boxX, _layout.TranslationTop));
        }

        if (_layout.Romanization != null)
        {
            var boxX = AlignmentOffset(_layout.TextBoxWidth, width);
            drawingContext.DrawText(_layout.Romanization, new Point(boxX, _layout.RomanizationTop));
        }
    }

    private double AlignmentOffset(double contentWidth, double containerWidth)
    {
        return TextAlignment switch
        {
            TextAlignment.Left => 0,
            TextAlignment.Right => Math.Max(0, containerWidth - contentWidth),
            _ => Math.Max(0, (containerWidth - contentWidth) / 2),
        };
    }

    private void EnsureLayout(double maxWidth)
    {
        if (_layout != null && Math.Abs(_layoutWidth - maxWidth) < 0.5)
        {
            return;
        }

        _layoutWidth = maxWidth;
        _layout = BuildLayout(maxWidth);
    }

    private Layout? BuildLayout(double maxWidth)
    {
        var line = Line;
        if (line == null)
        {
            return null;
        }

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var culture = CultureInfo.CurrentUICulture;
        var fontSize = Math.Max(8, BaseFontSize);
        var isJapanese = line.IsJapanese;

        // 日文行使用 Noto Sans JP，其余使用 Noto Sans SC。
        var baseFamily = isJapanese ? FontCatalog.Jp : FontCatalog.Sc;
        var weight = IsActive ? FontWeights.Bold : FontWeights.Normal;
        var baseTypeface = new Typeface(baseFamily, FontStyles.Normal, weight, FontStretches.Normal);
        var rubyTypeface = new Typeface(FontCatalog.Jp, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        var baseBrush = Foreground;
        var secondaryBrush = SecondaryBrush;
        var rubySize = Math.Max(8, fontSize * 0.5);
        var text = line.Text ?? string.Empty;

        var rubyByStart = new Dictionary<int, LyricRubySpan>();
        if (ShowRuby && line.RubySpans is { Count: > 0 })
        {
            foreach (var span in line.RubySpans)
            {
                if (span.BaseStart >= 0 && span.BaseLength > 0 && span.BaseStart + span.BaseLength <= text.Length)
                {
                    rubyByStart[span.BaseStart] = span;
                }
            }
        }

        var layout = new Layout();
        var currentRow = new Row();

        void FlushRow()
        {
            if (currentRow.Clusters.Count == 0)
            {
                return;
            }

            currentRow.RubyAreaHeight = currentRow.Clusters.Max(c => c.RubyHeight);
            currentRow.BaseHeight = currentRow.Clusters.Max(c => c.Base.Height);
            currentRow.Height = currentRow.RubyAreaHeight + currentRow.BaseHeight;
            layout.Rows.Add(currentRow);
            currentRow = new Row();
        }

        var index = 0;
        while (index < text.Length)
        {
            string baseText;
            string? rubyText = null;
            if (rubyByStart.TryGetValue(index, out var span))
            {
                baseText = text.Substring(index, span.BaseLength);
                rubyText = span.Reading;
                index += span.BaseLength;
            }
            else
            {
                var start = index;
                index++;
                while (index < text.Length && !rubyByStart.ContainsKey(index))
                {
                    index++;
                }

                baseText = text[start..index];
            }

            var baseFt = new FormattedText(baseText, culture, FlowDirection.LeftToRight, baseTypeface, fontSize, baseBrush, pixelsPerDip);
            FormattedText? rubyFt = null;
            var rubyHeight = 0.0;
            if (!string.IsNullOrEmpty(rubyText))
            {
                rubyFt = new FormattedText(rubyText, culture, FlowDirection.LeftToRight, rubyTypeface, rubySize, secondaryBrush, pixelsPerDip);
                rubyHeight = rubyFt.Height * 0.92;
            }

            var clusterWidth = Math.Max(baseFt.WidthIncludingTrailingWhitespace, rubyFt?.WidthIncludingTrailingWhitespace ?? 0);
            var cluster = new Cluster
            {
                Base = baseFt,
                Ruby = rubyFt,
                RubyHeight = rubyHeight,
                Width = clusterWidth,
            };

            if (currentRow.Clusters.Count > 0 && currentRow.Width + clusterWidth > maxWidth)
            {
                FlushRow();
            }

            cluster.X = currentRow.Width;
            currentRow.Width += clusterWidth;
            currentRow.Clusters.Add(cluster);
        }

        FlushRow();

        // 翻译与罗马音
        var textBoxWidth = Math.Min(maxWidth, 720);
        layout.TextBoxWidth = textBoxWidth;
        layout.TotalWidth = layout.Rows.Count > 0 ? layout.Rows.Max(r => r.Width) : 0;

        var y = 0.0;
        foreach (var row in layout.Rows)
        {
            row.Top = y;
            y += row.Height;
        }

        var alignment = TextAlignment;
        var subSize = Math.Max(10, fontSize * 0.6);

        if (ShowTranslation && !string.IsNullOrWhiteSpace(line.Translation))
        {
            layout.TranslationTop = y + fontSize * 0.28;
            layout.Translation = new FormattedText(
                line.Translation.Trim(), culture, FlowDirection.LeftToRight,
                new Typeface(FontCatalog.Sc, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                subSize, secondaryBrush, pixelsPerDip)
            {
                MaxTextWidth = textBoxWidth,
                TextAlignment = alignment,
            };
            y = layout.TranslationTop + layout.Translation.Height;
            layout.TotalWidth = Math.Max(layout.TotalWidth, textBoxWidth);
        }

        if (ShowRomanization && !string.IsNullOrWhiteSpace(line.Romanization))
        {
            layout.RomanizationTop = y + (layout.Translation != null ? 1 : fontSize * 0.22);
            layout.Romanization = new FormattedText(
                line.Romanization.Trim(), culture, FlowDirection.LeftToRight,
                new Typeface(baseFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                Math.Max(9, subSize * 0.86), secondaryBrush, pixelsPerDip)
            {
                MaxTextWidth = textBoxWidth,
                TextAlignment = alignment,
            };
            y = layout.RomanizationTop + layout.Romanization.Height;
            layout.TotalWidth = Math.Max(layout.TotalWidth, textBoxWidth);
        }

        layout.TotalHeight = Math.Max(1, y);
        return layout;
    }
}
