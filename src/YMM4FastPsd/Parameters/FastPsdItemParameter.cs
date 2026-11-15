using FastPsd.Core.Settings;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin.Tachie;

namespace YMM4FastPsd.Parameters;

/// <summary>立ち絵アイテムに保存する設定</summary>
public sealed class FastPsdItemParameter : TachieItemParameterBase, YMM4FastPsd.UI.IOverridesOwner
{
    /// <summary>
    /// レイヤーの差分（変更した部分だけ）を JSON で持つ。
    /// YMM4 がプロジェクトに保存しやすいよう、文字列にしている。編集はレイヤーツリーの画面から行う。
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = "レイヤー", Description = "レイヤーの表示・プリセット・スライダー。右クリックで口パク・目パチ・スライダー化を設定できます", Order = 10)]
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
