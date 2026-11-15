using System.Reflection;
using System.Windows;
using YMM4FastPsd.Parameters;
using YukkuriMovieMaker.Commons;

namespace YMM4FastPsd.UI;

/// <summary>立ち絵アイテム・表情アイテムの「レイヤー」欄（ツリー・スライダー・プリセット）</summary>
internal sealed class LayerTreeEditorAttribute : PropertyEditorAttribute, IPropertyEditorForTachieParameterAttribute
{
    /// <summary>YMM4 が、編集中のアイテムのキャラクターの立ち絵パラメーターを入れてくれる</summary>
    public object? CharacterParameter { get; set; }

    public LayerTreeEditorAttribute()
    {
        PropertyEditorSize = PropertyEditorSize.FullWidth;
    }

    public override FrameworkElement Create() => new LayerTreeEditor();

    public override void SetBindings(FrameworkElement control, object item, object propertyOwner, PropertyInfo propertyInfo)
    {
        FastPsdLog.Info($"SetBindings レイヤー欄 item={FastPsdLog.Id(item)} owner={FastPsdLog.Id(propertyOwner)} character={FastPsdLog.Id(CharacterParameter)}");
        if (control is not LayerTreeEditor editor) return;
        if (propertyOwner is IOverridesOwner owner)
            editor.Attach(owner, CharacterParameter as FastPsdCharacterParameter);
        else
        {
            editor.Detach();
            FastPsdLog.Error($"レイヤー欄の編集対象が想定外の型です: {propertyOwner?.GetType().FullName}");
        }
    }

    public override void ClearBindings(FrameworkElement control)
    {
        FastPsdLog.Info($"ClearBindings レイヤー欄 {FastPsdLog.Id(control)}");
        if (control is LayerTreeEditor editor) editor.Detach();
    }
}

/// <summary>キャラクター設定の「設定セット」欄</summary>
internal sealed class SettingSetEditorAttribute : PropertyEditorAttribute
{
    public SettingSetEditorAttribute()
    {
        PropertyEditorSize = PropertyEditorSize.FullWidth;
    }

    public override FrameworkElement Create() => new SettingSetEditor();

    public override void SetBindings(FrameworkElement control, object item, object propertyOwner, PropertyInfo propertyInfo)
    {
        if (control is SettingSetEditor editor && propertyOwner is FastPsdCharacterParameter cp) editor.Attach(cp);
    }

    public override void ClearBindings(FrameworkElement control)
    {
        if (control is SettingSetEditor editor) editor.Detach();
    }
}
