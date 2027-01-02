// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Linq;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private static void ConstantDrives()
        {
            foreach (var test in new[] { "alone", "zero", "one-key", "multi-frame", "multiple", "rename", "other-timing",
                "fx", "off", "default", "tiny", "other-site", "tangents", "weighted", "shorter", "only-curve",
                "two-constants", "pruned-timing", "negative", "manual", "excluded", "duplicate", "unknown",
                "mesh-swap", "mmd", "tracking", "protocol", "mouth", "eyelid", "proxy", "additive", "mask",
                "sdk-additive", "sdk-mask", "synced", "override", "tree", "shared-tree", "additive-reference" })
                Run("Constant drive: " + test, () => ConstantDriveCase(test));
            Run("Constant drive: shared controller with different defaults", SharedConstantDrive);
            Run("Constant drive: synchronized leader retains partner deltas", ConstantDriveGroup);
        }

        private static EditorCurveBinding DriveBinding(string name) =>
            EditorCurveBinding.FloatCurve("Cloth", typeof(SkinnedMeshRenderer), "blendShape." + name);

        private static AnimationClip ConstantClip(string test, float weight, string other, string name)
        {
            var clip = Track(new AnimationClip { name = name });
            var curve = AnimationCurve.Linear(0, weight, 1, test == "tiny" ? weight + .0001f : weight);
            if (test == "one-key") curve = new AnimationCurve(new Keyframe(0, weight));
            if (test == "tangents" || test == "weighted")
            {
                var keys = curve.keys;
                if (test == "tangents") keys[0].outTangent = 40;
                else { keys[0].weightedMode = WeightedMode.Out; keys[0].outWeight = .45f; }
                curve.keys = keys;
            }
            AnimationUtility.SetEditorCurve(clip, DriveBinding("Fit"), curve);
            if (test == "other-timing")
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Cloth", typeof(GameObject), "m_IsActive"),
                    AnimationCurve.Constant(0, 1, 1));
            else if (test != "only-curve")
                AnimationUtility.SetEditorCurve(clip, DriveBinding(other), test == "two-constants"
                    ? AnimationCurve.Linear(0, 22, 1, 22) : AnimationCurve.Linear(0, 0, test == "shorter" ? .5f : 1, 80));
            return clip;
        }

        private static void ConstantDriveCase(string test)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            Check(!marker.bakeConstantDrives, "Expected opt-in only");
            marker.bakeConstantDrives = test != "off";
            marker.freezeUnusedBlendShapes = false;
            marker.renameGameObjects = marker.renameDynamicBlendShapes = marker.renameAssets = test == "rename";
            marker.pruneEmptyBlendShapes = test == "pruned-timing";
            marker.auditBuild = true;
            string other = test == "mmd" ? "blink" : test == "tracking" ? "v2/JawOpen" :
                test == "protocol" ? "Drive/FT/JawOpen" : "Flex";
            var mesh = Mesh();
            AddFrames(mesh, "Fit", 0, test == "multi-frame" ? new[] { 25f, 70f, 100f } : new[] { 100f });
            if (test == "pruned-timing") mesh.AddBlendShapeFrame(other, 100, new Vector3[3], new Vector3[3], new Vector3[3]);
            else AddFrames(mesh, other, 1, 100);
            var skin = Renderer(root, "Cloth", mesh);
            float weight = test == "zero" ? 0 : test == "negative" ? -5 : 35;
            skin.SetBlendShapeWeight(0, weight); skin.SetBlendShapeWeight(1, 22);
            var clip = ConstantClip(test, test == "default" ? weight + 1 : weight, other,
                test == "proxy" ? "proxy_Cloth" : "First");
            if (test == "mmd") marker.allowMmdObfuscation = true;
            if (test == "manual") marker.preserveBlendShapes = new[] { "Fit" };
            if (test == "excluded") marker.excludedRenderers = new[] { skin };
            if (test == "duplicate") new GameObject("Cloth").transform.SetParent(root.transform);
            if (test == "unknown") root.AddComponent<UnknownShapeDriver>();
            if (test == "mesh-swap")
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Cloth", typeof(SkinnedMeshRenderer), "m_Mesh"),
                    new[] { new ObjectReferenceKeyframe { time = 0, value = mesh } });
            if (test == "mouth" || test == "eyelid")
            {
                var d = root.AddComponent<VRCAvatarDescriptor>();
                if (test == "mouth") { d.VisemeSkinnedMesh = skin; d.MouthOpenBlendShapeName = other; }
                else
                {
                    var eye = d.customEyeLookSettings;
                    eye.eyelidsSkinnedMesh = skin; eye.eyelidsBlendshapes = new[] { 1, -1, -1 }; d.customEyeLookSettings = eye;
                }
            }
            if (test == "rename")
            {
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = true;
                AnimationUtility.SetAnimationClipSettings(clip, settings);
                AnimationUtility.SetAnimationEvents(clip, new[] { new AnimationEvent { time = .875f,
                    functionName = "OnTail", stringParameter = "keep", messageOptions = SendMessageOptions.DontRequireReceiver } });
            }
            var controller = Controller(root, clip);
            SetConstantDriveContext(root, controller, clip, test, weight);
            foreach (var b in AnimationUtility.GetCurveBindings(clip)) AnimationUtility.GetEditorCurve(clip, b);
            var original = EditorJsonUtility.ToJson(clip);
            var initial = Baked(skin);
            var report = Process(root, test == "alone" ? ProtectionMode.Conservative : ProtectionMode.Aggressive);
            bool bake = new[] { "alone", "zero", "one-key", "multi-frame", "multiple", "rename", "other-timing", "fx" }.Contains(test);
            Check(report.BakedConstantDrives == (bake ? 1 : 0) && report.FrozenShapes == report.BakedConstantDrives &&
                report.RemovedConstantDriveCurves == (bake ? test == "multiple" ? 2 : 1 : 0) &&
                report.RemovedMergedShapeCurves == 0 && report.RemovedEmptyShapeCurves == (test == "pruned-timing" ? 1 : 0) &&
                skin.sharedMesh.blendShapeCount == (bake || test == "pruned-timing" ? 1 : 2), report.Summary);
            Check(original == EditorJsonUtility.ToJson(clip) && mesh.blendShapeCount == 2 && mesh.vertices[0] == Vector3.zero,
                "Source mesh or animation changed");
            MatchFrames(initial, Baked(skin), test + " initial");
            var output = root.GetComponent<Animator>().runtimeAnimatorController.animationClips.Distinct().ToArray();
            Check(output.Length > 0 && output.All(c => c.length == clip.length &&
                AnimationUtility.GetCurveBindings(c).Any(b => b.propertyName == "blendShape.Fit") != bake),
                "Unexpected duration or constant binding");
            if (!bake) return;
            Check(report.ShapeTraces.Single(t => t.name == "Fit").action == (weight == 0 ? "removed" : "baked") &&
                skin.GetBlendShapeWeight(0) == 22 && mesh.bounds.Equals(skin.sharedMesh.bounds), "Trace, remaining weight or bounds changed");
            var reference = Renderer(root, "Reference", mesh);
            reference.SetBlendShapeWeight(0, weight);
            foreach (var copy in output)
            {
                var binding = AnimationUtility.GetCurveBindings(copy).Single();
                Check(copy != clip && binding.path == skin.name, "Source clip reused or wrong path");
                if (test == "other-timing") { Check(binding.propertyName == "m_IsActive", "Non-shape timing changed"); continue; }
                Check(binding.propertyName == "blendShape." + skin.sharedMesh.GetBlendShapeName(0), "Live shape binding was lost");
                if (test == "rename")
                {
                    var evt = AnimationUtility.GetAnimationEvents(copy).Single();
                    Check(evt.time == .875f && evt.functionName == "OnTail" && evt.stringParameter == "keep" &&
                        AnimationUtility.GetAnimationClipSettings(copy).loopTime, "Event or looping changed");
                }
                foreach (float time in new[] { 0, .125f, .5f, .875f })
                {
                    reference.SetBlendShapeWeight(1, AnimationUtility.GetEditorCurve(clip, DriveBinding(other)).Evaluate(time));
                    copy.SampleAnimation(root, time);
                    MatchFrames(Baked(reference), Baked(skin), test + " animated " + time);
                }
            }
        }

        private static void SetConstantDriveContext(GameObject root, AnimatorController controller, AnimationClip clip, string test, float weight)
        {
            var machine = controller.layers[0].stateMachine;
            if (test == "multiple" || test == "other-site")
                machine.AddState("Other").motion = ConstantClip(test, test == "multiple" ? weight : weight + 1, "Flex", "Second");
            if (test == "fx" || test == "sdk-additive" || test == "sdk-mask")
            {
                var d = root.AddComponent<VRCAvatarDescriptor>();
                d.baseAnimationLayers = new[] { new VRCAvatarDescriptor.CustomAnimLayer
                {
                    type = test == "sdk-additive" ? VRCAvatarDescriptor.AnimLayerType.Additive : VRCAvatarDescriptor.AnimLayerType.FX,
                    animatorController = controller, isDefault = false, mask = test == "sdk-mask" ? Track(new AvatarMask()) : null
                } };
            }
            if (test == "mask" || test == "additive" || test == "synced")
            {
                controller.AddLayer("Shared");
                var layers = controller.layers;
                if (test == "synced") layers[1].syncedLayerIndex = 0;
                else
                {
                    layers[1].stateMachine.AddState("Shared").motion = clip;
                    if (test == "mask") layers[1].avatarMask = Track(new AvatarMask());
                    else layers[1].blendingMode = AnimatorLayerBlendingMode.Additive;
                }
                controller.layers = layers;
            }
            if (test == "override")
            {
                var overrides = Track(new AnimatorOverrideController(controller));
                overrides[clip.name] = ConstantClip(test, weight, "Flex", "Replacement");
                root.GetComponent<Animator>().runtimeAnimatorController = overrides;
            }
            if (test == "tree" || test == "shared-tree")
            {
                var tree = Track(new BlendTree { name = "Blend", blendParameter = "Weight" });
                controller.AddParameter("Weight", AnimatorControllerParameterType.Float);
                tree.AddChild(clip, 0);
                (test == "tree" ? machine.states[0].state : machine.AddState("Shared")).motion = tree;
            }
            if (test == "additive-reference")
            {
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.hasAdditiveReferencePose = true;
                settings.additiveReferencePoseClip = ConstantClip(test, weight, "Flex", "Reference");
                AnimationUtility.SetAnimationClipSettings(clip, settings);
            }
        }

        private static void SharedConstantDrive()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.bakeConstantDrives = true;
            marker.freezeUnusedBlendShapes = marker.renameGameObjects = marker.renameDynamicBlendShapes = false;
            var a = new GameObject("First"); a.transform.SetParent(root.transform);
            var b = new GameObject("Second"); b.transform.SetParent(root.transform);
            var mesh = Mesh("Fit", "Flex");
            var first = Renderer(a, "Cloth", mesh); first.SetBlendShapeWeight(0, 35);
            var second = Renderer(b, "Cloth", mesh); second.SetBlendShapeWeight(0, 36);
            var clip = ConstantClip("", 35, "Flex", "Shared");
            b.AddComponent<Animator>().runtimeAnimatorController = Controller(a, clip);
            var report = Process(root);
            var firstCopy = a.GetComponent<Animator>().runtimeAnimatorController.animationClips.Single();
            var secondCopy = b.GetComponent<Animator>().runtimeAnimatorController.animationClips.Single();
            Check(report.BakedConstantDrives == 1 && report.RemovedConstantDriveCurves == 1 &&
                first.sharedMesh.blendShapeCount == 1 && second.sharedMesh.blendShapeCount == 2 &&
                AnimationUtility.GetCurveBindings(firstCopy).Length == 1 && AnimationUtility.GetCurveBindings(secondCopy).Length == 2 &&
                AnimationUtility.GetCurveBindings(clip).Length == 2 && mesh.blendShapeCount == 2, "Shared controller roots were conflated");
        }

        private static void ConstantDriveGroup()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.bakeConstantDrives = marker.mergeSynchronizedBlendShapes = true;
            var mesh = Mesh("Fit", "Fold", "Flex");
            var skin = Renderer(root, "Cloth", mesh);
            skin.SetBlendShapeWeight(0, 35); skin.SetBlendShapeWeight(1, 35);
            var clip = ConstantClip("", 35, "Flex", "Group");
            AnimationUtility.SetEditorCurve(clip, DriveBinding("Fold"), AnimationCurve.Linear(0, 35, 1, 35));
            Controller(root, clip);
            var initial = Baked(skin);
            var report = Process(root);
            Check(report.BakedConstantDrives == 0 && report.RemovedConstantDriveCurves == 0 &&
                report.MergedShapePairs == 1 && report.RemovedMergedShapeCurves == 1 && skin.sharedMesh.blendShapeCount == 2,
                "Synchronized geometry lost to a second reduction");
            MatchFrames(initial, Baked(skin), "merged leader");
        }
    }
}
