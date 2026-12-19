using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Providers;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics;

/// <summary>
/// 歌词解析调度：严格按「音频内嵌标签 → 同名歌词文件 → 在线获取（带本地缓存）」的优先级返回第一份可用歌词。
/// </summary>
public sealed class LyricsService
{
    private readonly LyricsCacheStore _cache;
    private readonly Dictionary<string, ILyricsProvider> _providers;
    private static readonly TimeSpan PerProviderTimeout = TimeSpan.FromSeconds(8);

    public LyricsService(AppPaths paths, IEnumerable<ILyricsProvider>? providers = null)
    {
        _cache = new LyricsCacheStore(paths);
        var list = providers ?? [new QqMusicLyricsProvider(), new KugouLyricsProvider(), new NeteaseLyricsProvider()];
        _providers = list.ToDictionary(provider => provider.Id, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyCollection<ILyricsProvider> Providers => _providers.Values;

    public async Task<LyricsDocument?> ResolveAsync(
        Track track,
        LyricsSettings settings,
        TimeSpan? durationOverride = null,
        CancellationToken cancellationToken = default)
    {
        var duration = durationOverride ?? track.Duration;

        cancellationToken.ThrowIfCancellationRequested();

        // 1) 音频内嵌标签
        var embedded = FromEmbeddedTag(track, duration);
        if (embedded != null)
        {
            return embedded;
        }

        // 2) 同名 LRC / QRC / KRC 文件
        var local = FromLocalFile(track, duration);
        if (local != null)
        {
            return local;
        }

        // 3) 本地缓存（之前在线获取过的结果）
        var cachedPayload = _cache.TryGet(track, out var cachedSource);
        if (cachedPayload != null)
        {
            var cached = LyricsDocumentBuilder.Build(cachedPayload, cachedSource, duration);
            if (cached != null)
            {
                return cached;
            }
        }

        // 4) 在线获取
        if (settings?.OnlineEnabled != true)
        {
            return null;
        }

        var query = new LyricsQuery(track.DisplayTitle, track.Artist, track.Album, duration);
        foreach (var providerId in settings.ProviderOrder)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsProviderEnabled(providerId, settings) || !_providers.TryGetValue(providerId, out var provider))
            {
                continue;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(PerProviderTimeout);
            try
            {
                var result = await provider.FetchAsync(query, timeout.Token).ConfigureAwait(false);
                if (result == null)
                {
                    continue;
                }

                var document = LyricsDocumentBuilder.Build(result.Payload, SourceOf(providerId), duration);
                if (document == null || IsInstrumentalPlaceholder(document))
                {
                    continue;
                }

                _cache.Save(track, result.Payload, SourceOf(providerId));
                return document;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // 单个来源超时，继续尝试下一个来源。
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // 网络错误等，继续尝试下一个来源。
            }
        }

        return null;
    }

    private static LyricsDocument? FromEmbeddedTag(Track track, TimeSpan duration)
    {
        if (string.IsNullOrWhiteSpace(track.EmbeddedLyrics))
        {
            return null;
        }

        var formatName = (track.EmbeddedLyricsFormat ?? "lrc").ToLowerInvariant();
        var content = track.EmbeddedLyrics;
        var format = formatName switch
        {
            "qrc" => LyricsFormat.Qrc,
            "krc" => LyricsFormat.Krc,
            _ => LyricsFormat.Lrc,
        };

        if (format == LyricsFormat.Qrc)
        {
            content = QrcText.DecodePayload(content) ?? content;
        }

        var payload = new LyricsPayload(format, content);
        return LyricsDocumentBuilder.Build(payload, LyricsSourceKind.EmbeddedTag, duration);
    }

    private static LyricsDocument? FromLocalFile(Track track, TimeSpan duration)
    {
        var path = LocalLyricsFile.FindCompanion(track.FilePath);
        if (path == null)
        {
            return null;
        }

        var payload = LocalLyricsFile.Read(path);
        return payload == null ? null : LyricsDocumentBuilder.Build(payload, LyricsSourceKind.LocalFile, duration);
    }

    private static readonly string[] InstrumentalMarkers =
    [
        "纯音乐，请欣赏", "纯音乐,请欣赏", "没有填词的纯音乐", "此歌曲为没有填词的纯音乐", "请您欣赏",
    ];

    /// <summary>各在线来源对纯音乐会返回"纯音乐，请欣赏"之类的占位歌词；拒绝它并继续尝试下一个来源。</summary>
    internal static bool IsInstrumentalPlaceholder(LyricsDocument document) =>
        document.Lines.Any(line => InstrumentalMarkers.Any(marker => line.Text.Contains(marker, StringComparison.OrdinalIgnoreCase)));

    private static bool IsProviderEnabled(string providerId, LyricsSettings settings) => providerId switch
    {
        "qqmusic" => settings.QqMusicEnabled,
        "kugou" => settings.KugouEnabled,
        "netease" => settings.NeteaseEnabled,
        _ => false,
    };

    private static LyricsSourceKind SourceOf(string providerId) => providerId switch
    {
        "qqmusic" => LyricsSourceKind.QqMusic,
        "kugou" => LyricsSourceKind.Kugou,
        "netease" => LyricsSourceKind.Netease,
        _ => LyricsSourceKind.Netease,
    };
}
