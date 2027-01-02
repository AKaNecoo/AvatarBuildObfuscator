// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private static void RotationShiftCases()
        {
            foreach (var format in new[] { TextureFormat.RGBA32, TextureFormat.RGB24, TextureFormat.DXT1,
                         TextureFormat.DXT5, TextureFormat.BC4, TextureFormat.BC5 })
            foreach (bool linear in new[] { true, false })
                Run("Shifted mip chain " + format + " linear=" + linear, () => ShiftMips(format, linear));
            foreach (var type in new[] { "lilToon", "Hidden/lilToonCutout", "Hidden/lilToonTransparent",
                         "Hidden/lilToonOutline", "Hidden/lilToonCutoutOutline", "Hidden/lilToonTransparentOutline" })
                Run("Shifted render with masks " + type, () => ShiftRender(type));
            foreach (var scenario in new[] { "shared", "clamp", "mixed", "mixed-reverse", "nested", "offset", "excluded",
                         "shared-mask", "shared-mask-reverse", "nested-unit", "two-texels",
                         "non-power", "mirror", "point", "animated", "linked", "only-rotation", "only-layout", "unlit", "alias", "islands" })
                Run("Rotation shift " + scenario, () => ShiftGroup(scenario));
            foreach (var mode in new[] { "second", "third", "shared", "conflict", "clamp", "offset", "rotate-only", "decal", "scroll", "projection" })
                Run("Shifted color layer " + mode, () => ShiftColorLayer(mode));
            Run("Seeded layouts differ and deterministic builds repeat", () => ShiftRepeat("main"));
        }

        private static void CheckRepeatTransform(Vector2 scale, Vector2 offset)
        {
            Check(Math.Abs(scale.x) == 1 && Math.Abs(scale.y) == 1 &&
                (offset.x == .5f || offset.x == (scale.x < 0 ? 1 : 0)) &&
                (offset.y == .5f || offset.y == (scale.y < 0 ? 1 : 0)) &&
                (offset.x == .5f || offset.y == .5f), "Invalid repeat transform " + scale + " " + offset);
        }

        // Evaluate the actual material ST at texel centers, independently of
        // the bit permutation used for image storage and GPU verification.
        private static int RepeatTexel(int pixel, int size, float scale, float offset)
            => Mathf.FloorToInt(Mathf.Repeat((pixel + .5f) / size * scale + offset, 1f) * size);

        private static void CheckRepeatMip(Color32[] input, Color32[] output, int width, int height,
            Vector2 scale, Vector2 offset, int mip)
        {
            Check(input.Length == width * height && input.Length == output.Length, "Changed mip dimensions");
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int u = RepeatTexel(x, width, scale.x, offset.x);
                int v = RepeatTexel(y, height, scale.y, offset.y);
                Check(output[v * width + u].Equals(input[y * width + x]), "Sampled pixel differs in mip " + mip);
            }
        }

        private static Material ShiftMaterial(Texture2D t)
        {
            var m = Track(new Material(Shader.Find("lilToon")));
            m.mainTexture = t;
            return m;
        }

        private static void ShiftMips(TextureFormat format, bool linear)
        {
            var f = UvFixture();
            var marker = f.Item1.GetComponent<AvatarBuildObfuscator>();
            marker.renameAssets = false;
            marker.experimentalIslandLayout = true;
            bool raw = format == TextureFormat.RGB24 || format == TextureFormat.RGBA32;
            Texture2D t;
            if (raw)
            {
                t = Track(new Texture2D(32, 8, format, true, linear));
                for (int mip = 0; mip < t.mipmapCount; mip++)
                {
                    int n = Math.Max(1, t.width >> mip) * Math.Max(1, t.height >> mip);
                    t.SetPixels32(Enumerable.Range(0, n).Select(i => new Color32((byte)i, (byte)(i * 61),
                        (byte)(i * 5 + mip), (byte)(120 + i))).ToArray(), mip);
                }
                t.Apply(false, false);
            }
            else t = ProfileMipInput(format, linear);
            t.wrapMode = TextureWrapMode.Repeat;
            var mat = ShiftMaterial(t);
            f.Item2.sharedMaterial = mat;
            var uv = f.Item2.sharedMesh.uv;
            var json = EditorJsonUtility.ToJson(mat);
            var input = Enumerable.Range(0, t.mipmapCount).Select(i => ReadProfileMip(t, i)).ToArray();
            var report = Process(f.Item1);
            var dest = f.Item2.sharedMaterial;
            var copy = (Texture2D)dest.mainTexture;
            CheckRepeatTransform(dest.mainTextureScale, dest.mainTextureOffset);
            Check(report.ShiftedRotationTextures == 1 && report.ShiftedRotationGroups == 1 &&
                copy != t && copy.format == t.format &&
                copy.graphicsFormat == t.graphicsFormat && copy.mipmapCount == t.mipmapCount &&
                copy.streamingMipmaps && copy.isReadable == t.isReadable, "No eligible shift: " + string.Join(" ", report.Notes));
            Check(EditorJsonUtility.ToJson(mat) == json && uv.SequenceEqual(f.Item2.sharedMesh.uv), "Source or UV changed");
            for (int mip = 0; mip < t.mipmapCount; mip++)
            {
                var output = ReadProfileMip(copy, mip);
                int w = Math.Max(1, t.width >> mip), h = Math.Max(1, t.height >> mip);
                CheckRepeatMip(input[mip], output, w, h, dest.mainTextureScale, dest.mainTextureOffset, mip);
            }
        }

        private static void ShiftRender(string shader)
        {
            var f = ProfileFixture(shader, "_MainTex");
            f.Item1.GetComponent<AvatarBuildObfuscator>().experimentalIslandLayout = true;
            foreach (var slot in f.Item3.GetTexturePropertyNames().Where(p => f.Item3.GetTexture(p) != null))
            {
                f.Item3.SetTextureScale(slot, Vector2.one);
                f.Item3.SetTextureOffset(slot, Vector2.zero);
            }
            if (shader.EndsWith("Outline", StringComparison.Ordinal))
            {
                f.Item3.SetTexture("_OutlineWidthMask", f.Item4);
                f.Item3.SetTexture("_OutlineVectorTex", f.Item4);
            }
            var previous = UvPixels(f.Item1);
            var result = Process(f.Item1);
            var current = UvPixels(f.Item1);
            if (shader.EndsWith("Outline", StringComparison.Ordinal))
                Check(f.Item2.sharedMaterial.GetTexture("_OutlineWidthMask") == f.Item2.sharedMaterial.mainTexture &&
                    f.Item2.sharedMaterial.GetTexture("_OutlineVectorTex") == f.Item2.sharedMaterial.mainTexture, "Outline reference mismatch");
            Check(f.Item2.sharedMaterial.mainTextureScale == -Vector2.one, "Dependent group was reflected");
            Check(result.ShiftedRotationTextures == 2 && previous.Any(c => c.r != previous[0].r) &&
                PixelDifference(previous, current) <= 3, "No shift or different rendering: " + PixelDifference(previous, current) +
                " shifted=" + result.ShiftedRotationTextures + " " + string.Join(" ", result.Notes));
        }

        private static void ShiftGroup(string test)
        {
            var f = UvFixture();
            var marker = f.Item1.GetComponent<AvatarBuildObfuscator>();
            marker.renameAssets = false;
            marker.experimentalIslandLayout = test != "only-rotation";
            marker.experimentalUvTransform = test != "only-layout";
            var t = test == "non-power" ? Track(new Texture2D(6, 8)) :
                test == "two-texels" ? Track(new Texture2D(8, 2)) : f.Item4;
            var m = ShiftMaterial(t);
            f.Item2.sharedMaterial = m;
            if (test == "clamp") t.wrapModeU = TextureWrapMode.Clamp;
            if (test == "mirror") t.wrapModeV = TextureWrapMode.Mirror;
            if (test == "point") t.filterMode = FilterMode.Point;
            if (test == "offset") m.mainTextureOffset = new Vector2(.3f, .1f);
            if (test == "excluded") marker.excludeUvRenderers = new Renderer[] { f.Item2 };
            if (test == "alias") { m.SetTexture("_BaseMap", t); m.SetTexture("_BaseColorMap", t); }
            if (test == "nested") { m.SetTexture("_BumpMap", t); m.SetTextureScale("_BumpMap", Vector2.one * 2f); }
            if (test == "nested-unit") m.SetTexture("_BumpMap", t);
            if (test == "islands") f.Item2.sharedMesh = IslandMesh("global");
            SkinnedMeshRenderer other = null;
            bool shared = test == "shared" || test.StartsWith("shared-mask");
            if (shared || test == "unlit" || test == "animated" || test.StartsWith("mixed"))
            {
                other = Renderer(f.Item1, "Sibling", Mesh());
                other.sharedMesh.uv = f.Item2.sharedMesh.uv;
                var m2 = test == "unlit" ? f.Item3 : ShiftMaterial(t);
                other.sharedMaterial = m2;
                if (test.StartsWith("shared-mask"))
                {
                    m2.SetTexture("_MainColorAdjustMask", t);
                    if (test == "shared-mask-reverse") other.transform.SetAsFirstSibling();
                }
                if (test.StartsWith("mixed"))
                {
                    var mask = Track(new Texture2D(8, 8)); mask.wrapMode = TextureWrapMode.Clamp;
                    m2.SetTexture("_ShadowColorTex", mask);
                    if (test == "mixed-reverse") other.transform.SetAsFirstSibling();
                }
            }
            if (test == "animated")
            {
                var clip = Track(new AnimationClip());
                AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve("Sibling", typeof(SkinnedMeshRenderer), "material._ShiftBackfaceUV"),
                    AnimationCurve.Linear(0, 0, 1, 1));
                Controller(f.Item1, clip);
            }
            if (test == "linked")
            {
                var mask = Track(new Texture2D(8, 8));
                var m2 = ShiftMaterial(mask);
                m2.mainTextureOffset = new Vector2(.2f, 0);
                Renderer(f.Item1, "Incompatible", Mesh()).sharedMaterial = m2;
                var bridge = ShiftMaterial(t);
                bridge.SetTexture("_ShadowColorTex", mask);
                Renderer(f.Item1, "Bridge", Mesh()).sharedMaterial = bridge;
            }
            var report = Process(f.Item1);
            if (test == "linked") Check(report.ReusedUvTextures == 2 && report.TransformedUvTextures == 2, "Transitive sharing failed");
            if (test == "excluded" || test == "only-layout")
            {
                Check(report.TransformedUvTextures == 0 && f.Item2.sharedMaterial.mainTexture == t, "Inactive route mutated input");
                return;
            }
            bool shift = shared || test == "alias" || test == "nested-unit" || test == "two-texels";
            Check(report.ShiftedRotationGroups == (shift ? (shared ? 2 : 1) : 0) &&
                report.ShiftedRotationTextures == (shift ? 1 : 0) &&
                f.Item2.sharedMaterial.mainTexture != t, "Unexpected layout: " + string.Join(" ", report.Notes));
            var output = f.Item2.sharedMaterial;
            if (shift) CheckRepeatTransform(output.mainTextureScale, output.mainTextureOffset);
            if (test != "shared" && test != "alias" && test != "islands")
                Check(output.mainTextureScale == -Vector2.one, "Unexpected single-axis reflection");
            if (shared) Check(output.mainTextureScale == other.sharedMaterial.mainTextureScale &&
                output.mainTextureOffset == other.sharedMaterial.mainTextureOffset, "Mismatched shared compensation");
            if (other != null) Check(f.Item2.sharedMaterial.mainTexture == other.sharedMaterial.mainTexture &&
                report.ReusedUvTextures == 1, "Shared reference duplicated");
            if (test == "islands") Check(report.WrappedIslandMaterials == 1, "Double transform");
            if (test == "alias")
                foreach (string alias in new[] { "_BaseMap", "_BaseColorMap" })
                    Check(output.GetTextureOffset(alias) == output.mainTextureOffset &&
                        output.GetTextureScale(alias) == output.mainTextureScale &&
                        output.GetTexture(alias) == output.mainTexture, "Alias mismatch");
        }

        private static void ShiftColorLayer(string mode)
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            var settings = f.Item1.GetComponent<AvatarBuildObfuscator>();
            settings.experimentalIslandLayout = mode != "rotate-only";
            var m = f.Item3;
            string layer = mode == "third" ? "3rd" : "2nd", slot = "_Main" + layer + "Tex";
            var art = Track(UnityEngine.Object.Instantiate(f.Item4));
            m.SetFloat("_UseMain" + layer + "Tex", 1);
            m.SetTexture(slot, art);
            // Keep the primary group fixed. This mask always samples the original main UV.
            m.SetTexture("_EmissionBlendMask", f.Item4);
            if (mode == "clamp") art.wrapModeU = TextureWrapMode.Clamp;
            if (mode == "offset") m.SetTextureOffset(slot, new Vector2(.1f, .3f));
            if (mode == "decal") m.SetFloat(slot + "IsDecal", 1);
            if (mode == "scroll") m.SetVector(slot + "_ScrollRotate", new Vector4(.0001f, 0, 0, 0));
            if (mode == "projection") m.SetFloat(slot + "_UVMode", 1);
            if (mode == "shared" || mode == "conflict")
            {
                m.SetFloat("_UseMain3rdTex", 1);
                m.SetTexture("_Main3rdTex", art);
                if (mode == "conflict") m.SetTextureOffset("_Main3rdTex", new Vector2(.2f, .1f));
            }
            var initial = art.GetRawTextureData<byte>().ToArray();
            var source = EditorJsonUtility.ToJson(m);
            var before = UvPixels(f.Item1);
            bool shift = mode == "second" || mode == "third" || mode == "shared";
            if (mode == "second" || mode == "third")
            {
                m.SetTexture(slot, Texture2D.blackTexture);
                var muted = UvPixels(f.Item1);
                m.SetTexture(slot, art);
                Check(PixelDifference(before, muted) > 10, "Missing color layer");
            }
            var result = Process(f.Item1);
            var copy = f.Item2.sharedMaterial;
            Check(result.ShiftedRotationGroups == (mode == "shared" ? 2 : shift ? 1 : 0) &&
                result.ShiftedRotationTextures == (shift ? 1 : 0) && copy.mainTexture == f.Item4,
                "Unexpected layer coverage " + result.ShiftedRotationGroups + " " + string.Join(" ", result.Notes));
            Check(source == EditorJsonUtility.ToJson(m) && initial.SequenceEqual(art.GetRawTextureData<byte>().ToArray()),
                "Source layer changed");
            if (mode == "shared" || mode == "conflict")
                Check(copy.GetTexture(slot) == copy.GetTexture("_Main3rdTex") && result.ReusedUvTextures == 1,
                    "Shared layer duplicated");
            if (mode == "shared") Check(copy.GetTextureScale(slot) == copy.GetTextureScale("_Main3rdTex") &&
                copy.GetTextureOffset(slot) == copy.GetTextureOffset("_Main3rdTex"), "Shared color layers disagree");
            if (!shift)
            {
                VerifyGroupSlot(m, copy, slot, mode != "decal" && mode != "scroll" && mode != "projection");
                return;
            }
            var output = (Texture2D)copy.GetTexture(slot);
            var scale = copy.GetTextureScale(slot);
            var offset = copy.GetTextureOffset(slot);
            CheckRepeatTransform(scale, offset);
            for (int mip = 0; mip < output.mipmapCount; mip++)
            {
                var a = art.GetPixels32(mip);
                var b = output.GetPixels32(mip);
                int w = Math.Max(1, art.width >> mip), h = Math.Max(1, art.height >> mip);
                CheckRepeatMip(a, b, w, h, scale, offset, mip);
            }
            Check(PixelDifference(before, UvPixels(f.Item1)) <= 3, "Layer rendered differently");
        }

        private static void ShiftRepeat(string sample)
        {
            bool layer = sample == "layer" || sample == "compressed-layer", compressed = sample.StartsWith("compressed", StringComparison.Ordinal);
            string slot = layer ? "_Main2ndTex" : "_MainTex";
            var f = layer ? ProfileFixture("lilToon", "_MainTex") : UvFixture();
            var marker = f.Item1.GetComponent<AvatarBuildObfuscator>();
            marker.experimentalIslandLayout = true;
            marker.renameAssets = marker.randomizeEachBuild = false;
            var input = compressed ? ProfileMipInput(TextureFormat.DXT5, true) :
                Track(new Texture2D(16, 8, TextureFormat.RGBA32, true, true));
            if (!compressed)
            {
                input.SetPixels32(Enumerable.Range(0, input.width * input.height).Select(i =>
                {
                    int x = i % input.width;
                    int p = sample == "solid" ? 5 : sample == "symmetric" ? i - x + Math.Min(x, input.width - 1 - x) : i;
                    return new Color32((byte)(p + 50), (byte)(3 * p), (byte)(p * 7), 255);
                }).ToArray());
                input.Apply();
            }
            input.wrapMode = TextureWrapMode.Repeat;
            input.filterMode = FilterMode.Trilinear;
            input.anisoLevel = 1;
            var source = layer ? f.Item3 : ShiftMaterial(input);
            source.SetFloat("_Cull", 0);
            source.SetFloat("_AsUnlit", 1);
            if (sample == "masked") source.SetTexture("_MainColorAdjustMask", input);
            if (layer)
            {
                source.SetFloat("_UseMain2ndTex", 1);
                source.SetTexture(slot, input);
                source.SetTexture("_EmissionBlendMask", f.Item4);
            }
            f.Item2.sharedMaterial = source;
            var uv = new[] { new Vector2(-.25f, .125f), new Vector2(1.5f, -.5f), new Vector2(.75f, 1.75f) };
            // Cross Repeat seams at close range and sample between coarser
            // mips in the compressed fixture.
            if (compressed) uv = uv.Select(v => v * 4).ToArray();
            f.Item2.sharedMesh.uv = uv;
            var before = UvPixels(f.Item1);
            source.SetTexture(slot, Texture2D.blackTexture);
            var muted = UvPixels(f.Item1);
            source.SetTexture(slot, input);
            Check(PixelDifference(before, muted) > 10, "Seeded sampler was invisible");
            var original = EditorJsonUtility.ToJson(source);
            Color32[] Mip(Texture2D t, int mip) => compressed ? ReadProfileMip(t, mip) : t.GetPixels32(mip);
            var reference = Enumerable.Range(0, input.mipmapCount).Select(i => Mip(input, i)).ToArray();
            var orientations = new HashSet<Vector2>();
            var transforms = new HashSet<(Vector2, Vector2)>();
            var outputs = new List<Color32[]>();
            int direct = 0, rigid = 0, reflected = 0;
            int seeds = compressed ? 8 : 16;
            for (int seed = 0; seed < seeds; seed++)
            {
                Vector2 firstScale = default, firstOffset = default;
                for (int pass = 0; pass < (sample == "main" || seed == 0 ? 2 : 1); pass++)
                {
                    // Every pass starts from the same source objects and raw mip chain.
                    var root = Track(UnityEngine.Object.Instantiate(f.Item1));
                    root.GetComponent<AvatarBuildObfuscator>().userName = "Layout " + seed;
                    var skin = root.GetComponentInChildren<SkinnedMeshRenderer>();
                    var report = Process(root);
                    var m = skin.sharedMaterial;
                    var output = (Texture2D)m.GetTexture(slot);
                    var scale = m.GetTextureScale(slot);
                    var offset = m.GetTextureOffset(slot);
                    CheckRepeatTransform(scale, offset);
                    Check(report.ShiftedRotationTextures == 1 && report.ShiftedRotationGroups == 1 &&
                        report.LocalIslandMaterials == 0 && report.WrappedIslandMaterials == 0 &&
                        skin.sharedMesh.uv.SequenceEqual(uv) && (!layer || m.mainTexture == f.Item4) &&
                        output != input && output.format == input.format && output.mipmapCount == input.mipmapCount &&
                        output.isReadable == input.isReadable, "Wrong repeat route " + string.Join(" ", report.Notes));
                    if (sample == "masked")
                        Check(scale == -Vector2.one && m.GetTexture("_MainColorAdjustMask") == output,
                            "Mask sharing changed the sampling basis");
                    var top = Mip(output, 0);
                    for (int mip = 0; mip < input.mipmapCount; mip++)
                        CheckRepeatMip(reference[mip], mip == 0 ? top : Mip(output, mip),
                            Math.Max(1, input.width >> mip), Math.Max(1, input.height >> mip), scale, offset, mip);
                    if (pass != 0)
                    {
                        Check(firstScale == scale && firstOffset == offset && outputs[seed].SequenceEqual(top), "Unstable seed");
                        continue;
                    }
                    firstScale = scale;
                    firstOffset = offset;
                    orientations.Add(scale);
                    if (!layer) Check(scale.x == scale.y, "Reflected a main texture on a single axis");
                    int delta = PixelDifference(before, UvPixels(root));
                    Check(delta <= 3, $"Repeat seam or shading changed {scale} {offset}, error {delta}");
                    if (compressed)
                    {
                        skin.sharedMesh = Track(UnityEngine.Object.Instantiate(skin.sharedMesh));
                        foreach (float factor in new[] { .25f, .5f, 2f })
                        {
                            var savedUv = skin.sharedMesh.uv;
                            skin.sharedMesh.uv = uv.Select(v => v * factor).ToArray();
                            var shown = UvPixels(root);
                            skin.sharedMaterial = source;
                            var baseline = UvPixels(root);
                            skin.sharedMaterial = m;
                            skin.sharedMesh.uv = savedUv;
                            Check(PixelDifference(baseline, shown) <= 3, $"Compressed filtering changed {scale} {offset} at {factor}");
                        }
                    }
                    transforms.Add((scale, offset));
                    foreach (var other in outputs)
                    {
                        if (other.SequenceEqual(top)) direct++;
                        else if (WholeRepeatMatch(other, top, input.width, input.height, false)) rigid++;
                        else
                        {
                            Check(WholeRepeatMatch(other, top, input.width, input.height, true), "Unexplained local rearrangement");
                            reflected++;
                        }
                    }
                    outputs.Add(top);
                }
            }
            Debug.Log($"ABO repeat fixture={sample} seeds={seeds} transforms={transforms.Count} pairsIdentical={direct} " +
                $"pairsRotationOrTranslation={rigid} pairsReflection={reflected} localIslands=0");
            if (sample == "main" || sample == "compressed")
                Check(orientations.Count == 2 && transforms.Count > 3 && reflected == 0, "Unsafe main layout");
            if (layer)
                Check(orientations.Count >= 2 && transforms.Count > 3 && reflected > 0, "No sublayer reflection exercised");
            if (sample == "masked") Check(orientations.Count == 1 && reflected == 0, "Masked group was reflected");
            if (sample == "solid") Check(direct == seeds * (seeds - 1) / 2, "Solid fixture reported spurious differences");
            if (sample == "symmetric") Check(reflected == 0 && rigid > 0, "Symmetric fixture misclassified");
            Check(EditorJsonUtility.ToJson(source) == original && f.Item2.sharedMesh.uv.SequenceEqual(uv), "Source changed");
            for (int mip = 0; mip < reference.Length; mip++)
                Check(reference[mip].SequenceEqual(Mip(input, mip)), "Source mip changed");
        }

        // Compare decoded rectangular base mips, ignoring transform metadata.
        // Only 0 and 180 degrees preserve the dimensions. Try every cyclic
        // translation before counting a pair as requiring a reflection.
        private static bool WholeRepeatMatch(Color32[] a, Color32[] b, int width, int height, bool reflect)
        {
            for (int start = 0; start < b.Length; start++)
            {
                if (!a[0].Equals(b[start])) continue;
                for (int dx = -1; dx <= 1; dx += 2)
                {
                    int dy = reflect ? -dx : dx;
                    int i = 0;
                    for (; i < a.Length; i++)
                    {
                        int x = (start % width + dx * (i % width) + width) % width;
                        int y = (start / width + dy * (i / width) + height) % height;
                        if (!a[i].Equals(b[y * width + x])) break;
                    }
                    if (i == a.Length) return true;
                }
            }
            return false;
        }
    }
}
