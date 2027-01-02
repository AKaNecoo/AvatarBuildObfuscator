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
        public static string RunIslandLayout(string output)
        {
            results = new Results();
            RotationShiftCases();
            foreach (var format in new[] { UnityEngine.Rendering.IndexFormat.UInt16, UnityEngine.Rendering.IndexFormat.UInt32 })
                Run("Island topology: " + format, () => IslandIndexRange(format));
            foreach (var test in new[] { "local", "tail", "vertical", "horizontal", "flat", "no-mips", "collider", "linked", "custom-uv", "global", "negative-bias", "seam", "unlit", "rotate", "off", "empty",
                "middle-x", "middle-y", "middle-gap", "middle-mask", "edge-low", "edge-high", "edge-repeat", "edge-cross", "edge-tail",
                "selected", "shared", "partial", "excluded", "animated", "swap", "outside", "block", "clamp", "alias",
                "reused", "layer", "one", "udim", "udim-pixel", "uv-id", "offset", "unreadable", "extra", "multi", "unknown", "normal", "blend" })
                Run("Island layout: " + test, () => IslandCase(test));
            foreach (var test in new[] { "horizontal", "vertical", "edge", "repeat", "crossing", "narrow",
                "mask-tail", "mask-bias", "external-mask", "rotation" })
                Run("Paired island patches: " + test, () => IslandPairCase(test));
            foreach (var format in new[] { TextureFormat.RGBA32, TextureFormat.RGB24, TextureFormat.DXT1,
                TextureFormat.DXT5, TextureFormat.BC4, TextureFormat.BC5 })
            foreach (int axis in new[] { 1, 2, 3 })
                Run("Island GPU mips: " + format + " " + axis, () => IslandMips(format, axis));
            foreach (var test in new[] { "local", "global", "cutout", "transparent", "compressed", "seam", "distant",
                "middle-x", "middle-y", "edge-compressed" })
                Run("Rendered islands: " + test, () => IslandImage(test));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void IslandIndexRange(UnityEngine.Rendering.IndexFormat format)
        {
            var mesh = Track(new Mesh { vertices = new Vector3[11] });
            var uv = Enumerable.Repeat(new Vector2(-2, -2), 11).ToArray();
            for (int i = 2; i < 10; i++)
                uv[i] = new Vector2(i < 7 ? .125f : .75f, i < 7 ? .25f : .875f);
            uv[6].x = .625f; // The connected panel moves together across the midline.
            mesh.uv = uv;
            int[] indices = { 0, 5, 6,  2, 1, 0,  4, 2, 3,  7, 6, 5,  5, 5, 5,  2, 6, 7 };
            mesh.SetIndexBufferParams(indices.Length, format);
            if (format == UnityEngine.Rendering.IndexFormat.UInt16)
                mesh.SetIndexBufferData(indices.Select(i => (ushort)i).ToArray(), 0, 0, indices.Length);
            else mesh.SetIndexBufferData(indices, 0, 0, indices.Length);
            mesh.subMeshCount = 1;
            void SetRange(int count) => mesh.SetSubMesh(0,
                new UnityEngine.Rendering.SubMeshDescriptor(3, count, MeshTopology.Triangles) { baseVertex = 2 });
            SetRange(12);
            var type = typeof(GuardProcessor).Assembly.GetType("AvatarTools.Obfuscation.Editor.IslandMeshLayout", true);
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            object Layout() => Activator.CreateInstance(type, flags, null, new object[] { mesh }, null);
            var layout = Layout();
            var islands = (Rect[])type.GetField("Islands", flags).GetValue(layout);
            Check(islands.Length == 2 && islands[0].xMin == .125f && islands[0].xMax == .625f &&
                islands[1].xMin == .75f, "Index range, base vertex or island order changed");
            var translate = type.GetMethod("Translate", flags);
            var band = Activator.CreateInstance(translate.GetParameters()[1].ParameterType);
            var moved = (Vector2[])translate.Invoke(layout, new[] { (object)3, band });
            for (int i = 0; i < uv.Length; i++)
            {
                float shift = i < 2 || i == 10 ? 0 : i < 7 ? .5f : -.5f;
                Check(moved[i].Equals(uv[i] + Vector2.one * shift), "Incorrect shift at vertex " + i);
            }
            SetRange(15); // The final triangle joins both panels without changing the buffer.
            Check(((Rect[])type.GetField("Islands", flags).GetValue(Layout())).Length == 1, "Stale submesh range");
            uv[2].x = .0625f;
            mesh.uv = uv;
            Check(((Rect[])type.GetField("Islands", flags).GetValue(Layout()))[0].xMin == .0625f, "Stale UV bounds");
        }

        private static Mesh IslandMesh(string mode)
        {
            var mesh = Track(new Mesh { name = "Two panels" });
            var verts = new Vector3[12]; var uv = new Vector2[12];
            for (int i = 0; i < 4; i++)
            {
                int k = i * 3;
                var corner = new Vector2(i % 2, i / 2);
                verts[k] = corner * .5f;
                verts[k + 1] = verts[k] + Vector3.right * .49f;
                verts[k + 2] = verts[k] + Vector3.up * .49f;
                uv[k] = corner * .5f + Vector2.one * .16f;
                uv[k + 1] = uv[k] + Vector2.right * .18f;
                uv[k + 2] = uv[k] + Vector2.up * .18f;
            }
            if (mode == "seam") { uv[0].x = .44f; uv[1].x = .66f; uv[2].x = .38f; }
            if (mode == "outside") uv[0].x = -.5f;
            if (mode == "horizontal") uv[1].x = .045f;
            if (mode == "vertical") uv[2].y = .045f;
            if (mode.StartsWith("middle-", StringComparison.Ordinal) || mode.StartsWith("edge-", StringComparison.Ordinal))
                OffsetBandUv(uv, mode);
            mesh.vertices = verts;
            mesh.triangles = Enumerable.Range(0, mode == "one" ? 3 : 12).ToArray();
            mesh.uv = uv; mesh.uv2 = uv;
            if (mode == "custom-uv") mesh.SetUVs(0, uv.Select(p => new Vector3(p.x, p.y, 1)).ToArray());
            if (mode == "linked") mesh.triangles = mesh.triangles.Concat(new[] { 0, 3, 6, 6, 9, 0 }).ToArray();
            mesh.normals = Enumerable.Repeat(Vector3.forward, 12).ToArray();
            mesh.tangents = Enumerable.Repeat(new Vector4(1, 0, 0, -1), 12).ToArray();
            return mesh;
        }

        // Both atlas midlines are blocked by connected triangles. Only the
        // first two panels may trade places, leaving both wide panels still.
        private static void OffsetBandUv(Vector2[] uv, string mode)
        {
            void Panel(int i, float x, float y, float width, float height)
            {
                int k = 3 * i;
                uv[k] = new Vector2(x, y);
                uv[k + 1] = new Vector2(x + width, y);
                uv[k + 2] = new Vector2(x, y + height);
            }
            if (mode.StartsWith("edge-", StringComparison.Ordinal))
            {
                Panel(0, .16f, .09f, .18f, .07f);
                Panel(1, .66f, .09f, .18f, .07f);
                Panel(2, .10f, .40f, .80f, .50f);
                Panel(3, .15f, .44f, .70f, .37f);
            }
            else
            {
                Panel(0, .16f, .40f, .18f, .20f);
                Panel(1, .66f, .40f, .18f, .20f);
                Panel(2, .10f, .04f, .80f, .06f);
                Panel(3, .10f, .90f, .80f, .06f);
            }
            if (mode == "middle-gap") uv[8].y = .21f;
            if (mode == "edge-repeat") uv[8].y = .99f;
            if (mode == "edge-cross") uv[2].y = .26f;
            if (mode == "edge-high") for (int i = 0; i < uv.Length; i++) uv[i].y = 1 - uv[i].y;
            if (mode == "middle-y" || mode == "edge-high")
                for (int i = 0; i < uv.Length; i++) uv[i] = new Vector2(uv[i].y, uv[i].x);
        }

        private static Texture2D IslandImageInput(string test, int resolution = 256)
        {
            var t = Track(new Texture2D(resolution, resolution, TextureFormat.RGBA32, test != "no-mips" && test != "edge-compressed"));
            t.wrapMode = TextureWrapMode.Repeat;
            t.filterMode = FilterMode.Trilinear;
            t.anisoLevel = test == "global" || test == "seam" || test == "distant" ? 2 : 1;
            int detailed = test.StartsWith("edge-", StringComparison.Ordinal) && test != "edge-tail" ? 0 : 1;
            for (int mip = 0; mip < t.mipmapCount; mip++)
            {
                int size = t.width >> mip;
                var data = new Color32[size * size];
                for (int i = 0; i < data.Length; i++)
                {
                    int x = i % size, y = i / size;
                    data[i] = test == "flat" || mip > detailed && test != "tail" && test != "distant" ? new Color32(52, 67, 128, 255) :
                        new Color32((byte)(x * 205 / size), (byte)(y * 175 / size), (byte)(x < size / 2 ? 220 : 80),
                            (byte)(x * 255 / size));
                }
                t.SetPixels32(data, mip);
            }
            t.Apply(false, false);
            if (test == "compressed" || test == "edge-compressed") { EditorUtility.CompressTexture(t, TextureFormat.DXT5, TextureCompressionQuality.Normal); t.Apply(false, false); }
            if (test == "negative-bias") t.mipMapBias = -1;
            if (test == "distant") t.mipMapBias = 4;
            if (test == "unreadable") t.Apply(false, true);
            if (test == "clamp") t.wrapModeU = TextureWrapMode.Clamp;
            return t;
        }

        // Two crossing bars cut through every full band. Only the two small
        // triangles may trade places, even though they share rows with a bar.
        private static Mesh IslandPairMesh(string test)
        {
            var mesh = IslandMesh("local");
            var uv = mesh.uv;
            void Panel(int i, float x0, float y0, float x1, float y1)
            {
                uv[i * 3] = new Vector2(x0, y0);
                uv[i * 3 + 1] = new Vector2(x1, y0);
                uv[i * 3 + 2] = new Vector2(x0, y1);
            }
            float shift = test == "edge" || test == "repeat" ? -.125f : 0;
            Panel(0, .20f, .20f + shift, .30f, .30f + shift);
            Panel(1, .70f, .20f + shift, .80f, .30f + shift);
            Panel(2, test == "crossing" ? .35f : test == "narrow" ? .43f : .46f, .05f, .54f, .95f);
            Panel(3, .04f, .46f, .96f, test == "repeat" ? .98f : .54f);
            if (test == "vertical")
                for (int i = 0; i < uv.Length; i++) uv[i] = new Vector2(uv[i].y, uv[i].x);
            mesh.uv = mesh.uv2 = uv;
            return mesh;
        }

        private static Texture2D IslandPairImage()
        {
            var image = IslandImageInput("compressed", 512);
            Check(image.format == TextureFormat.DXT5, "Expected DXT5 fixture");
            // Keep real compression on the two detailed levels. Give every
            // coarser block a uniform RGB565 endpoint and zero selectors so
            // encoder dithering or padding cannot make this fixture ambiguous.
            for (int mip = 2; mip < image.mipmapCount; mip++)
            {
                var data = image.GetPixelData<byte>(mip);
                for (int i = 0; i < data.Length; i++) data[i] = 0;
                for (int i = 0; i < data.Length; i += 16)
                {
                    data[i] = 255;
                    data[i + 8] = 0x10;
                    data[i + 9] = 0x32;
                }
            }
            image.Apply(false, false);
            return image;
        }

        private static Texture2D IslandPairMask(bool conflict = false)
        {
            var mask = Track(new Texture2D(256, 256, TextureFormat.RGBA32, true, true)
            {
                wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 1
            });
            for (int mip = 0; mip < mask.mipmapCount; mip++)
            {
                int size = mask.width >> mip;
                var pixels = new Color32[size * size];
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = new Color32(mip == 0 ? (byte)((i % size + i / size) / 2) : (byte)180, 67, 52, 255);
                if (conflict && size == 2) pixels[0].r++; // The very last nontrivial mip disagrees by one byte.
                mask.SetPixels32(pixels, mip);
            }
            mask.Apply(false, false);
            return mask;
        }

        private static void IslandPairCase(string test)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.renameAssets = false;
            marker.experimentalIslandLayout = true;
            marker.experimentalUvTransform = test == "rotation" || test == "horizontal";
            var mesh = IslandPairMesh(test);
            var skin = Renderer(root, "Panels", mesh);
            var material = Track(new Material(Shader.Find(test == "vertical" ? "Hidden/lilToonCutout" : "Hidden/lilToonTransparent")));
            var image = IslandPairImage();
            var mask = IslandPairMask(test == "mask-tail");
            material.mainTexture = image;
            material.SetFloat("_AlphaMaskMode", 1);
            material.SetFloat("_Cutoff", .01f);
            material.SetTexture("_AlphaMask", mask);
            material.SetTexture("_MatCapBlendMask", mask);
            skin.sharedMaterial = material;
            if (test == "mask-bias") mask.mipMapBias = -1;
            if (test == "rotation") mask.wrapModeU = TextureWrapMode.Clamp;
            if (test == "external-mask") Renderer(root, "Other", Mesh()).sharedMaterial = ShiftMaterial(mask);

            bool local = test == "horizontal" || test == "vertical" || test == "edge";
            string original = EditorJsonUtility.ToJson(material);
            var input = image.GetRawTextureData<byte>().ToArray();
            var alpha = mask.GetRawTextureData<byte>().ToArray();
            int imageRequest = image.requestedMipmapLevel, maskRequest = mask.requestedMipmapLevel;
            var uv = mesh.uv;
            var before = local ? UvPixels(root) : null;
            var report = Process(root);
            var result = skin.sharedMaterial;
            var copy = skin.sharedMesh;
            Check(original == EditorJsonUtility.ToJson(material) && mesh.uv.SequenceEqual(uv) &&
                input.SequenceEqual(image.GetRawTextureData<byte>().ToArray()) && alpha.SequenceEqual(mask.GetRawTextureData<byte>().ToArray()) &&
                !image.streamingMipmaps && !mask.streamingMipmaps &&
                image.requestedMipmapLevel == imageRequest && mask.requestedMipmapLevel == maskRequest, "Changed a source asset");
            Check(mesh.vertices.SequenceEqual(copy.vertices) && mesh.triangles.SequenceEqual(copy.triangles) &&
                mesh.uv2.SequenceEqual(copy.uv2) && mesh.tangents.SequenceEqual(copy.tangents), "Changed unrelated geometry");
            if (test == "external-mask" || test == "rotation")
            {
                Check(report.LocalIslandMaterials + report.WrappedIslandMaterials == 0 && copy.uv.SequenceEqual(uv),
                    "Ineligible group changed the mesh");
                if (test == "external-mask")
                    Check(report.TransformedUvTextures == 0 && result.mainTexture == image && result.GetTexture("_AlphaMask") == mask,
                        "Retained mask was duplicated or partially moved");
                else Check(report.TransformedUvTextures == 2 && result.mainTextureScale == -Vector2.one &&
                    result.mainTexture != image && result.GetTexture("_AlphaMask") != mask, "Lost the separately enabled rotation");
                return;
            }
            Check(report.LocalIslandMaterials == (local ? 1 : 0) && report.WrappedIslandMaterials == (local ? 0 : 1) &&
                report.TransformedUvTextures == 2 && report.LosslessCompressedUvTextures == 1 &&
                result.GetTexture("_AlphaMask") == result.GetTexture("_MatCapBlendMask"),
                "Unexpected route or mask duplication: " + string.Join(" ", report.Notes));
            var moved = copy.uv;
            CheckIslandMaskSamples(mask, (Texture2D)result.GetTexture("_AlphaMask"), uv, moved);
            if (!local)
            {
                for (int i = 0; i < moved.Length; i++)
                    Check((moved[i] - uv[i]).magnitude >= .49f, "Unsafe partial exchange");
                return;
            }
            bool vertical = test == "vertical";
            CheckIslandPairUv(uv, moved, vertical);
            CheckIslandPairPixels(image, (Texture2D)result.mainTexture, vertical, test == "edge");
            CheckIslandPairPixels(mask, (Texture2D)result.GetTexture("_AlphaMask"), vertical, test == "edge");
            var after = UvPixels(root);
            Check(before.Any(c => c.b > 12) && PixelDifference(before, after) <= 2,
                "Rendered paired islands differ by " + PixelDifference(before, after));
        }

        private static void CheckIslandMaskSamples(Texture2D source, Texture2D result, Vector2[] uv, Vector2[] moved)
        {
            Check(uv.Length == moved.Length && source.mipmapCount == result.mipmapCount, "Mask layout changed");
            for (int i = 0; i < uv.Length; i += 3)
            for (int point = 0; point < 4; point++)
            {
                var a = point < 3 ? uv[i + point] : (uv[i] + uv[i + 1] + uv[i + 2]) / 3;
                var b = point < 3 ? moved[i + point] : (moved[i] + moved[i + 1] + moved[i + 2]) / 3;
                for (int mip = 0; mip < source.mipmapCount; mip++)
                {
                    var delta = source.GetPixelBilinear(a.x, a.y, mip) - result.GetPixelBilinear(b.x, b.y, mip);
                    Check(((Vector4)delta).magnitude < .002f, "Mask sample changed at mip " + mip);
                }
            }
        }

        private static void CheckIslandPairUv(Vector2[] uv, Vector2[] moved, bool vertical)
        {
            Check(moved.Length == uv.Length, "Missing UVs");
            for (int i = 0; i < uv.Length; i++)
            {
                float shift = i < 3 ? .5f : i < 6 ? -.5f : 0;
                Check(moved[i].Equals(uv[i] + (vertical ? Vector2.up : Vector2.right) * shift),
                    "Split a triangle or moved a stationary bar");
            }
        }

        private static void CheckIslandPairPixels(Texture2D input, Texture2D output, bool vertical, bool edge)
        {
            Check(output != input && input.graphicsFormat == output.graphicsFormat && input.mipmapCount == output.mipmapCount &&
                input.width == output.width && input.height == output.height && output.streamingMipmaps &&
                input.filterMode == output.filterMode && input.anisoLevel == output.anisoLevel && input.mipMapBias == output.mipMapBias,
                "Unexpected paired texture or sampler");
            for (int mip = 0; mip < input.mipmapCount; mip++)
            {
                var a = ReadProfileMip(input, mip);
                var b = ReadProfileMip(output, mip);
                int size = input.width >> mip;
                if (size < 256)
                {
                    Check(input.GetPixelData<byte>(mip).ToArray().SequenceEqual(output.GetPixelData<byte>(mip).ToArray()) &&
                        a.SequenceEqual(b), "Coarse mip differs");
                    continue;
                }
                bool changed = false;
                for (int i = 0; i < a.Length; i++)
                {
                    int x = i % size, y = i / size;
                    int u = (vertical ? y : x) % (size / 2), v = vertical ? x : y;
                    int start = edge ? 0 : size / 8;
                    bool swap = u >= size / 8 && u < size * 3 / 8 && v >= start && v < start + size / 4;
                    if (swap && vertical) y = (y + size / 2) % size;
                    if (swap && !vertical) x = (x + size / 2) % size;
                    changed |= !a[i].Equals(b[i]);
                    Check(a[i].Equals(b[y * size + x]), "Wrong GPU texel inside or outside the paired windows");
                }
                Check(changed, "No visible change in a detailed mip");
            }
        }

        private static void IslandCase(string test)
        {
            var root = Root();
            var c = root.GetComponent<AvatarBuildObfuscator>();
            Check(!c.experimentalIslandLayout, "New experiments must be opt-in");
            c.experimentalIslandLayout = test != "off"; c.renameAssets = test == "alias";
            c.experimentalUvTransform = test == "rotate";
            var mesh = IslandMesh(test); var t = IslandImageInput(test);
            var m = Track(new Material(Shader.Find(test == "unlit" ? "Unlit/Texture" : test == "unknown" ? "Standard" : "lilToon")));
            m.mainTexture = t;
            var skin = Renderer(root, "Panels", mesh);
            skin.sharedMaterial = m;
            if (test == "shared" || test == "partial" || test == "excluded")
            {
                var second = Renderer(root, "Other", mesh); second.sharedMaterial = m;
                if (test == "partial") { c.limitTextureProtection = true; c.textureProtectionRenderers = new Renderer[] { skin }; }
                if (test == "excluded") c.excludeUvRenderers = new Renderer[] { second };
            }
            if (test == "reused") Renderer(root, "Other", Mesh()).sharedMaterial = Track(new Material(m));
            if (test == "collider") skin.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh;
            if (test == "multi") skin.sharedMaterials = new[] { m, m };
            if (test == "empty" || test == "selected") c.limitTextureProtection = true;
            if (test == "selected") c.textureProtectionMaterials = new[] { m };
            if (test == "block") { var b = new MaterialPropertyBlock(); b.SetFloat("_Foo", 1); skin.SetPropertyBlock(b); }
            if (test == "alias") { m.SetTexture("_BaseMap", t); m.SetTexture("_BaseColorMap", t); }
            if (test == "layer") m.SetFloat("_UseMain2ndTex", 1);
            if (test == "udim") m.SetFloat("_UDIMDiscardCompile", 1);
            if (test == "udim-pixel") m.SetFloat("_UDIMDiscardMode", 1);
            if (test == "uv-id") m.SetFloat("_IDMaskFrom", 0);
            if (test == "extra") m.SetTexture("_EmissionMap", t);
            if (test == "normal") m.SetTexture("_BumpMap", IslandImageInput("global"));
            if (test == "blend" || test == "middle-mask") m.SetTexture("_MatCapBlendMask", IslandImageInput("tail"));
            if (test == "offset") m.mainTextureOffset = new Vector2(.1f, .1f);
            if (test == "animated" || test == "swap")
            {
                var clip = Track(new AnimationClip());
                if (test == "swap") AnimationUtility.SetObjectReferenceCurve(clip,
                    EditorCurveBinding.PPtrCurve("Panels", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]"),
                    new[] { new ObjectReferenceKeyframe { time = 0, value = m } });
                else AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Panels", typeof(SkinnedMeshRenderer),
                    "material._MainTex_ST.x"), AnimationCurve.Linear(0, 1, 1, 2));
                Controller(root, clip);
            }
            string source = EditorJsonUtility.ToJson(m); var original = mesh.uv;
            var report = Process(root);
            bool wrapped = new[] { "global", "negative-bias", "tail", "seam", "normal", "blend", "middle-gap",
                "middle-mask", "edge-repeat", "edge-cross", "edge-tail" }.Contains(test);
            bool offsetBand = new[] { "middle-x", "middle-y", "edge-low", "edge-high" }.Contains(test);
            bool local = offsetBand || new[] { "local", "unlit", "rotate", "alias", "shared", "selected", "vertical", "horizontal", "no-mips" }.Contains(test);
            Check(report.LocalIslandMaterials == (local ? 1 : 0) && report.WrappedIslandMaterials == (wrapped ? 1 : 0),
                "Unexpected local/global " + report.LocalIslandMaterials + "/" + report.WrappedIslandMaterials + " " + string.Join(", ", report.Notes));
            var copy = skin.sharedMesh;
            Check(source == EditorJsonUtility.ToJson(m) && original.SequenceEqual(mesh.uv) &&
                mesh.uv2.SequenceEqual(copy.uv2) && mesh.tangents.SequenceEqual(copy.tangents) &&
                mesh.triangles.SequenceEqual(copy.triangles), "Source, tangents, indices or UV1 changed");
            if (!local && !wrapped) { Check(copy.uv.SequenceEqual(original), "Rejected layout changed UVs"); return; }
            var result = (Texture2D)skin.sharedMaterial.mainTexture;
            Check(result != t && result.format == t.format && result.width == t.width && result.height == t.height &&
                result.mipmapCount == t.mipmapCount && result.streamingMipmaps == (t.mipmapCount > 1) && report.TransformedUvMaterials == 1,
                "Storage changed or layout processed twice");
            if (test == "alias") Check(skin.sharedMaterial.GetTexture("_BaseMap") == result &&
                skin.sharedMaterial.GetTexture("_BaseColorMap") == result, "Alias missing");
            int moved = 0;
            var coords = copy.uv;
            bool alongY = test == "middle-y" || test == "edge-high";
            if (offsetBand) CheckOffsetBandPixels(t, result, test, alongY);
            for (int i = 0; i < original.Length; i += 3)
            {
                var delta = coords[i] - original[i];
                if (delta.magnitude > .1f) moved++;
                if (offsetBand)
                {
                    float shift = i == 0 ? .5f : i == 3 ? -.5f : 0;
                    Check((delta - (alongY ? Vector2.up : Vector2.right) * shift).magnitude < 1e-6f, "Moved the wrong band");
                }
                if (test == "horizontal") Check(delta.y == 0, "Unexpected vertical motion");
                if (test == "vertical") Check(delta.x == 0, "Unexpected horizontal motion");
                for (int mip = 0; mip < result.mipmapCount; mip++)
                {
                    var p = original[i] * .3f + original[i + 1] * .35f + original[i + 2] * .35f;
                    var a = t.GetPixelBilinear(p.x, p.y, mip);
                    var b = result.GetPixelBilinear(p.x + delta.x, p.y + delta.y, mip);
                    Check(((Vector4)(a - b)).magnitude < .002f, "Sample changed at mip " + mip);
                }
                for (int j = i; j < i + 3; j++)
                    Check((coords[j] - original[j] - delta).magnitude < 1e-6f, "Split a triangle at the seam");
            }
            Check(moved == (local ? 2 : 4), "Wrong number of moved islands");
        }

        private static void CheckOffsetBandPixels(Texture2D source, Texture2D result, string test, bool alongY)
        {
            for (int mip = 0; mip < source.mipmapCount; mip++)
            {
                int size = source.width >> mip;
                var a = source.GetPixels32(mip); var b = result.GetPixels32(mip);
                for (int i = 0; i < a.Length; i++)
                {
                    int x = i % size, y = i / size;
                    int q = (alongY ? x : y) * 4 / size;
                    bool move = test == "edge-low" ? q == 0 : test == "edge-high" ? q == 3 : q == 1 || q == 2;
                    if (move && alongY) y = (y + size / 2) % size;
                    if (move && !alongY) x = (x + size / 2) % size;
                    Check(a[i].Equals(b[y * size + x]), "Unexpected pixel inside or outside moved band");
                }
            }
        }

        private static void IslandMips(TextureFormat format, int axes)
        {
            var t = Track(new Texture2D(32, 16, format == TextureFormat.RGB24 ? format : TextureFormat.RGBA32, true, true));
            for (int mip = 0; mip < t.mipmapCount; mip++)
            {
                int w = Math.Max(1, t.width >> mip), h = Math.Max(1, t.height >> mip);
                for (int i = 0; i < w * h; i++) t.SetPixel(i % w, i / w,
                    new Color32((byte)(i * 17), (byte)(255 - 3 * i), (byte)(i * 31), (byte)(120 + i * 51)), mip);
            }
            t.Apply(false, false);
            if (t.format != format) { EditorUtility.CompressTexture(t, format, TextureCompressionQuality.Normal); t.Apply(false, false); }
            var root = Root(); var processor = new GuardProcessor(root, new GuardSettings(root.GetComponent<AvatarBuildObfuscator>()), x => Track(x));
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var method = typeof(GuardProcessor).GetMethod("MoveIslandTexture", flags);
            var arg = Activator.CreateInstance(method.GetParameters()[1].ParameterType, true);
            arg.GetType().GetField("Axes", flags).SetValue(arg, axes);
            var copy = Track((Texture2D)method.Invoke(processor, new object[] { t, arg, false }));
            Check(t.format == format && copy.format == format && copy.mipmapCount == t.mipmapCount, "Mip layout changed");
            for (int mip = 0; mip < t.mipmapCount; mip++)
            {
                var a = ReadProfileMip(t, mip); var b = ReadProfileMip(copy, mip);
                int w = Math.Max(1, t.width >> mip), h = Math.Max(1, t.height >> mip);
                int dx = (axes & 1) == 0 ? 0 : w / 2, dy = (axes & 2) == 0 ? 0 : h / 2;
                for (int i = 0; i < a.Length; i++)
                    Check(a[i].Equals(b[((i / w + dy) % h) * w + (i % w + dx) % w]), "GPU texel mismatch at mip " + mip);
            }
        }

        private static void IslandImage(string test)
        {
            var root = Root(); root.GetComponent<AvatarBuildObfuscator>().experimentalIslandLayout = true;
            string shader = test == "cutout" ? "Hidden/lilToonCutout" : test == "transparent" ? "Hidden/lilToonTransparent" : "lilToon";
            var m = Track(new Material(Shader.Find(shader)));
            var skin = Renderer(root, "Panels", IslandMesh(test)); skin.sharedMaterial = m;
            m.mainTexture = IslandImageInput(test);
            var before = UvPixels(root);
            var report = Process(root); var after = UvPixels(root);
            if (test == "middle-x" || test == "middle-y" || test == "edge-compressed")
                Check(report.LocalIslandMaterials == 1, "Expected a local band, got a whole-atlas fallback");
            Check(report.LocalIslandMaterials + report.WrappedIslandMaterials == 1 && before.Any(c => c.b > 12) &&
                PixelDifference(before, after) <= 2, "Invisible or incompatible layout, delta=" + PixelDifference(before, after) + " " + string.Join(" ", report.Notes));
        }
    }
}
