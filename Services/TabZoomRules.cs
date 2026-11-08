namespace NovelKeeper.Services;

/// <summary>
/// タブごとの表示倍率（Ctrl＋ホイール）の規則：60〜200%、10% きざみ。
/// 倍率は設定（EgsConfig.TabZoom）にタブの名前ごとに持つ。100% のタブは書かない。
/// アプリ全体の倍率（EgsConfig.AppZoom）も同じ範囲。画面ではタブの倍率に、さらにアプリの倍率が掛かる
/// </summary>
public static class TabZoomRules
{
    public const double Min = 0.6, Max = 2.0;

    /// <summary>詳細設定の「アプリの表示倍率」の選択肢（60〜200%、10% きざみ）</summary>
    public static IReadOnlyList<double> Choices { get; } =
        Enumerable.Range(6, 15).Select(i => i / 10.0).ToList();

    /// <summary>範囲に収めて、小数1桁に丸める（数でない値は 100%）</summary>
    public static double Normalize(double zoom) =>
        double.IsFinite(zoom) ? Math.Round(Math.Clamp(zoom, Min, Max), 1, MidpointRounding.AwayFromZero) : 1.0;

    /// <summary>ホイール1回分：奥へ回すと 10% 大きく、手前へ回すと 10% 小さく</summary>
    public static double Step(double current, int wheelDelta) =>
        Normalize(Normalize(current) + (wheelDelta > 0 ? 0.1 : wheelDelta < 0 ? -0.1 : 0));

    /// <summary>そのタブの倍率（書いていなければ 100%。読んだ値は信用せず、範囲に収める）</summary>
    public static double Get(IReadOnlyDictionary<string, double>? map, string tab) =>
        map != null && map.TryGetValue(tab, out var z) ? Normalize(z) : 1.0;

    /// <summary>そのタブの倍率を書く（100% なら消す）</summary>
    public static void Set(Dictionary<string, double> map, string tab, double zoom)
    {
        var z = Normalize(zoom);
        if (Math.Abs(z - 1.0) < 0.001) map.Remove(tab);
        else map[tab] = z;
    }
}
