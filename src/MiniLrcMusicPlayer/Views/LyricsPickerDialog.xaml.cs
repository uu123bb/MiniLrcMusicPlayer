using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Services;
using Wpf.Ui.Controls;

namespace MiniLrcMusicPlayer.Views;

/// <summary>「选择歌词」对话框：列出自动 / 本地来源与在线候选，可指定本地歌词文件，选择结果带回调用方。</summary>
public partial class LyricsPickerDialog : FluentWindow
{
    private readonly AppServices _services;
    private readonly Track _track;
    private readonly TimeSpan _duration;
    private readonly ObservableCollection<LyricsOption> _options = [];
    private readonly List<LyricsOption> _localOptions = [];
    private IReadOnlyList<LyricsOption> _onlineOptions = [];

    private CancellationTokenSource? _searchCts;
    private LyricsOption? _selectedOption;
    private bool _settingSelection;
    private bool _userPicked;
    private bool _loaded;

    public LyricsOption? SelectedOption => _selectedOption;

    public LyricsPickerDialog(AppServices services, Track track)
    {
        _services = services;
        _track = track;
        _duration = services.Playback.Duration > TimeSpan.Zero ? services.Playback.Duration : track.Duration;

        InitializeComponent();
        Title = $"选择歌词 · {track.DisplayTitle}";
        Bar.Title = "选择歌词";
        TrackTitleText.Text = track.DisplayTitle;
        TrackArtistText.Text = track.DisplayArtist;
        OptionList.ItemsSource = _options;

        Loaded += OnLoaded;
        Closed += (_, _) => CancelSearch();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        _localOptions.AddRange(_services.Lyrics.GetLocalOptions(_track, _duration));
        ApplyOptionList();
        await LoadOnlineAsync();
    }

    // ------------------------------------------------------------------ 在线候选

    private void CancelSearch()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
    }

    private async Task LoadOnlineAsync()
    {
        CancelSearch();
        var cts = new CancellationTokenSource();
        _searchCts = cts;

        SearchRing.Visibility = Visibility.Visible;
        RefreshButton.IsEnabled = false;
        StatusText.Text = "正在搜索在线歌词候选…";

        var lyricsSettings = _services.Settings.Settings.Lyrics;
        IReadOnlyList<LyricsOption> online;
        try
        {
            online = await _services.Lyrics.SearchOnlineOptionsAsync(_track, lyricsSettings, _duration, 5, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            online = [];
        }

        if (cts.IsCancellationRequested || !ReferenceEquals(_searchCts, cts))
        {
            return;
        }

        var options = online.ToList();
        if (LyricsSelectionKey.TryGetOnlineProvider(LyricsSelectionKey.Normalize(_track.LyricSelection), out _))
        {
            // 当前选中的在线歌词（保存在本地缓存里）若不在新候选结果中，也作为一项保留下来，方便继续使用。
            var current = _services.Lyrics.GetSelectedOnlineOption(_track, _duration);
            if (current?.Payload != null &&
                !options.Any(o => o.Key == current.Key &&
                                  current.Payload.ProviderItemId != null &&
                                  o.Payload?.ProviderItemId == current.Payload.ProviderItemId))
            {
                options.Add(current);
            }
        }

        _onlineOptions = options;

        SearchRing.Visibility = Visibility.Collapsed;
        RefreshButton.IsEnabled = true;

        if (!lyricsSettings.OnlineEnabled)
        {
            StatusText.Text = "在线歌词搜索已在设置中关闭（可在「设置 → 歌词」中开启后点右上角刷新）。";
        }
        else if (_onlineOptions.Count == 0)
        {
            StatusText.Text = "未找到在线候选歌词（可点右上角刷新重试，或检查设置中的来源开关）。";
        }
        else
        {
            StatusText.Text = $"在线候选 {_onlineOptions.Count} 个 · 按来源顺序与匹配度排序";
        }

        ApplyOptionList();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadOnlineAsync();

    // ------------------------------------------------------------------ 本地歌词文件

    private void PickLocalFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择本地歌词文件",
            Filter = "歌词文件 (*.lrc;*.qrc;*.krc)|*.lrc;*.qrc;*.krc|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var option = _services.Lyrics.CreateCustomFileOption(dialog.FileName, _duration);
        if (option == null)
        {
            StatusText.Text = "无法解析所选文件（支持 .lrc / .qrc / .krc）";
            return;
        }

        _localOptions.RemoveAll(item => item.Kind == LyricsOptionKind.CustomFile);
        _localOptions.Add(option);
        _userPicked = true;
        ApplyOptionList(option);
    }

    // ------------------------------------------------------------------ 列表与选择

    private void OptionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingSelection)
        {
            return;
        }

        _userPicked = true;
        _selectedOption = OptionList.SelectedItem as LyricsOption;
        ConfirmButton.IsEnabled = _selectedOption != null;
    }

    private void ApplyOptionList(LyricsOption? preferred = null)
    {
        _settingSelection = true;
        try
        {
            _options.Clear();
            foreach (var option in _localOptions)
            {
                _options.Add(option);
            }

            foreach (var option in _onlineOptions)
            {
                _options.Add(option);
            }

            LyricsOption? target = null;
            if (preferred != null)
            {
                target = FindOption(preferred);
            }

            if (target == null && _userPicked && _selectedOption != null)
            {
                target = FindOption(_selectedOption);
            }

            target ??= PickInitialOption();

            if (target != null)
            {
                OptionList.SelectedItem = target;
                OptionList.ScrollIntoView(target);
                _selectedOption = target;
            }
            else
            {
                OptionList.SelectedItem = null;
                _selectedOption = null;
            }

            ConfirmButton.IsEnabled = _selectedOption != null;
        }
        finally
        {
            _settingSelection = false;
        }
    }

    private LyricsOption? FindOption(LyricsOption option) =>
        _options.FirstOrDefault(item => item == option)
        ?? _options.FirstOrDefault(item => item.Kind == option.Kind && item.Key == option.Key && item.Title == option.Title);

    /// <summary>按曲目保存的选择键挑选初始项：自动 / 内嵌 / 本地文件按 Key 匹配；在线按同一候选（ProviderItemId）优先，其次同来源第一项。</summary>
    private LyricsOption? PickInitialOption()
    {
        var auto = _options.FirstOrDefault(option => option.Kind == LyricsOptionKind.Auto);
        var key = LyricsSelectionKey.Normalize(_track.LyricSelection);
        if (key == null)
        {
            return auto;
        }

        if (LyricsSelectionKey.TryGetOnlineProvider(key, out _))
        {
            var online = _options.Where(option => option.Kind == LyricsOptionKind.Online && option.Key == key).ToList();
            var current = _services.Lyrics.GetSelectedOnlineOption(_track, _duration);
            if (current?.Payload?.ProviderItemId is { Length: > 0 } itemId)
            {
                var same = online.FirstOrDefault(option => option.Payload?.ProviderItemId == itemId);
                if (same != null)
                {
                    return same;
                }
            }

            return online.FirstOrDefault() ?? auto;
        }

        return _options.FirstOrDefault(option => option.Key == key) ?? auto;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedOption == null)
        {
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>打开「选择歌词」对话框；取消或关闭时返回 null。</summary>
    public static LyricsOption? Show(Window owner, AppServices services, Track track)
    {
        var dialog = new LyricsPickerDialog(services, track) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.SelectedOption : null;
    }
}
