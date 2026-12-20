using System.ComponentModel.DataAnnotations;
using FastPsd.Core.State;

namespace YMM4FastPsd.Parameters;

/// <summary>反転（立ち絵アイテム・表情・ボイスアイテム）。保存される値は変えないこと。</summary>
public enum FlipSetting
{
    [Display(Name = "なし", Order = 0)]
    None = 0,
    [Display(Name = "左右", Order = 1)]
    X = 1,
    [Display(Name = "上下", Order = 2)]
    Y = 2,
    [Display(Name = "上下左右", Order = 3)]
    XY = 3,
}

/// <summary>
/// 表情・ボイスアイテムの反転（v1.4.5）。FlipSetting と同じ値に「立ち絵アイテムに合わせる」を足したもの。
/// 立ち絵アイテムの「反転」には出さないので、別の型にしている。保存される値（名前・番号）は FlipSetting と同じなので、前に保存したアイテムもそのまま読める。
/// </summary>
public enum FaceFlipSetting
{
    [Display(Name = "なし", Order = 0)]
    None = 0,
    [Display(Name = "左右", Order = 1)]
    X = 1,
    [Display(Name = "上下", Order = 2)]
    Y = 2,
    [Display(Name = "上下左右", Order = 3)]
    XY = 3,
    [Display(Name = "立ち絵アイテムに合わせる", Order = 4)]
    FollowItem = 4,
}

/// <summary>
/// アイテムごとのレイヤーの扱い（v0.1.6 から。v0.1.5 まではキャラクター設定）。
/// 表示に使うアイテム（表情に使う表情・ボイスアイテム（v1.4.0 から「表情を変更」「表情を継続」で決まる）、なければ立ち絵アイテム）のものを使う。
/// </summary>
internal interface ILayerOptionsOwner
{
    FlipSetting Flip { get; }
    bool AsteriskRule { get; set; }
    bool ExclamationRule { get; set; }
    bool FlipRule { get; }
    bool ApplyFolderClipping { get; }
}

internal static class LayerOptions
{
    public static FlipMode ToMode(this FlipSetting f) => f switch
    {
        FlipSetting.X => FlipMode.X,
        FlipSetting.Y => FlipMode.Y,
        FlipSetting.XY => FlipMode.XY,
        _ => FlipMode.None,
    };

    /// <summary>表情・ボイスアイテムの反転を、立ち絵アイテムの反転（itemFlip）を使って決める（v1.4.5）</summary>
    public static FlipSetting Resolve(this FaceFlipSetting f, FlipSetting itemFlip) => f == FaceFlipSetting.FollowItem ? itemFlip : (FlipSetting)(int)f;

    public static RuleOptions GetRules(this ILayerOptionsOwner? o) => o == null
        ? new RuleOptions()
        : new RuleOptions { Asterisk = o.AsteriskRule, Exclamation = o.ExclamationRule, Flip = o.FlipRule };

    public const string FlipDescription =
        "立ち絵を反転します。「:flip」ルールがオンなら、名前の末尾が「:flipx」（左右）「:flipy」（上下）「:flipxy」（上下左右）の反転用の要素に入れ替えます。" +
        "YMM4 本体の「左右反転」とは別のものなので、一緒に使わないでください（両方オンにすると元の向きに戻ります）";

    public const string FaceFlipDescription = FlipDescription +
        "。「立ち絵アイテムに合わせる」なら、立ち絵アイテムの「反転」と同じ向きにします（立ち絵アイテムの反転を変えると、ついてきます）";
}
