using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Services;
using MiniLrcMusicPlayer.ViewModels;
using Wpf.Ui.Controls;

namespace MiniLrcMusicPlayer.Views;

public partial class MainWindow : FluentWindow
{
    private readonly AppServices _services;
    private readonly MainViewModel _vm;
    private readonly NowPlayingPage _nowPlayingPage;
    private readonly LibraryPage _libraryPage;
    private readonly PlaylistPage _playlistPage;
    private readonly SettingsPage _settingsPage;
    private readonly DispatcherTimer _toastTimer;

    private MiniWindow? _miniWindow;
    private bool _syncingNav;
    private bool _syncingPlaylist;
    private bool _syncingSlider;
    private bool _isDraggingProgress;
    private bool _closing;
    private string _appliedTheme = string.Empty;

    public MainWindow(AppServices services)
    {
        _services = services;
        _vm = services.Main;
        InitializeComponent();
        DataContext = _vm;

        RestorePlacement();

        _nowPlayingPage = new NowPlayingPage(services);
        _libraryPage = new LibraryPage(services);
        _playlistPage = new PlaylistPage(services);
        _settingsPage = new SettingsPage(services);
        foreach (UIElement page in new UIElement[] { _nowPlayingPage, _libraryPage, _playlistPage, _settingsPage })
        {
            page.Visibility = Visibility.Collapsed;
            PageHost.Children.Add(page);
        }

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.ToastRequested += message => ShowToast(message);
        _vm.Playlists.CollectionChanged += OnPlaylistsCollectionChanged;
        _services.Playback.PropertyChanged += OnPlaybackPropertyChanged;
        _services.Playback.PositionChanged += OnPositionChanged;
        _services.Settings.Changed += OnSettingsChanged;
        _services.Update.UpdateAvailable += OnUpdateAvailable;
        _appliedTheme = _services.Settings.Settings.Theme;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBorder.Visibility = Visibility.Collapsed;
        };

        UpdateModeUi();
        UpdatePlayPauseIcon();
        ApplySection();
        OnPositionChanged();

        Closing += OnClosing;
        Closed += OnClosed;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    // ------------------------------------------------------------------ 窗口位置与模式

    private void RestorePlacement()
    {
        var placement = _services.Settings.Settings.MainWindow;
        Width = Math.Clamp(placement.Width, MinWidth, 4000);
        Height = Math.Clamp(placement.Height, MinHeight, 3000);

        var area = SystemParameters.WorkArea;
        var left = placement.Left;
        var top = placement.Top;
        if (double.IsNaN(left) || left < area.Left - Width + 120 || left > area.Right - 120)
        {
            left = area.Left + Math.Max(0, (area.Width - Width) / 2);
        }

        if (double.IsNaN(top) || top < area.Top - Height + 80 || top > area.Bottom - 80)
        {
            top = area.Top + Math.Max(0, (area.Height - Height) / 2);
        }

        Left = left;
        Top = top;
        if (placement.IsMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void SaveMainPlacement()
    {
        if (_closing)
        {
            return;
        }

        var maximized = WindowState == WindowState.Maximized;
        var bounds = WindowState == WindowState.Normal
            ? new Rect(Left, Top, Width, Height)
            : RestoreBounds;

        _services.Settings.Update(s =>
        {
            s.MainWindow.Left = bounds.Left;
            s.MainWindow.Top = bounds.Top;
            s.MainWindow.Width = bounds.Width;
            s.MainWindow.Height = bounds.Height;
            s.MainWindow.IsMaximized = maximized;
        });
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        SaveMainPlacement();
        _closing = true;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closing = true;
        _services.Update.UpdateAvailable -= OnUpdateAvailable;
        if (_miniWindow != null)
        {
            _miniWindow.ReturnToMainRequested -= ReturnFromMini;
            _miniWindow.AllowClose = true;
            try
            {
                _miniWindow.Close();
            }
            catch
            {
                // ignore
            }
        }

        Application.Current.Shutdown();
    }

    private void ToggleMiniMode()
    {
        if (_miniWindow is { IsVisible: true })
        {
            ReturnFromMini();
        }
        else
        {
            ShowMiniWindow();
        }
    }

    private void ShowMiniWindow()
    {
        if (_closing)
        {
            return;
        }

        if (_miniWindow == null)
        {
            _miniWindow = new MiniWindow(_services);
            _miniWindow.ReturnToMainRequested += ReturnFromMini;
        }

        SaveMainPlacement();
        Hide();
        _miniWindow.Show();
        _miniWindow.Activate();
    }

    private void ReturnFromMini()
    {
        if (_closing)
        {
            return;
        }

        if (_miniWindow != null)
        {
            _miniWindow.SavePlacement();
            if (_miniWindow.IsVisible)
            {
                _miniWindow.Hide();
            }
        }

        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    // ------------------------------------------------------------------ 导航

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncingNav || sender is not RadioButton { Tag: string tag })
        {
            return;
        }

        switch (tag)
        {
            case "NowPlaying":
                _vm.Navigate(AppSection.NowPlaying);
                break;
            case "Library":
                _vm.Navigate(AppSection.Library);
                break;
            case "Settings":
                _vm.Navigate(AppSection.Settings);
                break;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Section))
        {
            ApplySection();
        }
    }

    private void ApplySection()
    {
        var section = _vm.Section;
        _nowPlayingPage.Visibility = section == AppSection.NowPlaying ? Visibility.Visible : Visibility.Collapsed;
        _libraryPage.Visibility = section == AppSection.Library ? Visibility.Visible : Visibility.Collapsed;
        _playlistPage.Visibility = section == AppSection.Playlist ? Visibility.Visible : Visibility.Collapsed;
        _settingsPage.Visibility = section == AppSection.Settings ? Visibility.Visible : Visibility.Collapsed;

        _syncingNav = true;
        NavNowPlaying.IsChecked = section == AppSection.NowPlaying;
        NavLibrary.IsChecked = section == AppSection.Library;
        NavSettings.IsChecked = section == AppSection.Settings;
        _syncingNav = false;

        SyncPlaylistSelection();
    }

    private void SyncPlaylistSelection()
    {
        _syncingPlaylist = true;
        try
        {
            if (_vm.Section == AppSection.Playlist && _vm.CurrentPlaylist != null)
            {
                var id = _vm.CurrentPlaylist.Id;
                PlaylistList.SelectedItem = _vm.Playlists.FirstOrDefault(p => p.Id == id);
            }
            else
            {
                PlaylistList.SelectedItem = null;
            }
        }
        finally
        {
            _syncingPlaylist = false;
        }
    }

    private void OnPlaylistsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncPlaylistSelection();
    }

    private void PlaylistList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingPlaylist)
        {
            return;
        }

        if (PlaylistList.SelectedItem is PlaylistItemViewModel item)
        {
            _vm.OpenPlaylist(item.Id);
        }
    }

    private void NewPlaylist_Click(object sender, RoutedEventArgs e)
    {
        _vm.CreatePlaylist();
    }

    private void TrackInfo_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Playback.HasTrack)
        {
            _vm.Navigate(AppSection.NowPlaying);
        }
        else
        {
            _vm.Navigate(AppSection.Library);
        }
    }

    // ------------------------------------------------------------------ 播放控制栏

    private void PlayPause_Click(object sender, RoutedEventArgs e) => _services.Playback.TogglePlayPause();

    private void Prev_Click(object sender, RoutedEventArgs e) => _services.Playback.Previous();

    private void Next_Click(object sender, RoutedEventArgs e) => _services.Playback.Next();

    private void Mode_Click(object sender, RoutedEventArgs e) => _services.Playback.CyclePlayMode();

    private void Mini_Click(object sender, RoutedEventArgs e) => ToggleMiniMode();

    private void UpdatePlayPauseIcon()
    {
        PlayPauseIcon.Symbol = _services.Playback.IsPlaying ? SymbolRegular.Pause24 : SymbolRegular.Play24;
    }

    private void UpdateModeUi()
    {
        var playback = _services.Playback;
        ModeIcon.Symbol = playback.Mode switch
        {
            PlayMode.Sequential => SymbolRegular.ArrowRight24,
            PlayMode.Loop => SymbolRegular.ArrowRepeatAll24,
            PlayMode.RepeatOne => SymbolRegular.ArrowRepeat124,
            PlayMode.Shuffle => SymbolRegular.ArrowShuffle24,
            PlayMode.WeightedRandom => SymbolRegular.ArrowSort24,
            _ => SymbolRegular.ArrowRepeatAll24,
        };
        ModeButton.ToolTip = $"播放模式：{playback.ModeDisplayName}（{playback.ModeDescription}）\n点击切换下一种模式";
    }

    private void OnPlaybackPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlaybackService.IsPlaying):
                UpdatePlayPauseIcon();
                break;
            case nameof(PlaybackService.Mode):
            case nameof(PlaybackService.ModeDisplayName):
                UpdateModeUi();
                break;
            case nameof(PlaybackService.Duration):
            case nameof(PlaybackService.DurationSeconds):
            case nameof(PlaybackService.CurrentTrack):
                UpdateSliderBounds();
                break;
        }
    }

    private void UpdateSliderBounds()
    {
        var max = Math.Max(1, _services.Playback.Duration.TotalSeconds);
        if (Math.Abs(ProgressSlider.Maximum - max) > 0.01)
        {
            _syncingSlider = true;
            try
            {
                ProgressSlider.Maximum = max;
            }
            finally
            {
                _syncingSlider = false;
            }
        }
    }

    private void OnPositionChanged()
    {
        if (_isDraggingProgress)
        {
            return;
        }

        var playback = _services.Playback;
        var max = Math.Max(1, playback.Duration.TotalSeconds);
        _syncingSlider = true;
        try
        {
            if (Math.Abs(ProgressSlider.Maximum - max) > 0.01)
            {
                ProgressSlider.Maximum = max;
            }

            ProgressSlider.Value = Math.Clamp(playback.Position.TotalSeconds, 0, max);
        }
        finally
        {
            _syncingSlider = false;
        }
    }

    private void ProgressSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingProgress = true;
    }

    private void ProgressSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingProgress)
        {
            return;
        }

        _isDraggingProgress = false;
        _services.Playback.Seek(TimeSpan.FromSeconds(ProgressSlider.Value));
    }

    private void ProgressSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingSlider || !_isDraggingProgress)
        {
            return;
        }

        // 拖动时仅预览滑块的数值，松开鼠标后再真正跳转
        _ = e;
    }

    // ------------------------------------------------------------------ 主题 / 快捷键 / 提示

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_closing)
        {
            return;
        }

        var theme = _services.Settings.Settings.Theme;
        if (theme == _appliedTheme)
        {
            return;
        }

        _appliedTheme = theme;
        App.ApplyTheme(theme);
        Dispatcher.BeginInvoke(new Action(() => _nowPlayingPage.RefreshTheme()), DispatcherPriority.Background);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // 窗口位于前台时，媒体键也可能以普通按键消息到达（硬件媒体键的主要通路仍是 SMTC）。
        switch (e.Key)
        {
            case Key.MediaPlayPause:
                _services.Playback.TogglePlayPause();
                e.Handled = true;
                return;
            case Key.MediaNextTrack:
                _services.Playback.Next();
                e.Handled = true;
                return;
            case Key.MediaPreviousTrack:
                _services.Playback.Previous();
                e.Handled = true;
                return;
            case Key.MediaStop:
                _services.Playback.Pause();
                e.Handled = true;
                return;
        }

        if (Keyboard.FocusedElement is TextBoxBase or Wpf.Ui.Controls.PasswordBox)
        {
            return;
        }

        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        switch (e.Key)
        {
            case Key.Space:
                _services.Playback.TogglePlayPause();
                e.Handled = true;
                break;
            case Key.M when ctrl:
                ToggleMiniMode();
                e.Handled = true;
                break;
            case Key.Right when ctrl:
                _services.Playback.Next();
                e.Handled = true;
                break;
            case Key.Left when ctrl:
                _services.Playback.Previous();
                e.Handled = true;
                break;
        }
    }

    private void OnUpdateAvailable(string version)
    {
        if (_closing)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnUpdateAvailable(version));
            return;
        }

        ShowToast($"发现新版本 {version}，可在「设置 → 软件更新」中下载安装", 5.0);
    }

    private void ShowToast(string message, double seconds = 2.6)
    {
        if (string.IsNullOrWhiteSpace(message) || _closing)
        {
            return;
        }

        ToastText.Text = message;
        ToastBorder.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(seconds);
        _toastTimer.Start();
    }
}
