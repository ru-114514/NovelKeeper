using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>セール情報タブの「検索した作品」：保存した記録から、今のセール・優先度・最安値を出す</summary>
public class SaleHistoryTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 21, 0, 0);

    private static SaleRecord Rec(int startDays, int? endDays, string content, SaleStore store = SaleStore.Fanza, string name = "セール") =>
        new(store, name, Now.AddDays(startDays), endDays is int e ? Now.AddDays(e) : null, content);

    private static SaleHistoryEntry E(int id, params SaleRecord[] records) =>
        new() { EgsId = id, Title = $"作品{id}", CheckedAt = Now, Records = [.. records] };

    private static SaleHistoryRow Row(params SaleRecord[] records) => SaleHistory.Describe(E(1, records), Now);

    [Fact]
    public void Current_ShowsPriceDiscountPeriodAndRank()
    {
        var r = Row(Rec(-400, -390, "3,000円 40%OFF"), Rec(-2, 5, "2,500円 50%OFF", SaleStore.DLsite));
        Assert.True(r.OnSale);
        Assert.Equal((SaleStore.DLsite, 2500, 50), (r.Sale!.Store, r.Price!.Value, r.Discount!.Value));
        Assert.Equal(Now.AddDays(5), r.Sale.End);
        Assert.Equal("S 最優先", r.RankText);
        Assert.Equal(SaleLowest.First, r.Lowest);
        Assert.Equal("初の最安値", r.LowestText);
    }

    [Theory]
    [InlineData("2,000円 50%OFF", SaleLowest.First, "初の最安値")]
    [InlineData("2,500円 40%OFF", SaleLowest.Same, "最安値")]
    [InlineData("3,000円 30%OFF", SaleLowest.No, "過去最安値 2,500円")]
    [InlineData("50%OFF", SaleLowest.Unknown, "過去最安値 2,500円")]
    public void Lowest_ComparesWithPastPrices(string now, SaleLowest expected, string text)
    {
        var r = Row(Rec(-400, -390, "2,500円"), Rec(-200, -190, "3,000円"), Rec(-1, 5, now));
        Assert.Equal((expected, text), (r.Lowest, r.LowestText));
    }

    [Fact]
    public void FirstSale_IsNotCalledLowest()
    {
        var r = Row(Rec(-1, 5, "2,500円 50%OFF"));
        Assert.Equal((SaleLowest.Unknown, "初めてのセール"), (r.Lowest, r.LowestText));
        Assert.Equal((SaleLowest.Unknown, "－"), (Row().Lowest, Row().LowestText));
    }

    [Fact]
    public void TwoStoresAtOnce_ShowsTheCheaper()
        => Assert.Equal(SaleStore.DLsite, Row(Rec(-1, 5, "2,500円"), Rec(-1, 3, "2,000円", SaleStore.DLsite)).Sale!.Store);

    /// <summary>終わりの日時を過ぎれば、通信しなくてもセール中ではなくなる。予定は始まればセール中になる</summary>
    [Fact]
    public void PhaseFollowsTheClock_WithoutFetching()
    {
        var e = E(1, Rec(-400, -390, "3,000円"), Rec(-1, 1, "2,000円"), Rec(10, 20, "1,500円"));
        Assert.True(SaleHistory.Describe(e, Now).OnSale);
        var after = SaleHistory.Describe(e, Now.AddDays(2));
        Assert.False(after.OnSale);
        Assert.Null(after.Price);
        Assert.Equal(Now.AddDays(10), after.Upcoming!.Start);
        Assert.Equal("過去最安値 2,000円", after.LowestText);
        Assert.Equal(1500, SaleHistory.Describe(e, Now.AddDays(11)).Price);
    }

    [Fact]
    public void PointOnlyCampaign_IsNotSale() => Assert.False(Row(Rec(-1, 5, "20%ポイント還元")).OnSale);

    [Fact]
    public void Sorted_OnSaleAndLowestFirst()
    {
        var past = Rec(-400, -390, "2,500円");
        var rows = SaleHistory.Rows([E(1, past), E(2, past, Rec(-1, 5, "3,000円")), E(3, past, Rec(-1, 5, "2,500円")), E(4, past, Rec(-1, 5, "2,000円"))], Now);
        Assert.Equal([4, 3, 2, 1], rows.Select(r => r.Entry.EgsId));
    }

    [Fact]
    public void LowestNow_HasOnlySalesAtLowestPrice()
    {
        var past = Rec(-400, -390, "2,500円");
        var map = SaleHistory.LowestNow([E(1, past), E(2, past, Rec(-1, 5, "3,000円")), E(3, past, Rec(-1, 5, "2,500円")), E(4, past, Rec(-1, 6, "2,000円"))], Now);
        Assert.Equal([3, 4], map.Keys.Order());
        Assert.Equal((Now.AddDays(6), "初の最安値"), map[4]);
    }

    [Fact]
    public void Put_ReplacesSameGame_AndDropsTheOldestOverLimit()
    {
        var list = new List<SaleHistoryEntry>();
        for (var i = 1; i <= SaleHistory.MaxEntries; i++) SaleHistory.Put(list, new() { EgsId = i, CheckedAt = Now.AddMinutes(i) });
        SaleHistory.Put(list, new() { EgsId = 1, Title = "新しい", CheckedAt = Now.AddDays(1) });
        Assert.Equal(SaleHistory.MaxEntries, list.Count);
        SaleHistory.Put(list, new() { EgsId = 9999, CheckedAt = Now.AddDays(1) });
        Assert.Equal(SaleHistory.MaxEntries, list.Count);
        Assert.Contains(list, e => e.Title == "新しい");
        Assert.DoesNotContain(list, e => e.EgsId == 2);
    }

    [Fact]
    public void SaveAndLoad_KeepsRecords_AndBrokenFileIsEmpty()
    {
        var dir = Directory.CreateTempSubdirectory("NovelKeeperTests_").FullName;
        try
        {
            var path = Path.Combine(dir, "egs_sales.json");
            Assert.Empty(SaleHistory.Load(path));
            var e = E(7, Rec(-1, 5, "2,000円", SaleStore.DLsite), Rec(-9, null, "x"));
            e.Fanza = StoreListing.None;
            SaleHistory.Save([e], path);
            var back = Assert.Single(SaleHistory.Load(path));
            Assert.Equal(e.Records, back.Records);
            Assert.Equal((7, "作品7", StoreListing.None, Now), (back.EgsId, back.Title, back.Fanza, back.CheckedAt));
            File.WriteAllText(path, "{こわれた");
            Assert.Empty(SaleHistory.Load(path));
            Assert.True(File.Exists(path + ".bad")); // 読めないファイルは、上書きで消えないように残す
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---- まとめて取得 ----

    private static Dictionary<string, string> Raw(string id, string store = "", string start = "", string dlsite = "RJ1") => new()
    {
        ["egs_id"] = id, ["dmm"] = "", ["dmm_genre"] = "", ["dlsite_id"] = dlsite,
        ["store"] = store, ["name"] = "n", ["start_timestamp"] = start, ["end_timestamp"] = "", ["content"] = "",
    };

    [Fact]
    public void ToSaleInfos_SplitsByGame_AndLeavesOutMissingOnes()
    {
        var map = EgsClient.ToSaleInfos([Raw("1", "2", "2026-01-01 00:00:00"), Raw("1", "176", "2026-02-01 00:00:00"), Raw("2"), Raw("4", "2", "読めない日時")]);
        Assert.Equal([1, 2], map.Keys.Order());
        Assert.Equal(2, map[1].Sales.Count);
        Assert.Empty(map[2].Sales);
        Assert.False(map.ContainsKey(3)); // 返ってこなかった作品は「記録なし」にしない
    }

    [Fact]
    public void SaleInfoSql_ForManyGames_AsksOnce()
    {
        var sql = EgsClient.SaleInfoSql([5, 8]);
        Assert.Contains("cg.game IN (5,8)", sql);
        Assert.Contains("WHERE g.id IN (5,8)", sql);
        Assert.Contains("g.id AS egs_id", sql);
    }
}
