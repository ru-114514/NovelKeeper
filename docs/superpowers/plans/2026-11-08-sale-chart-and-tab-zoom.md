# セール情報のグラフ（時間の目盛り・拡大表示）とタブごとの拡大縮小 実装計画

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** セール情報のグラフを時間の目盛り・幅に合わせた表示・拡大ウィンドウにし、すべてのタブで Ctrl＋ホイールの拡大縮小（タブごとに倍率を覚える）を使えるようにする。

**Architecture:** 位置の計算（`Services/SaleChartLayout.cs`）と倍率の規則（`Services/TabZoomRules.cs`）を画面から分けてテストする。グラフは Canvas に、大きさが変わるたびに描き直す。拡大縮小はメイン画面の `MainTabs` の `PreviewMouseWheel` でまとめて受ける。

**Tech Stack:** C# / WPF / .NET 10、xUnit。ライブラリは足さない。

**Spec:** `docs/superpowers/specs/2026-11-08-sale-chart-and-tab-zoom-design.md`（前の設計 `2026-11-08-sale-info-design.md` も有効）

## Global Constraints

- 月の見出し：1か月あたり 28 px 以上で毎月、10 px 以上で 1・4・7・10 月、それ未満は出さない。
- 棒の幅：開始〜終了の長さ、最低 3 px。描く順は金額の高い順。棒の不透明度 0.85。
- 「最安」「最高」は同じ年（開始日の年）・同じ印で1つだけ。最安＝最高のときは「最安」。
- 軸：2ストア合わせた、予定を除く行の最古の開始日の年の 1/1 〜 max(今日, 最も遅い終了日（空なら開始日）)。2つのグラフは同じ範囲。
- 拡大ウィンドウ：1200×760（画面の作業領域より大きければ収める）、タイトル「セール情報のグラフ：作品名」、2つのグラフを上下に。倍率は覚えない。新しい検索・取得の失敗で閉じる。別の作品を選んだら中身を変える。
- 倍率：60〜200%、10% きざみ、`MidpointRounding.AwayFromZero` で小数1桁。NaN・無限大は 100%。100% のタブは設定の表に書かない。
- 一覧タブと、投稿設定タブのプレビュー（`PostScroll`）の上の Ctrl＋ホイールは今の処理のまま。
- 色・文言・コミットの書き方・改行は前の計画の Global Constraints のまま（`docs/superpowers/plans/2026-11-08-sale-info.md`）。

## Review Focus

1. **投稿設定タブを拡大縮小したあとの jpg 書き出し** → 幅 1920 px・見た目が変わらない（アプリで確かめてもらう項目に入れる）。
2. **設定ファイルの `TabZoom` が null・範囲外・NaN** → 落ちずに 100% か範囲内で使う（Task 3 のテスト）。
3. **セールが1件だけ・終了日が空・期間0日** → 棒は最低 3 px、軸の幅が0にならない（Task 1 のテスト）。
4. **グラフの幅が 0（タブを開く前）** → 描かずに落ちない（Task 2 で `ActualWidth <= 0` なら描かない）。
5. **レポートタブを拡大縮小したとき、別ウィンドウ（フロート）の欄** → 影響しない（確認項目に入れる）。

---

### Task 1: グラフの位置の計算

**Files:**
- Create: `Services/SaleChartLayout.cs`
- Test: `tests/NovelKeeper.Tests/SaleChartLayoutTests.cs`

**Interfaces:**
- Consumes: `SaleRow`・`SalePhase`・`SaleStore`（`Services/SaleStats.cs`）
- Produces:
  - `public enum MonthLabelMode { EveryMonth, Quarterly, None }`
  - `public record ChartBar(SaleRow Row, double X, double Width, bool Strong, string? Label)`（`Label` は "最安" / "最高" / null）
  - `public record ChartPoint(double X, int Discount)`
  - `public static class SaleChartLayout`：
    - `(DateTime Start, DateTime End)? Range(IReadOnlyList<SaleRow> rows, DateTime now)` — 予定を除く行がなければ null
    - `double ToX(DateTime d, DateTime start, DateTime end, double left, double width)`
    - `double PixelsPerMonth(DateTime start, DateTime end, double width)`（1か月＝30.44日）
    - `MonthLabelMode MonthLabels(double pixelsPerMonth)`
    - `List<ChartBar> Bars(IReadOnlyList<SaleRow> rows, SaleStore store, DateTime start, DateTime end, double left, double width)` — そのストアの、予定を除き金額の読めた行。金額の高い順
    - `List<ChartBar> Unpriced(...)`（同じ引数）— 金額の読めない行（Strong=false, Label=null）、時間の順
    - `List<ChartPoint> Points(...)`（同じ引数）— 割引率の読めた行、まん中の日付の順。X はまん中の日付
    - `DateTime EndOf(SaleRow r)` — 終了日、空なら開始日

- [ ] **Step 1: テストを書く**（「今」＝2026-11-08 12:00 で固定。行は `SaleStats.Classify` で作る）
  - `Range_StartsJan1OfFirstYear_EndsAtLaterOfTodayAndLastEnd`：2019-07-26〜08-09 と 2027-01-01〜（予定）→ (2019-01-01, 2026-11-08 12:00)。終了日が 2026-12-31 の開催中があれば End は 2026-12-31。
  - `Range_NoHeldRows_IsNull`：空・予定だけ → null。
  - `ToX_MapsLinearly`：start=2020-01-01, end=2021-01-01, left=50, width=366 → 2020-01-01 は 50、2021-01-01 は 416、2020-07-02 は 50+183。
  - `MonthLabels_Thresholds`：28→EveryMonth、27.9→Quarterly、10→Quarterly、9.9→None。
  - `Bars_WidthIsDuration_MinimumThreePixels`：1日だけのセール・終了日が空のセールの Width が 3。10日のセールが 1日=2px の目盛りで Width 20。
  - `Bars_SortedByPriceDescending_AndOnlyThatStore`
  - `Bars_LabelsMinAndMax_OncePerYear`：同じ年に最安が2回 → Label は最初の1本だけ "最安"、別の年の最安には再び "最安"。最安＝最高 → すべて Strong、Label "最安"（年に1つ）。
  - `Unpriced_AreSalesWithoutPrice`：「10本で10,000円」の行が入り、金額のある行は入らない。
  - `Points_UseMidDate_InTimeOrder_SkipUnread`

- [ ] **Step 2: 落ちることを確かめる** — `dotnet test tests/NovelKeeper.Tests --filter SaleChartLayoutTests` → コンパイルエラー。
- [ ] **Step 3: 書く**（Strong と Label は、そのストアの `SaleStats.PriceRange(rows, store)` の最安・最高で決める。Label の「年に1つ」は時間の順に見て決め、そのあとで金額の高い順に並べ替える）
- [ ] **Step 4: 通ることを確かめる** — 同じコマンドで PASS、全体 `dotnet test tests/NovelKeeper.Tests` も PASS。
- [ ] **Step 5: コミット**「セール情報のグラフを時間の目盛りで描くための位置の計算を足す」

---

### Task 2: グラフを描き直す（時間の目盛り・幅に合わせる・拡大ウィンドウ）

**Files:**
- Modify: `Views/SaleTabView.Chart.cs`（全体を書き直す）
- Create: `Views/SaleChartWindow.cs`（コードだけの Window）
- Modify: `Views/SaleTabView.xaml`（グラフの見出しの行に「拡大」ボタン）、`Views/SaleTabView.xaml.cs`（描き直し・ウィンドウの開閉）

**Interfaces:**
- Consumes: Task 1 のすべて
- Produces:
  - `internal static FrameworkElement SaleTabView.BuildChartHost(SaleStore store, Func<IReadOnlyList<SaleRow>> rows, Func<DateTime> now, double plotHeight)` — 見出し＋Canvas を持つ部品。`SizeChanged` で自分の幅に合わせて描き直す。`plotHeight` が `double.NaN` なら、置かれた場所の高さに合わせる（拡大ウィンドウ用）
  - `internal sealed class SaleChartWindow : Window`：`SaleChartWindow(Window owner, string title, IReadOnlyList<SaleRow> rows, DateTime now)`、`void Show(string title, IReadOnlyList<SaleRow> rows, DateTime now)`（中身を替える）

- [ ] **Step 1: 描画を書く**
  - 左の余白 58・右 40・上 22（年の見出し）・下 18（月の見出し）。年の線は濃い（不透明度 0.6）・月の線は薄い（0.18）。年の見出し「2019年」は線の右上。
  - 棒（`SaleBarBrush` / `SaleBarStrongBrush`、不透明度 0.85）→ 金額の読めない枠（点線・`SaleLineBrush`）→ 折れ線と点 → 「最安」「最高」の文字の順に重ねる。ToolTip は前と同じ文。
  - 範囲は2ストア合わせた `Range`。null なら「記録なし」。`ActualWidth <= 0` なら描かない。
  - 横スクロールの ScrollViewer と `ChartScroller_PreviewMouseWheel` はなくす。
- [ ] **Step 2: 拡大ウィンドウ** — 2つのグラフを上下に（高さを半分ずつ）。Ctrl＋ホイールでウィンドウの中身を 60〜200% に拡大縮小（`TabZoomRules.Step`、覚えない）、Ctrl＋0 で 100%。`Owner` はメイン画面。
- [ ] **Step 3: タブとのつなぎ** — 「拡大」でウィンドウを開く（開いていれば前に出す）。作品を表示したら、開いているウィンドウの中身も替える。新しい検索を始めたとき・`ShowError` のときはウィンドウを閉じる。
- [ ] **Step 4: ビルドとテスト** — `dotnet build NovelKeeper.csproj` 警告0、`dotnet test tests/NovelKeeper.Tests` PASS。
- [ ] **Step 5: コミット**「セール情報のグラフを時間の目盛りにし、幅に合わせて描き、拡大して見られるようにする」

---

### Task 3: タブごとの倍率の規則と設定

**Files:**
- Create: `Services/TabZoomRules.cs`
- Modify: `Services/EgsConfig.cs`（`ListZoom` の近くに `public Dictionary<string, double>? TabZoom { get; set; } = new();`）
- Test: `tests/NovelKeeper.Tests/TabZoomRulesTests.cs`、`tests/NovelKeeper.Tests/PushEngineTests.cs` の `ConfigCompatibilityTests`、`tests/NovelKeeper.Tests/DataBackupTests.cs` の `safe`

**Interfaces:**
- Produces: `public static class TabZoomRules`：`const double Min = 0.6, Max = 2.0`、`double Normalize(double zoom)`、`double Step(double current, int wheelDelta)`（正なら +0.1、負なら −0.1、Normalize 済み）、`double Get(IReadOnlyDictionary<string, double>? map, string tab)`、`void Set(Dictionary<string, double> map, string tab, double zoom)`（1.0 なら消す）

- [ ] **Step 1: テストを書く**
  - `Normalize_ClampsRoundsAndRejectsNaN`：0.1→0.6、5→2.0、1.26→1.3、1.25→1.3、NaN→1.0、+∞→1.0
  - `Step_MovesByTenPercent_WithinRange`：1.0,+120→1.1、1.0,−120→0.9、2.0,+120→2.0、0.6,−120→0.6
  - `Get_DefaultsToOne_AndNormalizesStoredValues`：null の表・ない名前→1.0、9.9 が入っていれば 2.0
  - `Set_RemovesEntryAtHundredPercent`
  - `ConfigCompatibilityTests` に `OldConfigWithoutTabZoom_IsAllHundredPercent`：`{}` と `{"TabZoom": null}` を読んで `TabZoomRules.Get(cfg.TabZoom, "SaleTab")` が 1.0
  - `DataBackupTests` の `safe` に `"TabZoom"` を足す（足す前に、そのテストが落ちることを確かめる）
- [ ] **Step 2: 落ちることを確かめる** — `dotnet test tests/NovelKeeper.Tests --filter "TabZoomRulesTests|ConfigCompatibilityTests|DataBackupTests"`
- [ ] **Step 3: 書く**
- [ ] **Step 4: 通ることを確かめる**（全体も）
- [ ] **Step 5: コミット**「タブごとの表示倍率の規則と、設定の項目を足す」

---

### Task 4: すべてのタブで Ctrl＋ホイール

**Files:**
- Create: `Views/MainWindow.TabZoom.cs`
- Modify: `Views/MainWindow.xaml.cs`（起動時に `InitTabZoom()`）、`Views/MainWindow.Grid.cs:136-143`（Ctrl＋0）、`Views/PostTabView.xaml.cs`（`internal bool IsMouseOverPreview => PostScroll.IsMouseOver;` と `internal void ResetPreviewZoom()`：`_postFit = false; SetPostZoom(1);`）

**Interfaces:**
- Consumes: Task 3 の `TabZoomRules`・`EgsConfig.TabZoom`
- Produces: `private void InitTabZoom()`、`private void ApplyTabZoom(TabItem tab)`、`private void ResetCurrentTabZoom()`

- [ ] **Step 1: 書く**
  - 起動時、名前のある `TabItem` すべてに保存した倍率を当てる（`((FrameworkElement)tab.Content).LayoutTransform`。1.0 なら `Transform.Identity`）。
  - `MainTabs.PreviewMouseWheel`：Ctrl なしなら何もしない。いまのタブが一覧（名前なし）なら何もしない。投稿設定タブで `PostView.IsMouseOverPreview` なら何もしない。それ以外は `Step` → `Set` → `_cfg.Save()` → 当てる → ステータス欄「{タブの見出し}の表示倍率：120%（Ctrl＋0 で 100% に戻す）」、`e.Handled = true`。
  - Ctrl＋0（`MainWindow_PreviewKeyDown`）：一覧タブなら `SetListZoom(1.0)`、投稿設定タブでプレビューの上なら `PostView.ResetPreviewZoom()`、それ以外は `ResetCurrentTabZoom()`。
- [ ] **Step 2: ビルドとテスト** — 警告0・全体 PASS。
- [ ] **Step 3: 文書** — README（各タブ・できることの「見やすく調整」）、`docs/使い方.txt`（拡大・縮小の行、セールを調べるの行。CRLF のまま）、`docs/開発者向け.md`（構成：`SaleChartLayout.cs`・`TabZoomRules.cs`・`SaleChartWindow.cs`・`MainWindow.TabZoom.cs`、テストの表：`SaleChartLayoutTests`・`TabZoomRulesTests`）。
- [ ] **Step 4: ユーザーに確かめてもらう項目を挙げる**
  1. セール情報のグラフに年・月の線と見出しがあり、棒が開催した日の位置・期間の幅で立つ
  2. ウィンドウの幅を変えると、グラフも伸び縮みする（横スクロールはない）
  3. 「拡大」で別ウィンドウが開き、大きさを変えると描き直す。別の作品を選ぶと中身が変わり、新しく検索すると閉じる
  4. どのタブでも Ctrl＋ホイールで拡大縮小でき、タブを切り替えて戻っても倍率が残る。アプリを開き直しても残る
  5. 一覧の表・投稿設定のプレビューの上では今までどおり。Ctrl＋0 で戻る
  6. 投稿設定タブを拡大したまま jpg を書き出しても、画像の大きさ・見た目が変わらない
  7. レポートタブを拡大縮小しても、別ウィンドウに出した欄は変わらず、崩れない
- [ ] **Step 5: コミット**「すべてのタブで Ctrl＋ホイールの拡大縮小を使えるようにする」
