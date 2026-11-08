using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NovelKeeper.Services;

/// <summary>セール情報タブで扱うストア（値は批評空間の campaignlist.store の番号）</summary>
public enum SaleStore { DLsite = 2, Fanza = 176 }

/// <summary>セールの記録から読み取った金額（円）と割引率（%）。読めなかったものは null</summary>
public readonly record struct SaleReading(int? Price, int? Discount);

/// <summary>
/// セール情報タブの計算：記録の読み取り・開催中の判定・年ごとの回数・まとめ・急ぐ必要性のランク。
/// 画面や通信には触れない。「今」の時刻は引数で受け取る
/// </summary>
public static class SaleStats
{
    public static string StoreName(SaleStore s) => s == SaleStore.Fanza ? "FANZA" : "DLsite";

    // まとめ買い（「10本で10,000円」など）は1本の値段ではないので読まない
    private static readonly Regex BundleRx = new(@"\d+\s*(本|点|作品)\s*で");
    private static readonly Regex PriceRx = new(@"([\d,]+)\s*円");
    // 直後に「ポイント」「pt」「還元」が付く % は値引きではないので除く
    private static readonly Regex DiscountRx = new(@"(\d+)\s*%(?!\s*(ポイント|pt|還元))", RegexOptions.IgnoreCase);
    private static readonly Regex ArrowRx = new(@"([\d,]+)\s*円\s*(→|⇒|->)\s*([\d,]+)\s*円");

    /// <summary>
    /// 記録（campaign_game.content。「2,090円 50%OFF」「4,104円 → 2,052円」など書き方は自由）から、金額と割引率を読み取る。
    /// 金額は最後の「○円」、割引率は「○%」の最大（なければ「A円→B円」から計算）
    /// </summary>
    internal static SaleReading ParseRecord(string content)
    {
        var s = (content ?? "").Normalize(NormalizationForm.FormKC); // 全角の数字・記号を半角に
        if (s.Trim() == "" || BundleRx.IsMatch(s)) return new(null, null);

        int? price = null;
        var prices = PriceRx.Matches(s);
        if (prices.Count > 0) price = ToInt(prices[^1].Groups[1].Value);

        int? discount = null;
        foreach (Match m in DiscountRx.Matches(s))
            if (ToInt(m.Groups[1].Value) is int d && d is > 0 and <= 100 && (discount == null || d > discount)) discount = d;

        if (discount == null && ArrowRx.Match(s) is { Success: true } a
            && ToInt(a.Groups[1].Value) is int before && ToInt(a.Groups[3].Value) is int after
            && before > 0 && after <= before)
            discount = (int)Math.Round(100.0 * (1 - (double)after / before), MidpointRounding.AwayFromZero);

        return new(price, discount);
    }

    private static int? ToInt(string digits) =>
        int.TryParse(digits.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;
}
