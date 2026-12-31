using NovelKeeper.Models;

namespace NovelKeeper.Services;

/// <summary>
/// プレイ時間を測るかどうかの決まり。作品ごとの指定（オン・オフ）がなければ、プレイ済だけ測らない。
/// 画面にも DB にも触れないので、そのままテストできる
/// </summary>
public static class MeasureRules
{
    /// <summary>指定がないときに測るか</summary>
    public static bool Default(GameStatus status) => status != GameStatus.Played;

    /// <summary>その状態で「測る・測らない」を選んだときに覚える値。初期の動きと同じなら、指定なし（null）にする</summary>
    public static bool? Choose(GameStatus status, bool on) => on == Default(status) ? null : on;

    /// <summary>測る・測らないを選んだとき、実用性の印も付けるか（未プレイのまま測らない作品は、実用性で管理するため）</summary>
    public static bool MarksUseful(GameStatus status, bool on) => !on && status == GameStatus.Unplayed;

    /// <summary>
    /// 状態を変えて保存したあとの指定。プレイ済にした・外したときは、詳細欄のトグルの値（shown）に合わせる。
    /// 未プレイからプレイ中にしたときは、測るように戻す。ほかは、今の指定のまま
    /// </summary>
    public static bool? AfterStatusChange(GameStatus before, GameStatus after, bool? current, bool shown)
    {
        if ((before == GameStatus.Played) != (after == GameStatus.Played)) return Choose(after, shown);
        if (before == GameStatus.Unplayed && after == GameStatus.Playing) return null;
        return current;
    }
}
