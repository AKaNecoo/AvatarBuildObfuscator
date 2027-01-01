// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // Snapshot membership after asset rewriting and sibling reordering. The remaining
        // mesh passes change mesh data, not renderer slots or mesh identities.
        private sealed class RendererIndex
        {
            private readonly GameObject avatar;
            private Renderer[] all;
            private ILookup<Mesh, Renderer> meshes;
            private readonly Dictionary<Renderer, Material[]> slots = new Dictionary<Renderer, Material[]>();

            internal RendererIndex(GameObject avatar) => this.avatar = avatar;
            internal Renderer[] All => all ?? (all = avatar.GetComponentsInChildren<Renderer>(true));
            internal ILookup<Mesh, Renderer> ByMesh => meshes ?? (meshes = All.ToLookup(RenderMesh));

            internal Material[] Materials(Renderer renderer)
            {
                if (!slots.TryGetValue(renderer, out var materials))
                    slots.Add(renderer, materials = renderer.sharedMaterials);
                return materials;
            }
        }

        private void ReorderMeshes(RendererIndex index)
        {
            var renderers = index.All;
            // A custom shader may depend on SV_VertexID without a serialized reference.
            // Only the audited engine shaders qualify for Conservative permutation.
            if (!settings.HasSubtreeOverrides && settings.Mode == ProtectionMode.Conservative && !AuditedVertexShaders(renderers, index))
            { report.Note("顶点重排：保守模式保留未确认顶点 ID 依赖的自定义 Shader 网格"); return; }
            var usersByMesh = index.ByMesh;
            var idMeshes = VertexIdMeshes(index);
            var extraStreams = new HashSet<Mesh>();
            foreach (var renderer in renderers.OfType<MeshRenderer>())
            {
                var stream = renderer.additionalVertexStreams;
                if (stream == null) continue;
                extraStreams.Add(stream);
                extraStreams.Add(RenderMesh(renderer));
            }
            if (extraStreams.Count != 0 && (unknownDriver || hasAnimatedMeshReferences))
            {
                report.Note("顶点重排：额外顶点流与动态网格引用可能共享索引，保留全部网格顺序");
                return;
            }
            var clothMeshes = new HashSet<Mesh>(root.GetComponentsInChildren<Cloth>(true)
                .Select(c => c.GetComponent<SkinnedMeshRenderer>()).Where(r => r != null).Select(r => r.sharedMesh));
            foreach (var mesh in owned.OfType<Mesh>().ToArray())
            {
                var users = usersByMesh[mesh];
                if (settings.HasSubtreeOverrides && users.Any(r => settings.ModeFor(r) == ProtectionMode.Conservative) &&
                    !AuditedVertexShaders(users, index))
                { report.Note("顶点重排：共享网格的保守子树保留未验证Shader索引依赖"); continue; }
                if (idMeshes.Contains(mesh))
                { report.Note("顶点重排：保留依赖顶点编号的 ID 遮罩、毛发或动画所用网格"); continue; }
                if (users.Any(settings.PreserveVertexOrder.Contains))
                { report.Note("顶点重排：共享网格中存在手动保留的 Renderer"); continue; }
                if (mesh.vertexCount < 2) continue;
                if (!mesh.isReadable || clothMeshes.Contains(mesh) || extraStreams.Contains(mesh) ||
                    extraStreams.Count != 0 && !users.Any())
                { report.Note("顶点重排：不可读网格、Cloth 或额外顶点流保持顺序"); continue; }
                ReorderMesh(mesh);
                report.ReorderedMeshes++;
            }
        }

        private static bool AuditedVertexShaders(IEnumerable<Renderer> renderers, RendererIndex index)
        {
            foreach (var material in renderers.SelectMany(index.Materials).Where(m => m != null).Distinct())
            {
                var shader = material.shader;
                if (shader == null) return false;
                var path = AssetDatabase.GetAssetPath(shader);
                if (path != "Resources/unity_builtin_extra" && path != "Library/unity default resources") return false;
                if (shader.name != "Standard" && shader.name != "Unlit/Texture" && shader.name != "Unlit/Color") return false;
            }
            return true;
        }

        private void ReorderMesh(Mesh mesh)
        {
            int count = mesh.vertexCount;
            var random = new System.Random(names.NextSeed());
            // Preserve short runs of source vertices for bundle compression while
            // randomizing both the runs and every vertex within each run.
            const int blockSize = 128;
            var blocks = Enumerable.Range(0, (count + blockSize - 1) / blockSize).ToArray();
            for (int i = blocks.Length - 1; i > 0; i--)
            { int j = random.Next(i + 1); int old = blocks[i]; blocks[i] = blocks[j]; blocks[j] = old; }
            var order = new int[count];
            int outputVertex = 0;
            foreach (int block in blocks)
            {
                int start = block * blockSize;
                var local = Enumerable.Range(start, Math.Min(blockSize, count - start)).ToArray();
                for (int i = local.Length - 1; i > 0; i--)
                { int j = random.Next(i + 1); int old = local[i]; local[i] = local[j]; local[j] = old; }
                Array.Copy(local, 0, order, outputVertex, local.Length);
                outputVertex += local.Length;
            }
            var inverse = new int[count];
            for (int i = 0; i < count; i++) inverse[order[i]] = i;
            var perVertex = mesh.GetBonesPerVertex().ToArray();
            var weights = mesh.GetAllBoneWeights().ToArray();
            // Raw vertex streams retain every vertex attribute and its exact storage
            // format, including UV3-UV8, packed colors and non-Float32 attributes.
            var streams = new List<byte[]>();
            using (var data = Mesh.AcquireReadOnlyMeshData(mesh))
                for (int stream = 0; stream < mesh.vertexBufferCount; stream++) streams.Add(data[0].GetVertexData<byte>(stream).ToArray());
            for (int stream = 0; stream < streams.Count; stream++)
            {
                    var raw = streams[stream];
                    int stride = mesh.GetVertexBufferStride(stream);
                    var output = new byte[raw.Length];
                    for (int i = 0; i < count; i++) Buffer.BlockCopy(raw, order[i] * stride, output, i * stride, stride);
                    mesh.SetVertexBufferData(output, 0, 0, output.Length, stream, MeshUpdateFlags.DontRecalculateBounds);
            }
            var submeshes = Enumerable.Range(0, mesh.subMeshCount).Select(i => new
            { topology = mesh.GetTopology(i), indices = mesh.GetIndices(i), bounds = mesh.GetSubMesh(i).bounds }).ToArray();
            if (count > 65535 && mesh.indexFormat == IndexFormat.UInt16) mesh.indexFormat = IndexFormat.UInt32;
            mesh.subMeshCount = submeshes.Length;
            for (int i = 0; i < submeshes.Length; i++)
            {
                var sub = submeshes[i];
                mesh.SetIndices(sub.indices.Select(index => inverse[index]).ToArray(), sub.topology, i, false);
                var descriptor = mesh.GetSubMesh(i); descriptor.bounds = sub.bounds;
                mesh.SetSubMesh(i, descriptor, MeshUpdateFlags.DontRecalculateBounds);
            }
            if (perVertex.Length == count && weights.Length > 0)
            {
                var offsets = new int[count + 1];
                for (int i = 0; i < count; i++) offsets[i + 1] = offsets[i] + perVertex[i];
                var outputCounts = new NativeArray<byte>(count, Allocator.Temp);
                var outputWeights = new NativeArray<BoneWeight1>(weights.Length, Allocator.Temp);
                try
                {
                    int position = 0;
                    for (int i = 0; i < count; i++)
                    {
                        int original = order[i]; outputCounts[i] = perVertex[original];
                        for (int j = offsets[original]; j < offsets[original + 1]; j++) outputWeights[position++] = weights[j];
                    }
                    mesh.SetBoneWeights(outputCounts, outputWeights);
                }
                finally { outputCounts.Dispose(); outputWeights.Dispose(); }
            }
            if (mesh.blendShapeCount > 0) ReorderShapeFrames(mesh, order);
        }

        // Read from an independent mesh so we can append each frame immediately.
        // Keeping dense managed arrays for every frame costs 36 bytes per vertex per frame.
        private static void ReorderShapeFrames(Mesh mesh, int[] order)
        {
            var source = UnityEngine.Object.Instantiate(mesh);
            try
            {
                int count = order.Length;
                var positions = new Vector3[count];
                var normals = new Vector3[count];
                var tangents = new Vector3[count];
                var outPositions = new Vector3[count];
                var outNormals = new Vector3[count];
                var outTangents = new Vector3[count];
                mesh.ClearBlendShapes();
                for (int shape = 0; shape < source.blendShapeCount; shape++)
                {
                    string name = source.GetBlendShapeName(shape);
                    int frames = source.GetBlendShapeFrameCount(shape);
                    for (int frame = 0; frame < frames; frame++)
                    {
                        source.GetBlendShapeFrameVertices(shape, frame, positions, normals, tangents);
                        for (int i = 0; i < count; i++)
                        {
                            int original = order[i];
                            outPositions[i] = positions[original];
                            outNormals[i] = normals[original];
                            outTangents[i] = tangents[original];
                        }
                        mesh.AddBlendShapeFrame(name, source.GetBlendShapeFrameWeight(shape, frame),
                            outPositions, outNormals, outTangents);
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(source); }
        }
    }
}
