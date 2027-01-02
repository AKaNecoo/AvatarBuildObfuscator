// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        public static string RunTextureBudget(string output)
        {
            results = new Results();
            foreach (string test in new[] { "same", "rename", "audit", "repeat", "different", "same-name",
                "no-rotation", "excluded", "selected", "block", "unlit-only", "transparent", "cutout", "poiyomi",
                "unlitwf", "nontoon", "nontoon-bc", "alias", "nonuniform", "skin-excluded", "two-slots" })
                Run("Rotation sharing " + test, () => RotationSharing(test));
            foreach (string test in new[] { "fits", "mips", "larger-budget", "too-large", "mesh-group", "profile-group",
                "no-room", "reused", "layer", "island", "disabled", "legacy", "upper", "lower" })
                Run("Texture budget " + test, () => RotationBudget(test));
            foreach (string test in new[] { "default", "inactive", "zero", "menu", "animator", "excluded", "scope",
                "same-material", "two-slots", "negative", "upper", "audit-off" })
                Run("Net texture growth, references " + test, () => GrowthReferences(test));
            foreach (string test in new[] { "exact", "mips", "reuse", "release", "work-limit", "same-name" })
                Run("Net texture growth, boundary " + test, () => GrowthLimit(test));
            foreach (string test in new[] { "mesh", "profile", "swap", "unknown-alias", "alias", "compressed" })
                Run("Net texture growth, material group " + test, () => GrowthMaterialGroup(test));
            foreach (string test in new[] { "shared", "linked-mask", "excluded", "separate", "shift", "work-cap", "mixed" })
                Run("Shared texture cap, " + test, () => SharedProfileGrowth(test));
            foreach (string test in new[] { "layer", "rotated", "credit", "island" })
                Run("Net texture growth, stages " + test, () => GrowthStages(test));
            foreach (string test in new[] { "budget", "excluded", "raw", "blocks", "shared", "composite" })
                Run("Streaming inputs staged on demand " + test, () => DeferredStreaming(test));
            Run("BC7 checks every channel across verification windows and the final partial window", Bc7VerificationEdges);
            Run("Block rotations use full mip coordinates across verification windows", RotationVerificationWindows);
            foreach (bool readable in new[] { false, true })
                CacheCase("Cold BC7 rotation preserves every GPU mip, readable=" + readable,
                    folder => ColdBc7Rotation(folder, readable));
            Run("Rotation commit restores all previous references and transforms", RotationRollback);
            Run("UV0 rotation preserves packed neighbours", () => PackedRotation(false));
            Run("UV0 rotation preserves separate vertex streams", () => PackedRotation(true));
            Run("Mesh swaps preserve both sides but not unrelated meshes", () => RotationSwap(false));
            Run("Unknown swap target keeps raw UVs", () => RotationSwap(true));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void Bc7VerificationEdges()
        {
            var texture = Track(new Texture2D(257, 65, TextureFormat.RGBA32, false, true));
            var expected = Enumerable.Repeat((byte)127, 257 * 65 * 4).ToArray();
            texture.SetPixelData(expected, 0);
            var actual = texture.GetRawTextureData<byte>();
            var scratch = new byte[64 * 1024];
            var check = typeof(GuardProcessor).GetMethod("MatchesBc7", BindingFlags.NonPublic | BindingFlags.Static);
            bool Match() => (bool)check.Invoke(null, new object[] { actual, expected, scratch });
            Check(Match(), "Identical mip rejected");
            foreach (int pixel in new[] { 0, scratch.Length - 4, scratch.Length, expected.Length - 4 })
                for (int c = 0; c < 4; c++)
                {
                    expected[pixel + c] = (byte)(c % 2 == 0 ? 126 : 128);
                    Check(Match(), "Rejected one-step delta");
                    expected[pixel + c] = (byte)(c % 2 == 0 ? 125 : 129);
                    Check(!Match(), "Accepted two-step delta at byte " + (pixel + c));
                    expected[pixel + c] = 127;
                }
        }

        private static void RotationVerificationWindows()
        {
            const int width = 256, height = 128;
            var texture = Track(new Texture2D(width, height, TextureFormat.RGBA32, false, true));
            var pixels = new byte[width * height * 4];
            new System.Random(73).NextBytes(pixels);
            texture.SetPixelData(pixels, 0);
            var input = texture.GetRawTextureData<byte>();
            var output = new byte[pixels.Length];
            var scratch = new byte[64 * 1024];
            var check = typeof(GuardProcessor).GetMethod("MatchesRotation", BindingFlags.NonPublic | BindingFlags.Static);
            for (int axes = 0; axes <= 3; axes++)
            {
                int dx = (axes & 1) * width / 2, dy = ((axes >> 1) & 1) * height / 2;
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int tx = (width - 1 - x + dx) % width, ty = (height - 1 - y + dy) % height;
                        Buffer.BlockCopy(pixels, (y * width + x) * 4, output, (ty * width + tx) * 4, 4);
                    }
                bool Match() => (bool)check.Invoke(null, new object[] { input, output, dy * width + dx, scratch });
                Check(Match(), "Wrong cross-window coordinates for axes " + axes);
                output[output.Length - 1] ^= 1;
                Check(!Match(), "Ignored a one-step alpha change");
            }
        }

        private static void ColdBc7Rotation(string folder, bool readable)
        {
            // Binary, block-aligned colors make an exact BC7 result attainable even in the mip tail.
            var source = Track(new Texture2D(256, 128, TextureFormat.RGBA32, true, readable));
            for (int mip = 0; mip < source.mipmapCount; mip++)
            {
                int w = Math.Max(1, source.width >> mip), h = Math.Max(1, source.height >> mip);
                var pixels = new Color32[w * h];
                for (int i = 0; i < pixels.Length; i++)
                {
                    int code = (i % w / 4 + 3 * (i / w / 4) + mip) & 7;
                    pixels[i] = new Color32((byte)((code & 1) * 255), (byte)((code >> 1 & 1) * 255),
                        (byte)((code >> 2) * 255), 255);
                }
                source.SetPixels32(pixels, mip);
            }
            source.Apply(false, false);
            EditorUtility.CompressTexture(source, TextureFormat.BC7, TextureCompressionQuality.Best);
            source.Apply(false, !readable);
            var before = EditorJsonUtility.ToJson(source);
            var root = Root();
            var processor = new GuardProcessor(root, new GuardSettings(root.GetComponent<AvatarBuildObfuscator>()), obj => Track(obj));
            CacheField.SetValue(processor, OpenCache(folder));
            var rotate = typeof(GuardProcessor).GetMethod("RotateProfileTexture", BindingFlags.NonPublic | BindingFlags.Instance);
            var previous = RenderTexture.active;
            bool previousSrgb = GL.sRGBWrite;
            var copy = Track((Texture2D)rotate.Invoke(processor, new object[] { source }));
            Check(RenderTexture.active == previous && GL.sRGBWrite == previousSrgb, "Readback leaked GPU state");
            Check(copy != source && copy.format == TextureFormat.BC7 && copy.graphicsFormat == source.graphicsFormat &&
                copy.mipmapCount == source.mipmapCount && copy.isReadable == readable && copy.streamingMipmaps,
                "BC7 format, mip chain, streaming or readability changed");
            for (int mip = 0; mip < source.mipmapCount; mip++)
                Check(PixelDifference(ReadProfileMip(source, mip), ReadProfileMip(copy, mip).Reverse().ToArray()) <= 1,
                    "BC7 mismatch at mip " + mip);
            Check(EditorJsonUtility.ToJson(source) == before && !Directory.EnumerateFiles(folder).Any(),
                "Source changed or a successful rotation wrote a cache record");
        }

        private static SkinnedMeshRenderer BudgetRenderer(GameObject root, string name, Texture2D source,
            string shader = "Unlit/Texture", string property = "_MainTex")
        {
            var mesh = Mesh();
            mesh.uv = new[] { new Vector2(.25f, .75f), Vector2.right, Vector2.up };
            var result = Renderer(root, name, mesh);
            var mat = Track(new Material(Shader.Find(shader)));
            mat.SetTexture(property, source);
            result.sharedMaterial = mat;
            return result;
        }

        private static void RotationSharing(string test)
        {
            var f = UvFixture();
            var marker = f.Item1.GetComponent<AvatarBuildObfuscator>();
            marker.renameAssets = test == "rename" || test == "audit";
            marker.auditBuild = test == "audit";
            marker.experimentalUvTransform = test != "no-rotation";
            var source = f.Item4;
            if (test == "transparent" || test == "cutout")
                f.Item3.shader = Shader.Find(test == "cutout" ? "Unlit/Transparent Cutout" : "Unlit/Transparent");
            bool nonToon = test.StartsWith("nontoon", StringComparison.Ordinal);
            if (nonToon)
            {
                f.Item2.sharedMaterial = Track(new Material(Shader.Find("NonToon")));
                f.Item2.sharedMaterial.SetTexture("_BaseTexture", source);
                if (test == "nontoon-bc")
                {
                    EditorUtility.CompressTexture(source, TextureFormat.DXT5, TextureCompressionQuality.Normal);
                    source.Apply(false, false);
                }
            }
            bool distinct = test == "different" || test == "same-name";
            var other = distinct ? Track(UnityEngine.Object.Instantiate(source)) : source;
            if (distinct)
            {
                other.name = source.name;
                if (test == "different") other.filterMode = FilterMode.Point;
            }
            if (test == "nonuniform")
            {
                source.wrapModeU = TextureWrapMode.Clamp; source.wrapModeV = TextureWrapMode.Mirror;
                source.filterMode = FilterMode.Trilinear; source.anisoLevel = 2;
            }
            var shader = test == "unlitwf" ? "UnlitWF/WF_UnToon_Opaque" :
                test == "poiyomi" ? ".poiyomi/Poiyomi Toon" : "lilToon";
            string prop = test == "unlitwf" ? "_TX2_MainTex" : "_MainTex";
            var pair = test == "unlit-only" ? null : BudgetRenderer(f.Item1, "Profile", other, shader, prop);
            if (test == "alias") pair.sharedMaterial.SetTexture("_BaseMap", Track(new Texture2D(2, 2)));
            if (test == "excluded") marker.excludeUvRenderers = new Renderer[] { f.Item2 };
            if (test == "skin-excluded") marker.excludedRenderers = new[] { f.Item2 };
            if (test == "selected") { marker.limitTextureProtection = true; marker.textureProtectionRenderers = new Renderer[] { pair }; }
            if (test == "block")
            {
                var block = new MaterialPropertyBlock(); block.SetFloat("_Test", 1);
                f.Item2.SetPropertyBlock(block);
            }
            var extra = test == "repeat" ? BudgetRenderer(f.Item1, "Extra", source) : null;
            if (test == "two-slots") f.Item2.sharedMaterials = new[] { f.Item3, Track(new Material(f.Item3)) };
            var mesh = f.Item2.sharedMesh; var uv = mesh.uv;
            var bytes = source.GetRawTextureData<byte>().ToArray();
            var primary = f.Item2.sharedMaterial;
            var before = EditorJsonUtility.ToJson(primary);
            var report = Process(f.Item1);
            Check(uv.SequenceEqual(mesh.uv) && bytes.SequenceEqual(source.GetRawTextureData<byte>().ToArray()) &&
                before == EditorJsonUtility.ToJson(primary), "Changed source asset");
            bool blocked = test == "excluded" || test == "block" || test == "skin-excluded" || test == "selected";
            bool disabled = test == "no-rotation";
            var unlit = (Texture2D)f.Item2.sharedMaterial.mainTexture;
            var transformed = pair == null ? unlit : (Texture2D)pair.sharedMaterial.GetTexture(prop);
            int copies = disabled ? 0 : distinct ? 2 : 1;
            int expectedReuses = disabled || distinct || pair == null || blocked ? 0 : extra != null ? 2 : 1;
            Check(report.UvRollbacks == 0 && report.TransformedUvTextures == copies &&
                report.UvTextureBytes == (long)copies * bytes.Length && report.ReusedUvTextures == expectedReuses,
                "Expected " + copies + " outputs and " + expectedReuses + " reuses, saw " + report.TransformedUvTextures +
                " / " + report.ReusedUvTextures + " / " + report.UvTextureBytes + " bytes. " + string.Join(", ", report.Notes));
            Check((disabled || blocked) == uv.SequenceEqual(f.Item2.sharedMesh.uv), "Wrong UV decision");
            if (disabled) { Check(unlit == source && transformed == source, "Disabled path allocated"); return; }
            Check(transformed != other && transformed.format == other.format && transformed.streamingMipmaps &&
                transformed.mipmapCount == other.mipmapCount && transformed.filterMode == other.filterMode &&
                transformed.wrapModeU == other.wrapModeU && transformed.wrapModeV == other.wrapModeV, "Sampling state");
            if (blocked) { Check(unlit == source, "Excluded copy rotated"); return; }
            Check((unlit == transformed) == !distinct, "Cross-route identity");
            if (test == "alias") Check(pair.sharedMaterial.GetTexture("_BaseMap") == transformed, "Alias not normalized");
            if (extra != null) Check(extra.sharedMaterial.mainTexture == transformed, "Third consumer duplicated");
            if (test == "two-slots") Check(f.Item2.sharedMaterials.All(m => m.mainTexture == transformed), "Split slot group");
            if (!nonToon) Check(f.Item2.sharedMaterial.mainTextureOffset.Equals(Vector2.one - primary.mainTextureScale -
                primary.mainTextureOffset), "Wrong mesh compensation");
            if (pair != null) Check(pair.sharedMaterial.GetTextureScale(prop) == -Vector2.one &&
                pair.sharedMaterial.GetTextureOffset(prop) == Vector2.one, "Wrong material compensation");
        }

        private static void RotationBudget(string test)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            Check(marker.textureBudgetMiB == 256, "Unexpected default");
            marker.renameAssets = false;
            marker.experimentalUvTransform = test != "disabled";
            marker.textureBudgetMiB = test == "upper" ? 512 : test == "lower" ? -1 :
                test == "larger-budget" ? 2 : test == "legacy" ? 256 : 1;
            var texture = Track(new Texture2D(512, 512, TextureFormat.RGBA32,
                test == "mips" || test == "too-large" || test == "larger-budget"));
            texture.Apply();
            var small = LayerPixels(false, "regular");
            var big = BudgetRenderer(root, "Large", texture, test == "profile-group" ? "lilToon" : "Unlit/Texture");
            var original = big.sharedMaterial;
            var uv = big.sharedMesh.uv;
            if (test == "profile-group") original.SetTexture("_MainColorAdjustMask", small);
            if (test == "mesh-group")
            {
                var extra = Track(new Material(original)); extra.mainTexture = small;
                big.sharedMaterials = new[] { original, extra };
            }
            if (test == "layer")
            {
                marker.bakeStaticLayers = true;
                var layer = BudgetRenderer(root, "Baked", small, "lilToon");
                layer.sharedMaterial.SetTexture("_Main2ndTex", LayerPixels(true, "regular"));
                layer.sharedMaterial.SetFloat("_UseMain2ndTex", 1);
            }
            if (test == "island")
            {
                marker.experimentalIslandLayout = true;
                var panels = Renderer(root, "Panels", IslandMesh("unlit"));
                panels.sharedMaterial = Track(new Material(Shader.Find("Unlit/Texture")));
                panels.sharedMaterial.mainTexture = IslandImageInput("unlit");
            }
            var follow = test == "layer" || test == "island" || test == "fits" || test == "disabled" || test == "mips" ? null :
                BudgetRenderer(root, "Following", test == "reused" ? texture : small);
            var before = EditorJsonUtility.ToJson(original);
            var report = Process(root);
            Check(before == EditorJsonUtility.ToJson(original), "Source material changed");
            if (test == "disabled")
            {
                Check(report.TextureBudgetBytes == 0 && report.TransformedUvTextures == 0, "Budget activated with experiments off");
                return;
            }
            long cap = Mathf.Clamp(marker.textureBudgetMiB, 1, 256) * 1024L * 1024;
            long total = report.LayerTextureBytes + report.UvTextureBytes;
            Check(report.TextureBudgetBytes == cap && total <= cap, "Exceeded budget");
            bool skipLarge = new[] { "mips", "too-large", "mesh-group", "profile-group", "layer", "island" }.Contains(test);
            bool skipFollowing = test == "lower" || test == "no-room";
            Check(report.TextureBudgetSkips == (skipLarge || skipFollowing ? 1 : 0) &&
                (big.sharedMaterial.mainTexture == texture) == skipLarge && uv.SequenceEqual(big.sharedMesh.uv) == skipLarge,
                "Partial or unexpected decision: " + report.TextureBudgetSkips + " / " + total + " " + string.Join(", ", report.Notes));
            if (test == "mesh-group") Check(big.sharedMaterials[1].mainTexture == small, "Second texture replaced");
            if (test == "profile-group") Check(big.sharedMaterial.GetTexture("_MainColorAdjustMask") == small &&
                big.sharedMaterial.mainTextureScale == Vector2.one, "Mask or ST changed");
            if (test == "layer") Check(report.BakedLayers == 1 && report.LayerTextureBytes == small.GetRawTextureData<byte>().Length &&
                report.LayerTextureBytes == report.UvTextureBytes, "Composite and rotation costs must both count");
            if (test == "island") Check(report.LocalIslandMaterials + report.WrappedIslandMaterials == 1,
                "Island payload missing");
            if (test == "fits") Check(total == cap, "Exact fit rejected");
            if (test == "reused") Check(total == cap && report.ReusedUvTextures == 1 &&
                follow.sharedMaterial.mainTexture == big.sharedMaterial.mainTexture, "Reuse charged again");
            else if (follow != null) Check((follow.sharedMaterial.mainTexture == small) == skipFollowing,
                "Wrong decision for subsequent independent group");
        }

        private static void CheckGrowth(GuardReport report, long expected, int skipped = 0, int unknown = 0)
        {
            var copy = JsonUtility.FromJson<GuardReport>(JsonUtility.ToJson(report));
            Check(copy.TextureGrowthLimited && copy.TextureGrowthBytes == expected &&
                copy.TextureGrowthBytes <= copy.TextureGrowthLimitBytes && copy.TextureGrowthSkips == skipped &&
                copy.TextureGrowthUnknownSkips == unknown, "Net change / skips / unknown: " +
                copy.TextureGrowthBytes + " / " + copy.TextureGrowthSkips + " / " + copy.TextureGrowthUnknownSkips +
                " " + string.Join(", ", report.Notes));
            if (report.ResourceSnapshotVersion == 0) return;
            long before = report.ResourceSnapshots.Single(s => s.stage == "input").knownTextureBytes;
            long after = report.ResourceSnapshots.Single(s => s.stage == "ndmf").knownTextureBytes;
            Check(after - before == expected, "Actual reachable mip delta " + (after - before) + " != " + expected);
        }

        private static void GrowthReferences(string test)
        {
            var f = UvFixture();
            var root = f.Item1;
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            Check(!marker.limitTextureGrowth && marker.textureGrowthMiB == 32, "Unsafe growth defaults");
            marker.renameAssets = test == "menu";
            marker.auditBuild = test != "audit-off";
            marker.experimentalUvTransform = test != "inactive";
            marker.limitTextureGrowth = test != "default";
            marker.textureGrowthMiB = test == "negative" ? -5 : test == "upper" ? 999 : 0;
            bool skip = true;
            if (test == "menu")
            {
                var menu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
                menu.controls.Add(new VRCExpressionsMenu.Control { name = "Icon", icon = f.Item4, subMenu = menu });
                root.AddComponent<VRCAvatarDescriptor>().expressionsMenu = menu;
            }
            else if (test == "animator")
            {
                var clip = Track(new AnimationClip());
                AnimationUtility.SetAnimationEvents(clip, new[] { new AnimationEvent { time = 0, functionName = "Signal",
                    objectReferenceParameter = f.Item4 } });
                Controller(root, clip);
            }
            else if (test == "two-slots" || test == "same-material" || test == "zero")
            {
                if (test == "two-slots") f.Item2.sharedMaterials = new[] { f.Item3, Track(new Material(f.Item3)) };
                if (test == "same-material") Renderer(root, "Shared", f.Item2.sharedMesh).sharedMaterial = f.Item3;
                skip = false;
            }
            else
            {
                var other = BudgetRenderer(root, "Unchanged", f.Item4);
                other.gameObject.SetActive(false);
                if (test == "scope")
                {
                    marker.limitTextureProtection = true;
                    marker.textureProtectionRenderers = new Renderer[] { f.Item2 };
                }
                else marker.excludeUvRenderers = new Renderer[] { other };
                skip = test != "upper" && test != "default";
            }
            string before = EditorJsonUtility.ToJson(f.Item3);
            var source = f.Item4.GetRawTextureData<byte>().ToArray();
            var uv = f.Item2.sharedMesh.uv;
            int saved = 0;
            var report = new GuardProcessor(root, new GuardSettings(marker), asset =>
            {
                Track(asset);
                if (asset is Texture2D) saved++;
            }).Run();
            Check(EditorJsonUtility.ToJson(f.Item3) == before && f.Item4.GetRawTextureData<byte>().ToArray().SequenceEqual(source),
                "Touched a source asset");
            Check(uv.SequenceEqual(f.Item2.sharedMesh.uv) == skip && report.TransformedUvTextures == (skip ? 0 : 1) &&
                report.TextureBudgetSkips == 0 && report.UvRollbacks == 0 && (marker.renameAssets || saved == (skip ? 0 : 1)),
                "Unexpected rotation or saved texture: " + string.Join(", ", report.Notes));
            if (test == "default" || test == "inactive")
            {
                Check(!report.TextureGrowthLimited && report.TextureGrowthLimitBytes == 0 && report.TextureGrowthSkips == 0,
                    "Growth limit activated without consent or without a texture stage");
                return;
            }
            CheckGrowth(report, test == "upper" ? source.Length : 0, skip ? 1 : 0);
            Check(report.TextureGrowthLimitBytes == (test == "upper" ? 256L * 1024 * 1024 : 0), "Growth clamp");
            if (test == "audit-off") Check(report.ResourceSnapshots.Count == 0, "Growth enabled the resource audit");
            if (test == "menu") Check(root.GetComponent<VRCAvatarDescriptor>().expressionsMenu.controls[0].icon ==
                f.Item2.sharedMaterial.mainTexture, "Split the renamed menu icon");
            if (test == "two-slots") Check(f.Item2.sharedMaterials.All(m => m.mainTexture == f.Item2.sharedMaterial.mainTexture),
                "Failed to share a result within a single atomic group");
        }

        private static void GrowthLimit(string test)
        {
            const int mib = 1024 * 1024;
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = marker.experimentalUvTransform = marker.limitTextureGrowth = true;
            marker.renameAssets = false;
            marker.textureGrowthMiB = 1;
            marker.textureBudgetMiB = test == "work-limit" ? 1 : 8;
            bool mips = test == "mips" || test == "work-limit";
            var t = Track(new Texture2D(512, 512, TextureFormat.RGBA32, mips) { name = "Pattern" });
            t.Apply();
            var first = BudgetRenderer(root, "First", t);
            var reuse = test == "reuse" || test == "release" ? BudgetRenderer(root, "Second", t) : null;
            var next = test == "release" || test == "same-name" ? Track(new Texture2D(512, 512, TextureFormat.RGBA32, false)
                { name = t.name }) : LayerPixels(false, "regular");
            var follow = BudgetRenderer(root, "Independent", next);
            var held = new System.Collections.Generic.List<Renderer>();
            if (test != "release" && test != "work-limit") held.Add(BudgetRenderer(root, "KeepFirst", t));
            if (test == "release" || test == "same-name") held.Add(BudgetRenderer(root, "KeepNext", next));
            marker.excludeUvRenderers = held.ToArray();
            var report = Process(root);
            CheckGrowth(report, mips ? 0 : mib, test == "mips" || test == "same-name" ? 1 : 0);
            Check(report.TextureBudgetSkips == (test == "work-limit" ? 1 : 0) &&
                (first.sharedMaterial.mainTexture == t) == mips &&
                (follow.sharedMaterial.mainTexture == next) == (test == "same-name"),
                "Charged the wrong budget, skipped a later fit or reused by name");
            if (reuse != null) Check(report.ReusedUvTextures == 1 && reuse.sharedMaterial.mainTexture ==
                first.sharedMaterial.mainTexture, "Reuse was charged twice");
        }

        private static void GrowthMaterialGroup(string test)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = marker.experimentalUvTransform = marker.limitTextureGrowth = true;
            marker.renameAssets = false;
            marker.textureGrowthMiB = test == "compressed" ? 1 : 0;
            var source = LayerPixels(false, test == "compressed" ? "solid-dxt5" : "regular");
            var mask = LayerPixels(true, "regular");
            var skin = BudgetRenderer(root, "Target", source, test == "mesh" ? "Unlit/Texture" : "lilToon");
            var material = skin.sharedMaterial;
            if (test == "mesh")
            {
                var extra = Track(new Material(material));
                extra.mainTexture = mask;
                skin.sharedMaterials = new[] { material, extra };
            }
            if (test == "profile") material.SetTexture("_MainColorAdjustMask", mask);
            if (test == "swap")
            {
                // No renderer starts with this material. Its only owner is an object key.
                BudgetRenderer(root, "Other", mask);
                var swap = Track(new Material(Shader.Find("Unlit/Texture")) { mainTexture = source });
                var clip = Track(new AnimationClip());
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Other",
                    typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]"),
                    new[] { new ObjectReferenceKeyframe { time = 0, value = swap } });
                Controller(root, clip);
            }
            if (test == "alias") material.SetTexture("_BaseMap", mask);
            if (test == "unknown-alias") material.SetTexture("_BaseMap", Track(new RenderTexture(16, 16, 0)));
            if (test == "mesh" || test == "profile" || test == "compressed")
                marker.excludeUvRenderers = new Renderer[] { BudgetRenderer(root, "Keep", test == "compressed" ? source : mask) };
            var uv = skin.sharedMesh.uv;
            var before = EditorJsonUtility.ToJson(material);
            var report = Process(root);
            bool rejected = test == "profile" || test == "mesh" || test == "swap";
            bool unknown = test == "unknown-alias";
            bool skip = rejected || unknown;
            CheckGrowth(report, test == "alias" ? -mask.GetRawTextureData<byte>().Length :
                test == "compressed" ? source.GetRawTextureData<byte>().Length : 0, rejected ? 1 : 0, unknown ? 1 : 0);
            Check(before == EditorJsonUtility.ToJson(material) && (skin.sharedMaterial.mainTexture == source) == skip &&
                uv.SequenceEqual(skin.sharedMesh.uv) && report.TransformedUvTextures == (skip ? 0 : 1),
                "Group was split or source changed");
            if (test == "mesh") Check(skin.sharedMaterials[1].mainTexture == mask, "Second slot changed");
            if (test == "profile") Check(skin.sharedMaterial.GetTexture("_MainColorAdjustMask") == mask &&
                skin.sharedMaterial.mainTextureScale == Vector2.one, "Mask or ST changed");
            if (unknown) Check(skin.sharedMaterial.GetTexture("_BaseMap") == material.GetTexture("_BaseMap"),
                "Unknown alias was replaced");
        }

        private static void SharedProfileGrowth(string test)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = marker.experimentalUvTransform = marker.limitTextureGrowth = true;
            marker.experimentalIslandLayout = test == "shift";
            marker.renameAssets = false;
            marker.textureGrowthMiB = 0;
            marker.textureBudgetMiB = test == "work-cap" ? 1 : 8;
            bool retained = test == "excluded" || test == "work-cap";
            bool linked = test == "linked-mask";
            var source = LayerPixels(false, test == "shift" ? "bilinear" : "regular");
            var mask = LayerPixels(true, "regular");
            var first = BudgetRenderer(root, "First", source, "lilToon");
            var next = BudgetRenderer(root, "Next", source, "lilToon");
            var last = linked ? BudgetRenderer(root, "Last", mask, "lilToon") : null;
            if (linked) next.sharedMaterial.SetTexture("_MainColorAdjustMask", mask);
            if (test == "work-cap")
                foreach (var renderer in new[] { first, next })
                {
                    var large = Track(new Texture2D(400, 400, TextureFormat.RGBA32, false));
                    large.Apply();
                    renderer.sharedMaterial.SetTexture("_MainColorAdjustMask", large);
                }
            if (test == "excluded")
                marker.excludeUvRenderers = new Renderer[] { BudgetRenderer(root, "Keep", source, "lilToon") };
            var independent = test == "separate" || retained ? BudgetRenderer(root, "Separate", mask, "lilToon") : null;
            if (test == "mixed")
            {
                first.sharedMaterial.SetFloat("_UseMain2ndTex", 1);
                first.sharedMaterial.SetTexture("_Main2ndTex", mask);
            }
            var originals = new[] { first.sharedMaterial, next.sharedMaterial };
            var serialized = originals.Select(m => EditorJsonUtility.ToJson(m)).ToArray();
            var report = Process(root);
            CheckGrowth(report, 0, test == "excluded" ? 1 : 0);
            Check(serialized.SequenceEqual(originals.Select(m => EditorJsonUtility.ToJson(m))), "Source materials changed");
            var a = first.sharedMaterial;
            var b = next.sharedMaterial;
            Check(a.mainTexture == b.mainTexture && (a.mainTexture == source) == retained &&
                a.mainTextureScale == b.mainTextureScale && a.mainTextureOffset == b.mainTextureOffset, "Inconsistent shared rotation");
            if (test == "shift") CheckRepeatTransform(a.mainTextureScale, a.mainTextureOffset);
            else Check(a.mainTextureScale == (retained ? Vector2.one : -Vector2.one), "Unexpected shared orientation");
            Check(report.TransformedUvMaterials == (retained ? 1 : 2 + (linked || test == "separate" ? 1 : 0)),
                "Unexpected material count " + report.TransformedUvMaterials + " " + string.Join(", ", report.Notes));
            if (!retained) Check(report.ReusedUvTextures == (linked ? 2 : 1), "Shared output not counted");
            if (test == "shift") Check(report.ShiftedRotationGroups == 2, "Shift was not shared");
            if (test == "work-cap") Check(report.TextureBudgetSkips == 1, "Combined work cap was bypassed");
            if (linked) Check(b.GetTexture("_MainColorAdjustMask") == last.sharedMaterial.mainTexture &&
                b.GetTexture("_MainColorAdjustMask") != mask, "Transitive mask was split");
            if (independent != null) Check(independent.sharedMaterial.mainTexture != mask, "Unrelated group was lost");
            if (test == "mixed") Check(a.GetTexture("_Main2ndTex") != mask, "Independent layer was lost");
        }

        private static void GrowthStages(string test)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.limitTextureGrowth = marker.auditBuild = true;
            marker.renameAssets = false;
            marker.textureGrowthMiB = 0;
            if (test == "island")
            {
                marker.experimentalIslandLayout = true;
                var panels = Renderer(root, "Panels", IslandMesh("unlit"));
                panels.sharedMaterial = Track(new Material(Shader.Find("Unlit/Texture")));
                panels.sharedMaterial.mainTexture = IslandImageInput("unlit");
                var layout = Process(root);
                CheckGrowth(layout, 0);
                Check(layout.LocalIslandMaterials + layout.WrappedIslandMaterials == 1 && layout.UvTextureBytes > 0,
                    "Equal-size island move rejected");
                return;
            }
            marker.bakeStaticLayers = true;
            marker.experimentalUvTransform = test != "layer";
            var basis = LayerPixels(false, "regular");
            var layer = BudgetRenderer(root, "Bake", basis, "lilToon");
            layer.sharedMaterial.SetTexture("_Main2ndTex", LayerPixels(true, "regular"));
            layer.sharedMaterial.SetFloat("_UseMain2ndTex", 1);
            if (test == "credit")
            {
                var shared = LayerPixels(false, "regular");
                BudgetRenderer(root, "Rotate", shared);
                marker.excludeUvRenderers = new Renderer[] { BudgetRenderer(root, "Keep", shared) };
            }
            var report = Process(root);
            long bytes = basis.GetRawTextureData<byte>().Length;
            CheckGrowth(report, test == "credit" ? 0 : -bytes);
            Check(report.BakedLayers == 1 && report.LayerTextureBytes == bytes &&
                report.UvTextureBytes == bytes * (test == "layer" ? 0 : test == "rotated" ? 1 : 2),
                "Lost a stage, charged an intermediate to net growth, or ignored earlier savings");
        }

        private static void DeferredStreaming(string test)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.experimentalUvTransform = true;
            marker.renameAssets = false;
            marker.textureBudgetMiB = 1;
            marker.bakeStaticLayers = test == "composite";
            var basis = test == "budget" ? Track(new Texture2D(512, 512, TextureFormat.RGBA32, true)) :
                LayerPixels(false, test == "blocks" ? "solid-dxt5" : "regular");
            var layer = LayerPixels(true, "regular");
            foreach (var texture in new[] { basis, layer })
            {
                using (var data = new SerializedObject(texture))
                {
                    data.FindProperty("m_StreamingMipmaps").boolValue = true;
                    data.FindProperty("m_StreamingMipmapsPriority").intValue = 2;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            var skin = BudgetRenderer(root, "Garment", basis, "lilToon");
            var copy = test == "shared" ? BudgetRenderer(root, "Extra", basis) : null;
            if (test == "excluded") marker.excludeUvRenderers = new Renderer[] { skin };
            if (test == "composite")
            {
                skin.sharedMaterial.SetTexture("_Main2ndTex", layer);
                skin.sharedMaterial.SetFloat("_UseMain2ndTex", 1);
            }
            string before = EditorJsonUtility.ToJson(basis), overlay = EditorJsonUtility.ToJson(layer);
            int request = basis.requestedMipmapLevel, saved = 0;
            var processor = new GuardProcessor(root, new GuardSettings(marker), obj =>
            {
                Track(obj);
                if (obj is Texture2D) saved++;
            });
            var report = processor.Run();
            var output = (Texture2D)skin.sharedMaterial.GetTexture("_MainTex");
            bool skip = test == "budget" || test == "excluded";
            Check(saved == (skip ? 0 : test == "composite" ? 2 : 1) && (output == basis) == skip &&
                report.TransformedUvTextures == (skip ? 0 : 1) && report.BakedLayers == (test == "composite" ? 1 : 0),
                "Unexpected retained input or missing output. Saved " + saved + " " + string.Join(", ", report.Notes));
            if (copy != null) Check(copy.sharedMaterial.mainTexture == output, "Did not share streaming result");
            Check(basis.requestedMipmapLevel == request && EditorJsonUtility.ToJson(basis) == before &&
                EditorJsonUtility.ToJson(layer) == overlay && output.streamingMipmaps &&
                output.streamingMipmapsPriority == 2 && output.format == basis.format, "Changed source or streaming contract");
        }

        private static void RotationSwap(bool unresolved)
        {
            var f = UvFixture();
            f.Item1.GetComponent<AvatarBuildObfuscator>().renameAssets = true;
            var replacement = BudgetRenderer(f.Item1, "Replacement", f.Item4);
            var extra = BudgetRenderer(f.Item1, "Independent", f.Item4);
            var uv = f.Item2.sharedMesh.uv;
            var other = replacement.sharedMesh.uv;
            var clip = Track(new AnimationClip());
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve(
                unresolved ? "DoesNotExist" : "Body", typeof(SkinnedMeshRenderer), "m_Mesh"),
                new[] { new ObjectReferenceKeyframe { time = 0, value = replacement.sharedMesh } });
            Controller(f.Item1, clip);
            var report = Process(f.Item1);
            Check(report.TransformedUvMeshes == (unresolved ? 0 : 1) && f.Item2.sharedMesh.uv.SequenceEqual(uv) &&
                replacement.sharedMesh.uv.SequenceEqual(other) && extra.sharedMesh.uv.SequenceEqual(other) == unresolved,
                "Swap changed UVs or blocked an unrelated group");
        }

        private static void PackedRotation(bool separate)
        {
            var f = UvFixture();
            var src = Track(new Mesh());
            int uvStream = separate ? 1 : 0;
            src.SetVertexBufferParams(3,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2, uvStream),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float16, 2, uvStream));
            var uv = f.Item2.sharedMesh.uv;
            int offset = src.GetVertexAttributeOffset(VertexAttribute.TexCoord0);
            for (int stream = 0; stream < src.vertexBufferCount; stream++)
            {
                int stride = src.GetVertexBufferStride(stream);
                var bytes = new byte[3 * stride];
                for (int v = 0; v < 3; v++)
                {
                    int start = v * stride;
                    if (stream == 0)
                    {
                        BitConverter.TryWriteBytes(bytes.AsSpan(start, 4), (float)v);
                        BitConverter.TryWriteBytes(bytes.AsSpan(start + 20, 4), 1f);
                        BitConverter.TryWriteBytes(bytes.AsSpan(start + 24, 4), 0xff020100u + (uint)v);
                    }
                    if (stream != uvStream) continue;
                    BitConverter.TryWriteBytes(bytes.AsSpan(start + offset, 4), uv[v].x);
                    BitConverter.TryWriteBytes(bytes.AsSpan(start + offset + 4, 4), uv[v].y);
                    BitConverter.TryWriteBytes(bytes.AsSpan(start + offset + 8, 4), 0x31003c00);
                }
                src.SetVertexBufferData(bytes, 0, 0, bytes.Length, stream);
            }
            src.triangles = new[] { 0, 1, 2 };
            f.Item2.sharedMesh = src;
            var report = Process(f.Item1);
            var dst = f.Item2.sharedMesh;
            Check(report.TransformedUvMeshes == 1 && dst.GetVertexAttributes().SequenceEqual(src.GetVertexAttributes()) &&
                src.uv.SequenceEqual(uv) && dst.uv.SequenceEqual(uv.Select(v => Vector2.one - v)), "UV or layout mismatch");
            using (var original = UnityEngine.Mesh.AcquireReadOnlyMeshData(src))
            using (var result = UnityEngine.Mesh.AcquireReadOnlyMeshData(dst))
                for (int stream = 0; stream < src.vertexBufferCount; stream++)
                {
                    var a = original[0].GetVertexData<byte>(stream);
                    var b = result[0].GetVertexData<byte>(stream);
                    int stride = src.GetVertexBufferStride(stream);
                    for (int i = 0; i < a.Length; i++)
                        if (stream != uvStream || i % stride < offset || i % stride >= offset + 8)
                            Check(a[i] == b[i], "Non-UV data modified");
                }
        }

        private static void RotationRollback()
        {
            // Supply a deliberately invalid vertex count *after* two slot writes.
            // This exercises the real rollback path without shipping an error-injection hook.
            var f = UvFixture(); var mesh = f.Item2.sharedMesh;
            var second = Track(new Material(f.Item3));
            second.mainTexture = Track(new Texture2D(4, 4));
            var target = Track(new Texture2D(8, 8));
            var type = typeof(GuardProcessor);
            var slot = type.GetNestedType("UvSlot", BindingFlags.NonPublic);
            var list = (IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(slot));
            var materials = new[] { f.Item3, second };
            var inputs = materials.Select(m => m.mainTexture).ToArray();
            var uv = mesh.uv;
            foreach (var mat in materials)
            {
                var row = Activator.CreateInstance(slot);
                void Set(string name, object value) => slot.GetField(name).SetValue(row, value);
                Set("Material", mat); Set("Property", "_MainTex"); Set("Original", mat.mainTexture);
                Set("OriginalScale", mat.mainTextureScale); Set("OriginalOffset", mat.mainTextureOffset);
                Set("Texture", f.Item4); Set("Replacement", target);
                Set("Scale", -mat.mainTextureScale); Set("Offset", Vector2.one);
                Set("Compensation", Enum.Parse(slot.GetField("Compensation").FieldType, "Primary"));
                list.Add(row);
            }
            var commit = type.GetMethod("CommitRotation", BindingFlags.NonPublic | BindingFlags.Static);
            Check(!(bool)commit.Invoke(null, new object[] { list, mesh, uv, new Vector2[1] }), "Invalid UV commit accepted");
            Check(mesh.uv.SequenceEqual(uv) && materials.Select(m => m.mainTexture).SequenceEqual(inputs) &&
                materials.All(m => m.mainTextureScale.Equals(new Vector2(1.25f, -.75f)) &&
                    m.mainTextureOffset.Equals(new Vector2(.13f, .27f))), "Failed to restore original references or ST");
        }
    }
}
