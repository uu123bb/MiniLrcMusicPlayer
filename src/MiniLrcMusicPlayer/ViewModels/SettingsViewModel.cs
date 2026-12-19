using System.Collections.ObjectModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Services;

namespace MiniLrcMusicPlayer.ViewModels;

/// <summary>设置页视图模型：直接读写 <see cref="SettingsService"/>，每次修改立即落盘。</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly PlaybackService _playback;
    private bool _syncing;

    public ObservableCollection<string> ProviderOrderDisplay { get; } = [];

    public SettingsViewModel(SettingsService settings, PlaybackService playback)
    {
        _settings = settings;
        _playback = playback;
        _playback.ClassLinkStatusChanged += _ => OnPropertyChanged(nameof(ClassLinkStatus));
        Reload();
    }

    public string ClassLinkStatus => _playback.ClassLinkStatus;

    /// <summary>应用版本：来自程序集信息版本（CI 发版时通过 -p:Version / -p:InformationalVersion 注入）。</summary>
    public string AppVersion { get; } = ResolveAppVersion();

    private static string ResolveAppVersion()
    {
        var assembly = typeof(SettingsViewModel).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var metadataIndex = informational.IndexOf('+');
            return metadataIndex >= 0 ? informational[..metadataIndex] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    public IReadOnlyList<string> ThemeOptions { get; } = ["跟随系统", "深色", "浅色"];

    public int ThemeIndex
    {
        get => _settings.Settings.Theme switch { "Dark" => 1, "Light" => 2, _ => 0 };
        set
        {
            var theme = value switch { 1 => "Dark", 2 => "Light", _ => "System" };
            if (_settings.Settings.Theme == theme)
            {
                return;
            }

            _settings.Update(s => s.Theme = theme);
            OnPropertyChanged();
        }
    }

    public bool OnlineLyricsEnabled
    {
        get => _settings.Settings.Lyrics.OnlineEnabled;
        set
        {
            if (_syncing || _settings.Settings.Lyrics.OnlineEnabled == value) return;
            _settings.Update(s => s.Lyrics.OnlineEnabled = value);
            OnPropertyChanged();
        }
    }

    public bool QqMusicEnabled
    {
        get => _settings.Settings.Lyrics.QqMusicEnabled;
        set
        {
            if (_syncing || _settings.Settings.Lyrics.QqMusicEnabled == value) return;
            _settings.Update(s => s.Lyrics.QqMusicEnabled = value);
            OnPropertyChanged();
        }
    }

    public bool KugouEnabled
    {
        get => _settings.Settings.Lyrics.KugouEnabled;
        set
        {
            if (_syncing || _settings.Settings.Lyrics.KugouEnabled == value) return;
            _settings.Update(s => s.Lyrics.KugouEnabled = value);
            OnPropertyChanged();
        }
    }

    public bool NeteaseEnabled
    {
        get => _settings.Settings.Lyrics.NeteaseEnabled;
        set
        {
            if (_syncing || _settings.Settings.Lyrics.NeteaseEnabled == value) return;
            _settings.Update(s => s.Lyrics.NeteaseEnabled = value);
            OnPropertyChanged();
        }
    }

    public bool ShowRuby
    {
        get => _settings.Settings.ShowRuby;
        set
        {
            if (_syncing || _settings.Settings.ShowRuby == value) return;
            _settings.Update(s => s.ShowRuby = value);
            OnPropertyChanged();
        }
    }

    public string LyricOffsetText
    {
        get => _settings.Settings.LyricOffsetMs.ToString();
        set
        {
            if (_syncing) return;
            if (!long.TryParse(value?.Trim(), out var ms))
            {
                return;
            }

            ms = Math.Clamp(ms, -30_000, 30_000);
            if (_settings.Settings.LyricOffsetMs == ms) return;
            _settings.Update(s => s.LyricOffsetMs = ms);
            OnPropertyChanged();
        }
    }

    public bool ClassLinkEnabled
    {
        get => _settings.Settings.ClassLink.Enabled;
        set
        {
            if (_syncing || _settings.Settings.ClassLink.Enabled == value) return;
            _settings.Update(s => s.ClassLink.Enabled = value);
            OnPropertyChanged();
            ClassLinkConfigChanged?.Invoke();
        }
    }

    public string ClassLinkHost
    {
        get => _settings.Settings.ClassLink.Host;
        set
        {
            if (_syncing) return;
            var trimmed = value?.Trim() ?? string.Empty;
            if (trimmed.Length == 0) trimmed = "127.0.0.1";
            if (_settings.Settings.ClassLink.Host == trimmed) return;
            _settings.Update(s => s.ClassLink.Host = trimmed);
            ClassLinkConfigChanged?.Invoke();
        }
    }

    public string ClassLinkPortText
    {
        get => _settings.Settings.ClassLink.Port.ToString();
        set
        {
            if (_syncing) return;
            if (!int.TryParse(value?.Trim(), out var port) || port is < 1 or > 65535) return;
            if (_settings.Settings.ClassLink.Port == port) return;
            _settings.Update(s => s.ClassLink.Port = port);
            OnPropertyChanged();
            ClassLinkConfigChanged?.Invoke();
        }
    }

    public string ClassLinkToken
    {
        get => _settings.Settings.ClassLink.Token;
        set
        {
            if (_syncing) return;
            var token = value?.Trim() ?? string.Empty;
            if (_settings.Settings.ClassLink.Token == token) return;
            _settings.Update(s => s.ClassLink.Token = token);
            ClassLinkConfigChanged?.Invoke();
        }
    }

    public string LyricCacheInfo => "在线歌词会缓存在本地，离线时仍可显示";

    public event Action? ClassLinkConfigChanged;

    /// <summary>设置变化（可能来自外部，如播放模式切换）后同步界面。</summary>
    public void Reload()
    {
        _syncing = true;
        try
        {
            OnPropertyChanged(string.Empty);
            ProviderOrderDisplay.Clear();
            var lyrics = _settings.Settings.Lyrics;
            var names = new Dictionary<string, string>
            {
                ["qqmusic"] = "QQ 音乐",
                ["kugou"] = "酷狗音乐",
                ["netease"] = "网易云音乐",
            };
            var enabled = new HashSet<string>();
            if (lyrics.QqMusicEnabled) enabled.Add("qqmusic");
            if (lyrics.KugouEnabled) enabled.Add("kugou");
            if (lyrics.NeteaseEnabled) enabled.Add("netease");
            foreach (var id in lyrics.ProviderOrder.Where(enabled.Contains))
            {
                if (names.TryGetValue(id, out var name))
                {
                    ProviderOrderDisplay.Add(name);
                }
            }
        }
        finally
        {
            _syncing = false;
        }
    }
}
