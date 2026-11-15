using System.Numerics;
using FastPsd.Core.Compose;
using FastPsd.Core.Psd;
using FastPsd.Core.State;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using YukkuriMovieMaker.Commons;

namespace YMM4FastPsd.Rendering;

/// <summary>
/// 立ち絵1つ分の GPU 側の出力（v0.1.10 で FastPsdTachieSource から分けた）。
/// 合成の手順（RenderPlan）を受け取り、焼き付けた画像（共有）かコマンドリストにして、
/// 中心合わせと反転をかけた画像を <see cref="Image"/> から出す。
/// Vortice（Direct2D）の関数を呼ぶのは、このクラスと DeviceLayerCache・BakedImageCache・D2DCompositor だけにする
/// （YMM4 が Vortice を更新したときに直す場所をここに集めるため）。
/// </summary>
internal sealed class TachieOutput : IDisposable
{
    readonly IGraphicsDevicesAndContext _devices;
    readonly DeviceLayerCache _layerCache;
    readonly BakedImageCache _bakedCache;
    readonly ID2D1Bitmap1 _empty;
    readonly Vortice.Direct2D1.Effects.AffineTransform2D _transform;
    readonly ID2D1Image _output;

    /// <summary>今表示している画像の元の PSD（中心合わせと、レイヤー画像を返すのに使う）</summary>
    PsdEntry? _entry;
    /// <summary>今表示している画像の反転</summary>
    FlipMode _flip;

    // 焼き付けた画像（共有）
    BakedImage? _baked;
    BakedImageCache.Key _bakedKey;
    // 焼き付けないときの合成結果（コマンドリスト）と、使用中のレイヤー
    ComposeResult? _composed;
    IReadOnlyList<PsdLayer> _pinned = [];

    public TachieOutput(IGraphicsDevicesAndContext devices)
    {
        _devices = devices;
        _layerCache = DeviceLayerCache.Attach(devices.D2D.Device);
        _bakedCache = BakedImageCache.Attach(devices.D2D.Device);
        _empty = devices.DeviceContext.CreateEmptyBitmap();
        _transform = new Vortice.Direct2D1.Effects.AffineTransform2D(devices.DeviceContext);
        _transform.SetInput(0, _empty, true);
        _output = _transform.Output; // Effect から取得した Output は必ず Dispose する
    }

    /// <summary>YMM4 に渡す出力。作り直さず、中身（変換の入力）だけを差し替える。</summary>
    public ID2D1Image Image => _output;

    /// <summary>
    /// 合成の手順を表示する。焼き付けが使えれば焼き付けた画像（同じ状態のものは共有）、使えなければコマンドリスト。
    /// 戻り値はログ用の説明。失敗したら例外を投げる（表示は前のまま。呼び出し元で ShowEmpty する）。
    /// </summary>
    public string Show(PsdEntry entry, RenderPlan plan, ulong stateHash, bool folderClipping, bool bake, FlipMode flip)
    {
        var psd = entry.Psd;
        var bounds = plan.ContentBounds(psd.Width, psd.Height);
        if (bounds.Width == 0)
        {
            ShowEmpty();
            return "表示する画像なし";
        }
        _flip = flip; // 画像の反転は表示の変換で行う（焼き付けた画像は反転前のものを共有する）
        if (bake && TryShowBaked(entry, plan, bounds, new BakedImageCache.Key(entry, stateHash, folderClipping), out var how))
            return how;
        ShowCommandList(entry, plan, psd.Width, psd.Height, out how);
        return how;
    }

    /// <summary>何も表示しない（使っていた画像は返す）</summary>
    public void ShowEmpty()
    {
        if (_baked == null && _composed == null && _pinned.Count == 0) return;
        _transform.SetInput(0, _empty, true);
        _transform.TransformMatrix = Matrix3x2.Identity;
        ReleaseShown();
    }

    /// <summary>
    /// PSDの中心を立ち絵の位置に合わせる（整数の位置にそろえて、画素の境目がずれないようにする）。
    /// 反転するときは、そのあとキャンバスの中心（原点）で鏡写しにする（PSDTool と同じくキャンバス全体を反転）。
    /// </summary>
    Matrix3x2 Centering(PsdFile psd, int left, int top)
    {
        var m = Matrix3x2.CreateTranslation(left + MathF.Floor(-psd.Width / 2f), top + MathF.Floor(-psd.Height / 2f));
        return _flip switch
        {
            FlipMode.X => m * Matrix3x2.CreateScale(-1, 1),
            FlipMode.Y => m * Matrix3x2.CreateScale(1, -1),
            FlipMode.XY => m * Matrix3x2.CreateScale(-1, -1),
            _ => m,
        };
    }

    /// <summary>合成結果を1枚の画像に焼き付けて表示する（同じ状態の画像があれば共有する）</summary>
    bool TryShowBaked(PsdEntry entry, RenderPlan plan, (int Left, int Top, int Width, int Height) b, BakedImageCache.Key key, out string how)
    {
        var dc = _devices.DeviceContext;
        int max = (int)dc.MaximumBitmapSize;
        if (b.Width > max || b.Height > max)
        {
            how = $"焼き付けなし（{b.Width}x{b.Height} が画像の上限 {max} を超える）";
            return false;
        }

        string detail = "";
        var image = _bakedCache.Acquire(key, () => Bake(entry, plan, b, out detail), out bool hit);
        if (image == null)
        {
            how = "焼き付けに失敗";
            return false;
        }
        // 新しい画像を設定してから、古いものを返す
        _transform.SetInput(0, image.Bitmap, true);
        _transform.TransformMatrix = Centering(entry.Psd, image.Left, image.Top);
        ReleaseShown();
        _entry = entry;
        _baked = image;
        _bakedKey = key;
        how = hit ? "焼き付け済みの画像を共有" : $"焼き付け {detail}";
        return true;
    }

    BakedImage? Bake(PsdEntry entry, RenderPlan plan, (int Left, int Top, int Width, int Height) b, out string detail)
    {
        var dc = _devices.DeviceContext;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var bitmaps = _layerCache.Pin(dc, entry, plan.Layers, out var stats);
        double tLoad = sw.Elapsed.TotalMilliseconds;
        ID2D1Bitmap1? bmp = null;
        try
        {
            using var composed = D2DCompositor.Compose(dc, plan, bitmaps);
            var props = new BitmapProperties1(new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target);
            bmp = dc.CreateBitmap(new SizeI(b.Width, b.Height), IntPtr.Zero, 0, props);
            dc.Target = bmp;
            dc.BeginDraw();
            dc.Clear(null);
            dc.DrawImage(composed.Image, new Vector2(-b.Left, -b.Top), null, InterpolationMode.NearestNeighbor, CompositeMode.SourceOver);
            dc.EndDraw();
            dc.Target = null;
            detail = $"新規読込{stats.Loaded}枚 {stats.LoadedBytes / 1048576.0:F1}MB 読込{tLoad:F1}ms 重ね{sw.Elapsed.TotalMilliseconds - tLoad:F1}ms {b.Width}x{b.Height}";
            var result = new BakedImage { Bitmap = bmp, Left = b.Left, Top = b.Top, Bytes = (long)b.Width * b.Height * 4 };
            bmp = null;
            return result;
        }
        catch (Exception ex)
        {
            dc.Target = null;
            FastPsdLog.Error("合成結果の焼き付けに失敗しました", ex);
            detail = ex.Message;
            return null;
        }
        finally
        {
            bmp?.Dispose();
            // 焼き付けた後はレイヤー画像を使わないので返す（上限までは GPU に残るので、差分を戻したときも速い）
            _layerCache.Unpin(entry, plan.Layers);
        }
    }

    /// <summary>焼き付けずに、コマンドリストのまま表示する（毎フレーム GPU がレイヤーを重ねる）</summary>
    void ShowCommandList(PsdEntry entry, RenderPlan plan, int width, int height, out string how)
    {
        var dc = _devices.DeviceContext;
        var bitmaps = _layerCache.Pin(dc, entry, plan.Layers, out var stats);
        ComposeResult? composed = null;
        try
        {
            composed = D2DCompositor.Compose(dc, plan, bitmaps);
            // キャンバスの外にはみ出した部分は表示しない（Photoshop・標準のPSD立ち絵と同じ）
            var clipped = dc.CreateCommandList();
            composed.Resources.Add(clipped);
            dc.Target = clipped;
            dc.BeginDraw();
            dc.PushAxisAlignedClip(new Vortice.RawRectF(0, 0, width, height), AntialiasMode.Aliased);
            dc.DrawImage(composed.Image, Vector2.Zero, null, InterpolationMode.NearestNeighbor, CompositeMode.SourceOver);
            dc.PopAxisAlignedClip();
            dc.EndDraw();
            dc.Target = null;
            clipped.Close();

            _transform.SetInput(0, clipped, true);
            _transform.TransformMatrix = Centering(entry.Psd, 0, 0);
        }
        catch
        {
            dc.Target = null;
            composed?.Dispose();
            _layerCache.Unpin(entry, plan.Layers);
            throw;
        }
        ReleaseShown();
        _entry = entry;
        _composed = composed;
        _pinned = plan.Layers;
        how = $"コマンドリスト 新規読込{stats.Loaded}枚 {stats.LoadedBytes / 1048576.0:F1}MB {stats.Elapsed.TotalMilliseconds:F1}ms";
    }

    /// <summary>今表示しているもの（焼き付けた画像・コマンドリスト）を返す。入力の差し替えは呼び出し元で先に行う。</summary>
    void ReleaseShown()
    {
        if (_baked != null)
        {
            _bakedCache.Release(_bakedKey, _baked);
            _baked = null;
        }
        if (_composed != null)
        {
            _composed.Dispose();
            _composed = null;
        }
        if (_pinned.Count > 0 && _entry != null) _layerCache.Unpin(_entry, _pinned);
        _pinned = [];
        _entry = null;
    }

    public void Dispose()
    {
        _transform.SetInput(0, null, true); // Effect の Input は必ず null に戻す
        ReleaseShown();
        _layerCache.Detach();
        _bakedCache.Detach();
        _output.Dispose();
        _transform.Dispose();
        _empty.Dispose();
    }
}
