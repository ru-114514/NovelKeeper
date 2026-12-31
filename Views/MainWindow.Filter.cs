using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>メイン画面のうち、一覧の検索欄と、件数つきの絞り込みボタンを担当する部分（選び方の規則は ListQuery）</summary>
public partial class MainWindow
{
    private static readonly ListFilter[] MainFilters =
        { ListFilter.All, ListFilter.Unplayed, ListFilter.Playing, ListFilter.Played, ListFilter.Dropped, ListFilter.NeedsAction };

    /// <summary>「その他 ▼」に入れる絞り込み</summary>
    private static readonly ListFilter[] OtherFilters =
        { ListFilter.LaunchUnset, ListFilter.Unreleased, ListFilter.Released, ListFilter.BeforePurchase, ListFilter.PurchaseCheck };

    private const string ReasonColumn = "理由";

    private ListFilter _filter = ListFilter.All;
    private IReadOnlyList<Game> _allGames = Array.Empty<Game>(); // 最後に読み込んだ、すべての作品
    private readonly Dictionary<ListFilter, RadioButton> _filterButtons = new();
    private DispatcherTimer? _searchTimer;
    private bool _composing; // 日本語の変換中

    /// <summary>絞り込みのボタンを並べ、検索欄の動きをつなぐ（起動時に1回）</summary>
    private void InitListQuery()
    {
        var at = 0;
        foreach (var filter in MainFilters)
        {
            var button = NewFilterButton();
            button.Checked += (_, _) => { if (_filter != filter) SetFilter(filter); }; // クリック以外（読み上げソフトなど）で選ばれたときも働く
            if (filter == ListFilter.NeedsAction)
                button.ToolTip = "確かめたほうがよい作品です：プレイ中なのに起動設定がない、購入確認が必要、批評空間に未反映の変更がある、得点の採点し直しが必要";
            _filterButtons[filter] = button;
            FilterBar.Children.Insert(at++, button);
        }

        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _searchTimer.Tick += (_, _) =>
        {
            if (_composing) return; // 変換が終わるまで待つ
            ApplySearchNow();
        };
        SearchBox.TextChanged += (_, _) =>
        {
            SearchHint.Visibility = SearchBox.Text == "" ? Visibility.Visible : Visibility.Collapsed;
            RestartSearchTimer();
        };
        SearchBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || SearchBox.Text == "") return;
            SearchBox.Clear();
            ApplySearchNow();
            e.Handled = true;
        };
        // 変換中かどうか。取り消したときは変換中の文字が空になるので、そこで待ちを解く
        void Composing(object sender, TextCompositionEventArgs e) => _composing = e.TextComposition.CompositionText.Length > 0;
        TextCompositionManager.AddPreviewTextInputStartHandler(SearchBox, Composing);
        TextCompositionManager.AddPreviewTextInputUpdateHandler(SearchBox, Composing);
        TextCompositionManager.AddPreviewTextInputHandler(SearchBox, (_, _) => _composing = false);
        SearchBox.LostKeyboardFocus += (_, _) => _composing = false;
    }

    private RadioButton NewFilterButton() => new() { Style = (Style)FindResource("FilterButton"), GroupName = "ListFilter" };

    // ================================================================
    // 検索
    // ================================================================

    private void RestartSearchTimer()
    {
        _searchTimer?.Stop();
        _searchTimer?.Start();
    }

    /// <summary>検索欄の内容を、すぐに一覧へ反映する</summary>
    private void ApplySearchNow()
    {
        _searchTimer?.Stop();
        ApplyListQuery();
    }

    /// <summary>Ctrl＋F：検索欄に移る（一覧タブのときだけ）</summary>
    private bool FocusSearchBox()
    {
        if (MainTabs.SelectedIndex != 0) return false;
        SearchBox.Focus();
        SearchBox.SelectAll();
        return true;
    }

    // ================================================================
    // 絞り込み
    // ================================================================

    private void SetFilter(ListFilter filter)
    {
        _filter = filter;
        ApplySearchNow();
    }

    /// <summary>「その他 ▼」：あまり使わない絞り込みを、件数つきのメニューで選ぶ</summary>
    private void OtherFilter_Click(object sender, RoutedEventArgs e)
    {
        UpdateFilterButtons(); // 押しただけでは、選んでいる絞り込みを変えない
        var menu = new ContextMenu { PlacementTarget = OtherFilterButton, Placement = PlacementMode.Bottom };
        foreach (var filter in OtherFilters)
        {
            var item = new MenuItem { Header = FilterText(filter), IsCheckable = true, IsChecked = _filter == filter };
            item.Click += (_, _) => SetFilter(filter);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private string FilterText(ListFilter filter) =>
        $"{ListQuery.Label(filter)} {ListQuery.Count(_allGames, filter, _cfg.ShowBeforePurchase)}";

    /// <summary>絞り込みのボタンの件数と、選んでいるものの見た目を合わせる</summary>
    private void UpdateFilterButtons()
    {
        foreach (var (filter, button) in _filterButtons)
        {
            button.Content = FilterText(filter);
            button.IsChecked = _filter == filter;
        }
        // 「要対応」は、1本でもあれば赤く目立たせる。0本なら、ほかのボタンと同じ
        var needs = ListQuery.Count(_allGames, ListFilter.NeedsAction, _cfg.ShowBeforePurchase) > 0;
        _filterButtons[ListFilter.NeedsAction].Style = (Style)FindResource(needs ? "AttentionFilterButton" : "FilterButton");
        var other = OtherFilters.Contains(_filter);
        OtherFilterButton.Content = (other ? FilterText(_filter) : "その他") + " ▼";
        OtherFilterButton.IsChecked = other;
        UpdateMarkFilters();
    }

    /// <summary>検索と絞り込みを解除して、すべての作品を読み直す</summary>
    private void ClearListQuery()
    {
        _filter = ListFilter.All;
        UsefulFilterButton.IsChecked = FavoriteFilterButton.IsChecked = false;
        SearchBox.Clear();
        _searchTimer?.Stop();
        Reload();
    }

    private void ClearListQuery_Click(object sender, RoutedEventArgs e) => ClearListQuery();

    /// <summary>
    /// 読み込んである作品から、検索と絞り込みに合うものを一覧に出す（DB は読まない）。
    /// reloaded は、作品を読み直したあとか（詳細欄も新しい内容にする）
    /// </summary>
    private void ApplyListQuery(bool reloaded = false)
    {
        // 編集中（未保存）の作品は、検索や絞り込みに合わなくても一覧に残す
        var exists = _allGames.Any(g => g.Id == _detailGameId);
        var trigger = reloaded ? DetailTrigger.Reload : DetailTrigger.FilterChanged;
        var keep = DetailEditRules.Decide(trigger, DetailDirty, gameExists: exists) == DetailAction.KeepEdits;
        var items = ListQuery.Apply(_allGames, _filter, SearchBox.Text, _cfg.ShowBeforePurchase, keep ? _detailGameId : null,
            UsefulFilterButton.IsChecked == true, FavoriteFilterButton.IsChecked == true);
        var selectedId = keep ? _detailGameId : Selected?.Id;

        // 一覧を入れ替えると選択がいったん外れるので、その間は詳細欄を変えない（入力中の内容を消さないため）
        var before = _suppressSelection;
        _suppressSelection = true;
        try
        {
            GameGrid.ItemsSource = items;
            ApplySort();
            GameGrid.SelectedItem = items.FirstOrDefault(g => g.Id == selectedId);
        }
        finally { _suppressSelection = before; }
        ShowInPackageView(items, toTop: !reloaded);
        UpdateFetchImagesButton();
        if (reloaded || Selected?.Id != _detailGameId) ShowDetail(Selected);

        UpdateFilterButtons();
        ReasonColumnItem.Visibility = _filter == ListFilter.NeedsAction ? Visibility.Visible : Visibility.Collapsed;
        ListEmptyPanel.Visibility = items.Count == 0 && _allGames.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
