namespace NovelKeeper.Services;

/// <summary>
/// 遊んだ日のカレンダー（レポートと投稿画像で共通）に出す範囲と、色の濃さの決まり。
/// 長い期間は、直近12か月だけにする。画面に触れないので、そのままテストできる
/// </summary>
/// <param name="FirstMonth">最初に出す月（1日）</param>
/// <param name="LastMonth">最後に出す月（1日）</param>
/// <param name="From">色を付ける最初の日</param>
/// <param name="To">色を付ける最後の日</param>
/// <param name="Cut">長すぎて、前のほうの月を省いたか</param>
/// <param name="Max">範囲の中で、いちばん長く遊んだ日の秒数</param>
public record PlayCalendar(DateTime FirstMonth, DateTime LastMonth, DateTime From, DateTime To, bool Cut, double Max)
{
    private const int MaxMonths = 12;

    public static PlayCalendar Of(DateTime from, DateTime to, IReadOnlyDictionary<DateTime, double> dailySeconds)
    {
        var first = new DateTime(from.Year, from.Month, 1);
        var last = new DateTime(to.Year, to.Month, 1);
        var cut = (last.Year - first.Year) * 12 + last.Month - first.Month >= MaxMonths;
        if (cut) first = last.AddMonths(-(MaxMonths - 1));
        var start = from > first ? from : first;

        var max = 0d;
        for (var d = start; d <= to; d = d.AddDays(1)) max = Math.Max(max, dailySeconds.GetValueOrDefault(d));
        return new PlayCalendar(first, last, start, to, cut, max);
    }

    /// <summary>カレンダーの上に出す説明</summary>
    public string Caption => "遊んだ日（濃いほど長い）" + (Cut ? "　※直近12か月を表示" : "");

    public IEnumerable<DateTime> Months()
    {
        for (var m = FirstMonth; m <= LastMonth; m = m.AddMonths(1)) yield return m;
    }

    public bool Contains(DateTime day) => day >= From && day <= To;

    /// <summary>色の濃さ（0：なし 〜 4：いちばん長い）。max は、比べる範囲の中でいちばん長い秒数</summary>
    public static int Level(double seconds, double max) =>
        seconds < 1 ? 0 : seconds / max <= 0.25 ? 1 : seconds / max <= 0.5 ? 2 : seconds / max <= 0.75 ? 3 : 4;
}
