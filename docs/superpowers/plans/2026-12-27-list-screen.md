# 一覧画面の使い勝手と見た目（第1弾） 実装計画

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 詳細欄の入力が消えないようにし、一覧に検索と件数つきの絞り込みを付け、一覧画面の見た目を整える。

**Architecture:** 今の `MainWindow`（partial ファイル）を土台に直す。未保存の扱いは `Services/DetailEditRules.cs`、検索・絞り込み・件数は `Services/ListQuery.cs` に置いてテストする。色は `Views/AppColors.xaml` と、`App.xaml.cs` での強調色の上書きにまとめる。

**Tech Stack:** C# / WPF / .NET 10、xUnit。ライブラリは足さない。

**Spec:** `docs/superpowers/specs/2026-12-27-list-screen-design.md`

## Global Constraints

- 作業は `D:\NovelKeeper` の main で直接行う。ブランチ・worktree は作らない。push しない。
- `games.db` の形、批評空間との通信・同期・反映の規則は変えない。通信を増やさない。
- 一覧以外のタブは、強調色のほかは変えない。投稿用の画像の色は変えない。
- 今できる操作（行へのドロップ、▼、右クリック、ダブルクリックでの起動、列の並べ替え、詳細欄の右／下／別ウィンドウ、並び替えの設定1〜3）を残す。
- 強調色：ダーク `#4C8DFF`、ライト `#1F5FD0`。検索は入力が止まって 0.2 秒後。起動設定の列の初期の幅は 110。
- 文言は設計書のとおり。コメント・コミットは日本語で、やさしい言い回し。改行は LF（`docs/使い方.txt` は CRLF）。握りつぶす例外は `Log.Warn`。
- 各タスクの終わりに `dotnet test tests/NovelKeeper.Tests` がすべて成功し、`dotnet build NovelKeeper.csproj` の警告が 0 件であること。
- アプリでの確認は、Task 1 の確認用フォルダ（データの写し）で行う。本物の `%AppData%\NovelKeeper` は使わない。

## Review Focus

1. **書きかけのまま同じ作品のゲームを起動し、そのあと保存する** → 感想は残り、状態は「プレイ中」のまま（Task 2 の `Rebase` のテスト、Task 3 の確認）。
2. **保存に失敗する入力（得点 150 など）のまま、別の作品を選んで「保存」** → 元の作品に留まり、入力も残る（Task 3 の確認）。
3. **検索で `ー`・`%`・`☆` だけ、または空白だけを入れる** → 落ちない。空白だけなら全件（Task 4 のテスト）。
4. **確認の画面が出ている間に、計測の開始などで一覧が読み直される** → 確認が二重に出ず、選択も飛ばない（Task 3 で `_askingUnsaved` を使う）。
5. **列をドラッグして並べ替えたあとで「要対応」を選ぶ・外す** → 「理由」列が設定に保存されず、列の順番も変わらない（Task 5 の確認）。

---

### Task 1: 確認用のデータの置き場所（Debug のビルドだけ）

普段使いのアプリを終了せず、実データにも触れずに、開発版の画面を確かめられるようにする。

**Files:**
- Modify: `Services/AppPaths.cs`、`App.xaml.cs`（`OnStartup` の Mutex と `AutoStart.Set`）
- Test: `tests/NovelKeeper.Tests/ScannerAndConfigTests.cs`

**Interfaces:**
- Produces: `internal static string? AppPaths.DevDir(string? value)`（値が絶対パスならそのまま、空・相対パスなら null）、`internal static bool AppPaths.IsDevDir`

- [ ] **Step 1: テストを書く** — `DevDir_AcceptsOnlyAbsolutePath`：`@"C:\tmp\nk"` → 同じ値、`null`・`""`・`"nk"` → null。
- [ ] **Step 2: 失敗を確かめる** — `dotnet test tests/NovelKeeper.Tests --filter DevDir_AcceptsOnlyAbsolutePath` → コンパイルエラー。
- [ ] **Step 3: 作る** — `#if DEBUG` の中だけで環境変数 `NOVELKEEPER_DEV_DATA` を読み、`Dir` に使う（旧フォルダからの引っ越しはしない）。`IsDevDir` のときは、Mutex の名前を `NovelKeeper_SingleInstance_Dev` にし、`AutoStart.Set` を呼ばない（普段使いの自動起動の登録を書き換えないため）。Release では常に false。
- [ ] **Step 4: 通ることを確かめる** — 同じコマンドで成功。
- [ ] **Step 5: 確認用フォルダを作る** — 一時フォルダに `games.db`（SQLite のバックアップ機能で写す）、`egs_config.json`、`images/` を写す。`credential.bin` は写さない（批評空間に書き込めないようにする）。写した設定は `AutoBackupDir` を空、`AutoStart` と `CloseToTray` を false にする。環境変数を付けて起動し、普段使いのアプリと同時に開けることを確かめる。
- [ ] **Step 6: コミット** — `開発版で、確認用のデータの置き場所を使えるようにする`（設計書とこの計画も一緒に入れる）

---

### Task 2: 未保存の入力の規則

**Files:**
- Create: `Services/DetailEditRules.cs`
- Test: `tests/NovelKeeper.Tests/DetailEditRulesTests.cs`

**Interfaces:**
- Produces:

```csharp
public enum DetailTrigger { SelectOther, ExitApp, RestoreBackup, Reload, FilterChanged, HideToTray, SessionEnding }
public enum DetailAction { Proceed, Ask, KeepEdits }
public static class DetailEditRules
{
    public static DetailAction Decide(DetailTrigger trigger, bool dirty, bool gameExists = true);
    // キーは欄のまとまりの名前、値はその欄の内容を1つの文字列にしたもの
    public static HashSet<string> Touched(IReadOnlyDictionary<string, string> shown, IReadOnlyDictionary<string, string> now);
    // touched は shown の値、ほかは refreshed の値を、新しい「表示したときの値」にする
    public static Dictionary<string, string> Rebase(IReadOnlyDictionary<string, string> shown,
        IReadOnlyDictionary<string, string> refreshed, IReadOnlySet<string> touched);
}
```

- [ ] **Step 1: テストを書く**

```csharp
[Theory]
[InlineData(DetailTrigger.SelectOther, DetailAction.Ask)]
[InlineData(DetailTrigger.ExitApp, DetailAction.Ask)]
[InlineData(DetailTrigger.RestoreBackup, DetailAction.Ask)]
[InlineData(DetailTrigger.Reload, DetailAction.KeepEdits)]
[InlineData(DetailTrigger.FilterChanged, DetailAction.KeepEdits)]
[InlineData(DetailTrigger.HideToTray, DetailAction.KeepEdits)]
[InlineData(DetailTrigger.SessionEnding, DetailAction.Proceed)]
public void Decide_WhenDirty(DetailTrigger t, DetailAction expected)
{
    Assert.Equal(expected, DetailEditRules.Decide(t, dirty: true));
    Assert.Equal(DetailAction.Proceed, DetailEditRules.Decide(t, dirty: false));
    Assert.Equal(DetailAction.Proceed, DetailEditRules.Decide(t, dirty: true, gameExists: false));
}

[Fact]
public void Reload_KeepsTouched_AndTakesNewValuesForTheRest()
{
    var shown = new Dictionary<string, string> { ["progress"] = "未プレイ", ["memo"] = "" };
    var now = new Dictionary<string, string> { ["progress"] = "未プレイ", ["memo"] = "書きかけ" };
    var touched = DetailEditRules.Touched(shown, now);
    Assert.Equal(["memo"], touched);

    var refreshed = new Dictionary<string, string> { ["progress"] = "プレイ中", ["memo"] = "書きかけ" };
    var next = DetailEditRules.Rebase(shown, refreshed, touched);
    Assert.Equal("プレイ中", next["progress"]);
    Assert.Equal("", next["memo"]);                                   // まだ未保存のまま
    Assert.Equal(["memo"], DetailEditRules.Touched(next, refreshed));
}

[Fact]
public void Touched_IsEmpty_WhenEditsAreUndone() // 元に戻したら、未保存ではない
```

- [ ] **Step 2: 失敗を確かめる** — `--filter DetailEditRulesTests` → コンパイルエラー。
- [ ] **Step 3: 作る** — 片方にしかないキーは「変わった」とみなす。
- [ ] **Step 4: 通ることを確かめる**
- [ ] **Step 5: コミット** — `詳細欄の未保存の入力を扱う規則を作る`

---

### Task 3: 入力の保護を画面につなぐ

**Files:**
- Create: `Views/MainWindow.DetailEdit.cs`、`Views/UnsavedDialog.cs`
- Modify: `Views/MainWindow.xaml.cs`（`Reload`・`GameGrid_SelectionChanged`・`ShowDetail`・`MainWindow_Closing`・`ExitApp`）、`Views/MainWindow.Egs.cs`（`Save_Click`）、`Views/MainWindow.Review.cs`、`Views/MainWindow.ScoreItems.cs`、`Views/MainWindow.Targets.cs:49,64`、`Views/MainWindow.Settings.cs:302`、`Views/MainWindow.Host.cs`、`Views/IMainHost.cs`、`Views/ExportTabView.xaml.cs`、`Views/ExportTabView.AutoBackup.cs`、`App.xaml.cs`

**Interfaces:**
- Consumes: Task 2 の `DetailEditRules`
- Produces（`MainWindow` の中。`IMainHost` は `ConfirmLeaveDetail` だけ）：
  - `bool DetailDirty { get; }`、`void MarkDetailEdited()`、`void DropDetailEdits()`
  - `Dictionary<string, string> ReadDetailValues()`
  - `bool TrySelectGame(long gameId)`（選べたら true。「戻る」なら false）
  - `bool SaveDetail()`、`Task PushAfterSaveAsync(long gameId)`
  - `bool IMainHost.ConfirmLeaveDetail()`（バックアップから戻す前用。続けてよければ true）
  - `enum UnsavedChoice { Save, Discard, Back }`、`static UnsavedChoice UnsavedDialog.Ask(Window owner, string title)`

- [ ] **Step 1: 欄のまとまりを読み書きできるようにする** — `ReadDetailValues()` のキーと中身：`progress`（プレイ済・状態・終了日）、`score`（得点・基準の番号・項目別の入力）、`possession`、`start`、`total`、`fun`、`okazu`、`purchaseWill`、`beforeScore`、`price`、`registered`、`platform`（platform・動作状況・詳細状況）、`hitokoto`（一言・トップに出さない）、`memo`（長文・ネタバレ）、`exclude`。`ShowDetail`／`ShowReview` の書き込みを同じまとまりごとに分け、`touched` に入っているまとまりは書き込まない。
- [ ] **Step 2: `_detailDirty` を置き換える** — `_shownValues`（表示したときの値。null は未保存なし）を持ち、`DetailDirty` は `Touched(...)` が空でないこと。直接 true にしている所（`Mark`、`MainWindow.ScoreItems.cs:246,286,345,356`）は `MarkDetailEdited()`、false にしている所は `DropDetailEdits()` にする。
- [ ] **Step 3: `Reload()` を直す** — `ItemsSource` の入れ替えと選択の戻しの間は `_suppressSelection = true` にし、終わってから1回だけ `ShowDetail(Selected)` を呼ぶ。未保存なら編集中の作品を一覧に残す。
- [ ] **Step 4: 保存を分ける** — `SaveDetail()` は今の `Save_Click` の検査から `Reload()` まで。対象は `_detailGameId` の作品。`PushAfterSaveAsync` は残りの反映。`Save_Click` は2つを順に呼ぶ。
- [ ] **Step 5: `UnsavedDialog` を作る** — 題名「未保存の変更」、本文「「{作品名}」に、保存していない変更があります。」、ボタン「保存」「破棄」「戻る」。初期の選択・Esc・× は「戻る」。
- [ ] **Step 6: 作品を移るときにつなぐ** — `GameGrid_SelectionChanged` は、未保存なら選択を元に戻し、`Dispatcher.InvokeAsync` で `TrySelectGame(新しい作品の Id)` を呼ぶ。`TrySelectGame` は `_askingUnsaved` の間は false を返す。「保存」は `SaveDetail()` が false なら留まり、true なら移ってから `PushAfterSaveAsync(元の Id)`。`Reload()` で作品のオブジェクトが入れ替わるので、必ず Id で探し直す。`GameGrid.SelectedItem = …` で選んでいる3か所と `ShowGameInList` は `TrySelectGame` を使い、false なら後の操作（起動・メニュー）をやめる。
- [ ] **Step 7: 終了と、バックアップから戻すときにつなぐ** — 本当に終了するときだけ聞く。画面を隠しているときは先に `ShowFromTray()`。「戻る」・保存の失敗なら `e.Cancel = true` と `_exiting = false`。`ExitApp()` は `Close()` のあと `_exiting` が false なら `Shutdown()` を呼ばない。`App` の `SessionEnding` を受けたら聞かない。終了・戻すときの「保存」は `SaveDetail()` だけ（反映は次の同期）。`BackupImport_Click` と、自動バックアップから戻す画面を開くボタンは、最初に `ConfirmLeaveDetail()` を呼び、false なら何もしない。
- [ ] **Step 8: 確認用フォルダで確かめる** — 設計書「アプリで確かめること」の 1・2・3・10 と、Review Focus の 1・2・4。2 は、確認用の作品に無害な exe（写したメモ帳など）を割り当てて、開始と終了を起こす。
- [ ] **Step 9: テストとビルドのあと、コミット** — `詳細欄に入力した内容が、確認なしに消えないようにする`

---

### Task 4: 検索・絞り込み・件数の規則

**Files:**
- Create: `Services/ListQuery.cs`
- Modify: `Models/Game.cs`
- Test: `tests/NovelKeeper.Tests/ListQueryTests.cs`

**Interfaces:**
- Produces:

```csharp
// 0〜9 は、今の FilterBox の並びと同じ
public enum ListFilter { All, Unplayed, Playing, Played, Dropped, LaunchUnset, Unreleased, Released, BeforePurchase, PurchaseCheck, NeedsAction }
public static class ListQuery
{
    public static List<Game> Apply(IReadOnlyList<Game> every, ListFilter filter, string search, bool showBeforePurchase, long? keepId = null);
    public static int Count(IReadOnlyList<Game> every, ListFilter filter, bool showBeforePurchase);
    public static bool Matches(Game game, string search);
    public static string Label(ListFilter filter);
}
// Game に足す
public bool NeedsLaunchSetup { get; }   // プレイ中で、起動設定がない
public string ActionReason { get; }     // 「起動設定なし」「購入確認」「未反映」「採点し直し」を「・」でつなぐ。なければ ""
public bool ShowsLaunchName { get; }    // 起動設定があり、Targets が2つ以上
```

- [ ] **Step 1: 検索のテストを書く** — `Matches_IgnoresNotation`（題名、検索 → 結果）：

| 題名（ブランド） | 検索 | 結果 |
|---|---|---|
| スカアレット | すかーれっと | true |
| スカーレット | スカアレット | true |
| ＡＢＣ物語 | abc | true |
| 星・空のメモリア | 星空 | true |
| 作品（Navel） | navel 作品 | true |
| 作品（Navel） | navel 別 | false |
| ﾊﾞﾙﾄﾞ | バルド | true |
| 月☆虹 | ☆ | true |
| 月虹 | ☆ | false |
| 100%の空 | % | true |
| 何でも | （空・全角の空白だけ） | true |

ほかに `Matches_LongVowelAlone_DoesNotThrow`（`ー`）、`Matches_BrandNull_DoesNotThrow`。

- [ ] **Step 2: 絞り込みのテストを書く** — `Apply_SameAsBefore`：未プレイ・プレイ中・プレイ済・中断・発売前・購入前・購入確認が必要・起動設定ありを1本ずつ用意し、10種類 × `showBeforePurchase` のオン・オフで、今の `Reload()` の条件（`MainWindow.xaml.cs:187-200`）と同じ作品になること。`Apply_KeepsEditingGame`：条件に合わない `keepId` の作品が残り、重複しない。`Count_IgnoresSearchAndKeep`。`NeedsAction`：4つの理由がそれぞれ入り、起動設定のない未プレイ・プレイ済・中断は入らない。`ActionReason_JoinsReasons`：`"起動設定なし・未反映"`。
- [ ] **Step 3: 失敗を確かめる** — `--filter ListQueryTests` → コンパイルエラー。
- [ ] **Step 4: 作る** — 文字のそろえ方：FormKC → 小文字 → ひらがなをカタカナに → `char.IsLetterOrDigit` でない文字を除く（`ー` は残る）。そろえたあと空になる語（記号だけ）は、FormKC と小文字だけにした文字どうしで比べる。部分一致は、位置をずらしながら1文字ずつ比べ、どちらかが `ー` ならその文字は合うとみなす。`EgsSearchQuery.Tokens` で語に分ける。`NeedsAction` は `every` から選ぶ。並び順は変えない。
- [ ] **Step 5: 通ることを確かめる**
- [ ] **Step 6: コミット** — `一覧の検索・絞り込み・件数の規則を作る`

---

### Task 5: 検索欄と絞り込みのボタン

**Files:**
- Create: `Views/MainWindow.Filter.cs`
- Modify: `Views/MainWindow.xaml:18-66`（上の段）、`:90`（列）、`Views/MainWindow.xaml.cs`（`Reload`）、`Views/MainWindow.Settings.cs`、`Views/MainWindow.Host.cs`、`Views/MainWindow.Grid.cs`（`Ctrl＋F`）、`Views/MainWindow.Input.cs`

**Interfaces:**
- Consumes: Task 4 の `ListQuery`、Task 3 の `DetailDirty`・`_suppressSelection`
- Produces: `ListFilter _filter`、`IReadOnlyList<Game> _allGames`、`void ApplyListQuery()`（DB を読まずに絞り込み直す）、`void ClearListQuery()`（検索と絞り込みを解除）

- [ ] **Step 1: `Reload()` を分ける** — DB の読み込み（`_allGames`）と `ApplyListQuery()`（`ListQuery.Apply`、並び替え、選択の戻し、件数の更新、0件の表示）に分ける。`FilterBox` をなくし、`ShowGameInList` は `ClearListQuery()` を使う。
- [ ] **Step 2: 1段目を作る** — 左に「▶ 起動」（`AccentButtonStyle`）と検索欄 `SearchBox`（幅 160〜320）、残りを `ToolItems` に入れる。はみ出しの計算は `ToolItems` だけを対象にし、「▼」のメニューから `FilterPanel` と `preset` の分岐を外す。
- [ ] **Step 3: 2段目を作る** — `WrapPanel` に、`RadioButton`（見た目はボタン）6つ「すべて 128」の形、「その他 ▼」（設計書の5つ。選んでいる間は「発売前 3 ▼」の形で選択中の見た目）、並び替え、設定1〜3。
- [ ] **Step 4: 検索の動き** — 止まって 0.2 秒後に `ApplyListQuery()`。Enter ですぐに反映（次の欄へは移らない）。Esc で空にする。`Ctrl＋F` は一覧タブのときだけ。変換中は待つ（`TextCompositionManager` の開始・更新・確定を受ける。変換を取り消したときも待ちを解く）。
- [ ] **Step 5: 「理由」列と0件の表示** — 「理由」列は XAML の先頭に置き、`CanUserReorder="False"`、「要対応」のときだけ表示する。`EnsureColumnSettings`・`ApplyColumnLayout`・`SaveColumnOrderFromGrid` は、この列を除いて扱う（いつも `DisplayIndex` 0）。0件のときは「見つかりません」と「検索と絞り込みを解除」を出す。
- [ ] **Step 6: 確認用フォルダで確かめる** — 設計書の 4、Review Focus の 5、幅 640 での折り返し、レポートの作品名から検索で隠れた作品を開けること。
- [ ] **Step 7: テストとビルドのあと、コミット** — `一覧に検索欄と、件数つきの絞り込みを付ける`

---

### Task 6: 色

**Files:**
- Create: `Views/AppColors.xaml`
- Modify: `App.xaml`、`App.xaml.cs`（`ApplyTheme`）、`Views/MainWindow.xaml`、`Views/MainWindow.xaml.cs:135-172`

**Interfaces:**
- Produces（`AppColors.xaml` のブラシ）：`NeedsSetupBorder` `#E0A000`／`NeedsSetupFill` `#33E0A000`、`AlertBorder` `#E5534B`／`AlertFill` `#33E5534B`、`UnreleasedRow` `#2AF2A33A`、`BeforePurchaseRow` `#2A4A8FE2`、`PanelLine` `#40808080`、`PanelHeader` `#18808080`、`DropZoneBorder` `#904A90E2`、`DropZoneFill` `#264A90E2`。アイコンの字体 `IconFont` = `Segoe Fluent Icons, Segoe MDL2 Assets`

- [ ] **Step 1: 強調色を上書きする** — `Application.Resources` の `SystemColors.AccentColorKey` と `AccentColorLight1Key`〜`Light3Key` を `#4C8DFF`、`AccentColorDark1Key`〜`Dark3Key` を `#1F5FD0` にする。テーマを切り替えても残ること。塗りの上の文字は、ダーク（黒の文字）で比 約6.6、ライト（白の文字）で約5.8 なので変えない。
- [ ] **Step 2: 使えない状態の表を白くしない** — `ApplyTheme` のボタンと同じやり方で `DataGrid` の共通のスタイルを作り、`IsEnabled=False` で背景を透明にする。テンプレート側の指定が勝って効かないときは、`TargetGrid` を `Border` で包み、使えない間は表の代わりに薄く表示する。
- [ ] **Step 3: 一覧画面の直接書いた色を `AppColors.xaml` に移す** — 発売前・購入前の行は、濃さを半分（`0x55` → `0x2A`）にする。
- [ ] **Step 4: 確かめる** — 設計書の 7・8・9。ダークとライトで、一覧・レポート・詳細設定・投稿設定を見る。
- [ ] **Step 5: テストとビルドのあと、コミット** — `強調色を青にそろえ、一覧画面の色を1か所にまとめる`

---

### Task 7: 一覧の表

**Files:**
- Modify: `Views/MainWindow.xaml:79-205`、`Views/MainWindow.Grid.cs`（`RestoreColumnWidths`）、`Services/EgsConfig.cs`
- Test: `tests/NovelKeeper.Tests/PushEngineTests.cs`（`ConfigCompatibilityTests`）

**Interfaces:**
- Consumes: Task 4 の `NeedsLaunchSetup`・`ShowsLaunchName`、Task 6 のブラシ
- Produces: `public int EgsConfig.ListLayoutVersion { get; set; }`（初期 0）、`internal bool EgsConfig.MigrateListLayout()`（変えたら true）

- [ ] **Step 1: テストを書く** — `ListLayout_DropsLaunchColumnWidth_Once`：`{ "ColumnWidths": { "起動設定": 180, "タイトル": 460 } }` を読み、1回目は true で「起動設定」だけ消え、`ListLayoutVersion` は 1。幅を 150 にして2回目は false で 150 のまま。
- [ ] **Step 2: 失敗を確かめ、作り、通ることを確かめる** — `--filter ListLayout_DropsLaunchColumnWidth_Once`。`RestoreColumnWidths` の最初に呼び、true なら保存する。
- [ ] **Step 3: 起動設定の列を作り直す** — 幅 110。設定済みは「▶」（`ShowsLaunchName` のときは横に `LaunchText`、`RunsAsAdmin` のときは盾のアイコン）。`NeedsLaunchSetup` は黄色の枠で「＋ 設定」、ほかの未設定は薄い「＋ 設定」。▼ と、管理者・通常・未設定のツールチップは今のまま。設定済みのツールチップには起動ファイルの名前も出す。
- [ ] **Step 4: 横スクロールバーを1本にする** — `GameGrid` の `HorizontalScrollBarVisibility` を `Hidden` にする。
- [ ] **Step 5: 確かめる** — 設計書の 5、下のスライダーと Shift＋ホイール、表示倍率 60%・200%。
- [ ] **Step 6: テストとビルドのあと、コミット** — `一覧の起動設定の列を小さくし、横のスクロールバーを1本にする`

---

### Task 8: 詳細欄

**Files:**
- Modify: `Views/MainWindow.xaml:213-422`、`Views/MainWindow.xaml.cs`（`ShowDetail`）、`Views/MainWindow.Review.cs`（`InitReviewBoxes`・`BeginEgsWork`・`EndEgsWork`・`ShowImage`）、`Views/MainWindow.Priority.cs`、`Views/MainWindow.Input.cs`、`Views/MainWindow.DetailEdit.cs`

**Interfaces:**
- Consumes: Task 3 の `DetailDirty`・`MarkDetailEdited`、Task 6 のブラシ
- Produces: `void UpdateDetailEnabled()`（作品の有無と `_detailLocked` から、入力欄・★優先・「保存」「反映する」をまとめて切り替える）、`void UpdateUnsavedMark()`

- [ ] **Step 1: 3つに分ける** — 上に固定の見出し（今のドラッグ用の見出し＋作品名・▶ 起動・★優先）、中はスクロール、下に固定の帯（「未反映の変更を破棄」、「保存時に批評空間へ反映する」、「未保存の変更があります」、「保存」）。
- [ ] **Step 2: 中の順番を変える** — 画像・ブランド・発売日・中央値・計測時間 → 記録 → 3つの開閉欄 → 起動ファイル設定（`Tag="targets"` の開閉欄）→ その他の操作（`Tag="others"` の開閉欄。初期は閉じる）。`WrapPanel` の横並びは残す。起動設定がない作品で自動で開くときは、`ExpandedSections` に書かない。
- [ ] **Step 3: 作品を選んでいないとき** — 中と帯と見出しの操作を隠し、「作品を選んでください」だけを出す。
- [ ] **Step 4: 編集の禁止をまとめる** — `DetailPanel.IsEnabled` を直接変えている所を `UpdateDetailEnabled()` にする。Enter での保存も、使えない間は働かないこと。
- [ ] **Step 5: 絵文字を線のアイコンに替える** — 一覧タブの中だけ。文字も付ける。
- [ ] **Step 6: 確かめる** — 設計書の 6・7。右・下・別ウィンドウで、保存・起動・ドラッグでの移動・画像のドロップ・起動ファイルのドロップと編集。同期中の表示は、`_detailLocked` を立てた状態をデバッガーか一時的なコードで作って見る（批評空間へは通信しない。一時的なコードは残さない）。
- [ ] **Step 7: テストとビルドのあと、コミット** — `詳細欄を、よく使う順に並べ直し、保存をいつも見える所に置く`

---

### Task 9: 文書と最後の確認

**Files:**
- Modify: `README.md`、`docs/使い方.txt`、`docs/開発者向け.md`、`Views/MainWindow.xaml.cs`（`ShowWelcome` の④）

- [ ] **Step 1: 利用者向け** — README の 63・64・74・87 行目のあたりと、`使い方.txt` の 69〜78・123 行目のあたり（「緑色」「⬇ ここにドロップ」「表示」）を直し、検索（`Ctrl＋F`、表記ゆれ、読みがなでは探せないこと）、件数、要対応、未保存の確認、終了のときの保存は次の同期で反映することを書く。
- [ ] **Step 2: 開発者向け** — 足したファイル、テストの表、`NOVELKEEPER_DEV_DATA` の使い方を書く。
- [ ] **Step 3: 全体を確かめる** — `dotnet test tests/NovelKeeper.Tests` と `dotnet build NovelKeeper.csproj -c Release`（警告 0）。設計書「アプリで確かめること」の 1〜10 を通しで見て、結果を記録する。`git diff` で、使わなくなった `FilterBox`・`FilterPanel`・`_detailDirty` が残っていないことも見る。
- [ ] **Step 4: 改行を確かめてコミット** — `git ls-files --eol` で `使い方.txt` が CRLF、ほかが LF。`一覧画面の変更に合わせて、説明書を直す`
- [ ] **Step 5: 片付け** — 確認用フォルダを消す。ユーザーに、実機で見てほしい項目を伝える。版は作らない。
