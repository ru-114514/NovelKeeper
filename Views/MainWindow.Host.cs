using System.Windows;
using NovelKeeper.Data;
using NovelKeeper.Models;
using NovelKeeper.Services;

namespace NovelKeeper.Views;

/// <summary>タブの画面（UserControl）に渡す、メイン画面の窓口（IMainHost）</summary>
public partial class MainWindow : ISettingsHost
{
    Window IMainHost.Window => this;
    Database IMainHost.Db => _db;
    EgsConfig IMainHost.Config => _cfg;
    EgsClient IMainHost.Egs => _egs;
    GameImageService IMainHost.Images => Images;

    void IMainHost.SetStatus(string text) => StatusText.Text = text;

    IReadOnlyList<Game> IMainHost.ShownGames() => GameGrid.Items.OfType<Game>().ToList();

    void IMainHost.ShowGameInList(long gameId) => ShowGameInList(gameId);

    void IMainHost.ReloadList() => Reload();

    bool IMainHost.EgsBusy => _egsBusy;

    bool IMainHost.BeginEgsWork() => BeginEgsWork(lockDetail: false, quiet: true);

    void IMainHost.EndEgsWork() => EndEgsWork();

    void IMainHost.ImportAll() => ImportAll_Click(this, new RoutedEventArgs());

    void IMainHost.Sync() => Sync_Click(this, new RoutedEventArgs());

    void IMainHost.AutoDetect() => AutoDetect();

    string? IMainHost.ReplaceTargetFile(long gameId, long targetId, string file) => ReplaceTargetFile(gameId, targetId, file);
    string? IMainHost.DeleteTarget(long gameId, long targetId) => DeleteTarget(gameId, targetId);

    void IMainHost.ExitApp() => ExitApp();

    bool IMainHost.IsExiting => _exiting;

    bool IMainHost.IsSummaryActive => IsVisible && ReferenceEquals(MainTabs.SelectedItem, SummaryTab);

    // 詳細設定タブ（SettingsTabView）から
    void ISettingsHost.RefreshListRows() => GameGrid.Items.Refresh();
    void ISettingsHost.UpdateAdminBadge() => UpdateAdminBadge();
    void ISettingsHost.ThemeChanged() => ApplyCategoryColors();
    void ISettingsHost.ApplyDetailLayout() => ApplyDetailLayout();
    void ISettingsHost.CleanupBeforePurchase() => CleanupBeforePurchase_Click(this, new RoutedEventArgs());
    void ISettingsHost.SetAppZoom(double zoom) => SetAppZoom(zoom);
    void ISettingsHost.ResetAllTabZooms() => ResetAllTabZooms();
    void ISettingsHost.RefreshImage()
    {
        ShowImage(Selected);
        ApplyShowImages(); // カードの絵も合わせる
    }

    void ISettingsHost.ClearImages() => ClearImages();
    void IMainHost.SetSaleLowest(Dictionary<int, (DateTime Until, string Text)> lowest)
    {
        var before = Game.SaleLowest;
        Game.SaleLowest = lowest;
        foreach (var g in _allGames.Where(g => g.EgsId is int id && before.GetValueOrDefault(id) != lowest.GetValueOrDefault(id))) g.NotifyChanged();
    }

    void ISettingsHost.RefreshSaveSection() => ShowSaveSection(Selected);
    void ISettingsHost.OpenScoreCriteria() => ScoreCriteria_Click(this, new RoutedEventArgs());
    bool ISettingsHost.SetScoreItemsEnabled(bool on) => SetScoreItemsEnabled(on);
    IReadOnlyList<ColumnSetting> ISettingsHost.ColumnSettings() => ColumnSettings();
    bool ISettingsHost.IsLockedColumn(string key) => LockedColumns.Contains(key);
    void ISettingsHost.SaveColumns(List<ColumnSetting> columns) => SaveColumns(columns);
    void ISettingsHost.ResetColumns() => ResetColumns();

    /// <summary>一覧タブに切り替えて、その作品を選ぶ（絞り込みや検索で隠れているときは、解除する）</summary>
    private void ShowGameInList(long gameId)
    {
        MainTabs.SelectedIndex = 0; // 一覧タブ
        if (FindInList(gameId) == null)
        {
            ClearListQuery(); // 絞り込みや検索で隠れているときは、両方を解除する
        }
        if (FindInList(gameId) != null && TrySelectGame(gameId)) ScrollToSelected();
    }
}
