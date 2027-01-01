// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // Keep the entire palette, including Unity's padding bone at index zero.
        // No rebinding, bone deduplication, TRS baking or four-influence conversion.
        private sealed class SkinnedAccessory
        {
            internal readonly SkinnedMeshRenderer Renderer;
            internal readonly Mesh Mesh;
            internal readonly Transform[] Bones;
            internal readonly Matrix4x4[] Poses;
            internal readonly VertexAttributeDescriptor[] Layout;
            internal readonly Dictionary<Transform, int> Slots = new Dictionary<Transform, int>();
            internal int[] ToFirst;

            internal SkinnedAccessory(SkinnedMeshRenderer renderer)
            {
                Renderer = renderer;
                Mesh = renderer.sharedMesh;
                Bones = renderer.bones;
                Poses = Mesh.bindposes;
                Layout = Mesh.GetVertexAttributes();
                for (int i = 0; i < Bones.Length; i++)
                    if (Bones[i] != null) Slots[Bones[i]] = i;
            }
        }

        private void MergeSkinnedAccessories(HashSet<Transform> blocked)
        {
            if (!settings.MergeSkinnedAccessories || blocked == null || unknownDriver) return;
            var groups = new List<List<SkinnedAccessory>>();
            try
            {
                foreach (var renderer in AnalysisSkins)
                {
                    if (!AccessoryEligible(renderer, blocked) || !GuardSettings.AccessoryTarget(root.transform, renderer) ||
                        settings.Exclusions.Contains(renderer) || settings.PreserveBonePalette.Contains(renderer) ||
                        settings.AccessoryNames.ContainsKey(renderer) || meshSwaps.Contains(renderer) ||
                        renderer.updateWhenOffscreen || renderer.rootBone == null || !renderer.rootBone.IsChildOf(root.transform) ||
                        renderer.sharedMesh.blendShapeCount != 0 || renderer.sharedMesh.bindposeCount == 0 ||
                        renderer.sharedMesh.vertexCount > ushort.MaxValue) continue;
                    var part = new SkinnedAccessory(renderer);
                    if (part.Bones.Length != part.Poses.Length || part.Bones.Length != part.Slots.Count ||
                        part.Bones.Any(b => b == null || !b.IsChildOf(root.transform) || !ValidSkinMatrix(b.localToWorldMatrix)) ||
                        !part.Poses.All(ValidSkinMatrix) || !ValidSkinMatrix(renderer.rootBone.localToWorldMatrix) ||
                        !ValidSkinMatrix(renderer.transform.localToWorldMatrix) || !ValidSkinBounds(renderer.localBounds) ||
                        !ValidSkinBounds(part.Mesh.bounds) || !ValidSkinBounds(part.Mesh.GetSubMesh(0).bounds)) continue;
                    var group = groups.FirstOrDefault(g => MatchSkinPalette(g[0], part));
                    if (group == null) groups.Add(group = new List<SkinnedAccessory>());
                    group.Add(part);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                report.Note("蒙皮配件合并：无法确认渲染器或骨骼依赖，保留原组件");
                return;
            }
            foreach (var group in groups)
                if (group.Count > 1) MergeSkinGroup(group);
            if (report.MergedSkinnedAccessories == 0)
                report.Note("蒙皮配件合并：未找到通过全部检查的同级蒙皮配件，保留原渲染器");
        }

        private static bool ValidSkinMatrix(Matrix4x4 matrix)
        {
            for (int i = 0; i < 16; i++)
                if (float.IsNaN(matrix[i]) || float.IsInfinity(matrix[i])) return false;
            float determinant = matrix.determinant;
            return determinant != 0 && !float.IsNaN(determinant) && !float.IsInfinity(determinant);
        }

        private static bool ValidSkinBounds(Bounds bounds)
        {
            var size = bounds.extents;
            return Finite(bounds.center) && Finite(size) && size.x >= 0 && size.y >= 0 && size.z >= 0;
        }

        private bool MatchSkinPalette(SkinnedAccessory a, SkinnedAccessory b)
        {
            if (a.Renderer.rootBone != b.Renderer.rootBone || a.Renderer.quality != b.Renderer.quality ||
                a.Renderer.skinnedMotionVectors != b.Renderer.skinnedMotionVectors ||
                a.Bones.Length != b.Bones.Length || a.Bones[0] != b.Bones[0] ||
                !a.Mesh.bounds.Equals(b.Mesh.bounds) || !a.Mesh.GetSubMesh(0).bounds.Equals(b.Mesh.GetSubMesh(0).bounds) ||
                a.Mesh.indexFormat != b.Mesh.indexFormat || !a.Layout.SequenceEqual(b.Layout) ||
                !SameAccessoryState(a.Renderer, b.Renderer)) return false;
            // Both tables have unique, non-null Transform identities. A bijection
            // must match each bind pose exactly, regardless of the input slot.
            var map = new int[b.Bones.Length];
            bool changed = false;
            for (int i = 0; i < map.Length; i++)
            {
                if (!a.Slots.TryGetValue(b.Bones[i], out int slot) || !a.Poses[slot].Equals(b.Poses[i])) return false;
                map[i] = slot;
                changed |= slot != i;
            }
            b.ToFirst = changed ? map : null;
            return true;
        }

        private void MergeSkinGroup(List<SkinnedAccessory> group)
        {
            var first = group[0];
            var keep = first.Renderer;
            var bounds = keep.localBounds;
            Mesh output = null;
            try
            {
                try
                {
                    output = JoinAccessoryGeometry(group.Select(p => p.Mesh).ToArray());
                    if (output == null || !StageSkinGroup(group, output))
                    {
                        report.Note("蒙皮配件合并：索引、顶点流或蒙皮数据未通过验证，保留原组件");
                        return;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception e)
                {
                    report.Note("蒙皮配件合并：无法可靠复制网格，保留原组件（" + e.GetType().Name + "）");
                    return;
                }

                // A failed asset saver must propagate before any component is changed.
                OwnAccessoryMesh(output, first.Mesh);
                bool accepted = false;
                try
                {
                    keep.sharedMesh = output;
                    keep.localBounds = bounds;
                    accepted = keep.sharedMesh == output && keep.localBounds.Equals(bounds) &&
                        keep.bones.SequenceEqual(first.Bones);
                }
                finally
                {
                    if (!accepted) { keep.sharedMesh = first.Mesh; keep.localBounds = bounds; }
                }
                if (!accepted) { report.Note("蒙皮配件合并：渲染器未接受新网格，已恢复"); return; }
                BuildComparison.RecordAccessoryMerge(group.Select(part => part.Renderer));
                // Keep all GameObjects and their sibling slots intact. Only proven
                // unreferenced renderer components on the build copy are redundant.
                for (int i = 1; i < group.Count; i++)
                {
                    Object.DestroyImmediate(group[i].Renderer);
                    if (group[i].Renderer != null) throw new InvalidOperationException("无法移除已合并的蒙皮渲染器");
                }
                report.MergedSkinnedAccessories += group.Count - 1;
            }
            finally
            {
                if (output != null && !owned.Contains(output)) Object.DestroyImmediate(output);
            }
        }

        private static bool StageSkinGroup(List<SkinnedAccessory> group, Mesh output)
        {
            var first = group[0];
            int vertices = group.Sum(p => p.Mesh.vertexCount);
            var indices = output.GetIndices(0);
            int influences = group.Sum(p => p.Mesh.GetAllBoneWeights().Length);
            if (influences < vertices || influences > 1048576) return false;
            using (var counts = new NativeArray<byte>(vertices, Allocator.Persistent))
            using (var weightBuffer = new NativeArray<BoneWeight1>(influences, Allocator.Persistent))
            {
                var weights = weightBuffer; // Writable view. The using scope owns the native allocation.
                int vertex = 0, weight = 0;
                foreach (var part in group)
                {
                    var mesh = part.Mesh;
                    var perVertex = mesh.GetBonesPerVertex();
                    var sparse = mesh.GetAllBoneWeights();
                    if (perVertex.Length != mesh.vertexCount || !ValidPaletteWeights(perVertex, sparse, first.Bones.Length) ||
                        !NormalizedSkinWeights(perVertex, sparse)) return false;
                    NativeArray<byte>.Copy(perVertex, 0, counts, vertex, perVertex.Length);
                    for (int i = 0; i < sparse.Length; i++)
                    {
                        var value = sparse[i];
                        if (part.ToFirst != null) value.boneIndex = part.ToFirst[value.boneIndex];
                        weights[weight++] = value;
                    }
                    vertex += mesh.vertexCount;
                }

                output.bindposes = first.Poses;
                output.SetBoneWeights(counts, weights);

                return output.vertexCount == vertices && output.subMeshCount == 1 && output.blendShapeCount == 0 &&
                    output.GetSubMesh(0).bounds.Equals(first.Mesh.GetSubMesh(0).bounds) && output.bounds.Equals(first.Mesh.bounds) &&
                    output.GetIndices(0).SequenceEqual(indices) && output.bindposes.SequenceEqual(first.Poses) &&
                    output.GetBonesPerVertex().SequenceEqual(counts) && output.GetAllBoneWeights().SequenceEqual(weights) &&
                    output.GetVertexAttributes().SequenceEqual(first.Layout) && SkinStreamsMatch(group, output);
            }
        }

        private static bool NormalizedSkinWeights(NativeArray<byte> counts, NativeArray<BoneWeight1> weights)
        {
            int offset = 0;
            foreach (byte count in counts)
            {
                if (count == 0) return false;
                double total = 0;
                float previous = 1;
                for (int i = 0; i < count; i++)
                {
                    float w = weights[offset++].weight;
                    if (w <= 0 || w > previous) return false;
                    previous = w;
                    total += w;
                }
                // Unity can quantize each influence to UNorm16 on input.
                if (Math.Abs(total - 1) > count / 65535.0) return false;
            }
            return true;
        }

        private static bool SkinStreamsMatch(List<SkinnedAccessory> group, Mesh output)
        {
            // The full sparse influence table was verified above. In the packed
            // vertex buffers, permit changes only to the remapped index field.
            const VertexAttribute indices = VertexAttribute.BlendIndices;
            int indexStream = -1, start = 0, end = 0;
            if (output.HasVertexAttribute(indices))
            {
                indexStream = output.GetVertexAttributeStream(indices);
                var format = output.GetVertexAttributeFormat(indices);
                int width = format == VertexAttributeFormat.UInt8 ? 1 :
                    format == VertexAttributeFormat.UInt16 ? 2 : format == VertexAttributeFormat.UInt32 ? 4 : 0;
                start = output.GetVertexAttributeOffset(indices);
                end = start + width * output.GetVertexAttributeDimension(indices);
            }
            using (var result = Mesh.AcquireReadOnlyMeshData(output))
            {
                int vertex = 0;
                foreach (var part in group)
                {
                    if (part.Mesh.vertexBufferCount != output.vertexBufferCount || part.Layout.Any(d =>
                        output.GetVertexAttributeOffset(d.attribute) != part.Mesh.GetVertexAttributeOffset(d.attribute))) return false;
                    using (var input = Mesh.AcquireReadOnlyMeshData(part.Mesh))
                        for (int stream = 0; stream < output.vertexBufferCount; stream++)
                        {
                            var src = input[0].GetVertexData<byte>(stream);
                            var dst = result[0].GetVertexData<byte>(stream);
                            int stride = output.GetVertexBufferStride(stream);
                            if (stride != part.Mesh.GetVertexBufferStride(stream)) return false;
                            int offset = vertex * stride;
                            for (int i = 0; i < src.Length; i++)
                                if (src[i] != dst[offset + i] &&
                                    (part.ToFirst == null || stream != indexStream || i % stride < start || i % stride >= end))
                                    return false;
                        }
                    vertex += part.Mesh.vertexCount;
                }
            }
            return true;
        }
    }
}
