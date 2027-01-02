// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Linq;
using System.Reflection;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private static void SetLayerStack(Material m, Texture2D basis, Texture2D first, Texture2D last,
            float firstOpacity, float lastOpacity)
        {
            m.SetTexture("_MainTex", basis);
            m.SetTexture("_Main2ndTex", first);
            m.SetTexture("_Main3rdTex", last);
            m.SetFloat("_UseMain2ndTex", 1);
            m.SetFloat("_UseMain3rdTex", 1);
            m.SetColor("_Color2nd", new Color(1, 1, 1, firstOpacity));
            m.SetColor("_Color3rd", new Color(1, 1, 1, lastOpacity));
        }

        private static void LayerStack(string mode)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.renameAssets = false;
            marker.bakeStaticLayers = mode != "off";
            marker.limitTextureGrowth = true;
            marker.textureGrowthMiB = 0;
            marker.textureBudgetMiB = 1;
            var renderer = Renderer(root, "Clothes", Mesh());
            var m = Track(new Material(Shader.Find("lilToon")));
            renderer.sharedMaterial = m;
            bool budget = mode == "budget" || mode == "exact-budget";
            bool edge = mode.EndsWith("-edge", StringComparison.Ordinal);
            bool linear = mode == "linear" || edge || mode == "wrap-seam";
            float lower = edge || mode == "dxt5" ? 1f : .72f;
            float upper = edge || mode == "dxt5" ? 1f : .61f;
            int size = budget ? 512 : 16;
            Texture2D Input(int channel, int width)
            {
                var t = Track(new Texture2D(width, width, TextureFormat.RGBA32, mode != "exact-budget", linear));
                t.filterMode = mode == "last-mip" ? FilterMode.Trilinear :
                    edge || mode == "wrap-seam" ? FilterMode.Bilinear : FilterMode.Point;
                t.anisoLevel = 0;
                t.wrapMode = TextureWrapMode.Repeat;
                for (int mip = 0; mip < t.mipmapCount; mip++)
                {
                    int w = width >> mip;
                    var colors = new Color32[w * w];
                    for (int i = 0; i < colors.Length; i++)
                    {
                        int x = i % w;
                        if (edge)
                        {
                            // Each covariance bound is below the threshold on its
                            // own, but their sum exceeds it at every odd column.
                            bool vary = channel == 1 && mode != "last-edge" || channel == 2 && mode != "first-edge";
                            int step = vary ? x % 2 : 0;
                            colors[i] = new Color32((byte)(16 + step * (11 + channel)), 40, 50,
                                (byte)(vary ? step * 32 : 64));
                        }
                        else if (mode == "wrap-seam")
                            colors[i] = channel == 2 ? new Color32((byte)(32 + x), 40, 50, (byte)(12 * x)) :
                                new Color32(16, 40, 50, 255);
                        else if (mode == "dxt5")
                            colors[i] = channel == 0 ? new Color32(0, 0, 255, 255) : channel == 1 ?
                                new Color32(255, 0, 0, 255) : new Color32(0, 255, 0, 255);
                        else if (mode == "last-mip")
                            colors[i] = channel == 0 ? new Color32(20, 30, 190, 255) : channel == 1 ?
                                new Color32(220, 60, 15, 135) : w == 1 ?
                                new Color32(255, 0, 0, 0) : new Color32(0, 255, 0, 180);
                        else
                            colors[i] = channel == 0 ? new Color32(20, (byte)(70 + mip * 9), 180, (byte)(x % 16 * 17)) :
                                channel == 1 ? new Color32(230, (byte)(mip * 20), 35, (byte)(105 + i % 137)) :
                                new Color32(5, 195, (byte)(60 + mip * 12), (byte)(175 - i % 81));
                    }
                    t.SetPixels32(colors, mip);
                }
                t.Apply(false);
                if (mode == "dxt5") EditorUtility.CompressTexture(t, TextureFormat.DXT5, TextureCompressionQuality.Best);
                return t;
            }
            var basis = Input(0, mode == "small-base" || mode == "large-third" ? 8 : size);
            var first = Input(1, mode == "small-overlays" || mode == "large-third" || mode == "four-to-one" ? 8 : size);
            var last = mode == "alias" ? first : Input(2, mode == "small-overlays" ? 8 : mode == "four-to-one" ? 32 : size);
            SetLayerStack(m, basis, first, last, lower, upper);
            var motion = new Vector4(.1f, .2f, 0, 0);
            if (mode == "scroll-second") m.SetVector("_Main2ndTex_ScrollRotate", motion);
            if (mode == "scroll-third") m.SetVector("_Main3rdTex_ScrollRotate", motion);
            if (mode == "third-mask") m.SetTexture("_Main3rdBlendMask", Input(0, size));
            if (mode == "third-blend") m.SetFloat("_Main3rdTexBlendMode", 1);
            if (mode == "third-alpha") m.SetFloat("_Main3rdTexAlphaMode", 1);
            if (mode == "third-uv") m.SetFloat("_Main3rdTex_UVMode", 1);
            if (mode == "third-filter") last.filterMode = FilterMode.Bilinear;
            if (mode == "third-reused") m.SetTexture("_MatCapBlendMask", last);
            if (mode == "third-animated")
            {
                var clip = Track(new AnimationClip());
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Clothes", typeof(SkinnedMeshRenderer),
                    "material._Color3rd.a"), AnimationCurve.Linear(0, 0, 1, 1));
                Controller(root, clip);
            }

            var textures = new[] { basis, first, last };
            var bytes = textures.Select(t => t.GetRawTextureData<byte>().ToArray()).ToArray();
            var source = EditorJsonUtility.ToJson(m);
            var report = Process(root);
            var actual = renderer.sharedMaterial;
            var result = (Texture2D)actual.GetTexture("_MainTex");
            int count = mode == "scroll-third" ? 1 :
                new[] { "ordered", "linear", "small-overlays", "large-third", "small-base", "dxt5",
                    "first-edge", "last-edge", "exact-budget", "late-reference" }.Contains(mode) ? 2 : 0;
            Check(report.BakedLayers == count && report.DetachedLayers == count,
                "Wrong layer counts " + report.BakedLayers + "/" + report.DetachedLayers + " " + string.Join(" | ", report.Notes));
            Check(actual.GetTexture("_Main2ndTex") == (count == 0 ? first : null) &&
                actual.GetTexture("_Main3rdTex") == (count == 2 ? null : last) &&
                actual.GetFloat("_UseMain2ndTex") == (count == 0 ? 1 : 0) &&
                actual.GetFloat("_UseMain3rdTex") == (count == 2 ? 0 : 1) && (result == basis) == (count == 0),
                "Unexpected partial write or lost live layer");
            if (count == 1) Check(actual.GetVector("_Main3rdTex_ScrollRotate").Equals(motion), "Third motion changed");
            Check(source == EditorJsonUtility.ToJson(m) &&
                textures.Select((t, i) => t.GetRawTextureData<byte>().SequenceEqual(bytes[i])).All(v => v), "Source inputs changed");
            long outputBytes = count == 0 ? 0 : result.GetRawTextureData<byte>().Length;
            long freed = count == 0 ? 0 : bytes.Take(count + 1).Sum(data => (long)data.Length);
            Check(report.LayerTextureBytes == outputBytes && report.TextureGrowthBytes == outputBytes - freed &&
                report.TextureBudgetSkips == (mode == "budget" ? 1 : 0) && report.TextureGrowthSkips == 0 &&
                report.TextureGrowthUnknownSkips == 0, "Budget must charge one output and release only detached inputs");
            if (count == 0) return;
            Check(result.width == size && result.height == size && result.format == basis.format &&
                result.graphicsFormat == basis.graphicsFormat && result.mipmapCount == textures.Max(t => t.mipmapCount) &&
                result.filterMode == basis.filterMode && result.wrapModeU == basis.wrapModeU && result.wrapModeV == basis.wrapModeV,
                "Grid, format, mip chain or sampling changed");
            if (mode == "late-reference")
            {
                actual.SetTexture("_MatCapBlendMask", last);
                Check(new BuildAuditCompletion().OnPreprocessAvatar(root) && report.DetachedLayers == 1,
                    "Only the newly reachable layer should lose credit");
            }
            if (mode == "dxt5" || budget) return;
            CheckLayerPixels(textures, result, lower, count == 2 ? upper : 0,
                !linear && QualitySettings.activeColorSpace == ColorSpace.Linear);
        }

        private static void CheckLayerPixels(Texture2D[] inputs, Texture2D output, float lower, float upper, bool srgb)
        {
            for (int mip = 0; mip < output.mipmapCount; mip++)
            {
                int w = Math.Max(1, output.width >> mip);
                int Level(Texture2D input) => input.width == output.width ? mip : Math.Max(0, mip - 1);
                var pixels = inputs.Select(t => t.GetPixels32(Level(t))).ToArray();
                var actual = output.GetPixels32(mip);
                Color Sample(int channel, int i)
                {
                    int side = Math.Max(1, inputs[channel].width >> Level(inputs[channel]));
                    Color value = pixels[channel][(i / w * side / w) * side + (i % w * side / w)];
                    return srgb ? value.linear : value;
                }
                for (int i = 0; i < actual.Length; i++)
                {
                    Color a = Sample(0, i), b = Sample(1, i), c = Sample(2, i);
                    Color rgb = Color.Lerp(Color.Lerp(a, b, lower * b.a), c, upper * c.a);
                    Color32 expected = srgb ? rgb.gamma : rgb;
                    var p = actual[i];
                    if (Math.Abs(p.r - expected.r) > 1 || Math.Abs(p.g - expected.g) > 1 ||
                        Math.Abs(p.b - expected.b) > 1 || p.a != ((Color32)a).a)
                        throw new InvalidOperationException("Wrong layer order, sampling or alpha at mip " + mip + ", pixel " + i);
                }
            }
        }

        private static void LayerStackRender(string mode)
        {
            var f = UvFixture();
            var root = f.Item1;
            var renderer = f.Item2;
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.bakeStaticLayers = true;
            marker.experimentalUvTransform = mode == "rotation";
            marker.renameAssets = mode == "rotation";
            bool cutout = mode == "cutout", transparent = mode == "transparent", moving = mode == "scroll-third";
            var m = Track(new Material(Shader.Find(cutout ? "Hidden/lilToonCutout" :
                transparent ? "Hidden/lilToonTransparent" : "lilToon")));
            renderer.sharedMaterial = m;
            m.SetFloat("_Cull", 0);
            m.SetFloat("_AsUnlit", 1);
            Texture2D Input(int channel)
            {
                var t = Track(new Texture2D(64, 64, TextureFormat.RGBA32, true, false));
                t.filterMode = FilterMode.Trilinear;
                t.anisoLevel = 1;
                for (int mip = 0; mip < t.mipmapCount; mip++)
                {
                    int w = t.width >> mip;
                    var pixels = new Color32[w * w];
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        int x = i % w * 64 / w;
                        byte alpha = (byte)(cutout || transparent ? Math.Min(255, x * 6) : 255);
                        pixels[i] = channel == 0 ? new Color32(30, (byte)(40 + x), 195, alpha) :
                            channel == 1 ? new Color32((byte)(230 - 12 * mip), 30, 15, 183) :
                            new Color32(20, (byte)(x < 32 ? 230 : 125), (byte)(40 + 20 * mip), 174);
                    }
                    t.SetPixels32(pixels, mip);
                }
                t.Apply(false, mode == "unreadable");
                return t;
            }
            SetLayerStack(m, Input(0), Input(1), Input(2), .72f, .61f);
            if (mode == "far")
            {
                // Minify the same geometry from about 98 to 12 pixels across,
                // forcing the GPU to sample lower levels of the 64-pixel inputs.
                renderer.transform.localScale = Vector3.one * .125f;
                renderer.transform.localPosition = new Vector3(.4375f, .4375f, 0);
            }
            if (moving) m.SetVector("_Main3rdTex_ScrollRotate", new Vector4(.2f, 0, 0, 0));
            Color32[] Render(float phase = 0)
            {
                if (!moving) return UvPixels(root);
                // Compare the same two phases regardless of the editor clock.
                var original = renderer.sharedMaterial;
                var probe = Track(new Material(original));
                probe.SetVector("_Main3rdTex_ScrollRotate", Vector4.zero);
                probe.SetTextureOffset("_Main3rdTex", new Vector2(phase, 0));
                try { renderer.sharedMaterial = probe; return UvPixels(root); }
                finally { renderer.sharedMaterial = original; }
            }
            m.SetFloat("_UseMain3rdTex", 0);
            m.SetFloat("_UseMain2ndTex", 0);
            var plain = Render();
            m.SetFloat("_UseMain2ndTex", 1);
            var second = Render();
            m.SetFloat("_UseMain3rdTex", 1);
            var before = Render();
            Check(PixelDifference(plain, second) > 10 && PixelDifference(second, before) > 10,
                "Both layers must be visible in the controls");
            var shifted = moving ? Render(.375f) : null;
            if (moving) Check(PixelDifference(before, shifted) > 10, "Third layer has no visible motion");
            var report = Process(root);
            int delta = PixelDifference(before, Render());
            if (moving) delta = Math.Max(delta, PixelDifference(shifted, Render(.375f)));
            Check(report.BakedLayers == (moving ? 1 : 2) && report.DetachedLayers == report.BakedLayers &&
                (mode != "rotation" || report.TransformedUvTextures > 0) && delta <= 3,
                "Layer render " + report.BakedLayers + "/" + report.DetachedLayers +
                ", difference " + delta + " " + string.Join(" | ", report.Notes));
        }

        private static void LayerStackRollback()
        {
            // A mismatched grid is caught by readback after all writes. Use the
            // production commit and rollback paths without an injection hook.
            var m = Track(new Material(Shader.Find("lilToon")));
            var basis = LayerPixels(false, "second");
            var first = LayerPixels(true, "second");
            var last = LayerPixels(true, "third");
            SetLayerStack(m, basis, first, last, .5f, .75f);
            var processor = typeof(GuardProcessor);
            var planType = processor.GetNestedType("LayerPlan", BindingFlags.NonPublic);
            var layerType = processor.GetNestedType("LayerInput", BindingFlags.NonPublic);
            var plan = Activator.CreateInstance(planType, true);
            void Set(object item, string field, object value) => item.GetType().GetField(field,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(item, value);
            object Layer(string layer, Texture2D image)
            {
                var input = Activator.CreateInstance(layerType, true);
                Set(input, "Slot", "_Main" + layer + "Tex");
                Set(input, "Toggle", "_UseMain" + layer + "Tex");
                Set(input, "Texture", image);
                return input;
            }
            Set(plan, "Material", m);
            Set(plan, "Basis", basis);
            Set(plan, "Target", basis);
            Set(plan, "First", Layer("2nd", first));
            Set(plan, "Last", Layer("3rd", last));
            var wrong = Track(new Texture2D(8, 8, TextureFormat.RGBA32, true));
            var commit = processor.GetMethod("CommitLayers", BindingFlags.NonPublic | BindingFlags.Static);
            Check(!(bool)commit.Invoke(null, new object[] { plan, wrong }), "Invalid output committed");
            Check(m.GetTexture("_MainTex") == basis && m.GetTexture("_Main2ndTex") == first &&
                m.GetTexture("_Main3rdTex") == last && m.GetFloat("_UseMain2ndTex") == 1 &&
                m.GetFloat("_UseMain3rdTex") == 1, "Layer rollback incomplete");

            var other = Track(new Material(m));
            var next = Activator.CreateInstance(planType, true);
            Set(next, "Material", other);
            Set(next, "Basis", basis);
            Set(next, "Target", basis);
            Set(next, "First", Layer("2nd", first));
            Set(next, "Last", Layer("3rd", last));
            var batch = (System.Collections.IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>)
                .MakeGenericType(planType));
            var outputs = (System.Collections.IDictionary)Activator.CreateInstance(typeof(System.Collections.Generic.Dictionary<,>)
                .MakeGenericType(planType, typeof(Texture2D)));
            batch.Add(plan);
            batch.Add(next);
            outputs.Add(plan, first);
            outputs.Add(next, wrong);
            var joint = processor.GetMethod("CommitLayerBatch", BindingFlags.NonPublic | BindingFlags.Static);
            Check(!(bool)joint.Invoke(null, new object[] { batch, outputs }), "Invalid batch committed");
            foreach (var item in new[] { m, other })
                Check(item.GetTexture("_MainTex") == basis && item.GetTexture("_Main2ndTex") == first &&
                    item.GetTexture("_Main3rdTex") == last && item.GetFloat("_UseMain2ndTex") == 1 &&
                    item.GetFloat("_UseMain3rdTex") == 1, "Another material was left partially baked");
        }
    }
}
