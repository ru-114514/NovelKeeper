using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Tests;

/// <summary>足りない画像のまとめ取得：対象の選び方と、進み方・止まり方</summary>
public class ImageBulkFetchTests
{
    private static readonly IReadOnlySet<int> None = new HashSet<int>();

    private static Game G(long id, int? egsId, bool owned = true) =>
        new() { Id = id, EgsId = egsId, Review = new Review { Possession = owned } };

    [Fact]
    public void Targets_SkipUnlinkedSettledAndDuplicates()
    {
        var games = new[] { G(1, 10), G(2, null), G(3, 11), G(4, 12), G(5, 10) };
        Assert.Equal([10, 12], ImageBulkFetch.Targets(games, showBeforePurchase: true, new HashSet<int> { 11 }, None));
    }

    [Fact]
    public void Targets_FollowTheAllFilter_ForBeforePurchase()
    {
        var games = new[] { G(1, 10), G(2, 11, owned: false) };
        Assert.True(games[1].IsBeforePurchase);
        Assert.Equal([10, 11], ImageBulkFetch.Targets(games, showBeforePurchase: true, None, None));
        Assert.Equal([10], ImageBulkFetch.Targets(games, showBeforePurchase: false, None, None)); // 「すべて」に出ない作品は対象外
    }

    [Fact]
    public async Task FailedOnes_GoLast_SoTheRestIsReached()
    {
        // いつも失敗する作品が先頭に3本あっても、次に押したときは先へ進む
        var games = Enumerable.Range(1, 10).Select(i => G(i, i)).ToArray();
        var failed = new HashSet<int>();
        var got = new HashSet<int>();
        for (var press = 0; press < 2; press++)
            await ImageBulkFetch.RunAsync(ImageBulkFetch.Targets(games, true, got, failed), Lookup, (id, _, _) =>
            {
                if (id <= 3) { failed.Add(id); return Task.FromResult(ImageFetch.Failed); }
                got.Add(id);
                return Task.FromResult(ImageFetch.Found);
            }, _ => { }, default);
        Assert.Equal(7, got.Count);
        Assert.Equal([1, 2, 3], ImageBulkFetch.Targets(games, true, got, failed));
    }

    [Fact]
    public async Task NoCandidates_DoesNotResetTheFailureCount()
    {
        // 候補がない作品は通信していないので、サイトが動いている証拠にはならない
        var result = await ImageBulkFetch.RunAsync(Enumerable.Range(1, 30).ToList(),
            ids => Task.FromResult(ids.ToDictionary(i => i, i => i % 3 == 0 ? new List<string>() : ["https://pics.dmm.co.jp/" + i])),
            (_, urls, _) => Task.FromResult(urls.Count == 0 ? ImageFetch.Missing : ImageFetch.Failed), _ => { }, default);
        Assert.Equal(new BulkResult(0, 1, 3, BulkEnd.TooManyErrors), result);
    }

    private static Task<Dictionary<int, List<string>>> Lookup(IReadOnlyList<int> ids) =>
        Task.FromResult(ids.ToDictionary(i => i, i => new List<string> { "https://pics.dmm.co.jp/" + i }));

    [Fact]
    public async Task AsksPlacesIn100s_AndCountsResults()
    {
        var asked = new List<int>();
        var progress = new List<int>();
        var result = await ImageBulkFetch.RunAsync(Enumerable.Range(1, 220).ToList(),
            ids => { asked.Add(ids.Count); return Lookup(ids); },
            (id, urls, _) =>
            {
                Assert.EndsWith("/" + id, Assert.Single(urls)); // その作品の候補が渡る
                return Task.FromResult(id % 10 == 0 ? ImageFetch.Missing : ImageFetch.Found);
            },
            progress.Add, default);

        Assert.Equal([100, 100, 20], asked);
        Assert.Equal(new BulkResult(198, 22, 0, BulkEnd.Done), result);
        Assert.Equal(Enumerable.Range(1, 220), progress);
    }

    [Fact]
    public async Task Cancel_StopsBeforeTheNext_AndKeepsCount()
    {
        using var cts = new CancellationTokenSource();
        var fetched = new List<int>();
        var result = await ImageBulkFetch.RunAsync([1, 2, 3, 4], Lookup, (id, _, _) =>
        {
            fetched.Add(id);
            if (id == 2) cts.Cancel();
            return Task.FromResult(ImageFetch.Found);
        }, _ => { }, cts.Token);
        Assert.Equal([1, 2], fetched);
        Assert.Equal(new BulkResult(2, 0, 0, BulkEnd.Canceled), result);
    }

    [Fact]
    public async Task Cancel_DuringFetch_IsNotAFailure()
    {
        using var cts = new CancellationTokenSource();
        var result = await ImageBulkFetch.RunAsync([1, 2], Lookup, (_, _, token) =>
        {
            cts.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(ImageFetch.Found);
        }, _ => { }, cts.Token);
        Assert.Equal(new BulkResult(0, 0, 0, BulkEnd.Canceled), result);
    }

    [Fact]
    public async Task ThreeFailuresInARow_Stop()
    {
        var count = 0;
        var result = await ImageBulkFetch.RunAsync(Enumerable.Range(1, 50).ToList(), Lookup,
            (_, _, _) => { count++; return Task.FromResult(ImageFetch.Failed); }, _ => { }, default);
        Assert.Equal(3, count);
        Assert.Equal(new BulkResult(0, 0, 3, BulkEnd.TooManyErrors), result);
    }

    [Fact]
    public async Task AnyAnswer_ResetsTheFailureCount()
    {
        // 失敗2回のあとに答えがあれば（画像なしでも）、サイトは動いている
        var result = await ImageBulkFetch.RunAsync(Enumerable.Range(1, 9).ToList(), Lookup,
            (id, _, _) => Task.FromResult(id % 3 == 0 ? ImageFetch.Missing : ImageFetch.Failed), _ => { }, default);
        Assert.Equal(new BulkResult(0, 3, 6, BulkEnd.Done), result);
    }

    [Fact]
    public async Task FetchException_CountsAsFailure()
    {
        var result = await ImageBulkFetch.RunAsync([1, 2], Lookup,
            (id, _, _) => id == 1 ? throw new IOException("書けない") : Task.FromResult(ImageFetch.Found), _ => { }, default);
        Assert.Equal(new BulkResult(1, 0, 1, BulkEnd.Done), result);
    }

    [Fact]
    public async Task PlacesNotAvailable_StopsWithoutFetching()
    {
        // 批評空間に聞けなければ、続けて聞き直さない
        var asked = 0;
        var result = await ImageBulkFetch.RunAsync(Enumerable.Range(1, 220).ToList(),
            _ => { asked++; throw new HttpRequestException("つながらない"); },
            (_, _, _) => throw new InvalidOperationException("呼ばれないはず"), _ => { }, default);
        Assert.Equal(1, asked);
        Assert.Equal(new BulkResult(0, 0, 0, BulkEnd.LookupFailed), result);
    }
}
