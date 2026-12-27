using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using NovelKeeper.Services;
using static NovelKeeper.Views.ViewHelpers;

namespace NovelKeeper.Views;

/// <summary>
/// 「セール情報」タブ：作品名で検索して1作品を選ぶと、批評空間に記録された FANZA・DLsite のセールを、
/// 判定（ランク）・まとめ・グラフ・年ごとの回数・一覧で見せる。計算はすべて SaleStats に任せる。
/// 通信は「検索」「作品を選んだとき」「すべて確認し直す」だけ（裏では通信しない）。
/// 選んだ作品は残しておき、検索欄が空のときに「検索した作品」として一覧にする（SaleTabView.History.cs）
/// </summary>
public partial class SaleTabView : UserControl
{
    private IMainHost _host = null!;

    private const string BusyMessage = "批評空間と通信中です。終わってからもう一度押してください。";

    // グラフ（タブの中）と、拡大ウィンドウ
    private readonly SaleChart _fanzaChart = new(SaleStore.Fanza, 170);
    private readonly SaleChart _dlsiteChart = new(SaleStore.DLsite, 170);
    private SaleChartWindow? _chartWindow;
    private (string Title, IReadOnlyList<SaleRow> Rows, DateTime Now)? _shown;
    private int? _shownGameId;                 // 「批評空間の作品ページを開く」と画像の作品
    private CancellationTokenSource? _imageCts; // 画像の取得（別の作品を選んだら取りやめる）

    public SaleTabView()
    {
        InitializeComponent();
        ChartPanel.Children.Add(_fanzaChart);
        ChartPanel.Children.Add(_dlsiteChart);
    }

    private void ChartZoom_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is not { } s) return;
        if (_chartWindow == null)
        {
            _chartWindow = new SaleChartWindow(Window.GetWindow(this));
            _chartWindow.Closed += (_, _) => _chartWindow = null;
            _chartWindow.ShowSales(s.Title, s.Rows, s.Now);
            _chartWindow.Show();
        }
        else
        {
            if (_chartWindow.WindowState == WindowState.Minimized) _chartWindow.WindowState = WindowState.Normal;
            _chartWindow.Activate();
        }
    }

    /// <summary>メイン画面を通知領域にしまうとき、拡大ウィンドウも閉じる（Owner を隠しても、別ウィンドウは残るため）</summary>
    internal void CloseChartWindowForTray() => _chartWindow?.Close();

    private void CloseChartWindow()
    {
        _shown = null;
        _chartWindow?.Close();
    }

    /// <summary>メイン画面とつなぐ（1回だけ呼ぶ）</summary>
    internal void Init(IMainHost host)
    {
        _host = host;
        InitHistory();
    }

    /// <summary>Enter キー：検索欄なら「検索」を押して true を返す（メイン画面の Enter の処理より先に呼ぶ）</summary>
    internal bool TryHandleEnter(DependencyObject focused)
    {
        if (HistoryGrid.IsKeyboardFocusWithin)
        {
            OpenHistory();
            return true;
        }
        if (!ReferenceEquals(focused, SearchBox)) return false;
        if (SearchButton.IsEnabled) Search_Click(this, new RoutedEventArgs()); // 検索の最中は何もしない
        return true;
    }

    // ================================================================
    // 検索と取得
    // ================================================================

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        var keyword = SearchBox.Text.Trim();
        if (keyword == "")
        {
            SearchResultText.Text = "作品名を入力してください。";
            return;
        }
        if (_host.EgsBusy || !_host.BeginEgsWork())
        {
            SearchResultText.Text = BusyMessage;
            return;
        }
        SearchButton.IsEnabled = false;
        SearchResultText.Text = "検索しています…";
        // 前の作品の結果と候補は消す（新しい候補の下に前の作品のランクが残って、見間違えないように）
        ResultPanel.Visibility = Visibility.Collapsed;
        CloseChartWindow();
        SetCandidates(Array.Empty<EgsGame>());
        HistoryPanel.Visibility = Visibility.Collapsed;
        var screen = ++_screen;
        try
        {
            var games = await _host.Egs.SearchAsync(keyword);
            if (screen != _screen) return; // 待つ間に検索欄を空にした
            SetCandidates(games);
            SearchResultText.Text = games.Count == 0 ? "見つかりませんでした。" : $"{games.Count} 件見つかりました。作品を選ぶと、セールの記録を表示します。";
        }
        catch (Exception ex)
        {
            Log.Warn("セール情報タブの検索に失敗", ex);
            if (screen != _screen) return;
            SearchResultText.Text = "検索できませんでした：" + ex.Message;
        }
        finally
        {
            _host.EndEgsWork();
            SearchButton.IsEnabled = true;
        }
    }

    private void SetCandidates(IReadOnlyList<EgsGame> games)
    {
        CandidateList.SelectionChanged -= CandidateList_SelectionChanged;
        CandidateList.Items.Clear();
        foreach (var g in games)
            CandidateList.Items.Add(new ListBoxItem { Content = $"{g.Title}　／　{g.Brand}　／　{g.SellDay}", Tag = g });
        CandidateList.SelectionChanged += CandidateList_SelectionChanged;
        CandidateList.Visibility = games.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>取得を待っている作品（取得中に選び直したら、終わってからいちばん新しく選んだものを取りに行く）</summary>
    private EgsGame? _wanted;
    private bool _fetching;

    private async void CandidateList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if ((CandidateList.SelectedItem as ListBoxItem)?.Tag is not EgsGame game) return;
        _wanted = game;
        // 取得中は一覧を止めず（矢印キーで続けて選べるように）、選び直した作品は、いまの取得が終わってから取りに行く
        if (_fetching) return;
        _fetching = true;
        try
        {
            while (_wanted is EgsGame next)
            {
                _wanted = null;
                if (!await ShowSalesAsync(next)) break;
            }
        }
        finally
        {
            _fetching = false;
        }
    }

    /// <summary>1作品のセールの記録を取得して表示する。ほかの通信中で始められなかったら false</summary>
    private async Task<bool> ShowSalesAsync(EgsGame game)
    {
        if (_host.EgsBusy || !_host.BeginEgsWork())
        {
            SearchResultText.Text = BusyMessage;
            ClearCandidateSelection(); // 選んだままだと、通信が終わってから同じ作品を選び直せない
            return false;
        }
        _host.SetStatus($"「{game.Title}」のセールの記録を取得しています…");
        var screen = _screen;
        try
        {
            var (records, listing) = await _host.Egs.GetSaleInfoAsync(game.Id); // セールと、今のストアの取り扱い（批評空間の登録）
            var now = DateTime.Now;
            Remember(game, records, listing, now);
            if (screen == _screen) Render(game, SaleStats.Classify(records, now), now, listing);
            _host.SetStatus($"「{game.Title}」のセールの記録を {records.Count} 件取得しました");
        }
        catch (Exception ex)
        {
            // メンテナンス画面などを「記録なし」と取り違えないよう、ランクは出さずにエラーだけ見せる
            Log.Warn("セールの記録の取得に失敗", ex);
            if (screen == _screen) ShowError(game, ex.Message);
            _host.SetStatus("セールの記録を取得できませんでした");
            if (_wanted == null) ClearCandidateSelection(); // 失敗したあと、同じ作品を選び直して取得し直せるように
        }
        finally
        {
            _host.EndEgsWork();
        }
        return true;
    }

    /// <summary>候補一覧の選択を外す（選択の変更で、また取得しに行かないようにして）</summary>
    private void ClearCandidateSelection()
    {
        CandidateList.SelectionChanged -= CandidateList_SelectionChanged;
        CandidateList.SelectedIndex = -1;
        CandidateList.SelectionChanged += CandidateList_SelectionChanged;
    }

    private void ShowError(EgsGame game, string message)
    {
        _shownGameId = game.Id;
        _ = ShowImageAsync(game.Id);
        CloseChartWindow(); // 前の作品のグラフが残って見間違えないように
        ResultPanel.Visibility = Visibility.Visible;
        GameTitleText.Text = game.Title;
        PhaseBadge.Visibility = Visibility.Collapsed;
        RankText.Text = "";
        ReasonText.Text = "";
        ListingText.Inlines.Clear();
        FinalSaleText.Visibility = Visibility.Collapsed;
        BundleText.Visibility = Visibility.Collapsed;
        UpcomingText.Visibility = Visibility.Collapsed;
        ErrorText.Text = "セールの記録を取得できませんでした：" + message;
        ErrorText.Visibility = Visibility.Visible;
        DetailPanel.Visibility = Visibility.Collapsed;
    }

    // ================================================================
    // 表示
    // ================================================================

    private void Render(EgsGame game, List<SaleRow> all, DateTime now, SaleListing listing)
    {
        // ポイント還元だけのキャンペーンは値引きではないので、一覧にだけ出し、ほかには入れない
        var rows = SaleStats.Counted(all);
        ResultPanel.Visibility = Visibility.Visible;
        DetailPanel.Visibility = Visibility.Visible;
        ErrorText.Visibility = Visibility.Collapsed;
        GameTitleText.Text = $"{game.Title}（{game.Brand}）";
        _shownGameId = game.Id;
        _ = ShowImageAsync(game.Id);

        // 判定
        var j = SaleStats.Judge(rows, now, listing);
        PhaseBadge.Visibility = Visibility.Visible;
        PhaseText.Text = j.OnSale ? "セール期間中" : "セール期間外";
        PhaseBadge.Background = j.OnSale ? SaleBarStrongBrush : SaleLineBrush;
        RankText.Text = j.Rank is SaleRank rank ? $"{rank}「{SaleStats.RankLabel(rank)}」" : j.NoRankLabel ?? "";
        ReasonText.Text = j.Reason;

        // 取り扱い：ストアごとに（批評空間の登録なので、実際の状態より遅れることがある）
        ListingText.Inlines.Clear();
        ListingText.Inlines.Add(new Run("取り扱い："));
        ListingText.Inlines.Add(StoreRun(SaleStore.Fanza));
        ListingText.Inlines.Add(new Run($" {SaleStats.ListingLabel(listing.Fanza, SaleStats.HadSales(rows, SaleStore.Fanza))}　／　"));
        ListingText.Inlines.Add(StoreRun(SaleStore.DLsite));
        ListingText.Inlines.Add(new Run($" {SaleStats.ListingLabel(listing.DLsite, SaleStats.HadSales(rows, SaleStore.DLsite))}"));
        ListingText.Inlines.Add(new Run("　※批評空間の登録情報による") { FontSize = 11, Foreground = SaleLineBrush });

        // 補足：いちばん新しいセールが「ファイナルセール」などなら、販売終了の可能性を知らせる
        var final = SaleStats.FinalSale(rows);
        FinalSaleText.Inlines.Clear();
        FinalSaleText.Visibility = final == null ? Visibility.Collapsed : Visibility.Visible;
        if (final != null)
        {
            FinalSaleText.Inlines.Add(new Run("補足：販売終了の可能性") { FontWeight = FontWeights.Bold });
            FinalSaleText.Inlines.Add(new Run("（最後のセール："));
            FinalSaleText.Inlines.Add(StoreRun(final.Record.Store));
            FinalSaleText.Inlines.Add(new Run($" {final.Record.Start:yyyy年M月}『{final.Record.Name}』）"));
        }

        // 補足：直近1年でまとめ買いの対象になっていれば知らせる（ランクは変えない）
        var bundles = SaleStats.BundlesInLastYear(rows, now);
        BundleText.Inlines.Clear();
        BundleText.Visibility = bundles.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (bundles.Count > 0)
        {
            BundleText.Inlines.Add(new Run("補足：まとめ買い対象記録あり") { FontWeight = FontWeights.Bold });
            BundleText.Inlines.Add(new Run($"（直近1年で{bundles.Count}回。最近は "));
            var last = bundles[^1];
            BundleText.Inlines.Add(StoreRun(last.Record.Store));
            BundleText.Inlines.Add(new Run($" {last.Record.Name}（{last.Record.Start:yyyy/MM/dd}〜）"
                + (last.Record.Content.Trim() == "" ? "" : $"：{last.Record.Content.Trim()}") + "）"));
        }

        // 予定（まだ始まっていないセール）
        var upcoming = rows.Where(r => r.Phase == SalePhase.Upcoming).ToList();
        UpcomingText.Inlines.Clear();
        UpcomingText.Visibility = upcoming.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (upcoming.Count > 0)
        {
            UpcomingText.Inlines.Add(new Run("予定："));
            for (var i = 0; i < upcoming.Count; i++)
            {
                if (i > 0) UpcomingText.Inlines.Add(new Run("、"));
                UpcomingText.Inlines.Add(StoreRun(upcoming[i].Record.Store));
                UpcomingText.Inlines.Add(new Run($" {upcoming[i].Record.Name}（{upcoming[i].Record.Start:yyyy/MM/dd}〜）"));
            }
        }

        RenderSummary(SaleStats.Summarize(rows, now));
        _fanzaChart.Update(rows, now);
        _dlsiteChart.Update(rows, now);
        _shown = (game.Title, rows, now);
        _chartWindow?.ShowSales(game.Title, rows, now); // 拡大ウィンドウを開いていれば、中身もこの作品にする
        RenderYears(SaleStats.CountByYear(rows, now));
        RenderSales(all, rows);
    }

    private void OpenEgsPage_Click(object sender, RoutedEventArgs e)
    {
        if (_shownGameId is int id) OpenUrl(_host.Egs.GamePageUrl(id));
    }

    /// <summary>
    /// 判定の左に、作品の画像を出す（一覧の詳細欄と同じ画像。保存済みならすぐ、なければ取得する）。
    /// 画像の表示をオフにしているときは、差し替えた画像だけを出し、通信しない。
    /// 枠の大きさは固定で、画像がないときも「NO IMAGE」を出して同じ場所を取る（判定の枠の位置を変えない）
    /// </summary>
    private async Task ShowImageAsync(int egsId)
    {
        _imageCts?.Cancel();
        var cts = _imageCts = new CancellationTokenSource();
        SaleImage.Source = null;
        SaleImageInfo.Text = "";

        var path = GameImageService.Local(egsId, _host.Config.ShowImages);
        if (path == null && _host.Config.ShowImages)
        {
            SaleImageInfo.Text = "画像を取得中…";
            try { path = await _host.Images.GetAsync(egsId, cts.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                Log.Warn("セール情報の画像を取得できませんでした", ex);
                path = null;
            }
            if (cts.IsCancellationRequested || _shownGameId != egsId) return;
        }

        if (path == null)
        {
            SaleImageInfo.Text = "NO IMAGE";
            return;
        }
        try
        {
            SaleImage.Source = ImageFile.Load(path, decodeWidth: 320);
            SaleImageInfo.Text = "";
        }
        catch (Exception ex)
        {
            Log.Warn("セール情報の画像を表示できませんでした", ex);
            GameImageService.Forget(egsId); // 壊れた画像は消して、次回取り直す（ほかの画面と同じ）
            SaleImageInfo.Text = "NO IMAGE";
        }
    }

    private void RenderSummary(SaleSummary s)
    {
        var lines = new List<(string, string)>
        {
            ("セールの頻度", s.TotalCount == 0 ? "記録なし"
                : s.YearlyAverage is double avg ? $"全{s.TotalCount}回・直近2年で{s.RecentCount}回・平均年{avg:0.0}回"
                : $"全{s.TotalCount}回・直近2年で{s.RecentCount}回・今年{s.Times}回（去年までの記録なし）"),
            ("最も開催の多い時期", s.TopMonths.Count == 0 ? "－" : string.Join("、", s.TopMonths.Select(m => $"{m.Month}月")) + $"（{s.TopMonths[0].Count}回）"),
            ("最も多い割引率", s.TopDiscount is { } d ? $"{d.Discount}%OFF（{d.Count}回）" : "－"),
            ("最も多い金額", s.TopPrice is { } p ? $"{p.Price:N0}円（{p.Count}回）" : "－"),
            ("最安値・最高値", s.MinPrice is int min && s.MaxPrice is int max ? $"{min:N0}円 ～ {max:N0}円" : "－"),
        };
        FillTable(SummaryGrid, null, lines.Select(l => new[] { Cell(l.Item1, opacity: 0.75), Cell(l.Item2) }).ToList());
    }

    private void RenderYears(List<YearCount> years)
    {
        var header = new[] { Cell("年", bold: true), Cell("FANZA", bold: true, brush: FanzaBrush), Cell("DLsite", bold: true, brush: DLsiteBrush), Cell("合計", bold: true) };
        var body = years.Count == 0
            ? new List<TextBlock[]> { new[] { Cell("記録なし", opacity: 0.7) } }
            : years.Select(y => new[]
            {
                Cell(y.IsThisYear ? $"{y.Year}（今日まで）" : y.Year.ToString()),
                Cell(y.Fanza.ToString(), right: true), Cell(y.DLsite.ToString(), right: true), Cell(y.Total.ToString(), right: true, bold: true),
            }).ToList();
        FillTable(YearGrid, header, body);
    }

    /// <summary>セールの一覧（rows はすべて。金額がそのストアの最安値と同じ行は、グラフと同じ緑の札で「最安値」と出す）</summary>
    private void RenderSales(List<SaleRow> rows, List<SaleRow> counted)
    {
        // 札（最安値・まとめ買い）は金額と分けて、金額の左の列にそろえて出す
        var header = new[] { Cell("時期", bold: true), Cell("セール名", bold: true), Cell("記録", bold: true), Cell("", bold: true), Cell("金額", bold: true), Cell("割引率", bold: true) };
        var body = rows.Count == 0
            ? new List<TextBlock[]> { new[] { Cell("記録なし", opacity: 0.7) } }
            : rows.Select(r =>
            {
                var end = r.Record.End is DateTime e ? e.ToString("yyyy/MM/dd") : "";
                var mark = r.Phase switch { SalePhase.Current => "（開催中）", SalePhase.Upcoming => "（予定）", _ => "" };
                if (r.PointOnly) mark += "（ポイント還元のみ・回数に入れない）";
                var period = Cell($"{r.Record.Start:yyyy/MM/dd}〜{end}{mark}", bold: r.Phase == SalePhase.Current);
                var name = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 380 };
                name.Inlines.Add(StoreRun(r.Record.Store));
                name.Inlines.Add(new Run(" " + r.Record.Name));
                var badges = new List<(string, Brush)>();
                if (SaleStats.IsLowest(r, counted)) badges.Add(("最安値", SaleBarStrongBrush));
                if (SaleStats.IsBundle(r)) badges.Add(("まとめ買い", SaleBundleBrush));
                return new[]
                {
                    period, name, Cell(r.Record.Content, maxWidth: 260), Badges(badges),
                    Cell(r.Price is int q ? $"{q:N0}円" : "", right: true),
                    Cell(r.Discount is int d ? $"{d}%" : "", right: true),
                };
            }).ToList();
        FillTable(SaleGrid, header, body);
    }

    /// <summary>札の列：丸角の札（「最安値」は緑、「まとめ買い」は橙。グラフの札と同じ色）を左寄せで並べる。なければ空</summary>
    private static TextBlock Badges(IReadOnlyList<(string Label, Brush Brush)> badges)
    {
        var t = new TextBlock();
        foreach (var (label, brush) in badges)
            t.Inlines.Add(new InlineUIContainer(new Border
            {
                CornerRadius = new CornerRadius(9), Background = brush, Padding = new Thickness(7, 0, 7, 1), Margin = new Thickness(0, 0, 4, 0),
                Child = new TextBlock { Text = label, FontWeight = FontWeights.Bold, Foreground = Brushes.White },
            }) { BaselineAlignment = BaselineAlignment.Center });
        return t;
    }

    /// <summary>「[FANZA]」「[DLsite]」をストアのイメージカラーで</summary>
    private static Run StoreRun(SaleStore store) => new($"[{SaleStats.StoreName(store)}]")
    {
        Foreground = store == SaleStore.Fanza ? FanzaBrush : DLsiteBrush,
        FontWeight = FontWeights.Bold,
    };

    private static TextBlock Cell(string text, bool bold = false, bool right = false, double opacity = 1, Brush? brush = null, double maxWidth = double.PositiveInfinity)
    {
        var t = new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Opacity = opacity, MaxWidth = maxWidth,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        };
        if (brush != null) t.Foreground = brush;
        return t;
    }

    /// <summary>見出し（なくてもよい）と行を、列をそろえて Grid に並べる</summary>
    private static void FillTable(Grid grid, TextBlock[]? header, List<TextBlock[]> body)
    {
        grid.Children.Clear();
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();
        var rows = header == null ? body : new[] { header }.Concat(body).ToList();
        var cols = rows.Max(r => r.Length);
        for (var c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var c = 0; c < rows[r].Length; c++)
            {
                var cell = rows[r][c];
                cell.Margin = new Thickness(0, 2, 18, 2);
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
    }
}
