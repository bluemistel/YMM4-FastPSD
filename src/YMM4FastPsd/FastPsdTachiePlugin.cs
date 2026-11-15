using YMM4FastPsd.Parameters;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin.Tachie;

namespace YMM4FastPsd;

/// <summary>YMM4 高速PSD立ち絵プラグイン</summary>
[YukkuriMovieMaker.Plugin.PluginDetails(AuthorName = "Tebasaki")]
public sealed class FastPsdTachiePlugin : ITachiePlugin
{
    public string Name => "高速PSD立ち絵";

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
