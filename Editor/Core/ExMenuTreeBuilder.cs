using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
using nadena.dev.ndmf;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace Sebanne.ExParamManager.Editor
{
    /// <summary>
    /// VRChat 8 枠ルール（先頭 7 枠 + 8 枠目 More → 次ページ）に準拠したページ分割計算ヘルパー。
    /// </summary>
    public static class ExMenuPaginationHelper
    {
        public static int GetPageCount(int totalItems)
        {
            if (totalItems <= 8)
            {
                return 1;
            }

            return 1 + ((totalItems - 2) / 7);
        }

        public static void GetPageSlice(
            int totalItems,
            int pageIndex,
            out int startIndex,
            out int itemCount,
            out bool hasMoreSlot)
        {
            if (totalItems <= 0)
            {
                startIndex = 0;
                itemCount = 0;
                hasMoreSlot = false;
                return;
            }

            int pageCount = GetPageCount(totalItems);
            int clampedPage = Mathf.Clamp(pageIndex, 0, pageCount - 1);
            startIndex = clampedPage * 7;
            int remaining = Mathf.Max(0, totalItems - startIndex);
            hasMoreSlot = remaining > 8;
            itemCount = hasMoreSlot ? 7 : remaining;
        }

        public static int GetWheelPageCount(int totalItems, bool isSubMenu)
        {
            if (isSubMenu)
            {
                if (totalItems <= 7)
                {
                    return 1;
                }

                return 1 + ((totalItems - 2) / 6);
            }

            if (totalItems <= 8)
            {
                return 1;
            }

            int rem = totalItems - 7;
            return rem <= 7 ? 2 : 2 + ((rem - 2) / 6);
        }

        public static void GetWheelPageSlice(
            int totalItems,
            int pageIndex,
            bool isSubMenu,
            out int startIndex,
            out int itemCount,
            out bool hasBackSlot,
            out bool hasMoreSlot)
        {
            if (totalItems <= 0)
            {
                startIndex = 0;
                itemCount = 0;
                hasBackSlot = isSubMenu;
                hasMoreSlot = false;
                return;
            }

            int pageCount = GetWheelPageCount(totalItems, isSubMenu);
            int clampedPage = Mathf.Clamp(pageIndex, 0, pageCount - 1);

            if (isSubMenu)
            {
                hasBackSlot = true;
                startIndex = clampedPage * 6;
                int remaining = Mathf.Max(0, totalItems - startIndex);
                hasMoreSlot = remaining > 7;
                itemCount = hasMoreSlot ? 6 : remaining;
                return;
            }

            if (clampedPage == 0)
            {
                hasBackSlot = false;
                startIndex = 0;
                hasMoreSlot = totalItems > 8;
                itemCount = hasMoreSlot ? 7 : totalItems;
                return;
            }

            hasBackSlot = true;
            startIndex = 7 + (clampedPage - 1) * 6;
            int rem = Mathf.Max(0, totalItems - startIndex);
            hasMoreSlot = rem > 7;
            itemCount = hasMoreSlot ? 6 : rem;
        }
    }

    /// <summary>
    /// アバター本体 <see cref="VRCExpressionsMenu"/> と Modular Avatar 公開メニューコンポーネントから
    /// Edit Mode 上の仮想 ExMenu ツリーを構築し、重複除外消費 bit と共有状況を計算する。
    /// </summary>
    public static class ExMenuTreeBuilder
    {
        private const int MaxMenuDepth = 16;

        private sealed class BuildContextData
        {
            public readonly Dictionary<GameObject, MaMenuItemInfo> MenuItemByGo = new Dictionary<GameObject, MaMenuItemInfo>();
            public readonly Dictionary<GameObject, MaMenuGroupInfo> MenuGroupByGo = new Dictionary<GameObject, MaMenuGroupInfo>();
            public readonly Dictionary<GameObject, MaMenuInstallTargetInfo> InstallTargetByGo = new Dictionary<GameObject, MaMenuInstallTargetInfo>();
            public readonly Dictionary<Component, MaMenuInstallerInfo> InstallerByComponent = new Dictionary<Component, MaMenuInstallerInfo>();
            public readonly Dictionary<VRCExpressionsMenu, List<MaMenuInstallerInfo>> AssetInstallers = new Dictionary<VRCExpressionsMenu, List<MaMenuInstallerInfo>>();
            public readonly List<MaMenuInstallerInfo> RootInstallers = new List<MaMenuInstallerInfo>();
            public readonly Dictionary<GameObject, ImmutableDictionary<(ParameterNamespace, string), ParameterMapping>> RemapCache =
                new Dictionary<GameObject, ImmutableDictionary<(ParameterNamespace, string), ParameterMapping>>();
            public readonly HashSet<object> ActivePath = new HashSet<object>();
        }

        public static void Build(VRCAvatarDescriptor descriptor, AvatarScanResult result)
        {
            if (descriptor == null || result == null)
            {
                return;
            }

            result.VrcFuryComponentCount = CountVrcFuryComponents(descriptor.gameObject);
            result.MenuItemLabelsByParam.Clear();
            result.MenuReferencedParamNames.Clear();

            var paramLookup = new Dictionary<string, ParameterSnapshot>(StringComparer.Ordinal);
            for (int i = 0; i < result.Parameters.Count; i++)
            {
                ParameterSnapshot p = result.Parameters[i];
                if (!string.IsNullOrEmpty(p.EffectiveName) && !paramLookup.ContainsKey(p.EffectiveName))
                {
                    paramLookup[p.EffectiveName] = p;
                }
            }

            BuildContextData ctx = CollectContextData(descriptor.gameObject);

            var root = new ExMenuNode
            {
                NodeId = "root",
                Title = "ルートメニュー",
                SourceObject = descriptor.expressionsMenu,
            };

            if (descriptor.expressionsMenu != null)
            {
                AppendMenuAsset(descriptor.expressionsMenu, root, 0, ctx);
            }

            for (int i = 0; i < ctx.RootInstallers.Count; i++)
            {
                AppendInstaller(ctx.RootInstallers[i], root, 0, ctx);
            }

            AssignIdsAndAggregate(root, "root", paramLookup, result);
            result.ExMenuRoot = root;
        }

        public static int CountVrcFuryComponents(GameObject avatarRoot)
        {
            if (avatarRoot == null)
            {
                return 0;
            }

            MonoBehaviour[] components = avatarRoot.GetComponentsInChildren<MonoBehaviour>(true);
            int count = 0;
            for (int i = 0; i < components.Length; i++)
            {
                MonoBehaviour mb = components[i];
                if (mb == null)
                {
                    continue;
                }

                string fullName = mb.GetType().FullName;
                if (IsVrcFuryTypeName(fullName))
                {
                    count++;
                }
            }

            return count;
        }

        public static bool IsVrcFuryTypeName(string fullTypeName)
        {
            if (string.IsNullOrEmpty(fullTypeName))
            {
                return false;
            }

            return string.Equals(fullTypeName, "VF.Model.VRCFury", StringComparison.Ordinal)
                || fullTypeName.StartsWith("VF.Component.VRCFury", StringComparison.Ordinal);
        }

        private static BuildContextData CollectContextData(GameObject avatarRoot)
        {
            var ctx = new BuildContextData();
            IMaAdapter ma = MaAdapterRegistry.Current;
            if (ma == null || avatarRoot == null)
            {
                return ctx;
            }

            IReadOnlyList<MaMenuItemInfo> items = ma.CollectMenuItems(avatarRoot);
            for (int i = 0; i < items.Count; i++)
            {
                MaMenuItemInfo item = items[i];
                if (item?.GameObject != null && !ctx.MenuItemByGo.ContainsKey(item.GameObject))
                {
                    ctx.MenuItemByGo[item.GameObject] = item;
                }
            }

            IReadOnlyList<MaMenuGroupInfo> groups = ma.CollectMenuGroups(avatarRoot);
            for (int i = 0; i < groups.Count; i++)
            {
                MaMenuGroupInfo grp = groups[i];
                if (grp?.GameObject != null && !ctx.MenuGroupByGo.ContainsKey(grp.GameObject))
                {
                    ctx.MenuGroupByGo[grp.GameObject] = grp;
                }
            }

            var targetedInstallers = new HashSet<Component>();
            IReadOnlyList<MaMenuInstallTargetInfo> targets = ma.CollectMenuInstallTargets(avatarRoot);
            for (int i = 0; i < targets.Count; i++)
            {
                MaMenuInstallTargetInfo target = targets[i];
                if (target?.GameObject != null && !ctx.InstallTargetByGo.ContainsKey(target.GameObject))
                {
                    ctx.InstallTargetByGo[target.GameObject] = target;
                }

                if (target?.TargetInstallerComponent != null)
                {
                    targetedInstallers.Add(target.TargetInstallerComponent);
                }
            }

            IReadOnlyList<MaMenuInstallerInfo> installers = ma.CollectMenuInstallers(avatarRoot);
            for (int i = 0; i < installers.Count; i++)
            {
                MaMenuInstallerInfo inst = installers[i];
                if (inst == null || inst.Component == null)
                {
                    continue;
                }

                if (!ctx.InstallerByComponent.ContainsKey(inst.Component))
                {
                    ctx.InstallerByComponent[inst.Component] = inst;
                }

                if (!inst.IsEnabled || targetedInstallers.Contains(inst.Component))
                {
                    continue;
                }

                bool hasMenuSourceOnSameGo = inst.GameObject != null && (
                    ctx.MenuItemByGo.ContainsKey(inst.GameObject)
                    || ctx.MenuGroupByGo.ContainsKey(inst.GameObject)
                    || ctx.InstallTargetByGo.ContainsKey(inst.GameObject));

                if (!hasMenuSourceOnSameGo && inst.MenuToAppend == null)
                {
                    continue;
                }

                if (inst.InstallTargetMenu != null)
                {
                    if (!ctx.AssetInstallers.TryGetValue(inst.InstallTargetMenu, out List<MaMenuInstallerInfo> list))
                    {
                        list = new List<MaMenuInstallerInfo>();
                        ctx.AssetInstallers[inst.InstallTargetMenu] = list;
                    }
                    list.Add(inst);
                }
                else
                {
                    ctx.RootInstallers.Add(inst);
                }
            }

            return ctx;
        }

        private static void AppendMenuAsset(
            VRCExpressionsMenu menu,
            ExMenuNode targetNode,
            int depth,
            BuildContextData ctx)
        {
            if (menu == null)
            {
                return;
            }

            if (depth > MaxMenuDepth || !ctx.ActivePath.Add(menu))
            {
                targetNode.TruncatedByCycleOrDepth = true;
                return;
            }

            try
            {
                if (menu.controls != null)
                {
                    for (int i = 0; i < menu.controls.Count; i++)
                    {
                        VRCExpressionsMenu.Control ctrl = menu.controls[i];
                        if (ctrl == null)
                        {
                            continue;
                        }

                        string rawName = ctrl.name ?? string.Empty;
                        string display = StripRichTextTags(rawName);
                        if (string.IsNullOrEmpty(display))
                        {
                            display = "(名称なし)";
                        }

                        var entry = new ExMenuItemEntry
                        {
                            RawName = rawName,
                            DisplayName = display,
                            Icon = ctrl.icon,
                            ControlType = (int)ctrl.type,
                            ControlValue = ctrl.value,
                            TargetObject = menu,
                            IsExtractMenuObject = false,
                            IsSubMenu = ctrl.type == VRCExpressionsMenu.Control.ControlType.SubMenu,
                        };

                        AddUniqueParam(entry.ParameterNames, ctrl.parameter?.name);
                        if (ctrl.subParameters != null)
                        {
                            for (int s = 0; s < ctrl.subParameters.Length; s++)
                            {
                                AddUniqueParam(entry.ParameterNames, ctrl.subParameters[s]?.name);
                            }
                        }

                        if (entry.IsSubMenu)
                        {
                            var childNode = new ExMenuNode
                            {
                                Title = display,
                                SourceObject = ctrl.subMenu,
                                ParentItem = entry,
                            };
                            entry.SubMenuNode = childNode;

                            if (ctrl.subMenu != null)
                            {
                                AppendMenuAsset(ctrl.subMenu, childNode, depth + 1, ctx);
                            }
                        }

                        targetNode.Items.Add(entry);
                    }
                }

                if (ctx.AssetInstallers.TryGetValue(menu, out List<MaMenuInstallerInfo> installers))
                {
                    for (int i = 0; i < installers.Count; i++)
                    {
                        AppendInstaller(installers[i], targetNode, depth, ctx);
                    }
                }
            }
            finally
            {
                ctx.ActivePath.Remove(menu);
            }
        }

        private static void AppendInstaller(
            MaMenuInstallerInfo inst,
            ExMenuNode targetNode,
            int depth,
            BuildContextData ctx)
        {
            if (inst == null || inst.Component == null || !inst.IsEnabled)
            {
                return;
            }

            if (depth > MaxMenuDepth || !ctx.ActivePath.Add(inst.Component))
            {
                targetNode.TruncatedByCycleOrDepth = true;
                return;
            }

            try
            {
                if (inst.GameObject != null && HasMenuSourceOnGameObject(inst.GameObject, ctx))
                {
                    AppendMenuSourceOnGameObject(inst.GameObject, targetNode, depth, ctx);
                }
                else if (inst.MenuToAppend != null)
                {
                    AppendMenuAsset(inst.MenuToAppend, targetNode, depth, ctx);
                }
            }
            finally
            {
                ctx.ActivePath.Remove(inst.Component);
            }
        }

        private static bool HasMenuSourceOnGameObject(GameObject go, BuildContextData ctx)
        {
            return go != null && (
                ctx.MenuItemByGo.ContainsKey(go)
                || ctx.MenuGroupByGo.ContainsKey(go)
                || ctx.InstallTargetByGo.ContainsKey(go));
        }

        private static void AppendMenuSourceOnGameObject(
            GameObject go,
            ExMenuNode targetNode,
            int depth,
            BuildContextData ctx)
        {
            if (go == null)
            {
                return;
            }

            if (ctx.MenuItemByGo.TryGetValue(go, out MaMenuItemInfo menuItem))
            {
                AppendMaMenuItem(menuItem, targetNode, depth, ctx);
                return;
            }

            if (ctx.MenuGroupByGo.TryGetValue(go, out MaMenuGroupInfo menuGroup))
            {
                AppendMaMenuGroup(menuGroup, targetNode, depth, ctx);
                return;
            }

            if (ctx.InstallTargetByGo.TryGetValue(go, out MaMenuInstallTargetInfo installTarget))
            {
                if (installTarget.TargetInstallerComponent != null
                    && ctx.InstallerByComponent.TryGetValue(installTarget.TargetInstallerComponent, out MaMenuInstallerInfo targetInst))
                {
                    AppendInstaller(targetInst, targetNode, depth, ctx);
                }
            }
        }

        private static void AppendMaMenuGroup(
            MaMenuGroupInfo grp,
            ExMenuNode targetNode,
            int depth,
            BuildContextData ctx)
        {
            if (grp == null || grp.Component == null)
            {
                return;
            }

            if (depth > MaxMenuDepth || !ctx.ActivePath.Add(grp.Component))
            {
                targetNode.TruncatedByCycleOrDepth = true;
                return;
            }

            try
            {
                GameObject rootGo = grp.TargetObject != null ? grp.TargetObject : grp.GameObject;
                AppendChildrenMenuSources(rootGo, targetNode, depth, ctx);
            }
            finally
            {
                ctx.ActivePath.Remove(grp.Component);
            }
        }

        private static void AppendMaMenuItem(
            MaMenuItemInfo item,
            ExMenuNode targetNode,
            int depth,
            BuildContextData ctx)
        {
            if (item == null || item.Component == null)
            {
                return;
            }

            if (depth > MaxMenuDepth || !ctx.ActivePath.Add(item.Component))
            {
                targetNode.TruncatedByCycleOrDepth = true;
                return;
            }

            try
            {
                string rawName = item.DisplayName ?? string.Empty;
                string display = StripRichTextTags(rawName);
                if (string.IsNullOrEmpty(display))
                {
                    display = item.GameObject != null ? item.GameObject.name : "(名称なし)";
                }

                var entry = new ExMenuItemEntry
                {
                    RawName = rawName,
                    DisplayName = display,
                    Icon = item.Icon,
                    ControlType = item.ControlType,
                    ControlValue = item.Value,
                    TargetObject = item.GameObject,
                    IsExtractMenuObject = item.IsExtractMenuObject,
                    IsSubMenu = item.ControlType == (int)VRCExpressionsMenu.Control.ControlType.SubMenu,
                };

                if (!string.IsNullOrEmpty(item.ParameterName))
                {
                    string resolved = ResolveParameterName(item.GameObject, item.ParameterName, ctx.RemapCache);
                    AddUniqueParam(entry.ParameterNames, resolved);
                }

                for (int s = 0; s < item.SubParameters.Count; s++)
                {
                    string sp = item.SubParameters[s];
                    if (!string.IsNullOrEmpty(sp))
                    {
                        string resolved = ResolveParameterName(item.GameObject, sp, ctx.RemapCache);
                        AddUniqueParam(entry.ParameterNames, resolved);
                    }
                }

                if (entry.IsSubMenu)
                {
                    var childNode = new ExMenuNode
                    {
                        Title = display,
                        SourceObject = item.SubmenuSourceKind == 0 ? (UnityEngine.Object)item.SubMenuAsset : item.GameObject,
                        ParentItem = entry,
                    };
                    entry.SubMenuNode = childNode;

                    if (item.SubmenuSourceKind == 0)
                    {
                        if (item.SubMenuAsset != null)
                        {
                            AppendMenuAsset(item.SubMenuAsset, childNode, depth + 1, ctx);
                        }
                    }
                    else
                    {
                        GameObject childrenRoot = item.ChildrenRootObject != null ? item.ChildrenRootObject : item.GameObject;
                        AppendChildrenMenuSources(childrenRoot, childNode, depth + 1, ctx);
                    }
                }

                targetNode.Items.Add(entry);
            }
            finally
            {
                ctx.ActivePath.Remove(item.Component);
            }
        }

        private static void AppendChildrenMenuSources(
            GameObject parentGo,
            ExMenuNode targetNode,
            int depth,
            BuildContextData ctx)
        {
            if (parentGo == null)
            {
                return;
            }

            Transform t = parentGo.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform child = t.GetChild(i);
                if (child != null)
                {
                    AppendMenuSourceOnGameObject(child.gameObject, targetNode, depth, ctx);
                }
            }
        }

        private static string ResolveParameterName(
            GameObject scopeObject,
            string rawName,
            Dictionary<GameObject, ImmutableDictionary<(ParameterNamespace, string), ParameterMapping>> cache)
        {
            if (string.IsNullOrEmpty(rawName) || scopeObject == null)
            {
                return rawName;
            }

            if (!cache.TryGetValue(scopeObject, out ImmutableDictionary<(ParameterNamespace, string), ParameterMapping> map))
            {
                map = ParameterInfo.ForUI.GetParameterRemappingsAt(scopeObject);
                cache[scopeObject] = map;
            }

            if (map != null && map.TryGetValue((ParameterNamespace.Animator, rawName), out ParameterMapping mapping))
            {
                return mapping.ParameterName;
            }

            return rawName;
        }

        private static void AssignIdsAndAggregate(
            ExMenuNode node,
            string nodeId,
            Dictionary<string, ParameterSnapshot> paramLookup,
            AvatarScanResult result)
        {
            node.NodeId = nodeId;
            var uniqueSet = new HashSet<string>(StringComparer.Ordinal);
            node.UniqueParameterNames.Clear();

            for (int i = 0; i < node.Items.Count; i++)
            {
                ExMenuItemEntry item = node.Items[i];
                item.ItemId = nodeId + "#" + i;

                for (int p = 0; p < item.ParameterNames.Count; p++)
                {
                    string paramName = item.ParameterNames[p];
                    if (string.IsNullOrEmpty(paramName))
                    {
                        continue;
                    }

                    if (uniqueSet.Add(paramName))
                    {
                        node.UniqueParameterNames.Add(paramName);
                    }

                    result.MenuReferencedParamNames.Add(paramName);
                    if (!result.MenuItemLabelsByParam.TryGetValue(paramName, out List<string> labels))
                    {
                        labels = new List<string>();
                        result.MenuItemLabelsByParam[paramName] = labels;
                    }
                    labels.Add(item.DisplayName);
                }

                if (item.SubMenuNode != null)
                {
                    AssignIdsAndAggregate(item.SubMenuNode, nodeId + "/" + i, paramLookup, result);
                    for (int sp = 0; sp < item.SubMenuNode.UniqueParameterNames.Count; sp++)
                    {
                        string childParam = item.SubMenuNode.UniqueParameterNames[sp];
                        if (uniqueSet.Add(childParam))
                        {
                            node.UniqueParameterNames.Add(childParam);
                        }
                    }
                }
            }

            int totalBits = 0;
            for (int i = 0; i < node.UniqueParameterNames.Count; i++)
            {
                if (paramLookup.TryGetValue(node.UniqueParameterNames[i], out ParameterSnapshot snap))
                {
                    totalBits += snap.EffectiveBitCost;
                }
            }
            node.TotalBeforeBits = totalBits;
        }

        private static void AddUniqueParam(List<string> list, string paramName)
        {
            if (string.IsNullOrEmpty(paramName))
            {
                return;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], paramName, StringComparison.Ordinal))
                {
                    return;
                }
            }

            list.Add(paramName);
        }

        private static string StripRichTextTags(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            return Regex.Replace(text, "<[^>]+>", string.Empty).Trim();
        }
    }
}
