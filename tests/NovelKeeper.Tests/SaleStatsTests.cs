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
    [InlineData("12.5%OFF", null, 13)]
    [InlineData("1,000円 7.4%OFF", 1000, 7)]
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

    private static SaleRecord R(SaleStore store, string start, string? end, string content = "", string name = "セール") =>
        new(store, name, D(start), end == null ? null : D(end), content);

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

    [Theory]
    [InlineData("20%ポイント還元", "期間限定！20%ポイント還元祭 第3弾", true)]
    [InlineData("23%ポイント還元", "セール", true)]
    [InlineData("905pt還元", "セール", true)]
    [InlineData("", "ポイント還元キャンペーン", true)]        // 記録が空でも、名前がポイント還元
    [InlineData("2,106円 71%OFF", "ポイント還元もあるセール", false)] // 値引きが読めれば、ふつうのセール
    [InlineData("1,250円", "セール", false)]
    [InlineData("10本で10,000円", "まとめ買い", false)]       // まとめ買いは値引きとして数える
    [InlineData("", "夏セール", false)]
    public void Classify_MarksPointOnlyCampaigns(string content, string name, bool expected)
    {
        var row = Assert.Single(Rows(R(SaleStore.Fanza, "2023-04-18", "2023-04-25", content, name)));
        Assert.Equal(expected, row.PointOnly);
    }

    [Fact]
    public void Counted_ExcludesPointOnlyCampaigns()
    {
        // ポイント還元だけのキャンペーンは値引きではないので、回数・判定・グラフに入れない（一覧にだけ残す）
        var rows = Rows(
            R(SaleStore.Fanza, "2019-09-03", "2019-09-26", "2,106円 71%OFF"),
            R(SaleStore.Fanza, "2023-04-18", "2023-04-25", "20%ポイント還元"),
            R(SaleStore.Fanza, "2026-11-01", "2026-11-30", "23%ポイント還元")); // 開催中でも「セール期間中」にしない
        var counted = SaleStats.Counted(rows);
        Assert.Single(counted);
        Assert.Equal(1, SaleStats.Summarize(counted, Now).TotalCount);
        Assert.False(SaleStats.Judge(counted, Now).OnSale);
    }

    [Theory]
    [InlineData("10本で10,000円", "セール", true)]
    [InlineData("", "【まとめ買い】10本選んで1万円", true)]
    [InlineData("2,490円 50%OFF", "ファイナルセール", false)]
    public void IsBundle_ByRecordOrName(string content, string name, bool expected)
    {
        var row = Assert.Single(Rows(R(SaleStore.Fanza, "2023-02-09", "2023-03-31", content, name)));
        Assert.Equal(expected, SaleStats.IsBundle(row));
    }

    [Fact]
    public void HasBundle_PerStore_ExcludesUpcoming()
    {
        var rows = Rows(
            R(SaleStore.Fanza, "2015-02-09", "2015-03-31", "10本で10,000円"),   // 昔でも「まとめ買い歴あり」
            R(SaleStore.DLsite, "2026-12-01", "2026-12-31", "10本で10,000円")); // 予定は入れない
        Assert.True(SaleStats.HasBundle(rows, SaleStore.Fanza));
        Assert.False(SaleStats.HasBundle(rows, SaleStore.DLsite));
    }

    [Fact]
    public void Summarize_CountsSalesInLastTwoYears()
    {
        // 直近2年：開始が今（2026-11-08）の2年前より後。昔はセールが多くても、最近の様子がわかるように
        var s = SaleStats.Summarize(Rows(
            R(SaleStore.Fanza, "2019-03-01", "2019-03-10", ""),
            R(SaleStore.Fanza, "2020-03-01", "2020-03-10", ""),
            R(SaleStore.Fanza, "2024-11-08", "2024-11-10", ""),   // ちょうど2年前：入れない
            R(SaleStore.DLsite, "2024-11-09", "2024-11-20", ""),  // 入れる
            R(SaleStore.Fanza, "2026-11-01", "2026-11-30", ""),   // 開催中：入れる
            R(SaleStore.Fanza, "2026-12-01", "2026-12-31", "")), Now); // 予定：入れない
        Assert.Equal(5, s.TotalCount);
        Assert.Equal(2, s.RecentCount);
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
    public void BundlesInLastYear_FindsBundleRecordsAndNamesWithinOneYear()
    {
        var rows = Rows(
            R(SaleStore.Fanza, "2025-11-07", "2025-11-20", "10本で10,000円"),             // 1年より前：入れない
            R(SaleStore.Fanza, "2025-11-09", "2025-11-20", "10本で10,000円"),             // 記録がまとめ買い
            new SaleRecord(SaleStore.DLsite, "ブランド別まとめ買いセール", D("2026-04-01"), D("2026-05-01"), ""), // セール名がまとめ買い
            R(SaleStore.Fanza, "2026-06-01", "2026-06-10", "2,090円 50%OFF"),             // ふつうのセール：入れない
            R(SaleStore.DLsite, "2026-11-01", "2026-11-30", "3点で5,000円"),               // 開催中も入れる
            R(SaleStore.Fanza, "2026-12-01", "2026-12-10", "10本で10,000円"));            // 予定：入れない

        var found = SaleStats.BundlesInLastYear(rows, Now);
        Assert.Equal(new[] { D("2025-11-09"), D("2026-04-01"), D("2026-11-01") }, found.Select(r => r.Record.Start));
    }

    [Fact]
    public void BundlesInLastYear_None_IsEmpty()
    {
        Assert.Empty(SaleStats.BundlesInLastYear(Rows(R(SaleStore.Fanza, "2026-06-01", "2026-06-10", "2,090円 50%OFF")), Now));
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

    [Fact]
    public void IsLowest_PerStore_ExcludesUpcoming()
    {
        var rows = Rows(
            R(SaleStore.Fanza, "2024-12-01", "2024-12-10", "1,500円"),
            R(SaleStore.Fanza, "2025-12-01", "2025-12-10", "2,090円"),
            R(SaleStore.DLsite, "2025-07-01", "2025-07-10", "2,090円"),  // DLsite の中では最安
            R(SaleStore.Fanza, "2026-12-01", "2026-12-10", "1,500円"),  // 予定は札を出さない
            R(SaleStore.Fanza, "2025-01-01", "2025-01-10", "ポイント50%還元"));

        var lowest = rows.Where(r => SaleStats.IsLowest(r, rows)).Select(r => (r.Record.Store, r.Record.Start.Year)).ToList();
        Assert.Equal(new[] { (SaleStore.Fanza, 2024), (SaleStore.DLsite, 2025) }, lowest);
    }

    // ================================================================
    // ランク
    // ================================================================

    private static string Content(int? price, int? discount) =>
        string.Join(" ", new[] { price is int p ? $"{p:N0}円" : null, discount is int d ? $"{d}%OFF" : null }.Where(x => x != null));

    /// <summary>直近2年（2024-11-09 からの1年ずつ）に、1年あたり n 回の過去のセール（1回は過去最安値・過去最大割引、残りは高め）と、必要なら開催中のセール1回</summary>
    private static List<SaleRow> RankCase(int n, int pastMin, int pastMaxDiscount, bool onSale, int? curPrice = null, int? curDiscount = null)
    {
        var list = new List<SaleRecord>();
        for (var y = 0; y < 2; y++)
            for (var i = 0; i < n; i++)
            {
                var first = y == 0 && i == 0;
                var start = new DateTime(2024, 11, 9).AddYears(y).AddMonths(i);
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

    [Fact]
    public void Judge_OnSale_FirstSaleEver_BothStoresAtOnce_IsS()
    {
        // 初めてのセールが FANZA と DLsite で同時に開催中（今年2回になる）でも、過去の記録がないので S
        var j = SaleStats.Judge(Rows(
            R(SaleStore.Fanza, "2026-11-01", "2026-11-30", "2,090円 50%OFF"),
            R(SaleStore.DLsite, "2026-11-02", "2026-11-30", "2,090円 50%OFF")), Now);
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
    public void Judge_NoSales_IsNotSaleTarget_WithoutRank()
    {
        // 過去にセールが一度もない作品は、ランクを付けずに「過去セール非対象」とだけ出す
        var j = SaleStats.Judge(new List<SaleRow>(), Now);
        Assert.False(j.OnSale);
        Assert.Null(j.Rank);
        Assert.Equal("過去セール非対象", j.NoRankLabel);
    }

    [Fact]
    public void Judge_OnlyUpcoming_IsNotSaleTarget()
    {
        var j = SaleStats.Judge(Rows(R(SaleStore.Fanza, "2026-12-01", "2026-12-31", "1,000円 50%OFF")), Now);
        Assert.Null(j.Rank);
        Assert.Equal("過去セール非対象", j.NoRankLabel);
    }

    // ---- ストアの取り扱い（批評空間の登録） ----

    [Theory]
    [InlineData("587tgi5011", "mono", StoreListing.PackageOnly)]
    [InlineData("vsat_0123", "digital", StoreListing.Download)]
    [InlineData("vsat_0123", "", StoreListing.Download)]  // 種類が空：販売中とみなす（ランクを隠しすぎないように）
    [InlineData("", "digital", StoreListing.None)]
    [InlineData(" ", "", StoreListing.None)]
    public void FanzaListing_FromIdAndGenre(string dmm, string genre, StoreListing expected)
    {
        Assert.Equal(expected, SaleStats.FanzaListing(dmm, genre));
    }

    [Theory]
    [InlineData("VJ012345", StoreListing.Download)]
    [InlineData("", StoreListing.None)]
    public void DLsiteListing_FromId(string id, StoreListing expected)
    {
        Assert.Equal(expected, SaleStats.DLsiteListing(id));
    }

    [Fact]
    public void Judge_NoDownloadAnywhere_PackageOnly()
    {
        // 過去にセールがあっても、どちらのストアにもダウンロード版の登録がなければランクは出さない（例：BALDR SKY）
        var j = SaleStats.Judge(RankCase(1, 1500, 70, onSale: false), Now, new SaleListing(StoreListing.PackageOnly, StoreListing.None));
        Assert.Null(j.Rank);
        Assert.Equal("パッケージ版のみ", j.NoRankLabel);
    }

    [Fact]
    public void Judge_NoListingAnywhere_ButHadSales_NotHandled()
    {
        // 過去にセールがあったのに、今はどちらのストアにも番号の登録がない → 取り扱いなし
        var j = SaleStats.Judge(RankCase(1, 1500, 70, onSale: false), Now, new SaleListing(StoreListing.None, StoreListing.None));
        Assert.Null(j.Rank);
        Assert.Equal("取り扱いなし", j.NoRankLabel);
    }

    [Fact]
    public void Judge_NoListingAndNoSales_IsNotSaleTarget()
    {
        // 番号もセールの記録もない作品は、登録されていないだけのことが多い（例：催眠性指導。FANZA で買える）
        // 取り扱いなしとは言い切れないので「過去セール非対象」
        var j = SaleStats.Judge(new List<SaleRow>(), Now, new SaleListing(StoreListing.None, StoreListing.None));
        Assert.Null(j.Rank);
        Assert.Equal("過去セール非対象", j.NoRankLabel);
    }

    [Fact]
    public void Judge_PackageOnly_EvenWithoutSales()
    {
        // FANZA の通販の登録は確かな手がかりなので、セールがなくても「パッケージ版のみ」
        var j = SaleStats.Judge(new List<SaleRow>(), Now, new SaleListing(StoreListing.PackageOnly, StoreListing.None));
        Assert.Equal("パッケージ版のみ", j.NoRankLabel);
    }

    [Theory]
    [InlineData(StoreListing.Download, false, "ダウンロード版")]
    [InlineData(StoreListing.PackageOnly, false, "パッケージ版のみ")]
    [InlineData(StoreListing.None, true, "取り扱いなし")]   // セールがあったのに登録がない
    [InlineData(StoreListing.None, false, "登録なし")]      // 登録されていないだけかもしれない
    public void ListingLabel_DependsOnPastSales(StoreListing listing, bool hadSales, string expected)
    {
        Assert.Equal(expected, SaleStats.ListingLabel(listing, hadSales));
    }

    [Fact]
    public void Judge_UsesOnlyStoresWithDownload()
    {
        // FANZA は取り扱いなし（直近2年でセールは8回）、DLsite は直近2年で1回 → DLsite だけで判定して S
        var list = new List<SaleRecord>();
        foreach (var y in new[] { 2024, 2025 })
            for (var k = 0; k < 4; k++)
            {
                var start = new DateTime(y, 12, 1).AddMonths(k);
                list.Add(new SaleRecord(SaleStore.Fanza, "セール", start, start.AddDays(9), "1,500円 70%OFF"));
            }
        list.Add(R(SaleStore.DLsite, "2025-06-01", "2025-06-10", "1,500円 70%OFF"));
        var rows = SaleStats.Classify(list, Now);
        Assert.Equal(SaleRank.C, SaleStats.Judge(rows, Now).Rank); // 両方あるとき：9回÷2年＝年5回で C
        var j = SaleStats.Judge(rows, Now, new SaleListing(StoreListing.None, StoreListing.Download));
        Assert.Equal(SaleRank.S, j.Rank);
        Assert.Contains("年1回", j.Reason);
    }

    [Fact]
    public void Judge_SalesOnlyOnUnlistedStore_IsNotSaleTarget()
    {
        // セールは FANZA だけで、FANZA は今は取り扱いなし。DLsite は売っているがセールなし → 過去セール非対象
        var j = SaleStats.Judge(RankCase(2, 1500, 70, onSale: false), Now, new SaleListing(StoreListing.None, StoreListing.Download));
        Assert.Null(j.Rank);
        Assert.Equal("過去セール非対象", j.NoRankLabel);
    }

    [Fact]
    public void FinalSale_FindsLatestSaleNamedAsClosing()
    {
        var rows = Rows(
            R(SaleStore.Fanza, "2022-12-23", "2023-01-05", "498円 90%OFF", "クリスマスキャンペーン"),
            R(SaleStore.Fanza, "2023-03-23", "2023-03-31", "2,490円 50%OFF", "戯画/プロカン ファイナルセール 第3弾"));
        var hit = SaleStats.FinalSale(rows);
        Assert.NotNull(hit);
        Assert.Equal(D("2023-03-23"), hit!.Record.Start);
    }

    [Fact]
    public void FinalSale_IgnoresOrdinaryWordsAndOlderClosingSales()
    {
        // 「最終日」「最終週」はふつうのセールの言い回し。いちばん新しいセールでなければ出さない
        Assert.Null(SaleStats.FinalSale(Rows(R(SaleStore.Fanza, "2025-03-01", "2025-03-10", "", "春セール最終日"))));
        Assert.Null(SaleStats.FinalSale(Rows(
            R(SaleStore.Fanza, "2023-03-23", "2023-03-31", "", "ファイナルセール"),
            R(SaleStore.Fanza, "2025-03-01", "2025-03-10", "", "春セール"))));
    }

    [Theory]
    [InlineData(new[] { "2025-01-01", "2025-06-01", "2026-01-01", "2026-06-01" }, 2)] // 直近2年で4回 → 年2回
    [InlineData(new[] { "2024-12-01", "2026-01-01", "2026-06-01" }, 2)]               // 3回 → 年約1.5回 → 四捨五入で年2回
    [InlineData(new[] { "2015-01-01", "2016-01-01", "2017-01-01", "2018-01-01" }, 0)] // 昔だけ多い：直近2年は0回
    [InlineData(new[] { "2026-03-01", "2026-09-01" }, 2)]                             // 最初のセールから1年未満：1年として数える
    [InlineData(new[] { "2025-05-08", "2025-11-08", "2026-05-08" }, 2)]               // 最初のセールから1.5年：3回÷1.5年
    public void RecentYearlyTimes_CountsLastTwoYears(string[] starts, int expected)
    {
        var rows = Rows(starts.Select(d => R(SaleStore.Fanza, d, D(d).AddDays(7).ToString("yyyy-MM-dd"), "")).ToArray());
        Assert.Equal(expected, SaleStats.RecentYearlyTimes(rows, Now));
    }

    [Fact]
    public void Judge_OldSalesOnly_IsS()
    {
        // 昔は年に何回もセールがあっても、直近2年に1回もなければ年0回 → S
        var rows = Rows(Enumerable.Range(2015, 5).SelectMany(y => new[]
        {
            R(SaleStore.Fanza, $"{y}-03-01", $"{y}-03-10", "1,000円"),
            R(SaleStore.Fanza, $"{y}-09-01", $"{y}-09-10", "1,000円"),
        }).ToArray());
        var j = SaleStats.Judge(rows, Now);
        Assert.Equal(SaleRank.S, j.Rank);
        Assert.Contains("年0回", j.Reason);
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

    // ================================================================
    // 批評空間から取得した行の変換
    // ================================================================

    [Fact]
    public void SaleInfoSql_ReadsListingAndSales_InOneQuery()
    {
        // 取り扱い（gamelist）とセールを1回の問い合わせで取る。セールがない作品でも作品の行は返る（LEFT JOIN）
        var sql = EgsClient.SaleInfoSql(1347);
        Assert.Contains("FROM gamelist g LEFT JOIN", sql);
        Assert.Contains("g.dmm, g.dmm_genre, g.dlsite_id", sql);
        Assert.Contains("WHERE g.id = 1347", sql);
        Assert.Contains("cg.game = 1347", sql);
        Assert.Contains("c.store IN (2, 176)", sql);
        Assert.Contains("ORDER BY s.start_timestamp", sql);
    }

    private static Dictionary<string, string> InfoRow(string store, string name, string start, string end, string content) => new()
    {
        ["dmm"] = "gaga_0001", ["dmm_genre"] = "digital", ["dlsite_id"] = "",
        ["store"] = store, ["name"] = name, ["start_timestamp"] = start, ["end_timestamp"] = end, ["content"] = content,
    };

    [Fact]
    public void ToSaleInfo_ConvertsSalesAndListing()
    {
        var (sales, listing) = EgsClient.ToSaleInfo(new[]
        {
            InfoRow("176", "ウィンターセール2019", "2019-12-13 13:38:15", "2019-12-30 10:00:00", "2,090円 50%OFF"),
            InfoRow("2", "冬のセール", "2019-12-03 23:38:41", "", ""),
        });
        Assert.Equal(2, sales.Count);
        Assert.Equal(new SaleListing(StoreListing.Download, StoreListing.None), listing);
    }

    [Fact]
    public void ToSaleInfo_GameWithoutSales_IsEmptyNotError()
    {
        // セールがない作品は、セールの欄が空の行が1行だけ返る。「読めない行」として例外にしない
        var (sales, listing) = EgsClient.ToSaleInfo(new[] { InfoRow("", "", "", "", "") });
        Assert.Empty(sales);
        Assert.Equal(new SaleListing(StoreListing.Download, StoreListing.None), listing);
    }

    [Fact]
    public void ToSaleInfo_NoRow_Throws()
    {
        Assert.Throws<EgsException>(() => EgsClient.ToSaleInfo(Array.Empty<Dictionary<string, string>>()));
    }

    [Fact]
    public void ToListing_ConvertsRow()
    {
        var l = EgsClient.ToListing(new[] { new Dictionary<string, string> { ["dmm"] = "587tgi5011", ["dmm_genre"] = "mono", ["dlsite_id"] = "" } });
        Assert.Equal(new SaleListing(StoreListing.PackageOnly, StoreListing.None), l);
    }

    [Fact]
    public void ToListing_NoRow_Throws()
    {
        // 作品が見つからないのに「取り扱いなし」と出さないように
        Assert.Throws<EgsException>(() => EgsClient.ToListing(Array.Empty<Dictionary<string, string>>()));
    }

    private static Dictionary<string, string> Row(string store, string name, string start, string end, string content) => new()
    {
        ["store"] = store, ["name"] = name, ["start_timestamp"] = start, ["end_timestamp"] = end, ["content"] = content,
    };

    [Fact]
    public void ToSaleRecords_ConvertsRows()
    {
        var list = EgsClient.ToSaleRecords(new[]
        {
            Row("176", "ウィンターセール2019 第2弾", "2019-12-13 13:38:15.764003", "2019-12-30 10:00:00", "2,090円 50%OFF"),
            Row("2", "冬の最大50%OFFセール", "2019-12-03 23:38:41", "", ""),
        });

        Assert.Equal(2, list.Count);
        Assert.Equal(SaleStore.Fanza, list[0].Store);
        Assert.Equal("ウィンターセール2019 第2弾", list[0].Name);
        Assert.Equal(new DateTime(2019, 12, 13, 13, 38, 15), list[0].Start.AddTicks(-(list[0].Start.Ticks % TimeSpan.TicksPerSecond)));
        Assert.Equal(new DateTime(2019, 12, 30, 10, 0, 0), list[0].End);
        Assert.Equal("2,090円 50%OFF", list[0].Content);
        Assert.Equal(SaleStore.DLsite, list[1].Store);
        Assert.Null(list[1].End);
    }

    [Fact]
    public void ToSaleRecords_SkipsUnknownStoreAndBadDate()
    {
        var list = EgsClient.ToSaleRecords(new[]
        {
            Row("3", "Gyutto のセール", "2020-01-01 00:00:00", "2020-01-10 00:00:00", ""),
            Row("176", "日付なし", "", "", ""),
            Row("2", "残る", "2020-02-01 00:00:00", "2020-02-10 00:00:00", ""),
        });
        Assert.Equal(new[] { "残る" }, list.Select(r => r.Name));
    }

    [Fact]
    public void ToSaleRecords_AllRowsUnreadable_Throws()
    {
        // 列名や日時の書き方が変わって1件も読めないときに、「記録なし → S」と取り違えない
        Assert.Throws<EgsException>(() => EgsClient.ToSaleRecords(new[]
        {
            Row("176", "日付なし", "", "", ""),
            Row("2", "日付が変", "きのう", "", ""),
        }));
    }

    [Fact]
    public void ToSaleRecords_SkipsUnreadableEndDate()
    {
        // 終了日時の文字があるのに読めない行は、開催中かどうかがわからないので使わない（「終了日なし＝期間外」と取り違えない）
        var list = EgsClient.ToSaleRecords(new[]
        {
            Row("176", "終了が読めない", "2026-11-01 00:00:00", "2026/11/30 10:00 JST?", ""),
            Row("2", "残る", "2020-02-01 00:00:00", "2020-02-10 00:00:00", ""),
        });
        Assert.Equal(new[] { "残る" }, list.Select(r => r.Name));
    }

    [Fact]
    public void ToSaleRecords_AllEndDatesUnreadable_Throws()
    {
        Assert.Throws<EgsException>(() => EgsClient.ToSaleRecords(new[]
        {
            Row("176", "a", "2026-11-01 00:00:00", "まだ", ""),
            Row("2", "b", "2026-10-01 00:00:00", "そのうち", ""),
        }));
    }

    [Fact]
    public void ToSaleRecords_NoRows_IsEmpty()
    {
        Assert.Empty(EgsClient.ToSaleRecords(Array.Empty<Dictionary<string, string>>()));
    }

    [Fact]
    public void SalesPage_MaintenanceHtml_Throws()
    {
        // メンテナンス画面などを「セール0件」と取り違えない（0件と見てしまうと「S 最優先」が出てしまう）
        Assert.Throws<EgsException>(() => EgsClient.ParseResultTable("<html><body>ただいまメンテナンス中です</body></html>"));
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
