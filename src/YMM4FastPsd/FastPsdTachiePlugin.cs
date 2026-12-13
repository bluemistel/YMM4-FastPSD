using YMM4FastPsd.Parameters;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin.Tachie;

namespace YMM4FastPsd;

/// <summary>YMM4 高速PSD立ち絵プラグイン</summary>
[YukkuriMovieMaker.Plugin.PluginDetails(AuthorName = "Tebasaki")]
public sealed class FastPsdTachiePlugin : ITachiePlugin
{
    public string Name => "高速PSD立ち絵";

    /// <summary>
    /// 使用素材一覧に出す作者名と作品ID（ニコニコの親作品登録用。v1.0.0）。
    /// YMM4 は IPlugin.Details を読み、クラスに付けた [PluginDetails] 属性は読まない。
    /// 作品ID はプラグインごとに違う（sm47054167 は高速PSD立ち絵のもの）。
    /// </summary>
    public YukkuriMovieMaker.Plugin.PluginDetailsAttribute? Details => new() { AuthorName = "Tebasaki", ContentId = "sm47054167" };

    /// <summary>
    /// プラグインポータルの更新の確認（v1.4.4）。YMM4 v4.58.0.0 のプラグインポータル（コミュニティプラグインの PluginUpdateChecker）は、
    /// 入っているプラグインの IPlugin.Updater を読み、その PluginUrl（https://github.com/tebasaki-bsg/YMM4-FastPSD）が
    /// プラグイン一覧（manjubox.net の ymm4plugins.yml）の URL と合うものについて、GitHub の Releases（manjubox.net が巡回したもの）の
    /// 最新の版と、この DLL の AssemblyInformationalVersion（csproj の Version）を比べ、更新があれば知らせてダウンロードできるようにする。
    /// 一覧に載っていない・Release がないあいだは、何も起きない。
    /// </summary>
    public YukkuriMovieMaker.Plugin.Update.IPluginUpdater Updater => UpdaterInstance;

    static readonly YukkuriMovieMaker.Plugin.Update.GitHubReleasesPluginUpdater<FastPsdTachiePlugin> UpdaterInstance = new("tebasaki-bsg", "YMM4-FastPSD");

    public ITachieCharacterParameter CreateCharacterParameter() => new FastPsdCharacterParameter();

    public ITachieItemParameter CreateItemParameter() => new FastPsdItemParameter();

    public ITachieFaceParameter CreateFaceParameter() => new FastPsdFaceParameter();

    public ITachieSource CreateTachieSource(IGraphicsDevicesAndContext devices) => new FastPsdTachieSource(devices);

    // AviUtl 向けの出力には対応しない
    public IEnumerable<ExoItem> CreateExoItems(int FPS, IEnumerable<TachieItemExoDescription> tachieItemDescriptions,
        IEnumerable<TachieFaceItemExoDescription> faceItemDescriptions, IEnumerable<TachieVoiceItemExoDescription> voiceDescriptions) => [];

    public bool HasScriptFile => false;

    public void CreateScriptFile(string scriptDirectoryPath) { }
}
