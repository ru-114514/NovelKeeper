using NovelKeeper.Models;

namespace NovelKeeper.Services;

/// <summary>プレイ時間のリセットで消す範囲</summary>
public enum ResetRange { AfterClear, All }

/// <summary>リセットで消す記録</summary>
/// <param name="Ids">消す記録の番号</param>
/// <param name="Seconds">消える時間</param>
/// <param name="KeptSeconds">残る時間</param>
public record ResetPlan(IReadOnlyList<long> Ids, long Seconds, long KeptSeconds);

/// <summary>
/// プレイ時間のリセットの決まり：どの記録を消すか、いつ消してよいか。
/// 画面にも DB にも触れないので、そのままテストできる
/// </summary>
public static class PlayTimeReset
{
    /// <summary>「クリア日より後だけ」を選べない理由（選べるなら null）</summary>
    public static string? AfterClearBlocked(Game g) =>
        !g.IsPlayed ? "プレイ済の作品だけで選べます"
        : g.ClearDate == null ? "ゲーム終了日（クリア日）が空欄のため選べません"
        : null;

    /// <summary>
    /// 消す記録を選ぶ。「クリア日より後だけ」は、クリア日の翌日以降に始まった記録
    /// （クリア日に始めて日をまたいだ記録は、クリアした当日の分として残す）
    /// </summary>
    public static ResetPlan Plan(IReadOnlyList<SessionEntry> entries, ResetRange range, DateTime? clearDate)
    {
        var erase = entries.Where(e => range == ResetRange.All || (clearDate is DateTime d && e.Start.Date > d.Date)).ToList();
        var seconds = erase.Sum(e => e.Seconds);
        return new ResetPlan(erase.Select(e => e.Id).ToList(), seconds, entries.Sum(e => e.Seconds) - seconds);
    }

    /// <summary>「状態を未プレイに戻す」を選べるか（プレイ中の作品の記録を、すべて消すときだけ）</summary>
    public static bool CanSetUnplayed(GameStatus status, ResetRange range) => status == GameStatus.Playing && range == ResetRange.All;

    /// <summary>控えを残してから消す。控えを作れなければ、消さずに false</summary>
    /// <param name="snapshot">控えを作り、その場所を返す（作れなければ null）</param>
    public static bool Run(Func<string?> snapshot, Action erase)
    {
        if (snapshot() == null) return false;
        erase();
        return true;
    }
}
