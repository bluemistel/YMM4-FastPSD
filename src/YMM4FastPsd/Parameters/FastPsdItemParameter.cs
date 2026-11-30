using System.ComponentModel.DataAnnotations;
using FastPsd.Core.Settings;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Plugin.Tachie;

namespace YMM4FastPsd.Parameters;

/// <summary>立ち絵アイテムに保存する設定</summary>
public sealed class FastPsdItemParameter : TachieItemParameterBase, YMM4FastPsd.UI.IOverridesOwner, ILayerOptionsOwner
{
    /// <summary>
    /// セリフがない時（再生位置にこのキャラのボイスアイテムがない時。YMM4 から届く声の大きさが -1）は、立ち絵を表示しない（v1.1.0）。
    /// 標準の PSD 立ち絵の「セリフがない時に非表示にする」と同じ動き。立ち絵アイテムだけの設定。
    /// 表示名は v1.1.1 で「喋る時のみ表示」に変えた（ユーザーの指定）。保存の名前（HideWhenNoSpeech）は変えていない。
    /// </summary>
    [Display(Name = "喋る時のみ表示", Description = "オンにすると、再生位置にこのキャラのボイスアイテムがある時だけ立ち絵を表示します", Order = 0)]
    [ToggleSlider]
    public bool HideWhenNoSpeech { get => hideWhenNoSpeech; set => Set(ref hideWhenNoSpeech, value); }
    bool hideWhenNoSpeech;

    [Display(Name = "反転", Description = LayerOptions.FlipDescription, Order = 1)]
    [EnumComboBox]
    public FlipSetting Flip { get => flip; set => Set(ref flip, value); }
    FlipSetting flip = FlipSetting.None;

    [Display(Name = "「*」ルールを適用", Description = "同じフォルダ内で名前が「*」で始まる要素は、1つだけ表示します", Order = 2)]
    [ToggleSlider]
    public bool AsteriskRule { get => asteriskRule; set => Set(ref asteriskRule, value); }
    bool asteriskRule = true;

    [Display(Name = "「!」ルールを適用", Description = "名前が「!」で始まる要素は、常に表示します（反転用の要素は除く）", Order = 3)]
    [ToggleSlider]
    public bool ExclamationRule { get => exclamationRule; set => Set(ref exclamationRule, value); }
    bool exclamationRule = true;

    [Display(Name = "「:flip」ルールを適用", Description = "名前の末尾が「:flipx」「:flipy」「:flipxy」の要素を、反転したときだけ使う反転用として扱います（PSDTool と同じ）。オフなら普通の要素です", Order = 4)]
    [ToggleSlider]
    public bool FlipRule { get => flipRule; set => Set(ref flipRule, value); }
    bool flipRule = true;

    [Display(Name = "フォルダのクリッピングを適用", Description = "オフ: Photoshop準拠（フォルダ自体のクリッピングを無視）\nオン: CLIP STUDIO PAINT準拠（適用）", Order = 5)]
    [ToggleSlider]
    public bool ApplyFolderClipping { get => applyFolderClipping; set => Set(ref applyFolderClipping, value); }
    bool applyFolderClipping;

    /// <summary>
    /// レイヤーの差分（変更した部分だけ）を JSON で持つ。
    /// YMM4 がプロジェクトに保存しやすいよう、文字列にしている。編集はレイヤーツリーの画面から行う。
    /// </summary>
    // 名前を空にすると、YMM4 の設定欄は名前の列（80px）を消して、この欄を左端まで広げる（v1.2.0。ユーザーの選択）。
    // 説明は「レイヤー」タブの見出しに出す（LayerTreeEditor）。
    [System.ComponentModel.DataAnnotations.Display(Name = "", Order = 10)]
    [YMM4FastPsd.UI.LayerTreeEditor]
    public string OverridesJson { get => overridesJson; set => Set(ref overridesJson, value); }
    string overridesJson = "";

    /// <summary>目パチの乱数の種。アイテムを作ったときに決まり、同じ画面のキャラが同時にまばたきしないようにする。</summary>
    public int BlinkSeed { get => blinkSeed; set => Set(ref blinkSeed, value); }
    int blinkSeed = Random.Shared.Next();

    LayerOverrides? cache;
    string? cacheJson;

    /// <summary>差分を取り出す（毎フレーム呼ばれるので、JSON が変わったときだけ読み直す）</summary>
    public LayerOverrides GetOverrides()
    {
        var json = overridesJson;
        if (cache == null || !ReferenceEquals(json, cacheJson))
        {
            cache = LayerOverrides.FromJson(json);
            cacheJson = json;
        }
        return cache;
    }

    protected override IEnumerable<IAnimatable> GetAnimatables() => [];
}
