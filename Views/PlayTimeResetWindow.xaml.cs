using System.Windows;
using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>プレイ時間のリセットの確認。消す範囲を選ぶだけで、消すのは呼び出し側（MainWindow.Marks.cs）が行う</summary>
public partial class PlayTimeResetWindow : Window
{
    private readonly Game _game;
    private readonly IReadOnlyList<SessionEntry> _entries;

    /// <summary>消す記録（画面に件数と時間を出したもの）</summary>
    public ResetPlan Plan { get; private set; } = new([], 0, 0);
    public bool SetUnplayed => UnplayedCheck.Visibility == Visibility.Visible && UnplayedCheck.IsChecked == true;

    public PlayTimeResetWindow(Game game, IReadOnlyList<SessionEntry> entries)
    {
        InitializeComponent();
        _game = game;
        _entries = entries;
        TitleText.Text = game.Title;
        TotalText.Text = $"今の記録：{entries.Count} 件・{SummaryCalculator.FormatDuration(entries.Sum(e => e.Seconds))}";

        var blocked = PlayTimeReset.AfterClearBlocked(game);
        AfterClearRadio.IsEnabled = blocked == null;
        AfterClearNote.Text = blocked ?? $"{game.ClearDate:yyyy/MM/dd} の翌日以降に始めた記録を消します。クリアした当日の記録は残ります";
        (blocked == null ? AfterClearRadio : AllRadio).IsChecked = true;
    }

    private ResetRange Range => AfterClearRadio.IsChecked == true ? ResetRange.AfterClear : ResetRange.All;

    private void Range_Checked(object sender, RoutedEventArgs e)
    {
        Plan = PlayTimeReset.Plan(_entries, Range, _game.ClearDate);
        ResultText.Text = Plan.Ids.Count == 0
            ? "この範囲に消す記録はありません"
            : $"{Plan.Ids.Count} 件・{SummaryCalculator.FormatDuration(Plan.Seconds)} を消します（残る時間：{SummaryCalculator.FormatDuration(Plan.KeptSeconds)}）";
        ResetButton.IsEnabled = Plan.Ids.Count > 0;
        UnplayedCheck.Visibility = PlayTimeReset.CanSetUnplayed(_game.Status, Range) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
