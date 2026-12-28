// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private struct FrameSpan
        {
            public int First, Last;
            public float FirstFactor, LastFactor;
        }

        // Unity interpolates position, normal and tangent deltas independently.
        // There is an implicit zero only before a strictly positive first frame.
        // Do not infer it when the author supplied a zero or negative frame.
        private static bool TryFrameSpan(Mesh mesh, int index, float weight, out FrameSpan span)
        {
            span = default;
            if (!(weight >= 0 && weight <= 100)) return false;
            int count = mesh.GetBlendShapeFrameCount(index);
            float previous = 0;
            bool found = false;
            for (int frame = 0; frame < count; frame++)
            {
                float end = mesh.GetBlendShapeFrameWeight(index, frame);
                if (!(end <= 100 && end - previous >= .0001f)) return false;
                if (!found && weight <= end)
                {
                    found = true;
                    float fraction = (weight - previous) / (end - previous);
                    span.First = span.Last = frame;
                    span.FirstFactor = fraction;
                    if (frame > 0 && weight < end)
                    {
                        span.First = frame - 1;
                        span.FirstFactor = 1f - fraction;
                        span.LastFactor = fraction;
                    }
                }
                previous = end;
            }
            return found;
        }

        private static bool StandardFrame(Mesh mesh, int index) =>
            mesh.GetBlendShapeFrameCount(index) == 1 && mesh.GetBlendShapeFrameWeight(index, 0) == 100f;

        private static bool FloatBakeStreams(Mesh mesh)
        {
            return Supported(VertexAttribute.Position) && Supported(VertexAttribute.Normal) && Supported(VertexAttribute.Tangent);
            bool Supported(VertexAttribute attribute) => !mesh.HasVertexAttribute(attribute) ||
                mesh.GetVertexAttributeFormat(attribute) == VertexAttributeFormat.Float32;
        }

        // Merge only matching frame grids. Summing corresponding deltas then
        // interpolating reproduces the sum of the individual interpolations.
        private static string FrameGrid(Mesh mesh, int index)
        {
            if (StandardFrame(mesh, index)) return "";
            var grid = new StringBuilder();
            for (int i = 0; i < mesh.GetBlendShapeFrameCount(index); i++)
                grid.Append(BitConverter.SingleToInt32Bits(mesh.GetBlendShapeFrameWeight(index, i))).Append('/');
            return grid.ToString();
        }

        private static void BakeFrame(Mesh source, int shape, int frame, float factor, Vector3[] vertices,
            Vector3[] normals, Vector4[] tangents, Vector3[] dv, Vector3[] dn, Vector3[] dt)
        {
            source.GetBlendShapeFrameVertices(shape, frame, dv, dn, dt);
            for (int v = 0; v < vertices.Length; v++)
            {
                vertices[v] += dv[v] * factor;
                if (normals.Length == vertices.Length) normals[v] += dn[v] * factor;
                if (tangents.Length == vertices.Length)
                {
                    var tangent = tangents[v];
                    tangent.x += dt[v].x * factor;
                    tangent.y += dt[v].y * factor;
                    tangent.z += dt[v].z * factor;
                    tangents[v] = tangent;
                }
            }
        }
    }
}
