using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Providers;

namespace MiniLrcMusicPlayer.Core.Services.Lyrics;

/// <summary>
/// 歌词解析调度：严格按「音频内嵌标签 → 同名歌词文件 → 在线获取（带本地缓存）」的优先级返回第一份可用歌词。
/// 若曲目设置了手动歌词选择（<see cref="Track.LyricSelection"/>），优先按所选来源解析；所选来源失效时回落到自动流程。
/// </summary>
public sealed class LyricsService
{
    private readonly LyricsCacheStore _cache;
    private readonly Dictionary<string, ILyricsProvider> _providers;
    private static readonly TimeSpan PerProviderTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan CandidateSearchTimeout = TimeSpan.FromSeconds(12);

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

        // 0) 手动选择的歌词来源（覆盖默认优先级；选择的在线候选已保存在本地缓存中）
        var manual = ResolveManualSelection(track, duration);
        if (manual != null)
        {
            return manual;
        }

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

        // 3) 本地缓存（之前在线获取过的结果）：作为在线流程中的兜底，若它来自更高优先的来源则先尝试新来源
        var cachedPayload = _cache.TryGet(track, out var cachedSource);
        var cached = cachedPayload == null ? null : LyricsDocumentBuilder.Build(cachedPayload, cachedSource, duration);

        // 4) 在线获取（严格按设置中的来源顺序；轮到缓存对应的来源时直接复用缓存）
        if (settings?.OnlineEnabled == true)
        {
            var query = new LyricsQuery(track.DisplayTitle, track.Artist, track.Album, duration);
            foreach (var providerId in settings.ProviderOrder)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsProviderEnabled(providerId, settings) || !_providers.TryGetValue(providerId, out var provider))
                {
                    continue;
                }

                var source = SourceOf(providerId);
                if (cached != null && source == cachedSource)
                {
                    // 更高优先的来源都没有结果：直接复用该来源的缓存，不重复联网。
                    return cached;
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

                    var document = LyricsDocumentBuilder.Build(result.Payload, source, duration);
                    if (document == null || IsInstrumentalPlaceholder(document))
                    {
                        continue;
                    }

                    _cache.Save(track, result.Payload, source);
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
        }

        // 5) 在线关闭 / 所有在线来源都未命中：回退到本地缓存（离线仍可显示上次获取的结果）
        return cached;
    }

    // ------------------------------------------------------------------ 手动选择歌词

    private LyricsDocument? ResolveManualSelection(Track track, TimeSpan duration)
    {
        var key = LyricsSelectionKey.Normalize(track.LyricSelection);
        if (key == null)
        {
            return null;
        }

        if (key == LyricsSelectionKey.Embedded)
        {
            return FromEmbeddedTag(track, duration);
        }

        if (key == LyricsSelectionKey.LocalFile)
        {
            return FromLocalFile(track, duration);
        }

        if (LyricsSelectionKey.TryGetCustomFile(key, out var filePath))
        {
            var payload = LocalLyricsFile.Read(filePath);
            return payload == null ? null : LyricsDocumentBuilder.Build(payload, LyricsSourceKind.LocalFile, duration);
        }

        if (LyricsSelectionKey.TryGetOnlineProvider(key, out var providerId))
        {
            var source = SourceOf(providerId);
            var payload = _cache.TryGet(track, out var cachedSource, validate: false);
            if (payload != null && cachedSource == source)
            {
                return LyricsDocumentBuilder.Build(payload, source, duration);
            }
        }

        return null;
    }

    /// <summary>
    /// 为「选择歌词」对话框列出本地可选项：自动、音频内嵌标签（若有）、同名歌词文件（若有）、
    /// 当前指定的本地歌词文件（若曾指定）。在线项（候选与当前选中缓存）由对话框另行加载。
    /// </summary>
    public IReadOnlyList<LyricsOption> GetLocalOptions(Track track, TimeSpan? durationOverride = null)
    {
        var duration = durationOverride ?? track.Duration;
        var options = new List<LyricsOption> { LyricsOption.Auto };

        if (!string.IsNullOrWhiteSpace(track.EmbeddedLyrics))
        {
            var document = FromEmbeddedTag(track, duration);
            options.Add(new LyricsOption(
                LyricsOptionKind.Embedded,
                LyricsSelectionKey.Embedded,
                "音频内嵌标签",
                "内嵌标签",
                document == null ? "内嵌歌词无法解析" : $"内嵌歌词 · {DescribeDocument(document)}",
                SourceKind: LyricsSourceKind.EmbeddedTag));
        }

        var localPath = LocalLyricsFile.FindCompanion(track.FilePath);
        if (localPath != null)
        {
            var payload = LocalLyricsFile.Read(localPath);
            var document = payload == null ? null : LyricsDocumentBuilder.Build(payload, LyricsSourceKind.LocalFile, duration);
            var fileName = Path.GetFileName(localPath);
            options.Add(new LyricsOption(
                LyricsOptionKind.LocalFile,
                LyricsSelectionKey.LocalFile,
                $"同名歌词文件：{fileName}",
                "同名歌词文件",
                document == null ? $"{fileName} · 无法解析" : $"{fileName} · {DescribeDocument(document)}",
                SourceKind: LyricsSourceKind.LocalFile));
        }

        if (LyricsSelectionKey.TryGetCustomFile(track.LyricSelection, out var customPath))
        {
            var custom = CreateCustomFileOption(customPath, duration);
            options.Add(custom ?? new LyricsOption(
                LyricsOptionKind.CustomFile,
                LyricsSelectionKey.ForCustomFile(customPath),
                $"本地歌词文件：{Path.GetFileName(customPath)}",
                "本地歌词文件",
                $"无法读取：{customPath}",
                SourceKind: LyricsSourceKind.LocalFile));
        }

        return options;
    }

    /// <summary>当前手动选择的在线歌词（读取选择时保存到缓存中的载荷）；没有或缓存丢失时返回 null。</summary>
    public LyricsOption? GetSelectedOnlineOption(Track track, TimeSpan? durationOverride = null)
    {
        if (!LyricsSelectionKey.TryGetOnlineProvider(track.LyricSelection, out var providerId))
        {
            return null;
        }

        var duration = durationOverride ?? track.Duration;
        var source = SourceOf(providerId);
        var payload = _cache.TryGet(track, out var cachedSource, validate: false);
        if (payload == null || cachedSource != source)
        {
            return null;
        }

        var document = LyricsDocumentBuilder.Build(payload, cachedSource, duration);
        var providerName = _providers.TryGetValue(providerId, out var provider)
            ? provider.DisplayName
            : source.DisplayName();
        return new LyricsOption(
            LyricsOptionKind.Online,
            LyricsSelectionKey.ForOnline(providerId),
            "当前使用的在线歌词",
            providerName,
            document == null ? "无法解析" : DescribeDocument(document),
            Payload: payload,
            SourceKind: cachedSource,
            ProviderId: providerId);
    }

    /// <summary>
    /// 并行搜索各已启用在线来源的候选歌词，结果按设置中的来源顺序（同来源按匹配分降序）返回。
    /// 单个来源超过 12 秒未完成或失败时忽略该来源；在线歌词关闭时返回空列表。
    /// </summary>
    public async Task<IReadOnlyList<LyricsOption>> SearchOnlineOptionsAsync(
        Track track,
        LyricsSettings? settings,
        TimeSpan? durationOverride = null,
        int maxPerProvider = 5,
        CancellationToken cancellationToken = default)
    {
        var s = settings ?? new LyricsSettings();
        if (!s.OnlineEnabled || maxPerProvider <= 0)
        {
            return [];
        }

        var duration = durationOverride ?? track.Duration;
        var query = new LyricsQuery(track.DisplayTitle, track.Artist, track.Album, duration);
        var order = (s.ProviderOrder ?? [])
            .Where(id => IsProviderEnabled(id, s) && _providers.ContainsKey(id))
            .ToList();
        if (order.Count == 0)
        {
            return [];
        }

        var tasks = order.Select(async providerId =>
        {
            var provider = _providers[providerId];
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(CandidateSearchTimeout);
            try
            {
                var candidates = await provider.FetchCandidatesAsync(query, maxPerProvider, timeout.Token).ConfigureAwait(false);
                return (ProviderId: providerId, ProviderName: provider.DisplayName, Candidates: candidates);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return (ProviderId: providerId, ProviderName: provider.DisplayName, Candidates: (IReadOnlyList<LyricsCandidate>)[]);
            }
            catch
            {
                return (ProviderId: providerId, ProviderName: provider.DisplayName, Candidates: (IReadOnlyList<LyricsCandidate>)[]);
            }
        }).ToList();

        var groups = await Task.WhenAll(tasks).ConfigureAwait(false);

        var options = new List<LyricsOption>();
        foreach (var group in groups)
        {
            var source = SourceOf(group.ProviderId);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidate in group.Candidates.OrderByDescending(c => c.Score).Take(maxPerProvider))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var document = LyricsDocumentBuilder.Build(candidate.Payload, source, duration);
                if (document == null || IsInstrumentalPlaceholder(document))
                {
                    continue;
                }

                var dedupeKey = candidate.Payload.ProviderItemId
                    ?? $"{candidate.Title}|{candidate.Artist}|{candidate.Payload.Content}";
                if (!seen.Add(dedupeKey))
                {
                    continue;
                }

                var meta = new List<string>();
                if (!string.IsNullOrWhiteSpace(candidate.Artist))
                {
                    meta.Add(candidate.Artist);
                }

                if (!string.IsNullOrWhiteSpace(candidate.Album))
                {
                    meta.Add(candidate.Album);
                }

                var durationText = FormatDuration(candidate.Duration);
                if (durationText.Length > 0)
                {
                    meta.Add(durationText);
                }

                meta.Add(DescribeDocument(document));
                options.Add(new LyricsOption(
                    LyricsOptionKind.Online,
                    LyricsSelectionKey.ForOnline(group.ProviderId),
                    candidate.Title,
                    group.ProviderName,
                    string.Join(" · ", meta),
                    candidate.Payload,
                    source,
                    group.ProviderId,
                    candidate.Score));
            }
        }

        return options;
    }

    /// <summary>解析一个指定的本地歌词文件（.lrc / .qrc / .krc）并生成选项；文件不存在或无法解析时返回 null。</summary>
    public LyricsOption? CreateCustomFileOption(string filePath, TimeSpan duration)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        var payload = LocalLyricsFile.Read(filePath);
        var document = payload == null ? null : LyricsDocumentBuilder.Build(payload, LyricsSourceKind.LocalFile, duration);
        if (document == null)
        {
            return null;
        }

        var fullPath = Path.GetFullPath(filePath);
        return new LyricsOption(
            LyricsOptionKind.CustomFile,
            LyricsSelectionKey.ForCustomFile(fullPath),
            $"本地歌词文件：{Path.GetFileName(fullPath)}",
            "本地歌词文件",
            $"{fullPath} · {DescribeDocument(document)}",
            SourceKind: LyricsSourceKind.LocalFile);
    }

    /// <summary>把选中的在线候选写入当前曲目的歌词缓存（选择「自动」以外来源时替换旧缓存）。</summary>
    public void SaveOnlineOption(Track track, LyricsOption option)
    {
        if (option.Payload != null)
        {
            _cache.Save(track, option.Payload, option.SourceKind);
        }
    }

    /// <summary>清除曲目的在线歌词缓存（恢复自动选择时调用，下次按当前设置重新在线获取）。</summary>
    public void ClearOnlineCache(Track track) => _cache.Remove(track.Id);

    // ------------------------------------------------------------------ 描述与工具

    /// <summary>一句话描述歌词文档：格式 · 逐字/逐行 · 行数 · 翻译 · 罗马音 · Ruby。</summary>
    public static string DescribeDocument(LyricsDocument document)
    {
        var parts = new List<string>
        {
            document.Format.ShortName(),
            document.SyncMode == LyricsSyncMode.Word ? "逐字" : "逐行",
            $"{document.Lines.Count} 行",
        };
        if (document.Lines.Any(line => !string.IsNullOrWhiteSpace(line.Translation)))
        {
            parts.Add("翻译");
        }

        if (document.Lines.Any(line => !string.IsNullOrWhiteSpace(line.Romanization)))
        {
            parts.Add("罗马音");
        }

        if (document.Lines.Any(line => line.HasRuby))
        {
            parts.Add("Ruby 注音");
        }

        return string.Join(" · ", parts);
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return string.Empty;
        }

        return duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}"
            : $"{duration.Minutes}:{duration.Seconds:00}";
    }

    // ------------------------------------------------------------------ 自动流程的来源解析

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
