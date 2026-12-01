## Goal

VRChat アバターの 256 bit 同期パラメータ（`VRCExpressionParameters`・MA Parameters・他 NDMF プラグイン）の内訳・出所・参照先（メニュー / Animator / Driver / PhysBone / Contact / MA Reactive）を可視化・逆引きし、納得した上で「削除 / 非同期化 / bit 幅縮小（2〜8 bit）」を非破壊適用する独立 NDMF ツール（`ExParam Manager` / `com.sebanne.exparam-manager`）。

## Current State

- **v0.1.0 リリース・BOOTH 公開完了（2026-12-01）**: 4 `.asmdef` 分離・Runtime・解析/逆引きコア・安全提案・NDMF 2 パスビルド・Inspector/EditorWindow UI（ExMenu ホイール・Prefab 別色分けグラフ〔既定 `消費bit順`〕・複数選択まとめて操作）・UI スクショ 3 枚・README/CHANGELOG/BOOTH_PACKAGE 整備まで完了。
- **検証状態**: EditMode テスト **59 / 59 PASS**（3 環境互換検証済み）、`public-release-sync-check` 指摘 0 件、Chiffon での VCC 実機導入・動作確認済み。
- **公開状態**:
  - GitHub Public リポジトリ: `https://github.com/sebanne1225/exparam-manager`
  - GitHub Release `0.1.0`: `https://github.com/sebanne1225/exparam-manager/releases/tag/0.1.0`
  - VPM listing（`sebanne-listing` 登録＆Pages 反映済み）: `https://sebanne1225.github.io/sebanne-listing/index.json`
  - BOOTH 商品ページ: `https://sebanne.booth.pm/items/9271639`

## Current Blocker

なし。

## Tasks

- v0.1.1 / v1.1 候補:
  - AAO が NDMF コンソールで `ExParamManagerComponent` を「未知のコンポーネント」と警告する件の相性対応検討
  - 削除指定後の Prefab 別グラフ表示の改善要否検討
  - MA `internalParameter` の変更操作対応
  - VRChat 2 クライアント間での可変 `bitWidth` 同期実機確認
  - VRCFury 込み ExMenu 対応（手動ビルドスナップショット方式）

## Rules

- 非破壊を最優先にし、元アセット（`ExpressionParameters` / `VRCExpressionsMenu` / `AnimatorController`）を直接書き換えず一時クローン ＋ `ObjectRegistry.RegisterReplacedObject` で差し替える
- `Editor/Sebanne.ExParamManager.Editor.asmdef` から Modular Avatar を直接参照しない（`IMaAdapter` ＋ `Editor/ModularAvatar/` 分離で `TD-T39` 型コンパイル不能を防ぐ）
- `HAS_VRCSDK3_AVATARS_3_10_6` / `HAS_NDMF_1_15` / `HAS_NDMF_EDITOR_ONLY` / `HAS_VRCSDK_BASE` により SDK 3.10.5 以下・3.10.6 以降・NDMF 1.5.4+ を両対応にする

## ファイル構成

- `Runtime/Sebanne.ExParamManager.asmdef` — `ExParamManagerComponent`, `ParameterRule`, `ParameterAction`
- `Editor/Sebanne.ExParamManager.Editor.asmdef` — 解析・逆引き・安全提案・NDMF 2 パス・UI（MA 非依存）
- `Editor/ModularAvatar/Sebanne.ExParamManager.Editor.ModularAvatar.asmdef` — MA `>= 1.11.2` 任意アダプタ
- `Tests/Editor/Sebanne.ExParamManager.Editor.Tests.asmdef` — EditMode NUnit テスト（および `Tests/Editor/ModularAvatar/`）
- 設計書・KB 仕事棚（正本）:
  - `Repos/sebanne-dev-knowledge-base/notes/artifacts/exparam-manager/INDEX.md`
  - `Repos/sebanne-dev-knowledge-base/notes/artifacts/exparam-manager/plans/first-loop/plan.md`

## 次回再開用の要点

1. BOOTH 公開・X 告知後のユーザーフィードバックを確認し、不具合や要望があれば `0.1.1` パッチを切る。
2. v0.1.1 / v1.1 候補（AAO 相性警告、削除後グラフ表示改善、`internalParameter` 変更操作解禁、2 クライアント間 `ResizeBitWidth` 実機確認、VRCFury 込み ExMenu 対応）の優先度を決める。

## 技術知見（任意）

汎用 NDMF / SDK / MA 知見は `Repos/sebanne-dev-knowledge-base/notes/technical/unity-ndmf.md` へ昇格済み。

## 次フェーズ候補

knowledge-base `records/next-phase/tool-dev.md`（`[[TD-T60]]`）を参照。
