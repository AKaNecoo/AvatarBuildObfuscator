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
                         "non-power", "mirror", "point", "animated", "linked", "only-rotation", "only-layout", "unlit", "alias", "islands" })
                Run("Rotation shift " + scenario, () => ShiftGroup(scenario));
            foreach (var mode in new[] { "second", "third", "shared", "conflict", "clamp", "offset", "rotate-only", "decal", "scroll", "projection" })
                Run("Shifted color layer " + mode, () => ShiftColorLayer(mode));
            Run("Seeded layouts differ and deterministic builds repeat", ShiftRepeat);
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
            var delta = Vector2.one - dest.mainTextureOffset;
            Check(report.ShiftedRotationTextures == 1 && report.ShiftedRotationGroups == 1 &&
                dest.mainTextureScale == -Vector2.one && delta != Vector2.zero && copy != t &&
                copy.graphicsFormat == t.graphicsFormat && copy.mipmapCount == t.mipmapCount &&
                copy.streamingMipmaps && copy.isReadable == t.isReadable, "No eligible shift: " + string.Join(" ", report.Notes));
            Check(EditorJsonUtility.ToJson(mat) == json && uv.SequenceEqual(f.Item2.sharedMesh.uv), "Source or UV changed");
            for (int mip = 0; mip < t.mipmapCount; mip++)
            {
                var output = ReadProfileMip(copy, mip);
                int w = Math.Max(1, t.width >> mip), h = Math.Max(1, t.height >> mip);
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int u = (w - 1 - x + (int)(w * delta.x)) % w;
                    int v = (h - 1 - y + (int)(h * delta.y)) % h;
                    Check(output[v * w + u].Equals(input[mip][y * w + x]), "Shifted GPU pixel differs in mip " + mip);
                }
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
            var t = test == "non-power" ? Track(new Texture2D(6, 8)) : f.Item4;
            var m = ShiftMaterial(t);
            f.Item2.sharedMaterial = m;
            if (test == "clamp") t.wrapModeU = TextureWrapMode.Clamp;
            if (test == "mirror") t.wrapModeV = TextureWrapMode.Mirror;
            if (test == "point") t.filterMode = FilterMode.Point;
            if (test == "offset") m.mainTextureOffset = new Vector2(.3f, .1f);
            if (test == "excluded") marker.excludeUvRenderers = new Renderer[] { f.Item2 };
            if (test == "alias") { m.SetTexture("_BaseMap", t); m.SetTexture("_BaseColorMap", t); }
            if (test == "nested") { m.SetTexture("_BumpMap", t); m.SetTextureScale("_BumpMap", Vector2.one * 2f); }
            if (test == "islands") f.Item2.sharedMesh = IslandMesh("global");
            SkinnedMeshRenderer other = null;
            if (test == "shared" || test == "unlit" || test == "animated" || test.StartsWith("mixed"))
            {
                other = Renderer(f.Item1, "Sibling", Mesh());
                other.sharedMesh.uv = f.Item2.sharedMesh.uv;
                var m2 = test == "unlit" ? f.Item3 : ShiftMaterial(t);
                other.sharedMaterial = m2;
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
            bool shift = test == "shared" || test == "alias";
            Check(report.ShiftedRotationGroups == (shift ? (test == "shared" ? 2 : 1) : 0) &&
                report.ShiftedRotationTextures == (shift ? 1 : 0) &&
                f.Item2.sharedMaterial.mainTexture != t, "Unexpected layout: " + string.Join(" ", report.Notes));
            if (other != null) Check(f.Item2.sharedMaterial.mainTexture == other.sharedMaterial.mainTexture &&
                report.ReusedUvTextures == 1, "Shared reference duplicated");
            if (test == "islands") Check(report.WrappedIslandMaterials == 1, "Double transform");
            if (test == "alias") Check(f.Item2.sharedMaterial.GetTextureOffset("_BaseMap") == f.Item2.sharedMaterial.mainTextureOffset &&
                f.Item2.sharedMaterial.GetTexture("_BaseColorMap") == f.Item2.sharedMaterial.mainTexture, "Alias mismatch");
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
            if (!shift)
            {
                VerifyGroupSlot(m, copy, slot, mode != "decal" && mode != "scroll" && mode != "projection");
                return;
            }
            var output = (Texture2D)copy.GetTexture(slot);
            var delta = Vector2.one - copy.GetTextureOffset(slot);
            Check(copy.GetTextureScale(slot) == -Vector2.one && delta != Vector2.zero &&
                (delta.x == 0 || delta.x == .5f) && (delta.y == 0 || delta.y == .5f), "Layer transform");
            for (int mip = 0; mip < output.mipmapCount; mip++)
            {
                var a = art.GetPixels32(mip);
                var b = output.GetPixels32(mip);
                int w = Math.Max(1, art.width >> mip), h = Math.Max(1, art.height >> mip);
                for (int i = 0; i < a.Length; i++)
                {
                    int x = (w - 1 - i % w + (int)(delta.x * w)) % w;
                    int y = (h - 1 - i / w + (int)(delta.y * h)) % h;
                    Check(a[i].Equals(b[y * w + x]), "Layer mip " + mip);
                }
            }
            Check(PixelDifference(before, UvPixels(f.Item1)) <= 3, "Layer rendered differently");
        }

        private static void ShiftRepeat()
        {
            var offsets = new HashSet<Vector2>();
            var layouts = new HashSet<string>();
            Vector2 previous = default;
            string previousPixels = null;
            for (int i = 0; i < 16; i++)
            {
                var f = UvFixture();
                var c = f.Item1.GetComponent<AvatarBuildObfuscator>();
                c.experimentalIslandLayout = true;
                c.userName = "Layout " + (i / 2);
                c.renameAssets = false;
                f.Item2.sharedMaterial = ShiftMaterial(f.Item4);
                Check(Process(f.Item1).ShiftedRotationTextures == 1, "No shift");
                var m = f.Item2.sharedMaterial;
                var pixels = Convert.ToBase64String(((Texture2D)m.mainTexture).GetRawTextureData());
                if ((i & 1) == 0) { offsets.Add(previous = m.mainTextureOffset); layouts.Add(previousPixels = pixels); }
                else Check(previous == m.mainTextureOffset && previousPixels == pixels, "Unstable seed");
            }
            Check(layouts.Count == offsets.Count && layouts.Count > 1, "No cross-seed variety");
        }
    }
}
