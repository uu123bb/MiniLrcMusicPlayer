using System.IO;
using System.Windows.Media;

namespace MiniLrcMusicPlayer.Services;

/// <summary>加载随应用分发的 Noto Sans SC / Noto Sans JP 字体（OTF 位于 Assets/Fonts，不依赖系统安装）。</summary>
public static class FontCatalog
{
    public static FontFamily Sc { get; private set; } = new("Microsoft YaHei UI");

    public static FontFamily Jp { get; private set; } = new("Yu Gothic UI");

    public static bool Loaded { get; private set; }

    public static void Initialize()
    {
        var fontDirectory = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");
        if (!Directory.Exists(fontDirectory))
        {
            Log.Warn($"字体目录不存在：{fontDirectory}");
            return;
        }

        try
        {
            var baseUri = new Uri(fontDirectory + Path.DirectorySeparatorChar);
            var sc = new FontFamily(baseUri, "./#Noto Sans SC");
            var jp = new FontFamily(baseUri, "./#Noto Sans JP");
            Loaded = HasTypeface(sc) && HasTypeface(jp);
            if (HasTypeface(sc))
            {
                Sc = sc;
            }

            if (HasTypeface(jp))
            {
                Jp = jp;
            }

            Log.Info($"字体加载完成：SC={HasTypeface(Sc)} JP={HasTypeface(Jp)} Loaded={Loaded}");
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
