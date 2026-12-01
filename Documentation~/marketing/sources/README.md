# ExParam Manager BOOTH サムネ・動画冒頭版 編集元（sources）

このフォルダは、BOOTH メインサムネと宣伝動画冒頭 16:9 版の編集元 HTML を保管する場所です。

## ファイル一覧

- `ExParamManager_BOOTH_main_01_top.html`: BOOTH メインサムネ（1200×1200 px）の編集元（v3）
- `ExParamManager_BOOTH_sub02_features.html`: BOOTH サブサムネ 2 枚目「できること」（1200×1200 px）の編集元
- `ExParamManager_BOOTH_sub03_three-steps.html`: BOOTH サブサムネ 3 枚目「使い方は、たった 3 ステップ」（1200×1200 px）の編集元
- `ExParamManager_BOOTH_sub04_before-after.html`: BOOTH サブサムネ 4 枚目「ビルド時だけ適用・メニューもスッキリ」（1200×1200 px）の編集元
- `ExParamManager_opening_16x9.html`: 宣伝動画冒頭用 16:9 版（1920×1080 px）の編集元（v4・動画 v8 本編と同じ 2 項目削減 `39b → 32b` ＋ 一言付き）
- `*_v2.html` / `../thumbnails/*_v2.png`: 以前の v2 控え

## 使用素材とライセンス

- **フォント**:
  - `Zen Maru Gothic`（Bold / Black、SIL Open Font License 1.1）
    - 配置元（kb 共通資産）: `Repos/sebanne-dev-knowledge-base/assets/fonts/ZenMaruGothic/`（`OFL.txt` 同梱）
  - `Noto Sans JP`（SIL Open Font License 1.1、ホイール内合成テキストのみ）
    - 配置元: `成果物/exparam-manager/promo-video/public/fonts/NotoSansJP-VF.ttf`（Google Fonts SIL OFL 1.1）
- **実機ホイール・UI 画像**: 自作ツール `ExParam Manager` の編集ウィンドウ実機画面および Gesture Manager（既定配色）の動作確認画面から切り出して使用
  - BOOTH メインサムネ（v3）: `07_graph_bitorder.png` 由来のルートメニューホイールへ 4 項目削減（`16→0b` / `6→0b` / `1→0b` / `8→2b`・`39b → 10b`）を合成
  - BOOTH サブサムネ（`sub03` / `sub04`）: UI 150% で撮影した ExParam Manager ウィンドウ中身・合計 bit バー・Gesture Manager 円メニュー（適用前／適用後）を使用（Unity 外枠・タスクバー・他ツール欄は除外）
  - 動画冒頭用 16:9 版（v4）: 宣伝動画 v8 本編に合わせて 2 項目削減（`6→0b` / `1→0b`・`39b → 32b`）
  - Unity 外枠・他ツールエラー・タスクバー・アバター立ち絵は含めていない（メニュー項目表示は動作確認範囲内）
- **Modular Avatar 公式ロゴ**: 未使用（MA 任意・BOOTH タグ「ModularAvatar設定済み」対象外のため）
- **素材クレジット**: BOOTH 商品概要欄と X の宣伝リプライに記載（画像内には記載しない）

## 再レンダリング手順

大きいフォントバイナリや中間 PNG はこの PUBLIC リポジトリには複製していません。再生成時は作業フォルダ側（`ToolDevWorkspace/成果物/exparam-manager/booth-thumbnail/`）の `assets/`・`assets_v3/`・`assets_sub/` と以下のスクリプト（Playwright ヘッドレス Chromium）を使って出力します。

- メインサムネ v3: `render_v3_final.py`
- サブサムネ 3 枚（`sub02`〜`sub04`）: `render_sub_thumbnails.py`
- 冒頭 16:9 版 v4: `make_opening_v4.py`
