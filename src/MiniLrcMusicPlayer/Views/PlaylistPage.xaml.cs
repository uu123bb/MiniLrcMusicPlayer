using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using MiniLrcMusicPlayer.Services;
using MiniLrcMusicPlayer.ViewModels;

namespace MiniLrcMusicPlayer.Views;

public partial class PlaylistPage : UserControl
{
    private readonly AppServices _services;
    private readonly MainViewModel _vm;

    public PlaylistPage(AppServices services)
    {
        _services = services;
        _vm = services.Main;
        InitializeComponent();
        DataContext = _vm;
    }

    private Window? HostWindow => Window.GetWindow(this);

    private void PlayAll_Click(object sender, RoutedEventArgs e) => _vm.PlayAllCurrentPlaylist();

    private void AddTracks_Click(object sender, RoutedEventArgs e)
    {
        var playlist = _vm.CurrentPlaylist;
        if (playlist == null)
        {
            return;
        }

        var existing = playlist.TrackIds.ToHashSet();
        var candidates = _services.Library.Tracks.Where(t => !existing.Contains(t.Id)).ToList();
        if (candidates.Count == 0)
        {
            _vm.Notify("音乐库中没有可添加的新曲目");
            return;
        }

        var selected = TrackPickerDialog.Show(
            HostWindow!,
            "添加曲目到播放列表",
            $"勾选要加入「{playlist.Name}」的曲目（共 {candidates.Count} 首可选）",
            candidates,
            multiSelect: true,
            confirmText: "添加");

        if (selected is { Count: > 0 })
        {
            _vm.AddTracksToPlaylist(playlist.Id, selected);
        }
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        var playlist = _vm.CurrentPlaylist;
        if (playlist == null)
        {
            return;
        }

        var name = TextInputDialog.Show(HostWindow!, "重命名播放列表", "输入新的播放列表名称：", playlist.Name);
        if (!string.IsNullOrWhiteSpace(name))
        {
            _vm.RenameCurrentPlaylist(name);
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var playlist = _vm.CurrentPlaylist;
        if (playlist == null)
        {
            return;
        }

        var result = MessageBox.Show(
            $"确定要删除播放列表「{playlist.Name}」吗？\n（不会删除音乐库中的曲目）",
            "删除播放列表",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            _vm.DeleteCurrentPlaylist();
        }
    }

    private void CoverButton_Click(object sender, RoutedEventArgs e)
    {
        var playlist = _vm.CurrentPlaylist;
        if (playlist == null)
        {
            return;
        }

        var menu = new ContextMenu
        {
            PlacementTarget = CoverButton,
            Placement = PlacementMode.Bottom,
        };

        var fromImage = new MenuItem { Header = "选择图片…" };
        fromImage.Click += (_, _) => PickCoverFromImage();
        menu.Items.Add(fromImage);

        var fromTrack = new MenuItem
        {
            Header = "使用列表内曲目的封面…",
            IsEnabled = _vm.PlaylistRows.Count > 0,
        };
        fromTrack.Click += (_, _) => PickCoverFromTrack();
        menu.Items.Add(fromTrack);

        menu.Items.Add(new Separator());
        var clear = new MenuItem { Header = "恢复默认封面" };
        clear.Click += (_, _) => _vm.ClearPlaylistCover();
        menu.Items.Add(clear);

        menu.IsOpen = true;
    }

    private void PickCoverFromImage()
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择播放列表封面图片",
            Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp|所有文件|*.*",
            Multiselect = false,
        };

        if (dialog.ShowDialog() == true)
        {
            _vm.SetPlaylistCoverFromImage(dialog.FileName);
        }
    }

    private void PickCoverFromTrack()
    {
        var tracks = _vm.PlaylistRows.Select(r => r.Track).ToList();
        if (tracks.Count == 0)
        {
            return;
        }

        var picked = TrackPickerDialog.Show(
            HostWindow!,
            "选择封面曲目",
            "从播放列表中挑选一首曲目，使用它的封面作为播放列表封面：",
            tracks,
            multiSelect: false,
            confirmText: "设为封面");

        if (picked is { Count: > 0 })
        {
            _vm.SetPlaylistCoverFromTrack(picked[0]);
        }
    }

    private void TrackList_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        var row = FindRow(source);

        if (_vm.IsPlaylistBatch)
        {
            if (row != null && !IsInsideCheckBox(source) && e.ClickCount == 1)
            {
                // 批量模式下点击行任意位置切换勾选；点在复选框上时交给复选框自身处理。
                row.IsChecked = !row.IsChecked;
            }

            if (!IsInsideCheckBox(source))
            {
                e.Handled = true;
            }

            return;
        }

        if (e.ClickCount != 2)
        {
            return;
        }

        // 双击任意一行（含行内文字 / 封面）即在当前列表上下文中播放该曲目。
        if (row != null)
        {
            _vm.PlayPlaylistRow(row);
            e.Handled = true;
        }
    }

    private static bool IsInsideCheckBox(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is CheckBox)
            {
                return true;
            }

            source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    // ------------------------------------------------------------------ 批量操作

    private void PlaylistBatchToggle_Click(object sender, RoutedEventArgs e) => _vm.TogglePlaylistBatch();

    private void PlaylistSelectAll_Click(object sender, RoutedEventArgs e) => _vm.TogglePlaylistSelectAll();

    private void BatchMoveUp_Click(object sender, RoutedEventArgs e) => _vm.MoveCheckedPlaylistTracks(-1);

    private void BatchMoveDown_Click(object sender, RoutedEventArgs e) => _vm.MoveCheckedPlaylistTracks(1);

    private void BatchRemoveFromPlaylist_Click(object sender, RoutedEventArgs e)
    {
        var count = _vm.GetCheckedPlaylistTrackIds().Count;
        if (count == 0)
        {
            return;
        }

        var name = _vm.CurrentPlaylist?.Name ?? "播放列表";
        var result = MessageBox.Show(
            $"确定要从「{name}」移除所选的 {count} 首曲目吗？\n（不会删除音乐库中的曲目）",
            "批量移出播放列表",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            _vm.RemoveCheckedPlaylistTracks();
        }
    }

    private void BatchAddToPlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.GetCheckedPlaylistTrackIds().Count == 0 || sender is not FrameworkElement anchor)
        {
            return;
        }

        var currentId = _vm.CurrentPlaylist?.Id;
        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
        };

        foreach (var item in _vm.Playlists)
        {
            if (item.Id == currentId)
            {
                continue;
            }

            var targetId = item.Id;
            var entry = new MenuItem { Header = $"{item.Name}（{item.TrackCountText}）" };
            entry.Click += (_, _) => _vm.AddCheckedPlaylistTracksToPlaylist(targetId);
            menu.Items.Add(entry);
        }

        if (menu.Items.Count > 0)
        {
            menu.Items.Add(new Separator());
        }

        var create = new MenuItem { Header = "新建播放列表并添加" };
        create.Click += (_, _) => _vm.AddCheckedPlaylistTracksToNewPlaylist();
        menu.Items.Add(create);
        menu.IsOpen = true;
    }

    private static TrackRowViewModel? FindRow(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is FrameworkElement { DataContext: TrackRowViewModel row })
            {
                return row;
            }

            source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private void RowMenu_Play_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is TrackRowViewModel row)
        {
            _vm.PlayPlaylistRow(row);
        }
    }

    private void RowMenu_MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is TrackRowViewModel row)
        {
            _vm.MovePlaylistTrack(row, -1);
        }
    }

    private void RowMenu_MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is TrackRowViewModel row)
        {
            _vm.MovePlaylistTrack(row, 1);
        }
    }

    private void RowMenu_UseAsCover_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is TrackRowViewModel row)
        {
            _vm.SetPlaylistCoverFromTrack(row.Track.Id);
        }
    }

    private void RowMenu_Remove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is TrackRowViewModel row)
        {
            _vm.RemovePlaylistTrack(row);
        }
    }
}
