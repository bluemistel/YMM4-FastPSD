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
