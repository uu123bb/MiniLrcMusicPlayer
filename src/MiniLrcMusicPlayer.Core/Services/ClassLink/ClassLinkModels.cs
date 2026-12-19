using System.Text.Json.Serialization;

namespace MiniLrcMusicPlayer.Core.Services.ClassLink;

// ClassLink v1 协议（ClassIsland 插件 laoshuikaixue/ClassLink-ClassIsland）：
// 播放器作为客户端把当前曲目、歌词、播放进度与封面推送到 ClassIsland 的本地 HTTP 服务
// （默认 127.0.0.1:38973），所有请求都需要 Authorization: Bearer <令牌>。

public sealed class ClassLinkStateMessage
{
    public int ProtocolVersion { get; set; } = 1;
    public string InstanceId { get; set; } = string.Empty;
    public long StartedAtUnixMs { get; set; }
    public string AppId { get; set; } = string.Empty;
    public string AppName { get; set; } = string.Empty;
    public string ConnectorName { get; set; } = string.Empty;
    public string ConnectorVersion { get; set; } = string.Empty;
    public string AppVersion { get; set; } = string.Empty;
    public long StateRevision { get; set; }
    public long TrackRevision { get; set; }
    public string? TrackKey { get; set; }
    public ClassLinkTrackMessage? Track { get; set; }
    public ClassLinkLyricsMessage Lyrics { get; set; } = new();
    public ClassLinkPlaybackMessage Playback { get; set; } = new();
    public ClassLinkCoverMetadataMessage? Cover { get; set; }
}

public sealed class ClassLinkAnchorMessage
{
    public int ProtocolVersion { get; set; } = 1;
    public string InstanceId { get; set; } = string.Empty;
    public long StartedAtUnixMs { get; set; }
    public long Sequence { get; set; }
    public string? TrackKey { get; set; }
    public ClassLinkPlaybackMessage Playback { get; set; } = new();
}

public sealed class ClassLinkHeartbeatMessage
{
    public int ProtocolVersion { get; set; } = 1;
    public string InstanceId { get; set; } = string.Empty;
    public long StartedAtUnixMs { get; set; }
    public string? TrackKey { get; set; }
}

public sealed class ClassLinkTrackMessage
{
    public string Id { get; set; } = string.Empty;
    public string Source { get; set; } = "local";
    public string Title { get; set; } = string.Empty;
    public IReadOnlyList<ClassLinkArtistMessage> Artists { get; set; } = [];
    public ClassLinkAlbumMessage? Album { get; set; }

    /// <summary>曲目总时长（毫秒）。</summary>
    public long Duration { get; set; }
}

public sealed class ClassLinkArtistMessage
{
    public string Name { get; set; } = string.Empty;
}

public sealed class ClassLinkAlbumMessage
{
    public string Name { get; set; } = string.Empty;
}

public sealed class ClassLinkLyricsMessage
{
    /// <summary>none / loading / ready</summary>
    public string Status { get; set; } = "none";
    public long Revision { get; set; }
    public string? Source { get; set; }
    public string? Format { get; set; }
    public string? Platform { get; set; }
    public IReadOnlyList<ClassLinkLyricLineMessage> Lines { get; set; } = [];
}

public sealed class ClassLinkLyricLineMessage
{
    public IReadOnlyList<ClassLinkLyricWordMessage> Words { get; set; } = [];
    public string TranslatedLyric { get; set; } = string.Empty;
    public string RomanLyric { get; set; } = string.Empty;

    /// <summary>行开始时间（毫秒）。</summary>
    public double StartTime { get; set; }

    /// <summary>行结束时间（毫秒）。</summary>
    public double EndTime { get; set; }

    public bool IsBG { get; set; }
    public bool IsDuet { get; set; }

    [JsonIgnore]
    public string Text => string.Concat(Words.Select(word => word.Word));
}

public sealed class ClassLinkLyricWordMessage
{
    public double StartTime { get; set; }
    public double EndTime { get; set; }
    public string Word { get; set; } = string.Empty;
    public string? RomanWord { get; set; }
    public IReadOnlyList<ClassLinkLyricRubyMessage>? Ruby { get; set; }
}

public sealed class ClassLinkLyricRubyMessage
{
    public double StartTime { get; set; }
    public double EndTime { get; set; }
    public string Word { get; set; } = string.Empty;
}

public sealed class ClassLinkPlaybackMessage
{
    public double PositionMs { get; set; }
    public string State { get; set; } = "paused";
    public double Speed { get; set; } = 1;
    public double LyricOffsetMs { get; set; }
    public long SentAtUnixMs { get; set; }
}

public sealed class ClassLinkCoverMetadataMessage
{
    public long Revision { get; set; }
    public string Hash { get; set; } = string.Empty;
    public string MimeType { get; set; } = "image/jpeg";
}

public sealed class ClassLinkResponseMessage
{
    public string Message { get; set; } = string.Empty;
    public bool? CoverRequired { get; set; }
}
