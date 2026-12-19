namespace MiniLrcMusicPlayer.Core.Models;

/// <summary>应用设置，持久化到 %LocalAppData%\MiniLrcMusicPlayer\settings.json。</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "System"; // System / Dark / Light
    public string PlayMode { get; set; } = nameof(Models.PlayMode.Loop);
    public double Volume { get; set; } = 80;
    public bool ShowRuby { get; set; } = true;
    public long LyricOffsetMs { get; set; }
    public string? LastTrackId { get; set; }

    /// <summary>启动时自动检测 GitHub Latest Release 是否有新版本。</summary>
    public bool AutoCheckUpdates { get; set; } = true;

    public LyricsSettings Lyrics { get; set; } = new();
    public ClassLinkSettings ClassLink { get; set; } = new();
    public MiniWindowSettings MiniWindow { get; set; } = new();
    public WindowPlacement MainWindow { get; set; } = new();
}

public sealed class LyricsSettings
{
    /// <summary>是否启用在线歌词搜索（内嵌标签与同名 LRC 永远优先）。</summary>
    public bool OnlineEnabled { get; set; } = true;

    /// <summary>在线来源顺序：qqmusic / kugou / netease。</summary>
    public List<string> ProviderOrder { get; set; } = ["qqmusic", "kugou", "netease"];

    public bool QqMusicEnabled { get; set; } = true;
    public bool KugouEnabled { get; set; } = true;
    public bool NeteaseEnabled { get; set; } = true;
}

public sealed class ClassLinkSettings
{
    public bool Enabled { get; set; }
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 38973;
    public string Token { get; set; } = string.Empty;
}

public sealed class MiniWindowSettings
{
    public double Left { get; set; } = 120;
    public double Top { get; set; } = 120;
    public double Width { get; set; } = 440;
    public double Height { get; set; } = 208;
    public bool Topmost { get; set; } = true;
}

public sealed class WindowPlacement
{
    public double Left { get; set; } = 80;
    public double Top { get; set; } = 60;
    public double Width { get; set; } = 1200;
    public double Height { get; set; } = 780;
    public bool IsMaximized { get; set; }
}
