// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System.Linq;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private static void CancellationFrames()
        {
            foreach (var test in new[] { "single", "frames", "three", "position", "normal", "tangent",
                "last", "short", "second-clip", "pruned-anchor", "two-groups", "object-keys", "short-object",
                "prune-off", "proportional", "manual", "unknown" })
                Run("Synchronized cancellation: " + test, () => CancellationCase(test));
        }

        private static void CancellationCase(string test)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mergeSynchronizedBlendShapes = marker.auditBuild = true;
            marker.pruneEmptyBlendShapes = test != "prune-off";
            marker.mergeProportionalBlendShapes = test == "proportional";
            if (test == "manual") marker.preserveBlendShapes = new[] { "Sleeve" };
            if (test == "unknown") root.AddComponent<UnknownShapeDriver>();

            var mesh = Mesh();
            bool multi = new[] { "frames", "three", "position", "normal", "tangent" }.Contains(test);
            var stops = multi ? new[] { 25f, 70f, 100f } : new[] { 100f };
            const float residual = 1f / 8192f;
            void Add(string name, float sign)
            {
                for (int f = 0; f < stops.Length; f++)
                {
                    var p = new Vector3[3]; var n = new Vector3[3]; var t = new Vector3[3];
                    float delta = sign * (f + 1) / 64f;
                    p[2] = Vector3.right * delta; n[2] = Vector3.up * delta; t[2] = Vector3.forward * delta;
                    if (name == "Cuff" && f == stops.Length - 1)
                    {
                        if (test == "position") p[2].x += residual;
                        if (test == "normal") n[2].y += residual;
                        if (test == "tangent") t[2].z += residual;
                    }
                    mesh.AddBlendShapeFrame(name, stops[f], p, n, t);
                }
            }
            Add("Sleeve", 1);
            Add("Cuff", test == "three" ? 1 : test == "proportional" ? -2 : -1);
            if (test == "three") Add("Lining", -2);
            if (test == "frames" || test == "pruned-anchor" || test == "two-groups")
                Add("Trim", test == "pruned-anchor" ? 0 : 1);
            if (test == "two-groups") Add("Piping", -1);
            var skin = Renderer(root, "Cloth", mesh);
            int originalCount = mesh.blendShapeCount;
            var ratios = Enumerable.Range(0, originalCount).Select(i =>
                i == 1 && test == "proportional" ? .5f : i >= 2 && test != "three" ? .75f : 1f).ToArray();
            for (int i = 0; i < originalCount; i++) skin.SetBlendShapeWeight(i, 24 * ratios[i]);
            var names = Enumerable.Range(0, originalCount).Select(mesh.GetBlendShapeName).ToArray();
            var clip = DrivenClip(names, ratios, test);
            if (test == "object-keys" || test == "short-object")
            {
                var material = Track(new Material(Shader.Find("Unlit/Color")));
                skin.sharedMaterial = material;
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Cloth", typeof(SkinnedMeshRenderer),
                    "m_Materials.Array.data[0]"), new[] { new ObjectReferenceKeyframe { time = 0, value = material },
                        new ObjectReferenceKeyframe { time = test == "short-object" ? .5f : 1, value = Track(new Material(material)) } });
            }
            else if (test != "last" && test != "frames" && test != "two-groups" && test != "pruned-anchor")
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Cloth", typeof(GameObject), "m_IsActive"),
                    AnimationCurve.Linear(0, 1, test == "short" ? .5f : 1f, 1));
            float eventTime = test == "single" ? 1f : .875f;
            AnimationUtility.SetAnimationEvents(clip, new[] { new AnimationEvent { time = eventTime, functionName = "Signal",
                intParameter = 37, stringParameter = "sleeve-marker" } });
            var controller = Controller(root, clip);
            var machine = controller.layers[0].stateMachine;
            var entry = machine.states.Single().state;
            var exit = machine.AddState("Next");
            if (test == "second-clip") exit.motion = DrivenClip(names, ratios, test, true);
            var transition = entry.AddTransition(exit);
            transition.hasExitTime = true; transition.exitTime = .875f;
            transition.hasFixedDuration = false; transition.duration = .125f;
            var before = Baked(skin);
            string original = EditorJsonUtility.ToJson(clip);
            float duration = clip.length;
            var report = Process(root);
            bool cancelled = new[] { "single", "frames", "three", "two-groups", "object-keys" }.Contains(test);
            int pairs = test == "unknown" || test == "manual" ? 0 : test == "three" || test == "two-groups" ? 2 : 1;
            int pruned = cancelled || test == "pruned-anchor" ? 1 : 0;
            int remaining = originalCount - pairs - pruned;
            Check(report.MergedShapePairs == pairs && report.PrunedEmptyShapes == pruned &&
                report.RemovedEmptyShapeCurves == pruned && report.RemovedMergedShapeCurves == pairs * (test == "second-clip" ? 2 : 1) &&
                skin.sharedMesh.blendShapeCount == remaining && report.ShapesAfter == remaining, report.Summary + " source duration=" + duration.ToString("R") + " last keys=" + string.Join(",", AnimationUtility.GetObjectReferenceCurveBindings(clip).SelectMany(b => AnimationUtility.GetObjectReferenceCurve(clip, b)).Select(k => k.time.ToString("R"))));
            Check(report.ShapeTraces.Count(t => t.action == "empty") == pruned &&
                report.ShapeTraces.Count(t => t.action == "merged") == pairs, "Wrong cancellation audit");
            Check(mesh.blendShapeCount == originalCount && EditorJsonUtility.ToJson(clip) == original, "Source changed");
            MatchFrames(before, Baked(skin), "initial " + test);

            var output = (AnimatorController)root.GetComponent<Animator>().runtimeAnimatorController;
            var states = output.layers[0].stateMachine.states;
            var first = states.Single(s => s.state.transitions.Length == 1).state;
            var link = first.transitions.Single();
            Check(link.hasExitTime && link.exitTime == .875f && !link.hasFixedDuration && link.duration == .125f &&
                link.destinationState == states.Single(s => s.state != first).state, "Normalized transition changed");
            var copied = (AnimationClip)first.motion;
            var signal = AnimationUtility.GetAnimationEvents(copied).Single();
            Check(copied != clip && copied.length == duration && signal.time == eventTime && signal.functionName == "Signal" &&
                signal.intParameter == 37 && signal.stringParameter == "sleeve-marker", "Duration or event changed " + duration.ToString("R") + " -> " + copied.length.ToString("R"));
            foreach (var motion in output.animationClips)
            {
                var live = AnimationUtility.GetCurveBindings(motion).Where(b => b.type == typeof(SkinnedMeshRenderer) &&
                    b.propertyName.StartsWith("blendShape.", System.StringComparison.Ordinal)).ToArray();
                Check(motion.length == duration && live.Length == remaining && live.All(b => b.path == skin.name &&
                    skin.sharedMesh.GetBlendShapeIndex(b.propertyName.Substring(11)) >= 0), "Lost duration or stale shape binding");
            }
            if (test == "position" || test == "normal" || test == "tangent")
            {
                var p = new Vector3[3]; var n = new Vector3[3]; var t = new Vector3[3];
                skin.sharedMesh.GetBlendShapeFrameVertices(0, 2, p, n, t);
                Check((test == "position" ? p[2].x : test == "normal" ? n[2].y : t[2].z) == residual,
                    "Lost the final vertex's residual");
            }
            if (!cancelled) return;
            var reference = Renderer(root, "Reference", mesh);
            foreach (float time in new[] { 0, .25f, .5f, .875f, 1 })
            {
                for (int i = 0; i < originalCount; i++) reference.SetBlendShapeWeight(i, (16f + 64f * time) * ratios[i]);
                copied.SampleAnimation(root, time);
                MatchFrames(Baked(reference), Baked(skin), "cancelled " + time);
            }
        }
    }
}
