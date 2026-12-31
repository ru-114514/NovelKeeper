using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>
/// メイン画面のうち、詳細欄の「保存していない入力」を守る部分。
/// 作品を移る・終了する前に聞き、一覧を読み直したときは、手で変えた欄を残す（規則は DetailEditRules）
/// </summary>
public partial class MainWindow
{
    private static readonly HashSet<string> NoFields = new();

    /// <summary>詳細欄に作品を表示したときの、各欄の内容（表示していない・捨てたときは null）</summary>
    private Dictionary<string, string>? _shownValues;
    private bool _suppressSelection; // 一覧を読み直している間など、選択が変わっても詳細欄を変えない
    private bool _askingUnsaved;     // 確認の画面を出している間（二重に出さない）
    private long? _pendingSelect;    // 確認のあとで移りたい作品
    private bool _sessionEnding;     // Windows の終了・サインアウト（止めないので、聞かない）

    /// <summary>詳細欄に、まだ保存していない変更があるか</summary>
    private bool DetailDirty => TouchedFields().Count > 0;

    private HashSet<string> TouchedFields() =>
        _detailGameId == null || _shownValues == null ? NoFields : DetailEditRules.Touched(_shownValues, ReadDetailValues());

    /// <summary>詳細欄の変更を捨てる（このあと、詳細欄を表示し直すこと）</summary>
    private void DropDetailEdits() => _shownValues = null;

    private void UpdateUnsavedMark() =>
        UnsavedText.Visibility = DetailDirty ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// 詳細欄の出し方と、編集できるかを合わせる。作品を選んでいないときは案内だけを出し、
    /// 同期・取り込みの間（_detailLocked）は、見出しの優先や下の「保存」も含めて使えないようにする
    /// </summary>
    private void UpdateDetailEnabled()
    {
        var shown = _detailGameId != null;
        foreach (var part in new FrameworkElement[] { DetailTitleBar, DetailScroll, DetailFooter })
            part.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        DetailEmptyText.Visibility = shown ? Visibility.Collapsed : Visibility.Visible;
        foreach (var part in new UIElement[] { DetailPanel, DetailPriorityButton, MeasureToggle, LaunchUnmeasuredButton, StartPlayingButton, PushOnSaveCheck, SaveButton, DiscardPendingButton })
            part.IsEnabled = shown && !_detailLocked;
    }

    private bool _autoExpanding; // 「起動ファイル設定」を、作品に合わせて開閉している間（開閉を覚えない）

    /// <summary>「起動ファイル設定」：起動設定がない作品では開いて出す。ある作品では、覚えている開閉に戻す</summary>
    private void ShowTargetsSection(Game? g)
    {
        _autoExpanding = true;
        try { ExpTargets.IsExpanded = g?.IsLaunchUnset == true || _cfg.ExpandedSections.Contains((string)ExpTargets.Tag); }
        finally { _autoExpanding = false; }
    }

    /// <summary>
    /// 詳細欄の今の内容を、欄のまとまりごとに読み取る。
    /// 食い違うと困るもの（プレイ済と状態と終了日、得点と項目別の点数など）は、1つのまとまりにする
    /// </summary>
    private Dictionary<string, string> ReadDetailValues()
    {
        static string Join(params object?[] parts) => string.Join('\u001f', parts.Select(p => p?.ToString() ?? ""));
        static object? TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag;
        static string Day(DatePicker picker) => picker.SelectedDate?.ToString("yyyy-MM-dd") ?? "";

        // 項目別の点数は、同じ点を入れ直しただけでも「採点し直した」ことになるので、さわった欄も含める
        var items = _detailScoreBoxes.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value.Text}");
        var rescored = _detailScoreTouched.Order(StringComparer.Ordinal);
        return new Dictionary<string, string>
        {
            ["progress"] = Join(PlayedCheck.IsChecked, StatusBox.SelectedIndex, Day(ClearDatePicker)),
            ["score"] = Join(ScoreBox.Text, _detailTemplate, string.Join('\u001e', items), string.Join('\u001e', rescored)),
            ["possession"] = Join(PossessionCheck.IsChecked),
            ["start"] = Day(StartDatePicker),
            ["total"] = TotalPlayTimeBox.Text,
            ["fun"] = FunTimeBox.Text,
            ["okazu"] = Join(TagOf(OkazuBox)),
            ["purchaseWill"] = Join(TagOf(PurchaseWillBox)),
            ["beforeScore"] = BeforeScoreBox.Text,
            ["price"] = PriceBox.Text,
            ["registered"] = Day(RegisteredPicker),
            ["platform"] = Join(TagOf(PlatformBox), TagOf(OperationBox), PlatformMemoBox.Text),
            ["hitokoto"] = Join(HitokotoBox.Text, SageCheck.IsChecked),
            ["memo"] = Join(MemoBox.Text, NetabareCheck.IsChecked),
            ["exclude"] = Join(ExcludeClearCheck.IsChecked),
        };
    }

    // ================================================================
    // 作品を移る
    // ================================================================

    private Game? FindInList(long? id) => (GameGrid.ItemsSource as IEnumerable<Game>)?.FirstOrDefault(g => g.Id == id);

    private void GameGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection) return;
        var next = Selected;
        if (DetailEditRules.Decide(DetailTrigger.SelectOther, DetailDirty) == DetailAction.Proceed || next?.Id == _detailGameId)
        {
            ShowDetail(next);
            return;
        }

        // 保存していない変更がある：いったん元の作品に戻し、選択の処理が終わってから聞く
        SelectQuietly(_detailGameId);
        if (next == null || _askingUnsaved) return;
        var queued = _pendingSelect != null;
        _pendingSelect = next.Id;
        if (queued) return;
        Dispatcher.InvokeAsync(() =>
        {
            var id = _pendingSelect;
            _pendingSelect = null;
            if (id is long target) TrySelectGame(target);
        }, DispatcherPriority.Input);
    }

    /// <summary>一覧の選択だけを変える（詳細欄は変えない）</summary>
    private void SelectQuietly(long? id)
    {
        var before = _suppressSelection;
        _suppressSelection = true;
        try { GameGrid.SelectedItem = FindInList(id); }
        finally { _suppressSelection = before; }
    }

    /// <summary>
    /// その作品を選ぶ。詳細欄に保存していない変更があれば、先に聞く。選べたら true（「戻る」や、保存できなかったときは false）。
    /// 「保存」では一覧を読み直して作品のデータが入れ替わるので、このあとは Selected を使うこと
    /// </summary>
    private bool TrySelectGame(long id)
    {
        if (_askingUnsaved) return false;
        _pendingSelect = null;
        long? saved = null;
        if (id != _detailGameId && DetailEditRules.Decide(DetailTrigger.SelectOther, DetailDirty) == DetailAction.Ask)
        {
            saved = _detailGameId;
            switch (AskUnsaved())
            {
                case UnsavedChoice.Save:
                    if (!SaveDetail()) return false;
                    break;
                case UnsavedChoice.Discard:
                    saved = null;
                    DropDetailEdits();
                    Reload(); // 絞り込みに合わないのに残していた作品を、一覧から外す
                    break;
                default:
                    return false;
            }
        }
        GameGrid.SelectedItem = FindInList(id);
        if (saved is long s) PushAfterSave(s);
        return Selected?.Id == id;
    }

    private UnsavedChoice AskUnsaved()
    {
        _askingUnsaved = true;
        try { return UnsavedDialog.Ask(this, FindInList(_detailGameId)?.Title ?? DetailTitle.Text); }
        finally { _askingUnsaved = false; }
    }

    // ================================================================
    // 終了・バックアップから戻す
    // ================================================================

    /// <summary>
    /// 終了する・バックアップから戻す前に、保存していない変更をどうするか聞く。続けてよければ true。
    /// 「保存」ではツールにだけ保存する（通信を待たない。批評空間へは次の同期で反映する）
    /// </summary>
    private bool ConfirmLeaveDetail(DetailTrigger trigger)
    {
        if (DetailEditRules.Decide(trigger, DetailDirty) != DetailAction.Ask) return true;
        if (_askingUnsaved) return false;
        if (!IsVisible || WindowState == WindowState.Minimized) ShowFromTray();
        switch (AskUnsaved())
        {
            case UnsavedChoice.Save:
                if (SaveDetail()) return true;
                MainTabs.SelectedIndex = 0; // 直すところが見えるように、一覧タブに戻す
                return false;
            case UnsavedChoice.Discard:
                DropDetailEdits();
                Reload();
                return true;
            default:
                return false;
        }
    }

    bool IMainHost.ConfirmLeaveDetail() => ConfirmLeaveDetail(DetailTrigger.RestoreBackup);
}
