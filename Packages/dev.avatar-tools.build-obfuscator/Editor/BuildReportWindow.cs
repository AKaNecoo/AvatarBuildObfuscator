// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class BuildReportWindow : EditorWindow
    {
        private InspectorLanguage language;
        private GuardReport report;
        private string selectedPath, selectedReason, query = "";
        private VisualElement body;
        private readonly List<AuditEntry> filtered = new List<AuditEntry>();
        private ListView entries;
        private GameObject metadataTarget;
        private Label metadataStatus;

        internal static string T(InspectorLanguage language, string zh, string en, string ja) => language == InspectorLanguage.English ? en : language == InspectorLanguage.Japanese ? ja : zh;
        private string T(string zh, string en, string ja) => T(language, zh, en, ja);

        [MenuItem("Tools/Avatar Build Obfuscator/Build Reports")]
        public static void OpenMenu() => Open(InspectorLanguage.SimplifiedChinese);
        public static void Open(InspectorLanguage language)
        {
            var window = GetWindow<BuildReportWindow>(); window.language = language;
            window.titleContent = new GUIContent("ABO · Reports"); window.minSize = new Vector2(540, 420);
            window.CreateGUI(); window.Show();
        }

        internal static void OpenInspection(InspectorLanguage language)
        {
            Open(language);
            GetWindow<BuildReportWindow>().rootVisualElement.Q<Foldout>("metadata-inspection").value = true;
        }

        public void CreateGUI()
        {
            var root = rootVisualElement; root.Clear();
            root.style.paddingLeft = root.style.paddingRight = 10;
            root.style.paddingTop = root.style.paddingBottom = 8;
            var locale = new PopupField<string>("Language", InspectorLocalization.LanguageNames.ToList(), (int)language);
            locale.RegisterValueChangedCallback(e => { language = (InspectorLanguage)locale.index; CreateGUI(); }); root.Add(locale);
            var toolbar = new Toolbar(); root.Add(toolbar);
            toolbar.Add(new ToolbarButton(RefreshHistory) { text = T("刷新报告", "Refresh reports", "レポートを更新") });
            toolbar.Add(new ToolbarButton(() => { if (File.Exists(selectedPath)) EditorUtility.RevealInFinder(selectedPath); }) { text = T("打开报告文件", "Reveal report file", "レポートファイルを表示") });
            AddHistoryControls(root, toolbar);
            body = new VisualElement(); body.style.flexGrow = 1; body.style.minHeight = 0; root.Add(body);
            var inspection = new Foldout { name = "metadata-inspection", text = T("交付水印、声明与指纹核对", "Delivery, notice and fingerprint inspection", "納品情報・声明・識別子の照合"), value = false }; root.Add(inspection);
            var field = new ObjectField(T("构建副本／已导入模型", "Build copy / imported model", "ビルドコピー・導入済みモデル")) { name = "delivery-target", objectType = typeof(GameObject), allowSceneObjects = true, value = metadataTarget };
            field.RegisterValueChangedCallback(e => { metadataTarget = e.newValue as GameObject; metadataStatus.text = ""; ClearModelLookup(); }); inspection.Add(field);
            inspection.Add(new Button(InspectMetadata) { text = T("检查并匹配本地记录", "Inspect and match local records", "検査してローカル記録と照合") });
            metadataStatus = new Label(T("仅核对所选对象；缺失不证明原产物未写入，匹配也不证明所有权。", "Inspects the selected object. Missing metadata may have been stripped; a match does not prove ownership.", "選択対象のみ検査します。欠落は出力時の未記録を意味せず、一致も所有権の証明ではありません。"));
            metadataStatus.enableRichText = false;
            metadataStatus.style.whiteSpace = WhiteSpace.Normal;
            var status = new ScrollView(ScrollViewMode.Vertical);
            status.style.maxHeight = 135;
            status.Add(metadataStatus);
            inspection.Add(status);
            RefreshHistory();
        }

        private void RefreshHistory()
        {
            body.Clear();
            removeHistory.SetEnabled(false);
            var files = HistorySelection();
            if (files.Length == 0)
            {
                selectedPath = null;
                selectedFile = null;
                report = null;
                if (fingerprintFilter == null) body.Add(new HelpBox(InspectorLocalization.Text("noAudit", language), HelpBoxMessageType.Info));
                return;
            }
            int index = Math.Max(0, Array.FindIndex(files, f => f.FullName == selectedPath));
            var choices = files.Select(f => f.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss") + " · " +
                Path.GetFileNameWithoutExtension(f.Name)).ToList();
            var history = new PopupField<string>(T("本地历史", "Local history", "ローカル履歴"), choices, index) { name = "local-history" }; body.Add(history);
            var content = new VisualElement(); content.style.flexGrow = 1; content.style.minHeight = 0; body.Add(content);
            history.RegisterValueChangedCallback(e => Load(files[history.index], content));
            Load(files[index], content);
        }

        private void Load(FileInfo file, VisualElement content)
        {
            if (selectedPath != file.FullName)
            {
                selectedShape = -1;
                ResetResourceView();
            }
            selectedPath = file.FullName;
            selectedFile = file;
            content.Clear();
            removeHistory.SetEnabled(false);
            if (!BuildMetadataInspection.TryReadReport(file, out report))
            {
                content.Add(new HelpBox(T("无法读取这份报告，或文件名与报告指纹不符。",
                    "Unreadable report or filename and fingerprint mismatch.",
                    "レポートを読み取れないか、ファイル名と識別子が一致しません。"), HelpBoxMessageType.Warning));
                return;
            }
            removeHistory.SetEnabled(BuildMetadataInspection.CanRemoveHistory(file, report));
            DrawReport(content);
        }

        private void DrawReport(VisualElement content)
        {
            content.Clear();
            entries = null;
            var views = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            content.Add(views);
            bool shapes = report.ShapeTraceVersion == 1 && report.ShapeTraces?.Count > 0;
            bool resources = report.ResourceSnapshotVersion == 1 && report.ResourceSnapshots?.Count >= 2;
            if (!resources) showResources = false;
            if (!shapes) showShapeInputs = false;
            if (shapes)
            {
                var toggle = new Button(() => { showResources = false; showShapeInputs = !showShapeInputs; DrawReport(content); })
                {
                    name = "shape-view",
                    text = showShapeInputs ? T("返回构建报告", "Back to build report", "ビルドレポートに戻る") :
                        T("形变依赖", "BlendShape dependencies", "ブレンドシェイプの参照") + "  ·  " + report.ShapeTraces.Count
                };
                toggle.style.flexGrow = 1;
                views.Add(toggle);
            }
            if (resources)
            {
                var toggle = new Button(() => { showShapeInputs = false; showResources = !showResources; DrawReport(content); })
                {
                    name = "resource-view",
                    text = showResources ? T("返回构建报告", "Back to build report", "ビルドレポートに戻る") :
                        T("包大小与贴图显存", "Bundle size and texture memory", "バンドルサイズとテクスチャメモリ")
                };
                toggle.style.flexGrow = 1;
                views.Add(toggle);
            }
            if (showResources) { DrawResources(content); return; }
            if (showShapeInputs) { DrawShapeInputs(content); return; }
            var details = new ScrollView(ScrollViewMode.Vertical);
            details.style.maxHeight = Length.Percent(60);
            details.style.flexShrink = 1;
            content.Add(details);
            var heading = new Label((report.AvatarName ?? "") + " · " + report.Mode + " · " + report.PackageVersion + "\n" + report.CreatedUtc + "\n" + report.BuildFingerprint + " · " + report.AuditStage);
            heading.enableRichText = false;
            heading.style.whiteSpace = WhiteSpace.Normal; details.Add(heading);
            AddReadback(details);
            if (string.IsNullOrEmpty(report.CreatedUtc)) details.Add(new HelpBox(T("旧版报告未记录全部统计；缺少的字段不能按零处理量解读。", "Older reports lack some statistics. Missing fields do not indicate zero processing.", "旧版の記録には一部の統計がありません。欠落項目を処理件数ゼロと解釈しないでください。"), HelpBoxMessageType.Info));
            var summary = new Label(T("形变", "Shapes", "形状") + ": " + report.ShapesBefore + " → " + report.ShapesAfter +
                "   |   " + T("资源改名", "Renamed assets", "アセット改名") + ": " + report.RenamedAssets +
                "   |   " + T("对象改名", "Renamed objects", "オブジェクト改名") + ": " + report.RenamedGameObjects +
                "\n" + T("顶点重排／骨骼表／UV 网格", "Vertex / bone-palette / UV meshes", "頂点・ボーン表・UV メッシュ") + ": " + report.ReorderedMeshes + " / " + report.ReorderedBonePalettes + " / " + report.TransformedUvMeshes +
                "\n" + T("材质声明／指纹／总材质", "Material notices / fingerprints / total materials", "声明・識別子・全マテリアル") + ": " + report.NoticeMaterials + " / " + report.FingerprintMaterials + " / " + report.OutputMaterials);
            summary.text += "\n" + T("输出对象／网格／贴图", "Output objects / meshes / textures", "出力オブジェクト・メッシュ・テクスチャ") + ": " + report.OutputObjects + " / " + report.OutputMeshes + " / " + report.OutputTextures;
            if (report.SelectedAccessoryShapes > 0)
                summary.text += "\n" + T("配件形变改名／有效选择", "Accessory shapes renamed / valid selections",
                    "アクセサリーの改名数／有効な選択数") + ": " + report.RenamedAccessoryShapes + " / " + report.SelectedAccessoryShapes;
            if (report.DeepAccessoryRenderers > 0)
                summary.text += "\n" + T("深度处理的配件网格", "Accessory meshes processed in depth",
                    "詳細処理したアクセサリーメッシュ") + ": " + report.DeepAccessoryRenderers;
            if (report.ShapeMergeEnabled || report.PrunedEmptyShapes > 0 || report.FrozenShapes > 0)
            {
                summary.text += "\n" + T("烘焙移除／空形变移除／合并减少", "Baked / empty / merged away",
                    "ベイク削除・空形状削除・統合で削減") + ": " + report.FrozenShapes + " / " +
                    report.PrunedEmptyShapes + " / " + report.MergedShapePairs;
                if (report.MergedShapeGroups > 0)
                    summary.text += "  (" + T("合并组数", "Merged groups", "統合グループ数") + ": " + report.MergedShapeGroups + ")";
                if (report.ExtendedFrozenShapes + report.MultiFrameMerges + report.ProportionalMerges > 0)
                    summary.text += "\n" + T("其中：非标准帧烘焙移除／多帧合并减少／等比例合并减少",
                        "Of these: nonstandard frames baked away / multi-frame merges / proportional merges",
                        "内訳：非標準フレームのベイク削除／複数フレームの統合削減／比例統合の削減") + ": " +
                        report.ExtendedFrozenShapes + " / " + report.MultiFrameMerges + " / " + report.ProportionalMerges;
                if (report.BakedConstantDrives > 0)
                    summary.text += "\n" + T("恒定形变／移除曲线", "Constant shapes / removed curves", "一定値の形状／削除したカーブ") +
                        "  " + report.BakedConstantDrives + " / " + report.RemovedConstantDriveCurves;
            }
            if (report.MovedStateSlots + report.MovedMachineSlots > 0)
                summary.text += "\n" + T("顺序变化的状态／子状态机", "Reordered states / sub-state machines",
                    "順序が変わったステート／サブステートマシン") + "  " + report.MovedStateSlots + " / " + report.MovedMachineSlots;
            if (report.MergedRigidAccessories > 0)
                summary.text += "\n" + T("减少静态配件渲染器", "Rigid renderers removed", "削減した固定レンダラー") + "  " + report.MergedRigidAccessories;
            if (report.MergedSkinnedAccessories > 0)
                summary.text += "\n" + T("减少蒙皮配件渲染器", "Skinned renderers removed", "削減したスキンレンダラー") + "  " + report.MergedSkinnedAccessories;
            if (report.CompactedBonePalettes > 0)
                summary.text += "\n" + T("精简的骨骼表／减少槽位", "Compacted bone tables / slots removed", "整理したボーン表／削減項目") +
                    "  " + report.CompactedBonePalettes + " / " + report.RemovedBoneEntries;
            if (!string.IsNullOrEmpty(report.TextureTarget))
            {
                summary.text += "\n" + T("贴图处理", "Texture handling", "テクスチャ処理") + "  " + report.TextureTarget + " · " +
                    (report.LightweightTextures ? T("轻量", "Lightweight", "軽量") : T("标准", "Standard", "標準"));
                if (report.TextureExperimentsSkipped)
                    summary.text += "  " + T("当前平台跳过贴图实验", "Texture experiments skipped on this platform", "この環境ではテクスチャ実験をスキップ");
                if (report.PlatformRetainedTextures > 0)
                    summary.text += "\n" + T("移动端保留原引用的贴图", "Textures kept by mobile checks", "モバイル向けの確認で元の参照を保持したテクスチャ") +
                        "  " + report.PlatformRetainedTextures;
            }
            if (report.GeneratedCrunchCopies > 0)
                summary.text += "\n" + T("NDMF Crunch 贴图独立副本", "Independent NDMF Crunch copies", "NDMF Crunch テクスチャの独立コピー") +
                    ": " + report.GeneratedCrunchCopies;
            if (report.NativeTextureCopies > 0 || report.ImportedTextureCopies > 0)
                summary.text += "\n" + T("原生贴图副本／文件导入副本", "Native / file-imported texture copies", "ネイティブ・ファイル経由のテクスチャ複製") +
                    ": " + report.NativeTextureCopies + " / " + report.ImportedTextureCopies;
            if (report.BakedLayers > 0)
                summary.text += "\n" + T("已合成图层槽／不再引用的独立贴图", "Layer slots baked / distinct textures detached", "統合したレイヤースロット数／参照がなくなったテクスチャ数") +
                    ": " + report.BakedLayers + " / " + report.DetachedLayers;
            if (report.ShapeHintHits + report.Bc7RejectionHits > 0)
                summary.text += "\n" + T("缓存命中（形变／BC7）", "Cache hits (shapes / BC7)", "キャッシュヒット（シェイプ／BC7）") +
                    ": " + report.ShapeHintHits + " / " + report.Bc7RejectionHits;
            if (report.LocalIslandMaterials + report.WrappedIslandMaterials > 0)
                summary.text += "\n" + T("UV 岛材质（局部换位／整图循环移位）", "UV materials (local swap / whole wrap)", "UV マテリアル（部分交換・全体の循環移動）") +
                    ": " + report.LocalIslandMaterials + " / " + report.WrappedIslandMaterials;
            if (report.ShiftedRotationGroups > 0)
                summary.text += "\n" + T("旋转并错位（采样组／独立贴图）", "Rotated and shifted (groups / unique textures)", "回転とシフト（グループ／テクスチャ数）") +
                    ": " + report.ShiftedRotationGroups + " / " + report.ShiftedRotationTextures;
            if (report.TextureBudgetBytes > 0)
            {
                summary.text += "\n" + T("生成贴图／预算（含中间结果）", "Generated / budget (incl. intermediates)", "生成量・予算（中間出力を含む）") +
                    ": " + ((report.UvTextureBytes + report.LayerTextureBytes) / (1024d * 1024)).ToString("F1") +
                    " / " + report.TextureBudgetBytes / (1024 * 1024) + " MiB";
                summary.text += "\n" + T("旋转结果复用次数／超预算跳过组数／回退组数",
                    "Rotation reuses / over-budget groups / rotation rollbacks", "回転結果の再利用・予算超過・回転の復元") +
                    ": " + report.ReusedUvTextures + " / " + report.TextureBudgetSkips + " / " + report.UvRollbacks;
            }
            if (report.TextureGrowthLimited)
            {
                summary.text += "\n" + T("实验贴图净变化／上限", "Net texture change / limit during experiments",
                    "実験によるテクスチャ増減量・上限") + ": " + report.TextureGrowthBytes.ToString("+#,0;-#,0;0") +
                    " B / " + report.TextureGrowthLimitBytes / (1024 * 1024) + " MiB";
                summary.text += "\n" + T("跳过组数（超净增量上限／无法计量）", "Groups skipped (growth limit / unknown cost)",
                    "スキップしたグループ（純増量超過・計測不能）") + ": " + report.TextureGrowthSkips + " / " + report.TextureGrowthUnknownSkips;
            }
            if (report.TransformedUvMaterials > 0)
            {
                summary.text += "\n" + T("采样变换材质／贴图／GPU解码", "Sampling materials / textures / GPU decoded", "サンプリング変換マテリアル・テクスチャ・GPU読出し") + ": " +
                    report.TransformedUvMaterials + " / " + report.TransformedUvTextures + " / " + report.DecodedUvTextures +
                    "  (" + (report.UvTextureBytes / (1024d * 1024)).ToString("F1") + " MiB)";
                summary.text += "\n" + T("无损压缩块变换／BC7重压缩", "Lossless block transforms / BC7 re-encoded", "無損失ブロック変換・BC7再圧縮") + ": " +
                    report.LosslessCompressedUvTextures + " / " + report.RecompressedUvTextures;
            }
            summary.text += "\n" + T("已启用：顶点／骨骼表／UV／形变合并", "Enabled: vertex / palette / UV / shape merge", "有効: 頂点・ボーン表・UV・形状統合") + ": " + report.VertexPermutationEnabled + " / " + report.BonePaletteEnabled + " / " + report.UvEnabled + " / " + report.ShapeMergeEnabled;
            if (report.SubtreeOverrides != 0)
                summary.text += "\n" + T("子树配置／保守Renderer／激进Renderer／来源回退", "Subtree overrides / conservative / aggressive / provenance fallback", "サブツリー設定・保守Renderer・積極Renderer・由来不明の保持") + ": " +
                    report.SubtreeOverrides + " / " + report.ConservativeScopeRenderers + " / " + report.AggressiveScopeRenderers + " / " + report.ScopeFallbackRenderers;
            summary.style.whiteSpace = WhiteSpace.Normal; summary.style.marginTop = summary.style.marginBottom = 8; details.Add(summary);
            AddTimings(details);
            var notes = new Foldout { text = T("处理与保留说明", "Processing and preservation notes", "処理と保持の説明"), value = false };
            foreach (var note in report.Notes ?? new List<string>()) { var label = new Label(note); label.style.whiteSpace = WhiteSpace.Normal; notes.Add(label); }
            details.Add(notes);
            details.Add(new HelpBox(T("以下是保留项和原始引用，不是成功混淆列表。历史记录的源对象可能已不可定位。", "The list shows retained items and source references, not successful renames. Historical source objects may no longer resolve.", "以下は保持項目と元参照です。改名成功の一覧ではありません。履歴の元オブジェクトは特定できない場合があります。"), HelpBoxMessageType.Info));
            if (report.NameCoverageVersion != 1) coverageFilter = CoverageFilter.None;
            var search = new ToolbarSearchField
            {
                value = coverageFilter != CoverageFilter.None ? CoverageLabel(coverageFilter) :
                    selectedReason == null ? query : ReasonText(selectedReason)
            };
            search.RegisterValueChangedCallback(e =>
            {
                selectedReason = null;
                coverageFilter = CoverageFilter.None;
                query = e.newValue;
                Filter();
            });
            AddCoverage(details, search);
            var reasons = (report.AuditEntries ?? new List<AuditEntry>())
                .Where(IsRetainedName)
                .GroupBy(e => e.reason).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                .Take(3).ToArray();
            if (reasons.Length > 0)
            {
                var top = new Foldout { text = T("对象与形变保留原因（点击筛选）",
                    "Top object and shape retention reasons (click to filter)", "オブジェクトと形状の主な保持理由（クリックで絞り込み）"), value = false };
                foreach (var group in reasons)
                {
                    string label = ReasonText(group.Key);
                    top.Add(new Button(() =>
                    {
                        coverageFilter = CoverageFilter.None;
                        selectedReason = group.Key;
                        search.SetValueWithoutNotify(label);
                        Filter();
                    }) { text = label + " · " + group.Count() });
                }
                details.Add(top);
            }
            content.Add(search);
            entries = new ListView { itemsSource = filtered, fixedItemHeight = 76, selectionType = SelectionType.Single };
            entries.style.flexGrow = 1;
            entries.makeItem = () =>
            {
                var row = new VisualElement(); row.style.flexDirection = FlexDirection.Row;
                var label = new Label(); label.name = "entry"; label.style.flexGrow = 1; label.style.whiteSpace = WhiteSpace.Normal; row.Add(label);
                var locate = new Button(() => Locate(row.userData as AuditEntry)) { text = T("定位", "Locate", "表示") }; row.Add(locate); return row;
            };
            entries.bindItem = (row, i) =>
            {
                var entry = filtered[i];
                row.userData = entry;
                row.Q<Label>("entry").text = entry.category + " · " + entry.type + " · " + entry.name +
                    "\n" + entry.path + "\n" + ReasonText(entry.reason);
            };
            content.Add(entries); Filter();
        }

        private enum CoverageFilter { None, Objects, Shapes, Resources, Sources, WithoutClone }
        private CoverageFilter coverageFilter;

        private string CoverageLabel(CoverageFilter kind)
        {
            switch (kind)
            {
                case CoverageFilter.Objects: return T("对象", "Objects", "オブジェクト");
                case CoverageFilter.Shapes: return T("形态键", "BlendShapes", "ブレンドシェイプ");
                case CoverageFilter.Resources: return T("资源", "Resources", "アセット");
                case CoverageFilter.WithoutClone: return T("未匹配资源（排除名称为 (Clone) 的项）",
                    "Unmatched assets except bare (Clone)", "未一致アセット（(Clone) のみの名前を除外）");
                case CoverageFilter.Sources: return T("源资源引用", "Source asset references", "元アセット参照");
                default: return "";
            }
        }

        private static bool MatchesCoverage(AuditEntry entry, CoverageFilter kind)
        {
            if (kind == CoverageFilter.Sources) return entry.category == "source-resource-reference";
            if (string.IsNullOrEmpty(entry.name)) return false;
            switch (kind)
            {
                case CoverageFilter.Objects: return entry.category == "retained-object-name";
                case CoverageFilter.Shapes: return entry.category == "retained-shape-name";
                case CoverageFilter.WithoutClone:
                case CoverageFilter.Resources:
                    return (kind != CoverageFilter.WithoutClone || entry.name != "(Clone)") &&
                        (entry.category == "retained-resource-name" || entry.category == "source-resource-reference");
                default: return false;
            }
        }

        private void AddCoverage(VisualElement parent, ToolbarSearchField search)
        {
            if (report.NameCoverageVersion != 1) return;
            var section = new Foldout
            {
                text = T("名称混淆覆盖率", "Name coverage", "名前の難読化率"),
                value = coverageFilter != CoverageFilter.None
            };
            section.Add(new Label(T(
                "本次改名数 / 仍有名称的输出项。形态键按 Renderer 统计，资源去重。点击查看未匹配本次改名的条目。",
                "Names assigned by this build / named outputs. Shapes count per Renderer. Resources count once. Select a row to see unmatched names.",
                "今回の変更名 / 名前のある出力項目。形状は Renderer ごと、アセットは重複を除いて集計します。行を選ぶと未一致の名前を表示します。"))
                { style = { whiteSpace = WhiteSpace.Normal } });

            void Row(CoverageFilter kind, int mapped, int total)
            {
                bool countOnly = kind == CoverageFilter.Sources || kind == CoverageFilter.WithoutClone;
                int remaining = total - mapped;
                string label = CoverageLabel(kind);
                string ratio = total == 0 ? "—" : (100d * mapped / total).ToString("0.#") + "%";
                string text = countOnly ? label + "  ·  " + total :
                    label + "  " + mapped + " / " + total + "  (" + ratio + ")  ·  " +
                    T("未匹配 ", "Unmatched ", "未一致 ") + remaining;
                var row = new Button(() =>
                {
                    selectedReason = null;
                    coverageFilter = kind;
                    search.SetValueWithoutNotify(label);
                    Filter();
                }) { name = "coverage-" + kind, text = text };
                row.SetEnabled(remaining > 0);
                section.Add(row);
            }
            Row(CoverageFilter.Objects, report.MappedObjects, report.NamedObjects);
            Row(CoverageFilter.Shapes, report.MappedShapeSlots, report.NamedShapeSlots);
            Row(CoverageFilter.Resources, report.MappedResources, report.NamedResources);
            // Keep the original denominator and the full resource list. A named
            // clone such as "Shirt(Clone)" still carries useful source information.
            if (report.AuditEntries?.Any(e => e.name == "(Clone)" && MatchesCoverage(e, CoverageFilter.Resources)) == true)
                Row(CoverageFilter.WithoutClone, 0, report.AuditEntries.Count(e => MatchesCoverage(e, CoverageFilter.WithoutClone)));
            Row(CoverageFilter.Sources, 0, report.SourceResourceReferences);
            parent.Add(section);
        }

        private string ReasonText(string reason)
        {
            switch (reason)
            {
                case RetentionReason.HumanDisabled: return T("已关闭骨骼改名，保留 Humanoid 路径", reason, "ボーン改名が無効のため人型リグのパスを保持");
                case RetentionReason.SkinDisabled: return T("已关闭骨骼改名，保留蒙皮路径", reason, "ボーン改名が無効のためスキニングのパスを保持");
                case RetentionReason.RigAmbiguity: return T("骨架名称无法唯一定位，保留相关路径", reason, "リグ名が一意でないため関連パスを保持");
                case RetentionReason.ObjectDuplicate: return T("层级路径重复，保留相关子树和路径", reason, "階層パスの重複により関連するサブツリーとパスを保持");
                case RetentionReason.ReservedPath: return T("保留名称或路径分隔符", reason, "予約名またはパス区切り文字");
                case RetentionReason.StringPath: return T("序列化字符串或动画事件引用的名称或路径", reason, "シリアライズされた文字列またはイベントから参照される名前やパス");
                case RetentionReason.GenericRig: return T("Generic 或无效 Avatar 层级", reason, "Generic または無効な Avatar の階層");
                case RetentionReason.RigFallback: return T("Humanoid 预检回退，保留整个层级", reason, "人型リグの事前検証により階層全体を保持");
                case RetentionReason.HumanFallback: return T("原 Avatar 的人形骨骼路径", reason, "元の Avatar の人型ボーンパス");
                case RetentionReason.SkinFallback: return T("原 Avatar 的蒙皮骨骼路径", reason, "元の Avatar のスキニングパス");
                case RetentionReason.DescriptionFallback: return T("原 Avatar 的骨架描述路径", reason, "元の Avatar のスケルトン定義のパス");
                case RetentionReason.MmdPath: return T("MMD 对象路径", reason, "MMD オブジェクトパス");
                case RetentionReason.MmdTable: return T("保守模式保留 MMD 整表", reason, "保守モードの MMD 全形状保持");
                case RetentionReason.CharacterRange: return T("按字符范围保留（可能用于 MMD）", reason, "文字種に基づく保持（MMD の可能性）");
                case RetentionReason.AccessorySafety: return T("配件存在面部、受保护或无法确认的引用", reason, "アクセサリーに表情、保護対象または未確認の参照あり");
                case RetentionReason.MmdName: return T("MMD 兼容形变名称", reason, "MMD 互換の形状名");
                case RetentionReason.ManualShape: return T("手动保留形变", reason, "手動で保持した形状");
                case RetentionReason.ExcludedRenderer: return T("已跳过此 Renderer 的形变", reason, "形状処理から除外した Renderer");
                case RetentionReason.ManualObject: return T("手动保留的子树或祖先", reason, "手動で保持したサブツリーまたは祖先");
                case RetentionReason.Unknown: return T("保守模式遇到未知驱动", reason, "保守モードの未知の制御");
                case RetentionReason.MeshSwap: return T("动画切换网格", reason, "アニメーションによるメッシュ切替");
                case RetentionReason.IndexedWeights: return T("动画按索引驱动形变", reason, "インデックス指定の形状アニメーション");
                case RetentionReason.DuplicatePath: return T("Renderer 路径重复", reason, "Renderer パスの重複");
                case RetentionReason.Proxy: return T("SDK 代理动画绑定", reason, "SDK プロキシアニメーションの参照");
                case RetentionReason.Disabled: return T("形变改名已关闭", reason, "形状の改名が無効");
                case RetentionReason.Layout: return T("形变结构不支持或处理回退", reason, "未対応の形状または処理の中断");
                case RetentionReason.Crunch: return T("Crunch 贴图未取得通过验证的独立副本", reason, "検証済みの独立コピーがない Crunch テクスチャ");
                case RetentionReason.MobileTexture: return T("移动端贴图未取得通过验证的独立副本", reason, "モバイル向けに確認済みのテクスチャコピーがありません");
                case RetentionReason.ChangedAfterRename: return T("ABO 改名后名称再次变化", reason, "ABO による変更後に再改名");
                case "Object added after initial scan": return T("初次扫描后新增对象", reason, "初回走査後に追加されたオブジェクト");
                case "SDK/built-in identity contract": return T("SDK 或内置资源标识", reason, "SDK または組み込みアセットの識別子");
                case "Resource naming disabled": return T("资源改名已关闭", reason, "アセット改名が無効");
                case "Resource naming disabled; source data retained": return T("资源改名已关闭，保留源引用", reason, "アセット改名が無効で元参照を保持");
                case "Fixed shader identity or unsupported shader source": return T("固定或不支持的着色器", reason, "固定名または未対応のシェーダー");
                case "Renaming disabled or resource contract retained": return T("未改名或需要保留的资源", reason, "未変更または保持が必要なアセット");
                case "Unsupported, explicitly preserved or unavailable independent copy; see build notes":
                    return T("保留源引用，详见处理说明", reason, "元参照を保持。処理の説明を参照");
                case "Avatar root identity": return T("Avatar 根对象", reason, "アバターのルート");
                case "Object renaming disabled": return T("对象改名已关闭", reason, "オブジェクトの改名が無効");
                case "SDK, humanoid or fixed-path contract; see build notes":
                    return T("SDK、骨架或固定路径依赖", reason, "SDK・リグ・固定パスへの依存");
                default: return reason;
            }
        }

        private void AddTimings(VisualElement content)
        {
            if (report.Timings == null || report.Timings.Count == 0) return;
            var timings = report.Timings.Where(t => t != null && !string.IsNullOrEmpty(t.Stage) &&
                    t.Seconds >= 0 && !double.IsInfinity(t.Seconds))
                .GroupBy(t => t.Stage).Select(g => new { Stage = g.Key, Seconds = g.Sum(t => t.Seconds) })
                .OrderByDescending(t => t.Seconds).ToArray();
            if (timings.Length == 0) return;
            var foldout = new Foldout
            {
                text = T("ABO 耗时排行", "ABO processing time", "ABO 処理時間") + " · " +
                    TimingStage(timings[0].Stage) + " " + timings[0].Seconds.ToString("F1") + " s",
                value = false
            };
            foldout.Add(new Label(T("以下为 ABO 内部计时，SDK 打包和上传另计。",
                "These timings cover ABO. SDK bundling and upload are measured separately.",
                "ABO 内部の計測です。SDK のパッケージ化とアップロードは別計測です。"))
                { style = { whiteSpace = WhiteSpace.Normal } });
            foreach (var item in timings)
                foldout.Add(new Label(TimingStage(item.Stage) + "  ·  " + item.Seconds.ToString("F2") + " s"));
            content.Add(foldout);
        }

        private string TimingStage(string stage)
        {
            switch (stage)
            {
                case "analysis": return T("引用与驱动分析", "Reference and driver analysis", "参照とドライバーの解析");
                case "blendshapes": return T("BlendShape 处理", "BlendShape processing", "BlendShape 処理");
                case "source-audit": return T("源资源审计", "Source audit", "元アセット監査");
                case "sdk-source-audit": return T("SDK 阶段源资源审计", "SDK-stage source audit", "SDK 段階の元アセット監査");
                case "output-audit": return T("构建副本审计", "Build-copy audit", "ビルドコピー監査");
                case "sdk-output-audit": return T("SDK 阶段产物审计", "SDK-stage output audit", "SDK 段階の出力監査");
                case "imports": return T("资源复制与导入", "Asset copying and imports", "アセットの複製とインポート");
                case "sdk-imports": return T("SDK 阶段资源导入", "SDK-stage imports", "SDK 段階のインポート");
                case "hierarchy-plan": return T("层级规划", "Hierarchy planning", "階層の計画");
                case "asset-references": return T("资源引用改写", "Asset reference rewriting", "アセット参照の更新");
                case "sdk-asset-references": return T("SDK 阶段引用改写", "SDK-stage reference rewriting", "SDK 段階の参照更新");
                case "sdk-owned-references": return T("SDK 阶段副本引用复查", "SDK-stage copied asset references", "SDK 段階の複製アセット参照確認");
                case "sdk-metadata": return T("SDK 阶段声明与指纹", "SDK-stage notices and fingerprints", "SDK 段階の声明と識別子");
                case "sdk-save": return T("SDK 阶段保存生成资源", "SDK-stage generated asset saves", "SDK 段階の生成アセット保存");
                case "vertex-order": return T("顶点重排", "Vertex reordering", "頂点の並べ替え");
                case "bone-palettes": return T("骨骼索引重排", "Bone index reordering", "ボーンインデックスの並べ替え");
                case "uv-textures": return T("UV 与贴图处理", "UV and texture processing", "UV とテクスチャ処理");
                case "metadata": return T("声明与指纹", "Notices and fingerprints", "声明とフィンガープリント");
                default: return stage;
            }
        }

        private static bool IsRetainedName(AuditEntry entry) =>
            (entry.category == "retained-object-name" || entry.category == "retained-shape-name") &&
            !string.IsNullOrEmpty(entry.reason);

        private void Filter()
        {
            filtered.Clear();
            // A reason button represents an exact category count in any UI language.
            // Typing in the search box switches back to free text.
            if (report?.AuditEntries != null)
            {
                if (coverageFilter != CoverageFilter.None)
                    filtered.AddRange(report.AuditEntries.Where(e => MatchesCoverage(e, coverageFilter)));
                else if (selectedReason != null)
                    filtered.AddRange(report.AuditEntries.Where(e => IsRetainedName(e) && e.reason == selectedReason));
                else
                    filtered.AddRange(report.AuditEntries.Where(e => string.IsNullOrEmpty(query) ||
                        (e.category + " " + e.type + " " + e.name + " " + e.path + " " + e.reason + " " + ReasonText(e.reason))
                            .IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0));
            }
            entries?.Rebuild();
        }

        private static void Locate(AuditEntry entry)
        {
            if (entry == null) return;
            UnityEngine.Object value = null;
            if (GlobalObjectId.TryParse(entry.sourceGlobalId ?? "", out var id)) value = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
            if (value == null && !string.IsNullOrEmpty(entry.path) && (entry.path.StartsWith("Assets/", StringComparison.Ordinal) || entry.path.StartsWith("Packages/", StringComparison.Ordinal)))
                value = AssetDatabase.LoadMainAssetAtPath(entry.path);
            if (value != null) { Selection.activeObject = value; EditorGUIUtility.PingObject(value); }
        }

        private string DeliveryText(DeliveryInspection data)
        {
            if (!data.Found) return T("未发现交付水印。", "No delivery watermark found.", "納品透かしは見つかりません。");
            string Values(IEnumerable<string> names)
            {
                var values = names.Take(4).ToArray();
                return values.Length == 0 ? "—" : string.Join(" / ", values.Take(3)) + (values.Length > 3 ? " …" : "");
            }
            string status = data.Conflict ? T("交付信息冲突", "Conflicting delivery information", "納品情報が一致しません") :
                T("交付水印", "Delivery watermark", "納品透かし");
            if (data.Incomplete) status += T("（有记录不完整）", " (incomplete record)", "（不完全な記録あり）");
            return status + " · " + T("层级容器／材质", "Containers / materials", "階層グループ／マテリアル") +
                " " + data.Containers + " / " + data.Materials +
                "\n" + InspectorLocalization.Text("deliveryCreator", language) + " · " + Values(data.Creators) +
                "\n" + InspectorLocalization.Text("deliveryAccount", language) + " · " + Values(data.Accounts) +
                "\n" + T("信息可被修改，不能证明身份或泄露责任。", "Editable labels cannot prove identity or responsibility for a leak.", "情報は変更でき、本人や流出の責任を証明できません。");
        }

        private void InspectMetadata()
        {
            if (metadataTarget == null) { metadataStatus.text = T("请先选择对象。", "Select an object first.", "対象を選択してください。"); return; }
            try
            {
                var result = BuildMetadataInspection.Inspect(metadataTarget, null, false);
                if (result.CanLookup) ShowFingerprint(result.fingerprints[0], true);
                else ClearModelLookup();
                metadataStatus.text = DeliveryText(result.delivery) + "\n" + T("材质：声明／指纹／总数", "Materials: notices / fingerprints / total", "マテリアル: 声明・識別子・合計") + " " + result.noticeMaterials + " / " + result.fingerprintMaterials + " / " + result.materials +
                    "\n" + T("层级：声明／指纹", "Hierarchy: notices / fingerprints", "階層: 声明・識別子") + " " + result.hierarchyNotices + " / " + result.hierarchyFingerprints +
                    "\n" + string.Join("\n", result.fingerprints.Take(6)) + (result.fingerprints.Count > 6 ? "\n…" : "") +
                    (result.CanLookup ? "\n" + T("匹配的本地报告", "Matching local reports", "一致する記録") + " " + matchedHistoryCount :
                        result.fingerprints.Count == 0 ? "" : "\n" + T("已跳过自动匹配，请手动核对完整指纹。",
                            "Auto-match skipped. Check the full fingerprint manually.", "自動照合を省略しました。識別子を手動で確認してください。")) +
                    (result.readback.Issues == 0 ? "" : "\n" + IssueSummary(result.readback));
            }
            catch (Exception) { metadataStatus.text = T("无法检查所选对象。", "Could not inspect this object.", "選択した対象を検査できません。"); }
        }
    }
}
