using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>
/// 一覧の「パッケージ」表示。選んでいる作品は表（GameGrid）が持ち、ここはそれを映すだけにする。
/// カードを押した・キーで動いたときは Picked で知らせ、選んでよいか（未保存の確認）はメイン画面が決める
/// </summary>
public partial class PackageView : UserControl
{
    public static readonly DependencyProperty CardWidthProperty = DependencyProperty.Register(
        nameof(CardWidth), typeof(double), typeof(PackageView), new PropertyMetadata(PackageLayout.DefaultWidth));

    public static readonly DependencyProperty ShowReasonProperty = DependencyProperty.Register(
        nameof(ShowReason), typeof(bool), typeof(PackageView), new PropertyMetadata(false));

    public static readonly DependencyProperty ShowSelectedBandProperty = DependencyProperty.Register(
        nameof(ShowSelectedBand), typeof(bool), typeof(PackageView), new PropertyMetadata(false));

    private CardPanel? _panel;
    private Game? _scrollLater;  // 並べる部品ができる前に頼まれた、見せたい作品
    private bool _syncing;       // 表の選択を映している間

    public PackageView()
    {
        InitializeComponent();
        Cards.LostKeyboardFocus += (_, _) => ShowSelectedBand = false;
    }

    public double CardWidth { get => (double)GetValue(CardWidthProperty); set => SetValue(CardWidthProperty, value); }

    /// <summary>プレイ時間の代わりに、要対応の理由を出すか</summary>
    public bool ShowReason { get => (bool)GetValue(ShowReasonProperty); set => SetValue(ShowReasonProperty, value); }

    /// <summary>選んでいるカードにも帯（状態・得点・起動）を出すか（キーボードで選んでいる間）</summary>
    public bool ShowSelectedBand { get => (bool)GetValue(ShowSelectedBandProperty); set => SetValue(ShowSelectedBandProperty, value); }

    /// <summary>この作品を選びたい</summary>
    public event Action<Game>? Picked;

    /// <summary>この作品の起動ボタンが押された</summary>
    public event Action<Game>? LaunchRequested;

    /// <summary>この作品の ▼（起動するものを選ぶ）が押された</summary>
    public event Action<Game, Button>? TargetMenuRequested;

    /// <summary>この作品の「メモ」が押された（作品は選ばない。書きかけの確認を出さずに、すぐ書けるように）</summary>
    public event Action<Game>? MemoRequested;

    /// <summary>この作品の ♡・★ が押された（作品は選ばない）</summary>
    public event Action<Game>? UsefulRequested, FavoriteRequested;

    /// <summary>Ctrl＋ホイール（回した量）</summary>
    public event Action<int>? WheelZoom;

    /// <summary>表と同じ中身を並べる（並び順も表と同じものを使う）</summary>
    public void SetItems(IEnumerable? items, Game? selected, bool toTop)
    {
        _syncing = true;
        try
        {
            Cards.ItemsSource = items;
            Cards.SelectedItem = selected;
        }
        finally { _syncing = false; }
        if (toTop) Scroller?.ScrollToTop();
    }

    /// <summary>表で選んでいる作品に、青い枠を合わせる</summary>
    public void ShowSelected(Game? game, bool scroll)
    {
        // 未保存の確認で元の作品に戻ったときは、選択が変わっていないので動かさない（押したカードを見失わないように）
        if (ReferenceEquals(Cards.SelectedItem, game)) return;
        _syncing = true;
        try { Cards.SelectedItem = game; }
        finally { _syncing = false; }
        if (scroll && game != null) ScrollTo(game);
    }

    /// <summary>その作品が見える位置まで動かす（見えていれば動かさない）</summary>
    public void ScrollTo(Game game)
    {
        if (_panel == null) _scrollLater = game;
        else _panel.BringIndex(Cards.Items.IndexOf(game));
    }

    /// <summary>画像が変わった作品のカードを描き直す（0 はすべて）</summary>
    public void ReloadImages(int egsId)
    {
        CardImages.Forget(egsId);
        if (_panel != null) ReloadCovers(_panel, egsId);
    }

    private static void ReloadCovers(DependencyObject parent, int egsId)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is not CardCover cover) ReloadCovers(child, egsId);
            else if (egsId == 0 || cover.Game?.EgsId == egsId) cover.Reload();
        }
    }

    /// <summary>その場所にあるカードの作品（カードの外なら null）</summary>
    internal static Game? GameAt(object source) =>
        source is DependencyObject d && ViewHelpers.FindParent<ListBoxItem>(d) is { DataContext: Game g } ? g : null;

    private ScrollViewer? Scroller => Cards.Template?.FindName("Scroll", Cards) as ScrollViewer;

    private void CardPanel_Loaded(object sender, RoutedEventArgs e)
    {
        _panel = (CardPanel)sender;
        if (_scrollLater is not { } game) return;
        _scrollLater = null;
        ScrollTo(game);
    }

    private void Cards_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, Cards)) return;
        e.Handled = true; // タブの切り替えと取り違えられないように、外へ流さない
        // 読み上げソフトなどから選ばれたとき。クリックとキーは下で受ける
        if (!_syncing && Cards.SelectedItem is Game g) Picked?.Invoke(g);
    }

    private void Cards_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject src || ViewHelpers.FindParent<ScrollBar>(src) != null) return;
        if (ViewHelpers.FindParent<ButtonBase>(src) != null) return; // 起動と ▼ のボタン
        Cards.Focus();
        ShowSelectedBand = false;
        e.Handled = true; // 押したまま動かしたときに、次々と選ばれないようにする
        if (e.ChangedButton == MouseButton.Left && GameAt(src) is { } g) Picked?.Invoke(g);
    }

    private void Cards_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) WheelZoom?.Invoke(e.Delta);
        else if (Scroller is { } s) s.ScrollToVerticalOffset(s.VerticalOffset - e.Delta); // 1目盛りで 120
    }

    private void Cards_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || _panel == null) return;
        CardMove? move = e.Key switch
        {
            Key.Left => CardMove.Left,
            Key.Right => CardMove.Right,
            Key.Up => CardMove.Up,
            Key.Down => CardMove.Down,
            Key.Home => CardMove.Home,
            Key.End => CardMove.End,
            Key.PageUp => CardMove.PageUp,
            Key.PageDown => CardMove.PageDown,
            _ => null,
        };
        if (move == null) return;
        e.Handled = true;
        ShowSelectedBand = true;
        var to = PackageLayout.Move(Cards.SelectedIndex, Cards.Items.Count, _panel.Columns, _panel.PageRows, move.Value);
        if (to >= 0 && Cards.Items[to] is Game g && !ReferenceEquals(g, Cards.SelectedItem)) Picked?.Invoke(g);
        else if (Cards.SelectedItem is Game same) ScrollTo(same);
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (GameAt(sender) is { } g) LaunchRequested?.Invoke(g);
    }

    private void Memo_Click(object sender, RoutedEventArgs e)
    {
        if (GameAt(sender) is { } g) MemoRequested?.Invoke(g);
    }

    private void Useful_Click(object sender, RoutedEventArgs e)
    {
        if (GameAt(sender) is { } g) UsefulRequested?.Invoke(g);
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (GameAt(sender) is { } g) FavoriteRequested?.Invoke(g);
    }

    private void TargetMenu_Click(object sender, RoutedEventArgs e)
    {
        if (GameAt(sender) is { } g) TargetMenuRequested?.Invoke(g, (Button)sender);
    }
}
