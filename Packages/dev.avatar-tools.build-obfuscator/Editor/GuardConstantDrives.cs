// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // A name alone is insufficient. A clip can be shared by different Animator
        // roots with different defaults, or first appear during SDK completion.
        private HashSet<(AnimationClip, Transform, EditorCurveBinding)> constantDriveBindings;
        private HashSet<SkinnedMeshRenderer> indexedShapeDrivers;

        // A raw array binding addresses slots, so even a different shape on the
        // same renderer must keep its index. Never use it as evidence of duration.
        private void CheckIndexedShapeDriver(Transform relativeRoot, EditorCurveBinding binding)
        {
            if (binding.type != typeof(SkinnedMeshRenderer) ||
                !binding.propertyName.StartsWith("m_BlendShapeWeights", StringComparison.Ordinal)) return;
            if (indexedShapeDrivers == null) indexedShapeDrivers = new HashSet<SkinnedMeshRenderer>();
            indexedShapeDrivers.UnionWith(ResolveRenderers(relativeRoot, binding.path));
        }

        private void AnalyzeConstantDriveSources(VRCAvatarDescriptor descriptor)
        {
            if (AnalysisComponents.OfType<VRCAvatarDescriptor>().Any(d => d != descriptor)) return;
            var blocked = new HashSet<RuntimeAnimatorController>();
            if (descriptor != null)
            {
                foreach (var layer in (descriptor.baseAnimationLayers ?? Array.Empty<VRCAvatarDescriptor.CustomAnimLayer>())
                    .Concat(descriptor.specialAnimationLayers ?? Array.Empty<VRCAvatarDescriptor.CustomAnimLayer>()))
                    if (layer.isDefault || layer.type != VRCAvatarDescriptor.AnimLayerType.FX || layer.mask != null)
                        blocked.Add(layer.animatorController);
            }

            // An override may hide the base motion from animationClips. With an
            // incomplete inventory, even an apparently unrelated clip is unsafe.
            var safe = new HashSet<AnimationClip>();
            var visited = new HashSet<(UnityEngine.Object, bool)>();
            foreach (var controller in controllers)
            {
                if (!(controller is AnimatorController ac)) return;
                foreach (var layer in ac.layers)
                {
                    if (layer.syncedLayerIndex >= 0 || layer.stateMachine == null) return;
                    if (!Visit(layer.stateMachine, !blocked.Contains(controller) && layer.avatarMask == null &&
                        layer.blendingMode == AnimatorLayerBlendingMode.Override)) return;
                }
            }
            foreach (var clip in safe)
            {
                var source = bindingsByClip[clip];
                source.AllowConstantDrives = !source.BlockConstantDrives && !source.Proxy && !clip.legacy;
            }

            bool Visit(UnityEngine.Object node, bool direct)
            {
                if (node == null || !visited.Add((node, direct))) return true;
                if (node is AnimatorStateMachine machine)
                {
                    foreach (var child in machine.stateMachines)
                        if (child.stateMachine == null || !Visit(child.stateMachine, direct)) return false;
                    foreach (var state in machine.states)
                        if (state.state == null || !Visit(state.state.motion, direct)) return false;
                }
                else if (node is BlendTree tree)
                {
                    // In particular, Direct blend trees can sum unnormalized weights.
                    foreach (var child in tree.children) if (!Visit(child.motion, false)) return false;
                }
                else if (node is AnimationClip clip && bindingsByClip.TryGetValue(clip, out var source))
                {
                    if (direct) safe.Add(clip);
                    else source.BlockConstantDrives = true;
                }
                else return false;
                return true;
            }
        }

        private HashSet<string> PlanConstantDrives(SkinnedMeshRenderer renderer, Mesh mesh,
            string[] names, float[] weights, bool[] empty, Dictionary<int, List<int>> merges,
            HashSet<int> mergedAway, FrameSpan[] spans)
        {
            if (unknownDriver || indexedShapeDrivers?.Contains(renderer) == true || !shapeCurves.TryGetValue(renderer, out var curves) ||
                !mesh.isReadable || !FloatBakeStreams(mesh) || AmbiguousShapePath(renderer.transform) ||
                renderer.GetComponent<Cloth>() != null || nativeShapes.ContainsKey(renderer) ||
                names.Any(n => string.IsNullOrEmpty(n) || PotentialFaceDrive(n) ||
                    n.StartsWith("Drive/FT/", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("Viseme", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("FaceTracking", StringComparison.OrdinalIgnoreCase))) return null;
            var descriptor = root.GetComponent<VRCAvatarDescriptor>();
            if (descriptor != null && (descriptor.VisemeSkinnedMesh == renderer ||
                descriptor.customEyeLookSettings.eyelidsSkinnedMesh == renderer)) return null;

            var candidates = new HashSet<string>(StringComparer.Ordinal);
            var timing = new HashSet<int>();
            foreach (var group in curves.GroupBy(c => c.Name, StringComparer.Ordinal))
            {
                int i = mesh.GetBlendShapeIndex(group.Key);
                // Merged groups must not be baked twice or used to prove duration
                // when a later cancellation pass could remove the leader too.
                if (i < 0 || names[i] != group.Key || empty[i] || mergedAway.Contains(i) || merges.ContainsKey(i)) continue;
                bool eligible = !ProtectedShape(renderer, group.Key) &&
                    TryFrameSpan(mesh, i, weights[i], out spans[i]);
                int previousSite = -1;
                foreach (var item in group)
                {
                    var clip = clips[item.Site].Clip;
                    if (item.Ambiguous || item.Binding.isDiscreteCurve || previousSite == item.Site ||
                        !ReadBindings(clip).AllowConstantDrives)
                    { eligible = false; continue; }
                    previousSite = item.Site;
                    var curve = AnimationUtility.GetEditorCurve(clip, item.Binding);
                    if (eligible && FlatAtDefault(curve, weights[i], clip.length)) continue;
                    eligible = false;
                    if (SpansClip(curve, clip.length)) timing.Add(item.Site);
                }
                if (eligible) candidates.Add(group.Key);
            }

            // Require another, independently surviving curve covering the entire
            // clip. Two candidates cannot vouch for one another's duration.
            foreach (var item in curves)
                if (candidates.Contains(item.Name) && !timing.Contains(item.Site) &&
                    !HasNonShapeTiming(clips[item.Site].Clip)) candidates.Remove(item.Name);
            return candidates;
        }

        private static bool FlatAtDefault(AnimationCurve curve, float weight, float duration)
        {
            if (curve == null || curve.length == 0) return false;
            float previous = -1;
            foreach (var key in curve.keys)
            {
                // Equal endpoints do not rule out a cubic excursion between them.
                if (!(key.time >= 0 && key.time > previous && key.time <= duration) ||
                    key.value != weight || key.weightedMode != WeightedMode.None ||
                    key.inTangent != 0 || key.outTangent != 0) return false;
                previous = key.time;
            }
            return true;
        }

        private static bool SpansClip(AnimationCurve curve, float duration) =>
            curve != null && curve.length > 0 && curve[0].time == 0 && curve[curve.length - 1].time >= duration;

        private bool HasNonShapeTiming(AnimationClip clip)
        {
            var source = ReadBindings(clip);
            if (!source.NonShapeTiming.HasValue)
                source.NonShapeTiming = source.Floats.Any(b => !IsShapeBinding(b) &&
                    SpansClip(AnimationUtility.GetEditorCurve(clip, b), clip.length));
            return source.NonShapeTiming.Value;
        }

        // Only publish removals once the replacement mesh was actually assigned.
        private void CommitConstantDrives(SkinnedMeshRenderer renderer, HashSet<string> names)
        {
            if (constantDriveBindings == null)
                constantDriveBindings = new HashSet<(AnimationClip, Transform, EditorCurveBinding)>();
            foreach (var item in shapeCurves[renderer])
                if (names.Contains(item.Name))
                    constantDriveBindings.Add((clips[item.Site].Clip, clips[item.Site].Root, item.Binding));
            report.BakedConstantDrives += names.Count;
        }

        private bool RemoveConstantDriveBinding(AnimationClip source, Transform relativeRoot, EditorCurveBinding binding)
        {
            if (constantDriveBindings == null || sdkResourceCompletion ||
                !constantDriveBindings.Contains((source, relativeRoot, binding))) return false;
            report.RemovedConstantDriveCurves++;
            return true;
        }
    }
}
