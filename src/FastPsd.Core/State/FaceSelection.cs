namespace FastPsd.Core.State;

/// <summary>
/// 表情・ボイスアイテム1つ分（「表情を継続」の判定用。v1.4.0）。
/// Start・End はタイムラインのフレーム（End は含まない。Start + 長さ）。
/// </summary>
public readonly record struct FaceCandidate<T>(T Face, int Layer, long Start, long End, bool Change, bool Keep) where T : class;

/// <summary>
/// どの表情・ボイスアイテムの表情を使うか（v1.4.0）。YMM4 に依存しない部分。
/// 1. 今の時刻にある「表情を変更」オンのアイテムがあれば、その中で一番手前（レイヤー番号が大きい。同じなら後のもの）。
/// 2. なければ、同じ立ち絵アイテムの範囲で今までに終わった「表情を変更」オンのアイテムのうち、最後に終わったもの
///    （同じなら一番手前）を見て、それが「表情を継続」オンなら、その表情を続ける。
///    「表情を変更」がオフのアイテムは、継続を止めない。
/// 3. どちらもなければ null（立ち絵アイテムの表情）。
/// </summary>
public static class FaceSelection
{
    /// <summary>今の時刻にあるアイテム（並びは問わない）から、表情に使うものを選ぶ。なければ null。</summary>
    public static T? PickActive<T>(IEnumerable<(T Face, int Layer, bool Change)> active) where T : class
    {
        T? best = null;
        int bestLayer = int.MinValue;
        foreach (var (face, layer, change) in active)
        {
            if (!change) continue;
            if (best == null || layer >= bestLayer)
            {
                best = face;
                bestLayer = layer;
            }
        }
        return best;
    }

    /// <summary>
    /// 継続する表情。<paramref name="tachieStart"/> は立ち絵アイテムの開始フレーム、<paramref name="now"/> は今のフレーム（どちらもタイムラインの上の値）。
    /// 立ち絵アイテムが始まる前に終わったアイテム（End が tachieStart 以下）は見ない。
    /// </summary>
    public static T? PickContinued<T>(IEnumerable<FaceCandidate<T>> items, long tachieStart, long now) where T : class
    {
        FaceCandidate<T>? last = null;
        foreach (var c in items)
        {
            if (!c.Change) continue;
            if (c.End > now || c.End <= tachieStart) continue; // まだ終わっていない・立ち絵アイテムの前に終わった
            if (last is not { } l || c.End > l.End || (c.End == l.End && c.Layer >= l.Layer))
                last = c;
        }
        return last is { Keep: true } k ? k.Face : null;
    }
}
