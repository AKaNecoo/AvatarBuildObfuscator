// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private enum UvCompensation { None, Primary, Nested }
        private sealed class UvSlot
        {
            public string Property;
            public Texture2D Texture;
            public UvCompensation Compensation;
            public Vector2 Scale, Offset;
        }

        // Each adapter is a sampling contract for a reviewed upstream package version.
        // Mesh UVs/tangents and unrelated projection maps are left untouched by this route.
        private void TransformProfileTextures(RendererIndex renderers, UvInputs inputs)
        {
            if (GraphicsSettings.currentRenderPipeline != null || unknownDriver && !settings.HasSubtreeOverrides && settings.Mode == ProtectionMode.Conservative)
            { report.Note("实验 UV：Shader适配仅支持内置渲染管线；保守模式保留未知驱动"); return; }
            long bytes = report.UvTextureBytes;
            var rotated = new Dictionary<Texture2D, Texture2D>();
            // Share only measured quality rejections in this synchronous pass. Temporary
            // readback, format or residency failures must be retried by the next user.
            var rejected = new Dictionary<Texture2D, uint>();
            var meshes = new HashSet<Mesh>();
            foreach (var material in inputs.Materials)
            {
                if (!owned.Contains(material) || laidOutMaterials != null && laidOutMaterials.Contains(material)) continue;
                var users = inputs.Users[material];
                if (!TextureTarget(material, users)) continue;
                if (unknownDriver && users.Any(r => settings.ModeFor(r) == ProtectionMode.Conservative))
                { report.Note("实验 UV：共享材质包含保守子树且存在未知驱动，保留"); continue; }
                string family, reason;
                var groups = new List<List<UvSlot>>();
                try
                {
                    var primary = ProfilePlan(material, groups, out family, out reason);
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
                bool changed = false;
                foreach (var group in groups)
                    changed |= TryRotateGroup(material, family + " " + group[0].Property, group, rotated, rejected, ref bytes);
                if (!changed) continue;
                report.TransformedUvMaterials++;
                foreach (var renderer in users) { var mesh = RenderMesh(renderer); if (mesh != null) meshes.Add(mesh); }
                report.Note("实验 UV：已转换" + family + "材质采样及关联贴图；未修改网格UV、未添加运行时解密");
            }
            report.TransformedUvMeshes += meshes.Count;
            report.UvTextureBytes = bytes;
        }

        // All slots driven by the same transformed coordinates must commit together.
        // Prepare and verify every mip before assigning any texture or ST on the build copy.
        private bool TryRotateGroup(Material material, string family, List<UvSlot> plan,
            Dictionary<Texture2D, Texture2D> rotated, Dictionary<Texture2D, uint> rejected, ref long bytes)
        {
            const long budget = 256L * 1024 * 1024;
            var textures = plan.Where(s => s.Texture != null).Select(s => s.Texture).Distinct().ToArray();
            if (textures.Length == 0) return false;
            if (textures.Any(t => !ProfileTextureSupported(t)) || plan.Any(s => !Finite(new Vector3(s.Scale.x, s.Scale.y, 0)) ||
                !Finite(new Vector3(s.Offset.x, s.Offset.y, 0))))
            { report.Note("实验 UV：" + family + "包含未支持格式、非自有或未完整加载的流送贴图、MirrorOnce或非有限坐标，保留"); return false; }
            long additional = textures.Where(t => !rotated.ContainsKey(t)).Sum(TexturePayloadBytes);
            if (additional > budget - bytes)
            { report.Note("实验 UV：构建新增纹理数据达到256 MiB上限，保留该采样组"); return false; }
            const string qualityReason = "BC7逐Mip画质阈值1/255未通过";
            foreach (var texture in textures)
                if (!rotated.ContainsKey(texture) && rejected.TryGetValue(texture, out var version) && version == texture.updateCount)
                { report.Note("实验 UV：" + family + "共享贴图已检查，保留该采样组：" + qualityReason); return false; }

            var pending = new Dictionary<Texture2D, Texture2D>();
            try
            {
                foreach (var texture in textures)
                {
                    if (rotated.ContainsKey(texture)) continue;
                    uint before = texture.updateCount;
                    try { pending[texture] = RotateProfileInput(texture, material.shader); }
                    catch (Bc7QualityException)
                    {
                        if (texture.updateCount == before && ProfileTextureSupported(texture)) rejected[texture] = before;
                        throw;
                    }
                }
            }
            catch (Exception error)
            {
                foreach (var copy in pending.Values) Object.DestroyImmediate(copy);
                string failureReason = error is Bc7QualityException ? qualityReason : error.GetType().Name;
                report.Note("实验 UV：" + family + "逐Mip旋转、格式或画质检查失败，保留该采样组：" + failureReason); return false;
            }
            foreach (var pair in pending)
            {
                Own(pair.Value); rotated[pair.Key] = pair.Value;
                if (settings.AuditBuild || settings.BakeLayers) TrackTextureCopy(pair.Key, pair.Value, true);
                report.TransformedUvTextures++;
                if (TryBlockFormat(pair.Key.format, out var block)) report.LosslessCompressedUvTextures++;
                else if (!pair.Key.isReadable || BytesPerPixel(pair.Key.format) == 0) report.DecodedUvTextures++;
                if (pair.Key.format == TextureFormat.BC7) report.RecompressedUvTextures++;
            }
            bytes += additional;
            foreach (var slot in plan)
            {
                if (slot.Texture != null) material.SetTexture(slot.Property, rotated[slot.Texture]);
                if (slot.Compensation != UvCompensation.None)
                {
                    material.SetTextureScale(slot.Property, slot.Scale);
                    material.SetTextureOffset(slot.Property, slot.Offset);
                }
            }
            return true;
        }

        private static void IndependentSlot(List<List<UvSlot>> groups, Material material, string property)
        {
            if (!material.HasProperty(property) || !(material.GetTexture(property) is Texture2D)) return;
            var plan = new List<UvSlot>();
            AddSlot(plan, material, property, UvCompensation.Primary);
            groups.Add(plan);
        }

        // lilGetSubTex uses the layer's own ST. Blend masks still follow uvMain.
        // Decals and animated atlases have additional transforms after ST.
        private static void LilLayer(List<List<UvSlot>> groups, Material material, string layer)
        {
            string tex = "_Main" + layer + "Tex";
            if (!Active(material, "_UseMain" + layer + "Tex") || !material.HasProperty(tex) ||
                material.GetTexture(tex) == null || VectorActive(material, tex + "_ScrollRotate") ||
                Active(material, tex + "_UVMode", tex + "IsDecal", tex + "IsLeftOnly", tex + "IsRightOnly", tex + "ShouldCopy",
                    tex + "ShouldFlipMirror", tex + "ShouldFlipCopy", tex + "IsMSDF", tex + "Angle") ||
                !material.HasProperty(tex + "DecalAnimation") || !material.HasProperty(tex + "DecalSubParam") ||
                !material.GetVector(tex + "DecalAnimation").Equals(new Vector4(1, 1, 1, 30)) ||
                !material.GetVector(tex + "DecalSubParam").Equals(new Vector4(1, 1, 0, 1))) return;
            IndependentSlot(groups, material, tex);
        }

        private List<UvSlot> ProfilePlan(Material material, List<List<UvSlot>> groups, out string family, out string reason)
        {
            family = null; reason = null;
            var shader = material.shader;
            foreach (var pair in sharedAssets)
                if (pair.Value == shader && pair.Key is Shader original) { shader = original; break; }
            if (shader == null) return null;
            string path = AssetDatabase.GetAssetPath(shader);
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(path);
            if (package == null) return null;
            var plan = new List<UvSlot>();
            if (package.name == "jp.lilxyzw.liltoon")
            {
                family = "lilToon";
                string name = shader.name;
                var supported = new[] { "lilToon", "Hidden/lilToonCutout", "Hidden/lilToonTransparent", "Hidden/lilToonOutline",
                    "Hidden/lilToonCutoutOutline", "Hidden/lilToonTransparentOutline" };
                if (package.version != "2.4.1" || !supported.Contains(name))
                { reason = "未验证版本或变体（含Lite/Fur/Gem/自定义分支）"; return null; }
                LilLayer(groups, material, "2nd");
                LilLayer(groups, material, "3rd");
                if (VectorActive(material, "_MainTex_ScrollRotate") || VectorActive(material, "_OutlineTex_ScrollRotate") ||
                    Active(material, "_UseParallax", "_UsePOM", "_UseAudioLink", "_UseGlitter") ||
                    VectorXActive(material, "_DissolveParams", "_Main2ndDissolveParams", "_Main3rdDissolveParams") ||
                    VectorActive(material, "_EmissionBlendMask_ScrollRotate") || VectorActive(material, "_Emission2ndBlendMask_ScrollRotate"))
                { reason = "滚动/旋转、视差、AudioLink、Glitter或溶解契约"; return null; }
                if (Active(material, "_UseEmission") && material.GetTexture("_EmissionBlendMask") != null ||
                    Active(material, "_UseEmission2nd") && material.GetTexture("_Emission2ndBlendMask") != null)
                { reason = "发光遮罩坐标受lilToon全局编译优化切换影响"; return null; }
                AddSlot(plan, material, "_MainTex", UvCompensation.Primary);
                AddSlot(plan, material, "_OutlineTex", UvCompensation.Primary);
                foreach (string property in new[] { "_MainColorAdjustMask", "_Main2ndBlendMask", "_Main3rdBlendMask", "_ShadowStrengthMask",
                    "_ShadowBlurMask", "_ShadowBorderMask", "_ShadowColorTex", "_Shadow2ndColorTex", "_Shadow3rdColorTex", "_RimShadeMask" })
                    if (!(material.GetFloat("_ShadowColorType") == 1 && property.EndsWith("ColorTex", StringComparison.Ordinal)))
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
                    if (material.HasProperty(alias)) plan.Add(new UvSlot { Property = alias, Texture = main.Texture,
                        Compensation = UvCompensation.Primary, Scale = main.Scale, Offset = main.Offset });
                }
            }
            else if (package.name == "com.poiyomi.toon")
            {
                family = "Poiyomi";
                if (package.version != "10.0.27" || !path.Replace('\\', '/').Contains("/Shaders/10.0/Toon/Poiyomi Toon.shader") ||
                    Active(material, "_ShaderOptimizerEnabled"))
                { reason = "未验证版本、非标准或已锁定Shader"; return null; }
                // Each sample uses its own poiUV(..., ST). Do not change the shared sampler.
                if (!VectorActive(material, "_AlphaMaskPan") && !Active(material, "_AlphaMaskUV")) IndependentSlot(groups, material, "_AlphaMask");
                if (Active(material, "_DetailEnabled"))
                {
                    foreach (string property in new[] { "_DetailTex", "_DetailMask" })
                        if (!VectorActive(material, property + "Pan") && !Active(material, property + "Stochastic", property + "UV"))
                            IndependentSlot(groups, material, property);
                }
                if (VectorActive(material, "_MainTexPan") || Active(material, "_MainTexStochastic", "_MainPixelMode", "_VideoEffectsEnable", "_ScreenSpaceMesh"))
                { reason = "主贴图滚动、随机采样、像素化、视频或屏幕空间契约"; return null; }
                AddSlot(plan, material, "_MainTex", UvCompensation.Primary);
            }
            else if (package.name == "jp.lilxyzw.nontoon")
            {
                family = "NonToon";
                reason = "基础贴图直接使用原始UV0；仅默认单贴图配置可经独立网格路线转换，其余保留";
                return null;
            }
            else if (package.name == "jp.whiteflare.unlitwf")
            {
                family = "UnlitWF（二层/背面贴图）";
                if (package.version != "2.14.0" || shader.name != "UnlitWF/WF_UnToon_Opaque")
                { reason = "未验证版本或变体"; return null; }
                // Main ST also drives procedural effects and vertex outline width: retain it.
                AddSlot(plan, material, "_TX2_MainTex", UvCompensation.Primary);
                AddSlot(plan, material, "_BKT_BackTex", UvCompensation.Primary);
            }
            return family == null ? null : plan;
        }

        private static void AddSlot(List<UvSlot> plan, Material material, string property, UvCompensation compensation)
        {
            if (!material.HasProperty(property)) return;
            var texture = material.GetTexture(property);
            // An incompatible non-2D texture makes the plan fail the support check as a whole.
            if (texture != null && !(texture is Texture2D)) throw new InvalidOperationException("Unexpected non-2D profile texture");
            var scale = material.GetTextureScale(property); var offset = material.GetTextureOffset(property);
            plan.Add(new UvSlot { Property = property, Texture = texture as Texture2D, Compensation = compensation,
                Scale = compensation == UvCompensation.Primary ? -scale : scale,
                Offset = compensation == UvCompensation.Primary ? Vector2.one - offset :
                    compensation == UvCompensation.Nested ? Vector2.one - scale - offset : offset });
        }

        private static bool Active(Material material, params string[] properties)
            => properties.Any(p => material.HasProperty(p) && material.GetFloat(p) != 0);
        private static bool VectorActive(Material material, string property)
            => material.HasProperty(property) && material.GetVector(property) != Vector4.zero;
        private static bool VectorXActive(Material material, params string[] properties)
            => properties.Any(p => material.HasProperty(p) && material.GetVector(p).x != 0);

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

        private bool ProfileBlockChangesSampling(MaterialPropertyBlock block, Material material, string family)
        {
            if (block.isEmpty) return false;
            var shader = material.shader;
            for (int index = 0; index < shader.GetPropertyCount(); index++)
            {
                string property = shader.GetPropertyName(index);
                var type = shader.GetPropertyType(index);
                if (family == "lilToon" && LilScalarSafe(material, property, type)) continue;
                if (type != ShaderPropertyType.Color && block.HasProperty(property) || type == ShaderPropertyType.Texture &&
                    (block.HasProperty(property + "_ST") || block.HasProperty(property + "_TexelSize")))
                { report.Note("实验 UV：保留材质属性块覆盖 " + property); return true; }
            }
            // Only reviewed stock profiles reach this method. Color-only values and unrelated
            // editor bookkeeping do not change their sampling. Never write the property block.
            return false;
        }

        private static bool LilScalarSafe(Material material, string property, ShaderPropertyType type)
        {
            if (type != ShaderPropertyType.Float && type != ShaderPropertyType.Range && type != ShaderPropertyType.Int) return false;
            if (property.StartsWith("_Main2ndTex", StringComparison.Ordinal) ||
                property.StartsWith("_Main3rdTex", StringComparison.Ordinal)) return false;
            // These controls can invalidate the reviewed texture-coordinate/compile-branch
            // contract. Other scalar lighting/blending/feature controls use compensated samples.
            if (new[] { "_UseParallax", "_UsePOM", "_UseAudioLink", "_UseGlitter", "_ShadowColorType" }.Contains(property)) return false;
            if (property == "_UseEmission" && material.GetTexture("_EmissionBlendMask") != null ||
                property == "_UseEmission2nd" && material.GetTexture("_Emission2ndBlendMask") != null) return false;
            return true;
        }

        private sealed class UvInputs
        {
            internal readonly List<Material> Materials = new List<Material>();
            internal readonly Dictionary<Material, List<Renderer>> Users = new Dictionary<Material, List<Renderer>>();
            internal readonly Dictionary<Transform, List<string>> Animated = new Dictionary<Transform, List<string>>();
            internal bool HasMaterialCurves;
            internal readonly HashSet<Transform> Swaps = new HashSet<Transform>();
            internal readonly HashSet<Material> SwapMaterials = new HashSet<Material>();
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

        private void IndexMaterialCurves(UvInputs inputs)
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
                    if ((settings.BakeLayers || settings.LayoutUv) && (target == null || AmbiguousShapePath(target)))
                        inputs.UnresolvedMaterialCurve = true;
                    if (objectCurve && property.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal) &&
                        property.EndsWith("]", StringComparison.Ordinal))
                    {
                        var keys = AnimationUtility.GetObjectReferenceCurve(site.Clip, binding);
                        if (settings.BakeLayers || settings.LayoutUv)
                        {
                            inputs.Swaps.Add(target);
                            foreach (var key in keys)
                                if (key.value is Material swap)
                                {
                                    inputs.SwapMaterials.Add(swap);
                                    if (sharedAssets.TryGetValue(swap, out var mapped) && mapped is Material copy)
                                        inputs.SwapMaterials.Add(copy);
                                }
                        }
                        if (keys.All(k => k.value == null || k.value is Material)) return;
                    }
                    if (target == null) return;
                    if (!inputs.Animated.TryGetValue(target, out var properties))
                        inputs.Animated.Add(target, properties = new List<string>());
                    if (!properties.Contains(property)) properties.Add(property);
                }
            }
        }

        private bool MaterialAnimated(UvInputs inputs, Renderer renderer, Material material, string family)
        {
            if (!inputs.Animated.TryGetValue(renderer.transform, out var properties)) return false;
            foreach (string binding in properties)
            {
                if (binding.StartsWith("material.", StringComparison.Ordinal))
                {
                    string property = binding.Substring(9).Split('.')[0];
                    int index = material.shader.FindPropertyIndex(property);
                    if (index >= 0 && material.shader.GetPropertyType(index) == ShaderPropertyType.Color) continue;
                    if (family == "lilToon")
                    {
                        if (index >= 0 && LilScalarSafe(material, property, material.shader.GetPropertyType(index))) continue;
                        // Unknown uniforms can still drive sampling, e.g. _MainTex_ST.
                        if (index < 0 && new[] { "_CustomGravitySize", "_DPSOrificeChannel", "_Envelope", "_LeftHand", "_RightHand",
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
