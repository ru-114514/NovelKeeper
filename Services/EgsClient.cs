using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using NovelKeeper.Models;
using HtmlAgilityPack;

namespace NovelKeeper.Services;

public class EgsException(string message) : Exception(message);

/// <summary>批評空間の作品（検索結果）</summary>
public record EgsGame(int Id, string Title, string Brand, string SellDay, int? Median, int? Average = null, int? Count = null);

/// <summary>作品の最新の情報（中央値・平均値・データ数・発売日）</summary>
public record EgsGameInfo(int Id, string SellDay, int? Median, int? Average, int? Count);

/// <summary>批評空間に登録されている自分の記録</summary>
public record EgsUserRecord(int GameId, bool Played, DateTime? ClearDate, bool GiveUp, int? Score, bool Possession, DateTime? Registered = null);

/// <summary>一括取り込み用：作品情報と自分の記録をまとめたもの</summary>
public record EgsMyGame(EgsGame Game, bool Played, DateTime? ClearDate, bool Possession, bool GiveUp, int? Score, DateTime? Registered = null);

/// <summary>一括取り込みの範囲</summary>
public enum ImportScope
{
    PlayedOnly,          // プレイ済だけ
    PlayedAndPossession, // プレイ済＋所持
    All,                 // 批評空間に登録しているすべて
}

/// <summary>
/// 批評空間との通信。
///  - 読み込み：SQLページに SELECT 文を送り、結果の表を解析する
///  - 書き込み：ログインして得点登録フォームを読み込み、必要な項目だけ書き換えて送信する
/// </summary>
public partial class EgsClient
{
    private readonly EgsConfig _cfg;
    private HttpClient _http;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private long? _lastRequest; // 前回の通信が終わった時刻（Stopwatch の値。PC の時計を合わせても狂わない）

    /// <summary>テストで通信を差し替えるための工場（null なら通常の通信）</summary>
    private readonly Func<HttpMessageHandler>? _handlerFactory;

    public bool LoggedIn { get; internal set; }

    static EgsClient()
    {
        // HtmlAgilityPack は初期設定だと <form> の中身を子要素として扱わないので、その設定を外す
        HtmlNode.ElementsFlags.Remove("form");
        // EUC-JP / Shift_JIS を使えるようにする
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public EgsClient(EgsConfig cfg) : this(cfg, null) { }

    internal EgsClient(EgsConfig cfg, Func<HttpMessageHandler>? handlerFactory)
    {
        _cfg = cfg;
        _handlerFactory = handlerFactory;
        _http = CreateHttp(handlerFactory);
    }

    private static HttpClient CreateHttp(Func<HttpMessageHandler>? handlerFactory)
    {
        HttpMessageHandler handler = handlerFactory?.Invoke() ?? new HttpClientHandler
        {
            CookieContainer = new CookieContainer(), // ログイン状態（Cookie）を保持
            AutomaticDecompression = DecompressionMethods.All,
        };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"NovelKeeper/{AppVersion.Text} (personal use)");
        return http;
    }

    /// <summary>ログイン状態（Cookie）を捨てる。ログイン情報の削除・別のIDへの切り替え時に使う</summary>
    public void Logout()
    {
        LoggedIn = false;
        _http = CreateHttp(_handlerFactory); // 古い方は、通信中のものがあっても壊さないよう Dispose せず、GC に任せる
    }

    /// <summary>ログインの調査用ファイルを消す</summary>
    public static void DeleteDebugFiles()
    {
        foreach (var name in new[] { "debug_login_form.txt", "debug_login_result.html", "debug_login_top.html" })
        {
            try
            {
                var path = Path.Combine(AppPaths.Dir, name);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex) { Log.Warn("古いファイルを消せなかった（動作には影響しない）", ex); }
        }
    }

    private Encoding PageEncoding => Encoding.GetEncoding(_cfg.CharSet);

    // ================================================================
    // 読み込み（SQLページ）
    // ================================================================

    /// <summary>タイトルで作品を検索する</summary>
    public async Task<List<EgsGame>> SearchAsync(string keyword)
    {
        return (await QueryAsync(EgsSearchQuery.Build(keyword))).Select(ToGame).Where(g => g.Id > 0).ToList();
    }

    /// <summary>検索結果の1行を作品にする（id, gamename, brandname, sellday, median, average2, count2 の列が必要）</summary>
    private static EgsGame ToGame(Dictionary<string, string> r) => new(
        int.TryParse(r.GetValueOrDefault("id", ""), out var id) ? id : 0,
        r.GetValueOrDefault("gamename", ""),
        r.GetValueOrDefault("brandname", ""),
        r.GetValueOrDefault("sellday", ""),
        ParseNum(r.GetValueOrDefault("median", "")),
        ParseNum(r.GetValueOrDefault("average2", "")),
        ParseNum(r.GetValueOrDefault("count2", "")));

    /// <summary>作品の最新の情報（中央値・平均値・データ数・発売日）をまとめて取得する</summary>
    public async Task<List<EgsGameInfo>> GetGameInfosAsync(IEnumerable<int> ids)
    {
        var result = new List<EgsGameInfo>();
        foreach (var chunk in ids.Distinct().Chunk(400)) // 1回の問い合わせが長くなりすぎないよう分ける
        {
            var sql = $"""
                SELECT id, sellday, median, average2, count2
                FROM gamelist
                WHERE id IN ({string.Join(",", chunk)})
                """;
            var rows = await QueryAsync(sql);
            result.AddRange(rows.Select(r => new EgsGameInfo(
                int.TryParse(r.GetValueOrDefault("id", ""), out var id) ? id : 0,
                r.GetValueOrDefault("sellday", ""),
                ParseNum(r.GetValueOrDefault("median", "")),
                ParseNum(r.GetValueOrDefault("average2", "")),
                ParseNum(r.GetValueOrDefault("count2", "")))).Where(x => x.Id > 0));
        }
        return result;
    }

    /// <summary>POV を「特徴」とみなす最小の人数</summary>
    internal const int TraitMinVotes = 2;

    /// <summary>
    /// 作品の特徴（ジャンル・総プレイ時間の中央値・POV）をまとめて取得する。
    /// POV はランクAが一定数以上のものだけを残す
    /// </summary>
    public async Task<List<GameTraits>> GetTraitsAsync(IEnumerable<int> ids, Action<int, int>? progress = null)
    {
        var all = ids.Distinct().ToList();
        var result = new List<GameTraits>();
        var done = 0;
        foreach (var chunk in all.Chunk(60)) // 批評空間のSQLは10秒で打ち切られるので、小さく分ける
        {
            var list = string.Join(",", chunk);
            var traits = chunk.ToDictionary(id => id, id => new GameTraits { EgsId = id, FetchedAt = DateTime.Now });

            foreach (var r in await QueryAsync($"SELECT id, genre, total_play_time_median FROM gamelist WHERE id IN ({list})"))
            {
                if (!int.TryParse(r.GetValueOrDefault("id", ""), out var id) || !traits.TryGetValue(id, out var t)) continue;
                t.Genre = r.GetValueOrDefault("genre", "").Trim();
                t.PlayHours = ParseNum(r.GetValueOrDefault("total_play_time_median", ""));
            }
            // 「ネガティブ」のPOVは、シナリオに関わる3つ以外は取得しない
            var kept = string.Join(",", TraitMatcher.KeptNegativePovIds);
            foreach (var r in await QueryAsync(
                         $"SELECT t.game AS game, l.title AS title FROM povgroups_toukei t JOIN povlist l ON l.id = t.pov " +
                         $"WHERE t.game IN ({list}) AND t.rank = 'A' AND t.count >= {TraitMinVotes} " +
                         $"AND (l.system_group <> 'ネガティブ' OR l.id IN ({kept}))"))
            {
                if (int.TryParse(r.GetValueOrDefault("game", ""), out var id) && traits.TryGetValue(id, out var t)
                    && r.GetValueOrDefault("title", "").Trim() is { Length: > 0 } name && !t.Pov.Contains(name))
                    t.Pov.Add(name);
            }
            result.AddRange(traits.Values);
            done += chunk.Length;
            progress?.Invoke(done, all.Count);
        }
        return result;
    }

    /// <summary>自分（uid）の userreview から、プレイ済とクリア日を取得する</summary>
    public async Task<List<EgsUserRecord>> GetUserRecordsAsync(string uid)
    {
        var clearExpr = ClearDateExpr("");
        var sql = $"""
            SELECT game, {_cfg.PlayedColumn} AS played, {clearExpr} AS cleardate, giveup AS giveup, {ScoreExpr("")} AS score, possession AS possession, userreview.timestamp AS registered
            FROM userreview
            WHERE uid = '{Esc(uid)}'
            """;
        var rows = await QueryAsync(sql);
        return rows.Select(r => new EgsUserRecord(
                int.TryParse(r.GetValueOrDefault("game", ""), out var id) ? id : 0,
                IsTrue(r.GetValueOrDefault("played", "")),
                ParseDate(r.GetValueOrDefault("cleardate", "")),
                IsTrue(r.GetValueOrDefault("giveup", "")),
                ParseInt(r.GetValueOrDefault("score", "")),
                IsTrue(r.GetValueOrDefault("possession", "")),
                ParseDate(r.GetValueOrDefault("registered", ""))))
            .Where(r => r.GameId > 0)
            .ToList();
    }

    /// <summary>
    /// 自分（uid）が批評空間に登録している作品を、範囲（scope）を指定して作品情報付きでまとめて取得する
    /// </summary>
    public async Task<List<EgsMyGame>> GetMyGamesAsync(string uid, ImportScope scope)
    {
        var clearExpr = ClearDateExpr("u.");
        var condition = scope switch
        {
            ImportScope.PlayedOnly => $"u.{_cfg.PlayedColumn} = true",
            ImportScope.PlayedAndPossession => $"u.{_cfg.PlayedColumn} = true OR u.possession = true",
            _ => "true", // 登録しているすべて
        };
        var sql = $"""
            SELECT g.id, g.gamename, b.brandname, g.sellday, g.median, g.average2, g.count2,
                   u.{_cfg.PlayedColumn} AS played, {clearExpr} AS cleardate, u.possession AS possession, u.giveup AS giveup, {ScoreExpr("u.")} AS score, u.timestamp AS registered
            FROM userreview u
            JOIN gamelist g ON u.game = g.id
            JOIN brandlist b ON g.brandname = b.id
            WHERE u.uid = '{Esc(uid)}' AND ({condition})
            ORDER BY g.sellday
            """;
        var rows = await QueryAsync(sql);
        return rows.Select(r => new EgsMyGame(
                ToGame(r),
                IsTrue(r.GetValueOrDefault("played", "")),
                ParseDate(r.GetValueOrDefault("cleardate", "")),
                IsTrue(r.GetValueOrDefault("possession", "")),
                IsTrue(r.GetValueOrDefault("giveup", "")),
                ParseInt(r.GetValueOrDefault("score", "")),
                ParseDate(r.GetValueOrDefault("registered", ""))))
            .Where(x => x.Game.Id > 0)
            .ToList();
    }

    /// <summary>
    /// 自分（uid）の得点登録フォームのその他の項目（所持・総プレイ時間・感想・platform など）を、作品ごとにまとめて取得する。
    /// 感想などの文章は、改行や記号が崩れないよう base64 にして受け取る（使えないときは、そのまま受け取る）。
    /// </summary>
    public async Task<Dictionary<int, Review>> GetReviewsAsync(string uid, int? gameId = null)
    {
        var gameFilter = gameId is int gid ? $" AND u.game = {gid}" : "";
        string Sql(bool b64)
        {
            string T(string expr, string alias) => b64
                ? $"encode(convert_to(COALESCE({expr}, ''), 'UTF8'), 'base64') AS {alias}_b64"
                : $"{expr} AS {alias}";
            return $"""
                SELECT u.game, u.possession, u.total_play_time, u.time_before_understanding_fun, u.okazu_tokuten,
                       u.before_purchase_will, u.before_tokuten, u.start_date, u.sage, u.netabare,
                       {T("u.hitokoto", "hitokoto")}, {T("u.memo", "memo")},
                       p.platform, p.operation, {T("p.memo", "pmemo")}
                FROM userreview u
                LEFT JOIN support_platform p ON p.uid = u.uid AND p.game = u.game
                WHERE u.uid = '{Esc(uid)}'{gameFilter}
                """;
        }

        List<Dictionary<string, string>> rows;
        try
        {
            rows = await QueryAsync(Sql(true));
            if (rows.Count == 0 || !rows[0].ContainsKey("memo_b64")) throw new EgsException("base64 が使えません");
        }
        catch (Exception ex) when (IsTimeout(ex))
        {
            throw; // 時間切れのときは、重い問い合わせを重ねて送らない
        }
        catch (Exception ex)
        {
            Log.Warn("感想の base64 取得に失敗したため、そのまま取得します", ex);
            rows = await QueryAsync(Sql(false)); // base64 が使えないときは、文章をそのまま受け取る
        }

        // 読み取れなかった文章は null（その項目は取り込まない。空欄で上書きしないため）
        string? TextOf(Dictionary<string, string> r, string alias)
        {
            if (r.TryGetValue(alias + "_b64", out var b))
            {
                var clean = Regex.Replace(b, @"\s", "");
                if (clean == "") return "";
                try { return Encoding.UTF8.GetString(Convert.FromBase64String(clean)); }
                catch (Exception ex) { Log.Warn("感想の base64 を読めなかったので、文章のまま受け取り直す", ex); return null; }
            }
            return r.TryGetValue(alias, out var plain) ? plain : null;
        }

        var dict = new Dictionary<int, Review>();
        foreach (var r in rows)
        {
            if (!int.TryParse(r.GetValueOrDefault("game", ""), out var id) || id <= 0 || dict.ContainsKey(id)) continue;
            var okazu = ParseInt(r.GetValueOrDefault("okazu_tokuten", ""));
            var hitokoto = TextOf(r, "hitokoto");
            var memo = TextOf(r, "memo");
            var pmemo = TextOf(r, "pmemo");
            var review = new Review
            {
                Possession = IsTrue(r.GetValueOrDefault("possession", "")),
                TotalPlayTime = ParseInt(r.GetValueOrDefault("total_play_time", "")),
                FunTime = ParseInt(r.GetValueOrDefault("time_before_understanding_fun", "")),
                Okazu = okazu is null or -999 ? null : okazu,
                PurchaseWill = r.GetValueOrDefault("before_purchase_will", "").Trim(),
                BeforeScore = ParseInt(r.GetValueOrDefault("before_tokuten", "")),
                StartDate = ParseDate(r.GetValueOrDefault("start_date", "")),
                Sage = IsTrue(r.GetValueOrDefault("sage", "")),
                Netabare = IsTrue(r.GetValueOrDefault("netabare", "")),
                Hitokoto = hitokoto ?? "",
                Memo = memo ?? "",
                Platform = ParseInt(r.GetValueOrDefault("platform", "")),
                Operation = ParseInt(r.GetValueOrDefault("operation", "")),
                PlatformMemo = pmemo ?? "",
            };
            if (hitokoto == null) review.Unreadable.Add("hitokoto");
            if (memo == null) review.Unreadable.Add("memo");
            if (pmemo == null) review.Unreadable.Add("platform");
            dict[id] = review;
        }
        return dict;
    }

    /// <summary>問い合わせが時間切れになったか（通信の時間切れ、またはサイト側のSQLの打ち切り）</summary>
    internal static bool IsTimeout(Exception ex) => ex switch
    {
        TimeoutException => true,
        TaskCanceledException => true,
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.RequestTimeout or System.Net.HttpStatusCode.GatewayTimeout } => true,
        EgsException e => e.Message.Contains("statement timeout", StringComparison.OrdinalIgnoreCase) ||
                          e.Message.Contains("canceling statement", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    /// <summary>作品の画像の候補（DMM・駿河屋・バナー・DLsite）を、批評空間の作品情報から作る</summary>
    public async Task<List<string>> GetImageCandidatesAsync(int egsId) =>
        (await GetImageCandidatesAsync(new[] { egsId }))[egsId];

    /// <summary>作品の画像の候補を、何作品分でも1回の通信で聞く（批評空間にない作品は空の一覧）</summary>
    public async Task<Dictionary<int, List<string>>> GetImageCandidatesAsync(IReadOnlyCollection<int> egsIds)
    {
        var result = egsIds.Distinct().ToDictionary(id => id, _ => new List<string>());
        if (result.Count == 0) return result;
        var rows = await QueryAsync($"SELECT id, dmm, dmm_genre, dmm_genre_2, surugaya_1, banner_url, dlsite_id, sellday FROM gamelist WHERE id IN ({string.Join(", ", result.Keys)})");
        foreach (var r in rows)
            if (int.TryParse(r.GetValueOrDefault("id", ""), out var id) && result.ContainsKey(id))
                result[id] = ImageCandidates(r);
        return result;
    }

    internal static List<string> ImageCandidates(Dictionary<string, string> r)
    {
        var list = new List<string>();
        var dmm = r.GetValueOrDefault("dmm", "").Trim();
        var genre = r.GetValueOrDefault("dmm_genre", "").Trim();
        var genre2 = r.GetValueOrDefault("dmm_genre_2", "").Trim();
        if (genre2 == "doujin" && dmm != "")
        {
            list.Add($"https://pics.dmm.co.jp/digital/game/{dmm}/{dmm}pl.jpg"); // 同人の画像は game の下にある（批評空間の作品ページと同じ）
        }
        else if (dmm != "")
        {
            if (genre != "" && genre2 != "") list.Add($"https://pics.dmm.co.jp/{genre}/{genre2}/{dmm}/{dmm}pl.jpg");
            list.Add($"https://pics.dmm.co.jp/digital/pcgame/{dmm}/{dmm}pl.jpg");
            list.Add($"https://pics.dmm.co.jp/mono/game/{dmm}/{dmm}pl.jpg");
        }
        var suruga = r.GetValueOrDefault("surugaya_1", "").Trim();
        if (suruga is not ("" or "0")) list.Add($"https://www.suruga-ya.jp/database/pics_light/game/{suruga}.jpg");
        var banner = r.GetValueOrDefault("banner_url", "").Trim();
        if (banner.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) list.Add(banner); // 取得先は GameImageService で限定する
        if (DlsiteImage(r.GetValueOrDefault("dlsite_id", "").Trim(), r.GetValueOrDefault("sellday", "")) is string dlsite) list.Add(dlsite);
        return list.Distinct().ToList();
    }

    /// <summary>
    /// DLsite の画像の場所を、作品番号から作る（作品ページは開かない）。番号の形が違えば null。
    /// フォルダは番号を1000ごとに切り上げた名前で、発売前の作品は予告（ana）の下にある
    /// </summary>
    private static string? DlsiteImage(string id, string sellday)
    {
        if (!Regex.IsMatch(id, "^[RV]J[0-9]{6,8}$")) return null;
        var digits = id[2..];
        var folder = id[..2] + ((int.Parse(digits) + 999) / 1000 * 1000).ToString().PadLeft(digits.Length, '0');
        var kind = id[0] == 'R' ? "doujin" : "professional";
        var coming = DateTime.TryParse(sellday, out var day) && day.Date > DateTime.Today;
        return $"https://img.dlsite.jp/modpub/images2/{(coming ? "ana" : "work")}/{kind}/{folder}/{id}{(coming ? "_ana" : "")}_img_main.jpg";
    }

    /// <summary>
    /// 作品の過去・開催中・予定のセール（FANZA・DLsite だけ）と、今のストアの取り扱い（批評空間に登録されているストアの番号）を、
    /// SQL 1件でまとめて取得する（通信は1秒あけるので、2回に分けると表示が1秒遅れる）
    /// </summary>
    public async Task<(List<SaleRecord> Sales, SaleListing Listing)> GetSaleInfoAsync(int egsId) =>
        ToSaleInfo(await QueryAsync(SaleInfoSql(egsId)));

    /// <summary>
    /// セールと取り扱いの SQL（作品 ID は数値なので、そのまま埋め込む）。
    /// 作品の行に、セールを LEFT JOIN でつなぐ。セールがない作品も、セールの欄が空の1行で返る（取り扱いを読むため）
    /// </summary>
    internal static string SaleInfoSql(int egsId) =>
        "SELECT g.dmm, g.dmm_genre, g.dlsite_id, s.store, s.name, s.start_timestamp, s.end_timestamp, s.content " +
        "FROM gamelist g LEFT JOIN (" +
        "SELECT cg.game, c.store, c.name, c.start_timestamp, c.end_timestamp, cg.content " +
        "FROM campaign_game cg JOIN campaignlist c ON c.id = cg.campaign " +
        $"WHERE cg.game = {egsId} AND c.store IN (2, 176)) s ON s.game = g.id " +
        $"WHERE g.id = {egsId} " +
        "ORDER BY s.start_timestamp";

    /// <summary>
    /// 複数の作品のセールと取り扱いを、まとめて取得する（作品ごとに通信しない）。
    /// 返ってこなかった作品は結果に入れない（「セールの記録なし」と取り違えないため）
    /// </summary>
    public async Task<Dictionary<int, (List<SaleRecord> Sales, SaleListing Listing)>> GetSaleInfosAsync(IEnumerable<int> egsIds, Action<int, int>? progress = null)
    {
        var all = egsIds.Distinct().ToList();
        var result = new Dictionary<int, (List<SaleRecord>, SaleListing)>();
        var done = 0;
        foreach (var chunk in all.Chunk(60)) // 批評空間のSQLは10秒で打ち切られるので、小さく分ける
        {
            foreach (var (id, info) in ToSaleInfos(await QueryAsync(SaleInfoSql(chunk)))) result[id] = info;
            progress?.Invoke(done += chunk.Length, all.Count);
        }
        return result;
    }

    internal static string SaleInfoSql(IReadOnlyList<int> egsIds)
    {
        var ids = string.Join(",", egsIds);
        return "SELECT g.id AS egs_id, g.dmm, g.dmm_genre, g.dlsite_id, s.store, s.name, s.start_timestamp, s.end_timestamp, s.content " +
               "FROM gamelist g LEFT JOIN (" +
               "SELECT cg.game, c.store, c.name, c.start_timestamp, c.end_timestamp, cg.content " +
               "FROM campaign_game cg JOIN campaignlist c ON c.id = cg.campaign " +
               $"WHERE cg.game IN ({ids}) AND c.store IN (2, 176)) s ON s.game = g.id " +
               $"WHERE g.id IN ({ids}) " +
               "ORDER BY g.id, s.start_timestamp";
    }

    /// <summary>まとめて取得した行を、作品ごとに分けて読む</summary>
    internal static Dictionary<int, (List<SaleRecord> Sales, SaleListing Listing)> ToSaleInfos(IEnumerable<Dictionary<string, string>> rows) =>
        rows.Where(r => int.TryParse(r.GetValueOrDefault("egs_id", ""), out _)).GroupBy(r => int.Parse(r["egs_id"]))
            .Select(g => (g.Key, Info: TryToSaleInfo(g.Key, g.ToList()))).Where(x => x.Info != null).ToDictionary(x => x.Key, x => x.Info!.Value);

    /// <summary>1作品の記録が読めなくても、ほかの作品は使えるようにする</summary>
    private static (List<SaleRecord> Sales, SaleListing Listing)? TryToSaleInfo(int id, List<Dictionary<string, string>> rows)
    {
        try { return ToSaleInfo(rows); }
        catch (EgsException ex)
        {
            Log.Warn($"作品 {id} のセールの記録を読めませんでした", ex);
            return null;
        }
    }

    /// <summary>SQL の結果をセールと取り扱いにする。作品の行がなければ例外。セールの欄が空の行（セールのない作品）は、セールに数えない</summary>
    internal static (List<SaleRecord> Sales, SaleListing Listing) ToSaleInfo(IReadOnlyList<Dictionary<string, string>> rows)
    {
        var listing = ToListing(rows);
        var sales = ToSaleRecords(rows.Where(r => r.GetValueOrDefault("store", "").Trim() != ""
                                                 || r.GetValueOrDefault("start_timestamp", "").Trim() != ""));
        return (sales, listing);
    }

    /// <summary>SQL の結果の行を取り扱いにする。行がなければ例外（「取り扱いなし」と取り違えないため）</summary>
    internal static SaleListing ToListing(IEnumerable<Dictionary<string, string>> rows)
    {
        var r = rows.FirstOrDefault() ?? throw new EgsException("批評空間に作品の情報が見つかりませんでした。");
        return new SaleListing(
            SaleStats.FanzaListing(r.GetValueOrDefault("dmm"), r.GetValueOrDefault("dmm_genre")),
            SaleStats.DLsiteListing(r.GetValueOrDefault("dlsite_id")));
    }

    /// <summary>SQL の結果の行をセールにする。知らないストア・開始日時が読めない行は捨てる</summary>
    internal static List<SaleRecord> ToSaleRecords(IEnumerable<Dictionary<string, string>> rows)
    {
        var list = new List<SaleRecord>();
        var skipped = 0;
        foreach (var r in rows)
        {
            var storeOk = int.TryParse(r.GetValueOrDefault("store", ""), out var store) && Enum.IsDefined(typeof(SaleStore), store);
            // 終了日時は空なら「不明」でよいが、文字があるのに読めないときは、開催中かどうかがわからないので使わない
            var endText = r.GetValueOrDefault("end_timestamp", "").Trim();
            DateTime? end = null;
            var endOk = true;
            if (endText != "")
            {
                if (TryTimestamp(endText, out var e)) end = e;
                else endOk = false;
            }
            if (!storeOk || !endOk || !TryTimestamp(r.GetValueOrDefault("start_timestamp", ""), out var start))
            {
                skipped++;
                continue;
            }
            list.Add(new SaleRecord((SaleStore)store, r.GetValueOrDefault("name", ""), start, end, r.GetValueOrDefault("content", "")));
        }
        if (skipped > 0) Log.Warn($"セールの記録のうち {skipped} 件は、ストアか開始・終了の日時が読めないので使わなかった");
        // 行はあるのに1件も読めないのは、ページの作りが変わったとき。「記録なし」と取り違えない
        if (skipped > 0 && list.Count == 0)
            throw new EgsException("批評空間のセールの記録を読み取れませんでした（ページの作りが変わった可能性があります）。");
        return list;
    }

    private static bool TryTimestamp(string s, out DateTime value) =>
        DateTime.TryParse(s.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    /// <summary>SQLページに SELECT 文を送り、結果の表を「列名→値」の辞書のリストにする</summary>
    public async Task<List<Dictionary<string, string>>> QueryAsync(string sql)
    {
        var html = await PostFormAsync(_cfg.Url(_cfg.SqlPage),
            new List<KeyValuePair<string, string>> { new(_cfg.SqlFieldName, sql) });
        return ParseResultTable(html);
    }

    private const string SqlResultMarker = "SQLの実行結果";
    private const string SqlErrorMarker = "エラー(SQL間違い)";

    /// <summary>
    /// SQLページの応答を表にする。
    /// 結果が0件のときは表が出ないので、「SQLの実行結果」の見出しがあるかで、本当に0件なのか、
    /// 別のページ（メンテナンス中・エラー）が返ってきたのかを見分ける。後者は例外にする
    /// （「記録なし」と取り違えて、同期で全作品を未登録扱いにしないため）。
    /// </summary>
    internal static List<Dictionary<string, string>> ParseResultTable(string html)
    {
        if (!html.Contains(SqlResultMarker))
        {
            if (html.Contains(SqlErrorMarker))
            {
                var detail = Regex.Match(html, @"ERROR:[^<]*").Value;
                throw new EgsException("批評空間のSQLがエラーになりました。" + HtmlEntity.DeEntitize(detail));
            }
            throw new EgsException("批評空間から想定外の応答が返りました（メンテナンス中、またはページの作りが変わった可能性があります）。");
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        // 見出し(th)を持つ表のうち、最後のものを結果の表とみなす
        var table = doc.DocumentNode.SelectNodes("//table[.//th]")?.LastOrDefault();
        var result = new List<Dictionary<string, string>>();
        if (table == null) return result;

        var headers = table.SelectNodes(".//th")!
            .Select(th => Text(th))
            .ToList();

        foreach (var tr in table.SelectNodes(".//tr") ?? Enumerable.Empty<HtmlNode>())
        {
            var tds = tr.SelectNodes("./td");
            if (tds == null) continue;
            var row = new Dictionary<string, string>();
            for (var i = 0; i < Math.Min(headers.Count, tds.Count); i++)
                row[headers[i]] = Text(tds[i]);
            result.Add(row);
        }
        return result;
    }


    // ================================================================
    // HTTP
    // ================================================================

    private Task<string> GetAsync(string url) => SendAsync(new HttpRequestMessage(HttpMethod.Get, url));

    private Task<string> PostFormAsync(string url, List<KeyValuePair<string, string>> fields)
    {
        var content = new ByteArrayContent(Encoding.ASCII.GetBytes(EncodeForm(fields)));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");
        return SendAsync(new HttpRequestMessage(HttpMethod.Post, url) { Content = content });
    }

    private string EncodeForm(List<KeyValuePair<string, string>> fields) =>
        string.Join("&", fields.Select(f =>
            HttpUtility.UrlEncode(f.Key, PageEncoding) + "=" + HttpUtility.UrlEncode(f.Value, PageEncoding)));

    /// <summary>1件ずつ、間隔をあけて送信する（送ったリクエストは、ここで片付ける）</summary>
    private async Task<string> SendAsync(HttpRequestMessage request)
    {
        using var _ = request;
        await _lock.WaitAsync();
        try
        {
            if (_lastRequest is long last)
            {
                var wait = _cfg.EffectiveIntervalMs - Stopwatch.GetElapsedTime(last).TotalMilliseconds;
                if (wait > 0) await Task.Delay(TimeSpan.FromMilliseconds(wait));
            }

            using var res = await _http.SendAsync(request);
            var html = await ReadBodyAsync(res);
            if (!res.IsSuccessStatusCode) throw StatusError(request, res, html);
            return html;
        }
        finally
        {
            // つながらなかったときも、次の通信まで間隔をあける
            _lastRequest = Stopwatch.GetTimestamp();
            _lock.Release();
        }
    }

    private async Task<string> ReadBodyAsync(HttpResponseMessage res)
    {
        var bytes = await res.Content.ReadAsByteArrayAsync();
        var enc = PageEncoding;
        var charset = res.Content.Headers.ContentType?.CharSet;
        if (!string.IsNullOrEmpty(charset))
        {
            try { enc = Encoding.GetEncoding(charset.Trim('"')); } catch (Exception ex) { Log.Warn("応答の文字コードがわからないので、設定の文字コードを使う", ex); }
        }
        return enc.GetString(bytes);
    }

    /// <summary>
    /// エラーの応答を、どのページで起きたか（送り先と、転送されたならその先）が分かる例外にする。
    /// URL の「?」より後ろは、感想などが載ることがあるので出さない。
    /// 批評空間が返したページの文（エラーの理由が書かれていることがある）は、ログにだけ先頭を残す
    /// </summary>
    internal static HttpRequestException StatusError(HttpRequestMessage request, HttpResponseMessage res, string html = "")
    {
        static string Page(Uri? u) => u?.GetLeftPart(UriPartial.Path) ?? "?";
        var sent = request.RequestUri;
        var final = res.RequestMessage?.RequestUri ?? sent;
        var where = $"{request.Method} {Page(sent)}" + (Page(final) != Page(sent) ? $" → 転送先 {Page(final)}" : "");
        var message = $"批評空間が {(int)res.StatusCode} ({res.ReasonPhrase}) を返しました: {where}";
        var doc = Load(html);
        foreach (var n in doc.DocumentNode.SelectNodes("//script|//style")?.ToList() ?? []) n.Remove();
        var text = Regex.Replace(Text(doc.DocumentNode), @"\s+", " ");
        Log.Warn(message + (text != "" ? $" ／ 返ってきたページ: {(text.Length > 300 ? text[..300] + "…" : text)}" : ""));
        return new HttpRequestException(message, null, res.StatusCode);
    }

    // ================================================================
    // 小さな補助関数
    // ================================================================

    private static HtmlDocument Load(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        return doc;
    }

    private static string Text(HtmlNode n) => HtmlEntity.DeEntitize(n.InnerText).Trim();

    private static string Attr(HtmlNode n, string name, string def = "") =>
        HtmlEntity.DeEntitize(n.GetAttributeValue(name, def));

    /// <summary>SQL の文字列リテラル用にシングルクォートをエスケープ</summary>
    private static string Esc(string s) => s.Replace("'", "''");

    private static void CheckColumnName(string name)
    {
        if (!Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$"))
            throw new EgsException($"列名が正しくありません: {name}");
    }

    /// <summary>「プレイ済」の列名を検査し、クリア日の列（未設定なら NULL）を返す</summary>
    private string ClearDateExpr(string prefix)
    {
        if (!EgsConfig.IsSet(_cfg.PlayedColumn))
            throw new EgsException("「プレイ済の列名」が空欄です。「批評空間連携」タブの「連携の詳細設定」を確認してください。");
        CheckColumnName(_cfg.PlayedColumn);
        if (!EgsConfig.IsSet(_cfg.ClearDateColumn)) return "NULL";
        CheckColumnName(_cfg.ClearDateColumn);
        return prefix + _cfg.ClearDateColumn;
    }

    /// <summary>得点の列（未設定なら NULL）</summary>
    private string ScoreExpr(string prefix)
    {
        if (!EgsConfig.IsSet(_cfg.ScoreColumn)) return "NULL";
        CheckColumnName(_cfg.ScoreColumn);
        return prefix + _cfg.ScoreColumn;
    }

    private static int? ParseInt(string s) => int.TryParse(s.Trim(), out var v) ? v : null;

    /// <summary>整数・小数どちらでも読み、整数に丸める</summary>
    private static int? ParseNum(string s) =>
        double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (int)Math.Round(v) : null;

    private static bool IsTrue(string s) =>
        s.Trim().ToLowerInvariant() is "t" or "true" or "1" or "on" or "yes";

    private static DateTime? ParseDate(string s)
    {
        s = s.Trim();
        if (s.Length >= 10 && DateTime.TryParse(s[..10], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return d.Date;
        return null;
    }
}
