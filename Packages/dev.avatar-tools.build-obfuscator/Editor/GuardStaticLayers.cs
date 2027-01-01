// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private sealed class BakedLayer
        {
            internal Material Material;
            internal string Slot;
            internal int Source, Composite;
        }

        private List<BakedLayer> baked;
        private readonly Dictionary<Shader, HashSet<string>> layerFeatures = new Dictionary<Shader, HashSet<string>>();

        private bool StandardLilPass(Shader shader, out string source)
        {
            var originalShader = shader;
            source = null;
            foreach (var pair in sharedAssets)
                if (pair.Value == shader && pair.Key is Shader original) { originalShader = original; break; }
            if (originalShader == null || !originalShader.isSupported) return false;
            var path = AssetDatabase.GetAssetPath(originalShader);
            if (string.IsNullOrEmpty(path)) return false;
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(path);
            if (package == null || package.name != "jp.lilxyzw.liltoon" || package.version != "2.4.1") return false;
            string pass = originalShader.name == "lilToon" ? "opaque" :
                originalShader.name == "Hidden/lilToonCutout" ? "cutout" :
                originalShader.name == "Hidden/lilToonTransparent" ? "transparent" : null;
            string file = pass == "opaque" ? "lts" : pass == "cutout" ? "lts_cutout" : "lts_trans";
            if (pass == null || path != "Packages/jp.lilxyzw.liltoon/Shader/" + file + ".shader") return false;
            source = Path.Combine(package.resolvedPath, "Shader", "ltspass_" + pass + ".shader");
            return true;
        }

        private bool HasLayerPass(Shader shader, string layer)
        {
            if (shader == null) return false;
            if (!layerFeatures.TryGetValue(shader, out var flags))
            {
                if (!StandardLilPass(shader, out string source)) return false;
                flags = new HashSet<string>(File.ReadLines(source).Select(s => s.Trim()), StringComparer.Ordinal);
                layerFeatures.Add(shader, flags);
            }
            return flags.Contains("#define LIL_FEATURE_MAIN" + layer.ToUpperInvariant()) &&
                flags.Contains("#define LIL_FEATURE_Main" + layer + "Tex");
        }

        private static bool OrdinaryLayer(Material material, string layer)
        {
            string prefix = "_Main" + layer, slot = prefix + "Tex";
            var groups = new List<List<UvSlot>>();
            LilLayer(groups, material, layer);
            if (groups.Count != 1 || material.GetFloat("_UseMain" + layer + "Tex") != 1 ||
                material.GetFloat(prefix + "EnableLighting") != 1 ||
                material.GetTexture(prefix + "BlendMask") != null ||
                material.GetVector(prefix + "DistanceFade").z != 0 ||
                material.GetVector(prefix + "DissolveParams").x != 0 ||
                !material.GetVector("_MainTexHSVG").Equals(new Vector4(0, 1, 1, 1)) ||
                !material.GetVector("_MainTex_ScrollRotate").Equals(Vector4.zero) ||
                !material.GetVector(slot + "_ScrollRotate").Equals(Vector4.zero) ||
                Active(material, slot + "BlendMode", slot + "AlphaMode", slot + "_Cull", "_UseAudioLink",
                    "_UseParallax", "_UsePOM", "_MainGradationStrength", "_ShiftBackfaceUV", "_UseBacklight") ||
                !material.GetColor("_Color").Equals(Color.white) ||
                !material.GetTextureScale("_MainTex").Equals(Vector2.one) ||
                !material.GetTextureOffset("_MainTex").Equals(Vector2.zero) ||
                !material.GetTextureScale(slot).Equals(Vector2.one) ||
                !material.GetTextureOffset(slot).Equals(Vector2.zero)) return false;
            Color tint = material.GetColor("_Color" + layer);
            return tint.r == 1 && tint.g == 1 && tint.b == 1 && tint.a > 0 && tint.a <= 1;
        }

        private void BakeLayers(UvInputs inputs)
        {
            if (GraphicsSettings.currentRenderPipeline != null || unknownDriver || inputs.UnresolvedMaterialCurve ||
                EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64 ||
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
            { report.Note("静态图层：仅支持 Windows D3D11 内置管线，未知驱动或未解析的材质动画会保留原图"); return; }

            Dictionary<Texture, int> references = null;
            foreach (var material in inputs.Materials)
            {
                var users = inputs.Users[material];
                if (!owned.Contains(material) || !TextureTarget(material, users) || material.shader == null) continue;
                bool second = Active(material, "_UseMain2ndTex"), third = Active(material, "_UseMain3rdTex");
                if (!second && !third) continue;
                if (second && third)
                { report.Note("静态图层：同时启用第二、第三层，保留叠加顺序"); continue; }
                string layer = second ? "2nd" : "3rd", slot = "_Main" + layer + "Tex";
                if (inputs.SwapMaterials.Contains(material) || users.Any(r => settings.ExcludeUv.Contains(r) ||
                    r is SkinnedMeshRenderer skin && settings.Exclusions.Contains(skin) ||
                    !(r is SkinnedMeshRenderer || r is MeshRenderer) || r.GetComponent<Cloth>() != null ||
                    r.HasPropertyBlock() || AmbiguousShapePath(r.transform) || inputs.Animated.ContainsKey(r.transform) || inputs.Swaps.Contains(r.transform)))
                { report.Note("静态图层：共享使用者涉及排除、属性块、材质动画、替换或特殊渲染器"); continue; }

                Texture2D output;
                Texture2D basis, overlay;
                try
                {
                    if (!HasLayerPass(material.shader, layer) || !OrdinaryLayer(material, layer))
                    { report.Note("静态图层：" + slot + " 的 Shader、颜色、遮罩、混合或采样条件不支持"); continue; }
                    basis = material.GetTexture("_MainTex") as Texture2D;
                    overlay = material.GetTexture(slot) as Texture2D;
                    if (!LayerGrid(basis, overlay, out var target))
                    { report.Note("静态图层：" + slot + " 与底图的分辨率、Mip 或采样不匹配，保留原图"); continue; }
                    if (!BakeInputsSupported(basis, overlay))
                    { report.Note("静态图层：" + slot + " 的格式、采样或流送不符合条件"); continue; }
                    if (!FitsTextureBudget(TexturePayloadBytes(target), "静态图层 " + slot,
                        TextureStageLimit - report.LayerTextureBytes)) continue;

                    if (references == null)
                    {
                        references = new Dictionary<Texture, int>();
                        BuildMetadataInspection.CollectDependencies(root, references);
                    }
                    if (!references.TryGetValue(basis, out int a) || a != 1 ||
                        !references.TryGetValue(overlay, out int b) || b != 1)
                    { report.Note("静态图层：底图或图层还有独立引用，保留以免增加副本"); continue; }
                    float opacity = material.GetColor("_Color" + layer).a;
                    output = WithStreamingInput(basis, aCopy =>
                        WithStreamingInput(overlay, bCopy => CompositeLayer(aCopy, bCopy, opacity)));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                { report.Note("静态图层：" + slot + " 读取或逐 Mip 画质检查失败，保留原图 (" + ex.GetType().Name + ")"); continue; }

                // Only touch the owned material after the whole texture has passed.
                string toggle = "_UseMain" + layer + "Tex";
                try
                {
                    material.SetTexture("_MainTex", output);
                    material.SetFloat(toggle, 0);
                    material.SetTexture(slot, null);
                    if (material.GetTexture("_MainTex") != output || material.GetFloat(toggle) != 0 || material.GetTexture(slot) != null)
                        throw new InvalidOperationException("Layer commit failed");
                }
                catch
                {
                    material.SetTexture("_MainTex", basis);
                    material.SetTexture(slot, overlay);
                    material.SetFloat(toggle, 1);
                    Object.DestroyImmediate(output);
                    if (material.GetTexture("_MainTex") != basis || material.GetTexture(slot) != overlay || material.GetFloat(toggle) != 1)
                        throw new InvalidOperationException("Static layer rollback failed");
                    report.Note("静态图层：材质写入失败，已恢复原图");
                    continue;
                }
                Own(output);
                if (settings.RenameAssets) report.RenamedAssets++;
                report.LayerTextureBytes += TexturePayloadBytes(output);
                if (baked == null) baked = new List<BakedLayer>();
                baked.Add(new BakedLayer { Material = material, Slot = slot,
                    Source = GetTextureIdentity(overlay).source, Composite = GetTextureIdentity(output).source });
                report.BakedLayers++;
            }
            if (report.BakedLayers == 0) report.Note("静态图层：未合成任何图层");
        }

        // Count a detached layer only while its replacement is still used and no
        // tracked original, renamed copy or rotated derivative remains reachable.
        private void CheckLayerReferences(Object[] dependencies)
        {
            var textures = new HashSet<int>(dependencies.OfType<Texture>().Select(t => GetTextureIdentity(t).source));
            var materials = new HashSet<Material>(dependencies.OfType<Material>());
            report.DetachedLayers = baked.Count(b => b.Material != null && materials.Contains(b.Material) &&
                b.Material.HasProperty(b.Slot) && b.Material.GetTexture(b.Slot) == null &&
                b.Material.HasProperty("_MainTex") && b.Material.GetTexture("_MainTex") is Texture texture &&
                GetTextureIdentity(texture).source == b.Composite && !textures.Contains(b.Source));
        }
    }
}
