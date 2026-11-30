# ExParam Manager BOOTH サムネ・動画冒頭版 編集元（sources）

このフォルダは、BOOTH メインサムネと宣伝動画冒頭 16:9 版の編集元 HTML を保管する場所です。

## ファイル一覧

- `ExParamManager_BOOTH_main_01_top.html`: BOOTH メインサムネ（1200×1200 px）の編集元（v2）
- `ExParamManager_opening_16x9.html`: 宣伝動画冒頭用 16:9 版（1920×1080 px）の編集元（v2）

## 使用素材とライセンス

- **フォント**: `Zen Maru Gothic`（Medium / Bold / Black、SIL Open Font License 1.1）
  - 配置元（kb 共通資産）: `Repos/sebanne-dev-knowledge-base/assets/fonts/ZenMaruGothic/`（`OFL.txt` 同梱）
- **実機スクリーンショット（v2 撮り直し・2026-11-30）**: 自作ツール `ExParam Manager` の編集ウィンドウ実機画面
  - 狭幅ウィンドウ（2 列 Prefab 別グラフ）および最大化ホイール右クリック操作画面（`Chiffon`＋MA ギミック群：`245 → 173 / 256 bit`、`-72 bit` 削減実測値）
  - Unity 外枠・他ツールエラー・タスクバー・アバター立ち絵は含めていない（メニュー項目表示は `booth-asset-preparation` §4 の動作確認範囲内）
- **Modular Avatar 公式ロゴ**: 未使用（MA 任意・BOOTH タグ未確定のため）

## 再レンダリング手順

大きいフォントバイナリや中間 PNG はこの PUBLIC リポジトリには複製していません。再生成時は作業フォルダ側（`ToolDevWorkspace/成果物/exparam-manager/booth-thumbnail/`）の `assets/`・`assets_v2/`・`render_v2.py`（Playwright ヘッドレス Chromium）を使って出力します。
