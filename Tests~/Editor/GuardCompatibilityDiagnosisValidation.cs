// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using VRC.SDK3.Avatars.Components;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private static void DiagnosisPlans()
        {
            var marker = Root().GetComponent<AvatarBuildObfuscator>();
            marker.randomizeEachBuild = marker.auditBuild = marker.embedDeliveryWatermark = marker.limitTextureProtection = true;
            marker.userName = "Fixture identity";
            marker.rightsHolder = "Fixture owner";
            marker.allowMmdObfuscation = marker.renameMmdObjectNames = marker.deepAccessoryShapes = true;
            marker.reorderAnimator = marker.mergeRigidAccessories = marker.mergeSkinnedAccessories = true;
            marker.bakeStaticLayers = marker.experimentalIslandLayout = marker.experimentalUvTransform = true;
            marker.bakeConstantDrives = marker.mergeSynchronizedBlendShapes = marker.mergeProportionalBlendShapes = true;
            marker.compactBonePalette = true;
            var original = EditorJsonUtility.ToJson(marker);
            void Expect(CompatibilitySymptom symptom, params string[] keys)
            {
                var actual = BuildComparison.DiagnosticOptions(marker, symptom);
                Check(actual.OrderBy(k => k).SequenceEqual(keys.OrderBy(k => k)), symptom + " / " + string.Join(",", actual));
            }
            Expect(CompatibilitySymptom.GesturesOrOutfits, "renameParameters", "renameAnimatorInternals", "renameGameObjects",
                "reorderAnimator", "mergeRigidAccessories", "mergeSkinnedAccessories");
            Expect(CompatibilitySymptom.Mmd, "allowMmdObfuscation", "renameMmdObjectNames", "deepAccessoryShapes");
            Expect(CompatibilitySymptom.FaceOrLipSync, "renameDynamicBlendShapes", "freezeUnusedBlendShapes", "bakeConstantDrives",
                "mergeSynchronizedBlendShapes", "mergeProportionalBlendShapes", "deepAccessoryShapes");
            Expect(CompatibilitySymptom.MaterialsOrUv, "bakeStaticLayers", "experimentalUvTransform", "experimentalIslandLayout");
            Expect(CompatibilitySymptom.Skinning, "renameBones", "reorderBonePalette", "compactBonePalette", "mergeSkinnedAccessories");
            Check(original == EditorJsonUtility.ToJson(marker), "Preview changed source settings.");
        }

        private static void DiagnosisDisabled()
        {
            var root = Root();
            root.AddComponent<VRCAvatarDescriptor>();
            var report = BuildComparison.Diagnose(root, CompatibilitySymptom.MaterialsOrUv);
            Check(report.status == "no-enabled-options" && report.options.Length == 0 && report.rounds.Count == 0,
                "An empty trial ran or reported a match.");
        }

        private static void DiagnosisSourceGuard()
        {
            var root = Root();
            root.AddComponent<VRCAvatarDescriptor>();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = marker.randomizeEachBuild = true;
            string original = EditorJsonUtility.ToJson(marker);
            bool guarded = false, invalid = false;
            using (var session = new BuildComparison())
            {
                try
                {
                    typeof(BuildComparison).GetMethod("ConfigureDiagnosticCopy", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(session, new object[] { root });
                }
                catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException) { guarded = true; }
            }
            try { BuildComparison.Diagnose(root, (CompatibilitySymptom)100); }
            catch (ArgumentOutOfRangeException) { invalid = true; }
            Check(guarded && invalid && original == EditorJsonUtility.ToJson(marker), "Source guard or symptom validation failed.");

            // Simulate a stale trial after the first NDMF copy has completed.
            // No fault injection hook is needed in production.
            var mesh = Mesh("blink");
            var face = Renderer(root, "Body", mesh);
            GameObject baseline, trial;
            using (var session = new BuildComparison())
            {
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                typeof(BuildComparison).GetField("diagnostic", flags).SetValue(session, new CompatibilityDiagnosis.Round { trial = true });
                typeof(BuildComparison).GetField("diagnosticSymptom", flags).SetValue(session, CompatibilitySymptom.Mmd);
                typeof(BuildComparison).GetField("diagnosticOptions", flags).SetValue(session, new[] { "allowMmdObfuscation" });
                var result = session.Run(root, null, false);
                baseline = session.Baseline;
                trial = session.Obfuscated;
                Check(baseline != null && trial != null && result.status == "failed" &&
                    result.error.Contains("Diagnostic settings changed") && result.sourceMemoryUnchanged && result.sourceFilesUnchanged,
                    "Stale options reached the trial build: " + JsonUtility.ToJson(result));
            }
            Check(baseline == null && trial == null && mesh != null && face.sharedMesh == mesh &&
                original == EditorJsonUtility.ToJson(marker), "A failed comparison left copies behind or changed its source.");
        }

        private static void DiagnosisMmd()
        {
            var root = Root();
            root.name = "ABO_Diagnosis_MmdFixture";
            root.AddComponent<VRCAvatarDescriptor>();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = marker.randomizeEachBuild = true;
            marker.allowMmdObfuscation = marker.renameMmdObjectNames = true;
            marker.freezeUnusedBlendShapes = false;
            var mesh = Mesh("blink");
            var renderer = Renderer(root, "Body", mesh);
            Controller(root, Clip("Body", "blink"));
            var before = EditorJsonUtility.ToJson(marker);
            var folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Library/AvatarBuildObfuscator/Diagnostics");
            string Latest(string directory)
            {
                var path = Path.Combine(directory, "latest.json");
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            string previous = Latest(folder), audit = Latest(BuildMetadataInspection.ReportsFolder);
            var report = BuildComparison.Diagnose(root, CompatibilitySymptom.Mmd, false);
            Check(report.rounds.Count == 2 && !report.rounds[0].trial && report.rounds[1].trial &&
                report.status == "no-reduction" && report.rounds.All(round => round.result.inMemoryOnly &&
                    !round.result.poseSamplingEnabled && round.result.sourceMemoryUnchanged &&
                    round.result.sourceFilesUnchanged && round.result.shapeSamples == 1), JsonUtility.ToJson(report));
            int Preserved(int index) => report.rounds[index].operations.Single(x => x.name == "PreservedMmdRenderers").count;
            Check(Preserved(0) == 0 && Preserved(1) == 1, "Both NDMF copies used the same MMD configuration.");
            Check(marker != null && EditorJsonUtility.ToJson(marker) == before && mesh != null && renderer.sharedMesh == mesh &&
                mesh.GetBlendShapeName(0) == "blink" && !EditorUtility.IsPersistent(mesh), "Source changed or was adopted.");
            Check(Resources.FindObjectsOfTypeAll<VRCAvatarDescriptor>().Count(d => d.gameObject.name == root.name) == 1,
                "A preview copy survived diagnosis.");
            var saved = JsonUtility.FromJson<CompatibilityDiagnosis>(File.ReadAllText(Path.Combine(folder, "diagnosis.json")));
            Check(saved.rounds.Count == 2 && saved.status == report.status && saved.options.SequenceEqual(report.options) &&
                previous == Latest(folder) && audit == Latest(BuildMetadataInspection.ReportsFolder),
                "Diagnosis was lost or replaced a regular audit/comparison.");
        }

        private static void DiagnosisSkin()
        {
            var root = ComparisonRig(out var skin);
            var original = skin.sharedMesh;
            var pose = root.GetComponentsInChildren<Transform>(true).Select(t => t.localToWorldMatrix).ToArray();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mode = ProtectionMode.Aggressive;
            marker.renameBones = false;
            var report = BuildComparison.Diagnose(root, CompatibilitySymptom.Skinning);
            Check(report.rounds.Count == 2 && report.options.SequenceEqual(new[] { "reorderBonePalette" }) &&
                report.rounds.All(r => r.result.posedMeshSamples == 3 && r.result.rigStatus == "passed") &&
                report.rounds.Select(r => r.operations.Single(op => op.name == "ReorderedBonePalettes").count)
                    .SequenceEqual(new[] { 1, 0 }), JsonUtility.ToJson(report));
            Check(marker.reorderBonePalette && ComparisonSourceUnchanged(root, skin, original, pose), "Skin trial escaped.");
        }

        private static void DiagnosisBindings()
        {
            var root = Root();
            root.AddComponent<VRCAvatarDescriptor>();
            Renderer(root, "Body", Mesh("Drive"));
            var child = new GameObject("Child");
            child.transform.SetParent(root.transform, false);
            Controller(child, Clip("Body", "Drive"));
            var report = BuildComparison.Diagnose(root, CompatibilitySymptom.GesturesOrOutfits, false);
            Check(report.rounds.Count == 2 && report.status != "fewer-issues" &&
                report.rounds.All(r => r.baselineMissing > 0 && r.baselineBindings >= r.baselineMissing &&
                    r.relevantIssues == r.result.missingBindings - r.baselineMissing), JsonUtility.ToJson(report));
        }

        private static void DiagnosisEvidence()
        {
            var method = typeof(BuildComparison).GetMethod("Interpret", BindingFlags.NonPublic | BindingFlags.Static);
            CompatibilityDiagnosis.Round Sample(int count)
            {
                var round = new CompatibilityDiagnosis.Round
                {
                    result = new BuildComparisonResult { geometrySamples = 1, materialPairs = 1 },
                    changedPixels = count
                };
                round.operations.Add(new CompatibilityDiagnosis.Operation { name = "BakedLayers", count = count });
                return round;
            }
            var a = Sample(1);
            var b = Sample(0);
            string Status() => (string)method.Invoke(null, new object[] { CompatibilitySymptom.MaterialsOrUv, a, b });
            Check(Status() == "no-reduction", "Pixels or processing counts produced a compatibility verdict.");
            a.relevantIssues = 1;
            Check(Status() == "fewer-issues", "Relevant finding reduction was lost.");
            b.result.materialPairs = 0;
            Check(Status() == "limited-samples", "Reduced coverage was treated as an improvement.");
            b.operations[0].count = 1;
            Check(Status() == "no-count-change", "Unchanged operations were attributed to a toggle.");
        }

        private static CompatibilityDiagnosis WithDiagnosticProgress(GameObject root, Func<int, bool> cancel)
        {
            var method = typeof(BuildComparison).GetMethod("DiagnoseWithProgress", BindingFlags.NonPublic | BindingFlags.Static);
            return (CompatibilityDiagnosis)method.Invoke(null, new object[] { root, CompatibilitySymptom.Mmd, false, cancel });
        }

        private static void DiagnosisCancel()
        {
            var root = Root();
            root.name = "ABO_Diagnosis_CancelFixture";
            root.AddComponent<VRCAvatarDescriptor>();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.allowMmdObfuscation = marker.renameMmdObjectNames = true;
            marker.freezeUnusedBlendShapes = false;
            var mesh = Mesh("blink");
            var renderer = Renderer(root, "Body", mesh);
            Controller(root, Clip("Body", "blink"));
            var before = EditorJsonUtility.ToJson(marker);
            var folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Library/AvatarBuildObfuscator/Diagnostics");
            string Latest(string directory)
            {
                var path = Path.Combine(directory, "latest.json");
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            string previous = Latest(folder), audit = Latest(BuildMetadataInspection.ReportsFolder);
            foreach (int stop in new[] { 0, 1, 2, 3, 4 })
            {
                var report = WithDiagnosticProgress(root, completed => completed == stop);
                Check(report.status == "cancelled" && report.rounds.Count == (stop <= 2 ? 1 : 2) &&
                    report.rounds.Sum(r => r.completedBuilds) == stop &&
                    report.rounds.Last().result.status == "cancelled" &&
                    report.rounds.All(r => r.result.sourceFilesUnchanged && r.result.sourceMemoryUnchanged),
                    JsonUtility.ToJson(report));
                var saved = JsonUtility.FromJson<CompatibilityDiagnosis>(File.ReadAllText(Path.Combine(folder, "diagnosis.json")));
                Check(saved.status == "cancelled" && saved.rounds.Sum(r => r.completedBuilds) == stop &&
                    previous == Latest(folder) && audit == Latest(BuildMetadataInspection.ReportsFolder),
                    "A cancellation overwrote the wrong report or kept an old diagnosis.");
                Check(EditorJsonUtility.ToJson(marker) == before && mesh != null && renderer.sharedMesh == mesh &&
                    !EditorUtility.IsPersistent(mesh) && Resources.FindObjectsOfTypeAll<VRCAvatarDescriptor>()
                        .Count(d => d.gameObject.name == root.name) == 1, "A cancelled iteration left a copy or changed the source.");
            }
        }

        private static void DiagnosisCancelSource()
        {
            var root = Root();
            root.AddComponent<VRCAvatarDescriptor>();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.allowMmdObfuscation = true;
            var report = WithDiagnosticProgress(root, completed =>
            {
                marker.allowMmdObfuscation = false; // Simulate an outside change to the test fixture.
                return true;
            });
            Check(report.status == "source-change-detected" && report.rounds.Count == 1 &&
                !report.rounds[0].result.sourceMemoryUnchanged && report.rounds[0].completedBuilds == 0 &&
                !marker.allowMmdObfuscation, "Cancellation hid or reverted an external change.");
        }

        private static void DiagnosisPanel()
        {
            var window = Track(ScriptableObject.CreateInstance<BuildComparisonWindow>());
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var report = new CompatibilityDiagnosis
            {
                status = "no-enabled-options", options = Array.Empty<string>()
            };
            var titles = new System.Collections.Generic.HashSet<string>();
            foreach (InspectorLanguage language in Enum.GetValues(typeof(InspectorLanguage)))
            {
                typeof(BuildComparisonWindow).GetField("language", flags).SetValue(window, language);
                window.CreateGUI();
                var menu = window.rootVisualElement.Q<PopupField<string>>("diagnosis-symptom");
                var button = window.rootVisualElement.Q<Button>("diagnose-symptom");
                Check(menu != null && button != null && menu.choices.Distinct().Count() == 5 && titles.Add(button.text),
                    "Missing symptom picker or localized action.");
                typeof(BuildComparisonWindow).GetMethod("ShowDiagnosis", flags)
                    .Invoke(window, new object[] { CompatibilitySymptom.Mmd, report });
                var status = (Label)typeof(BuildComparisonWindow).GetField("status", flags).GetValue(window);
                var panel = window.rootVisualElement.Q<ScrollView>("diagnosis-results");
                Check(status.text.Contains("MMD") && !status.enableRichText && panel.contentContainer.childCount >= 2,
                    "Missing localized diagnosis or next step.");
                var cancelled = new CompatibilityDiagnosis { status = "cancelled", options = Array.Empty<string>() };
                cancelled.rounds.Add(new CompatibilityDiagnosis.Round { completedBuilds = 1, result = new BuildComparisonResult() });
                typeof(BuildComparisonWindow).GetMethod("ShowDiagnosis", flags)
                    .Invoke(window, new object[] { CompatibilitySymptom.Mmd, cancelled });
                Check(panel.Query<Label>().ToList().Any(x => x.text.Contains("1/4")), "Missing cancellation progress.");
            }
        }
    }
}
