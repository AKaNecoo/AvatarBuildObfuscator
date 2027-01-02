// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // Run after the complete group has been chosen. Keep members classified
        // as merged and only classify a proven zero output as an empty shape.
        private void PruneCancelledGroups(SkinnedMeshRenderer renderer, Mesh mesh, string[] shapeNames, float[] weights,
            bool[] empty, Dictionary<int, List<int>> merges, Dictionary<int, float> scales, HashSet<int> mergedAway,
            (Vector3[] p, Vector3[] n, Vector3[] t) sum, (Vector3[] p, Vector3[] n, Vector3[] t) input)
        {
            if (!HasSimpleShapeDrivers(renderer, shapeNames) || !shapeCurves.TryGetValue(renderer, out var curves)) return;
            var candidates = new List<int>();
            foreach (var pair in merges)
            {
                int leader = pair.Key;
                // Never extrapolate a cancellation proof to scaled drives or
                // resampled frame grids, even when their sampled poses agree.
                int frames = mesh.GetBlendShapeFrameCount(leader);
                if (frames == 0 || pair.Value.Count == 0 || scales != null && scales.ContainsKey(leader)) continue;
                if (pair.Value.Any(i => weights[i] != weights[leader] || scales != null && scales.ContainsKey(i) ||
                    mesh.GetBlendShapeFrameCount(i) != frames)) continue;
                if (CancelsExactly(leader, pair.Value, frames)) candidates.Add(leader);
            }
            if (candidates.Count == 0) return;

            // An animated shape is never frozen. Other provisional removals
            // cannot vouch for one another's duration. Reserve a leader if
            // needed, then later groups can safely rely on that surviving curve.
            var stable = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < shapeNames.Length; i++)
                if (!empty[i] && !mergedAway.Contains(i) && !string.IsNullOrEmpty(shapeNames[i])) stable.Add(shapeNames[i]);
            foreach (int leader in candidates) stable.Remove(shapeNames[leader]);
            var byName = curves.ToLookup(c => c.Name, StringComparer.Ordinal);
            candidates.Sort();
            foreach (int leader in candidates)
            {
                string name = shapeNames[leader];
                var uses = byName[name];
                if (uses.Any() && uses.All(c => CanRemoveCancelledCurve(c, renderer, stable))) empty[leader] = true;
                else stable.Add(name);
            }

            bool CancelsExactly(int leader, List<int> members, int frames)
            {
                for (int f = 0; f < frames; f++)
                {
                    float weight = mesh.GetBlendShapeFrameWeight(leader, f);
                    mesh.GetBlendShapeFrameVertices(leader, f, sum.p, sum.n, sum.t);
                    for (int m = 0; m < members.Count; m++)
                    {
                        int i = members[m];
                        if (mesh.GetBlendShapeFrameWeight(i, f) != weight) return false;
                        mesh.GetBlendShapeFrameVertices(i, f, input.p, input.n, input.t);
                        // Most pairs do not cancel. Stop at the first residual
                        // instead of accumulating a whole frame just to rescan it.
                        if (m == members.Count - 1)
                        {
                            for (int v = 0; v < sum.p.Length; v++)
                                if (!ExactZero(sum.p[v] + input.p[v]) || !ExactZero(sum.n[v] + input.n[v]) ||
                                    !ExactZero(sum.t[v] + input.t[v])) return false;
                            break;
                        }
                        for (int v = 0; v < sum.p.Length; v++)
                            if (!AccumulateExactly(ref sum.p[v], input.p[v]) ||
                                !AccumulateExactly(ref sum.n[v], input.n[v]) ||
                                !AccumulateExactly(ref sum.t[v], input.t[v])) return false;
                    }
                }
                return true;
            }
        }

        // A rounded intermediate sum can swallow a tiny residual before a
        // later input cancels it. Require recovery of both operands at every
        // intermediate addition. NaNs fail equality.
        private static bool AccumulateExactly(ref Vector3 a, Vector3 b)
        {
            var result = a + b;
            if ((double)result.x - a.x != b.x || (double)result.x - b.x != a.x ||
                (double)result.y - a.y != b.y || (double)result.y - b.y != a.y ||
                (double)result.z - a.z != b.z || (double)result.z - b.z != a.z) return false;
            a = result;
            return true;
        }

        private bool CanRemoveCancelledCurve(ShapeCurve item, SkinnedMeshRenderer renderer, HashSet<string> stable)
        {
            var site = clips[item.Site];
            var clip = site.Clip;
            float end = clip.length;
            if (item.Ambiguous || item.Binding.isDiscreteCurve || clip.legacy || !(end > 0f) || float.IsInfinity(end)) return false;
            var drive = AnimationUtility.GetEditorCurve(clip, item.Binding);
            if (drive == null || drive.length == 0) return false;
            foreach (var key in drive.keys)
                if (!(key.time >= 0f && key.time <= end) || !Finite(new Vector3(key.value, key.inTangent, key.outTangent)) ||
                    !Finite(new Vector3(key.inWeight, key.outWeight, 0f))) return false;

            // Events and explicit clip settings are not evidence of a surviving
            // timeline. A real curve must still span the full clip at this site,
            // preserving normalized transition/exit times and event placement.
            var bindings = ReadBindings(clip);
            foreach (var binding in bindings.Floats)
            {
                if (IsShapeBinding(binding))
                {
                    if (!stable.Contains(binding.propertyName.Substring(11))) continue;
                    var targets = ResolveRenderers(site.Root, binding.path);
                    if (targets.Count() != 1 || targets.First() != renderer) continue;
                }
                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                if (curve != null && curve.length > 0 && curve[0].time == 0f && curve[curve.length - 1].time == end) return true;
            }
            foreach (var binding in bindings.Objects)
            {
                var keys = AnimationUtility.GetObjectReferenceCurve(clip, binding);
                if (keys == null || keys.Length == 0 || keys[0].time != 0f) continue;
                // A PPtr track can include a complete display frame after the
                // last key. Ask Unity for that track's standalone duration.
                if (keys[keys.Length - 1].time < drive[drive.length - 1].time) continue;
                var timing = new AnimationClip { frameRate = clip.frameRate };
                try
                {
                    AnimationUtility.SetObjectReferenceCurve(timing, binding, keys);
                    if (timing.length == end) return true;
                }
                finally { UnityEngine.Object.DestroyImmediate(timing); }
            }
            return false;
        }
    }
}
