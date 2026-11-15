namespace YMM4FastPsd;

/// <summary>
/// YMM4 本体の列挙型を、番号ではなく名前で扱う（v0.1.9）。
/// C# では列挙型の値が数値としてプラグインの DLL に埋め込まれるため、YMM4 の更新で列挙型の途中に項目が足されると、
/// 古いプラグインの数値が別の項目を指してしまう（YMM4 v4.57.0.0 で CommandType に実際に起きた。開発ノート15節）。
/// 実行時の YMM4 の列挙型を名前で引けば、番号がずれても正しい項目を使える。
/// </summary>
internal static class Ymm4Enum
{
    /// <summary>実行中の YMM4 で、その名前の項目の値。見つからなければ fallback（ビルドした YMM4 の値）を返し、ログに残す。</summary>
    public static T ByName<T>(string name, T fallback) where T : struct, Enum
    {
        if (Enum.TryParse<T>(name, out var v) && Enum.IsDefined(typeof(T), v) && v.ToString() == name) return v;
        FastPsdLog.Error($"YMM4 の {typeof(T).Name} に「{name}」が見つかりません。ビルドした YMM4 の値 {Convert.ToInt64(fallback)} を使います");
        return fallback;
    }

    /// <summary>
    /// 実行中の YMM4 の列挙型の値（数値）→ こちらの列挙型の値。名前が同じ項目どうしを対応づける表を作る。
    /// 名前の対応がない値は fallback。毎フレーム使えるよう、表は一度だけ作る。
    /// </summary>
    public static Func<TFrom, TTo> MapByName<TFrom, TTo>(TTo fallback) where TFrom : struct, Enum where TTo : struct, Enum
    {
        // 列挙型をキーにした Dictionary は箱詰めしないので、毎フレーム引いてもメモリを確保しない
        var map = new Dictionary<TFrom, TTo>();
        foreach (var v in Enum.GetValues<TFrom>())
            if (Enum.TryParse<TTo>(v.ToString(), out var to) && Enum.IsDefined(to)) map[v] = to;
        return v => map.TryGetValue(v, out var to) ? to : fallback;
    }
}
