namespace MiniLrcMusicPlayer.Core.Models;

public enum LyricsOptionKind
{
    Auto,
    Embedded,
    LocalFile,
    CustomFile,
    Online,
}

/// <summary>
/// 「选择歌词」列表中的一项：自动、本地来源（内嵌标签 / 同名文件 / 指定文件）或某个在线候选。
/// <see cref="Key"/> 为写回 <see cref="Track.LyricSelection"/> 的值（自动为 null）；
/// <see cref="Payload"/> 仅在线候选携带，用于保存到本地歌词缓存。
/// </summary>
public sealed record LyricsOption(
    LyricsOptionKind Kind,
    string? Key,
    string Title,
    string SourceLabel,
    string Detail,
    LyricsPayload? Payload = null,
    LyricsSourceKind SourceKind = LyricsSourceKind.EmbeddedTag,
    string? ProviderId = null,
    int Score = 0)
{
    public static LyricsOption Auto { get; } = new(
        LyricsOptionKind.Auto,
        null,
        "自动选择",
        "自动",
        "按优先级依次尝试：音频内嵌标签 → 同名歌词文件 → 在线来源");
}
