using MiniLrcMusicPlayer.Core.Models;

namespace MiniLrcMusicPlayer.Core.Services;

public sealed class SettingsService
{
    private readonly AppPaths _paths;
    private readonly object _gate = new();

    public AppSettings Settings { get; private set; }

    public event EventHandler? Changed;

    public SettingsService(AppPaths paths)
    {
        _paths = paths;
        Settings = JsonFile.Load(_paths.SettingsFile, () => new AppSettings());
        Normalize(Settings);
    }

    public void Save()
    {
        lock (_gate)
        {
            Normalize(Settings);
            JsonFile.Save(_paths.SettingsFile, Settings);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>就地修改并保存，随后触发 <see cref="Changed"/>。</summary>
    public void Update(Action<AppSettings> mutate)
    {
        lock (_gate)
        {
            mutate(Settings);
            Normalize(Settings);
            JsonFile.Save(_paths.SettingsFile, Settings);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static void Normalize(AppSettings settings)
    {
        settings.Theme = settings.Theme is "Dark" or "Light" or "System" ? settings.Theme : "System";
        settings.PlayMode = PlayModeExtensions.ParseOrDefault(settings.PlayMode).ToString();
        settings.Volume = Math.Clamp(settings.Volume, 0, 100);
        settings.LyricOffsetMs = Math.Clamp(settings.LyricOffsetMs, -30_000, 30_000);

        settings.Lyrics ??= new LyricsSettings();
        var known = new[] { "qqmusic", "kugou", "netease" };
        var order = (settings.Lyrics.ProviderOrder ?? [])
            .Where(id => known.Contains(id))
            .Distinct()
            .ToList();
        foreach (var id in known)
        {
            if (!order.Contains(id))
            {
                order.Add(id);
            }
        }

        settings.Lyrics.ProviderOrder = order;

        settings.ClassLink ??= new ClassLinkSettings();
        if (string.IsNullOrWhiteSpace(settings.ClassLink.Host))
        {
            settings.ClassLink.Host = "127.0.0.1";
        }

        settings.ClassLink.Port = Math.Clamp(settings.ClassLink.Port, 1, 65535);
        settings.ClassLink.Token ??= string.Empty;

        settings.MiniWindow ??= new MiniWindowSettings();
        settings.MiniWindow.Width = Math.Clamp(settings.MiniWindow.Width, 360, 900);
        settings.MiniWindow.Height = Math.Clamp(settings.MiniWindow.Height, 160, 520);

        settings.MainWindow ??= new WindowPlacement();
        settings.MainWindow.Width = Math.Clamp(settings.MainWindow.Width, 960, 4000);
        settings.MainWindow.Height = Math.Clamp(settings.MainWindow.Height, 640, 3000);
    }
}
