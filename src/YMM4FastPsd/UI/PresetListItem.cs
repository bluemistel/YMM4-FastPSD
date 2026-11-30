namespace YMM4FastPsd.UI;

/// <summary>プリセットの一覧の1項目（表示用。WPF のバインディングで読むので public）</summary>
public sealed class PresetListItem
{
    public required string Name { get; init; }
    public bool Favorite { get; init; }
}

/// <summary>
/// スライダーの差分のプルダウンの1項目（v1.2.0。表示用。WPF のバインディングで読むので public）。
/// サムネイルは後から届くことがあるので、変わったら知らせる。
/// </summary>
public sealed class SliderChoice : System.ComponentModel.INotifyPropertyChanged
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    /// <summary>フォルダの中での番号（上から 0, 1, 2…。スライダー・番号の欄と同じ）</summary>
    public int Index { get; init; }
    public bool Favorite { get; init; }
    public bool IsGroup { get; init; }
    internal FastPsd.Core.Psd.PsdLayer? Layer { get; init; }

    System.Windows.Media.ImageSource? _thumbnail;
    public System.Windows.Media.ImageSource? Thumbnail
    {
        get => _thumbnail;
        set { if (_thumbnail != value) { _thumbnail = value; PropertyChanged?.Invoke(this, new(nameof(Thumbnail))); } }
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}
