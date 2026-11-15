using System.ComponentModel.DataAnnotations;
using FastPsd.Core.Settings;
using FastPsd.Core.State;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Plugin.Tachie;

namespace YMM4FastPsd.Parameters;

public enum MouthModeSetting
{
    [Display(Name = "通常")]
    Normal,
    [Display(Name = "常に開く")]
    AlwaysOpen,
    [Display(Name = "常に閉じる")]
    AlwaysClosed,
}

/// <summary>表情アイテム・ボイスアイテムに保存する設定</summary>
public sealed class FastPsdFaceParameter : TachieFaceParameterBase, YMM4FastPsd.UI.IOverridesOwner
{
    [Display(Name = "口パク", Description = "通常: 声に合わせて動かす / 常に開く / 常に閉じる", Order = 0)]
    [EnumComboBox]
    public MouthModeSetting MouthMode { get => mouthMode; set => Set(ref mouthMode, value); }
    MouthModeSetting mouthMode = MouthModeSetting.Normal;

    /// <summary>レイヤーの差分（変更した部分だけ）。編集はレイヤーツリーの画面から行う。</summary>
    [System.ComponentModel.DataAnnotations.Display(Name = "レイヤー", Description = "レイヤーの表示・プリセット・スライダー。右クリックで口パク・目パチ・スライダー化を設定できます", Order = 10)]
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
        _ => FastPsd.Core.State.MouthMode.Normal,
    };

    protected override IEnumerable<IAnimatable> GetAnimatables() => [];
}
