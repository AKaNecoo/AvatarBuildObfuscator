// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private readonly Dictionary<Animator, Avatar> rebuiltAvatars = new Dictionary<Animator, Avatar>();

        // HumanDescription is keyed by name, but an accessory can share the
        // name of a real bone. Only the original Animator can identify the bone.
        private static bool ResolveDuplicateBone(Animator animator, IGrouping<string, Transform> group,
            IEnumerable<SkeletonBone> skeleton, IEnumerable<HumanBone> slots, Dictionary<string, Transform> resolved)
        {
            // Unrelated objects use their full paths. Duplicate paths are still
            // protected separately, as are explicit exclusions and external paths.
            if (!slots.Any() && !skeleton.Any()) return true;
            if (slots.Count() != 1 || skeleton.Count() != 1) return false;
            int slot = Array.IndexOf(HumanTrait.BoneName, slots.Single().humanName);
            if (slot < 0 || slot >= (int)HumanBodyBones.LastBone) return false;
            var bone = animator.GetBoneTransform((HumanBodyBones)slot);
            if (bone == null || !group.Contains(bone)) return false;
            resolved.Add(group.Key, bone);
            return true;
        }

        // Always compare against the source binding. Resolving the expected bone
        // on a clone by name would let an already misbound namesake pass the test.
        private static Transform[] ExpectedBones(Animator animator, Transform[] all, Transform[] copies)
        {
            var map = new Dictionary<Transform, Transform>(all.Length);
            for (int i = 0; i < all.Length; i++) map.Add(all[i], copies[i]);
            var expected = new Transform[(int)HumanBodyBones.LastBone];
            for (int i = 0; i < expected.Length; i++)
            {
                var bone = animator.GetBoneTransform((HumanBodyBones)i);
                if (bone != null && !map.TryGetValue(bone, out expected[i]))
                    throw new InvalidOperationException("Humanoid 骨骼超出构建层级");
            }
            return expected;
        }

        private void PrepareRebuiltAvatars(Transform[] all, Dictionary<string, Transform> resolvedBones,
            Action<Transform> protectTree, Action<Transform, string> protectPath)
        {
            if (!settings.RenameBones || objectNames.Count == 0) return;
            // A separate hierarchy preflight lets us reject an unsupported skeleton
            // before rewriting any real build-copy paths. No source Avatar is modified.
            foreach (var animator in root.GetComponentsInChildren<Animator>(true))
            {
                var sourceAvatar = animator.avatar;
                if (sourceAvatar == null || !sourceAvatar.isValid || !sourceAvatar.isHuman) continue;
                var descendants = animator.GetComponentsInChildren<Transform>(true);
                var renames = descendants.Where(objectNames.ContainsKey).GroupBy(t => t.name)
                    .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => objectNames[g.First()], StringComparer.Ordinal);
                foreach (var pair in resolvedBones)
                {
                    // A protected Human bone must never inherit its namesake's rename.
                    if (objectNames.TryGetValue(pair.Value, out var name)) renames[pair.Key] = name;
                    else renames.Remove(pair.Key);
                }
                var description = sourceAvatar.humanDescription;
                if (!description.skeleton.Any(x => renames.ContainsKey(x.name)) && !description.human.Any(x => renames.ContainsKey(x.boneName))) continue;
                var human = (HumanBone[])description.human.Clone();
                var skeleton = (SkeletonBone[])description.skeleton.Clone();
                // Unity serializes a private parentName as well as the public name.
                // Renaming only name produces an invalid HumanDescription in 2022.3.
                var parentField = typeof(SkeletonBone).GetField("parentName", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (parentField == null)
                {
                    if (TryPreserveOriginalAvatar(animator, all, protectPath))
                        report.Note("当前 Unity 未暴露 SkeletonBone.parentName，保留原 Avatar 与骨架路径，其他对象继续处理");
                    else { protectTree(animator.transform); report.Note("当前 Unity 未暴露可重映射的 SkeletonBone.parentName，保留该 Avatar 层级"); }
                    continue;
                }
                if (skeleton.Length > 0 && !human.Any(b => b.boneName == skeleton[0].name))
                    renames[skeleton[0].name] = objectNames.TryGetValue(animator.transform, out var rootName) ? rootName : animator.name;
                for (int i = 0; i < human.Length; i++)
                    if (renames.TryGetValue(human[i].boneName, out var name)) human[i].boneName = name;
                for (int i = 0; i < skeleton.Length; i++)
                {
                    if (renames.TryGetValue(skeleton[i].name, out var name)) skeleton[i].name = name;
                    object boxed = skeleton[i];
                    var parent = parentField.GetValue(boxed) as string;
                    if (parent != null && renames.TryGetValue(parent, out var parentName)) parentField.SetValue(boxed, parentName);
                    skeleton[i] = (SkeletonBone)boxed;
                }
                description.human = human; description.skeleton = skeleton;
                GameObject probe = null; Avatar avatar = null;
                try
                {
                    probe = Object.Instantiate(root); probe.name = root.name; probe.hideFlags = HideFlags.HideAndDontSave;
                    var copiedTransforms = probe.GetComponentsInChildren<Transform>(true);
                    if (copiedTransforms.Length != all.Length) throw new InvalidOperationException("骨架预检层级不一致");
                    var index = Array.IndexOf(all, animator.transform);
                    var probeAnimator = copiedTransforms[index].GetComponent<Animator>();
                    var expected = ExpectedBones(animator, all, copiedTransforms);
                    for (int i = 0; i < all.Length; i++)
                        if (objectNames.TryGetValue(all[i], out var name)) copiedTransforms[i].name = name;
                    var humanNames = new HashSet<string>(human.Select(b => b.boneName), StringComparer.Ordinal);
                    if (probeAnimator.GetComponentsInChildren<Transform>(true).Where(t => humanNames.Contains(t.name))
                        .GroupBy(t => t.name).Any(g => g.Count() > 1))
                        throw new InvalidOperationException("仍有重名的人形骨骼，无法唯一定位");
                    avatar = AvatarBuilder.BuildHumanAvatar(probeAnimator.gameObject, description);
                    if (avatar == null || !avatar.isValid || !avatar.isHuman) throw new InvalidOperationException("重建 Avatar 无效");
                    probeAnimator.avatar = avatar;
                    probeAnimator.Rebind();
                    for (int i = 0; i < expected.Length; i++)
                        if (probeAnimator.GetBoneTransform((HumanBodyBones)i) != expected[i])
                            throw new InvalidOperationException("Humanoid 骨骼映射变化：" + (HumanBodyBones)i);
                    if (Mathf.Abs(avatar.humanDescription.armStretch - sourceAvatar.humanDescription.armStretch) > .00001f ||
                        Mathf.Abs(probeAnimator.humanScale - animator.humanScale) > .0001f)
                        throw new InvalidOperationException("Humanoid 参数或尺度变化");
                    avatar.name = settings.RenameAssets ? NewName() : sourceAvatar.name;
                    rebuiltAvatars[animator] = avatar; Own(avatar); report.RebuiltAvatars++;
                    if (settings.RenameAssets) report.RenamedAssets++;
                    avatar = null;
                }
                catch (Exception e)
                {
                    if (TryPreserveOriginalAvatar(animator, all, protectPath))
                        report.Note("Humanoid 重建未通过预检，保留原 Avatar 与骨架路径，其他对象继续处理：" + e.Message);
                    else
                    {
                        protectTree(animator.transform);
                        report.Note("Humanoid 重建未通过预检，保留对应层级：" + e.Message);
                    }
                }
                finally
                {
                    if (probe != null) Object.DestroyImmediate(probe);
                    if (avatar != null) Object.DestroyImmediate(avatar);
                }
            }
        }

        private bool TryPreserveOriginalAvatar(Animator animator, Transform[] all, Action<Transform, string> protectPath)
        {
            if (settings.RenameMmdObjectNames && mmdRenderers.Count != 0)
            {
                if (TryPreserveOriginalAvatarWithPolicy(animator, all, protectPath, true))
                {
                    report.Note("原 Avatar 绑定验证通过，允许非骨骼 MMD 对象改名；真实骨骼和蒙皮路径继续保留");
                    return true;
                }
                report.Note("MMD 对象改名未通过原 Avatar 绑定验证，继续保留骨架描述路径并尝试其他对象改名");
            }
            return TryPreserveOriginalAvatarWithPolicy(animator, all, protectPath, false);
        }

        private bool TryPreserveOriginalAvatarWithPolicy(Animator animator, Transform[] all,
            Action<Transform, string> protectPath, bool renameMmdObjects)
        {
            // Limit this fallback to one root rig. Interacting nested Avatars need
            // a joint binding proof; their existing whole-tree fallback remains.
            if (animator.transform != root.transform || root.GetComponentsInChildren<Animator>(true).Count(a => a.avatar != null) != 1)
                return false;
            var sourceAvatar = animator.avatar;
            if (sourceAvatar == null || !sourceAvatar.isValid || !sourceAvatar.isHuman) return false;
            GameObject probe = null;
            try
            {
                var fixedTransforms = new Dictionary<Transform, string>();
                void Keep(Transform t, string reason)
                {
                    if (t == null || (t != root.transform && !t.IsChildOf(root.transform))) return;
                    // A previously recorded path already includes all ancestors.
                    while (t != null && !fixedTransforms.ContainsKey(t))
                    {
                        fixedTransforms.Add(t, reason);
                        if (t == root.transform) break;
                        t = t.parent;
                    }
                }
                Keep(animator.transform, RetentionReason.HumanFallback);
                for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                    Keep(animator.GetBoneTransform((HumanBodyBones)i), RetentionReason.HumanFallback);
                foreach (var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    Keep(renderer.rootBone, RetentionReason.SkinFallback);
                    foreach (var bone in renderer.bones) Keep(bone, RetentionReason.SkinFallback);
                }
                var mmdPaths = new HashSet<Transform>();
                if (renameMmdObjects)
                    foreach (var renderer in mmdRenderers)
                        for (var t = renderer.transform; t != null && t != root.transform && t.IsChildOf(root.transform); t = t.parent)
                            mmdPaths.Add(t);
                var names = new HashSet<string>(sourceAvatar.humanDescription.skeleton.Select(b => b.name), StringComparer.Ordinal);
                foreach (var t in all)
                    if (names.Contains(t.name) && !mmdPaths.Contains(t)) Keep(t, RetentionReason.DescriptionFallback);

                probe = Object.Instantiate(root); probe.name = root.name; probe.hideFlags = HideFlags.HideAndDontSave;
                var copiedTransforms = probe.GetComponentsInChildren<Transform>(true);
                if (copiedTransforms.Length != all.Length) return false;
                var probeAnimator = probe.GetComponent<Animator>();
                var expected = ExpectedBones(animator, all, copiedTransforms);
                float scale = animator.humanScale;
                for (int i = 0; i < all.Length; i++)
                    if (!fixedTransforms.ContainsKey(all[i]) && objectNames.TryGetValue(all[i], out var name)) copiedTransforms[i].name = name;
                // Force native binding against the unchanged original Avatar. Cached
                // pre-rename GetBoneTransform results are not a sufficient proof.
                probeAnimator.avatar = null; probeAnimator.avatar = sourceAvatar; probeAnimator.Rebind();
                if (!probeAnimator.isHuman || Mathf.Abs(probeAnimator.humanScale - scale) > .0001f) return false;
                for (int i = 0; i < expected.Length; i++)
                    if (probeAnimator.GetBoneTransform((HumanBodyBones)i) != expected[i]) return false;
                foreach (var pair in fixedTransforms) protectPath(pair.Key, pair.Value);
                return true;
            }
            catch (Exception e)
            { report.Note("原 Avatar 局部保留验证失败，回退整层级保留：" + e.Message); return false; }
            finally { if (probe != null) Object.DestroyImmediate(probe); }
        }

        private void ApplyRebuiltAvatars()
        {
            foreach (var pair in rebuiltAvatars) pair.Key.avatar = pair.Value;
        }
    }
}
