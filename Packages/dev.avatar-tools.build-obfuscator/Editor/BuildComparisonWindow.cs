// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class BuildComparisonWindow : EditorWindow
    {
        private InspectorLanguage language;
        private GameObject source;
        private BuildComparison session;
        private Label status;
        private Image baseline, obfuscated, heatmap;
        private Label deltaLabel;
        private bool showHeatmap = true;
        private int thresholdIndex = 1;
        private Button run, leftTarget, rightTarget;
        private VisualElement views;
        private UnityEngine.Object[] previousSelection;
        private GameObject selectedCopy;
        private bool samplePoses = true;
        private string T(string zh, string en, string ja) => BuildReportWindow.T(language, zh, en, ja);

        public static void Open(GameObject source, InspectorLanguage language)
        {
            var window = GetWindow<BuildComparisonWindow>(); window.source = source; window.language = language;
            window.titleContent = new GUIContent("ABO · Compare"); window.minSize = new Vector2(680, 560);
            window.CreateGUI(); window.Show();
        }

        public void CreateGUI()
        {
            ClearSession();
            var root = rootVisualElement; root.Clear();
            root.style.paddingLeft = root.style.paddingRight = 8;
            root.style.paddingTop = root.style.paddingBottom = 8;
            var target = new ObjectField(T("源 Avatar 根对象", "Source avatar root", "元アバターのルート")) { objectType = typeof(GameObject), allowSceneObjects = true, value = source };
            target.RegisterValueChangedCallback(e =>
            {
                source = e.newValue as GameObject;
                status.text = "";
                ClearSession();
            });
            root.Add(target);
            root.Add(new HelpBox(T("对照两个临时副本的材质、画面、绑定与形变。不会上传或保存源场景，关闭窗口时清理副本。",
                "Compare materials, previews, bindings and BlendShapes on two temporary copies. Nothing is uploaded or saved to the source scene. Close the window to remove both copies.",
                "2 つの一時コピーでマテリアル、表示、バインド、ブレンドシェイプを比較します。アップロードや元シーンの保存は行いません。閉じるとコピーを削除します。"), HelpBoxMessageType.Info));
            var controls = new VisualElement();
            controls.style.flexDirection = FlexDirection.Row;
            controls.style.alignItems = Align.Center;
            root.Add(controls);
            var poses = new Toggle { name = "sample-poses", value = samplePoses,
                text = T("人形姿势采样（躯干、双臂、双腿）", "Sample Humanoid poses (torso, arms, legs)", "人型ポーズ検査（体幹・両腕・両脚）") };
            poses.RegisterValueChangedCallback(e => samplePoses = e.newValue);
            poses.style.flexGrow = 1;
            controls.Add(poses);
            run = new Button(() => ScheduleCheck(Run))
                { text = T("构建并检查", "Build and inspect", "ビルドして検査") };
            run.style.minWidth = 150;
            controls.Add(run);
            AddDiagnosisControls(root);
            var statusScroll = new ScrollView(); statusScroll.style.maxHeight = 112; statusScroll.style.flexShrink = 0; root.Add(statusScroll);
            status = new Label { enableRichText = false }; status.style.whiteSpace = WhiteSpace.Normal; statusScroll.Add(status);
            views = new VisualElement();
            views.style.flexShrink = 0;
            root.Add(views);
            var row = new VisualElement(); row.style.flexDirection = FlexDirection.Row; row.style.flexGrow = 1; row.style.flexBasis = 0; row.style.minHeight = 0; row.style.marginTop = 6; root.Add(row);
            previewRow = row;
            diagnosisView = new ScrollView { name = "diagnosis-results" };
            diagnosisView.style.flexGrow = 1;
            diagnosisView.style.minHeight = 0;
            diagnosisView.style.display = DisplayStyle.None;
            root.Add(diagnosisView);
            baseline = Panel(row, out leftTarget, T("未混淆构建副本", "Baseline build copy", "難読化なしのコピー"));
            obfuscated = Panel(row, out rightTarget, T("混淆构建副本", "Obfuscated build copy", "難読化したコピー"));
            var mapColumn = new VisualElement { name = "difference-column" };
            mapColumn.style.flexGrow = 1;
            mapColumn.style.flexBasis = 0;
            mapColumn.style.minWidth = mapColumn.style.minHeight = 0;
            mapColumn.style.display = DisplayStyle.None;
            mapColumn.Add(new Label(T("画面差异 · 黄 → 红", "RGB delta · yellow → red", "画面の差分 · 黄 → 赤")));
            heatmap = new Image { name = "heatmap", scaleMode = ScaleMode.ScaleToFit };
            heatmap.style.flexGrow = 1;
            heatmap.style.flexBasis = 0;
            heatmap.style.minHeight = 0;
            mapColumn.Add(heatmap);
            row.Add(mapColumn);
            root.Add(new HelpBox(T("采样通过不代表所有功能已验证。Animator 状态切换、物理、联网、外部设备和 VRChat 客户端行为仍需实际测试。", "Passing these samples does not verify all functionality. Animator transitions, physics, network, external devices and VRChat client behavior require actual testing.", "サンプルの合格は全機能の検証ではありません。Animator の遷移・物理・通信・外部機器・VRChat 内の動作は実際のテストが必要です。"), HelpBoxMessageType.Warning));
        }

        private Image Panel(VisualElement parent, out Button target, string title)
        {
            var column = new VisualElement(); column.style.flexGrow = 1; column.style.flexBasis = 0; column.style.minHeight = 0; column.style.minWidth = 0; parent.Add(column); column.Add(new Label(title));
            var image = new Image { scaleMode = ScaleMode.ScaleToFit }; image.style.flexGrow = 1; image.style.flexBasis = 0; image.style.minHeight = 0; column.Add(image);
            var button = new Button { enableRichText = false };
            button.style.display = DisplayStyle.None;
            button.style.overflow = Overflow.Hidden;
            button.style.textOverflow = TextOverflow.Ellipsis;
            button.clicked += () =>
            {
                var targetTransform = button.userData as Transform;
                if (targetTransform == null) return;
                if (selectedCopy == null || Selection.activeGameObject != selectedCopy) previousSelection = Selection.objects;
                selectedCopy = targetTransform.gameObject;
                Selection.activeGameObject = selectedCopy;
                EditorGUIUtility.PingObject(selectedCopy);
            };
            column.Add(button);
            target = button;
            return image;
        }

        private string CheckState(string value)
        {
            switch (value)
            {
                case "passed": return T("通过", "Passed", "合格");
                case "differences-found": return T("有差异", "Different", "差分あり");
                case "not-applicable": return T("无可用人形骨架", "No usable Humanoid", "人型リグなし");
                default: return T("未采样", "Not sampled", "未検査");
            }
        }

        private string SourceState(bool unchanged) =>
            unchanged ? T("未变", "Unchanged", "変更なし") : T("需核对", "Review needed", "要確認");

        private string Summary(BuildComparisonResult result)
        {
            string outcome;
            switch (result.status)
            {
                case "sample-checks-passed": outcome = T("采样检查通过", "Sample checks passed", "サンプル検査に合格"); break;
                case "source-change-detected": outcome = T("检测到源数据变化，请查看结果", "Source changes detected", "元データの変更を検出"); break;
                case "failed": outcome = T("检查未完成", "Check did not complete", "検査が完了しませんでした"); break;
                case "not-sampled": outcome = T("可用采样不足", "Insufficient samples", "サンプル不足"); break;
                default: outcome = T("检测到差异，请查看结果", "Differences detected", "差分を検出"); break;
            }
            string summary = outcome + "   ·   " + T("人形骨骼绑定", "Humanoid bindings", "人型ボーンの対応") +
                " " + CheckState(result.rigStatus) + (result.humanBonesChecked > 0 ? " (" + result.humanBonesChecked + ")" : "");
            if (!result.poseSamplingEnabled)
                summary += "\n" + T("姿势采样已关闭", "Pose sampling off", "ポーズ検査はオフです");
            else if (result.rigStatus == "passed")
                summary += "\n" + T("躯干", "Torso", "体幹") + " " + CheckState(result.torsoStatus) +
                    "   ·   " + T("双臂", "Arms", "両腕") + " " + CheckState(result.armStatus) +
                    "   ·   " + T("双腿", "Legs", "両脚") + " " + CheckState(result.legStatus) +
                    "   ·   " + T("网格采样", "Mesh samples", "メッシュ検査数") + " " + result.posedMeshSamples;
            else summary += "\n" + T("未采样人形姿势", "Humanoid poses not sampled", "人型ポーズは未検査です");
            if (result.sdkMaskPlaceholders > 0)
                summary += "\n" + T("SDK 遮罩中已关闭的示例路径", "Inactive SDK mask placeholders", "SDK マスクの無効なサンプルパス") +
                    " " + result.sdkMaskPlaceholders;
            if (result.inMemoryOnly)
                summary += "\n" + T("有未保存的资源。仅在内存中对照，未验证文件导入与保存。",
                    "Unsaved assets detected. In-memory comparison only. File import and persistence were skipped.",
                    "未保存アセットを検出したため、メモリ上でのみ比較しました。ファイルのインポートと保存は未検証です。");
            summary += "\n" + T("材质对／非空贴图槽／材质差异", "Material pairs / populated texture slots / material issues",
                "マテリアル組数・割当済みテクスチャ枠・マテリアル差分") + "   " +
                result.materialPairs + " / " + result.textureSlotsChecked + " / " + result.materialDifferences;
            return summary;
        }

        private string PoseName(string pose)
        {
            switch (pose)
            {
                case "torso": return T("躯干", "Torso", "体幹");
                case "arms": return T("双臂", "Arms", "両腕");
                case "legs": return T("双腿", "Legs", "両脚");
                default: return T("初始", "Initial", "初期");
            }
        }

        private string Category(string name)
        {
            switch (name)
            {
                case "rig": return T("人形骨骼", "Humanoid", "人型ボーン");
                case "skin": return T("蒙皮", "Skinning", "スキニング");
                case "binding": return T("动画绑定", "Bindings", "バインド");
                case "material": return T("材质", "Materials", "マテリアル");
                case "geometry": return T("网格", "Mesh", "メッシュ");
                case "shape": return T("形变", "BlendShape", "ブレンドシェイプ");
                case "source": return T("源数据", "Source", "元データ");
                case "all": return T("全部差异", "All issues", "すべての差分");
                default: return T("其他", "Other", "その他");
            }
        }

        private string Describe(ComparisonIssue issue)
        {
            if (issue == null) return "";
            if (issue.materialSlot >= 0 && !string.IsNullOrEmpty(issue.materialChange))
            {
                string what;
                switch (issue.materialChange)
                {
                    case "slot-removed": what = T("材质槽减少", "Fewer slots", "スロット減少"); break;
                    case "slot-added": what = T("材质槽增加", "More slots", "スロット増加"); break;
                    case "material-missing": what = T("材质丢失", "Missing material", "マテリアル欠落"); break;
                    case "material-added": what = T("新增材质", "Added material", "マテリアル追加"); break;
                    case "texture-missing": what = T("贴图丢失", "Missing texture", "テクスチャ欠落"); break;
                    case "texture-added": what = T("新增贴图", "Added texture", "テクスチャ追加"); break;
                    case "texture-type": what = T("贴图类型变化", "Texture type changed", "テクスチャ種別変更"); break;
                    case "queue": what = T("渲染队列变化", "Render queue changed", "描画キュー変更"); break;
                    default: what = T("Shader 变化", "Shader changed", "シェーダー変更"); break;
                }
                return T("材质槽", "Material slot", "マテリアル枠") + " [" + issue.materialSlot + "]   ·   " +
                    what + "   " + issue.materialProperty + "   ·   " + issue.before + " → " + issue.after;
            }
            if (string.IsNullOrEmpty(issue.markerMetric)) return string.IsNullOrEmpty(issue.rendererKey)
                ? issue.message : issue.message.Replace(issue.rendererKey, issue.path ?? "");
            string metric = issue.markerMetric == "position"
                ? T("最大位置差", "Peak position delta", "最大位置差") + " " + issue.positionError.ToString("G5")
                : T("最大法线差", "Peak normal delta", "最大法線差") + " " + issue.normalError.ToString("G5");
            return metric + "   ·   " + T("子网格", "Submesh", "サブメッシュ") + " " + issue.submesh +
                "   ·   " + T("对应顶点", "Vertex pair", "対応頂点") + " " +
                issue.baselineVertex + " ↔ " + issue.obfuscatedVertex;
        }

        private void RefreshHeatmap()
        {
            heatmap.image = session.Heatmap;
            heatmap.parent.style.display = showHeatmap && heatmap.image != null ? DisplayStyle.Flex : DisplayStyle.None;
            heatmap.MarkDirtyRepaint();
            if (heatmap.image == null) { deltaLabel.text = ""; return; }
            float percent = 100f * session.ChangedPixels / (session.Heatmap.width * session.Heatmap.height);
            string summary = T("差异像素", "Changed pixels", "差分ピクセル") + "  " + session.ChangedPixels +
                " (" + percent.ToString("0.###") + "%)   ·   " + T("最大通道差", "Peak RGB delta", "最大チャンネル差") +
                "  " + session.PeakDelta + "/255";
            deltaLabel.text = session.HasPreviewDetail ? summary : T("画面缺少细节，请选择单个渲染器检查。",
                "No visible detail. Inspect a renderer.", "表示に細部がありません。個別に確認してください。");
            deltaLabel.tooltip = summary;
        }

        private void ShowViews(BuildComparisonResult result)
        {
            views.Clear();
            var bar = new VisualElement();
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            views.Add(bar);
            var list = new ListView { name = "comparison-issues", fixedItemHeight = 24,
                selectionType = SelectionType.Single, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly };
            var details = new Label { name = "issue-detail", enableRichText = false };
            details.style.whiteSpace = WhiteSpace.Normal;
            details.style.maxHeight = 52;
            details.style.overflow = Overflow.Hidden;
            var selected = new List<ComparisonIssue>();
            var buttons = new Dictionary<string, Button>();
            var targets = session.PreviewTargets().ToList();
            var choices = new List<string> { T("自动（整模或选中差异）", "Auto (avatar or selected issue)", "自動（全体または選択中の差分）") };
            choices.AddRange(targets.Select((p, i) => (i + 1) + " · " + p.Value.Replace("/", " › ")));
            var picker = new PopupField<string>(choices, 0) { name = "preview-target" };
            picker.style.flexGrow = 1;
            picker.style.flexBasis = 0;
            picker.style.minWidth = 90;
            picker.tooltip = T("单独查看渲染器，包括隐藏的衣物。", "Isolate a renderer, including hidden clothing.",
                "非表示の衣装を含め、レンダラーを単独で表示します。");
            var deltaBar = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            var toggle = new Toggle { name = "show-heatmap", value = showHeatmap, text = T("热图", "Heatmap", "差分図") };
            var thresholds = new[] { 0, 3, 8, 16, 32 };
            var tolerance = new PopupField<string>(thresholds.Select(t => "RGB > " + t).ToList(), thresholdIndex)
                { name = "delta-threshold" };
            deltaLabel = new Label { name = "delta-stats" };
            deltaLabel.style.fontSize = 11;
            deltaLabel.style.flexShrink = 0;
            var hintText = T("按每个像素最大的 RGB 通道差统计。动态 Shader 可能产生差异，热图不计入检查结论。",
                "Largest RGB channel difference per pixel. Animated shaders may vary. The heatmap does not affect the check result.",
                "各画素の RGB 最大差を集計します。動的なシェーダーでも差が生じます。差分図は検査結果に影響しません。");
            toggle.tooltip = tolerance.tooltip = hintText;
            deltaBar.Add(picker);
            deltaBar.Add(toggle);
            deltaBar.Add(tolerance);
            deltaBar.Add(deltaLabel);
            string currentPose = "initial";
            void Preview(string pose, ComparisonIssue issue)
            {
                if (session == null) return;
                currentPose = pose ?? "initial";
                if (issue != null) picker.SetValueWithoutNotify(choices[0]);
                string targetKey = picker.index > 0 ? targets[picker.index - 1].Key : null;
                var a = targetKey == null ? session.LocateTransform(issue, false) : session.PreviewTransform(targetKey, false);
                var b = targetKey == null ? session.LocateTransform(issue, true) : session.PreviewTransform(targetKey, true);
                bool paired = a != null && b != null && issue?.rendererKey != null;
                foreach (var item in buttons)
                    item.Value.style.unityFontStyleAndWeight = !paired && item.Key == pose ? FontStyle.Bold : FontStyle.Normal;
                SetTarget(leftTarget, a);
                SetTarget(rightTarget, b);
                string hint = issue == null ? (result.issues.Count > 0
                    ? T("选择一条差异，查看详情和可定位的对象。", "Select an issue to inspect its details and available targets.",
                        "差分を選択すると、詳細と選択可能な対象が表示されます。") : "") : Describe(issue);
                if (issue != null && !string.IsNullOrEmpty(issue.markerMetric))
                    hint = T("橙圈", "Orange ring", "オレンジの円") + " · " + hint;
                details.text = hint;
                details.tooltip = issue == null ? "" : hint + "\n" + issue.message;
                try
                {
                    Texture2D left, right;
                    if (targetKey != null) session.RenderTarget(currentPose, targetKey, out left, out right);
                    else session.RenderPair(currentPose, issue, out left, out right);
                    RefreshHeatmap();
                    baseline.image = left;
                    obfuscated.image = right;
                    baseline.MarkDirtyRepaint();
                    obfuscated.MarkDirtyRepaint();
                }
                catch (Exception e)
                {
                    baseline.image = obfuscated.image = heatmap.image = null;
                    heatmap.parent.style.display = DisplayStyle.None;
                    deltaLabel.text = "";
                    details.text = T("预览失败", "Preview unavailable", "プレビュー不可") + " · " + e.Message;
                }
            }
            foreach (string pose in new[] { "initial", "torso", "arms", "legs" })
            {
                var button = new Button(() =>
                {
                    list.ClearSelection();
                    Preview(pose, null);
                }) { name = "pose-" + pose, text = PoseName(pose) };
                button.style.flexGrow = 1;
                button.SetEnabled(session.CanPreview(pose));
                buttons.Add(pose, button);
                bar.Add(button);
            }
            if (result.issues.Count > 0)
            {
                var categories = new List<string> { "all" };
                categories.AddRange(result.issues.Select(i => i.category).Distinct());
                var labels = categories.Select(c => Category(c) + " (" +
                    result.issues.Count(i => c == "all" || i.category == c) + ")").ToList();
                var filter = new PopupField<string>(labels, 0) { name = "issue-filter" };
                filter.style.minWidth = 155;
                bar.Add(filter);
                list.makeItem = () => new Label { enableRichText = false };
                list.bindItem = (element, index) =>
                {
                    var entry = selected[index];
                    var row = (Label)element;
                    string item = entry.materialSlot >= 0 && entry.category == "material"
                        ? "[" + entry.materialSlot + "] " + entry.materialProperty
                        : entry.shape ?? PoseName(entry.pose);
                    row.text = Category(entry.category) + "   ·   " + item + "   ·   " + (entry.path ?? entry.message);
                    row.style.unityTextAlign = TextAnchor.MiddleLeft;
                    row.style.overflow = Overflow.Hidden;
                    row.style.textOverflow = TextOverflow.Ellipsis;
                    row.tooltip = entry.message;
                };
                list.selectionChanged += items =>
                {
                    var issue = items.OfType<ComparisonIssue>().FirstOrDefault();
                    if (issue != null) Preview(issue.pose ?? "initial", issue);
                };
                void Filter(string category)
                {
                    list.ClearSelection();
                    selected.Clear();
                    selected.AddRange(result.issues.Where(i => category == "all" || i.category == category));
                    list.itemsSource = selected;
                    list.style.height = Mathf.Min(3, selected.Count) * 24 + 2;
                    list.Rebuild();
                }
                filter.RegisterValueChangedCallback(e =>
                {
                    Filter(categories[filter.index]);
                    Preview("initial", null);
                });
                views.Add(list);
                Filter("all");
            }
            views.Add(details);
            views.Add(deltaBar);
            var note = new Label(hintText);
            note.style.whiteSpace = WhiteSpace.Normal;
            note.style.fontSize = 11;
            views.Add(note);
            picker.RegisterValueChangedCallback(e =>
            {
                list.ClearSelection();
                Preview(currentPose, null);
            });
            toggle.RegisterValueChangedCallback(e =>
            {
                showHeatmap = e.newValue;
                if (baseline.image != null) RefreshHeatmap();
            });
            tolerance.RegisterValueChangedCallback(e =>
            {
                thresholdIndex = tolerance.index;
                session.SetDifferenceThreshold(thresholds[thresholdIndex]);
                if (baseline.image != null) RefreshHeatmap();
            });
            session.SetDifferenceThreshold(thresholds[thresholdIndex]);
            Preview("initial", null);
        }

        private void SetTarget(Button button, Transform node)
        {
            button.userData = node;
            button.style.display = node != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (node == null) return;
            button.text = T("定位", "Select", "選択") + " · " + node.name;
            button.tooltip = AnimationUtility.CalculateTransformPath(node, node.root);
        }

        private void ClearSession()
        {
            if (diagnosisView != null)
            {
                diagnosisView.Clear();
                diagnosisView.style.display = DisplayStyle.None;
                previewRow.style.display = DisplayStyle.Flex;
            }
            if (baseline != null) baseline.image = obfuscated.image = null;
            if (heatmap != null)
            {
                heatmap.image = null;
                heatmap.parent.style.display = DisplayStyle.None;
            }
            deltaLabel = null;
            if (leftTarget != null)
            {
                leftTarget.userData = rightTarget.userData = null;
                leftTarget.style.display = rightTarget.style.display = DisplayStyle.None;
            }
            if (selectedCopy != null && Selection.activeGameObject == selectedCopy && previousSelection != null)
                Selection.objects = previousSelection.Where(item => item != null).ToArray();
            selectedCopy = null;
            previousSelection = null;
            views?.Clear();
            session?.Dispose();
            session = null;
        }

        private void Run()
        {
            try
            {
                ClearSession();
                session = new BuildComparison();
                var result = session.Run(source, null, samplePoses);
                string outcome = Summary(result);
                status.text = outcome + "\n" + T("几何采样／最大位置差／未解析绑定", "Geometry samples / maximum position delta / unresolved bindings", "形状サンプル・最大位置差・未解決のバインド") + ": " + result.geometrySamples + " / " + result.maximumPositionError + " / " + result.missingBindings +
                    "\n" + T("形变采样数／其中合并组", "Shape samples / including merged groups", "形状サンプル数・うち統合グループ") + ": " + result.shapeSamples + " / " + result.mergedShapeSamples +
                    "\n" + T("源对象", "Source objects", "元オブジェクト") + " " + SourceState(result.sourceMemoryUnchanged) +
                    "   ·   " + T("源文件", "Source files", "元ファイル") + " " +
                    (result.sourceFilesChecked == 0 ? T("未检查", "Not checked", "未検査") :
                        SourceState(result.sourceFilesUnchanged) + " (" + result.sourceFilesChecked + ")") +
                    (string.IsNullOrEmpty(result.error) ? "" : "\n" + result.error) +
                    (result.status == "failed" ? "\n" + string.Join("\n", result.problems) : "");
                if (result.status == "failed" || result.status == "source-change-detected") ClearSession();
                else ShowViews(result);
            }
            catch (Exception e) { status.text = e.Message; ClearSession(); }
        }

        private void OnDisable() => ClearSession();
    }
}
