// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace AvatarTools.Obfuscation.Editor
{
    // Translate connected triangles together. Reducing each vertex modulo one
    // would interpolate through the wrong half of a repeating texture at a cut.
    internal sealed class IslandMeshLayout
    {
        internal readonly Mesh Mesh;
        internal readonly Vector2[] Original;
        private readonly int[] parent;
        private readonly Dictionary<int, Rect> bounds = new Dictionary<int, Rect>();
        internal IEnumerable<Rect> Islands => bounds.Values;

        internal static bool Supports(Mesh mesh)
            => mesh != null && mesh.isReadable && mesh.subMeshCount == 1 && mesh.GetTopology(0) == MeshTopology.Triangles &&
                mesh.vertexCount > 0 && mesh.vertexCount <= 500000 && mesh.GetIndexCount(0) <= 3000000 &&
                mesh.HasVertexAttribute(VertexAttribute.TexCoord0) && mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0) == 2 &&
                mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord0) == VertexAttributeFormat.Float32;

        internal IslandMeshLayout(Mesh mesh)
        {
            Mesh = mesh;
            Original = mesh.uv;
            if (Original.Length != mesh.vertexCount) throw new ArgumentException("Invalid UV count");
            parent = new int[Original.Length];
            for (int i = 0; i < parent.Length; i++) parent[i] = -1;
            var indices = mesh.GetIndices(0);
            for (int i = 0; i < indices.Length; i += 3)
            {
                int a = Find(indices[i]), b = Find(indices[i + 1]), c = Find(indices[i + 2]);
                parent[b] = parent[c] = a;
            }
            for (int i = 0; i < parent.Length; i++)
            {
                if (parent[i] == -1) continue;
                int id = Find(i);
                var p = Original[i];
                if (!(p.x >= 0 && p.x <= 1 && p.y >= 0 && p.y <= 1))
                    throw new ArgumentException("UV0 outside unit square");
                if (!bounds.TryGetValue(id, out var rect)) rect = new Rect(p, Vector2.zero);
                else { rect.min = Vector2.Min(rect.min, p); rect.max = Vector2.Max(rect.max, p); }
                bounds[id] = rect;
            }
        }

        private int Find(int i)
        {
            if (parent[i] == -1) parent[i] = i;
            int root = i;
            while (root != parent[root]) root = parent[root];
            while (i != root) { int next = parent[i]; parent[i] = root; i = next; }
            return root;
        }

        // Updating mesh.uv directly can rebuild a custom or packed layout.
        // Only overwrite the two Float32 components in the existing UV0 stream.
        internal void Write(Vector2[] values) => WriteUv0(Mesh, values);

        internal static void WriteUv0(Mesh mesh, Vector2[] values)
        {
            int stream = mesh.GetVertexAttributeStream(VertexAttribute.TexCoord0);
            int offset = mesh.GetVertexAttributeOffset(VertexAttribute.TexCoord0);
            int stride = mesh.GetVertexBufferStride(stream);
            byte[] bytes;
            using (var data = UnityEngine.Mesh.AcquireReadOnlyMeshData(mesh))
                bytes = data[0].GetVertexData<byte>(stream).ToArray();
            if (values.Length != mesh.vertexCount || bytes.Length != (long)stride * values.Length ||
                offset < 0 || offset + 8 > stride) throw new InvalidOperationException("Unexpected UV stream");
            for (int i = 0; i < values.Length; i++, offset += stride)
            {
                BitConverter.TryWriteBytes(bytes.AsSpan(offset, 4), values[i].x);
                BitConverter.TryWriteBytes(bytes.AsSpan(offset + 4, 4), values[i].y);
            }
            mesh.SetVertexBufferData(bytes, 0, 0, bytes.Length, stream, MeshUpdateFlags.DontRecalculateBounds);
        }

        internal Vector2[] Translate(int axes, int band)
        {
            var result = (Vector2[])Original.Clone();
            for (int i = 0; i < parent.Length; i++)
            {
                if (parent[i] == -1) continue;
                var center = bounds[parent[i]].center;
                if (band >= 0 && ((axes == 1 ? center.y : center.x) < .5f ? 0 : 1) != band) continue;
                if ((axes & 1) != 0) result[i].x += center.x < .5f ? .5f : -.5f;
                if ((axes & 2) != 0) result[i].y += center.y < .5f ? .5f : -.5f;
            }
            return result;
        }
    }
}
