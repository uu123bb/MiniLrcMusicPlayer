using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using MiniLrcMusicPlayer.Core.Models;
using Wpf.Ui.Controls;

namespace MiniLrcMusicPlayer.Views;

public partial class TrackPickerDialog : FluentWindow
{
    public sealed class PickerItem : ObservableObject
    {
        private bool _isSelected;

        public PickerItem(Track track)
        {
            Track = track;
        }

        public Track Track { get; }
        public string Title => Track.DisplayTitle;
        public string Artist => Track.DisplayArtist;
        public string? CoverPath => Track.CoverPath;

        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
    }

    private readonly ObservableCollection<PickerItem> _items = [];
    private readonly bool _multiSelect;
    private bool _syncing;

    public IReadOnlyList<string> SelectedTrackIds { get; private set; } = [];

    public TrackPickerDialog(string title, string hint, IEnumerable<Track> tracks, bool multiSelect, string confirmText = "确定")
    {
        _multiSelect = multiSelect;
        InitializeComponent();
        Bar.Title = title;
        Title = title;
        HintText.Text = hint;
        ConfirmButton.Content = confirmText;

        foreach (var track in tracks)
        {
            var item = new PickerItem(track);
            item.PropertyChanged += OnItemPropertyChanged;
            _items.Add(item);
        }

        TrackList.ItemsSource = _items;
        UpdateCount();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncing || e.PropertyName != nameof(PickerItem.IsSelected) || sender is not PickerItem changed)
        {
            return;
        }

        if (!_multiSelect && changed.IsSelected)
        {
            _syncing = true;
            foreach (var item in _items)
            {
                if (!ReferenceEquals(item, changed))
                {
                    item.IsSelected = false;
                }
            }

            _syncing = false;
        }

        UpdateCount();
    }

    private void UpdateCount()
    {
        var count = _items.Count(i => i.IsSelected);
        CountText.Text = count > 0 ? $"已选择 {count} 首" : $"共 {_items.Count} 首";
        ConfirmButton.IsEnabled = count > 0;
    }

    private void ItemCheckBox_Click(object sender, RoutedEventArgs e)
    {
        // 绑定在 Click 之后更新；这里只需在单选模式下立即刷新其他项状态（PropertyChanged 已处理）。
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        SelectedTrackIds = _items.Where(i => i.IsSelected).Select(i => i.Track.Id).ToList();
        if (SelectedTrackIds.Count == 0)
        {
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>弹出选择对话框；取消时返回 null。</summary>
    public static IReadOnlyList<string>? Show(
        Window owner,
        string title,
        string hint,
        IEnumerable<Track> tracks,
        bool multiSelect,
        string confirmText = "确定")
    {
        var dialog = new TrackPickerDialog(title, hint, tracks, multiSelect, confirmText) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.SelectedTrackIds : null;
    }
}
