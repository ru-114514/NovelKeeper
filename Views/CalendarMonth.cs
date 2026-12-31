using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NovelKeeper.Services;
using static NovelKeeper.Views.ViewHelpers;

namespace NovelKeeper.Views;

/// <summary>
/// 遊んだ日のカレンダーの1か月分（レポートと投稿画像で共通）。日〜土を横に、週ごとに下へ並べ、
/// 遊んだ時間が長い日ほど濃くし、今日は枠を付ける
/// </summary>
internal static class CalendarMonth
{
    /// <param name="titleSize">「○年○月」の文字の大きさ（null なら、まわりの文字と同じ）</param>
    /// <param name="withTips">日にカーソルを合わせたとき、日付とプレイ時間を出すか</param>
    public static UIElement Build(PlayCalendar calendar, DateTime month, IReadOnlyDictionary<DateTime, double> dailySeconds, double? titleSize, bool withTips)
    {
        const double cellW = 32, cellH = 26;
        var grid = new Grid();
        for (var i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cellW) });
        for (var i = 0; i < 7; i++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(cellH) });

        for (var i = 0; i < 7; i++)
        {
            var head = Centered("日月火水木金土"[i].ToString(), 0.7);
            Grid.SetColumn(head, i);
            grid.Children.Add(head);
        }

        var offset = (int)month.DayOfWeek;
        for (var day = 1; day <= DateTime.DaysInMonth(month.Year, month.Month); day++)
        {
            var d = month.AddDays(day - 1);
            var inRange = calendar.Contains(d);
            var seconds = inRange ? dailySeconds.GetValueOrDefault(d) : 0;
            var box = new Border
            {
                Margin = new Thickness(1), CornerRadius = new CornerRadius(3),
                Background = inRange ? CalendarBrushes[PlayCalendar.Level(seconds, calendar.Max)] : Brushes.Transparent,
                BorderThickness = new Thickness(d == DateTime.Today ? 1.5 : 0), BorderBrush = BarBrush, // 今日は枠を付ける
                Child = Centered(day.ToString(), inRange ? 0.95 : 0.35),
            };
            if (withTips)
                box.ToolTip = $"{d:yyyy/MM/dd}（{SummaryCalculator.Weekday(d)}）\n" +
                              (!inRange ? "期間の外" : seconds < 1 ? "プレイなし" : SummaryCalculator.FormatDuration(seconds));
            Grid.SetColumn(box, (offset + day - 1) % 7);
            Grid.SetRow(box, (offset + day - 1) / 7 + 1);
            grid.Children.Add(box);
        }

        var title = new TextBlock { Text = $"{month.Year}年{month.Month}月", FontWeight = FontWeights.Bold, Margin = new Thickness(2, 0, 0, 2) };
        if (titleSize is double size) title.FontSize = size;
        var block = new StackPanel { Margin = new Thickness(0, 0, 18, 12) };
        block.Children.Add(title);
        block.Children.Add(grid);
        return block;
    }

    private static TextBlock Centered(string text, double opacity) => new()
    {
        Text = text, FontSize = 11, Opacity = opacity,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };
}
