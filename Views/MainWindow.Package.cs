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
        GameImageService.ImageChanged += id => Dispatcher.InvokeAsync(() => PackageList.ReloadImages(id)); // 別のスレッドから届くことがある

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
