namespace NovelKeeper.Services;

/// <summary>
/// レポートの欄を、同じ置き場所（メイン・左・右・下）の中で並べる順番の決め方。
/// 欄ごとに番号（SummaryPanelState.Order）を持ち、小さい順に並べる。同じ番号なら、もとの並び（欄の一覧の順）。
/// 画面には触れない（並べるのは SummaryTabView.Layout.cs）
/// </summary>
public static class PanelOrder
{
    /// <summary>番号の小さい順に並べる（同じなら keys の順）</summary>
    public static List<string> Ordered(IEnumerable<string> keys, Func<string, int> order) =>
        keys.Select((k, i) => (k, i)).OrderBy(p => order(p.k)).ThenBy(p => p.i).Select(p => p.k).ToList();

    /// <summary>key を、before の前に入れた並びを返す（before が null なら最後。key が一覧になければ足す）</summary>
    public static List<string> MoveBefore(IReadOnlyList<string> ordered, string key, string? before)
    {
        if (before == key) return ordered.Contains(key) ? ordered.ToList() : ordered.Append(key).ToList();
        var list = ordered.Where(k => k != key).ToList();
        var at = before == null ? -1 : list.IndexOf(before);
        list.Insert(at < 0 ? list.Count : at, key);
        return list;
    }

    /// <summary>
    /// key を step 個ずらす（-1：1つ前、1：1つ後ろ、int.MinValue：先頭、int.MaxValue：最後）ときに、
    /// MoveBefore に渡す「この欄の前に」の欄（null なら最後）
    /// </summary>
    public static string? StepTarget(IReadOnlyList<string> ordered, string key, int step)
    {
        var i = IndexOf(ordered, key);
        if (i < 0) return null;
        var j = (int)Math.Clamp((long)i + step, 0, ordered.Count - 1);
        if (j <= i) return ordered[j];
        return j + 1 < ordered.Count ? ordered[j + 1] : null;
    }

    /// <summary>その向きにずらせるか（先頭は前へ、最後は後ろへ動かせない）</summary>
    public static bool CanStep(IReadOnlyList<string> ordered, string key, int step)
    {
        var i = IndexOf(ordered, key);
        return i >= 0 && (step < 0 ? i > 0 : i < ordered.Count - 1);
    }

    /// <summary>
    /// ドラッグして落とした位置（縦に並ぶ置き場所なら上からの位置、横に並ぶなら左からの位置）から、
    /// 「この欄の前に入れる」欄を返す：まん中が落とした位置より先にある、最初の欄（なければ null＝最後）。
    /// panels には、ドラッグしている欄を入れない
    /// </summary>
    public static string? DropTarget(IReadOnlyList<(string Key, double Center)> panels, double position) =>
        panels.Where(p => p.Center > position).Select(p => p.Key).FirstOrDefault();

    private static int IndexOf(IReadOnlyList<string> list, string key)
    {
        for (var i = 0; i < list.Count; i++) if (list[i] == key) return i;
        return -1;
    }
}
