using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>
/// メイン画面のうち、一覧の「パッケージ」表示を担当する部分。
/// 選んでいる作品・中身・並び順は表（GameGrid）が持ち、パッケージ表示はそれを映す
/// </summary>
public partial class MainWindow
{
    /// <summary>ドロップされたら、起動設定ではなく作品の画像にするファイル</summary>
    private static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".gif", ".webp" };

    /// <summary>切り替えのボタンとカードの操作をつなぐ（起動時に1回。一覧を読み込む前に）</summary>
    private void InitPackageView()
    {
        PackageList.Picked += g => GameGrid.SelectedItem = g; // 未保存の確認は、表で選んだときと同じ所で行う
        GameGrid.SelectionChanged += (_, _) => PackageList.ShowSelected(Selected, scroll: _cfg.PackageView && !_suppressSelection);
        PackageList.LaunchRequested += LaunchFromCard;
        PackageList.TargetMenuRequested += ShowTargetMenu;
        PackageList.MemoRequested += OpenPlayMemo;
        PackageList.WheelZoom += delta => SetCardWidth(PackageLayout.StepWidth(_cfg.PackageCardWidth, delta));

        CardSizeSlider.Minimum = PackageLayout.MinWidth;
        CardSizeSlider.Maximum = PackageLayout.MaxWidth;
        CardSizeSlider.Value = PackageList.CardWidth = PackageLayout.NormalizeWidth(_cfg.PackageCardWidth);
        CardSizeSlider.ValueChanged += (_, e) => SetCardWidth(e.NewValue);

        PackageList.Cards.ContextMenu = new ContextMenu(); // 中身は開くたびに作る
        PackageList.Cards.ContextMenuOpening += Cards_ContextMenuOpening;
        PackageList.Cards.DragOver += Cards_DragOver;
        PackageList.Cards.Drop += Cards_Drop;

        CardImages.ShowFetched = _cfg.ShowImages;
        GameImageService.ImageChanged += id => Dispatcher.InvokeAsync(() =>
        {
            PackageList.ReloadImages(id);
            UpdateFetchImagesButton();
        }); // 別のスレッドから届くことがある

        PackageViewButton.IsChecked = _cfg.PackageView;
        TableViewButton.IsChecked = !_cfg.PackageView;
        TableViewButton.Checked += (_, _) => SetPackageView(false);
        PackageViewButton.Checked += (_, _) => SetPackageView(true);
        ApplyPackageView();
    }

    // ================================================================
    // 切り替え・大きさ
    // ================================================================

    private void SetPackageView(bool on)
    {
        if (_cfg.PackageView == on) return;
        _cfg.PackageView = on;
        _cfg.Save();
        ApplyPackageView();
        Dispatcher.InvokeAsync(ScrollToSelected, DispatcherPriority.Loaded); // 配置が済んでから
    }

    private void ApplyPackageView()
    {
        var on = _cfg.PackageView;
        PackageList.Visibility = PackageBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        GameGrid.Visibility = ListHScroll.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        UpdateFetchImagesButton();
    }

    /// <summary>選んでいる作品が見える位置まで動かす（今の表示のほうを）</summary>
    private void ScrollToSelected()
    {
        if (Selected is not { } g) return;
        if (_cfg.PackageView) PackageList.ScrollTo(g);
        else GameGrid.ScrollIntoView(g);
    }

    private void SetCardWidth(double width)
    {
        width = PackageLayout.NormalizeWidth(width);
        if (width == _cfg.PackageCardWidth && width == PackageList.CardWidth) return;
        _cfg.PackageCardWidth = PackageList.CardWidth = width;
        CardSizeSlider.Value = width;
        _saveColumnsTimer ??= CreateSaveTimer();
        _saveColumnsTimer.Stop();
        _saveColumnsTimer.Start(); // つまみを動かしている間に何度も保存しない
    }

    /// <summary>表と同じ中身を、パッケージ表示に出す（ApplyListQuery から呼ぶ）</summary>
    private void ShowInPackageView(IReadOnlyList<Game> items, bool toTop)
    {
        PackageList.ShowReason = _filter == ListFilter.NeedsAction;
        PackageList.SetItems(items, Selected, toTop);
    }

    /// <summary>「作品の画像」の設定を、カードの絵に合わせる</summary>
    private void ApplyShowImages()
    {
        CardImages.ShowFetched = _cfg.ShowImages;
        PackageList.ReloadImages(0);
        if (!_cfg.ShowImages) _bulkCts?.Cancel(); // オフにしたら、取りに行くのもやめる
        UpdateFetchImagesButton();
    }

    // ================================================================
    // 足りない画像のまとめ取得（進め方は ImageBulkFetch）
    // ================================================================

    private CancellationTokenSource? _bulkCts; // まとめ取得の間だけ入っている

    private List<int> MissingImages() => ImageBulkFetch.Targets(_allGames, _cfg.ShowBeforePurchase, GameImageService.Settled(), GameImageService.FailedIds());

    /// <summary>「足りない画像を取得（本数）」を合わせる。0本のときと、画像の設定がオフのときは出さない</summary>
    private void UpdateFetchImagesButton()
    {
        if (!_cfg.PackageView || _bulkCts != null) return; // 見えていない・取得中は数えない
        var count = _cfg.ShowImages ? MissingImages().Count : 0;
        FetchImagesButton.Content = $"足りない画像を取得（{count}）";
        FetchImagesButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void FetchImages_Click(object sender, RoutedEventArgs e)
    {
        if (_bulkCts != null) return;
        if (_egsBusy)
        {
            MessageBox.Show("批評空間と通信中です。終わるまでお待ちください。", "足りない画像の取得");
            return;
        }
        var ids = MissingImages();
        if (ids.Count == 0) return;
        // 1作品に候補が2〜3か所あることがあり、1か所ごとに1秒以上あける
        var minutes = Math.Max(1, (int)Math.Ceiling(ids.Count * 3 / 60.0));
        if (MessageBox.Show($"画像がまだない {ids.Count} 本の画像を、販売サイトから取得します。\n" +
                            $"サイトに負担をかけないよう1件ずつ間をあけるので、およそ {minutes} 分かかります。\n" +
                            "その間も普通に使えます。途中でやめても、取れた分は残ります。\n\n始めますか？",
                "足りない画像の取得", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await FetchImagesAsync(ids);
    }

    private async Task FetchImagesAsync(IReadOnlyList<int> ids)
    {
        if (_bulkCts != null) return;
        var cts = _bulkCts = new CancellationTokenSource();
        FetchImagesButton.Visibility = Visibility.Collapsed;
        FetchImagesPanel.Visibility = Visibility.Visible;
        FetchImagesText.Text = "画像の場所を確認中…";
        StopFetchButton.IsEnabled = true;
        try
        {
            var result = await ImageBulkFetch.RunAsync(ids, group => _egs.GetImageCandidatesAsync(group),
                (id, urls, token) => Images.FetchAsync(id, urls, spaced: true, token),
                n => FetchImagesText.Text = $"取得中 {n} / {ids.Count}", cts.Token);
            if (_exiting) return;
            var counts = $"取得 {result.Found} 本、サイトに画像なし {result.Missing} 本、失敗 {result.Failed} 本";
            StatusText.Text = result.End switch
            {
                BulkEnd.Canceled => $"画像の取得をやめました（{counts}）",
                BulkEnd.TooManyErrors => $"通信の失敗が続いたので、画像の取得を止めました（{counts}）。時間をおいて、もう一度お試しください",
                BulkEnd.LookupFailed => $"批評空間から画像の場所を取得できなかったため、画像の取得を止めました（{counts}）。時間をおいて、もう一度お試しください",
                _ => $"画像の取得が終わりました（{counts}）",
            };
        }
        catch (Exception ex)
        {
            Log.Error("画像のまとめ取得に失敗", ex);
            StatusText.Text = "画像の取得に失敗しました：" + ex.Message;
        }
        finally
        {
            _bulkCts = null;
            FetchImagesPanel.Visibility = Visibility.Collapsed;
            UpdateFetchImagesButton();
        }
    }

    private void StopFetch_Click(object sender, RoutedEventArgs e)
    {
        StopFetchButton.IsEnabled = false;
        FetchImagesText.Text = "やめています…";
        _bulkCts?.Cancel();
    }

    // ================================================================
    // 起動・右クリック・ドロップ
    // ================================================================

    /// <summary>カードの起動ボタン。起動設定がない作品では、詳細欄の「起動ファイル設定」を開く</summary>
    private void LaunchFromCard(Game card)
    {
        if (!TrySelectGame(card.Id) || Selected is not { } g) return;
        if (!g.IsLaunchUnset)
        {
            Launch(g);
            return;
        }
        if (!_cfg.DetailVisible)
        {
            _cfg.DetailVisible = true;
            _cfg.Save();
            ApplyDetailLayout();
        }
        ShowTargetsSection(g);
        Dispatcher.InvokeAsync(() => ExpTargets.BringIntoView(), DispatcherPriority.Loaded); // 開いた分の配置が済んでから
        StatusText.Text = $"詳細欄の「起動ファイル設定」で、起動するものを登録してください：{g.Title}";
    }

    private void Cards_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // キーボードで開いたときは、選んでいる作品のメニューを出す
        var card = e.CursorLeft < 0 ? Selected : PackageView.GameAt(e.OriginalSource);
        var menu = PackageList.Cards.ContextMenu;
        if (card == null || menu == null || !TrySelectGame(card.Id) || Selected is not { } g)
        {
            e.Handled = true; // カードの外か、未保存の確認で「戻る」が選ばれた
            return;
        }
        menu.Items.Clear();
        AddLaunchMenuItems(menu, g);
        AddPriorityMenuItem(menu, g);
        while (menu.Items.Count > 0 && menu.Items[^1] is Separator) menu.Items.RemoveAt(menu.Items.Count - 1); // 下に続く項目がないため
    }

    private void Cards_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && PackageView.GameAt(e.OriginalSource) != null
            ? DragDropEffects.Link | DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void Cards_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files || PackageView.GameAt(e.OriginalSource) is not { } g) return;
        if (ImageExtensions.Contains(System.IO.Path.GetExtension(files[0]).ToLowerInvariant())) ApplyCustomImage(g, files[0]);
        else DropTargets(g, files);
    }
}
