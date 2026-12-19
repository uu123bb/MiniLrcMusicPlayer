using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using MiniLrcMusicPlayer.Services;
using MiniLrcMusicPlayer.ViewModels;

namespace MiniLrcMusicPlayer.Views;

public partial class LibraryPage : UserControl
{
    private readonly AppServices _services;
    private readonly MainViewModel _vm;

    public LibraryPage(AppServices services)
    {
        _services = services;
        _vm = services.Main;
        InitializeComponent();
        DataContext = _vm;
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择音频文件",
            Multiselect = true,
            Filter = "音频文件|*.mp3;*.flac;*.wav;*.m4a;*.aac;*.wma;*.ogg;*.opus;*.aiff;*.aif|所有文件|*.*",
        };

        if (dialog.ShowDialog() == true)
        {
            _vm.AddFiles(dialog.FileNames);
        }
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择音乐文件夹（包含子文件夹）",
            Multiselect = false,
        };

        if (dialog.ShowDialog() == true)
        {
            _vm.AddFolder(dialog.FolderName);
        }
    }

    private void PlayAll_Click(object sender, RoutedEventArgs e) => _vm.PlayAllLibrary();

    private void TrackList_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        var row = FindRow(source);

        if (_vm.IsLibraryBatch)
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
            _vm.PlayLibraryRow(row);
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

    // ------------------------------------------------------------------ 批量操作

    private void BatchToggle_Click(object sender, RoutedEventArgs e) => _vm.ToggleLibraryBatch();

    private void LibrarySelectAll_Click(object sender, RoutedEventArgs e) => _vm.ToggleLibrarySelectAll();

    private void BatchAddToPlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.GetCheckedLibraryTrackIds().Count == 0 || sender is not FrameworkElement anchor)
        {
            return;
        }

        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
        };

        foreach (var item in _vm.Playlists)
        {
            var playlistId = item.Id;
            var entry = new MenuItem { Header = $"{item.Name}（{item.TrackCountText}）" };
            entry.Click += (_, _) => _vm.AddCheckedLibraryTracksToPlaylist(playlistId);
            menu.Items.Add(entry);
        }

        if (menu.Items.Count > 0)
        {
            menu.Items.Add(new Separator());
        }

        var create = new MenuItem { Header = "新建播放列表并添加" };
        create.Click += (_, _) => _vm.AddCheckedLibraryTracksToNewPlaylist();
        menu.Items.Add(create);
        menu.IsOpen = true;
    }

    private void BatchRemoveFromLibrary_Click(object sender, RoutedEventArgs e)
    {
        var count = _vm.GetCheckedLibraryTrackIds().Count;
        if (count == 0)
        {
            return;
        }

        var result = MessageBox.Show(
            $"确定要从音乐库移除所选的 {count} 首曲目吗？\n（不会删除本地音频文件，同时会从所有播放列表中移除）",
            "批量移除曲目",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            _vm.RemoveCheckedLibraryTracks();
        }
    }

    private void RowMenu_Play_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is TrackRowViewModel row)
        {
            _vm.PlayLibraryRow(row);
        }
    }

    private void RowMenu_RemoveFromLibrary_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is not TrackRowViewModel row)
        {
            return;
        }

        var result = MessageBox.Show(
            $"确定要从音乐库移除「{row.Title}」吗？\n（不会删除本地音频文件，同时会从所有播放列表中移除）",
            "移除曲目",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes)
        {
            _vm.RemoveFromLibrary(row);
        }
    }

    private void RowMenu_AddToPlaylist_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem) is not { DataContext: TrackRowViewModel row } menuItem)
        {
            return;
        }

        var menu = new ContextMenu
        {
            PlacementTarget = menuItem,
            Placement = PlacementMode.MousePoint,
        };

        foreach (var item in _vm.Playlists)
        {
            var playlistId = item.Id;
            var playlistName = item.Name;
            var entry = new MenuItem { Header = $"{playlistName}（{item.TrackCountText}）" };
            entry.Click += (_, _) => _vm.AddTracksToPlaylist(playlistId, [row.Track.Id]);
            menu.Items.Add(entry);
        }

        if (menu.Items.Count > 0)
        {
            menu.Items.Add(new Separator());
        }

        var create = new MenuItem { Header = "新建播放列表并添加" };
        var trackId = row.Track.Id;
        create.Click += (_, _) => _vm.AddTrackToNewPlaylist(trackId);
        menu.Items.Add(create);

        menu.IsOpen = true;
    }
}
