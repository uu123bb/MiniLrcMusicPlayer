using System.Text;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Core.Services.Lyrics;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Providers;

namespace MiniLrcMusicPlayer.Tests;

public sealed class LyricsSelectionTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "MiniLrcSelTests_" + Guid.NewGuid().ToString("N"));
    private readonly AppPaths _paths;

    public LyricsSelectionTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Directory.CreateDirectory(_tempRoot);
        _paths = new AppPaths(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
        catch
        {
            // ignore
        }
    }

    // ------------------------------------------------------------------ 测试替身

    private sealed class MultiProvider : ILyricsProvider
    {
        private readonly IReadOnlyList<LyricsCandidate> _candidates;

        public MultiProvider(string id, string displayName, params LyricsCandidate[] candidates)
        {
            Id = id;
            DisplayName = displayName;
            _candidates = candidates;
        }

        public string Id { get; }
        public string DisplayName { get; }
        public int Calls { get; private set; }
        public int FetchCalls { get; private set; }
        public int MaxCountSeen { get; private set; }

        public Task<LyricsFetchResult?> FetchAsync(LyricsQuery query, CancellationToken cancellationToken)
        {
            FetchCalls++;
            var first = _candidates.FirstOrDefault();
            return Task.FromResult(first == null
                ? null
                : new LyricsFetchResult(first.Payload, first.Score, first.Title, first.Artist));
        }

        public Task<IReadOnlyList<LyricsCandidate>> FetchCandidatesAsync(LyricsQuery query, int maxCount, CancellationToken cancellationToken)
        {
            Calls++;
            MaxCountSeen = maxCount;
            return Task.FromResult<IReadOnlyList<LyricsCandidate>>(_candidates.Take(maxCount).ToList());
        }
    }

    private sealed class SingleProvider : ILyricsProvider
    {
        public string Id => "qqmusic";
        public string DisplayName => "QQ 音乐";

        public Task<LyricsFetchResult?> FetchAsync(LyricsQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<LyricsFetchResult?>(new LyricsFetchResult(
                new LyricsPayload(LyricsFormat.Lrc, "[00:01.00]single online"),
                88,
                "Test Song",
                "Tester"));
    }

    private static LyricsCandidate Candidate(string providerId, string title, string artist, int score, string lrc, string? itemId, string album = "Album")
    {
        return new LyricsCandidate(
            providerId,
            title,
            artist,
            album,
            TimeSpan.FromSeconds(200),
            score,
            new LyricsPayload(LyricsFormat.Lrc, lrc, ProviderItemId: itemId));
    }

    private Track CreateTrack(string name, string? embedded = null)
    {
        var audio = Path.Combine(_tempRoot, name);
        File.WriteAllBytes(audio, [0x00, 0x01, 0x02]);
        return new Track
        {
            Id = Track.CreateId(audio),
            FilePath = audio,
            Title = "Test Song",
            Artist = "Tester",
            Album = "Album",
            DurationMs = 200_000,
            EmbeddedLyrics = embedded,
            EmbeddedLyricsFormat = embedded == null ? null : "lrc",
        };
    }

    // ------------------------------------------------------------------ 手动选择

    [Fact]
    public async Task Manual_Online_Selection_Overrides_Embedded_And_LocalFile_And_Persists_Cache()
    {
        var track = CreateTrack("song.mp3", "[00:01.00]embedded line");
        File.WriteAllText(Path.Combine(_tempRoot, "song.lrc"), "[00:01.00]local line", Encoding.UTF8);
        var qq = new MultiProvider("qqmusic", "QQ 音乐",
            Candidate("qqmusic", "Test Song", "Tester", 95, "[00:01.00]online chosen\n[00:04.00]second line", "q1"));
        var service = new LyricsService(_paths, [qq]);
        var settings = new LyricsSettings();

        var options = await service.SearchOnlineOptionsAsync(track, settings);
        var option = Assert.Single(options);
        Assert.Equal("online:qqmusic", option.Key);
        Assert.Equal("q1", option.Payload!.ProviderItemId);

        service.SaveOnlineOption(track, option);
        track.LyricSelection = option.Key;

        // 手动选择的在线来源优先于内嵌标签与同名文件，即使在线搜索已关闭（使用本地缓存）。
        var document = await service.ResolveAsync(track, new LyricsSettings { OnlineEnabled = false });
        Assert.NotNull(document);
        Assert.Equal(LyricsSourceKind.QqMusic, document!.Source);
        Assert.Equal("online chosen", document.Lines[0].Text);
        Assert.Equal("q1", document.ProviderItemId);
        Assert.Equal("second line", document.Lines[1].Text);

        // 新的服务实例（模拟重启）仍从缓存读到所选在线歌词。
        var reopened = new LyricsService(_paths, []);
        var again = await reopened.ResolveAsync(track, new LyricsSettings { OnlineEnabled = false });
        Assert.NotNull(again);
        Assert.Equal(LyricsSourceKind.QqMusic, again!.Source);
        Assert.Equal("online chosen", again.Lines[0].Text);

        var selected = reopened.GetSelectedOnlineOption(track);
        Assert.NotNull(selected);
        Assert.Equal("online:qqmusic", selected!.Key);
        Assert.Equal("当前使用的在线歌词", selected.Title);
        Assert.Equal("QQ 音乐", selected.SourceLabel);
        Assert.Equal("q1", selected.Payload!.ProviderItemId);
        Assert.Contains("逐行", selected.Detail);
    }

    [Fact]
    public async Task Manual_LocalFile_Selection_Overrides_Embedded()
    {
        var track = CreateTrack("song.mp3", "[00:01.00]embedded line");
        File.WriteAllText(Path.Combine(_tempRoot, "song.lrc"), "[00:04.00]local file line", Encoding.UTF8);
        var service = new LyricsService(_paths, []);
        track.LyricSelection = LyricsSelectionKey.LocalFile;

        var document = await service.ResolveAsync(track, new LyricsSettings());

        Assert.NotNull(document);
        Assert.Equal(LyricsSourceKind.LocalFile, document!.Source);
        Assert.Equal("local file line", document.Lines[0].Text);
    }

    [Fact]
    public async Task Manual_Custom_File_Option_Resolves_And_Overrides_Default()
    {
        var track = CreateTrack("song.mp3", "[00:01.00]embedded line");
        var customPath = Path.Combine(_tempRoot, "custom.lrc");
        File.WriteAllText(customPath, "[00:01.00]custom file line\n[00:04.00]custom second", Encoding.UTF8);
        var service = new LyricsService(_paths, []);

        var option = service.CreateCustomFileOption(customPath, track.Duration);
        Assert.NotNull(option);
        Assert.Equal(LyricsOptionKind.CustomFile, option!.Kind);
        Assert.StartsWith("file:", option.Key);
        Assert.Contains("custom.lrc", option.Title);
        Assert.Contains("2 行", option.Detail);

        track.LyricSelection = option.Key;
        var document = await service.ResolveAsync(track, new LyricsSettings());
        Assert.NotNull(document);
        Assert.Equal(LyricsSourceKind.LocalFile, document!.Source);
        Assert.Equal("custom file line", document.Lines[0].Text);
        Assert.Equal("custom second", document.Lines[1].Text);

        var options = service.GetLocalOptions(track);
        Assert.Contains(options, o => o.Kind == LyricsOptionKind.CustomFile && o.Key == option.Key);
        Assert.Equal(LyricsOptionKind.Auto, options[0].Kind);
        Assert.Null(options[0].Key);
    }

    [Fact]
    public async Task Invalid_Manual_Selection_Falls_Back_To_Auto_Priority()
    {
        var track = CreateTrack("song.mp3", "[00:01.00]embedded line");
        var service = new LyricsService(_paths, []);

        // 选择了同名文件，但文件并不存在：回落到自动流程的第一个可用来源（内嵌标签）。
        track.LyricSelection = LyricsSelectionKey.LocalFile;
        var document = await service.ResolveAsync(track, new LyricsSettings());
        Assert.NotNull(document);
        Assert.Equal(LyricsSourceKind.EmbeddedTag, document!.Source);
        Assert.Equal("embedded line", document.Lines[0].Text);

        // 指定的本地歌词文件不存在：同样回落自动流程。
        track.LyricSelection = LyricsSelectionKey.ForCustomFile(Path.Combine(_tempRoot, "missing.lrc"));
        var second = await service.ResolveAsync(track, new LyricsSettings());
        Assert.NotNull(second);
        Assert.Equal(LyricsSourceKind.EmbeddedTag, second!.Source);
    }

    [Fact]
    public async Task Online_Selection_With_Mismatched_Cache_Source_Falls_Back_To_Auto_And_Uses_Cache()
    {
        var track = CreateTrack("song3.mp3");
        var qq = new MultiProvider("qqmusic", "QQ 音乐", Candidate("qqmusic", "Test Song", "Tester", 95, "[00:01.00]online qq", "q1"));
        var kugou = new MultiProvider("kugou", "酷狗音乐", Candidate("kugou", "Test Song", "Tester", 95, "[00:01.00]online kugou", "k1"));
        var service = new LyricsService(_paths, [qq, kugou]);
        var settings = new LyricsSettings { ProviderOrder = ["kugou", "qqmusic"] };

        var kugouOption = (await service.SearchOnlineOptionsAsync(track, settings)).Single(o => o.Key == "online:kugou");
        service.SaveOnlineOption(track, kugouOption);

        // 缓存里是酷狗，但手动选择的是 QQ：QQ 不可用 → 回落自动流程 → 命中缓存（酷狗）。
        track.LyricSelection = "online:qqmusic";
        var document = await service.ResolveAsync(track, settings);
        Assert.NotNull(document);
        Assert.Equal(LyricsSourceKind.Kugou, document!.Source);
        Assert.Equal("online kugou", document.Lines[0].Text);

        // 恢复自动并清除缓存后，按当前来源顺序重新在线获取（酷狗优先）。
        track.LyricSelection = null;
        service.ClearOnlineCache(track);
        var third = await service.ResolveAsync(track, settings);
        Assert.NotNull(third);
        Assert.Equal(LyricsSourceKind.Kugou, third!.Source);
    }

    [Fact]
    public async Task Auto_Selection_Without_Override_Keeps_Default_Priority()
    {
        var track = CreateTrack("song.mp3", "[00:01.00]embedded line");
        var qq = new MultiProvider("qqmusic", "QQ 音乐", Candidate("qqmusic", "Test Song", "Tester", 99, "[00:01.00]online line", "q1"));
        var service = new LyricsService(_paths, [qq]);
        track.LyricSelection = null;

        var first = await service.ResolveAsync(track, new LyricsSettings());
        Assert.NotNull(first);
        Assert.Equal(LyricsSourceKind.EmbeddedTag, first!.Source);
        Assert.Equal(0, qq.Calls);
    }

    [Fact]
    public async Task Cached_LowerPriority_Source_Is_Replaced_After_Order_Changes_Then_Cache_Is_Reused()
    {
        var track = CreateTrack("song.mp3");
        var kugou = new MultiProvider("kugou", "酷狗音乐", Candidate("kugou", "Test Song", "Tester", 95, "[00:01.00]kugou line", "k1"));
        var qq = new MultiProvider("qqmusic", "QQ 音乐", Candidate("qqmusic", "Test Song", "Tester", 95, "[00:01.00]qq line", "q1"));
        var service = new LyricsService(_paths, [kugou, qq]);

        // 初始顺序：酷狗优先 → 获取并缓存酷狗歌词。
        var kugouFirst = new LyricsSettings { ProviderOrder = ["kugou", "qqmusic"] };
        var first = await service.ResolveAsync(track, kugouFirst);
        Assert.NotNull(first);
        Assert.Equal(LyricsSourceKind.Kugou, first!.Source);

        // 调整顺序为 QQ 优先后重新解析：缓存来自低优先来源，应尝试 QQ 并用新结果覆盖缓存。
        var qqFirst = new LyricsSettings { ProviderOrder = ["qqmusic", "kugou"] };
        var second = await service.ResolveAsync(track, qqFirst);
        Assert.NotNull(second);
        Assert.Equal(LyricsSourceKind.QqMusic, second!.Source);
        Assert.Equal("qq line", second.Lines[0].Text);

        var cacheFile = Path.Combine(_paths.LyricsCacheDirectory, track.Id + ".json");
        var cached = JsonFile.Load(cacheFile, () => new LyricsCacheStore.Entry());
        Assert.Equal(LyricsSourceKind.QqMusic, cached.Source);

        Assert.Equal(1, kugou.FetchCalls);
        Assert.Equal(1, qq.FetchCalls);

        // 再次解析（顺序不变）：缓存来源已是最高优先来源 → 直接复用，不再调用任何在线来源。
        var third = await service.ResolveAsync(track, qqFirst);
        Assert.NotNull(third);
        Assert.Equal(LyricsSourceKind.QqMusic, third!.Source);
        Assert.Equal("qq line", third.Lines[0].Text);
        Assert.Equal(1, kugou.FetchCalls);
        Assert.Equal(1, qq.FetchCalls);
    }

    [Fact]
    public async Task Automatic_Flow_Falls_Back_To_Cache_When_Higher_Priority_Providers_Fail_Or_Are_Disabled()
    {
        var track = CreateTrack("song.mp3");
        var kugou = new MultiProvider("kugou", "酷狗音乐", Candidate("kugou", "Test Song", "Tester", 95, "[00:01.00]kugou line", "k1"));
        var qq = new MultiProvider("qqmusic", "QQ 音乐", Candidate("qqmusic", "Test Song", "Tester", 95, "[00:01.00]qq line", "q1"));
        var service = new LyricsService(_paths, [kugou, qq]);

        var initial = await service.ResolveAsync(track, new LyricsSettings { ProviderOrder = ["kugou", "qqmusic"] });
        Assert.Equal(LyricsSourceKind.Kugou, initial!.Source);

        // QQ 优先但没有任何结果（空候选替身）：最终回退到酷狗缓存。
        var failingQq = new MultiProvider("qqmusic", "QQ 音乐");
        var service2 = new LyricsService(_paths, [kugou, failingQq]);
        var fallback = await service2.ResolveAsync(track, new LyricsSettings { ProviderOrder = ["qqmusic", "kugou"] });
        Assert.NotNull(fallback);
        Assert.Equal(LyricsSourceKind.Kugou, fallback!.Source);
        Assert.Equal("kugou line", fallback.Lines[0].Text);

        // QQ 优先且 QQ 可用：使用 QQ，而不是旧缓存。
        var service3 = new LyricsService(_paths, [kugou, qq]);
        var fresh = await service3.ResolveAsync(track, new LyricsSettings { ProviderOrder = ["qqmusic", "kugou"] });
        Assert.NotNull(fresh);
        Assert.Equal(LyricsSourceKind.QqMusic, fresh!.Source);
        Assert.Equal("qq line", fresh.Lines[0].Text);
    }

    [Fact]
    public async Task Cache_Is_Still_Used_When_Online_Search_Is_Disabled()
    {
        var track = CreateTrack("song.mp3");
        var qq = new MultiProvider("qqmusic", "QQ 音乐", Candidate("qqmusic", "Test Song", "Tester", 95, "[00:01.00]qq line", "q1"));
        var service = new LyricsService(_paths, [qq]);

        var online = await service.ResolveAsync(track, new LyricsSettings());
        Assert.NotNull(online);
        Assert.Equal(LyricsSourceKind.QqMusic, online!.Source);

        var offlineService = new LyricsService(_paths, [new MultiProvider("qqmusic", "QQ 音乐")]);
        var cached = await offlineService.ResolveAsync(track, new LyricsSettings { OnlineEnabled = false });
        Assert.NotNull(cached);
        Assert.Equal(LyricsSourceKind.QqMusic, cached!.Source);
        Assert.Equal("qq line", cached.Lines[0].Text);
    }

    // ------------------------------------------------------------------ 本地候选列表

    [Fact]
    public void Local_Options_Contain_Auto_Embedded_And_LocalFile_Entries()
    {
        var track = CreateTrack("song.mp3", "[00:01.00]embedded line");
        File.WriteAllText(Path.Combine(_tempRoot, "song.lrc"), "[00:01.00]local line", Encoding.UTF8);
        var service = new LyricsService(_paths, []);

        var options = service.GetLocalOptions(track);

        Assert.Equal(LyricsOptionKind.Auto, options[0].Kind);
        Assert.Null(options[0].Key);
        var embedded = Assert.Single(options, o => o.Kind == LyricsOptionKind.Embedded);
        Assert.Equal("embedded", embedded.Key);
        Assert.Contains("LRC", embedded.Detail);
        Assert.Contains("1 行", embedded.Detail);
        var local = Assert.Single(options, o => o.Kind == LyricsOptionKind.LocalFile);
        Assert.Equal("file", local.Key);
        Assert.Contains("song.lrc", local.Title);
        Assert.DoesNotContain(options, o => o.Kind == LyricsOptionKind.CustomFile);
        Assert.DoesNotContain(options, o => o.Kind == LyricsOptionKind.Online);
    }

    [Fact]
    public void Custom_File_Option_Rejects_Unknown_Or_Missing_Files()
    {
        var service = new LyricsService(_paths, []);
        var track = CreateTrack("song.mp3");

        Assert.Null(service.CreateCustomFileOption(Path.Combine(_tempRoot, "missing.lrc"), track.Duration));
        var bogus = Path.Combine(_tempRoot, "lyrics.txt");
        File.WriteAllText(bogus, "not a supported lyrics file", Encoding.UTF8);
        Assert.Null(service.CreateCustomFileOption(bogus, track.Duration));
    }

    // ------------------------------------------------------------------ 在线候选与顺序

    [Fact]
    public async Task SearchOnlineOptions_Respects_Order_EnableFlags_Score_And_Instrumental_Filter()
    {
        var track = CreateTrack("song.mp3");
        var qq = new MultiProvider("qqmusic", "QQ 音乐",
            Candidate("qqmusic", "Test Song", "Tester", 90, "[00:01.00]qq low", "q1"),
            Candidate("qqmusic", "Test Song", "Tester", 98, "[00:01.00]qq high", "q2"),
            Candidate("qqmusic", "纯音乐", "Tester", 99, "[00:01.00]纯音乐，请欣赏", "q3"));
        var kugou = new MultiProvider("kugou", "酷狗音乐",
            Candidate("kugou", "Test Song", "Tester", 95, "[00:01.00]kugou mid", "k1"));
        var netease = new MultiProvider("netease", "网易云音乐",
            Candidate("netease", "Test Song", "Tester", 99, "[00:01.00]netease line", "n1"));
        var service = new LyricsService(_paths, [qq, kugou, netease]);
        var settings = new LyricsSettings
        {
            ProviderOrder = ["kugou", "qqmusic", "netease"],
            NeteaseEnabled = false,
        };

        var options = await service.SearchOnlineOptionsAsync(track, settings, maxPerProvider: 5);

        Assert.Equal(0, netease.Calls);
        Assert.Equal(1, kugou.Calls);
        Assert.Equal(5, kugou.MaxCountSeen);
        // 酷狗优先（按 ProviderOrder）；同来源内按匹配分降序；纯音乐占位被过滤。
        Assert.Equal(new[] { "online:kugou", "online:qqmusic", "online:qqmusic" }, options.Select(o => o.Key).ToArray());
        Assert.Equal(new[] { "[00:01.00]kugou mid", "[00:01.00]qq high", "[00:01.00]qq low" }, options.Select(o => o.Payload!.Content).ToArray());
        Assert.Equal(LyricsSourceKind.Kugou, options[0].SourceKind);
        Assert.Equal("酷狗音乐", options[0].SourceLabel);
        Assert.Equal("Test Song", options[0].Title);
        Assert.Contains("Tester", options[0].Detail);
        Assert.Contains("3:20", options[0].Detail);
        Assert.Contains("LRC", options[0].Detail);

        // 调换顺序：网易云（已启用时）应排在最前，不再调用被禁用的来源。
        settings.ProviderOrder = ["netease", "qqmusic", "kugou"];
        settings.NeteaseEnabled = true;
        var reordered = await service.SearchOnlineOptionsAsync(track, settings, maxPerProvider: 5);
        Assert.Equal("online:netease", reordered[0].Key);
        Assert.Equal("[00:01.00]netease line", reordered[0].Payload!.Content);
        Assert.Equal(1, netease.Calls);

        // 关闭在线歌词：不请求任何来源。
        var callsBefore = qq.Calls + kugou.Calls + netease.Calls;
        var disabled = await service.SearchOnlineOptionsAsync(track, new LyricsSettings { OnlineEnabled = false });
        Assert.Empty(disabled);
        Assert.Equal(callsBefore, qq.Calls + kugou.Calls + netease.Calls);
        Assert.Equal(2, qq.Calls);
        Assert.Equal(2, kugou.Calls);
        Assert.Equal(1, netease.Calls);
    }

    [Fact]
    public async Task SearchOnlineOptions_Stops_Calling_Providers_When_Online_Disabled()
    {
        var track = CreateTrack("song.mp3");
        var qq = new MultiProvider("qqmusic", "QQ 音乐", Candidate("qqmusic", "Test Song", "Tester", 95, "[00:01.00]qq", "q1"));
        var service = new LyricsService(_paths, [qq]);

        var options = await service.SearchOnlineOptionsAsync(track, new LyricsSettings { OnlineEnabled = false });

        Assert.Empty(options);
        Assert.Equal(0, qq.Calls);
    }

    [Fact]
    public async Task Default_Provider_Candidates_Fall_Back_To_FetchAsync_Result()
    {
        var track = CreateTrack("song.mp3");
        var service = new LyricsService(_paths, [new SingleProvider()]);

        var options = await service.SearchOnlineOptionsAsync(track, new LyricsSettings());

        var option = Assert.Single(options);
        Assert.Equal("online:qqmusic", option.Key);
        Assert.Equal(LyricsOptionKind.Online, option.Kind);
        Assert.Equal("[00:01.00]single online", option.Payload!.Content);
        Assert.Equal("QQ 音乐", option.SourceLabel);
        Assert.Equal(LyricsSourceKind.QqMusic, option.SourceKind);
    }

    [Fact]
    public async Task Provider_Selection_And_Order_Change_Is_Reflected_In_Search_Options()
    {
        var track = CreateTrack("song.mp3");
        var qq = new MultiProvider("qqmusic", "QQ 音乐", Candidate("qqmusic", "Test Song", "Tester", 95, "[00:01.00]qq", "q1"));
        var service = new LyricsService(_paths, [qq]);

        var enabled = await service.SearchOnlineOptionsAsync(track, new LyricsSettings());
        Assert.Single(enabled);

        var disabled = await service.SearchOnlineOptionsAsync(track, new LyricsSettings { QqMusicEnabled = false });
        Assert.Empty(disabled);
    }

    // ------------------------------------------------------------------ 持久化

    [Fact]
    public void UpdateTrack_Persists_InPlace_LyricSelection()
    {
        var track = CreateTrack("persist.mp3");
        JsonFile.Save(_paths.LibraryFile, new List<Track> { track });
        var library = new LibraryService(_paths, new MetadataService(_paths));
        var loaded = Assert.Single(library.Tracks);

        loaded.LyricSelection = "online:kugou";
        library.UpdateTrack(loaded);

        var reloaded = new LibraryService(_paths, new MetadataService(_paths));
        Assert.Equal("online:kugou", Assert.Single(reloaded.Tracks).LyricSelection);
    }

    // ------------------------------------------------------------------ 选择键

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(" embedded ", "embedded")]
    [InlineData("FILE", "file")]
    [InlineData("file:C:\\lyrics\\a.lrc", "file:C:\\lyrics\\a.lrc")]
    [InlineData("file:   ", null)]
    [InlineData("online:QQMusic", "online:qqmusic")]
    [InlineData("online:kugou", "online:kugou")]
    [InlineData("online:netease", "online:netease")]
    [InlineData("online:unknown", null)]
    [InlineData("bogus", null)]
    public void Selection_Key_Normalization(string? raw, string? expected)
    {
        Assert.Equal(expected, LyricsSelectionKey.Normalize(raw));
    }

    [Fact]
    public void Selection_Key_Helpers_And_Source_Matching()
    {
        Assert.Equal("online:qqmusic", LyricsSelectionKey.ForOnline(" QQMusic "));
        Assert.Equal("file:C:\\a.lrc", LyricsSelectionKey.ForCustomFile("C:\\a.lrc"));
        Assert.True(LyricsSelectionKey.TryGetOnlineProvider("online:qqmusic", out var provider));
        Assert.Equal("qqmusic", provider);
        Assert.True(LyricsSelectionKey.TryGetCustomFile("file:C:\\a.lrc", out var path));
        Assert.Equal("C:\\a.lrc", path);
        Assert.False(LyricsSelectionKey.TryGetCustomFile("file", out _));
        Assert.False(LyricsSelectionKey.TryGetOnlineProvider("embedded", out _));

        Assert.True(LyricsSelectionKey.MatchesSource(null, LyricsSourceKind.Netease));
        Assert.True(LyricsSelectionKey.MatchesSource("embedded", LyricsSourceKind.EmbeddedTag));
        Assert.False(LyricsSelectionKey.MatchesSource("embedded", LyricsSourceKind.LocalFile));
        Assert.True(LyricsSelectionKey.MatchesSource("file", LyricsSourceKind.LocalFile));
        Assert.True(LyricsSelectionKey.MatchesSource("file:C:\\a.lrc", LyricsSourceKind.LocalFile));
        Assert.True(LyricsSelectionKey.MatchesSource("online:qqmusic", LyricsSourceKind.QqMusic));
        Assert.False(LyricsSelectionKey.MatchesSource("online:qqmusic", LyricsSourceKind.Kugou));
        Assert.True(LyricsSelectionKey.MatchesSource("online:netease", LyricsSourceKind.Netease));
    }
}
