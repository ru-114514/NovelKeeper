using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>
/// セール情報タブの「検索した作品」：検索欄が空のときに出す一覧。詳しい表示も、保存してある記録から出す（通信しない）。
/// 通信するのは「すべて確認し直す」を押したときだけ。並び・最安値などの判断は SaleHistory に任せる
/// </summary>
public partial class SaleTabView
{
    private List<SaleHistoryEntry> _history = new();

    /// <summary>画面を切り替えた回数。通信を待つ間に一覧へ戻ったり、別の検索をしたりしたら、届いた結果で画面を上書きしない</summary>
    private int _screen;

    private void InitHistory()
    {
        _history = SaleHistory.Load();
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshHistory(); }; // 見ていない間に終わったセールを反映する
        RefreshHistory();
    }

    /// <summary>「検索した作品」を今の時刻で作り直し、一覧画面の「最安値」の札も合わせる</summary>
    private void RefreshHistory()
    {
        var now = DateTime.Now;
        var rows = SaleHistory.Rows(_history, now);
        HistoryGrid.ItemsSource = rows;
        HistoryTitle.Text = $"検索した作品（{rows.Count} 件・セール中 {rows.Count(r => r.OnSale)} 件）";
        HistoryEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryGrid.Visibility = HistoryButtons.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        SyncLowest();
    }

    /// <summary>一覧画面の「最安値」の札を、今の時刻に合わせる（開いたままの間に終わったセールの札を外す。通信しない）</summary>
    internal void SyncLowest() => _host.SetSaleLowest(SaleHistory.LowestNow(_history, DateTime.Now));

    private void SaveHistory()
    {
        try { SaleHistory.Save(_history); }
        catch (Exception ex)
        {
            Log.Warn("セール情報の「検索した作品」を保存できませんでした", ex);
            _host.SetStatus("「検索した作品」を保存できませんでした：" + ex.Message);
        }
        RefreshHistory();
    }

    private void Remember(EgsGame game, List<SaleRecord> records, SaleListing listing, DateTime now)
    {
        SaleHistory.Put(_history, new SaleHistoryEntry
        {
            EgsId = game.Id, Title = game.Title, Brand = game.Brand, SellDay = game.SellDay,
            CheckedAt = now, Fanza = listing.Fanza, DLsite = listing.DLsite, Records = records,
        });
        SaveHistory();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_host != null && SearchBox.Text == "") ShowHistory();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (SearchBox.Text == "") ShowHistory();
        else SearchBox.Clear(); // 空になると、一覧が出る
        SearchBox.Focus();
    }

    /// <summary>検索の結果を片付けて、「検索した作品」を出す</summary>
    private void ShowHistory()
    {
        _screen++;
        _wanted = null;
        SetCandidates([]);
        SearchResultText.Text = "";
        ResultPanel.Visibility = Visibility.Collapsed;
        CloseChartWindow();
        HistoryPanel.Visibility = Visibility.Visible;
        RefreshHistory();
    }

    private void OpenHistory()
    {
        if (HistoryGrid.SelectedItem is not SaleHistoryRow { Entry: var e }) return;
        var now = DateTime.Now;
        _screen++;
        HistoryPanel.Visibility = Visibility.Collapsed;
        Render(new EgsGame(e.EgsId, e.Title, e.Brand, e.SellDay, null), SaleStats.Classify(e.Records, now), now, e.Listing);
        SearchResultText.Text = $"{e.CheckedAt:yyyy/MM/dd HH:mm} に確認した内容です。";
    }

    private void HistoryOpen_Click(object sender, RoutedEventArgs e) => OpenHistory();

    private void HistoryGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ViewHelpers.FindParent<Button>(d) != null) return; // ✕ の上
        if (ItemsControl.ContainerFromElement(HistoryGrid, (DependencyObject)e.OriginalSource) is DataGridRow) OpenHistory();
    }

    private void HistoryGrid_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete) return;
        e.Handled = true;
        DeleteHistory();
    }

    private void HistoryGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        HistoryOpenButton.IsEnabled = HistoryGrid.SelectedItems.Count == 1;
        HistoryDeleteButton.IsEnabled = HistoryGrid.SelectedItems.Count > 0;
    }

    /// <summary>行の右端の ✕：その作品だけを、確認なしで外す</summary>
    private void HistoryRowDelete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SaleHistoryRow r) RemoveHistory([r.Entry.EgsId]);
    }

    /// <summary>ダブルクリックの2回目は受けない（外したあとに上がってきた、次の行まで外してしまわないように）</summary>
    private void HistoryRowDelete_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = e.ClickCount > 1;

    private void HistoryDelete_Click(object sender, RoutedEventArgs e) => DeleteHistory();

    /// <summary>選んだ作品を一覧から外す（検索すればまた入るので、1件なら確認しない）</summary>
    private void DeleteHistory()
    {
        var ids = HistoryGrid.SelectedItems.OfType<SaleHistoryRow>().Select(r => r.Entry.EgsId).ToHashSet();
        if (ids.Count == 0) return;
        if (ids.Count > 1 && MessageBox.Show(_host.Window, $"{ids.Count} 件を「検索した作品」から外しますか？\n（NovelKeeper の作品や、批評空間の記録は変わりません）", "検索した作品",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        RemoveHistory(ids);
    }

    private void RemoveHistory(HashSet<int> ids)
    {
        _history.RemoveAll(e => ids.Contains(e.EgsId));
        SaveHistory();
        _host.SetStatus($"「検索した作品」から {ids.Count} 件を外しました");
    }

    private async void HistoryRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (_history.Count == 0) return;
        if (_host.EgsBusy || !_host.BeginEgsWork())
        {
            _host.SetStatus(BusyMessage);
            return;
        }
        HistoryRefreshButton.IsEnabled = false;
        _host.SetStatus("検索した作品のセールを確認しています…");
        try
        {
            var asked = _history.Select(h => h.EgsId).ToList();
            var found = await _host.Egs.GetSaleInfosAsync(asked, (done, all) => _host.SetStatus($"検索した作品のセールを確認しています…（{done}/{all}）"));
            var now = DateTime.Now;
            foreach (var h in _history) // 待つ間に外した作品は、もう入っていない
                if (found.TryGetValue(h.EgsId, out var info))
                    (h.Records, h.Fanza, h.DLsite, h.CheckedAt) = (info.Sales, info.Listing.Fanza, info.Listing.DLsite, now);
            _host.SetStatus($"{found.Count} 件のセールを確認しました" + (found.Count < asked.Count ? $"（{asked.Count - found.Count} 件は情報を読めなかったため、前の内容のままです）" : ""));
            SaveHistory();
        }
        catch (Exception ex)
        {
            Log.Warn("検索した作品のセールを確認できませんでした", ex);
            _host.SetStatus("セールを確認できませんでした（前の内容のままです）：" + ex.Message);
        }
        finally
        {
            _host.EndEgsWork();
            HistoryRefreshButton.IsEnabled = true;
        }
    }
}
