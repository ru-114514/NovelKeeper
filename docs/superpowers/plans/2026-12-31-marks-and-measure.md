# ♡・★の印と測定の切り替え Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** 印と測定の切り替えの試作に、時間のリセットと足りないテスト・説明を加えて仕上げる。

**Architecture:** 消す記録の選び方は `Services/PlayTimeReset.cs`、消す処理は `Database.ResetSessions`（1回で確定）、確認は `PlayTimeResetWindow`。画面は、範囲と「未プレイに戻す」を返すだけにする。

**Tech Stack:** WPF / .NET 10、xUnit。部品は足さない。

**Spec:** `docs/superpowers/specs/2026-12-31-marks-and-measure-design.md`

## Global Constraints

- 印と測定は批評空間へ送らない。「総プレイ時間」の欄は変えない。
- テストは一時フォルダを使い、本物の `%AppData%\NovelKeeper` に書かない。
- コメント・文書はやさしい日本語。`docs/使い方.txt` だけ CRLF。

## Review Focus

1. **確認の画面を開いている間にゲームが始まる** → 実行の直前にもう一度確かめ、計測中なら消さない（Task 2）。
2. **確認の画面を開いたあとに増えた記録** → 見せていない記録は消さない（Task 1：ID で消すテスト）。
3. **クリア日の夜から翌日にかけて遊んだ記録** → 始まりがクリア日なら残す（Task 1）。
4. **測定オフの未プレイ作品** → ふつうの未プレイ・積みゲーとして数える（`MeasureTests`）。
5. **控えを作れない** → 何も消さない（Task 1）。

### Task 1: リセットの決まりと DB の処理

**Files:** Create `Services/PlayTimeReset.cs`、`tests/NovelKeeper.Tests/PlayTimeResetTests.cs` ／ Modify `Data/Database.cs`、`tests/NovelKeeper.Tests/DatabaseTests.cs`

**Interfaces (Produces):**
- `enum ResetRange { AfterClear, All }`
- `record ResetPlan(IReadOnlyList<long> Ids, long Seconds, long KeptSeconds)`
- `PlayTimeReset.AfterClearBlocked(Game) : string?`（選べない理由。選べるなら null）
- `PlayTimeReset.Plan(IReadOnlyList<SessionEntry>, ResetRange, DateTime? clearDate) : ResetPlan`
- `PlayTimeReset.CanSetUnplayed(GameStatus, ResetRange) : bool`
- `PlayTimeReset.Run(Func<string?> snapshot, Action erase) : bool`（控えが null なら消さずに false）
- `Database.ResetSessions(long gameId, IReadOnlyCollection<long> ids, bool setUnplayed)`

- [x] 失敗するテストを書く：クリア日の当日と翌日の境目、日をまたいだ記録、終了日が空欄、記録0件、別の作品の記録が残る、途中の失敗で何も消えない、控えなしで消さない
- [x] 作って、テストを通す

### Task 2: 確認の画面

**Files:** Create `Views/PlayTimeResetWindow.xaml(.cs)` ／ Modify `Views/MainWindow.xaml`、`Views/MainWindow.Marks.cs`、`Views/MainWindow.xaml.cs`、`Views/MainWindow.Egs.cs`

- [x] 「計測した記録を補正…」の隣に「時間をリセット…」を置く（記録がなければ押せない）
- [x] 計測中・未保存の変更があるときは理由を出して止める
- [x] `PlayTimeReset.Run` で控えを残してから消し、一覧とレポートを読み直す

### Task 3: 印と測定の保存のテスト

**Files:** Modify `tests/NovelKeeper.Tests/DatabaseTests.cs`

- [x] 詳細欄の保存と同期の書き込みで、印と測定が変わらない
- [x] 版4の DB を開くと3つの列が足され、元の内容が残る

### Task 4: 説明書と仕上げ

**Files:** Modify `README.md`、`docs/使い方.txt`、`docs/開発者向け.md`

- [x] 印、測定、リセットを足し、「★優先」を「優先」に直す
- [x] `dotnet build NovelKeeper.csproj`（警告0・エラー0）と `dotnet test tests/NovelKeeper.Tests`（全件合格）
