using NovelKeeper.Models;

namespace NovelKeeper.Services;

/// <summary>まとめ取得の終わり方：最後まで／やめた／失敗が続いた／画像の場所を聞けなかった</summary>
public enum BulkEnd { Done, Canceled, TooManyErrors, LookupFailed }

/// <summary>まとめ取得の結果（取れた・サイトになかった・失敗した本数と、終わり方）</summary>
public sealed record BulkResult(int Found, int Missing, int Failed, BulkEnd End);

/// <summary>足りない画像のまとめ取得：対象の選び方と、進め方（通信は、渡された処理に任せる）</summary>
public static class ImageBulkFetch
{
    private const int LookupSize = 100;       // 批評空間に、1回で何作品分の場所を聞くか
    private const int MaxFailuresInARow = 3;  // 失敗がこれだけ続いたら、サイトか回線の調子が悪いとみて止める

    /// <summary>
    /// 取りに行く作品の批評空間ID：「すべて」に出る作品のうち、批評空間と紐づいていて、
    /// settled（画像があるか、最近「画像なし」と分かった作品）に入っていないもの。前に失敗した作品（failed）は最後にする
    /// </summary>
    public static List<int> Targets(IReadOnlyList<Game> every, bool showBeforePurchase, IReadOnlySet<int> settled, IReadOnlySet<int> failed) =>
        ListQuery.Apply(every, ListFilter.All, "", showBeforePurchase)
            .Where(g => g.EgsId is int id && !settled.Contains(id))
            .Select(g => g.EgsId!.Value)
            .Distinct()
            .OrderBy(failed.Contains) // 失敗した作品は後ろへ（いつも先頭で失敗して、先へ進めなくなるのを防ぐ）
            .ToList();

    /// <param name="lookup">画像の候補の場所を、まとめて聞く</param>
    /// <param name="fetch">1作品分の画像を取りに行く</param>
    /// <param name="progress">何本目を取りに行くか（1から）</param>
    public static async Task<BulkResult> RunAsync(IReadOnlyList<int> ids,
        Func<IReadOnlyList<int>, Task<Dictionary<int, List<string>>>> lookup,
        Func<int, IReadOnlyList<string>, CancellationToken, Task<ImageFetch>> fetch,
        Action<int> progress, CancellationToken token)
    {
        int found = 0, missing = 0, failed = 0, inARow = 0, at = 0;
        BulkResult End(BulkEnd end) => new(found, missing, failed, end);

        foreach (var group in ids.Chunk(LookupSize))
        {
            if (token.IsCancellationRequested) return End(BulkEnd.Canceled);
            Dictionary<int, List<string>> places;
            try { places = await lookup(group); }
            catch (Exception ex)
            {
                Log.Warn("画像の場所を聞けなかった", ex);
                return End(BulkEnd.LookupFailed);
            }

            foreach (var id in group)
            {
                if (token.IsCancellationRequested) return End(BulkEnd.Canceled);
                progress(++at);
                var urls = places.GetValueOrDefault(id) ?? [];
                ImageFetch result;
                try { result = await fetch(id, urls, token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return End(BulkEnd.Canceled); }
                catch (Exception ex)
                {
                    Log.Warn("画像のまとめ取得に失敗", ex);
                    result = ImageFetch.Failed;
                }
                if (result == ImageFetch.Found) found++;
                else if (result == ImageFetch.Missing) missing++;
                else failed++;
                if (result == ImageFetch.Failed) inARow++;
                else if (urls.Count > 0) inARow = 0; // 候補がない作品は通信していないので、数え直さない
                if (inARow >= MaxFailuresInARow) return End(BulkEnd.TooManyErrors);
            }
        }
        return End(BulkEnd.Done);
    }
}
