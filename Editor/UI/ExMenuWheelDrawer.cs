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
    }

    /// <summary>
    /// VRChat 実機風の 8 枠円形 Expression Menu ホイールを IMGUI + Handles で描画するドロワー。
    /// </summary>
    public sealed class ExMenuWheelDrawer
    {
        private const int ArcSegmentsPerSlice = 10;

        // ドメインリロード対策のため GUIStyle はすべて NonSerialized
        [NonSerialized] private GUIStyle _sliceNameStyle;
        [NonSerialized] private GUIStyle _sliceTypeStyle;
        [NonSerialized] private GUIStyle _sliceBitStyle;
        [NonSerialized] private GUIStyle _sliceBitSavedStyle;
        [NonSerialized] private GUIStyle _hubTitleStyle;
        [NonSerialized] private GUIStyle _hubSubStyle;
        [NonSerialized] private GUIStyle _breadcrumbActiveStyle;

        private void EnsureStyles()
        {
            if (_sliceNameStyle != null
                && _sliceTypeStyle != null
                && _sliceBitStyle != null
                && _sliceBitSavedStyle != null
                && _hubTitleStyle != null
                && _hubSubStyle != null
                && _breadcrumbActiveStyle != null)
            {
                return;
            }

            _sliceNameStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                clipping = TextClipping.Clip,
                normal = { textColor = new Color(0.95f, 0.96f, 0.98f, 1f) },
                hover = { textColor = new Color(0.95f, 0.96f, 0.98f, 1f) },
            };

            _sliceTypeStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 10,
                normal = { textColor = new Color(0.76f, 0.80f, 0.86f, 1f) },
            };

            _sliceBitStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 10,
                normal = { textColor = new Color(0.86f, 0.90f, 0.95f, 1f) },
            };

            _sliceBitSavedStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 10,
                normal = { textColor = new Color(0.45f, 0.94f, 0.62f, 1f) },
            };

            _hubTitleStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                clipping = TextClipping.Clip,
                normal = { textColor = new Color(0.95f, 0.97f, 1f, 1f) },
            };

            _hubSubStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                normal = { textColor = new Color(0.74f, 0.86f, 0.98f, 1f) },
            };

            _breadcrumbActiveStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = EditorGUIUtility.isProSkin ? new Color(0.95f, 0.96f, 0.98f, 1f) : new Color(0.10f, 0.12f, 0.16f, 1f) },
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
            GUILayoutOption heightOpt = maxHeight > 0f
                ? GUILayout.Height(maxHeight)
                : GUILayout.ExpandHeight(true);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(paneWidth), heightOpt))
            {
                DrawBreadcrumbBar(state, callbacks);

                if (scan.VrcFuryComponentCount > 0)
                {
                    EditorGUILayout.HelpBox(
                        $"VRCFury コンポーネントを {scan.VrcFuryComponentCount} 件検出（VRCFury 由来の動的メニューは Edit Mode 表示対象外です）",
                        MessageType.Info);
                }

                if (currentNode.TruncatedByCycleOrDepth)
                {
                    EditorGUILayout.HelpBox("循環参照または深さ上限（16階層）により一部展開を省略しました。", MessageType.Warning);
                }

                int totalItems = currentNode.Items.Count;
                int pageCount = ExMenuPaginationHelper.GetPageCount(totalItems);
                int clampedPage = Mathf.Clamp(state.PageIndex, 0, pageCount - 1);
                ExMenuPaginationHelper.GetPageSlice(totalItems, clampedPage, out int startIndex, out int itemCount, out bool hasMoreSlot);

                if (totalItems == 0)
                {
                    DrawEmptyMenuArea(state.Path.Count > 1, callbacks);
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
                        hasMoreSlot,
                        clampedPage,
                        pageCount);
                }

                DrawFooterBar(scan, clampedPage, pageCount, callbacks, paneWidth < 460f);
            }
        }

        private void DrawBreadcrumbBar(ExMenuWheelState state, ExMenuWheelCallbacks callbacks)
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                using (new EditorGUI.DisabledScope(state.Path.Count <= 1))
                {
                    if (GUILayout.Button("← 戻る", EditorStyles.toolbarButton, GUILayout.Width(54f)))
                    {
                        callbacks?.OnNavigateBack?.Invoke();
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

            float outerR = Mathf.Max(68f, size * 0.45f);
            float innerR = outerR * 0.34f;
            Vector2 center = canvasRect.center;

            int totalVisibleSlots = itemCount + (hasMoreSlot ? 1 : 0);
            int slotCount = Mathf.Clamp(totalVisibleSlots, 4, 8);
            float stepDeg = 360f / slotCount;
            float firstStartDeg = -90f - stepDeg * 0.5f;

            Event evt = Event.current;
            int hoveredSlot = HitTestWheel(evt.mousePosition, center, innerR, outerR, stepDeg, firstStartDeg, totalVisibleSlots, canvasRect);
            if (evt.type == EventType.MouseMove || evt.type == EventType.Repaint)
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
                    hasMoreSlot,
                    slotCount,
                    hoveredSlot);
            }

            // ツールチップ表示
            string tooltip = BuildHoveredTooltip(currentNode, comp, paramLookup, startIndex, itemCount, hasMoreSlot, hoveredSlot, state.Path.Count > 1);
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
            bool hasMoreSlot,
            int slotCount,
            int hoveredSlot)
        {
            Color prevHandlesColor = Handles.color;
            Handles.BeginGUI();
            try
            {
                int selectedSliceIndex = -1;

                for (int i = 0; i < slotCount; i++)
                {
                    float aStart = firstStartDeg + i * stepDeg;
                    float aEnd = aStart + stepDeg;

                    bool isMoreSlot = hasMoreSlot && i == itemCount;
                    bool isItemSlot = i < itemCount;
                    ExMenuItemEntry entry = isItemSlot ? currentNode.Items[startIndex + i] : null;
                    bool isSelected = entry != null && string.Equals(entry.ItemId, state.SelectedItemId, StringComparison.Ordinal);
                    if (isSelected)
                    {
                        selectedSliceIndex = i;
                    }

                    Color fillColor = ResolveSliceColor(entry, isMoreSlot, hoveredSlot == i, comp, paramLookup, out bool isPaused, out bool isHiddenOnBuild);
                    DrawAnnularSlice(center, innerR, outerR, aStart, aEnd, fillColor);

                    if (isPaused)
                    {
                        DrawSliceArcBorder(center, outerR - 1.5f, aStart + 1f, aEnd - 1f, new Color(0.95f, 0.78f, 0.28f, 0.95f), 2f);
                    }
                    else if (isHiddenOnBuild)
                    {
                        DrawSliceArcBorder(center, outerR - 1.5f, aStart + 1f, aEnd - 1f, new Color(0.92f, 0.36f, 0.36f, 0.85f), 1.5f);
                    }
                }

                // 境界線とリング枠
                Handles.color = new Color(0.85f, 0.90f, 0.98f, 0.28f);
                Handles.DrawWireDisc(center, Vector3.forward, outerR);
                for (int i = 0; i < slotCount; i++)
                {
                    float rad = (firstStartDeg + i * stepDeg) * Mathf.Deg2Rad;
                    Vector2 dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
                    Handles.DrawAAPolyLine(1.5f, center + dir * innerR, center + dir * outerR);
                }

                // 選択スライスの強調枠は最前面に描く
                if (selectedSliceIndex >= 0)
                {
                    float sStart = firstStartDeg + selectedSliceIndex * stepDeg;
                    float sEnd = sStart + stepDeg;
                    Color selColor = new Color(0.45f, 0.85f, 1f, 1f);
                    DrawSliceArcBorder(center, outerR, sStart, sEnd, selColor, 3f);
                    DrawSliceArcBorder(center, innerR, sStart, sEnd, selColor, 2.5f);
                    float r0 = sStart * Mathf.Deg2Rad;
                    float r1 = sEnd * Mathf.Deg2Rad;
                    Handles.color = selColor;
                    Handles.DrawAAPolyLine(2.5f, center + new Vector2(Mathf.Cos(r0), Mathf.Sin(r0)) * innerR, center + new Vector2(Mathf.Cos(r0), Mathf.Sin(r0)) * outerR);
                    Handles.DrawAAPolyLine(2.5f, center + new Vector2(Mathf.Cos(r1), Mathf.Sin(r1)) * innerR, center + new Vector2(Mathf.Cos(r1), Mathf.Sin(r1)) * outerR);
                }

                // 中央ハブ円
                Color hubBg = hoveredSlot == -2
                    ? new Color(0.24f, 0.31f, 0.42f, 0.98f)
                    : new Color(0.15f, 0.17f, 0.21f, 0.98f);
                Handles.color = hubBg;
                Handles.DrawSolidDisc(center, Vector3.forward, innerR);
                Handles.color = hoveredSlot == -2
                    ? new Color(0.55f, 0.82f, 1f, 0.95f)
                    : new Color(0.85f, 0.90f, 0.98f, 0.45f);
                Handles.DrawWireDisc(center, Vector3.forward, innerR);
            }
            finally
            {
                Handles.EndGUI();
                Handles.color = prevHandlesColor;
            }

            // 各スライスのラベル・アイコン・bit バッジ描画
            float midR = Mathf.Lerp(innerR, outerR, 0.54f);
            float labelW = Mathf.Clamp(outerR * 0.56f, 48f, 92f);
            float iconSize = outerR < 96f ? 15f : 22f;

            for (int i = 0; i < itemCount; i++)
            {
                ExMenuItemEntry entry = currentNode.Items[startIndex + i];
                float centerRad = (firstStartDeg + (i + 0.5f) * stepDeg) * Mathf.Deg2Rad;
                Vector2 slotCenter = center + new Vector2(Mathf.Cos(centerRad), Mathf.Sin(centerRad)) * midR;
                DrawSliceContent(entry, slotCenter, labelW, iconSize, comp, paramLookup);
            }

            if (hasMoreSlot)
            {
                float centerRad = (firstStartDeg + (itemCount + 0.5f) * stepDeg) * Mathf.Deg2Rad;
                Vector2 slotCenter = center + new Vector2(Mathf.Cos(centerRad), Mathf.Sin(centerRad)) * midR;
                Rect moreTitleRect = new Rect(slotCenter.x - labelW * 0.5f, slotCenter.y - 16f, labelW, 18f);
                Rect moreSubRect = new Rect(slotCenter.x - labelW * 0.5f, slotCenter.y + 2f, labelW, 14f);
                GUI.Label(moreTitleRect, "More →", _sliceNameStyle);
                GUI.Label(moreSubRect, "次のページ", _sliceTypeStyle);
            }

            // 中央ハブのテキスト描画
            DrawCenterHubText(currentNode, comp, paramLookup, center, innerR, state.Path.Count > 1);
        }

        private void DrawSliceContent(
            ExMenuItemEntry entry,
            Vector2 slotCenter,
            float labelW,
            float iconSize,
            ExParamManagerComponent comp,
            Dictionary<string, ParameterSnapshot> paramLookup)
        {
            float yCursor = slotCenter.y - (iconSize * 0.5f + 13f);
            if (entry.Icon != null)
            {
                Rect iconRect = new Rect(slotCenter.x - iconSize * 0.5f, yCursor, iconSize, iconSize);
                GUI.DrawTexture(iconRect, entry.Icon, ScaleMode.ScaleToFit);
                yCursor += iconSize + 1f;
            }
            else
            {
                string typeTag = GetShortTypeTag(entry);
                Rect typeRect = new Rect(slotCenter.x - labelW * 0.5f, yCursor + 2f, labelW, 14f);
                GUI.Label(typeRect, typeTag, _sliceTypeStyle);
                yCursor += 15f;
            }

            string shortName = Truncate(entry.DisplayName, labelW < 64f ? 7 : 11);
            Rect nameRect = new Rect(slotCenter.x - labelW * 0.5f, yCursor, labelW, 16f);
            GUI.Label(nameRect, shortName, _sliceNameStyle);

            if (IsHiddenOnBuild(entry, comp, paramLookup))
            {
                float strikeW = Mathf.Min(labelW - 8f, Mathf.Max(18f, shortName.Length * 7f));
                EditorGUI.DrawRect(new Rect(slotCenter.x - strikeW * 0.5f, yCursor + 8f, strikeW, 1.5f), new Color(1f, 0.72f, 0.72f, 0.9f));
            }
            yCursor += 15f;

            string bitLabel = BuildItemBitText(entry, comp, paramLookup, out bool hasReduction);
            Rect bitRect = new Rect(slotCenter.x - labelW * 0.5f, yCursor, labelW, 14f);
            GUI.Label(bitRect, bitLabel, hasReduction ? _sliceBitSavedStyle : _sliceBitStyle);
        }

        private void DrawCenterHubText(
            ExMenuNode currentNode,
            ExParamManagerComponent comp,
            Dictionary<string, ParameterSnapshot> paramLookup,
            Vector2 center,
            float innerR,
            bool isSubMenu)
        {
            float boxW = innerR * 1.7f;
            int afterBits = ComputeNodeAfterBits(currentNode, comp, paramLookup);
            string bitText = currentNode.TotalBeforeBits != afterBits
                ? $"{currentNode.TotalBeforeBits}b → {afterBits}b"
                : $"配下 {currentNode.TotalBeforeBits}b";

            string hubTitle = Truncate(currentNode.Title, innerR < 42f ? 7 : 10);
            if (isSubMenu)
            {
                GUI.Label(new Rect(center.x - boxW * 0.5f, center.y - 21f, boxW, 14f), "▲ 戻る", _sliceTypeStyle);
                GUI.Label(new Rect(center.x - boxW * 0.5f, center.y - 8f, boxW, 16f), hubTitle, _hubTitleStyle);
                GUI.Label(new Rect(center.x - boxW * 0.5f, center.y + 8f, boxW, 14f), bitText, _hubSubStyle);
            }
            else
            {
                GUI.Label(new Rect(center.x - boxW * 0.5f, center.y - 16f, boxW, 18f), hubTitle, _hubTitleStyle);
                GUI.Label(new Rect(center.x - boxW * 0.5f, center.y + 2f, boxW, 16f), bitText, _hubSubStyle);
            }
        }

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
                    using (new EditorGUI.DisabledScope(clampedPage <= 0))
                    {
                        if (GUILayout.Button("<", GUILayout.Width(24f), GUILayout.Height(20f)))
                        {
                            callbacks?.OnPageChanged?.Invoke(clampedPage - 1);
                        }
                    }

                    GUILayout.Label($"{clampedPage + 1} / {pageCount}", EditorStyles.miniBoldLabel, GUILayout.Width(38f), GUILayout.Height(20f));

                    using (new EditorGUI.DisabledScope(clampedPage >= pageCount - 1))
                    {
                        if (GUILayout.Button(">", GUILayout.Width(24f), GUILayout.Height(20f)))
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
            bool hasMoreSlot,
            int clampedPage,
            int pageCount,
            int hoveredSlot)
        {
            if (evt.type == EventType.MouseDown && evt.button == 0 && canvasRect.Contains(evt.mousePosition))
            {
                if (hoveredSlot == -2)
                {
                    if (state.Path.Count > 1)
                    {
                        callbacks?.OnNavigateBack?.Invoke();
                    }
                    else
                    {
                        callbacks?.OnClearSelection?.Invoke();
                    }
                    evt.Use();
                    return;
                }

                if (hasMoreSlot && hoveredSlot == itemCount)
                {
                    int nextPage = clampedPage + 1 < pageCount ? clampedPage + 1 : 0;
                    callbacks?.OnPageChanged?.Invoke(nextPage);
                    evt.Use();
                    return;
                }

                if (hoveredSlot >= 0 && hoveredSlot < itemCount)
                {
                    ExMenuItemEntry clicked = currentNode.Items[startIndex + hoveredSlot];
                    if (clicked.IsSubMenu && clicked.SubMenuNode != null)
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
                if (hoveredSlot >= 0 && hoveredSlot < itemCount)
                {
                    ExMenuItemEntry entry = currentNode.Items[startIndex + hoveredSlot];
                    ShowItemContextMenu(entry, comp, paramLookup, callbacks);
                    evt.Use();
                    return;
                }

                if (state.Path.Count > 1)
                {
                    var menu = new GenericMenu();
                    menu.AddItem(new GUIContent("1 つ上の階層へ戻る"), false, () => callbacks?.OnNavigateBack?.Invoke());
                    menu.ShowAsContext();
                    evt.Use();
                }
            }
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

        private static Color ResolveSliceColor(
            ExMenuItemEntry entry,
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

            if (isMoreSlot)
            {
                c = new Color(0.18f, 0.30f, 0.35f, 0.94f);
            }
            else if (entry == null)
            {
                c = new Color(0.14f, 0.15f, 0.18f, 0.55f);
            }
            else if (entry.IsSubMenu)
            {
                c = HasAnyActiveChangeInSubmenu(entry.SubMenuNode, comp, paramLookup)
                    ? new Color(0.20f, 0.32f, 0.44f, 0.96f)
                    : new Color(0.18f, 0.24f, 0.32f, 0.94f);
                isHiddenOnBuild = IsHiddenOnBuild(entry, comp, paramLookup);
            }
            else
            {
                c = ResolveLeafItemActionColor(entry, comp, paramLookup, out isPaused, out isHiddenOnBuild);
            }

            if (isHovered && (entry != null || isMoreSlot))
            {
                c = new Color(
                    Mathf.Clamp01(c.r + 0.09f),
                    Mathf.Clamp01(c.g + 0.09f),
                    Mathf.Clamp01(c.b + 0.09f),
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
                return new Color(0.20f, 0.22f, 0.26f, 0.94f);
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
            if (anyRemove) return new Color(0.50f, 0.19f, 0.21f, isPaused ? 0.72f : 0.94f);
            if (anyLocal) return new Color(0.18f, 0.36f, 0.56f, isPaused ? 0.72f : 0.94f);
            if (anyResize) return new Color(0.40f, 0.24f, 0.54f, isPaused ? 0.72f : 0.94f);
            return new Color(0.20f, 0.22f, 0.26f, 0.94f);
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
            bool hasMoreSlot,
            int hoveredSlot,
            bool isSubMenu)
        {
            if (hoveredSlot == -2)
            {
                return isSubMenu
                    ? $"{currentNode.Title}\nクリックで 1 つ上の階層へ戻る"
                    : "ルートメニュー\nクリックで選択解除（右パネルにルート配下一覧を表示）";
            }

            if (hasMoreSlot && hoveredSlot == itemCount)
            {
                return "More →\nクリックで次のページへ";
            }

            if (hoveredSlot >= 0 && hoveredSlot < itemCount)
            {
                ExMenuItemEntry entry = currentNode.Items[startIndex + hoveredSlot];
                string kindJa = GetShortTypeTag(entry);
                string paramLine = entry.ParameterNames.Count > 0
                    ? "パラメータ: " + string.Join(", ", entry.ParameterNames)
                    : "パラメータなし (0 bit)";
                string bitLine = BuildItemBitText(entry, comp, paramLookup, out _);
                string hint = entry.IsSubMenu ? "左クリックでサブメニューを開く / 右クリックでメニュー" : "左クリックで詳細・削減操作 / 右クリックで即切替";
                return $"{entry.DisplayName} [{kindJa}]\n{paramLine} ({bitLine})\n{hint}";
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
