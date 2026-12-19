using System.Windows.Media;

namespace MiniLrcMusicPlayer.Services;

/// <summary>
/// 加载随应用分发的 Noto Sans SC / Noto Sans JP 字体（OTF 作为程序集资源嵌入，不依赖系统安装，
/// 单文件发布与文件夹发布都能通过 pack URI 读取，无需在磁盘上保留字体文件）。
/// </summary>
public static class FontCatalog
{
    public static FontFamily Sc { get; private set; } = new("Microsoft YaHei UI");

    public static FontFamily Jp { get; private set; } = new("Yu Gothic UI");

    public static bool Loaded { get; private set; }

    public static void Initialize()
    {
        try
        {
            var baseUri = new Uri("pack://application:,,,/");
            var sc = new FontFamily(baseUri, "./Assets/Fonts/#Noto Sans SC");
            var jp = new FontFamily(baseUri, "./Assets/Fonts/#Noto Sans JP");
            var hasSc = HasTypeface(sc);
            var hasJp = HasTypeface(jp);
            Loaded = hasSc && hasJp;
            if (hasSc)
            {
                Sc = sc;
            }

            if (hasJp)
            {
                Jp = jp;
            }

            Log.Info($"字体加载完成：SC={hasSc} JP={hasJp} Loaded={Loaded}");
            if (!Loaded)
            {
                Log.Warn("部分内嵌字体未加载，相应文字回退到系统字体");
            }
        }
        catch (Exception ex)
        {
            Log.Error("字体加载失败，回退到系统中文字体", ex);
        }
    }

    private static bool HasTypeface(FontFamily family)
    {
        try
        {
            var count = 0;
            foreach (var _ in family.GetTypefaces())
            {
                count++;
            }

            return count > 0;
        }
        catch
        {
            return false;
        }
    }
}
