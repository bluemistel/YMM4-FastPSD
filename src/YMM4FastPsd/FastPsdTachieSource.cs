using System.Diagnostics;
using FastPsd.Core.Compose;
using FastPsd.Core.Psd;
using FastPsd.Core.Settings;
using FastPsd.Core.State;
using Vortice.Direct2D1; // ITachieSource2.Output の型（ID2D1Image）だけ。Direct2D の処理は Rendering/TachieOutput にある
using YMM4FastPsd.Parameters;
using YMM4FastPsd.Rendering;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using YukkuriMovieMaker.Plugin.Tachie;

namespace YMM4FastPsd;

/// <summary>
/// 立ち絵の描画。YMM4 から描画のたびに Update が呼ばれる。
/// 表示状態の計算は軽い（1フレーム0.1ms未満）ので毎回行い、状態が変わったときだけ合成し直す。
/// 合成結果は既定で1枚の画像に焼き付け、同じPSD・同じ表示状態の立ち絵と共有する（口パク・目パチで行き来する状態も使い回す）。
/// PSD・GPU上のレイヤー画像・焼き付けた画像はプラグイン全体で持つので、このクラスが作り直されても読み直しは起きない。
/// </summary>
internal sealed class FastPsdTachieSource : ITachieSource2
{
    /// <summary>GPU 側の出力（合成・焼き付け・中心合わせ・反転）。Vortice の呼び出しはこの中に閉じている。</summary>
    readonly TachieOutput _out;

    PsdEntry? _entry;
    string? _path;
    string? _loadError;
    long _lastLoadAttempt;

    string? _lastInputSignature;
    ulong _lastHash;
    bool _lastFolderClipping;
    long _lastSettingsVersion = -1;
    bool _lastBake;
    /// <summary>直近に表示した反転（変わったら表示し直す）</summary>
    FlipMode _flip;
    /// <summary>直近の表示状態で合成済みか（何も描かない状態も含む）</summary>
    bool _hasState;

    readonly LipSyncRecorder _lipRecorder;

    /// <summary>UpdateCore の結果（口パクの記録用）</summary>
    readonly record struct CoreResult(VisibilityState? State, SettingSet? Set, MouthMode Mouth, bool Composed);

    /// <summary>直近の警告（未対応の機能など）。設定画面に表示する。</summary>
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    public ID2D1Image Output => _out.Image;

    public FastPsdTachieSource(IGraphicsDevicesAndContext devices)
    {
        try { _ = FastPsdPluginSettings.Default; } catch { /* 設定を読めなくても既定値で動かす */ }
        _out = new TachieOutput(devices);
        _lipRecorder = new LipSyncRecorder(FastPsdLog.Id(this));
    }

    public void Update(TachieSourceDescription desc)
    {
        var cp = desc.Tachie?.CharacterParameter as FastPsdCharacterParameter;
        var ip = desc.Tachie?.ItemParameter as FastPsdItemParameter;
        var allFaces = (desc.Tachie?.Faces ?? []).OrderBy(f => f.Layer).ToList();
        var faces = allFaces.Where(f => f.FaceParameter is FastPsdFaceParameter).Select(f => (FastPsdFaceParameter)f.FaceParameter).ToList();
        // 「表情を継続」（v1.4.0）：今の時刻に「表情を変更」オンのアイテムがないときだけ、タイムラインから探す
        var continued = faces.Any(f => f.ChangeFace) ? null : FindContinued(desc);

        // 渡されたアイテムの組み合わせが変わったときだけ記録する
        var sig = $"{FastPsdLog.Id(desc.Tachie?.CharacterParameter)}|{FastPsdLog.Id(desc.Tachie?.ItemParameter)}|" +
                  $"{(ip?.OverridesJson ?? "").GetHashCode():X}|" +
                  string.Join(",", allFaces.Select(f => $"L{f.Layer}:{FastPsdLog.Id(f.FaceParameter)}:{((f.FaceParameter as FastPsdFaceParameter)?.OverridesJson ?? "").GetHashCode():X}:{((f.FaceParameter as FastPsdFaceParameter)?.ChangeFace == true ? "変更" : "-")}")) +
                  $"|継続={FastPsdLog.Id(continued)}";
        if (sig != _lastInputSignature)
        {
            _lastInputSignature = sig;
            FastPsdLog.Info($"描画の入力が変化 source={FastPsdLog.Id(this)} character={FastPsdLog.Id(desc.Tachie?.CharacterParameter)} item={FastPsdLog.Id(desc.Tachie?.ItemParameter)} 立ち絵差分{ip?.OverridesJson.Length ?? 0}文字 声={desc.VoiceVolume:F2} " +
                $"faces=[{string.Join(", ", allFaces.Select(f => $"レイヤー{f.Layer} {FastPsdLog.Id(f.FaceParameter)}{(f.FaceParameter is FastPsdFaceParameter fp ? $" 差分{fp.OverridesJson.Length}文字{(fp.ChangeFace ? " 表情を変更" : "")}{(fp.KeepFace ? " 表情を継続" : "")}" : " ※本プラグイン以外の表情")}"))}]" +
                (continued != null ? $" 継続中の表情={FastPsdLog.Id(continued)}（差分{continued.OverridesJson.Length}文字）" : ""));
        }
        bool record = LipSyncRecorder.Enabled;
        var r = UpdateCore(cp, ip, faces, continued, desc.VoiceVolume, ToVowel(desc.MouthShape), desc.ItemPosition.Frame, desc.FPS, record);
        if (record)
        {
            var facesText = string.Join(" ", allFaces.Select(f =>
                $"L{f.Layer}:{f.ItemPosition.Frame}/{f.ItemDuration.Frame}:" +
                (f.FaceParameter is FastPsdFaceParameter fp ? MouthText(fp.GetMouthMode()) : "他の立ち絵")));
            _lipRecorder.Record(MakeRow(false, desc.ItemPosition.Frame, desc.ItemDuration.Frame, desc.FPS,
                desc.VoiceVolume, desc.MouthShape.ToString(), facesText, r), () => Header(cp, r));
        }
    }

    static string MouthText(MouthMode m) => m switch
    {
        MouthMode.AlwaysOpen => "常に開く",
        MouthMode.AlwaysClosed => "常に閉じる",
        MouthMode.VowelPriority => "母音優先",
        _ => "音量優先",
    };

    /// <summary>
    /// YMM4 の MouthShape（無音・あ・い・う・え・お）を母音に（「ん」などは無音で届く）。
    /// YMM4 の更新で列挙型の番号がずれても困らないよう、名前（Silent/A/I/U/E/O）で対応づけた表を一度だけ作って引く（v0.1.9）。
    /// </summary>
    static readonly Func<YukkuriMovieMaker.Plugin.Voice.MouthShape, Vowel> ShapeToVowel =
        Ymm4Enum.MapByName<YukkuriMovieMaker.Plugin.Voice.MouthShape, Vowel>(Vowel.Silent);

    static Vowel ToVowel(YukkuriMovieMaker.Plugin.Voice.MouthShape shape) => ShapeToVowel(shape);

    static string VowelText(Vowel? v) => v switch
    {
        Vowel.A => "あ", Vowel.I => "い", Vowel.U => "う", Vowel.E => "え", Vowel.O => "お", Vowel.Silent => "無音", _ => "対象",
    };

    static LipSyncRecorder.Row MakeRow(bool legacy, long frame, long duration, int fps, double volume, string vowel, string faces, CoreResult r)
    {
        var trace = r.State?.LipTrace;
        string lip;
        int open = -1;
        if (r.State == null) lip = "（描画なし）";
        else if (trace == null || trace.Count == 0) lip = "（口パクの設定なし）";
        else
        {
            lip = string.Join(" ", trace.Select((t, i) =>
                t.Active
                    ? t.IsVowel
                        ? $"{i}:母音 {VowelText(t.VowelUsed)}の口→{(t.ShownKey == null ? "切り替えなし" : LastName(t.ShownKey))}"
                        : $"{i}:動 {t.Open}/{t.FrameCount - 1}→{LastName(t.ShownKey)}"
                    : $"{i}:{(t.IsVowel ? "母音 " : "")}止{(t.Yielded ? "（同じ口に優先する口パクあり）" : "（対象がオフ）")}"));
            open = trace.Where(t => t.Active && !t.IsVowel).Select(t => t.Open).DefaultIfEmpty(-1).Max();
        }
        return new LipSyncRecorder.Row(legacy, frame, duration, fps, volume, vowel, MouthText(r.Mouth), faces, lip, open,
            r.Composed, r.State?.Hash ?? 0);
    }

    static string LastName(string? key) => key == null ? "-" : key[(key.LastIndexOf('/') + 1)..];

    /// <summary>記録の先頭に書く、PSDと口パク設定の説明</summary>
    static string Header(FastPsdCharacterParameter? cp, CoreResult r)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"PSD: {cp?.FilePath ?? "（なし）"}");
        var set = r.Set;
        if (set == null) { sb.AppendLine("設定セット: （なし）"); return sb.ToString(); }
        sb.AppendLine($"設定セット: {set.Name}  口パクの感度: {set.LipSensitivityPercent}%（声の大きさ {(set.LipSensitivityPercent > 0 ? 10 / set.LipSensitivityPercent : double.PositiveInfinity):0.###} で全開）");
        for (int i = 0; i < set.LipSyncs.Count; i++)
        {
            var l = set.LipSyncs[i];
            sb.AppendLine($"口パク{i}: 対象={l.TargetKey}  コマ（開→閉）={string.Join(" | ", l.Frames)}");
        }
        if (set.LipSyncs.Count == 0) sb.AppendLine("口パク: （設定なし）");
        for (int i = 0; i < set.VowelLipSyncs.Count; i++)
        {
            var v = set.VowelLipSyncs[i];
            sb.AppendLine($"母音口パク{i}: 対象={v.TargetKey}  " + string.Join("  ",
                VowelLipSyncSetting.SlotOrder.Select(s => $"{VowelText(s)}={(v.Get(s).Length > 0 ? v.Get(s) : "-")}")));
        }
        return sb.ToString();
    }

    /// <summary>旧形式の呼び出し（ITachieSource）。表情アイテムは1つだけ渡される。</summary>
    public void Update(TimeSpan tachieTime, TimeSpan tachieLength, TimeSpan faceTime, TimeSpan faceLength,
        ITachieCharacterParameter characterParameter, ITachieItemParameter itemParameter, ITachieFaceParameter faceParameter, double kuchipaku)
    {
        const int fps = 60;
        var faces = faceParameter is FastPsdFaceParameter fp ? new List<FastPsdFaceParameter> { fp } : [];
        var cp = characterParameter as FastPsdCharacterParameter;
        long frame = YukkuriMovieMaker.Commons.FrameTime.TimeToFrame(tachieTime, fps);
        bool record = LipSyncRecorder.Enabled;
        var r = UpdateCore(cp, itemParameter as FastPsdItemParameter, faces, null, kuchipaku, Vowel.Silent, frame, fps, record);
        if (record)
            _lipRecorder.Record(MakeRow(true, frame, YukkuriMovieMaker.Commons.FrameTime.TimeToFrame(tachieLength, fps), fps, kuchipaku, "-",
                faceParameter is FastPsdFaceParameter f
                    ? $"位置{YukkuriMovieMaker.Commons.FrameTime.TimeToFrame(faceTime, fps)}/{YukkuriMovieMaker.Commons.FrameTime.TimeToFrame(faceLength, fps)}:{MouthText(f.GetMouthMode())}"
                    : "-", r), () => Header(cp, r));
    }

    CoreResult UpdateCore(FastPsdCharacterParameter? cp, FastPsdItemParameter? ip, List<FastPsdFaceParameter> faces, FastPsdFaceParameter? continued,
        double voiceVolume, Vowel vowel, long itemFrame, int fps, bool traceLip)
    {
        var path = cp?.FilePath;
        if (string.IsNullOrEmpty(path))
        {
            ShowEmpty();
            ReleaseEntry();
            _path = null;
            return default;
        }

        // ---- 喋る時のみ表示（v1.1.0。v1.1.0 での名前は「セリフがない時に非表示にする」）。PSD は持ったままにして、声が来たらすぐ表示できるようにする ----
        if (ip?.HideWhenNoSpeech == true && voiceVolume < 0)
        {
            ShowEmpty();
            _hasState = false; // 次に表示するときは必ず合成し直す（出力を空にしたので）
            return default;
        }

        // ---- PSD の取得（変わったときだけ） ----
        if (_entry == null || !string.Equals(path, _path, StringComparison.OrdinalIgnoreCase) || PsdRegistry.CheckStale(_entry))
        {
            // 読めなかったPSDは毎フレーム開き直さない（1秒に1回まで）
            if (_entry == null && path == _path && _loadError != null && Environment.TickCount64 - _lastLoadAttempt < 1000)
                return default;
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
                return default;
            }
        }
        var psd = _entry!.Psd;

        // ---- 表示状態の計算 ----
        var (settingsFile, settingsVersion) = SettingsStore.Get(path);
        var set = settingsFile.Find(cp!.SettingSetId);
        // 表情に使うアイテム（v1.4.0）：「表情を変更」がオンの表情・ボイスアイテムのうち一番上（レイヤー番号が大きい）のもの。
        // なければ、「表情を継続」で続いている表情（continued。FindContinued で探す）。どちらもなければ立ち絵アイテム。
        // 表情に使うアイテムがあるときは、立ち絵アイテムの差分は使わない（PSDの保存状態＋そのアイテムの差分。
        // そのアイテムのレイヤー欄の表示と同じになる。差分を変えていなければ PSD の保存状態）。
        // 「表情を変更」がオフのアイテムは、レイヤーについてはないものとして扱う（v1.3.1 までの「差分を変えていないアイテム」と同じ）。
        // 「口パク」「反転」・ルール（「*」「!」「:flip」・フォルダのクリッピング）は、表情に使うアイテムのものに従う（継続中も。ユーザーの選択）。
        // 表情に使うアイテムがないときは、口パクは既定（音量優先）以外を選んだ一番上のアイテム、反転は「なし」「立ち絵アイテムに合わせる」以外を選んだ
        // 一番手前のアイテム、それもなければ立ち絵アイテム。ルールは立ち絵アイテムのもの。
        var overrides = new List<LayerOverrides>(1);
        var mouth = MouthMode.VolumePriority;
        var modeOnly = MouthMode.VolumePriority;
        FlipSetting? flipOnly = null;
        FastPsdFaceParameter? layerFace = FaceSelection.PickActive(faces.Select((f, i) => (f, i, f.ChangeFace))); // faces はレイヤー番号の小さい順
        foreach (var f in faces)
        {
            var m = f.GetMouthMode();
            if (m != MouthMode.VolumePriority) modeOnly = m;
            if (f.Flip is not (FaceFlipSetting.None or FaceFlipSetting.FollowItem)) flipOnly = f.Flip.Resolve(FlipSetting.None);
        }
        bool isContinued = false;
        if (layerFace == null && continued != null)
        {
            layerFace = continued;
            isContinued = true;
        }
        bool usesBase = false;
        ILayerOptionsOwner? optionsOwner;
        FlipSetting flipSetting;
        if (layerFace != null)
        {
            overrides.Add(layerFace.GetOverrides());
            mouth = layerFace.GetMouthMode();
            optionsOwner = layerFace;
            flipSetting = layerFace.Flip.Resolve(ip?.Flip ?? FlipSetting.None); // 「立ち絵アイテムに合わせる」なら立ち絵アイテムの反転（v1.4.5）
        }
        else
        {
            if (ip != null)
            {
                overrides.Add(ip.GetOverrides());
                usesBase = true;
            }
            mouth = modeOnly;
            optionsOwner = ip;
            flipSetting = flipOnly ?? ip?.Flip ?? FlipSetting.None;
        }
        var flip = flipSetting.ToMode();
        var state = StateResolver.Resolve(new StateInput
        {
            Psd = psd,
            Rules = optionsOwner.GetRules(),
            Flip = flip,
            Settings = set,
            Overrides = overrides,
            Mouth = mouth,
            VoiceVolume = voiceVolume,
            Vowel = vowel,
            ItemFrame = itemFrame,
            Fps = fps,
            BlinkSeed = ip?.BlinkSeed ?? 0,
            TraceLip = traceLip,
        });

        bool clipping = optionsOwner?.ApplyFolderClipping ?? false;
        bool bake = FastPsdPluginSettings.Bake;
        if (_hasState && state.Hash == _lastHash && clipping == _lastFolderClipping && settingsVersion == _lastSettingsVersion && bake == _lastBake && flip == _flip)
            return new CoreResult(state, set, mouth, false); // 見た目が変わらないので何もしない

        // ---- 合成し直す ----
        _flip = flip;
        var sw = Stopwatch.StartNew();
        RenderPlan? plan = null;
        string how;
        try
        {
            plan = RenderPlanner.Build(psd, state, clipping);
            how = _out.Show(_entry!, plan, state.Hash, clipping, bake, flip);
            Warnings = plan.Warnings.Concat(psd.Warnings).ToList();
        }
        catch (Exception ex)
        {
            // 失敗した状態のまま毎フレーム合成し直さないよう、状態は記録する（表示を変えるか、PSDが更新されたら再挑戦）
            Warnings = [$"描画に失敗しました: {ex.Message}"];
            FastPsdLog.Error("描画に失敗しました", ex);
            ShowEmpty();
            how = "失敗";
        }
        _lastHash = state.Hash;
        _lastFolderClipping = clipping;
        _lastSettingsVersion = settingsVersion;
        _lastBake = bake;
        _hasState = true;
        FastPsdLog.Info($"合成し直し source={FastPsdLog.Id(this)} {how} {(usesBase ? "立ち絵アイテムの差分" : isContinued ? "継続中の表情の差分" : layerFace != null ? $"表情・ボイスの差分（{faces.Count}件中、「表情を変更」がオンの一番上）" : "差分なし")}{(flip != FlipMode.None ? $" 反転={flip}" : "")} 描画{plan?.Layers.Count ?? 0}枚 " +
            $"合計{sw.Elapsed.TotalMilliseconds:F1}ms 状態={state.Hash:X}");
        return new CoreResult(state, set, mouth, how != "失敗");
    }

    void ShowEmpty() => _out.ShowEmpty();

    /// <summary>タイムラインを読めなかったことを、ログに1回だけ書くための印</summary>
    static int _continuedErrorLogged;

    /// <summary>
    /// 「表情を継続」（v1.4.0）で続ける表情を、タイムラインのアイテムから探す。なければ null。
    /// YMM4 が立ち絵に渡すのは今の時刻の表情・ボイスアイテムだけなので、終わったアイテムは
    /// TimelineSourceDescription.Scenes（中身は public の Scene）と SceneId から今のシーンのタイムラインを引いて探す（公開された部品だけ）。
    /// 対象は YMM4 が表情に使うものと同じ：同じキャラ（参照が同じ）、非表示でない、非表示のレイヤーにない、表情・ボイスアイテム。
    /// 選び方は FaceSelection.PickContinued（同じ立ち絵アイテムの範囲で最後に終わった「表情を変更」オンのもの）。
    /// その時刻とタイムラインの中身だけで決まり、前のフレームの結果は使わない。
    /// </summary>
    static FastPsdFaceParameter? FindContinued(TachieSourceDescription desc)
    {
        try
        {
            var itemParameter = desc.Tachie?.ItemParameter;
            if (itemParameter == null || desc.Scenes == null) return null;
            var sceneId = desc.SceneId;
            Timeline? timeline = null;
            foreach (var s in desc.Scenes)
                if (s is Scene scene && scene.ID == sceneId) { timeline = scene.Timeline; break; }
            if (timeline == null) return null;
            var items = timeline.Items;
            TachieItem? tachie = null;
            foreach (var it in items)
                if (it is TachieItem ti && ReferenceEquals(ti.TachieItemParameter, itemParameter)) { tachie = ti; break; }
            if (tachie == null) return null;
            var character = tachie.Character;
            var visibles = timeline.LayerSettings.IsVisibles;
            var candidates = new List<FaceCandidate<FastPsdFaceParameter>>();
            foreach (var it in items)
            {
                Character? c;
                ITachieFaceParameter? p;
                switch (it)
                {
                    case VoiceItem v: c = v.Character; p = v.TachieFaceParameter; break;
                    case TachieFaceItem f: c = f.Character; p = f.TachieFaceParameter; break;
                    default: continue;
                }
                if (!ReferenceEquals(c, character) || p is not FastPsdFaceParameter fp || it.IsHidden || !visibles[it.Layer]) continue;
                candidates.Add(new FaceCandidate<FastPsdFaceParameter>(fp, it.Layer, it.Frame, (long)it.Frame + it.Length, fp.ChangeFace, fp.KeepFace));
            }
            return FaceSelection.PickContinued(candidates, tachie.Frame, desc.TimelinePosition.Frame);
        }
        catch (Exception ex)
        {
            if (Interlocked.Exchange(ref _continuedErrorLogged, 1) == 0)
                FastPsdLog.Error("「表情を継続」のためにタイムラインを読めませんでした（継続は使わずに表示します）", ex);
            return null;
        }
    }

    void ReleaseEntry()
    {
        _hasState = false;
        if (_entry == null) return;
        ShowEmpty();
        PsdRegistry.Release(_entry);
        _entry = null;
    }

    public void Dispose()
    {
        _lipRecorder.Dispose(); // 記録途中のものを書き出す
        _out.Dispose(); // 表示中の画像を返してから PSD を返す
        if (_entry != null)
        {
            PsdRegistry.Release(_entry);
            _entry = null;
        }
    }
}
