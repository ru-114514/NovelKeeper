using System.Net;
using System.Text;
using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>作品の画像の取得：「サイトに画像がない」と「通信に失敗した」を分ける</summary>
public sealed class GameImageServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "NovelKeeperTests_images_" + Guid.NewGuid().ToString("N"));

    public GameImageServiceTests()
    {
        Directory.CreateDirectory(_dir);
        GameImageService.DirOverride = _dir;
        GameImageService.ClearFailures();
    }

    public void Dispose()
    {
        GameImageService.DirOverride = null;
        Directory.Delete(_dir, true);
    }

    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(string Url, DateTime At)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((HttpUtilityDecode(request.RequestUri!.ToString()), DateTime.UtcNow));
            if (request.Content != null) LastBody = await request.Content.ReadAsStringAsync(ct);
            return respond(request);
        }

        public string LastBody { get; private set; } = "";
        private static string HttpUtilityDecode(string s) => System.Web.HttpUtility.UrlDecode(s);
    }

    private static HttpResponseMessage Image(int size = 7000)
    {
        var bytes = new byte[size];
        (bytes[0], bytes[1], bytes[2]) = (0xFF, 0xD8, 0xFF);
        var res = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        res.Content.Headers.ContentType = new("image/jpeg");
        return res;
    }

    private static HttpResponseMessage Status(HttpStatusCode code) => new(code) { Content = new StringContent("") };

    private static HttpResponseMessage Table(string rows) => new(HttpStatusCode.OK)
    {
        Content = new StringContent($"""
            <div id="query_result_header"><h3>SQLの実行結果</h3></div><div id="query_result_main"><table>
            <tr><th>id</th><th>dmm</th><th>dmm_genre</th><th>dmm_genre_2</th><th>surugaya_1</th><th>banner_url</th></tr>{rows}</table></div>
            """, Encoding.UTF8, "text/html"),
    };

    private const string Row7 = "<tr><td>7</td><td>abc</td><td>digital</td><td>pcgame</td><td>123</td><td></td></tr>";
    private const string Row9 = "<tr><td>9</td><td></td><td></td><td></td><td>456</td><td>https://example.com/a.jpg</td></tr>";

    private static EgsClient Egs(Fake site) => new(new EgsConfig { EffectiveIntervalMs = 0 }, () => site);

    private static GameImageService Service(Fake images, TimeSpan gap = default) =>
        new(Egs(new Fake(_ => Table(""))), images, gap);

    private static readonly string[] TwoUrls = { "https://pics.dmm.co.jp/1.jpg", "https://www.suruga-ya.jp/2.jpg" };

    private bool HasNone(int id) => File.Exists(Path.Combine(_dir, id + ".none"));

    [Fact]
    public async Task Candidates_InBulk_EqualTheOnesAskedOneByOne()
    {
        var many = new Fake(_ => Table(Row7 + Row9));
        var all = await Egs(many).GetImageCandidatesAsync(new[] { 7, 8, 9 });

        Assert.Single(many.Requests); // まとめて1回だけ聞く
        Assert.Equal(await Egs(new Fake(_ => Table(Row7))).GetImageCandidatesAsync(7), all[7]);
        Assert.Equal(await Egs(new Fake(_ => Table(Row9))).GetImageCandidatesAsync(9), all[9]);
        Assert.NotEmpty(all[7]);
        Assert.Empty(all[8]); // 応答にない作品
    }

    private static List<string> Candidates(string dmm = "", string genre = "", string genre2 = "", string dlsite = "", string suruga = "", string sellday = "2020-01-01") =>
        EgsClient.ImageCandidates(new() { ["dmm"] = dmm, ["dmm_genre"] = genre, ["dmm_genre_2"] = genre2, ["dlsite_id"] = dlsite, ["surugaya_1"] = suruga, ["sellday"] = sellday });

    [Fact]
    public void Doujin_UsesTheSamePlaceAsTheEgsPage()
    {
        // FANZA の同人は、作品ページは doujin でも、画像は game の下にある
        Assert.Equal(["https://pics.dmm.co.jp/digital/game/d_000001/d_000001pl.jpg"], Candidates("d_000001", "digital", "doujin", suruga: "0"));
        Assert.Contains("https://pics.dmm.co.jp/digital/pcgame/abc/abcpl.jpg", Candidates("abc", "digital", "pcgame"));
    }

    [Theory]
    [InlineData("RJ123456", "work/doujin/RJ124000/RJ123456_img_main.jpg")]
    [InlineData("RJ01341157", "work/doujin/RJ01342000/RJ01341157_img_main.jpg")]
    [InlineData("RJ01342000", "work/doujin/RJ01342000/RJ01342000_img_main.jpg")] // ちょうど区切りの番号
    [InlineData("VJ01002533", "work/professional/VJ01003000/VJ01002533_img_main.jpg")]
    public void Dlsite_PlaceIsMadeFromTheNumber(string id, string path) =>
        Assert.Equal(["https://img.dlsite.jp/modpub/images2/" + path], Candidates(dlsite: id));

    [Fact]
    public void Dlsite_IsLast_AndIgnoresOddNumbers()
    {
        var urls = Candidates("abc", "digital", "pcgame", "RJ123456", "123");
        Assert.StartsWith("https://img.dlsite.jp/", urls[^1]);
        Assert.Contains(urls, u => u.Contains("suruga-ya"));
        foreach (var odd in new[] { "", "0", "BJ123456", "RJ12", "RJ123456/../x", "RJ１２３４５６" }) Assert.Empty(Candidates(dlsite: odd));
        // 発売前は、予告の画像
        Assert.Equal(["https://img.dlsite.jp/modpub/images2/ana/doujin/RJ01791000/RJ01790353_ana_img_main.jpg"],
            Candidates(dlsite: "RJ01790353", sellday: DateTime.Today.AddDays(30).ToString("yyyy-MM-dd")));
    }

    [Fact]
    public async Task MissingRecordOfTheOldRules_IsLookedUpAgain()
    {
        // DLsite などを探していなかった版の「画像なし」は、14日を待たずに探し直す
        File.WriteAllText(Path.Combine(_dir, "7.none"), DateTime.Now.ToString("s"));
        Assert.DoesNotContain(7, GameImageService.Settled());
        var site = new Fake(_ => Status(HttpStatusCode.NotFound));
        Assert.Equal(ImageFetch.Missing, await Service(site).FetchAsync(7, TwoUrls, false, default));
        Assert.Equal(2, site.Requests.Count);
        Assert.Contains(7, GameImageService.Settled()); // 今の決まりで探した記録になる
    }

    [Fact]
    public async Task Dlsite_WaitsTenTimesLonger_EvenOneByOne()
    {
        var site = new Fake(_ => Image());
        var service = Service(site, TimeSpan.FromMilliseconds(40));
        await service.FetchAsync(1, ["https://img.dlsite.jp/a.jpg"], false, default);
        await service.FetchAsync(2, ["https://pics.dmm.co.jp/b.jpg"], false, default); // ほかのサイトは待たせない
        await service.FetchAsync(3, ["https://img.dlsite.jp/c.jpg"], false, default);
        Assert.True((site.Requests[1].At - site.Requests[0].At).TotalMilliseconds < 300);
        Assert.True((site.Requests[2].At - site.Requests[0].At).TotalMilliseconds >= 380);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task NotOnSite_IsMissing_AndRemembered(HttpStatusCode code)
    {
        Assert.Equal(ImageFetch.Missing, await Service(new Fake(_ => Status(code))).FetchAsync(7, TwoUrls, false, default));
        Assert.True(HasNone(7));
        Assert.Contains(7, GameImageService.Settled());
    }

    [Fact]
    public async Task PlaceholderOrNoCandidate_IsMissing()
    {
        Assert.Equal(ImageFetch.Missing, await Service(new Fake(_ => Image(size: 500))).FetchAsync(1, TwoUrls, false, default));
        var printing = new Fake(r => r.RequestUri!.ToString().Contains("now_printing") ? Image() : Redirect("https://pics.dmm.com/mono/movie/n/now_printing/now_printing.jpg"));
        Assert.Equal(ImageFetch.Missing, await Service(printing).FetchAsync(2, TwoUrls[..1], false, default)); // 「準備中」の画像へ転送された
        Assert.Equal(ImageFetch.Missing, await Service(new Fake(_ => Image())).FetchAsync(3, [], false, default)); // 候補がない
        Assert.True(HasNone(1) && HasNone(2) && HasNone(3));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task SiteTrouble_IsFailed_AndNotRemembered(HttpStatusCode code)
    {
        Assert.Equal(ImageFetch.Failed, await Service(new Fake(_ => Status(code))).FetchAsync(7, TwoUrls, false, default));
        Assert.False(HasNone(7)); // 次にまた取りに行ける
        Assert.DoesNotContain(7, GameImageService.Settled());
    }

    private static HttpResponseMessage Redirect(string to)
    {
        var res = Status(HttpStatusCode.Found);
        res.Headers.Location = new Uri(to);
        return res;
    }

    [Fact]
    public async Task MaintenancePageOrRedirectElsewhere_IsFailed_AndNotRemembered()
    {
        // メンテナンス中の画面を「画像なし」と取り違えると、多くの作品が14日間対象から外れてしまう
        Assert.Equal(ImageFetch.Failed, await Service(new Fake(_ => new(HttpStatusCode.OK) { Content = new StringContent("<html>", Encoding.UTF8, "text/html") })).FetchAsync(1, TwoUrls, false, default));
        Assert.Equal(ImageFetch.Failed, await Service(new Fake(_ => Redirect("https://maintenance.example.com/"))).FetchAsync(2, TwoUrls, false, default));
        Assert.Equal(ImageFetch.Failed, await Service(new Fake(r => Redirect(r.RequestUri!.ToString()))).FetchAsync(3, TwoUrls, false, default)); // 転送が終わらない
        Assert.False(HasNone(1) || HasNone(2) || HasNone(3));
        // はじめから許可していない場所の候補は、取りに行かず「なし」
        var site = new Fake(_ => Image());
        Assert.Equal(ImageFetch.Missing, await Service(site).FetchAsync(4, ["https://example.com/a.jpg"], false, default));
        Assert.Empty(site.Requests);
    }

    [Fact]
    public async Task FailedOnce_IsNotRetriedAutomatically_ButAskingAgainWorks()
    {
        var ok = false;
        var images = new Fake(_ => ok ? Image() : Status(HttpStatusCode.ServiceUnavailable));
        var service = new GameImageService(Egs(new Fake(_ => Table(Row7))), images, default);
        Assert.Null(await service.GetAsync(7, default));
        var count = images.Requests.Count;
        ok = true;
        Assert.Null(await service.GetAsync(7, default)); // 画面を作り直すたびに、失敗した作品を取りに行かない
        Assert.Equal(count, images.Requests.Count);
        Assert.True(GameImageService.FailedRecently(7));
        Assert.Contains(7, GameImageService.FailedIds());

        GameImageService.Forget(7); // 「取り直す」を押した
        Assert.NotNull(await service.GetAsync(7, default));
        Assert.DoesNotContain(7, GameImageService.FailedIds());
    }

    [Fact]
    public async Task JustFoundMissing_IsNotAskedAgain()
    {
        var site = new Fake(_ => Status(HttpStatusCode.NotFound));
        var service = Service(site);
        await Task.WhenAll(service.FetchAsync(7, TwoUrls, false, default), service.FetchAsync(7, TwoUrls, false, default)); // まとめ取得と詳細欄が重なった
        Assert.Equal(2, site.Requests.Count); // 候補2つを1回ずつ
    }

    [Fact]
    public async Task ConnectionErrorOrTimeout_IsFailed_AndNotRemembered()
    {
        Assert.Equal(ImageFetch.Failed, await Service(new Fake(_ => throw new HttpRequestException("切断"))).FetchAsync(7, TwoUrls, false, default));
        Assert.Equal(ImageFetch.Failed, await Service(new Fake(_ => throw new TaskCanceledException("時間切れ"))).FetchAsync(8, TwoUrls, false, default));
        Assert.False(HasNone(7) || HasNone(8));
    }

    [Fact]
    public async Task OneCandidateFails_NextOneDecides()
    {
        var found = new Fake(r => r.RequestUri!.Host.Contains("dmm") ? Status(HttpStatusCode.BadGateway) : Image());
        Assert.Equal(ImageFetch.Found, await Service(found).FetchAsync(7, TwoUrls, false, default));
        Assert.NotNull(GameImageService.Cached(7));

        // 片方は失敗したので、「画像なし」とは言い切れない
        var unsure = new Fake(r => r.RequestUri!.Host.Contains("dmm") ? Status(HttpStatusCode.BadGateway) : Status(HttpStatusCode.NotFound));
        Assert.Equal(ImageFetch.Failed, await Service(unsure).FetchAsync(8, TwoUrls, false, default));
        Assert.False(HasNone(8));
    }

    [Fact]
    public async Task Found_SavesFile_Notifies_AndIsNotFetchedAgain()
    {
        var changed = new List<int>();
        void On(int id) => changed.Add(id);
        GameImageService.ImageChanged += On;
        try
        {
            var site = new Fake(_ => Image());
            var service = Service(site);
            Assert.Equal(ImageFetch.Found, await service.FetchAsync(7, TwoUrls, false, default));
            Assert.Equal(ImageFetch.Found, await service.FetchAsync(7, TwoUrls, false, default));
            Assert.Single(site.Requests);
            Assert.Equal([7], changed);
            Assert.Single(Directory.GetFiles(_dir)); // 書きかけのファイルを残さない
        }
        finally { GameImageService.ImageChanged -= On; }
    }

    [Fact]
    public async Task Spaced_WaitsBetweenEveryRequest()
    {
        var site = new Fake(_ => Status(HttpStatusCode.NotFound));
        var service = Service(site, TimeSpan.FromMilliseconds(120));
        await service.FetchAsync(7, TwoUrls, true, default);
        await service.FetchAsync(8, TwoUrls, true, default);
        Assert.Equal(4, site.Requests.Count);
        for (var i = 1; i < 4; i++) Assert.True((site.Requests[i].At - site.Requests[i - 1].At).TotalMilliseconds >= 100);
    }

    [Fact]
    public async Task Canceled_Throws_AndLeavesNothing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service(new Fake(_ => Image())).FetchAsync(7, TwoUrls, true, cts.Token));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Settled_ExpiresOldNone_AndCountsCustom()
    {
        File.WriteAllText(Path.Combine(_dir, "1.none"), "v2 2026-12-27T00:00:00");
        File.WriteAllText(Path.Combine(_dir, "2.none"), "v2 2026-12-27T00:00:00");
        File.SetLastWriteTime(Path.Combine(_dir, "2.none"), DateTime.Now.AddDays(-15));
        File.WriteAllText(Path.Combine(_dir, "3.custom"), "");
        File.WriteAllText(Path.Combine(_dir, "4.jpg"), "");
        File.WriteAllText(Path.Combine(_dir, "メモ.txt"), "");
        Assert.Equal([1, 3, 4], GameImageService.Settled().Order());
    }
}
