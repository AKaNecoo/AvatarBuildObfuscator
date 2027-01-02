// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Linq;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class BuildComparisonWindow
    {
        private VisualElement previewRow;
        private ScrollView diagnosisView;
        private Button diagnose;

        private void ScheduleCheck(Action action)
        {
            var current = run;
            run.SetEnabled(false);
            diagnose.SetEnabled(false);
            rootVisualElement.schedule.Execute(() =>
            {
                if (current != run) return;
                try { action(); }
                finally { run.SetEnabled(true); diagnose.SetEnabled(true); }
            });
        }

        private void AddDiagnosisControls(VisualElement root)
        {
            var symptoms = Enum.GetValues(typeof(CompatibilitySymptom)).Cast<CompatibilitySymptom>().ToArray();
            var menu = new PopupField<string>(symptoms.Select(SymptomName).ToList(), 0) { name = "diagnosis-symptom" };
            menu.style.flexGrow = 1;
            menu.style.minWidth = 0;
            var controls = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            controls.Add(new Label(T("遇到的问题", "Symptom", "症状")));
            controls.Add(menu);
            diagnose = new Button(() =>
            {
                var symptom = symptoms[menu.index];
                ScheduleCheck(() =>
                {
                    ClearSession();
                    try { ShowDiagnosis(symptom, BuildComparison.DiagnoseWithProgress(source, symptom, samplePoses, DiagnosticProgress)); }
                    catch (Exception e)
                    {
                        status.text = T("未完成排查", "Diagnosis incomplete", "切り分け未完了") + " · " + e.Message;
                    }
                });
            })
            {
                name = "diagnose-symptom",
                text = T("按症状排查（最多 4 次构建）", "Diagnose (up to 4 builds)", "原因を切り分ける（最大4回ビルド）"),
                tooltip = T("先按当前选项对照，再仅在副本关闭相关选项。不会应用到源模型。",
                    "Compare twice, disabling related options only on the trial copy. No settings are applied to the source.",
                    "2 回比較します。関連設定は試験用コピーでのみオフにし、元の設定は変更しません。")
            };
            controls.Add(diagnose);
            root.Add(controls);
        }

        private bool DiagnosticProgress(int completed)
        {
            if (Application.isBatchMode) return false;
            string label = T($"按症状排查 · 已构建 {completed}/4。当前构建结束后可停止。",
                $"Diagnosis · {completed}/4 builds complete. Cancellation takes effect between builds.",
                $"切り分け · {completed}/4 回完了。進行中のビルドが終わると停止します。");
            return UnityEditor.EditorUtility.DisplayCancelableProgressBar("Avatar Build Obfuscator", label, completed / 4f);
        }

        private string SymptomName(CompatibilitySymptom symptom)
        {
            switch (symptom)
            {
                case CompatibilitySymptom.GesturesOrOutfits: return T("手势或换装失效", "Gestures or outfit switches fail", "ジェスチャー・着替えが動かない");
                case CompatibilitySymptom.Mmd: return T("MMD 世界没有表情", "No expressions in MMD worlds", "MMD ワールドで表情が動かない");
                case CompatibilitySymptom.FaceOrLipSync: return T("表情或口型异常", "Expressions or lip sync are wrong", "表情・リップシンクの異常");
                case CompatibilitySymptom.MaterialsOrUv: return T("材质、贴图或 UV 异常", "Material, texture or UV problems", "マテリアル・テクスチャ・UV の異常");
                default: return T("蒙皮拉伸或骨骼错位", "Skin stretches or bones shift", "スキンの伸び・ボーンのずれ");
            }
        }

        private string Suggestion(CompatibilitySymptom symptom)
        {
            switch (symptom)
            {
                case CompatibilitySymptom.GesturesOrOutfits:
                    return T("检查失效开关的参数和动画路径。在测试副本中先保留该参数名或衣物子树，再逐项复测。",
                        "Check the switch parameter and animation path. On a test copy, preserve just that parameter or outfit subtree and retest each option.",
                        "切替パラメーターとアニメーションパスを確認してください。テスト用コピーで該当する名前や衣装のサブツリーだけを保持し、1 項目ずつ再確認します。");
                case CompatibilitySymptom.Mmd:
                    return T("核对世界所用的表情名和 Body 路径。在测试副本上保留对应形变和对象路径，再到原 MMD 世界复测。",
                        "Check the expression names and Body path the world expects. Preserve those shapes and paths on a test copy and retest in the same MMD world.",
                        "ワールドが使う表情名と Body のパスを確認し、テスト用コピーでその形状とパスを保持して同じ MMD ワールドで再確認してください。");
                case CompatibilitySymptom.FaceOrLipSync:
                    return T("核对 Descriptor 的口型和眼皮引用。先在测试副本上保留受影响的形变，或只排除面部 Renderer。",
                        "Check the descriptor’s visemes and eyelids. On a test copy, preserve affected shapes or exclude only the face renderer.",
                        "Descriptor の口形とまぶたの参照を確認し、テスト用コピーで該当する形状を保持するか、顔の Renderer だけを除外してください。");
                case CompatibilitySymptom.MaterialsOrUv:
                    return T("用普通对照单独查看出错的 Renderer。先让该 Renderer 跳过 UV 处理，再单独复测静态图层合成。",
                        "Isolate the renderer in the regular comparison. Skip UV processing just for it and retest static layer baking separately.",
                        "通常の比較で対象の Renderer を単独表示してください。その Renderer の UV 処理だけを除外し、静的レイヤーの統合は別に再確認します。");
                default:
                    return T("开启人形姿势采样，在测试副本上仅保留异常 Renderer 的骨骼索引表，再分别检查配件合并和骨骼改名。",
                        "Enable pose sampling. On a test copy preserve just the affected renderer’s bone palette, then check accessory merging and bone renaming separately.",
                        "ポーズ検査を有効にし、テスト用コピーで該当する Renderer のボーン表だけを保持してください。アクセサリー統合とボーン改名は別々に確認します。");
            }
        }

        private string DiagnosisOutcome(string code)
        {
            switch (code)
            {
                case "cancelled": return T("已取消排查，未给出结论。", "Diagnosis cancelled. No conclusion drawn.", "切り分けをキャンセルしました。判定は行っていません。");
                case "no-enabled-options": return T("相关选项都已关闭，未构建。", "All related options are off. No builds ran.", "関連設定はすべてオフのため、ビルドしていません。");
                case "source-change-detected": return T("源数据有变化或核对未完成，已停止。请检查源对象和文件，未自动还原。",
                    "Stopped after a source change or incomplete verification. Review the source objects and files. Nothing was automatically restored.",
                    "元データの変更または検証不足で中止しました。自動復元していないため、元オブジェクトとファイルを確認してください。");
                case "no-count-change": return T("相关处理数量没有变化，无法定位原因。", "Operation counts did not change. The cause is uncertain.", "処理件数に変化がなく、原因は特定できません。");
                case "limited-samples": return T("采样不足、范围变化或基线已有未解析绑定，无法判断。", "Insufficient or different coverage, or unresolved baseline bindings. Inconclusive.", "サンプル不足・検査範囲の変化・基準側の未解決バインドのため、判定できません。");
                case "fewer-issues": return T("相关差异减少，建议逐项复测。尚不能确定原因。", "Fewer related findings. Retest options individually to narrow the cause.", "関連する差分が減りました。原因は未確定のため、1 項目ずつ再確認してください。");
                case "no-reduction": return T("相关差异没有减少，未找到能解释症状的证据。", "No reduction in related findings. The samples do not explain the symptom.", "関連差分は減らず、症状を説明できる根拠は得られませんでした。");
                default: return T("构建或检查未完成，已停止排查。", "Stopped because a build or check did not complete.", "ビルドまたは検査が完了しなかったため中止しました。");
            }
        }

        private void ShowDiagnosis(CompatibilitySymptom symptom, CompatibilityDiagnosis report)
        {
            previewRow.style.display = DisplayStyle.None;
            diagnosisView.style.display = DisplayStyle.Flex;
            diagnosisView.scrollOffset = Vector2.zero;
            status.text = SymptomName(symptom) + " · " + DiagnosisOutcome(report.status);
            void Note(string message)
            {
                var label = new Label(message) { enableRichText = false };
                label.style.whiteSpace = WhiteSpace.Normal;
                label.style.marginBottom = 5;
                diagnosisView.Add(label);
            }

            bool cancelled = report.status == "cancelled";
            bool stopped = cancelled || report.status == "failed" || report.status == "source-change-detected";
            if (cancelled)
            {
                int completed = report.rounds.Sum(round => round.completedBuilds);
                Note(T($"已完成 {completed}/4 次构建，已清理临时副本。",
                    $"{completed}/4 builds completed. Temporary copies cleared.",
                    $"{completed}/4 回のビルドが完了し、一時コピーを削除しました。"));
            }
            if (report.options.Length != 0)
                Note(T("试验组计划关闭", "Options selected for the trial", "試験側でオフにする項目") + " · " +
                    string.Join(" / ", report.options.Select(key => InspectorLocalization.Text(key, language))));
            if (!stopped) Note(Suggestion(symptom));
            if (report.rounds.Count > 0 && !stopped)
                Note(T("两轮均与各自的无 ABO 副本比对。两轮副本都关闭每次随机化和审计输出，试验组再一起关闭所列选项。数量相同也可能涉及不同对象。未应用到源模型。",
                    "Each round has its own baseline without ABO. Both ABO copies skip randomization and audit output. The trial also disables the listed options together. Equal counts can cover different objects. No settings were applied to the source.",
                    "各回で ABO なしのコピーと比較します。両方でランダム化と監査出力をオフにし、試験側では上記項目もまとめてオフにします。同じ件数でも対象が異なる場合があります。元の設定には適用しません。"));
            if (report.rounds.Count == 2 && !stopped) DiagnosisTable(symptom, report.rounds[0], report.rounds[1]);
            if (!string.IsNullOrEmpty(report.error)) Note(report.error);
            foreach (var round in report.rounds)
            {
                var result = round.result;
                if (result.issues.Count == 0 && string.IsNullOrEmpty(result.error)) continue;
                Note((round.trial ? T("试验组", "Trial", "試験側") : T("对照组", "Control", "対照側")) +
                    " · " + (string.IsNullOrEmpty(result.error) ? string.Join("\n", result.issues.Take(3).Select(Describe)) : result.error));
            }
            Note(T("本地记录（含对象路径，分享前请检查）", "Local report (review paths before sharing)", "ローカル記録（共有前にパスを確認）") +
                " · Library/AvatarBuildObfuscator/Diagnostics/diagnosis.json");
        }

        private void DiagnosisTable(CompatibilitySymptom symptom, CompatibilityDiagnosis.Round control, CompatibilityDiagnosis.Round trial)
        {
            void Row(string label, object left, object right, bool bold = false)
            {
                var row = new VisualElement { style = { flexDirection = FlexDirection.Row } };
                void Cell(string text, int width)
                {
                    var cell = new Label(text) { enableRichText = false };
                    cell.style.flexGrow = width;
                    cell.style.flexBasis = 0;
                    cell.style.whiteSpace = WhiteSpace.Normal;
                    if (bold) cell.style.unityFontStyleAndWeight = FontStyle.Bold;
                    row.Add(cell);
                }
                Cell(label, 3);
                Cell(left.ToString(), 1);
                Cell(right.ToString(), 1);
                diagnosisView.Add(row);
            }
            var a = control.result;
            var b = trial.result;
            Row(T("构建采样", "Build samples", "ビルドの検査"), T("对照组", "Control", "対照側"), T("试验组", "Trial", "試験側"), true);
            string findings;
            switch (symptom)
            {
                case CompatibilitySymptom.GesturesOrOutfits:
                    findings = T("有 ABO 的未解析绑定", "Unresolved bindings with ABO", "ABO ありの未解決バインド");
                    break;
                case CompatibilitySymptom.MaterialsOrUv:
                    findings = T("材质差异", "Material findings", "マテリアル差分");
                    break;
                case CompatibilitySymptom.Skinning:
                    findings = T("蒙皮、骨骼和几何差异", "Skin, rig and geometry findings", "スキン・ボーン・形状差分");
                    break;
                default:
                    findings = T("有 ABO 的未解析绑定与形变差异", "Unresolved bindings with ABO and shape findings", "ABO ありの未解決バインドとシェイプ差分");
                    break;
            }
            Row(findings, control.relevantIssues, trial.relevantIssues, true);
            Row(T("全部差异数", "All findings", "全差分"), a.issues.Count, b.issues.Count);
            Row(T("无 ABO 基线 · 未解析绑定 / 检查数", "Without ABO · unresolved / checked bindings", "ABO なし・未解決 / 検査バインド数"),
                control.baselineMissing + " / " + control.baselineBindings, trial.baselineMissing + " / " + trial.baselineBindings);
            string Processed(CompatibilityDiagnosis.Round round) => (round.result.missingBindings - round.baselineMissing) +
                " / " + (round.bindings - round.baselineBindings);
            Row(T("有 ABO · 未解析绑定 / 检查数", "With ABO · unresolved / checked bindings", "ABO あり・未解決 / 検査バインド数"), Processed(control), Processed(trial));
            Row(T("几何 / 形变 / 姿势网格采样", "Geometry / shape / posed mesh samples", "形状 / シェイプ / ポーズの検査数"),
                a.geometrySamples + " / " + a.shapeSamples + " / " + a.posedMeshSamples, b.geometrySamples + " / " + b.shapeSamples + " / " + b.posedMeshSamples);
            Row(T("最大位置差", "Peak position delta", "最大位置差"), a.maximumPositionError.ToString("G4"), b.maximumPositionError.ToString("G4"));
            Row(T("材质对 / 非空贴图槽 / 材质差异", "Material pairs / populated slots / issues", "マテリアル組数 / 使用枠 / 差分"),
                a.materialPairs + " / " + a.textureSlotsChecked + " / " + a.materialDifferences, b.materialPairs + " / " + b.textureSlotsChecked + " / " + b.materialDifferences);
            if (symptom == CompatibilitySymptom.MaterialsOrUv)
                Row(T("初始画面 RGB > 3 的像素（仅参考）", "Initial RGB > 3 pixels (visual aid only)", "初期画面の RGB > 3 の画素数（参考）"),
                    control.changedPixels < 0 ? "—" : control.changedPixels.ToString(), trial.changedPixels < 0 ? "—" : trial.changedPixels.ToString());
            Row(T("源对象 / 已核对源文件数", "Source objects / files checked", "元オブジェクト / 確認ファイル数"),
                SourceState(a.sourceMemoryUnchanged) + " / " + a.sourceFilesChecked, SourceState(b.sourceMemoryUnchanged) + " / " + b.sourceFilesChecked);
            if (a.inMemoryOnly || b.inMemoryOnly)
                Row(T("构建仅在内存中进行", "In-memory build only", "メモリ内のみのビルド"), a.inMemoryOnly ? "✓" : "—", b.inMemoryOnly ? "✓" : "—");
            Row(T("实际处理数", "Operations observed", "実際の処理件数"), T("对照组", "Control", "対照側"), T("试验组", "Trial", "試験側"), true);
            foreach (var operation in control.operations)
                Row(OperationName(operation.name), operation.count, trial.operations.First(item => item.name == operation.name).count);
        }

        private string OperationName(string key)
        {
            switch (key)
            {
                case nameof(GuardReport.RenamedParameters): return T("参数改名", "Renamed parameters", "パラメーター改名");
                case nameof(GuardReport.RenamedAnimatorNames): return T("Animator 内部改名", "Renamed Animator internals", "Animator 内の改名");
                case nameof(GuardReport.MovedStateSlots): return T("状态槽移位", "Moved state slots", "移動したステート枠");
                case nameof(GuardReport.MovedMachineSlots): return T("状态机槽移位", "Moved state machine slots", "移動したステートマシン枠");
                case nameof(GuardReport.RenamedGameObjects): return T("对象改名", "Renamed objects", "オブジェクト改名");
                case nameof(GuardReport.ReorderedGameObjects): return T("对象移位", "Reordered objects", "並べ替えたオブジェクト");
                case nameof(GuardReport.MergedRigidAccessories): return T("减少的刚性配件 Renderer", "Rigid renderers removed", "削減した剛体レンダラー");
                case nameof(GuardReport.MergedSkinnedAccessories): return T("减少的蒙皮配件 Renderer", "Skinned renderers removed", "削減したスキンレンダラー");
                case nameof(GuardReport.PreservedMmdRenderers): return T("保留的 MMD Renderer", "Preserved MMD renderers", "保持した MMD レンダラー");
                case nameof(GuardReport.PreservedMmdShapeNames): return T("保留的 MMD 形变名", "Preserved MMD shape names", "保持した MMD 形状名");
                case nameof(GuardReport.DeepAccessoryRenderers): return T("深度处理的配件 Renderer", "Accessory renderers processed in depth", "追加処理したアクセサリーレンダラー");
                case nameof(GuardReport.RenamedShapes): return T("形变改名", "Renamed shapes", "形状改名");
                case nameof(GuardReport.ShuffledShapeMeshes): return T("形变重排网格", "Meshes with shuffled shapes", "形状を並べ替えたメッシュ");
                case nameof(GuardReport.FrozenShapes): return T("烘焙形变", "Baked shapes", "ベイクした形状");
                case nameof(GuardReport.PrunedEmptyShapes): return T("移除空形变", "Empty shapes removed", "削除した空の形状");
                case nameof(GuardReport.BakedConstantDrives): return T("烘焙恒定驱动", "Baked constant drives", "ベイクした一定値の駆動");
                case nameof(GuardReport.MergedShapePairs): return T("合并移除的形变", "Shapes removed by merging", "統合で削除した形状");
                case nameof(GuardReport.BakedLayers): return T("合成图层", "Baked layers", "統合したレイヤー");
                case nameof(GuardReport.TransformedUvMeshes): return T("UV 处理网格", "UV meshes transformed", "UV 処理メッシュ");
                case nameof(GuardReport.TransformedUvTextures): return T("UV 处理贴图", "UV textures transformed", "UV 処理テクスチャ");
                case nameof(GuardReport.ReorderedBonePalettes): return T("重排骨骼表", "Reordered bone palettes", "並べ替えたボーン表");
                case nameof(GuardReport.CompactedBonePalettes): return T("精简骨骼表", "Compacted bone palettes", "整理したボーン表");
                case nameof(GuardReport.RebuiltAvatars): return T("重建 Avatar", "Rebuilt Avatars", "再構築した Avatar");
                default: return key;
            }
        }
    }
}
