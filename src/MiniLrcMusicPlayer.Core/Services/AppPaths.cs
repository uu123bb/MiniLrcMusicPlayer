namespace MiniLrcMusicPlayer.Core.Services;

/// <summary>应用数据目录。默认位于 %LocalAppData%\MiniLrcMusicPlayer。</summary>
public sealed class AppPaths
{
    public string Root { get; }
    public string LibraryFile => Path.Combine(Root, "library.json");
    public string PlaylistsFile => Path.Combine(Root, "playlists.json");
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string StatsFile => Path.Combine(Root, "stats.json");
    public string CoversDirectory => Path.Combine(Root, "covers");
    public string PlaylistCoversDirectory => Path.Combine(Root, "playlist-covers");
    public string LyricsCacheDirectory => Path.Combine(Root, "lyrics-cache");
    public string UpdatesDirectory => Path.Combine(Root, "updates");
    public string UpdateDownloadsDirectory => Path.Combine(UpdatesDirectory, "downloads");
    public string UpdateStagingDirectory => Path.Combine(UpdatesDirectory, "staging");

    public AppPaths(string? root = null)
    {
        Root = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MiniLrcMusicPlayer");

        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(CoversDirectory);
        Directory.CreateDirectory(PlaylistCoversDirectory);
        Directory.CreateDirectory(LyricsCacheDirectory);
    }
}
