// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class BuildComparison
    {
        private const string Passed = "passed", Different = "differences-found", Skipped = "not-sampled";

        // Captured only by an active comparison, after upstream optimizers and
        // before ABO changes either names or sibling order.
        private sealed class Rig
        {
            internal readonly Animator animator;
            internal readonly Transform[] bones;
            internal readonly string[] paths;
            internal readonly float scale;

            internal Rig(GameObject root)
            {
                animator = root.GetComponent<Animator>();
                if (!IsHuman(animator)) return;
                scale = animator.humanScale;
                bones = new Transform[(int)HumanBodyBones.LastBone];
                paths = new string[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    var bone = bones[i] = animator.GetBoneTransform((HumanBodyBones)i);
                    if (bone != null) paths[i] = TransformKey(bone, root.transform);
                }
            }

            internal static bool IsHuman(Animator a) =>
                a != null && a.avatar != null && a.avatar.isValid && a.avatar.isHuman;
        }

        private readonly List<Rig> rigs = new List<Rig>();

        private static string TransformKey(Transform t, Transform root)
        {
            var indices = new List<int>();
            for (var node = t; node != root; node = node.parent)
            {
                if (node == null) throw new InvalidOperationException("Binding outside the preview hierarchy.");
                indices.Add(node.GetSiblingIndex());
            }
            return AnimationUtility.CalculateTransformPath(t, root) + "|" + string.Join(".", indices);
        }

        private static bool Finite(float n) => !float.IsNaN(n) && !float.IsInfinity(n);

        private bool CheckRig()
        {
            var a = rigs[0]; var b = rigs[1];
            if (a.bones == null && b.bones == null && !Rig.IsHuman(a.animator) && !Rig.IsHuman(b.animator))
            {
                Result.rigStatus = "not-applicable";
                return false;
            }
            Result.rigStatus = Different;
            if (a.bones == null || b.bones == null || !Rig.IsHuman(a.animator) || !Rig.IsHuman(b.animator))
            {
                Problem("rig", "Humanoid Avatar missing from one of the builds.");
                return false;
            }
            int before = Result.problems.Count;
            float left = a.animator.humanScale, right = b.animator.humanScale;
            if (!Finite(left) || !Finite(right) || !Finite(a.scale) || !Finite(b.scale) ||
                Mathf.Abs(left - right) > .0001f || Mathf.Abs(left - a.scale) > .0001f || Mathf.Abs(right - b.scale) > .0001f)
                Problem("rig", "Humanoid scale differs between builds or changed during processing.");
            for (int i = 0; i < a.bones.Length; i++)
            {
                var slot = (HumanBodyBones)i;
                var x = a.animator.GetBoneTransform(slot);
                var y = b.animator.GetBoneTransform(slot);
                if (a.paths[i] != b.paths[i] || (x != null) != (a.paths[i] != null) || (y != null) != (b.paths[i] != null) ||
                    x != a.bones[i] || y != b.bones[i] ||
                    (x != null && (!x.IsChildOf(Baseline.transform) || !y.IsChildOf(Obfuscated.transform))))
                    Problem("rig", "Humanoid binding differs: " + slot).boneSlot = i;
                else if (x != null) Result.humanBonesChecked++;
            }
            if (Result.problems.Count != before) return false;
            Result.rigStatus = Result.humanBonesChecked == 0 ? Skipped : Passed;
            return Result.rigStatus == Passed;
        }

        // A HumanPoseHandler can write hips, twist helpers and other transforms.
        // Restore the whole preview hierarchy, including on an aborted sample.
        private readonly struct LocalTransform
        {
            private readonly Transform transform;
            private readonly Vector3 position, scale;
            private readonly Quaternion rotation;
            internal LocalTransform(Transform t)
            {
                transform = t;
                position = t.localPosition; rotation = t.localRotation; scale = t.localScale;
            }
            internal void Restore()
            {
                if (transform == null) return;
                transform.localPosition = position;
                transform.localRotation = rotation;
                transform.localScale = scale;
            }
        }

        private void ComparePoses()
        {
            var saved = copies.SelectMany(c => c.GetComponentsInChildren<Transform>(true))
                .Select(t => new LocalTransform(t)).ToArray();
            try
            {
                using (var a = new HumanPoseHandler(rigs[0].animator.avatar, Baseline.transform))
                using (var b = new HumanPoseHandler(rigs[1].animator.avatar, Obfuscated.transform))
                {
                    var neutral = new float[HumanTrait.MuscleCount];
                    ApplyMuscles(a, neutral);
                    ApplyMuscles(b, neutral);
                    var rest = rigs.Select(r => r.bones.Select(t => t == null ? Quaternion.identity : t.localRotation).ToArray()).ToArray();
                    Result.torsoStatus = SamplePose(a, b, rest, "torso", HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Head);
                    Result.armStatus = SamplePose(a, b, rest, "arms", HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
                        HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm);
                    Result.legStatus = SamplePose(a, b, rest, "legs", HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
                        HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg);
                }
            }
            finally
            {
                foreach (var entry in saved) entry.Restore();
            }
        }

        private static void ApplyMuscles(HumanPoseHandler handler, float[] muscles)
        {
            var pose = new HumanPose { bodyPosition = Vector3.up, bodyRotation = Quaternion.identity, muscles = muscles };
            handler.SetHumanPose(ref pose);
        }

        private string SamplePose(HumanPoseHandler a, HumanPoseHandler b, Quaternion[][] rest,
            string label, params HumanBodyBones[] targets)
        {
            int before = Result.problems.Count, samples = Result.geometrySamples;
            var muscles = new float[HumanTrait.MuscleCount];
            for (int i = 0; i < targets.Length; i++)
            {
                int bone = (int)targets[i];
                if (rigs[0].bones[bone] == null) continue;
                for (int axis = 0; axis < 3; axis++)
                {
                    int muscle = HumanTrait.MuscleFromBone(bone, axis);
                    if (muscle >= 0) muscles[muscle] = (i % 2 == 0 ? .32f : -.24f);
                }
            }
            ApplyMuscles(a, muscles);
            ApplyMuscles(b, muscles);
            bool moved = false;
            foreach (var target in targets)
            {
                int slot = (int)target;
                var left = rigs[0].bones[slot]; var right = rigs[1].bones[slot];
                if (left == null) continue;
                float delta = Quaternion.Angle(left.localRotation, right.localRotation);
                if (!Finite(delta) || delta > .1f)
                    Problem("rig", "Pose rotation differs: " + target + " / " + delta, pose: label).boneSlot = slot;
                moved |= Quaternion.Angle(rest[0][slot], left.localRotation) > .1f &&
                    Quaternion.Angle(rest[1][slot], right.localRotation) > .1f;
            }
            if (!moved) return Result.problems.Count == before ? Skipped : Different;
            poseInputs[label] = muscles;
            foreach (var key in sites[0].Keys)
                if (!CompareAccessory(key, label) && sites[0][key].renderer is SkinnedMeshRenderer first && first.sharedMesh != null &&
                    sites[1][key].renderer is SkinnedMeshRenderer second && second.sharedMesh != null)
                    CompareMesh(first, second, key, pose: label);
            Result.posedMeshSamples += Result.geometrySamples - samples;
            if (Result.problems.Count != before) return Different;
            return Result.geometrySamples == samples ? Skipped : Passed;
        }
    }
}
