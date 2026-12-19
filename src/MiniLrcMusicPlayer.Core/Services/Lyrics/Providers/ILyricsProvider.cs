using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics.Providers;

/// <summary>一次在线歌词查询所需的曲目信息。</summary>
public sealed record LyricsQuery(string Title, string Artist, string Album, TimeSpan Duration);

/// <summary>在线来源返回的匹配结果（已通过候选打分筛选）。</summary>
public sealed record LyricsFetchResult(LyricsPayload Payload, int Score, string MatchedTitle, string MatchedArtist);

/// <summary>在线来源的一个候选歌词：曲目信息 + 匹配分 + 已下载的歌词载荷。</summary>
public sealed record LyricsCandidate(
    string ProviderId,
    string Title,
    string Artist,
    string Album,
    TimeSpan Duration,
    int Score,
    LyricsPayload Payload);

public interface ILyricsProvider
{
    /// <summary>与设置中的 ProviderOrder 对应的稳定标识：qqmusic / kugou / netease。</summary>
    string Id { get; }

    string DisplayName { get; }

    /// <summary>搜索候选并下载最佳匹配的歌词载荷；未找到合格结果时返回 null。</summary>
    Task<LyricsFetchResult?> FetchAsync(LyricsQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// 搜索并下载最多 <paramref name="maxCount"/> 个可用候选歌词（按匹配度降序）。
    /// 默认实现回退到 <see cref="FetchAsync"/> 的单条结果，便于测试替身与简单来源接入。
    /// </summary>
    async Task<IReadOnlyList<LyricsCandidate>> FetchCandidatesAsync(
        LyricsQuery query,
        int maxCount,
        CancellationToken cancellationToken)
    {
        if (maxCount <= 0)
        {
            return [];
        }

        var result = await FetchAsync(query, cancellationToken).ConfigureAwait(false);
        if (result == null)
        {
            return [];
        }

        return
        [
            new LyricsCandidate(Id, result.MatchedTitle, result.MatchedArtist, string.Empty, TimeSpan.Zero, result.Score, result.Payload),
        ];
    }
}
