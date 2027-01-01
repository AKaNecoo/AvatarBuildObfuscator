// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private enum ShapeRemoval { Empty, Merged }
        private readonly Dictionary<SkinnedMeshRenderer, Dictionary<string, ShapeRemoval>> removedShapeCurves =
            new Dictionary<SkinnedMeshRenderer, Dictionary<string, ShapeRemoval>>();
        private readonly Dictionary<SkinnedMeshRenderer, HashSet<string>> fixedShapeNames = new Dictionary<SkinnedMeshRenderer, HashSet<string>>();

        // Animator float parameters can also start with "blendShape.".
        internal static bool IsShapeBinding(EditorCurveBinding binding) =>
            binding.type == typeof(SkinnedMeshRenderer) && binding.propertyName.StartsWith("blendShape.", StringComparison.Ordinal);

        // Index once per build while collecting ordinary usage. The same clip can
        // target different renderers when reused by multiple nested Animators.
        private readonly Dictionary<SkinnedMeshRenderer, List<ShapeCurve>> shapeCurves =
            new Dictionary<SkinnedMeshRenderer, List<ShapeCurve>>();

        private struct ShapeCurve
        {
            public int Site;
            public EditorCurveBinding Binding;
            public string Name;
            public bool Ambiguous;
        }

        private void CollectShapeCurves(int siteIndex, SourceBindings bindings)
        {
            var site = clips[siteIndex];
            bool proxy = bindings.Proxy;
            foreach (var binding in bindings.Floats)
            {
                TrackVertexIdCurve(site.Root, binding);
                if (settings.BakeConstantDrives) CheckIndexedShapeDriver(site.Root, binding);
                if (!IsShapeBinding(binding))
                {
                    // An indexed weight curve cannot be remapped by the name-based writer.
                    if (settings.DeepAccessoryShapes && settings.AccessoryNames.Count != 0 &&
                        binding.type == typeof(SkinnedMeshRenderer) &&
                        binding.propertyName.StartsWith("m_BlendShapeWeights", StringComparison.Ordinal))
                        foreach (var renderer in ResolveRenderers(site.Root, binding.path))
                            uncertainAccessoryBindings.Add(renderer);
                    continue;
                }
                string name = binding.propertyName.Substring(11);
                var targets = ResolveRenderers(site.Root, binding.path);
                bool ambiguous = targets.Count() != 1;
                foreach (var renderer in targets)
                {
                    if (settings.DeepAccessoryShapes && (ambiguous || binding.isDiscreteCurve || string.IsNullOrEmpty(name)))
                        uncertainAccessoryBindings.Add(renderer);
                    Mark(animated, renderer, name);
                    if (settings.AuditBuild) TraceShapeCurve(renderer, name, siteIndex, proxy, ambiguous);
                    if (proxy) Mark(fixedShapeNames, renderer, name);
                    if (unknownDriver || (!settings.PruneEmptyShapes && !settings.MergeShapes && !settings.BakeConstantDrives)) continue;
                    if (!shapeCurves.TryGetValue(renderer, out var list))
                        shapeCurves.Add(renderer, list = new List<ShapeCurve>());
                    list.Add(new ShapeCurve { Site = siteIndex, Binding = binding, Name = name, Ambiguous = ambiguous || proxy });
                }
            }
        }

        private bool ProtectedShape(SkinnedMeshRenderer renderer, string name) => settings.PreserveShapes.Contains(name) ||
            settings.ModeFor(renderer) == ProtectionMode.Conservative && CompatibilityShape(name) ||
            fixedShapeNames.TryGetValue(renderer, out var fixedNames) && fixedNames.Contains(name) ||
            nativeShapes.TryGetValue(renderer, out var native) && native.Contains(name);

        private void PlanShapeReductions(SkinnedMeshRenderer renderer, Mesh mesh, string[] shapeNames, float[] weights,
            out bool[] empty, out Dictionary<int, List<int>> merges, Dictionary<int, float> scales, Dictionary<int, float[]> mixedGrids)
        {
            empty = new bool[shapeNames.Length]; merges = new Dictionary<int, List<int>>();
            if (unknownDriver || (!settings.PruneEmptyShapes && !settings.MergeShapes)) return;
            if (settings.PruneEmptyShapes)
            {
                string key = null;
                int[] hints = null;
                bool checkedCache = false, changed = false;
                int vertexCount = mesh.vertexCount;
                Vector3[] dv = null, dn = null, dt = null;
                for (int i = 0; i < shapeNames.Length; i++)
                {
                    if (ProtectedShape(renderer, shapeNames[i]) || float.IsNaN(weights[i]) || float.IsInfinity(weights[i])) continue;
                    int frames = mesh.GetBlendShapeFrameCount(i);
                    if (frames <= 0) continue;
                    if (dv == null)
                    {
                        dv = new Vector3[vertexCount]; dn = new Vector3[vertexCount]; dt = new Vector3[vertexCount];
                    }
                    // One positive, 1-based index into the frame-major layout. A hit
                    // on a late frame avoids expanding all preceding empty frames.
                    int hint = hints == null ? 0 : hints[i];
                    int hintedFrame = hint > 0 && vertexCount > 0 ? (hint - 1) / vertexCount : -1;
                    if (hintedFrame >= frames) hintedFrame = -1;
                    bool zero = true;
                    for (int pass = 0; pass < frames; pass++)
                    {
                        // Visit the suggested frame first, then every other frame once.
                        int f = pass;
                        if (hintedFrame > 0 && pass <= hintedFrame) f = pass == 0 ? hintedFrame : pass - 1;
                        mesh.GetBlendShapeFrameVertices(i, f, dv, dn, dt);
                        if (f == hintedFrame)
                        {
                            int v = (hint - 1) % vertexCount;
                            if (!ExactZero(dv[v]) || !ExactZero(dn[v]) || !ExactZero(dt[v]))
                            {
                                report.ShapeHintHits++;
                                zero = false;
                                break;
                            }
                        }
                        // A miss must examine the entire live frame, including the
                        // hinted frame. No removal decision is ever read from disk.
                        int index = FirstShapeDelta(dv, dn, dt);
                        if (index < 0) continue;
                        zero = false;
                        // Dense shapes still incur no cache lookup.
                        if (!checkedCache && index >= 512 && shapeNames.Length > i + 1)
                        {
                            checkedCache = true;
                            key = Cache.ShapeKey(mesh, shapeNames);
                            if (key != null) hints = Cache.Read(key, shapeNames.Length) ?? new int[shapeNames.Length];
                        }
                        if (hints != null)
                        {
                            long location = (long)f * vertexCount + index + 1;
                            int next = location <= int.MaxValue ? (int)location : 0;
                            if (hints[i] != next) { hints[i] = next; changed = true; }
                        }
                        break;
                    }
                    empty[i] = zero;
                    if (zero && hints != null && hints[i] != 0) { hints[i] = 0; changed = true; }
                }
                if (changed) Cache.Write(key, hints);
            }
            if ((!settings.MergeShapes && !empty.Any(x => x)) || !shapeCurves.TryGetValue(renderer, out var curves)) return;

            var blocked = new HashSet<string>(StringComparer.Ordinal);
            var drives = settings.MergeShapes && (scales != null || Enumerable.Range(0, shapeNames.Length).Any(i => mesh.GetBlendShapeFrameCount(i) > 1))
                && HasSimpleShapeDrivers(renderer, shapeNames)
                ? new Dictionary<string, ScaledDrive>(StringComparer.Ordinal) : null;
            var signatures = ShapeDriveSignatures(curves, blocked, drives);
            for (int i = 0; i < empty.Length; i++) if (blocked.Contains(shapeNames[i])) empty[i] = false;
            if (!settings.MergeShapes || AmbiguousShapePath(renderer.transform)) return;

            // Group in source order so the first eligible member keeps its curve.
            var leaders = new Dictionary<(float weight, string signature, string frames), int>();
            for (int i = 0; i < shapeNames.Length; i++)
            {
                string name = shapeNames[i];
                if (empty[i] || blocked.Contains(name) || ProtectedShape(renderer, name) ||
                    (!StandardFrame(mesh, i) && PotentialFaceDrive(name)) ||
                    !TryFrameSpan(mesh, i, weights[i], out _) || !signatures.TryGetValue(name, out var signature)) continue;
                var key = (weights[i], signature, FrameGrid(mesh, i));
                if (!leaders.TryGetValue(key, out int leader)) { leaders.Add(key, i); continue; }
                if (!merges.TryGetValue(leader, out var members)) merges.Add(leader, members = new List<int>());
                members.Add(i);
            }
            if (scales != null && drives != null) FoldProportionalDrives(shapeNames, weights, leaders, drives, merges, scales);
            if (drives != null && leaders.Count > 1 && leaders.Keys.Any(k => k.frames.Length != 0))
                FoldFrameGrids(mesh, shapeNames, leaders, merges, scales, mixedGrids, drives);
        }

        private static bool ExactZero(in Vector3 v) => v.x == 0f && v.y == 0f && v.z == 0f;

        private static int FirstShapeDelta(Vector3[] dv, Vector3[] dn, Vector3[] dt)
        {
            if (dv.Length > 0 && (!ExactZero(dv[0]) || !ExactZero(dn[0]) || !ExactZero(dt[0]))) return 0;
            int v = 0;
            if (dv.Length >= 512 && Marshal.SizeOf<Vector3>() == 12)
            {
                // Two Vector3s occupy three 64-bit words. Skip only pairs of
                // signed zeros across all nine channels. Check everything else
                // with the same float comparisons as the scalar tail.
                var positions = MemoryMarshal.Cast<Vector3, ulong>(dv.AsSpan());
                var normals = MemoryMarshal.Cast<Vector3, ulong>(dn.AsSpan());
                var tangents = MemoryMarshal.Cast<Vector3, ulong>(dt.AsSpan());
                for (int j = 0; v + 1 < dv.Length; v += 2, j += 3)
                {
                    ulong bits = positions[j] | positions[j + 1] | positions[j + 2] |
                        normals[j] | normals[j + 1] | normals[j + 2] |
                        tangents[j] | tangents[j + 1] | tangents[j + 2];
                    if ((bits & 0x7fffffff7fffffffUL) != 0) break;
                }
            }
            for (; v < dv.Length; v++)
                if (!ExactZero(dv[v]) || !ExactZero(dn[v]) || !ExactZero(dt[v])) return v;
            return -1;
        }

        private Dictionary<string, string> ShapeDriveSignatures(List<ShapeCurve> curves, HashSet<string> blocked,
            Dictionary<string, ScaledDrive> drives)
        {
            var signatures = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
            foreach (var item in curves)
            {
                if (item.Ambiguous || item.Binding.isDiscreteCurve) { blocked.Add(item.Name); continue; }
                var curve = AnimationUtility.GetEditorCurve(clips[item.Site].Clip, item.Binding);
                if (curve == null) { blocked.Add(item.Name); continue; }
                if (!settings.MergeShapes) continue;
                // AnimationCurve.keys copies every key. Use one snapshot for validation
                // and both exact and proportional comparisons at each clip site.
                var keys = curve.keys;
                if (drives != null)
                {
                    if (!drives.TryGetValue(item.Name, out var drive)) drives[item.Name] = drive = new ScaledDrive();
                    drive.Add(item.Site, curve, keys);
                }
                if (!signatures.TryGetValue(item.Name, out var text)) signatures[item.Name] = text = new StringBuilder();
                text.Append(item.Site).Append(':').Append(CurveFingerprint(curve, keys)).Append(';');
            }
            return signatures.ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.Ordinal);
        }

        private static string CurveFingerprint(AnimationCurve curve, Keyframe[] keys)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            using (var sha = SHA256.Create())
            {
                writer.Write((int)curve.preWrapMode); writer.Write((int)curve.postWrapMode);
                foreach (var key in keys)
                {
                    writer.Write(key.time); writer.Write(key.value); writer.Write(key.inTangent); writer.Write(key.outTangent);
                    writer.Write(key.inWeight); writer.Write(key.outWeight); writer.Write((int)key.weightedMode);
                }
                writer.Flush(); return Convert.ToBase64String(sha.ComputeHash(stream.GetBuffer(), 0, (int)stream.Length));
            }
        }

        private bool RemoveShapeBinding(EditorCurveBinding binding, Transform relativeRoot)
        {
            if (removedShapeCurves.Count == 0 || !IsShapeBinding(binding)) return false;
            var targets = ResolveRenderers(relativeRoot, sdkResourceCompletion ? MapPath(binding.path, relativeRoot) : binding.path);
            if (targets.Count() != 1 || !removedShapeCurves.TryGetValue(targets.First(), out var removed) ||
                !removed.TryGetValue(binding.propertyName.Substring(11), out var reason)) return false;
            if (reason == ShapeRemoval.Empty) report.RemovedEmptyShapeCurves++;
            else report.RemovedMergedShapeCurves++;
            return true;
        }
    }
}
