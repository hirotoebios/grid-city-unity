# グリッド・シティ 豪華版（Unity）

電力会社シミュレーション「グリッド・シティ」の豪華版です。three.js 版のプロトタイプ（`hirotoebios/battle_break` の `power-grid/`）を仕様の正解として、Unity 6.7 LTS（URP）で作り直しています。

開発計画: https://claude.ai/artifact/FnNipSV12JtY27mZ1iiiGw

## 構成

| 場所 | 中身 |
| --- | --- |
| `Unity/` | Unity プロジェクト（Unity 6.7 LTS + URP） |
| `Unity/Packages/com.gridcity.sim/` | シミュレーション本体 `GridCity.Sim`。UnityEngine に依存しない純粋な C#（three.js 版 `src/sim` と `src/game/actions.ts` の移植） |
| `Unity/Assets/GridCity/Preview/` | 動作確認用の仮プレビュー（箱で表示、IMGUI）。本番の見た目と UI は M2 で作る |
| `Unity/Assets/GridCity/Editor/` | 初回セットアップ（URP の設定とプレビュー用シーンをコードで作る） |
| `dotnet/` | Unity なしでシミュを .NET 8 でビルド・テストするプロジェクト（同じソースを参照） |
| `tools/golden/` | three.js 版でボットを動かし、操作と日ごとの状態を記録するスクリプト |

## はじめかた（PC）

1. Unity Hub で **Unity 6.7 LTS**（Windows Build Support 付き）を入れる。ライセンスは Personal で可。
2. Git と Git LFS を入れて、このリポジトリを clone する。
3. Unity Hub の「Add project from disk」で `Unity/` フォルダを開く（初回はパッケージの取り込みに数分かかる）。
4. メニュー **Grid City > 初回セットアップ（URP＋プレビューシーン）** を実行。
5. `Assets/GridCity/Scenes/SimPreview.unity` を開いて ▶。地図が表示され、時間が進み、設備をクリックで建てられれば OK。

## シミュレーションのテスト（Unity 不要）

```sh
cd dotnet
dotnet test
```

`GoldenTests` が three.js 版で記録した「操作＋日ごとの全状態」（`dotnet/GridCity.Sim.Tests/Golden/*.json.gz`）を C# で再生し、
金額・天候・事故・設備・建物・ログの文言・地形まで完全に一致することを確かめる。

数値を JS と同じにするため、`Js.cs`（Math.round / Math.hypot / toLocaleString 等）、`JsCollections.cs`（挿入順の Map/Set）、
安定ソートを使っている。シミュを直すときは three.js 版と同じ計算順を保つこと（仕様を変えるときは golden を作り直す）。

ゴールデンデータの作り直し:

```sh
PG=/path/to/battle_break/power-grid tools/golden/run.sh   # power-grid で npm ci 済みであること
```

未移植: チャレンジシナリオ（`scenarios.ts`）、ヒカリ（`advisor.ts`）、ナビ（`tutorial.ts`）、クイズ・配線パズルの盤面生成、実績。M2〜M3 で移植する。
