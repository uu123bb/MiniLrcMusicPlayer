using System.Globalization;
using System.Windows.Data;
using MiniLrcMusicPlayer.Services;

namespace MiniLrcMusicPlayer.Converters;

/// <summary>封面路径 → BitmapImage（带缓存），路径为空或文件不存在时返回 null（界面露出占位图）。</summary>
public sealed class PathToImageConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        CoverLoader.Load(value as string);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>把 TimeSpan 或毫秒数格式化为 mm:ss（超过 1 小时为 h:mm:ss）。</summary>
public sealed class TimeToTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value switch
        {
            TimeSpan time => Format(time),
            double ms => Format(TimeSpan.FromMilliseconds(ms)),
            float ms => Format(TimeSpan.FromMilliseconds(ms)),
            long ms => Format(TimeSpan.FromMilliseconds(ms)),
            int ms => Format(TimeSpan.FromMilliseconds(ms)),
            _ => "00:00",
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;

    public static string Format(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
        {
            time = TimeSpan.Zero;
        }

        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes:00}:{time.Seconds:00}";
    }
}

/// <summary>布尔取反。</summary>
public sealed class InverseBooleanConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool b ? !b : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool b ? !b : value;
}
