using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Core.Services.ClassLink;
using MiniLrcMusicPlayer.Core.Services.Lyrics;

namespace MiniLrcMusicPlayer.Tests;

public class ClassLinkPayloadTests
{
    [Fact]
    public void BuildTrack_Splits_Artists_And_Rounds_Duration()
    {
        var track = new Track
        {
            Id = "t1",
            FilePath = @"C:\music\a.flac",
            Title = "Song",
            Artist = "Alice / Bob",
            Album = "Album",
            DurationMs = 213_456.7,
        };

        var message = ClassLinkPayloadBuilder.BuildTrack(track);

        Assert.Equal("t1", message.Id);
        Assert.Equal("Song", message.Title);
        Assert.Equal(["Alice", "Bob"], message.Artists.Select(a => a.Name));
        Assert.Equal("Album", message.Album!.Name);
        Assert.Equal(213457, message.Duration);
    }

    [Fact]
    public void BuildLyrics_Maps_Statuses()
    {
        var loading = ClassLinkPayloadBuilder.BuildLyrics(null, isLoading: true, revision: 3);
        Assert.Equal("loading", loading.Status);
        Assert.Equal(3, loading.Revision);
        Assert.Empty(loading.Lines);

        var none = ClassLinkPayloadBuilder.BuildLyrics(null, isLoading: false, revision: 4);
        Assert.Equal("none", none.Status);
        Assert.Equal(4, none.Revision);
    }

    [Fact]
    public void BuildLyrics_Lrc_Uses_Single_Whole_Line_Word()
    {
        var payload = new LyricsPayload(LyricsFormat.Lrc, "[00:01.00]Hello\n[00:04.00]World");
        payload = payload with { TranslationContent = "[00:01.00]你好" };
        var doc = LyricsDocumentBuilder.Build(payload, LyricsSourceKind.Netease, TimeSpan.FromSeconds(20))!;

        var message = ClassLinkPayloadBuilder.BuildLyrics(doc, false, 7);

        Assert.Equal("ready", message.Status);
        Assert.Equal("netease", message.Source);
        Assert.Equal("lrc", message.Format);
        Assert.Equal(7, message.Revision);
        Assert.Equal(2, message.Lines.Count);

        var first = message.Lines[0];
        Assert.Equal(1000, first.StartTime);
        Assert.Equal(4000, first.EndTime);
        Assert.Equal("你好", first.TranslatedLyric);
        Assert.Equal("", first.RomanLyric);
        Assert.False(first.IsBG);
        var word = Assert.Single(first.Words);
        Assert.Equal("Hello", word.Word);
        Assert.Equal(1000, word.StartTime);
        Assert.Equal(4000, word.EndTime);
        Assert.Null(word.Ruby);
        Assert.Equal("Hello", first.Text);
    }

    [Fact]
    public void BuildLyrics_Qrc_Distributes_Ruby_To_Words()
    {
        var payload = new LyricsPayload(
            LyricsFormat.Qrc,
            "[1000,2000]君(1000,300)の(1300,200)名(1500,300)は(1800,200)\n[kana:1きみ1な]",
            TranslationContent: "[1000,2000]你的(1000,500)名字(1500,500)");
        var doc = LyricsDocumentBuilder.Build(payload, LyricsSourceKind.QqMusic, TimeSpan.FromSeconds(10))!;

        var message = ClassLinkPayloadBuilder.BuildLyrics(doc, false, 1);

        Assert.Equal("qqmusic", message.Source);
        Assert.Equal("qrc", message.Format);
        var line = Assert.Single(message.Lines);
        Assert.Equal("君の名は", line.Text);
        Assert.Equal("你的名字", line.TranslatedLyric);
        Assert.Equal(4, line.Words.Count);

        // 君 → きみ；名 → な
        Assert.NotNull(line.Words[0].Ruby);
        Assert.Equal("きみ", Assert.Single(line.Words[0].Ruby!).Word);
        Assert.Null(line.Words[1].Ruby);
        Assert.NotNull(line.Words[2].Ruby);
        Assert.Equal("な", Assert.Single(line.Words[2].Ruby!).Word);
        Assert.Equal(1500, line.Words[2].Ruby![0].StartTime);
    }

    [Fact]
    public void BuildPlayback_Computes_Milliseconds_And_State()
    {
        var playing = ClassLinkPayloadBuilder.BuildPlayback(new PlaybackSnapshot(TimeSpan.FromSeconds(12.5), true), 250, 1700000000000);
        Assert.Equal(12500, playing.PositionMs);
        Assert.Equal("playing", playing.State);
        Assert.Equal(1, playing.Speed);
        Assert.Equal(250, playing.LyricOffsetMs);
        Assert.Equal(1700000000000, playing.SentAtUnixMs);

        var paused = ClassLinkPayloadBuilder.BuildPlayback(new PlaybackSnapshot(TimeSpan.FromMilliseconds(-5), false), 0, 1);
        Assert.Equal(0, paused.PositionMs);
        Assert.Equal("paused", paused.State);
    }
}

/// <summary>用一个本地 HttpListener 模拟 ClassLink for ClassIsland 服务端，验证上报器的完整交互。</summary>
public sealed class ClassLinkReporterTests : IAsyncLifetime
{
    private readonly List<RecordedRequest> _requests = [];
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _serverTask;
    private int _port;
    private int _stateCount;
    private string _expectedToken = "secret-token";

    private sealed record RecordedRequest(string Path, string Query, string? Authorization, string? ContentType, byte[] Body, DateTime AtUtc)
    {
        public string BodyText => Encoding.UTF8.GetString(Body);
    }

    public Task InitializeAsync()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        _port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
        _listener.Start();
        _cts = new CancellationTokenSource();
        _serverTask = Task.Run(() => ServeAsync(_listener, _cts.Token));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_cts != null)
        {
            _cts.Cancel();
        }

        try
        {
            _listener?.Stop();
            _listener?.Close();
        }
        catch
        {
        }

        if (_serverTask != null)
        {
            try
            {
                await _serverTask;
            }
            catch
            {
            }
        }
    }

    private async Task ServeAsync(HttpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync().WaitAsync(cancellationToken);
            }
            catch
            {
                break;
            }

            try
            {
                using var memory = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(memory, cancellationToken);
                var request = new RecordedRequest(
                    context.Request.Url!.AbsolutePath,
                    context.Request.Url.Query,
                    context.Request.Headers["Authorization"],
                    context.Request.ContentType,
                    memory.ToArray(),
                    DateTime.UtcNow);
                lock (_requests)
                {
                    _requests.Add(request);
                }

                string body;
                var status = 200;
                if (request.Authorization != "Bearer " + _expectedToken)
                {
                    status = 401;
                    body = "{\"message\":\"invalid_token\"}";
                }
                else if (request.Path == "/v1/state")
                {
                    var count = Interlocked.Increment(ref _stateCount);
                    body = count == 1
                        ? "{\"message\":\"ok\",\"coverRequired\":true}"
                        : "{\"message\":\"ok\",\"coverRequired\":false}";
                }
                else
                {
                    body = "{\"message\":\"ok\"}";
                }

                var bytes = Encoding.UTF8.GetBytes(body);
                context.Response.StatusCode = status;
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes, cancellationToken);
                context.Response.Close();
            }
            catch
            {
                // ignore connection aborts
            }
        }
    }

    private List<RecordedRequest> Snapshot()
    {
        lock (_requests)
        {
            return _requests.ToList();
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.True(condition(), "等待 ClassLink 请求超时");
    }

    [Fact]
    public async Task Reporter_Pushes_State_Cover_Anchor_And_Heartbeat_With_Token()
    {
        var track = new Track
        {
            Id = "track-1",
            FilePath = @"C:\music\song.mp3",
            Title = "夜に駆ける",
            Artist = "YOASOBI",
            Album = "THE BOOK",
            DurationMs = 261_000,
        };
        var coverBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 };
        var payload = new LyricsPayload(
            LyricsFormat.Lrc,
            "[00:01.00]沈むように溶けてゆくように\n[00:05.00]二人だけの空が広がる夜に",
            "[00:01.00]像要沉没般 像要融化般");
        var doc = LyricsDocumentBuilder.Build(payload, LyricsSourceKind.QqMusic, TimeSpan.FromSeconds(261))!;

        await using var reporter = new ClassLinkReporter();
        reporter.SetSnapshotProvider(() => new PlaybackSnapshot(TimeSpan.FromSeconds(12), true));
        reporter.SetLyricOffset(250);
        reporter.UpdatePlaybackState(true);
        reporter.UpdateNowPlaying(track, coverBytes, "image/png");
        reporter.UpdateLyrics(ClassLinkPayloadBuilder.BuildLyrics(doc, false, 5));
        reporter.Configure(true, "127.0.0.1", _port, _expectedToken);

        await WaitUntilAsync(
            () => Snapshot().Any(r => r.Path == "/v1/cover") && Snapshot().Any(r => r.Path == "/v1/anchor"),
            TimeSpan.FromSeconds(6));
        await WaitUntilAsync(() => Snapshot().Any(r => r.Path == "/v1/heartbeat"), TimeSpan.FromSeconds(8));

        var requests = Snapshot();
        Assert.All(requests, r => Assert.Equal("Bearer " + _expectedToken, r.Authorization));

        // ---- /v1/state
        var stateRequest = requests.First(r => r.Path == "/v1/state");
        Assert.StartsWith("application/json", stateRequest.ContentType);
        using var stateJson = JsonDocument.Parse(stateRequest.BodyText);
        var root = stateJson.RootElement;
        Assert.Equal(1, root.GetProperty("protocolVersion").GetInt32());
        Assert.Equal(track.Id, root.GetProperty("trackKey").GetString());
        Assert.Equal(1, root.GetProperty("stateRevision").GetInt64());
        Assert.Equal(1, root.GetProperty("trackRevision").GetInt64());
        Assert.Equal("MiniLrcMusicPlayer", root.GetProperty("appId").GetString());
        Assert.Equal("夜に駆ける", root.GetProperty("track").GetProperty("title").GetString());
        Assert.Equal(261000, root.GetProperty("track").GetProperty("duration").GetInt64());
        Assert.Equal("YOASOBI", root.GetProperty("track").GetProperty("artists")[0].GetProperty("name").GetString());
        Assert.Equal("ready", root.GetProperty("lyrics").GetProperty("status").GetString());
        Assert.Equal(5, root.GetProperty("lyrics").GetProperty("revision").GetInt64());
        Assert.Equal("qqmusic", root.GetProperty("lyrics").GetProperty("source").GetString());
        Assert.Equal("lrc", root.GetProperty("lyrics").GetProperty("format").GetString());
        Assert.Equal("像要沉没般 像要融化般", root.GetProperty("lyrics").GetProperty("lines")[0].GetProperty("translatedLyric").GetString());
        Assert.Equal("沈むように溶けてゆくように", root.GetProperty("lyrics").GetProperty("lines")[0].GetProperty("words")[0].GetProperty("word").GetString());
        Assert.Equal("playing", root.GetProperty("playback").GetProperty("state").GetString());
        Assert.Equal(12000, root.GetProperty("playback").GetProperty("positionMs").GetDouble());
        Assert.Equal(250, root.GetProperty("playback").GetProperty("lyricOffsetMs").GetDouble());
        Assert.True(root.GetProperty("playback").GetProperty("sentAtUnixMs").GetInt64() > 0);
        var coverMeta = root.GetProperty("cover");
        Assert.Equal("image/png", coverMeta.GetProperty("mimeType").GetString());
        Assert.Equal(1, coverMeta.GetProperty("revision").GetInt64());
        var hash = coverMeta.GetProperty("hash").GetString()!;
        Assert.Equal(64, hash.Length);

        // ---- /v1/cover
        var coverRequest = requests.First(r => r.Path == "/v1/cover");
        Assert.Equal(coverBytes, coverRequest.Body);
        Assert.Equal("image/png", coverRequest.ContentType);
        Assert.Contains("protocolVersion=1", coverRequest.Query);
        Assert.Contains($"revision=1", coverRequest.Query);
        Assert.Contains("trackKey=" + track.Id, coverRequest.Query);
        Assert.Contains("hash=" + hash, coverRequest.Query);
        Assert.Contains("instanceId=", coverRequest.Query);
        Assert.Contains("startedAtUnixMs=", coverRequest.Query);

        // ---- /v1/anchor
        var anchors = requests.Where(r => r.Path == "/v1/anchor").ToList();
        Assert.NotEmpty(anchors);
        using var anchorJson = JsonDocument.Parse(anchors[0].BodyText);
        Assert.Equal(1, anchorJson.RootElement.GetProperty("protocolVersion").GetInt32());
        Assert.Equal(track.Id, anchorJson.RootElement.GetProperty("trackKey").GetString());
        Assert.Equal(1, anchorJson.RootElement.GetProperty("sequence").GetInt64());
        Assert.Equal("playing", anchorJson.RootElement.GetProperty("playback").GetProperty("state").GetString());
        var instanceId = root.GetProperty("instanceId").GetString();
        Assert.Equal(instanceId, anchorJson.RootElement.GetProperty("instanceId").GetString());

        // ---- /v1/heartbeat
        var heartbeat = requests.First(r => r.Path == "/v1/heartbeat");
        using var heartbeatJson = JsonDocument.Parse(heartbeat.BodyText);
        Assert.Equal(1, heartbeatJson.RootElement.GetProperty("protocolVersion").GetInt32());
        Assert.Equal(track.Id, heartbeatJson.RootElement.GetProperty("trackKey").GetString());
        Assert.Equal(instanceId, heartbeatJson.RootElement.GetProperty("instanceId").GetString());

        Assert.True(reporter.IsConnected);
        Assert.Contains("已连接", reporter.Status);
    }

    [Fact]
    public async Task Reporter_Reports_Disconnected_When_Token_Rejected_And_Recovers_After_Reconfigure()
    {
        var track = new Track { Id = "t2", FilePath = @"C:\music\b.mp3", Title = "B", DurationMs = 1000 };
        await using var reporter = new ClassLinkReporter();
        reporter.SetSnapshotProvider(() => new PlaybackSnapshot(TimeSpan.Zero, false));
        reporter.UpdateNowPlaying(track, null, null);
        reporter.Configure(true, "127.0.0.1", _port, "wrong-token");

        await WaitUntilAsync(() => reporter.Status.StartsWith("未连接") || reporter.Status.StartsWith("连接中断"), TimeSpan.FromSeconds(4));
        Assert.False(reporter.IsConnected);

        reporter.Configure(true, "127.0.0.1", _port, _expectedToken);
        await WaitUntilAsync(() => reporter.IsConnected, TimeSpan.FromSeconds(4));
        Assert.Contains("已连接", reporter.Status);
    }
}
