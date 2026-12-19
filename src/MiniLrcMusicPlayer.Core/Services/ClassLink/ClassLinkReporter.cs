using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services.ClassLink;

/// <summary>
/// ClassLink v1 上报器：按 ClassLink for ClassIsland 插件（127.0.0.1:38973）的协议推送
/// 状态（/v1/state）、进度锚点（/v1/anchor，播放中每秒一次）、心跳（/v1/heartbeat，每 5 秒）与封面（/v1/cover）。
/// 所有请求均带 <c>Authorization: Bearer &lt;令牌&gt;</c>；修订号与锚点序号单调递增。
/// </summary>
public sealed class ClassLinkReporter : IAsyncDisposable
{
    public const string DefaultHost = "127.0.0.1";
    public const int DefaultPort = 38973;
    public const string AppId = "MiniLrcMusicPlayer";
    public const string AppName = "MiniLrcMusicPlayer";
    public const string ConnectorName = "MiniLrcMusicPlayer ClassLink Connector";
    public const string ConnectorVersion = "1.0.0";
    public const string AppVersion = "1.0.0";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly HttpClient _http = new(new SocketsHttpHandler
    {
        AutomaticDecompression = System.Net.DecompressionMethods.None,
        ConnectTimeout = TimeSpan.FromSeconds(2),
    })
    {
        Timeout = TimeSpan.FromSeconds(4),
    };

    private readonly string _instanceId = Guid.NewGuid().ToString("N");
    private readonly long _startedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly Task _loopTask;
    private readonly object _gate = new();

    // 配置
    private bool _enabled;
    private string _host = DefaultHost;
    private int _port = DefaultPort;
    private string _token = string.Empty;

    // 当前待上报内容
    private string? _trackKey;
    private ClassLinkTrackMessage? _track;
    private ClassLinkLyricsMessage? _lyrics;
    private long _lyricsRevision;
    private byte[]? _coverBytes;
    private string _coverHash = string.Empty;
    private string _coverMime = "image/jpeg";
    private string _coverSignature = string.Empty;
    private Func<PlaybackSnapshot>? _snapshotProvider;
    private double _lyricOffsetMs;
    private bool _isPlaying;

    // 修订号 / 发送状态
    private long _stateRevision;
    private long _trackRevision;
    private long _lyricsFallbackRevision;
    private long _coverRevision;
    private long _anchorSequence;
    private bool _stateDirty = true;
    private bool _needFullState = true;
    private bool _stateAccepted;
    private bool _dirtyAnchor = true;
    private DateTime _nextStateAttemptUtc = DateTime.MinValue;
    private DateTime _lastAnchorUtc = DateTime.MinValue;
    private DateTime _lastHeartbeatUtc = DateTime.MinValue;
    private DateTime _lastSuccessUtc = DateTime.MinValue;
    private string? _lastError;
    private string _status = "未启用";

    public event EventHandler<string>? StatusChanged;

    public ClassLinkReporter()
    {
        _loopTask = Task.Run(() => LoopAsync(_cts.Token));
    }

    public string Status
    {
        get { lock (_gate) return _status; }
    }

    public bool IsConnected
    {
        get { lock (_gate) return _enabled && _stateAccepted; }
    }

    /// <summary>更新连接配置（启用开关、主机、端口、令牌）。</summary>
    public void Configure(bool enabled, string? host, int port, string? token)
    {
        host = string.IsNullOrWhiteSpace(host) ? DefaultHost : host.Trim();
        port = Math.Clamp(port, 1, 65535);
        token ??= string.Empty;

        lock (_gate)
        {
            if (_enabled == enabled && _host == host && _port == port && _token == token)
            {
                return;
            }

            _enabled = enabled;
            _host = host;
            _port = port;
            _token = token;
            _stateAccepted = false;
            _nextStateAttemptUtc = DateTime.MinValue;
            _lastError = null;

            if (!enabled)
            {
                _status = "未启用";
            }
            else
            {
                _status = $"正在连接 {host}:{port}…";
                _needFullState = true;
                _stateDirty = true;
            }
        }

        RaiseStatusChanged();
        Signal();
    }

    /// <summary>曲目或封面变化时调用，下一次状态推送会携带新的 Track/Cover 元数据。</summary>
    public void UpdateNowPlaying(Track? track, byte[]? coverBytes, string? coverMime)
    {
        lock (_gate)
        {
            var key = track?.Id;
            if (key != _trackKey)
            {
                _trackKey = key;
                _track = track == null ? null : ClassLinkPayloadBuilder.BuildTrack(track);
                _trackRevision++;
                if (track == null)
                {
                    _lyrics = null;
                    _lyricsRevision = ++_lyricsFallbackRevision;
                }
            }

            var hash = string.Empty;
            var mime = string.Empty;
            if (coverBytes is { Length: > 0 } && key != null)
            {
                hash = Convert.ToHexString(SHA256.HashData(coverBytes)).ToLowerInvariant();
                mime = NormalizeCoverMime(coverMime);
            }

            var signature = hash.Length > 0 ? hash + "|" + mime : string.Empty;
            if (signature != _coverSignature)
            {
                _coverSignature = signature;
                _coverHash = hash;
                _coverMime = mime.Length > 0 ? mime : "image/jpeg";
                _coverBytes = hash.Length > 0 ? coverBytes!.ToArray() : null;
                _coverRevision++;
            }

            _stateDirty = true;
            _dirtyAnchor = true;
        }

        Signal();
    }

    /// <summary>歌词状态变化时调用；<paramref name="lyrics"/> 的 Revision 由调用方单调递增。</summary>
    public void UpdateLyrics(ClassLinkLyricsMessage lyrics)
    {
        lock (_gate)
        {
            _lyrics = lyrics;
            _lyricsRevision = lyrics.Revision;
            _stateDirty = true;
        }

        Signal();
    }

    public void UpdatePlaybackState(bool isPlaying)
    {
        lock (_gate)
        {
            if (_isPlaying == isPlaying)
            {
                return;
            }

            _isPlaying = isPlaying;
            _stateDirty = true;
            _dirtyAnchor = true;
        }

        Signal();
    }

    /// <summary>发生拖动进度等跳转时调用，立即发送锚点。</summary>
    public void NotifySeek()
    {
        lock (_gate)
        {
            _dirtyAnchor = true;
        }

        Signal();
    }

    public void SetSnapshotProvider(Func<PlaybackSnapshot> provider)
    {
        lock (_gate)
        {
            _snapshotProvider = provider;
        }
    }

    public void SetLyricOffset(double milliseconds)
    {
        lock (_gate)
        {
            if (Math.Abs(_lyricOffsetMs - milliseconds) > 0.01)
            {
                _lyricOffsetMs = milliseconds;
                _stateDirty = true;
                _dirtyAnchor = true;
            }
        }
    }

    private static string NormalizeCoverMime(string? mime)
    {
        var value = (mime ?? string.Empty).Trim().ToLowerInvariant();
        return value switch
        {
            "image/jpeg" or "image/jpg" => "image/jpeg",
            "image/png" => "image/png",
            "image/webp" => "image/webp",
            _ => "image/jpeg",
        };
    }

    private void Signal()
    {
        try
        {
            if (_wake.CurrentCount == 0)
            {
                _wake.Release();
            }
        }
        catch (SemaphoreFullException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void RaiseStatusChanged()
    {
        string status;
        lock (_gate)
        {
            status = _status;
        }

        StatusChanged?.Invoke(this, status);
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _wake.WaitAsync(120, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await TickAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                RecordFailure(ex.Message);
            }
        }
    }

    private async Task TickAsync(CancellationToken cancellationToken)
    {
        bool enabled;
        bool needState;
        bool stateAccepted;
        bool isPlaying;
        bool dirtyAnchor;
        DateTime lastAnchor;
        DateTime lastHeartbeat;
        var becameDisabled = false;

        lock (_gate)
        {
            enabled = _enabled;
            if (!enabled)
            {
                if (_status != "未启用")
                {
                    _status = "未启用";
                    becameDisabled = true;
                }
            }

            needState = !_stateAccepted || _stateDirty || _needFullState;
            stateAccepted = _stateAccepted;
            isPlaying = _isPlaying;
            dirtyAnchor = _dirtyAnchor;
            lastAnchor = _lastAnchorUtc;
            lastHeartbeat = _lastHeartbeatUtc;

            if (enabled && needState && DateTime.UtcNow < _nextStateAttemptUtc)
            {
                return;
            }
        }

        if (!enabled)
        {
            if (becameDisabled)
            {
                RaiseStatusChanged();
            }

            return;
        }

        if (needState)
        {
            await PushStateAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!stateAccepted)
        {
            return;
        }

        var utcNow = DateTime.UtcNow;
        if (utcNow - lastHeartbeat >= TimeSpan.FromSeconds(5))
        {
            if (!await PushHeartbeatAsync(cancellationToken).ConfigureAwait(false))
            {
                return;
            }
        }

        if (dirtyAnchor || (isPlaying && utcNow - lastAnchor >= TimeSpan.FromSeconds(1)))
        {
            var anchorOk = await PushAnchorAsync(cancellationToken).ConfigureAwait(false);
            if (anchorOk)
            {
                lock (_gate)
                {
                    _dirtyAnchor = false;
                }
            }
        }
    }

    private async Task PushStateAsync(CancellationToken cancellationToken)
    {
        string host;
        int port;
        string token;
        ClassLinkStateMessage message;
        byte[]? coverBytes;
        lock (_gate)
        {
            host = _host;
            port = _port;
            token = _token;
            _lyricsFallbackRevision++;
            message = new ClassLinkStateMessage
            {
                ProtocolVersion = 1,
                InstanceId = _instanceId,
                StartedAtUnixMs = _startedAtUnixMs,
                AppId = AppId,
                AppName = AppName,
                ConnectorName = ConnectorName,
                ConnectorVersion = ConnectorVersion,
                AppVersion = AppVersion,
                StateRevision = ++_stateRevision,
                TrackRevision = _trackRevision,
                TrackKey = _trackKey,
                Track = _track,
                Lyrics = _lyrics ?? new ClassLinkLyricsMessage { Status = "none", Revision = _lyricsFallbackRevision },
                Cover = _coverBytes is { Length: > 0 } && _trackKey != null
                    ? new ClassLinkCoverMetadataMessage { Revision = _coverRevision, Hash = _coverHash, MimeType = _coverMime }
                    : null,
            };
            coverBytes = _coverBytes;
        }

        var snapshot = ReadSnapshot();
        message.Playback = ClassLinkPayloadBuilder.BuildPlayback(snapshot, _lyricOffsetMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        var json = JsonSerializer.Serialize(message, JsonOptions);
        var (ok, response, error) = await PostJsonAsync(host, port, token, "/v1/state", json, cancellationToken).ConfigureAwait(false);
        if (!ok)
        {
            RecordFailure(error);
            lock (_gate)
            {
                _stateAccepted = false;
                _nextStateAttemptUtc = DateTime.UtcNow.AddMilliseconds(800);
            }

            return;
        }

        lock (_gate)
        {
            _stateAccepted = true;
            _stateDirty = false;
            _needFullState = false;
            _dirtyAnchor = true;
            _lastAnchorUtc = DateTime.MinValue;
            _lastHeartbeatUtc = DateTime.UtcNow;
            _lastSuccessUtc = DateTime.UtcNow;
            _lastError = null;
            _status = $"已连接 · {host}:{port}";
        }

        RaiseStatusChanged();

        // ClassIsland 侧需要封面时上传二进制（query 带 revision / hash / trackKey 等）。
        if (response?.CoverRequired == true && message.Cover != null && message.TrackKey != null && coverBytes is { Length: > 0 })
        {
            var coverOk = await PushCoverAsync(host, port, token, message, coverBytes, cancellationToken).ConfigureAwait(false);
            if (!coverOk)
            {
                // 封面失败时整体重发一次状态即可（下次状态仍会携带封面元数据）。
                lock (_gate)
                {
                    _stateDirty = true;
                    _nextStateAttemptUtc = DateTime.UtcNow.AddMilliseconds(800);
                }
            }
        }
    }

    private async Task<bool> PushCoverAsync(
        string host,
        int port,
        string token,
        ClassLinkStateMessage state,
        byte[] coverBytes,
        CancellationToken cancellationToken)
    {
        var cover = state.Cover!;
        var url = $"http://{host}:{port}/v1/cover?protocolVersion=1&startedAtUnixMs={_startedAtUnixMs}" +
                  $"&revision={cover.Revision}&instanceId={Uri.EscapeDataString(_instanceId)}" +
                  $"&trackKey={Uri.EscapeDataString(state.TrackKey!)}&hash={Uri.EscapeDataString(cover.Hash)}";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            var content = new ByteArrayContent(coverBytes);
            content.Headers.ContentType = new MediaTypeHeaderValue(cover.MimeType);
            request.Content = content;

            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return true;
            }

            RecordFailure($"封面上传失败：HTTP {(int)response.StatusCode}");
            return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            RecordFailure("封面上传失败：" + ex.Message);
            return false;
        }
    }

    private async Task<bool> PushAnchorAsync(CancellationToken cancellationToken)
    {
        string host;
        int port;
        string token;
        ClassLinkAnchorMessage message;
        double offset;
        lock (_gate)
        {
            host = _host;
            port = _port;
            token = _token;
            offset = _lyricOffsetMs;
            message = new ClassLinkAnchorMessage
            {
                ProtocolVersion = 1,
                InstanceId = _instanceId,
                StartedAtUnixMs = _startedAtUnixMs,
                Sequence = ++_anchorSequence,
                TrackKey = _trackKey,
            };
        }

        message.Playback = ClassLinkPayloadBuilder.BuildPlayback(
            ReadSnapshot(), offset, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        var (ok, _, error) = await PostJsonAsync(host, port, token, "/v1/anchor", JsonSerializer.Serialize(message, JsonOptions), cancellationToken).ConfigureAwait(false);
        if (ok)
        {
            lock (_gate)
            {
                _lastAnchorUtc = DateTime.UtcNow;
                _lastSuccessUtc = DateTime.UtcNow;
                if (_lastError != null)
                {
                    _lastError = null;
                }
            }

            return true;
        }

        HandleBroken(error);
        return false;
    }

    private async Task<bool> PushHeartbeatAsync(CancellationToken cancellationToken)
    {
        string host;
        int port;
        string token;
        ClassLinkHeartbeatMessage message;
        lock (_gate)
        {
            host = _host;
            port = _port;
            token = _token;
            message = new ClassLinkHeartbeatMessage
            {
                ProtocolVersion = 1,
                InstanceId = _instanceId,
                StartedAtUnixMs = _startedAtUnixMs,
                TrackKey = _trackKey,
            };
        }

        var (ok, _, error) = await PostJsonAsync(host, port, token, "/v1/heartbeat", JsonSerializer.Serialize(message, JsonOptions), cancellationToken).ConfigureAwait(false);
        if (ok)
        {
            lock (_gate)
            {
                _lastHeartbeatUtc = DateTime.UtcNow;
                _lastSuccessUtc = DateTime.UtcNow;
            }

            return true;
        }

        HandleBroken(error);
        return false;
    }

    private PlaybackSnapshot ReadSnapshot()
    {
        Func<PlaybackSnapshot>? provider;
        lock (_gate)
        {
            provider = _snapshotProvider;
        }

        try
        {
            return provider?.Invoke() ?? new PlaybackSnapshot(TimeSpan.Zero, false);
        }
        catch
        {
            return new PlaybackSnapshot(TimeSpan.Zero, false);
        }
    }

    private async Task<(bool Ok, ClassLinkResponseMessage? Response, string? Error)> PostJsonAsync(
        string host,
        int port,
        string token,
        string path,
        string json,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"http://{host}:{port}{path}");
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");

            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            ClassLinkResponseMessage? parsed = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    parsed = JsonSerializer.Deserialize<ClassLinkResponseMessage>(body, JsonOptions);
                }
                catch (JsonException)
                {
                    // 非 JSON 响应按状态码判断
                }
            }

            if ((int)response.StatusCode is >= 200 and < 300)
            {
                return (true, parsed, null);
            }

            var detail = parsed?.Message is { Length: > 0 } m ? m : response.ReasonPhrase ?? "error";
            return (false, parsed, $"HTTP {(int)response.StatusCode} {detail}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return (false, null, "请求超时");
        }
        catch (Exception ex)
        {
            return (false, null, Shorten(Unwrap(ex).Message));
        }
    }

    private static Exception Unwrap(Exception ex)
    {
        while (ex.InnerException != null && ex is HttpRequestException)
        {
            ex = ex.InnerException;
        }

        return ex;
    }

    private static string Shorten(string message)
    {
        message = message.Replace("\r", " ").Replace("\n", " ").Trim();
        return message.Length <= 90 ? message : message[..90] + "…";
    }

    private void RecordFailure(string? error)
    {
        lock (_gate)
        {
            _lastError = string.IsNullOrWhiteSpace(error) ? "未知错误" : error;
            _stateAccepted = false;
            _nextStateAttemptUtc = DateTime.UtcNow.AddMilliseconds(1500);
            _status = _enabled ? $"未连接：{_lastError}" : "未启用";
        }

        RaiseStatusChanged();
    }

    private void HandleBroken(string? error)
    {
        lock (_gate)
        {
            if (!_enabled)
            {
                return;
            }

            _stateAccepted = false;
            _needFullState = true;
            _stateDirty = true;
            _lastError = string.IsNullOrWhiteSpace(error) ? "连接中断" : error;
            _nextStateAttemptUtc = DateTime.UtcNow.AddMilliseconds(800);
            _status = $"连接中断，正在重试：{_lastError}";
        }

        RaiseStatusChanged();
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        Signal();
        try
        {
            await _loopTask.ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }

        _http.Dispose();
        _cts.Dispose();
        _wake.Dispose();
    }
}
