using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>セール情報タブの計算（記録の読み取り・開催状況・年ごとの回数・まとめ・ランク）と、取得した行の変換のテスト</summary>
public class SaleStatsTests
{
    // ================================================================
    // 記録の読み取り
    // ================================================================

    [Theory]
    [InlineData("2,090円 50%OFF", 2090, 50)]
    [InlineData("4,104円 → 2,052円", 2052, 50)]
    [InlineData("4104円→2052円", 2052, 50)]
    [InlineData("3,000円 ⇒ 2,000円", 2000, 33)]
    [InlineData("1,980円 -> 990円", 990, 50)]
    [InlineData("1,500円", 1500, null)]
    [InlineData("70％OFF", null, 70)]
    [InlineData("30%OFF→50%OFF", null, 50)]
    [InlineData("2,090円 50%OFF 20%ポイント還元", 2090, 50)]
    [InlineData("2,090円 10%還元", 2090, null)]
    [InlineData("２，０９０円　５０％ＯＦＦ", 2090, 50)]
    [InlineData("10本で10,000円", null, null)]
    [InlineData("3点で5,000円 30%OFF", null, null)]
    [InlineData("", null, null)]
    public void ParseRecord_ReadsPriceAndDiscount(string content, int? price, int? discount)
    {
        var r = SaleStats.ParseRecord(content);
        Assert.Equal(price, r.Price);
        Assert.Equal(discount, r.Discount);
    }

    [Fact]
    public void StoreName_IsFanzaOrDLsite()
    {
        Assert.Equal("FANZA", SaleStats.StoreName(SaleStore.Fanza));
        Assert.Equal("DLsite", SaleStats.StoreName(SaleStore.DLsite));
    }

    // ================================================================
    // 開催状況・年ごとの回数・まとめ
    // ================================================================

    private static readonly DateTime Now = new(2026, 11, 8, 12, 0, 0);

    private static DateTime D(string s) => DateTime.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    private static SaleRecord R(SaleStore store, string start, string? end, string content = "") =>
        new(store, "セール", D(start), end == null ? null : D(end), content);

    private static List<SaleRow> Rows(params SaleRecord[] records) => SaleStats.Classify(records, Now);

    [Fact]
    public void Classify_MarksCurrentPastAndUpcoming()
    {
        var rows = SaleStats.Classify(new[]
        {
            R(SaleStore.Fanza, "2026-11-01", "2026-11-30", "2,090円 50%OFF"),
            R(SaleStore.Fanza, "2026-11-08 12:00", "2026-11-09"),
            R(SaleStore.DLsite, "2026-10-01", "2026-11-08 12:00"),
            R(SaleStore.DLsite, "2026-12-01", "2026-12-31"),
            R(SaleStore.Fanza, "2026-11-02", null),
        }, Now);

        // 開始日時の古い順に並ぶ
        Assert.Equal(new[] { D("2026-10-01"), D("2026-11-01"), D("2026-11-02"), D("2026-11-08 12:00"), D("2026-12-01") },
            rows.Select(r => r.Record.Start));
        Assert.Equal(new[] { SalePhase.Past, SalePhase.Current, SalePhase.Past, SalePhase.Current, SalePhase.Upcoming },
            rows.Select(r => r.Phase));
        Assert.Equal(2090, rows[1].Price);
        Assert.Equal(50, rows[1].Discount);
    }

    [Fact]
    public void CountByYear_FillsZeroYears_AndMarksThisYear()
    {
        var years = SaleStats.CountByYear(Rows(
            R(SaleStore.Fanza, "2023-03-01", "2023-03-10"),
            R(SaleStore.DLsite, "2023-05-01", "2023-05-10"),
            R(SaleStore.Fanza, "2025-07-01", "2025-07-10"),
            R(SaleStore.Fanza, "2026-12-01", "2026-12-10")), Now); // 予定は数えない

        Assert.Equal(new[]
        {
            new YearCount(2023, 1, 1, false),
            new YearCount(2024, 0, 0, false),
            new YearCount(2025, 1, 0, false),
            new YearCount(2026, 0, 0, true),
        }, years);
        Assert.Equal(2, years[0].Total);
    }

    [Fact]
    public void CountByYear_NoSales_IsEmpty()
    {
        Assert.Empty(SaleStats.CountByYear(new List<SaleRow>(), Now));
    }

    [Fact]
    public void YearlyTimes_AveragesUntilLastYear_ExcludingThisYear()
    {
        var (avg, times) = SaleStats.YearlyTimes(new[]
        {
            new YearCount(2023, 2, 1, false), new YearCount(2024, 2, 0, false),
            new YearCount(2025, 1, 1, false), new YearCount(2026, 5, 0, true),
        });
        Assert.Equal(7.0 / 3, avg!.Value, 6);
        Assert.Equal(2, times);
    }

    [Fact]
    public void YearlyTimes_RoundsHalfUp()
    {
        var (avg, times) = SaleStats.YearlyTimes(new[] { new YearCount(2024, 2, 0, false), new YearCount(2025, 3, 0, false), new YearCount(2026, 0, 0, true) });
        Assert.Equal(2.5, avg);
        Assert.Equal(3, times);
    }

    [Fact]
    public void YearlyTimes_OnlyThisYear_UsesThisYearCount()
    {
        var (avg, times) = SaleStats.YearlyTimes(new[] { new YearCount(2026, 1, 1, true) });
        Assert.Null(avg);
        Assert.Equal(2, times);
    }

    [Fact]
    public void YearlyTimes_NoSales_IsZero()
    {
        var (avg, times) = SaleStats.YearlyTimes(Array.Empty<YearCount>());
        Assert.Null(avg);
        Assert.Equal(0, times);
    }

    [Fact]
    public void Summarize_CountsMonthsDiscountsPrices()
    {
        var s = SaleStats.Summarize(Rows(
            R(SaleStore.Fanza, "2020-12-01", "2020-12-10", "2,052円 50%OFF"),
            R(SaleStore.DLsite, "2021-12-01", "2021-12-10", "2,052円 50%OFF"),
            R(SaleStore.Fanza, "2022-12-01", "2022-12-10", "2,052円 50%OFF"),
            R(SaleStore.Fanza, "2020-07-01", "2020-07-10", "2,090円 50%OFF"),
            R(SaleStore.DLsite, "2021-07-01", "2021-07-10", "2,090円 30%OFF"),
            R(SaleStore.Fanza, "2022-07-01", "2022-07-10", ""),
            R(SaleStore.DLsite, "2023-02-01", "2023-02-10", "1,000円"),
            R(SaleStore.Fanza, "2026-11-01", "2026-11-30", "800円"),   // 開催中は入れる
            R(SaleStore.Fanza, "2026-12-01", "2026-12-31", "100円")), Now); // 予定は入れない

        Assert.Equal(8, s.TotalCount);
        Assert.Equal(7.0 / 6, s.YearlyAverage!.Value, 6); // 2020〜2025：2,2,2,1,0,0
        Assert.Equal(1, s.Times);
        Assert.Equal(new[] { (7, 3), (12, 3) }, s.TopMonths);
        Assert.Equal((50, 4), s.TopDiscount);
        Assert.Equal((2052, 3), s.TopPrice);
        Assert.Equal(800, s.MinPrice);
        Assert.Equal(2090, s.MaxPrice);
    }

    [Fact]
    public void Summarize_NoReadablePrices_LeavesPriceFieldsNull()
    {
        var s = SaleStats.Summarize(Rows(
            R(SaleStore.Fanza, "2024-12-01", "2024-12-10", "10本で10,000円"),
            R(SaleStore.DLsite, "2025-12-01", "2025-12-10", "")), Now);

        Assert.Equal(2, s.TotalCount);
        Assert.Null(s.TopPrice);
        Assert.Null(s.TopDiscount);
        Assert.Null(s.MinPrice);
        Assert.Null(s.MaxPrice);
    }

    [Fact]
    public void Summarize_NoSales_IsEmpty()
    {
        var s = SaleStats.Summarize(new List<SaleRow>(), Now);
        Assert.Equal(0, s.TotalCount);
        Assert.Equal(0, s.Times);
        Assert.Empty(s.TopMonths);
    }

    [Fact]
    public void PriceRange_PerStore()
    {
        var rows = Rows(
            R(SaleStore.Fanza, "2024-12-01", "2024-12-10", "2,090円"),
            R(SaleStore.Fanza, "2025-12-01", "2025-12-10", "1,500円"),
            R(SaleStore.DLsite, "2025-07-01", "2025-07-10", "1,800円"),
            R(SaleStore.DLsite, "2026-12-01", "2026-12-10", "100円")); // 予定は入れない

        Assert.Equal((1500, 2090), SaleStats.PriceRange(rows, SaleStore.Fanza));
        Assert.Equal((1800, 1800), SaleStats.PriceRange(rows, SaleStore.DLsite));
        Assert.Equal((1500, 2090), SaleStats.PriceRange(rows, null));
    }

    // ================================================================
    // ランク
    // ================================================================

    private static string Content(int? price, int? discount) =>
        string.Join(" ", new[] { price is int p ? $"{p:N0}円" : null, discount is int d ? $"{d}%OFF" : null }.Where(x => x != null));

    /// <summary>2023〜2025年に毎年 n 回の過去のセール（1回は過去最安値・過去最大割引、残りは高め）と、必要なら開催中のセール1回</summary>
    private static List<SaleRow> RankCase(int n, int pastMin, int pastMaxDiscount, bool onSale, int? curPrice = null, int? curDiscount = null)
    {
        var list = new List<SaleRecord>();
        for (var y = 2023; y <= 2025; y++)
            for (var i = 0; i < n; i++)
            {
                var first = y == 2023 && i == 0;
                var start = new DateTime(y, 1 + i, 1);
                list.Add(new SaleRecord(SaleStore.Fanza, "過去", start, start.AddDays(7),
                    first ? Content(pastMin, pastMaxDiscount) : "3,000円 10%OFF"));
            }
        if (onSale) list.Add(R(SaleStore.DLsite, "2026-11-01", "2026-11-30", Content(curPrice, curDiscount)));
        return SaleStats.Classify(list, Now);
    }

    [Theory]
    [InlineData(1, 2090, 50, "S")]   // 年1回
    [InlineData(4, 1400, 70, "S")]   // 過去最安値より安い
    [InlineData(2, 1500, 60, "A")]   // 年2回・最安と同じ
    [InlineData(2, 2000, 60, "A")]   // 年2回・割引率の差ちょうど10
    [InlineData(2, 2000, 59, "C")]   // 年2回・差11
    [InlineData(3, 1500, 70, "B")]   // 年3回・最安と同じ
    [InlineData(3, 1600, 70, "C")]   // 年3回・最安より高い
    [InlineData(4, 1500, 70, "C")]   // 年4回・最安と同じ
    [InlineData(3, null, 80, "S")]   // 金額が読めず、割引率で比べて過去最大より大きい
    [InlineData(3, null, null, "C")] // どちらも読めない
    public void Judge_OnSale_FollowsRankTable(int n, int? curPrice, int? curDiscount, string expected)
    {
        var j = SaleStats.Judge(RankCase(n, 1500, 70, onSale: true, curPrice, curDiscount), Now);
        Assert.True(j.OnSale);
        Assert.Equal(Enum.Parse<SaleRank>(expected), j.Rank);
    }

    [Fact]
    public void Judge_OnSale_FirstSaleEver_IsS()
    {
        var j = SaleStats.Judge(Rows(R(SaleStore.Fanza, "2026-11-01", "2026-11-30", "2,090円 50%OFF")), Now);
        Assert.True(j.OnSale);
        Assert.Equal(SaleRank.S, j.Rank);
    }

    [Theory]
    [InlineData(1, "S")]
    [InlineData(2, "A")]
    [InlineData(3, "B")]
    [InlineData(4, "C")]
    public void Judge_OffSale_ByYearlyTimes(int n, string expected)
    {
        var j = SaleStats.Judge(RankCase(n, 1500, 70, onSale: false), Now);
        Assert.False(j.OnSale);
        Assert.Equal(Enum.Parse<SaleRank>(expected), j.Rank);
    }

    [Fact]
    public void Judge_OffSale_NoSales_IsS()
    {
        var j = SaleStats.Judge(new List<SaleRow>(), Now);
        Assert.False(j.OnSale);
        Assert.Equal(SaleRank.S, j.Rank);
    }

    [Fact]
    public void Judge_OffSale_OnlyUpcoming_IsS()
    {
        var j = SaleStats.Judge(Rows(R(SaleStore.Fanza, "2026-12-01", "2026-12-31", "1,000円 50%OFF")), Now);
        Assert.False(j.OnSale);
        Assert.Equal(SaleRank.S, j.Rank);
    }

    [Fact]
    public void Judge_ReasonDescribesDecision()
    {
        var j = SaleStats.Judge(RankCase(2, 1500, 50, onSale: true, 2000, 50), Now);
        Assert.Equal(SaleRank.A, j.Rank);
        Assert.Contains("セール期間中", j.Reason);
        Assert.Contains("年2回", j.Reason);
        Assert.Contains("A 優先度高", j.Reason);
    }

    [Theory]
    [InlineData(SaleRank.S, "最優先")]
    [InlineData(SaleRank.A, "優先度高")]
    [InlineData(SaleRank.B, "優先度中")]
    [InlineData(SaleRank.C, "優先度低")]
    public void RankLabel_MatchesSpec(SaleRank rank, string label)
    {
        Assert.Equal(label, SaleStats.RankLabel(rank));
    }
}
