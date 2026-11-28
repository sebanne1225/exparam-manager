using System;
using System.Collections.Generic;

namespace Sebanne.ExParamManager.Editor
{
    /// <summary>
    /// クイックタブ（すべて / 減らせそう / 未使用かも / 変更あり / 注意あり）。一覧タブとホイールタブで共有。
    /// </summary>
    public enum QuickFilterTab
    {
        All = 0,
        Reducible = 1,
        UnusedCandidate = 2,
        ChangedOnly = 3,
        Protected = 4,
    }

    /// <summary>
    /// 検索・クイックタブ・型・衣装の絞り込み（一覧タブとホイールタブで共有）。Unity の画面に依存しない判定だけ。
    /// 一覧の「メニューに無い物だけ」と並び替えは一覧だけの物なので含めない。
    /// </summary>
    public readonly struct ParameterFilter
    {
        public readonly QuickFilterTab QuickTab;
        public readonly string SearchText;
        public readonly int TypeFilterIndex; // 0=全型, 1=Float, 2=Int, 3=Bool
        public readonly string PrefabGroupKey;

        public ParameterFilter(QuickFilterTab quickTab, string searchText, int typeFilterIndex, string prefabGroupKey)
        {
            QuickTab = quickTab;
            SearchText = searchText ?? string.Empty;
            TypeFilterIndex = typeFilterIndex;
            PrefabGroupKey = prefabGroupKey ?? string.Empty;
        }

        /// <summary>どれか 1 つでも絞り込みがかかっているか（空白だけの検索は数えない）。</summary>
        public bool IsActive => SelectionBatchRules.IsListRangeNarrowed(QuickTab == QuickFilterTab.All, SearchText, TypeFilterIndex, PrefabGroupKey);

        /// <summary>文字列が検索に当たるか（大文字小文字を区別しない・検索が空白だけなら当たらない）。</summary>
        public static bool TextHitsSearch(string text, string searchText)
        {
            return !string.IsNullOrWhiteSpace(searchText)
                && !string.IsNullOrEmpty(text)
                && text.IndexOf(searchText, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// パラメータが全部の絞り込みに合うか。検索は「パラメータ名」か「メニューの名前（最初に見つかった物）」に当てる。
        /// <paramref name="hasChange"/> は「変更あり」の判定（null なら変更なし扱い）。
        /// </summary>
        public bool Matches(ParameterSnapshot p, Func<ParameterSnapshot, bool> hasChange)
        {
            if (p == null)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(PrefabGroupKey) && p.PrefabGroupKey != PrefabGroupKey)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(SearchText)
                && !TextHitsSearch(p.EffectiveName, SearchText)
                && !TextHitsSearch(p.PrimaryMenuLabel, SearchText))
            {
                return false;
            }

            if ((TypeFilterIndex == 1 && p.ValueKind != ParameterValueKind.Float)
                || (TypeFilterIndex == 2 && p.ValueKind != ParameterValueKind.Int)
                || (TypeFilterIndex == 3 && p.ValueKind != ParameterValueKind.Bool))
            {
                return false;
            }

            switch (QuickTab)
            {
                case QuickFilterTab.Reducible:
                    return p.Suggestion.HasStrictIntRecommendation || p.Suggestion.IsRadialFloatReferenceCandidate;
                case QuickFilterTab.UnusedCandidate:
                    return p.Suggestion.IsUnusedCandidate;
                case QuickFilterTab.ChangedOnly:
                    return hasChange != null && hasChange(p);
                case QuickFilterTab.Protected:
                    return p.ProtectionFlags != ProtectionFlags.None;
                default:
                    return true;
            }
        }

        /// <summary>
        /// 絞り込みに合うパラメータ名の集合（ホイールの暗転・対象に使う）。絞り込みが無ければ null（暗くしない）。
        /// 絞り込みはあるが 1 つも合わない時は空の集合。
        /// </summary>
        public HashSet<string> BuildMatchingNames(IEnumerable<ParameterSnapshot> parameters, Func<ParameterSnapshot, bool> hasChange)
        {
            if (!IsActive)
            {
                return null;
            }

            var set = new HashSet<string>(StringComparer.Ordinal);
            if (parameters == null)
            {
                return set;
            }

            foreach (ParameterSnapshot p in parameters)
            {
                if (p != null && !string.IsNullOrEmpty(p.EffectiveName) && Matches(p, hasChange))
                {
                    set.Add(p.EffectiveName);
                }
            }
            return set;
        }
    }

    /// <summary>
    /// 右パネルの対象を決める選択の 3 状態。
    /// </summary>
    public enum ParameterSelectionMode
    {
        /// <summary>表示中すべてが対象（何も光らせない）。</summary>
        All = 0,
        /// <summary>Ctrl / Shift クリックで選んだ物だけが対象。</summary>
        Multi = 1,
        /// <summary>普通のクリックで 1 つだけ。今の詳細表示。</summary>
        Single = 2,
    }

    /// <summary>
    /// パラメーター一覧とホイールで共通に使う選択状態（全部 / 複数 / 1 つ）。
    /// Unity の画面に依存しない純粋なクラス（EditMode テスト対象）。
    /// キーは一覧ならパラメータ名、ホイールならメニュー項目 ID。
    /// </summary>
    [Serializable]
    public sealed class ParameterSelectionModel
    {
        [UnityEngine.SerializeField] private ParameterSelectionMode _mode = ParameterSelectionMode.All;
        [UnityEngine.SerializeField] private List<string> _keys = new List<string>();
        [UnityEngine.SerializeField] private string _anchorKey = string.Empty;

        public ParameterSelectionMode Mode => _mode;

        /// <summary>Shift 範囲選択の起点（最後に普通クリック or Ctrl クリックした物）。</summary>
        public string AnchorKey => _anchorKey ?? string.Empty;

        public IReadOnlyList<string> SelectedKeys => Keys;

        public int Count => Keys.Count;

        public string SingleKey => _mode == ParameterSelectionMode.Single && Keys.Count > 0 ? Keys[0] : string.Empty;

        private List<string> Keys => _keys ?? (_keys = new List<string>());

        /// <summary>「全部が対象」へ戻す（サブメニューを開いた・絞り込みを変えた・Esc・空白クリック）。</summary>
        public void Reset()
        {
            Keys.Clear();
            _anchorKey = string.Empty;
            _mode = ParameterSelectionMode.All;
        }

        /// <summary>普通のクリック: その 1 つだけを選ぶ。</summary>
        public void SelectSingle(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                Reset();
                return;
            }

            Keys.Clear();
            Keys.Add(key);
            _anchorKey = key;
            _mode = ParameterSelectionMode.Single;
        }

        /// <summary>Ctrl（Mac は Cmd）クリック: 1 つずつ足す・外す。空になったら「全部が対象」へ戻る。</summary>
        public void ToggleMulti(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            if (_mode == ParameterSelectionMode.All)
            {
                Keys.Clear();
            }

            int idx = Keys.IndexOf(key);
            if (idx >= 0)
            {
                Keys.RemoveAt(idx);
            }
            else
            {
                Keys.Add(key);
            }

            _anchorKey = key;
            _mode = Keys.Count > 0 ? ParameterSelectionMode.Multi : ParameterSelectionMode.All;
        }

        /// <summary>
        /// Shift クリック: アンカーからクリックした物までを、今の並び順で選ぶ。
        /// <paramref name="additive"/> が true（Ctrl+Shift）なら今の選択に足す。アンカーは動かさない。
        /// アンカーが並びに無い時は、クリックした物だけを選んでアンカーにする。
        /// </summary>
        public void SelectRange(string key, IReadOnlyList<string> order, bool additive)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            int to = IndexOf(order, key);
            int from = IndexOf(order, AnchorKey);
            if (to < 0 || from < 0)
            {
                if (!additive || _mode == ParameterSelectionMode.All)
                {
                    Keys.Clear();
                }
                if (!Keys.Contains(key))
                {
                    Keys.Add(key);
                }
                _anchorKey = key;
                _mode = ParameterSelectionMode.Multi;
                return;
            }

            if (!additive || _mode == ParameterSelectionMode.All)
            {
                Keys.Clear();
            }

            int lo = Math.Min(from, to);
            int hi = Math.Max(from, to);
            for (int i = lo; i <= hi; i++)
            {
                string k = order[i];
                if (!string.IsNullOrEmpty(k) && !Keys.Contains(k))
                {
                    Keys.Add(k);
                }
            }

            _mode = Keys.Count > 0 ? ParameterSelectionMode.Multi : ParameterSelectionMode.All;
        }

        /// <summary>修飾キーに応じて普通 / Ctrl / Shift のクリックを振り分ける（両タブ共通の入口）。</summary>
        public void ApplyClick(string key, bool actionKey, bool shift, IReadOnlyList<string> order)
        {
            if (shift)
            {
                SelectRange(key, order, additive: actionKey);
            }
            else if (actionKey)
            {
                ToggleMulti(key);
            }
            else
            {
                SelectSingle(key);
            }
        }

        public bool Contains(string key)
        {
            return !string.IsNullOrEmpty(key) && Keys.Contains(key);
        }

        /// <summary>光らせるかどうか（「全部が対象」の時は何も光らせない）。</summary>
        public bool IsHighlighted(string key)
        {
            return _mode != ParameterSelectionMode.All && Contains(key);
        }

        public bool IsMultiSelected(string key)
        {
            return _mode == ParameterSelectionMode.Multi && Contains(key);
        }

        /// <summary>無くなった（絞り込みで消えた・再スキャンで消えた）キーを外す。空になれば「全部が対象」へ。</summary>
        public void Prune(Predicate<string> isValid)
        {
            if (isValid == null || _mode == ParameterSelectionMode.All)
            {
                return;
            }

            Keys.RemoveAll(k => !isValid(k));
            if (Keys.Count == 0)
            {
                Reset();
            }
            else if (_mode == ParameterSelectionMode.Single && Keys.Count > 1)
            {
                _mode = ParameterSelectionMode.Multi;
            }
        }

        /// <summary>
        /// いま対象の物を返す。「全部が対象」なら表示中すべて、それ以外は選んだ物を表示中の並び順で。
        /// </summary>
        public List<T> ResolveTargets<T>(IReadOnlyList<T> visible, Func<T, string> keyOf)
        {
            var result = new List<T>();
            if (visible == null || keyOf == null)
            {
                return result;
            }

            for (int i = 0; i < visible.Count; i++)
            {
                T item = visible[i];
                if (_mode == ParameterSelectionMode.All || Contains(keyOf(item)))
                {
                    result.Add(item);
                }
            }
            return result;
        }

        private static int IndexOf(IReadOnlyList<string> order, string key)
        {
            if (order == null || string.IsNullOrEmpty(key))
            {
                return -1;
            }

            for (int i = 0; i < order.Count; i++)
            {
                if (string.Equals(order[i], key, StringComparison.Ordinal))
                {
                    return i;
                }
            }
            return -1;
        }
    }

    /// <summary>
    /// まとめて系ボタンの出し方と対象の決め方（Unity の画面に依存しない判定だけ）。
    /// </summary>
    public static class SelectionBatchRules
    {
        /// <summary>
        /// 一覧タブで範囲が絞られているか（クイックタブが「すべて」以外・検索あり・型フィルタあり・衣装選択あり）。
        /// 「メニューに無いパラメータのみ」表示は安全側に倒して絞り込みに数えない。
        /// </summary>
        public static bool IsListRangeNarrowed(bool quickTabIsAll, string searchText, int typeFilterIndex, string prefabGroupKey)
        {
            return !quickTabIsAll
                || !string.IsNullOrWhiteSpace(searchText)
                || typeFilterIndex != 0
                || !string.IsNullOrEmpty(prefabGroupKey);
        }

        /// <summary>
        /// ホイールで範囲が絞られているか（ルート以外のサブメニュー・衣装・クイックタブが「すべて」以外・検索あり・型あり）。
        /// ルートでも絞り込みがかかっていれば「絞られている」と数える。
        /// </summary>
        public static bool IsWheelRangeNarrowed(
            int pathCount,
            string prefabGroupKey,
            bool quickTabIsAll = true,
            string searchText = null,
            int typeFilterIndex = 0)
        {
            return pathCount > 1 || IsListRangeNarrowed(quickTabIsAll, searchText, typeFilterIndex, prefabGroupKey);
        }

        /// <summary>
        /// まとめて削除・自分だけを出してよいか。自分で複数選択した時はいつでも、
        /// 「全部が対象」の時は範囲が絞られている時だけ（まとめてそのままは常に出す）。
        /// </summary>
        public static bool AllowDestructiveBatch(ParameterSelectionMode mode, bool rangeNarrowed)
        {
            switch (mode)
            {
                case ParameterSelectionMode.Multi:
                    return true;
                case ParameterSelectionMode.All:
                    return rangeNarrowed;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 一覧タブのまとめて削除・自分だけで自動除外しない物か（MA 内部・保護対象・メニュー項目 2 つ以上で共有を除外）。
        /// </summary>
        public static bool IsListBatchSafe(ParameterSnapshot p, IReadOnlyDictionary<string, List<string>> menuItemLabelsByParam)
        {
            if (p == null || p.IsInternalParameter || p.ProtectionFlags != ProtectionFlags.None)
            {
                return false;
            }

            if (menuItemLabelsByParam != null
                && menuItemLabelsByParam.TryGetValue(p.EffectiveName, out List<string> labels)
                && labels != null
                && labels.Count >= 2)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// メニュー項目群が使うパラメータ名を、項目の並び順で重複なく集める。
        /// サブメニュー項目は自分のパラメータ＋配下すべて（サブメニュー丸ごと）。
        /// </summary>
        public static List<string> CollectItemParameterNames(IEnumerable<ExMenuItemEntry> items)
        {
            var result = new List<string>();
            if (items == null)
            {
                return result;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ExMenuItemEntry item in items)
            {
                if (item == null)
                {
                    continue;
                }

                for (int i = 0; i < item.ParameterNames.Count; i++)
                {
                    string n = item.ParameterNames[i];
                    if (!string.IsNullOrEmpty(n) && seen.Add(n))
                    {
                        result.Add(n);
                    }
                }

                if (item.SubMenuNode != null)
                {
                    for (int i = 0; i < item.SubMenuNode.UniqueParameterNames.Count; i++)
                    {
                        string n = item.SubMenuNode.UniqueParameterNames[i];
                        if (!string.IsNullOrEmpty(n) && seen.Add(n))
                        {
                            result.Add(n);
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// ホイールのスライスを暗くするか。<paramref name="matchNames"/>（絞り込みに合うパラメータ名）が null なら絞り込みなし＝暗くしない。
        /// 配下に合うパラメータが 1 つも無く、検索がスライスの名前（サブメニューは配下の項目名も）にも当たらない時だけ暗くする。
        /// </summary>
        public static bool IsWheelSliceDimmed(ExMenuItemEntry item, ICollection<string> matchNames, string searchText)
        {
            if (item == null || matchNames == null)
            {
                return false;
            }

            return !ItemTouchesAny(item, matchNames) && !ItemNameHitsSearch(item, searchText);
        }

        /// <summary>
        /// メニュー項目の名前が検索に当たるか（大文字小文字を区別しない・検索が空白だけなら当たらない）。
        /// サブメニューは配下の項目名も見る（深い所の項目へたどる道を明るくするため）。
        /// </summary>
        public static bool ItemNameHitsSearch(ExMenuItemEntry item, string searchText)
        {
            if (item == null || string.IsNullOrWhiteSpace(searchText))
            {
                return false;
            }

            return ItemNameHitsSearchRecursive(item, searchText, 0);
        }

        private const int MaxNameSearchDepth = 64;

        private static bool ItemNameHitsSearchRecursive(ExMenuItemEntry item, string searchText, int depth)
        {
            if (item == null || depth > MaxNameSearchDepth)
            {
                return false;
            }

            if (ParameterFilter.TextHitsSearch(item.DisplayName, searchText))
            {
                return true;
            }

            if (item.SubMenuNode == null)
            {
                return false;
            }

            for (int i = 0; i < item.SubMenuNode.Items.Count; i++)
            {
                if (ItemNameHitsSearchRecursive(item.SubMenuNode.Items[i], searchText, depth + 1))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// スライスが絞り込みに合うパラメータと 1 つでも重なるか（配下を含む）。
        /// <paramref name="paramNames"/> が null なら絞り込みなし＝常に true。
        /// </summary>
        public static bool ItemTouchesAny(ExMenuItemEntry item, ICollection<string> paramNames)
        {
            if (paramNames == null)
            {
                return true;
            }

            if (item == null || paramNames.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < item.ParameterNames.Count; i++)
            {
                if (paramNames.Contains(item.ParameterNames[i]))
                {
                    return true;
                }
            }

            if (item.SubMenuNode != null)
            {
                for (int i = 0; i < item.SubMenuNode.UniqueParameterNames.Count; i++)
                {
                    if (paramNames.Contains(item.SubMenuNode.UniqueParameterNames[i]))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>メニュー項目群（サブメニューは再帰）の中で、そのパラメータが使われている回数。</summary>
        public static int CountParamOccurrencesInItems(IEnumerable<ExMenuItemEntry> items, string paramName)
        {
            if (items == null || string.IsNullOrEmpty(paramName))
            {
                return 0;
            }

            int count = 0;
            foreach (ExMenuItemEntry item in items)
            {
                if (item == null)
                {
                    continue;
                }

                for (int p = 0; p < item.ParameterNames.Count; p++)
                {
                    if (string.Equals(item.ParameterNames[p], paramName, StringComparison.Ordinal))
                    {
                        count++;
                    }
                }

                if (item.SubMenuNode != null)
                {
                    count += CountParamOccurrencesInItems(item.SubMenuNode.Items, paramName);
                }
            }

            return count;
        }

        /// <summary>
        /// ホイールのまとめて削除・自分だけで自動除外しない物か。
        /// MA 内部・保護対象を外し、範囲（今のサブメニュー or 選んだ項目）の外のメニューでも使われている物を共有として外す。
        /// </summary>
        public static bool IsWheelBatchSafe(
            ParameterSnapshot p,
            IEnumerable<ExMenuItemEntry> scopeItems,
            IReadOnlyDictionary<string, List<string>> menuItemLabelsByParam)
        {
            if (p == null || p.IsInternalParameter || p.ProtectionFlags != ProtectionFlags.None)
            {
                return false;
            }

            if (menuItemLabelsByParam == null
                || !menuItemLabelsByParam.TryGetValue(p.EffectiveName, out List<string> allLabels)
                || allLabels == null)
            {
                return false;
            }

            int occurrences = CountParamOccurrencesInItems(scopeItems, p.EffectiveName);
            return occurrences > 0 && occurrences == allLabels.Count;
        }
    }
}
