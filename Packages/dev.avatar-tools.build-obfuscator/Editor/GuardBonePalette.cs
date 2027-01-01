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
        private void ReorderBonePalettes(RendererIndex index)
        {
            if (unknownDriver && !settings.HasSubtreeOverrides && settings.Mode == ProtectionMode.Conservative)
            { report.Note("骨骼索引表：保守模式保留未知驱动"); return; }
            var renderers = index.All;
            foreach (var group in renderers.OfType<SkinnedMeshRenderer>().Where(r => r.sharedMesh != null).GroupBy(r => r.sharedMesh))
            {
                bool conservative = group.Any(r => settings.ModeFor(r) == ProtectionMode.Conservative);
                if (unknownDriver && conservative)
                { report.Note("骨骼索引表：未知驱动且共享网格包含保守子树，保留"); continue; }
                var mesh = group.Key;
                if (!owned.Contains(mesh) || !mesh.isReadable) continue;
                int count = mesh.bindposeCount;
                if (count < 3) continue;
                var users = new List<(SkinnedMeshRenderer renderer, Transform[] bones)>();
                if (!CollectPaletteUsers(group, count, users) ||
                    index.ByMesh[mesh].Any(r => !(r is SkinnedMeshRenderer)))
                { report.Note("骨骼索引表：手动保留、Cloth、网格切换、共享契约或不完整骨骼表"); continue; }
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
                // Unity pads unused skinning influences with index 0. A bone animated to
                // NaN for partial mesh hiding still contributes NaN at zero weight.
                // Preserve the original padding bone for every user of this mesh.
                var tail = ShuffledIndices(count - 1);
                var bindposes = mesh.bindposes;
                var mappedPoses = new Matrix4x4[count];
                mappedPoses[0] = bindposes[0];
                var inverse = new int[count];
                int changed = 0;
                for (int i = 1; i < count; i++)
                {
                    int original = tail[i - 1] + 1;
                    inverse[original] = i;
                    mappedPoses[i] = bindposes[original];
                    if (original != i) changed++;
                }
                // Never pass a borrowed mesh view back to a setter on the same mesh.
                using (var counts = new NativeArray<byte>(perVertex, Allocator.Temp))
                using (var remapped = new NativeArray<BoneWeight1>(weights.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory))
                {
                    RemapPaletteWeights(weights, inverse, remapped);
                    mesh.SetBoneWeights(counts, remapped);
                }
                mesh.bindposes = mappedPoses;
                // The setter copies the array. Each user has its own original transform table.
                var mappedBones = new Transform[count];
                foreach (var user in users)
                {
                    mappedBones[0] = user.bones[0];
                    for (int i = 1; i < count; i++) mappedBones[i] = user.bones[tail[i - 1] + 1];
                    user.renderer.bones = mappedBones;
                }
                report.ReorderedBonePalettes++;
                report.RemappedBoneEntries += changed;
            }
        }

        private bool CollectPaletteUsers(IEnumerable<SkinnedMeshRenderer> group, int count,
            List<(SkinnedMeshRenderer renderer, Transform[] bones)> users)
        {
            foreach (var renderer in group)
            {
                if (settings.PreserveBonePalette.Contains(renderer) || meshSwaps.Contains(renderer) ||
                    renderer.GetComponent<Cloth>() != null) return false;
                var bones = renderer.bones;
                if (bones.Length != count) return false;
                for (int i = 0; i < count; i++) if (bones[i] == null) return false;
                users.Add((renderer, bones));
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
