using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>セール情報のグラフの位置の計算（時間の目盛り・月の見出し・棒・折れ線）のテスト</summary>
public class SaleChartLayoutTests
{
    private static readonly DateTime Now = new(2026, 11, 8, 12, 0, 0);

    private static DateTime D(string s) => DateTime.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    private static SaleRecord R(SaleStore store, string start, string? end, string content = "") =>
        new(store, "セール", D(start), end == null ? null : D(end), content);

    private static List<SaleRow> Rows(params SaleRecord[] records) => SaleStats.Classify(records, Now);

    [Fact]
    public void Range_StartsJan1OfFirstYear_EndsAtLaterOfTodayAndLastEnd()
    {
        var r = SaleChartLayout.Range(Rows(
            R(SaleStore.Fanza, "2019-07-26", "2019-08-09"),
            R(SaleStore.DLsite, "2027-01-01", "2027-01-10")), Now); // 予定は入れない
        Assert.Equal((D("2019-01-01"), Now), r);

        var withCurrent = SaleChartLayout.Range(Rows(
            R(SaleStore.DLsite, "2020-03-01", "2020-03-10"),
            R(SaleStore.Fanza, "2026-11-01", "2026-12-31")), Now);
        Assert.Equal((D("2020-01-01"), D("2026-12-31")), withCurrent);
    }

    [Fact]
    public void Range_NoHeldRows_IsNull()
    {
        Assert.Null(SaleChartLayout.Range(new List<SaleRow>(), Now));
        Assert.Null(SaleChartLayout.Range(Rows(R(SaleStore.Fanza, "2027-01-01", "2027-01-10")), Now));
    }

    [Fact]
    public void ToX_MapsLinearly()
    {
        DateTime s = D("2020-01-01"), e = D("2021-01-01"); // 366日（うるう年）
        Assert.Equal(50, SaleChartLayout.ToX(s, s, e, 50, 366), 6);
        Assert.Equal(416, SaleChartLayout.ToX(e, s, e, 50, 366), 6);
        Assert.Equal(50 + 183, SaleChartLayout.ToX(D("2020-07-02"), s, e, 50, 366), 6);
    }

    [Theory]
    [InlineData(28, MonthLabelMode.EveryMonth)]
    [InlineData(27.9, MonthLabelMode.Quarterly)]
    [InlineData(10, MonthLabelMode.Quarterly)]
    [InlineData(9.9, MonthLabelMode.None)]
    public void MonthLabels_Thresholds(double pxPerMonth, MonthLabelMode expected)
    {
        Assert.Equal(expected, SaleChartLayout.MonthLabels(pxPerMonth));
    }

    [Theory]
    [InlineData(60, 1)]
    [InlineData(59.9, 2)]
    [InlineData(32, 2)]
    [InlineData(31.9, 5)]
    [InlineData(5, 5)]
    public void YearLabelStep_ThinsYearLabelsWhenNarrow(double pxPerYear, int expected)
    {
        // 太字で大きめの「2019年」が重ならないよう、狭いときは2年ごと・5年ごとにする
        Assert.Equal(expected, SaleChartLayout.YearLabelStep(pxPerYear));
    }

    [Theory]
    [InlineData(MonthLabelMode.EveryMonth, 5, true)]
    [InlineData(MonthLabelMode.Quarterly, 4, true)]
    [InlineData(MonthLabelMode.Quarterly, 5, false)]
    [InlineData(MonthLabelMode.None, 4, false)]
    public void ShowsMonthLine_FollowsMonthLabels(MonthLabelMode mode, int month, bool expected)
    {
        // 月の見出しを出さない幅では、細い線も引かない（毎月の線が灰色のもやにならないように）
        Assert.Equal(expected, SaleChartLayout.ShowsMonthLine(mode, month));
    }

    [Fact]
    public void PixelsPerMonth_UsesAverageMonthLength()
    {
        // 10年（3652.5日 ≒ 120か月）を 1200px に描くと、1か月あたり約10px
        Assert.Equal(10, SaleChartLayout.PixelsPerMonth(D("2016-01-01"), D("2016-01-01").AddDays(30.44 * 120), 1200), 6);
    }

    // 2020年を 1日 = 2px で描く
    private static readonly DateTime S = D("2020-01-01"), E = D("2021-01-01");
    private const double Left = 0, Width = 732;

    [Fact]
    public void Bars_WidthIsDuration_MinimumThreePixels()
    {
        var bars = SaleChartLayout.Bars(Rows(
            R(SaleStore.Fanza, "2020-03-01", "2020-03-11", "1,000円"),   // 10日 → 20px
            R(SaleStore.Fanza, "2020-05-01", "2020-05-01 06:00", "900円"), // 6時間 → 3px
            R(SaleStore.Fanza, "2020-07-01", null, "800円")),              // 終了日なし → 3px
            SaleStore.Fanza, S, E, Left, Width);

        var byPrice = bars.ToDictionary(b => b.Row.Price!.Value);
        Assert.Equal(20, byPrice[1000].Width, 6);
        Assert.Equal(3, byPrice[900].Width, 6);
        Assert.Equal(3, byPrice[800].Width, 6);
        Assert.Equal(SaleChartLayout.ToX(D("2020-03-01"), S, E, Left, Width), byPrice[1000].X, 6);
    }

    [Fact]
    public void Bars_SortedByPriceDescending_AndOnlyThatStore()
    {
        var bars = SaleChartLayout.Bars(Rows(
            R(SaleStore.Fanza, "2020-03-01", "2020-03-11", "1,000円"),
            R(SaleStore.Fanza, "2020-04-01", "2020-04-11", "3,000円"),
            R(SaleStore.DLsite, "2020-05-01", "2020-05-11", "5,000円"),
            R(SaleStore.Fanza, "2020-06-01", "2020-06-11", "2,000円"),
            R(SaleStore.Fanza, "2020-07-01", "2020-07-11", "")),
            SaleStore.Fanza, S, E, Left, Width);
        Assert.Equal(new[] { 3000, 2000, 1000 }, bars.Select(b => b.Row.Price!.Value));
    }

    [Fact]
    public void Bars_MinAndMaxAreStrong_OnlyMinIsLabeled_OncePerYear()
    {
        // 最安値・最高値の棒は濃い色。文字は「最安」だけ（最高値は高さでわかる）、同じ年に1つ
        var rows = Rows(
            R(SaleStore.Fanza, "2019-03-01", "2019-03-11", "1,000円"),
            R(SaleStore.Fanza, "2019-06-01", "2019-06-11", "1,000円"), // 同じ年の2回目の最安：文字なし
            R(SaleStore.Fanza, "2019-09-01", "2019-09-11", "3,000円"), // 最高：濃い色だが文字なし
            R(SaleStore.Fanza, "2020-03-01", "2020-03-11", "1,000円"), // 別の年：また「最安」
            R(SaleStore.Fanza, "2020-04-01", "2020-04-11", "2,000円"));
        var bars = SaleChartLayout.Bars(rows, SaleStore.Fanza, D("2019-01-01"), E, Left, Width)
            .OrderBy(b => b.Row.Record.Start).ToList();

        Assert.Equal(new string?[] { "最安", null, null, "最安", null }, bars.Select(b => b.Label));
        Assert.Equal(new[] { true, true, true, true, false }, bars.Select(b => b.Strong));
    }

    [Fact]
    public void Bars_MinEqualsMax_AllStrong_LabelMin()
    {
        var bars = SaleChartLayout.Bars(Rows(
            R(SaleStore.Fanza, "2020-03-01", "2020-03-11", "2,052円"),
            R(SaleStore.Fanza, "2020-06-01", "2020-06-11", "2,052円")), SaleStore.Fanza, S, E, Left, Width)
            .OrderBy(b => b.Row.Record.Start).ToList();
        Assert.All(bars, b => Assert.True(b.Strong));
        Assert.Equal(new string?[] { "最安", null }, bars.Select(b => b.Label));
    }

    [Theory]
    [InlineData(8800, 10000)]
    [InlineData(10000, 10000)]
    [InlineData(10001, 15000)]
    [InlineData(3300, 5000)]   // 5,000円以下でも、上は 5,000円
    [InlineData(0, 5000)]
    public void AxisTop_RoundsMaxUpToFiveThousand(int max, int expected)
    {
        Assert.Equal(expected, SaleChartLayout.AxisTop(max));
    }

    [Fact]
    public void PriceTicks_EveryFiveThousandFromZero()
    {
        Assert.Equal(new[] { 0, 5000, 10000 }, SaleChartLayout.PriceTicks(10000));
        Assert.Equal(new[] { 0, 5000 }, SaleChartLayout.PriceTicks(5000));
    }

    [Theory]
    [InlineData(5000, 4800, true)]    // 札（4,800円）と 5,000円の目盛りは、高さの差が 6.8px で重なる
    [InlineData(5000, 4000, false)]   // 差が 34px なら重ならない
    [InlineData(0, 300, true)]        // 0円の目盛りの近く
    public void TickHiddenByMinBadge_WhenTooClose(int tick, int min, bool expected)
    {
        // 上 10,000円・グラフの高さ 170px（1,000円 = 17px）。札の高さの分（14px）より近い目盛りの金額は出さない
        Assert.Equal(expected, SaleChartLayout.TickHiddenByMinBadge(tick, min, 10000, 170));
    }

    [Theory]
    [InlineData(100.0, 30, 200, 120)]   // ふつうは最安値の札のすぐ下（中心が 20px 下）
    [InlineData(195.0, 30, 200, 175)]   // 下に入りきらなければ、最安値の札のすぐ上
    [InlineData(null, 30, 200, 115)]    // 最安値の札がなければ、グラフの縦のまん中
    public void BundleBadgeCenter_BelowMinBadge(double? minCenter, double top, double bottom, double expected)
    {
        // 札の高さは 18px、すき間 2px。top〜bottom は札を置ける縦の範囲
        Assert.Equal(expected, SaleChartLayout.BundleBadgeCenter(minCenter, top, bottom), 6);
    }

    [Theory]
    [InlineData(100.0, 110.0, true)]
    [InlineData(100.0, 120.0, false)]
    public void TickHiddenByBadgeAt_WhenWithinBadgeHeight(double tickY, double badgeCenter, bool expected)
    {
        Assert.Equal(expected, SaleChartLayout.TickHiddenByBadgeAt(tickY, badgeCenter));
    }

    [Fact]
    public void Unpriced_AreSalesWithoutPrice()
    {
        var frames = SaleChartLayout.Unpriced(Rows(
            R(SaleStore.DLsite, "2020-04-01", "2020-05-09", "10本で10,000円"),
            R(SaleStore.DLsite, "2020-06-01", "2020-06-11", "1,000円"),
            R(SaleStore.Fanza, "2020-07-01", "2020-07-11", "")), SaleStore.DLsite, S, E, Left, Width);
        var f = Assert.Single(frames);
        Assert.Equal(D("2020-04-01"), f.Row.Record.Start);
        Assert.False(f.Strong);
        Assert.Null(f.Label);
    }

    [Fact]
    public void Points_UseMidDate_InTimeOrder_SkipUnread()
    {
        var pts = SaleChartLayout.Points(Rows(
            R(SaleStore.Fanza, "2020-06-01", "2020-06-11", "50%OFF"),
            R(SaleStore.Fanza, "2020-03-01", "2020-03-11", "30%OFF"),
            R(SaleStore.Fanza, "2020-08-01", "2020-08-11", "1,000円")), SaleStore.Fanza, S, E, Left, Width);
        Assert.Equal(new[] { 30, 50 }, pts.Select(p => p.Discount));
        Assert.Equal(SaleChartLayout.ToX(D("2020-03-06"), S, E, Left, Width), pts[0].X, 6);
    }
}
