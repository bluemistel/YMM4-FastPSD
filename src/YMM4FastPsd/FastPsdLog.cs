using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;

namespace YMM4FastPsd;

/// <summary>
/// プラグインのログ。
/// ・詳細ログ: %LOCALAPPDATA%\YMM4FastPsd\Logs\yyyyMMdd.log（設定画面でオン・オフ）
/// ・エラー: 上記に加えて YMM4 本体のログにも書く
/// ・口パクの記録: %LOCALAPPDATA%\YMM4FastPsd\Logs\lipsync-yyyyMMdd.log（設定画面でオン・オフ）
/// 書き込みは別スレッドでまとめて行うので、描画を遅くしない。
/// </summary>
internal static class FastPsdLog
{
    public static bool Verbose { get; set; } = false;

    public static string Directory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YMM4FastPsd", "Logs");

    static readonly BlockingCollection<(string? File, string Text)> Queue = new(new ConcurrentQueue<(string?, string)>(), 10_000);
    static readonly Thread Writer;

    static FastPsdLog()
    {
        Writer = new Thread(WriteLoop) { IsBackground = true, Name = "YMM4FastPsd log" };
        Writer.Start();
    }

    /// <summary>詳細ログ（Verbose がオンのときだけ）</summary>
    public static void Info(string message)
    {
        if (Verbose) Enqueue("INFO ", message);
    }

    /// <summary>エラー（常に記録し、YMM4 本体のログにも書く）</summary>
    public static void Error(string message, Exception? ex = null)
    {
        Enqueue("ERROR", ex == null ? message : $"{message}\n{ex}");
        try { YukkuriMovieMaker.Commons.Log.Default.Write("[高速PSD立ち絵] " + message, ex ?? new Exception(message)); }
        catch { /* 本体のログに書けなくても続ける */ }
    }

    /// <summary>オブジェクトを見分けるための短いID（同じオブジェクトなら同じ値）</summary>
    public static string Id(object? o) => o == null ? "null" : $"{o.GetType().Name}#{RuntimeHelpers.GetHashCode(o):X}";

    static void Enqueue(string level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] [T{Environment.CurrentManagedThreadId}] {message}";
        System.Diagnostics.Debug.WriteLine("[YMM4FastPsd] " + line);
        Queue.TryAdd((null, line));
    }

    /// <summary>
    /// 指定した名前のログファイル（例: "lipsync" → lipsync-yyyyMMdd.log）に、まとまった文章をそのまま書く。
    /// 詳細ログのオン・オフとは関係なく書く（呼び出し側で判断する）。
    /// </summary>
    public static void WriteBlock(string name, string text)
    {
        // まとまった記録は落としたくないので、キューが一杯でも少し待つ
        if (!Queue.TryAdd((name, text), 200))
            System.Diagnostics.Debug.WriteLine("[YMM4FastPsd] ログのキューが一杯のため記録を捨てました: " + name);
    }

    static string FileFor(string? name) =>
        Path.Combine(Directory, name == null ? $"{DateTime.Now:yyyyMMdd}.log" : $"{name}-{DateTime.Now:yyyyMMdd}.log");

    static void WriteLoop()
    {
        var pending = new Dictionary<string, StringBuilder>();
        foreach (var first in Queue.GetConsumingEnumerable())
        {
            pending.Clear();
            int total = 0;
            var item = first;
            while (true)
            {
                var file = FileFor(item.File);
                if (!pending.TryGetValue(file, out var sb)) pending[file] = sb = new StringBuilder();
                sb.Append(item.Text);
                if (!item.Text.EndsWith('\n')) sb.AppendLine();
                total += item.Text.Length;
                if (total >= 1 << 20 || !Queue.TryTake(out item)) break;
            }
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                foreach (var (file, sb) in pending)
                    File.AppendAllText(file, sb.ToString(), Encoding.UTF8);
            }
            catch { /* ログを書けなくても止めない */ }
        }
    }
}
