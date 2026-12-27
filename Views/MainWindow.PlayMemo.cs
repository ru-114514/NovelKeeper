using System.Windows;
using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>プレイメモ：詳細欄と、画像表示のカードのボタンから開く。書いた内容はすぐ保存し、批評空間には送らない</summary>
public partial class MainWindow
{
    private readonly Dictionary<long, PlayMemoWindow> _memoWindows = new(); // 開いているメモ（作品ごとに1つ）

    private void DetailMemo_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } g) OpenPlayMemo(g);
    }

    /// <summary>メモのウィンドウを開く（開いていれば前に出す）。開いたまま、ほかの操作やゲームができる</summary>
    private void OpenPlayMemo(Game g)
    {
        if (_memoWindows.TryGetValue(g.Id, out var open))
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        var id = g.Id;
        // 一覧を読み込んだあとに書いた分も出るように、DB から読む
        var win = new PlayMemoWindow(this, g.Title, _db.Get(id)?.PlayMemo ?? g.PlayMemo, text => SavePlayMemo(id, text));
        win.Closed += (_, _) => _memoWindows.Remove(id);
        _memoWindows[id] = win;
        win.Show();
    }

    private void SavePlayMemo(long id, string text)
    {
        _db.SetPlayMemo(id, text);
        if (_allGames.FirstOrDefault(x => x.Id == id) is not { } g) return;
        g.PlayMemo = text;
        g.NotifyChanged(); // カードの「メモ」の印と説明を合わせる
        if (_detailGameId == id) ShowDetailMemo(g);
    }

    /// <summary>詳細欄のボタンを、選んでいる作品に合わせる（メモがあれば太字で「あり」と出す）</summary>
    private void ShowDetailMemo(Game? g)
    {
        var has = g?.HasPlayMemo == true;
        DetailMemoButton.Content = has ? "プレイメモあり" : "プレイメモ";
        DetailMemoButton.FontWeight = has ? FontWeights.Bold : FontWeights.Normal;
        DetailMemoButton.ToolTip = g?.PlayMemoTip;
    }
}
