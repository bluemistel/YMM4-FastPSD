using FastPsd.Core.Settings;
using YMM4FastPsd.Parameters;

namespace YMM4FastPsd.UI;

/// <summary>差分を持つパラメーター（立ち絵アイテム・表情アイテム）</summary>
internal interface IOverridesOwner
{
    string OverridesJson { get; set; }
    LayerOverrides GetOverrides();
}

/// <summary>設定セットの取得・作成など、画面どうしで共通の処理</summary>
internal static class EditorContext
{
    /// <summary>キャラの設定セット（なければ null）</summary>
    public static SettingSet? GetSet(FastPsdCharacterParameter cp)
    {
        if (string.IsNullOrEmpty(cp.FilePath)) return null;
        return SettingsStore.Get(cp.FilePath).File.Find(cp.SettingSetId);
    }

    /// <summary>キャラの設定セットを変更する。まだなければ新しく作ってキャラに割り当てる。</summary>
    public static void UpdateSet(FastPsdCharacterParameter cp, Action<SettingSet> change)
    {
        var path = cp.FilePath;
        if (string.IsNullOrEmpty(path)) return;
        string? createdId = null;
        SettingsStore.Update(path, f =>
        {
            var set = f.Find(cp.SettingSetId);
            if (set == null)
            {
                set = new SettingSet { Name = NewSetName(f) };
                f.SettingSets.Add(set);
                createdId = set.Id;
            }
            change(set);
        });
        if (createdId != null) cp.SettingSetId = createdId;
    }

    public static string NewSetName(SettingsFile f)
    {
        for (int i = 1; ; i++)
        {
            var name = $"設定セット{i}";
            if (f.SettingSets.All(s => s.Name != name)) return name;
        }
    }
}
