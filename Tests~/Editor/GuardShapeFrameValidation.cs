// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.IO;
using System.Linq;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        public static string RunShapeFrames(string output)
        {
            results = new Results();
            foreach (float weight in new[] { 0f, 5f, 25f, 27.25f, 40f, 66.75f, 70f, 87.5f, 100f })
            foreach (var mode in new[] { ProtectionMode.Conservative, ProtectionMode.Aggressive })
                Run("Static frames " + weight + " " + mode, () => FixedFrames(weight, mode));
            foreach (string test in new[] { "single", "short", "negative", "above", "zero-stop", "negative-stop", "beyond",
                "disabled", "manual", "curve", "proxy", "mouth", "eyelid", "mmd", "face", "unknown", "duplicate", "exclude" })
                Run("Frame policy: " + test, () => FramePolicy(test));
            var first = new[] { 25f, 70f, 100f };
            var second = new[] { 10f, 45f, 70f, 82f, 100f };
            var single = new[] { 100f };
            var shorter = new[] { 25f, 70f, 80f };
            void Group(string name, bool merge, params float[][] grids) =>
                Run("Frame group: " + name, () => FrameGroup(name, merge, grids));
            Group("same", true, first, first);
            Group("several", true, first, first, first);
            Group("short", true, shorter, shorter);
            Group("different", true, first, new[] { 24f, 70f, 100f });
            Group("single", true, first, single);
            Group("single-first", true, single, first);
            Group("shuffle", true, first, second);
            Group("short-mixed", false, shorter, new[] { 40f, 80f });
            Group("overdrive", false, first, second);
            Group("interleaved", true, first, second, first);
            Group("distinct-ends", false, first, shorter);
            Group("close", false, first, new[] { 25.00005f, 100f });
            Group("negative-stop", false, first, new[] { -20f, 100f });
            Group("zero-stop", false, first, new[] { 0f, 100f });
            Group("too-many", false, first, Enumerable.Range(1, 30).Select(i => 3f * i).Concat(single).ToArray());
            Group("growth", false, first, new[] { 20f, 65f, 100f }, new[] { 40f, 90f, 100f });
            Group("face-single", false, first, single);
            foreach (string test in new[] { "partial", "shift", "mmd", "face", "unknown", "viseme",
                "ambiguous", "manual", "proxy", "missing", "weights", "disabled" })
                Group(test, false, first, second);
            Run("Mixed grids exclude proportional leaders", () => FrameRatioOverlap(1f));
            Run("Mixed grids exclude proportional members", () => FrameRatioOverlap(.5f));
            ProportionalFrames();
            CancellationFrames();
            ConstantDrives();
            foreach (var mode in new[] { ProtectionMode.Conservative, ProtectionMode.Aggressive })
                foreach (bool experiments in new[] { false, true })
                    Run("Index-addressed shape isolation " + mode + " " + experiments, () => IndexShapeIsolation(mode, experiments));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void AddFrames(Mesh mesh, string name, int seed, params float[] stops)
        {
            for (int f = 0; f < stops.Length; f++)
            {
                var dv = new Vector3[3]; var dn = new Vector3[3]; var dt = new Vector3[3];
                dv[(f + seed) % 3] = new Vector3(.03f * (seed + 1), .04f * f * f, -.07f);
                dn[(f * 2 + seed) % 3] = new Vector3(.02f, f * .03f, .01f);
                dt[(f + seed + 1) % 3] = new Vector3(.012f, -.014f * (seed + 1), .004f);
                mesh.AddBlendShapeFrame(name, stops[f], dv, dn, dt);
            }
        }

        private static void MatchFrames(Mesh a, Mesh b, string label)
        {
            Check(Difference(a.vertices, b.vertices) < 1e-5f && Difference(a.normals, b.normals) < 1e-5f &&
                a.tangents.Length == b.tangents.Length && a.tangents.Zip(b.tangents, (x, y) => (x - y).magnitude)
                    .DefaultIfEmpty(0).Max() < 1e-5f, "Baked pose mismatch " + label);
        }

        private static void FixedFrames(float weight, ProtectionMode mode)
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.auditBuild = true;
            var mesh = Mesh();
            AddFrames(mesh, "Fit", 0, 25, 70, 100);
            AddFrames(mesh, "Fold", 1, 20, 100);
            AddFrames(mesh, "Action", 2, 10, 38, 100);
            var r = Renderer(root, "Cloth", mesh);
            r.SetBlendShapeWeight(0, weight); r.SetBlendShapeWeight(1, 100 - weight); r.SetBlendShapeWeight(2, 32);
            Controller(root, Clip("Cloth", "Action"));
            var before = Baked(r);
            var report = Process(root, mode);
            Check(report.FrozenShapes == 2 && report.ExtendedFrozenShapes == 2 && r.sharedMesh.blendShapeCount == 1 &&
                r.sharedMesh.GetBlendShapeFrameCount(0) == 3 && r.GetBlendShapeWeight(0) == 32, report.Summary);
            Check(mesh.blendShapeCount == 3 && mesh.vertices[0] == Vector3.zero && mesh.GetBlendShapeFrameWeight(0, 1) == 70 &&
                mesh.bounds.Equals(r.sharedMesh.bounds), "Changed source geometry or bounds");
            MatchFrames(before, Baked(r), "initial");
            var original = Renderer(root, "Reference", mesh);
            original.SetBlendShapeWeight(0, weight); original.SetBlendShapeWeight(1, 100 - weight);
            foreach (var w in new[] { 0f, 12.5f, 38f, 100f })
            {
                original.SetBlendShapeWeight(2, w); r.SetBlendShapeWeight(0, w);
                MatchFrames(Baked(original), Baked(r), "with live weights " + w);
            }
        }

        private static void FramePolicy(string test)
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            string name = test == "mmd" ? "blink" : test == "face" ? "v2/JawOpen" : "Width";
            var mesh = Mesh();
            if (test == "single") AddFrames(mesh, name, 1, 60);
            else AddFrames(mesh, name, 1, test == "zero-stop" ? 0 : test == "negative-stop" ? -20 : 25,
                test == "short" || test == "above" ? 75 : test == "beyond" ? 120 : 100);
            var r = Renderer(root, "Cloth", mesh);
            r.SetBlendShapeWeight(0, test == "negative" ? -10 : test == "above" ? 80 : 40);
            if (test == "disabled") marker.freezeUnusedBlendShapes = false;
            if (test == "manual") marker.preserveBlendShapes = new[] { name };
            if (test == "exclude") marker.excludedRenderers = new[] { r };
            if (test == "duplicate") new GameObject("Cloth").transform.SetParent(root.transform);
            if (test == "unknown") root.AddComponent<UnknownShapeDriver>();
            if (test == "curve" || test == "proxy") Controller(root, Clip("Cloth", name, test == "curve" ? "Change" : "proxy_Test"));
            if (test == "mouth" || test == "eyelid")
            {
                var d = root.AddComponent<VRCAvatarDescriptor>();
                if (test == "mouth") { d.VisemeSkinnedMesh = r; d.MouthOpenBlendShapeName = name; }
                else
                {
                    var eye = d.customEyeLookSettings;
                    eye.eyelidsSkinnedMesh = r; eye.eyelidsBlendshapes = new[] { 0, -1, -1 }; d.customEyeLookSettings = eye;
                }
            }
            var before = Baked(r);
            var report = Process(root, ProtectionMode.Aggressive);
            bool bake = test == "single" || test == "short";
            Check(report.FrozenShapes == (bake ? 1 : 0) && r.sharedMesh.blendShapeCount == (bake ? 0 : 1), report.Summary);
            MatchFrames(before, Baked(r), test);
        }

        private static void FrameGroup(string test, bool merge, float[][] grids)
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mergeSynchronizedBlendShapes = test != "disabled";
            marker.shuffleBlendShapeOrder = test == "shuffle";
            marker.freezeUnusedBlendShapes = false;
            var mesh = Mesh();
            var names = new[] { "Sleeve", test == "face" || test == "face-single" ? "EyeBlinkLeft" : "Cuff", "Trim" };
            int driven = grids.Length;
            for (int i = 0; i < driven; i++) AddFrames(mesh, names[i], i, grids[i]);
            if (test == "mmd") AddFrames(mesh, "blink", 2, 100);
            if (test == "shuffle") { AddFrames(mesh, "Cap", 1, 100); AddFrames(mesh, "Buckle", 2, 100); }
            var r = Renderer(root, "Cloth", mesh);
            for (int i = 0; i < driven; i++) r.SetBlendShapeWeight(i, test == "weights" && i == 1 ? 11 : 24);
            if (test == "unknown") root.AddComponent<UnknownShapeDriver>();
            if (test == "manual") marker.preserveBlendShapes = new[] { names[1] };
            if (test == "ambiguous") new GameObject("Cloth").transform.SetParent(root.transform);
            if (test == "viseme")
            {
                var d = root.AddComponent<VRCAvatarDescriptor>(); d.VisemeSkinnedMesh = r; d.VisemeBlendShapes = new[] { names[1] };
            }
            var clip = Track(new AnimationClip { name = test == "proxy" ? "proxy_Test" : "Drive" });
            for (int i = 0; i < driven; i++)
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Cloth", typeof(SkinnedMeshRenderer), "blendShape." + names[i]),
                    AnimationCurve.Linear(0, 0, test == "shift" && i == 1 ? .95f : 1, test == "overdrive" ? 120 : test == "partial" && i == 1 ? 49 : 50));
            var controller = Controller(root, clip);
            if (test == "missing") controller.layers[0].stateMachine.AddState("Other").motion = Clip("Cloth", names[0]);
            string sourceMesh = EditorJsonUtility.ToJson(mesh), sourceClip = EditorJsonUtility.ToJson(clip);
            var before = Baked(r); var report = Process(root, ProtectionMode.Aggressive);
            Check(sourceMesh == EditorJsonUtility.ToJson(mesh) && sourceClip == EditorJsonUtility.ToJson(clip), "Source changed");
            Check(report.MultiFrameMerges == (merge ? driven - 1 : 0) && report.MergedShapePairs == report.MultiFrameMerges &&
                r.sharedMesh.blendShapeCount == mesh.blendShapeCount - report.MultiFrameMerges && report.RemovedMergedShapeCurves == report.MultiFrameMerges,
                "Unexpected group " + report.Summary);
            MatchFrames(before, Baked(r), "initial");
            if (!merge) return;
            var copied = root.GetComponent<Animator>().runtimeAnimatorController.animationClips.Single();
            var binding = AnimationUtility.GetCurveBindings(copied).Single();
            int leader = r.sharedMesh.GetBlendShapeIndex(binding.propertyName.Substring(11));
            var knots = grids.SelectMany(g => g).Distinct().OrderBy(w => w).ToArray();
            Check(leader >= 0 && r.sharedMesh != mesh && binding.path == r.name && r.sharedMesh.GetBlendShapeFrameCount(leader) == knots.Length &&
                knots.Select((w, i) => r.sharedMesh.GetBlendShapeFrameWeight(leader, i) == w).All(x => x), "Incorrect union grid or binding");
            var original = Track(new GameObject("Reference"));
            var reference = Renderer(original, "Cloth", mesh);
            var midpoints = knots.Zip(new[] { 0f }.Concat(knots), (a, b) => (a + b) * .5f);
            foreach (float w in knots.Concat(midpoints).Concat(new[] { 0f, 17f, 32.5f, 75f, 100f }))
            {
                for (int i = 0; i < driven; i++) reference.SetBlendShapeWeight(i, w);
                r.SetBlendShapeWeight(leader, w);
                MatchFrames(Baked(reference), Baked(r), "group " + w);
            }
            foreach (float t in new[] { .1f, .58f, 1f })
            {
                clip.SampleAnimation(original, t);
                copied.SampleAnimation(root, t);
                MatchFrames(Baked(reference), Baked(r), "animated " + t);
            }
        }

        private static void IndexShapeIsolation(ProtectionMode mode, bool experiments)
        {
            var root = Root();
            var options = root.GetComponent<AvatarBuildObfuscator>();
            options.shuffleBlendShapeOrder = options.pruneEmptyBlendShapes = options.auditBuild = true;
            options.bakeConstantDrives = options.mergeSynchronizedBlendShapes = options.deepAccessoryShapes = experiments;
            options.mergeProportionalBlendShapes = options.reorderAnimator = experiments;
            var mesh = Mesh("Sleeve", "Fit", "Trim");
            var targeted = Renderer(root, "Controlled", mesh);
            var other = Renderer(root, "Other", mesh);
            targeted.SetBlendShapeWeight(1, 31);
            var clip = Track(new AnimationClip { name = "Indexed" });
            const string property = "m_BlendShapeWeights.Array.data[1]";
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Controlled",
                typeof(SkinnedMeshRenderer), property), AnimationCurve.Linear(0, 31, 1, 65));
            Controller(root, clip);
            string before = EditorJsonUtility.ToJson(clip);
            var report = Process(root, mode);
            var copy = root.GetComponent<Animator>().runtimeAnimatorController.animationClips.Single();
            var binding = AnimationUtility.GetCurveBindings(copy).Single();
            Check(binding.path == targeted.name && binding.propertyName == property &&
                AnimationUtility.GetEditorCurve(copy, binding).Evaluate(1) == 65, "Lost indexed animation");
            Check(targeted.sharedMesh.blendShapeCount == 3 && targeted.GetBlendShapeWeight(1) == 31 &&
                targeted.sharedMesh.GetBlendShapeName(1) == "Fit", "Indexed shape changed");
            Check(other.sharedMesh.blendShapeCount == 0 && report.FrozenShapes == 3, "Protection leaked to the other mesh user");
            Check(before == EditorJsonUtility.ToJson(clip) && mesh.blendShapeCount == 3, "Source changed");
        }

        private static void FrameRatioOverlap(float ratio)
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mergeSynchronizedBlendShapes = marker.mergeProportionalBlendShapes = true;
            var mesh = Mesh();
            var names = new[] { "Fold", "Large", "Small" };
            var ratios = new[] { ratio, 1f, .5f };
            AddFrames(mesh, names[0], 0, 30, 100);
            AddFrames(mesh, names[1], 1, 100);
            AddFrames(mesh, names[2], 2, 100);
            var r = Renderer(root, "Cloth", mesh);
            for (int i = 0; i < names.Length; i++) r.SetBlendShapeWeight(i, 24 * ratios[i]);
            Controller(root, DrivenClip(names, ratios, "smooth"));
            var before = Baked(r);
            var report = Process(root, ProtectionMode.Aggressive);
            Check(report.ProportionalMerges == 1 && report.MultiFrameMerges == 0 && report.MergedShapePairs == 1 &&
                report.RemovedMergedShapeCurves == 1 && r.sharedMesh.blendShapeCount == 2, report.Summary);
            MatchFrames(before, Baked(r), "proportional overlap");
        }
    }
}
