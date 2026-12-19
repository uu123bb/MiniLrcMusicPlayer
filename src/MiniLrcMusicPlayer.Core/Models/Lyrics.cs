namespace MiniLrcMusicPlayer.Core.Models;

public enum LyricsFormat
{
    Unknown,
    Lrc,
    Qrc,
    Krc,
}

public enum LyricsSyncMode
{
    Unsynced,
    Line,
    Word,
}

/// <summary>歌词最终来源，决定界面上的来源标签以及 ClassLink 的 source 字段。</summary>
public enum LyricsSourceKind
{
    EmbeddedTag,
    LocalFile,
    Netease,
    QqMusic,
    Kugou,
}

public static class LyricsSourceKindExtensions
{
    public static string ClassLinkName(this LyricsSourceKind kind) => kind switch
    {
        LyricsSourceKind.EmbeddedTag => "embedded",
        LyricsSourceKind.LocalFile => "lrcfile",
        LyricsSourceKind.Netease => "netease",
        LyricsSourceKind.QqMusic => "qqmusic",
        LyricsSourceKind.Kugou => "kugou",
        _ => "unknown",
    };

    public static string DisplayName(this LyricsSourceKind kind) => kind switch
    {
        LyricsSourceKind.EmbeddedTag => "音频内嵌标签",
        LyricsSourceKind.LocalFile => "同名歌词文件",
        LyricsSourceKind.Netease => "网易云音乐",
        LyricsSourceKind.QqMusic => "QQ 音乐",
        LyricsSourceKind.Kugou => "酷狗音乐",
        _ => "未知来源",
    };
}

public static class LyricsFormatExtensions
{
    public static string ShortName(this LyricsFormat format) => format switch
    {
        LyricsFormat.Lrc => "LRC",
        LyricsFormat.Qrc => "QRC",
        LyricsFormat.Krc => "KRC",
        _ => "未知",
    };

    public static string ClassLinkName(this LyricsFormat format) => format switch
    {
        LyricsFormat.Lrc => "lrc",
        LyricsFormat.Qrc => "qrc",
        LyricsFormat.Krc => "krc",
        _ => "unknown",
    };
}

/// <summary>逐字时间戳（或整行时间戳，此时整行作为一个 word）。</summary>
public sealed record LyricWord(TimeSpan StartTime, TimeSpan EndTime, string Text);

/// <summary>振假名（Ruby）片段：锚定在所属行 <see cref="LyricLine.Text"/> 的 UTF-16 区间上。</summary>
public sealed record LyricRubySpan(int BaseStart, int BaseLength, string Reading);

public sealed record LyricLine(
    TimeSpan StartTime,
    TimeSpan EndTime,
    string Text,
    IReadOnlyList<LyricWord> Words,
    string? Translation = null,
    string? Romanization = null,
    bool IsBackground = false,
    bool IsDuet = false,
    IReadOnlyList<LyricRubySpan>? RubySpans = null)
{
    public bool HasWords => Words.Count > 0;

    public bool HasRuby => RubySpans is { Count: > 0 };

    /// <summary>该行是否应按日文字体（Noto Sans JP）渲染：含假名或带注音。</summary>
    public bool IsJapanese => LyricsLanguage.IsJapanese(Text) || HasRuby;
}

public sealed record LyricsDocument(
    IReadOnlyList<LyricLine> Lines,
    LyricsSyncMode SyncMode,
    LyricsFormat Format,
    LyricsSourceKind Source,
    string? ProviderItemId = null)
{
    public string SourceDisplayName => Source.DisplayName();
}

/// <summary>歌词源返回的原始载荷；缓存也以该结构落盘。</summary>
public sealed record LyricsPayload(
    LyricsFormat Format,
    string Content,
    string? TranslationContent = null,
    string? RomanizationContent = null,
    string? ProviderItemId = null);

/// <summary>播放器向界面暴露的歌词状态：加载中 / 有歌词 / 无歌词。</summary>
public sealed record LyricsState(bool IsLoading, LyricsDocument? Document)
{
    public static readonly LyricsState None = new(false, null);
    public static readonly LyricsState Loading = new(true, null);

    public bool HasLyrics => !IsLoading && Document is { Lines.Count: > 0 };
}
