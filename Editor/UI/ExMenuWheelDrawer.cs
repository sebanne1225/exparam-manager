using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace Sebanne.ExParamManager.Editor
{
    public sealed class ExMenuWheelState
    {
        public readonly List<ExMenuNode> Path = new List<ExMenuNode>();
        public int PageIndex;
        public string SelectedItemId = string.Empty;
        public int HoveredSlotIndex = -1; // -2 = center hub, -1 = none, >=0 = slice index

        /// <summary>ホイールの複数選択（キー = メニュー項目 ID）。Multi の時だけ選んだスライスを光らせる。</summary>
        public readonly ParameterSelectionModel Selection = new ParameterSelectionModel();

        /// <summary>
        /// 検索・クイックタブ・型・衣装の絞り込みに合うパラメータ名（null = 絞り込みなし）。
        /// 配下に 1 つも重ならないスライスは暗くする（検索がスライスの名前に当たった物は除く）。
        /// </summary>
        public HashSet<string> FilterParamNames;

        /// <summary>今の検索の文字（スライスの名前に当たった物は暗くしない）。</summary>
        public string SearchText = string.Empty;
    }

    public sealed class ExMenuWheelCallbacks
    {
        public Action<ExMenuNode> OnNavigateToNode;
        public Action<int> OnNavigateToBreadcrumbIndex;
        public Action OnNavigateBack;
        public Action<int> OnPageChanged;
        public Action<ExMenuItemEntry> OnSelectItem;
        public Action OnClearSelection;
        public Action<ParameterSnapshot, ParameterAction> OnApplyParameterAction;
        public Action<UnityEngine.Object> OnPingTarget;
        public Action OnSwitchToUnlinkedList;

        /// <summary>
        /// Ctrl（Mac は Cmd）/ Shift 付きの左クリック。引数 = 押した項目・今見えているページのスライス順（項目 ID）・Ctrl・Shift。
        /// サブメニューのスライスでも開かずにここへ来る（配下全部を選択に足す）。
        /// </summary>
        public Action<ExMenuItemEntry, IReadOnlyList<string>, bool, bool> OnMultiSelectClick;
    }

    /// <summary>
    /// VRChat Action Menu 風の 8 枠円形 Expression Menu ホイールを IMGUI + Handles で描画するドロワー。
    /// </summary>
    public sealed class ExMenuWheelDrawer
    {
        private const int ArcSegmentsPerSlice = 10;
        private const int FullCircleSegments = 64;
        private const int MaxFitTextCacheEntries = 512;
        private const float DimmedContentAlpha = 0.32f;

        /// <summary>
        /// 絞り込み中に、配下に合うパラメータが 1 つも無く、検索がスライスの名前にも当たらないスライスか（戻る・More 枠は暗くしない）。
        /// </summary>
        private static bool IsSliceDimmed(ExMenuItemEntry entry, ExMenuWheelState state)
        {
            return state != null
                && SelectionBatchRules.IsWheelSliceDimmed(entry, state.FilterParamNames, state.SearchText);
        }

        private static Color DimSliceColor(Color c)
        {
            return new Color(c.r * 0.38f, c.g * 0.38f, c.b * 0.42f, c.a * 0.6f);
        }

        private readonly struct PendingGlyphOverlay
        {
            public readonly VRCExpressionsMenu.Control.ControlType ControlType;
            public readonly Vector2 Center;
            public readonly float Size;
            public readonly bool IsCornerBadge;
            public readonly float Alpha;

            public PendingGlyphOverlay(
                VRCExpressionsMenu.Control.ControlType controlType,
                Vector2 center,
                float size,
                bool isCornerBadge,
                float alpha = 1f)
            {
                ControlType = controlType;
                Center = center;
                Size = size;
                IsCornerBadge = isCornerBadge;
                Alpha = alpha;
            }
        }

        // ドメインリロード対策のため GUIStyle・キャッシュはすべて NonSerialized
        [NonSerialized] private readonly Dictionary<(string text, int widthPx, int maxLines), string> _fitTextCache =
            new Dictionary<(string text, int widthPx, int maxLines), string>();
        [NonSerialized] private GUIStyle _sliceNameStyle;
        [NonSerialized] private GUIStyle _sliceFallbackIconStyle;
        [NonSerialized] private GUIStyle _sliceTypeStyle;
        [NonSerialized] private GUIStyle _sliceBitStyle;
        [NonSerialized] private GUIStyle _sliceBitSavedStyle;
        [NonSerialized] private GUIStyle _hubTitleStyle;
        [NonSerialized] private GUIStyle _hubSubStyle;
        [NonSerialized] private GUIStyle _hubHoverNameStyle;
        [NonSerialized] private GUIStyle _hubHoverSubStyle;
        [NonSerialized] private GUIStyle _focusTitleStyle;
        [NonSerialized] private GUIStyle _focusSubStyle;
        [NonSerialized] private GUIStyle _slimInfoStyle;
        [NonSerialized] private GUIStyle _breadcrumbActiveStyle;

        private void EnsureStyles()
        {
            if (_sliceNameStyle != null
                && _sliceFallbackIconStyle != null
                && _sliceTypeStyle != null
                && _sliceBitStyle != null
                && _sliceBitSavedStyle != null
                && _hubTitleStyle != null
                && _hubSubStyle != null
                && _hubHoverNameStyle != null
                && _hubHoverSubStyle != null
                && _focusTitleStyle != null
                && _focusSubStyle != null
                && _slimInfoStyle != null
                && _breadcrumbActiveStyle != null)
            {
                return;
            }

            bool isPro = EditorGUIUtility.isProSkin;
            Color primaryLabelColor = isPro ? new Color(0.95f, 0.96f, 0.98f, 1f) : new Color(0.10f, 0.12f, 0.16f, 1f);
            Color secondaryLabelColor = isPro ? new Color(0.70f, 0.84f, 0.96f, 1f) : new Color(0.14f, 0.42f, 0.66f, 1f);

            _sliceNameStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                clipping = TextClipping.Clip,
                fontSize = 10,
                normal = { textColor = new Color(0.95f, 0.97f, 1f, 1f) },
                hover = { textColor = new Color(0.95f, 0.97f, 1f, 1f) },
            };

            _sliceFallbackIconStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 15,
                normal = { textColor = new Color(0.68f, 0.90f, 1f, 0.95f) },
                hover = { textColor = new Color(0.68f, 0.90f, 1f, 0.95f) },
            };

            _sliceTypeStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 10,
                normal = { textColor = new Color(0.68f, 0.85f, 0.96f, 1f) },
            };

            _sliceBitStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 10,
                normal = { textColor = new Color(0.84f, 0.90f, 0.96f, 1f) },
            };

            _sliceBitSavedStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 10,
                normal = { textColor = new Color(0.45f, 0.95f, 0.64f, 1f) },
            };

            _hubTitleStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                clipping = TextClipping.Clip,
                fontSize = 11,
                normal = { textColor = new Color(0.96f, 0.98f, 1f, 1f) },
            };

            _hubSubStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                fontSize = 10,
                normal = { textColor = new Color(0.56f, 0.88f, 1f, 1f) },
            };

            _hubHoverNameStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                clipping = TextClipping.Clip,
                fontSize = 11,
                normal = { textColor = new Color(0.98f, 0.99f, 1f, 1f) },
            };

            _hubHoverSubStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                fontSize = 10,
                normal = { textColor = new Color(0.55f, 0.92f, 1f, 1f) },
            };

            _focusTitleStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                fontSize = 11,
                normal = { textColor = primaryLabelColor },
                hover = { textColor = primaryLabelColor },
            };

            _focusSubStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleRight,
                clipping = TextClipping.Clip,
                fontSize = 10,
                normal = { textColor = secondaryLabelColor },
                hover = { textColor = secondaryLabelColor },
            };

            _slimInfoStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
            };

            _breadcrumbActiveStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = primaryLabelColor },
            };
        }

        public void Draw(
            AvatarScanResult scan,
            ExParamManagerComponent comp,
            ExMenuWheelState state,
            Dictionary<string, ParameterSnapshot> paramLookup,
            ExMenuWheelCallbacks callbacks,
            EditorWindow hostWindow,
            float paneWidth,
            float maxHeight)
        {
            EnsureStyles();

            if (scan == null || state == null || state.Path.Count == 0)
            {
                return;
            }

            ExMenuNode currentNode = state.Path[state.Path.Count - 1];
            bool isSubMenu = state.Path.Count > 1;
            int totalItems = currentNode.Items.Count;
            int pageCount = ExMenuPaginationHelper.GetWheelPageCount(totalItems, isSubMenu);
            int clampedPage = Mathf.Clamp(state.PageIndex, 0, pageCount - 1);
            ExMenuPaginationHelper.GetWheelPageSlice(
                totalItems,
                clampedPage,
                isSubMenu,
                out int startIndex,
                out int itemCount,
                out bool hasBackSlot,
                out bool hasMoreSlot);

            GUILayoutOption heightOpt = maxHeight > 0f
                ? GUILayout.Height(maxHeight)
                : GUILayout.ExpandHeight(true);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(paneWidth), heightOpt))
            {
                DrawBreadcrumbBar(state, clampedPage, pageCount, callbacks);

                if (scan.VrcFuryComponentCount > 0)
                {
                    string vfTip = "VRCFury 由来の動的メニューは Edit Mode 表示対象外です。パラメータ一覧やビルドログで確認できます。";
                    using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox, GUILayout.Height(18f)))
                    {
                        GUILayout.Label(
                            new GUIContent($"ⓘ VRCFury {scan.VrcFuryComponentCount} 件検出（動的メニューは Edit Mode 対象外）", vfTip),
                            _slimInfoStyle,
                            GUILayout.ExpandWidth(true),
                            GUILayout.Height(15f));
                    }
                }

                if (currentNode.TruncatedByCycleOrDepth)
                {
                    EditorGUILayout.HelpBox("循環参照または深さ上限（16階層）により一部展開を省略しました。", MessageType.Warning);
                }

                if (totalItems == 0)
                {
                    DrawEmptyMenuArea(isSubMenu, callbacks);
                }
                else
                {
                    DrawWheelCanvas(
                        currentNode,
                        comp,
                        state,
                        paramLookup,
                        callbacks,
                        hostWindow,
                        startIndex,
                        itemCount,
                        hasBackSlot,
                        hasMoreSlot,
                        clampedPage,
                        pageCount);
                }

                DrawFocusStatusStrip(currentNode, comp, state, paramLookup, startIndex, itemCount, hasBackSlot, hasMoreSlot, clampedPage, pageCount);
                DrawFooterBar(scan, clampedPage, pageCount, callbacks, paneWidth < 460f);
            }
        }

        private void DrawBreadcrumbBar(ExMenuWheelState state, int clampedPage, int pageCount, ExMenuWheelCallbacks callbacks)
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                using (new EditorGUI.DisabledScope(state.Path.Count <= 1 && clampedPage <= 0))
                {
                    string backBtnTip = clampedPage > 0 ? "1 つ前のページへ戻る" : "1 つ上の階層へ戻る";
                    if (GUILayout.Button(new GUIContent("← 戻る", backBtnTip), EditorStyles.toolbarButton, GUILayout.Width(54f)))
                    {
                        if (clampedPage > 0)
                        {
                            callbacks?.OnPageChanged?.Invoke(clampedPage - 1);
                        }
                        else
                        {
                            callbacks?.OnNavigateBack?.Invoke();
                        }
                    }
                }

                for (int i = 0; i < state.Path.Count; i++)
                {
                    if (i > 0)
                    {
                        GUILayout.Label(">", EditorStyles.miniLabel, GUILayout.Width(10f));
                    }

                    string title = Truncate(state.Path[i].Title, 14);
                    if (i < state.Path.Count - 1)
                    {
                        if (GUILayout.Button(new GUIContent(title, state.Path[i].Title), EditorStyles.toolbarButton, GUILayout.ExpandWidth(false)))
                        {
                            callbacks?.OnNavigateToBreadcrumbIndex?.Invoke(i);
                        }
                    }
                    else if (pageCount > 1 && clampedPage > 0)
                    {
                        if (GUILayout.Button(new GUIContent(title, $"{state.Path[i].Title}（1ページ目へ戻る）"), EditorStyles.toolbarButton, GUILayout.ExpandWidth(false)))
                        {
                            callbacks?.OnPageChanged?.Invoke(0);
                        }
                        GUILayout.Label(">", EditorStyles.miniLabel, GUILayout.Width(10f));
                        GUILayout.Label($"More ({clampedPage + 1}/{pageCount})", _breadcrumbActiveStyle, GUILayout.ExpandWidth(false));
                    }
                    else
                    {
                        GUILayout.Label(new GUIContent(title, state.Path[i].Title), _breadcrumbActiveStyle, GUILayout.ExpandWidth(false));
                    }
                }

                GUILayout.FlexibleSpace();
            }
        }

        private static void DrawEmptyMenuArea(bool isSubMenu, ExMenuWheelCallbacks callbacks)
        {
            GUILayout.FlexibleSpace();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                using (new EditorGUILayout.VerticalScope(GUILayout.MaxWidth(280f)))
                {
                    string msg = isSubMenu
                        ? "このサブメニューに項目がありません。"
                        : "このアバターには Expression Menu 項目が見つかりませんでした（右下の「一覧で見る」から全パラメータを確認できます）。";
                    EditorGUILayout.HelpBox(msg, MessageType.Info);
                    if (isSubMenu && GUILayout.Button("1 つ上の階層へ戻る", GUILayout.Height(24f)))
                    {
                        callbacks?.OnNavigateBack?.Invoke();
                    }
                }
                GUILayout.FlexibleSpace();
            }
            GUILayout.FlexibleSpace();
        }

        private void DrawWheelCanvas(
            ExMenuNode currentNode,
            ExParamManagerComponent comp,
            ExMenuWheelState state,
            Dictionary<string, ParameterSnapshot> paramLookup,
            ExMenuWheelCallbacks callbacks,
            EditorWindow hostWindow,
            int startIndex,
            int itemCount,
            bool hasBackSlot,
            bool hasMoreSlot,
            int clampedPage,
            int pageCount)
        {
            Rect canvasRect = GUILayoutUtility.GetRect(180f, 160f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float size = Mathf.Min(canvasRect.width, canvasRect.height);
            if (size < 40f)
            {
                return;
            }

            float outerR = Mathf.Max(66f, size * 0.46f);
            float innerR = outerR * 0.36f;
            Vector2 center = canvasRect.center;

            int itemSlotOffset = hasBackSlot ? 1 : 0;
            int totalVisibleSlots = itemSlotOffset + itemCount + (hasMoreSlot ? 1 : 0);
            int slotCount = Mathf.Clamp(totalVisibleSlots, 4, 8);
            float stepDeg = 360f / slotCount;
            float firstStartDeg = -90f - stepDeg * 0.5f;

            Event evt = Event.current;
            int hoveredSlot = HitTestWheel(evt.mousePosition, center, innerR, outerR, stepDeg, firstStartDeg, totalVisibleSlots, canvasRect);
            if (evt.type == EventType.MouseLeaveWindow)
            {
                if (state.HoveredSlotIndex != -1)
                {
                    state.HoveredSlotIndex = -1;
                    hostWindow?.Repaint();
                }
            }
            else if (evt.type == EventType.MouseMove)
            {
                if (state.HoveredSlotIndex != hoveredSlot)
                {
                    state.HoveredSlotIndex = hoveredSlot;
                    hostWindow?.Repaint();
                }
            }

            if (evt.type == EventType.Repaint)
            {
                DrawWheelVisuals(
                    currentNode,
                    comp,
                    state,
                    paramLookup,
                    center,
                    innerR,
                    outerR,
                    stepDeg,
                    firstStartDeg,
                    startIndex,
                    itemCount,
                    hasBackSlot,
                    hasMoreSlot,
                    clampedPage,
                    pageCount,
                    slotCount,
                    hoveredSlot);
            }

            // ツールチップ表示
            string tooltip = BuildHoveredTooltip(currentNode, comp, paramLookup, startIndex, itemCount, hasBackSlot, hasMoreSlot, clampedPage, pageCount, hoveredSlot);
            if (!string.IsNullOrEmpty(tooltip))
            {
                GUI.Label(canvasRect, new GUIContent(string.Empty, tooltip));
            }

            HandleWheelEvents(
                evt,
                canvasRect,
                currentNode,
                comp,
                state,
                paramLookup,
                callbacks,
                startIndex,
                itemCount,
                hasBackSlot,
                hasMoreSlot,
                clampedPage,
                pageCount,
                hoveredSlot);
        }

        private void DrawWheelVisuals(
            ExMenuNode currentNode,
            ExParamManagerComponent comp,
            ExMenuWheelState state,
            Dictionary<string, ParameterSnapshot> paramLookup,
            Vector2 center,
            float innerR,
            float outerR,
            float stepDeg,
            float firstStartDeg,
            int startIndex,
            int itemCount,
            bool hasBackSlot,
            bool hasMoreSlot,
            int clampedPage,
            int pageCount,
            int slotCount,
            int hoveredSlot)
        {
            int itemSlotOffset = hasBackSlot ? 1 : 0;
            int totalVisibleSlots = itemSlotOffset + itemCount + (hasMoreSlot ? 1 : 0);

            Color prevHandlesColor = Handles.color;
            Handles.BeginGUI();
            try
            {
                var selectedSliceIndices = new List<int>(2);

                for (int i = 0; i < slotCount; i++)
                {
                    float aStart = firstStartDeg + i * stepDeg;
                    float aEnd = aStart + stepDeg;

                    bool isBackSlot = hasBackSlot && i == 0;
                    bool isMoreSlot = hasMoreSlot && i == itemSlotOffset + itemCount;
                    int itemLocalIndex = i - itemSlotOffset;
                    bool isItemSlot = itemLocalIndex >= 0 && itemLocalIndex < itemCount;
                    ExMenuItemEntry entry = isItemSlot ? currentNode.Items[startIndex + itemLocalIndex] : null;
                    bool isSelected = entry != null
                        && (string.Equals(entry.ItemId, state.SelectedItemId, StringComparison.Ordinal)
                            || state.Selection.IsMultiSelected(entry.ItemId));
                    if (isSelected)
                    {
                        selectedSliceIndices.Add(i);
                    }

                    bool isDimmed = IsSliceDimmed(entry, state);
                    Color fillColor = ResolveSliceColor(entry, isBackSlot, isMoreSlot, hoveredSlot == i, comp, paramLookup, out bool isPaused, out bool isHiddenOnBuild);
                    if (isDimmed)
                    {
                        fillColor = DimSliceColor(fillColor);
                    }
                    DrawAnnularSlice(center, innerR, outerR, aStart, aEnd, fillColor);

                    float borderAlpha = isDimmed ? DimmedContentAlpha : 1f;
                    if (isPaused)
                    {
                        DrawSliceArcBorder(center, outerR - 2.5f, aStart + 1.5f, aEnd - 1.5f, new Color(0.95f, 0.78f, 0.28f, 0.95f * borderAlpha), 2f);
                    }
                    else if (isHiddenOnBuild)
                    {
                        DrawSliceArcBorder(center, outerR - 2.5f, aStart + 1.5f, aEnd - 1.5f, new Color(0.92f, 0.36f, 0.36f, 0.85f * borderAlpha), 1.5f);
                    }
                }

                // スライス境界線とくっきりシアン外周リング（Action Menu 風）
                Handles.color = new Color(0.32f, 0.74f, 0.92f, 0.35f);
                for (int i = 0; i < slotCount; i++)
                {
                    float rad = (firstStartDeg + i * stepDeg) * Mathf.Deg2Rad;
                    Vector2 dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
                    Handles.DrawAAPolyLine(1.5f, center + dir * innerR, center + dir * outerR);
                }
                DrawFullCircleBorder(center, outerR, new Color(0.24f, 0.78f, 0.94f, 0.85f), 2.5f);

                // ホバー中スライスの外弧シアン発光ライン
                if (hoveredSlot >= 0 && hoveredSlot < totalVisibleSlots)
                {
                    float hStart = firstStartDeg + hoveredSlot * stepDeg;
                    float hEnd = hStart + stepDeg;
                    DrawSliceArcBorder(center, outerR, hStart, hEnd, new Color(0.40f, 0.92f, 1f, 0.95f), 3f);
                }

                // 選択スライス（1 つ選択・複数選択とも）の発光オーバーレイ＆強調枠を最前面に描く
                for (int s = 0; s < selectedSliceIndices.Count; s++)
                {
                    float sStart = firstStartDeg + selectedSliceIndices[s] * stepDeg;
                    float sEnd = sStart + stepDeg;
                    DrawAnnularSlice(center, innerR, outerR, sStart, sEnd, new Color(0.32f, 0.82f, 1f, 0.14f));
                    Color selColor = new Color(0.50f, 0.95f, 1f, 1f);
                    DrawSliceArcBorder(center, outerR, sStart, sEnd, selColor, 3f);
                    DrawSliceArcBorder(center, innerR, sStart, sEnd, selColor, 3f);
                    float r0 = sStart * Mathf.Deg2Rad;
                    float r1 = sEnd * Mathf.Deg2Rad;
                    Handles.color = selColor;
                    Handles.DrawAAPolyLine(3f, center + new Vector2(Mathf.Cos(r0), Mathf.Sin(r0)) * innerR, center + new Vector2(Mathf.Cos(r0), Mathf.Sin(r0)) * outerR);
                    Handles.DrawAAPolyLine(3f, center + new Vector2(Mathf.Cos(r1), Mathf.Sin(r1)) * innerR, center + new Vector2(Mathf.Cos(r1), Mathf.Sin(r1)) * outerR);
                }

                // SubMenu スライスの外弧内側中央へシアン系外向きシェブロン矢印を描画
                for (int i = 0; i < itemCount; i++)
                {
                    ExMenuItemEntry entry = currentNode.Items[startIndex + i];
                    if (entry != null && entry.IsSubMenu)
                    {
                        float chevronAlpha = IsSliceDimmed(entry, state) ? DimmedContentAlpha : 1f;
                        Handles.color = new Color(0.45f, 0.92f, 1f, 0.95f * chevronAlpha);
                        int slotIdx = itemSlotOffset + i;
                        float centerRad = (firstStartDeg + (slotIdx + 0.5f) * stepDeg) * Mathf.Deg2Rad;
                        Vector2 dir = new Vector2(Mathf.Cos(centerRad), Mathf.Sin(centerRad));
                        Vector2 tang = new Vector2(-dir.y, dir.x);
                        Vector2 tip = center + dir * (outerR - 4.5f);
                        Vector2 wingA = center + dir * (outerR - 9.5f) + tang * 4.5f;
                        Vector2 wingB = center + dir * (outerR - 9.5f) - tang * 4.5f;
                        Handles.DrawAAPolyLine(2f, wingA, tip, wingB);
                    }
                }

                // 中央ハブ円
                Color hubBg = hoveredSlot == -2
                    ? new Color(0.13f, 0.22f, 0.32f, 0.99f)
                    : new Color(0.07f, 0.10f, 0.15f, 0.99f);
                Handles.color = hubBg;
                Handles.DrawSolidDisc(center, Vector3.forward, innerR);
                Color hubBorder = hoveredSlot == -2
                    ? new Color(0.58f, 0.95f, 1f, 1f)
                    : new Color(0.34f, 0.82f, 0.96f, 0.85f);
                DrawFullCircleBorder(center, innerR, hubBorder, 2f);
            }
            finally
            {
                Handles.EndGUI();
                Handles.color = prevHandlesColor;
            }

            // 段階 2: 各スライスのアイコン画像・名前・bit バッジ描画（ベクタ種別記号位置を収集）
            float ringThickness = outerR - innerR;
            float midR = Mathf.Lerp(innerR, outerR, 0.54f);
            float chordW = 2f * midR * Mathf.Sin(stepDeg * 0.5f * Mathf.Deg2Rad);
            float slotW = Mathf.Clamp(chordW - 8f, 44f, 108f);
            float iconSize = Mathf.Clamp(ringThickness * 0.34f, 18f, 32f);
            var glyphOverlays = new List<PendingGlyphOverlay>(itemCount);

            if (hasBackSlot)
            {
                float backRad = (firstStartDeg + 0.5f * stepDeg) * Mathf.Deg2Rad;
                Vector2 backCenter = center + new Vector2(Mathf.Cos(backRad), Mathf.Sin(backRad)) * midR;
                string backTitle = clampedPage > 0 ? "前のページ" : "戻る";
                string backSub = clampedPage > 0 ? $"ページ {clampedPage}/{pageCount}" : "上の階層へ";
                float iconH = Mathf.Clamp(ringThickness * 0.28f, 14f, 22f);
                float totalH = iconH + 1.5f + 15f + 1.5f + 13f;
                float y = backCenter.y - totalH * 0.5f;
                GUI.Label(new Rect(backCenter.x - slotW * 0.5f, y, slotW, iconH), "↩", _sliceFallbackIconStyle);
                y += iconH + 1.5f;
                GUI.Label(new Rect(backCenter.x - slotW * 0.5f, y, slotW, 15f), backTitle, _sliceNameStyle);
                y += 16.5f;
                GUI.Label(new Rect(backCenter.x - slotW * 0.5f, y, slotW, 13f), backSub, _sliceTypeStyle);
            }

            for (int i = 0; i < itemCount; i++)
            {
                int slotIdx = itemSlotOffset + i;
                ExMenuItemEntry entry = currentNode.Items[startIndex + i];
                float centerRad = (firstStartDeg + (slotIdx + 0.5f) * stepDeg) * Mathf.Deg2Rad;
                Vector2 slotCenter = center + new Vector2(Mathf.Cos(centerRad), Mathf.Sin(centerRad)) * midR;
                bool isDimmed = IsSliceDimmed(entry, state);
                Color prevGuiColor = GUI.color;
                if (isDimmed)
                {
                    GUI.color = new Color(prevGuiColor.r, prevGuiColor.g, prevGuiColor.b, prevGuiColor.a * DimmedContentAlpha);
                }
                try
                {
                    DrawSliceContent(entry, slotCenter, slotW, ringThickness, iconSize, comp, paramLookup, glyphOverlays, isDimmed ? DimmedContentAlpha : 1f);
                }
                finally
                {
                    GUI.color = prevGuiColor;
                }
            }

            if (hasMoreSlot)
            {
                int moreSlotIdx = itemSlotOffset + itemCount;
                float centerRad = (firstStartDeg + (moreSlotIdx + 0.5f) * stepDeg) * Mathf.Deg2Rad;
                Vector2 slotCenter = center + new Vector2(Mathf.Cos(centerRad), Mathf.Sin(centerRad)) * midR;
                Rect moreTitleRect = new Rect(slotCenter.x - slotW * 0.5f, slotCenter.y - 16f, slotW, 18f);
                Rect moreSubRect = new Rect(slotCenter.x - slotW * 0.5f, slotCenter.y + 2f, slotW, 14f);
                GUI.Label(moreTitleRect, "More →", _sliceNameStyle);
                GUI.Label(moreSubRect, $"次ページ ({clampedPage + 2}/{pageCount})", _sliceTypeStyle);
            }

            // 段階 3: ベクタ種別アイコン・右下バッジを最前面 Handles レイヤーでシャープに描画
            if (glyphOverlays.Count > 0)
            {
                Color prevOverlayColor = Handles.color;
                Handles.BeginGUI();
                try
                {
                    for (int i = 0; i < glyphOverlays.Count; i++)
                    {
                        DrawControlTypeBadgeOrGlyph(glyphOverlays[i]);
                    }
                }
                finally
                {
                    Handles.EndGUI();
                    Handles.color = prevOverlayColor;
                }
            }

            // 中央ハブのテキスト描画（ホバー時は該当項目のフルネーム＋種別を表示）
            DrawCenterHubText(currentNode, comp, paramLookup, center, innerR, startIndex, itemCount, hasBackSlot, hasMoreSlot, clampedPage, pageCount, hoveredSlot);
        }

        private void DrawSliceContent(
            ExMenuItemEntry entry,
            Vector2 slotCenter,
            float slotW,
            float ringThickness,
            float iconSize,
            ExParamManagerComponent comp,
            Dictionary<string, ParameterSnapshot> paramLookup,
            List<PendingGlyphOverlay> glyphOverlays,
            float contentAlpha)
        {
            float maxBlockH = Mathf.Max(36f, ringThickness * 0.88f);
            bool twoLineMode = ringThickness >= 64f;
            int maxNameLines = twoLineMode ? 2 : 1;

            float iconH = entry.Icon != null ? iconSize : Mathf.Clamp(ringThickness * 0.28f, 14f, 22f);
            float bitH = 13f;
            float gap = 1.5f;
            float availNameH = Mathf.Max(13f, maxBlockH - iconH - bitH - gap * 2f);
            float nameLineH = twoLineMode && availNameH >= 24f ? Mathf.Min(26f, availNameH) : 14f;
            int effectiveMaxLines = nameLineH >= 24f ? maxNameLines : 1;

            string fittedName = FitTextToWidth(_sliceNameStyle, entry.DisplayName, slotW, effectiveMaxLines);
            if (effectiveMaxLines == 2 && !fittedName.Contains("\n"))
            {
                // 1行で収まった時は名前欄を詰めて全体を中央へ寄せる
                Vector2 singleSize = _sliceNameStyle.CalcSize(new GUIContent(fittedName));
                if (singleSize.x <= slotW - 2f)
                {
                    nameLineH = 15f;
                }
            }

            float totalH = iconH + gap + nameLineH + gap + bitH;
            float yCursor = slotCenter.y - totalH * 0.5f;

            var controlType = (VRCExpressionsMenu.Control.ControlType)entry.ControlType;
            if (entry.Icon != null)
            {
                Rect iconRect = new Rect(slotCenter.x - iconSize * 0.5f, yCursor, iconSize, iconSize);
                GUI.DrawTexture(iconRect, entry.Icon, ScaleMode.ScaleToFit);
                glyphOverlays.Add(new PendingGlyphOverlay(
                    controlType,
                    new Vector2(iconRect.xMax - 1f, iconRect.yMax - 1f),
                    Mathf.Clamp(iconSize * 0.48f, 11f, 14f),
                    isCornerBadge: true,
                    alpha: contentAlpha));
            }
            else
            {
                glyphOverlays.Add(new PendingGlyphOverlay(
                    controlType,
                    new Vector2(slotCenter.x, yCursor + iconH * 0.5f),
                    Mathf.Clamp(iconH * 0.86f, 13f, 20f),
                    isCornerBadge: false,
                    alpha: contentAlpha));
            }
            yCursor += iconH + gap;

            Rect nameRect = new Rect(slotCenter.x - slotW * 0.5f, yCursor, slotW, nameLineH);
            GUI.Label(nameRect, fittedName, _sliceNameStyle);

            if (IsHiddenOnBuild(entry, comp, paramLookup))
            {
                float measuredW = _sliceNameStyle.CalcSize(new GUIContent(fittedName.Replace("\n", " "))).x;
                float strikeW = Mathf.Min(slotW - 6f, Mathf.Max(16f, measuredW));
                EditorGUI.DrawRect(new Rect(slotCenter.x - strikeW * 0.5f, yCursor + nameLineH * 0.5f, strikeW, 1.5f), new Color(1f, 0.72f, 0.72f, 0.9f));
            }
            yCursor += nameLineH + gap;

            string bitLabel = BuildItemBitText(entry, comp, paramLookup, out bool hasReduction);
            Rect bitRect = new Rect(slotCenter.x - slotW * 0.5f, yCursor, slotW, bitH);
            GUI.Label(bitRect, bitLabel, hasReduction ? _sliceBitSavedStyle : _sliceBitStyle);
        }

        private void DrawCenterHubText(
            ExMenuNode currentNode,
            ExParamManagerComponent comp,
            Dictionary<string, ParameterSnapshot> paramLookup,
            Vector2 center,
            float innerR,
            int startIndex,
            int itemCount,
            bool hasBackSlot,
            bool hasMoreSlot,
            int clampedPage,
            int pageCount,
            int hoveredSlot)
        {
            float boxW = innerR * 1.56f;
            int itemSlotOffset = hasBackSlot ? 1 : 0;

            if (hasBackSlot && hoveredSlot == 0)
            {
                string backTitle = clampedPage > 0 ? "◀ 前のページ" : "◀ 戻る";
                string backSub = clampedPage > 0 ? $"ページ {clampedPage}/{pageCount} へ" : "上の階層へ戻る";
                GUI.Label(new Rect(center.x - boxW * 0.5f, center.y - 16f, boxW, 18f), backTitle, _hubHoverNameStyle);
                GUI.Label(new Rect(center.x - boxW * 0.5f, center.y + 2f, boxW, 16f), backSub, _hubHoverSubStyle);
                return;
            }

            if (hasMoreSlot && hoveredSlot == itemSlotOffset + itemCount)
            {
                GUI.Label(new Rect(center.x - boxW * 0.5f, center.y - 16f, boxW, 18f), "More →", _hubHoverNameStyle);
                GUI.Label(new Rect(center.x - boxW * 0.5f, center.y + 2f, boxW, 16f), "次のページへ", _hubHoverSubStyle);
                return;
            }

            int itemLocalIdx = hoveredSlot - itemSlotOffset;
            if (itemLocalIdx >= 0 && itemLocalIdx < itemCount)
            {
                ExMenuItemEntry hoveredEntry = currentNode.Items[startIndex + itemLocalIdx];
                string kindJa = GetShortTypeTag(hoveredEntry);
                string bitSummary = BuildItemBitText(hoveredEntry, comp, paramLookup, out _);
                string fullName = string.IsNullOrEmpty(hoveredEntry.DisplayName) ? "(無題)" : hoveredEntry.DisplayName;
                float nameBoxH = Mathf.Clamp(innerR * 0.92f, 26f, 44f);
                Rect nameRect = new Rect(center.x - boxW * 0.5f, center.y - nameBoxH * 0.5f - 6f, boxW, nameBoxH);
                Rect subRect = new Rect(center.x - boxW * 0.5f, nameRect.yMax + 1f, boxW, 15f);
                GUI.Label(nameRect, fullName, _hubHoverNameStyle);
                GUI.Label(subRect, $"{kindJa} · {bitSummary}", _hubHoverSubStyle);
                return;
            }

            int afterBits = ComputeNodeAfterBits(currentNode, comp, paramLookup);
            string bitText = currentNode.TotalBeforeBits != afterBits
                ? $"{currentNode.TotalBeforeBits}b → {afterBits}b"
                : $"配下 {currentNode.TotalBeforeBits}b";

            string hubTitle = FitTextToWidth(_hubTitleStyle, currentNode.Title, boxW, 1);
            GUI.Label(new Rect(center.x - boxW * 0.5f, center.y - 16f, boxW, 18f), hubTitle, _hubTitleStyle);
            GUI.Label(new Rect(center.x - boxW * 0.5f, center.y + 2f, boxW, 16f), bitText, _hubSubStyle);
        }

        private void DrawFocusStatusStrip(
            ExMenuNode currentNode,
            ExParamManagerComponent comp,
            ExMenuWheelState state,
            Dictionary<string, ParameterSnapshot> paramLookup,
            int startIndex,
            int itemCount,
            bool hasBackSlot,
            bool hasMoreSlot,
            int clampedPage,
            int pageCount)
        {
            string leftText;
            string rightText;
            string tooltip;
            bool isFocused = false;

            int itemSlotOffset = hasBackSlot ? 1 : 0;
            int hovered = state.HoveredSlotIndex;
            int itemLocalIdx = hovered - itemSlotOffset;

            if (hasBackSlot && hovered == 0)
            {
                leftText = clampedPage > 0 ? "カーソル中: ◀ 前のページへ戻る" : "カーソル中: ◀ 上の階層へ戻る";
                rightText = clampedPage > 0 ? $"ページ {clampedPage}/{pageCount}" : "戻る";
                tooltip = leftText;
                isFocused = true;
            }
            else if (hasMoreSlot && hovered == itemSlotOffset + itemCount)
            {
                leftText = $"カーソル中: More →（次ページ {clampedPage + 2}/{pageCount}）";
                rightText = "ページ送り";
                tooltip = "クリックで次のページへ進みます";
                isFocused = true;
            }
            else if (itemLocalIdx >= 0 && itemLocalIdx < itemCount)
            {
                ExMenuItemEntry entry = currentNode.Items[startIndex + itemLocalIdx];
                string kindJa = GetShortTypeTag(entry);
                string bitText = BuildItemBitText(entry, comp, paramLookup, out _);
                leftText = $"カーソル中: {entry.DisplayName}";
                rightText = $"{kindJa} / {bitText}";
                tooltip = $"{entry.DisplayName}（{kindJa} / {bitText}）";
                isFocused = true;
            }
            else
            {
                ExMenuItemEntry selected = FindSelectedItemInNode(currentNode, state.SelectedItemId);
                if (state.Selection.Mode == ParameterSelectionMode.Multi)
                {
                    leftText = $"複数選択中: {state.Selection.Count} 項目";
                    rightText = "Esc / 中央クリックで解除";
                    tooltip = $"{ActionKeyName}+クリックで足す・外す / Shift+クリックで範囲。右パネルでまとめて操作できます。";
                    isFocused = true;
                }
                else if (selected != null)
                {
                    string kindJa = GetShortTypeTag(selected);
                    string bitText = BuildItemBitText(selected, comp, paramLookup, out _);
                    leftText = $"選択中: {selected.DisplayName}";
                    rightText = $"{kindJa} / {bitText}";
                    tooltip = $"{selected.DisplayName}（{kindJa} / {bitText}）";
                    isFocused = true;
                }
                else
                {
                    string pathText = BuildBreadcrumbPathText(state.Path);
                    leftText = pageCount > 1 && clampedPage > 0
                        ? $"階層: {pathText} > More ({clampedPage + 1}/{pageCount})"
                        : $"階層: {pathText}";
                    rightText = "左クリックで詳細 / 右クリックで即操作";
                    tooltip = pathText;
                }
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox, GUILayout.Height(24f)))
            {
                Rect accentRect = GUILayoutUtility.GetRect(4f, 16f, GUILayout.Width(4f), GUILayout.Height(16f));
                Color accentColor = isFocused
                    ? new Color(0.28f, 0.84f, 0.98f, 1f)
                    : new Color(0.45f, 0.52f, 0.62f, 0.55f);
                if (Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(accentRect, accentColor);
                }

                GUILayout.Label(new GUIContent(leftText, tooltip), _focusTitleStyle, GUILayout.ExpandWidth(true), GUILayout.Height(18f));
                GUILayout.Label(new GUIContent(rightText, tooltip), _focusSubStyle, GUILayout.ExpandWidth(false), GUILayout.Height(18f));
            }

            // 複数選択の案内（ホイールの下の案内文）
            GUILayout.Label(
                new GUIContent($"{ActionKeyName}+クリックで複数選択 / Shift+クリックで範囲", $"サブメニューを {ActionKeyName}+クリックすると、開かずに配下全部を選択に足します。Esc か中央クリックで解除。"),
                _slimInfoStyle,
                GUILayout.ExpandWidth(true),
                GUILayout.Height(15f));
        }

        /// <summary>複数選択の修飾キーの名前（Windows = Ctrl / Mac = Cmd。EditorGUI.actionKey と同じ）。</summary>
        public static string ActionKeyName => Application.platform == RuntimePlatform.OSXEditor ? "Cmd" : "Ctrl";

        private void DrawFooterBar(
            AvatarScanResult scan,
            int clampedPage,
            int pageCount,
            ExMenuWheelCallbacks callbacks,
            bool compact)
        {
            int unlinkedCount = Mathf.Max(0, scan.Parameters.Count - scan.MenuReferencedParamNames.Count);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                if (pageCount > 1)
                {
                    const string pagerTip = "ホイール内の More → / ◀ 前のページ と連動しています";
                    using (new EditorGUI.DisabledScope(clampedPage <= 0))
                    {
                        if (GUILayout.Button(new GUIContent("<", pagerTip), GUILayout.Width(24f), GUILayout.Height(20f)))
                        {
                            callbacks?.OnPageChanged?.Invoke(clampedPage - 1);
                        }
                    }

                    GUILayout.Label(new GUIContent($"{clampedPage + 1} / {pageCount}", pagerTip), EditorStyles.miniBoldLabel, GUILayout.Width(38f), GUILayout.Height(20f));

                    using (new EditorGUI.DisabledScope(clampedPage >= pageCount - 1))
                    {
                        if (GUILayout.Button(new GUIContent(">", pagerTip), GUILayout.Width(24f), GUILayout.Height(20f)))
                        {
                            callbacks?.OnPageChanged?.Invoke(clampedPage + 1);
                        }
                    }
                }

                GUILayout.FlexibleSpace();

                string unlinkedLabel = compact
                    ? $"メニュー外: {unlinkedCount}件 (一覧)"
                    : $"メニューに無いパラメータ: {unlinkedCount} 件（一覧で見る）";
                if (GUILayout.Button(unlinkedLabel, EditorStyles.miniButton, GUILayout.Height(20f)))
                {
                    callbacks?.OnSwitchToUnlinkedList?.Invoke();
                }
            }
        }

        private void HandleWheelEvents(
            Event evt,
            Rect canvasRect,
            ExMenuNode currentNode,
            ExParamManagerComponent comp,
            ExMenuWheelState state,
            Dictionary<string, ParameterSnapshot> paramLookup,
            ExMenuWheelCallbacks callbacks,
            int startIndex,
            int itemCount,
            bool hasBackSlot,
            bool hasMoreSlot,
            int clampedPage,
            int pageCount,
            int hoveredSlot)
        {
            int itemSlotOffset = hasBackSlot ? 1 : 0;

            if (evt.type == EventType.MouseDown && evt.button == 0 && canvasRect.Contains(evt.mousePosition))
            {
                if (hoveredSlot == -2)
                {
                    callbacks?.OnClearSelection?.Invoke();
                    evt.Use();
                    return;
                }

                if (hasBackSlot && hoveredSlot == 0)
                {
                    if (clampedPage > 0)
                    {
                        callbacks?.OnPageChanged?.Invoke(clampedPage - 1);
                    }
                    else
                    {
                        callbacks?.OnNavigateBack?.Invoke();
                    }
                    evt.Use();
                    return;
                }

                if (hasMoreSlot && hoveredSlot == itemSlotOffset + itemCount)
                {
                    int nextPage = clampedPage + 1 < pageCount ? clampedPage + 1 : 0;
                    callbacks?.OnPageChanged?.Invoke(nextPage);
                    evt.Use();
                    return;
                }

                int itemLocalIdx = hoveredSlot - itemSlotOffset;
                if (itemLocalIdx >= 0 && itemLocalIdx < itemCount)
                {
                    ExMenuItemEntry clicked = currentNode.Items[startIndex + itemLocalIdx];
                    bool actionKey = EditorGUI.actionKey; // Windows = Ctrl / Mac = Cmd
                    bool shift = evt.shift;
                    if ((actionKey || shift) && callbacks?.OnMultiSelectClick != null)
                    {
                        // 複数選択: サブメニューも開かずに選択へ足す（配下全部が対象）
                        callbacks.OnMultiSelectClick(clicked, BuildPageItemOrder(currentNode, startIndex, itemCount), actionKey, shift);
                    }
                    else if (clicked.IsSubMenu && clicked.SubMenuNode != null)
                    {
                        callbacks?.OnNavigateToNode?.Invoke(clicked.SubMenuNode);
                    }
                    else
                    {
                        callbacks?.OnSelectItem?.Invoke(clicked);
                    }
                    evt.Use();
                    return;
                }

                callbacks?.OnClearSelection?.Invoke();
                evt.Use();
                return;
            }

            bool isContextClick = (evt.type == EventType.ContextClick || (evt.type == EventType.MouseDown && evt.button == 1))
                && canvasRect.Contains(evt.mousePosition);
            if (isContextClick)
            {
                int itemLocalIdx = hoveredSlot - itemSlotOffset;
                if (itemLocalIdx >= 0 && itemLocalIdx < itemCount)
                {
                    ExMenuItemEntry entry = currentNode.Items[startIndex + itemLocalIdx];
                    ShowItemContextMenu(entry, comp, paramLookup, callbacks);
                    evt.Use();
                    return;
                }

                if (clampedPage > 0 || state.Path.Count > 1)
                {
                    var menu = new GenericMenu();
                    if (clampedPage > 0)
                    {
                        menu.AddItem(new GUIContent("前のページへ戻る"), false, () => callbacks?.OnPageChanged?.Invoke(clampedPage - 1));
                    }
                    if (state.Path.Count > 1)
                    {
                        menu.AddItem(new GUIContent("1 つ上の階層へ戻る"), false, () => callbacks?.OnNavigateBack?.Invoke());
                    }
                    menu.ShowAsContext();
                    evt.Use();
                }
            }
        }

        /// <summary>今見えているページのスライス順（項目 ID・戻る / More 枠は含まない）。Shift 範囲選択の並び。</summary>
        private static List<string> BuildPageItemOrder(ExMenuNode currentNode, int startIndex, int itemCount)
        {
            var order = new List<string>(itemCount);
            for (int i = 0; i < itemCount; i++)
            {
                int idx = startIndex + i;
                if (idx >= 0 && idx < currentNode.Items.Count)
                {
                    order.Add(currentNode.Items[idx].ItemId);
                }
            }
            return order;
        }

        private static void ShowItemContextMenu(
            ExMenuItemEntry entry,
            ExParamManagerComponent comp,
            Dictionary<string, ParameterSnapshot> paramLookup,
            ExMenuWheelCallbacks callbacks)
        {
            var menu = new GenericMenu();

            if (entry.IsSubMenu && entry.SubMenuNode != null)
            {
                menu.AddItem(new GUIContent("サブメニューを開く"), false, () => callbacks?.OnNavigateToNode?.Invoke(entry.SubMenuNode));
            }

            if (entry.ParameterNames.Count > 0
                && paramLookup.TryGetValue(entry.PrimaryParameterName, out ParameterSnapshot primary))
            {
                if (entry.IsSubMenu)
                {
                    menu.AddItem(new GUIContent("この項目のパラメータを見る"), false, () => callbacks?.OnSelectItem?.Invoke(entry));
                    menu.AddSeparator(string.Empty);
                }

                bool canEdit = comp != null && !primary.IsInternalParameter;
                ParameterRule curRule = comp != null ? comp.FindRule(primary.EffectiveName, primary.SourceComponent) : null;
                ParameterAction curAction = curRule != null ? curRule.action : ParameterAction.Keep;

                AddActionMenuItem(menu, $"そのまま ({primary.EffectiveName})", curAction == ParameterAction.Keep, canEdit, () => callbacks?.OnApplyParameterAction?.Invoke(primary, ParameterAction.Keep));
                AddActionMenuItem(menu, "削除 (0b)", curAction == ParameterAction.Remove, canEdit, () => callbacks?.OnApplyParameterAction?.Invoke(primary, ParameterAction.Remove));
                AddActionMenuItem(menu, "自分だけ (0b)", curAction == ParameterAction.MakeLocal, canEdit, () => callbacks?.OnApplyParameterAction?.Invoke(primary, ParameterAction.MakeLocal));

                if (primary.ValueKind != ParameterValueKind.Bool)
                {
                    bool canResize = canEdit && EnvironmentCapabilities.HasVrcSdk3106;
                    string resizeText = EnvironmentCapabilities.HasVrcSdk3106 ? "bit縮小 (実験)" : "bit縮小 (SDK 3.10.6+のみ)";
                    AddActionMenuItem(menu, resizeText, curAction == ParameterAction.ResizeBitWidth, canResize, () => callbacks?.OnApplyParameterAction?.Invoke(primary, ParameterAction.ResizeBitWidth));
                }
            }

            if (entry.TargetObject != null)
            {
                menu.AddSeparator(string.Empty);
                menu.AddItem(new GUIContent("メニューの場所を見る"), false, () => callbacks?.OnPingTarget?.Invoke(entry.TargetObject));
            }

            menu.ShowAsContext();
        }

        private static void AddActionMenuItem(GenericMenu menu, string label, bool on, bool enabled, GenericMenu.MenuFunction action)
        {
            if (enabled)
            {
                menu.AddItem(new GUIContent(label), on, action);
            }
            else
            {
                menu.AddDisabledItem(new GUIContent(label));
            }
        }

        private static int HitTestWheel(
            Vector2 mousePos,
            Vector2 center,
            float innerR,
            float outerR,
            float stepDeg,
            float firstStartDeg,
            int totalVisibleSlots,
            Rect canvasRect)
        {
            if (!canvasRect.Contains(mousePos))
            {
                return -1;
            }

            Vector2 rel = mousePos - center;
            float dist = rel.magnitude;
            if (dist <= innerR)
            {
                return -2;
            }

            if (dist > outerR)
            {
                return -1;
            }

            float deg = Mathf.Atan2(rel.y, rel.x) * Mathf.Rad2Deg;
            float shifted = Mathf.Repeat(deg - firstStartDeg, 360f);
            int idx = Mathf.FloorToInt(shifted / stepDeg);
            return idx >= 0 && idx < totalVisibleSlots ? idx : -1;
        }

        private static void DrawAnnularSlice(
            Vector2 center,
            float innerR,
            float outerR,
            float startDeg,
            float endDeg,
            Color color)
        {
            Handles.color = color;
            float step = (endDeg - startDeg) / ArcSegmentsPerSlice;
            for (int i = 0; i < ArcSegmentsPerSlice; i++)
            {
                float r0 = (startDeg + i * step) * Mathf.Deg2Rad;
                float r1 = (startDeg + (i + 1) * step) * Mathf.Deg2Rad;
                Vector3 o0 = center + new Vector2(Mathf.Cos(r0), Mathf.Sin(r0)) * outerR;
                Vector3 o1 = center + new Vector2(Mathf.Cos(r1), Mathf.Sin(r1)) * outerR;
                Vector3 i1 = center + new Vector2(Mathf.Cos(r1), Mathf.Sin(r1)) * innerR;
                Vector3 i0 = center + new Vector2(Mathf.Cos(r0), Mathf.Sin(r0)) * innerR;
                // 凸四角形として描画（凹多角形は DrawAAConvexPolygon で崩れるため分割する）
                Handles.DrawAAConvexPolygon(o0, o1, i1, i0);
            }
        }

        private static void DrawSliceArcBorder(
            Vector2 center,
            float radius,
            float startDeg,
            float endDeg,
            Color color,
            float width)
        {
            Handles.color = color;
            var pts = new Vector3[ArcSegmentsPerSlice + 1];
            float step = (endDeg - startDeg) / ArcSegmentsPerSlice;
            for (int i = 0; i <= ArcSegmentsPerSlice; i++)
            {
                float rad = (startDeg + i * step) * Mathf.Deg2Rad;
                pts[i] = center + new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * radius;
            }
            Handles.DrawAAPolyLine(width, pts);
        }

        private static void DrawFullCircleBorder(Vector2 center, float radius, Color color, float width)
        {
            Handles.color = color;
            var pts = new Vector3[FullCircleSegments + 1];
            float step = 360f / FullCircleSegments;
            for (int i = 0; i <= FullCircleSegments; i++)
            {
                float rad = (i * step) * Mathf.Deg2Rad;
                pts[i] = center + new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * radius;
            }
            Handles.DrawAAPolyLine(width, pts);
        }

        private static Color ResolveSliceColor(
            ExMenuItemEntry entry,
            bool isBackSlot,
            bool isMoreSlot,
            bool isHovered,
            ExParamManagerComponent comp,
            Dictionary<string, ParameterSnapshot> paramLookup,
            out bool isPaused,
            out bool isHiddenOnBuild)
        {
            isPaused = false;
            isHiddenOnBuild = false;
            Color c;

            if (isBackSlot)
            {
                c = new Color(0.16f, 0.22f, 0.30f, 0.98f);
            }
            else if (isMoreSlot)
            {
                c = new Color(0.12f, 0.24f, 0.30f, 0.96f);
            }
            else if (entry == null)
            {
                c = new Color(0.08f, 0.10f, 0.13f, 0.42f);
            }
            else if (entry.IsSubMenu)
            {
                c = HasAnyActiveChangeInSubmenu(entry.SubMenuNode, comp, paramLookup)
                    ? new Color(0.14f, 0.27f, 0.38f, 0.98f)
                    : new Color(0.11f, 0.20f, 0.28f, 0.96f);
                isHiddenOnBuild = IsHiddenOnBuild(entry, comp, paramLookup);
            }
            else
            {
                c = ResolveLeafItemActionColor(entry, comp, paramLookup, out isPaused, out isHiddenOnBuild);
            }

            if (isHovered && (entry != null || isBackSlot || isMoreSlot))
            {
                c = new Color(
                    Mathf.Clamp01(c.r + 0.10f),
                    Mathf.Clamp01(c.g + 0.10f),
                    Mathf.Clamp01(c.b + 0.10f),
                    c.a);
            }

            return c;
        }

        private static Color ResolveLeafItemActionColor(
            ExMenuItemEntry entry,
            ExParamManagerComponent comp,
            Dictionary<string, ParameterSnapshot> paramLookup,
            out bool isPaused,
            out bool isHiddenOnBuild)
        {
            isPaused = false;
            isHiddenOnBuild = false;

            if (comp == null || entry.ParameterNames.Count == 0)
            {
                return new Color(0.11f, 0.15f, 0.21f, 0.96f);
            }

            bool anyRemove = false;
            bool anyLocal = false;
            bool anyResize = false;
            bool anyPaused = false;

            for (int i = 0; i < entry.ParameterNames.Count; i++)
            {
                if (!paramLookup.TryGetValue(entry.ParameterNames[i], out ParameterSnapshot p) || p.IsInternalParameter)
                {
                    continue;
                }

                ParameterRule rule = comp.FindRule(p.EffectiveName, p.SourceComponent);
                if (rule == null || rule.action == ParameterAction.Keep)
                {
                    continue;
                }

                if (rule.disabled || !comp.enabledOnBuild)
                {
                    anyPaused = true;
                }

                switch (rule.action)
                {
                    case ParameterAction.Remove:
                        anyRemove = true;
                        if (rule.hideMenuControlsOnRemove && !rule.disabled && comp.enabledOnBuild)
                        {
                            isHiddenOnBuild = true;
                        }
                        break;
                    case ParameterAction.MakeLocal:
                        anyLocal = true;
                        break;
                    case ParameterAction.ResizeBitWidth:
                        anyResize = true;
                        break;
                }
            }

            isPaused = anyPaused;
            if (anyRemove) return new Color(0.42f, 0.14f, 0.17f, isPaused ? 0.72f : 0.96f);
            if (anyLocal) return new Color(0.14f, 0.30f, 0.50f, isPaused ? 0.72f : 0.96f);
            if (anyResize) return new Color(0.34f, 0.19f, 0.46f, isPaused ? 0.72f : 0.96f);
            return new Color(0.11f, 0.15f, 0.21f, 0.96f);
        }

        private static bool HasAnyActiveChangeInSubmenu(
            ExMenuNode node,
            ExParamManagerComponent comp,
            Dictionary<string, ParameterSnapshot> paramLookup)
        {
            if (node == null || comp == null || !comp.enabledOnBuild)
            {
                return false;
            }

            for (int i = 0; i < node.UniqueParameterNames.Count; i++)
            {
                if (!paramLookup.TryGetValue(node.UniqueParameterNames[i], out ParameterSnapshot p) || p.IsInternalParameter)
                {
                    continue;
                }

                ParameterRule rule = comp.FindRule(p.EffectiveName, p.SourceComponent);
                if (rule != null && rule.action != ParameterAction.Keep && !rule.disabled)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsHiddenOnBuild(
            ExMenuItemEntry entry,
            ExParamManagerComponent comp,
            Dictionary<string, ParameterSnapshot> paramLookup)
        {
            if (entry == null || comp == null || !comp.enabledOnBuild)
            {
                return false;
            }

            if (entry.IsSubMenu && comp.pruneEmptySubMenus && entry.SubMenuNode != null && entry.SubMenuNode.Items.Count > 0)
            {
                for (int i = 0; i < entry.SubMenuNode.Items.Count; i++)
                {
                    if (!IsHiddenOnBuild(entry.SubMenuNode.Items[i], comp, paramLookup))
                    {
                        return false;
                    }
                }
                return true;
            }

            if (entry.ParameterNames.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < entry.ParameterNames.Count; i++)
            {
                if (!paramLookup.TryGetValue(entry.ParameterNames[i], out ParameterSnapshot p) || p.IsInternalParameter)
                {
                    return false;
                }

                ParameterRule r = comp.FindRule(p.EffectiveName, p.SourceComponent);
                if (r == null || r.disabled || r.action != ParameterAction.Remove || !r.hideMenuControlsOnRemove)
                {
                    return false;
                }
            }

            return true;
        }

        public static int ComputeNodeAfterBits(
            ExMenuNode node,
            ExParamManagerComponent comp,
            Dictionary<string, ParameterSnapshot> paramLookup)
        {
            if (node == null)
            {
                return 0;
            }

            int after = 0;
            for (int i = 0; i < node.UniqueParameterNames.Count; i++)
            {
                if (paramLookup.TryGetValue(node.UniqueParameterNames[i], out ParameterSnapshot p))
                {
                    ParameterRule rule = comp != null ? comp.FindRule(p.EffectiveName, p.SourceComponent) : null;
                    after += ExParamManagerWindow.EstimateSingleAfterBit(comp, p, rule);
                }
            }
            return after;
        }

        private static string BuildItemBitText(
            ExMenuItemEntry entry,
            ExParamManagerComponent comp,
            Dictionary<string, ParameterSnapshot> paramLookup,
            out bool hasReduction)
        {
            hasReduction = false;
            if (entry.IsSubMenu && entry.SubMenuNode != null)
            {
                int before = entry.SubMenuNode.TotalBeforeBits;
                int after = ComputeNodeAfterBits(entry.SubMenuNode, comp, paramLookup);
                hasReduction = after < before;
                return hasReduction ? $"📁 {before}→{after}b" : $"📁 {before}b";
            }

            if (entry.ParameterNames.Count == 0)
            {
                return "0b";
            }

            int sumBefore = 0;
            int sumAfter = 0;
            for (int i = 0; i < entry.ParameterNames.Count; i++)
            {
                if (paramLookup.TryGetValue(entry.ParameterNames[i], out ParameterSnapshot p))
                {
                    ParameterRule rule = comp != null ? comp.FindRule(p.EffectiveName, p.SourceComponent) : null;
                    sumBefore += p.EffectiveBitCost;
                    sumAfter += ExParamManagerWindow.EstimateSingleAfterBit(comp, p, rule);
                }
            }

            hasReduction = sumAfter < sumBefore;
            return hasReduction ? $"{sumBefore}→{sumAfter}b" : $"{sumBefore}b";
        }

        private static string BuildHoveredTooltip(
            ExMenuNode currentNode,
            ExParamManagerComponent comp,
            Dictionary<string, ParameterSnapshot> paramLookup,
            int startIndex,
            int itemCount,
            bool hasBackSlot,
            bool hasMoreSlot,
            int clampedPage,
            int pageCount,
            int hoveredSlot)
        {
            int itemSlotOffset = hasBackSlot ? 1 : 0;

            if (hoveredSlot == -2)
            {
                return $"{currentNode.Title}\nクリックで選択を解除（右パネルに表示中すべてを表示）";
            }

            if (hasBackSlot && hoveredSlot == 0)
            {
                return clampedPage > 0
                    ? $"前のページへ戻る（{clampedPage}/{pageCount}）"
                    : "戻る\nクリックで 1 つ上の階層へ戻る";
            }

            if (hasMoreSlot && hoveredSlot == itemSlotOffset + itemCount)
            {
                return $"More →\nクリックで次のページへ（{clampedPage + 2}/{pageCount}）";
            }

            int itemLocalIdx = hoveredSlot - itemSlotOffset;
            if (itemLocalIdx >= 0 && itemLocalIdx < itemCount)
            {
                ExMenuItemEntry entry = currentNode.Items[startIndex + itemLocalIdx];
                string kindJa = GetShortTypeTag(entry);
                string paramLine = entry.ParameterNames.Count > 0
                    ? "パラメータ: " + string.Join(", ", entry.ParameterNames)
                    : "パラメータなし (0 bit)";
                string bitLine = BuildItemBitText(entry, comp, paramLookup, out _);
                string hint = entry.IsSubMenu ? "左クリックでサブメニューを開く / 右クリックでメニュー" : "左クリックで詳細・削減操作 / 右クリックで即切替";
                string multiHint = entry.IsSubMenu
                    ? $"{ActionKeyName}+クリックで開かずに配下全部を選択 / Shift+クリックで範囲"
                    : $"{ActionKeyName}+クリックで複数選択 / Shift+クリックで範囲";
                return $"{entry.DisplayName} [{kindJa}]\n{paramLine} ({bitLine})\n{hint}\n{multiHint}";
            }

            return string.Empty;
        }

        private static string GetShortTypeTag(ExMenuItemEntry entry)
        {
            switch ((VRCExpressionsMenu.Control.ControlType)entry.ControlType)
            {
                case VRCExpressionsMenu.Control.ControlType.Button: return "ボタン";
                case VRCExpressionsMenu.Control.ControlType.Toggle: return "トグル";
                case VRCExpressionsMenu.Control.ControlType.SubMenu: return "サブメニュー";
                case VRCExpressionsMenu.Control.ControlType.TwoAxisPuppet: return "2軸";
                case VRCExpressionsMenu.Control.ControlType.FourAxisPuppet: return "4軸";
                case VRCExpressionsMenu.Control.ControlType.RadialPuppet: return "スライダー";
                default: return "項目";
            }
        }

        private static void DrawControlTypeBadgeOrGlyph(PendingGlyphOverlay overlay)
        {
            Color glyphColor = ResolveControlTypeColor(overlay.ControlType);
            glyphColor.a *= overlay.Alpha;
            Vector2 c = overlay.Center;

            if (overlay.IsCornerBadge)
            {
                float badgeRadius = overlay.Size * 0.54f;
                Handles.color = new Color(0.06f, 0.09f, 0.14f, 0.96f * overlay.Alpha);
                Handles.DrawSolidDisc(c, Vector3.forward, badgeRadius);
                DrawFullCircleBorder(c, badgeRadius, new Color(glyphColor.r, glyphColor.g, glyphColor.b, 0.88f * overlay.Alpha), 1.3f);
            }

            float s = overlay.IsCornerBadge ? overlay.Size * 0.34f : overlay.Size * 0.42f;
            float lineW = overlay.IsCornerBadge ? 1.4f : 1.8f;
            Handles.color = glyphColor;

            switch (overlay.ControlType)
            {
                case VRCExpressionsMenu.Control.ControlType.SubMenu:
                {
                    Vector3 p0 = new Vector3(c.x - s * 0.85f, c.y - s * 0.65f, 0f);
                    Vector3 p1 = new Vector3(c.x - s * 0.25f, c.y - s * 0.65f, 0f);
                    Vector3 p2 = new Vector3(c.x - s * 0.05f, c.y - s * 0.35f, 0f);
                    Vector3 p3 = new Vector3(c.x + s * 0.85f, c.y - s * 0.35f, 0f);
                    Vector3 p4 = new Vector3(c.x + s * 0.85f, c.y + s * 0.65f, 0f);
                    Vector3 p5 = new Vector3(c.x - s * 0.85f, c.y + s * 0.65f, 0f);
                    Handles.DrawAAPolyLine(lineW, p0, p1, p2, p3, p4, p5, p0);
                    break;
                }

                case VRCExpressionsMenu.Control.ControlType.Toggle:
                {
                    float halfW = s * 0.92f;
                    float halfH = s * 0.48f;
                    Vector2 leftCenter = new Vector2(c.x - halfW + halfH, c.y);
                    Vector2 rightCenter = new Vector2(c.x + halfW - halfH, c.y);
                    DrawArcWithSegments(leftCenter, halfH, 90f, 270f, glyphColor, lineW, 8);
                    DrawArcWithSegments(rightCenter, halfH, -90f, 90f, glyphColor, lineW, 8);
                    Handles.color = glyphColor;
                    Handles.DrawAAPolyLine(lineW, new Vector2(leftCenter.x, c.y - halfH), new Vector2(rightCenter.x, c.y - halfH));
                    Handles.DrawAAPolyLine(lineW, new Vector2(leftCenter.x, c.y + halfH), new Vector2(rightCenter.x, c.y + halfH));
                    Handles.DrawSolidDisc(rightCenter, Vector3.forward, Mathf.Max(1.4f, halfH * 0.64f));
                    break;
                }

                case VRCExpressionsMenu.Control.ControlType.RadialPuppet:
                {
                    DrawArcWithSegments(c, s * 0.78f, 135f, 405f, glyphColor, lineW, 14);
                    Handles.color = glyphColor;
                    Handles.DrawSolidDisc(c, Vector3.forward, Mathf.Max(1.2f, s * 0.18f));
                    float needleRad = -45f * Mathf.Deg2Rad;
                    Handles.DrawAAPolyLine(lineW, c, c + new Vector2(Mathf.Cos(needleRad), Mathf.Sin(needleRad)) * (s * 0.64f));
                    break;
                }

                case VRCExpressionsMenu.Control.ControlType.TwoAxisPuppet:
                case VRCExpressionsMenu.Control.ControlType.FourAxisPuppet:
                {
                    float arm = s * 0.82f;
                    float head = s * 0.28f;
                    Handles.DrawAAPolyLine(lineW, new Vector2(c.x - arm, c.y), new Vector2(c.x + arm, c.y));
                    Handles.DrawAAPolyLine(lineW, new Vector2(c.x, c.y - arm), new Vector2(c.x, c.y + arm));
                    Handles.DrawAAPolyLine(lineW, new Vector2(c.x - head, c.y - arm + head), new Vector2(c.x, c.y - arm), new Vector2(c.x + head, c.y - arm + head));
                    Handles.DrawAAPolyLine(lineW, new Vector2(c.x - head, c.y + arm - head), new Vector2(c.x, c.y + arm), new Vector2(c.x + head, c.y + arm - head));
                    Handles.DrawAAPolyLine(lineW, new Vector2(c.x - arm + head, c.y - head), new Vector2(c.x - arm, c.y), new Vector2(c.x - arm + head, c.y + head));
                    Handles.DrawAAPolyLine(lineW, new Vector2(c.x + arm - head, c.y - head), new Vector2(c.x + arm, c.y), new Vector2(c.x + arm - head, c.y + head));
                    break;
                }

                default:
                {
                    DrawFullCircleBorder(c, s * 0.76f, glyphColor, lineW);
                    Handles.color = glyphColor;
                    Handles.DrawSolidDisc(c, Vector3.forward, Mathf.Max(1.6f, s * 0.34f));
                    break;
                }
            }
        }

        private static Color ResolveControlTypeColor(VRCExpressionsMenu.Control.ControlType controlType)
        {
            switch (controlType)
            {
                case VRCExpressionsMenu.Control.ControlType.SubMenu:
                    return new Color(0.42f, 0.92f, 1f, 1f);
                case VRCExpressionsMenu.Control.ControlType.Toggle:
                    return new Color(0.55f, 0.96f, 0.72f, 1f);
                case VRCExpressionsMenu.Control.ControlType.RadialPuppet:
                    return new Color(1f, 0.80f, 0.40f, 1f);
                case VRCExpressionsMenu.Control.ControlType.TwoAxisPuppet:
                case VRCExpressionsMenu.Control.ControlType.FourAxisPuppet:
                    return new Color(0.82f, 0.68f, 1f, 1f);
                default:
                    return new Color(0.92f, 0.96f, 1f, 1f);
            }
        }

        private static void DrawArcWithSegments(
            Vector2 center,
            float radius,
            float startDeg,
            float endDeg,
            Color color,
            float width,
            int segments)
        {
            Handles.color = color;
            var pts = new Vector3[segments + 1];
            float step = (endDeg - startDeg) / segments;
            for (int i = 0; i <= segments; i++)
            {
                float rad = (startDeg + i * step) * Mathf.Deg2Rad;
                pts[i] = center + new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * radius;
            }
            Handles.DrawAAPolyLine(width, pts);
        }

        private static ExMenuItemEntry FindSelectedItemInNode(ExMenuNode node, string selectedItemId)
        {
            if (node == null || string.IsNullOrEmpty(selectedItemId))
            {
                return null;
            }

            for (int i = 0; i < node.Items.Count; i++)
            {
                if (string.Equals(node.Items[i].ItemId, selectedItemId, StringComparison.Ordinal))
                {
                    return node.Items[i];
                }
            }

            return null;
        }

        private static string BuildBreadcrumbPathText(List<ExMenuNode> path)
        {
            if (path == null || path.Count == 0)
            {
                return string.Empty;
            }

            var parts = new string[path.Count];
            for (int i = 0; i < path.Count; i++)
            {
                parts[i] = path[i].Title;
            }
            return string.Join(" > ", parts);
        }

        private string FitTextToWidth(GUIStyle style, string text, float maxWidth, int maxLines)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            if (style == null || maxWidth <= 8f)
            {
                return Truncate(text, 8);
            }

            int widthKey = Mathf.RoundToInt(maxWidth);
            var cacheKey = (text, widthKey, maxLines);
            if (_fitTextCache.TryGetValue(cacheKey, out string cached))
            {
                return cached;
            }

            float Measure(string s) => style.CalcSize(new GUIContent(s)).x;
            string result = maxLines <= 1
                ? TruncateToWidth(text, Measure, maxWidth)
                : SplitBalancedTwoLines(text, Measure, maxWidth);

            if (_fitTextCache.Count >= MaxFitTextCacheEntries)
            {
                _fitTextCache.Clear();
            }
            _fitTextCache[cacheKey] = result;
            return result;
        }

        public static string SplitBalancedTwoLines(string text, Func<string, float> measureWidth, float maxWidth)
        {
            if (string.IsNullOrEmpty(text) || measureWidth == null || maxWidth <= 8f)
            {
                return text ?? string.Empty;
            }

            if (measureWidth(text) <= maxWidth)
            {
                return text;
            }

            int maxFirstLen = TakePrefixLengthFitting(text, measureWidth, maxWidth);
            if (maxFirstLen >= text.Length)
            {
                return text;
            }

            int splitIdx = -1;
            int minSearch = Mathf.Max(1, maxFirstLen / 2);
            for (int i = maxFirstLen; i >= minSearch; i--)
            {
                char prev = text[i - 1];
                char cur = text[i];
                if (cur == ' ' || prev == ' ' || prev == '_' || prev == '-' || prev == '/' || (char.IsLower(prev) && char.IsUpper(cur)))
                {
                    splitIdx = i;
                    break;
                }
            }

            if (splitIdx < 0)
            {
                if (text.Length - maxFirstLen <= 2 && text.Length >= 5)
                {
                    splitIdx = Mathf.Max(1, Mathf.Min(maxFirstLen, (text.Length + 1) / 2));
                }
                else
                {
                    splitIdx = maxFirstLen;
                }
            }

            string line1 = text.Substring(0, splitIdx).TrimEnd();
            if (string.IsNullOrEmpty(line1))
            {
                line1 = text.Substring(0, maxFirstLen);
                splitIdx = maxFirstLen;
            }

            string rest = text.Substring(splitIdx).TrimStart();
            if (string.IsNullOrEmpty(rest))
            {
                return line1;
            }

            string line2 = TruncateToWidth(rest, measureWidth, maxWidth);
            return line1 + "\n" + line2;
        }

        private static string TruncateToWidth(string text, Func<string, float> measureWidth, float maxWidth)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            if (measureWidth(text) <= maxWidth)
            {
                return text;
            }

            const string ellipsis = "…";
            float avail = Mathf.Max(4f, maxWidth - measureWidth(ellipsis));
            int len = TakePrefixLengthFitting(text, measureWidth, avail);
            if (len <= 0)
            {
                return ellipsis;
            }

            return text.Substring(0, len) + ellipsis;
        }

        private static int TakePrefixLengthFitting(string text, Func<string, float> measureWidth, float maxWidth)
        {
            int low = 0;
            int high = text.Length;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                float w = measureWidth(text.Substring(0, mid));
                if (w <= maxWidth)
                {
                    low = mid;
                }
                else
                {
                    high = mid - 1;
                }
            }
            return Mathf.Max(1, low);
        }

        private static string Truncate(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLen)
            {
                return text ?? string.Empty;
            }

            return text.Substring(0, Mathf.Max(1, maxLen - 1)) + "…";
        }
    }
}
