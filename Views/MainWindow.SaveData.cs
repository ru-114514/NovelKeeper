using System.IO;
using System.Windows;
using NovelKeeper.Models;
using NovelKeeper.Services;
using static NovelKeeper.Views.ViewHelpers;

namespace NovelKeeper.Views;

/// <summary>
/// 詳細欄の「セーブデータ」（詳細設定で残し方と保存先を決めたときだけ出す）と、遊び終わったときの控え。
/// 場所の推測は SaveLocator、控えは SaveBackup に任せる
/// </summary>
public partial class MainWindow
{
    /// <summary>「セーブデータ」の欄を、選んでいる作品に合わせる</summary>
    private void ShowSaveSection(Game? g)
    {
        ExpSave.Visibility = SaveBackup.IsReady(_cfg) ? Visibility.Visible : Visibility.Collapsed;
        var has = !string.IsNullOrWhiteSpace(g?.SaveDir);
        SaveDirText.Text = has ? g!.SaveDir : "場所が登録されていません。「場所を探す…」で候補を出すか、「フォルダを選ぶ…」で指定してください。";
        SaveDirText.ToolTip = has ? g!.SaveDir : null;
        OpenSaveButton.IsEnabled = SaveNowButton.IsEnabled = ClearSaveButton.IsEnabled = has;
        SaveNowButton.Content = _cfg.SaveBackupMode == SaveBackupMode.PathOnly ? "今すぐ場所を残す" : "今すぐ控えを取る";
    }

    private void SetSaveDir(Game g, string? path)
    {
        _db.SetSaveDir(g.Id, path);
        foreach (var same in _allGames.Where(x => x.Id == g.Id)) same.SaveDir = path;
        g.SaveDir = path;
        if (_detailGameId == g.Id) ShowSaveSection(g);
        StatusText.Text = path == null ? $"セーブの場所の登録を外しました（控えは残しています）：{g.Title}" : $"セーブの場所を登録しました：{g.Title}";
    }

    private async void FindSave_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } g) return;
        FindSaveButton.IsEnabled = false;
        StatusText.Text = $"セーブの場所を探しています…：{g.Title}";
        try
        {
            var last = _db.GetGameSessions(g.Id).Where(s => !s.Manual).OrderByDescending(s => s.End).FirstOrDefault(); // 手で足した記録の時刻は使わない
            var root = _cfg.SaveBackupDir;
            var found = await Task.Run(() => SaveLocator.Find(g, last?.Start, last?.End, root));
            StatusText.Text = $"セーブの場所の候補：{found.Count} 件（{g.Title}）";
            if (found.Count == 0)
            {
                MessageBox.Show(this, "セーブの場所の候補が見つかりませんでした。\n\n一度ゲームを起動してセーブすると、見つかることがあります。\n場所が分かっていれば、「フォルダを選ぶ…」で指定してください。",
                    g.Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dialog = new SaveCandidateWindow(this, g.Title, found);
            if (dialog.ShowDialog() == true && dialog.Chosen is { } path) SetSaveDir(g, path);
        }
        catch (Exception ex)
        {
            Log.Warn("セーブの場所を探せませんでした", ex);
            StatusText.Text = "セーブの場所を探せませんでした：" + ex.Message;
        }
        finally { FindSaveButton.IsEnabled = true; }
    }

    private void PickSave_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } g) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = $"セーブデータのフォルダを選んでください：{g.Title}" };
        var from = g.SaveDir ?? (g.IsLaunchUnset || ShortcutResolver.IsUrl(g.ExePath!) ? null : Path.GetDirectoryName(g.ExePath));
        if (!DataBackup.IsNetworkPath(from) && Directory.Exists(from)) dlg.InitialDirectory = from;
        if (dlg.ShowDialog(this) != true) return;
        if (SaveBackup.CheckSource(dlg.FolderName, _cfg.SaveBackupDir) is string problem)
            MessageBox.Show(this, problem, "セーブデータの場所", MessageBoxButton.OK, MessageBoxImage.Warning);
        else SetSaveDir(g, dlg.FolderName);
    }

    private void OpenSave_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.SaveDir is not { } path) return;
        if (SaveBackup.CheckSource(path, null) is string problem) StatusText.Text = "セーブの場所を開けません。" + problem;
        else OpenInExplorer(path);
    }

    private void OpenSaveBackup_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } g) return;
        try
        {
            var folder = SaveBackup.FolderOf(_cfg.SaveBackupDir, g);
            if (Directory.Exists(folder)) OpenInExplorer(folder);
            else StatusText.Text = $"この作品の控えは、まだありません：{g.Title}";
        }
        catch (Exception ex)
        {
            Log.Warn("控えのフォルダを開けませんでした", ex);
            StatusText.Text = "控えのフォルダを開けませんでした：" + ex.Message;
        }
    }

    private void ClearSave_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } g) SetSaveDir(g, null);
    }

    private async void SaveNow_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } g) return;
        if (_tracker.IsRunning(g.Id))
        {
            StatusText.Text = $"ゲームを終了してから、控えを取ってください：{g.Title}";
            return;
        }
        SaveNowButton.IsEnabled = false;
        try { await BackupSaveAsync(g); }
        finally { ShowSaveSection(Selected); }
    }

    /// <summary>遊び終わったとき：登録してある作品の控えを取る。登録がなければ、できることを知らせるだけ</summary>
    private void BackupSaveAfterPlay(long gameId)
    {
        if (!SaveBackup.IsAuto(_cfg) || _db.Get(gameId) is not { } g) return;
        if (string.IsNullOrWhiteSpace(g.SaveDir)) StatusText.Text += "　詳細欄の「セーブデータ」で場所を登録すると、控えを残せます";
        else _ = BackupSaveAsync(g);
    }

    private async Task BackupSaveAsync(Game g)
    {
        var (mode, root) = (_cfg.SaveBackupMode, _cfg.SaveBackupDir);
        var result = await Task.Run(() => SaveBackup.Run(g, mode, root, DateTime.Now)); // 失敗は結果で返る
        StatusText.Text = $"{result.Message}：{g.Title}";
        // 控えが取れなかったことは、画面を見ていなくても気づけるようにする
        if (result.Kind is SaveBackupKind.Failed or SaveBackupKind.TooLarge && !IsActive)
            _tray.Notify("セーブデータの控えを取れませんでした", $"{g.Title}\n{result.Message}");
    }
}
