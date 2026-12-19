using System.Windows;
using System.Windows.Controls;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Core.Services.Lyrics;
using MiniLrcMusicPlayer.Services;

namespace MiniLrcMusicPlayer.Views;

public partial class NowPlayingPage : UserControl
{
    private readonly AppServices _services;
    private readonly PlaybackService _playback;
    private readonly SettingsService _settings;

    public NowPlayingPage(AppServices services)
    {
        _services = services;
        _playback = services.Playback;
        _settings = services.Settings;
        InitializeComponent();

        _playback.TrackChanged += UpdateTrackInfo;
        _playback.LyricsChanged += OnLyricsChanged;
        _playback.PositionChanged += OnPositionChanged;
        _settings.Changed += OnSettingsChanged;
        Loaded += (_, _) =>
        {
            Lyrics.RefreshBrushes();
            ApplyLyricsSettings();
            UpdateTrackInfo();
            OnLyricsChanged();
        };
    }

    /// <summary>主题切换后刷新歌词画刷（其余控件通过 DynamicResource 自动更新）。</summary>
    public void RefreshTheme()
    {
        Lyrics.RefreshBrushes();
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        ApplyLyricsSettings();
    }

    private void ApplyLyricsSettings()
    {
        var s = _settings.Settings;
        Lyrics.Configure(23, s.ShowRuby, true, true);
    }

    private void UpdateTrackInfo()
    {
        var track = _playback.CurrentTrack;
        if (track == null)
        {
            TitleText.Text = string.Empty;
            ArtistText.Text = string.Empty;
            AlbumText.Text = string.Empty;
            TitleText.Visibility = Visibility.Collapsed;
            ArtistText.Visibility = Visibility.Collapsed;
            AlbumText.Visibility = Visibility.Collapsed;
            CoverBrush.ImageSource = null;
            BackdropImage.Source = null;
            BackdropImage.Visibility = Visibility.Collapsed;
            ChooseLyricsButton.Visibility = Visibility.Collapsed;
            return;
        }

        ChooseLyricsButton.Visibility = Visibility.Visible;
        TitleText.Visibility = Visibility.Visible;
        ArtistText.Visibility = Visibility.Visible;
        AlbumText.Visibility = Visibility.Visible;
        TitleText.Text = track.DisplayTitle;
        ArtistText.Text = track.DisplayArtist;
        AlbumText.Text = track.DisplayAlbum;

        var image = CoverLoader.Load(track.CoverPath);
        CoverBrush.ImageSource = image;
        BackdropImage.Source = image;
        BackdropImage.Visibility = image == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnLyricsChanged()
    {
        var state = _playback.Lyrics;
        LyricsBadgeText.Text = _playback.LyricsSourceText;
        LyricsBadge.Visibility = string.IsNullOrWhiteSpace(LyricsBadgeText.Text) ? Visibility.Collapsed : Visibility.Visible;

        var showEmpty = !_playback.HasTrack;
        var showLoading = _playback.HasTrack && state.IsLoading;
        var showLyrics = _playback.HasTrack && !state.IsLoading && state.HasLyrics;
        var showNoLyrics = _playback.HasTrack && !state.IsLoading && !state.HasLyrics;

        EmptyPanel.Visibility = showEmpty ? Visibility.Visible : Visibility.Collapsed;
        LoadingPanel.Visibility = showLoading ? Visibility.Visible : Visibility.Collapsed;
        NoLyricsPanel.Visibility = showNoLyrics ? Visibility.Visible : Visibility.Collapsed;
        Lyrics.Visibility = showLyrics ? Visibility.Visible : Visibility.Collapsed;

        if (showLyrics)
        {
            Lyrics.SetDocument(state.Document);
            Lyrics.UpdatePosition(_playback.Position, _settings.Settings.LyricOffsetMs);
        }
        else
        {
            Lyrics.SetDocument(null);
        }
    }

    private void OnPositionChanged()
    {
        if (_playback.HasLyrics)
        {
            Lyrics.UpdatePosition(_playback.Position, _settings.Settings.LyricOffsetMs);
        }
    }

    private async void ChooseLyrics_Click(object sender, RoutedEventArgs e)
    {
        var track = _playback.CurrentTrack;
        var owner = Window.GetWindow(this);
        if (track == null || owner == null)
        {
            return;
        }

        var option = LyricsPickerDialog.Show(owner, _services, track);
        if (option == null)
        {
            return;
        }

        var trackId = track.Id;
        var document = await _playback.ApplyLyricsSelectionAsync(option);
        if (_playback.CurrentTrack?.Id != trackId)
        {
            return;
        }

        if (option.Kind == LyricsOptionKind.Auto)
        {
            _services.Main.Notify(document == null ? "已恢复自动选择歌词（未找到歌词）" : "已恢复自动选择歌词");
            return;
        }

        if (document == null)
        {
            _services.Main.Notify($"已选择「{option.SourceLabel}」，但未能获取到歌词");
            return;
        }

        var description = LyricsService.DescribeDocument(document);
        var sourceName = option.Kind == LyricsOptionKind.CustomFile ? "本地歌词文件" : document.SourceDisplayName;
        if (LyricsSelectionKey.MatchesSource(track.LyricSelection, document.Source))
        {
            _services.Main.Notify($"已切换歌词来源：{sourceName} · {description}");
        }
        else
        {
            _services.Main.Notify($"所选歌词来源不可用，已回落到 {sourceName} · {description}");
        }
    }
}
