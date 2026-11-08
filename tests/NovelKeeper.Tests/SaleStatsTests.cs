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
}
