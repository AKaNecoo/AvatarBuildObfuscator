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
    public sealed partial class GuardSettings
    {
        // A name in one mesh is not permission to rename the same slot on a
        // different renderer. Never infer the target by path after optimization.
        internal readonly Dictionary<SkinnedMeshRenderer, HashSet<string>> AccessoryNames =
            new Dictionary<SkinnedMeshRenderer, HashSet<string>>();

        internal static bool AccessoryTarget(Transform avatar, SkinnedMeshRenderer renderer)
        {
            if (!renderer || !renderer.sharedMesh || renderer.transform == avatar ||
                !renderer.transform.IsChildOf(avatar) ||
                renderer.name.StartsWith("Body", StringComparison.OrdinalIgnoreCase) ||
                renderer.name.StartsWith("Face", StringComparison.OrdinalIgnoreCase)) return false;
            var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
            return !descriptor || (renderer != descriptor.VisemeSkinnedMesh &&
                renderer != descriptor.customEyeLookSettings.eyelidsSkinnedMesh);
        }

        private void CaptureAccessoryNames(AvatarBuildObfuscator component)
        {
            if (!RenameShapes || !PreserveMmdCompatibility || component.accessoryShapeSelections == null) return;
            foreach (var item in component.accessoryShapeSelections)
            {
                if (item?.names == null || !AccessoryTarget(component.transform, item.renderer)) continue;
                var mesh = item.renderer.sharedMesh;
                foreach (var name in item.names)
                {
                    if (!GuardProcessor.MatchesCharacterRangeOnly(name) || mesh.GetBlendShapeIndex(name) < 0) continue;
                    if (!AccessoryNames.TryGetValue(item.renderer, out var names))
                        AccessoryNames.Add(item.renderer, names = new HashSet<string>(StringComparer.Ordinal));
                    names.Add(name);
                }
            }
        }
    }

    public sealed partial class GuardProcessor
    {
        // Only the broad character-range heuristic can be overridden. Keep
        // explicit MMD prefixes, SDK facial targets and ambiguous paths protected.
        internal static bool MatchesCharacterRangeOnly(string name) => !string.IsNullOrEmpty(name) &&
            !name.StartsWith("mmd", StringComparison.OrdinalIgnoreCase) && ContainsCompatibilityCharacters(name);

        private HashSet<string> SelectedAccessoryNames(SkinnedMeshRenderer renderer)
        {
            if (!settings.AccessoryNames.TryGetValue(renderer, out var names) ||
                settings.ModeFor(renderer) != ProtectionMode.Aggressive || nativeShapes.ContainsKey(renderer) ||
                !GuardSettings.AccessoryTarget(root.transform, renderer)) return null;
            return AmbiguousShapePath(renderer.transform) ? null : names;
        }

        // Releasing a table does not release the object's path or sibling index.
        // Keep mmdRenderers as the set of paths, and record only committed copies here.
        private readonly HashSet<SkinnedMeshRenderer> deepAccessories = new HashSet<SkinnedMeshRenderer>();
        private readonly HashSet<SkinnedMeshRenderer> uncertainAccessoryBindings = new HashSet<SkinnedMeshRenderer>();

        private enum AccessoryPolicy { NamesOnly, Preserve, ProcessTable }

        // Called after exclusions, swaps, duplicate paths, scope, and SDK targets
        // have been checked. Compare with the live table after upstream optimizers.
        private AccessoryPolicy AccessoryTablePolicy(SkinnedMeshRenderer renderer, string[] names, HashSet<string> selected)
        {
            if (!settings.DeepAccessoryShapes || selected == null) return AccessoryPolicy.NamesOnly;
            if (unknownDriver || fixedShapeNames.ContainsKey(renderer) || uncertainAccessoryBindings.Contains(renderer) ||
                renderer.GetComponent<Cloth>() != null || !FloatBakeStreams(renderer.sharedMesh) ||
                animated.TryGetValue(renderer, out var curves) && !curves.IsSubsetOf(names))
                return AccessoryPolicy.Preserve;

            for (var t = renderer.transform; t != root.transform; t = t.parent)
            {
                var animator = t.GetComponent<Animator>();
                if ((animator != null && animator.avatar != null) || t.GetComponent<VRCAvatarDescriptor>() != null ||
                    t.name.StartsWith("Body", StringComparison.OrdinalIgnoreCase) ||
                    t.name.StartsWith("Face", StringComparison.OrdinalIgnoreCase))
                    return AccessoryPolicy.Preserve;
            }

            int confirmed = 0;
            bool complete = true;
            foreach (var name in names)
            {
                if (string.IsNullOrWhiteSpace(name) || AccessoryFaceContract(name)) return AccessoryPolicy.Preserve;
                if (settings.PreserveShapes.Contains(name)) complete = false;
                if (!CompatibilityShape(name)) continue;
                if (!MatchesCharacterRangeOnly(name)) return AccessoryPolicy.Preserve;
                if (selected.Contains(name)) confirmed++;
                else complete = false;
            }
            // A partial or stale selection only permits the original name exception.
            return complete && confirmed > 0 && confirmed == selected.Count
                ? AccessoryPolicy.ProcessTable : AccessoryPolicy.NamesOnly;
        }

        // Only the opt-in consults these extra hints. NFKC folds half-width kana
        // and full-width Latin letters for detection, never for granting consent.
        private static bool AccessoryFaceContract(string name)
        {
            string key = name.Trim().Normalize(NormalizationForm.FormKC);
            if (CompatibilityShape(key) && !MatchesCharacterRangeOnly(key)) return true;
            if (FaceShapePrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) return true;
            if (key.StartsWith("ウィンク", StringComparison.Ordinal) || key.StartsWith("まばたき", StringComparison.Ordinal) ||
                key.StartsWith("口角", StringComparison.Ordinal) || key.StartsWith("瞳", StringComparison.Ordinal)) return true;
            switch (key)
            {
                case "あ": case "い": case "う": case "え": case "お": case "ん": case "ワ":
                case "あ2": case "い2": case "う2": case "え2": case "お2": case "ω": case "ω□":
                case "笑い": case "瞬き": case "びっくり": case "じと目": case "なごみ": case "はぅ":
                case "にこり": case "困る": case "怒り": case "真面目": case "にやり": case "にやり2":
                case "口横広げ": case "白目": case "涙": case "眨眼": case "微笑": case "闭眼": case "閉眼":
                    return true;
                default: return false;
            }
        }
    }
}
