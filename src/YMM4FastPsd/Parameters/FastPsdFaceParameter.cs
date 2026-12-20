using System.ComponentModel.DataAnnotations;
using FastPsd.Core.Settings;
using FastPsd.Core.State;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.ItemEditor.CustomVisibilityAttributes;
using YukkuriMovieMaker.Plugin.Tachie;

namespace YMM4FastPsd.Parameters;

/// <summary>
/// 表情・ボイスアイテムの「口パク」。保存される値を変えないよう、v0.1.4 までの 0〜2 はそのままにして、母音優先は 3 に追加した。
/// 一覧の並びは Display の Order で決める（音量優先・母音優先・常に開く・常に閉じる）。
/// </summary>
public enum MouthModeSetting
{
    /// <summary>v0.1.4 までの「通常」</summary>
    [Display(Name = "音量優先", Order = 0)]
    Normal = 0,
    [Display(Name = "常に開く", Order = 2)]
    AlwaysOpen = 1,
    [Display(Name = "常に閉じる", Order = 3)]
    AlwaysClosed = 2,
    [Display(Name = "母音優先", Order = 1)]
    VowelPriority = 3,
}

/// <summary>表情アイテム・ボイスアイテムに保存する設定</summary>
public sealed class FastPsdFaceParameter : TachieFaceParameterBase, YMM4FastPsd.UI.IOverridesOwner, ILayerOptionsOwner
{
    // v1.4.0。保存されていない（v1.3.1 以前の）アイテムは、初期値のオンとして読む（ユーザーの選択）。
    [Display(Name = "表情を変更", Description = "オン: このアイテムの表情（下のレイヤー欄に見えているもの。差分を変えていなければ PSD の保存状態）を使う\nオフ: 表情は変えない（立ち絵アイテムの表情か、継続中の表情のまま）", Order = 0)]
    [ToggleSlider]
    public bool ChangeFace { get => changeFace; set => Set(ref changeFace, value); }
    bool changeFace = true;

    // v1.4.0。保存されていないアイテムはオフ。「表情を変更」がオンのときだけ出す（ユーザーの選択）。
    [Display(Name = "表情を継続", Description = "オン: このアイテムが終わった後も、同じ立ち絵アイテムの中で、そのキャラの次の「表情を変更」がオンの表情・ボイスアイテムが来るまで、この表情（口パク・反転・ルールも）を続ける", Order = 1)]
    [ToggleSlider]
    [ShowPropertyEditorWhen(nameof(ChangeFace), true)]
    public bool KeepFace { get => keepFace; set => Set(ref keepFace, value); }
    bool keepFace;

    [Display(Name = "口パク", Description = "音量優先: 声の大きさで動かす（母音口パクだけを設定した口は母音で動かす） / 母音優先: 母音で口を切り替える（音量の口パクだけを設定した口は声の大きさで動かす） / 常に開く / 常に閉じる", Order = 2)]
    [EnumComboBox]
    public MouthModeSetting MouthMode { get => mouthMode; set => Set(ref mouthMode, value); }
    MouthModeSetting mouthMode = MouthModeSetting.Normal;

    // v1.4.5: 「立ち絵アイテムに合わせる」を足した（FaceFlipSetting）。新しいキャラクターの表情の初期値はこれ（FastPsdTachiePlugin.CreateFaceParameter）。
    // 今あるキャラクターの初期値は変えない（ユーザーの選択。キャラクター設定で選んでもらう）。
    [Display(Name = "反転", Description = LayerOptions.FaceFlipDescription, Order = 3)]
    [EnumComboBox]
    public FaceFlipSetting Flip { get => flip; set => Set(ref flip, value); }
    FaceFlipSetting flip = FaceFlipSetting.None;

    /// <summary>レイヤー欄の表示用。立ち絵アイテムが分からないので、「立ち絵アイテムに合わせる」は「なし」として見せる</summary>
    FlipSetting ILayerOptionsOwner.Flip => Flip.Resolve(FlipSetting.None);

    [Display(Name = "「*」ルール", Description = "同じフォルダ内で名前が「*」で始まる要素は、1つだけ表示します", Order = 4)]
    [ToggleSlider]
    public bool AsteriskRule { get => asteriskRule; set => Set(ref asteriskRule, value); }
    bool asteriskRule = true;

    [Display(Name = "「!」ルール", Description = "名前が「!」で始まる要素は、常に表示します（反転用の要素は除く）", Order = 5)]
    [ToggleSlider]
    public bool ExclamationRule { get => exclamationRule; set => Set(ref exclamationRule, value); }
    bool exclamationRule = true;

    [Display(Name = "「:flip」ルール", Description = "名前の末尾が「:flipx」「:flipy」「:flipxy」の要素を、反転したときだけ使う反転用として扱います（PSDTool と同じ）。オフなら普通の要素です", Order = 6)]
    [ToggleSlider]
    public bool FlipRule { get => flipRule; set => Set(ref flipRule, value); }
    bool flipRule = true;

    [Display(Name = "フォルダのクリッピング", Description = "オフ: Photoshop準拠（フォルダ自体のクリッピングを無視）\nオン: CLIP STUDIO PAINT準拠（適用）", Order = 7)]
    [ToggleSlider]
    public bool ApplyFolderClipping { get => applyFolderClipping; set => Set(ref applyFolderClipping, value); }
    bool applyFolderClipping;

    /// <summary>レイヤーの差分（変更した部分だけ）。編集はレイヤーツリーの画面から行う。</summary>
    // 名前を空にすると、YMM4 の設定欄は名前の列（80px）を消して、この欄を左端まで広げる（v1.2.0。ユーザーの選択）。
    // 説明は「レイヤー」タブの見出しに出す（LayerTreeEditor）。
    [System.ComponentModel.DataAnnotations.Display(Name = "", Order = 10)]
    [YMM4FastPsd.UI.LayerTreeEditor]
    public string OverridesJson { get => overridesJson; set => Set(ref overridesJson, value); }
    string overridesJson = "";

    LayerOverrides? cache;
    string? cacheJson;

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

    public MouthMode GetMouthMode() => mouthMode switch
    {
        MouthModeSetting.AlwaysOpen => FastPsd.Core.State.MouthMode.AlwaysOpen,
        MouthModeSetting.AlwaysClosed => FastPsd.Core.State.MouthMode.AlwaysClosed,
        MouthModeSetting.VowelPriority => FastPsd.Core.State.MouthMode.VowelPriority,
        _ => FastPsd.Core.State.MouthMode.VolumePriority,
    };

    protected override IEnumerable<IAnimatable> GetAnimatables() => [];
}
