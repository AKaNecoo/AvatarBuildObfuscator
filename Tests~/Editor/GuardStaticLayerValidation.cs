// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using AvatarTools.Obfuscation.Editor;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        public static string RunStaticLayers(string output)
        {
            results = new Results();
            SharedLayerCases();
            foreach (string mode in new[] { "layer", "island", "other-slot", "unlit", "opacity", "blend", "toggle",
                "uv", "alias", "component", "unknown", "object-key" })
                Run("Lighting curves with static textures: " + mode, () => StaticLightingCase(mode));
            Run("Static layer: exact linear channel reuse", LayerChannelReuse);
            foreach (string test in new[] { "second", "third", "linear", "bilinear", "variable", "off", "none", "selected",
                "outside", "shared", "all-users", "excluded", "mask", "blend", "two", "lighting", "offset", "animated",
                "reused", "block", "rotated", "renamed", "low-mip", "gradient", "compressed", "solid-dxt5", "different-size", "swap", "mixed", "ambiguous", "rebind", "target-lost", "colored" })
                Run("Static layer: " + test, () => LayerCase(test));
            foreach (string mode in new[] { "second", "third", "point", "linear", "cutout", "transparent", "rotation", "unreadable", "smooth" })
                Run("Rendered layer: " + mode, () => LayerRender(mode));
            foreach (string mode in new[] { "material", "renderer", "shared", "empty", "excluded", "renamed" })
                Run("Texture selection: " + mode, () => LayerScope(mode));
            foreach (string mode in new[] { "base-point", "layer-point", "base-smooth", "layer-smooth", "trilinear", "no-mips",
                "dxt5", "edge", "base-alpha", "low-alpha", "aspect", "ratio", "chain", "aniso" })
                Run("Mixed resolution: " + mode, () => MixedLayer(mode));
            foreach (string mode in new[] { "ordered", "linear", "small-overlays", "large-third", "small-base", "dxt5",
                "scroll-third", "scroll-second", "third-mask", "third-blend", "third-alpha", "third-uv", "third-filter",
                "third-animated", "third-reused", "alias", "four-to-one", "last-mip", "wrap-seam", "first-edge",
                "last-edge", "combined-edge", "budget", "exact-budget", "late-reference", "off" })
                Run("Ordered layers: " + mode, () => LayerStack(mode));
            foreach (string mode in new[] { "near", "far", "cutout", "transparent", "scroll-third", "rotation", "unreadable" })
                Run("Rendered layers: " + mode, () => LayerStackRender(mode));
            Run("Ordered layers restore every slot on invalid output", LayerStackRollback);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void StaticLightingCase(string mode)
        {
            bool island = mode == "island" || mode == "unlit" || mode == "uv" || mode == "alias";
            bool allowed = mode == "layer" || mode == "island" || mode == "other-slot";
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.bakeStaticLayers = !island;
            marker.experimentalIslandLayout = island;
            marker.renameAssets = false;
            marker.limitTextureGrowth = true;
            marker.textureGrowthMiB = 0;
            var mesh = island ? IslandMesh("local") : Mesh();
            var skin = Renderer(root, "Body", mesh);
            var material = Track(new Material(Shader.Find(mode == "unlit" ? "Unlit/Texture" : "lilToon")));
            skin.sharedMaterial = material;
            var basis = island ? IslandImageInput("local") : LayerPixels(false, "second");
            var first = LayerPixels(true, "second");
            var last = LayerPixels(false, "third");
            if (island) material.mainTexture = basis;
            else SetLayerStack(material, basis, first, last, .72f, .61f);

            string key;
            switch (mode)
            {
                case "other-slot": key = "_GL_LevelMin"; break;
                case "uv": key = "_MainTex_ST.y"; break;
                case "alias": key = "_LightMinLimitExtra"; break;
                case "component": key = "_GL_LevelMin.w"; break;
                case "opacity": key = "_Color2nd.a"; break;
                case "blend": key = "_Main2ndTexBlendMode"; break;
                case "toggle": key = "_UseMain3rdTex"; break;
                case "unknown": key = "_UnknownLight"; break;
                default: key = "_LightMinLimit"; break;
            }
            var clip = SamplingCurves(root, "_AsUnlit", key, "_LightMaxLimit");
            if (mode == "object-key")
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Body",
                    typeof(SkinnedMeshRenderer), "material._GL_BlendPower"),
                    new[] { new ObjectReferenceKeyframe { value = LayerPixels(true, "independent") } });
            var before = EditorJsonUtility.ToJson(material);
            var uv = mesh.uv;
            var report = Process(root);
            Check(report.BakedLayers == (!island && allowed ? 2 : 0) && report.DetachedLayers == report.BakedLayers &&
                report.LocalIslandMaterials == (island && allowed ? 1 : 0) && report.WrappedIslandMaterials == 0,
                "Incorrect lighting dependency guard: " + string.Join(" / ", report.Notes));
            Check(before == EditorJsonUtility.ToJson(material) && uv.SequenceEqual(mesh.uv), "Source changes");
            if (!allowed)
            {
                Check(skin.sharedMaterial.mainTexture == basis && (!island || skin.sharedMesh.uv.SequenceEqual(uv)),
                    "Partial texture change");
                return;
            }
            var copy = root.GetComponent<Animator>().runtimeAnimatorController.animationClips.First();
            var curve = AnimationUtility.GetCurveBindings(copy).Single(b => b.propertyName == "material." + key);
            Check(Math.Abs(AnimationUtility.GetEditorCurve(copy, curve).Evaluate(.5f) - .5f) < .0001f,
                "Lighting curve changed");
            if (!island) CheckLayerPixels(new[] { basis, first, last }, (Texture2D)skin.sharedMaterial.mainTexture,
                .72f, .61f, QualitySettings.activeColorSpace == ColorSpace.Linear);
        }

        private static void LayerChannelReuse()
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var blend = typeof(GuardProcessor).GetMethod("BlendLayerPixels", flags);
            var channels = Enumerable.Range(0, 256).Select(i => Mathf.GammaToLinearSpace(i / 255f)).ToArray();
            var basis = new byte[4 * 65536];
            var layer = new byte[basis.Length];
            var actual = new byte[basis.Length];
            var table = new int[65536];
            const float opacity = .73125f;
            // Every pair occurs for all RGB channels. Exercise hits, alpha changes
            // between mips and the two endpoints where sentinel mistakes show up.
            foreach (int alpha in new[] { 0, 255, 127, 127 })
            {
                for (int pair = 0; pair < 65536; pair++)
                {
                    int i = pair * 4;
                    basis[i] = basis[i + 1] = basis[i + 2] = (byte)(pair >> 8);
                    basis[i + 3] = (byte)(255 - (pair & 255));
                    layer[i] = layer[i + 1] = layer[i + 2] = (byte)(pair & 255);
                    layer[i + 3] = (byte)alpha;
                }
                Array.Copy(basis, actual, basis.Length);
                blend.Invoke(null, new object[] { actual, layer, opacity, channels, true, table });
                float weight = alpha * (opacity / 255f);
                for (int i = 0; i < basis.Length; i += 4)
                {
                    float v = channels[basis[i]] * (1f - weight) + channels[layer[i]] * weight;
                    byte expected = (byte)Math.Min(255, Math.Max(0, (int)(Mathf.LinearToGammaSpace(v) * 255f + .5f)));
                    if (actual[i] != expected || actual[i + 1] != expected || actual[i + 2] != expected ||
                        actual[i + 3] != basis[i + 3])
                        throw new InvalidOperationException("Layer mismatch for pair " + i / 4 + ", alpha " + alpha);
                }
            }
        }

        private static void LayerScope(string mode)
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            var marker = f.Item1.GetComponent<AvatarBuildObfuscator>();
            var other = Renderer(f.Item1, "Other", Mesh());
            other.sharedMaterial = mode == "shared" ? f.Item3 : Track(new Material(f.Item3));
            marker.limitTextureProtection = true;
            if (mode == "renderer" || mode == "shared") marker.textureProtectionRenderers = new Renderer[] { f.Item2 };
            else if (mode != "empty") marker.textureProtectionMaterials = new[] { f.Item3 };
            if (mode == "excluded") marker.excludeUvRenderers = new Renderer[] { f.Item2 };
            marker.renameAssets = mode == "renamed";
            int count = mode == "renderer" || mode == "material" || mode == "renamed" ? 1 : 0;
            var scale = f.Item3.mainTextureScale;
            var report = Process(f.Item1);
            Check(report.TransformedUvMaterials == count && f.Item2.sharedMaterial.mainTextureScale == (count == 1 ? -scale : scale) &&
                other.sharedMaterial.mainTextureScale == scale && f.Item3.mainTextureScale == scale, "UV scope leaked");
        }

        private static void MixedLayer(string mode)
        {
            var f = UvFixture();
            var marker = f.Item1.GetComponent<AvatarBuildObfuscator>();
            marker.bakeStaticLayers = true;
            marker.experimentalUvTransform = mode == "base-point";
            bool smallBase = mode.StartsWith("base-", StringComparison.Ordinal);
            bool point = mode.EndsWith("-point", StringComparison.Ordinal) || mode == "dxt5";
            bool accept = point || mode == "base-smooth" || mode == "layer-smooth" || mode == "trilinear" || mode == "no-mips";
            Texture2D Input(bool overlay)
            {
                bool small = smallBase != overlay;
                int w = small ? (mode == "ratio" ? 4 : 8) : 16;
                int h = mode == "aspect" ? 16 : w;
                var t = Track(new Texture2D(w, h, TextureFormat.RGBA32, mode != "no-mips" && mode != "low-alpha" && !(small && mode == "chain"), false));
                t.filterMode = point ? FilterMode.Point : mode == "trilinear" ? FilterMode.Trilinear : FilterMode.Bilinear;
                t.anisoLevel = mode == "aniso" ? 4 : 1;
                t.wrapMode = mode == "base-smooth" ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                for (int mip = 0; mip < t.mipmapCount; mip++)
                {
                    int width = Math.Max(1, w >> mip);
                    var pixels = new Color32[width * Math.Max(1, h >> mip)];
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        int x = i % width;
                        byte value = (byte)(mode == "edge" ? x * 30 : point ? (i % 2) * 64 : Math.Min(x, width - x));
                        pixels[i] = overlay ? new Color32(218, (byte)(70 + value), (byte)(40 + mip * 20), 128) :
                            new Color32(20, (byte)(70 + value), 190, (byte)(mode == "base-alpha" && i == 0 ? 0 : 255));
                        if (mode == "low-alpha") pixels[i] = overlay ?
                            new Color32(255, 255, 255, (byte)((x & 1) + (i / width & 1))) : new Color32(0, 0, 0, 255);
                        if (mode == "dxt5") pixels[i] = overlay ? new Color32(255,0,0,255) : new Color32(0,0,255,255);
                    }
                    t.SetPixels32(pixels, mip);
                }
                t.Apply(false);
                if (mode == "dxt5") EditorUtility.CompressTexture(t, TextureFormat.DXT5, TextureCompressionQuality.Best);
                return t;
            }
            var basis = Input(false);
            var layer = Input(true);
            var m = Track(new Material(Shader.Find("lilToon")));
            f.Item2.sharedMaterial = m;
            m.SetFloat("_Cull", 0);
            m.SetFloat("_AsUnlit", 1);
            m.SetTexture("_MainTex", basis);
            m.SetTexture("_Main2ndTex", layer);
            m.SetFloat("_UseMain2ndTex", 1);
            string original = EditorJsonUtility.ToJson(m);
            var before = UvPixels(f.Item1);
            var report = Process(f.Item1);
            var actual = f.Item2.sharedMaterial;
            var result = (Texture2D)actual.GetTexture("_MainTex");
            Check(report.BakedLayers == (accept ? 1 : 0) && report.DetachedLayers == report.BakedLayers &&
                (actual.GetTexture("_Main2ndTex") == null) == accept, "Mixed layer " + string.Join(" | ", report.Notes));
            Check(EditorJsonUtility.ToJson(m) == original && result.width == (accept ? 16 : basis.width) &&
                result.format == basis.format && result.mipmapCount == (accept ? Math.Max(basis.mipmapCount, layer.mipmapCount) : basis.mipmapCount),
                "Storage, source or grid mismatch");
            int difference = PixelDifference(before, UvPixels(f.Item1));
            Check(difference <= (accept ? 3 : 0), "Mixed layer render difference " + difference);
            if (!accept) return;
            Check(report.LayerTextureBytes == result.GetRawTextureData<byte>().Length, "Wrong budget size");
            if (mode != "layer-point") return;
            // Reference the same normalized pixel center, independently of the upsizer.
            for (int mip = 0; mip < result.mipmapCount; mip++)
            {
                int side = 16 >> mip, coarse = Math.Max(0, mip - 1);
                var art = layer.GetPixels32(coarse);
                var low = basis.GetPixels32(mip);
                var pixels = result.GetPixels32(mip);
                for (int i = 0; i < pixels.Length; i++)
                {
                    var sample = art[mip == 0 ? (i / side / 2) * 8 + (i % side / 2) : i];
                    Color a = low[i], b = sample;
                    bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
                    Color expected = Color.Lerp(linear ? a.linear : a, linear ? b.linear : b, b.a);
                    Color32 value = linear ? expected.gamma : expected;
                    Check(Math.Abs(value.g - pixels[i].g) <= 1 && Math.Abs(value.b - pixels[i].b) <= 1 &&
                        pixels[i].a == low[i].a, "Mixed mip " + mip + " pixel " + i + " got " + pixels[i] + " expected RGB " + value);
                }
            }
        }

        private static void LayerRender(string mode)
        {
            var f = UvFixture();
            var marker = f.Item1.GetComponent<AvatarBuildObfuscator>();
            marker.bakeStaticLayers = true;
            marker.experimentalUvTransform = mode == "rotation";
            string shader = mode == "cutout" ? "Hidden/lilToonCutout" :
                mode == "transparent" ? "Hidden/lilToonTransparent" : "lilToon";
            var m = Track(new Material(Shader.Find(shader)));
            f.Item2.sharedMaterial = m;
            bool linear = mode == "linear";
            var basis = Track(new Texture2D(16, 16, TextureFormat.RGBA32, true, linear));
            var layer = Track(new Texture2D(16, 16, TextureFormat.RGBA32, true, linear));
            basis.filterMode = layer.filterMode = mode == "point" ? FilterMode.Point : FilterMode.Bilinear;
            basis.anisoLevel = layer.anisoLevel = 1;
            var basePixels = Enumerable.Range(0, 256).Select(i => new Color32(30, (byte)(40 + i % 16 * 6), 200, 255)).ToArray();
            var art = Enumerable.Range(0, 256).Select(i => new Color32(225, (byte)(40 + i % 16 * 6), 10,
                (byte)(mode == "point" || mode == "smooth" ? i : 152))).ToArray();
            basis.SetPixels32(basePixels);
            layer.SetPixels32(art);
            basis.Apply(true, mode == "unreadable");
            layer.Apply(true, mode == "unreadable");
            string id = mode == "third" ? "3rd" : "2nd";
            m.SetFloat("_Cull", 0);
            m.SetFloat("_AsUnlit", 1);
            m.SetTexture("_MainTex", basis);
            m.SetTexture("_Main" + id + "Tex", layer);
            m.SetColor("_Color" + id, new Color(1, 1, 1, .8f));
            var without = UvPixels(f.Item1);
            m.SetFloat("_UseMain" + id + "Tex", 1);
            var before = UvPixels(f.Item1);
            Check(PixelDifference(without, before) > 10, "Layer invisible in control");
            var report = Process(f.Item1);
            var after = UvPixels(f.Item1);
            int delta = PixelDifference(before, after);
            Check(report.BakedLayers == 1 && report.DetachedLayers == 1 && delta <= 3,
                "Layer render " + report.BakedLayers + "/" + report.DetachedLayers + ", difference " + delta + " " + string.Join(" | ", report.Notes));
        }

        private static Texture2D LayerPixels(bool overlay, string test)
        {
            var t = Track(new Texture2D(16, 16, TextureFormat.RGBA32, true, test == "linear"));
            t.filterMode = test == "bilinear" || test == "gradient" ? FilterMode.Bilinear :
                test == "low-mip" ? FilterMode.Trilinear : FilterMode.Point;
            t.anisoLevel = 1;
            for (int mip = 0; mip < t.mipmapCount; mip++)
            {
                var colors = new Color32[256 >> (2 * mip)];
                for (int i = 0; i < colors.Length; i++)
                {
                    byte a = (byte)(test == "low-mip" && mip == 4 ? 0 :
                        (test == "variable" || test == "gradient") && i % 2 == 1 ? 0 : 255);
                    colors[i] = overlay ? new Color32((byte)(test == "gradient" && i % 2 == 0 ? 0 : 255), (byte)(mip * 40), 0, a) :
                        new Color32(0, 0, 255, 255);
                }
                t.SetPixels32(colors, mip);
            }
            if (test == "solid-dxt5")
                for (int mip = 0; mip < t.mipmapCount; mip++)
                    t.SetPixels32(Enumerable.Repeat(overlay ? new Color32(255,0,0,255) : new Color32(0,0,255,255),
                        256 >> (2 * mip)).ToArray(), mip);
            t.Apply(false);
            if (test == "compressed" || test == "solid-dxt5") EditorUtility.CompressTexture(t, TextureFormat.DXT5, TextureCompressionQuality.Best);
            return t;
        }

        private static void LayerCase(string test)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.renameAssets = test == "renamed";
            marker.experimentalUvTransform = test == "rotated";
            marker.bakeStaticLayers = test != "off";
            var renderer = Renderer(root, "Clothing", Mesh());
            var material = Track(new Material(Shader.Find("lilToon")));
            renderer.sharedMaterial = material;
            var basis = LayerPixels(false, test);
            var overlay = test == "different-size" ? Track(new Texture2D(8, 8)) : LayerPixels(true, test);
            string layer = test == "third" ? "3rd" : "2nd", slot = "_Main" + layer + "Tex";
            material.SetTexture("_MainTex", basis);
            material.SetTexture(slot, overlay);
            material.SetFloat("_UseMain" + layer + "Tex", 1);
            if (test == "mask") material.SetTexture("_Main2ndBlendMask", basis);
            if (test == "blend") material.SetFloat("_Main2ndTexBlendMode", 1);
            if (test == "lighting") material.SetFloat("_Main2ndEnableLighting", .5f);
            if (test == "offset") material.SetTextureOffset(slot, new Vector2(.1f, 0));
            if (test == "two") material.SetFloat("_UseMain3rdTex", 1);
            if (test == "reused") material.SetTexture("_MatCapBlendMask", overlay);
            if (test == "colored") material.SetColor("_Color2nd", Color.red);
            if (test == "ambiguous") Renderer(root, "Clothing", Mesh());
            if (test == "target-lost")
            {
                marker.limitTextureProtection = true;
                marker.textureProtectionRenderers = new[] { Renderer(Root(), "Clothing", Mesh()) };
            }
            if (test == "mixed")
            {
                var extra = Renderer(root, "Different", Mesh());
                extra.sharedMaterial = Track(new Material(material));
                extra.sharedMaterial.SetTexture("_MainTex", LayerPixels(false, test));
                extra.sharedMaterial.SetTexture("_Main2ndTex", LayerPixels(true, test));
                extra.sharedMaterial.SetFloat("_Main2ndTexBlendMode", 3);
            }
            if (test == "swap")
            {
                var clip = Track(new AnimationClip());
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Clothing",
                    typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]"),
                    new[] { new ObjectReferenceKeyframe { time = 0, value = material } });
                Controller(root, clip);
            }
            if (test == "block")
            {
                var block = new MaterialPropertyBlock();
                block.SetColor("_Color", Color.red);
                renderer.SetPropertyBlock(block);
            }
            if (test == "animated")
            {
                var clip = Track(new AnimationClip());
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Clothing", typeof(SkinnedMeshRenderer),
                    "material._Color2nd.a"), AnimationCurve.Linear(0, 0, 1, 1));
                Controller(root, clip);
            }
            if (test == "none" || test == "selected" || test == "outside" || test == "shared" || test == "all-users")
            {
                marker.limitTextureProtection = true;
                if (test == "selected") marker.textureProtectionMaterials = new[] { material };
                var extra = Renderer(root, "Other", Mesh());
                if (test == "outside") marker.textureProtectionRenderers = new Renderer[] { extra };
                if (test == "shared" || test == "all-users")
                {
                    extra.sharedMaterial = material;
                    marker.textureProtectionRenderers = test == "shared" ? new Renderer[] { renderer } : new Renderer[] { renderer, extra };
                }
            }
            if (test == "excluded") marker.excludeUvRenderers = new Renderer[] { renderer };
            string source = EditorJsonUtility.ToJson(material);
            var processor = new GuardProcessor(root, new GuardSettings(marker), value => Track(value));
            var report = processor.Run();
            var actual = renderer.sharedMaterial;
            bool baked = new[] { "second", "third", "linear", "bilinear", "variable", "selected", "all-users", "rotated", "renamed", "solid-dxt5", "mixed", "rebind" }.Contains(test);
            if (test == "compressed") baked = report.BakedLayers > 0;
            Check(report.BakedLayers == (baked ? 1 : 0) && report.DetachedLayers == report.BakedLayers,
                "Unexpected bake " + report.BakedLayers + "/" + report.DetachedLayers + " " + string.Join(" | ", report.Notes));
            Check((actual.GetTexture(slot) == null) == baked && actual.GetFloat("_UseMain" + layer + "Tex") == (baked ? 0 : 1), "Partial commit");
            var result = (Texture2D)actual.GetTexture("_MainTex");
            Check(result.format == basis.format && result.mipmapCount == basis.mipmapCount, "Storage changed");
            if (test == "mixed") Check(root.GetComponentsInChildren<SkinnedMeshRenderer>().Single(r => r != renderer)
                .sharedMaterial.GetTexture(slot) != null, "Unrelated layer changed");
            if (test == "rebind")
            {
                actual.SetTexture("_MatCapBlendMask", overlay);
                Check(new BuildAuditCompletion().OnPreprocessAvatar(root) && report.DetachedLayers == 0, "Late reference not detected");
            }
            if (baked && test != "rotated" && test != "compressed" && test != "solid-dxt5")
                for (int i = 0; i < result.mipmapCount; i++)
                {
                    var pixels = result.GetPixels32(i);
                    Check(pixels[0].r == 255 && Math.Abs(pixels[0].g - i * 40) <= 1 && pixels[0].b == 0, "Mip " + i);
                    if (test == "variable" && pixels.Length > 1) Check(pixels[1].b == 255, "Lost background");
                }
            Check(EditorJsonUtility.ToJson(material) == source && material.GetTexture(slot) == overlay &&
                material.GetTexture("_MainTex") == basis, "Source changed");
        }
    }
}
