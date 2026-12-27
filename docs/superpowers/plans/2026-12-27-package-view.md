# 一覧の「パッケージ」表示 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 一覧を、表と切り替えて、パッケージの絵と名前で眺められるようにする。

**Architecture:** 選んでいる作品・中身・並び順は、これまでどおり `GameGrid` が持つ。同じ `ItemsSource` を見る `PackageView`（ListBox と、見えている分だけを作る自作の `CardPanel`）が、それを映す。計算・取得の進め方は `Services/` に置いてテストする。

**Tech Stack:** WPF / .NET 10、xUnit。部品は足さない。

**Spec:** `docs/superpowers/specs/2026-12-27-package-view-design.md`

## Global Constraints

- 作業は main で直接行う。push・版作りはしない。
- 批評空間への通信は1件ずつ、1秒以上あける（`EgsClient` の仕組みを通す）。画像の置き場所へも、まとめ取得では1件ずつ、1秒以上あける。
- 利用者が押していないのに、まとめて取りに行かない。カードを出しただけでは通信しない。
- 画像の取得先は `GameImageService.AllowedDomains` だけ。
- 握りつぶす例外も `Log.Warn` で残す。色は `Views/AppColors.xaml` に置く。
- コメント・コミット文は日本語。改行は LF（`docs/使い方.txt` だけ CRLF）。
- テストと確認は、本物の `%AppData%\NovelKeeper` に書かない。

## Review Focus

1. **書きかけのまま別のカードを押して「戻る」** → 青い枠・詳細欄・表の選択が、どれも元の作品に戻る（Task 3 の確認）。
2. **まとめ取得の途中で回線が切れる** → 「画像なし」と記録されず、3回続いたら止まる（Task 1・6 のテスト）。
3. **取得中に、詳細欄で同じ作品を開く／画像の設定をオフにする／アプリを終える** → 二重に取らず、止まり、書きかけのファイルが残らない（Task 6）。
4. **検索で0本 → 解除、並び替え、ゲームの開始での読み直し** → 空白のカードや前の作品の絵が残らない（Task 3・4 の確認）。
5. **幅がカード1枚に足りない・表示倍率200%** → 1列で出て、落ちない（Task 2 のテスト、Task 4 の確認）。

---

### Task 1: 画像の「ない」と「失敗」を分ける

**Files:** Modify `Services/GameImageService.cs`、`Services/EgsClient.cs:342`。Test: `tests/NovelKeeper.Tests/GameImageServiceTests.cs`（新規）

**Interfaces — Produces:**
- `enum ImageFetch { Found, Missing, Failed }`
- `Task<Dictionary<int, List<string>>> EgsClient.GetImageCandidatesAsync(IReadOnlyCollection<int> egsIds)`（1件版は、これを呼ぶ）
- `Task<ImageFetch> GameImageService.FetchAsync(int egsId, IReadOnlyList<string>? urls, bool spaced, CancellationToken token)`（`urls` が null なら自分で聞く。`GetAsync` もこれを使う）
- `static event Action<int>? GameImageService.ImageChanged`（0 はすべて）。保存・差し替え・取りやめ・取り直しで知らせる
- テスト用：`internal GameImageService(EgsClient, HttpMessageHandler, string dir, TimeSpan gap)`

- [ ] **Step 1: 失敗するテスト** — まとめて聞いた結果が1件ずつの結果と同じで、応答にない ID は空の一覧。404・仮の画像・画像でない応答 → `Missing` で `.none` ができる。503・429・例外・時間切れ → `Failed` で `.none` ができない。1つ目の候補が失敗し2つ目が見つかる → `Found`。1つ目が失敗、2つ目が404 → `Failed`。`spaced` で候補ごとに間があく。
- [ ] **Step 2: 失敗を見る** → **Step 3: 作る**（保存は `.tmp` に書いてから置き換える） → **Step 4: 全テスト成功**
- [ ] **Step 5: コミット** `画像が「ない」のか「取得に失敗した」のかを分ける`

### Task 2: カードの並べ方と設定の規則

**Files:** Create `Services/PackageLayout.cs`、`Services/SizedCache.cs`。Modify `Services/EgsConfig.cs`。Test: `PackageLayoutTests.cs`、`SizedCacheTests.cs`、`PushEngineTests.cs`（`ConfigCompatibilityTests`）

**Interfaces — Produces:**
- `PackageLayout`：`MinWidth=100, MaxWidth=260, DefaultWidth=150`、`NormalizeWidth(double)`、`StepWidth(double, int wheelDelta)`（10 ずつ）、`CardHeight(double width)`（絵の高さ 1.5 倍＋下の文字 48）、`readonly record struct Shape(int Columns, int Rows, double Pitch, double RowHeight, double Left)`、`Shape Arrange(double viewWidth, double cardWidth, int count)`、`(int First, int Last) Visible(Shape, double offset, double viewHeight, int count)`（前後1行を足す。0本は `(0,-1)`）、`int Move(int index, int count, int columns, int pageRows, CardMove move)`、`enum CardMove { Left, Right, Up, Down, Home, End, PageUp, PageDown }`
- `SizedCache<TKey, TValue>(long limit)`：`TryGet`、`Put(key, value, size)`、`Remove(Func<TKey,bool>)`、`Clear`。合計が上限を超えたら、使っていない順に手放す
- `EgsConfig.PackageView`（bool、初期 false）、`EgsConfig.PackageCardWidth`（double、初期 150）

- [ ] **Step 1: 失敗するテスト** — 列の数は `max(1, ⌊(幅−すき間)/(カード＋すき間)⌋)`。0本・1列・端数の行。見える範囲。上下の移動は、行き先がなければ動かない（最後の行が短いときの下は、最後の作品へ）。幅の範囲外・NaN。上限を超えたときに古いものから消える。項目のない古い設定が初期値で読める。
- [ ] **Step 2〜4: 失敗 → 作る → 成功** → **Step 5: コミット** `パッケージ表示の、並べ方と設定の規則を作る`

### Task 3: 切り替えと選択

**Files:** Create `Views/CardPanel.cs`、`Views/PackageView.xaml(.cs)`、`Views/MainWindow.Package.cs`。Modify `Views/MainWindow.xaml`、`Views/MainWindow.Filter.cs`、`Views/MainWindow.Grid.cs`、`Views/MainWindow.xaml.cs`、`Views/MainWindow.Host.cs:68`

**Interfaces — Produces:** `PackageView`：`void SetItems(IEnumerable?)`、`void ShowSelected(Game?)`、`void ScrollTo(Game)`、`double CardWidth`、`bool ShowReason`、`event Action<Game>? Picked, LaunchRequested`、`event Action<int>? WheelZoom`。`MainWindow`：`void SetPackageView(bool on)`、`void ScrollToSelected()`

- [ ] **Step 1:** `CardPanel`（`VirtualizingPanel` ＋ `IScrollInfo`）。見えている範囲だけ部品を作り、外れたものは使い回す。
- [ ] **Step 2:** カードを押すと `GameGrid.SelectedItem` を変え、あとは今の `GameGrid_SelectionChanged` に任せる。表の選択が変わるたびに、カードの選択を合わせる（`_suppressSelection` の間も）。
- [ ] **Step 3:** 上の段に「表」「パッケージ」、大きさのつまみ。矢印・Home・End・PageUp/Down、`Ctrl＋ホイール`、`Ctrl＋0`。
- [ ] **Step 4: 開発版で確認** — Review Focus 1・4・5。未保存の「保存・破棄・戻る」。切り替えて選択と検索が残る。
- [ ] **Step 5: コミット** `一覧を、表とパッケージ表示で切り替えられるようにする`

### Task 4: 画像と見た目

**Files:** Create `Views/CardCover.cs`、`Views/CardImages.cs`。Modify `Views/PackageView.xaml`、`Views/AppColors.xaml`、`Models/Game.cs`（`CardSubText`）、`Views/MainWindow.Review.cs`（`ClearImages` の知らせ）

- [ ] **Step 1:** `CardImages`：別の処理で2件ずつ読む。画面から外れたら取りやめる。`SizedCache` で合計 128MB まで。`GameImageService.ImageChanged` で該当の作品を捨てて、出ているカードに読み直させる。
- [ ] **Step 2:** `CardCover`：小さく読んだ絵を引き伸ばして敷き、その上に全体を収めて描く。絵がなければ作品名。
- [ ] **Step 3:** 浮き上がり、状態・得点・起動ボタンの帯、発売前・購入前の札、青い枠、「要対応」の理由。
- [ ] **Step 4: 開発版で確認** — ダークとライト、縦長・横長・画像なし、端まで一気のスクロール、メモリ。
- [ ] **Step 5: コミット** `パッケージ表示に、作品の画像を出す`

### Task 5: 起動・右クリック・ドロップ

**Files:** Modify `Views/MainWindow.Package.cs`、`Views/MainWindow.Targets.cs`、`Views/MainWindow.Settings.cs`、`Views/MainWindow.Review.cs`

- [ ] **Step 1:** 表と共通の処理を分ける：`AddLaunchMenuItems(ContextMenu, Game)`、`DropTargets(Game, string[])`、`ApplyCustomImage(Game, string)`。
- [ ] **Step 2:** 起動ボタンは `TrySelectGame` のあと `Launch()`。未設定なら詳細欄を出して `ExpTargets` を開く。
- [ ] **Step 3:** ドロップの先頭が jpg/jpeg/png/gif/webp なら画像の差し替え、ほかは起動設定。`RefreshTargets` の最後に `UpdateFilterButtons()`。
- [ ] **Step 4: 開発版で確認** → **Step 5: コミット** `パッケージ表示から、起動・起動設定・画像の差し替えをできるようにする`

### Task 6: 足りない画像のまとめ取得

**Files:** Create `Services/ImageBulkFetch.cs`。Modify `Services/GameImageService.cs`、`Views/MainWindow.Package.cs`、`Views/MainWindow.xaml`。Test: `ImageBulkFetchTests.cs`

**Interfaces — Produces:**
- `static List<int> ImageBulkFetch.Targets(IReadOnlyList<Game> every, bool showBeforePurchase, IReadOnlySet<int> settled)`
- `static IReadOnlySet<int> GameImageService.Settled()`（保存済み・差し替え済み・14日以内の「画像なし」）
- `static Task<BulkResult> ImageBulkFetch.RunAsync(IReadOnlyList<int> ids, Func<IReadOnlyList<int>, Task<Dictionary<int, List<string>>>> lookup, Func<int, IReadOnlyList<string>, CancellationToken, Task<ImageFetch>> fetch, Action<int> progress, CancellationToken token)`
- `record BulkResult(int Found, int Missing, int Failed, BulkEnd End)`、`enum BulkEnd { Done, Canceled, TooManyErrors }`

- [ ] **Step 1: 失敗するテスト** — 対象の選び方（紐づきなし・重複・購入前の設定）。220件なら3回だけ聞く。やめると次を取らない。失敗3回で止まり、間に成功が入れば数え直す。場所を聞くのに失敗したら止まる。
- [ ] **Step 2〜4: 失敗 → 作る → 成功**
- [ ] **Step 5:** ボタン・確認・進み具合・「やめる」・終わりの知らせ。同期中は始めない。画像の設定がオフになったときと終了で止める。
- [ ] **Step 6: 開発版で確認** — 実際のサイトは数本だけ。 → **コミット** `足りない作品の画像を、まとめて取得できるようにする`

### Task 7: 文書と全体の確認

- [ ] **Step 1:** `README.md`、`docs/使い方.txt`、`docs/開発者向け.md`。
- [ ] **Step 2:** 全テスト、Release ビルド（警告0）、改行、設計書「アプリで確かめること」1〜7。
- [ ] **Step 3: コミット** `パッケージ表示の説明を足す`
