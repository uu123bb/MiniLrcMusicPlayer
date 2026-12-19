namespace MiniLrcMusicPlayer.Core.Models;

/// <summary>播放列表。曲目只保存 Id 引用，避免与音乐库数据重复。</summary>
public sealed class Playlist
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "新建播放列表";
    public List<string> TrackIds { get; set; } = [];
    public PlaylistCover Cover { get; set; } = new();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
}

public enum PlaylistCoverMode
{
    /// <summary>没有自定义封面，界面显示默认渐变占位图。</summary>
    None,

    /// <summary>使用播放列表中某一首曲目的封面。</summary>
    Track,

    /// <summary>使用用户选择的图片。</summary>
    Custom,
}

public sealed class PlaylistCover
{
    public PlaylistCoverMode Mode { get; set; } = PlaylistCoverMode.None;

    /// <summary>Mode = Track 时引用的曲目 Id。</summary>
    public string? TrackId { get; set; }

    /// <summary>Mode = Custom 时复制到应用数据目录的图片绝对路径。</summary>
    public string? ImagePath { get; set; }

    public PlaylistCover Clone() => new()
    {
        Mode = Mode,
        TrackId = TrackId,
        ImagePath = ImagePath,
    };
}
