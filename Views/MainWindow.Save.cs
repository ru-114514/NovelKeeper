using System.Windows;
using NovelKeeper.Models;
using NovelKeeper.Services;
using static NovelKeeper.Views.ViewHelpers;

namespace NovelKeeper.Views;

/// <summary>メイン画面のうち、詳細欄の保存と、未反映の変更の破棄・作品の削除を担当する部分</summary>
public partial class MainWindow
{
    private void PlayedCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingDetail) return;
        var played = PlayedCheck.IsChecked == true;
        StatusBox.IsEnabled = !played;
        if (played && ClearDatePicker.SelectedDate == null)
            ClearDatePicker.SelectedDate = DateTime.Today; // クリア日の初期値は今日
        PlayedCheckedForMeasure();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_detailGameId is long id && SaveDetail()) PushAfterSave(id);
    }

    /// <summary>詳細欄の内容を検査して、ツールに保存する。入力エラーや「いいえ」で保存しなかったときは false</summary>
    private bool SaveDetail()
    {
        var g = FindInList(_detailGameId);
        if (g == null) return false;

        // 任意評価基準：項目別の採点にエラーがあれば、赤字で知らせて保存しない（批評空間にも送らない）
        var scoreCheck = CheckScoreItemsForSave();
        if (scoreCheck == null) return false;

        if (!TryReadScore(g, scoreCheck, out var score) || !TryReadPrice(out var price)) return false;

        // 得点登録フォームのその他の項目
        var review = ReadReviewFromUi(g);
        if (review == null) return false;
        ApplyScoreItemsToReview(review, scoreCheck);

        var statusAfter = StatusInDetail;
        if (!ConfirmOkazuCleared(g, statusAfter, review)) return false;

        var before = SavedState.Of(g);
        var statusBefore = g.Status;
        g.Review = review;
        g.MyScore = score;
        g.Price = price; // ツールだけに保存（批評空間には送らない）
        g.EgsRegistered = RegisteredPicker.SelectedDate?.Date;

        // 起動するもの（TargetGrid）は、変更したその場で保存しているので、ここでは扱わない
        g.ClearDate = ClearDatePicker.SelectedDate?.Date;
        g.Status = statusAfter;
        if (g.EgsId != null) g.PendingReview.UnionWith(PushEngine.ChangedKeys(before, g)); // 反映するまで「未反映」として覚えておく
        _db.Update(g);
        _db.SetMeasure(g.Id, MeasureRules.AfterStatusChange(statusBefore, g.Status, g.Measure, MeasureToggle.IsChecked == true));
        DropDetailEdits();
        Reload();
        StatusText.Text = "保存しました";
        return true;
    }

    /// <summary>詳細欄で選んでいる状態（プレイ済の☑が優先）</summary>
    private GameStatus StatusInDetail => PlayedCheck.IsChecked == true
        ? GameStatus.Played
        : StatusBox.SelectedIndex switch
        {
            1 => GameStatus.Playing,
            2 => GameStatus.Dropped,
            _ => GameStatus.Unplayed,
        };

    /// <summary>得点を読み取る（空欄は「未入力」）。項目別の採点があるときは、その合計が得点になる。入力エラーや「いいえ」なら false</summary>
    private bool TryReadScore(Game g, ScoreCheck scoreCheck, out int? score)
    {
        score = null;
        var text = scoreCheck.AnyEntered ? scoreCheck.Total!.Value.ToString() : ScoreBox.Text.Trim();

        // 得点だけ入れてあった作品に、初めて項目別の点数を入れるときは、得点が合計に置き換わることを確かめる
        if (scoreCheck.AnyEntered && g.MyScore != null && !ScoreItemRules.HasItemScores(g.Review) && g.MyScore != scoreCheck.Total &&
            !ConfirmSave("得点の置き換え", $"「{g.Title}」の得点（{g.MyScore}）は、項目の合計（{scoreCheck.Total}）に置き換わります。\n\n" +
                                         "批評空間に反映すると、批評空間側の得点も変わります。\n"))
            return false;

        if (text != "")
        {
            if (!int.TryParse(text, out var value) || value < 0 || value > 100)
            {
                MessageBox.Show("得点は 0～100 の整数で入力してください。", "入力エラー");
                return false;
            }
            score = value;
        }

        // 得点を消す操作は、批評空間側の得点も消えるので、先に確かめる（誤って空欄にしたときに備えて）
        return g.EgsId == null || g.MyScore == null || score != null ||
               ConfirmSave("得点を空欄にする", $"「{g.Title}」の得点（{g.MyScore}）を空欄にします。\n\n" +
                                       "批評空間に反映すると、批評空間側の得点も消えます。\n");
    }

    /// <summary>購入額を読み取る（円。任意。カンマ・円記号は無視する。空欄は「未入力」）。入力エラーなら false</summary>
    private bool TryReadPrice(out int? price)
    {
        price = null;
        var text = PriceBox.Text.Replace(",", "").Replace("，", "").Replace("円", "").Replace("¥", "").Replace("￥", "").Trim();
        if (text == "") return true;
        if (!int.TryParse(text, out var value) || value < 0 || value > 99_999_999)
        {
            MessageBox.Show("購入額は 0～99,999,999 の整数（円）で入力してください。", "入力エラー");
            return false;
        }
        price = value;
        return true;
    }

    /// <summary>
    /// 未プレイ・プレイ中に戻すとき、「おかずに使えた?」の評価が残っていれば、空欄にしてよいか確かめて空欄にする
    /// （残っていると、批評空間のプレイ済を外せない）。「いいえ」なら false
    /// </summary>
    private static bool ConfirmOkazuCleared(Game g, GameStatus after, Review review)
    {
        if (g.EgsId == null || !PushEngine.NeedsOkazuCleared(g.IsPlayed, g.PendingReview.Contains("played"), after, review.Okazu)) return true;
        if (!ConfirmSave("評価を空欄にする", $"「{g.Title}」のプレイ済を外します。\n\n" +
                                       $"「おかずに使えた?」の評価（{review.OkazuText}）が残っていると、批評空間のプレイ済を外せません。\n" +
                                       "評価も空欄にして保存します。批評空間に反映すると、批評空間側の評価も消えます。\n\n"))
            return false;
        review.Okazu = null;
        return true;
    }

    /// <summary>批評空間側の内容も変わる保存の前に、続けるか聞く（はじめは「いいえ」を選んでおく）</summary>
    private static bool ConfirmSave(string caption, string message) =>
        MessageBox.Show(message + "続けますか？\n（［いいえ］で保存を中止します）", caption,
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <summary>保存した内容を、設定に合わせて批評空間に反映する</summary>
    private async void PushAfterSave(long gameId)
    {
        if (_db.Get(gameId) is not { } g) return;
        if (g.EgsId == null || g.PendingReview.Count == 0) return;
        if (PushOnSaveCheck.IsChecked != true)
        {
            StatusText.Text = "保存しました（批評空間には未反映です。次の同期で反映します）";
            return;
        }
        if (!BeginEgsWork(lockDetail: false, quiet: true))
        {
            StatusText.Text = "保存しました（批評空間と通信中のため、反映は次の同期で行います）";
            return;
        }
        try
        {
            await PushToEgsAsync(gameId);
        }
        finally
        {
            EndEgsWork();
        }
    }

    /// <summary>
    /// 未反映の変更を捨てる。批評空間が反映を受け付けなかったとき（例：得点が残っていてプレイ済を外せない）や、
    /// 批評空間のサイトで直接変更したときに、ツールの古い内容で批評空間の内容が上書きされ続けないようにする
    /// </summary>
    private void DiscardPending_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not Game selected) return;
        var g = _db.Get(selected.Id);
        if (g == null || g.PendingReview.Count == 0) return;

        var labels = string.Join("、", g.PendingReview.Select(PendingLabel));
        if (MessageBox.Show($"「{g.Title}」の未反映の変更（{labels}）を破棄します。\n\n" +
                            "ツールで変更したこれらの内容は、批評空間に送られなくなります。\n" +
                            "次に「批評空間と同期」を押すと、批評空間の内容がツールに取り込まれます。\n\n続けますか？",
                "未反映の変更を破棄", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        g.PendingReview.Clear();
        _db.UpdateSyncState(g);
        Reload(); // 詳細欄に書きかけの内容は残す（捨てるのは、未反映の印だけ）
        StatusText.Text = $"未反映の変更を破棄しました：{g.Title}（「批評空間と同期」で、批評空間の内容を取り込めます）";
    }

    private void OpenEgsPage_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.EgsId is int id) OpenUrl(_egs.GamePageUrl(id));
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var g = Selected;
        if (g == null) return;
        var ok = MessageBox.Show($"「{g.Title}」を一覧から削除しますか？\n（プレイ時間の記録も消えます。批評空間側は変わりません）",
            "確認", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ok != MessageBoxResult.Yes) return;
        _db.Delete(g.Id);
        Reload();
    }
}
