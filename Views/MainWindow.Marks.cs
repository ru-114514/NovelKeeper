using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>
/// メイン画面のうち、♡（実用性）・★（Favorite）の印と、プレイ時間測定の切り替えを担当する部分。
/// どちらもこのツールだけに保存し、その場で反映する（「保存」は要らない）
/// </summary>
public partial class MainWindow
{
    private void InitMarks()
    {
        UsefulFilterButton.Click += (_, _) => ApplySearchNow();
        FavoriteFilterButton.Click += (_, _) => ApplySearchNow();
        PackageList.UsefulRequested += ToggleUseful;
        PackageList.FavoriteRequested += ToggleFavorite;
    }

    // ================================================================
    // ♡・★
    // ================================================================

    private void RowUseful_Click(object sender, RoutedEventArgs e) { if (sender is FrameworkElement { DataContext: Game g }) ToggleUseful(g); }
    private void RowFavorite_Click(object sender, RoutedEventArgs e) { if (sender is FrameworkElement { DataContext: Game g }) ToggleFavorite(g); }
    private void DetailUseful_Click(object sender, RoutedEventArgs e) { if (Selected is { } g) ToggleUseful(g); }
    private void DetailFavorite_Click(object sender, RoutedEventArgs e) { if (Selected is { } g) ToggleFavorite(g); }

    private void ToggleUseful(Game g) => SetMarks(g, !g.IsUseful, g.IsFavorite,
        g.IsUseful ? $"実用性の印を外しました：{g.Title}" : $"実用性の印を付けました：{g.Title}");

    private void ToggleFavorite(Game g) => SetMarks(g, g.IsUseful, !g.IsFavorite,
        g.IsFavorite ? $"Favorite から外しました：{g.Title}" : $"Favorite に入れました：{g.Title}");

    /// <summary>印を変える。一覧は読み直さず、その作品の表示だけを変える（押した行が動かないように）</summary>
    private void SetMarks(Game g, bool useful, bool favorite, string message)
    {
        _db.SetMarks(g.Id, useful, favorite);
        (g.IsUseful, g.IsFavorite) = (useful, favorite);
        g.NotifyChanged();
        StatusText.Text = message;
        if (UsefulFilterButton.IsChecked == true || FavoriteFilterButton.IsChecked == true) ApplyListQuery();
        else UpdateFilterButtons();
        if (Selected?.Id == g.Id) ShowMeasure(Selected);
    }

    private void UpdateMarkFilters()
    {
        UsefulFilterCount.Text = $"実用性 {_allGames.Count(g => g.IsUseful)}";
        FavoriteFilterCount.Text = $"Favorite {_allGames.Count(g => g.IsFavorite)}";
    }

    // ================================================================
    // プレイ時間の測定
    // ================================================================

    /// <summary>プレイ済の☑を付け外しして、まだ保存していないか（この間のトグルは、保存と同時に反映する）</summary>
    private bool PlayedUnsaved => Selected is { } g && (PlayedCheck.IsChecked == true) != g.IsPlayed;

    /// <summary>詳細欄の上の、印・測定トグル・ボタンを、選んでいる作品に合わせる</summary>
    private void ShowMeasure(Game? g)
    {
        DetailUsefulButton.DataContext = DetailFavoriteButton.DataContext = g;
        if (!PlayedUnsaved) MeasureToggle.IsChecked = g?.IsMeasured == true;
        LaunchUnmeasuredButton.Visibility = Show(g is { Status: GameStatus.Unplayed, IsMeasured: true });
        StartPlayingButton.Visibility = Show(g is { Status: GameStatus.Unplayed, IsMeasured: false });
        PlayedMeasureNote.Visibility = Show(PlayedCheck.IsChecked == true);
        ResetPlayTimeButton.IsEnabled = g?.FirstPlayed != null; // 記録がなければ、消すものがない

        static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>プレイ済の☑を変えた：トグルをその場で初期の動きに合わせる（☑ならオフ）。☑を元に戻したら、保存してある値に戻す</summary>
    private void PlayedCheckedForMeasure()
    {
        if (PlayedUnsaved) MeasureToggle.IsChecked = PlayedCheck.IsChecked != true;
        ShowMeasure(Selected);
    }

    private void MeasureToggle_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } g) return;
        var on = MeasureToggle.IsChecked == true;
        if (PlayedUnsaved)
        {
            StatusText.Text = $"「保存」を押すと、プレイ時間測定が{(on ? "オン" : "オフ")}になります：{g.Title}";
            return;
        }
        SetMeasure(g, on);
        StatusText.Text = on ? $"プレイ時間測定をオンにしました：{g.Title}" : $"プレイ時間測定をオフにしました：{g.Title}";
    }

    /// <summary>測る・測らないを変える。未プレイの作品を測らないようにしたら、実用性の印も付ける</summary>
    private void SetMeasure(Game g, bool on)
    {
        _db.SetMeasure(g.Id, MeasureRules.Choose(g.Status, on));
        if (MeasureRules.MarksUseful(g.Status, on)) _db.SetMarks(g.Id, true, g.IsFavorite);
        Reload();
    }

    /// <summary>「時間測定オフで起動」：未プレイのまま、記録せずに起動する。起動できなければ、設定も元に戻す</summary>
    private void LaunchUnmeasured_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } g) return;
        var useful = g.IsUseful;
        SetMeasure(g, on: false); // 計測が先に始まらないように、起動の前に変える
        if (_db.Get(g.Id) is { } fresh && Launch(fresh)) return;
        _db.SetMeasure(g.Id, null);
        _db.SetMarks(g.Id, useful, g.IsFavorite);
        Reload();
    }

    /// <summary>「プレイ中へ移行」：プレイ中にして、測定を始める（起動中なら、次の確認から測る）</summary>
    private void StartPlaying_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } g) return;
        _db.SetMeasure(g.Id, null);
        _db.SetPlayingIfUnplayed(g.Id);
        Reload();
        StatusText.Text = $"プレイ中へ移行し、プレイ時間測定をオンにしました：{g.Title}";
    }

    // ================================================================
    // 時間のリセット
    // ================================================================

    private void ResetPlayTime_Click(object sender, RoutedEventArgs e)
    {
        const string caption = "時間をリセット";
        if (Selected is not { } g || StoppedByMeasuring()) return;
        if (DetailDirty)
        {
            MessageBox.Show(this, "詳細欄に、保存していない変更があります。\n先に保存するか、変更を元に戻してからリセットしてください。", caption);
            return;
        }

        var dlg = new PlayTimeResetWindow(g, _db.GetGameSessions(g.Id)) { Owner = this };
        if (dlg.ShowDialog() != true || StoppedByMeasuring()) return; // 確認の間にゲームが始まったら、消さない

        try
        {
            if (!PlayTimeReset.Run(() => DbBackup.Snapshot(AppPaths.Database, AutoBackup.BackupDir, "before_reset"),
                    () => _db.ResetSessions(g.Id, dlg.Plan.Ids, dlg.SetUnplayed)))
            {
                MessageBox.Show(this, "データベースの控えを残せなかったため、リセットを中止しました。記録は消していません。", caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("プレイ時間をリセットできませんでした", ex);
            MessageBox.Show(this, "リセットできませんでした。記録は消していません。\n\n" + ex.Message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Log.Info($"プレイ時間をリセット game={g.Id} {dlg.Plan.Ids.Count}件 {dlg.Plan.Seconds}秒 未プレイに戻す={dlg.SetUnplayed}");
        Reload();
        if (ReferenceEquals(MainTabs.SelectedItem, SummaryTab)) SummaryView.RefreshSummary();
        StatusText.Text = $"プレイ時間の記録を {dlg.Plan.Ids.Count} 件消しました：{g.Title}";

        bool StoppedByMeasuring()
        {
            if (!_activeGameIds.Contains(g.Id)) return false;
            MessageBox.Show(this, "この作品は、いま計測中です。\nゲームを終了して、計測が終わってからリセットしてください。", caption);
            return true;
        }
    }
}
