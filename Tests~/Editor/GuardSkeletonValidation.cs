// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AvatarTools.Obfuscation;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private static GameObject HumanoidFixture(bool includeMmdObjects = false)
        {
            var root = Root();
            var bones = new Dictionary<HumanBodyBones, Transform>();
            Action<HumanBodyBones, HumanBodyBones, Vector3> add = (bone, parent, offset) =>
            {
                var t = new GameObject("Rig" + bone).transform;
                t.SetParent(parent == HumanBodyBones.LastBone ? root.transform : bones[parent], false);
                t.localPosition = offset; bones.Add(bone, t);
            };
            add(HumanBodyBones.Hips, HumanBodyBones.LastBone, Vector3.up);
            add(HumanBodyBones.Spine, HumanBodyBones.Hips, Vector3.up * .2f);
            add(HumanBodyBones.Chest, HumanBodyBones.Spine, Vector3.up * .2f);
            add(HumanBodyBones.Neck, HumanBodyBones.Chest, Vector3.up * .2f);
            add(HumanBodyBones.Head, HumanBodyBones.Neck, Vector3.up * .15f);
            foreach (bool left in new[] { true, false })
            {
                float side = left ? -1 : 1;
                var arm = left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
                var elbow = left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
                var hand = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
                var leg = left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg;
                var knee = left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg;
                var foot = left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot;
                add(arm, HumanBodyBones.Chest, new Vector3(side * .2f, .1f, 0));
                add(elbow, arm, Vector3.right * side * .3f);
                add(hand, elbow, Vector3.right * side * .25f);
                add(leg, HumanBodyBones.Hips, new Vector3(side * .1f, -.1f, 0));
                add(knee, leg, Vector3.down * .4f);
                add(foot, knee, new Vector3(0, -.4f, .06f));
            }
            if (includeMmdObjects)
            {
                Renderer(root, "Body", Mesh("あ"));
                Renderer(root, "Body_b", Mesh("笑い"));
            }
            var parentField = typeof(SkeletonBone).GetField("parentName", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            var skeleton = root.GetComponentsInChildren<Transform>(true).Select(t =>
            {
                object bone = new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale };
                if (parentField != null) parentField.SetValue(bone, t.parent != null ? t.parent.name : "");
                return (SkeletonBone)bone;
            }).ToArray();
            var description = new HumanDescription
            {
                human = bones.Select(pair => new HumanBone { boneName = pair.Value.name, humanName = HumanTrait.BoneName[(int)pair.Key],
                    limit = new HumanLimit { useDefaultValues = true } }).ToArray(),
                skeleton = skeleton, upperArmTwist = .5f, lowerArmTwist = .5f, upperLegTwist = .5f,
                lowerLegTwist = .5f, armStretch = .05f, legStretch = .05f
            };
            var avatar = Track(AvatarBuilder.BuildHumanAvatar(root, description));
            Check(avatar != null && avatar.isValid && avatar.isHuman, "Synthetic Humanoid is invalid");
            root.AddComponent<Animator>().avatar = avatar;
            Controller(root, Track(new AnimationClip()));
            return root;
        }

        private static bool InvokeHumanoidFallback(GameObject root, HashSet<Transform> protectedPaths, out Dictionary<Transform, string> renames)
        {
            var processor = new GuardProcessor(root, new GuardSettings(root.GetComponent<AvatarBuildObfuscator>()), value => Track(value));
            typeof(GuardProcessor).GetMethod("CollectMmdRenderers", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(processor, null);
            renames = (Dictionary<Transform, string>)typeof(GuardProcessor).GetField("objectNames", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(processor);
            var all = root.GetComponentsInChildren<Transform>(true);
            foreach (var t in all) renames[t] = "Mapped_" + renames.Count;
            Action<Transform, string> keep = (t, reason) => protectedPaths.Add(t);
            return (bool)typeof(GuardProcessor).GetMethod("TryPreserveOriginalAvatar", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(processor, new object[] { root.GetComponent<Animator>(), all, keep });
        }

        private static void HumanoidCollision(ProtectionMode mode, string scenario)
        {
            var root = HumanoidFixture(true);
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.shuffleGameObjectOrder = true;
            marker.auditBuild = true;
            var rig = root.GetComponent<Animator>();
            var avatar = rig.avatar;
            float scale = rig.humanScale;
            var before = Enumerable.Range(0, (int)HumanBodyBones.LastBone)
                .Select(i => rig.GetBoneTransform((HumanBodyBones)i)).ToArray();
            var spine = before[(int)HumanBodyBones.Spine];
            string oldName = spine.name;
            var other = new GameObject("Accessory").transform;
            other.SetParent(root.transform, false);
            var helper = new GameObject(oldName).transform;
            helper.SetParent(scenario == "pinned bone" ? other : spine, false);
            var first = new GameObject("Joint").transform;
            var second = new GameObject("Joint").transform;
            first.SetParent(helper, false);
            second.SetParent(scenario == "same path" ? helper : other, false);
            if (scenario == "pinned bone") marker.preserveGameObjects = new[] { spine };
            if (scenario == "pinned helper") marker.preserveGameObjects = new[] { helper };
            if (scenario == "disabled") marker.renameBones = false;
            var body = root.transform.Find("Body");
            var clip = rig.runtimeAnimatorController.animationClips.Single();
            var oldPath = AnimationUtility.CalculateTransformPath(helper, root.transform);
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(oldPath, typeof(GameObject), "m_IsActive"),
                AnimationCurve.Constant(0, 1, 1));
            var report = Process(root, mode);
            rig.Rebind();
            Check(before.Select((t, i) => t == rig.GetBoneTransform((HumanBodyBones)i)).All(x => x) &&
                Mathf.Abs(rig.humanScale - scale) < .0001f, "Human binding or scale changed");
            Check(body.name == "Body" && root.transform.Find("Body") == body, "MMD path changed");
            Check(avatar.humanDescription.human.Any(x => x.boneName == oldName), "Source Avatar changed");
            var binding = AnimationUtility.GetCurveBindings(rig.runtimeAnimatorController.animationClips.Single()).Single();
            Check(root.transform.Find(binding.path) == helper && AnimationUtility.GetCurveBindings(clip).Single().path == oldPath,
                "Namesake animation followed the bone or modified the source");
            if (scenario == "pinned helper" || scenario == "disabled" || scenario == "same path")
            {
                Check(report.RebuiltAvatars == 0 && spine.name == oldName && helper.name == oldName,
                    "Unable to preserve an unresolved Human binding");
                if (scenario == "same path") Check(first.name == "Joint" && second.name == "Joint", "Duplicate path changed");
                return;
            }
            Check(report.RebuiltAvatars == 1 && rig.avatar != avatar && UsernameNameGenerator.IsGeneratedName(helper.name) &&
                helper.name != spine.name, "Humanoid namesake was not resolved");
            Check(scenario == "pinned bone" ? spine.name == oldName : UsernameNameGenerator.IsGeneratedName(spine.name),
                "Human bone ignored its preservation rule");
            Check(rig.avatar.humanDescription.human.Single(b => b.humanName == "Spine").boneName == spine.name,
                "Human description followed an accessory");
            Check(first.name != second.name && UsernameNameGenerator.IsGeneratedName(first.name) &&
                UsernameNameGenerator.IsGeneratedName(second.name), "Unrelated namesakes on separate paths were blocked");
        }

        private static void HumanoidFallback()
        {
            var root = HumanoidFixture(); var animator = root.GetComponent<Animator>(); var avatar = animator.avatar;
            var before = Enumerable.Range(0, (int)HumanBodyBones.LastBone).Select(i => animator.GetBoneTransform((HumanBodyBones)i)).ToArray();
            // Added after Avatar creation, so this decoration is outside its skeleton.
            var accessory = new GameObject("Accessory").transform; accessory.SetParent(root.transform, false);
            var names = root.GetComponentsInChildren<Transform>(true).ToDictionary(t => t, t => t.name);
            var kept = new HashSet<Transform>();
            Check(InvokeHumanoidFallback(root, kept, out var renames), "Original Avatar fallback was rejected");
            Check(kept.Contains(root.transform) && !kept.Contains(accessory) && before.Where(t => t != null).All(kept.Contains),
                "Fallback protected the accessory or missed a rig path");
            Check(names.All(pair => pair.Key.name == pair.Value) && animator.avatar == avatar, "Fallback probe changed its source");
            foreach (var pair in renames) if (!kept.Contains(pair.Key)) pair.Key.name = pair.Value;
            animator.Rebind();
            Check(accessory.name != "Accessory" && animator.avatar == avatar && before.Where(t => t != null).All(t => t.name == names[t]),
                "Original rig or accessory naming was not preserved correctly");
            for (int i = 0; i < before.Length; i++)
                Check(animator.GetBoneTransform((HumanBodyBones)i) == before[i], "Humanoid binding changed after fallback");
        }

        private static void HumanoidFallbackMmdObjects()
        {
            foreach (bool enabled in new[] { false, true })
            {
                var root = HumanoidFixture(true);
                var animator = root.GetComponent<Animator>();
                var avatar = animator.avatar;
                root.GetComponent<AvatarBuildObfuscator>().renameMmdObjectNames = enabled;
                var bodies = new[] { root.transform.Find("Body"), root.transform.Find("Body_b") };
                Check(bodies.All(t => avatar.humanDescription.skeleton.Any(b => b.name == t.name)),
                    "Fixture did not include MMD objects in the Avatar description");
                var expected = Enumerable.Range(0, (int)HumanBodyBones.LastBone)
                    .Select(i => animator.GetBoneTransform((HumanBodyBones)i)).ToArray();
                var sourceNames = root.GetComponentsInChildren<Transform>(true).ToDictionary(t => t, t => t.name);
                var kept = new HashSet<Transform>();
                Check(InvokeHumanoidFallback(root, kept, out var renames), "MMD object fallback was rejected");
                Check(bodies.All(t => kept.Contains(t) != enabled) && expected.Where(t => t != null).All(kept.Contains),
                    "MMD naming policy retained non-bones or released a Human bone");
                Check(sourceNames.All(pair => pair.Key.name == pair.Value) && animator.avatar == avatar,
                    "MMD fallback probe changed its source");
                foreach (var pair in renames) if (!kept.Contains(pair.Key)) pair.Key.name = pair.Value;
                animator.Rebind();
                for (int i = 0; i < expected.Length; i++)
                    Check(animator.GetBoneTransform((HumanBodyBones)i) == expected[i], "MMD object renaming changed the original Human binding");
            }
        }

        private static void HumanoidFallbackNested()
        {
            var root = HumanoidFixture();
            var child = new GameObject("NestedRig"); child.transform.SetParent(root.transform, false);
            child.AddComponent<Animator>().avatar = root.GetComponent<Animator>().avatar;
            var kept = new HashSet<Transform>();
            Check(!InvokeHumanoidFallback(root, kept, out var renames) && kept.Count == 0 && child.name == "NestedRig",
                "Nested Avatar fallback was accepted without a joint binding proof");
        }
    }
}
