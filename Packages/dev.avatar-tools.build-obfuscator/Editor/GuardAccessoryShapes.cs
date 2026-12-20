// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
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
            for (var t = renderer.transform; t != root.transform; t = t.parent)
            {
                if (string.IsNullOrEmpty(t.name) || t.name.Contains("/")) return null;
                foreach (Transform sibling in t.parent)
                    if (sibling != t && sibling.name == t.name) return null;
            }
            return names;
        }
    }
}
