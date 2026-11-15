using System.Windows;
using System.Windows.Controls;
using FastPsd.Core.Thumbnails;
using YukkuriMovieMaker.Plugin;

namespace YMM4FastPsd;

/// <summary>プラグイン全体の設定（YMM4 の設定画面に表示）</summary>
public sealed class FastPsdPluginSettings : SettingsBase<FastPsdPluginSettings>
{
    /// <summary>「設定」→「立ち絵」。YMM4 の更新で番号がずれても困らないよう、名前で引く（v0.1.9）</summary>
    public override SettingsCategory Category => Ymm4Enum.ByName("Tachie", SettingsCategory.Tachie);
    public override string Name => "高速PSD立ち絵";
    public override bool HasSettingView => true;
    public override object SettingView => new SettingsView(this);

    /// <summary>サムネイルキャッシュの保存場所。空なら既定（%LOCALAPPDATA%\YMM4FastPsd\Cache）</summary>
    public string CacheDirectory { get => cacheDirectory; set => Set(ref cacheDirectory, value); }
    string cacheDirectory = "";

    /// <summary>
    /// YMM4 が設定を読み込んだ直後に呼ぶ。この時点ではまだ Default が設定されていない（静的初期化の途中）ので、
    /// Default ではなく自分自身の値を使う。
    /// </summary>
    public override void Initialize()
    {
        Apply(CacheDirectory);
        FastPsdLog.Verbose = VerboseLog;
        LipSyncRecorder.Enabled = LipSyncLog;
        Bake = BakeComposite;
    }

    /// <summary>
    /// 合成結果を1枚の画像に焼き付けるか。
    /// オン: 表示が変わったときに1回だけ重ねる（毎フレームのGPUの負荷が小さい。口パク・目パチで行き来する状態も使い回す）。
    /// オフ: 毎フレームGPUがレイヤーを重ねる（v0.1.1 までの方式。比較用）。
    /// </summary>
    public bool BakeComposite { get => bakeComposite; set { if (Set(ref bakeComposite, value)) Bake = value; } }
    bool bakeComposite = true;

    /// <summary>描画スレッドから読む値（設定の読み込み前でも使えるように静的に持つ）</summary>
    internal static volatile bool Bake = true;

    /// <summary>詳細ログを出力するか（不具合の調査用）</summary>
    public bool VerboseLog { get => verboseLog; set { if (Set(ref verboseLog, value)) FastPsdLog.Verbose = value; } }
    bool verboseLog = false;

    /// <summary>口パクの入力（声があるあいだの毎フレームの値）を lipsync-yyyyMMdd.log に記録するか（不具合の調査用）</summary>
    public bool LipSyncLog { get => lipSyncLog; set { if (Set(ref lipSyncLog, value)) LipSyncRecorder.Enabled = value; } }
    bool lipSyncLog = false;

    public static void ApplyCacheDirectory()
    {
        try { Apply(Default?.CacheDirectory); }
        catch (Exception) { Apply(null); } // 設定を読めなくてもサムネイルは既定の場所で作る
    }

    static void Apply(string? dir) =>
        ThumbnailCache.Directory = string.IsNullOrWhiteSpace(dir) ? ThumbnailCache.DefaultDirectory : dir;

    sealed class SettingsView : UserControl
    {
        public SettingsView(FastPsdPluginSettings settings)
        {
            var panel = new StackPanel { Margin = new Thickness(8) };
            var bake = new CheckBox { Content = "合成結果を1枚の画像にまとめる（おすすめ）", IsChecked = settings.BakeComposite };
            bake.Checked += (_, _) => settings.BakeComposite = true;
            bake.Unchecked += (_, _) => settings.BakeComposite = false;
            panel.Children.Add(bake);
            panel.Children.Add(new TextBlock
            {
                Text = "オン: 表示が変わったときに1回だけレイヤーを重ね、その画像を使い回します。口パク・目パチで行き来する口や目の状態も覚えておくので、2回目からは重ね直しません。\n" +
                       "オフ: 毎フレーム、GPUでレイヤーを重ねます（以前の方式。速さの比較用）。",
                Opacity = 0.7, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap,
            });
            panel.Children.Add(new Separator { Margin = new Thickness(0, 12, 0, 8) });
            panel.Children.Add(new TextBlock { Text = "サムネイルキャッシュの保存場所（空欄で既定の場所）", Margin = new Thickness(0, 0, 0, 4) });
            var box = new TextBox { Text = settings.CacheDirectory };
            box.LostFocus += (_, _) => { settings.CacheDirectory = box.Text.Trim(); ApplyCacheDirectory(); };
            panel.Children.Add(box);
            panel.Children.Add(new TextBlock { Text = $"既定の場所: {ThumbnailCache.DefaultDirectory}\n高速PSD図形で作ったサムネイルがあれば、それも読み込みます（図形側のファイルは変更しません）。", Opacity = 0.7, Margin = new Thickness(0, 2, 0, 8), TextWrapping = TextWrapping.Wrap });

            var size = new TextBlock { Margin = new Thickness(0, 0, 0, 4) };
            void UpdateSize() { ApplyCacheDirectory(); size.Text = $"現在のキャッシュ: {ThumbnailCache.TotalBytes() / 1048576.0:F1} MB"; }
            UpdateSize();
            panel.Children.Add(size);
            var clear = new Button { Content = "キャッシュを削除", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 2, 12, 2) };
            clear.Click += (_, _) =>
            {
                var bytes = ThumbnailCache.Clear();
                UpdateSize();
                MessageBox.Show($"{bytes / 1048576.0:F1} MB を削除しました。サムネイルは次にレイヤー画面を開いたときに作り直されます。", "高速PSD立ち絵");
            };
            panel.Children.Add(clear);

            panel.Children.Add(new Separator { Margin = new Thickness(0, 12, 0, 8) });
            var verbose = new CheckBox { Content = "詳細ログを出力する（不具合の調査用）", IsChecked = settings.VerboseLog };
            verbose.Checked += (_, _) => settings.VerboseLog = true;
            verbose.Unchecked += (_, _) => settings.VerboseLog = false;
            panel.Children.Add(verbose);
            var lip = new CheckBox { Content = "口パクの入力を記録する（不具合の調査用）", IsChecked = settings.LipSyncLog, Margin = new Thickness(0, 4, 0, 0) };
            lip.Checked += (_, _) => settings.LipSyncLog = true;
            lip.Unchecked += (_, _) => settings.LipSyncLog = false;
            panel.Children.Add(lip);
            panel.Children.Add(new TextBlock
            {
                Text = "声があるあいだ、YMM4から渡された値と口パクの判定を1フレームごとに記録し、セリフ1つ分ずつ lipsync-日付.log に書きます。調べ終わったらオフにしてください。",
                Opacity = 0.7, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap,
            });
            panel.Children.Add(new TextBlock { Text = $"ログの場所: {FastPsdLog.Directory}（エラーはYMM4本体のログにも出ます）", Opacity = 0.7, Margin = new Thickness(0, 2, 0, 4), TextWrapping = TextWrapping.Wrap });
            var open = new Button { Content = "ログフォルダを開く", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 2, 12, 2) };
            open.Click += (_, _) =>
            {
                System.IO.Directory.CreateDirectory(FastPsdLog.Directory);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = FastPsdLog.Directory, UseShellExecute = true });
            };
            panel.Children.Add(open);
            Content = panel;
        }
    }
}
