namespace NovelKeeper.Services;

/// <summary>月の見出しの出し方（毎月／1・4・7・10 月だけ／出さない）</summary>
public enum MonthLabelMode { EveryMonth, Quarterly, None }

/// <summary>グラフの棒（または金額が読めないセールの枠）1つ分の、横の位置と幅。Label は「最安」の文字（なければ null）</summary>
public record ChartBar(SaleRow Row, double X, double Width, bool Strong, string? Label);

/// <summary>割引率の折れ線の点1つ分</summary>
public record ChartPoint(double X, int Discount);

/// <summary>
/// セール情報のグラフの位置の計算：横の軸は本当の日付の目盛りで、棒は開催した期間の幅で立てる。
/// 画面には触れない（描くのは SaleTabView.Chart.cs）
/// </summary>
public static class SaleChartLayout
{
    private const double DaysPerMonth = 30.44;
    private const double MinBarWidth = 3;
    private const int PriceStep = 5000;      // 金額の目盛りの間隔
    private const double BadgeHeight = 14;   // 最安値の札と重ならないよう、これより近い目盛りの金額は出さない

    /// <summary>金額の軸のいちばん上：最高値を 5,000円単位で切り上げた金額（5,000円以下なら 5,000円）</summary>
    public static int AxisTop(int max) => Math.Max(1, (max + PriceStep - 1) / PriceStep) * PriceStep;

    /// <summary>金額の目盛り：0円から軸のいちばん上まで、5,000円ごと</summary>
    public static List<int> PriceTicks(int top) =>
        Enumerable.Range(0, top / PriceStep + 1).Select(i => i * PriceStep).ToList();

    private const double ChartBadgeHeight = 18; // グラフの左の札（最安値・まとめ買い歴あり）の高さ
    private const double BadgeGap = 2;

    /// <summary>
    /// 「まとめ買い歴あり」の札の、縦のまん中の位置：最安値の札のすぐ下。下に入りきらなければすぐ上。
    /// 最安値の札がなければ、札を置ける範囲（top〜bottom）の縦のまん中
    /// </summary>
    public static double BundleBadgeCenter(double? minBadgeCenter, double top, double bottom)
    {
        if (minBadgeCenter is not double m) return (top + bottom) / 2;
        var step = ChartBadgeHeight + BadgeGap;
        return m + step + ChartBadgeHeight / 2 <= bottom ? m + step : m - step;
    }

    /// <summary>目盛りの金額（高さ 13px ほど）が、その位置の札と重なるか（重なるなら、目盛りの金額は出さない）</summary>
    public static bool TickHiddenByBadgeAt(double tickY, double badgeCenter) => Math.Abs(tickY - badgeCenter) < 16;

    /// <summary>目盛りの金額が、最安値の札と重なるか（重なるなら、目盛りの金額は出さずに札を優先する）</summary>
    public static bool TickHiddenByMinBadge(int tick, int min, int top, double plotHeight) =>
        top > 0 && Math.Abs(tick - min) * plotHeight / top < BadgeHeight;

    /// <summary>終了日（空なら開始日）</summary>
    public static DateTime EndOf(SaleRow r) => r.Record.End ?? r.Record.Start;

    /// <summary>
    /// 軸の範囲：予定を除く行（2ストア合わせて）の、いちばん古い開始日の年の 1 月 1 日から、
    /// 今日といちばん遅い終了日の遅いほうまで。行がなければ null
    /// </summary>
    public static (DateTime Start, DateTime End)? Range(IReadOnlyList<SaleRow> rows, DateTime now)
    {
        var held = rows.Where(r => r.Phase != SalePhase.Upcoming).ToList();
        if (held.Count == 0) return null;
        var start = new DateTime(held.Min(r => r.Record.Start).Year, 1, 1);
        var end = held.Max(EndOf);
        return (start, end > now ? end : now);
    }

    /// <summary>日付 → 横の位置</summary>
    public static double ToX(DateTime d, DateTime start, DateTime end, double left, double width)
    {
        var span = (end - start).TotalDays;
        return span <= 0 ? left : left + width * (d - start).TotalDays / span;
    }

    /// <summary>1か月あたりの幅（ピクセル）</summary>
    public static double PixelsPerMonth(DateTime start, DateTime end, double width)
    {
        var months = (end - start).TotalDays / DaysPerMonth;
        return months <= 0 ? width : width / months;
    }

    /// <summary>1か月あたりの幅から、月の見出しの出し方を決める（28px 以上で毎月、10px 以上で 1・4・7・10 月）</summary>
    public static MonthLabelMode MonthLabels(double pixelsPerMonth) =>
        pixelsPerMonth >= 28 ? MonthLabelMode.EveryMonth : pixelsPerMonth >= 10 ? MonthLabelMode.Quarterly : MonthLabelMode.None;

    /// <summary>年の見出し（太字で大きめ）を何年ごとに出すか（1年あたり 60px 以上で毎年、32px 以上で2年ごと、それ未満は5年ごと）。区切り線は毎年引く</summary>
    public static int YearLabelStep(double pixelsPerYear) => pixelsPerYear >= 60 ? 1 : pixelsPerYear >= 32 ? 2 : 5;

    /// <summary>その月（1〜12。1月は年の線なので別）に、細い月の区切り線を引くか（見出しと同じ基準で間引く）</summary>
    public static bool ShowsMonthLine(MonthLabelMode mode, int month) =>
        mode == MonthLabelMode.EveryMonth || mode == MonthLabelMode.Quarterly && (month - 1) % 3 == 0;

    private static IEnumerable<SaleRow> Held(IReadOnlyList<SaleRow> rows, SaleStore store) =>
        rows.Where(r => r.Phase != SalePhase.Upcoming && r.Record.Store == store);

    private static (double X, double Width) Span(SaleRow r, DateTime start, DateTime end, double left, double width)
    {
        var a = ToX(r.Record.Start, start, end, left, width);
        var b = ToX(EndOf(r), start, end, left, width);
        return (a, Math.Max(MinBarWidth, b - a));
    }

    /// <summary>
    /// そのストアの、金額の読めたセールの棒。高い棒を先に描けるよう、金額の高い順に並べる。
    /// 最安値・最高値の棒は Strong。「最安」の文字は、同じ年（開始日の年）で1つだけ（最高値は高さでわかるので文字なし）
    /// </summary>
    public static List<ChartBar> Bars(IReadOnlyList<SaleRow> rows, SaleStore store, DateTime start, DateTime end, double left, double width)
    {
        var (min, max) = SaleStats.PriceRange(rows, store);
        var labeled = new HashSet<int>();
        var bars = new List<ChartBar>();
        foreach (var r in Held(rows, store).Where(r => r.Price != null).OrderBy(r => r.Record.Start))
        {
            var price = r.Price!.Value;
            var label = price == min && labeled.Add(r.Record.Start.Year) ? "最安" : null;
            var (x, w) = Span(r, start, end, left, width);
            bars.Add(new ChartBar(r, x, w, price == min || price == max, label));
        }
        return bars.OrderByDescending(b => b.Row.Price!.Value).ThenBy(b => b.Row.Record.Start).ToList();
    }

    /// <summary>そのストアの、金額の読めないセール（まとめ買いなど）。場所だけを枠で示す</summary>
    public static List<ChartBar> Unpriced(IReadOnlyList<SaleRow> rows, SaleStore store, DateTime start, DateTime end, double left, double width) =>
        Held(rows, store).Where(r => r.Price == null).OrderBy(r => r.Record.Start)
            .Select(r =>
            {
                var (x, w) = Span(r, start, end, left, width);
                return new ChartBar(r, x, w, false, null);
            }).ToList();

    /// <summary>割引率の折れ線の点：割引率の読めたセールの、開始と終了のまん中の日付。時間の順</summary>
    public static List<ChartPoint> Points(IReadOnlyList<SaleRow> rows, SaleStore store, DateTime start, DateTime end, double left, double width) =>
        Held(rows, store).Where(r => r.Discount != null)
            .Select(r => (Mid: r.Record.Start + (EndOf(r) - r.Record.Start) / 2, r.Discount!.Value))
            .OrderBy(p => p.Mid)
            .Select(p => new ChartPoint(ToX(p.Mid, start, end, left, width), p.Value)).ToList();
}
