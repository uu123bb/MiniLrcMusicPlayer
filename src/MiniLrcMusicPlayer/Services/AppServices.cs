using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Core.Services.Lyrics;
using MiniLrcMusicPlayer.Core.Services.Playback;
using MiniLrcMusicPlayer.ViewModels;

namespace MiniLrcMusicPlayer.Services;

/// <summary>应用组合根：集中创建并持有全部服务。</summary>
public sealed class AppServices : IDisposable
{
    public AppPaths Paths { get; }
    public SettingsService Settings { get; }
    public MetadataService Metadata { get; }
    public LibraryService Library { get; }
    public PlaylistService Playlists { get; }
    public PlaybackStatsService Stats { get; }
    public LyricsService Lyrics { get; }
    public AudioPlayerService Audio { get; }
    public PlaybackService Playback { get; }
    public UpdateService Update { get; }
    public MainViewModel Main { get; }

    public AppServices()
    {
        Paths = new AppPaths();
        Settings = new SettingsService(Paths);
        Metadata = new MetadataService(Paths);
        Library = new LibraryService(Paths, Metadata);
        Playlists = new PlaylistService(Paths);
        Stats = new PlaybackStatsService(Paths);
        Lyrics = new LyricsService(Paths);
        Audio = new AudioPlayerService();
        Update = new UpdateService(Paths);
        Playback = new PlaybackService(Settings, Library, Stats, Lyrics, Audio);
        Main = new MainViewModel(this);
        Log.Info($"服务初始化完成：音乐库 {Library.Count} 首，播放列表 {Playlists.Playlists.Count} 个");
    }

    public void Dispose()
    {
        Update.Dispose();
        Playback.Dispose();
    }
}
