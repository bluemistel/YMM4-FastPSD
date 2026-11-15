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

    [Display(Name = "「*」ルールを適用", Description = "同じフォルダ内で名前が「*」で始まる要素は、1つだけ表示します", Order = 10)]
    [ToggleSlider]
    public bool AsteriskRule { get => asteriskRule; set => Set(ref asteriskRule, value); }
    bool asteriskRule = true;

    [Display(Name = "「!」ルールを適用", Description = "名前が「!」で始まる要素は、常に表示します", Order = 11)]
    [ToggleSlider]
    public bool ExclamationRule { get => exclamationRule; set => Set(ref exclamationRule, value); }
    bool exclamationRule = true;

    [Display(Name = "フォルダのクリッピングを適用", Description = "オフ: Photoshop準拠（フォルダ自体のクリッピングを無視）\nオン: CLIP STUDIO PAINT準拠（適用）", Order = 12)]
    [ToggleSlider]
    public bool ApplyFolderClipping { get => applyFolderClipping; set => Set(ref applyFolderClipping, value); }
    bool applyFolderClipping;

    /// <summary>このキャラが使う設定セット（-ymmfastpsd.json の中）のID</summary>
    [Display(Name = "設定セット", Description = "プリセット・口パク・目パチ・スライダー化の設定（キャラごと）", Order = 20)]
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

    public IEnumerable<TimelineResource> GetResources() => [];
}
