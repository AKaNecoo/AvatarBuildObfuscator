// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardSettings
    {
        internal bool LimitTextures, EmptyTextureScope;
        internal HashSet<Renderer> TextureRenderers;
        internal HashSet<Material> TextureMaterials;

        private void CaptureTextureScope(AvatarBuildObfuscator component)
        {
            LimitTextures = component.limitTextureProtection;
            if (!LimitTextures) return;
            TextureRenderers = new HashSet<Renderer>((component.textureProtectionRenderers ?? new Renderer[0])
                .Where(r => r != null && r.transform.IsChildOf(component.transform)));
            TextureMaterials = new HashSet<Material>((component.textureProtectionMaterials ?? new Material[0]).Where(m => m != null));
            if ((TransformUv || LayoutUv || BakeLayers) && TextureRenderers.Count == 0 && TextureMaterials.Count == 0)
            {
                EmptyTextureScope = true;
                TransformUv = LayoutUv = BakeLayers = false;
            }
        }
    }

    public sealed partial class GuardProcessor
    {
        // Resolve copied materials once. Missing selections never fall back to the entire avatar.
        private HashSet<Material> selectedMaterials;
        private bool TextureTarget(Material material, List<Renderer> users)
        {
            if (!settings.LimitTextures) return true;
            if (selectedMaterials == null)
            {
                selectedMaterials = new HashSet<Material>();
                foreach (var selected in settings.TextureMaterials)
                {
                    if (selected == null) continue;
                    selectedMaterials.Add(selected);
                    if (sharedAssets.TryGetValue(selected, out var mapped) && mapped is Material copy)
                        selectedMaterials.Add(copy);
                }
            }
            return selectedMaterials.Contains(material) || users.All(settings.TextureRenderers.Contains);
        }
    }
}
