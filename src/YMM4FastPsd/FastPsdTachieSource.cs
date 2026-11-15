using System.Diagnostics;
using System.Numerics;
using FastPsd.Core.Compose;
using FastPsd.Core.Psd;
using FastPsd.Core.Settings;
using FastPsd.Core.State;
using Vortice.Direct2D1;
using YMM4FastPsd.Parameters;
using YMM4FastPsd.Rendering;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin.Tachie;

namespace YMM4FastPsd;

/// <summary>
/// 立ち絵の描画。YMM4 から描画のたびに Update が呼ばれる。
/// 表示状態の計算は軽い（1フレーム0.1ms未満）ので毎回行い、状態が変わったときだけ合成し直す。
/// PSD とGPU上のレイヤー画像はプラグイン全体で共有しているので、このクラスが作り直されても読み直しは起きない。
/// </summary>
internal sealed class FastPsdTachieSource : ITachieSource2
{
    readonly IGraphicsDevicesAndContext _devices;
    readonly DeviceLayerCache _layerCache;
    readonly ID2D1Bitmap1 _empty;
    readonly Vortice.Direct2D1.Effects.AffineTransform2D _transform;
    readonly ID2D1Image _output;

    PsdEntry? _entry;
    string? _path;
    string? _loadError;
    long _lastLoadAttempt;

    string? _lastInputSignature;
    ulong _lastHash;
    bool _lastFolderClipping;
    long _lastSettingsVersion = -1;
    bool _hasImage;
    ComposeResult? _composed;
    IReadOnlyList<PsdLayer> _pinned = [];

    /// <summary>直近の警告（未対応の機能など）。設定画面に表示する。</summary>
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    public ID2D1Image Output => _output;

    public FastPsdTachieSource(IGraphicsDevicesAndContext devices)
    {
        _devices = devices;
        _layerCache = DeviceLayerCache.Attach(devices.D2D.Device);
        _empty = devices.DeviceContext.CreateEmptyBitmap();
        _transform = new Vortice.Direct2D1.Effects.AffineTransform2D(devices.DeviceContext);
        _transform.SetInput(0, _empty, true);
        _output = _transform.Output; // Effect から取得した Output は必ず Dispose する
    }

    public void Update(TachieSourceDescription desc)
    {
        var cp = desc.Tachie?.CharacterParameter as FastPsdCharacterParameter;
        var ip = desc.Tachie?.ItemParameter as FastPsdItemParameter;
        var allFaces = (desc.Tachie?.Faces ?? []).OrderBy(f => f.Layer).ToList();
        var faces = allFaces.Where(f => f.FaceParameter is FastPsdFaceParameter).Select(f => (FastPsdFaceParameter)f.FaceParameter).ToList();

        // 渡されたアイテムの組み合わせが変わったときだけ記録する
        var sig = $"{FastPsdLog.Id(desc.Tachie?.CharacterParameter)}|{FastPsdLog.Id(desc.Tachie?.ItemParameter)}|" +
                  $"{(ip?.OverridesJson ?? "").GetHashCode():X}|" +
                  string.Join(",", allFaces.Select(f => $"L{f.Layer}:{FastPsdLog.Id(f.FaceParameter)}:{((f.FaceParameter as FastPsdFaceParameter)?.OverridesJson ?? "").GetHashCode():X}"));
        if (sig != _lastInputSignature)
        {
            _lastInputSignature = sig;
            FastPsdLog.Info($"描画の入力が変化 source={FastPsdLog.Id(this)} character={FastPsdLog.Id(desc.Tachie?.CharacterParameter)} item={FastPsdLog.Id(desc.Tachie?.ItemParameter)} 立ち絵差分{ip?.OverridesJson.Length ?? 0}文字 声={desc.VoiceVolume:F2} " +
                $"faces=[{string.Join(", ", allFaces.Select(f => $"レイヤー{f.Layer} {FastPsdLog.Id(f.FaceParameter)}{(f.FaceParameter is FastPsdFaceParameter fp ? $" 差分{fp.OverridesJson.Length}文字" : " ※本プラグイン以外の表情")}"))}]");
        }
        UpdateCore(cp, ip, faces, desc.VoiceVolume, desc.ItemPosition.Frame, desc.FPS);
    }

    /// <summary>旧形式の呼び出し（ITachieSource）。表情アイテムは1つだけ渡される。</summary>
    public void Update(TimeSpan tachieTime, TimeSpan tachieLength, TimeSpan faceTime, TimeSpan faceLength,
        ITachieCharacterParameter characterParameter, ITachieItemParameter itemParameter, ITachieFaceParameter faceParameter, double kuchipaku)
    {
        const int fps = 60;
        var faces = faceParameter is FastPsdFaceParameter fp ? new List<FastPsdFaceParameter> { fp } : [];
        UpdateCore(characterParameter as FastPsdCharacterParameter, itemParameter as FastPsdItemParameter, faces,
            kuchipaku, YukkuriMovieMaker.Commons.FrameTime.TimeToFrame(tachieTime, fps), fps);
    }

    void UpdateCore(FastPsdCharacterParameter? cp, FastPsdItemParameter? ip, List<FastPsdFaceParameter> faces,
        double voiceVolume, long itemFrame, int fps)
    {
        var path = cp?.FilePath;
        if (string.IsNullOrEmpty(path))
        {
            ShowEmpty();
            ReleaseEntry();
            _path = null;
            return;
        }

        // ---- PSD の取得（変わったときだけ） ----
        if (_entry == null || !string.Equals(path, _path, StringComparison.OrdinalIgnoreCase) || PsdRegistry.CheckStale(_entry))
        {
            // 読めなかったPSDは毎フレーム開き直さない（1秒に1回まで）
            if (_entry == null && path == _path && _loadError != null && Environment.TickCount64 - _lastLoadAttempt < 1000)
                return;
            ReleaseEntry();
            _path = path;
            _lastLoadAttempt = Environment.TickCount64;
            try
            {
                _entry = PsdRegistry.Acquire(path);
                _loadError = null;
            }
            catch (Exception ex)
            {
                _loadError = ex.Message;
                Warnings = [$"PSDを開けませんでした: {ex.Message}"];
                FastPsdLog.Error($"PSDを開けませんでした: {path}", ex);
                ShowEmpty();
                return;
            }
        }
        var psd = _entry!.Psd;

        // ---- 表示状態の計算 ----
        var (settingsFile, settingsVersion) = SettingsStore.Get(path);
        var set = settingsFile.Find(cp!.SettingSetId);
        var overrides = new List<LayerOverrides>(faces.Count + 1);
        if (ip != null) overrides.Add(ip.GetOverrides());
        var mouth = MouthMode.Normal;
        foreach (var f in faces)
        {
            overrides.Add(f.GetOverrides());
            var m = f.GetMouthMode();
            if (m != MouthMode.Normal) mouth = m; // レイヤー番号の大きいアイテムが勝つ
        }

        var state = StateResolver.Resolve(new StateInput
        {
            Psd = psd,
            Rules = new RuleOptions { Asterisk = cp.AsteriskRule, Exclamation = cp.ExclamationRule },
            Settings = set,
            Overrides = overrides,
            Mouth = mouth,
            VoiceVolume = voiceVolume,
            ItemFrame = itemFrame,
            Fps = fps,
            BlinkSeed = ip?.BlinkSeed ?? 0,
        });

        if (_hasImage && state.Hash == _lastHash && cp.ApplyFolderClipping == _lastFolderClipping && settingsVersion == _lastSettingsVersion)
            return; // 見た目が変わらないので何もしない

        // ---- 合成し直す ----
        try
        {
            var plan = RenderPlanner.Build(psd, state, cp.ApplyFolderClipping);
            var bitmaps = _layerCache.Pin(_devices.DeviceContext, _entry, plan.Layers, out var stats);
            var composed = D2DCompositor.Compose(_devices.DeviceContext, plan, bitmaps);

            _transform.SetInput(0, composed.Image, true);
            _transform.TransformMatrix = Matrix3x2.CreateTranslation(-psd.Width / 2f, -psd.Height / 2f);

            // 古い合成結果と「使用中」を解除（新しいものを設定した後で）
            _composed?.Dispose();
            _composed = composed;
            _layerCache.Unpin(_entry, _pinned);
            _pinned = plan.Layers;

            _lastHash = state.Hash;
            _lastFolderClipping = cp.ApplyFolderClipping;
            _lastSettingsVersion = settingsVersion;
            _hasImage = true;
            Warnings = plan.Warnings.Concat(psd.Warnings).ToList();
            FastPsdLog.Info($"合成し直し source={FastPsdLog.Id(this)} 上書き{overrides.Count}件(表情{faces.Count}) 描画{plan.Layers.Count}枚 " +
                $"新規読込{stats.Loaded}枚 {stats.LoadedBytes / 1048576.0:F1}MB {stats.Elapsed.TotalMilliseconds:F0}ms 状態={state.Hash:X}");
        }
        catch (Exception ex)
        {
            Warnings = [$"描画に失敗しました: {ex.Message}"];
            FastPsdLog.Error("描画に失敗しました", ex);
        }
    }

    void ShowEmpty()
    {
        if (!_hasImage && _composed == null) return;
        _transform.SetInput(0, _empty, true);
        _transform.TransformMatrix = Matrix3x2.Identity;
        _composed?.Dispose();
        _composed = null;
        if (_entry != null) _layerCache.Unpin(_entry, _pinned);
        _pinned = [];
        _hasImage = false;
    }

    void ReleaseEntry()
    {
        if (_entry == null) return;
        ShowEmpty();
        PsdRegistry.Release(_entry);
        _entry = null;
    }

    public void Dispose()
    {
        _transform.SetInput(0, null, true); // Effect の Input は必ず null に戻す
        _composed?.Dispose();
        _composed = null;
        if (_entry != null)
        {
            _layerCache.Unpin(_entry, _pinned);
            PsdRegistry.Release(_entry);
            _entry = null;
        }
        _layerCache.Detach();
        _output.Dispose();
        _transform.Dispose();
        _empty.Dispose();
    }
}
