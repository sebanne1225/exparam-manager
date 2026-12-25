# ExParam Manager BOOTH サムネ・動画冒頭版 編集元（sources）

このフォルダは、BOOTH メインサムネと宣伝動画冒頭版の編集元 HTML を保管する場所です。

## ファイル一覧

- `ExParamManager_BOOTH_main_01_top.html`: BOOTH メインサムネ（1200×1200 px・Warm Atelier 統一版 v4）の編集元
- `ExParamManager_BOOTH_main_01_top_v3_cyan.html` / `../thumbnails/ExParamManager_BOOTH_main_01_top_v3_cyan.png`: 以前のシアン版 v3 控え
- `ExParamManager_BOOTH_sub02_features.html`: BOOTH サブサムネ 2 枚目「できること」（1200×1200 px）の編集元
- `ExParamManager_BOOTH_sub03_three-steps.html`: BOOTH サブサムネ 3 枚目「使い方は、たった 3 ステップ」（1200×1200 px）の編集元
- `ExParamManager_BOOTH_sub04_before-after.html`: BOOTH サブサムネ 4 枚目「ビルド時だけ適用・メニューもスッキリ」（1200×1200 px）の編集元
- `ExParamManager_opening_16x9.html`: 宣伝動画冒頭用 16:9 版（1920×1080 px）の編集元
- `*_v2.html` / `../thumbnails/*_v2.png`: 以前の v2 控え

## 統一メインサムネ再生成

全 Unity ツール共通パイプライン（`ToolDevWorkspace/成果物/unity-tools-booth-refresh/sources/generate_thumbnails.py`）から、ZenMaruGothic（SIL OFL 1.1）と Playwright で `../thumbnails/ExParamManager_BOOTH_main_01_top.png` を再生成できます。
Modular Avatar 公式白ロゴは未使用です（MA 任意連携のため）。
