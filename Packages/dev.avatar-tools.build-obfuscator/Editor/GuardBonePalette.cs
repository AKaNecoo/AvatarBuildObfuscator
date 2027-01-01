// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private readonly HashSet<SkinnedMeshRenderer> fixedPaletteUsers = new HashSet<SkinnedMeshRenderer>();

        // Check original paths, before hierarchy renaming or sibling reordering.
        private void CaptureAmbiguousPalettes()
        {
            foreach (var skin in AnalysisSkins)
            {
                var mesh = skin.sharedMesh;
                if (mesh == null || !mesh.isReadable || mesh.bindposeCount < (settings.CompactBonePalette ? 2 : 3)) continue;
                if (AmbiguousShapePath(skin.transform) ||
                    ResolveRenderers(root.transform, AnimationUtility.CalculateTransformPath(skin.transform, root.transform)).Count() != 1)
                    fixedPaletteUsers.Add(skin);
            }
        }

        // Only consulted when neither naming nor other mesh passes need a copy.
        private bool NeedsPaletteCopy(Mesh mesh)
        {
            if (!settings.ProcessBonePalettes || !mesh.isReadable || mesh.bindposeCount < 2 ||
                animatedMeshInputs.Contains(mesh)) return false;
            if (settings.ReorderBonePalette && mesh.bindposeCount >= 3) return true;
            if (!settings.CompactBonePalette) return false;
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            return counts.Length == mesh.vertexCount && ValidPaletteWeights(counts, weights, mesh.bindposeCount) &&
                ReferencedPaletteTail(weights, mesh.bindposeCount).Length < mesh.bindposeCount - 1;
        }

        // Slot zero belongs to the implicit padding even if no vertex names it.
        // Explicit zero weights also retain their index: 0 * NaN still yields NaN.
        private static int[] ReferencedPaletteTail(NativeArray<BoneWeight1> weights, int count)
        {
            var used = new bool[count];
            for (int i = 0; i < weights.Length; i++) used[weights[i].boneIndex] = true;
            return Enumerable.Range(1, count - 1).Where(i => used[i]).ToArray();
        }

        private void ReorderBonePalettes(RendererIndex index)
        {
            if (unknownDriver && !settings.HasSubtreeOverrides && settings.Mode == ProtectionMode.Conservative)
            { report.Note("骨骼索引表：保守模式保留未知驱动"); return; }
            var protectedMeshes = ProtectedMeshInputs(index);
            foreach (var group in index.All.OfType<SkinnedMeshRenderer>().Where(r => r.sharedMesh != null).GroupBy(r => r.sharedMesh))
            {
                bool conservative = group.Any(r => settings.ModeFor(r) == ProtectionMode.Conservative);
                if (unknownDriver && conservative)
                { report.Note("骨骼索引表：未知驱动且共享网格包含保守子树，保留"); continue; }
                var mesh = group.Key;
                if (!owned.Contains(mesh) || !mesh.isReadable) continue;
                int count = mesh.bindposeCount;
                if (count < (settings.CompactBonePalette ? 2 : 3)) continue;
                var users = new List<(SkinnedMeshRenderer renderer, Transform[] bones, Bounds bounds)>();
                if (protectedMeshes.Contains(mesh) || !CollectPaletteUsers(group, count, users) ||
                    index.ByMesh[mesh].Any(r => !(r is SkinnedMeshRenderer)))
                { report.Note("骨骼索引表：手动保留、Cloth、网格切换、路径不明确、共享契约或不完整骨骼表"); continue; }
                bool audited = !conservative || group.SelectMany(index.Materials).Where(m => m != null).All(m => m.shader != null &&
                    (AssetDatabase.GetAssetPath(m.shader) == "Resources/unity_builtin_extra" || AssetDatabase.GetAssetPath(m.shader) == "Library/unity default resources") &&
                    (m.shader.name == "Standard" || m.shader.name == "Unlit/Texture" || m.shader.name == "Unlit/Color" ||
                     m.shader.name == "Unlit/Transparent" || m.shader.name == "Unlit/Transparent Cutout"));
                if (conservative && !audited)
                { report.Note("骨骼索引表：保守模式保留未验证的自定义 Shader 索引依赖"); continue; }
                var perVertex = mesh.GetBonesPerVertex();
                var weights = mesh.GetAllBoneWeights();
                if (perVertex.Length != mesh.vertexCount || !ValidPaletteWeights(perVertex, weights, count))
                { report.Note("骨骼索引表：蒙皮权重不完整或索引无效"); continue; }
                // Build a single new-to-old mapping for the mesh and all of its users.
                // Compaction alone keeps the original relative order and consumes no seed.
                var tail = settings.CompactBonePalette ? ReferencedPaletteTail(weights, count) : null;
                int size = tail == null ? count : tail.Length + 1;
                bool shuffle = settings.ReorderBonePalette && size >= 3;
                if (shuffle)
                {
                    var order = ShuffledIndices(size - 1);
                    for (int i = 0; i < order.Length; i++) order[i] = tail == null ? order[i] + 1 : tail[order[i]];
                    tail = order;
                }
                else if (size == count) continue;
                if (size < count)
                    foreach (var user in users) BuildComparison.ExpectCompactedPalette(user.renderer);
                var bounds = mesh.bounds;
                var bindposes = mesh.bindposes;
                var mappedPoses = new Matrix4x4[size];
                mappedPoses[0] = bindposes[0];
                var inverse = new int[count];
                int changed = 0;
                for (int i = 1; i < size; i++)
                {
                    int original = tail[i - 1];
                    inverse[original] = i;
                    mappedPoses[i] = bindposes[original];
                    if (original != i) changed++;
                }
                // Never pass a borrowed mesh view back to a setter on the same mesh.
                if (changed != 0)
                {
                    using (var counts = new NativeArray<byte>(perVertex, Allocator.Temp))
                    using (var remapped = new NativeArray<BoneWeight1>(weights.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory))
                    {
                        RemapPaletteWeights(weights, inverse, remapped);
                        mesh.SetBoneWeights(counts, remapped);
                    }
                }
                mesh.bindposes = mappedPoses;
                if (!mesh.bounds.Equals(bounds)) mesh.bounds = bounds;
                // The setter copies the array. Each user has its own original transform table.
                var mappedBones = new Transform[size];
                foreach (var user in users)
                {
                    mappedBones[0] = user.bones[0];
                    for (int i = 1; i < size; i++) mappedBones[i] = user.bones[tail[i - 1]];
                    user.renderer.bones = mappedBones;
                    if (!user.renderer.localBounds.Equals(user.bounds)) user.renderer.localBounds = user.bounds;
                }
                if (size < count)
                {
                    report.CompactedBonePalettes++;
                    report.RemovedBoneEntries += count - size;
                }
                if (shuffle) report.ReorderedBonePalettes++;
                report.RemappedBoneEntries += changed;
            }
        }

        private bool CollectPaletteUsers(IEnumerable<SkinnedMeshRenderer> group, int count,
            List<(SkinnedMeshRenderer renderer, Transform[] bones, Bounds bounds)> users)
        {
            foreach (var renderer in group)
            {
                if (settings.PreserveBonePalette.Contains(renderer) || settings.Exclusions.Contains(renderer) ||
                    fixedPaletteUsers.Contains(renderer) || meshSwaps.Contains(renderer) ||
                    renderer.GetComponent<Cloth>() != null) return false;
                var bones = renderer.bones;
                if (bones.Length != count) return false;
                for (int i = 0; i < count; i++) if (bones[i] == null) return false;
                users.Add((renderer, bones, renderer.localBounds));
            }
            return true;
        }

        private static bool ValidPaletteWeights(NativeArray<byte> counts, NativeArray<BoneWeight1> weights, int boneCount)
        {
            if (weights.Length == 0) return false;
            long total = 0;
            for (int i = 0; i < counts.Length; i++) total += counts[i];
            if (total != weights.Length) return false;
            for (int i = 0; i < weights.Length; i++)
            {
                var weight = weights[i];
                if (weight.boneIndex < 0 || weight.boneIndex >= boneCount || float.IsNaN(weight.weight) ||
                    float.IsInfinity(weight.weight) || weight.weight < 0) return false;
            }
            return true;
        }

        private static void RemapPaletteWeights(NativeArray<BoneWeight1> weights, int[] inverse, NativeArray<BoneWeight1> remapped)
        {
            for (int i = 0; i < weights.Length; i++)
            {
                var weight = weights[i];
                weight.boneIndex = inverse[weight.boneIndex];
                remapped[i] = weight;
            }
        }
    }
}
