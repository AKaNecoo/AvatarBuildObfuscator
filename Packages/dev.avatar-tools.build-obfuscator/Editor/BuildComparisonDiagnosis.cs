// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Marker = AvatarTools.Obfuscation.AvatarBuildObfuscator;

namespace AvatarTools.Obfuscation.Editor
{
    public enum CompatibilitySymptom { GesturesOrOutfits, Mmd, FaceOrLipSync, MaterialsOrUv, Skinning }

    [Serializable]
    public sealed class CompatibilityDiagnosis
    {
        [Serializable]
        public sealed class Operation
        {
            public string name;
            public int count;
        }

        [Serializable]
        public sealed class Round
        {
            public BuildComparisonResult result;
            public bool trial;
            public int completedBuilds, bindings, baselineBindings, baselineMissing, relevantIssues;
            public int changedPixels = -1;
            public List<Operation> operations = new List<Operation>();
        }

        public string symptom, status, error;
        public string[] options;
        public List<Round> rounds = new List<Round>();
        public string limits = "Each round compares against its own build without ABO. Both ABO copies use repeatable names and skip audit output. The trial disables the listed options together. Counts and initial preview pixels cannot prove causation or client compatibility.";
    }

    public sealed partial class BuildComparison
    {
        private CompatibilityDiagnosis.Round diagnostic;
        private CompatibilitySymptom diagnosticSymptom;
        private string[] diagnosticOptions;
        private Func<int, bool> requestCancellation;

        // A running NDMF pass must unwind normally. Only poll between whole builds
        // and before sampling, while the normal source checks and disposal still apply.
        private bool CancelDiagnosis()
        {
            if (requestCancellation == null ||
                !requestCancellation((diagnostic.trial ? 2 : 0) + diagnostic.completedBuilds)) return false;
            Result.status = "cancelled";
            return true;
        }

        // Keep the source read-only. Neither presets, identity, consent, budgets nor
        // object selections belong in a trial. The returned list owns no live references.
        public static string[] DiagnosticOptions(Marker marker, CompatibilitySymptom symptom)
        {
            if (marker == null) throw new ArgumentNullException(nameof(marker));
            string[] keys;
            switch (symptom)
            {
                case CompatibilitySymptom.GesturesOrOutfits:
                    keys = new[] { nameof(Marker.renameParameters), nameof(Marker.renameAnimatorInternals),
                        nameof(Marker.reorderAnimator), nameof(Marker.renameGameObjects), nameof(Marker.shuffleGameObjectOrder),
                        nameof(Marker.mergeRigidAccessories), nameof(Marker.mergeSkinnedAccessories) };
                    break;
                case CompatibilitySymptom.Mmd:
                    keys = new[] { nameof(Marker.allowMmdObfuscation), nameof(Marker.renameMmdObjectNames),
                        nameof(Marker.deepAccessoryShapes) };
                    break;
                case CompatibilitySymptom.FaceOrLipSync:
                    keys = new[] { nameof(Marker.renameDynamicBlendShapes), nameof(Marker.shuffleBlendShapeOrder),
                        nameof(Marker.freezeUnusedBlendShapes), nameof(Marker.pruneEmptyBlendShapes),
                        nameof(Marker.bakeConstantDrives), nameof(Marker.mergeSynchronizedBlendShapes),
                        nameof(Marker.mergeProportionalBlendShapes), nameof(Marker.deepAccessoryShapes) };
                    break;
                case CompatibilitySymptom.MaterialsOrUv:
                    keys = new[] { nameof(Marker.bakeStaticLayers), nameof(Marker.experimentalUvTransform),
                        nameof(Marker.experimentalIslandLayout) };
                    break;
                case CompatibilitySymptom.Skinning:
                    keys = new[] { nameof(Marker.reorderBonePalette), nameof(Marker.compactBonePalette),
                        nameof(Marker.renameBones), nameof(Marker.mergeSkinnedAccessories) };
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(symptom));
            }
            using (var source = new SerializedObject(marker))
                return keys.Where(key => source.FindProperty(key).boolValue).ToArray();
        }

        private void ConfigureDiagnosticCopy(GameObject copy)
        {
            if (diagnostic == null || copy == null || copy != Obfuscated || !scene.IsValid() || copy.scene != scene)
                throw new InvalidOperationException("Expected the processed copy in the comparison scene.");
            var marker = copy.GetComponent<Marker>();
            if (marker == null || !marker.enabled || !DiagnosticOptions(marker, diagnosticSymptom).SequenceEqual(diagnosticOptions))
                throw new InvalidOperationException("Diagnostic settings changed before the comparison.");
            marker.randomizeEachBuild = false;
            marker.auditBuild = false;
            if (!diagnostic.trial) return;
            using (var clone = new SerializedObject(marker))
            {
                foreach (string key in diagnosticOptions) clone.FindProperty(key).boolValue = false;
                clone.ApplyModifiedPropertiesWithoutUndo();
            }
            if (DiagnosticOptions(marker, diagnosticSymptom).Length != 0)
                throw new InvalidOperationException("Could not apply diagnostic settings to the trial copy.");
        }

        // Capture only the relevant counters, even with audit output disabled. A
        // checked option does not mean the avatar had any eligible inputs.
        internal static void RecordDiagnosticPass(GameObject root, GuardReport report)
        {
            if (active?.diagnostic == null || root != active.Obfuscated) return;
            var operations = active.diagnostic.operations;
            void Add(string name, int count) => operations.Add(new CompatibilityDiagnosis.Operation { name = name, count = count });
            switch (active.diagnosticSymptom)
            {
                case CompatibilitySymptom.GesturesOrOutfits:
                    Add(nameof(report.RenamedParameters), report.RenamedParameters);
                    Add(nameof(report.RenamedAnimatorNames), report.RenamedAnimatorNames);
                    Add(nameof(report.MovedStateSlots), report.MovedStateSlots);
                    Add(nameof(report.MovedMachineSlots), report.MovedMachineSlots);
                    Add(nameof(report.RenamedGameObjects), report.RenamedGameObjects);
                    Add(nameof(report.ReorderedGameObjects), report.ReorderedGameObjects);
                    Add(nameof(report.MergedRigidAccessories), report.MergedRigidAccessories);
                    Add(nameof(report.MergedSkinnedAccessories), report.MergedSkinnedAccessories);
                    break;
                case CompatibilitySymptom.Mmd:
                    Add(nameof(report.PreservedMmdRenderers), report.PreservedMmdRenderers);
                    Add(nameof(report.PreservedMmdShapeNames), report.PreservedMmdShapeNames);
                    Add(nameof(report.RenamedGameObjects), report.RenamedGameObjects);
                    Add(nameof(report.DeepAccessoryRenderers), report.DeepAccessoryRenderers);
                    break;
                case CompatibilitySymptom.FaceOrLipSync:
                    Add(nameof(report.RenamedShapes), report.RenamedShapes);
                    Add(nameof(report.ShuffledShapeMeshes), report.ShuffledShapeMeshes);
                    Add(nameof(report.FrozenShapes), report.FrozenShapes);
                    Add(nameof(report.PrunedEmptyShapes), report.PrunedEmptyShapes);
                    Add(nameof(report.BakedConstantDrives), report.BakedConstantDrives);
                    Add(nameof(report.MergedShapePairs), report.MergedShapePairs);
                    Add(nameof(report.DeepAccessoryRenderers), report.DeepAccessoryRenderers);
                    break;
                case CompatibilitySymptom.MaterialsOrUv:
                    Add(nameof(report.BakedLayers), report.BakedLayers);
                    Add(nameof(report.TransformedUvMeshes), report.TransformedUvMeshes);
                    Add(nameof(report.TransformedUvTextures), report.TransformedUvTextures);
                    break;
                case CompatibilitySymptom.Skinning:
                    Add(nameof(report.ReorderedBonePalettes), report.ReorderedBonePalettes);
                    Add(nameof(report.CompactedBonePalettes), report.CompactedBonePalettes);
                    Add(nameof(report.RebuiltAvatars), report.RebuiltAvatars);
                    Add(nameof(report.MergedSkinnedAccessories), report.MergedSkinnedAccessories);
                    break;
            }
        }

        public static CompatibilityDiagnosis Diagnose(GameObject source, CompatibilitySymptom symptom, bool samplePoses = true)
            => DiagnoseWithProgress(source, symptom, samplePoses, null);

        internal static CompatibilityDiagnosis DiagnoseWithProgress(GameObject source, CompatibilitySymptom symptom,
            bool samplePoses, Func<int, bool> cancel)
        {
            ValidateSource(source);
            var report = new CompatibilityDiagnosis
            {
                symptom = symptom.ToString(), options = DiagnosticOptions(source.GetComponent<Marker>(), symptom),
                status = "no-enabled-options"
            };
            try
            {
                if (report.options.Length != 0)
                {
                    var memory = Memory(source);
                    bool dirty = source.scene.isDirty;
                    for (int i = 0; i < 2; i++)
                    {
                        var round = new CompatibilityDiagnosis.Round { trial = i == 1 };
                        // Destroy both copies, temporary assets and preview scene before the next round.
                        using (var session = new BuildComparison
                        {
                            diagnostic = round, diagnosticSymptom = symptom,
                            diagnosticOptions = report.options, requestCancellation = cancel
                        })
                        {
                            round.result = session.Run(source, null, samplePoses);
                            report.rounds.Add(round);
                            if (Usable(round))
                            {
                                round.relevantIssues = RelevantIssues(symptom, round);
                                if (symptom == CompatibilitySymptom.MaterialsOrUv) session.MeasureDiagnosticPreview();
                            }
                        }
                        if (source == null || dirty != source.scene.isDirty || memory != Memory(source) ||
                            !round.result.sourceFilesUnchanged || !round.result.sourceMemoryUnchanged)
                        {
                            report.status = "source-change-detected";
                            break;
                        }
                        if (!Usable(round))
                        {
                            report.status = round.result.status == "cancelled" ? "cancelled" : "failed";
                            break;
                        }
                        if (i == 1) report.status = Interpret(symptom, report.rounds[0], round);
                    }
                }
            }
            catch (Exception e) { report.status = "failed"; report.error = e.ToString(); }
            SaveComparison("diagnosis.json", report);
            return report;
        }

        private void MeasureDiagnosticPreview()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            try
            {
                RenderPair("initial", null, out _, out _);
                if (HasPreviewDetail) diagnostic.changedPixels = ChangedPixels;
            }
            catch (Exception) { diagnostic.changedPixels = -1; } // A visual aid only.
        }

        private static bool Usable(CompatibilityDiagnosis.Round round) => round.operations.Count != 0 &&
            round.result.sourceMemoryUnchanged && round.result.sourceFilesUnchanged &&
            round.result.status != "failed" && round.result.status != "cancelled" &&
            !round.result.issues.Any(issue => issue.category == "other");

        private static int RelevantIssues(CompatibilitySymptom symptom, CompatibilityDiagnosis.Round round)
        {
            var r = round.result;
            int unresolved = r.missingBindings - round.baselineMissing;
            switch (symptom)
            {
                case CompatibilitySymptom.GesturesOrOutfits: return unresolved;
                case CompatibilitySymptom.FaceOrLipSync:
                case CompatibilitySymptom.Mmd: return unresolved + r.issues.Count(issue => issue.category == "shape");
                case CompatibilitySymptom.MaterialsOrUv: return r.materialDifferences;
                default: return r.issues.Count(issue =>
                    issue.category == "rig" || issue.category == "skin" || issue.category == "geometry");
            }
        }

        private static string Interpret(CompatibilitySymptom symptom, CompatibilityDiagnosis.Round a, CompatibilityDiagnosis.Round b)
        {
            if (a.operations.Select(item => item.count).SequenceEqual(b.operations.Select(item => item.count))) return "no-count-change";
            var x = a.result;
            var y = b.result;
            if (x.geometrySamples == 0 || y.geometrySamples == 0 || x.status == Skipped || y.status == Skipped ||
                x.geometrySamples != y.geometrySamples || x.shapeSamples != y.shapeSamples || x.rendererPairs != y.rendererPairs ||
                x.humanBonesChecked != y.humanBonesChecked || x.mergedShapeSamples != y.mergedShapeSamples ||
                x.posedMeshSamples != y.posedMeshSamples || x.materialPairs != y.materialPairs ||
                x.textureSlotsChecked != y.textureSlotsChecked || a.bindings != b.bindings ||
                a.baselineBindings != b.baselineBindings || a.baselineMissing != 0 || b.baselineMissing != 0 ||
                (symptom == CompatibilitySymptom.GesturesOrOutfits && a.bindings == a.baselineBindings) ||
                ((symptom == CompatibilitySymptom.Mmd || symptom == CompatibilitySymptom.FaceOrLipSync) && x.shapeSamples == 0) ||
                (symptom == CompatibilitySymptom.MaterialsOrUv && x.materialPairs == 0) ||
                (symptom == CompatibilitySymptom.Skinning && x.posedMeshSamples == 0))
                return "limited-samples";
            return b.relevantIssues < a.relevantIssues ? "fewer-issues" : "no-reduction";
        }
    }
}
