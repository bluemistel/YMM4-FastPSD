using System.Windows;
using System.Windows.Controls;
using FastPsd.Core.Thumbnails;
using YukkuriMovieMaker.Plugin;

namespace YMM4FastPsd;

/// <summary>プラグイン全体の設定（YMM4 の設定画面に表示）</summary>
public sealed class FastPsdPluginSettings : SettingsBase<FastPsdPluginSettings>
{
    public override SettingsCategory Category => SettingsCategory.Tachie;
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
    }

    /// <summary>詳細ログを出力するか（不具合の調査用）</summary>
    public bool VerboseLog { get => verboseLog; set { if (Set(ref verboseLog, value)) FastPsdLog.Verbose = value; } }
    bool verboseLog = true;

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
            panel.Children.Add(new TextBlock { Text = "サムネイルキャッシュの保存場所（空欄で既定の場所）", Margin = new Thickness(0, 0, 0, 4) });
            var box = new TextBox { Text = settings.CacheDirectory };
            box.LostFocus += (_, _) => { settings.CacheDirectory = box.Text.Trim(); ApplyCacheDirectory(); };
            panel.Children.Add(box);
            panel.Children.Add(new TextBlock { Text = $"既定の場所: {ThumbnailCache.DefaultDirectory}", Opacity = 0.7, Margin = new Thickness(0, 2, 0, 8), TextWrapping = TextWrapping.Wrap });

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
