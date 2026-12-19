using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Providers;

/// <summary>一次在线歌词查询所需的曲目信息。</summary>
public sealed record LyricsQuery(string Title, string Artist, string Album, TimeSpan Duration);

/// <summary>在线来源返回的匹配结果（已通过候选打分筛选）。</summary>
public sealed record LyricsFetchResult(LyricsPayload Payload, int Score, string MatchedTitle, string MatchedArtist);

public interface ILyricsProvider
{
    /// <summary>与设置中的 ProviderOrder 对应的稳定标识：qqmusic / kugou / netease。</summary>
    string Id { get; }

    string DisplayName { get; }

    /// <summary>搜索候选并下载最佳匹配的歌词载荷；未找到合格结果时返回 null。</summary>
    Task<LyricsFetchResult?> FetchAsync(LyricsQuery query, CancellationToken cancellationToken);
}
