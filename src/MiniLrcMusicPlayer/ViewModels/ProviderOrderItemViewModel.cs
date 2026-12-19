using CommunityToolkit.Mvvm.ComponentModel;

namespace MiniLrcMusicPlayer.ViewModels;

/// <summary>设置页「在线歌词来源与顺序」列表的一行：来源说明、启用开关与上移 / 下移。</summary>
public sealed class ProviderOrderItemViewModel : ObservableObject
{
    private readonly SettingsViewModel _owner;
    private bool _isEnabled;

    public ProviderOrderItemViewModel(SettingsViewModel owner, string id, string name, string description, int index, int count)
    {
        _owner = owner;
        Id = id;
        Name = name;
        Description = description;
        Position = index + 1;
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;
        _isEnabled = owner.GetProviderEnabled(id);
    }

    public string Id { get; }
    public string Name { get; }
    public string Description { get; }

    /// <summary>1 起始的当前顺序号。</summary>
    public int Position { get; }

    public bool CanMoveUp { get; }
    public bool CanMoveDown { get; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetProperty(ref _isEnabled, value))
            {
                _owner.SetProviderEnabled(Id, value);
            }
        }
    }

    public void MoveUp() => _owner.MoveProvider(Id, -1);

    public void MoveDown() => _owner.MoveProvider(Id, +1);
}
