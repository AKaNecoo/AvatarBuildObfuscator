// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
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

        // Keep the direct, frame-for-frame path for identical grids.
        private static string FrameGrid(Mesh mesh, int index)
        {
            if (StandardFrame(mesh, index)) return "";
            var grid = new StringBuilder();
            for (int i = 0; i < mesh.GetBlendShapeFrameCount(index); i++)
                grid.Append(BitConverter.SingleToInt32Bits(mesh.GetBlendShapeFrameWeight(index, i))).Append('/');
            return grid.ToString();
        }

        // Run after proportional folding. Neither side of a scaled group may be
        // resampled, including a standard single-frame leader with scaled inputs.
        private static void FoldFrameGrids(Mesh mesh, string[] names,
            Dictionary<(float weight, string signature, string frames), int> leaders,
            Dictionary<int, List<int>> merges, Dictionary<int, float> scales, Dictionary<int, float[]> mixedGrids,
            Dictionary<string, ScaledDrive> drives)
        {
            // Outside the authored frame range Unity can extrapolate using the last
            // segment. Inserting a different last interval changes that extrapolation.
            bool Eligible(int i) => mesh.GetBlendShapeFrameWeight(i, mesh.GetBlendShapeFrameCount(i) - 1) == 100f &&
                drives.TryGetValue(names[i], out var drive) && drive.Supported &&
                !PotentialFaceDrive(names[i]) && (scales == null || !scales.ContainsKey(i));
            var groups = leaders.Where(p => Eligible(p.Value) &&
                    (!merges.TryGetValue(p.Value, out var siblings) || siblings.All(Eligible)))
                .GroupBy(p => (p.Key.weight, p.Key.signature), p => p.Value);
            foreach (var group in groups)
            {
                if (group.Count() < 2) continue;
                var inputs = new List<int>();
                foreach (int i in group)
                {
                    inputs.Add(i);
                    if (merges.TryGetValue(i, out var siblings)) inputs.AddRange(siblings);
                }
                var grid = UnionFrameGrid(mesh, inputs);
                if (grid == null) continue; // Keep any smaller, equal-grid merges intact.
                inputs.Sort();
                int leader = inputs[0];
                inputs.RemoveAt(0);
                foreach (int i in group) merges.Remove(i);
                merges.Add(leader, inputs);
                mixedGrids.Add(leader, grid);
            }
        }

        private static float[] UnionFrameGrid(Mesh mesh, List<int> inputs)
        {
            // Bound both the output grid and the work for many sparse shapes.
            var knots = new SortedSet<float>();
            long frames = 0;
            foreach (int i in inputs)
            {
                int count = mesh.GetBlendShapeFrameCount(i);
                frames += count;
                for (int f = 0; f < count; f++)
                    if (knots.Add(mesh.GetBlendShapeFrameWeight(i, f)) && knots.Count > 32) return null;
            }
            if ((long)knots.Count * inputs.Count > 2 * frames) return null;
            float previous = 0;
            foreach (float knot in knots)
            {
                if (knot - previous < .0001f) return null;
                previous = knot;
            }
            return knots.ToArray();
        }

        // Between consecutive union knots each input is linear. Sum its value
        // at the knots, using the same implicit zero as fixed-pose baking.
        private static void AddFrameSample(Mesh source, int shape, float weight, Vector3[] dv, Vector3[] dn,
            Vector3[] dt, Vector3[] ov, Vector3[] on, Vector3[] ot)
        {
            if (!TryFrameSpan(source, shape, weight, out var span))
                throw new InvalidOperationException("Invalid synchronized frame range");
            Add(span.First, span.FirstFactor);
            if (span.Last != span.First) Add(span.Last, span.LastFactor);

            void Add(int frame, float factor)
            {
                source.GetBlendShapeFrameVertices(shape, frame, ov, on, ot);
                for (int v = 0; v < dv.Length; v++)
                {
                    dv[v] += ov[v] * factor;
                    dn[v] += on[v] * factor;
                    dt[v] += ot[v] * factor;
                }
            }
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
