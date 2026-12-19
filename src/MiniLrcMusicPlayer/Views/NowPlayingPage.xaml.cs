using System.Windows;
using System.Windows.Controls;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Services;

namespace MiniLrcMusicPlayer.Views;

public partial class NowPlayingPage : UserControl
{
    private readonly PlaybackService _playback;
    private readonly SettingsService _settings;

    public NowPlayingPage(AppServices services)
    {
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
            return;
        }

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
}
