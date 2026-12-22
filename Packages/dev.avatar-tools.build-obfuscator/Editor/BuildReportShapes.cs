// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class BuildReportWindow
    {
        private enum ShapeFilter { All, Animation, Sdk, Proxy, Guessed, Protected, Manual, Ambiguous, NoBinding }
        private bool showShapeInputs;
        private int selectedShape = -1;
        private ShapeFilter shapeFilter;
        private string shapeSearch = "";

        private string ShapeFilterLabel(ShapeFilter filter)
        {
            switch (filter)
            {
                case ShapeFilter.Animation: return T("动画曲线", "Animation curves", "アニメーションカーブ");
                case ShapeFilter.Sdk: return T("SDK 口型或眼皮", "SDK lip sync or eyelids", "SDK 口形・まぶた");
                case ShapeFilter.Proxy: return T("代理动画", "Proxy clips", "プロキシアニメーション");
                case ShapeFilter.Guessed: return T("MMD 名称推断", "MMD name hints", "名前による MMD 推定");
                case ShapeFilter.Protected: return T("MMD 数据与索引保护", "MMD data and index protection", "MMD データ・インデックス保護");
                case ShapeFilter.Manual: return T("手动保留或排除", "Manual preservation or exclusion", "手動保持・除外");
                case ShapeFilter.Ambiguous: return T("路径存在歧义", "Ambiguous paths", "パスが不明確");
                case ShapeFilter.NoBinding: return T("未发现形变曲线或 SDK 引用", "No observed shape curve or SDK reference", "形状カーブ・SDK 参照が未検出");
                default: return T("全部输入形变", "All input shapes", "すべての入力形状");
            }
        }

        private string ShapeAction(string action)
        {
            switch (action)
            {
                case "renamed": return T("已改名", "Renamed", "改名");
                case "retained": return T("保留原名", "Name retained", "名前を保持");
                case "baked": return T("烘焙后移除", "Baked into mesh", "ベイクして削除");
                case "removed": return T("零权重移除", "Zero-weight removal", "ウェイト 0 で削除");
                case "merged": return T("已合并", "Merged", "統合");
                case "empty": return T("已移除空形变", "Empty shape removed", "空形状を削除");
                default: return T("未知", "Unknown", "不明");
            }
        }

        private IEnumerable<ShapeClipSite> TraceClips(ShapeTrace input)
        {
            if (input.clipSites == null || report.ShapeClips == null) yield break;
            foreach (var index in input.clipSites)
                if (index >= 0 && index < report.ShapeClips.Count && report.ShapeClips[index] != null)
                    yield return report.ShapeClips[index];
        }

        private bool MatchesShape(ShapeTrace input)
        {
            bool sdk = input.viseme || input.mouthOpen || input.eyelid;
            bool curves = input.clipSites?.Count > 0;
            switch (shapeFilter)
            {
                case ShapeFilter.Animation: if (!curves) return false; break;
                case ShapeFilter.Sdk: if (!sdk) return false; break;
                case ShapeFilter.Proxy: if (!TraceClips(input).Any(c => c.proxy)) return false; break;
                case ShapeFilter.Guessed: if (string.IsNullOrEmpty(input.nameRule)) return false; break;
                case ShapeFilter.Protected: if (!input.protectedTable) return false; break;
                case ShapeFilter.Manual: if (!input.manual && !input.excluded) return false; break;
                case ShapeFilter.Ambiguous: if (!input.ambiguous) return false; break;
                case ShapeFilter.NoBinding: if (sdk || curves) return false; break;
            }
            if (string.IsNullOrWhiteSpace(shapeSearch)) return true;
            bool Has(string text) => text != null && text.IndexOf(shapeSearch, StringComparison.OrdinalIgnoreCase) >= 0;
            return Has(input.name) || Has(input.path) || Has(ShapeAction(input.action)) || Has(ReasonText(input.reason)) ||
                Has(ReasonText(input.nameRule)) || TraceClips(input).Any(c => Has(c.clip) || Has(c.relativeRoot));
        }

        private string TracePath(string path) => string.IsNullOrEmpty(path)
            ? T("Avatar 根对象", "Avatar root", "アバターのルート") : path;

        private string ShapeDetails(ShapeTrace input)
        {
            var text = new List<string>
            {
                TracePath(input.path) + "  ·  Renderer #" + input.rendererIndex + "  ·  [" + input.slot + "] " + input.name,
                ShapeAction(input.action) + (string.IsNullOrEmpty(input.reason) ? "" : "  ·  " + ReasonText(input.reason))
            };
            var flags = new List<string>();
            if (input.manual) flags.Add(ReasonText(RetentionReason.ManualShape));
            if (input.excluded) flags.Add(ReasonText(RetentionReason.ExcludedRenderer));
            if (input.selectedAccessory) flags.Add(T("已选配件形变", "Selected accessory shape", "アクセサリー選択済み"));
            if (input.meshSwap) flags.Add(ReasonText(RetentionReason.MeshSwap));
            if (input.protectedTable) flags.Add(ShapeFilterLabel(ShapeFilter.Protected));
            if (input.protectedPath) flags.Add(ReasonText(RetentionReason.MmdPath));
            flags.Remove(ReasonText(input.reason));
            if (flags.Count > 0) text.Add(string.Join("  ·  ", flags));
            if (!string.IsNullOrEmpty(input.nameRule))
                text.Add(ShapeFilterLabel(ShapeFilter.Guessed) + "  ·  " + ReasonText(input.nameRule));
            if (input.ambiguous)
                text.Add(T("路径存在歧义，无法确认动画的实际目标。", "Ambiguous path. The actual animation target is uncertain.",
                    "パスが曖昧なため、アニメーションの対象を特定できません。"));
            var fields = new List<string>();
            if (input.viseme) fields.Add("VisemeBlendShapes");
            if (input.mouthOpen) fields.Add("MouthOpenBlendShapeName");
            if (input.eyelid) fields.Add("eyelidsBlendshapes");
            if (fields.Count > 0) text.Add(T("SDK 字段", "SDK fields", "SDK フィールド") + "  ·  " + string.Join(", ", fields));
            if (input.clipSites?.Count > 0)
            {
                text.Add(T("动画片段  /  绑定根对象", "Clip  /  binding root", "クリップ  /  バインドのルート"));
                foreach (var site in TraceClips(input))
                    text.Add((site.proxy ? "[" + ShapeFilterLabel(ShapeFilter.Proxy) + "] " : "") +
                        site.clip + "  /  " + TracePath(site.relativeRoot));
            }
            else if (fields.Count == 0) text.Add(ShapeFilterLabel(ShapeFilter.NoBinding));
            return string.Join("\n", text);
        }

        private void DrawShapeInputs(VisualElement content)
        {
            var note = T("显示 ABO 接手时的输入和本次处理结果。检测到引用不代表运行时一定触发，外部引用也可能无法检测。",
                "Inputs and actions at the ABO pass. References may be inactive at runtime. External bindings can go undetected.",
                "ABO 処理時の入力と結果です。参照があっても実行時に動作するとは限りません。外部の参照を検出できない場合もあります。");
            if (report.UnknownShapeDrivers) note += T(" 此 Avatar 含未知驱动。", " This avatar has unknown drivers.", " 未知の制御が含まれています。");
            content.Add(new HelpBox(note, report.UnknownShapeDrivers ? HelpBoxMessageType.Warning : HelpBoxMessageType.Info));
            var choices = Enum.GetValues(typeof(ShapeFilter)).Cast<ShapeFilter>().Select(ShapeFilterLabel).ToList();
            var filter = new PopupField<string>(choices, (int)shapeFilter) { name = "shape-filter" };
            content.Add(filter);
            var bar = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            var search = new ToolbarSearchField { name = "shape-search", value = shapeSearch };
            search.style.flexGrow = 1;
            search.tooltip = T("搜索形变、路径、片段、绑定根对象或处理结果", "Search shapes, paths, clips, roots or actions",
                "形状・パス・クリップ・バインドのルート・処理結果を検索");
            var count = new Label { name = "shape-count" };
            bar.Add(search); bar.Add(count); content.Add(bar);

            var rows = new List<ShapeTrace>();
            var list = new ListView { name = "shape-inputs", itemsSource = rows, fixedItemHeight = 40, selectionType = SelectionType.Single };
            list.style.flexGrow = 1;
            list.style.flexBasis = 0;
            list.style.minHeight = 60;
            list.makeItem = () => new Label { enableRichText = false };
            list.bindItem = (element, i) =>
            {
                var input = rows[i];
                var label = (Label)element;
                label.text = input.name + "  ·  " + ShapeAction(input.action) + "\n" + TracePath(input.path);
                label.tooltip = label.text;
                label.style.overflow = Overflow.Hidden;
                label.style.textOverflow = TextOverflow.Ellipsis;
            };
            content.Add(list);
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.maxHeight = Length.Percent(40);
            var details = new Label { name = "shape-details", enableRichText = false };
            details.style.whiteSpace = WhiteSpace.Normal;
            details.style.marginTop = 4;
            scroll.Add(details); content.Add(scroll);
            list.selectionChanged += selected =>
            {
                var input = selected.OfType<ShapeTrace>().FirstOrDefault();
                if (input == null) return;
                selectedShape = report.ShapeTraces.IndexOf(input);
                details.text = ShapeDetails(input);
                scroll.scrollOffset = UnityEngine.Vector2.zero;
            };
            void Refresh()
            {
                list.ClearSelection();
                rows.Clear();
                rows.AddRange(report.ShapeTraces.Where(t => t != null && MatchesShape(t)));
                count.text = rows.Count + " / " + report.ShapeTraces.Count;
                list.Rebuild();
                if (rows.Count == 0)
                {
                    details.text = T("没有匹配的形变。", "No matching shapes.", "該当する形状はありません。");
                    return;
                }
                int i = selectedShape >= 0 && selectedShape < report.ShapeTraces.Count
                    ? rows.IndexOf(report.ShapeTraces[selectedShape]) : -1;
                list.selectedIndex = Math.Max(0, i);
                list.ScrollToItem(list.selectedIndex);
            }
            search.RegisterValueChangedCallback(e => { shapeSearch = e.newValue; Refresh(); });
            filter.RegisterValueChangedCallback(e => { shapeFilter = (ShapeFilter)filter.index; Refresh(); });
            Refresh();
        }
    }
}
