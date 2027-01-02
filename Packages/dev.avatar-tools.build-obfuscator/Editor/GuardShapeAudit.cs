// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace AvatarTools.Obfuscation.Editor
{
    // Input evidence belongs to a single NDMF pass. Never store Unity objects
    // or a reverse mapping to the obfuscated names in the serialized report.
    [Serializable]
    public sealed class ShapeClipSite
    {
        public string clip, relativeRoot;
        public bool proxy;
    }

    [Serializable]
    public sealed class ShapeTrace
    {
        public string path, name, action, reason, nameRule;
        public int rendererIndex, slot;
        public bool viseme, mouthOpen, eyelid, ambiguous, meshSwap;
        public bool manual, excluded, protectedTable, protectedPath, selectedAccessory;
        public List<int> clipSites = new List<int>();
    }

    public sealed partial class GuardProcessor
    {
        private Dictionary<SkinnedMeshRenderer, ShapeTrace[]> inputShapes;
        private Dictionary<(SkinnedMeshRenderer, string), ShapeTrace> tracesByName;
        private Dictionary<int, int> tracedSites;

        private void BeginShapeAudit()
        {
            report.ShapeTraceVersion = 1;
            inputShapes = new Dictionary<SkinnedMeshRenderer, ShapeTrace[]>();
            tracesByName = new Dictionary<(SkinnedMeshRenderer, string), ShapeTrace>();
            tracedSites = new Dictionary<int, int>();
            var descriptor = root.GetComponent<VRCAvatarDescriptor>();
            var renderers = AnalysisSkins;
            for (int r = 0; r < renderers.Length; r++)
            {
                var renderer = renderers[r];
                var mesh = renderer.sharedMesh;
                if (!mesh || mesh.blendShapeCount == 0) continue;
                var path = AnimationUtility.CalculateTransformPath(renderer.transform, root.transform);
                var records = inputShapes[renderer] = new ShapeTrace[mesh.blendShapeCount];
                bool ambiguous = AmbiguousShapePath(renderer.transform) || ResolveRenderers(root.transform, path).Count() != 1;
                path = DeliveryInspection.ForReport(path);
                settings.AccessoryNames.TryGetValue(renderer, out var selected);
                for (int i = 0; i < records.Length; i++)
                {
                    var name = mesh.GetBlendShapeName(i);
                    var trace = records[i] = new ShapeTrace
                    {
                        rendererIndex = r, slot = i, path = path, name = name, ambiguous = ambiguous,
                        nameRule = !CompatibilityShape(name) ? "" : MatchesCharacterRangeOnly(name)
                            ? RetentionReason.CharacterRange : RetentionReason.MmdName,
                        manual = settings.PreserveShapes.Contains(name), excluded = settings.Exclusions.Contains(renderer),
                        selectedAccessory = selected != null && selected.Contains(name)
                    };
                    // These are serialized SDK references. Their presence alone
                    // does not tell us which tracking mode is active at runtime.
                    if (descriptor != null)
                    {
                        if (descriptor.VisemeSkinnedMesh == renderer && !string.IsNullOrEmpty(name))
                        {
                            trace.viseme = Array.IndexOf(descriptor.VisemeBlendShapes ?? Array.Empty<string>(), name) >= 0;
                            trace.mouthOpen = descriptor.MouthOpenBlendShapeName == name;
                        }
                        var eye = descriptor.customEyeLookSettings;
                        trace.eyelid = eye.eyelidsSkinnedMesh == renderer &&
                            Array.IndexOf(eye.eyelidsBlendshapes ?? Array.Empty<int>(), i) >= 0;
                    }
                    report.ShapeTraces.Add(trace);
                    tracesByName[(renderer, name)] = trace;
                }
            }
        }

        private void TraceShapeCurve(SkinnedMeshRenderer renderer, string name, int siteIndex, bool proxy, bool ambiguous)
        {
            if (tracesByName == null || !tracesByName.TryGetValue((renderer, name), out var trace)) return;
            if (!tracedSites.TryGetValue(siteIndex, out int index))
            {
                var site = clips[siteIndex];
                index = report.ShapeClips.Count;
                tracedSites.Add(siteIndex, index);
                report.ShapeClips.Add(new ShapeClipSite
                {
                    clip = site.Clip.name, proxy = proxy,
                    relativeRoot = DeliveryInspection.ForReport(AnimationUtility.CalculateTransformPath(site.Root, root.transform))
                });
            }
            trace.ambiguous |= ambiguous;
            var ids = trace.clipSites;
            if (ids.Count == 0 || ids[ids.Count - 1] != index) ids.Add(index);
        }

        // Only commit decisions after the renderer has accepted its replacement.
        private void TraceShapeChanges(SkinnedMeshRenderer renderer, float[] weights, bool[] frozen, bool[] empty,
            HashSet<int> merged, Dictionary<string, string> renamed)
        {
            if (inputShapes == null || !inputShapes.TryGetValue(renderer, out var records)) return;
            foreach (var trace in records)
                trace.action = frozen[trace.slot] ? (weights[trace.slot] == 0f ? "removed" : "baked") :
                    empty[trace.slot] ? "empty" :
                    merged.Contains(trace.slot) ? "merged" : renamed.ContainsKey(trace.name) ? "renamed" : "retained";
        }

        private void FinishShapeAudit()
        {
            report.UnknownShapeDrivers = unknownDriver;
            foreach (var pair in inputShapes)
            {
                var renderer = pair.Key;
                foreach (var trace in pair.Value)
                {
                    trace.meshSwap = meshSwaps.Contains(renderer);
                    trace.protectedTable = mmdRenderers.Contains(renderer) && !deepAccessories.Contains(renderer);
                    trace.protectedPath = mmdRenderers.Contains(renderer) && !settings.RenameMmdObjectNames;
                    if (trace.action == null) trace.action = "retained";
                    if (trace.action == "retained") trace.reason = ShapeRetentionReason(renderer, trace.name);
                }
            }
            inputShapes = null;
            tracesByName = null;
            tracedSites = null;
        }
    }
}
