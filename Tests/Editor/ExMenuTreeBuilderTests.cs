using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace Sebanne.ExParamManager.Editor.Tests
{
    public sealed class ExMenuTreeBuilderTests
    {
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

        private T Track<T>(T obj) where T : Object
        {
            _cleanup.Add(obj);
            return obj;
        }

        [Test]
        public void Build_ConstructsMultiLevelTree_DeduplicatesSharedParamBits_AndTracksSharing()
        {
            var root = Track(new GameObject("TestAvatar"));
            var desc = root.AddComponent<VRCAvatarDescriptor>();

            var expParams = Track(ScriptableObject.CreateInstance<VRCExpressionParameters>());
            expParams.parameters = new[]
            {
                new VRCExpressionParameters.Parameter { name = "OutfitIndex", valueType = VRCExpressionParameters.ValueType.Int, networkSynced = true },
                new VRCExpressionParameters.Parameter { name = "HatToggle", valueType = VRCExpressionParameters.ValueType.Bool, networkSynced = true },
                new VRCExpressionParameters.Parameter { name = "HiddenLocal", valueType = VRCExpressionParameters.ValueType.Bool, networkSynced = true },
            };
            desc.expressionParameters = expParams;

            var subMenu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
            subMenu.name = "OutfitSubMenu";
            subMenu.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "DressA",
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = "OutfitIndex" },
                value = 0f,
            });
            subMenu.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "DressB",
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = "OutfitIndex" },
                value = 1f,
            });

            var rootMenu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
            rootMenu.name = "RootMenu";
            rootMenu.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "<b>Outfits</b>",
                type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                subMenu = subMenu,
            });
            rootMenu.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "Hat",
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = "HatToggle" },
                value = 1f,
            });
            desc.expressionsMenu = rootMenu;

            AvatarScanResult scan = AvatarScanner.Scan(desc);

            Assert.IsNotNull(scan.ExMenuRoot);
            Assert.AreEqual(2, scan.ExMenuRoot.Items.Count);
            Assert.AreEqual(9, scan.ExMenuRoot.TotalBeforeBits); // OutfitIndex(8) + HatToggle(1)

            ExMenuItemEntry subEntry = scan.ExMenuRoot.Items[0];
            Assert.IsTrue(subEntry.IsSubMenu);
            Assert.AreEqual("Outfits", subEntry.DisplayName);
            Assert.IsNotNull(subEntry.SubMenuNode);
            Assert.AreEqual(2, subEntry.SubMenuNode.Items.Count);
            // 2 つの項目で同じ Int(8b) を共有しても重複加算されず 8b
            Assert.AreEqual(8, subEntry.SubMenuNode.TotalBeforeBits);

            Assert.IsTrue(scan.MenuReferencedParamNames.Contains("OutfitIndex"));
            Assert.IsTrue(scan.MenuReferencedParamNames.Contains("HatToggle"));
            Assert.IsFalse(scan.MenuReferencedParamNames.Contains("HiddenLocal"));

            Assert.IsTrue(scan.MenuItemLabelsByParam.TryGetValue("OutfitIndex", out List<string> labels));
            Assert.AreEqual(2, labels.Count);
        }

        [Test]
        public void Build_HandlesCyclicSubMenus_WithoutInfiniteLoop()
        {
            var root = Track(new GameObject("TestAvatar"));
            var desc = root.AddComponent<VRCAvatarDescriptor>();
            desc.expressionParameters = Track(ScriptableObject.CreateInstance<VRCExpressionParameters>());

            var menuA = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
            var menuB = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
            menuA.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "ToB",
                type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                subMenu = menuB,
            });
            menuB.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "BackToA",
                type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                subMenu = menuA,
            });
            desc.expressionsMenu = menuA;

            AvatarScanResult scan = AvatarScanner.Scan(desc);

            Assert.IsNotNull(scan.ExMenuRoot);
            Assert.AreEqual(1, scan.ExMenuRoot.Items.Count);
            ExMenuNode nodeB = scan.ExMenuRoot.Items[0].SubMenuNode;
            Assert.IsNotNull(nodeB);
            Assert.AreEqual(1, nodeB.Items.Count);
            ExMenuNode cycleNode = nodeB.Items[0].SubMenuNode;
            Assert.IsNotNull(cycleNode);
            Assert.IsTrue(cycleNode.TruncatedByCycleOrDepth);
        }

        [Test]
        public void PaginationHelper_MatchesMaSplitMenuRules()
        {
            Assert.AreEqual(1, ExMenuPaginationHelper.GetPageCount(0));
            Assert.AreEqual(1, ExMenuPaginationHelper.GetPageCount(8));
            Assert.AreEqual(2, ExMenuPaginationHelper.GetPageCount(9));
            Assert.AreEqual(2, ExMenuPaginationHelper.GetPageCount(15));
            Assert.AreEqual(3, ExMenuPaginationHelper.GetPageCount(16));

            ExMenuPaginationHelper.GetPageSlice(9, 0, out int s0, out int c0, out bool m0);
            Assert.AreEqual(0, s0);
            Assert.AreEqual(7, c0);
            Assert.IsTrue(m0);

            ExMenuPaginationHelper.GetPageSlice(9, 1, out int s1, out int c1, out bool m1);
            Assert.AreEqual(7, s1);
            Assert.AreEqual(2, c1);
            Assert.IsFalse(m1);

            ExMenuPaginationHelper.GetPageSlice(15, 1, out int s15, out int c15, out bool m15);
            Assert.AreEqual(7, s15);
            Assert.AreEqual(8, c15);
            Assert.IsFalse(m15);
        }

        [Test]
        public void VrcFuryTypeNameDetection_MatchesExpectedNames()
        {
            Assert.IsTrue(ExMenuTreeBuilder.IsVrcFuryTypeName("VF.Model.VRCFury"));
            Assert.IsTrue(ExMenuTreeBuilder.IsVrcFuryTypeName("VF.Component.VRCFuryTest"));
            Assert.IsFalse(ExMenuTreeBuilder.IsVrcFuryTypeName("nadena.dev.modular_avatar.core.ModularAvatarMenuItem"));
            Assert.IsFalse(ExMenuTreeBuilder.IsVrcFuryTypeName(string.Empty));
        }

        [Test]
        public void WheelSelectionValidation_RejectsForeignParamFromListTab_AndAcceptsNodeParam()
        {
            var node = new ExMenuNode { NodeId = "node_kemono", Title = "Kemono" };
            node.UniqueParameterNames.Add("Kemono_ear");
            node.UniqueParameterNames.Add("Kemono_tail");

            var earEntry = new ExMenuItemEntry
            {
                ItemId = "item_ear",
                DisplayName = "耳",
            };
            earEntry.ParameterNames.Add("Kemono_ear");
            node.Items.Add(earEntry);

            Assert.IsFalse(ExParamManagerWindow.IsWheelParamValidForNode(node, null, "ClawdOutfit"));
            Assert.IsFalse(ExParamManagerWindow.IsWheelParamValidForNode(node, earEntry, "ClawdOutfit"));
            Assert.IsFalse(ExParamManagerWindow.IsWheelParamValidForNode(node, earEntry, "Kemono_tail"));
            Assert.IsTrue(ExParamManagerWindow.IsWheelParamValidForNode(node, earEntry, "Kemono_ear"));
            Assert.IsTrue(ExParamManagerWindow.IsWheelParamValidForNode(node, null, "Kemono_tail"));
        }

        [Test]
        public void BatchActionSavings_CalculatesRemainingReduction_AndFormatsClearLabels()
        {
            var go = Track(new GameObject("BatchTarget"));
            var comp = go.AddComponent<ExParamManagerComponent>();
            var targets = new List<ParameterSnapshot>
            {
                new ParameterSnapshot { EffectiveName = "P1", ValueKind = ParameterValueKind.Int, CurrentBitWidth = 8, IsSynced = true },
                new ParameterSnapshot { EffectiveName = "P2", ValueKind = ParameterValueKind.Bool, CurrentBitWidth = 1, IsSynced = true },
            };

            ExParamManagerWindow.CalculateBatchActionSavings(comp, targets, ParameterAction.Remove, out int savAll, out int origAll);
            Assert.AreEqual(9, origAll);
            Assert.AreEqual(9, savAll);
            Assert.AreEqual("まとめて削除（2件 / -9b）", ExParamManagerWindow.BuildSubmenuBatchButtonLabel(ParameterAction.Remove, targets.Count, savAll));

            var r1 = comp.GetOrCreateRule("P1", null, string.Empty, false, string.Empty);
            r1.action = ParameterAction.Remove;
            ExParamManagerWindow.CalculateBatchActionSavings(comp, targets, ParameterAction.MakeLocal, out int savPartial, out _);
            Assert.AreEqual(1, savPartial);
            Assert.AreEqual("まとめて自分だけ（2件 / -1b）", ExParamManagerWindow.BuildSubmenuBatchButtonLabel(ParameterAction.MakeLocal, targets.Count, savPartial));

            var r2 = comp.GetOrCreateRule("P2", null, string.Empty, false, string.Empty);
            r2.action = ParameterAction.MakeLocal;
            ExParamManagerWindow.CalculateBatchActionSavings(comp, targets, ParameterAction.Remove, out int savZero, out _);
            Assert.AreEqual(0, savZero);
            Assert.AreEqual("まとめて削除（2件・適用後 0b）", ExParamManagerWindow.BuildSubmenuBatchButtonLabel(ParameterAction.Remove, targets.Count, savZero));
        }

        [Test]
        public void ReducibleTabLabel_ReflectsSdk3106Capability()
        {
            Assert.AreEqual("減らせそう (3)", ExParamManagerWindow.BuildReducibleTabLabel(3, hasSdk3106: true, compact: false));
            Assert.AreEqual("bit縮小候補 (現SDK非対応・3件)", ExParamManagerWindow.BuildReducibleTabLabel(3, hasSdk3106: false, compact: false));
            Assert.AreEqual("bit縮小 (現SDK不可・3)", ExParamManagerWindow.BuildReducibleTabLabel(3, hasSdk3106: false, compact: true));
            Assert.AreEqual("bit縮小候補 (現SDK非対応・0件)", ExParamManagerWindow.BuildReducibleTabLabel(0, hasSdk3106: false, compact: false));
        }

        [Test]
        public void WheelPagination_PlacesBackSlotAtTop_AndPaginatesSubmenuAndMorePages()
        {
            // ルートメニュー
            Assert.AreEqual(1, ExMenuPaginationHelper.GetWheelPageCount(8, isSubMenu: false));
            Assert.AreEqual(2, ExMenuPaginationHelper.GetWheelPageCount(9, isSubMenu: false));
            Assert.AreEqual(2, ExMenuPaginationHelper.GetWheelPageCount(14, isSubMenu: false));
            Assert.AreEqual(3, ExMenuPaginationHelper.GetWheelPageCount(15, isSubMenu: false));
            Assert.AreEqual(3, ExMenuPaginationHelper.GetWheelPageCount(20, isSubMenu: false));
            Assert.AreEqual(4, ExMenuPaginationHelper.GetWheelPageCount(21, isSubMenu: false));

            ExMenuPaginationHelper.GetWheelPageSlice(9, 0, isSubMenu: false, out int r0s, out int r0c, out bool r0b, out bool r0m);
            Assert.AreEqual(0, r0s);
            Assert.AreEqual(7, r0c);
            Assert.IsFalse(r0b);
            Assert.IsTrue(r0m);

            ExMenuPaginationHelper.GetWheelPageSlice(9, 1, isSubMenu: false, out int r1s, out int r1c, out bool r1b, out bool r1m);
            Assert.AreEqual(7, r1s);
            Assert.AreEqual(2, r1c);
            Assert.IsTrue(r1b);
            Assert.IsFalse(r1m);

            ExMenuPaginationHelper.GetWheelPageSlice(15, 1, isSubMenu: false, out int r15s, out int r15c, out bool r15b, out bool r15m);
            Assert.AreEqual(7, r15s);
            Assert.AreEqual(6, r15c);
            Assert.IsTrue(r15b);
            Assert.IsTrue(r15m);

            // サブメニュー（先頭ページから 12 時に戻る枠あり）
            Assert.AreEqual(1, ExMenuPaginationHelper.GetWheelPageCount(7, isSubMenu: true));
            Assert.AreEqual(2, ExMenuPaginationHelper.GetWheelPageCount(8, isSubMenu: true));
            Assert.AreEqual(2, ExMenuPaginationHelper.GetWheelPageCount(13, isSubMenu: true));
            Assert.AreEqual(3, ExMenuPaginationHelper.GetWheelPageCount(14, isSubMenu: true));

            ExMenuPaginationHelper.GetWheelPageSlice(8, 0, isSubMenu: true, out int s0s, out int s0c, out bool s0b, out bool s0m);
            Assert.AreEqual(0, s0s);
            Assert.AreEqual(6, s0c);
            Assert.IsTrue(s0b);
            Assert.IsTrue(s0m);

            ExMenuPaginationHelper.GetWheelPageSlice(8, 1, isSubMenu: true, out int s1s, out int s1c, out bool s1b, out bool s1m);
            Assert.AreEqual(6, s1s);
            Assert.AreEqual(2, s1c);
            Assert.IsTrue(s1b);
            Assert.IsFalse(s1m);
        }

        [Test]
        public void BalancedTwoLineSplit_PrefersWordBoundary_AndAvoidsSingleCharOrphan()
        {
            float MeasureFixed(string s) => s.Length * 10f;

            Assert.AreEqual(
                "IdleChange\nCrouching",
                ExMenuWheelDrawer.SplitBalancedTwoLines("IdleChange Crouching", MeasureFixed, 195f));

            Assert.AreEqual(
                "IdleChange\nCrouching",
                ExMenuWheelDrawer.SplitBalancedTwoLines("IdleChange Crouching", MeasureFixed, 105f));

            Assert.AreEqual(
                "AvatarGimmick\nToggle",
                ExMenuWheelDrawer.SplitBalancedTwoLines("AvatarGimmickToggle", MeasureFixed, 175f));

            // スペース・大文字境界がない 10 文字で 1 行上限 90px でも、9+1 にせず 5+5 に均等化する
            Assert.AreEqual(
                "abcde\nfghij",
                ExMenuWheelDrawer.SplitBalancedTwoLines("abcdefghij", MeasureFixed, 90f));
        }
    }
}
