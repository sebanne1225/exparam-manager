using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Sebanne.ExParamManager.Editor.Tests
{
    public sealed class ParameterSelectionModelTests
    {
        private static readonly string[] Order = { "A", "B", "C", "D", "E", "F" };

        private readonly List<Object> _cleanup = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _cleanup.Count - 1; i >= 0; i--)
            {
                if (_cleanup[i] != null)
                {
                    Object.DestroyImmediate(_cleanup[i]);
                }
            }
            _cleanup.Clear();
        }

        private static string Key(string s) => s;

        [Test]
        public void StartsInAll_TargetsEverythingVisible_AndHighlightsNothing()
        {
            var model = new ParameterSelectionModel();

            Assert.AreEqual(ParameterSelectionMode.All, model.Mode);
            CollectionAssert.AreEqual(Order, model.ResolveTargets(Order, Key));
            foreach (string k in Order)
            {
                Assert.IsFalse(model.IsHighlighted(k), k);
            }
        }

        [Test]
        public void PlainClick_SelectsSingle_AndSetsAnchor()
        {
            var model = new ParameterSelectionModel();
            model.ApplyClick("C", actionKey: false, shift: false, order: Order);

            Assert.AreEqual(ParameterSelectionMode.Single, model.Mode);
            Assert.AreEqual("C", model.SingleKey);
            Assert.AreEqual("C", model.AnchorKey);
            Assert.IsTrue(model.IsHighlighted("C"));
            Assert.IsFalse(model.IsMultiSelected("C"));
            CollectionAssert.AreEqual(new[] { "C" }, model.ResolveTargets(Order, Key));

            // 別の物を普通クリックすると置き換わる
            model.ApplyClick("E", false, false, Order);
            Assert.AreEqual("E", model.SingleKey);
            Assert.IsFalse(model.IsHighlighted("C"));
        }

        [Test]
        public void CtrlClick_FromAll_StartsMulti_TogglesAndFallsBackToAllWhenEmpty()
        {
            var model = new ParameterSelectionModel();

            model.ApplyClick("B", actionKey: true, shift: false, order: Order);
            Assert.AreEqual(ParameterSelectionMode.Multi, model.Mode);
            CollectionAssert.AreEqual(new[] { "B" }, model.SelectedKeys);

            model.ApplyClick("D", true, false, Order);
            CollectionAssert.AreEquivalent(new[] { "B", "D" }, model.SelectedKeys);
            Assert.AreEqual("D", model.AnchorKey);
            Assert.IsTrue(model.IsMultiSelected("B"));
            Assert.IsFalse(model.IsHighlighted("C"));

            // 外す
            model.ApplyClick("B", true, false, Order);
            CollectionAssert.AreEqual(new[] { "D" }, model.SelectedKeys);
            Assert.AreEqual(ParameterSelectionMode.Multi, model.Mode);

            // 最後の 1 つを外すと「全部が対象」へ戻る
            model.ApplyClick("D", true, false, Order);
            Assert.AreEqual(ParameterSelectionMode.All, model.Mode);
            Assert.AreEqual(0, model.Count);
            CollectionAssert.AreEqual(Order, model.ResolveTargets(Order, Key));
        }

        [Test]
        public void CtrlClick_FromSingle_CarriesSingleIntoMulti_AndCtrlOnSameKeyReturnsToAll()
        {
            var model = new ParameterSelectionModel();
            model.SelectSingle("A");
            model.ToggleMulti("C");

            Assert.AreEqual(ParameterSelectionMode.Multi, model.Mode);
            CollectionAssert.AreEquivalent(new[] { "A", "C" }, model.SelectedKeys);

            var single = new ParameterSelectionModel();
            single.SelectSingle("A");
            single.ToggleMulti("A");
            Assert.AreEqual(ParameterSelectionMode.All, single.Mode);
        }

        [Test]
        public void ShiftClick_SelectsRangeFromAnchorInVisibleOrder_BothDirections()
        {
            var model = new ParameterSelectionModel();
            model.ApplyClick("B", false, false, Order);
            model.ApplyClick("E", actionKey: false, shift: true, order: Order);

            Assert.AreEqual(ParameterSelectionMode.Multi, model.Mode);
            CollectionAssert.AreEqual(new[] { "B", "C", "D", "E" }, model.SelectedKeys);
            Assert.AreEqual("B", model.AnchorKey, "Shift ではアンカーは動かない");

            // アンカー B から逆向きに A まで（置き換え）
            model.ApplyClick("A", false, true, Order);
            CollectionAssert.AreEqual(new[] { "A", "B" }, model.SelectedKeys);

            // 並び順に沿う（別の並びなら別の範囲）
            var reversed = new[] { "F", "E", "D", "C", "B", "A" };
            var model2 = new ParameterSelectionModel();
            model2.SelectSingle("E");
            model2.SelectRange("C", reversed, additive: false);
            CollectionAssert.AreEqual(new[] { "E", "D", "C" }, model2.SelectedKeys);
        }

        [Test]
        public void CtrlShiftClick_AddsRangeToExistingSelection()
        {
            var model = new ParameterSelectionModel();
            model.ApplyClick("A", true, false, Order);  // Multi {A}, anchor A
            model.ApplyClick("D", true, false, Order);  // Multi {A, D}, anchor D
            model.ApplyClick("F", actionKey: true, shift: true, order: Order);

            CollectionAssert.AreEquivalent(new[] { "A", "D", "E", "F" }, model.SelectedKeys);
        }

        [Test]
        public void ShiftClick_WithoutAnchorInOrder_SelectsOnlyClicked()
        {
            var model = new ParameterSelectionModel();
            model.ApplyClick("D", false, true, Order);

            Assert.AreEqual(ParameterSelectionMode.Multi, model.Mode);
            CollectionAssert.AreEqual(new[] { "D" }, model.SelectedKeys);
            Assert.AreEqual("D", model.AnchorKey);

            // アンカーが今の並び（別ページ等）に無い時も、押した物だけ
            model.SelectSingle("Z");
            model.ApplyClick("B", false, true, Order);
            CollectionAssert.AreEqual(new[] { "B" }, model.SelectedKeys);
        }

        [Test]
        public void Reset_ReturnsToAll_AndClearsAnchor()
        {
            var model = new ParameterSelectionModel();
            model.ApplyClick("B", true, false, Order);
            model.ApplyClick("C", true, false, Order);
            model.Reset();

            Assert.AreEqual(ParameterSelectionMode.All, model.Mode);
            Assert.AreEqual(string.Empty, model.AnchorKey);
            Assert.AreEqual(0, model.Count);
            Assert.IsFalse(model.IsHighlighted("B"));
        }

        [Test]
        public void Prune_DropsInvisibleKeys_AndFallsBackToAll()
        {
            var model = new ParameterSelectionModel();
            model.ApplyClick("A", true, false, Order);
            model.ApplyClick("C", true, false, Order);
            var visible = new HashSet<string> { "C", "D" };

            model.Prune(visible.Contains);
            Assert.AreEqual(ParameterSelectionMode.Multi, model.Mode);
            CollectionAssert.AreEqual(new[] { "C" }, model.SelectedKeys);

            model.Prune(k => false);
            Assert.AreEqual(ParameterSelectionMode.All, model.Mode);

            var single = new ParameterSelectionModel();
            single.SelectSingle("A");
            single.Prune(visible.Contains);
            Assert.AreEqual(ParameterSelectionMode.All, single.Mode, "見えなくなった 1 つ選択は先頭を選び直さず「全部が対象」へ");
        }

        [Test]
        public void ResolveTargets_KeepsVisibleOrder_AndIgnoresHiddenKeys()
        {
            var model = new ParameterSelectionModel();
            model.ApplyClick("E", true, false, Order);
            model.ApplyClick("A", true, false, Order);
            model.ApplyClick("Hidden", true, false, Order);

            CollectionAssert.AreEqual(new[] { "A", "E" }, model.ResolveTargets(Order, Key));
        }

        [Test]
        public void DestructiveBatch_AllowedOnlyWhenNarrowedOrMultiSelected()
        {
            Assert.IsFalse(SelectionBatchRules.IsListRangeNarrowed(true, string.Empty, 0, string.Empty));
            Assert.IsFalse(SelectionBatchRules.IsListRangeNarrowed(true, "   ", 0, null));
            Assert.IsTrue(SelectionBatchRules.IsListRangeNarrowed(false, string.Empty, 0, string.Empty));
            Assert.IsTrue(SelectionBatchRules.IsListRangeNarrowed(true, "hat", 0, string.Empty));
            Assert.IsTrue(SelectionBatchRules.IsListRangeNarrowed(true, string.Empty, 3, string.Empty));
            Assert.IsTrue(SelectionBatchRules.IsListRangeNarrowed(true, string.Empty, 0, "group"));

            Assert.IsFalse(SelectionBatchRules.IsWheelRangeNarrowed(1, string.Empty));
            Assert.IsTrue(SelectionBatchRules.IsWheelRangeNarrowed(2, string.Empty));
            Assert.IsTrue(SelectionBatchRules.IsWheelRangeNarrowed(1, "group"));

            Assert.IsFalse(SelectionBatchRules.AllowDestructiveBatch(ParameterSelectionMode.All, rangeNarrowed: false));
            Assert.IsTrue(SelectionBatchRules.AllowDestructiveBatch(ParameterSelectionMode.All, rangeNarrowed: true));
            Assert.IsTrue(SelectionBatchRules.AllowDestructiveBatch(ParameterSelectionMode.Multi, rangeNarrowed: false));
            Assert.IsFalse(SelectionBatchRules.AllowDestructiveBatch(ParameterSelectionMode.Single, rangeNarrowed: true));
        }

        [Test]
        public void ListBatchSafety_ExcludesInternalProtectedAndSharedParams()
        {
            var labels = new Dictionary<string, List<string>>
            {
                { "Shared", new List<string> { "Item1", "Item2" } },
                { "Solo", new List<string> { "Item3" } },
            };

            Assert.IsTrue(SelectionBatchRules.IsListBatchSafe(new ParameterSnapshot { EffectiveName = "Solo" }, labels));
            Assert.IsTrue(SelectionBatchRules.IsListBatchSafe(new ParameterSnapshot { EffectiveName = "NoMenu" }, labels));
            Assert.IsFalse(SelectionBatchRules.IsListBatchSafe(new ParameterSnapshot { EffectiveName = "Shared" }, labels));
            Assert.IsFalse(SelectionBatchRules.IsListBatchSafe(new ParameterSnapshot { EffectiveName = "Solo", IsInternalParameter = true }, labels));
            Assert.IsFalse(SelectionBatchRules.IsListBatchSafe(new ParameterSnapshot { EffectiveName = "Solo", ProtectionFlags = ProtectionFlags.HasPhysBoneOrContact }, labels));
            Assert.IsFalse(SelectionBatchRules.IsListBatchSafe(null, labels));
        }

        [Test]
        public void WheelHelpers_CollectSubmenuParams_DimByOverlap_AndDetectSharingOutsideScope()
        {
            var outfitNode = new ExMenuNode { NodeId = "root/1", Title = "Outfit" };
            var dress = new ExMenuItemEntry { ItemId = "root/1#0", DisplayName = "Dress" };
            dress.ParameterNames.Add("Outfit");
            var shoes = new ExMenuItemEntry { ItemId = "root/1#1", DisplayName = "Shoes" };
            shoes.ParameterNames.Add("Shoes");
            outfitNode.Items.Add(dress);
            outfitNode.Items.Add(shoes);
            outfitNode.UniqueParameterNames.Add("Outfit");
            outfitNode.UniqueParameterNames.Add("Shoes");

            var hat = new ExMenuItemEntry { ItemId = "root#0", DisplayName = "Hat" };
            hat.ParameterNames.Add("Hat");
            var outfitItem = new ExMenuItemEntry { ItemId = "root#1", DisplayName = "Outfit", IsSubMenu = true, SubMenuNode = outfitNode };
            var sharedShoes = new ExMenuItemEntry { ItemId = "root#2", DisplayName = "Shoes (quick)" };
            sharedShoes.ParameterNames.Add("Shoes");
            var rootItems = new List<ExMenuItemEntry> { hat, outfitItem, sharedShoes };

            // サブメニュー丸ごと（Ctrl+クリック）＝ 配下全部
            CollectionAssert.AreEqual(
                new[] { "Outfit", "Shoes", "Hat" },
                SelectionBatchRules.CollectItemParameterNames(new[] { outfitItem, hat }));

            // 衣装で絞り込み中に暗くするか（配下が 1 つも重ならないスライスだけ暗い）
            var costume = new HashSet<string> { "Shoes" };
            Assert.IsTrue(SelectionBatchRules.ItemTouchesAny(outfitItem, costume));
            Assert.IsTrue(SelectionBatchRules.ItemTouchesAny(sharedShoes, costume));
            Assert.IsFalse(SelectionBatchRules.ItemTouchesAny(hat, costume));
            Assert.IsTrue(SelectionBatchRules.ItemTouchesAny(hat, null), "絞り込みなしなら暗くしない");

            Assert.AreEqual(2, SelectionBatchRules.CountParamOccurrencesInItems(rootItems, "Shoes"));
            Assert.AreEqual(1, SelectionBatchRules.CountParamOccurrencesInItems(new[] { outfitItem }, "Shoes"));

            var labels = new Dictionary<string, List<string>>
            {
                { "Shoes", new List<string> { "Shoes", "Shoes (quick)" } },
                { "Outfit", new List<string> { "Dress" } },
                { "Hat", new List<string> { "Hat" } },
            };
            var shoesParam = new ParameterSnapshot { EffectiveName = "Shoes" };
            var outfitParam = new ParameterSnapshot { EffectiveName = "Outfit" };

            Assert.IsFalse(SelectionBatchRules.IsWheelBatchSafe(shoesParam, new[] { outfitItem }, labels), "選んだ範囲の外のメニューでも使う物は共有として外す");
            Assert.IsTrue(SelectionBatchRules.IsWheelBatchSafe(shoesParam, rootItems, labels));
            Assert.IsTrue(SelectionBatchRules.IsWheelBatchSafe(outfitParam, outfitNode.Items, labels));
            Assert.IsFalse(SelectionBatchRules.IsWheelBatchSafe(new ParameterSnapshot { EffectiveName = "Outfit", ProtectionFlags = ProtectionFlags.BuiltIn }, outfitNode.Items, labels));
            Assert.IsFalse(SelectionBatchRules.IsWheelBatchSafe(new ParameterSnapshot { EffectiveName = "Outfit", IsInternalParameter = true }, outfitNode.Items, labels));
            Assert.IsFalse(SelectionBatchRules.IsWheelBatchSafe(new ParameterSnapshot { EffectiveName = "NotInMenu" }, rootItems, labels));
        }

        private static List<ParameterSnapshot> BuildFilterSampleParams()
        {
            var earL = new ParameterSnapshot { EffectiveName = "EarL", ValueKind = ParameterValueKind.Bool, PrefabGroupKey = "g1", PrimaryMenuLabel = "Ears" };
            var hat = new ParameterSnapshot { EffectiveName = "Hat", ValueKind = ParameterValueKind.Int, CurrentBitWidth = 8, PrefabGroupKey = "g2", PrimaryMenuLabel = "Hat" };
            hat.Suggestion.HasStrictIntRecommendation = true;
            var mimi = new ParameterSnapshot { EffectiveName = "Mimi", ValueKind = ParameterValueKind.Float, PrefabGroupKey = "g1", PrimaryMenuLabel = "Ear Size", ProtectionFlags = ProtectionFlags.HasPhysBoneOrContact };
            mimi.Suggestion.IsRadialFloatReferenceCandidate = true;
            var unused = new ParameterSnapshot { EffectiveName = "Unused", ValueKind = ParameterValueKind.Bool, PrefabGroupKey = "g2" };
            unused.Suggestion.IsUnusedCandidate = true;
            var changed = new ParameterSnapshot { EffectiveName = "Changed", ValueKind = ParameterValueKind.Bool, PrefabGroupKey = "g1", PrimaryMenuLabel = "Glasses" };
            return new List<ParameterSnapshot> { earL, hat, mimi, unused, changed };
        }

        private static readonly System.Func<ParameterSnapshot, bool> HasChangeOnlyChanged = p => p.EffectiveName == "Changed";

        private static List<string> MatchNames(List<ParameterSnapshot> ps, ParameterFilter f)
        {
            var result = new List<string>();
            foreach (ParameterSnapshot p in ps)
            {
                if (f.Matches(p, HasChangeOnlyChanged))
                {
                    result.Add(p.EffectiveName);
                }
            }
            return result;
        }

        [Test]
        public void ParameterFilter_EachFilterAndCombinations_MatchLikeTheList()
        {
            List<ParameterSnapshot> ps = BuildFilterSampleParams();

            // 絞り込みなし: 全部合う・「合うパラメータ」は null（ホイールは暗くしない）
            var none = new ParameterFilter(QuickFilterTab.All, string.Empty, 0, string.Empty);
            Assert.IsFalse(none.IsActive);
            CollectionAssert.AreEqual(new[] { "EarL", "Hat", "Mimi", "Unused", "Changed" }, MatchNames(ps, none));
            Assert.IsNull(none.BuildMatchingNames(ps, HasChangeOnlyChanged));
            Assert.IsFalse(new ParameterFilter(QuickFilterTab.All, "   ", 0, null).IsActive, "空白だけの検索は絞り込みに数えない");

            // 検索: パラメータ名かメニューの名前（最初の物）に、大文字小文字を区別せず当てる
            CollectionAssert.AreEqual(new[] { "EarL", "Mimi" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.All, "ear", 0, string.Empty)));
            CollectionAssert.AreEqual(new[] { "EarL", "Mimi" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.All, "EAR", 0, string.Empty)));
            CollectionAssert.AreEqual(new[] { "Changed" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.All, "glass", 0, string.Empty)));

            // 型
            CollectionAssert.AreEqual(new[] { "Mimi" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.All, string.Empty, 1, string.Empty)));
            CollectionAssert.AreEqual(new[] { "Hat" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.All, string.Empty, 2, string.Empty)));
            CollectionAssert.AreEqual(new[] { "EarL", "Unused", "Changed" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.All, string.Empty, 3, string.Empty)));

            // クイックタブ
            CollectionAssert.AreEqual(new[] { "Hat", "Mimi" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.Reducible, string.Empty, 0, string.Empty)));
            CollectionAssert.AreEqual(new[] { "Unused" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.UnusedCandidate, string.Empty, 0, string.Empty)));
            CollectionAssert.AreEqual(new[] { "Changed" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.ChangedOnly, string.Empty, 0, string.Empty)));
            CollectionAssert.AreEqual(new[] { "Mimi" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.Protected, string.Empty, 0, string.Empty)));
            Assert.IsFalse(new ParameterFilter(QuickFilterTab.ChangedOnly, string.Empty, 0, string.Empty).Matches(ps[4], null), "変更の判定が無ければ「変更あり」には合わない");

            // 衣装
            CollectionAssert.AreEqual(new[] { "EarL", "Mimi", "Changed" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.All, string.Empty, 0, "g1")));

            // 組み合わせ（全部かけた積）
            CollectionAssert.AreEqual(new[] { "EarL" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.All, "ear", 3, "g1")));
            CollectionAssert.AreEqual(new[] { "Mimi" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.Protected, "ear", 0, string.Empty)));
            CollectionAssert.AreEqual(new[] { "Changed" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.ChangedOnly, string.Empty, 3, "g1")));
            CollectionAssert.AreEqual(new[] { "Mimi" }, MatchNames(ps, new ParameterFilter(QuickFilterTab.Reducible, string.Empty, 0, "g1")));
            CollectionAssert.IsEmpty(MatchNames(ps, new ParameterFilter(QuickFilterTab.UnusedCandidate, "ear", 0, string.Empty)));

            // 「合うパラメータ」の集合: 絞り込みがあれば集合（1 つも合わなければ空・null ではない）
            HashSet<string> reducibleEar = new ParameterFilter(QuickFilterTab.Reducible, "ear", 0, string.Empty).BuildMatchingNames(ps, HasChangeOnlyChanged);
            CollectionAssert.AreEquivalent(new[] { "Mimi" }, reducibleEar);
            HashSet<string> nothing = new ParameterFilter(QuickFilterTab.UnusedCandidate, "ear", 0, string.Empty).BuildMatchingNames(ps, HasChangeOnlyChanged);
            Assert.IsNotNull(nothing);
            Assert.AreEqual(0, nothing.Count);
        }

        [Test]
        public void WheelSliceDim_UsesMatchingSet_AndSearchHitsSliceNamesIncludingSubmenuChildren()
        {
            var accNode = new ExMenuNode { NodeId = "root/1", Title = "Accessories" };
            var earrings = new ExMenuItemEntry { ItemId = "root/1#0", DisplayName = "Earrings" };
            earrings.ParameterNames.Add("Earring");
            var necklace = new ExMenuItemEntry { ItemId = "root/1#1", DisplayName = "Necklace" };
            accNode.Items.Add(earrings);
            accNode.Items.Add(necklace);
            accNode.UniqueParameterNames.Add("Earring");

            var hat = new ExMenuItemEntry { ItemId = "root#0", DisplayName = "Hat" };
            hat.ParameterNames.Add("Hat");
            var accessories = new ExMenuItemEntry { ItemId = "root#1", DisplayName = "Accessories", IsSubMenu = true, SubMenuNode = accNode };
            var earReset = new ExMenuItemEntry { ItemId = "root#2", DisplayName = "Ear Reset" }; // パラメータ無しのボタン

            // 絞り込みなし（null）なら、検索の文字があっても暗くしない
            Assert.IsFalse(SelectionBatchRules.IsWheelSliceDimmed(hat, null, "zzz"));
            Assert.IsFalse(SelectionBatchRules.IsWheelSliceDimmed(earReset, null, string.Empty));

            // 合うパラメータが配下に無いスライスは暗い（サブメニューは配下まで見る）
            var onlyHat = new HashSet<string> { "Hat" };
            Assert.IsFalse(SelectionBatchRules.IsWheelSliceDimmed(hat, onlyHat, string.Empty));
            Assert.IsTrue(SelectionBatchRules.IsWheelSliceDimmed(accessories, onlyHat, string.Empty));
            Assert.IsTrue(SelectionBatchRules.IsWheelSliceDimmed(earReset, onlyHat, string.Empty));
            Assert.IsFalse(SelectionBatchRules.IsWheelSliceDimmed(accessories, new HashSet<string> { "Earring" }, string.Empty));

            // 検索がスライスの名前に当たれば、パラメータが合わなくても明るい（大文字小文字を区別しない）
            var noParamHit = new HashSet<string>();
            Assert.IsFalse(SelectionBatchRules.IsWheelSliceDimmed(earReset, noParamHit, "ear"), "名前に当たったパラメータ無しの項目");
            Assert.IsFalse(SelectionBatchRules.IsWheelSliceDimmed(accessories, noParamHit, "EAR"), "配下の項目名に当たったサブメニュー");
            Assert.IsTrue(SelectionBatchRules.IsWheelSliceDimmed(hat, noParamHit, "ear"));
            Assert.IsFalse(SelectionBatchRules.IsWheelSliceDimmed(accessories, noParamHit, "neck"));
            Assert.IsTrue(SelectionBatchRules.IsWheelSliceDimmed(earReset, noParamHit, "   "), "空白だけの検索は名前に当てない");

            Assert.IsTrue(SelectionBatchRules.ItemNameHitsSearch(accessories, "ring"));
            Assert.IsFalse(SelectionBatchRules.ItemNameHitsSearch(hat, string.Empty));
            Assert.IsFalse(SelectionBatchRules.ItemNameHitsSearch(null, "ear"));
            Assert.IsFalse(SelectionBatchRules.IsWheelSliceDimmed(null, onlyHat, string.Empty), "戻る・More 枠（項目なし）は暗くしない");
        }

        [Test]
        public void WheelRangeNarrowed_CountsQuickTabSearchAndType_EvenAtRoot()
        {
            Assert.IsFalse(SelectionBatchRules.IsWheelRangeNarrowed(1, string.Empty, quickTabIsAll: true, searchText: string.Empty, typeFilterIndex: 0));
            Assert.IsTrue(SelectionBatchRules.IsWheelRangeNarrowed(1, string.Empty, quickTabIsAll: false, searchText: string.Empty, typeFilterIndex: 0));
            Assert.IsTrue(SelectionBatchRules.IsWheelRangeNarrowed(1, string.Empty, quickTabIsAll: true, searchText: "ear", typeFilterIndex: 0));
            Assert.IsFalse(SelectionBatchRules.IsWheelRangeNarrowed(1, string.Empty, quickTabIsAll: true, searchText: "   ", typeFilterIndex: 0));
            Assert.IsTrue(SelectionBatchRules.IsWheelRangeNarrowed(1, string.Empty, quickTabIsAll: true, searchText: null, typeFilterIndex: 2));
            Assert.IsTrue(SelectionBatchRules.IsWheelRangeNarrowed(1, "group", quickTabIsAll: true, searchText: null, typeFilterIndex: 0));
            Assert.IsTrue(SelectionBatchRules.IsWheelRangeNarrowed(2, string.Empty, quickTabIsAll: true, searchText: null, typeFilterIndex: 0));

            // ルートでも検索で絞っていれば、全部が対象のまとめて削除・自分だけが出る
            bool rootSearch = SelectionBatchRules.IsWheelRangeNarrowed(1, string.Empty, true, "ear", 0);
            Assert.IsTrue(SelectionBatchRules.AllowDestructiveBatch(ParameterSelectionMode.All, rootSearch));
            bool rootPlain = SelectionBatchRules.IsWheelRangeNarrowed(1, string.Empty, true, string.Empty, 0);
            Assert.IsFalse(SelectionBatchRules.AllowDestructiveBatch(ParameterSelectionMode.All, rootPlain));
        }

        [Test]
        public void BatchKeep_CountsRuleHolders_ReturnsBits_RemovesRules_AndUndoesInOneStep()
        {
            var go = new GameObject("BatchKeepTarget");
            _cleanup.Add(go);
            var comp = go.AddComponent<ExParamManagerComponent>();
            var targets = new List<ParameterSnapshot>
            {
                new ParameterSnapshot { EffectiveName = "P1", ValueKind = ParameterValueKind.Int, CurrentBitWidth = 8, IsSynced = true },
                new ParameterSnapshot { EffectiveName = "P2", ValueKind = ParameterValueKind.Bool, CurrentBitWidth = 1, IsSynced = true },
                new ParameterSnapshot { EffectiveName = "P3", ValueKind = ParameterValueKind.Bool, CurrentBitWidth = 1, IsSynced = true },
            };

            ExParamManagerWindow.CalculateBatchKeepEffect(comp, targets, out int noneCount, out int noneBits);
            Assert.AreEqual(0, noneCount);
            Assert.AreEqual(0, noneBits);
            Assert.AreEqual("まとめてそのまま（変更なし）", ExParamManagerWindow.BuildBatchKeepButtonLabel(noneCount, noneBits));

            comp.GetOrCreateRule("P1", null, string.Empty, false, string.Empty).action = ParameterAction.Remove;
            ParameterRule r2 = comp.GetOrCreateRule("P2", null, string.Empty, false, string.Empty);
            r2.action = ParameterAction.MakeLocal;
            r2.disabled = true; // 一時オフ中は戻る bit なし（件数には数える）

            ExParamManagerWindow.CalculateBatchKeepEffect(comp, targets, out int ruleCount, out int returnBits);
            Assert.AreEqual(2, ruleCount);
            Assert.AreEqual(8, returnBits);
            Assert.AreEqual("まとめてそのまま（2件 / +8b 戻る）", ExParamManagerWindow.BuildBatchKeepButtonLabel(ruleCount, returnBits));
            Assert.AreEqual("まとめて削除（対象なし）", ExParamManagerWindow.BuildSubmenuBatchButtonLabel(ParameterAction.Remove, 0, 0));

            Undo.IncrementCurrentGroup();
            ExParamManagerWindow.ApplyBatchKeep(comp, targets);
            Undo.FlushUndoRecordObjects();

            Assert.IsNull(comp.FindRule("P1"));
            Assert.IsNull(comp.FindRule("P2"));
            Assert.AreEqual(0, comp.rules.Count);

            // Ctrl+Z 1 回で全部戻る
            Undo.PerformUndo();
            Assert.IsNotNull(comp.FindRule("P1"));
            Assert.IsNotNull(comp.FindRule("P2"));
            Assert.AreEqual(ParameterAction.Remove, comp.FindRule("P1").action);
        }
    }
}
