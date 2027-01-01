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

        private static int[] VertexOrder(int count, int seed)
        {
            var random = new System.Random(seed);
            // Preserve short runs of source vertices for bundle compression while
            // randomizing both the runs and every vertex within each run.
            const int blockSize = 128;
            var blocks = new int[(count + blockSize - 1) / blockSize];
            for (int i = 0; i < blocks.Length; i++) blocks[i] = i;
            for (int i = blocks.Length - 1; i > 0; i--)
            { int j = random.Next(i + 1); int old = blocks[i]; blocks[i] = blocks[j]; blocks[j] = old; }
            var order = new int[count];
            int outputVertex = 0;
            foreach (int block in blocks)
            {
                int start = block * blockSize;
                int length = Math.Min(blockSize, count - start);
                for (int i = 0; i < length; i++) order[outputVertex + i] = start + i;
                // Shuffle the final slice directly, consuming the same random draws as before.
                for (int i = length - 1; i > 0; i--)
                {
                    int a = outputVertex + i, b = outputVertex + random.Next(i + 1);
                    int old = order[a]; order[a] = order[b]; order[b] = old;
                }
                outputVertex += length;
            }
            return order;
        }

        private void ReorderMesh(Mesh mesh)
        {
            int count = mesh.vertexCount;
            var order = VertexOrder(count, names.NextSeed());
            BuildComparison.RecordVertexOrder(mesh, order);
            var scratch = new int[count];
            // These two views belong to the mesh. Gather into independent buffers
            // before the first vertex/index write can invalidate either view.
            var perVertex = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            if (perVertex.Length == count && weights.Length > 0)
            {
                using (var counts = new NativeArray<byte>(count, Allocator.Temp))
                using (var reordered = new NativeArray<BoneWeight1>(weights.Length, Allocator.Temp))
                {
                    GatherSkinning(order, scratch, perVertex, weights, counts, reordered);
                    WriteReorderedGeometry(mesh, order, scratch);
                    mesh.SetBoneWeights(counts, reordered);
                }
            }
            else WriteReorderedGeometry(mesh, order, scratch);
            if (mesh.blendShapeCount > 0) ReorderShapeFrames(mesh, order);
        }

        private static void GatherSkinning(int[] order, int[] offsets, NativeArray<byte> perVertex,
            NativeArray<BoneWeight1> weights, NativeArray<byte> counts, NativeArray<BoneWeight1> reordered)
        {
            int offset = 0;
            for (int i = 0; i < order.Length; i++)
            {
                offsets[i] = offset;
                offset += perVertex[i];
            }
            int position = 0;
            for (int i = 0; i < order.Length; i++)
            {
                int original = order[i], start = offsets[original];
                byte length = perVertex[original];
                counts[i] = length;
                for (int j = 0; j < length; j++) reordered[position++] = weights[start + j];
            }
        }

        private static void WriteReorderedGeometry(Mesh mesh, int[] order, int[] inverse)
        {
            int count = order.Length;
            // The old skinning offsets are no longer needed. Reuse that storage for the inverse.
            for (int i = 0; i < count; i++) inverse[order[i]] = i;
            // GetIndices includes baseVertex and returns a private copy. Resolve every
            // submesh before changing the index format, which clears all submeshes.
            var submeshes = new (MeshTopology topology, int[] indices, Bounds bounds)[mesh.subMeshCount];
            for (int i = 0; i < submeshes.Length; i++)
            {
                var indices = mesh.GetIndices(i);
                for (int j = 0; j < indices.Length; j++) indices[j] = inverse[indices[j]];
                submeshes[i] = (mesh.GetTopology(i), indices, mesh.GetSubMesh(i).bounds);
            }
            ReorderVertexStreams(mesh, order);
            if (count > 65535 && mesh.indexFormat == IndexFormat.UInt16) mesh.indexFormat = IndexFormat.UInt32;
            mesh.subMeshCount = submeshes.Length;
            for (int i = 0; i < submeshes.Length; i++)
            {
                var sub = submeshes[i];
                mesh.SetIndices(sub.indices, sub.topology, i, false);
                var descriptor = mesh.GetSubMesh(i); descriptor.bounds = sub.bounds;
                mesh.SetSubMesh(i, descriptor, MeshUpdateFlags.DontRecalculateBounds);
            }
        }

        private static void ReorderVertexStreams(Mesh mesh, int[] order)
        {
            // Keep only the reordered bytes. The read-only snapshot must be released
            // before any mesh write. Large streams should not fill the frame allocator.
            var streams = new NativeArray<byte>[mesh.vertexBufferCount];
            try
            {
                using (var data = Mesh.AcquireReadOnlyMeshData(mesh))
                    for (int stream = 0; stream < streams.Length; stream++)
                    {
                        var raw = data[0].GetVertexData<byte>(stream);
                        int stride = mesh.GetVertexBufferStride(stream);
                        var output = streams[stream] = new NativeArray<byte>(raw.Length, Allocator.Persistent);
                        for (int i = 0; i < order.Length; i++)
                            NativeArray<byte>.Copy(raw, order[i] * stride, output, i * stride, stride);
                    }
                for (int stream = 0; stream < streams.Length; stream++)
                {
                    var output = streams[stream];
                    mesh.SetVertexBufferData(output, 0, 0, output.Length, stream, MeshUpdateFlags.DontRecalculateBounds);
                }
            }
            finally
            {
                for (int stream = 0; stream < streams.Length; stream++)
                    if (streams[stream].IsCreated) streams[stream].Dispose();
            }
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
