using System.IO;
using System.Text.Json;

namespace NovelKeeper.Services;

/// <summary>セール情報タブで調べた作品1つ分。取得した記録をそのまま持ち、セール中かどうかは表示するときの時刻で決める</summary>
public class SaleHistoryEntry
{
    public int EgsId { get; set; }
    public string Title { get; set; } = "";
    public string Brand { get; set; } = "";
    public string SellDay { get; set; } = "";
    /// <summary>批評空間で最後に確認した日時</summary>
    public DateTime CheckedAt { get; set; }
    public StoreListing Fanza { get; set; }
    public StoreListing DLsite { get; set; }
    public List<SaleRecord> Records { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore] public SaleListing Listing => new(Fanza, DLsite);
}

/// <summary>今の価格と過去の最安値の比べ：比べられない／最安値より高い／最安値と同じ／これまでで最も安い</summary>
public enum SaleLowest { Unknown, No, Same, First }

/// <summary>「検索した作品」の一覧の1行</summary>
/// <param name="Sale">開催中のセール（いくつかあれば、いちばん安いもの。なければ null）</param>
/// <param name="Upcoming">次に始まる予定のセール（なければ null）</param>
public record SaleHistoryRow(SaleHistoryEntry Entry, SaleRecord? Sale, int? Price, int? Discount, SaleRecord? Upcoming,
    SaleJudgement Judgement, SaleLowest Lowest, string LowestText)
{
    public bool OnSale => Sale != null;
    public bool IsLowest => Lowest is SaleLowest.Same or SaleLowest.First;

    // ---- 画面に出す文字 ----
    public string Title => Entry.Title;
    public string Brand => Entry.Brand;
    public string StateText => OnSale ? "セール中" : Upcoming != null ? "予定あり" : "－";
    public string StoreText => (Sale ?? Upcoming) is { } s ? SaleStats.StoreName(s.Store) : "";
    public string PriceText => Price is int p ? $"{p:N0}円" : "";
    public string DiscountText => Discount is int d ? $"{d}%" : "";
    public string PeriodText => (Sale ?? Upcoming) is { } s ? $"{s.Start:yyyy/MM/dd}〜{s.End:yyyy/MM/dd}" : "";
    public DateTime? PeriodEnd => (Sale ?? Upcoming)?.End;
    public string RankText => Judgement.Rank is SaleRank r ? $"{r} {SaleStats.RankLabel(r)}" : Judgement.NoRankLabel ?? "";
    public string CheckedText => Entry.CheckedAt.ToString("yyyy/MM/dd HH:mm");
}

/// <summary>
/// セール情報タブで調べた作品の一覧（egs_sales.json）。ここから通信はしない。
/// 終わりの日時を過ぎたセールは、確認し直さなくても「セール中」ではなくなる
/// </summary>
public static class SaleHistory
{
    public const int MaxEntries = 300;

    public static string DefaultPath => Path.Combine(AppPaths.Dir, "egs_sales.json");

    public static SaleHistoryRow Describe(SaleHistoryEntry e, DateTime now)
    {
        var all = SaleStats.Counted(SaleStats.Classify(e.Records, now));
        // 判定（SaleStats.Judge）と同じく、今も取り扱いのあるストアで比べる。どちらにもなければ、すべての記録で見る
        var listed = all.Where(r => e.Listing.For(r.Record.Store) == StoreListing.Download).ToList();
        var rows = listed.Count > 0 ? listed : all;

        var sale = rows.Where(r => r.Phase == SalePhase.Current)
            .OrderBy(r => r.Price ?? int.MaxValue).ThenByDescending(r => r.Discount ?? 0).ThenByDescending(r => r.Record.End).FirstOrDefault();
        var past = rows.Where(r => r.Phase == SalePhase.Past).ToList();
        var min = past.Min(r => r.Price);
        var lowest = sale?.Price is not int p || min is not int m ? SaleLowest.Unknown
            : p < m ? SaleLowest.First : p == m ? SaleLowest.Same : SaleLowest.No;
        var text = lowest switch
        {
            SaleLowest.First => "初の最安値",
            SaleLowest.Same => "最安値",
            _ => min is int q ? $"過去最安値 {q:N0}円" : sale != null && past.Count == 0 ? "初めてのセール" : "－",
        };
        return new(e, sale?.Record, sale?.Price, sale?.Discount, rows.FirstOrDefault(r => r.Phase == SalePhase.Upcoming)?.Record,
            SaleStats.Judge(all, now, e.Listing), lowest, text);
    }

    /// <summary>一覧の並び：セール中 → 最安値 → 優先度の高い順 → 新しく確認した順</summary>
    public static List<SaleHistoryRow> Rows(IEnumerable<SaleHistoryEntry> entries, DateTime now) =>
        entries.Select(e => Describe(e, now)).OrderByDescending(r => r.OnSale).ThenByDescending(r => r.Lowest)
            .ThenBy(r => r.Judgement.Rank ?? (SaleRank)99).ThenByDescending(r => r.Entry.CheckedAt).ToList();

    /// <summary>今、過去最安値以下で売られている作品（批評空間の ID → 終わりの日時と、札の文字）。一覧画面の「最安値」の札に使う</summary>
    public static Dictionary<int, (DateTime Until, string Text)> LowestNow(IEnumerable<SaleHistoryEntry> entries, DateTime now) =>
        entries.Select(e => Describe(e, now)).Where(r => r.IsLowest && r.Sale!.End != null)
            .ToDictionary(r => r.Entry.EgsId, r => (r.Sale!.End!.Value, r.LowestText));

    /// <summary>作品を入れる（同じ作品は置き換える）。多すぎるときは、確認の古いものから外す</summary>
    public static void Put(List<SaleHistoryEntry> list, SaleHistoryEntry entry)
    {
        list.RemoveAll(e => e.EgsId == entry.EgsId);
        list.Add(entry);
        while (list.Count > MaxEntries) list.Remove(list.MinBy(e => e.CheckedAt)!);
    }

    public static List<SaleHistoryEntry> Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return new();
            var list = JsonSerializer.Deserialize<List<SaleHistoryEntry>>(File.ReadAllText(path)) ?? new();
            return list.Where(e => e.EgsId > 0 && e.Records != null).DistinctBy(e => e.EgsId).ToList();
        }
        catch (Exception ex)
        {
            Log.Warn("セール情報の「検索した作品」を読めませんでした（読めないファイルは .bad として残します）", ex);
            try { File.Copy(path, path + ".bad", overwrite: true); }
            catch (Exception copy) { Log.Warn("読めないファイルを残せませんでした", copy); }
            return new();
        }
    }

    public static void Save(IEnumerable<SaleHistoryEntry> entries, string? path = null)
    {
        path ??= DefaultPath;
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(entries));
        File.Move(tmp, path, overwrite: true);
    }
}
