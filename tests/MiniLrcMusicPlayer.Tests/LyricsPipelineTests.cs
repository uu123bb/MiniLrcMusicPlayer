using System.Text;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Core.Services.Lyrics;
using MiniLrcMusicPlayer.Core.Services.Lyrics.Providers;

namespace MiniLrcMusicPlayer.Tests;

public sealed class LyricsPipelineTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "MiniLrcTests_" + Guid.NewGuid().ToString("N"));
    private readonly AppPaths _paths;

    public LyricsPipelineTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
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

    private sealed class FakeProvider : ILyricsProvider
    {
        public string Id { get; }
        public string DisplayName => Id;
        public int Calls;
        public LyricsPayload? Payload;

        public FakeProvider(string id, string? lyricContent)
        {
            Id = id;
            Payload = lyricContent == null ? null : new LyricsPayload(LyricsFormat.Lrc, lyricContent);
        }

        public Task<LyricsFetchResult?> FetchAsync(LyricsQuery query, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(Payload == null
                ? null
                : new LyricsFetchResult(Payload, 100, query.Title, query.Artist));
        }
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

    [Fact]
    public async Task Priority_EmbeddedTag_Wins_Over_LocalFile_And_Online()
    {
        var track = CreateTrack("song.mp3", "[00:01.00]embedded line");
        File.WriteAllText(Path.Combine(_tempRoot, "song.lrc"), "[00:01.00]local line", Encoding.UTF8);
        var provider = new FakeProvider("qqmusic", "[00:01.00]online line");
        var service = new LyricsService(_paths, [provider]);

        var doc = await service.ResolveAsync(track, new LyricsSettings());

        Assert.NotNull(doc);
        Assert.Equal(LyricsSourceKind.EmbeddedTag, doc!.Source);
        Assert.Equal("embedded line", doc.Lines[0].Text);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task Priority_LocalLrcFile_Wins_Over_Online_And_Decodes_Gbk()
    {
        var track = CreateTrack("song.mp3");
        var gbk = Encoding.GetEncoding("GB18030");
        File.WriteAllBytes(Path.Combine(_tempRoot, "song.lrc"), gbk.GetBytes("[00:01.00]本地歌词"));
        var provider = new FakeProvider("qqmusic", "[00:01.00]online line");
        var service = new LyricsService(_paths, [provider]);

        var doc = await service.ResolveAsync(track, new LyricsSettings());

        Assert.NotNull(doc);
        Assert.Equal(LyricsSourceKind.LocalFile, doc!.Source);
        Assert.Equal("本地歌词", doc.Lines[0].Text);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task Priority_LocalQrcAndKrc_Files_Are_Decoded()
    {
        var qrcTrack = CreateTrack("qrcsong.mp3");
        var qrcXml = "<QrcInfos><LyricInfo><Lyric_1 LyricType=\"1\" LyricContent=\"[0,500]君(0,500)&#10;\"/></LyricInfo></QrcInfos>";
        File.WriteAllText(Path.Combine(_tempRoot, "qrcsong.qrc"), qrcXml, Encoding.UTF8);
        var service = new LyricsService(_paths, []);

        var qrcDoc = await service.ResolveAsync(qrcTrack, new LyricsSettings());
        Assert.NotNull(qrcDoc);
        Assert.Equal(LyricsFormat.Qrc, qrcDoc!.Format);
        Assert.Equal(LyricsSyncMode.Word, qrcDoc.SyncMode);

        var krcTrack = CreateTrack("krcsong.mp3");
        File.WriteAllText(Path.Combine(_tempRoot, "krcsong.krc"), LyricsParsingTests.EncryptKrc("[0,500]<0,500,0>酷狗歌词"), Encoding.UTF8);
        var krcDoc = await service.ResolveAsync(krcTrack, new LyricsSettings());
        Assert.NotNull(krcDoc);
        Assert.Equal(LyricsFormat.Krc, krcDoc!.Format);
        Assert.Equal("酷狗歌词", krcDoc.Lines[0].Text);
    }

    [Fact]
    public async Task Priority_OnlineResult_Is_Cached_And_Reused()
    {
        var track = CreateTrack("song.mp3");
        var provider = new FakeProvider("qqmusic", "[00:01.00]online line\n[00:04.00]second");
        var settings = new LyricsSettings();
        var service = new LyricsService(_paths, [provider]);

        var first = await service.ResolveAsync(track, settings);
        Assert.NotNull(first);
        Assert.Equal(LyricsSourceKind.QqMusic, first!.Source);
        Assert.Equal(1, provider.Calls);
        Assert.True(File.Exists(Path.Combine(_paths.LyricsCacheDirectory, track.Id + ".json")));

        // 新的服务实例（模拟重启后离线）仍能命中缓存
        var offlineProvider = new FakeProvider("qqmusic", null);
        var secondService = new LyricsService(_paths, [offlineProvider]);
        var second = await secondService.ResolveAsync(track, settings);

        Assert.NotNull(second);
        Assert.Equal(LyricsSourceKind.QqMusic, second!.Source);
        Assert.Equal("online line", second.Lines[0].Text);
        Assert.Equal(0, offlineProvider.Calls);
    }

    [Fact]
    public async Task Online_ProviderOrder_And_EnableFlags_Are_Respected()
    {
        var track = CreateTrack("song.mp3");
        var qq = new FakeProvider("qqmusic", null);
        var kugou = new FakeProvider("kugou", "[00:01.00]kugou line");
        var netease = new FakeProvider("netease", "[00:01.00]netease line");
        var service = new LyricsService(_paths, [qq, kugou, netease]);
        var settings = new LyricsSettings
        {
            ProviderOrder = ["netease", "kugou", "qqmusic"],
            NeteaseEnabled = false,
        };

        var doc = await service.ResolveAsync(track, settings);

        Assert.NotNull(doc);
        Assert.Equal(LyricsSourceKind.Kugou, doc!.Source);
        Assert.Equal(0, netease.Calls);
        Assert.Equal(1, kugou.Calls);
    }

    [Fact]
    public async Task OnlineDisabled_Skips_Provider_And_Empty_Provider_Returns_Null()
    {
        var track = CreateTrack("song.mp3");
        var provider = new FakeProvider("qqmusic", "[00:01.00]online line");
        var service = new LyricsService(_paths, [provider]);

        var disabled = await service.ResolveAsync(track, new LyricsSettings { OnlineEnabled = false });
        Assert.Null(disabled);
        Assert.Equal(0, provider.Calls);

        var emptyService = new LyricsService(_paths, [new FakeProvider("qqmusic", null)]);
        var empty = await emptyService.ResolveAsync(track, new LyricsSettings());
        Assert.Null(empty);
    }
}
