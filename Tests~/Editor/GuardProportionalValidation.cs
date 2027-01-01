// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Linq;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private static void ProportionalFrames()
        {
            foreach (var test in new[] { "half", "quarter", "smaller-first", "group", "multiple", "smooth", "zero-start",
                "no-rename", "missing", "wrong-site", "initial", "weighted", "nonlinear", "time", "wrap", "negative",
                "overshoot", "proxy", "mmd", "eye", "mouth", "manual", "unknown", "off", "parent-off", "mesh-swap",
                "eighth", "multiframe", "constant-zero", "tiny-difference", "mixed-thirds", "fractional", "short-frame",
                "rounded-key", "rounded-base", "rounded-in", "rounded-out", "upper-handle", "middle-key", "different-sites" })
                Run("Proportional drives: " + test, () => ProportionalCase(test));
            foreach (int factor in new[] { 3, 5, 7, 12, 31, 99, 100, 101 })
                Run("Proportional integer ratio " + factor + ":1", () => ProportionalCase("integer", factor));
            Run("Proportional comparison and source recovery", CompareProportionalFrames);
            Run("Proportional opt-in and legacy presets", () =>
            {
                var marker = Root().GetComponent<AvatarBuildObfuscator>();
                marker.mergeSynchronizedBlendShapes = marker.mergeProportionalBlendShapes = true;
                var preset = Track(ScriptableObject.CreateInstance<ObfuscationPreset>());
                preset.Capture(marker);
                marker.mergeProportionalBlendShapes = false;
                preset.Apply(marker);
                Check(marker.mergeProportionalBlendShapes, "Preset lost opt-in");
                preset.options.RemoveAll(o => o.property == "mergeProportionalBlendShapes");
                preset.Apply(marker);
                Check(marker.mergeSynchronizedBlendShapes && !marker.mergeProportionalBlendShapes,
                    "Legacy preset must not enable proportional merging");
            });
        }

        private static AnimationClip DrivenClip(string[] names, float[] ratios, string test, bool second = false)
        {
            var clip = Track(new AnimationClip { name = test == "proxy" ? "proxy_Cloth" : second ? "Second" : "First" });
            for (int i = 0; i < names.Length; i++)
            {
                if (i == 1 && test == "missing" && second) continue;
                float k = ratios[i];
                float start = test == "zero-start" || test == "constant-zero" ? 0 : 16 * k;
                float end = (second ? 56 : 80) * k;
                if (test == "wrong-site" && second && i == 1) end += 1;
                if (test == "constant-zero") end = 0;
                if (test == "tiny-difference" && i == 1) end += .0001f;
                if (test == "negative") start = -8 * k;
                var curve = AnimationCurve.Linear(0, start, test == "time" && i == 1 ? .75f : 1f, end);
                // (1f / 3f) * 3f rounds to 1 in float, but the stored pair is not proportional.
                if (test == "rounded-key") curve = AnimationCurve.EaseInOut(0, i == 0 ? 1f : 1f / 3f, 1, end);
                if (test == "multiple" || test == "middle-key")
                    curve = new AnimationCurve(new Keyframe(0, start, 0, 16 * k),
                        new Keyframe(.5f, 40 * k + (test == "middle-key" && i == 1 ? .0001f : 0), 32 * k, 48 * k),
                        new Keyframe(1, end, 8 * k, 0));
                if (test == "smooth") curve = AnimationCurve.EaseInOut(0, start, 1, end);
                if (test == "nonlinear" && i == 1) curve = AnimationCurve.EaseInOut(0, start, 1, end);
                if (test == "wrap" && i == 1) curve.postWrapMode = WrapMode.Loop;
                if (test == "weighted" || test == "overshoot" || test == "upper-handle" ||
                    test == "rounded-in" || test == "rounded-out")
                {
                    var keys = curve.keys;
                    if (test == "weighted") { keys[0].weightedMode = WeightedMode.Out; keys[0].outWeight = .4f; }
                    if (test == "overshoot") keys[0].outTangent = 700 * k;
                    if (test == "upper-handle") keys[1].inTangent = -k / 131072f;
                    if (test == "rounded-in") keys[1].inTangent = i == 0 ? 1f : 1f / 3f;
                    if (test == "rounded-out") keys[0].outTangent = i == 0 ? 1f : 1f / 3f;
                    curve.keys = keys;
                }
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Cloth", typeof(SkinnedMeshRenderer),
                    "blendShape." + names[i]), curve);
            }
            return clip;
        }

        private static void ProportionalCase(string test, int factor = 0)
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            Check(!marker.mergeProportionalBlendShapes, "Proportional merge must default off");
            marker.mergeSynchronizedBlendShapes = test != "parent-off";
            marker.mergeProportionalBlendShapes = test != "off";
            marker.freezeUnusedBlendShapes = false;
            marker.renameDynamicBlendShapes = marker.renameGameObjects = test != "no-rename";
            marker.auditBuild = true;
            var mesh = Mesh();
            var names = test == "group" || test == "mixed-thirds" ? new[] { "Fold", "Joint", "Sleeve", "Lining", "Cuff" } :
                new[] { "Sleeve", test == "eye" ? "EyeBlinkRight" : test == "mmd" ? "blink" : "Fold" };
            // Binary fractions keep the authored values, tangents and rest weights exact.
            // The 101:1 rejection also stays well within the 0–100 animation range.
            var ratios = test == "integer" ? new[] { factor / 128f, 1f / 128f } :
                test == "group" ? new[] { .25f, .5f, 1f, .25f, 1f } :
                test == "mixed-thirds" ? new[] { .375f, .5625f, 1.125f, .375f, .1875f } :
                test == "smaller-first" ? new[] { .5f, 1f } :
                test == "fractional" ? new[] { 1f, .375f } :
                test == "upper-handle" ? new[] { 1.25f, .25f } :
                test == "half" ? new[] { 1f, .5f } :
                test == "quarter" ? new[] { 1f, .25f } :
                test == "eighth" ? new[] { 1f, .125f } :
                new[] { 1.125f, .375f };
            for (int i = 0; i < names.Length; i++)
                AddFrames(mesh, names[i], i, test == "multiframe" ? new[] { 30f, 100f } :
                    new[] { test == "short-frame" ? 75f : 100f });
            var skin = Renderer(root, "Cloth", mesh);
            for (int i = 0; i < names.Length; i++)
                skin.SetBlendShapeWeight(i, test == "rounded-base" ? (i == 0 ? 1f : 1f / 3f) :
                    test == "initial" && i == 1 ? 14 : test == "zero-start" ? 0 : 24 * ratios[i]);
            if (test == "manual") marker.preserveBlendShapes = new[] { names[0] };
            if (test == "unknown") root.AddComponent<UnknownShapeDriver>();
            if (test == "mouth")
            {
                var d = root.AddComponent<VRCAvatarDescriptor>(); d.VisemeSkinnedMesh = skin; d.MouthOpenBlendShapeName = names[1];
            }
            var clip = DrivenClip(names, ratios, test);
            if (test == "mesh-swap")
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Cloth", typeof(SkinnedMeshRenderer), "m_Mesh"),
                    new[] { new ObjectReferenceKeyframe { time = 0, value = mesh } });
            var controller = Controller(root, clip);
            if (test == "multiple" || test == "missing" || test == "wrong-site")
                controller.layers[0].stateMachine.AddState("Second").motion = DrivenClip(names, ratios, test, true);
            if (test == "different-sites")
                for (int i = 0; i < names.Length; i++)
                    controller.layers[0].stateMachine.AddState("Extra" + i).motion =
                        DrivenClip(new[] { names[i] }, new[] { ratios[i] }, test, true);
            var originals = controller.animationClips.Select(c => (clip: c, json: EditorJsonUtility.ToJson(c))).ToArray();
            var before = Baked(skin);
            var report = Process(root, ProtectionMode.Aggressive);
            bool merge = factor > 0 && factor <= 100 || new[] { "half", "quarter", "eighth", "smaller-first", "group",
                "mixed-thirds", "multiple", "smooth", "zero-start", "no-rename" }.Contains(test);
            float largest = ratios.Max();
            Check(report.ProportionalMerges == (merge ? ratios.Count(r => r < largest) : 0) &&
                skin.sharedMesh.blendShapeCount == (merge ? 1 : names.Length) &&
                report.RemovedMergedShapeCurves == (merge ? (names.Length - 1) * originals.Length : 0),
                "Incorrect merge or removed curves: " + report.Summary);
            Check(originals.All(c => c.json == EditorJsonUtility.ToJson(c.clip)) && mesh.blendShapeCount == names.Length,
                "Source changed");
            MatchFrames(before, Baked(skin), "initial");
            if (!merge) return;
            var reference = Renderer(root, "Reference", mesh);
            var leader = EditorCurveBinding.FloatCurve("Cloth", typeof(SkinnedMeshRenderer),
                "blendShape." + names[Array.IndexOf(ratios, largest)]);
            foreach (var copied in root.GetComponent<Animator>().runtimeAnimatorController.animationClips)
            {
                var binding = AnimationUtility.GetCurveBindings(copied).Single();
                Check(binding.propertyName == "blendShape." + skin.sharedMesh.GetBlendShapeName(0) && binding.path == skin.name,
                    "Wrong surviving curve");
                var active = AnimationUtility.GetEditorCurve(copied, binding);
                var source = controller.animationClips.Single(c => AnimationUtility.GetEditorCurve(c, leader).Evaluate(1) == active.Evaluate(1));
                var curves = names.Select(n => AnimationUtility.GetEditorCurve(source,
                    EditorCurveBinding.FloatCurve("Cloth", typeof(SkinnedMeshRenderer), "blendShape." + n))).ToArray();
                foreach (float time in new[] { 0, .11f, .375f, .5f, .52f, .89f, 1 })
                {
                    for (int i = 0; i < names.Length; i++) reference.SetBlendShapeWeight(i, curves[i].Evaluate(time));
                    copied.SampleAnimation(root, time);
                    Check(Mathf.Abs(skin.GetBlendShapeWeight(0) - active.Evaluate(time)) < 1e-4f, "Sampling missed the binding");
                    MatchFrames(Baked(reference), Baked(skin), "animated " + time);
                }
            }
        }

        private static void CompareProportionalFrames()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mergeSynchronizedBlendShapes = marker.mergeProportionalBlendShapes = true;
            var mesh = Mesh();
            AddFrames(mesh, "Small", 0, 100); AddFrames(mesh, "Large", 1, 100);
            var r = Renderer(root, "Cloth", mesh);
            r.SetBlendShapeWeight(0, 8); r.SetBlendShapeWeight(1, 24);
            Controller(root, DrivenClip(new[] { "Small", "Large" }, new[] { .375f, 1.125f }, "smooth"));
            root.AddComponent<VRCAvatarDescriptor>();
            using (var session = new BuildComparison())
            {
                var result = session.Run(root);
                Check(result.status == "sample-checks-passed" && result.mergedShapeSamples == 1,
                    result.error + " " + string.Join(", ", result.problems));
            }
            Check(r.sharedMesh == mesh && r.GetBlendShapeWeight(0) == 8 && r.GetBlendShapeWeight(1) == 24,
                "Comparison changed the source");
        }
    }
}
