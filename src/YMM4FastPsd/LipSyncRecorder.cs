using System.Diagnostics;
using System.Text;

namespace YMM4FastPsd;

/// <summary>
/// 口パクの調査用の記録。声があるあいだ（VoiceVolume が 0 以上）の Update の入力と判定結果を1回ごとに1行ずつためておき、
/// セリフ1つ分をまとめて lipsync-yyyyMMdd.log に書く。
/// まとまりの区切り:
///  ・声がなくなった（VoiceVolume が負の値になった）
///  ・1秒以上 Update が呼ばれなかった（再生の停止など）
///  ・行数が上限に達した／立ち絵ソースが破棄された
/// 各行はタブ区切りなので、Excel などに貼り付けて見られる。
/// </summary>
internal sealed class LipSyncRecorder : IDisposable
{
    /// <summary>設定画面の「口パクの入力を記録する」</summary>
    public static volatile bool Enabled;

    const string LogName = "lipsync";
    const int MaxRows = 36_000;        // 60fps で10分
    const long IdleFlushMs = 1_000;

    public readonly record struct Row(
        bool Legacy,
        long Frame, long Duration, int Fps,
        double Volume, string Vowel, string Mouth,
        string Faces, string Lip, int Open,
        bool Composed, ulong Hash);

    readonly object _lock = new();
    readonly string _owner;
    readonly Stopwatch _clock = new();
    StringBuilder? _rows;
    string _header = "";
    int _count;
    long _lastTick;
    Timer? _timer;

    // 集計
    double _volMin, _volMax, _volSum;
    int _back, _skip, _dup, _composed, _legacy, _voiced;
    long _prevFrame;
    readonly Dictionary<int, int> _opens = [];
    readonly HashSet<int> _threads = [];

    public LipSyncRecorder(string owner) => _owner = owner;

    /// <summary>
    /// 1回分を記録する。声がなく、記録中でもなければ何もしない。
    /// header は記録を始めるときだけ呼ばれる（PSDや口パク設定の説明）。
    /// </summary>
    public void Record(in Row row, Func<string> header)
    {
        lock (_lock)
        {
            bool voiced = row.Volume >= 0;
            if (_rows == null)
            {
                if (!voiced) return;
                Start(header());
            }
            AddRow(row);
            if (!voiced) Flush("声がなくなった（VoiceVolume が負の値）");
            else if (_count >= MaxRows) Flush($"行数が上限（{MaxRows}行）に達した");
        }
    }

    void Start(string header)
    {
        _rows = new StringBuilder(64 * 1024);
        _header = header;
        _count = 0;
        _clock.Restart();
        _volMin = double.MaxValue; _volMax = double.MinValue; _volSum = 0;
        _back = _skip = _dup = _composed = _legacy = _voiced = 0;
        _prevFrame = long.MinValue;
        _opens.Clear();
        _threads.Clear();
        _timer ??= new Timer(_ => CheckIdle(), null, 500, 500);
    }

    void AddRow(in Row r)
    {
        var sb = _rows!;
        _count++;
        _lastTick = Environment.TickCount64;
        int thread = Environment.CurrentManagedThreadId;
        _threads.Add(thread);

        if (r.Volume >= 0)
        {
            _volMin = Math.Min(_volMin, r.Volume);
            _volMax = Math.Max(_volMax, r.Volume);
            _volSum += r.Volume;
            _voiced++;
        }
        if (_prevFrame != long.MinValue)
        {
            if (r.Frame < _prevFrame) _back++;
            else if (r.Frame == _prevFrame) _dup++;
            else if (r.Frame > _prevFrame + 1) _skip++;
        }
        _prevFrame = r.Frame;
        if (r.Composed) _composed++;
        if (r.Legacy) _legacy++;
        _opens[r.Open] = _opens.GetValueOrDefault(r.Open) + 1;

        sb.Append(_clock.Elapsed.TotalMilliseconds.ToString("F1")).Append('\t')
          .Append(thread).Append('\t')
          .Append(r.Legacy ? "旧" : "新").Append('\t')
          .Append(r.Frame).Append('\t')
          .Append(r.Duration).Append('\t')
          .Append(r.Fps).Append('\t')
          .Append(r.Volume.ToString("F4")).Append('\t')
          .Append(r.Vowel).Append('\t')
          .Append(r.Mouth).Append('\t')
          .Append(r.Faces).Append('\t')
          .Append(r.Lip).Append('\t')
          .Append(r.Composed ? "する" : "-").Append('\t')
          .Append(r.Hash.ToString("X16"))
          .AppendLine();
    }

    void CheckIdle()
    {
        lock (_lock)
        {
            if (_rows != null && Environment.TickCount64 - _lastTick >= IdleFlushMs)
                Flush("1秒以上呼ばれなかった（再生の停止・シークなど）");
        }
    }

    void Flush(string reason)
    {
        if (_rows == null) return;
        var sb = new StringBuilder(_rows.Length + 2048);
        sb.AppendLine($"===== 口パクの記録 {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} 立ち絵ソース={_owner} =====");
        sb.Append(_header);
        sb.AppendLine($"終了理由: {reason}");
        sb.AppendLine($"行数: {_count}（新しい形式の呼び出し {_count - _legacy} / 古い形式 {_legacy}）  合成し直し: {_composed}回  " +
                      $"呼び出したスレッド: {string.Join(",", _threads.Order())}");
        if (_volMax >= _volMin)
            sb.AppendLine($"声の大きさ: 最小 {_volMin:F4} / 最大 {_volMax:F4} / 平均 {_volSum / Math.Max(1, _voiced):F4}（声のある {_voiced}行）");
        sb.AppendLine($"立ち絵フレームの並び: 1つ飛ばし以上 {_skip}回 / 同じフレームの繰り返し {_dup}回 / 戻り {_back}回");
        sb.AppendLine("開き具合の段階ごとの回数: " +
            string.Join("  ", _opens.OrderBy(kv => kv.Key).Select(kv => $"{(kv.Key < 0 ? "口パクなし" : kv.Key.ToString())}={kv.Value}")));
        sb.AppendLine("列: 経過ms\tスレッド\t呼出\t立ち絵F\t立ち絵長さF\tFPS\t声\t母音\t口パク指定\t表情・ボイス（レイヤー:位置F/長さF:口パク指定）\t口パクの判定（番号:動/止 段階/最大→表示したコマ）\t合成\t状態");
        sb.Append(_rows);
        sb.AppendLine("===== ここまで =====");
        sb.AppendLine();
        FastPsdLog.WriteBlock(LogName, sb.ToString());
        _rows = null;
        _header = "";
    }

    public void Dispose()
    {
        lock (_lock)
        {
            Flush("立ち絵ソースが破棄された");
            _timer?.Dispose();
            _timer = null;
        }
    }
}
