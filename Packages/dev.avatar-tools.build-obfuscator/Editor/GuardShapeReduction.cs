// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

        private void CollectShapeCurves(int siteIndex)
        {
            var site = clips[siteIndex];
            bool proxy = IsProxy(site.Clip);
            foreach (var binding in ReadBindings(site.Clip).Floats)
            {
                TrackVertexIdCurve(site.Root, binding);
                if (!IsShapeBinding(binding)) continue;
                string name = binding.propertyName.Substring(11);
                var targets = ResolveRenderers(site.Root, binding.path);
                bool ambiguous = targets.Count() != 1;
                foreach (var renderer in targets)
                {
                    Mark(animated, renderer, name);
                    if (settings.AuditBuild) TraceShapeCurve(renderer, name, siteIndex, proxy, ambiguous);
                    if (proxy) Mark(fixedShapeNames, renderer, name);
                    if (unknownDriver || (!settings.PruneEmptyShapes && !settings.MergeShapes)) continue;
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
            out bool[] empty, out Dictionary<int, List<int>> merges, Dictionary<int, float> scales)
        {
            empty = new bool[shapeNames.Length]; merges = new Dictionary<int, List<int>>();
            if (unknownDriver || (!settings.PruneEmptyShapes && !settings.MergeShapes)) return;
            if (settings.PruneEmptyShapes)
            {
                string key = null;
                int[] hints = null;
                bool checkedCache = false, changed = false;
                var dv = new Vector3[mesh.vertexCount]; var dn = new Vector3[mesh.vertexCount]; var dt = new Vector3[mesh.vertexCount];
                for (int i = 0; i < shapeNames.Length; i++)
                {
                    if (ProtectedShape(renderer, shapeNames[i]) || float.IsNaN(weights[i]) || float.IsInfinity(weights[i])) continue;
                    int frames = mesh.GetBlendShapeFrameCount(i);
                    bool zero = frames > 0;
                    for (int f = 0; zero && f < frames; f++)
                    {
                        mesh.GetBlendShapeFrameVertices(i, f, dv, dn, dt);
                        // A hint can only prove that the current frame is non-empty.
                        // Never remove a shape without verifying every vertex of every frame.
                        int hinted = hints == null || hints[i] <= 0 ? -1 : hints[i] - 1;
                        if ((uint)hinted < (uint)dv.Length &&
                            !(ExactZero(dv[hinted]) && ExactZero(dn[hinted]) && ExactZero(dt[hinted])))
                        {
                            report.ShapeHintHits++;
                            zero = false;
                            break;
                        }
                        for (int v = 0; v < dv.Length; v++)
                        {
                            if (ExactZero(dv[v]) && ExactZero(dn[v]) && ExactZero(dt[v])) continue;
                            zero = false;
                            // Dense shapes often prove non-empty at vertex zero. Avoid
                            // all disk I/O until at least one scan has been expensive.
                            if (!checkedCache && v >= 512 && shapeNames.Length > i + 1)
                            {
                                checkedCache = true;
                                key = Cache.ShapeKey(mesh, shapeNames);
                                if (key != null) hints = Cache.Read(key, shapeNames.Length) ?? new int[shapeNames.Length];
                            }
                            if (hints != null && hints[i] != v + 1) { hints[i] = v + 1; changed = true; }
                            break;
                        }
                    }
                    empty[i] = zero;
                    if (zero && hints != null && hints[i] != 0) { hints[i] = 0; changed = true; }
                }
                if (changed) Cache.Write(key, hints);
            }
            if ((!settings.MergeShapes && !empty.Any(x => x)) || !shapeCurves.TryGetValue(renderer, out var curves)) return;

            var blocked = new HashSet<string>(StringComparer.Ordinal);
            var drives = scales != null && CanScaleDrives(renderer, shapeNames)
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
            if (drives != null) FoldProportionalDrives(shapeNames, weights, leaders, drives, merges, scales);
        }

        private static bool ExactZero(in Vector3 v) => v.x == 0f && v.y == 0f && v.z == 0f;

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
                if (drives != null)
                {
                    if (!drives.TryGetValue(item.Name, out var drive)) drives[item.Name] = drive = new ScaledDrive();
                    drive.Add(item.Site, curve);
                }
                if (!signatures.TryGetValue(item.Name, out var text)) signatures[item.Name] = text = new StringBuilder();
                text.Append(item.Site).Append(':').Append(CurveFingerprint(curve)).Append(';');
            }
            return signatures.ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.Ordinal);
        }

        private static string CurveFingerprint(AnimationCurve curve, int factor = 1)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            using (var sha = SHA256.Create())
            {
                writer.Write((int)curve.preWrapMode); writer.Write((int)curve.postWrapMode);
                foreach (var key in curve.keys)
                {
                    writer.Write(key.time); writer.Write(key.value * factor); writer.Write(key.inTangent * factor); writer.Write(key.outTangent * factor);
                    writer.Write(key.inWeight); writer.Write(key.outWeight); writer.Write((int)key.weightedMode);
                }
                writer.Flush(); return Convert.ToBase64String(sha.ComputeHash(stream.ToArray()));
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
