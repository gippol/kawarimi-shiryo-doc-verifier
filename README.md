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
- **Level 0（整合性）**: Open XML スキーマ検証（復元後に増えたエラーを検知）、画像・埋め込み等バイナリパーツの SHA-256 比較、**パッケージ内の全 XML パーツ（.rels・[Content_Types].xml を含む）の正規化比較**、テキストの文字コード（UTF-8 / BOM / Shift_JIS）と改行コード一致、フォルダ構成の過不足。全 XML パーツ比較には除外リストがなく、構造化比較が見ていない場所（代替テキスト・変更履歴の削除文字・カスタムプロパティ・スライドマスター・新形式コメント等）の差分も `XmlPartModified` として必ず検出する
- **Level 1（内容一致）**: 形式ごとの正規化モデル（JSON 化可能）による厳密比較（本文・表・ヘッダー/フッター・脚注・コメント・セル値・数式・結合セル・テーブル定義・名前定義・スライド・ノート・リンク・プロパティ）。差分の場所を分かりやすく報告するための比較で、見逃し防止は Level 0 の全 XML パーツ比較が担う
- **Level 2（構造・書式）**: 段落数・行列数・スライド数・シート数・セルスタイル・Run 分割や部分書式の変化を検知
- **Level 3（想定内差分分類）**: 既定の `compat` モードでは、`KawarimiShiryo` の仕様上元に戻らない差分（強制匿名化メタデータ `Anonymous` 等、Excel の `SharedString` → `InlineString` 変換、数式シート名クォート化、リンクの % エンコード差）を `Expected` として分類。全 XML パーツ比較でも、同じ変化（匿名化・InlineString 化・ふりがな除去・シート名クォート・リンクの % エンコード）と、書き出し時に削除されるパーツ（サムネイル・Word の人物一覧・グラフの埋め込みブック。`SanitizedPartRemoved`）だけを打ち消す。規則は `XmlPartNormalizer` にまとめてあり、KawarimiShiryo の書き出し処理と 1 対 1 に対応させている
- **注意**: KawarimiShiryo は Run の構成や書式を変えないため、Office ファイルでの Run 分割・書式の変化は Level 2 の Warning（説明用）に加えて `XmlPartModified`（Error）として FAIL になる

## 使い方

### WPF アプリ（GUI）

```powershell
dotnet run --project src/DocVerifier.App
```

1. 「元（Original）」「復元後（Restored）」の欄へ、ファイルまたはフォルダをドラッグ＆ドロップ（または「ファイル...」「フォルダ...」ボタンで選択）
2. 必要に応じて「厳格モード」「Warning も不一致扱い」「除外パターン」「Kawarimi の記録」を設定し **「検証を実行」**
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

# KawarimiShiryo が出力しなかったファイル（未対応の形式・マクロ入り・暗号化など）を想定内にする
dotnet run --project src/DocVerifier.Cli -- "C:\path\to\input_dir" "C:\path\to\restored_dir" `
  --kawarimi-report "$env:LOCALAPPDATA\kawarimi-shiryo\projects\<案件>\logs\report-20261215-120000.json"

# 想定内差分も一切許さない厳格モード
dotnet run --project src/DocVerifier.Cli -- "original.xlsx" "restored.xlsx" --mode strict --fail-on-warning
```

#### CLI 終了コード

- `0`: PASS（一致、または `compat` モードで想定内差分のみ）
- `1`: FAIL（不一致・欠損・余剰・解析エラーあり）
- `2`: 引数エラー、パス不存在、または `--kawarimi-report` の記録が読めない

#### KawarimiShiryo が出力しなかったファイル

KawarimiShiryo は、中身を確かめられないファイル（未対応の形式・マクロや埋め込みファイル入り・暗号化・壊れたファイル・大きすぎるファイル等）を出力しません。そのため入力フォルダと復元フォルダを比べると、それらは「欠損」になります。
KawarimiShiryo が確定時にログフォルダへ保存する書き出しの記録（`report-日時.json`）を `--kawarimi-report`（GUI では「Kawarimi の記録」）で渡すと、次のように扱います。

- compat: 記録にあるファイルが復元側に無いことを「出力対象外」（`NotExportedByKawarimi`、Expected）とし、PASS を妨げない。差分には KawarimiShiryo が外した理由を出す
- strict: 従来どおり「欠損」（Error）。メッセージに外した理由を添える
- 記録に無いファイルの欠損は、どちらのモードでも「欠損」のまま（出力したはずのファイルが失われた場合を見逃さない）
- 記録にあっても復元側にあるファイルは、通常どおり比較する

## テスト

```powershell
dotnet test
```

### 往復テスト（KawarimiShiryo で実際に匿名化→復元）

`tests/DocVerifier.RoundTrip.Tests` は KawarimiShiryo のソースを参照するため、`DocVerifier.slnx` には含めていません（通常の `dotnet test` は KawarimiShiryo なしで動きます）。
既定では隣のフォルダ（`..\KawarimiShiryo`）を参照します。

```powershell
dotnet test tests/DocVerifier.RoundTrip.Tests
# KawarimiShiryo が別の場所にある場合
dotnet test tests/DocVerifier.RoundTrip.Tests -p:KawarimiShiryoRoot=C:\path\to\KawarimiShiryo
```

機密語を 1 種類の場所（本文・代替テキスト・変更履歴の削除文字・シート名・スライドマスター等）だけに入れたファイルごとに、

- 正しく復元すれば PASS（誤検知がない）
- 空の対応表で復元してダミーが残れば FAIL（見逃しがない。KawarimiShiryo がその場所を書き換え、DocVerifier がその場所を見ていることの確認）
- strict モードで FAIL になる場合、その原因が compat で想定内差分に分類されている

を確かめます。仕様上元に戻らない書き換えを含むケースでは、strict で必ず FAIL すること（＝compat の PASS が正規化のおかげであること）も確かめます。KawarimiShiryo 側の既知の不具合で正しく復元できないケースは `RoundTripTests.KnownKawarimiIssues` に理由付きで登録し、FAIL として検出できていることを確かめます（不具合が直るとテストが知らせます）。

#### KawarimiShiryo の書き換え先との突き合わせ（`WriteSiteCoverageTests`）

KawarimiShiryo のソース（`src/KawarimiShiryo.Core/Extraction`）を読み、次の 2 点を確かめます。KawarimiShiryo に書き換え先が増えたら、ここが失敗して追加すべきものを示します。

- **書き換え場所の網羅**: Location の組み立て箇所（`Location = $"…"`・`WalkContainer(…, "ヘッダー")`・`Property("件名")` 等）のすべてに、機密語がその場所に入った往復テストのケースがあること。ケースを用意しない場所は `Uncovered` に理由を書く
- **仕様上の書き換えのスナップショット**: 強制匿名化の値・`RemovePersonalData` の対象・書き出し時だけの処理・構造を変える書き込み（要素/パーツの削除、InlineString 化）を、DocVerifier 側の対応（`XmlPartNormalizer` の規則等）と 1 対 1 で記録した `SpecSnapshot` と一致すること
