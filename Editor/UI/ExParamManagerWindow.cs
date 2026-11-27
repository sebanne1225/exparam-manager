using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace Sebanne.ExParamManager.Editor
{
    public sealed class ExParamManagerWindow : EditorWindow
    {
        private enum QuickFilterTab
        {
            All = 0,
            Reducible = 1,
            UnusedCandidate = 2,
            ChangedOnly = 3,
            Protected = 4,
        }

        private enum ViewMode
        {
            ExMenuWheel = 0,
            ParameterList = 1,
        }

        private const double AutoRescanDebounceSeconds = 0.35;
        private const double AutoRescanDisableThresholdMs = 400.0;
        private const string SplitterPrefKey = "Sebanne.ExParamManager.LeftPaneRatio";
        private const string TopPaneRatioPrefKey = "Sebanne.ExParamManager.TopPaneRatio";
        private const string PrefabGroupSortPrefKey = "Sebanne.ExParamManager.PrefabGroupSortMode";
        private const string ViewModePrefKey = "Sebanne.ExParamManager.ViewMode";
        private const float SplitterWidth = 8f;
        private const float HorizontalSplitterHeight = 8f;
        private const float MinLeftPaneWidth = 340f;
        private const float MinRightPaneWidth = 280f;
        private const float VerticalSplitBreakpoint = 740f;

        private const float ColWidthTypeBit = 56f;
        private const float ColWidthToggle = 32f;
        private const float ColWidthAction = 100f;

        private static readonly string[] TypeFilterLabels = { "全型", "Float (8b)", "Int (8b)", "Bool (1b)" };
        private static readonly string[] SortModeLabels = { "消費bitが大きい順", "名前順", "参照が少ない順", "型順" };
        private static readonly string[] PrefabGroupSortLabels = { "Hierarchy順", "消費bit順" };
        private static readonly string[] BoolActionLabels = { "そのまま", "削除 (0b)", "自分だけ" };
        private static readonly string[] NumericActionLabels = { "そのまま", "削除 (0b)", "自分だけ", "bit縮小" };

        private VRCAvatarDescriptor _targetAvatar;
        private AvatarScanResult _scanResult;

        private bool _autoRescanPending;
        private double _autoRescanAt;
        private double _lastScanDurationMs;
        private bool _autoRescanDisabledForPerformance;
        private bool _needsManualRescan;
        private bool _showTechNotes;

        private float _leftPaneRatio = 0.56f;
        private bool _isResizingSplitter;
        private float _topPaneRatio = 0.48f;
        private bool _isResizingHorizontalSplitter;
        private float _cachedMainAreaHeight = 320f;

        private string _searchText = string.Empty;
        private int _typeFilterIndex;
        private QuickFilterTab _quickTab = QuickFilterTab.All;
        private int _sortModeIndex; // 0=BitCostDesc, 1=NameAsc, 2=RefCountAsc, 3=TypeOrder
        private string _selectedPrefabGroupKey = string.Empty;
        private bool _showPrefabGroups = true;
        private int _prefabGroupSortMode; // 0=Hierarchy, 1=BitDesc
        private Vector2 _prefabLegendScroll;
        private bool _showReferencesSection;
        private bool _showActionGuide;
        [NonSerialized] private bool _prefabGroupsInitialized;

        private string _selectedParamKey = string.Empty;
        private string _wheelSelectedParamKey = string.Empty;
        private Vector2 _leftScroll;
        private Vector2 _rightScroll;
        private readonly Dictionary<string, bool> _animatorGroupFoldouts = new Dictionary<string, bool>(StringComparer.Ordinal);

        private ViewMode _viewMode = ViewMode.ExMenuWheel;
        private bool _onlyUnlinkedInListMode;
        private readonly ExMenuWheelDrawer _wheelDrawer = new ExMenuWheelDrawer();
        private readonly ExMenuWheelState _wheelState = new ExMenuWheelState();
        private string _wheelCurrentNodeId = "root";
        private readonly Dictionary<string, ParameterSnapshot> _paramLookup = new Dictionary<string, ParameterSnapshot>(StringComparer.Ordinal);
        private bool _wheelShowSubmenuSummary;
        [NonSerialized] private Action _pendingUiAction;

        // OnGUI 内で遅延初期化するスタイル（ドメインリロードで空シリアライズ復元されないよう NonSerialized）
        [NonSerialized] private GUIStyle _boldNameStyle;
        [NonSerialized] private GUIStyle _subLabelStyle;
        [NonSerialized] private GUIStyle _badgeStyle;
        [NonSerialized] private GUIStyle _sectionHeaderStyle;
        [NonSerialized] private GUIStyle _headerLabelStyle;
        [NonSerialized] private GUIStyle _wrappedMiniStyle;
        [NonSerialized] private GUIStyle _bigMetricStyle;
        [NonSerialized] private GUIStyle _bigDeltaStyle;
        [NonSerialized] private GUIStyle _bigPausedStyle;
        [NonSerialized] private GUIStyle _legendNameStyle;
        [NonSerialized] private GUIStyle _legendBitStyle;

        [MenuItem("Tools/Sebanne/ExParam Manager")]
        public static void Open()
        {
            var win = GetWindow<ExParamManagerWindow>("ExParam Manager");
            win.minSize = new Vector2(420f, 420f);
            win.Show();
        }

        public static void OpenFor(VRCAvatarDescriptor descriptor)
        {
            var win = GetWindow<ExParamManagerWindow>("ExParam Manager");
            win.minSize = new Vector2(420f, 420f);
            if (descriptor != null)
            {
                win._targetAvatar = descriptor;
                win._selectedPrefabGroupKey = string.Empty;
                win._selectedParamKey = string.Empty;
                win._wheelSelectedParamKey = string.Empty;
                win.RunScan();
            }
            win.Show();
        }

        private void OnEnable()
        {
            wantsMouseMove = true;
            _leftPaneRatio = Mathf.Clamp(EditorPrefs.GetFloat(SplitterPrefKey, 0.56f), 0.35f, 0.78f);
            _topPaneRatio = Mathf.Clamp(EditorPrefs.GetFloat(TopPaneRatioPrefKey, 0.48f), 0.24f, 0.72f);
            _prefabGroupSortMode = Mathf.Clamp(EditorPrefs.GetInt(PrefabGroupSortPrefKey, 0), 0, 1);
            _viewMode = (ViewMode)Mathf.Clamp(EditorPrefs.GetInt(ViewModePrefKey, (int)ViewMode.ExMenuWheel), 0, 1);
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            Undo.undoRedoPerformed += OnUndoRedo;
            EditorApplication.update += OnEditorUpdate;

            if (_targetAvatar == null)
            {
                _targetAvatar = FindObjectOfType<VRCAvatarDescriptor>();
            }

            if (_targetAvatar != null)
            {
                RunScan();
            }
        }

        private void OnDisable()
        {
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            Undo.undoRedoPerformed -= OnUndoRedo;
            EditorApplication.update -= OnEditorUpdate;
        }

        private void OnHierarchyChanged()
        {
            if (_targetAvatar == null)
            {
                return;
            }

            if (_autoRescanDisabledForPerformance)
            {
                _needsManualRescan = true;
                Repaint();
                return;
            }

            _autoRescanPending = true;
            _autoRescanAt = EditorApplication.timeSinceStartup + AutoRescanDebounceSeconds;
        }

        private void OnEditorUpdate()
        {
            if (!_autoRescanPending || _targetAvatar == null)
            {
                return;
            }

            if (EditorApplication.timeSinceStartup >= _autoRescanAt)
            {
                _autoRescanPending = false;
                RunScan();
                Repaint();
            }
        }

        private void OnUndoRedo()
        {
            if (_targetAvatar != null)
            {
                RunScan();
                Repaint();
            }
        }

        private void RunScan()
        {
            _autoRescanPending = false;
            _needsManualRescan = false;

            if (_targetAvatar == null)
            {
                _scanResult = null;
                return;
            }

            var sw = Stopwatch.StartNew();
            _scanResult = AvatarScanner.Scan(_targetAvatar);
            sw.Stop();
            _lastScanDurationMs = sw.Elapsed.TotalMilliseconds;

            if (_lastScanDurationMs > AutoRescanDisableThresholdMs)
            {
                _autoRescanDisabledForPerformance = true;
            }

            RebuildParamLookup();
            RestoreWheelNavigationState();
            EnsureValidSelection();
        }

        private void RebuildParamLookup()
        {
            _paramLookup.Clear();
            if (_scanResult == null)
            {
                return;
            }

            for (int i = 0; i < _scanResult.Parameters.Count; i++)
            {
                ParameterSnapshot p = _scanResult.Parameters[i];
                if (!string.IsNullOrEmpty(p.EffectiveName) && !_paramLookup.ContainsKey(p.EffectiveName))
                {
                    _paramLookup[p.EffectiveName] = p;
                }
            }
        }

        private void RestoreWheelNavigationState()
        {
            _wheelState.Path.Clear();
            if (_scanResult?.ExMenuRoot == null)
            {
                _wheelCurrentNodeId = "root";
                _wheelState.PageIndex = 0;
                _wheelState.SelectedItemId = string.Empty;
                _wheelSelectedParamKey = string.Empty;
                _wheelShowSubmenuSummary = true;
                return;
            }

            if (!TryFindNodePath(_scanResult.ExMenuRoot, _wheelCurrentNodeId, _wheelState.Path))
            {
                _wheelState.Path.Clear();
                _wheelState.Path.Add(_scanResult.ExMenuRoot);
                _wheelCurrentNodeId = _scanResult.ExMenuRoot.NodeId;
                _wheelState.PageIndex = 0;
            }

            ExMenuNode current = _wheelState.Path[_wheelState.Path.Count - 1];
            int pageCount = ExMenuPaginationHelper.GetWheelPageCount(current.Items.Count, _wheelState.Path.Count > 1);
            _wheelState.PageIndex = Mathf.Clamp(_wheelState.PageIndex, 0, Mathf.Max(0, pageCount - 1));

            if (!string.IsNullOrEmpty(_wheelState.SelectedItemId)
                && !current.Items.Any(i => string.Equals(i.ItemId, _wheelState.SelectedItemId, StringComparison.Ordinal)))
            {
                _wheelState.SelectedItemId = string.Empty;
            }
            ValidateCurrentWheelSelection();
        }

        private void ValidateCurrentWheelSelection()
        {
            if (_wheelState.Path.Count == 0)
            {
                _wheelSelectedParamKey = string.Empty;
                _wheelShowSubmenuSummary = true;
                return;
            }

            ExMenuNode current = _wheelState.Path[_wheelState.Path.Count - 1];
            ExMenuItemEntry selectedItem = FindSelectedWheelItem();
            if (selectedItem != null)
            {
                _wheelShowSubmenuSummary = false;
                if (!IsWheelParamValidForNode(current, selectedItem, _wheelSelectedParamKey))
                {
                    _wheelSelectedParamKey = selectedItem.PrimaryParameterName;
                }
                return;
            }

            if (!_wheelShowSubmenuSummary && !IsWheelParamValidForNode(current, null, _wheelSelectedParamKey))
            {
                _wheelSelectedParamKey = string.Empty;
                _wheelShowSubmenuSummary = true;
            }
            else if (string.IsNullOrEmpty(_wheelSelectedParamKey))
            {
                _wheelShowSubmenuSummary = true;
            }
        }

        public static bool IsWheelParamValidForNode(ExMenuNode currentNode, ExMenuItemEntry selectedItem, string wheelSelectedParamKey)
        {
            if (currentNode == null || string.IsNullOrEmpty(wheelSelectedParamKey))
            {
                return false;
            }

            if (selectedItem != null)
            {
                for (int i = 0; i < selectedItem.ParameterNames.Count; i++)
                {
                    if (string.Equals(selectedItem.ParameterNames[i], wheelSelectedParamKey, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
                return false;
            }

            for (int i = 0; i < currentNode.UniqueParameterNames.Count; i++)
            {
                if (string.Equals(currentNode.UniqueParameterNames[i], wheelSelectedParamKey, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            if (currentNode.ParentItem != null)
            {
                for (int i = 0; i < currentNode.ParentItem.ParameterNames.Count; i++)
                {
                    if (string.Equals(currentNode.ParentItem.ParameterNames[i], wheelSelectedParamKey, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool TryFindNodePath(ExMenuNode node, string targetNodeId, List<ExMenuNode> path)
        {
            if (node == null)
            {
                return false;
            }

            path.Add(node);
            if (string.Equals(node.NodeId, targetNodeId, StringComparison.Ordinal))
            {
                return true;
            }

            for (int i = 0; i < node.Items.Count; i++)
            {
                ExMenuItemEntry item = node.Items[i];
                if (item.SubMenuNode != null && TryFindNodePath(item.SubMenuNode, targetNodeId, path))
                {
                    return true;
                }
            }

            path.RemoveAt(path.Count - 1);
            return false;
        }

        private void EnsureValidSelection()
        {
            if (_scanResult == null || _scanResult.Parameters.Count == 0)
            {
                _selectedParamKey = string.Empty;
                return;
            }

            ExParamManagerComponent comp = _targetAvatar != null
                ? _targetAvatar.GetComponentInChildren<ExParamManagerComponent>(true)
                : null;
            List<ParameterSnapshot> filtered = GetFilteredAndSortedParameters(comp);

            if (!string.IsNullOrEmpty(_selectedParamKey) && filtered.Any(p => p.EffectiveName == _selectedParamKey))
            {
                return;
            }

            _selectedParamKey = filtered.Count > 0
                ? filtered[0].EffectiveName
                : string.Empty;
        }

        private void EnsureStyles()
        {
            if (_boldNameStyle != null
                && _bigMetricStyle != null
                && _bigDeltaStyle != null
                && _bigPausedStyle != null
                && _legendNameStyle != null
                && _legendBitStyle != null)
            {
                return;
            }

            bool isPro = EditorGUIUtility.isProSkin;
            Color primaryText = isPro ? new Color(0.95f, 0.96f, 0.98f, 1f) : new Color(0.10f, 0.10f, 0.12f, 1f);
            Color subText = isPro ? new Color(0.75f, 0.77f, 0.80f, 1f) : new Color(0.35f, 0.35f, 0.38f, 1f);
            Color deltaText = isPro ? new Color(0.42f, 0.94f, 0.58f, 1f) : new Color(0.08f, 0.52f, 0.22f, 1f);
            Color pausedText = isPro ? new Color(0.96f, 0.82f, 0.38f, 1f) : new Color(0.62f, 0.40f, 0.05f, 1f);

            _boldNameStyle = new GUIStyle(EditorStyles.label)
            {
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                normal = { textColor = primaryText },
                hover = { textColor = primaryText },
                active = { textColor = primaryText },
                focused = { textColor = primaryText },
            };

            _subLabelStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                normal = { textColor = subText },
            };

            _badgeStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
            };

            _sectionHeaderStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 13,
                wordWrap = true,
                normal = { textColor = primaryText },
                hover = { textColor = primaryText },
                active = { textColor = primaryText },
                focused = { textColor = primaryText },
            };

            _headerLabelStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleLeft,
            };

            _wrappedMiniStyle = new GUIStyle(EditorStyles.wordWrappedMiniLabel);

            _bigMetricStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 18,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = primaryText },
                hover = { textColor = primaryText },
                active = { textColor = primaryText },
                focused = { textColor = primaryText },
            };

            _bigDeltaStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 14,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = deltaText },
                hover = { textColor = deltaText },
                active = { textColor = deltaText },
                focused = { textColor = deltaText },
            };

            _bigPausedStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = pausedText },
                hover = { textColor = pausedText },
                active = { textColor = pausedText },
                focused = { textColor = pausedText },
            };

            _legendNameStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                normal = { textColor = primaryText },
                hover = { textColor = primaryText },
            };

            _legendBitStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleRight,
                clipping = TextClipping.Clip,
                normal = { textColor = subText },
                hover = { textColor = subText },
            };
        }

        private void OnGUI()
        {
            if (_pendingUiAction != null)
            {
                Action pending = _pendingUiAction;
                _pendingUiAction = null;
                pending();
            }

            EnsureStyles();
            if (!_prefabGroupsInitialized && position.height > 100f)
            {
                _prefabGroupsInitialized = true;
                _showPrefabGroups = position.height >= 720f;
            }

            ExParamManagerComponent comp = _targetAvatar != null
                ? _targetAvatar.GetComponentInChildren<ExParamManagerComponent>(true)
                : null;

            DrawTopBar(comp);

            if (_targetAvatar == null)
            {
                EditorGUILayout.HelpBox("上の「対象アバター」欄で編集・確認したいアバター（VRCAvatarDescriptor）を選択してください。", MessageType.Info);
                DrawBeginnerQuickGuide();
                return;
            }

            if (_scanResult == null)
            {
                RunScan();
            }

            DrawViewModeBar();

            if (_viewMode == ViewMode.ParameterList)
            {
                DrawFilterAndPrefabSection(comp);
                if (_onlyUnlinkedInListMode)
                {
                    using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                    {
                        EditorGUILayout.LabelField("メニューに無いパラメータのみ表示中", EditorStyles.miniBoldLabel);
                        if (GUILayout.Button("すべて表示へ戻す", EditorStyles.miniButton, GUILayout.Width(116f)))
                        {
                            _onlyUnlinkedInListMode = false;
                            EnsureValidSelection();
                        }
                    }
                }
            }

            EditorGUILayout.Space(2f);
            bool useVerticalSplit = position.width < VerticalSplitBreakpoint;

            if (!useVerticalSplit)
            {
                float availableWidth = Mathf.Max(MinLeftPaneWidth + MinRightPaneWidth + SplitterWidth, position.width - 16f);
                float maxLeftWidth = Mathf.Max(MinLeftPaneWidth, availableWidth - MinRightPaneWidth - SplitterWidth);
                float leftWidth = Mathf.Clamp(availableWidth * _leftPaneRatio, MinLeftPaneWidth, maxLeftWidth);

                using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true)))
                {
                    if (_viewMode == ViewMode.ExMenuWheel)
                    {
                        DrawWheelPane(comp, leftWidth, -1f);
                        DrawVerticalSplitter(availableWidth);
                        DrawWheelRightDetailPanel(comp, isCompact: false);
                    }
                    else
                    {
                        DrawLeftTable(comp, leftWidth, -1f);
                        DrawVerticalSplitter(availableWidth);
                        DrawRightDetailPanel(comp, isCompact: false);
                    }
                }
            }
            else
            {
                Rect mainRect = EditorGUILayout.BeginVertical(GUILayout.ExpandHeight(true));
                try
                {
                    if (Event.current.type == EventType.Repaint && mainRect.height > 120f)
                    {
                        _cachedMainAreaHeight = mainRect.height;
                    }

                    float mainHeight = Mathf.Max(360f, _cachedMainAreaHeight);
                    float minTop = _viewMode == ViewMode.ExMenuWheel ? Mathf.Min(256f, mainHeight * 0.56f) : 120f;
                    float maxTopHeight = Mathf.Max(minTop, mainHeight - HorizontalSplitterHeight - 130f);
                    float topHeight = Mathf.Clamp(mainHeight * _topPaneRatio, minTop, maxTopHeight);
                    float fullWidth = Mathf.Max(320f, position.width - 16f);

                    if (_viewMode == ViewMode.ExMenuWheel)
                    {
                        DrawWheelPane(comp, fullWidth, topHeight);
                        DrawHorizontalSplitter(mainRect, mainHeight);
                        DrawWheelRightDetailPanel(comp, isCompact: true);
                    }
                    else
                    {
                        DrawLeftTable(comp, fullWidth, topHeight);
                        DrawHorizontalSplitter(mainRect, mainHeight);
                        DrawRightDetailPanel(comp, isCompact: true);
                    }
                }
                finally
                {
                    EditorGUILayout.EndVertical();
                }
            }
        }

        private void DrawViewModeBar()
        {
            int totalCount = _scanResult != null ? _scanResult.Parameters.Count : 0;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                DrawViewModeTabButton(ViewMode.ExMenuWheel, "ExMenu ホイール");
                DrawViewModeTabButton(ViewMode.ParameterList, $"パラメータ一覧（全 {totalCount} 件）");
                GUILayout.FlexibleSpace();
            }
        }

        private void DrawViewModeTabButton(ViewMode mode, string label)
        {
            bool active = _viewMode == mode;
            Color prev = GUI.backgroundColor;
            if (active)
            {
                GUI.backgroundColor = new Color(0.32f, 0.58f, 0.90f, 1f);
            }

            if (GUILayout.Toggle(active, label, EditorStyles.miniButton, GUILayout.Height(22f), GUILayout.MinWidth(130f)))
            {
                if (!active)
                {
                    _viewMode = mode;
                    EditorPrefs.SetInt(ViewModePrefKey, (int)_viewMode);
                    if (mode == ViewMode.ParameterList)
                    {
                        EnsureValidSelection();
                    }
                    else
                    {
                        ValidateCurrentWheelSelection();
                    }
                }
            }

            GUI.backgroundColor = prev;
        }

        private void DrawVerticalSplitter(float availableWidth)
        {
            Rect splitterRect = GUILayoutUtility.GetRect(SplitterWidth, 10f, GUILayout.Width(SplitterWidth), GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Repaint)
            {
                float cx = splitterRect.x + (splitterRect.width - 1f) * 0.5f;
                EditorGUI.DrawRect(
                    new Rect(cx, splitterRect.y + 4f, 1f, Mathf.Max(0f, splitterRect.height - 8f)),
                    new Color(1f, 1f, 1f, 0.16f));

                float cy = splitterRect.y + splitterRect.height * 0.5f;
                Color dotColor = new Color(1f, 1f, 1f, 0.50f);
                for (int d = -1; d <= 1; d++)
                {
                    EditorGUI.DrawRect(new Rect(cx - 0.5f, cy + d * 5f - 1f, 2f, 2f), dotColor);
                }
            }

            EditorGUIUtility.AddCursorRect(splitterRect, MouseCursor.ResizeHorizontal);

            Event evt = Event.current;
            if (evt.type == EventType.MouseDown && evt.button == 0 && splitterRect.Contains(evt.mousePosition))
            {
                _isResizingSplitter = true;
                evt.Use();
            }
            else if (_isResizingSplitter && evt.type == EventType.MouseDrag)
            {
                _leftPaneRatio = Mathf.Clamp((evt.mousePosition.x - 8f) / availableWidth, 0.35f, 0.78f);
                Repaint();
                evt.Use();
            }
            else if (_isResizingSplitter && (evt.type == EventType.MouseUp || evt.rawType == EventType.MouseUp))
            {
                _isResizingSplitter = false;
                EditorPrefs.SetFloat(SplitterPrefKey, _leftPaneRatio);
            }
        }

        private void DrawHorizontalSplitter(Rect containerRect, float availableHeight)
        {
            Rect splitterRect = GUILayoutUtility.GetRect(10f, HorizontalSplitterHeight, GUILayout.ExpandWidth(true), GUILayout.Height(HorizontalSplitterHeight));
            if (Event.current.type == EventType.Repaint)
            {
                float cy = splitterRect.y + (splitterRect.height - 1f) * 0.5f;
                EditorGUI.DrawRect(
                    new Rect(splitterRect.x + 4f, cy, Mathf.Max(0f, splitterRect.width - 8f), 1f),
                    new Color(1f, 1f, 1f, 0.16f));

                float cx = splitterRect.x + splitterRect.width * 0.5f;
                Color dotColor = new Color(1f, 1f, 1f, 0.50f);
                for (int d = -1; d <= 1; d++)
                {
                    EditorGUI.DrawRect(new Rect(cx + d * 5f - 1f, cy - 0.5f, 2f, 2f), dotColor);
                }
            }

            EditorGUIUtility.AddCursorRect(splitterRect, MouseCursor.ResizeVertical);

            Event evt = Event.current;
            if (evt.type == EventType.MouseDown && evt.button == 0 && splitterRect.Contains(evt.mousePosition))
            {
                _isResizingHorizontalSplitter = true;
                evt.Use();
            }
            else if (_isResizingHorizontalSplitter && evt.type == EventType.MouseDrag)
            {
                float originY = containerRect.y > 0f ? containerRect.y : (splitterRect.y - availableHeight * _topPaneRatio);
                _topPaneRatio = Mathf.Clamp((evt.mousePosition.y - originY) / Mathf.Max(1f, availableHeight), 0.24f, 0.72f);
                Repaint();
                evt.Use();
            }
            else if (_isResizingHorizontalSplitter && (evt.type == EventType.MouseUp || evt.rawType == EventType.MouseUp))
            {
                _isResizingHorizontalSplitter = false;
                EditorPrefs.SetFloat(TopPaneRatioPrefKey, _topPaneRatio);
            }
        }

        private void DrawTopBar(ExParamManagerComponent comp)
        {
            bool isCompact = position.width < 600f;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    float prevLabelWidth = EditorGUIUtility.labelWidth;
                    EditorGUIUtility.labelWidth = isCompact ? 68f : 86f;
                    try
                    {
                        EditorGUI.BeginChangeCheck();
                        var nextAvatar = (VRCAvatarDescriptor)EditorGUILayout.ObjectField(
                            "対象アバター",
                            _targetAvatar,
                            typeof(VRCAvatarDescriptor),
                            true);
                        if (EditorGUI.EndChangeCheck())
                        {
                            _targetAvatar = nextAvatar;
                            _selectedPrefabGroupKey = string.Empty;
                            _selectedParamKey = string.Empty;
                            _wheelSelectedParamKey = string.Empty;
                            _autoRescanDisabledForPerformance = false;
                            RunScan();
                        }
                    }
                    finally
                    {
                        EditorGUIUtility.labelWidth = prevLabelWidth;
                    }

                    Color prevBg = GUI.backgroundColor;
                    if (_needsManualRescan)
                    {
                        GUI.backgroundColor = new Color(1f, 0.78f, 0.25f, 1f);
                    }

                    string refreshLabel = _needsManualRescan ? "更新*" : "更新";
                    if (GUILayout.Button(refreshLabel, GUILayout.Width(50f)))
                    {
                        RunScan();
                    }
                    GUI.backgroundColor = prevBg;

                    if (comp != null && CountChangedRules(comp) > 0)
                    {
                        string resetLabel = isCompact ? "元に戻す" : "すべて元に戻す";
                        float resetWidth = isCompact ? 62f : 96f;
                        if (GUILayout.Button(resetLabel, GUILayout.Width(resetWidth)))
                        {
                            ExParamManagerEditor.RecordEdit(comp, "Reset All ExParam Rules");
                            comp.ClearAllRules();
                        }
                    }

                    Color prevHelpBg = GUI.backgroundColor;
                    if (_showTechNotes)
                    {
                        GUI.backgroundColor = new Color(0.38f, 0.62f, 0.90f, 1f);
                    }
                    if (GUILayout.Button(new GUIContent("？", "非破壊動作や詳しい注意を表示/非表示"), EditorStyles.miniButton, GUILayout.Width(24f), GUILayout.Height(18f)))
                    {
                        _showTechNotes = !_showTechNotes;
                    }
                    GUI.backgroundColor = prevHelpBg;
                }

                if (_targetAvatar != null)
                {
                    if (comp == null)
                    {
                        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                        {
                            EditorGUILayout.LabelField("このアバターは閲覧モードです。ボタンを押すとシーン上のアバターへ設定用コンポーネントが追加されます（元の設定アセットは変更されません）。", _wrappedMiniStyle);
                            if (GUILayout.Button("ExParam Manager を追加して編集を始める", GUILayout.Height(24f)))
                            {
                                Undo.AddComponent<ExParamManagerComponent>(_targetAvatar.gameObject);
                                RunScan();
                            }
                        }
                    }
                    else
                    {
                        EditorGUI.BeginChangeCheck();
                        string toggleLabel = isCompact ? "ビルド時適用 (全体 ON/OFF)" : "ビルド時に適用する（ツール全体 ON/OFF）";
                        bool nextGlobalEnabled = EditorGUILayout.ToggleLeft(
                            toggleLabel,
                            comp.enabledOnBuild,
                            EditorStyles.boldLabel);
                        if (EditorGUI.EndChangeCheck())
                        {
                            ExParamManagerEditor.RecordEdit(comp, "Toggle ExParam Manager Enabled");
                            comp.enabledOnBuild = nextGlobalEnabled;
                        }

                        if (!comp.enabledOnBuild)
                        {
                            EditorGUILayout.HelpBox(
                                "現在ツール全体が一時オフのため、ビルド時にどの削減ルールも適用されません（各パラメータの設定は保持されます）。",
                                MessageType.Warning);
                        }
                    }

                    if (_scanResult != null)
                    {
                        BitProjection proj = BitBarDrawer.CalculateProjection(_scanResult, comp, EnvironmentCapabilities.HasVrcSdk3106);
                        BitBarDrawer.DrawBitBar(proj);

                        if (_scanResult.HasSyncParameterSequence && (comp == null || !comp.allowOverrideWithSyncSequence))
                        {
                            EditorGUILayout.HelpBox("ModularAvatarSyncParameterSequence を検出したため、同期列を変える操作はビルド時に安全ブロックされます。", MessageType.Warning);
                        }
                    }
                }

                if (_showTechNotes)
                {
                    string perfNote = _autoRescanDisabledForPerformance
                        ? $"・このアバターは規模が大きいため自動更新を停止しています（前回 {_lastScanDurationMs:0}ms）。階層変更後は右上の「更新*」を押してください。\n"
                        : string.Empty;

                    string sdkNote = EnvironmentCapabilities.HasVrcSdk3106
                        ? "・bit 幅縮小（ResizeBitWidth）は VRChat 2 クライアント間同期が未検証の実験的機能です。\n"
                        : "・現在の SDK（3.10.5 以下）では bit 幅縮小は使えず、削除・自分だけ（非同期化）のみ有効です。\n";

                    EditorGUILayout.HelpBox(
                        "・シーンのアバターに設定用コンポーネントを追加して動作します。元の設定アセット（Parameters / Menu / Animator）は変更せず、ビルド時だけ反映されます（コンポーネントを外して再アップロードすれば元に戻ります）。\n"
                        + perfNote
                        + sdkNote
                        + "・Edit Mode 解析のため VRCFury 等 IParameterProvider 未実装コンポーネントがビルド時に追加するパラメータはビルド後に加算されます。",
                        MessageType.Info);
                }
            }
        }

        private void DrawFilterAndPrefabSection(ExParamManagerComponent comp)
        {
            if (_scanResult == null)
            {
                return;
            }

            CountTabs(
                comp,
                out int totalCount,
                out int reducibleCount,
                out int unusedCount,
                out int changedCount,
                out int protectedCount,
                out int unappliedStrictIntCount,
                out int unappliedStrictIntSavings);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                bool showApplyAll = comp != null && EnvironmentCapabilities.HasVrcSdk3106 && unappliedStrictIntCount > 0;
                bool wrapTabs = position.width < 640f;
                bool narrowSearch = position.width < 580f;

                bool hasSdk3106 = EnvironmentCapabilities.HasVrcSdk3106;
                string reducibleTabLabel = BuildReducibleTabLabel(reducibleCount, hasSdk3106, wrapTabs);

                // クイック絞り込みタブ行（狭い幅では 2 行折り返し）
                if (!wrapTabs)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        DrawQuickTabButton(QuickFilterTab.All, $"すべて ({totalCount})");
                        DrawQuickTabButton(QuickFilterTab.Reducible, reducibleTabLabel);
                        DrawQuickTabButton(QuickFilterTab.UnusedCandidate, $"未使用かも ({unusedCount})");
                        DrawQuickTabButton(QuickFilterTab.ChangedOnly, $"変更あり ({changedCount})");
                        DrawQuickTabButton(QuickFilterTab.Protected, $"注意あり ({protectedCount})");

                        GUILayout.FlexibleSpace();

                        if (showApplyAll && position.width >= 880f)
                        {
                            DrawApplyAllStrictIntButton(comp, unappliedStrictIntSavings);
                        }
                    }

                    if (showApplyAll && position.width < 880f)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            GUILayout.FlexibleSpace();
                            DrawApplyAllStrictIntButton(comp, unappliedStrictIntSavings);
                        }
                    }
                }
                else
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        DrawQuickTabButton(QuickFilterTab.All, $"すべて ({totalCount})");
                        DrawQuickTabButton(QuickFilterTab.Reducible, reducibleTabLabel);
                        DrawQuickTabButton(QuickFilterTab.UnusedCandidate, $"未使用かも ({unusedCount})");
                    }
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        DrawQuickTabButton(QuickFilterTab.ChangedOnly, $"変更あり ({changedCount})");
                        DrawQuickTabButton(QuickFilterTab.Protected, $"注意あり ({protectedCount})");
                        if (showApplyAll)
                        {
                            DrawApplyAllStrictIntButton(comp, unappliedStrictIntSavings);
                        }
                    }
                }

                if (_quickTab == QuickFilterTab.Reducible && !EnvironmentCapabilities.HasVrcSdk3106 && reducibleCount > 0)
                {
                    EditorGUILayout.HelpBox(
                        "現在の VRChat SDK（3.10.5 以下）では bit 縮小は使えないため、ここに出る候補の縮小節約は 0 bit です。今すぐ減らす場合は「ExMenu ホイール」や「すべて」タブから不要項目の「削除 (0b)」「自分だけ (0b)」を選んでください。",
                        MessageType.Info);
                }

                // 検索・型・並び替え行
                bool filterChanged = false;
                if (!narrowSearch)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField("検索", GUILayout.Width(32f));
                        EditorGUI.BeginChangeCheck();
                        _searchText = EditorGUILayout.TextField(_searchText, GUILayout.MinWidth(80f));
                        if (EditorGUI.EndChangeCheck())
                        {
                            filterChanged = true;
                        }
                        if (!string.IsNullOrEmpty(_searchText) && GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22f)))
                        {
                            _searchText = string.Empty;
                            GUI.FocusControl(null);
                            filterChanged = true;
                        }

                        EditorGUI.BeginChangeCheck();
                        _typeFilterIndex = EditorGUILayout.Popup(_typeFilterIndex, TypeFilterLabels, GUILayout.Width(88f));
                        _sortModeIndex = EditorGUILayout.Popup(_sortModeIndex, SortModeLabels, GUILayout.Width(128f));
                        if (EditorGUI.EndChangeCheck())
                        {
                            filterChanged = true;
                        }
                    }
                }
                else
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField("検索", GUILayout.Width(32f));
                        EditorGUI.BeginChangeCheck();
                        _searchText = EditorGUILayout.TextField(_searchText, GUILayout.ExpandWidth(true));
                        if (EditorGUI.EndChangeCheck())
                        {
                            filterChanged = true;
                        }
                        if (!string.IsNullOrEmpty(_searchText) && GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22f)))
                        {
                            _searchText = string.Empty;
                            GUI.FocusControl(null);
                            filterChanged = true;
                        }
                    }
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUI.BeginChangeCheck();
                        _typeFilterIndex = EditorGUILayout.Popup(_typeFilterIndex, TypeFilterLabels, GUILayout.ExpandWidth(true));
                        _sortModeIndex = EditorGUILayout.Popup(_sortModeIndex, SortModeLabels, GUILayout.ExpandWidth(true));
                        if (EditorGUI.EndChangeCheck())
                        {
                            filterChanged = true;
                        }
                    }
                }

                if (filterChanged)
                {
                    EnsureValidSelection();
                }

                // Prefab / 衣装別集計（2 グループ以上あるときのみ表示）
                if (_scanResult.PrefabGroups.Count >= 2)
                {
                    DrawPrefabGroupSection();
                }
            }
        }

        private void DrawApplyAllStrictIntButton(ExParamManagerComponent comp, int unappliedStrictIntSavings)
        {
            Color prev = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.32f, 0.72f, 0.45f, 1f);
            if (GUILayout.Button($"推奨の縮小をまとめて適用 (-{unappliedStrictIntSavings}b)", GUILayout.Height(20f)))
            {
                ApplyAllStrictIntRecommendations(comp);
            }
            GUI.backgroundColor = prev;
        }

        private void DrawQuickTabButton(QuickFilterTab tab, string label)
        {
            bool active = _quickTab == tab;
            Color prev = GUI.backgroundColor;
            if (active)
            {
                GUI.backgroundColor = new Color(0.38f, 0.62f, 0.90f, 1f);
            }

            if (GUILayout.Toggle(active, label, EditorStyles.miniButton, GUILayout.Height(20f)))
            {
                if (!active)
                {
                    _quickTab = tab;
                    EnsureValidSelection();
                }
            }

            GUI.backgroundColor = prev;
        }

        private List<PrefabBitGroup> GetOrderedPrefabGroups()
        {
            if (_scanResult == null || _scanResult.PrefabGroups.Count == 0)
            {
                return new List<PrefabBitGroup>();
            }

            if (_prefabGroupSortMode == 1)
            {
                return _scanResult.PrefabGroups
                    .OrderByDescending(g => g.TotalSyncedBits)
                    .ThenBy(g => g.HierarchyOrder)
                    .ToList();
            }

            return _scanResult.PrefabGroups
                .OrderBy(g => g.HierarchyOrder)
                .ToList();
        }

        private void ToggleOrSelectPrefabGroup(string groupKey, UnityEngine.Object rootObject)
        {
            if (string.IsNullOrEmpty(groupKey))
            {
                return;
            }

            if (_selectedPrefabGroupKey == groupKey)
            {
                _selectedPrefabGroupKey = string.Empty;
            }
            else
            {
                _selectedPrefabGroupKey = groupKey;
                if (rootObject != null)
                {
                    EditorGUIUtility.PingObject(rootObject);
                }
            }

            EnsureValidSelection();
        }

        private void DrawPrefabGroupSection()
        {
            List<PrefabBitGroup> ordered = GetOrderedPrefabGroups();
            PrefabBitGroup selectedGroup = !string.IsNullOrEmpty(_selectedPrefabGroupKey)
                ? ordered.FirstOrDefault(g => g.GroupKey == _selectedPrefabGroupKey)
                : null;

            string foldTitle = selectedGroup != null
                ? $"衣装・Prefab 別（{ordered.Count}｜選択中: {selectedGroup.DisplayName}）"
                : $"衣装・Prefab 別（{ordered.Count} グループ）";

            using (new EditorGUILayout.HorizontalScope())
            {
                _showPrefabGroups = EditorGUILayout.Foldout(_showPrefabGroups, foldTitle, true);

                if (selectedGroup != null && GUILayout.Button("すべてに戻す", EditorStyles.miniButton, GUILayout.Width(76f), GUILayout.Height(18f)))
                {
                    _selectedPrefabGroupKey = string.Empty;
                    EnsureValidSelection();
                }

                EditorGUI.BeginChangeCheck();
                int nextSort = EditorGUILayout.Popup(_prefabGroupSortMode, PrefabGroupSortLabels, EditorStyles.miniPullDown, GUILayout.Width(96f));
                if (EditorGUI.EndChangeCheck())
                {
                    _prefabGroupSortMode = nextSort;
                    EditorPrefs.SetInt(PrefabGroupSortPrefKey, _prefabGroupSortMode);
                }
            }

            if (BitBarDrawer.DrawPrefabGroupRatioBar(
                ordered,
                _scanResult.TotalSyncedBits,
                _selectedPrefabGroupKey,
                out string clickedKey,
                out UnityEngine.Object clickedRoot))
            {
                ToggleOrSelectPrefabGroup(clickedKey, clickedRoot);
            }

            if (_showPrefabGroups)
            {
                EditorGUILayout.Space(2f);
                DrawPrefabGroupLegendGrid(ordered);
            }
        }

        private void DrawPrefabGroupLegendGrid(List<PrefabBitGroup> ordered)
        {
            if (ordered == null || ordered.Count == 0)
            {
                return;
            }

            float availW = Mathf.Max(200f, position.width - 36f);
            int cols = availW < 460f ? 1 : availW < 700f ? 2 : availW < 1000f ? 3 : 4;
            int rows = (ordered.Count + cols - 1) / cols;
            bool useScroll = rows > 4;
            float gridWidth = useScroll ? Mathf.Max(180f, availW - 18f) : availW;
            const float colGap = 4f;
            float cellWidth = Mathf.Floor((gridWidth - colGap * (cols - 1)) / cols);
            const float cellHeight = 22f;

            if (useScroll)
            {
                _prefabLegendScroll = EditorGUILayout.BeginScrollView(_prefabLegendScroll, GUILayout.Height(98f));
            }

            try
            {
                int totalBits = Mathf.Max(1, _scanResult.TotalSyncedBits);
                for (int r = 0; r < rows; r++)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        for (int c = 0; c < cols; c++)
                        {
                            if (c > 0)
                            {
                                GUILayout.Space(colGap);
                            }

                            int idx = r * cols + c;
                            if (idx >= ordered.Count)
                            {
                                GUILayout.Space(cellWidth);
                                continue;
                            }

                            PrefabBitGroup g = ordered[idx];
                            DrawPrefabGroupLegendCell(g, totalBits, cellWidth, cellHeight);
                        }
                    }

                    if (r < rows - 1)
                    {
                        GUILayout.Space(2f);
                    }
                }
            }
            finally
            {
                if (useScroll)
                {
                    EditorGUILayout.EndScrollView();
                }
            }
        }

        private void DrawPrefabGroupLegendCell(PrefabBitGroup g, int totalBits, float cellWidth, float cellHeight)
        {
            bool active = _selectedPrefabGroupKey == g.GroupKey;
            float pctUsed = g.TotalSyncedBits * 100f / totalBits;
            string tip = $"{g.DisplayName}\n{g.TotalSyncedBits} bit（使用分の {pctUsed:0.0}% / {g.SyncedParameterCount} 個の同期パラメータ）\nクリックで絞り込み＆Hierarchy で場所を表示（再クリックで解除）";

            Rect cellRect = GUILayoutUtility.GetRect(cellWidth, cellHeight, GUILayout.Width(cellWidth), GUILayout.Height(cellHeight));

            if (Event.current.type == EventType.Repaint)
            {
                Color bg = active
                    ? new Color(0.22f, 0.44f, 0.72f, 0.55f)
                    : new Color(1f, 1f, 1f, 0.05f);
                EditorGUI.DrawRect(cellRect, bg);

                Color border = active ? new Color(0.55f, 0.78f, 1f, 0.95f) : new Color(1f, 1f, 1f, 0.12f);
                EditorGUI.DrawRect(new Rect(cellRect.x, cellRect.y, cellRect.width, 1f), border);
                EditorGUI.DrawRect(new Rect(cellRect.x, cellRect.yMax - 1f, cellRect.width, 1f), border);
                EditorGUI.DrawRect(new Rect(cellRect.x, cellRect.y, 1f, cellRect.height), border);
                EditorGUI.DrawRect(new Rect(cellRect.xMax - 1f, cellRect.y, 1f, cellRect.height), border);

                Color swatch = BitBarDrawer.GetGroupColor(g.ColorIndex);
                EditorGUI.DrawRect(new Rect(cellRect.x + 5f, cellRect.y + 4f, 5f, cellRect.height - 8f), swatch);
            }

            if (GUI.Button(cellRect, new GUIContent(string.Empty, tip), GUIStyle.none))
            {
                ToggleOrSelectPrefabGroup(g.GroupKey, g.RootObject);
            }

            const float bitColW = 36f;
            float nameX = cellRect.x + 14f;
            float nameW = Mathf.Max(20f, cellRect.width - 14f - bitColW - 6f);
            var nameRect = new Rect(nameX, cellRect.y + 1f, nameW, cellRect.height - 2f);
            var bitRect = new Rect(cellRect.xMax - bitColW - 5f, cellRect.y + 1f, bitColW, cellRect.height - 2f);

            GUI.Label(nameRect, g.DisplayName, _legendNameStyle);
            GUI.Label(bitRect, $"{g.TotalSyncedBits}b", _legendBitStyle);
        }

        private void DrawLeftTable(ExParamManagerComponent comp, float paneWidth, float maxHeight)
        {
            List<ParameterSnapshot> filtered = GetFilteredAndSortedParameters(comp);
            int total = _scanResult != null ? _scanResult.Parameters.Count : 0;
            int syncedTotal = _scanResult != null ? _scanResult.Parameters.Count(x => x.IsSynced) : 0;

            bool ultraCompact = paneWidth < 460f;
            float colTypeBit = ultraCompact ? 46f : ColWidthTypeBit;
            float colToggle = ultraCompact ? 26f : ColWidthToggle;
            float colAction = ultraCompact ? 84f : ColWidthAction;
            float fixedRowWidth = 5f + colTypeBit + colToggle + colAction + 56f;
            float nameColWidth = Mathf.Max(80f, paneWidth - fixedRowWidth);

            GUILayoutOption heightOpt = maxHeight > 0f
                ? GUILayout.Height(maxHeight)
                : GUILayout.ExpandHeight(true);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(paneWidth), heightOpt))
            {
                EditorGUILayout.LabelField($"パラメータ一覧（表示 {filtered.Count} / 全 {total} 件・うち同期 {syncedTotal} 件）", EditorStyles.boldLabel);

                // 固定幅列ヘッダー（データ行と同じ nameColWidth を使い列ズレを防ぐ）
                using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
                {
                    GUILayout.Space(5f);
                    GUILayout.Label("パラメータ / メニュー名", _headerLabelStyle, GUILayout.Width(nameColWidth));
                    GUILayout.Label("型 / bit", _headerLabelStyle, GUILayout.Width(colTypeBit));
                    GUILayout.Label("適用", _headerLabelStyle, GUILayout.Width(colToggle));
                    GUILayout.Label("削減方法", _headerLabelStyle, GUILayout.Width(colAction));
                    GUILayout.FlexibleSpace();
                }

                _leftScroll = EditorGUILayout.BeginScrollView(_leftScroll);
                try
                {
                    if (filtered.Count == 0)
                    {
                        EditorGUILayout.Space(8f);
                        EditorGUILayout.HelpBox("現在の絞り込み条件に一致するパラメータがありません。", MessageType.Info);
                    }
                    else
                    {
                        for (int i = 0; i < filtered.Count; i++)
                        {
                            DrawParameterRow(comp, filtered[i], nameColWidth, colTypeBit, colToggle, colAction);
                        }
                    }
                }
                finally
                {
                    EditorGUILayout.EndScrollView();
                }
            }
        }

        private void DrawParameterRow(
            ExParamManagerComponent comp,
            ParameterSnapshot p,
            float nameColWidth,
            float colTypeBit,
            float colToggle,
            float colAction)
        {
            ParameterRule rule = comp != null ? comp.FindRule(p.EffectiveName, p.SourceComponent) : null;
            ParameterAction curAction = rule != null ? rule.action : ParameterAction.Keep;
            bool isSelected = _selectedParamKey == p.EffectiveName;
            bool hasRule = rule != null && curAction != ParameterAction.Keep && !p.IsInternalParameter;
            bool isRuleActive = hasRule && !rule.disabled && (comp == null || comp.enabledOnBuild);

            Rect rowRect = EditorGUILayout.BeginHorizontal(GUILayout.Height(38f));
            try
            {
                if (Event.current.type == EventType.Repaint)
                {
                    Color bg = isSelected
                        ? new Color(0.20f, 0.42f, 0.68f, 0.35f)
                        : new Color(1f, 1f, 1f, 0.03f);
                    EditorGUI.DrawRect(rowRect, bg);

                    if (hasRule)
                    {
                        Color stripeColor = !isRuleActive
                            ? new Color(0.50f, 0.50f, 0.50f, 0.70f)
                            : curAction == ParameterAction.Remove
                                ? new Color(0.85f, 0.30f, 0.30f, 1f)
                                : curAction == ParameterAction.MakeLocal
                                    ? new Color(0.28f, 0.58f, 0.90f, 1f)
                                    : new Color(0.90f, 0.65f, 0.20f, 1f);
                        EditorGUI.DrawRect(new Rect(rowRect.x, rowRect.y + 2f, 3f, rowRect.height - 4f), stripeColor);
                    }
                }

                GUILayout.Space(5f);

                // 列1: パラメータ名 + 状態バッジ・メニュー名/参照サマリ（明示幅でヘッダーと整列）
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(nameColWidth)))
                {
                    if (GUILayout.Button(new GUIContent(p.EffectiveName, p.EffectiveName), _boldNameStyle, GUILayout.Width(nameColWidth), GUILayout.Height(18f)))
                    {
                        _selectedParamKey = p.EffectiveName;
                        GUI.FocusControl(null);
                    }

                    using (new EditorGUILayout.HorizontalScope(GUILayout.Width(nameColWidth), GUILayout.Height(14f)))
                    {
                        DrawInlineRowBadge(p);
                        string subText = BuildRowSubText(p);
                        GUILayout.Label(subText, _subLabelStyle, GUILayout.Height(14f), GUILayout.ExpandWidth(true));
                    }
                }

                // 列2: 型 & bit
                int afterBit = EstimateSingleAfterBit(comp, p, rule);
                string bitText = p.EffectiveBitCost != afterBit
                    ? $"{p.EffectiveBitCost}→{afterBit}b"
                    : $"{p.EffectiveBitCost}b";
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(colTypeBit)))
                {
                    GUILayout.Label(p.ValueKind.ToString(), EditorStyles.miniLabel, GUILayout.Width(colTypeBit), GUILayout.Height(16f));
                    GUILayout.Label(bitText, _subLabelStyle, GUILayout.Width(colTypeBit), GUILayout.Height(16f));
                }

                // 列3: 項目ごと適用 ON/OFF
                using (new EditorGUILayout.HorizontalScope(GUILayout.Width(colToggle), GUILayout.Height(34f)))
                {
                    if (comp != null && hasRule)
                    {
                        GUILayout.FlexibleSpace();
                        EditorGUI.BeginChangeCheck();
                        bool nextEnabled = EditorGUILayout.Toggle(
                            new GUIContent(string.Empty, "この項目の削減を適用する（オフで一時停止）"),
                            !rule.disabled,
                            GUILayout.Width(16f));
                        if (EditorGUI.EndChangeCheck())
                        {
                            ExParamManagerEditor.RecordEdit(comp, "Toggle ExParam Rule Enabled");
                            rule.disabled = !nextEnabled;
                            _selectedParamKey = p.EffectiveName;
                        }
                        GUILayout.FlexibleSpace();
                    }
                    else
                    {
                        GUILayout.Label(string.Empty, GUILayout.Width(colToggle));
                    }
                }

                // 列4: 削減方法
                DrawInlineActionSelector(comp, p, rule, colAction);
            }
            finally
            {
                EditorGUILayout.EndHorizontal();
            }

            if (Event.current.type == EventType.MouseDown && rowRect.Contains(Event.current.mousePosition))
            {
                _selectedParamKey = p.EffectiveName;
                Repaint();
            }
        }

        private static string BuildRowSubText(ParameterSnapshot p)
        {
            if (!string.IsNullOrEmpty(p.PrimaryMenuLabel))
            {
                return "メニュー: " + StripRichTextTags(p.PrimaryMenuLabel);
            }

            if (p.References.Count == 0)
            {
                return "参照なし（未使用かも）";
            }

            var parts = new List<string>();
            if (p.AnimatorRefCount > 0) parts.Add($"アニメ {p.AnimatorRefCount}");
            if (p.DriverRefCount > 0) parts.Add($"Driver {p.DriverRefCount}");
            if (p.DynamicsRefCount > 0) parts.Add($"PhysBone等 {p.DynamicsRefCount}");
            if (p.ReactiveRefCount > 0) parts.Add($"MA {p.ReactiveRefCount}");
            return parts.Count > 0
                ? "メニューなし・" + string.Join(" / ", parts)
                : $"参照 {p.References.Count}件";
        }

        private void DrawInlineRowBadge(ParameterSnapshot p)
        {
            GetBadgeInfo(p, out string text, out Color color);
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            Color prev = _badgeStyle.normal.textColor;
            _badgeStyle.normal.textColor = color;
            GUILayout.Label($"[{text}]", _badgeStyle, GUILayout.Height(14f), GUILayout.ExpandWidth(false));
            _badgeStyle.normal.textColor = prev;
        }

        private static void GetBadgeInfo(ParameterSnapshot p, out string text, out Color color)
        {
            if (p.IsInternalParameter)
            {
                text = "内部 (v1.1)";
                color = new Color(0.68f, 0.68f, 0.72f, 1f);
                return;
            }

            if (p.Suggestion.HasStrictIntRecommendation)
            {
                if (EnvironmentCapabilities.HasVrcSdk3106)
                {
                    text = $"縮小おすすめ ({p.Suggestion.RecommendedIntBitWidth}b)";
                    color = new Color(0.42f, 0.88f, 0.56f, 1f);
                }
                else
                {
                    text = "縮小候補 (SDK 3.10.6+)";
                    color = new Color(0.68f, 0.74f, 0.82f, 1f);
                }
                return;
            }

            if (p.Suggestion.IsRadialFloatReferenceCandidate)
            {
                if (EnvironmentCapabilities.HasVrcSdk3106)
                {
                    text = "スライダー候補";
                    color = new Color(0.45f, 0.78f, 0.95f, 1f);
                }
                else
                {
                    text = "スライダー候補 (SDK 3.10.6+)";
                    color = new Color(0.68f, 0.74f, 0.82f, 1f);
                }
                return;
            }

            if (p.Suggestion.IsUnusedCandidate)
            {
                text = "未使用かも";
                color = new Color(0.95f, 0.78f, 0.35f, 1f);
                return;
            }

            if (p.ProtectionFlags != ProtectionFlags.None)
            {
                text = "保護注意";
                color = new Color(0.95f, 0.58f, 0.38f, 1f);
                return;
            }

            text = string.Empty;
            color = Color.white;
        }

        private void DrawInlineActionSelector(ExParamManagerComponent comp, ParameterSnapshot p, ParameterRule rule, float colAction)
        {
            if (p.IsInternalParameter)
            {
                using (new EditorGUI.DisabledScope(true))
                {
                    GUILayout.Button("確認のみ (v1.1)", EditorStyles.miniButton, GUILayout.Width(colAction));
                }
                return;
            }

            if (comp == null)
            {
                GUILayout.Label("閲覧中", EditorStyles.miniLabel, GUILayout.Width(colAction), GUILayout.Height(34f));
                return;
            }

            ParameterAction curAction = rule != null ? rule.action : ParameterAction.Keep;
            bool isBool = p.ValueKind == ParameterValueKind.Bool;
            bool canSelectResize = !isBool && (EnvironmentCapabilities.HasVrcSdk3106 || curAction == ParameterAction.ResizeBitWidth);
            int curIndex = ActionToPopupIndex(curAction, !canSelectResize);
            string[] labels = canSelectResize ? NumericActionLabels : BoolActionLabels;

            EditorGUI.BeginChangeCheck();
            int nextIndex = EditorGUILayout.Popup(curIndex, labels, GUILayout.Width(colAction));
            if (EditorGUI.EndChangeCheck())
            {
                ParameterAction nextAction = PopupIndexToAction(nextIndex, !canSelectResize);
                ApplyParameterAction(comp, p, nextAction);
                _selectedParamKey = p.EffectiveName;
            }
        }

        private void ApplyParameterAction(ExParamManagerComponent comp, ParameterSnapshot p, ParameterAction nextAction)
        {
            if (comp == null || p == null || p.IsInternalParameter)
            {
                return;
            }

            if (nextAction == ParameterAction.Keep)
            {
                ExParamManagerEditor.RecordEdit(comp, "Reset ExParam Rule to Keep");
                comp.RemoveRule(p.EffectiveName, p.SourceComponent);
                return;
            }

            ExParamManagerEditor.RecordEdit(comp, "Change ExParam Rule Action");
            ParameterRule targetRule = comp.GetOrCreateRule(
                p.EffectiveName,
                p.SourceComponent,
                p.SourceObjectPath,
                p.IsInternalParameter,
                p.OriginalName);
            targetRule.disabled = false;
            targetRule.action = nextAction;

            if (nextAction == ParameterAction.ResizeBitWidth)
            {
                if (p.Suggestion.HasStrictIntRecommendation)
                {
                    targetRule.targetBitWidth = p.Suggestion.RecommendedIntBitWidth;
                }
                else if (p.Suggestion.IsRadialFloatReferenceCandidate)
                {
                    targetRule.targetBitWidth = 4;
                }
            }
        }

        private void ApplyAllStrictIntRecommendations(ExParamManagerComponent comp)
        {
            if (comp == null || _scanResult == null)
            {
                return;
            }

            ExParamManagerEditor.RecordEdit(comp, "Apply Recommended Int BitWidths");
            for (int i = 0; i < _scanResult.Parameters.Count; i++)
            {
                ParameterSnapshot p = _scanResult.Parameters[i];
                if (!p.Suggestion.HasStrictIntRecommendation || p.IsInternalParameter)
                {
                    continue;
                }

                ParameterRule existing = comp.FindRule(p.EffectiveName, p.SourceComponent);
                if (existing != null && existing.action != ParameterAction.Keep)
                {
                    continue;
                }

                ParameterRule r = comp.GetOrCreateRule(
                    p.EffectiveName,
                    p.SourceComponent,
                    p.SourceObjectPath,
                    p.IsInternalParameter,
                    p.OriginalName);
                r.disabled = false;
                r.action = ParameterAction.ResizeBitWidth;
                r.targetBitWidth = p.Suggestion.RecommendedIntBitWidth;
            }
        }

        private void DrawRightDetailPanel(ExParamManagerComponent comp, bool isCompact)
        {
            float estimatedDetailWidth = isCompact
                ? Mathf.Max(260f, position.width - 28f)
                : Mathf.Max(MinRightPaneWidth, position.width * (1f - _leftPaneRatio) - 28f);
            bool narrowDetail = estimatedDetailWidth < 460f;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
            {
                ParameterSnapshot p = _scanResult?.Parameters.FirstOrDefault(x => x.EffectiveName == _selectedParamKey);
                if (p == null)
                {
                    if (_scanResult != null && _scanResult.Parameters.Count > 0)
                    {
                        EditorGUILayout.HelpBox("現在の絞り込み条件に一致するパラメータがありません（絞り込みを緩めるか「すべて」タブへ戻してください）。", MessageType.Info);
                        EditorGUILayout.Space(4f);
                    }
                    DrawBeginnerQuickGuide();
                    return;
                }

                _rightScroll = EditorGUILayout.BeginScrollView(_rightScroll);
                try
                {
                    ParameterRule rule = comp != null ? comp.FindRule(p.EffectiveName, p.SourceComponent) : null;
                    DrawDetailOverviewCard(p);
                    EditorGUILayout.Space(6f);
                    DrawDetailActionSection(comp, p, rule, narrowDetail);
                    EditorGUILayout.Space(6f);
                    DrawDetailComparisonCard(comp, p, rule, narrowDetail);
                    EditorGUILayout.Space(6f);
                    DrawDetailReferencesSection(p);
                }
                finally
                {
                    EditorGUILayout.EndScrollView();
                }
            }
        }

        private void DrawBeginnerQuickGuide()
        {
            EditorGUILayout.LabelField("ExParam Manager ガイド", _sectionHeaderStyle);
            EditorGUILayout.Space(4f);
            string tabHint = EnvironmentCapabilities.HasVrcSdk3106
                ? "「減らせそう」「未使用かも」"
                : "「未使用かも」「bit縮小候補 (現SDK非対応)」";
            EditorGUILayout.HelpBox(
                "使い方 3 ステップ:\n"
                + "1. 左の一覧から気になるパラメータをクリックします（メニュー名も表示されます）。\n"
                + $"2. 上のタブ{tabHint}で節約候補をすぐに見つけられます。\n"
                + "3. 右パネルで「削除」「自分だけ」「bit縮小」を選び、そのままアップロードすれば非破壊で適用されます。",
                MessageType.Info);

            EditorGUILayout.Space(4f);
            EditorGUILayout.HelpBox(
                "削減方法（どれを選ぶとどうなる？）:\n"
                + "・そのまま: 変更せずそのまま使います。\n"
                + "・削除 (0b): パラメータを消し、専用メニュー項目も隠します（使わないギミック向け）。\n"
                + "・自分だけ (0b): 自分の画面では動きますが他プレイヤーには同期しません（自分専用設定向け）。\n"
                + "・bit縮小 (実験): Int/Float の消費 bit を 2〜8 bit に減らします（SDK 3.10.6以降・2クライアント同期未検証）。",
                MessageType.None);
        }

        private void DrawDetailOverviewCard(ParameterSnapshot p)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("メニュー / パラメータ", _subLabelStyle);
                string cleanMenu = StripRichTextTags(p.PrimaryMenuLabel);
                string heading = !string.IsNullOrEmpty(cleanMenu)
                    ? $"{cleanMenu}（{p.EffectiveName}）"
                    : $"{p.EffectiveName}（メニューなし）";
                EditorGUILayout.LabelField(heading, _sectionHeaderStyle);

                string syncText = p.IsSynced ? "同期あり" : "非同期 (0b)";
                string savedText = p.Saved ? "あり" : "なし";
                EditorGUILayout.LabelField(
                    $"型: {p.ValueKind} / 消費: {p.EffectiveBitCost} bit ({syncText}) / 状態保存(Saved): {savedText} / 初期値: {p.DefaultValue}",
                    _wrappedMiniStyle);

                string originText = string.IsNullOrEmpty(p.SourceObjectPath)
                    ? $"出所: {p.PrefabGroupDisplayName}"
                    : $"出所: {p.PrefabGroupDisplayName} ({p.SourceObjectPath})";
                EditorGUILayout.LabelField(originText, _wrappedMiniStyle);

                EditorGUILayout.Space(2f);
                UnityEngine.Object paramTarget = ResolveParameterAssetOrComponent(p);
                UnityEngine.Object menuTarget = ResolvePrimaryMenuTarget(p);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(paramTarget == null))
                    {
                        if (GUILayout.Button("パラメーターを見る", GUILayout.Height(24f)))
                        {
                            PingAndSelect(paramTarget);
                        }
                    }

                    using (new EditorGUI.DisabledScope(menuTarget == null))
                    {
                        string menuBtnText = menuTarget != null ? "メニューを見る" : "メニューなし";
                        if (GUILayout.Button(menuBtnText, GUILayout.Height(24f)))
                        {
                            PingAndSelect(menuTarget);
                        }
                    }
                }

                if (p.ProtectionReasons.Count > 0)
                {
                    EditorGUILayout.Space(2f);
                    EditorGUILayout.HelpBox("保護・注意理由:\n・" + string.Join("\n・", p.ProtectionReasons), MessageType.Warning);
                }
            }
        }

        private UnityEngine.Object ResolveParameterAssetOrComponent(ParameterSnapshot p)
        {
            if (p == null)
            {
                return null;
            }

            if (p.SourceComponent != null && (_targetAvatar == null || p.SourceComponent != _targetAvatar))
            {
                return p.SourceComponent;
            }

            if (_targetAvatar != null && _targetAvatar.expressionParameters != null)
            {
                return _targetAvatar.expressionParameters;
            }

            return p.SourceComponent;
        }

        private static UnityEngine.Object ResolvePrimaryMenuTarget(ParameterSnapshot p)
        {
            if (p == null)
            {
                return null;
            }

            for (int i = 0; i < p.References.Count; i++)
            {
                ParameterReference rf = p.References[i];
                if (rf.Kind == ReferenceKind.MaMenuItem && rf.TargetObject != null)
                {
                    return rf.TargetObject;
                }
            }

            for (int i = 0; i < p.References.Count; i++)
            {
                ParameterReference rf = p.References[i];
                if ((rf.Kind == ReferenceKind.ExpressionsMenuAsset || rf.Kind == ReferenceKind.MaMenuInstaller)
                    && rf.TargetObject != null)
                {
                    return rf.TargetObject;
                }
            }

            return null;
        }

        private void DrawDetailActionSection(ExParamManagerComponent comp, ParameterSnapshot p, ParameterRule rule, bool narrowDetail)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (comp == null)
                {
                    EditorGUILayout.LabelField("削減方法の比較（閲覧モード・まだ変更されません）", EditorStyles.boldLabel);
                    string savingNote = p.EffectiveBitCost > 0 ? $"この項目で -{p.EffectiveBitCost}b" : "同期 0b のため削減なし";
                    string resizeNote = EnvironmentCapabilities.HasVrcSdk3106
                        ? "Int/Float を 2〜8b に縮小（実験的機能）"
                        : "VRChat SDK 3.10.6 以降で利用可（現在の SDK では 0b）";
                    EditorGUILayout.LabelField($"・削除 (0b): パラメータと専用メニューをビルド時に非表示（{savingNote} / 状態保存 Saved は外れます）", EditorStyles.wordWrappedLabel);
                    EditorGUILayout.Space(2f);
                    EditorGUILayout.LabelField($"・自分だけ (0b): 自分の画面では動作し、他プレイヤーへの同期だけ停止（{savingNote}）", EditorStyles.wordWrappedLabel);
                    EditorGUILayout.Space(2f);
                    EditorGUILayout.LabelField($"・bit縮小: {resizeNote}", EditorStyles.wordWrappedLabel);
                    EditorGUILayout.Space(4f);
                    EditorGUILayout.LabelField("元の設定アセットは変更しません。シーン上のアバターに設定用コンポーネントを 1 つ追加して非破壊適用し、外せば元に戻せます。", _wrappedMiniStyle);
                    EditorGUILayout.Space(4f);
                    if (_targetAvatar != null && GUILayout.Button("ExParam Manager を追加して編集を始める", GUILayout.Height(24f)))
                    {
                        Undo.AddComponent<ExParamManagerComponent>(_targetAvatar.gameObject);
                        RunScan();
                    }
                    return;
                }

                if (p.IsInternalParameter)
                {
                    EditorGUILayout.LabelField("削減方法を選ぶ", EditorStyles.boldLabel);
                    EditorGUILayout.HelpBox("Modular Avatar の内部パラメータ（internalParameter）のため、初版では確認・逆引きのみ対応しています（変更操作は v1.1 で対応予定）。", MessageType.Info);
                    return;
                }

                ParameterAction curAction = rule != null ? rule.action : ParameterAction.Keep;
                bool isBool = p.ValueKind == ParameterValueKind.Bool;

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (rule != null && curAction != ParameterAction.Keep)
                    {
                        EditorGUI.BeginChangeCheck();
                        bool ruleEnabled = EditorGUILayout.ToggleLeft(
                            "削減を適用（オフで一時停止）",
                            !rule.disabled,
                            EditorStyles.boldLabel);
                        if (EditorGUI.EndChangeCheck())
                        {
                            ExParamManagerEditor.RecordEdit(comp, "Toggle ExParam Rule Enabled");
                            rule.disabled = !ruleEnabled;
                        }
                    }
                    else
                    {
                        EditorGUILayout.LabelField("削減方法を選ぶ", EditorStyles.boldLabel);
                    }

                    Color prevGuideBg = GUI.backgroundColor;
                    if (_showActionGuide)
                    {
                        GUI.backgroundColor = new Color(0.38f, 0.62f, 0.90f, 1f);
                    }
                    if (GUILayout.Button(new GUIContent("？ 方法の違い", "選ぶ前に各方法の影響・実験の意味・戻し方を確認"), EditorStyles.miniButton, GUILayout.Width(84f), GUILayout.Height(18f)))
                    {
                        _showActionGuide = !_showActionGuide;
                    }
                    GUI.backgroundColor = prevGuideBg;
                }

                if (_showActionGuide)
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        EditorGUILayout.LabelField("各方法の違い（選んだだけではアップロードされません）", EditorStyles.boldLabel);
                        EditorGUILayout.Space(2f);
                        EditorGUILayout.LabelField("・そのまま: 変更しません。迷ったらこのままが安全です。", EditorStyles.wordWrappedLabel);
                        EditorGUILayout.Space(2f);
                        EditorGUILayout.LabelField("・削除 (0b): 使わない衣装・ギミック向け。ビルド時にパラメータを消し、専用メニューも隠します（状態保存 Saved は外れます）。", EditorStyles.wordWrappedLabel);
                        EditorGUILayout.Space(2f);
                        EditorGUILayout.LabelField("・自分だけ (0b): 自分の画面では動きますが、他のプレイヤーからは見えなくなります。", EditorStyles.wordWrappedLabel);
                        EditorGUILayout.Space(2f);
                        EditorGUILayout.LabelField("・bit縮小 (実験): SDK 3.10.6 以降で消費 bit を 2〜8 bit に減らします（「実験」は VRChat の 2 クライアント間同期が未検証のためです）。", EditorStyles.wordWrappedLabel);
                        EditorGUILayout.Space(2f);
                        EditorGUILayout.LabelField("・戻し方: 元の設定アセットは変更しないため、コンポーネントを外して再アップロードすれば元に戻せます。", EditorStyles.wordWrappedLabel);
                    }
                }

                bool canResizeBitWidth = !isBool && EnvironmentCapabilities.HasVrcSdk3106;
                string keepTip = "変更せず現在のままビルドします（迷ったらこのままが安全です）";
                string removeTip = "ビルド時にパラメータを消し、専用メニュー項目も隠します（状態保存 Saved も外れます）";
                string localTip = "自分の画面では動きますが、他プレイヤーには同期されません（自分専用設定向け）";
                string resizeLabel = canResizeBitWidth ? "bit縮小 (実験)" : "bit縮小 (3.10.6+)";
                string resizeTip = canResizeBitWidth
                    ? "Int/Float を 2〜8 bit に縮小します（VRChat の2クライアント間同期は未検証の実験的機能です）"
                    : "VRChat SDK 3.10.6 以降で利用可能です（現在 3.10.5 以下のため節約 0 bit）";

                // 大きめ切替ボタン行（狭幅時は 2×2 折り返し）
                if (!narrowDetail)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        DrawActionChoiceButton(comp, p, ParameterAction.Keep, curAction, "そのまま", keepTip, new Color(0.50f, 0.55f, 0.62f, 1f));
                        DrawActionChoiceButton(comp, p, ParameterAction.Remove, curAction, "削除 (0b)", removeTip, new Color(0.85f, 0.35f, 0.35f, 1f));
                        DrawActionChoiceButton(comp, p, ParameterAction.MakeLocal, curAction, "自分だけ (0b)", localTip, new Color(0.32f, 0.62f, 0.92f, 1f));
                        if (!isBool)
                        {
                            using (new EditorGUI.DisabledScope(!canResizeBitWidth && curAction != ParameterAction.ResizeBitWidth))
                            {
                                DrawActionChoiceButton(comp, p, ParameterAction.ResizeBitWidth, curAction, resizeLabel, resizeTip, new Color(0.90f, 0.65f, 0.22f, 1f));
                            }
                        }
                    }
                }
                else
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        DrawActionChoiceButton(comp, p, ParameterAction.Keep, curAction, "そのまま", keepTip, new Color(0.50f, 0.55f, 0.62f, 1f));
                        DrawActionChoiceButton(comp, p, ParameterAction.Remove, curAction, "削除 (0b)", removeTip, new Color(0.85f, 0.35f, 0.35f, 1f));
                    }
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        DrawActionChoiceButton(comp, p, ParameterAction.MakeLocal, curAction, "自分だけ (0b)", localTip, new Color(0.32f, 0.62f, 0.92f, 1f));
                        if (!isBool)
                        {
                            using (new EditorGUI.DisabledScope(!canResizeBitWidth && curAction != ParameterAction.ResizeBitWidth))
                            {
                                DrawActionChoiceButton(comp, p, ParameterAction.ResizeBitWidth, curAction, resizeLabel, resizeTip, new Color(0.90f, 0.65f, 0.22f, 1f));
                            }
                        }
                    }
                }

                EditorGUILayout.Space(2f);
                DrawSelectedActionDescription(p, curAction);

                if (curAction == ParameterAction.Remove && rule != null)
                {
                    EditorGUILayout.Space(2f);
                    EditorGUI.BeginChangeCheck();
                    string menuHint = !string.IsNullOrEmpty(p.PrimaryMenuLabel)
                        ? $"専用メニュー項目もビルド時に隠す（{p.PrimaryMenuLabel}）"
                        : "専用メニュー項目もビルド時に隠す";
                    bool hideMenu = EditorGUILayout.ToggleLeft(menuHint, rule.hideMenuControlsOnRemove);
                    if (EditorGUI.EndChangeCheck())
                    {
                        ExParamManagerEditor.RecordEdit(comp, "Toggle Hide Menu On Remove");
                        rule.hideMenuControlsOnRemove = hideMenu;
                    }
                }
                else if (curAction == ParameterAction.ResizeBitWidth && EnvironmentCapabilities.HasVrcSdk3106 && rule != null)
                {
                    EditorGUILayout.Space(2f);
                    EditorGUI.BeginChangeCheck();
                    int bw = EditorGUILayout.IntSlider("目標 bit 幅（実験）", rule.GetClampedBitWidth(), 2, 8);
                    if (EditorGUI.EndChangeCheck())
                    {
                        ExParamManagerEditor.RecordEdit(comp, "Adjust Target BitWidth");
                        rule.targetBitWidth = bw;
                    }
                }

                // 自動提案カード
                if (p.Suggestion.HasStrictIntRecommendation || p.Suggestion.HasConditionalIntEstimate)
                {
                    EditorGUILayout.Space(4f);
                    DrawIntSuggestionBox(comp, p);
                }

                if (p.Suggestion.IsRadialFloatReferenceCandidate)
                {
                    EditorGUILayout.Space(4f);
                    DrawFloatSuggestionBox(comp, p);
                }
            }
        }

        private static void DrawSelectedActionDescription(ParameterSnapshot p, ParameterAction curAction)
        {
            switch (curAction)
            {
                case ParameterAction.Keep:
                    EditorGUILayout.HelpBox("変更せず、現在と同じ bit 数のままビルドします。", MessageType.None);
                    break;
                case ParameterAction.Remove:
                {
                    string savedLine = p.Saved
                        ? $"\n・状態保存(Saved)は外れ、初期値 ({p.DefaultValue}) が Animator へ引き継がれます。"
                        : string.Empty;
                    EditorGUILayout.HelpBox(
                        $"使わない衣装・ギミックの整理向けです。元の設定アセットは変更されません。{savedLine}",
                        MessageType.Info);
                    break;
                }
                case ParameterAction.MakeLocal:
                    EditorGUILayout.HelpBox(
                        "自分の画面では動き、他のプレイヤーには同期されません（自分専用設定向け）。",
                        MessageType.Info);
                    break;
                case ParameterAction.ResizeBitWidth:
                    EditorGUILayout.HelpBox(
                        EnvironmentCapabilities.HasVrcSdk3106
                            ? "※ VRChat の2クライアント間同期は未検証の実験的機能です。問題があれば「そのまま」に戻して再アップロードしてください。"
                            : "現在の VRChat SDK（3.10.5 以下）では bit 幅縮小はスキップされます（節約 0 bit）。",
                        MessageType.Warning);
                    break;
            }
        }

        private void DrawActionChoiceButton(
            ExParamManagerComponent comp,
            ParameterSnapshot p,
            ParameterAction buttonAction,
            ParameterAction curAction,
            string label,
            string tooltip,
            Color activeColor)
        {
            bool isActive = curAction == buttonAction;
            Color prev = GUI.backgroundColor;
            if (isActive)
            {
                GUI.backgroundColor = activeColor;
            }

            if (GUILayout.Button(new GUIContent(label, tooltip), GUILayout.Height(24f)))
            {
                ApplyParameterAction(comp, p, buttonAction);
            }

            GUI.backgroundColor = prev;
        }

        private void DrawDetailComparisonCard(ExParamManagerComponent comp, ParameterSnapshot p, ParameterRule rule, bool narrowDetail)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("適用前 → 適用後 プレビュー", _sectionHeaderStyle);

                bool hasRule = rule != null && rule.action != ParameterAction.Keep && !p.IsInternalParameter;
                bool isGloballyDisabled = comp != null && !comp.enabledOnBuild;
                bool isRuleDisabled = hasRule && rule.disabled;
                bool isPaused = hasRule && (isGloballyDisabled || isRuleDisabled);

                int beforeBit = p.EffectiveBitCost;
                int afterBit = EstimateSingleAfterBit(comp, p, rule);
                int potentialAfterBit = hasRule ? EstimateRuleAfterBit(p, rule) : beforeBit;
                int maxScaleBit = p.ValueKind == ParameterValueKind.Bool ? 1 : 8;

                if (isPaused)
                {
                    if (narrowDetail)
                    {
                        GUILayout.Label($"{beforeBit} bit → {beforeBit} bit", _bigMetricStyle, GUILayout.Height(22f));
                        GUILayout.Label($"（一時オフ中・有効時 {potentialAfterBit} bit）", _bigPausedStyle, GUILayout.Height(18f));
                    }
                    else
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            GUILayout.Label($"{beforeBit} bit → {beforeBit} bit", _bigMetricStyle, GUILayout.ExpandWidth(false), GUILayout.Height(24f));
                            GUILayout.Space(6f);
                            GUILayout.Label($"（一時オフ中・有効時 {potentialAfterBit} bit）", _bigPausedStyle, GUILayout.Height(24f));
                        }
                    }
                }
                else
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (afterBit < beforeBit)
                        {
                            GUILayout.Label($"{beforeBit} bit → {afterBit} bit", _bigMetricStyle, GUILayout.ExpandWidth(false), GUILayout.Height(24f));
                            GUILayout.Space(6f);
                            GUILayout.Label($"(-{beforeBit - afterBit} bit)", _bigDeltaStyle, GUILayout.Height(24f));
                        }
                        else
                        {
                            GUILayout.Label($"{beforeBit} bit（変更なし）", _bigMetricStyle, GUILayout.Height(24f));
                        }
                    }
                }

                BitBarDrawer.DrawParameterBitBar(beforeBit, afterBit, maxScaleBit, isPaused);

                if (!p.IsSynced)
                {
                    EditorGUILayout.Space(2f);
                    EditorGUILayout.HelpBox("非同期パラメータ（0 bit）のため、削除しても同期 bit は減りません（一覧整理向け）。", MessageType.None);
                }

                if (_scanResult != null)
                {
                    EditorGUILayout.Space(6f);
                    BitProjection proj = BitBarDrawer.CalculateProjection(_scanResult, comp, EnvironmentCapabilities.HasVrcSdk3106);
                    int paramDelta = proj.BeforeSyncedParamCount - proj.AfterSyncedParamCount;
                    string countLine = paramDelta > 0
                        ? $"同期パラメータ数: {proj.BeforeSyncedParamCount} → {proj.AfterSyncedParamCount} 個（-{paramDelta} 個）"
                        : $"同期パラメータ数: {proj.BeforeSyncedParamCount} 個（増減なし）";
                    EditorGUILayout.LabelField($"アバター全体: {countLine}", EditorStyles.boldLabel);
                    BitBarDrawer.DrawBitBar(proj);
                }

                if (isGloballyDisabled)
                {
                    EditorGUILayout.Space(4f);
                    EditorGUILayout.HelpBox("ツール全体が一時オフのため、ビルド時は元のまま出力されます。", MessageType.Warning);
                }
                else if (isRuleDisabled)
                {
                    EditorGUILayout.Space(4f);
                    EditorGUILayout.HelpBox("この項目は一時オフ中のため、現在の設定を保持したままビルド適用から除外されます。", MessageType.Warning);
                }
            }
        }

        private void DrawIntSuggestionBox(ExParamManagerComponent comp, ParameterSnapshot p)
        {
            if (p.Suggestion.HasStrictIntRecommendation)
            {
                string sdkNote = EnvironmentCapabilities.HasVrcSdk3106
                    ? string.Empty
                    : "\n※ 現在の VRChat SDK（3.10.5 以下）では bit 縮小が使えないため、この環境での節約は 0 bit です（削除・自分だけは利用できます）。";
                string msg = $"縮小候補: 検出できたメニュー・Animator 条件・初期値の範囲は {p.Suggestion.ObservedMinInt}〜{p.Suggestion.ObservedMaxInt} のため、"
                    + $"{p.Suggestion.RecommendedIntBitWidth} bit で足りる見込みです（-{p.Suggestion.IntBitSavings} bit 節約見込み）。"
                    + $"※ VRCFury や OSC 等からの直接指定がないかだけご確認ください。{sdkNote}";
                EditorGUILayout.HelpBox(msg, MessageType.Info);
                if (EnvironmentCapabilities.HasVrcSdk3106)
                {
                    if (GUILayout.Button($"推奨 {p.Suggestion.RecommendedIntBitWidth} bit を適用（実験）"))
                    {
                        ExParamManagerEditor.RecordEdit(comp, "Apply Recommended Int BitWidth");
                        ParameterRule r = comp.GetOrCreateRule(p.EffectiveName, p.SourceComponent, p.SourceObjectPath);
                        r.disabled = false;
                        r.action = ParameterAction.ResizeBitWidth;
                        r.targetBitWidth = p.Suggestion.RecommendedIntBitWidth;
                    }
                }
            }
            else if (p.Suggestion.HasConditionalIntEstimate)
            {
                EditorGUILayout.LabelField("参考試算: " + p.Suggestion.IntReason, _wrappedMiniStyle);
            }
        }

        private void DrawFloatSuggestionBox(ExParamManagerComponent comp, ParameterSnapshot p)
        {
            string sdkNote = EnvironmentCapabilities.HasVrcSdk3106
                ? string.Empty
                : "\n※ 現在の VRChat SDK（3.10.5 以下）では bit 縮小が使えないため、この環境での節約は 0 bit です（削除・自分だけは利用できます）。";
            EditorGUILayout.HelpBox(
                $"スライダー縮小候補: 検出できたメニュー上ではスライダー（Radial Puppet）専用の Float です。\n"
                + $"4 bit 化（16段階）で -{p.Suggestion.RadialFloat4BitSavings} bit、5 bit 化（32段階）で -{p.Suggestion.RadialFloat5BitSavings} bit 節約できる見込みです。{sdkNote}",
                MessageType.Info);

            if (EnvironmentCapabilities.HasVrcSdk3106)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button($"4 bit（16段階 / -{p.Suggestion.RadialFloat4BitSavings}b）を適用"))
                    {
                        ExParamManagerEditor.RecordEdit(comp, "Apply Radial Float 4 bit");
                        ParameterRule r = comp.GetOrCreateRule(p.EffectiveName, p.SourceComponent, p.SourceObjectPath);
                        r.disabled = false;
                        r.action = ParameterAction.ResizeBitWidth;
                        r.targetBitWidth = 4;
                    }
                    if (GUILayout.Button($"5 bit（32段階 / -{p.Suggestion.RadialFloat5BitSavings}b）を適用"))
                    {
                        ExParamManagerEditor.RecordEdit(comp, "Apply Radial Float 5 bit");
                        ParameterRule r = comp.GetOrCreateRule(p.EffectiveName, p.SourceComponent, p.SourceObjectPath);
                        r.disabled = false;
                        r.action = ParameterAction.ResizeBitWidth;
                        r.targetBitWidth = 5;
                    }
                }
            }
        }

        private static string BuildReferencesFoldoutLabel(ParameterSnapshot p)
        {
            if (p.References.Count == 0)
            {
                return "どこで使われているか（0 件・未使用かも）";
            }

            var parts = new List<string>();
            if (p.MenuRefCount > 0) parts.Add($"メニュー {p.MenuRefCount}");
            if (p.AnimatorRefCount > 0) parts.Add($"Animator {p.AnimatorRefCount}");
            if (p.DriverRefCount > 0) parts.Add($"Driver {p.DriverRefCount}");
            if (p.DynamicsRefCount > 0) parts.Add($"PhysBone等 {p.DynamicsRefCount}");
            if (p.ReactiveRefCount > 0) parts.Add($"MA {p.ReactiveRefCount}");
            string breakdown = parts.Count > 0 ? "：" + string.Join(" / ", parts) : string.Empty;
            return $"どこで使われているか（合計 {p.References.Count} 件{breakdown}）";
        }

        private void DrawDetailReferencesSection(ParameterSnapshot p)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                _showReferencesSection = EditorGUILayout.Foldout(_showReferencesSection, BuildReferencesFoldoutLabel(p), true);
                if (!_showReferencesSection)
                {
                    return;
                }

                if (p.References.Count == 0)
                {
                    EditorGUILayout.HelpBox(
                        "このアバター内のメニュー・Animator・PhysBone 等からは参照が見つかりませんでした（OSC や VRCFury 等の外部ツールから使われている可能性だけご確認ください）。",
                        MessageType.Info);
                    return;
                }

                // 1. メニュー（同一メニューアセットは 1 ボタンにまとめる）
                if (p.MenuRefCount > 0)
                {
                    DrawReferenceCategoryHeader($"メニュー（{p.MenuRefCount} 件）");
                    DrawGroupedMenuReferences(p);
                }

                // 2. 表情・アニメ / Animator（コントローラ単位で折りたたみ）
                if (p.AnimatorRefCount > 0)
                {
                    DrawReferenceCategoryHeader($"表情・アニメ / Animator（{p.AnimatorRefCount} 件）");
                    DrawGroupedAnimatorReferences(p);
                }

                // 3. 自動切替 / ParameterDriver
                if (p.DriverRefCount > 0)
                {
                    DrawReferenceCategoryHeader($"自動切替 / ParameterDriver（{p.DriverRefCount} 件）");
                    for (int i = 0; i < p.References.Count; i++)
                    {
                        ParameterReference rf = p.References[i];
                        if (rf.Kind != ReferenceKind.ParameterDriverWrite && rf.Kind != ReferenceKind.ParameterDriverCopySource)
                        {
                            continue;
                        }

                        string suffix = rf.Kind == ReferenceKind.ParameterDriverWrite ? "へ書込" : "からコピー";
                        string label = string.IsNullOrEmpty(rf.Detail)
                            ? $"{rf.DisplayLabel}（{suffix}）"
                            : $"{rf.DisplayLabel}（{rf.Detail} {suffix}）";
                        DrawReferenceRow(label, rf.TargetObject);
                    }
                }

                // 4. 揺れもの・接触 / PhysBone・Contact
                if (p.DynamicsRefCount > 0)
                {
                    DrawReferenceCategoryHeader($"揺れもの・接触 / PhysBone・Contact（{p.DynamicsRefCount} 件）");
                    for (int i = 0; i < p.References.Count; i++)
                    {
                        ParameterReference rf = p.References[i];
                        if (rf.Kind != ReferenceKind.PhysBone && rf.Kind != ReferenceKind.ContactReceiver)
                        {
                            continue;
                        }

                        DrawReferenceRow(rf.DisplayLabel, rf.TargetObject);
                    }
                }

                // 5. Modular Avatar 連携
                if (p.ReactiveRefCount > 0)
                {
                    DrawReferenceCategoryHeader($"Modular Avatar 連携（{p.ReactiveRefCount} 件）");
                    for (int i = 0; i < p.References.Count; i++)
                    {
                        ParameterReference rf = p.References[i];
                        if (rf.Kind != ReferenceKind.MaReactive)
                        {
                            continue;
                        }

                        DrawReferenceRow(rf.DisplayLabel, rf.TargetObject);
                    }
                }
            }
        }

        private static void DrawGroupedMenuReferences(ParameterSnapshot p)
        {
            var assetGroups = new Dictionary<UnityEngine.Object, List<ParameterReference>>();
            var assetOrder = new List<UnityEngine.Object>();
            var sceneOrUnlinked = new List<ParameterReference>();

            for (int i = 0; i < p.References.Count; i++)
            {
                ParameterReference rf = p.References[i];
                if (rf.Kind != ReferenceKind.ExpressionsMenuAsset
                    && rf.Kind != ReferenceKind.MaMenuItem
                    && rf.Kind != ReferenceKind.MaMenuInstaller)
                {
                    continue;
                }

                bool isSceneObj = rf.TargetObject is GameObject || rf.TargetObject is Component;
                if (rf.TargetObject != null && !isSceneObj)
                {
                    if (!assetGroups.TryGetValue(rf.TargetObject, out List<ParameterReference> list))
                    {
                        list = new List<ParameterReference>();
                        assetGroups[rf.TargetObject] = list;
                        assetOrder.Add(rf.TargetObject);
                    }
                    list.Add(rf);
                }
                else
                {
                    sceneOrUnlinked.Add(rf);
                }
            }

            for (int g = 0; g < assetOrder.Count; g++)
            {
                UnityEngine.Object asset = assetOrder[g];
                List<ParameterReference> refs = assetGroups[asset];
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField($"{asset.name}（{refs.Count} 箇所）", EditorStyles.miniBoldLabel);
                    if (GUILayout.Button("メニューを見る", GUILayout.Width(100f)))
                    {
                        PingAndSelect(asset);
                    }
                }

                EditorGUI.indentLevel++;
                for (int i = 0; i < refs.Count; i++)
                {
                    ParameterReference rf = refs[i];
                    string typeJa = GetMenuControlTypeLabel(rf.MenuControlType);
                    string rawBase = !string.IsNullOrEmpty(rf.MenuItemLabel) ? rf.MenuItemLabel : rf.DisplayLabel;
                    string itemBase = StripRichTextTags(rawBase);
                    string itemLabel = string.IsNullOrEmpty(typeJa) ? itemBase : $"{itemBase} [{typeJa}]";
                    EditorGUILayout.LabelField("・" + itemLabel, EditorStyles.miniLabel);
                }
                EditorGUI.indentLevel--;
            }

            for (int i = 0; i < sceneOrUnlinked.Count; i++)
            {
                ParameterReference rf = sceneOrUnlinked[i];
                string typeJa = GetMenuControlTypeLabel(rf.MenuControlType);
                string cleanDisplay = StripRichTextTags(rf.DisplayLabel);
                string label = string.IsNullOrEmpty(typeJa) ? cleanDisplay : $"{cleanDisplay} [{typeJa}]";
                DrawReferenceRow(label, rf.TargetObject);
            }
        }

        private static string StripRichTextTags(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            return Regex.Replace(text, "<[^>]+>", string.Empty).Trim();
        }

        private void DrawGroupedAnimatorReferences(ParameterSnapshot p)
        {
            var grouped = new Dictionary<string, List<ParameterReference>>(StringComparer.Ordinal);
            var order = new List<string>();

            for (int i = 0; i < p.References.Count; i++)
            {
                ParameterReference rf = p.References[i];
                if (rf.Kind != ReferenceKind.AnimatorTransition
                    && rf.Kind != ReferenceKind.AnimatorAnyStateTransition
                    && rf.Kind != ReferenceKind.AnimatorBlendTree
                    && rf.Kind != ReferenceKind.AnimatorStateProperty)
                {
                    continue;
                }

                string ctrlName = rf.TargetObject != null ? rf.TargetObject.name : "Animator";
                if (!grouped.TryGetValue(ctrlName, out List<ParameterReference> list))
                {
                    list = new List<ParameterReference>();
                    grouped[ctrlName] = list;
                    order.Add(ctrlName);
                }
                list.Add(rf);
            }

            for (int g = 0; g < order.Count; g++)
            {
                string ctrlName = order[g];
                List<ParameterReference> refs = grouped[ctrlName];
                UnityEngine.Object targetObj = refs[0].TargetObject;
                string foldKey = p.EffectiveName + "::" + ctrlName;
                bool expanded = _animatorGroupFoldouts.TryGetValue(foldKey, out bool cur) && cur;

                using (new EditorGUILayout.HorizontalScope())
                {
                    expanded = EditorGUILayout.Foldout(expanded, $"{ctrlName}（{refs.Count} 箇所）", true);
                    _animatorGroupFoldouts[foldKey] = expanded;
                    if (targetObj != null && GUILayout.Button("アセットを見る", GUILayout.Width(100f)))
                    {
                        PingAndSelect(targetObj);
                    }
                }

                if (expanded)
                {
                    int limit = Mathf.Min(refs.Count, 20);
                    EditorGUI.indentLevel++;
                    for (int i = 0; i < limit; i++)
                    {
                        ParameterReference rf = refs[i];
                        string detail = string.IsNullOrEmpty(rf.Detail) ? string.Empty : $" ({rf.Detail})";
                        EditorGUILayout.LabelField($"・{rf.DisplayLabel}{detail}", EditorStyles.miniLabel);
                    }
                    if (refs.Count > limit)
                    {
                        EditorGUILayout.LabelField($"…ほか {refs.Count - limit} 箇所", EditorStyles.miniLabel);
                    }
                    EditorGUI.indentLevel--;
                }
            }
        }

        private static void DrawReferenceCategoryHeader(string title)
        {
            EditorGUILayout.Space(3f);
            EditorGUILayout.LabelField(title, EditorStyles.miniBoldLabel);
        }

        private static void DrawReferenceRow(string label, UnityEngine.Object targetObj)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("・" + label, EditorStyles.miniLabel);
                if (targetObj != null)
                {
                    bool isSceneObj = targetObj is GameObject || targetObj is Component;
                    string btnLabel = isSceneObj ? "選択" : "アセットを見る";
                    float btnWidth = isSceneObj ? 56f : 100f;
                    if (GUILayout.Button(btnLabel, GUILayout.Width(btnWidth)))
                    {
                        PingAndSelect(targetObj);
                    }
                }
            }
        }

        private static void PingAndSelect(UnityEngine.Object obj)
        {
            if (obj == null)
            {
                return;
            }

            if (obj is Component comp)
            {
                Selection.activeObject = comp.gameObject;
                EditorGUIUtility.PingObject(comp.gameObject);
            }
            else if (obj is GameObject go)
            {
                Selection.activeObject = go;
                EditorGUIUtility.PingObject(go);
            }
            else
            {
                Selection.activeObject = obj;
                EditorGUIUtility.PingObject(obj);
            }
        }

        private static string GetMenuControlTypeLabel(int controlType)
        {
            switch ((VRCExpressionsMenu.Control.ControlType)controlType)
            {
                case VRCExpressionsMenu.Control.ControlType.Button: return "ボタン";
                case VRCExpressionsMenu.Control.ControlType.Toggle: return "トグル";
                case VRCExpressionsMenu.Control.ControlType.SubMenu: return "サブメニュー";
                case VRCExpressionsMenu.Control.ControlType.TwoAxisPuppet: return "2軸パペット";
                case VRCExpressionsMenu.Control.ControlType.FourAxisPuppet: return "4軸パペット";
                case VRCExpressionsMenu.Control.ControlType.RadialPuppet: return "スライダー";
                default: return string.Empty;
            }
        }

        private List<ParameterSnapshot> GetFilteredAndSortedParameters(ExParamManagerComponent comp)
        {
            if (_scanResult == null)
            {
                return new List<ParameterSnapshot>();
            }

            IEnumerable<ParameterSnapshot> query = _scanResult.Parameters;

            if (_onlyUnlinkedInListMode)
            {
                query = query.Where(p => !_scanResult.MenuReferencedParamNames.Contains(p.EffectiveName));
            }

            if (!string.IsNullOrEmpty(_selectedPrefabGroupKey))
            {
                query = query.Where(p => p.PrefabGroupKey == _selectedPrefabGroupKey);
            }

            if (!string.IsNullOrWhiteSpace(_searchText))
            {
                query = query.Where(p =>
                    p.EffectiveName.IndexOf(_searchText, StringComparison.OrdinalIgnoreCase) >= 0
                    || (!string.IsNullOrEmpty(p.PrimaryMenuLabel)
                        && p.PrimaryMenuLabel.IndexOf(_searchText, StringComparison.OrdinalIgnoreCase) >= 0));
            }

            if (_typeFilterIndex == 1) query = query.Where(p => p.ValueKind == ParameterValueKind.Float);
            else if (_typeFilterIndex == 2) query = query.Where(p => p.ValueKind == ParameterValueKind.Int);
            else if (_typeFilterIndex == 3) query = query.Where(p => p.ValueKind == ParameterValueKind.Bool);

            switch (_quickTab)
            {
                case QuickFilterTab.Reducible:
                    query = query.Where(p => p.Suggestion.HasStrictIntRecommendation || p.Suggestion.IsRadialFloatReferenceCandidate);
                    break;
                case QuickFilterTab.UnusedCandidate:
                    query = query.Where(p => p.Suggestion.IsUnusedCandidate);
                    break;
                case QuickFilterTab.ChangedOnly:
                    query = query.Where(p => HasNonKeepRule(comp, p));
                    break;
                case QuickFilterTab.Protected:
                    query = query.Where(p => p.ProtectionFlags != ProtectionFlags.None);
                    break;
            }

            return ParameterSortHelper.Sort(query, IndexToSortMode(_sortModeIndex));
        }

        private void CountTabs(
            ExParamManagerComponent comp,
            out int totalCount,
            out int reducibleCount,
            out int unusedCount,
            out int changedCount,
            out int protectedCount,
            out int unappliedStrictIntCount,
            out int unappliedStrictIntSavings)
        {
            totalCount = 0;
            reducibleCount = 0;
            unusedCount = 0;
            changedCount = 0;
            protectedCount = 0;
            unappliedStrictIntCount = 0;
            unappliedStrictIntSavings = 0;

            if (_scanResult == null)
            {
                return;
            }

            totalCount = _scanResult.Parameters.Count;
            for (int i = 0; i < _scanResult.Parameters.Count; i++)
            {
                ParameterSnapshot p = _scanResult.Parameters[i];
                if (p.Suggestion.HasStrictIntRecommendation || p.Suggestion.IsRadialFloatReferenceCandidate)
                {
                    reducibleCount++;
                }
                if (p.Suggestion.IsUnusedCandidate)
                {
                    unusedCount++;
                }
                if (HasNonKeepRule(comp, p))
                {
                    changedCount++;
                }
                if (p.ProtectionFlags != ProtectionFlags.None)
                {
                    protectedCount++;
                }
                if (p.Suggestion.HasStrictIntRecommendation && !p.IsInternalParameter && !HasNonKeepRule(comp, p))
                {
                    unappliedStrictIntCount++;
                    unappliedStrictIntSavings += p.Suggestion.IntBitSavings;
                }
            }
        }

        private static bool HasNonKeepRule(ExParamManagerComponent comp, ParameterSnapshot p)
        {
            if (comp == null || p == null || p.IsInternalParameter)
            {
                return false;
            }

            ParameterRule r = comp.FindRule(p.EffectiveName, p.SourceComponent);
            return r != null && r.action != ParameterAction.Keep;
        }

        private static int CountChangedRules(ExParamManagerComponent comp)
        {
            if (comp == null || comp.rules == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < comp.rules.Count; i++)
            {
                if (comp.rules[i] != null && comp.rules[i].action != ParameterAction.Keep)
                {
                    count++;
                }
            }
            return count;
        }

        private static int ActionToPopupIndex(ParameterAction action, bool hideResizeOption)
        {
            switch (action)
            {
                case ParameterAction.Remove: return 1;
                case ParameterAction.MakeLocal: return 2;
                case ParameterAction.ResizeBitWidth: return hideResizeOption ? 0 : 3;
                default: return 0;
            }
        }

        private static ParameterAction PopupIndexToAction(int index, bool hideResizeOption)
        {
            switch (index)
            {
                case 1: return ParameterAction.Remove;
                case 2: return ParameterAction.MakeLocal;
                case 3: return hideResizeOption ? ParameterAction.Keep : ParameterAction.ResizeBitWidth;
                default: return ParameterAction.Keep;
            }
        }

        private static ParameterSortMode IndexToSortMode(int sortIndex)
        {
            switch (sortIndex)
            {
                case 1: return ParameterSortMode.NameAscending;
                case 2: return ParameterSortMode.ReferenceCountAscending;
                case 3: return ParameterSortMode.TypeOrder;
                case 0:
                default: return ParameterSortMode.BitCostDescending;
            }
        }

        private void DrawWheelPane(ExParamManagerComponent comp, float paneWidth, float maxHeight)
        {
            var callbacks = new ExMenuWheelCallbacks
            {
                OnNavigateToNode = node =>
                {
                    if (node == null) return;
                    _pendingUiAction = () =>
                    {
                        _wheelState.Path.Add(node);
                        _wheelCurrentNodeId = node.NodeId;
                        _wheelState.PageIndex = 0;
                        _wheelState.SelectedItemId = string.Empty;
                        _wheelShowSubmenuSummary = true;
                        _wheelSelectedParamKey = node.ParentItem != null ? node.ParentItem.PrimaryParameterName : string.Empty;
                        Repaint();
                    };
                    Repaint();
                },
                OnNavigateToBreadcrumbIndex = idx =>
                {
                    _pendingUiAction = () =>
                    {
                        if (idx >= 0 && idx < _wheelState.Path.Count)
                        {
                            _wheelState.Path.RemoveRange(idx + 1, _wheelState.Path.Count - (idx + 1));
                            ExMenuNode cur = _wheelState.Path[_wheelState.Path.Count - 1];
                            _wheelCurrentNodeId = cur.NodeId;
                            _wheelState.PageIndex = 0;
                            _wheelState.SelectedItemId = string.Empty;
                            _wheelShowSubmenuSummary = true;
                            _wheelSelectedParamKey = cur.ParentItem != null ? cur.ParentItem.PrimaryParameterName : string.Empty;
                            Repaint();
                        }
                    };
                    Repaint();
                },
                OnNavigateBack = () =>
                {
                    _pendingUiAction = () =>
                    {
                        if (_wheelState.Path.Count > 1)
                        {
                            _wheelState.Path.RemoveAt(_wheelState.Path.Count - 1);
                            ExMenuNode cur = _wheelState.Path[_wheelState.Path.Count - 1];
                            _wheelCurrentNodeId = cur.NodeId;
                            _wheelState.PageIndex = 0;
                            _wheelState.SelectedItemId = string.Empty;
                            _wheelShowSubmenuSummary = true;
                            _wheelSelectedParamKey = cur.ParentItem != null ? cur.ParentItem.PrimaryParameterName : string.Empty;
                            Repaint();
                        }
                    };
                    Repaint();
                },
                OnPageChanged = nextPage =>
                {
                    _pendingUiAction = () =>
                    {
                        _wheelState.PageIndex = nextPage;
                        Repaint();
                    };
                    Repaint();
                },
                OnSelectItem = item =>
                {
                    if (item == null) return;
                    _pendingUiAction = () =>
                    {
                        _wheelState.SelectedItemId = item.ItemId;
                        _wheelShowSubmenuSummary = false;
                        _wheelSelectedParamKey = !string.IsNullOrEmpty(item.PrimaryParameterName)
                            ? item.PrimaryParameterName
                            : string.Empty;
                        Repaint();
                    };
                    Repaint();
                },
                OnClearSelection = () =>
                {
                    _pendingUiAction = () =>
                    {
                        _wheelState.SelectedItemId = string.Empty;
                        _wheelShowSubmenuSummary = true;
                        _wheelSelectedParamKey = string.Empty;
                        Repaint();
                    };
                    Repaint();
                },
                OnApplyParameterAction = (param, action) =>
                {
                    ApplyParameterAction(comp, param, action);
                    _wheelSelectedParamKey = param.EffectiveName;
                    Repaint();
                },
                OnPingTarget = PingAndSelect,
                OnSwitchToUnlinkedList = () =>
                {
                    _pendingUiAction = () =>
                    {
                        _onlyUnlinkedInListMode = true;
                        _quickTab = QuickFilterTab.All;
                        _viewMode = ViewMode.ParameterList;
                        EditorPrefs.SetInt(ViewModePrefKey, (int)_viewMode);
                        EnsureValidSelection();
                        Repaint();
                    };
                    Repaint();
                },
            };

            _wheelDrawer.Draw(_scanResult, comp, _wheelState, _paramLookup, callbacks, this, paneWidth, maxHeight);
        }

        private ExMenuItemEntry FindSelectedWheelItem()
        {
            if (string.IsNullOrEmpty(_wheelState.SelectedItemId) || _wheelState.Path.Count == 0)
            {
                return null;
            }

            ExMenuNode current = _wheelState.Path[_wheelState.Path.Count - 1];
            for (int i = 0; i < current.Items.Count; i++)
            {
                if (string.Equals(current.Items[i].ItemId, _wheelState.SelectedItemId, StringComparison.Ordinal))
                {
                    return current.Items[i];
                }
            }

            return null;
        }

        private void DrawWheelRightDetailPanel(ExParamManagerComponent comp, bool isCompact)
        {
            float estimatedDetailWidth = isCompact
                ? Mathf.Max(260f, position.width - 28f)
                : Mathf.Max(MinRightPaneWidth, position.width * (1f - _leftPaneRatio) - 28f);
            bool narrowDetail = estimatedDetailWidth < 460f;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
            {
                ExMenuNode currentNode = _wheelState.Path.Count > 0 ? _wheelState.Path[_wheelState.Path.Count - 1] : null;
                if (currentNode == null)
                {
                    DrawBeginnerQuickGuide();
                    return;
                }

                ValidateCurrentWheelSelection();
                ExMenuItemEntry selectedItem = FindSelectedWheelItem();
                ParameterSnapshot directParam = null;
                bool showDirectParam = selectedItem == null
                    && !_wheelShowSubmenuSummary
                    && !string.IsNullOrEmpty(_wheelSelectedParamKey)
                    && IsWheelParamValidForNode(currentNode, null, _wheelSelectedParamKey)
                    && _paramLookup.TryGetValue(_wheelSelectedParamKey, out directParam);

                DrawWheelDetailContextHeader(comp, currentNode, selectedItem, directParam);

                _rightScroll = EditorGUILayout.BeginScrollView(_rightScroll);
                try
                {
                    if (selectedItem != null)
                    {
                        DrawSelectedWheelItemDetail(comp, selectedItem, narrowDetail);
                    }
                    else if (showDirectParam && directParam != null)
                    {
                        DrawSharedParameterWarningIfNeeded(directParam);
                        ParameterRule rule = comp != null ? comp.FindRule(directParam.EffectiveName, directParam.SourceComponent) : null;
                        DrawDetailOverviewCard(directParam);
                        EditorGUILayout.Space(6f);
                        DrawDetailActionSection(comp, directParam, rule, narrowDetail);
                        EditorGUILayout.Space(6f);
                        DrawDetailComparisonCard(comp, directParam, rule, narrowDetail);
                        EditorGUILayout.Space(6f);
                        DrawDetailReferencesSection(directParam);
                    }
                    else
                    {
                        DrawSubmenuSummaryDetail(comp, currentNode, narrowDetail);
                    }
                }
                finally
                {
                    EditorGUILayout.EndScrollView();
                }
            }
        }

        private string BuildWheelBreadcrumbPathText()
        {
            if (_wheelState.Path.Count == 0)
            {
                return "ルートメニュー";
            }

            var titles = new string[_wheelState.Path.Count];
            for (int i = 0; i < _wheelState.Path.Count; i++)
            {
                titles[i] = _wheelState.Path[i].Title;
            }
            return string.Join(" > ", titles);
        }

        private void DrawWheelDetailContextHeader(
            ExParamManagerComponent comp,
            ExMenuNode currentNode,
            ExMenuItemEntry selectedItem,
            ParameterSnapshot directParam)
        {
            string breadcrumbPath = BuildWheelBreadcrumbPathText();
            bool isSummaryHeader = selectedItem == null && (_wheelShowSubmenuSummary || directParam == null);
            float accentHeight = isSummaryHeader ? 34f : 22f;

            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox, GUILayout.ExpandHeight(false)))
            {
                Rect accentRect = GUILayoutUtility.GetRect(4f, accentHeight, GUILayout.Width(4f), GUILayout.Height(accentHeight));
                if (Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(accentRect, new Color(0.28f, 0.82f, 0.98f, 1f));
                }

                if (selectedItem != null)
                {
                    using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true)))
                    {
                        EditorGUILayout.LabelField($"◉ ホイール選択中: {breadcrumbPath} > {selectedItem.DisplayName}", _boldNameStyle);
                    }

                    if (GUILayout.Button("← 階層一覧へ", EditorStyles.miniButton, GUILayout.Width(92f), GUILayout.Height(20f)))
                    {
                        _pendingUiAction = () =>
                        {
                            _wheelState.SelectedItemId = string.Empty;
                            _wheelShowSubmenuSummary = true;
                            _wheelSelectedParamKey = string.Empty;
                            Repaint();
                        };
                        Repaint();
                    }

                    if (selectedItem.TargetObject != null && GUILayout.Button("場所を見る", EditorStyles.miniButton, GUILayout.Width(74f), GUILayout.Height(20f)))
                    {
                        PingAndSelect(selectedItem.TargetObject);
                    }
                }
                else if (!_wheelShowSubmenuSummary && directParam != null)
                {
                    using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true)))
                    {
                        EditorGUILayout.LabelField($"◉ 「{currentNode.Title}」内のパラメータ: {directParam.EffectiveName}", _boldNameStyle);
                    }

                    if (GUILayout.Button("← 階層一覧へ", EditorStyles.miniButton, GUILayout.Width(92f), GUILayout.Height(20f)))
                    {
                        _pendingUiAction = () =>
                        {
                            _wheelShowSubmenuSummary = true;
                            _wheelSelectedParamKey = string.Empty;
                            Repaint();
                        };
                        Repaint();
                    }
                }
                else
                {
                    int afterBits = ExMenuWheelDrawer.ComputeNodeAfterBits(currentNode, comp, _paramLookup);
                    string bitInfo = currentNode.TotalBeforeBits != afterBits
                        ? $"配下 {currentNode.UniqueParameterNames.Count} 件 / 合計 {currentNode.TotalBeforeBits}b → {afterBits}b"
                        : $"配下 {currentNode.UniqueParameterNames.Count} 件 / 合計 {currentNode.TotalBeforeBits}b";

                    using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true)))
                    {
                        EditorGUILayout.LabelField($"📁 表示中の階層: {breadcrumbPath}", _boldNameStyle);
                        EditorGUILayout.LabelField(bitInfo, _subLabelStyle);
                    }
                }
            }
        }

        private void DrawSelectedWheelItemDetail(
            ExParamManagerComponent comp,
            ExMenuItemEntry selectedItem,
            bool narrowDetail)
        {
            if (selectedItem.ParameterNames.Count == 0)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(selectedItem.DisplayName, _sectionHeaderStyle);
                    string kindJa = GetMenuControlTypeLabel(selectedItem.ControlType);
                    EditorGUILayout.LabelField($"種別: {(string.IsNullOrEmpty(kindJa) ? "項目" : kindJa)} / 消費: 0 bit", _wrappedMiniStyle);
                    EditorGUILayout.HelpBox("このメニュー項目には Expression Parameter が紐づいていません（0 bit）。", MessageType.Info);
                }
                return;
            }

            if (selectedItem.ParameterNames.Count >= 2)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField($"このメニュー項目が使うパラメータ（{selectedItem.ParameterNames.Count} 個）", EditorStyles.miniBoldLabel);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        for (int i = 0; i < selectedItem.ParameterNames.Count; i++)
                        {
                            string pName = selectedItem.ParameterNames[i];
                            bool active = string.Equals(_wheelSelectedParamKey, pName, StringComparison.Ordinal);
                            Color prev = GUI.backgroundColor;
                            if (active) GUI.backgroundColor = new Color(0.32f, 0.58f, 0.90f, 1f);
                            if (GUILayout.Button(pName, EditorStyles.miniButton, GUILayout.Height(20f)))
                            {
                                _wheelSelectedParamKey = pName;
                            }
                            GUI.backgroundColor = prev;
                        }
                    }
                }
                EditorGUILayout.Space(4f);
            }

            string targetName = !string.IsNullOrEmpty(_wheelSelectedParamKey) && selectedItem.ParameterNames.Contains(_wheelSelectedParamKey)
                ? _wheelSelectedParamKey
                : selectedItem.PrimaryParameterName;

            if (!_paramLookup.TryGetValue(targetName, out ParameterSnapshot p))
            {
                EditorGUILayout.HelpBox($"パラメータ「{targetName}」は同期パラメータ一覧に見つかりません（ローカル/未定義の可能性があります）。", MessageType.Info);
                return;
            }

            DrawSharedParameterWarningIfNeeded(p);
            ParameterRule rule = comp != null ? comp.FindRule(p.EffectiveName, p.SourceComponent) : null;
            DrawDetailOverviewCard(p);
            EditorGUILayout.Space(6f);
            DrawDetailActionSection(comp, p, rule, narrowDetail);
            EditorGUILayout.Space(6f);
            DrawDetailComparisonCard(comp, p, rule, narrowDetail);
            EditorGUILayout.Space(6f);
            DrawDetailReferencesSection(p);
        }

        private void DrawSharedParameterWarningIfNeeded(ParameterSnapshot p)
        {
            if (p == null || _scanResult == null)
            {
                return;
            }

            if (_scanResult.MenuItemLabelsByParam.TryGetValue(p.EffectiveName, out List<string> labels) && labels.Count >= 2)
            {
                string joined = string.Join(" / ", labels.Distinct().Take(6));
                string suffix = labels.Distinct().Count() > 6 ? " ほか" : string.Empty;
                EditorGUILayout.HelpBox(
                    $"共有注意: このパラメータはメニュー内 {labels.Count} 箇所で共有されています（{joined}{suffix}）。「削除 (0b)」を選ぶと他の共有項目も無効になります。",
                    MessageType.Warning);
                EditorGUILayout.Space(2f);
            }
        }

        private void DrawSubmenuSummaryDetail(ExParamManagerComponent comp, ExMenuNode currentNode, bool narrowDetail)
        {
            if (currentNode.ParentItem != null && currentNode.ParentItem.ParameterNames.Count > 0)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("このサブメニュー項目自体に紐づくパラメータ", EditorStyles.miniBoldLabel);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField(string.Join(", ", currentNode.ParentItem.ParameterNames), _wrappedMiniStyle);
                        if (GUILayout.Button("詳細を見る", EditorStyles.miniButton, GUILayout.Width(82f)))
                        {
                            string pName = currentNode.ParentItem.PrimaryParameterName;
                            _pendingUiAction = () =>
                            {
                                _wheelState.SelectedItemId = string.Empty;
                                _wheelShowSubmenuSummary = false;
                                _wheelSelectedParamKey = pName;
                                Repaint();
                            };
                            Repaint();
                        }
                    }
                }
                EditorGUILayout.Space(4f);
            }

            var nodeParams = new List<ParameterSnapshot>();
            for (int i = 0; i < currentNode.UniqueParameterNames.Count; i++)
            {
                if (_paramLookup.TryGetValue(currentNode.UniqueParameterNames[i], out ParameterSnapshot snap))
                {
                    nodeParams.Add(snap);
                }
            }
            nodeParams = ParameterSortHelper.Sort(nodeParams, ParameterSortMode.BitCostDescending);

            int afterBits = ExMenuWheelDrawer.ComputeNodeAfterBits(currentNode, comp, _paramLookup);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField($"{currentNode.Title} 配下のパラメータ（{nodeParams.Count} 件）", _sectionHeaderStyle);
                string bitLine = currentNode.TotalBeforeBits != afterBits
                    ? $"重複除外 合計消費: {currentNode.TotalBeforeBits} bit → {afterBits} bit（-{currentNode.TotalBeforeBits - afterBits} bit）"
                    : $"重複除外 合計消費: {currentNode.TotalBeforeBits} bit";
                EditorGUILayout.LabelField(bitLine, _wrappedMiniStyle);

                // Q3=A: サブメニュー単位の一括操作（ルート以外＆安全・このサブメニュー専用のみ）
                if (_wheelState.Path.Count > 1 && nodeParams.Count > 0)
                {
                    var safeTargets = new List<ParameterSnapshot>();
                    int excludedCount = 0;
                    for (int i = 0; i < nodeParams.Count; i++)
                    {
                        if (IsSafeSubmenuExclusiveParameter(currentNode, nodeParams[i]))
                        {
                            safeTargets.Add(nodeParams[i]);
                        }
                        else
                        {
                            excludedCount++;
                        }
                    }

                    EditorGUILayout.Space(4f);
                    if (comp == null)
                    {
                        EditorGUILayout.LabelField("削除: 同期 0b＋メニュー非表示 ／ 自分だけ: 同期 0b・自分の画面のみ動作（元アセット無変更）", _wrappedMiniStyle);
                        if (_targetAvatar != null && GUILayout.Button("ExParam Manager を追加して編集を始める", GUILayout.Height(22f)))
                        {
                            Undo.AddComponent<ExParamManagerComponent>(_targetAvatar.gameObject);
                            RunScan();
                        }
                    }
                    else if (safeTargets.Count > 0)
                    {
                        string exclNote = excludedCount > 0 ? $"（共有・保護 {excludedCount} 件は自動除外）" : string.Empty;
                        EditorGUILayout.LabelField($"安全一括操作（対象 {safeTargets.Count} 件{exclNote}）", EditorStyles.miniBoldLabel);

                        CalculateBatchActionSavings(comp, safeTargets, ParameterAction.Remove, out int removeSavings, out int totalOrigBits);
                        CalculateBatchActionSavings(comp, safeTargets, ParameterAction.MakeLocal, out int localSavings, out _);
                        string removeLabel = BuildSubmenuBatchButtonLabel(ParameterAction.Remove, safeTargets.Count, removeSavings);
                        string localLabel = BuildSubmenuBatchButtonLabel(ParameterAction.MakeLocal, safeTargets.Count, localSavings);
                        string removeTip = $"対象 {safeTargets.Count} 件（元合計 {totalOrigBits}b）の同期を 0 bit にし、ビルド時にパラメータと専用メニューを非表示にします（元アセット無変更）。";
                        string localTip = $"対象 {safeTargets.Count} 件（元合計 {totalOrigBits}b）の同期を 0 bit にします（自分の画面では動作し、他プレイヤーには同期されません）。";

                        if (!narrowDetail)
                        {
                            using (new EditorGUILayout.HorizontalScope())
                            {
                                DrawSubmenuBatchButton(comp, safeTargets, ParameterAction.Remove, removeLabel, removeTip, new Color(0.85f, 0.35f, 0.35f, 1f));
                                DrawSubmenuBatchButton(comp, safeTargets, ParameterAction.MakeLocal, localLabel, localTip, new Color(0.32f, 0.62f, 0.92f, 1f));
                            }
                        }
                        else
                        {
                            DrawSubmenuBatchButton(comp, safeTargets, ParameterAction.Remove, removeLabel, removeTip, new Color(0.85f, 0.35f, 0.35f, 1f));
                            DrawSubmenuBatchButton(comp, safeTargets, ParameterAction.MakeLocal, localLabel, localTip, new Color(0.32f, 0.62f, 0.92f, 1f));
                        }

                        EditorGUILayout.LabelField("削除: 同期 0b＋メニュー非表示 ／ 自分だけ: 同期 0b・自分の画面のみ動作", _wrappedMiniStyle);
                    }
                    else
                    {
                        EditorGUILayout.HelpBox("このサブメニュー内のパラメータはすべて他メニュー共有または保護対象のため、一括操作対象はありません（個別に確認してください）。", MessageType.None);
                    }
                }
            }

            EditorGUILayout.Space(4f);

            if (nodeParams.Count == 0)
            {
                EditorGUILayout.HelpBox("この階層配下には同期パラメータが紐づいていません（左のホイール項目をクリックすると個別確認できます）。", MessageType.Info);
                return;
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("項目を選ぶか下の行をクリックして詳細・削減を操作", EditorStyles.miniBoldLabel);
                for (int i = 0; i < nodeParams.Count; i++)
                {
                    ParameterSnapshot p = nodeParams[i];
                    ParameterRule rule = comp != null ? comp.FindRule(p.EffectiveName, p.SourceComponent) : null;
                    int after = EstimateSingleAfterBit(comp, p, rule);
                    string bText = p.EffectiveBitCost != after ? $"{p.EffectiveBitCost}→{after}b" : $"{p.EffectiveBitCost}b";

                    using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                    {
                        if (GUILayout.Button(new GUIContent(p.EffectiveName, p.EffectiveName), _boldNameStyle, GUILayout.ExpandWidth(true), GUILayout.Height(22f)))
                        {
                            string pName = p.EffectiveName;
                            _pendingUiAction = () =>
                            {
                                _wheelState.SelectedItemId = string.Empty;
                                _wheelShowSubmenuSummary = false;
                                _wheelSelectedParamKey = pName;
                                Repaint();
                            };
                            Repaint();
                        }

                        GUILayout.Label(bText, _subLabelStyle, GUILayout.Width(44f), GUILayout.Height(22f));
                        DrawInlineActionSelector(comp, p, rule, 90f);
                    }
                }
            }
        }

        private void DrawSubmenuBatchButton(
            ExParamManagerComponent comp,
            List<ParameterSnapshot> targets,
            ParameterAction action,
            string label,
            string tooltip,
            Color tint)
        {
            Color prev = GUI.backgroundColor;
            GUI.backgroundColor = tint;
            if (GUILayout.Button(new GUIContent(label, tooltip), GUILayout.Height(22f)))
            {
                ExParamManagerEditor.RecordEdit(comp, $"Batch {action} Submenu Parameters");
                for (int i = 0; i < targets.Count; i++)
                {
                    ParameterSnapshot p = targets[i];
                    ParameterRule r = comp.GetOrCreateRule(
                        p.EffectiveName,
                        p.SourceComponent,
                        p.SourceObjectPath,
                        p.IsInternalParameter,
                        p.OriginalName);
                    r.disabled = false;
                    r.action = action;
                }
            }
            GUI.backgroundColor = prev;
        }

        public static void CalculateBatchActionSavings(
            ExParamManagerComponent comp,
            IReadOnlyList<ParameterSnapshot> targets,
            ParameterAction action,
            out int additionalSavingsBits,
            out int totalOriginalBits)
        {
            additionalSavingsBits = 0;
            totalOriginalBits = 0;
            if (targets == null)
            {
                return;
            }

            for (int i = 0; i < targets.Count; i++)
            {
                ParameterSnapshot p = targets[i];
                if (p == null)
                {
                    continue;
                }

                totalOriginalBits += p.EffectiveBitCost;
                ParameterRule rule = comp != null ? comp.FindRule(p.EffectiveName, p.SourceComponent) : null;
                int currentAfter = EstimateSingleAfterBit(comp, p, rule);
                int nextAfter = (action == ParameterAction.Remove || action == ParameterAction.MakeLocal) ? 0 : currentAfter;
                additionalSavingsBits += Mathf.Max(0, currentAfter - nextAfter);
            }
        }

        public static string BuildSubmenuBatchButtonLabel(ParameterAction action, int targetCount, int additionalSavingsBits)
        {
            string verb = action == ParameterAction.MakeLocal ? "まとめて自分だけ" : "まとめて削除";
            return additionalSavingsBits > 0
                ? $"{verb}（{targetCount}件 / -{additionalSavingsBits}b）"
                : $"{verb}（{targetCount}件・適用後 0b）";
        }

        public static string BuildReducibleTabLabel(int reducibleCount, bool hasSdk3106, bool compact)
        {
            if (hasSdk3106)
            {
                return $"減らせそう ({reducibleCount})";
            }

            return compact
                ? $"bit縮小 (現SDK不可・{reducibleCount})"
                : $"bit縮小候補 (現SDK非対応・{reducibleCount}件)";
        }

        private bool IsSafeSubmenuExclusiveParameter(ExMenuNode currentNode, ParameterSnapshot p)
        {
            if (currentNode == null || p == null || p.IsInternalParameter || p.ProtectionFlags != ProtectionFlags.None)
            {
                return false;
            }

            if (_scanResult == null || !_scanResult.MenuItemLabelsByParam.TryGetValue(p.EffectiveName, out List<string> allLabels))
            {
                return false;
            }

            int occurrencesInNode = CountParamOccurrencesInNode(currentNode, p.EffectiveName);
            return occurrencesInNode > 0 && occurrencesInNode == allLabels.Count;
        }

        private static int CountParamOccurrencesInNode(ExMenuNode node, string paramName)
        {
            if (node == null || string.IsNullOrEmpty(paramName))
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < node.Items.Count; i++)
            {
                ExMenuItemEntry item = node.Items[i];
                for (int p = 0; p < item.ParameterNames.Count; p++)
                {
                    if (string.Equals(item.ParameterNames[p], paramName, StringComparison.Ordinal))
                    {
                        count++;
                    }
                }

                if (item.SubMenuNode != null)
                {
                    count += CountParamOccurrencesInNode(item.SubMenuNode, paramName);
                }
            }

            return count;
        }

        internal static int EstimateSingleAfterBit(ExParamManagerComponent comp, ParameterSnapshot p, ParameterRule rule)
        {
            if (comp == null || !comp.enabledOnBuild || rule == null || rule.disabled || rule.action == ParameterAction.Keep || p.IsInternalParameter)
            {
                return p.EffectiveBitCost;
            }

            return EstimateRuleAfterBit(p, rule);
        }

        private static int EstimateRuleAfterBit(ParameterSnapshot p, ParameterRule rule)
        {
            if (rule == null || rule.action == ParameterAction.Keep || p.IsInternalParameter)
            {
                return p.EffectiveBitCost;
            }

            switch (rule.action)
            {
                case ParameterAction.Remove:
                case ParameterAction.MakeLocal:
                    return 0;
                case ParameterAction.ResizeBitWidth:
                    if (!p.IsSynced || p.ValueKind == ParameterValueKind.Bool || !EnvironmentCapabilities.HasVrcSdk3106)
                    {
                        return p.EffectiveBitCost;
                    }
                    return rule.GetClampedBitWidth();
                default:
                    return p.EffectiveBitCost;
            }
        }
    }
}
