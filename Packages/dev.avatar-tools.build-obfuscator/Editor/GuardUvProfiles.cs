// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // Built after asset rewriting, discarded at the end of the synchronous UV stage.
        // Resolve package provenance on the source, but inspect the active shader's
        // actual property schema. Never remember material values, slots or overrides.
        private sealed class SamplingShader
        {
            internal Shader Source;
            internal string Path;
            internal PackageInfo Package;
            internal string Family, UnsupportedReason;
            internal bool Outline;
            internal string LilPassSource;
            internal HashSet<string> LayerFeatures;
            internal bool? NonToonApproved;
            internal Material NonToonDefaults;
            internal BlockProperty[] BlockProperties;
            internal Dictionary<string, ShaderPropertyType?> AnimatedTypes;

            internal void Classify(Shader active)
            {
                switch (Package?.name)
                {
                    case "jp.lilxyzw.liltoon":
                        Family = "lilToon";
                        string name = Source.name;
                        if (Package.version != "2.4.1" || !LilVariants.Contains(name))
                            UnsupportedReason = "未验证版本或变体（含Lite/Fur/Gem/自定义分支）";
                        else Outline = name.EndsWith("Outline", StringComparison.Ordinal);
                        break;
                    case "com.poiyomi.toon":
                        Family = "Poiyomi";
                        if ((Package.version != "10.0.27" && Package.version != "10.0.33") || Source.name != ".poiyomi/Poiyomi Toon" ||
                            Path.Replace('\\', '/') != "Packages/com.poiyomi.toon/_PoiyomiShaders/Shaders/10.0/Toon/Poiyomi Toon.shader" ||
                            !UnlockedPoiyomiShader(Source) || active != Source && !UnlockedPoiyomiShader(active))
                            UnsupportedReason = LockedOrUnsupported;
                        break;
                    case "jp.lilxyzw.nontoon":
                        Family = "NonToon";
                        UnsupportedReason = "基础贴图直接使用原始UV0；仅默认单贴图配置可经独立网格路线转换，其余保留";
                        break;
                    case "jp.whiteflare.unlitwf":
                        Family = UnlitWFProfile;
                        if (Package.version != "2.14.0" || Source.name != "UnlitWF/WF_UnToon_Opaque")
                            UnsupportedReason = "未验证版本或变体";
                        break;
                }
            }

            // A copied build shader may be renamed. Check the lock declaration on
            // both schemas once, then check each material's value in ProfilePlan.
            private static bool UnlockedPoiyomiShader(Shader shader)
            {
                int index = shader.FindPropertyIndex("_ShaderOptimizerEnabled");
                return index >= 0 && !shader.name.StartsWith("Hidden/Locked/", StringComparison.Ordinal) &&
                    shader.GetPropertyAttributes(index).Contains("ThryShaderOptimizerLockButton") &&
                    shader.GetPropertyDefaultFloatValue(index) == 0;
            }
        }

        private const string UnlitWFProfile = "UnlitWF（二层/背面贴图）";
        private const string LockedOrUnsupported = "未验证版本、非标准或已锁定Shader";
        private static readonly string[] LilVariants = { "lilToon", "Hidden/lilToonCutout", "Hidden/lilToonTransparent",
            "Hidden/lilToonOutline", "Hidden/lilToonCutoutOutline", "Hidden/lilToonTransparentOutline" };

        private sealed class SamplingIndex
        {
            internal readonly Dictionary<Shader, Shader> Originals = new Dictionary<Shader, Shader>();
            internal readonly Dictionary<Shader, SamplingShader> Shaders = new Dictionary<Shader, SamplingShader>();

            internal SamplingIndex(Dictionary<Object, Object> assets)
            {
                foreach (var pair in assets)
                    if (pair.Key is Shader source && pair.Value is Shader copy && copy != null && !Originals.ContainsKey(copy))
                        Originals.Add(copy, source);
            }
        }

        private SamplingIndex sampling;
        // Counts of actual native lookups for the build-reuse regression fixtures.
        private int samplingPackageQueries, samplingBlockScans, samplingAnimationQueries;

        private SamplingShader SamplingFor(Shader shader)
        {
            if (shader == null) return null;
            if (sampling.Shaders.TryGetValue(shader, out var result)) return result;
            if (!sampling.Originals.TryGetValue(shader, out var source)) source = shader;
            if (source == null) return null;
            string path = AssetDatabase.GetAssetPath(source);
            result = new SamplingShader { Source = source, Path = path };
            if (!string.IsNullOrEmpty(path) && !BuiltinShaderPath(path))
            {
                try
                {
                    samplingPackageQueries++;
                    result.Package = PackageInfo.FindForAssetPath(path);
                }
                catch (ArgumentException) { /* Invalid asset paths cannot identify a reviewed shader. */ }
            }
            result.Classify(shader);
            sampling.Shaders.Add(shader, result);
            return result;
        }

        private enum UvCompensation { None, Primary, Nested }
        private sealed class UvSlot
        {
            public Material Material;
            public string Property;
            public Texture Original, Replacement;
            public Vector2 OriginalScale, OriginalOffset;
            public Texture2D Texture;
            public UvCompensation Compensation;
            public Vector2 Scale, Offset;
        }

        // Each adapter is a sampling contract for a reviewed upstream package version.
        // Mesh UVs/tangents and unrelated projection maps are left untouched by this route.
        private void TransformProfileTextures(RendererIndex renderers, UvInputs inputs, RotationCache cache)
        {
            if (unknownDriver && !settings.HasSubtreeOverrides && settings.Mode == ProtectionMode.Conservative)
            { report.Note("实验 UV：保守模式保留未知驱动"); return; }
            var meshes = new HashSet<Mesh>();
            var blocked = textureGrowth != null ? new List<List<UvSlot>>() : null;
            var counted = textureGrowth != null ? new HashSet<Material>() : null;
            var deferred = CanShiftProfiles(inputs)
                ? new List<(string family, List<List<UvSlot>> groups, List<Renderer> users)>() : null;
            if (deferred != null) cache.Shifts = new RotationShifts(this, inputs);
            foreach (var material in inputs.Materials)
            {
                if (!owned.Contains(material) || laidOutMaterials != null && laidOutMaterials.Contains(material)) continue;
                var users = inputs.Users[material];
                if (!TextureTarget(material, users)) continue;
                if (inputs.ExtraSwapUsers.Contains(material))
                { report.Note("实验 UV：换入不同材质槽的共享材质保留，避免动画或属性块覆盖采样补偿"); continue; }
                if (unknownDriver && users.Any(r => settings.ModeFor(r) == ProtectionMode.Conservative))
                { report.Note("实验 UV：共享材质包含保守子树且存在未知驱动，保留"); continue; }
                string family, reason;
                var groups = new List<List<UvSlot>>();
                try
                {
                    var primary = ProfilePlan(material, groups, out family, out reason,
                        !unknownDriver && !inputs.UnresolvedMaterialCurve);
                    if (primary != null) groups.Insert(0, primary);
                }
                catch (InvalidOperationException)
                { report.Note("实验 UV：不兼容的Shader纹理类型，保留材质"); continue; }
                if (family == null) continue;
                if (reason != null && family != "NonToon") report.Note("实验 UV：" + family + "主采样组保留：" + reason);
                if (groups.Count == 0) continue;
                if (users.Any(r => settings.ExcludeUv.Contains(r) || r is SkinnedMeshRenderer skin && settings.Exclusions.Contains(skin) ||
                    r is ParticleSystemRenderer || r.GetComponent<Cloth>() != null || ProfilePropertyBlock(r, material, family, renderers) ||
                    MaterialAnimated(inputs, r, material, family)))
                { report.Note("实验 UV：" + family + "材质存在排除、属性块、Cloth、粒子或材质动画，保留所有共享使用者"); continue; }
                if (deferred == null) ApplyProfile(family, groups, users);
                else
                {
                    // The on-mesh island pass has priority. Static color layers
                    // have their own final ST and sampler, independent of uvMain.
                    // Layer masks stay attached to the main sampling group.
                    bool allow = family == "lilToon" && !inputs.SwapMaterials.Contains(material) &&
                        !users.Any(r => inputs.Swaps.Contains(r.transform) || r.HasPropertyBlock() ||
                            inputs.Animated.TryGetValue(r.transform, out var curves) && curves.Any(ChangesShiftContract)) &&
                        !Active(material, ShiftControls);
                    foreach (var group in groups)
                    {
                        string property = group[0].Property;
                        bool color = property == "_MainTex" || property == "_Main2ndTex" || property == "_Main3rdTex";
                        cache.Shifts.Include(group, allow && color && group[0].Texture != null);
                    }
                    deferred.Add((family, groups, users));
                }
            }
            if (deferred != null)
                foreach (var item in deferred) ApplyProfile(item.family, item.groups, item.users);
            // Groups sharing a texture can each exceed the cap in isolation even
            // when the last replacement releases the entire original. Only retry
            // refused groups. Successful independent operations stay committed.
            if (blocked != null && blocked.Count != 0)
            {
                foreach (var batch in LinkedProfiles(blocked, cache))
                {
                    var slots = batch.Count == 1 ? batch[0] : batch.SelectMany(x => x).ToList();
                    if (batch.Count > 1 && slots.Select(s => (s.Material, s.Property)).Distinct().Count() != slots.Count)
                    {
                        report.TextureGrowthUnknownSkips++;
                        report.Note("贴图净增量：多个采样组写入同一材质属性，保留本组");
                        continue;
                    }
                    if (!TryRotateGroup("共享采样 " + slots[0].Property, slots, cache, groupCount: batch.Count)) continue;
                    if (batch.Count > 1)
                    {
                        int Uses(List<UvSlot> group) => group.Where(s => s.Texture != null).Select(s => s.Texture).Distinct().Count();
                        report.ReusedUvTextures += batch.Sum(Uses) - Uses(slots);
                    }
                    foreach (var group in batch)
                    {
                        var material = group[0].Material;
                        RecordProfile(material, "共享", inputs.Users[material]);
                    }
                }
            }
            report.TransformedUvMeshes += meshes.Count;

            void ApplyProfile(string family, List<List<UvSlot>> groups, List<Renderer> users)
            {
                bool changed = false;
                foreach (var group in groups)
                {
                    Action defer = null;
                    if (blocked != null) defer = () => blocked.Add(group);
                    changed |= TryRotateGroup(family + " " + group[0].Property, group, cache, deferGrowth: defer);
                }
                if (changed) RecordProfile(groups[0][0].Material, family, users);
            }

            void RecordProfile(Material material, string family, List<Renderer> users)
            {
                if (counted != null && !counted.Add(material)) return;
                report.TransformedUvMaterials++;
                foreach (var renderer in users) { var mesh = RenderMesh(renderer); if (mesh != null) meshes.Add(mesh); }
                report.Note("实验 UV：已转换" + family + "材质采样及关联贴图；未修改网格UV、未添加运行时解密");
            }
        }

        // Only uncached outputs connect transactions. The shift planner has
        // already reconciled all inputs in each such connected component.
        private static IEnumerable<List<List<UvSlot>>> LinkedProfiles(List<List<UvSlot>> groups, RotationCache cache)
        {
            var users = new Dictionary<Texture2D, List<int>>();
            for (int i = 0; i < groups.Count; i++)
                foreach (var slot in groups[i])
                {
                    if (slot.Texture == null || cache.Outputs.ContainsKey(slot.Texture)) continue;
                    if (!users.TryGetValue(slot.Texture, out var indices))
                        users.Add(slot.Texture, indices = new List<int>());
                    indices.Add(i);
                }

            var seen = new bool[groups.Count];
            for (int i = 0; i < groups.Count; i++)
            {
                if (seen[i]) continue;
                var batch = new List<List<UvSlot>> { groups[i] };
                seen[i] = true;
                for (int j = 0; j < batch.Count; j++)
                    foreach (var slot in batch[j])
                    {
                        if (slot.Texture == null || !users.TryGetValue(slot.Texture, out var indices)) continue;
                        users.Remove(slot.Texture);
                        foreach (int next in indices)
                        {
                            if (seen[next]) continue;
                            seen[next] = true;
                            batch.Add(groups[next]);
                        }
                    }
                yield return batch;
            }
        }

        private static void IndependentSlot(List<List<UvSlot>> groups, Material material, string property)
        {
            if (!material.HasProperty(property) || !(material.GetTexture(property) is Texture2D texture)) return;
            IndependentSlot(groups, material, property, texture);
        }

        private static void IndependentSlot(List<List<UvSlot>> groups, Material material, string property, Texture2D texture)
        {
            var plan = new List<UvSlot>(1);
            AddTextureSlot(plan, material, property, UvCompensation.Primary, texture);
            groups.Add(plan);
        }

        // lilGetSubTex uses the layer's own ST. Blend masks still follow uvMain.
        // Decals and animated atlases have additional transforms after ST.
        private static bool LilLayerSampling(Material material, string layer, string tex, out Texture2D texture,
            bool keepScrolling = false)
        {
            texture = null;
            if (!Active(material, "_UseMain" + layer + "Tex") || !material.HasProperty(tex) ||
                (texture = material.GetTexture(tex) as Texture2D) == null ||
                !keepScrolling && VectorActive(material, tex + "_ScrollRotate") ||
                Active(material, tex + "_UVMode", tex + "IsDecal", tex + "IsLeftOnly", tex + "IsRightOnly", tex + "ShouldCopy",
                    tex + "ShouldFlipMirror", tex + "ShouldFlipCopy", tex + "IsMSDF", tex + "Angle") ||
                !material.HasProperty(tex + "DecalAnimation") || !material.HasProperty(tex + "DecalSubParam") ||
                !material.GetVector(tex + "DecalAnimation").Equals(new Vector4(1, 1, 1, 30)) ||
                !material.GetVector(tex + "DecalSubParam").Equals(new Vector4(1, 1, 0, 1))) return false;
            return true;
        }

        private static void LilLayer(List<List<UvSlot>> groups, Material material, string layer)
        {
            string tex = "_Main" + layer + "Tex";
            if (LilLayerSampling(material, layer, tex, out var texture)) IndependentSlot(groups, material, tex, texture);
        }

        // Point samples at exact texel boundaries and asymmetric addressing do not
        // commute with a half-turn. Check the actual sampler, not just the image.
        private static bool HalfTurnSampler(Texture sampler) => sampler is Texture2D &&
            sampler.filterMode != FilterMode.Point && sampler.wrapModeU != TextureWrapMode.MirrorOnce &&
            sampler.wrapModeV != TextureWrapMode.MirrorOnce;

        private static void LilEmission(List<List<UvSlot>> groups, Material material, string layer, bool keepMain)
        {
            if (!Active(material, "_UseEmission" + layer)) return;
            string prefix = "_Emission" + layer;
            string map = prefix + "Map", mask = prefix + "BlendMask";
            var main = material.GetTexture("_MainTex");
            var image = material.GetTexture(map);
            // Do not generate a second copy of a texture that must stay on the main slot.
            if ((!keepMain || image != main) && HalfTurnSampler(image) && !VectorActive(material, map + "_ScrollRotate") &&
                !Active(material, map + "_UVMode", prefix + "ParallaxDepth"))
                IndependentSlot(groups, material, map);

            // LIL_FEATURE_ANIMATE_EMISSION_MASK_UV chooses uv0 or uvMain. Both
            // branches apply the mask's own ST last when ScrollRotate is zero.
            // The input is unchanged only because the main group is retained.
            if (keepMain && HalfTurnSampler(main) && material.GetTexture(mask) != main &&
                !VectorActive(material, mask + "_ScrollRotate"))
                IndependentSlot(groups, material, mask);
        }

        private static void PoiyomiEmission(List<List<UvSlot>> groups, Material material, string layer)
        {
            if (!Active(material, "_EnableEmission" + layer)) return;
            string map = "_EmissionMap" + layer, mask = "_EmissionMask" + layer;
            // Center Out ignores the map offset. Its mask still uses ordinary poiUV.
            if (!Active(material, "_EmissionCenterOutEnabled" + layer, map + "UV") && !VectorActive(material, map + "Pan"))
                IndependentSlot(groups, material, map);
            if (!Active(material, mask + "UV") && !VectorActive(material, mask + "Pan"))
                IndependentSlot(groups, material, mask);
        }

        private List<UvSlot> ProfilePlan(Material material, List<List<UvSlot>> groups, out string family, out string reason,
            bool allowEmission = false)
        {
            var info = SamplingFor(material.shader);
            family = info?.Family;
            reason = info?.UnsupportedReason;
            if (family == null || reason != null) return null;
            var plan = new List<UvSlot>();
            if (family == "lilToon")
            {
                LilLayer(groups, material, "2nd");
                LilLayer(groups, material, "3rd");
                if (VectorActive(material, "_MainTex_ScrollRotate") || VectorActive(material, "_OutlineTex_ScrollRotate") ||
                    Active(material, "_UseParallax", "_UsePOM", "_UseAudioLink", "_UseGlitter") ||
                    VectorXActive(material, "_DissolveParams", "_Main2ndDissolveParams", "_Main3rdDissolveParams"))
                { reason = "滚动/旋转、视差、AudioLink、Glitter或溶解契约"; return null; }
                bool keepMain = Active(material, "_UseEmission") && material.GetTexture("_EmissionBlendMask") != null ||
                    Active(material, "_UseEmission2nd") && material.GetTexture("_Emission2ndBlendMask") != null ||
                    VectorActive(material, "_EmissionBlendMask_ScrollRotate") || VectorActive(material, "_Emission2ndBlendMask_ScrollRotate");
                if (allowEmission)
                {
                    LilEmission(groups, material, "", keepMain);
                    LilEmission(groups, material, "2nd", keepMain);
                }
                if (keepMain)
                { reason = "发光遮罩坐标受lilToon全局编译优化切换影响"; return null; }
                AddSlot(plan, material, "_MainTex", UvCompensation.Primary);
                AddSlot(plan, material, "_OutlineTex", UvCompensation.Primary);
                // The vertex pass reads the width mask from the main UV, not the
                // outline color UV. The direction map can select UV1, UV2 or UV3.
                if (info.Outline)
                {
                    AddSlot(plan, material, "_OutlineWidthMask", UvCompensation.None);
                    if (!Active(material, "_OutlineVectorUVMode"))
                        AddSlot(plan, material, "_OutlineVectorTex", UvCompensation.None);
                }
                bool shadowLut = material.GetFloat("_ShadowColorType") == 1;
                foreach (string property in new[] { "_MainColorAdjustMask", "_Main2ndBlendMask", "_Main3rdBlendMask", "_ShadowStrengthMask",
                    "_ShadowBlurMask", "_ShadowBorderMask", "_ShadowColorTex", "_Shadow2ndColorTex", "_Shadow3rdColorTex", "_RimShadeMask" })
                    if (!(shadowLut && property.EndsWith("ColorTex", StringComparison.Ordinal)))
                        AddSlot(plan, material, property, UvCompensation.None);
                foreach (string property in new[] { "_AlphaMask", "_BumpMap", "_Bump2ndScaleMask", "_AnisotropyTangentMap",
                    "_AnisotropyScaleMask", "_AnisotropyShiftNoiseMask", "_BacklightColorTex", "_SmoothnessTex", "_MetallicGlossMap",
                    "_ReflectionColorTex", "_MatCapBumpMap", "_MatCapBlendMask", "_MatCap2ndBumpMap", "_MatCap2ndBlendMask",
                    "_RimColorTex" })
                    AddSlot(plan, material, property, UvCompensation.Nested);
                // These BRP-inactive compatibility aliases are not sampled by the reviewed includes.
                // Upstream optimizers can replace MainTex without updating them. Normalize only the
                // build copy to avoid retaining an untouched copy of the original pixels.
                var main = plan.Single(s => s.Property == "_MainTex");
                foreach (string alias in new[] { "_BaseMap", "_BaseColorMap" })
                {
                    if (material.HasProperty(alias)) plan.Add(new UvSlot { Material = material, Property = alias, Texture = main.Texture,
                        Compensation = UvCompensation.Primary, Scale = main.Scale, Offset = main.Offset });
                }
            }
            else if (family == "Poiyomi")
            {
                if (Active(material, "_ShaderOptimizerEnabled"))
                { reason = LockedOrUnsupported; return null; }
                // The alpha, detail and emission slots have separate poiUV(..., ST)
                // but use the main sampler, including the 10.0.33 depth pass.
                if (!HalfTurnSampler(material.GetTexture("_MainTex")))
                { reason = "主贴图采样器缺失、点采样或 MirrorOnce"; return null; }
                if (!VectorActive(material, "_AlphaMaskPan") && !Active(material, "_AlphaMaskUV")) IndependentSlot(groups, material, "_AlphaMask");
                if (Active(material, "_DetailEnabled"))
                {
                    foreach (string property in new[] { "_DetailTex", "_DetailMask" })
                        if (!VectorActive(material, property + "Pan") && !Active(material, property + "Stochastic", property + "UV"))
                            IndependentSlot(groups, material, property);
                }
                if (allowEmission)
                    foreach (string layer in new[] { "", "1", "2", "3" })
                        PoiyomiEmission(groups, material, layer);
                if (VectorActive(material, "_MainTexPan") || Active(material, "_MainTexStochastic", "_MainPixelMode", "_VideoEffectsEnable", "_ScreenSpaceMesh"))
                { reason = "主贴图滚动、随机采样、像素化、视频或屏幕空间契约"; return null; }
                AddSlot(plan, material, "_MainTex", UvCompensation.Primary);
            }
            else if (family == UnlitWFProfile)
            {
                // Main ST also drives procedural effects and vertex outline width: retain it.
                AddSlot(plan, material, "_TX2_MainTex", UvCompensation.Primary);
                AddSlot(plan, material, "_BKT_BackTex", UvCompensation.Primary);
            }
            return plan;
        }

        private static void AddSlot(List<UvSlot> plan, Material material, string property, UvCompensation compensation)
        {
            if (!material.HasProperty(property)) return;
            var texture = material.GetTexture(property);
            // An incompatible non-2D texture makes the plan fail the support check as a whole.
            if (texture != null && !(texture is Texture2D)) throw new InvalidOperationException("Unexpected non-2D profile texture");
            AddTextureSlot(plan, material, property, compensation, texture as Texture2D);
        }

        private static void AddTextureSlot(List<UvSlot> plan, Material material, string property,
            UvCompensation compensation, Texture2D texture)
        {
            var scale = material.GetTextureScale(property); var offset = material.GetTextureOffset(property);
            plan.Add(new UvSlot { Material = material, Property = property, Texture = texture, Compensation = compensation,
                Scale = compensation == UvCompensation.Primary ? -scale : scale,
                Offset = compensation == UvCompensation.Primary ? Vector2.one - offset :
                    compensation == UvCompensation.Nested ? Vector2.one - scale - offset : offset });
        }

        private static bool Active(Material material, string property) =>
            material.HasProperty(property) && material.GetFloat(property) != 0;

        private static bool Active(Material material, params string[] properties)
        {
            foreach (var property in properties)
                if (Active(material, property)) return true;
            return false;
        }
        private static bool VectorActive(Material material, string property)
            => material.HasProperty(property) && !material.GetVector(property).Equals(Vector4.zero);
        private static bool VectorXActive(Material material, params string[] properties)
        {
            foreach (var property in properties)
                if (material.HasProperty(property) && material.GetVector(property).x != 0) return true;
            return false;
        }

        private bool ProfilePropertyBlock(Renderer renderer, Material material, string family, RendererIndex renderers)
        {
            if (!renderer.HasPropertyBlock()) return false;
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            if (ProfileBlockChangesSampling(block, material, family)) return true;
            var materials = renderers.Materials(renderer);
            for (int slot = 0; slot < materials.Length; slot++)
            {
                if (materials[slot] != material) continue;
                block.Clear(); renderer.GetPropertyBlock(block, slot);
                if (ProfileBlockChangesSampling(block, material, family)) return true;
            }
            return false;
        }

        private readonly struct BlockProperty
        {
            internal readonly string Name;
            internal readonly ShaderPropertyType Type;
            internal readonly int Id, St, TexelSize;

            internal BlockProperty(Shader shader, int index)
            {
                Name = shader.GetPropertyName(index);
                Type = shader.GetPropertyType(index);
                Id = Shader.PropertyToID(Name);
                St = Type == ShaderPropertyType.Texture ? Shader.PropertyToID(Name + "_ST") : 0;
                TexelSize = Type == ShaderPropertyType.Texture ? Shader.PropertyToID(Name + "_TexelSize") : 0;
            }
        }

        private bool ProfileBlockChangesSampling(MaterialPropertyBlock block, Material material, string family)
        {
            if (block.isEmpty) return false;
            var shader = material.shader;
            var info = SamplingFor(shader);
            if (info.BlockProperties == null)
            {
                samplingBlockScans++;
                var properties = new BlockProperty[shader.GetPropertyCount()];
                for (int index = 0; index < properties.Length; index++)
                    properties[index] = new BlockProperty(shader, index);
                info.BlockProperties = properties;
            }
            foreach (var property in info.BlockProperties)
            {
                if (property.Type == ShaderPropertyType.Color) continue;
                if (!block.HasProperty(property.Id) && !(property.Type == ShaderPropertyType.Texture &&
                    (block.HasProperty(property.St) || block.HasProperty(property.TexelSize)))) continue;
                // Safety depends on this material's current emission and outline maps.
                if (ProfileScalarSafe(material, family, property.Name, property.Type)) continue;
                report.Note("实验 UV：保留材质属性块覆盖 " + property.Name);
                return true;
            }
            // Only reviewed stock profiles reach this method. Color-only values and unrelated
            // editor bookkeeping do not change their sampling. Never write the property block.
            return false;
        }

        // Static baking and island moves are stricter than rotation. A color
        // curve, layer switch or blend mode can change the composite even when
        // the sampler stays fixed. Only reviewed lighting limits may pass here.
        private bool BlocksStaticProcessing(UvInputs inputs, Renderer renderer, Material material)
        {
            if (!inputs.Animated.TryGetValue(renderer.transform, out var bindings)) return false;
            if (inputs.OtherMaterialReferences.Contains(renderer.transform) ||
                material.shader == null || !StandardLilPass(material.shader, out _)) return true;
            var shader = material.shader;
            foreach (var binding in bindings)
            {
                if (!binding.StartsWith("material.", StringComparison.Ordinal)) return true;
                string key = binding.Substring(9);
                int index = shader.FindPropertyIndex(key);
                ShaderPropertyType? type = index < 0 ? (ShaderPropertyType?)null : shader.GetPropertyType(index);
                if (ReviewedLighting("lilToon", key, type) != true) return true;
            }
            return false;
        }

        private static bool? ReviewedLighting(string family, string property, ShaderPropertyType? type)
        {
            // One renderer curve reaches all material slots. These exact lighting
            // controls are absent from the other two reviewed shader sources,
            // including their undeclared uniforms. Missing properties in general
            // are not safe: texture ST, for example, is not a ShaderLab property.
            bool Lighting(string owner, ShaderPropertyType expected = ShaderPropertyType.Range) =>
                family == owner ? type == expected :
                !type.HasValue && (family == "lilToon" || family == "Poiyomi" || family == UnlitWFProfile);

            switch (property)
            {
                case "_AsUnlit": case "_LightMinLimit": case "_LightMaxLimit":
                    return Lighting("lilToon");
                case "_LightingMinLightBrightness": case "_LightingCap":
                    return Lighting("Poiyomi");
                case "_LightingCapEnabled":
                    return Lighting("Poiyomi", ShaderPropertyType.Float);
                case "_GL_LevelMin": case "_GL_LevelMax": case "_GL_LevelTweak": case "_GL_BlendPower":
                    return Lighting(UnlitWFProfile);
                default: return null;
            }
        }

        private static bool ProfileScalarSafe(Material material, string family, string property, ShaderPropertyType? type)
        {
            if (ReviewedLighting(family, property, type) is bool lighting) return lighting;
            switch (property)
            {
                // In the four Poiyomi emission passes strength multiplies the
                // sampled color. Projection, pan, Center Out and ST stay guarded.
                case "_EmissionStrength": case "_EmissionStrength1": case "_EmissionStrength2": case "_EmissionStrength3":
                    return family == "Poiyomi" && type == ShaderPropertyType.Range;
                default:
                    return family == "lilToon" && type.HasValue && LilScalarSafe(material, property, type.Value);
            }
        }

        private static bool LilScalarSafe(Material material, string property, ShaderPropertyType type)
        {
            if (type != ShaderPropertyType.Float && type != ShaderPropertyType.Range && type != ShaderPropertyType.Int) return false;
            if (property == "_OutlineVectorUVMode" && material.HasProperty("_OutlineVectorTex") &&
                material.GetTexture("_OutlineVectorTex") != null) return false;
            // lil_common_frag applies these to already sampled layer colors.
            if (property == "_Main2ndTexBlendMode" || property == "_Main3rdTexBlendMode" ||
                property == "_Main2ndTexAlphaMode" || property == "_Main3rdTexAlphaMode") return true;
            if (property.StartsWith("_Main2ndTex", StringComparison.Ordinal) ||
                property.StartsWith("_Main3rdTex", StringComparison.Ordinal)) return false;
            // These controls can invalidate the reviewed texture-coordinate/compile-branch
            // contract. Other scalar lighting/blending/feature controls use compensated samples.
            if (new[] { "_UseParallax", "_UsePOM", "_UseAudioLink", "_UseGlitter", "_ShadowColorType" }.Contains(property)) return false;
            if (property == "_UseEmission" && material.GetTexture("_EmissionBlendMask") != null ||
                property == "_UseEmission2nd" && material.GetTexture("_Emission2ndBlendMask") != null ||
                (property == "_UseEmission" || property == "_EmissionMap_UVMode" || property == "_EmissionParallaxDepth") &&
                    material.GetTexture("_EmissionMap") != null ||
                (property == "_UseEmission2nd" || property == "_Emission2ndMap_UVMode" || property == "_Emission2ndParallaxDepth") &&
                    material.GetTexture("_Emission2ndMap") != null) return false;
            return true;
        }

        private sealed class UvInputs
        {
            internal readonly List<Material> Materials = new List<Material>();
            internal readonly Dictionary<Material, List<Renderer>> Users = new Dictionary<Material, List<Renderer>>();
            internal readonly Dictionary<Transform, List<string>> Animated = new Dictionary<Transform, List<string>>();
            internal readonly HashSet<Transform> OtherMaterialReferences = new HashSet<Transform>();
            internal bool HasMaterialCurves;
            internal readonly HashSet<Transform> Swaps = new HashSet<Transform>();
            internal readonly HashSet<Material> SwapMaterials = new HashSet<Material>();
            internal readonly HashSet<Material> ExtraSwapUsers = new HashSet<Material>();
            internal bool UnresolvedMaterialCurve;

            internal UvInputs(RendererIndex renderers)
            {
                // Keep first-use order for the budget and random sequence. Preserve duplicate
                // slots in RendererIndex for indexed blocks, but visit each user only once.
                foreach (var renderer in renderers.All)
                foreach (var material in renderers.Materials(renderer))
                {
                    if (material == null) continue;
                    if (!Users.TryGetValue(material, out var users))
                    {
                        Users.Add(material, users = new List<Renderer>());
                        Materials.Add(material);
                    }
                    if (users.Count == 0 || users[users.Count - 1] != renderer) users.Add(renderer);
                }
            }
        }

        private void IndexMaterialCurves(UvInputs inputs, RendererIndex renderers)
        {
            foreach (var site in clips)
            {
                var bindings = ReadBindings(site.Clip);
                foreach (var binding in bindings.Floats) Add(binding, false);
                foreach (var binding in bindings.Objects) Add(binding, true);

                void Add(EditorCurveBinding binding, bool objectCurve)
                {
                    string property = binding.propertyName;
                    if (!property.StartsWith("material.", StringComparison.Ordinal) &&
                        !property.StartsWith("m_Materials", StringComparison.Ordinal)) return;
                    // Even a complete material swap blocks the mesh-UV route. It can still
                    // use the material-only route because that leaves raw mesh UVs intact.
                    inputs.HasMaterialCurves = true;
                    string path = MapPath(binding.path, site.Root);
                    var target = path.Length == 0 ? site.Root : site.Root.Find(path);
                    bool unresolved = target == null || AmbiguousShapePath(target);
                    if (unresolved)
                        inputs.UnresolvedMaterialCurve = true;
                    if (objectCurve && property.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal) &&
                        property.EndsWith("]", StringComparison.Ordinal))
                    {
                        var keys = AnimationUtility.GetObjectReferenceCurve(site.Clip, binding);
                        inputs.Swaps.Add(target);
                        // A clip may introduce a new consumer after the initial renderer
                        // snapshot. Its indexed overrides, exclusions and ST curves have
                        // not been checked for the incoming material. Keep that material.
                        Material initial = null;
                        const string prefix = "m_Materials.Array.data[";
                        if (!unresolved && int.TryParse(property.Substring(prefix.Length, property.Length - prefix.Length - 1), out int index))
                        {
                            var targets = target.GetComponents<Renderer>();
                            if (targets.Length == 1)
                            {
                                var slots = renderers.Materials(targets[0]);
                                if ((uint)index < (uint)slots.Length) initial = slots[index];
                            }
                        }
                        foreach (var key in keys)
                        {
                            if (!(key.value is Material swap)) continue;
                            inputs.SwapMaterials.Add(swap);
                            var resolved = sharedAssets.TryGetValue(swap, out var mapped) && mapped is Material copy ? copy : swap;
                            inputs.SwapMaterials.Add(resolved);
                            if (initial == resolved) continue;
                            inputs.ExtraSwapUsers.Add(swap);
                            inputs.ExtraSwapUsers.Add(resolved);
                        }
                        if (keys.All(k => k.value == null || k.value is Material)) return;
                    }
                    if (target == null) return;
                    if (objectCurve) inputs.OtherMaterialReferences.Add(target);
                    if (!inputs.Animated.TryGetValue(target, out var properties))
                        inputs.Animated.Add(target, properties = new List<string>());
                    if (!properties.Contains(property)) properties.Add(property);
                }
            }
        }

        private bool MaterialAnimated(UvInputs inputs, Renderer renderer, Material material, string family)
        {
            if (!inputs.Animated.TryGetValue(renderer.transform, out var properties)) return false;
            if (inputs.OtherMaterialReferences.Contains(renderer.transform))
            { report.Note("实验 UV：保留材质对象引用动画"); return true; }
            foreach (string binding in properties)
            {
                if (binding.StartsWith("material.", StringComparison.Ordinal))
                {
                    int dot = binding.IndexOf('.', 9);
                    string property = dot < 0 ? binding.Substring(9) : binding.Substring(9, dot - 9);
                    var shader = material.shader;
                    var info = SamplingFor(shader);
                    if (info.AnimatedTypes == null)
                        info.AnimatedTypes = new Dictionary<string, ShaderPropertyType?>(StringComparer.Ordinal);
                    if (!info.AnimatedTypes.TryGetValue(property, out var type))
                    {
                        samplingAnimationQueries++;
                        int index = shader.FindPropertyIndex(property);
                        type = index < 0 ? (ShaderPropertyType?)null : shader.GetPropertyType(index);
                        info.AnimatedTypes.Add(property, type);
                    }
                    if (type == ShaderPropertyType.Color) continue;
                    if (dot < 0 && ProfileScalarSafe(material, family, property, type)) continue;
                    if (family == "lilToon")
                    {
                        // Unknown uniforms can still drive sampling, e.g. _MainTex_ST.
                        if (!type.HasValue && new[] { "_CustomGravitySize", "_DPSOrificeChannel", "_Envelope", "_LeftHand", "_RightHand",
                            "_LeftFoot", "_RightFoot", "_HeadEnabled", "_LimbVisibility", "_Strength", "_HeadContact" }.Contains(property)) continue;
                    }
                }
                report.Note("实验 UV：保留材质动画属性 " + binding);
                return true;
            }
            return false;
        }
    }
}
