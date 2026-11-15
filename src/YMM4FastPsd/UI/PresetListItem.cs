namespace YMM4FastPsd.UI;

/// <summary>プリセットの一覧の1項目（表示用。WPF のバインディングで読むので public）</summary>
public sealed class PresetListItem
{
    public required string Name { get; init; }
    public bool Favorite { get; init; }
}
