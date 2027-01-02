// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // A swapped mesh can also be the ordinary input to an unrelated renderer.
        // Keep both sides of that dependency in their original UV coordinate space.
        private readonly HashSet<Transform> uvMeshTargets = new HashSet<Transform>();
        private bool unknownUvMeshTarget;

        // Both palette changes and UV rotation must respect references outside
        // the renderer's ordinary mesh slot, including rewritten animation keys.
        private HashSet<Mesh> ProtectedMeshInputs(RendererIndex renderers)
        {
            var protectedMeshes = new HashSet<Mesh>(animatedMeshInputs);
            foreach (var input in animatedMeshInputs)
                if (sharedAssets.TryGetValue(input, out var mapped) && mapped is Mesh copy) protectedMeshes.Add(copy);
            foreach (var r in renderers.All.OfType<MeshRenderer>())
                if (r.additionalVertexStreams != null) protectedMeshes.Add(r.additionalVertexStreams);
            return protectedMeshes;
        }

        private void TransformUvTextures(RendererIndex renderers)
        {
            report.TextureBudgetBytes = settings.TextureBudgetBytes;
            report.TextureGrowthLimited = settings.LimitTextureGrowth;
            if (report.TextureGrowthLimited) report.TextureGrowthLimitBytes = settings.TextureGrowthLimitBytes;
            var inputs = new UvInputs(renderers);
            if (inputs.Materials.Count == 0) return;
            IndexMaterialCurves(inputs, renderers);
            if (settings.LimitTextures && !inputs.Materials.Any(m => TextureTarget(m, inputs.Users[m])))
            { report.Note("重点贴图保护：没有匹配的材质或共享使用者未全部选中"); return; }
            samplingPackageQueries = samplingBlockScans = samplingAnimationQueries = 0;
            if (settings.LimitTextureGrowth)
            {
                try { textureGrowth = new TextureGrowthTracker(root, settings.LayoutUv, report); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    report.TextureGrowthUnknownSkips++;
                    report.Note("贴图净增量：无法读取构建副本的贴图引用，跳过贴图实验 (" + ex.GetType().Name + ")");
                    return;
                }
            }
            sampling = new SamplingIndex(sharedAssets);
            try { ApplyTextureStages(renderers, inputs); }
            finally
            {
                var completed = sampling;
                sampling = null;
                textureGrowth = null;
                foreach (var info in completed.Shaders.Values)
                    if (info.NonToonDefaults != null) Object.DestroyImmediate(info.NonToonDefaults);
            }
        }

        private void ApplyTextureStages(RendererIndex renderers, UvInputs inputs)
        {
            if (settings.BakeLayers) BakeLayers(inputs);
            if (settings.LayoutUv) LayoutIslands(renderers, inputs);
            if (!settings.TransformUv) return;
            var cache = new RotationCache();
            TransformProfileTextures(renderers, inputs, cache);
            // This deliberately small support matrix needs no shader decoder and no lossy re-encoding.
            if (unknownDriver || inputs.HasMaterialCurves || renderers.All.Any(r => r is ParticleSystemRenderer))
            { report.Note("实验 UV：内置 Unlit 网格路线因未知驱动、粒子或材质动画保留；Shader适配结果另列"); return; }
            if (unknownUvMeshTarget)
            { report.Note("实验 UV：网格动画目标不明确，保留网格 UV"); return; }
            var protectedMeshes = ProtectedMeshInputs(renderers);
            foreach (var group in renderers.ByMesh.Where(g => g.Key != null))
            {
                var mesh = group.Key;
                if (protectedMeshes.Contains(mesh) || group.Any(r => uvMeshTargets.Contains(r.transform)))
                { report.Note("实验 UV：保留动画替换或额外顶点流引用的网格"); continue; }
                var materials = group.SelectMany(renderers.Materials).Distinct().ToArray();
                if (laidOutMaterials != null && materials.Any(laidOutMaterials.Contains)) continue;
                if (settings.LimitTextures && materials.Any(m => m == null || !TextureTarget(m, inputs.Users[m]))) continue;
                bool simpleNonToon = materials.Length == 1 && group.All(r => renderers.Materials(r).Length == 1) &&
                    mesh.subMeshCount == 1 && SimpleNonToonMaterial(materials[0]);
                if (!owned.Contains(mesh) || !mesh.isReadable || !mesh.HasVertexAttribute(VertexAttribute.TexCoord0) || mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0) != 2 ||
                    mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord0) != VertexAttributeFormat.Float32 ||
                    group.Any(r => settings.ExcludeUv.Contains(r) || r is SkinnedMeshRenderer skin && settings.Exclusions.Contains(skin) ||
                        r.HasPropertyBlock() || r.GetComponent<Cloth>() != null || r is MeshRenderer mr && mr.additionalVertexStreams != null) ||
                    materials.Length == 0 || !simpleNonToon && materials.Any(m => !UvMaterial(m)) ||
                    materials.Any(m => inputs.Users[m].Any(r => RenderMesh(r) != mesh)))
                { report.Note("实验 UV：仅支持独立可读 UV0 网格、独立材质、内置 Unlit 或默认单贴图 NonToon；手动排除或其他契约保留"); continue; }
                var plan = new List<UvSlot>();
                foreach (var material in materials)
                    AddSlot(plan, material, simpleNonToon ? "_BaseTexture" : "_MainTex",
                        simpleNonToon ? UvCompensation.None : UvCompensation.Nested);
                if (!TryRotateGroup(simpleNonToon ? "NonToon" : "Unlit", plan, cache, mesh)) continue;
                report.TransformedUvMeshes++;
                report.TransformedUvMaterials += materials.Length;
                if (simpleNonToon) report.Note("实验 UV：默认单贴图 NonToon 网格 UV0 与基础贴图已同步旋转");
            }
        }

        private bool SimpleNonToonMaterial(Material material)
        {
            if (material == null || !owned.Contains(material) || material.shader == null) return false;
            var info = SamplingFor(material.shader);
            if (info == null || info.Source.name != "NonToon" ||
                info.Path?.Replace('\\', '/') != "Packages/jp.lilxyzw.nontoon/Shaders/NonToon.scshader" ||
                info.Package?.version != "0.3.0" || !ReviewedNonToonSource(info)) return false;
            var shader = info.Source;
            var texture = material.GetTexture("_BaseTexture") as Texture2D;
            if (texture == null || material.mainTexture != texture || !ProfileTextureSupported(texture) ||
                material.GetTextureScale("_BaseTexture") != Vector2.one || material.GetTextureOffset("_BaseTexture") != Vector2.zero) return false;
            if (info.NonToonDefaults == null) info.NonToonDefaults = new Material(shader);
            var defaults = info.NonToonDefaults;
            if (!material.shaderKeywords.SequenceEqual(defaults.shaderKeywords) || material.renderQueue != defaults.renderQueue) return false;
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                string name = shader.GetPropertyName(i);
                if (name == "_BaseTexture") continue;
                switch (shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Texture:
                        if (material.GetTexture(name) != defaults.GetTexture(name)) return false;
                        break;
                    case ShaderPropertyType.Color:
                        if (material.GetColor(name) != defaults.GetColor(name)) return false;
                        break;
                    case ShaderPropertyType.Vector:
                        if (material.GetVector(name) != defaults.GetVector(name)) return false;
                        break;
                    case ShaderPropertyType.Int:
                        if (material.GetInteger(name) != defaults.GetInteger(name)) return false;
                        break;
                    default:
                        if (material.GetFloat(name) != defaults.GetFloat(name)) return false;
                        break;
                }
            }
            return true;
        }

        private static bool ReviewedNonToonSource(SamplingShader info)
        {
            if (info.NonToonApproved.HasValue) return info.NonToonApproved.Value;
            var source = AssetDatabase.LoadAllAssetsAtPath(info.Path)
                .OfType<TextAsset>().SingleOrDefault(a => a.name == "Shader Source");
            if (source == null) { info.NonToonApproved = false; return false; }
            using (var sha = SHA256.Create())
            {
                var digest = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(source.text))).Replace("-", "").ToLowerInvariant();
                info.NonToonApproved = digest == "c61fb228fddd56184bfde30e810c91d0e0f2b194a61fbe1de4896ecd45f2f3d5";
                return info.NonToonApproved.Value;
            }
        }

        private static Mesh RenderMesh(Renderer renderer) => renderer is SkinnedMeshRenderer skin ? skin.sharedMesh :
            renderer is MeshRenderer && renderer.TryGetComponent<MeshFilter>(out var filter) ? filter.sharedMesh : null;

        private static bool BuiltinShaderPath(string path) =>
            path == "Resources/unity_builtin_extra" || path == "Library/unity default resources";

        private bool BuiltinUnlit(Material material)
        {
            if (material == null || !owned.Contains(material)) return false;
            var shader = material.shader;
            if (shader == null) return false;
            string name = shader.name;
            if (name != "Unlit/Texture" && name != "Unlit/Transparent" && name != "Unlit/Transparent Cutout") return false;
            // A renamed copy never inherits the original's built-in identity.
            var info = SamplingFor(shader);
            return BuiltinShaderPath(info != null && info.Source == shader ? info.Path : AssetDatabase.GetAssetPath(shader));
        }

        private bool UvMaterial(Material material)
        {
            if (!BuiltinUnlit(material)) return false;
            var texture = material.mainTexture as Texture2D;
            if (texture == null || !texture.isReadable || BytesPerPixel(texture.format) == 0 ||
                texture.wrapModeU == TextureWrapMode.MirrorOnce || texture.wrapModeV == TextureWrapMode.MirrorOnce) return false;
            var scale = material.mainTextureScale; var offset = material.mainTextureOffset;
            return Finite(new Vector3(scale.x, scale.y, 0)) && Finite(new Vector3(offset.x, offset.y, 0)) &&
                Finite(new Vector3(1 - scale.x - offset.x, 1 - scale.y - offset.y, 0));
        }

        private static int BytesPerPixel(TextureFormat format)
        {
            switch (format)
            {
                case TextureFormat.RGBA32: case TextureFormat.ARGB32: case TextureFormat.BGRA32: return 4;
                case TextureFormat.RGB24: return 3;
                case TextureFormat.RGBAHalf: return 8;
                case TextureFormat.RGBAFloat: return 16;
                default: return 0;
            }
        }

        private Texture2D RotateTexture(Texture2D source, RepeatRotation layout)
        {
            int stride = BytesPerPixel(source.format);
            var copy = new Texture2D(source.width, source.height, source.format, source.mipmapCount,
                !GraphicsFormatUtility.IsSRGBFormat(source.graphicsFormat));
            try
            {
                if (copy.graphicsFormat != source.graphicsFormat) throw new InvalidOperationException("Texture graphics format changed");
                for (int mip = 0; mip < source.mipmapCount; mip++)
                {
                    var input = source.GetPixelData<byte>(mip).ToArray();
                    int width = Math.Max(1, source.width >> mip), height = Math.Max(1, source.height >> mip);
                    int pixels = width * height;
                    layout.ValidateSize(width, height);
                    int mask = layout.AddressMask(width, height);
                    if (input.Length != pixels * stride) throw new InvalidOperationException("Unexpected raw mip layout");
                    var output = new byte[input.Length];
                    for (int i = 0; i < pixels; i++) Buffer.BlockCopy(input, i * stride, output, ((pixels - 1 - i) ^ mask) * stride, stride);
                    copy.SetPixelData(output, mip);
                }
                copy.Apply(false, false);
                ConfigureRotatedTexture(source, copy);
                return copy;
            }
            catch { Object.DestroyImmediate(copy); throw; }
        }
    }
}
