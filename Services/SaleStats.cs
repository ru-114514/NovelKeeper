using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NovelKeeper.Services;

/// <summary>セール情報タブで扱うストア（値は批評空間の campaignlist.store の番号）</summary>
public enum SaleStore { DLsite = 2, Fanza = 176 }

/// <summary>セールの記録から読み取った金額（円）と割引率（%）。読めなかったものは null</summary>
public readonly record struct SaleReading(int? Price, int? Discount);

/// <summary>批評空間のセール1回分（ストア・セール名・開始・終了・作品ごとの記録）</summary>
public record SaleRecord(SaleStore Store, string Name, DateTime Start, DateTime? End, string Content);

/// <summary>終わったセール／開催中のセール／まだ始まっていないセール（予定）</summary>
public enum SalePhase { Past, Current, Upcoming }

/// <summary>表の1行：セールと、その開催状況、記録から読み取った金額・割引率</summary>
public record SaleRow(SaleRecord Record, SalePhase Phase, int? Price, int? Discount, bool PointOnly = false);

/// <summary>年ごとの開催回数（開始日の年で数える）</summary>
public record YearCount(int Year, int Fanza, int DLsite, bool IsThisYear)
{
    public int Total => Fanza + DLsite;
}

/// <summary>まとめ欄の値（予定は入れない。開催中は入れる）。RecentCount は直近2年（開始が今の2年前より後）の回数</summary>
public record SaleSummary(
    int TotalCount, double? YearlyAverage, int Times,
    IReadOnlyList<(int Month, int Count)> TopMonths,
    (int Discount, int Count)? TopDiscount, (int Price, int Count)? TopPrice,
    int? MinPrice, int? MaxPrice, int RecentCount = 0);

/// <summary>急ぐ必要性のランク</summary>
public enum SaleRank { S, A, B, C }

/// <summary>
/// 判定：セール期間中か、ランク、そのランクになった理由（1行）。
/// ランクを付けないとき（取り扱いなし・パッケージ版のみ・過去セール非対象）は Rank が null で、NoRankLabel にその表示が入る
/// </summary>
public record SaleJudgement(bool OnSale, SaleRank? Rank, string Reason, string? NoRankLabel = null);

/// <summary>ストアの取り扱い（批評空間の登録から）：ダウンロード版の登録あり／パッケージ版（FANZA の通販）だけ／登録なし</summary>
public enum StoreListing { Download, PackageOnly, None }

/// <summary>FANZA・DLsite それぞれの取り扱い</summary>
public record SaleListing(StoreListing Fanza, StoreListing DLsite)
{
    /// <summary>両方ともダウンロード版の登録あり（取り扱いを調べないときの扱い）</summary>
    public static readonly SaleListing BothDownload = new(StoreListing.Download, StoreListing.Download);

    public StoreListing For(SaleStore store) => store == SaleStore.Fanza ? Fanza : DLsite;
}

/// <summary>
/// セール情報タブの計算：記録の読み取り・開催中の判定・年ごとの回数・まとめ・急ぐ必要性のランク。
/// 画面や通信には触れない。「今」の時刻は引数で受け取る
/// </summary>
public static class SaleStats
{
    public static string StoreName(SaleStore s) => s == SaleStore.Fanza ? "FANZA" : "DLsite";

    // まとめ買い（「10本で10,000円」など）は1本の値段ではないので読まない
    private static readonly Regex BundleRx = new(@"\d+\s*(本|点|作品)\s*で");
    // ポイント還元だけのキャンペーン（値引きではない）
    private static readonly Regex PointRx = new(@"(ポイント|pt)\s*(還元|バック|付与)", RegexOptions.IgnoreCase);
    // 販売を終える前のセールの名前（「最終日」「最終週」のような、ふつうのセールの言い回しは入れない）
    private static readonly Regex FinalSaleRx = new(@"ファイナルセール|最終セール|最終まとめ|販売終了|配信終了");
    private static readonly Regex PriceRx = new(@"([\d,]+)\s*円");
    // 直後に「ポイント」「pt」「還元」が付く % は値引きではないので除く
    // 小数（12.5%）も読む（整数に四捨五入する）。数字の途中から読み始めないよう、前に数字・小数点がないところから
    private static readonly Regex DiscountRx = new(@"(?<![\d.])(\d+(?:\.\d+)?)\s*%(?!\s*(ポイント|pt|還元))", RegexOptions.IgnoreCase);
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
            if (decimal.TryParse(m.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
                && (int)Math.Round(v, MidpointRounding.AwayFromZero) is int d && d is > 0 and <= 100 && (discount == null || d > discount))
                discount = d;

        if (discount == null && ArrowRx.Match(s) is { Success: true } a
            && ToInt(a.Groups[1].Value) is int before && ToInt(a.Groups[3].Value) is int after
            && before > 0 && after <= before)
            discount = (int)Math.Round(100.0 * (1 - (double)after / before), MidpointRounding.AwayFromZero);

        return new(price, discount);
    }

    public static string RankLabel(SaleRank r) => r switch
    {
        SaleRank.S => "最優先",
        SaleRank.A => "優先度高",
        SaleRank.B => "優先度中",
        _ => "優先度低",
    };

    /// <summary>
    /// 開催状況を付け、記録を読み取って、開始日時の古い順に並べる。
    /// 開催中は「開始 ≦ 今 ＜ 終了」。終了日時が空のものは開催中にしない。開始が今より後は予定
    /// </summary>
    public static List<SaleRow> Classify(IEnumerable<SaleRecord> records, DateTime now) =>
        records.OrderBy(r => r.Start).Select(r =>
        {
            var phase = r.Start > now ? SalePhase.Upcoming
                : r.End is DateTime end && now < end ? SalePhase.Current
                : SalePhase.Past;
            var read = ParseRecord(r.Content);
            return new SaleRow(r, phase, read.Price, read.Discount, IsPointOnly(r, read));
        }).ToList();

    /// <summary>
    /// ポイント還元だけのキャンペーンか：金額も割引率も読めず、記録か名前に「ポイント還元」「pt還元」などがあるもの。
    /// 値引きではないので、回数・判定・グラフ・まとめには入れない（一覧にだけ残す）
    /// </summary>
    private static bool IsPointOnly(SaleRecord r, SaleReading read) =>
        read.Price == null && read.Discount == null
        && PointRx.IsMatch((r.Content + " " + r.Name).Normalize(NormalizationForm.FormKC));

    /// <summary>回数・判定・グラフ・まとめに使う行（ポイント還元だけのキャンペーンを除く）</summary>
    public static List<SaleRow> Counted(IEnumerable<SaleRow> rows) => rows.Where(r => !r.PointOnly).ToList();

    /// <summary>予定を除いた行（集計に使う）</summary>
    private static IEnumerable<SaleRow> Held(IEnumerable<SaleRow> rows) => rows.Where(r => r.Phase != SalePhase.Upcoming);

    /// <summary>年ごとの開催回数。最初にセールがあった年から今年まで、0回の年も入れる。予定は数えない</summary>
    public static List<YearCount> CountByYear(IReadOnlyList<SaleRow> rows, DateTime now)
    {
        var held = Held(rows).ToList();
        if (held.Count == 0) return new();
        var first = held.Min(r => r.Record.Start.Year);
        var last = Math.Max(now.Year, held.Max(r => r.Record.Start.Year));
        return Enumerable.Range(first, last - first + 1).Select(y => new YearCount(y,
            held.Count(r => r.Record.Start.Year == y && r.Record.Store == SaleStore.Fanza),
            held.Count(r => r.Record.Start.Year == y && r.Record.Store == SaleStore.DLsite),
            y == now.Year)).ToList();
    }

    /// <summary>
    /// 年平均（最初の年〜去年。今年は途中なので入れない）と、判定に使う「年○回」（四捨五入）。
    /// 去年までの年がないときは、今年の回数を使う
    /// </summary>
    public static (double? Average, int Times) YearlyTimes(IReadOnlyList<YearCount> years)
    {
        var done = years.Where(y => !y.IsThisYear).ToList();
        if (done.Count == 0) return (null, years.Where(y => y.IsThisYear).Sum(y => y.Total));
        var avg = done.Average(y => (double)y.Total);
        return (avg, (int)Math.Round(avg, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// 判定に使う「年○回」：直近2年（開始が今の2年前より後）の、終わったセールの回数を、1年あたりにして四捨五入する
    /// （今開催中のセールは、それ自体を判定するので数えない。予定も数えない）。
    /// 最初のセールから2年たっていないときは、その期間で割る（1年未満は1年として数える。出たばかりの作品で少なく出すぎないように）。
    /// 昔だけセールが多かった作品は、最近の回数で見る
    /// </summary>
    public static int RecentYearlyTimes(IReadOnlyList<SaleRow> rows, DateTime now)
    {
        var past = rows.Where(r => r.Phase == SalePhase.Past).ToList();
        if (past.Count == 0) return 0;
        var recent = past.Count(r => IsRecent(r, now));
        var years = Math.Clamp((now - past.Min(r => r.Record.Start)).TotalDays / 365.25, 1, 2);
        return (int)Math.Round(recent / years, MidpointRounding.AwayFromZero);
    }

    /// <summary>直近2年のセールか（ランクの「年○回」と、まとめ欄の「直近2年で○回」で同じ線を使う）</summary>
    private static bool IsRecent(SaleRow r, DateTime now) => r.Record.Start > now.AddYears(-2);

    /// <summary>まとめ欄（頻度・最も多い月・最も多い割引率と金額・最安値・最高値）</summary>
    public static SaleSummary Summarize(IReadOnlyList<SaleRow> rows, DateTime now)
    {
        var held = Held(rows).ToList();
        var (avg, times) = YearlyTimes(CountByYear(rows, now));

        var months = held.GroupBy(r => r.Record.Start.Month).Select(g => (Month: g.Key, Count: g.Count())).ToList();
        var topMonths = months.Count == 0 ? new List<(int, int)>()
            : months.Where(m => m.Count == months.Max(x => x.Count)).OrderBy(m => m.Month).Select(m => (m.Month, m.Count)).ToList();

        // 同じ回数なら、割引率は大きいほう・金額は安いほう（買う側にうれしいほう）を出す
        var topDiscount = held.Where(r => r.Discount != null).GroupBy(r => r.Discount!.Value)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key)
            .Select(g => ((int, int)?)(g.Key, g.Count())).FirstOrDefault();
        var topPrice = held.Where(r => r.Price != null).GroupBy(r => r.Price!.Value)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => ((int, int)?)(g.Key, g.Count())).FirstOrDefault();

        var (min, max) = PriceRange(rows, null);
        var recent = held.Count(r => IsRecent(r, now));
        return new SaleSummary(held.Count, avg, times, topMonths, topDiscount, topPrice, min, max, recent);
    }

    /// <summary>
    /// 直近1年（開始が今の1年前より後）に、まとめ買いの対象になったセール。予定は入れない。
    /// 記録が「10本で10,000円」のような書き方か、セール名に「まとめ買い」が入っているもの
    /// </summary>
    public static List<SaleRow> BundlesInLastYear(IReadOnlyList<SaleRow> rows, DateTime now) =>
        Held(rows).Where(r => r.Record.Start > now.AddYears(-1) && IsBundle(r)).ToList();

    /// <summary>まとめ買いのセールか：記録が「10本で10,000円」のような書き方か、セール名に「まとめ買い」が入っているもの</summary>
    public static bool IsBundle(SaleRow r) =>
        BundleRx.IsMatch((r.Record.Content ?? "").Normalize(NormalizationForm.FormKC))
        || r.Record.Name.Normalize(NormalizationForm.FormKC).Contains("まとめ買い");

    /// <summary>そのストアで、まとめ買いのセールが一度でもあったか（予定は入れない。グラフの「まとめ買い歴あり」の札）</summary>
    public static bool HasBundle(IReadOnlyList<SaleRow> rows, SaleStore store) =>
        Held(rows).Any(r => r.Record.Store == store && IsBundle(r));

    /// <summary>読めた金額の最安・最高（予定を除き、開催中は入れる）。store が null なら2ストア合わせて</summary>
    public static (int? Min, int? Max) PriceRange(IReadOnlyList<SaleRow> rows, SaleStore? store)
    {
        var prices = Held(rows).Where(r => store == null || r.Record.Store == store).Select(r => r.Price).OfType<int>().ToList();
        return prices.Count == 0 ? (null, null) : (prices.Min(), prices.Max());
    }

    /// <summary>その行の金額が、そのストアの最安値と同じか（一覧の「最安値」の札。予定には出さない）</summary>
    public static bool IsLowest(SaleRow r, IReadOnlyList<SaleRow> rows) =>
        r.Price is int p && r.Phase != SalePhase.Upcoming && PriceRange(rows, r.Record.Store).Min == p;

    /// <summary>FANZA の取り扱い：商品の番号が空なら登録なし。種類が「mono」（通販）ならパッケージ版だけ、ほかはダウンロード版</summary>
    public static StoreListing FanzaListing(string? dmm, string? genre) =>
        string.IsNullOrWhiteSpace(dmm) ? StoreListing.None
        : string.Equals(genre?.Trim(), "mono", StringComparison.OrdinalIgnoreCase) ? StoreListing.PackageOnly
        : StoreListing.Download;

    /// <summary>DLsite の取り扱い：番号があればダウンロード版</summary>
    public static StoreListing DLsiteListing(string? id) => string.IsNullOrWhiteSpace(id) ? StoreListing.None : StoreListing.Download;

    /// <summary>
    /// 取り扱いの表示。番号の登録がないとき、そのストアで過去にセールがあれば「取り扱いなし」（売っていたのに今はない）、
    /// なければ「登録なし」（批評空間に登録されていないだけのことが多く、取り扱いがないとは言い切れない）
    /// </summary>
    public static string ListingLabel(StoreListing l, bool hadSales) => l switch
    {
        StoreListing.Download => "ダウンロード版",
        StoreListing.PackageOnly => "パッケージ版のみ",
        _ => hadSales ? "取り扱いなし" : "登録なし",
    };

    /// <summary>そのストアで、過去（開催中を含む）にセールがあったか</summary>
    public static bool HadSales(IReadOnlyList<SaleRow> rows, SaleStore store) => Held(rows).Any(r => r.Record.Store == store);

    /// <summary>
    /// 販売を終える前のセールらしいもの：ストアごとのいちばん新しいセール（予定を除く）のうち、
    /// 名前が「ファイナルセール」「最終まとめ」などのもの（いちばん新しいものを1つ。なければ null）
    /// </summary>
    public static SaleRow? FinalSale(IReadOnlyList<SaleRow> rows) =>
        Held(rows).GroupBy(r => r.Record.Store)
            .Select(g => g.OrderByDescending(r => r.Record.Start).First())
            .Where(r => FinalSaleRx.IsMatch(r.Record.Name.Normalize(NormalizationForm.FormKC)))
            .OrderByDescending(r => r.Record.Start).FirstOrDefault();

    private enum Compare { Cheaper, Same, Higher, Unknown }

    /// <summary>
    /// 取り扱いを考えた判定。上から順に：
    /// 1. どちらのストアにもダウンロード版の登録がない
    ///    → FANZA の通販の登録があれば「パッケージ版のみ」、過去にセールがあれば「取り扱いなし」（売っていたのに今は登録がない）、
    ///      どちらでもなければ「過去セール非対象」（番号もセールもない作品は、登録されていないだけのことが多い）
    /// 2. ダウンロード版の登録があるストアで、セールが一度もない → 「過去セール非対象」
    /// 3. それ以外 → ダウンロード版の登録があるストアのセールだけで、ランクを決める
    /// </summary>
    public static SaleJudgement Judge(IReadOnlyList<SaleRow> rows, DateTime now, SaleListing listing)
    {
        var onSale = rows.Any(r => r.Phase == SalePhase.Current);
        var phase = onSale ? "セール期間中" : "セール期間外";
        var stores = new[] { SaleStore.Fanza, SaleStore.DLsite }.Where(s => listing.For(s) == StoreListing.Download).ToList();
        if (stores.Count == 0)
        {
            if (listing.Fanza == StoreListing.PackageOnly)
                return new(onSale, null, $"{phase}・ダウンロード版の登録がなく、FANZA の通販（パッケージ版）だけ", "パッケージ版のみ");
            if (Held(rows).Any())
                return new(onSale, null, $"{phase}・過去にセールがあったが、今はどちらのストアにも登録がない", "取り扱いなし");
            return new(onSale, null, $"{phase}・セールの記録なし（ストアの登録もないため、取り扱いは不明）", "過去セール非対象");
        }
        var usable = rows.Where(r => stores.Contains(r.Record.Store)).ToList();
        if (!Held(usable).Any())
        {
            var where = stores.Count == 2 ? "" : $"（ダウンロード版の登録がある{StoreName(stores[0])}で）";
            return new(onSale, null, $"{phase}・セールの記録なし{where}", "過去セール非対象");
        }
        var j = JudgeRank(usable, now);
        return stores.Count == 2 ? j : j with { Reason = j.Reason + $"（{StoreName(stores[0])}のセールだけで判定）" };
    }

    /// <summary>両方のストアにダウンロード版の登録があるとして判定する</summary>
    public static SaleJudgement Judge(IReadOnlyList<SaleRow> rows, DateTime now) => Judge(rows, now, SaleListing.BothDownload);

    /// <summary>
    /// 急ぐ必要性のランク（セールの記録が1回以上あるとき）。上から順に見て、最初に当てはまったものにする。
    /// 「過去」は開催中を除いた終わったセール。比べるのは金額（どちらかが読めなければ割引率）
    /// </summary>
    private static SaleJudgement JudgeRank(IReadOnlyList<SaleRow> rows, DateTime now)
    {
        var n = RecentYearlyTimes(rows, now);
        var current = rows.Where(r => r.Phase == SalePhase.Current).ToList();
        string Result(bool onSale, SaleRank rank, string why) =>
            $"{(onSale ? "セール期間中" : "セール期間外")}・直近2年で年{n}回{(why == "" ? "" : "・" + why)} → {rank} {RankLabel(rank)}";

        if (current.Count == 0)
        {
            var rank = n <= 1 ? SaleRank.S : n == 2 ? SaleRank.A : n == 3 ? SaleRank.B : SaleRank.C;
            return new(false, rank, Result(false, rank, ""));
        }

        var past = rows.Where(r => r.Phase == SalePhase.Past).ToList();
        int? Min(IEnumerable<int?> v) => v.OfType<int>().Select(x => (int?)x).Min();
        int? Max(IEnumerable<int?> v) => v.OfType<int>().Select(x => (int?)x).Max();
        var curPrice = Min(current.Select(r => r.Price));
        var curDiscount = Max(current.Select(r => r.Discount));
        var pastMin = Min(past.Select(r => r.Price));
        var pastMaxDiscount = Max(past.Select(r => r.Discount));

        var cmp = curPrice is int p && pastMin is int m ? (p < m ? Compare.Cheaper : p == m ? Compare.Same : Compare.Higher)
            : curDiscount is int d && pastMaxDiscount is int dm ? (d > dm ? Compare.Cheaper : d == dm ? Compare.Same : Compare.Higher)
            : Compare.Unknown;
        var near = curDiscount is int cd && pastMaxDiscount is int pd && cd >= pd - 10;
        var cmpText = cmp switch
        {
            Compare.Cheaper => curPrice != null && pastMin != null ? $"今の価格{curPrice:N0}円は過去最安値{pastMin:N0}円より安い" : $"今の割引率{curDiscount}%は過去最大{pastMaxDiscount}%より大きい",
            Compare.Same => curPrice != null && pastMin != null ? $"今の価格{curPrice:N0}円は過去最安値と同じ" : $"今の割引率{curDiscount}%は過去最大と同じ",
            _ => "",
        };

        if (n <= 1) return new(true, SaleRank.S, Result(true, SaleRank.S, cmpText));
        // 初めてのセール（2ストア同時で今年2回になる場合も）は、比べる過去がないので S
        if (past.Count == 0) return new(true, SaleRank.S, Result(true, SaleRank.S, "初めてのセール"));
        if (cmp == Compare.Cheaper) return new(true, SaleRank.S, Result(true, SaleRank.S, cmpText));
        if (n == 2 && (cmp == Compare.Same || near))
            return new(true, SaleRank.A, Result(true, SaleRank.A, cmp == Compare.Same ? cmpText : $"今の割引率{curDiscount}%は過去最大{pastMaxDiscount}%に近い"));
        if (n == 3 && cmp == Compare.Same) return new(true, SaleRank.B, Result(true, SaleRank.B, cmpText));
        return new(true, SaleRank.C, Result(true, SaleRank.C, cmp == Compare.Higher && curPrice != null && pastMin != null
            ? $"今の価格{curPrice:N0}円は過去最安値{pastMin:N0}円より高い" : cmpText));
    }

    private static int? ToInt(string digits) =>
        int.TryParse(digits.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;
}
