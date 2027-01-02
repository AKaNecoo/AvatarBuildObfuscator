// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // A proportional drive is only useful when it can be recognized across
        // every clip site. Never infer a ratio from a few sampled poses.
        private sealed class ScaledDrive
        {
            public float Peak;
            public bool Supported = true;
            // Reuse the keys already read for exact merging, without constructing
            // a separate animation fingerprint for every possible multiplier.
            private readonly List<(int site, WrapMode pre, WrapMode post, Keyframe[] keys)> sites =
                new List<(int, WrapMode, WrapMode, Keyframe[])>();

            public void Add(int site, AnimationCurve curve, Keyframe[] keys)
            {
                if (!Supported) return;
                if (keys.Length == 0 || sites.Count > 0 && sites[sites.Count - 1].site >= site)
                { Supported = false; return; }
                for (int i = 0; i < keys.Length; i++)
                {
                    var key = keys[i];
                    if (key.weightedMode != WeightedMode.None || !(key.value >= 0f && key.value <= 100f) ||
                        !Finite(new Vector3(key.time, key.inTangent, key.outTangent)) ||
                        !Finite(new Vector3(key.inWeight, key.outWeight, 0)))
                    { Supported = false; return; }
                    Peak = Mathf.Max(Peak, key.value);
                    if (i == 0) continue;
                    // Bound both cubic Bezier handles of the unweighted Hermite segment.
                    // This rejects overshoots even when both keys are in range.
                    var prev = keys[i - 1];
                    double duration = (double)key.time - prev.time;
                    if (!(duration > 0) || duration > float.MaxValue ||
                        !HandleInRange(prev.value, duration * prev.outTangent) ||
                        !HandleInRange(key.value, -duration * key.inTangent))
                    { Supported = false; return; }
                }
                sites.Add((site, curve.preWrapMode, curve.postWrapMode, keys));
            }

            // Check the offset before adding the endpoint, so a small overshoot
            // at 100 cannot round back to an apparently safe control point.
            private static bool HandleInRange(float value, double tripleOffset) =>
                tripleOffset >= -3d * value && tripleOffset <= 3d * (100d - value);

            // A binary32 value times an integer up to 100 is exact in binary64.
            // Multiplication in float could instead round a near miss into a match.
            public (double peak, double weight, int firstSite, int count) Lookup(float weight, int factor) =>
                ((double)Peak * factor, (double)weight * factor, sites[0].site, sites.Count);

            public bool Matches(ScaledDrive larger, int factor)
            {
                if (sites.Count != larger.sites.Count) return false;
                for (int i = 0; i < sites.Count; i++)
                {
                    var a = sites[i];
                    var b = larger.sites[i];
                    if (a.site != b.site || a.pre != b.pre || a.post != b.post || a.keys.Length != b.keys.Length)
                        return false;
                    for (int j = 0; j < a.keys.Length; j++)
                    {
                        var x = a.keys[j];
                        var y = b.keys[j];
                        if (x.time != y.time || x.inWeight != y.inWeight || x.outWeight != y.outWeight ||
                            (double)x.value * factor != y.value || (double)x.inTangent * factor != y.inTangent ||
                            (double)x.outTangent * factor != y.outTangent) return false;
                    }
                }
                return true;
            }
        }

        private bool HasSimpleShapeDrivers(SkinnedMeshRenderer renderer, string[] names)
        {
            if (unknownDriver || nativeShapes.ContainsKey(renderer) ||
                renderer.GetComponent<Cloth>() != null || AmbiguousShapePath(renderer.transform)) return false;
            var descriptor = root.GetComponent<VRCAvatarDescriptor>();
            if (descriptor != null && (descriptor.VisemeSkinnedMesh == renderer ||
                descriptor.customEyeLookSettings.eyelidsSkinnedMesh == renderer)) return false;
            return !names.Any(PotentialFaceDrive);
        }

        private static bool PotentialFaceDrive(string name)
        {
            if (CompatibilityShape(name)) return true;
            foreach (var prefix in FaceShapePrefixes)
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static readonly string[] FaceShapePrefixes =
            { "vrc.", "vrcft", "VRCFaceTracking", "FT/", "v2/", "eye", "jaw", "mouth", "brow", "nose", "cheek", "tongue" };

        private static void FoldProportionalDrives(string[] names, float[] weights,
            Dictionary<(float weight, string signature, string frames), int> leaders,
            Dictionary<string, ScaledDrive> drives, Dictionary<int, List<int>> merges, Dictionary<int, float> scales)
        {
            // Only surviving curves enter the index. Always prefer the largest
            // supported motion, never a chain of rounded reciprocal scales.
            const int maxFactor = 100;
            var available = new Dictionary<(double peak, double weight, int firstSite, int count), List<int>>();
            var candidates = leaders.Where(p => p.Key.frames.Length == 0 && drives.TryGetValue(names[p.Value], out var d) &&
                d.Supported && d.Peak > 0).Select(p => p.Value).OrderByDescending(i => drives[names[i]].Peak).ThenBy(i => i);
            foreach (int index in candidates)
            {
                var drive = drives[names[index]];
                int leader = FindLeader(drive, weights[index], out int factor);
                if (leader < 0)
                {
                    var key = drive.Lookup(weights[index], 1);
                    if (!available.TryGetValue(key, out var bucket)) available.Add(key, bucket = new List<int>());
                    bucket.Add(index);
                    continue;
                }
                if (!merges.TryGetValue(leader, out var members)) merges.Add(leader, members = new List<int>());
                members.Add(index);
                scales[index] = 1f / factor;
                if (!merges.TryGetValue(index, out var siblings)) continue;
                foreach (int sibling in siblings)
                {
                    members.Add(sibling);
                    scales[sibling] = scales[index];
                }
                merges.Remove(index);
            }
            foreach (var group in merges.Values) group.Sort();

            int FindLeader(ScaledDrive drive, float weight, out int factor)
            {
                for (factor = (int)Math.Min(maxFactor, 100d / drive.Peak); factor >= 2; factor--)
                {
                    if (!available.TryGetValue(drive.Lookup(weight, factor), out var bucket)) continue;
                    foreach (int other in bucket)
                        if (drive.Matches(drives[names[other]], factor)) return other;
                }
                return -1;
            }
        }
    }
}
