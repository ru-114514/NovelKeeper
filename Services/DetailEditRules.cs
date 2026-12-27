namespace NovelKeeper.Services;

/// <summary>詳細欄の入力が失われるかもしれない、きっかけ</summary>
public enum DetailTrigger { SelectOther, ExitApp, RestoreBackup, Reload, FilterChanged, HideToTray, SessionEnding }

/// <summary>そのまま進む／保存するか聞く／聞かずに入力を残す</summary>
public enum DetailAction { Proceed, Ask, KeepEdits }

/// <summary>
/// 詳細欄の、保存していない入力の扱い。欄のまとまりの名前 → 内容（文字列）の表どうしを比べる。
/// 画面に触れないので、そのままテストできる
/// </summary>
public static class DetailEditRules
{
    public static DetailAction Decide(DetailTrigger trigger, bool dirty, bool gameExists = true)
    {
        if (!dirty || !gameExists) return DetailAction.Proceed;
        return trigger switch
        {
            DetailTrigger.SelectOther or DetailTrigger.ExitApp or DetailTrigger.RestoreBackup => DetailAction.Ask,
            DetailTrigger.Reload or DetailTrigger.FilterChanged or DetailTrigger.HideToTray => DetailAction.KeepEdits,
            _ => DetailAction.Proceed, // Windows の終了は止めない
        };
    }

    /// <summary>手で変えた欄のまとまり（表示したときの値と、今の値が違うもの。片方にしかないものも含む）</summary>
    public static HashSet<string> Touched(IReadOnlyDictionary<string, string> shown, IReadOnlyDictionary<string, string> now) =>
        shown.Keys.Union(now.Keys)
            .Where(k => !shown.TryGetValue(k, out var a) || !now.TryGetValue(k, out var b) || a != b)
            .ToHashSet();

    /// <summary>
    /// 作品を読み直したあとの、新しい「表示したときの値」。
    /// 手で変えたまとまりは前の値のまま（まだ未保存と分かるように）、ほかは読み直した値にする
    /// </summary>
    public static Dictionary<string, string> Rebase(IReadOnlyDictionary<string, string> shown,
        IReadOnlyDictionary<string, string> refreshed, IReadOnlySet<string> touched)
    {
        var next = refreshed.Where(kv => !touched.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var k in touched)
            if (shown.TryGetValue(k, out var v)) next[k] = v;
        return next;
    }
}
