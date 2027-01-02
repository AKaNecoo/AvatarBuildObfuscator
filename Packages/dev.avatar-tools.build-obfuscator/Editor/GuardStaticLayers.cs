// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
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

        private sealed class LayerInput
        {
            internal string Slot, Toggle;
            internal Texture2D Texture;
            internal float Opacity;
        }

        private sealed class LayerPlan
        {
            internal Material Material;
            internal Texture2D Basis, Target;
            internal LayerInput First, Last;
            internal string Label => "静态图层 " + First.Slot + (Last == null ? "" : " + " + Last.Slot);

            internal IEnumerable<LayerInput> Layers
            {
                get
                {
                    yield return First;
                    if (Last != null) yield return Last;
                }
            }

            internal IEnumerable<(Material material, string property)> Writes
            {
                get
                {
                    yield return (Material, "_MainTex");
                    foreach (var layer in Layers) yield return (Material, layer.Slot);
                }
            }
        }

        private bool StandardLilPass(Shader shader, out string source)
        {
            source = null;
            var info = SamplingFor(shader);
            if (info == null || !info.Source.isSupported) return false;
            if (info.LilPassSource != null) { source = info.LilPassSource; return true; }
            var originalShader = info.Source;
            var path = info.Path;
            var package = info.Package;
            if (package == null || package.name != "jp.lilxyzw.liltoon" || package.version != "2.4.1") return false;
            string pass = originalShader.name == "lilToon" ? "opaque" :
                originalShader.name == "Hidden/lilToonCutout" ? "cutout" :
                originalShader.name == "Hidden/lilToonTransparent" ? "transparent" : null;
            string file = pass == "opaque" ? "lts" : pass == "cutout" ? "lts_cutout" : "lts_trans";
            if (pass == null || path != "Packages/jp.lilxyzw.liltoon/Shader/" + file + ".shader") return false;
            source = info.LilPassSource = Path.Combine(package.resolvedPath, "Shader", "ltspass_" + pass + ".shader");
            return true;
        }

        private bool HasLayerPass(Shader shader, string layer)
        {
            var info = SamplingFor(shader);
            if (info == null) return false;
            if (info.LayerFeatures == null)
            {
                if (!StandardLilPass(shader, out string source)) return false;
                info.LayerFeatures = new HashSet<string>(File.ReadLines(source).Select(s => s.Trim()), StringComparer.Ordinal);
            }
            var flags = info.LayerFeatures;
            return flags.Contains("#define LIL_FEATURE_MAIN" + layer.ToUpperInvariant()) &&
                flags.Contains("#define LIL_FEATURE_Main" + layer + "Tex");
        }

        private static bool OrdinaryLayer(Material material, string layer, bool keepScrolling, out Texture2D overlay)
        {
            string prefix = "_Main" + layer, slot = prefix + "Tex";
            if (!LilLayerSampling(material, layer, slot, out overlay, keepScrolling) ||
                material.GetFloat("_UseMain" + layer + "Tex") != 1 ||
                material.GetFloat(prefix + "EnableLighting") != 1 ||
                material.GetTexture(prefix + "BlendMask") != null ||
                material.GetVector(prefix + "DistanceFade").z != 0 ||
                material.GetVector(prefix + "DissolveParams").x != 0 ||
                !material.GetVector("_MainTexHSVG").Equals(new Vector4(0, 1, 1, 1)) ||
                !material.GetVector("_MainTex_ScrollRotate").Equals(Vector4.zero) ||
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

        private bool TryLayerPlan(Material material, bool second, bool third, out LayerPlan plan)
        {
            plan = null;
            LayerInput ReadLayer(string layer, bool keepScrolling = false)
            {
                if (!HasLayerPass(material.shader, layer) || !OrdinaryLayer(material, layer, keepScrolling, out var texture))
                {
                    report.Note("静态图层：_Main" + layer + "Tex 的 Shader、颜色、遮罩、混合或采样条件不支持");
                    return null;
                }
                return new LayerInput { Slot = "_Main" + layer + "Tex", Toggle = "_UseMain" + layer + "Tex",
                    Texture = texture, Opacity = material.GetColor("_Color" + layer).a };
            }

            // lilGetMain2nd runs before lilGetMain3rd. Never move a static third
            // below a live second. A scrolling third has its own UV and sampler
            // and can stay live after an ordinary second is baked into the base.
            var first = ReadLayer(second ? "2nd" : "3rd");
            if (first == null) return false;
            LayerInput last = null;
            if (second && third)
            {
                var motion = material.GetVector("_Main3rdTex_ScrollRotate");
                bool keepScrolling = !motion.Equals(Vector4.zero);
                last = ReadLayer("3rd", keepScrolling);
                if (last == null || !Finite((Vector3)motion) || float.IsNaN(motion.w) || float.IsInfinity(motion.w))
                    return false;
                if (keepScrolling) last = null;
            }

            var basis = material.GetTexture("_MainTex") as Texture2D;
            if (!LayerStackGrid(basis, first.Texture, last?.Texture, out var target))
            { report.Note("静态图层：图层与底图的分辨率、Mip 或采样不匹配，保留原图"); return false; }
            if (!BakeInputsSupported(basis, first.Texture) || last != null &&
                (last.Texture == first.Texture || !BakeInputsSupported(basis, last.Texture)))
            { report.Note("静态图层：图层的格式、采样或流送不符合条件"); return false; }
            plan = new LayerPlan { Material = material, Basis = basis, Target = target, First = first, Last = last };
            return true;
        }

        private Texture2D BakeLayerPlan(LayerPlan plan) =>
            WithStreamingInput(plan.Basis, basis => WithStreamingInput(plan.First.Texture, first =>
                plan.Last == null ? CompositeLayers(basis, first, plan.First.Opacity, null, 0) :
                WithStreamingInput(plan.Last.Texture, last =>
                    CompositeLayers(basis, first, plan.First.Opacity, last, plan.Last.Opacity))));

        private void BakeLayers(UvInputs inputs)
        {
            if (unknownDriver || inputs.UnresolvedMaterialCurve)
            { report.Note("静态图层：遇到未知驱动或未解析的材质动画，保留原图"); return; }

            Dictionary<Texture, int> references = textureGrowth?.References;
            foreach (var material in inputs.Materials)
            {
                var users = inputs.Users[material];
                if (!owned.Contains(material) || !TextureTarget(material, users) || material.shader == null) continue;
                bool second = Active(material, "_UseMain2ndTex"), third = Active(material, "_UseMain3rdTex");
                if (!second && !third) continue;
                if (inputs.SwapMaterials.Contains(material) || users.Any(r => settings.ExcludeUv.Contains(r) ||
                    r is SkinnedMeshRenderer skin && settings.Exclusions.Contains(skin) ||
                    !(r is SkinnedMeshRenderer || r is MeshRenderer) || r.GetComponent<Cloth>() != null ||
                    r.HasPropertyBlock() || AmbiguousShapePath(r.transform) || inputs.Animated.ContainsKey(r.transform) || inputs.Swaps.Contains(r.transform)))
                { report.Note("静态图层：共享使用者涉及排除、属性块、材质动画、替换或特殊渲染器"); continue; }

                LayerPlan plan;
                Texture2D output;
                TextureGrowthPlan growth = null;
                try
                {
                    if (!TryLayerPlan(material, second, third, out plan)) continue;
                    if (!FitsTextureBudget(TexturePayloadBytes(plan.Target), plan.Label,
                        TextureStageLimit - report.LayerTextureBytes)) continue;

                    if (references == null)
                    {
                        references = new Dictionary<Texture, int>();
                        BuildMetadataInspection.CollectDependencies(root, references);
                    }
                    bool Exclusive(Texture image) => references.TryGetValue(image, out int count) && count == 1;
                    if (!Exclusive(plan.Basis) || plan.Layers.Any(layer => !Exclusive(layer.Texture)))
                    { report.Note("静态图层：底图或图层还有独立引用，保留以免增加副本"); continue; }
                    if (textureGrowth != null && !textureGrowth.TryPlan(plan.Label,
                        plan.Writes, new[] { plan.Target }, out growth)) continue;
                    output = BakeLayerPlan(plan);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                { report.Note("静态图层：读取或逐 Mip 画质检查失败，保留原图 (" + ex.GetType().Name + ")"); continue; }

                bool committed = false;
                try
                {
                    committed = CommitLayers(plan, output);
                    if (!committed)
                    { report.Note("静态图层：材质写入失败，已恢复原图"); continue; }
                }
                finally { if (!committed) Object.DestroyImmediate(output); }
                growth?.Commit(new[] { output });
                Own(output);
                if (settings.RenameAssets) report.RenamedAssets++;
                report.LayerTextureBytes += TexturePayloadBytes(output);
                RecordBakedLayers(plan, output);
            }
            if (report.BakedLayers == 0) report.Note("静态图层：未合成任何图层");
        }

        // A null replacement restores all inputs. Only ordinary, enabled layers
        // enter a plan, so every removed toggle was exactly one.
        private static void WriteLayers(LayerPlan plan, Texture2D output)
        {
            var material = plan.Material;
            material.SetTexture("_MainTex", output == null ? plan.Basis : output);
            foreach (var layer in plan.Layers)
            {
                material.SetFloat(layer.Toggle, output == null ? 1 : 0);
                material.SetTexture(layer.Slot, output == null ? layer.Texture : null);
            }
        }

        private static bool LayersMatch(LayerPlan plan, Texture2D output)
        {
            var material = plan.Material;
            if (material.GetTexture("_MainTex") != (output == null ? plan.Basis : output)) return false;
            if (output != null && (output.width != plan.Target.width || output.height != plan.Target.height ||
                output.mipmapCount != plan.Target.mipmapCount || output.graphicsFormat != plan.Target.graphicsFormat))
                return false;
            foreach (var layer in plan.Layers)
                if (material.GetFloat(layer.Toggle) != (output == null ? 1 : 0) ||
                    material.GetTexture(layer.Slot) != (output == null ? layer.Texture : null)) return false;
            return true;
        }

        private static bool CommitLayers(LayerPlan plan, Texture2D output)
        {
            bool committed = false;
            try
            {
                WriteLayers(plan, output);
                committed = output != null && LayersMatch(plan, output);
                return committed;
            }
            catch (Exception error) when (!(error is OperationCanceledException)) { return false; }
            finally
            {
                if (!committed)
                {
                    WriteLayers(plan, null);
                    if (!LayersMatch(plan, null)) throw new InvalidOperationException("Static layer rollback failed");
                }
            }
        }

        private void RecordBakedLayers(LayerPlan plan, Texture2D output)
        {
            if (baked == null) baked = new List<BakedLayer>();
            int composite = GetTextureIdentity(output).source;
            foreach (var layer in plan.Layers)
            {
                baked.Add(new BakedLayer { Material = plan.Material, Slot = layer.Slot,
                    Source = GetTextureIdentity(layer.Texture).source, Composite = composite });
                report.BakedLayers++;
            }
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
