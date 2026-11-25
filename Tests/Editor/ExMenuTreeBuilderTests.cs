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
    }
}
