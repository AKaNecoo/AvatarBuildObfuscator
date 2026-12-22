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
    public sealed class BuildComparisonWindow : EditorWindow
    {
        private InspectorLanguage language;
        private GameObject source;
        private BuildComparison session;
        private Label status;
        private Image baseline, obfuscated;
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
            root.Add(new HelpBox(T("对照两个临时副本的绑定、网格与形变。不会上传或保存源场景，关闭窗口时清理副本。",
                "Compare bindings, meshes and BlendShapes on two temporary copies. Nothing is uploaded or saved to the source scene. Close the window to remove both copies.",
                "2 つの一時コピーでバインド、メッシュ、ブレンドシェイプを比較します。アップロードや元シーンの保存は行いません。閉じるとコピーを削除します。"), HelpBoxMessageType.Info));
            var controls = new VisualElement();
            controls.style.flexDirection = FlexDirection.Row;
            controls.style.alignItems = Align.Center;
            root.Add(controls);
            var poses = new Toggle { name = "sample-poses", value = samplePoses,
                text = T("人形姿势采样（躯干、双臂、双腿）", "Sample Humanoid poses (torso, arms, legs)", "人型ポーズ検査（体幹・両腕・両脚）") };
            poses.RegisterValueChangedCallback(e => samplePoses = e.newValue);
            poses.style.flexGrow = 1;
            controls.Add(poses);
            run = new Button(() => { run.SetEnabled(false); root.schedule.Execute(Run); })
                { text = T("构建并检查", "Build and inspect", "ビルドして検査") };
            run.style.minWidth = 150;
            controls.Add(run);
            var statusScroll = new ScrollView(); statusScroll.style.maxHeight = 145; statusScroll.style.flexShrink = 0; root.Add(statusScroll);
            status = new Label { enableRichText = false }; status.style.whiteSpace = WhiteSpace.Normal; statusScroll.Add(status);
            views = new VisualElement();
            views.style.flexShrink = 0;
            root.Add(views);
            var row = new VisualElement(); row.style.flexDirection = FlexDirection.Row; row.style.flexGrow = 1; row.style.flexBasis = 0; row.style.minHeight = 0; row.style.marginTop = 6; root.Add(row);
            baseline = Panel(row, out leftTarget, T("未混淆构建副本", "Baseline build copy", "難読化なしのコピー"));
            obfuscated = Panel(row, out rightTarget, T("混淆构建副本", "Obfuscated build copy", "難読化したコピー"));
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
            if (string.IsNullOrEmpty(issue.markerMetric)) return string.IsNullOrEmpty(issue.rendererKey)
                ? issue.message : issue.message.Replace(issue.rendererKey, issue.path ?? "");
            string metric = issue.markerMetric == "position"
                ? T("最大位置差", "Peak position delta", "最大位置差") + " " + issue.positionError.ToString("G5")
                : T("最大法线差", "Peak normal delta", "最大法線差") + " " + issue.normalError.ToString("G5");
            return metric + "   ·   " + T("子网格", "Submesh", "サブメッシュ") + " " + issue.submesh +
                "   ·   " + T("对应顶点", "Vertex pair", "対応頂点") + " " +
                issue.baselineVertex + " ↔ " + issue.obfuscatedVertex;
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
            void Preview(string pose, ComparisonIssue issue)
            {
                if (session == null) return;
                var a = session.LocateTransform(issue, false);
                var b = session.LocateTransform(issue, true);
                bool paired = a != null && b != null && issue.rendererKey != null;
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
                details.tooltip = issue?.message ?? "";
                try
                {
                    session.RenderPair(pose, issue, out var left, out var right);
                    baseline.image = left;
                    obfuscated.image = right;
                    baseline.MarkDirtyRepaint();
                    obfuscated.MarkDirtyRepaint();
                }
                catch (Exception e)
                {
                    baseline.image = obfuscated.image = null;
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
                    row.text = Category(entry.category) + "   ·   " + (entry.shape ?? PoseName(entry.pose)) +
                        "   ·   " + (entry.path ?? entry.message);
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
            if (baseline != null) baseline.image = obfuscated.image = null;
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
            run.SetEnabled(false);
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
                if (result.status != "failed") ShowViews(result);
            }
            catch (Exception e) { status.text = e.Message; ClearSession(); }
            finally { run.SetEnabled(true); }
        }

        private void OnDisable() => ClearSession();
    }
}
