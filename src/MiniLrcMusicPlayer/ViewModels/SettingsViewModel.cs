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

    public ObservableCollection<ProviderOrderItemViewModel> ProviderItems { get; } = [];

    private static readonly ProviderCatalogEntry[] ProviderCatalog =
    [
        new("qqmusic", "QQ 音乐", "优先 QRC 逐字（翻译 / 罗马音 / Ruby），失败回退 LRC"),
        new("kugou", "酷狗音乐", "KRC 逐字（翻译 / 罗马音 / Ruby）"),
        new("netease", "网易云音乐", "LRC 逐行 + 翻译"),
    ];

    private sealed record ProviderCatalogEntry(string Id, string Name, string Description);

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

    internal bool GetProviderEnabled(string id) => id switch
    {
        "qqmusic" => _settings.Settings.Lyrics.QqMusicEnabled,
        "kugou" => _settings.Settings.Lyrics.KugouEnabled,
        "netease" => _settings.Settings.Lyrics.NeteaseEnabled,
        _ => false,
    };

    internal void SetProviderEnabled(string id, bool enabled)
    {
        if (_syncing || GetProviderEnabled(id) == enabled)
        {
            return;
        }

        _settings.Update(s =>
        {
            switch (id)
            {
                case "qqmusic":
                    s.Lyrics.QqMusicEnabled = enabled;
                    break;
                case "kugou":
                    s.Lyrics.KugouEnabled = enabled;
                    break;
                case "netease":
                    s.Lyrics.NeteaseEnabled = enabled;
                    break;
            }
        });
    }

    /// <summary>上移 / 下移在线来源的优先顺序（delta = -1 / +1），立即持久化并重新解析当前曲目歌词。</summary>
    public void MoveProvider(string id, int delta)
    {
        var order = _settings.Settings.Lyrics.ProviderOrder.ToList();
        var index = order.IndexOf(id);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= order.Count)
        {
            return;
        }

        (order[index], order[target]) = (order[target], order[index]);
        _settings.Update(s => s.Lyrics.ProviderOrder = order);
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
            RebuildProviderItems();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RebuildProviderItems()
    {
        var order = _settings.Settings.Lyrics.ProviderOrder;
        ProviderItems.Clear();
        for (var index = 0; index < order.Count; index++)
        {
            var entry = ProviderCatalog.FirstOrDefault(item => item.Id == order[index]);
            if (entry == null)
            {
                continue;
            }

            ProviderItems.Add(new ProviderOrderItemViewModel(this, entry.Id, entry.Name, entry.Description, index, order.Count));
        }
    }
}
