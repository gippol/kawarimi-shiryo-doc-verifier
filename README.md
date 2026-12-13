# DocVerifier（doc-verify / DocVerifier.App）

`KawarimiShiryo` 等で匿名化（置換）→復元したドキュメントが、元ドキュメントと内容一致しているかを検証する独立ツール（WPF 画面 ＋ CLI）です。

`KawarimiShiryo.Core` とは **完全に独立した抽出器** を用いて検証するため、抽出漏れやファイル破損の見逃しを防ぎます。

## 構成

| プロジェクト | 内容 |
|---|---|
| `src/DocVerifier.Core` | 独立抽出器（Word / Excel / PowerPoint / Text・CSV）・正規化モデル・比較エンジン・レポート出力（JSON / Markdown / HTML） |
| `src/DocVerifier.App` | WPF（Fluent テーマ）画面。ドラッグ＆ドロップ入力・2 ペイン差分閲覧・文字レベル色付き比較・レポート出力 |
| `src/DocVerifier.Cli` | CLI ツール（`doc-verify`）。終了コード対応でバッチ検証・自動化に利用可能 |
| `tests/DocVerifier.Core.Tests` | 自動テスト |

## 対応形式と検証レベル

- **対応形式**: Word (`.docx`, `.docm`) / Excel (`.xlsx`, `.xlsm`) / PowerPoint (`.pptx`, `.pptm`) / テキスト / CSV・TSV / その他バイナリ（SHA-256 比較）
- **Level 0（整合性）**: Open XML スキーマ検証（復元後に増えたエラーを検知）、画像・埋め込み等バイナリパーツの SHA-256 比較、テキストの文字コード（UTF-8 / BOM / Shift_JIS）と改行コード一致、フォルダ構成の過不足
- **Level 1（内容一致）**: 形式ごとの正規化モデル（JSON 化可能）による厳密比較（本文・表・ヘッダー/フッター・脚注・コメント・セル値・数式・結合セル・テーブル定義・名前定義・スライド・ノート・リンク・プロパティ、さらにグラフ・SmartArt 等の補助 XML パーツの正規化比較）
- **Level 2（構造・書式）**: 段落数・行列数・スライド数・シート数・セルスタイル・Run 分割や部分書式の変化を検知
- **Level 3（想定内差分分類）**: 既定の `compat` モードでは、`KawarimiShiryo` の仕様上元に戻らない差分（強制匿名化メタデータ `Anonymous` 等、Excel の `SharedString` → `InlineString` 変換、数式シート名クォート化、リンクの % エンコード差）を `Expected` として分類

## 使い方

### WPF アプリ（GUI）

```powershell
dotnet run --project src/DocVerifier.App
```

1. 「元（Original）」「復元後（Restored）」の欄へ、ファイルまたはフォルダをドラッグ＆ドロップ（または「ファイル...」「フォルダ...」ボタンで選択）
2. 必要に応じて「厳格モード」「Warning も不一致扱い」「除外パターン」を設定し **「検証を実行」**
3. 左ペインでファイルを選び、右ペインで差分一覧と文字レベルの色付き比較を確認
4. 必要に応じて **「HTML で開く」「HTML 保存」「MD 保存」「JSON 保存」「正規化 JSON」** を出力

### CLI（`doc-verify`）

```powershell
# 単一ファイルを比較
dotnet run --project src/DocVerifier.Cli -- "C:\path\to\original.docx" "C:\path\to\restored.docx"

# フォルダを一括比較し、HTML / Markdown / JSON レポートと正規化 JSON を出力
dotnet run --project src/DocVerifier.Cli -- "C:\path\to\original_dir" "C:\path\to\restored_dir" `
  --report-html report.html `
  --report-md report.md `
  --report-json report.json `
  --dump-normalized normalized_dump

# 想定内差分も一切許さない厳格モード
dotnet run --project src/DocVerifier.Cli -- "original.xlsx" "restored.xlsx" --mode strict --fail-on-warning
```

#### CLI 終了コード

- `0`: PASS（一致、または `compat` モードで想定内差分のみ）
- `1`: FAIL（不一致・欠損・余剰・解析エラーあり）
- `2`: 引数エラーまたはパス不存在

## テスト

```powershell
dotnet test
```
