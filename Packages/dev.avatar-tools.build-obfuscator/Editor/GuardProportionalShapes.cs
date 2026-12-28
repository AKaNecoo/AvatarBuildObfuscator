// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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
            public readonly StringBuilder Twice = new StringBuilder();
            public readonly StringBuilder FourTimes = new StringBuilder();
            public bool Supported = true;
            private int previousSite = -1;

            public void Add(int site, AnimationCurve curve)
            {
                if (!Supported) return;
                var keys = curve.keys;
                if (keys.Length == 0 || previousSite == site) { Supported = false; return; }
                previousSite = site;
                for (int i = 0; i < keys.Length; i++)
                {
                    var key = keys[i];
                    if (key.weightedMode != WeightedMode.None || !InRange(key.value) ||
                        !Finite(new Vector3(key.time, key.inTangent, key.outTangent)))
                    { Supported = false; return; }
                    Peak = Mathf.Max(Peak, key.value);
                    if (i == 0) continue;
                    // Bound both cubic Bezier handles of the unweighted Hermite segment.
                    // This rejects overshoots even when both keys are in range.
                    var prev = keys[i - 1];
                    float third = (key.time - prev.time) / 3f;
                    if (!(third > 0) || !InRange(prev.value + third * prev.outTangent) ||
                        !InRange(key.value - third * key.inTangent))
                    { Supported = false; return; }
                }
                Twice.Append(site).Append(':').Append(CurveFingerprint(curve, 2)).Append(';');
                FourTimes.Append(site).Append(':').Append(CurveFingerprint(curve, 4)).Append(';');
            }

            private static bool InRange(float value) => value >= 0f && value <= 100f;
        }

        private bool CanScaleDrives(SkinnedMeshRenderer renderer, string[] names)
        {
            if (!settings.MergeProportional || nativeShapes.ContainsKey(renderer) ||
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
            // Start with the largest motion so that the surviving curve is never
            // amplified. A group may contain exact pairs as well as 1/2 and 1/4 inputs.
            var candidates = leaders.Where(p => p.Key.frames.Length == 0 && drives.TryGetValue(names[p.Value], out var d) &&
                d.Supported && d.Peak > 0).Select(p => p.Value).OrderByDescending(i => drives[names[i]].Peak).ThenBy(i => i);
            foreach (int index in candidates)
            {
                var drive = drives[names[index]];
                if (drive.Peak > 50f) continue;
                if (drive.Peak <= 25f && TryAttach(4, drive.FourTimes)) continue;
                TryAttach(2, drive.Twice);

                bool TryAttach(int factor, StringBuilder signature)
                {
                    if (!leaders.TryGetValue((weights[index] * factor, signature.ToString(), ""), out int leader) ||
                        leader == index || scales.ContainsKey(leader) || !drives[names[leader]].Supported) return false;
                    if (!merges.TryGetValue(leader, out var members)) merges.Add(leader, members = new List<int>());
                    members.Add(index);
                    scales[index] = 1f / factor;
                    if (merges.TryGetValue(index, out var siblings))
                    {
                        foreach (int sibling in siblings)
                        {
                            members.Add(sibling);
                            scales[sibling] = scales[index];
                        }
                        merges.Remove(index);
                    }
                    return true;
                }
            }
            foreach (var group in merges.Values) group.Sort();
        }
    }
}
