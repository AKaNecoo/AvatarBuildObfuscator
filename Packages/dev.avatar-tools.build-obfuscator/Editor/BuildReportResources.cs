// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class BuildReportWindow
    {
        private sealed class TextureGroup
        {
            public int id;
            public string name;
            public readonly List<TextureUsage> before = new List<TextureUsage>();
            public readonly List<TextureUsage> after = new List<TextureUsage>();
            public long? BeforeBytes => Total(before);
            public long? AfterBytes => Total(after);
            public long? Growth => AfterBytes - BeforeBytes;
            public static long? Total(List<TextureUsage> rows) =>
                rows.Any(t => t.bytes < 0) ? (long?)null : rows.Sum(t => t.bytes);
        }

        private bool showResources, showBundleFiles;
        private int stageChoice, textureFilter, selectedSource = -1;
        private string textureSearch = "";
        private readonly long[] bundleSizes = { -1, -1 };
        private readonly string[] bundleNames = { "", "" };

        private void ResetResourceView()
        {
            stageChoice = 0;
            selectedSource = -1;
            ClearBundleSizes();
        }

        private static string Size(long? bytes, bool signed = false)
        {
            if (!bytes.HasValue) return "—";
            long value = bytes.Value;
            long abs = Math.Abs(value);
            string sign = value < 0 ? "−" : signed && value > 0 ? "+" : "";
            return sign + (abs < 1024 ? abs + " B" : abs < 1048576 ?
                (abs / 1024d).ToString("0.##") + " KiB" : (abs / 1048576d).ToString("0.##") + " MiB");
        }

        private string StageName(ResourceSnapshot stage)
        {
            switch (stage.stage)
            {
                case "input": return T("ABO 输入", "ABO input", "ABO 入力");
                case "ndmf": return T("NDMF 输出", "NDMF output", "NDMF 出力");
                case "sdk-input": return T("SDK 收尾前", "Before SDK pass", "SDK 処理前");
                case "sdk": return T("SDK 收尾后", "After SDK pass", "SDK 処理後");
                default: return stage.stage;
            }
        }

        private static List<TextureGroup> TextureGroups(ResourceSnapshot start, ResourceSnapshot end)
        {
            var groups = new Dictionary<int, TextureGroup>();
            void Add(ResourceSnapshot snapshot, bool after)
            {
                if (snapshot.textures == null) return;
                foreach (var row in snapshot.textures)
                {
                    if (row == null) continue;
                    if (!groups.TryGetValue(row.sourceId, out var group))
                        groups.Add(row.sourceId, group = new TextureGroup { id = row.sourceId, name = row.sourceName ?? "" });
                    (after ? group.after : group.before).Add(row);
                }
            }
            Add(start, false); Add(end, true);
            return groups.Values.ToList();
        }

        private bool MatchesTexture(TextureGroup group)
        {
            switch (textureFilter)
            {
                case 1: if (!(group.Growth > 0)) return false; break;
                case 2: if (group.after.Count < 2) return false; break;
                case 3: if (!group.after.Any(t => t.uv)) return false; break;
                case 4: if (!group.after.Any(t => t.slots > 1)) return false; break;
                case 5: if (group.Growth.HasValue) return false; break;
                case 6: if (group.before.Count > 0) return false; break;
                case 7: if (group.after.Count > 0) return false; break;
            }
            bool Has(string text) => text != null && text.IndexOf(textureSearch, StringComparison.OrdinalIgnoreCase) >= 0;
            return string.IsNullOrWhiteSpace(textureSearch) || Has(group.name) ||
                group.before.Concat(group.after).Any(t => Has(t.format) || Has(t.graphicsFormat));
        }

        private string TextureDetails(TextureGroup group, ResourceSnapshot start, ResourceSnapshot end)
        {
            var lines = new List<string> { "#" + group.id + "  " + group.name };
            void Add(ResourceSnapshot stage, List<TextureUsage> rows)
            {
                lines.Add(StageName(stage) + "  ·  " + rows.Count + "  ·  " + Size(TextureGroup.Total(rows)));
                foreach (var row in rows)
                {
                    var type = row.uv ? T("UV 旋转副本", "UV rotation", "UV 回転コピー") :
                        row.copy ? T("独立副本", "Copy", "コピー") : T("输入资源", "Input", "入力");
                    string format = row.format;
                    if (!string.IsNullOrEmpty(row.graphicsFormat)) format += " / " + row.graphicsFormat;
                    lines.Add("  #" + row.textureId + "  " + type + "  ·  " +
                        (row.width > 0 ? row.width + "×" + row.height + "  " : "") + format +
                        (row.mipCount > 0 ? "  ·  Mip × " + row.mipCount : "") + (row.streaming ? "  ·  Streaming" : "") +
                        "  ·  " + T("引用槽", "Slots", "参照スロット") + " × " + row.slots + "  ·  " +
                        (row.bytes < 0 ? T("未估算", "Unmeasured", "未計測") : Size(row.bytes)));
                }
            }
            Add(start, group.before); Add(end, group.after);
            return string.Join("\n", lines);
        }

        private string ResourceSummary(ResourceSnapshot a, ResourceSnapshot b)
        {
            string Pair(int left, int right) => left + " → " + right;
            string Known(ResourceSnapshot s) => s.unknownTextures > 0 && s.unknownTextures == s.textures.Count
                ? "—" : Size(s.knownTextureBytes);
            string Uv(ResourceSnapshot s) => s.textures.Any(t => t != null && t.uv && t.bytes < 0)
                ? "—" : Size(s.uvBytes);
            bool complete = a.unknownTextures == 0 && b.unknownTextures == 0;
            return T("贴图估算", "Texture estimate", "テクスチャ推定") + "  " +
                Known(a) + " → " + Known(b) + "  (" +
                (complete ? Size(b.knownTextureBytes - a.knownTextureBytes, true) :
                    T("仅已知部分，未估算 ", "Partial, unmeasured ", "一部のみ、未計測 ") + Pair(a.unknownTextures, b.unknownTextures)) +
                ")  ·  " + T("其中 UV 副本", "Of which UV copies", "うち UV コピー") + "  " + Uv(a) + " → " + Uv(b) +
                "\n" + T("资源", "Assets", "アセット") + " " + Pair(a.assets, b.assets) +
                "   " + T("网格", "Meshes", "メッシュ") + " " + Pair(a.meshes, b.meshes) +
                "   " + T("材质", "Materials", "マテリアル") + " " + Pair(a.materials, b.materials) +
                "   " + T("音频", "Audio", "音声") + " " + Pair(a.audioClips, b.audioClips) +
                "   " + T("贴图", "Textures", "テクスチャ") + " " + Pair(a.textures.Count, b.textures.Count) +
                "   " + T("引用槽", "Slots", "参照先") + " " + Pair(a.textureSlots, b.textureSlots);
        }

        private void DrawResources(VisualElement content)
        {
            var stages = report.ResourceSnapshots.Where(s => s?.textures != null).ToList();
            if (stages.Count < 2) return;
            var controls = new ScrollView(ScrollViewMode.Vertical);
            controls.style.maxHeight = Length.Percent(42);
            controls.style.flexShrink = 1;
            content.Add(controls);
            DrawBundleSizes(controls);
            var pairs = new List<(ResourceSnapshot first, ResourceSnapshot last)> { (stages.First(), stages.Last()) };
            if (stages.Count > 2)
                for (int i = 1; i < stages.Count; i++) pairs.Add((stages[i - 1], stages[i]));
            stageChoice = Math.Min(stageChoice, pairs.Count - 1);
            var compare = new PopupField<string>(pairs.Select(p => StageName(p.first) + " → " + StageName(p.last)).ToList(),
                stageChoice) { name = "resource-stages" };
            controls.Add(compare);
            var summary = new Label { name = "resource-summary" };
            summary.style.whiteSpace = WhiteSpace.Normal;
            controls.Add(summary);
            var help = new Label(T(
                "按 Texture2D 的 GPU 格式和全部 Mip 估算。每个实例只算一次。UV 副本已计入总数。阶段差异也可能来自其他插件。",
                "Uses GPU formats and all Texture2D mips, once per instance. UV copies are included. Other tools can change the totals between stages.",
                "Texture2D の GPU 形式と全 Mip からインスタンスごとに推定。UV コピーも含みます。処理間の差には他のツールの変更も含まれます。"));
            help.style.whiteSpace = WhiteSpace.Normal;
            controls.Add(help);
            var bar = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            var filter = new PopupField<string>(new List<string>
            {
                T("按占用排序", "Largest first", "容量順"), T("仅增长", "Growth", "増加"),
                T("同源多份", "Multiple copies", "同一由来の複数枚"), T("UV 旋转", "UV rotation", "UV 回転"),
                T("多处引用", "Shared slots", "複数の参照先"), T("未估算", "Unmeasured", "未計測"),
                T("新增来源", "New sources", "新規"), T("已移除", "Removed", "削除済み")
            }, textureFilter) { name = "texture-filter" };
            var search = new ToolbarSearchField { name = "texture-search", value = textureSearch };
            search.style.flexGrow = 1;
            search.tooltip = T("搜索输入名称或格式", "Search input name or format", "入力名・形式で検索");
            var count = new Label { name = "texture-count" };
            bar.Add(filter); bar.Add(search); bar.Add(count); content.Add(bar);
            var rows = new List<TextureGroup>();
            var list = new ListView { name = "texture-groups", itemsSource = rows, fixedItemHeight = 40, selectionType = SelectionType.Single };
            list.style.flexGrow = 1;
            list.style.flexBasis = 0;
            list.style.minHeight = 60;
            list.makeItem = () => new Label { enableRichText = false };
            list.bindItem = (element, i) =>
            {
                var group = rows[i];
                var label = (Label)element;
                label.text = "#" + group.id + "  " + group.name + "\n" + Size(group.BeforeBytes) + " → " +
                    Size(group.AfterBytes) + "   (" + Size(group.Growth, true) + ")   ·   " +
                    T("份数", "Instances", "枚数") + " " + group.before.Count + " → " + group.after.Count +
                    (group.after.Any(t => t.uv) ? "  ·  UV" : "");
                label.tooltip = label.text;
                label.style.overflow = Overflow.Hidden;
                label.style.textOverflow = TextOverflow.Ellipsis;
            };
            content.Add(list);
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.maxHeight = Length.Percent(32);
            scroll.style.flexShrink = 1;
            var details = new Label { name = "texture-details", enableRichText = false };
            details.style.whiteSpace = WhiteSpace.Normal;
            scroll.Add(details); content.Add(scroll);
            List<TextureGroup> all = null;
            list.selectionChanged += selected =>
            {
                var group = selected.OfType<TextureGroup>().FirstOrDefault();
                if (group == null) return;
                selectedSource = group.id;
                var pair = pairs[stageChoice];
                details.text = TextureDetails(group, pair.first, pair.last);
                scroll.scrollOffset = UnityEngine.Vector2.zero;
            };
            void Refresh(bool changeStage)
            {
                if (changeStage)
                {
                    var pair = pairs[stageChoice];
                    all = TextureGroups(pair.first, pair.last);
                    summary.text = ResourceSummary(pair.first, pair.last);
                }
                list.ClearSelection();
                rows.Clear();
                rows.AddRange(all.Where(MatchesTexture).OrderByDescending(t => textureFilter == 1 ? t.Growth : t.AfterBytes)
                    .ThenByDescending(t => t.BeforeBytes).ThenBy(t => t.id));
                count.text = rows.Count + " / " + all.Count;
                list.Rebuild();
                if (rows.Count == 0)
                {
                    details.text = T("没有匹配的贴图。", "No matching textures.", "該当するテクスチャはありません。");
                    return;
                }
                list.selectedIndex = Math.Max(0, rows.FindIndex(t => t.id == selectedSource));
                list.ScrollToItem(list.selectedIndex);
            }
            compare.RegisterValueChangedCallback(e => { stageChoice = compare.index; Refresh(true); });
            filter.RegisterValueChangedCallback(e => { textureFilter = filter.index; Refresh(false); });
            search.RegisterValueChangedCallback(e => { textureSearch = e.newValue; Refresh(false); });
            Refresh(true);
        }

        private void ClearBundleSizes()
        {
            bundleSizes[0] = bundleSizes[1] = -1;
            bundleNames[0] = bundleNames[1] = "";
        }

        // The preprocess hook cannot know the final file length. Only measure
        // explicitly chosen files. Do not load bundles or guess the latest SDK path.
        private bool MeasureBundle(int slot, string path)
        {
            if (slot < 0 || slot >= bundleSizes.Length || string.IsNullOrEmpty(path)) return false;
            try
            {
                var file = new FileInfo(path);
                if (!file.Extension.Equals(".vrca", StringComparison.OrdinalIgnoreCase) || !file.Exists || file.Length <= 0)
                    return false;
                bundleSizes[slot] = file.Length;
                bundleNames[slot] = file.Name;
                return true;
            }
            catch (Exception e) when (e is IOException || e is ArgumentException ||
                e is NotSupportedException || e is UnauthorizedAccessException) { return false; }
        }

        private void DrawBundleSizes(VisualElement content)
        {
            var foldout = new Foldout
            {
                name = "bundle-size", value = showBundleFiles,
                text = T("对照本地 .vrca 文件大小", "Compare local .vrca file sizes", "ローカル .vrca のサイズ比較")
            };
            foldout.RegisterValueChangedCallback(e => showBundleFiles = e.newValue);
            var info = new Label(T(
                "手动选择同一模型、平台和压缩设置下的两个文件。只读取选择时的大小，不自动关联报告，也不代表客户端下载量。",
                "Choose files built for the same avatar, platform and compression. Sizes are read at selection and are independent of the report and client downloads.",
                "同じアバター・プラットフォーム・圧縮設定のファイルを選択。選択時のサイズのみを取得します。レポートとの自動照合やダウンロード量の計測は行いません。"));
            info.style.whiteSpace = WhiteSpace.Normal;
            foldout.Add(info);
            var controls = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            var result = new Label { name = "bundle-result", enableRichText = false };
            result.style.whiteSpace = WhiteSpace.Normal;
            void Update()
            {
                string Slot(int i) => bundleSizes[i] < 0 ? "—" : bundleNames[i] + "  " + Size(bundleSizes[i]) + " (" + bundleSizes[i] + " B)";
                result.text = "A  " + Slot(0) + "\nB  " + Slot(1);
                if (bundleSizes[0] >= 0 && bundleSizes[1] >= 0)
                    result.text += "    B − A   " + Size(bundleSizes[1] - bundleSizes[0], true);
            }
            void Choose(int i)
            {
                string path = EditorUtility.OpenFilePanel(T("选择本地构建包", "Select local bundle", "ローカルファイルを選択"), "", "vrca");
                if (string.IsNullOrEmpty(path)) return;
                if (!MeasureBundle(i, path))
                {
                    Update();
                    result.text += "\n" + T("无法读取 .vrca 文件大小，原选择保持不变。", "Cannot read .vrca size. Previous selections kept.",
                        ".vrca サイズを取得できません。前の選択を保持します。");
                    return;
                }
                Update();
            }
            controls.Add(new Button(() => Choose(0)) { text = T("选择 A（基准）", "Select A (baseline)", "A を選択（基準）") });
            controls.Add(new Button(() => Choose(1)) { text = T("选择 B（对照）", "Select B (comparison)", "B を選択（比較）") });
            controls.Add(new Button(() => { ClearBundleSizes(); Update(); }) { name = "bundle-clear", text = T("清空", "Clear", "クリア") });
            foldout.Add(controls); foldout.Add(result); Update();
            content.Add(foldout);
        }
    }
}
