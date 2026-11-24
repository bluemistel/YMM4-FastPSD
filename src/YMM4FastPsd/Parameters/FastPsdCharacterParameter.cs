using System.ComponentModel.DataAnnotations;
using FastPsd.Core.Settings;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Plugin.Tachie;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Settings;

namespace YMM4FastPsd.Parameters;

/// <summary>キャラクター設定に保存する立ち絵の設定</summary>
public sealed class FastPsdCharacterParameter : TachieCharacterParameterBase, IFileItem
{
    [Display(Name = "PSDファイル", Description = "立ち絵に使うPSDファイル（.psb には対応していません）", Order = 0)]
    [FileSelector(FileGroupType.None, FileType = FileType.None, ShowThumbnail = false,
        CustomFilterName = "PSDファイル", CustomFilterValue = "*.psd", PropertyEditorSize = PropertyEditorSize.FullWidth)]
    public string? FilePath { get => filePath; set => Set(ref filePath, value); }
    string? filePath;

    // 「*」「!」ルールとフォルダのクリッピングは、v0.1.6 からアイテムごとの設定（ILayerOptionsOwner）。
    // 古いプロジェクトに残っている値は読まずに捨てる（引き継がない仕様）。

    /// <summary>このキャラが使う設定セット（-ymmfastpsd.json の中）のID</summary>
    [Display(Name = "設定セット", Description = "プリセット・口パク・母音口パク・目パチ・スライダー化の設定（キャラごと）", Order = 20)]
    [YMM4FastPsd.UI.SettingSetEditor]
    public string? SettingSetId { get => settingSetId; set => Set(ref settingSetId, value); }
    string? settingSetId;

    public IEnumerable<string> GetFiles()
    {
        if (string.IsNullOrEmpty(FilePath)) yield break;
        yield return FilePath;
        var json = SettingsFile.PathFor(FilePath);
        if (File.Exists(json)) yield return json;
    }

    public void ReplaceFile(string from, string to)
    {
        if (string.Equals(FilePath, from, StringComparison.OrdinalIgnoreCase)) FilePath = to;
    }

    /// <summary>
    /// 使用素材一覧に PSD を立ち絵の素材として出す（v1.1.2）。
    /// PSD のパス（ファイル名・フォルダ名）に作品ID（sm・im・nc など）があれば、YMM4 がそれを拾って親作品一覧にも入れる。
    /// 標準の PSD 立ち絵（PsdTachieCharacterParameter）と同じ書き方。
    /// </summary>
    public IEnumerable<TimelineResource> GetResources()
    {
        if (TimelineResource.TryParseFromPath(FilePath, TachieResourceType, out var resource))
            yield return resource;
    }

    /// <summary>YMM4 の更新で番号がずれても困らないよう、名前で引く（v1.1.2）</summary>
    static readonly TimelineResourceType TachieResourceType = Ymm4Enum.ByName("Tachie", TimelineResourceType.Tachie);
}
