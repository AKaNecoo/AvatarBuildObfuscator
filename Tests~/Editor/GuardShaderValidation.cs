// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.IO;
using System.Linq;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        public static string RunCompressedMips(string output)
        {
            results = new Results();
            foreach (var format in new[] { TextureFormat.DXT1, TextureFormat.DXT5, TextureFormat.BC4, TextureFormat.BC5 })
            foreach (bool linear in new[] { true, false })
                Run("Verify unreadable blocks " + format + " linear=" + linear, () => ProfileMips(format, linear));
            Run("Reject a corrupted lower mip even if the base mip matches", () =>
            {
                var original = Track(new Texture2D(8, 8, TextureFormat.RGBA32, true, true));
                original.SetPixels(Enumerable.Repeat(Color.black, 64).ToArray());
                original.Apply();
                var copy = Track(UnityEngine.Object.Instantiate(original));
                copy.SetPixel(0, 0, Color.white, 2);
                copy.Apply(false, false);
                var verify = typeof(GuardProcessor).GetMethod("VerifyRotatedMips",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                var ordinary = Activator.CreateInstance(verify.GetParameters()[2].ParameterType);
                try { verify.Invoke(null, new object[] { original, copy, ordinary }); }
                catch (System.Reflection.TargetInvocationException e) when (e.InnerException is InvalidOperationException &&
                    e.InnerException.Message.Contains("GPU samples differ")) { return; }
                throw new InvalidOperationException("Accepted a damaged mip");
            });
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            string json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        // Opt-in integration tests: requires the exact upstream shader packages in TESTING.md.
        public static string RunBuildReuse(string output)
        {
            results = new Results();
            Run("One clip and two animator roots end at different targets", RelativeAnimationIndex);
            Run("Source clip edits are observed in the next build", FreshAnimationIndex);
            Run("Repeated slots keep indexed property block checks", RepeatedMaterialSlot);
            Run("One schema scan for twelve materials with mixed overrides", () => SamplingSchemaReuse(false));
            Run("Copied shader resolves once with reversed material order", () => SamplingSchemaReuse(true));
            Run("Shared BC7 quality checks do not leak across builds or sampling groups", SharedBc7Quality);
            Run("A shared animated user protects the entire material", SharedAnimatedUser);
            Run("The mesh route still rejects a shared material on separate meshes", SeparateMeshes);
            Run("A pathless shader does not block other materials", PathlessShader);
            Run("Material swap blocks mesh UV but allows shader compensation", ProfileMaterialSwap);
            Run("Unrelated object and particles do not block a profile", ProfileUnrelated);
            Run("Color-only property animation still allows compensation", ProfileColorAnimation);
            Run("Copied shader identity still resolves its profile", ProfileCopiedShader);
            Run("Global blocks preserve color-only controls", () => ProfileBlocks("color"));
            Run("Indexed ST override remains unmodified", () => ProfileBlocks("indexed-uv"));
            Run("A local exclusion protects all shared users", () => ProfilePreserve("sharing-excluded"));
            Run("Unknown drivers in conservative mode retain sampled materials", () =>
            {
                var f = ProfileFixture("lilToon", "_MainTex");
                f.Item1.AddComponent<Animation>();
                Check(Process(f.Item1).TransformedUvMaterials == 0, "Legacy driver should block UV sampling");
            });
            Run("Material animations on unlit meshes prevent UV rewrites", () =>
            {
                var f = UvFixture();
                var clip = Track(new AnimationClip());
                var swap = EditorCurveBinding.PPtrCurve("Body", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]");
                AnimationUtility.SetObjectReferenceCurve(clip, swap, new[] { new ObjectReferenceKeyframe { value = f.Item3 } });
                Controller(f.Item1, clip);
                Check(Process(f.Item1).TransformedUvMeshes == 0, "Unlit UVs changed despite a material swap");
            });
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(output, JsonUtility.ToJson(results, true));
            return JsonUtility.ToJson(results, true);
        }

        private static void RelativeAnimationIndex()
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            var clip = Track(new AnimationClip());
            var binding = EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "material._MainTex_ST.x");
            AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Linear(0, .5f, 1, 1));
            var controller = Controller(f.Item1, clip);
            var nested = new GameObject("Nested");
            nested.transform.SetParent(f.Item1.transform, false);
            nested.AddComponent<Animator>().runtimeAnimatorController = controller;
            var other = Renderer(nested, "Body", Mesh());
            other.sharedMaterial = Track(new Material(f.Item3));
            var independent = Renderer(f.Item1, "Independent", Mesh());
            independent.sharedMaterial = Track(new Material(f.Item3));
            var report = Process(f.Item1);
            Check(report.TransformedUvMaterials == 1, "Binding was lost at one root or applied at an unrelated root");
            VerifyGroupSlot(f.Item3, f.Item2.sharedMaterial, "_MainTex", false);
            VerifyGroupSlot(f.Item3, other.sharedMaterial, "_MainTex", false);
            VerifyGroupSlot(f.Item3, independent.sharedMaterial, "_MainTex", true);
            foreach (var animator in f.Item1.GetComponentsInChildren<Animator>(true))
            {
                var output = animator.runtimeAnimatorController.animationClips.Single();
                var path = AnimationUtility.GetCurveBindings(output).Single().path;
                var target = animator.transform.Find(path);
                Check(target == (animator.gameObject == nested ? other.transform : f.Item2.transform), "Remapped relative path changed");
            }
            Check(AnimationUtility.GetCurveBindings(clip).Single().path == "Body", "Source clip changed");
        }

        private static void FreshAnimationIndex()
        {
            var clip = Track(new AnimationClip());
            var st = EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "material._MainTex_ST.x");
            foreach (bool animated in new[] { false, true, false })
            {
                AnimationUtility.SetEditorCurve(clip, st, animated ? AnimationCurve.Linear(0, 0, 1, 1) : null);
                var f = ProfileFixture("lilToon", "_MainTex");
                Controller(f.Item1, clip);
                Check(Process(f.Item1).TransformedUvMaterials == (animated ? 0 : 1), "Stale animation binding after clip edit");
            }
        }

        private static void RepeatedMaterialSlot()
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            f.Item2.sharedMaterials = new[] { f.Item3, null, f.Item3 };
            var block = new MaterialPropertyBlock();
            block.SetVector("_MainTex_ST", Vector4.one);
            f.Item2.SetPropertyBlock(block, 2);
            Check(Process(f.Item1).TransformedUvMaterials == 0, "Later indexed override ignored");
            var slots = f.Item2.sharedMaterials;
            Check(slots.Length == 3 && slots[1] == null && slots[0] == slots[2], "Repeated or empty slot lost");
        }

        private static void SamplingSchemaReuse(bool copied)
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            var marker = f.Item1.GetComponent<AvatarBuildObfuscator>();
            marker.renameAssets = copied;
            var clip = Track(new AnimationClip());
            var users = new SkinnedMeshRenderer[12];
            var sources = new Material[users.Length];
            var transformed = new bool[users.Length];
            for (int i = 0; i < users.Length; i++)
            {
                int mode = (copied ? users.Length - 1 - i : i) % 4;
                var renderer = users[i] = i == 0 ? f.Item2 : Renderer(f.Item1, "Part" + i, Mesh());
                var material = sources[i] = Track(new Material(f.Item3));
                material.SetTextureOffset("_MainTex", new Vector2(.03f * i, .27f));
                material.SetTexture("_EmissionMap", mode == 1 || mode == 2 ? f.Item4 : null);
                renderer.sharedMaterial = material;

                // Exact same property can be safe on one material and unsafe on another.
                // Probe both animation and block branches, plus an indexed texture uniform.
                var block = new MaterialPropertyBlock();
                if (mode == 3)
                {
                    block.SetVector("_MainTex_TexelSize", Vector4.one);
                    renderer.SetPropertyBlock(block, 0);
                }
                else
                {
                    if (mode == 2) block.SetColor("_Color", Color.white);
                    else block.SetFloat("_UseEmission", 1);
                    renderer.SetPropertyBlock(block);
                }
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(renderer.name,
                    typeof(SkinnedMeshRenderer), "material._UseEmission"), AnimationCurve.Linear(0, 0, 1, 1));
                transformed[i] = mode == 0;
            }
            Controller(f.Item1, clip);
            var processor = new GuardProcessor(f.Item1, new GuardSettings(marker), value => Track(value));
            var report = processor.Run();
            Check(report.TransformedUvMaterials == transformed.Count(t => t), "A sampling decision leaked across materials");
            for (int i = 0; i < users.Length; i++)
            {
                Check((users[i].sharedMaterial.shader != sources[i].shader) == copied, "Unexpected shader identity");
                VerifyGroupSlot(sources[i], users[i].sharedMaterial, "_MainTex", transformed[i]);
            }
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            foreach (string field in new[] { "samplingPackageQueries", "samplingBlockScans", "samplingAnimationQueries" })
            {
                int count = (int)typeof(GuardProcessor).GetField(field, flags).GetValue(processor);
                Check(count == 1, field + " expected once per shader, observed " + count);
            }
            Check(typeof(GuardProcessor).GetField("sampling", flags).GetValue(processor) == null, "Shader index escaped its UV stage");
        }

        private static void SharedAnimatedUser()
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            var other = Renderer(f.Item1, "Other", Mesh());
            other.sharedMaterial = f.Item3;
            other.gameObject.SetActive(false);
            var clip = Track(new AnimationClip());
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Other", typeof(SkinnedMeshRenderer),
                "material._MainTex_ST.x"), AnimationCurve.Constant(0, 1, 1));
            Controller(f.Item1, clip);
            Check(Process(f.Item1).TransformedUvMaterials == 0, "Animated inactive user ignored");
            VerifyGroupSlot(f.Item3, other.sharedMaterial, "_MainTex", false);
        }

        private static void SeparateMeshes()
        {
            var f = UvFixture();
            var other = Renderer(f.Item1, "Other", Track(Object.Instantiate(f.Item2.sharedMesh)));
            other.sharedMaterial = f.Item3;
            Check(Process(f.Item1).TransformedUvMeshes == 0, "Cross-mesh material changed");
            VerifyGroupSlot(f.Item3, other.sharedMaterial, "_MainTex", false);
        }

        public static string RunSamplingGroups(string output)
        {
            results = new Results();
            foreach (string sample in new[] { "layer", "compressed", "compressed-layer", "masked", "solid", "symmetric" })
                Run("Repeat layouts over fixed seeds " + sample, () => ShiftRepeat(sample));
            foreach (string layer in new[] { "2nd", "3rd" })
            {
                string n = layer;
                Run("lilToon independent " + n + " layer with active emission mask", () => LayerGroup(n, "independent"));
                Run("lilToon " + n + " decal retained", () => LayerGroup(n, "decal"));
                Run("lilToon " + n + " non-default projection retained", () => LayerGroup(n, "projection"));
                Run("lilToon " + n + " animated ST retained", () => LayerGroup(n, "animated"));
                Run("lilToon " + n + " animated blend and alpha retain sampling", () => LayerGroup(n, "blend"));
                Run("lilToon " + n + " unsupported wrap preserves primary", () => LayerGroup(n, "wrap"));
            }
            foreach (string mode in new[] { "separate", "pan", "locked", "shared", "stochastic", "block",
                "lighting-block", "point-sampler", "mirror-sampler", "missing-sampler" })
            {
                string captured = mode;
                Run("Poiyomi grouped samplers " + mode, () => DetailGroup(captured));
            }
            foreach (string layer in new[] { "", "2nd" })
                Run("lilToon visible emission map and mask " + (layer == "" ? "1st" : layer), () => EmissionGroup(true, layer, "visible"));
            foreach (string layer in new[] { "", "1", "2", "3" })
            {
                Run("Poiyomi visible emission map and mask " + (layer == "" ? "0" : layer), () => EmissionGroup(false, layer, "visible"));
                Run("Poiyomi animated emission strength and light clamps " + (layer == "" ? "0" : layer),
                    () => EmissionGroup(false, layer, "brightness"));
            }
            foreach (string mode in new[] { "map-pan", "mask-pan", "projection", "animated", "block", "mirror-once", "excluded" })
            {
                Run("lilToon emission " + mode, () => EmissionGroup(true, "2nd", mode));
                Run("Poiyomi emission " + mode, () => EmissionGroup(false, "3", mode));
            }
            Run("Poiyomi Center Out retains the map and rotates its mask", () => EmissionGroup(false, "1", "center"));
            Run("Locked Poiyomi retains both emission slots", () => EmissionGroup(false, "", "locked"));
            Run("lilToon animated emission projection retains both slots", () => EmissionGroup(true, "", "animated-uv"));
            Run("lilToon and Poiyomi share one rotated mask within scope", SharedEmissionMask);
            Run("Swap adds an animated UV consumer", () => EmissionGroup(true, "", "swap-st"));
            Run("Swap adds an indexed block consumer", () => EmissionGroup(false, "", "swap-block"));
            foreach (string property in new[] { "_GL_LevelMin.x", "_GL_LevelMinExtra", "_MainTex_ST.x", "_Main2ndTex_UVMode",
                "_Main3rdTexAngle", "_MainTex_TexelSize.x" })
                Run("lilToon mixed lighting still retains " + property, () => UnsafeLightCurve("lilToon", property));
            foreach (string property in new[] { "_LightingCap.x", "_EmissionStrength4", "_EmissionMaskUV", "_ShaderOptimizerEnabled",
                "_MainTex_ST.y", "_MainPixelMode", "_DetailTexPan.x" })
                Run("Poiyomi mixed lighting still retains " + property, () => UnsafeLightCurve(".poiyomi/Poiyomi Toon", property));
            Run("An object reference cannot pass as a scalar curve", () => UnsafeLightCurve("lilToon", "_GL_LevelMax", true));
            Run("lilToon standard layer sampling", () => ProfileRendering("lilToon", "_MainTex"));
            Run("Poiyomi standard sampling", () => ProfileRendering(".poiyomi/Poiyomi Toon", "_MainTex"));
            Run("lilToon unsupported compressed mip layout", ProfileCompressedLayout);
            Run("lilToon emission mask aliasing retained main stays untouched", () => ProfilePreserve("emission-mask"));
            Run("Excluded shared material", () => ProfilePreserve("sharing-excluded"));
            Run("Locked Poiyomi", () => PoiyomiPreserved("_ShaderOptimizerEnabled"));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(output, JsonUtility.ToJson(results, true));
            return JsonUtility.ToJson(results, true);
        }

        private static void VerifyGroupSlot(Material original, Material copy, string property, bool rotated)
        {
            var from = (Texture2D)original.GetTexture(property);
            var to = (Texture2D)copy.GetTexture(property);
            var scale = original.GetTextureScale(property);
            var offset = original.GetTextureOffset(property);
            Check(to != null && from.mipmapCount == to.mipmapCount && to.format == from.format, property + " missing or changed format");
            Check(copy.GetTextureScale(property) == (rotated ? -scale : scale) &&
                copy.GetTextureOffset(property) == (rotated ? Vector2.one - offset : offset), property + " unexpected ST");
            for (int mip = 0; mip < from.mipmapCount; mip++)
            {
                var pixels = from.GetPixels32(mip);
                if (rotated) Array.Reverse(pixels);
                Check(pixels.SequenceEqual(to.GetPixels32(mip)), property + " pixel mismatch at mip " + mip);
            }
        }

        private static AnimationClip SamplingCurves(GameObject root, params string[] properties)
        {
            var clip = Track(new AnimationClip());
            foreach (string property in properties)
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer),
                    "material." + property), AnimationCurve.Linear(0, 0, 1, 1));
            Controller(root, clip);
            return clip;
        }

        private static void UnsafeLightCurve(string shader, string property, bool reference = false)
        {
            var f = ProfileFixture(shader, "_MainTex");
            var clip = SamplingCurves(f.Item1, "_GL_LevelMin", "_LightingCap", "_LightMinLimit");
            if (reference)
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Body", typeof(SkinnedMeshRenderer),
                    "material." + property), new[] { new ObjectReferenceKeyframe { value = f.Item4 } });
            else
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer),
                    "material." + property), AnimationCurve.Linear(0, 0, 1, 1));
            var report = Process(f.Item1);
            Check(report.TransformedUvMaterials == 0 && report.TransformedUvTextures == 0,
                "A lighting curve hid an unsafe binding: " + property);
            VerifyGroupSlot(f.Item3, f.Item2.sharedMaterial, "_MainTex", false);
        }

        private static void LayerGroup(string layer, string mode)
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            var m = f.Item3;
            string tex = "_Main" + layer + "Tex";
            var overlay = Track(Object.Instantiate(f.Item4));
            m.SetFloat("_UseMain" + layer + "Tex", 1);
            m.SetTexture(tex, overlay);
            m.SetTextureScale(tex, new Vector2(.75f, -.87f));
            m.SetTextureOffset(tex, new Vector2(.34f, .11f));
            if (mode != "wrap") m.SetTexture("_EmissionBlendMask", f.Item4);
            if (mode == "projection") m.SetFloat(tex + "_UVMode", 4);
            if (mode == "decal") m.SetFloat(tex + "IsDecal", 1);
            if (mode == "wrap") overlay.wrapMode = TextureWrapMode.MirrorOnce;
            if (mode == "animated") SamplingCurves(f.Item1, "_GL_LevelMin", tex + "_ST.x");
            if (mode == "blend")
            {
                SamplingCurves(f.Item1, "_GL_LevelMin", "_LightingMinLightBrightness", tex + "BlendMode", tex + "AlphaMode");
                m.SetFloat(tex + "BlendMode", 1);
                m.SetFloat(tex + "AlphaMode", 1);
            }
            string source = EditorJsonUtility.ToJson(m);
            var before = UvPixels(f.Item1);
            bool change = mode == "independent" || mode == "blend";
            if (change)
            {
                m.SetTexture(tex, Texture2D.blackTexture);
                var muted = UvPixels(f.Item1);
                m.SetTexture(tex, overlay);
                Check(PixelDifference(before, muted) > 10, "Layer missing from shader output");
            }
            var report = Process(f.Item1);
            var copy = f.Item2.sharedMaterial;
            Check(copy != m && source == EditorJsonUtility.ToJson(m), "Source material changed");
            VerifyGroupSlot(m, copy, tex, change);
            VerifyGroupSlot(m, copy, "_MainTex", mode == "wrap");
            Check(report.TransformedUvMaterials == (change || mode == "wrap" ? 1 : 0), "Material count wrong");
            Check(PixelDifference(before, UvPixels(f.Item1)) <= 3, "lilToon render changed");
        }

        private static void DetailGroup(string mode)
        {
            var f = ProfileFixture(".poiyomi/Poiyomi Toon", "_MainTex");
            var m = f.Item3;
            var detail = Track(Object.Instantiate(f.Item4));
            m.SetTexture("_DetailTex", detail);
            m.SetTexture("_DetailMask", detail);
            m.SetTexture("_AlphaMask", detail);
            m.SetTextureScale("_DetailTex", new Vector2(.75f, -.87f));
            m.SetTextureOffset("_DetailTex", new Vector2(.34f, .11f));
            m.SetFloat("_DetailEnabled", 1);
            m.EnableKeyword("FINALPASS");
            bool sharedSampler = mode.EndsWith("-sampler", StringComparison.Ordinal);
            if (mode != "shared" && !sharedSampler) m.SetFloat("_MainTexStochastic", 1);
            if (mode == "point-sampler") f.Item4.filterMode = FilterMode.Point;
            if (mode == "mirror-sampler") f.Item4.wrapModeU = TextureWrapMode.MirrorOnce;
            if (mode == "missing-sampler") m.SetTexture("_MainTex", null);
            if (mode == "pan") m.SetVector("_DetailTexPan", Vector4.one);
            if (mode == "locked") m.SetFloat("_ShaderOptimizerEnabled", 1);
            if (mode == "stochastic") m.SetFloat("_DetailTexStochastic", 1);
            if (mode == "block")
            {
                var block = new MaterialPropertyBlock();
                block.SetVector("_DetailTex_ST", Vector4.one);
                f.Item2.SetPropertyBlock(block);
            }
            if (mode == "lighting-block")
            {
                var block = new MaterialPropertyBlock();
                block.SetFloat("_LightingMinLightBrightness", .375f);
                block.SetFloat("_LightingCapEnabled", 1);
                block.SetFloat("_LightingCap", .875f);
                f.Item2.SetPropertyBlock(block, 0);
            }
            var before = UvPixels(f.Item1);
            if (mode == "shared")
            {
                m.SetTexture("_DetailTex", Texture2D.blackTexture);
                var muted = UvPixels(f.Item1);
                m.SetTexture("_DetailTex", detail);
                Check(PixelDifference(before, muted) > 10, "Detail not visible in render");
            }
            string source = EditorJsonUtility.ToJson(m);
            var report = Process(f.Item1);
            var copy = f.Item2.sharedMaterial;
            bool blocked = mode == "locked" || mode == "block" || sharedSampler;
            bool changed = !blocked && mode != "pan" && mode != "stochastic";
            Check(source == EditorJsonUtility.ToJson(m), "Source material changed");
            if (mode == "missing-sampler") Check(copy.GetTexture("_MainTex") == null, "Missing main texture replaced");
            else VerifyGroupSlot(m, copy, "_MainTex", mode == "shared");
            VerifyGroupSlot(m, copy, "_DetailTex", changed);
            VerifyGroupSlot(m, copy, "_AlphaMask", !blocked);
            VerifyGroupSlot(m, copy, "_DetailMask", !blocked);
            Check(copy.GetTexture("_AlphaMask") == copy.GetTexture("_DetailMask"), "Shared masks changed");
            Check(report.TransformedUvTextures == (blocked ? 0 : mode == "shared" ? 2 : 1), "Duplicate rotated texture");
            if (mode == "lighting-block")
            {
                var block = new MaterialPropertyBlock();
                f.Item2.GetPropertyBlock(block, 0);
                Check(block.GetFloat("_LightingMinLightBrightness") == .375f && block.GetFloat("_LightingCap") == .875f &&
                    block.GetFloat("_LightingCapEnabled") == 1, "Lighting block changed");
            }
            Check(PixelDifference(before, UvPixels(f.Item1)) <= 3, "Poiyomi render changed");
        }

        private static void EmissionGroup(bool lil, string layer, string mode)
        {
            var f = ProfileFixture(lil ? "lilToon" : ".poiyomi/Poiyomi Toon", "_MainTex");
            var m = f.Item3;
            string map = lil ? "_Emission" + layer + "Map" : "_EmissionMap" + layer;
            string mask = lil ? "_Emission" + layer + "BlendMask" : "_EmissionMask" + layer;
            m.SetColor("_Color", new Color(.06f, .06f, .06f, 1));
            m.SetFloat("_Cull", 0);
            if (lil)
            {
                m.SetFloat("_UseEmission", 0);
                m.SetFloat("_UseEmission" + layer, 1);
                m.SetColor("_Emission" + layer + "Color", Color.white);
            }
            else
            {
                m.SetFloat("_MainTexStochastic", 1);
                m.SetFloat("_EnableEmission" + layer, 1);
                m.SetFloat("_EmissionStrength" + layer, 1);
                m.EnableKeyword(layer == "" ? "_EMISSION" : "POI_EMISSION_" + layer);
            }
            var image = Track(new Texture2D(8, 8, TextureFormat.RGBA32, true, true));
            image.SetPixels32(Enumerable.Range(0, 64).Select(i =>
                new Color32((byte)(50 + i * 3), (byte)(245 - i * 2), (byte)(30 + i % 8 * 30), 255)).ToArray());
            image.Apply();
            m.SetTexture(map, image); m.SetTexture(mask, image);
            m.SetTextureScale(map, new Vector2(.78f, -.93f)); m.SetTextureOffset(map, new Vector2(.21f, .14f));
            m.SetTextureScale(mask, new Vector2(-.66f, 1.19f)); m.SetTextureOffset(mask, new Vector2(.37f, -.23f));
            if (mode == "map-pan" || mode == "mask-pan")
                m.SetVector((mode == "map-pan" ? map : mask) + (lil ? "_ScrollRotate" : "Pan"), new Vector4(.000005f, 0, 0, 0));
            if (mode == "projection") m.SetFloat(map + (lil ? "_UVMode" : "UV"), 1);
            if (mode == "center") m.SetFloat("_EmissionCenterOutEnabled" + layer, 1);
            if (mode == "locked") m.SetFloat("_ShaderOptimizerEnabled", 1);
            if (mode == "mirror-once") f.Item4.wrapModeV = TextureWrapMode.MirrorOnce;
            if (mode == "animated" || mode == "animated-uv")
                SamplingCurves(f.Item1, "_GL_LevelMin", mode == "animated" ? mask + "_ST.x" : map + "_UVMode");
            if (mode == "brightness" || mode == "locked")
                SamplingCurves(f.Item1, "_GL_LevelMin", "_LightMaxLimit", "_LightingMinLightBrightness",
                    "_LightingCapEnabled", "_LightingCap", "_EmissionStrength" + layer);
            if (mode == "block")
            {
                var block = new MaterialPropertyBlock();
                block.SetVector(map + "_ST", Vector4.one);
                f.Item2.SetPropertyBlock(block, 0);
            }
            if (mode == "excluded")
            {
                var other = Renderer(f.Item1, "Excluded", Mesh());
                other.sharedMaterial = m;
                f.Item1.GetComponent<AvatarBuildObfuscator>().excludeUvRenderers = new Renderer[] { other };
            }
            bool swap = mode == "swap-st" || mode == "swap-block";
            if (swap)
            {
                var extra = Renderer(f.Item1, "Receiver", Mesh());
                extra.sharedMaterial = Track(new Material(Shader.Find("Unlit/Texture")));
                var clip = Track(new AnimationClip());
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Receiver", typeof(SkinnedMeshRenderer),
                    "m_Materials.Array.data[0]"), new[] { new ObjectReferenceKeyframe { time = 0, value = m } });
                if (mode == "swap-st")
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Receiver", typeof(SkinnedMeshRenderer),
                        "material." + map + "_ST.x"), AnimationCurve.Constant(0, 1, .78f));
                else
                {
                    var values = new MaterialPropertyBlock();
                    values.SetVector(map + "_ST", Vector4.one);
                    extra.SetPropertyBlock(values, 0);
                }
                Controller(f.Item1, clip);
            }
            Color32[] before = null, dimmed = null;
            if (mode == "brightness")
            {
                m.SetFloat("_EmissionStrength" + layer, .25f);
                dimmed = UvPixels(f.Item1);
                m.SetFloat("_EmissionStrength" + layer, 1);
            }
            if (mode == "visible" || mode == "brightness")
            {
                before = UvPixels(f.Item1);
                foreach (string slot in new[] { map, mask })
                {
                    m.SetTexture(slot, Texture2D.blackTexture);
                    var muted = UvPixels(f.Item1);
                    m.SetTexture(slot, image);
                    Check(PixelDifference(before, muted) > 10, slot + " did not affect rendered pixels");
                }
            }
            string source = EditorJsonUtility.ToJson(m);
            var pixels = image.GetRawTextureData<byte>().ToArray();
            var uv = f.Item2.sharedMesh.uv;
            var report = Process(f.Item1);
            var copy = f.Item2.sharedMaterial;
            if (swap)
            {
                var clip = f.Item1.GetComponent<Animator>().runtimeAnimatorController.animationClips.Single();
                var binding = AnimationUtility.GetObjectReferenceCurveBindings(clip).Single();
                Check(AnimationUtility.GetObjectReferenceCurve(clip, binding).Single().value == copy, "Lost swapped material identity");
            }
            bool blocked = swap || mode == "animated" || mode == "animated-uv" || mode == "block" || mode == "locked" || mode == "excluded";
            bool rotateMap = !blocked && mode != "map-pan" && mode != "projection" && mode != "center" && (lil || mode != "mirror-once");
            bool rotateMask = !blocked && mode != "mask-pan" && mode != "mirror-once";
            VerifyGroupSlot(m, copy, "_MainTex", false);
            VerifyGroupSlot(m, copy, map, rotateMap);
            VerifyGroupSlot(m, copy, mask, rotateMask);
            Check(report.TransformedUvTextures == (rotateMap || rotateMask ? 1 : 0) &&
                report.ReusedUvTextures == (rotateMap && rotateMask ? 1 : 0) &&
                (copy.GetTexture(map) == copy.GetTexture(mask)) == (rotateMap == rotateMask), "Incorrect emission texture reuse");
            Check(source == EditorJsonUtility.ToJson(m) && pixels.SequenceEqual(image.GetRawTextureData<byte>().ToArray()) &&
                uv.SequenceEqual(f.Item2.sharedMesh.uv), "Source or mesh UV changed");
            if (before != null) Check(PixelDifference(before, UvPixels(f.Item1)) <= 3, "Emission sampling changed");
            if (dimmed != null)
            {
                Check(PixelDifference(dimmed, before) > 10, "Emission strength did not affect the rendered output");
                copy.SetFloat("_EmissionStrength" + layer, .25f);
                Check(PixelDifference(dimmed, UvPixels(f.Item1)) <= 3, "Dimmed emission sampling changed");
            }
        }

        private static void SharedEmissionMask()
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            var mask = Track(Object.Instantiate(f.Item4));
            f.Item3.SetTexture("_EmissionBlendMask", mask);
            f.Item3.SetFloat("_UseEmission2nd", 1);
            f.Item3.SetTexture("_Emission2ndBlendMask", mask);
            f.Item3.SetTextureOffset("_Emission2ndBlendMask", new Vector2(.13f, -.2f));
            var poi = Track(new Material(Shader.Find(".poiyomi/Poiyomi Toon")));
            poi.SetTexture("_MainTex", f.Item4);
            poi.SetFloat("_MainTexStochastic", 1);
            poi.SetFloat("_EnableEmission", 1);
            poi.EnableKeyword("_EMISSION");
            poi.SetTexture("_EmissionMask", mask);
            poi.SetTextureScale("_EmissionMask", new Vector2(-.25f, 2));
            poi.SetTexture("_AlphaMask", mask);
            var selected = Renderer(f.Item1, "Selected", Mesh());
            selected.sharedMaterial = poi;
            var outside = Renderer(f.Item1, "Outside", Mesh());
            outside.sharedMaterial = Track(new Material(poi));
            var component = f.Item1.GetComponent<AvatarBuildObfuscator>();
            component.limitTextureProtection = true;
            component.textureProtectionMaterials = new[] { f.Item3, poi };
            var report = Process(f.Item1);
            var lil = f.Item2.sharedMaterial;
            var rotated = lil.GetTexture("_EmissionBlendMask");
            VerifyGroupSlot(f.Item3, lil, "_EmissionBlendMask", true);
            VerifyGroupSlot(f.Item3, lil, "_Emission2ndBlendMask", true);
            VerifyGroupSlot(poi, selected.sharedMaterial, "_EmissionMask", true);
            VerifyGroupSlot(poi, selected.sharedMaterial, "_AlphaMask", true);
            VerifyGroupSlot(poi, outside.sharedMaterial, "_EmissionMask", false);
            Check(rotated != mask && rotated == lil.GetTexture("_Emission2ndBlendMask") &&
                rotated == selected.sharedMaterial.GetTexture("_EmissionMask") && rotated == selected.sharedMaterial.GetTexture("_AlphaMask") &&
                outside.sharedMaterial.GetTexture("_EmissionMask") == mask, "Shared output escaped its scope");
            Check(report.TransformedUvMaterials == 2 && report.TransformedUvTextures == 1 && report.ReusedUvTextures == 3 &&
                report.UvTextureBytes == mask.GetRawTextureData<byte>().Length, "Shared mask billed more than once");
        }

        public static string RunShaders(string output)
        {
            results = new Results();
            foreach (string scenario in new[] { "uv0", "uv1", "animated", "override" })
                Run("Outline vertex maps " + scenario, () => OutlineMapCase(scenario));
            foreach (string name in new[] { "lilToon", "Hidden/lilToonOutline", "Hidden/lilToonCutout", "Hidden/lilToonTransparent",
                "Hidden/lilToonCutoutOutline", "Hidden/lilToonTransparentOutline" })
            {
                string shader = name;
                Run("lilToon sampling, masks and source isolation: " + name, () => ProfileRendering(shader, "_MainTex"));
            }
            Run("Poiyomi independent main sampling", () => ProfileRendering(".poiyomi/Poiyomi Toon", "_MainTex"));
            Run("NonToon default single texture preserves rendered sampling", () => NonToonSimpleRendering(false));
            Run("NonToon compressed base texture preserves rendered sampling", () => NonToonSimpleRendering(true));
            Run("NonToon non-default texture remains unchanged", NonToonPreserved);
            Run("UnlitWF independent second layer", () => ProfileRendering("UnlitWF/WF_UnToon_Opaque", "_TX2_MainTex"));
            Run("Mixed light-limit curves respect each shader and lock state", MixedLightingSlots);
            Run("Retain very slow texture scrolling", () => ProfilePreserve("slow"));
            Run("lilToon unreadable compressed material renders identically", () => ProfileRendering("lilToon", "_MainTex", true));
            Run("Poiyomi unreadable compressed material renders identically", () => ProfileRendering(".poiyomi/Poiyomi Toon", "_MainTex", true));
            Run("Poiyomi locked material retains texture coordinates", () => PoiyomiPreserved("_ShaderOptimizerEnabled"));
            Run("Poiyomi stochastic sampling retains texture coordinates", () => PoiyomiPreserved("_MainTexStochastic"));
            foreach (var format in new[] { TextureFormat.RGBA32, TextureFormat.ARGB32, TextureFormat.BGRA32, TextureFormat.RGB24,
                TextureFormat.DXT1, TextureFormat.DXT5, TextureFormat.BC4, TextureFormat.BC5, TextureFormat.BC7 })
                foreach (bool linear in new[] { false, true })
                {
                    var captured = format; bool space = linear;
                    Run("Unreadable rotation preserves format/mips or safely retains BC7: " + format + " linear=" + linear, () => ProfileMips(captured, space));
                }
            foreach (string reason in new[] { "excluded", "property-block", "animated", "sharing-excluded", "mirror-once", "scroll", "parallax", "emission-mask" })
            {
                string captured = reason;
                Run("lilToon preserves unsafe contract: " + reason, () => ProfilePreserve(captured));
            }
            Run("Unrelated particles and material animation do not block a safe material", ProfileUnrelated);
            Run("Copied shader resolves back to original profile", ProfileCopiedShader);
            Run("BRP-inactive lilToon aliases normalize to main without changing rendering", ProfileAliases);
            Run("Color-only material animation retains UV compensation", ProfileColorAnimation);
            Run("Material-slot swaps retain both rendered material contracts", ProfileMaterialSwap);
            Run("Absent stock-lilToon deformation uniforms do not block sampling", ProfileAbsentUniforms);
            Run("Color-only property blocks retain pixels and original block", () => ProfileBlocks("color"));
            Run("Unrelated editor property blocks do not prevent conversion", () => ProfileBlocks("unrelated"));
            Run("Indexed texture-coordinate property blocks preserve sampling", () => ProfileBlocks("indexed-uv"));
            Run("Animated lilToon light clamps retain sampled appearance", ProfileLightAnimation);
            Run("lilToon shadow LUT keeps its lookup pixels", ProfileShadowLut);
            Run("Animated lilToon scalar features retain sampled appearance", ProfileScalarAnimation);
            foreach (string property in new[] { "_UseGlitter", "_UseParallax", "_ShadowColorType", "_UseEmission" })
            {
                string captured = property;
                Run("Sampling-changing scalar curve is retained: " + property, () => ProfileUnsafeScalar(captured));
            }
            Run("Scalar lighting property block remains intact", () => ProfileBlocks("scalar"));
            Run("Owned streaming build copy decodes without source importer changes", () => ProfileStreaming(true));
            Run("Unowned streaming texture is retained without residency changes", () => ProfileStreaming(false));
            foreach (bool profile in new[] { false, true })
                foreach (bool mips in new[] { false, true })
                {
                    bool adapter = profile, chain = mips;
                    Run("Generated streaming/priority: profile=" + profile + " mips=" + mips, () => RotationStreaming(adapter, chain));
                }
            Run("Incompatible compressed mip blocks retain the complete material", ProfileCompressedLayout);
            Run("Texture storage guard rejects expansion or changed dimensions", ProfileStorageGuard);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(output, JsonUtility.ToJson(results, true));
            return JsonUtility.ToJson(results, true);
        }

        private static Tuple<GameObject, SkinnedMeshRenderer, Material, Texture2D> ProfileFixture(string shaderName, string property)
        {
            var fixture = UvFixture(); var marker = fixture.Item1.GetComponent<AvatarBuildObfuscator>();
            marker.renameAssets = false;
            var shader = Shader.Find(shaderName);
            Check(shader != null && shader.isSupported && !ShaderUtil.ShaderHasError(shader), "Required shader missing or unsupported: " + shaderName);
            var material = Track(new Material(shader)); fixture.Item2.sharedMaterial = material;
            material.SetTexture(property, fixture.Item4);
            material.SetTextureScale(property, new Vector2(1.25f, -.75f)); material.SetTextureOffset(property, new Vector2(.13f, .27f));
            if (shaderName.Contains("lilToon"))
            {
                material.SetFloat("_Cull", 0); material.SetFloat("_AsUnlit", .5f);
                foreach (string slot in new[] { "_MainColorAdjustMask", "_ShadowStrengthMask", "_ShadowBlurMask", "_ShadowColorTex", "_RimColorTex",
                    "_Main2ndBlendMask", "_Bump2ndScaleMask", "_AlphaMask", "_MatCapBlendMask" })
                {
                    material.SetTexture(slot, fixture.Item4);
                    material.SetTextureScale(slot, new Vector2(.8f, 1.3f)); material.SetTextureOffset(slot, new Vector2(.2f, -.4f));
                }
                material.SetFloat("_UseShadow", 1); material.SetFloat("_UseRim", 1); material.SetFloat("_UseEmission", 1);
                material.SetFloat("_AlphaMaskMode", 1); material.SetFloat("_Cutoff", .01f);
                var normal = Track(new Texture2D(8, 8, TextureFormat.RGBA32, true, true));
                normal.SetPixels32(Enumerable.Range(0, 64).Select(i => new Color32((byte)(118 + i % 20), (byte)(118 + i / 4), 255, 255)).ToArray());
                normal.Apply(); material.SetTexture("_BumpMap", normal); material.SetFloat("_UseBumpMap", 1);
                material.SetTextureScale("_BumpMap", new Vector2(.6f, 1.7f)); material.SetTextureOffset("_BumpMap", new Vector2(.2f, -.1f));
                material.SetColor("_EmissionColor", new Color(.12f, .15f, .08f, 1));
                material.SetFloat("_UseMatCap", 1); material.SetFloat("_MatCapBlend", .2f);
                material.SetTexture("_OutlineTex", fixture.Item4); material.SetFloat("_OutlineWidth", .01f);
                material.SetTexture("_BaseMap", fixture.Item4); material.SetTexture("_BaseColorMap", fixture.Item4);
            }
            if (shaderName.StartsWith("UnlitWF/")) { material.SetFloat("_TX2_Enable", 1); material.EnableKeyword("_TX2_ENABLE"); material.SetFloat("_CullMode", 0); }
            return Tuple.Create(fixture.Item1, fixture.Item2, material, fixture.Item4);
        }

        private static void OutlineMapCase(string scenario)
        {
            var f = UvFixture();
            f.Item1.GetComponent<AvatarBuildObfuscator>().renameAssets = false;
            var m = Track(new Material(Shader.Find("Hidden/lilToonOutline")));
            var width = Track(UnityEngine.Object.Instantiate(f.Item4));
            var vector = Track(UnityEngine.Object.Instantiate(f.Item4));
            f.Item2.sharedMaterial = m;
            m.mainTexture = f.Item4;
            m.SetTexture("_OutlineWidthMask", width);
            m.SetTexture("_OutlineVectorTex", vector);
            m.SetFloat("_OutlineVectorUVMode", scenario == "uv1" ? 1 : 0);
            if (scenario == "animated")
            {
                var clip = Track(new AnimationClip());
                AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "material._OutlineVectorUVMode"),
                    AnimationCurve.Linear(0, 0, 1, 1));
                Controller(f.Item1, clip);
            }
            if (scenario == "override")
            {
                var block = new MaterialPropertyBlock();
                block.SetFloat("_OutlineVectorUVMode", 2);
                f.Item2.SetPropertyBlock(block);
            }
            var original = EditorJsonUtility.ToJson(m);
            var result = Process(f.Item1);
            var copy = f.Item2.sharedMaterial;
            Check(original == EditorJsonUtility.ToJson(m), "Mutated outline source");
            if (scenario == "animated" || scenario == "override")
            {
                Check(result.TransformedUvTextures == 0 && copy.mainTexture == f.Item4, "Dynamic UV selection was ignored");
                return;
            }
            Check(result.TransformedUvTextures == (scenario == "uv1" ? 2 : 3), "Wrong outline map count");
            var moved = (Texture2D)copy.GetTexture("_OutlineWidthMask");
            var mappedVector = (Texture2D)copy.GetTexture("_OutlineVectorTex");
            Check(moved != width && (mappedVector == vector) == (scenario == "uv1"), "Wrong UV channel");
            for (int mip = 0; mip < width.mipmapCount; mip++)
            {
                Check(moved.GetPixels32(mip).Reverse().SequenceEqual(width.GetPixels32(mip)), "Wrong outline width");
                if (scenario == "uv0") Check(mappedVector.GetPixels32(mip).Reverse().SequenceEqual(vector.GetPixels32(mip)),
                    "Wrong outline direction");
            }
        }

        private static void ProfileRendering(string shader, string property, bool compressed = false)
        {
            var fixture = ProfileFixture(shader, property); var material = fixture.Item3;
            if (compressed) { EditorUtility.CompressTexture(fixture.Item4, TextureFormat.DXT5, TextureCompressionQuality.Normal); fixture.Item4.Apply(false, true); }
            string beforeMaterial = EditorJsonUtility.ToJson(material);
            var beforeUv = fixture.Item2.sharedMesh.uv;
            var before = UvPixels(fixture.Item1);
            material.SetTexture(property, Texture2D.whiteTexture);
            var white = UvPixels(fixture.Item1);
            material.SetTexture(property, fixture.Item4);
            Check(PixelDifference(before, white) > 10, "Test did not exercise the selected texture layer");
            var report = Process(fixture.Item1);
            var after = UvPixels(fixture.Item1);
            Check(report.TransformedUvMaterials == 1 && report.TransformedUvTextures >= 1,
                "Material not transformed: " + string.Join("; ", report.Notes));
            Check(fixture.Item2.sharedMaterial.GetTexture(property) != fixture.Item4, "Original pixels remain assigned");
            Check(fixture.Item2.sharedMesh.uv.SequenceEqual(beforeUv), "Material adapter changed mesh UV");
            Check(EditorJsonUtility.ToJson(material) == beforeMaterial, "Source material changed");
            int max = PixelDifference(before, after);
            Check(max <= 3 && before.Any(c => c.r != before[0].r), "Shader render changed/blank: " + max);
        }

        private static int PixelDifference(Color32[] before, Color32[] after)
            => before.Zip(after, (a, b) => new[] { Math.Abs(a.r - b.r), Math.Abs(a.g - b.g), Math.Abs(a.b - b.b), Math.Abs(a.a - b.a) }.Max()).Max();

        private static void SharedBc7Quality()
        {
            var texture = ProfileMipInput(TextureFormat.BC7, true);
            string source = EditorJsonUtility.ToJson(texture);
            for (int pass = 0; pass < 2; pass++)
            {
                var f = ProfileFixture("lilToon", "_MainTex");
                var m = f.Item3;
                m.SetTexture("_EmissionBlendMask", f.Item4);
                m.SetFloat("_UseMain2ndTex", 1);
                m.SetTexture("_Main2ndTex", texture);
                m.SetFloat("_UseMain3rdTex", 1);
                m.SetTexture("_Main3rdTex", Track(Object.Instantiate(f.Item4)));
                var other = Renderer(f.Item1, "SharedBC7", Mesh());
                other.sharedMaterial = Track(new Material(m));
                var report = Process(f.Item1);
                var a = f.Item2.sharedMaterial;
                var b = other.sharedMaterial;
                Check(a != b && a.GetTexture("_Main2ndTex") == b.GetTexture("_Main2ndTex"), "Diverging shared BC7 results");
                // Encoders may also produce a valid rotation. Never require a quality loss.
                bool retained = report.Notes.Any(n => n.Contains("BC7逐Mip"));
                if (retained)
                    Check(report.Notes.Count(n => n.Contains("共享贴图已检查")) == 1 &&
                        report.Notes.Count(n => n.Contains("BC7逐Mip")) == 2, "Expected one new quality check per pass");
                Check(report.TransformedUvTextures == (retained ? 1 : 2), "Unexpected duplicate or skipped texture");
                Check(a.GetTextureScale("_Main2ndTex") == (retained ? Vector2.one : -Vector2.one) &&
                    b.GetTextureScale("_Main2ndTex") == a.GetTextureScale("_Main2ndTex"), "Incorrect shared BC7 compensation");
                VerifyGroupSlot(m, a, "_Main3rdTex", true);
                VerifyGroupSlot(m, b, "_Main3rdTex", true);
                Check(EditorJsonUtility.ToJson(texture) == source, "Source BC7 was modified");
            }
        }

        private static Texture2D ProfileMipInput(TextureFormat format, bool linear)
        {
            bool compressed = UnityEngine.Experimental.Rendering.GraphicsFormatUtility.IsCompressedFormat(format);
            var source = Track(new Texture2D(32, 16, compressed ? TextureFormat.RGBA32 : format, true, linear));
            for (int mip = 0; mip < source.mipmapCount; mip++)
            {
                int size = Math.Max(1, source.width >> mip) * Math.Max(1, source.height >> mip);
                int width = Math.Max(1, source.width >> mip);
                for (int i = 0; i < size; i++) source.SetPixel(i % width, i / width, new Color32((byte)(i * 17 + mip * 31),
                    (byte)(i * 11 + 37), (byte)(i * 3 + mip * 41), (byte)(100 + i % 155)), mip);
            }
            source.Apply(false, false);
            if (compressed) EditorUtility.CompressTexture(source, format, TextureCompressionQuality.Normal);
            source.Apply(false, true);
            return source;
        }

        private static void ProfileMips(TextureFormat format, bool linear)
        {
            var source = ProfileMipInput(format, linear);
            string sourceJson = EditorJsonUtility.ToJson(source);
            var expected = Enumerable.Range(0, source.mipmapCount).Select(mip => ReadProfileMip(source, mip)).ToArray();
            var root = Root(); var processor = new GuardProcessor(root, new GuardSettings(root.GetComponent<AvatarBuildObfuscator>()), x => Track(x));
            var method = typeof(GuardProcessor).GetMethod("RotateProfileTexture", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Texture2D copy;
            try { copy = Track((Texture2D)method.Invoke(processor, new object[] { source })); }
            catch (System.Reflection.TargetInvocationException e) when (format == TextureFormat.BC7 &&
                e.InnerException is InvalidOperationException && e.InnerException.Message.Contains("1/255 quality limit"))
            {
                Check(EditorJsonUtility.ToJson(source) == sourceJson, "Rejected BC7 changed source metadata");
                for (int mip = 0; mip < source.mipmapCount; mip++)
                    Check(PixelDifference(expected[mip], ReadProfileMip(source, mip)) == 0, "Rejected BC7 changed source pixels");
                return;
            }
            Check(!source.isReadable && !copy.isReadable && copy.mipmapCount == source.mipmapCount &&
                copy.format == source.format && copy.graphicsFormat == source.graphicsFormat, "Rotation changed format/mips/readability");
            Check(copy.streamingMipmaps && EditorJsonUtility.ToJson(source) == sourceJson, "Generated streaming or source isolation failed");
            for (int mip = 0; mip < source.mipmapCount; mip++)
            {
                var decoded = ReadProfileMip(copy, mip).Reverse().ToArray();
                Check(PixelDifference(expected[mip], decoded) <= 1, "GPU mip sampling differs: " + mip);
            }
        }

        private static Color32[] ReadProfileMip(Texture2D source, int mip)
        {
            bool srgb = UnityEngine.Experimental.Rendering.GraphicsFormatUtility.IsSRGBFormat(source.graphicsFormat);
            var reader = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Packages/dev.avatar-tools.build-obfuscator/Editor/TextureMip.shader"));
            int width = Math.Max(1, source.width >> mip), height = Math.Max(1, source.height >> mip);
            var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            var cpu = new Texture2D(width, height, TextureFormat.RGBA32, false, !srgb);
            var previous = RenderTexture.active; bool previousSrgb = GL.sRGBWrite;
            try
            {
                reader.SetFloat("_Mip", mip); GL.sRGBWrite = srgb; Graphics.Blit(source, rt, reader);
                RenderTexture.active = rt; cpu.ReadPixels(new Rect(0, 0, width, height), 0, 0, false); cpu.Apply(false, false);
                return cpu.GetPixels32();
            }
            finally { RenderTexture.active = previous; GL.sRGBWrite = previousSrgb; RenderTexture.ReleaseTemporary(rt); Object.DestroyImmediate(cpu); Object.DestroyImmediate(reader); }
        }

        private static void ProfilePreserve(string reason)
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            if (reason == "excluded") f.Item1.GetComponent<AvatarBuildObfuscator>().excludeUvRenderers = new Renderer[] { f.Item2 };
            if (reason == "property-block") { var block = new MaterialPropertyBlock(); block.SetFloat("_UseParallax", 1); f.Item2.SetPropertyBlock(block); }
            if (reason == "mirror-once") f.Item4.wrapMode = TextureWrapMode.MirrorOnce;
            if (reason == "slow") f.Item3.SetVector("_MainTex_ScrollRotate", new Vector4(.000005f, 0, 0, 0));
            if (reason == "scroll") f.Item3.SetVector("_MainTex_ScrollRotate", new Vector4(.1f, 0, 0, 0));
            if (reason == "parallax") f.Item3.SetFloat("_UseParallax", 1);
            if (reason == "emission-mask") f.Item3.SetTexture("_EmissionBlendMask", f.Item4);
            if (reason == "sharing-excluded")
            {
                var other = Renderer(f.Item1, "Excluded", Mesh()); other.sharedMaterial = f.Item3;
                f.Item1.GetComponent<AvatarBuildObfuscator>().excludeUvRenderers = new Renderer[] { other };
            }
            if (reason == "animated")
            {
                var clip = Track(new AnimationClip()); AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "material._MainTex_ST.x"), AnimationCurve.Linear(0, 0, 1, 1));
                Controller(f.Item1, clip);
            }
            var scale = f.Item3.GetTextureScale("_MainTex"); var offset = f.Item3.GetTextureOffset("_MainTex");
            var report = Process(f.Item1);
            Check(report.TransformedUvMaterials == 0 && f.Item2.sharedMaterial.GetTextureScale("_MainTex") == scale &&
                f.Item2.sharedMaterial.GetTextureOffset("_MainTex") == offset, "Unsafe material changed: " + reason);
        }

        private static void ProfileUnrelated()
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            var other = Renderer(f.Item1, "Other", Mesh()); other.sharedMaterial = Track(new Material(Shader.Find("Unlit/Color")));
            var particles = new GameObject("Particle"); particles.transform.SetParent(f.Item1.transform); particles.AddComponent<ParticleSystem>();
            var clip = Track(new AnimationClip()); AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("Other", typeof(SkinnedMeshRenderer), "material._Color.r"), AnimationCurve.Linear(0, 0, 1, 1));
            Controller(f.Item1, clip);
            Check(Process(f.Item1).TransformedUvMaterials == 1, "Unrelated user blocked material profile");
        }

        private static void ProfileCopiedShader()
        {
            var f = ProfileFixture("lilToon", "_MainTex"); f.Item1.GetComponent<AvatarBuildObfuscator>().renameAssets = true;
            Check(Process(f.Item1).TransformedUvMaterials == 1 && f.Item2.sharedMaterial.shader != f.Item3.shader, "Copied shader profile lost");
        }

        private static void NonToonSimpleRendering(bool compressed)
        {
            var f = UvFixture(); f.Item1.GetComponent<AvatarBuildObfuscator>().renameAssets = compressed;
            var shader = Shader.Find("NonToon"); Check(shader != null && shader.isSupported && !ShaderUtil.ShaderHasError(shader), "NonToon shader unavailable");
            var material = Track(new Material(shader)); material.SetTexture("_BaseTexture", f.Item4); f.Item2.sharedMaterial = material;
            if (compressed) { EditorUtility.CompressTexture(f.Item4, TextureFormat.DXT5, TextureCompressionQuality.Normal); f.Item4.Apply(false, true); }
            var beforeMaterial = EditorJsonUtility.ToJson(material);
            var uv = f.Item2.sharedMesh.uv; var before = UvPixels(f.Item1);
            material.SetTexture("_BaseTexture", Texture2D.whiteTexture);
            var white = UvPixels(f.Item1); material.SetTexture("_BaseTexture", f.Item4);
            Check(PixelDifference(before, white) > 10, "NonToon fixture did not sample base texture; diff=" + PixelDifference(before, white) +
                " pixels=" + before.Count(c => c.r != 0 || c.g != 0 || c.b != 0) + " shaderError=" + ShaderUtil.ShaderHasError(shader));
            var report = Process(f.Item1); var after = UvPixels(f.Item1);
            Check(report.TransformedUvMeshes == 1 && report.TransformedUvMaterials == 1 && report.TransformedUvTextures == 1,
                "NonToon default material was not converted: " + string.Join("; ", report.Notes));
            Check(f.Item2.sharedMaterial.GetTexture("_BaseTexture") != f.Item4 &&
                uv.Zip(f.Item2.sharedMesh.uv, (a, b) => Vector2.Distance(Vector2.one - a, b)).Max() < 1e-7f,
                "NonToon texture/mesh UV pair was not isolated and rotated");
            Check(EditorJsonUtility.ToJson(material) == beforeMaterial, "NonToon source material changed");
            Check(PixelDifference(before, after) <= 3 && before.Any(c => c.r != before[0].r), "NonToon render changed or blank");
        }

        private static void NonToonPreserved()
        {
            var f = UvFixture(); f.Item1.GetComponent<AvatarBuildObfuscator>().renameAssets = false;
            var shader = Shader.Find("NonToon"); Check(shader != null, "NonToon is required for this preservation test");
            f.Item3.shader = shader; f.Item3.SetTexture("_jp_lilxyzw_nontoon_details_Detail0Texture", f.Item4);
            var uv = f.Item2.sharedMesh.uv;
            var report = Process(f.Item1);
            Check(report.TransformedUvMaterials == 0 && report.TransformedUvMeshes == 0 && f.Item2.sharedMesh.uv.SequenceEqual(uv),
                "Unvalidated NonToon adapter changed sampling");
            Check(report.Notes.Any(n => n.Contains("NonToon") && n.Contains("其他契约保留")), "Missing explicit NonToon preservation reason");
        }

        private static void PoiyomiPreserved(string property)
        {
            var f = ProfileFixture(".poiyomi/Poiyomi Toon", "_MainTex"); f.Item3.SetFloat(property, 1);
            var scale = f.Item3.GetTextureScale("_MainTex"); var offset = f.Item3.GetTextureOffset("_MainTex");
            var report = Process(f.Item1);
            Check(report.TransformedUvMaterials == 0 && f.Item2.sharedMaterial.GetTextureScale("_MainTex") == scale &&
                f.Item2.sharedMaterial.GetTextureOffset("_MainTex") == offset, "Poiyomi unsafe coordinates changed");
        }

        private static void ProfileAliases()
        {
            var f = ProfileFixture("lilToon", "_MainTex"); f.Item3.SetTexture("_BaseMap", Texture2D.blackTexture);
            var before = UvPixels(f.Item1); var report = Process(f.Item1); var after = UvPixels(f.Item1);
            Check(report.TransformedUvMaterials == 1 && PixelDifference(before, after) <= 3, "Alias normalization changed BRP rendering");
            Check(f.Item2.sharedMaterial.GetTexture("_BaseMap") == f.Item2.sharedMaterial.GetTexture("_MainTex") &&
                f.Item3.GetTexture("_BaseMap") == Texture2D.blackTexture, "Main alias/source isolation lost");
        }

        private static void ProfileColorAnimation()
        {
            var f = ProfileFixture("lilToon", "_MainTex"); var clip = Track(new AnimationClip());
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "material._Color.r"),
                AnimationCurve.Linear(0, 0, 1, 1)); Controller(f.Item1, clip);
            Check(Process(f.Item1).TransformedUvMaterials == 1, "Color-only curves incorrectly block coordinate compensation");
        }

        private static void PathlessShader()
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            var marker = f.Item1.GetComponent<AvatarBuildObfuscator>();
            marker.experimentalIslandLayout = marker.bakeStaticLayers = true;
            var shader = Track(Object.Instantiate(Shader.Find("lilToon")));
            Check(string.IsNullOrEmpty(AssetDatabase.GetAssetPath(shader)), "Fixture shader must not have a path");
            var m = Track(new Material(shader));
            var t = LayerPixels(true, "second");
            m.mainTexture = t;
            m.SetFloat("_UseMain2ndTex", 1);
            m.SetTexture("_Main2ndTex", f.Item4);
            var other = Renderer(f.Item1, "Pathless", Mesh());
            other.sharedMaterial = m;
            var report = Process(f.Item1);
            Check(report.BakedLayers == 0 && f.Item2.sharedMaterial.mainTexture != f.Item4 &&
                other.sharedMaterial.mainTexture == t && other.sharedMaterial.GetTexture("_Main2ndTex") == f.Item4 &&
                m.shader == shader && f.Item3.mainTexture == f.Item4, "Pathless material was changed or blocked its neighbor");
        }

        private static void ProfileMaterialSwap()
        {
            var f = ProfileFixture("lilToon", "_MainTex"); var clip = Track(new AnimationClip());
            var other = Track(new Material(Shader.Find("Unlit/Texture"))); other.mainTexture = f.Item4;
            var binding = EditorCurveBinding.PPtrCurve("Body", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(clip, binding, new[] {
                new ObjectReferenceKeyframe { time = 0, value = f.Item3 }, new ObjectReferenceKeyframe { time = 1, value = other } });
            Controller(f.Item1, clip);
            var first = UvPixels(f.Item1); f.Item2.sharedMaterial = other; var second = UvPixels(f.Item1); f.Item2.sharedMaterial = f.Item3;
            var report = Process(f.Item1); Check(report.TransformedUvMaterials == 1, "Material swap blocked profile");
            var copy = f.Item1.GetComponent<Animator>().runtimeAnimatorController.animationClips.Single();
            var curve = AnimationUtility.GetObjectReferenceCurve(copy, AnimationUtility.GetObjectReferenceCurveBindings(copy).Single());
            f.Item2.sharedMaterial = (Material)curve[0].value; Check(PixelDifference(first, UvPixels(f.Item1)) <= 3, "First swap material changed sampling");
            f.Item2.sharedMaterial = (Material)curve[1].value; Check(PixelDifference(second, UvPixels(f.Item1)) <= 3, "Second swap material changed sampling");
            Check(clip != copy && other.mainTexture == f.Item4 && f.Item3.GetTexture("_MainTex") == f.Item4, "Swap source changed");
        }

        private static void ProfileAbsentUniforms()
        {
            var f = ProfileFixture("lilToon", "_MainTex"); var clip = Track(new AnimationClip());
            foreach (string property in new[] { "_CustomGravitySize", "_DPSOrificeChannel", "_Envelope", "_UseMain2ndTex" })
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "material." + property),
                    AnimationCurve.Linear(0, 0, 1, 1));
            Controller(f.Item1, clip); var before = UvPixels(f.Item1);
            Check(Process(f.Item1).TransformedUvMaterials == 1 && PixelDifference(before, UvPixels(f.Item1)) <= 3, "Unrelated stock uniforms blocked/changed rendering");
        }

        private static void ProfileBlocks(string scenario)
        {
            var f = ProfileFixture("lilToon", "_MainTex"); var block = new MaterialPropertyBlock();
            if (scenario == "color") block.SetColor("_Color", new Color(.6f, .8f, .7f, 1));
            if (scenario == "unrelated") block.SetFloat("_ABOEditorBookkeepingFixture", 123);
            if (scenario == "scalar") { block.SetFloat("_UseBacklight", 1); block.SetFloat("_AsUnlit", .35f); }
            if (scenario == "indexed-uv") { block.SetVector("_MainTex_ST", new Vector4(1, 1, .2f, .4f)); f.Item2.SetPropertyBlock(block, 0); }
            else f.Item2.SetPropertyBlock(block);
            var before = UvPixels(f.Item1); var report = Process(f.Item1); var after = UvPixels(f.Item1);
            Check(report.TransformedUvMaterials == (scenario == "indexed-uv" ? 0 : 1) && PixelDifference(before, after) <= 3,
                "Property-block contract was not respected: " + scenario);
            var read = new MaterialPropertyBlock();
            if (scenario == "indexed-uv") f.Item2.GetPropertyBlock(read, 0); else f.Item2.GetPropertyBlock(read);
            Check(scenario == "scalar" ? read.GetFloat("_UseBacklight") == 1 && read.GetFloat("_AsUnlit") == .35f :
                scenario == "color" ? read.GetColor("_Color") == new Color(.6f, .8f, .7f, 1) : scenario == "unrelated" ?
                read.GetFloat("_ABOEditorBookkeepingFixture") == 123 : read.GetVector("_MainTex_ST") == new Vector4(1, 1, .2f, .4f), "Original property block changed");
        }

        private static void ProfileLightAnimation()
        {
            foreach (float light in new[] { 0f, .3f, .8f })
            {
                var f = ProfileFixture("lilToon", "_MainTex"); var clip = Track(new AnimationClip());
                f.Item3.SetFloat("_LightMinLimit", light); f.Item3.SetFloat("_LightMaxLimit", 1.2f); f.Item3.SetFloat("_AsUnlit", light);
                foreach (string property in new[] { "_LightMinLimit", "_LightMaxLimit", "_AsUnlit" })
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "material." + property),
                        AnimationCurve.Linear(0, 0, 1, 1));
                Controller(f.Item1, clip); var before = UvPixels(f.Item1);
                Check(Process(f.Item1).TransformedUvMaterials == 1 && PixelDifference(before, UvPixels(f.Item1)) <= 3, "Light clamp changed texture sampling");
            }
        }

        private static void MixedLightingSlots()
        {
            var f = ProfileFixture("UnlitWF/WF_UnToon_Opaque", "_TX2_MainTex");
            var lil = Track(new Material(Shader.Find("lilToon")));
            var poi = Track(new Material(Shader.Find(".poiyomi/Poiyomi Toon")));
            poi.SetTexture("_AlphaMask", f.Item4);
            var locked = Track(new Material(poi));
            locked.SetFloat("_ShaderOptimizerEnabled", 1);
            var unknown = Track(new Material(Shader.Find("Standard")));
            var sources = new[] { f.Item3, lil, poi, locked, unknown };
            foreach (var source in sources) source.SetTexture("_MainTex", f.Item4);
            var before = UvPixels(f.Item1);
            var originals = sources.Select(m => EditorJsonUtility.ToJson(m)).ToArray();
            f.Item2.sharedMaterials = sources;
            var clip = SamplingCurves(f.Item1, "_GL_LevelMin", "_GL_LevelMax", "_GL_LevelTweak", "_GL_BlendPower",
                "_LightMinLimit", "_LightMaxLimit", "_AsUnlit", "_LightingMinLightBrightness", "_LightingCap", "_LightingCapEnabled");
            var uv = f.Item2.sharedMesh.uv;
            var report = Process(f.Item1);
            var copies = f.Item2.sharedMaterials;
            Check(report.TransformedUvMaterials == 3 && copies.Length == sources.Length && uv.SequenceEqual(f.Item2.sharedMesh.uv),
                "Incorrect treatment of mixed renderer slots: " + string.Join(", ", report.Notes));
            for (int i = 0; i < sources.Length; i++)
            {
                VerifyGroupSlot(sources[i], copies[i], "_MainTex", i == 1 || i == 2);
                Check(originals[i] == EditorJsonUtility.ToJson(sources[i]), "Source material changed at " + i);
            }
            VerifyGroupSlot(f.Item3, copies[0], "_TX2_MainTex", true);
            VerifyGroupSlot(poi, copies[2], "_AlphaMask", true);
            VerifyGroupSlot(locked, copies[3], "_AlphaMask", false);
            Check(copies[3].GetFloat("_ShaderOptimizerEnabled") == 1, "Lock state changed");
            var output = f.Item1.GetComponent<Animator>().runtimeAnimatorController.animationClips.Single();
            var bindings = AnimationUtility.GetCurveBindings(output);
            Check(output != clip && bindings.Length == 10, "Missing build clip or light controls");
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                var mapped = bindings.Single(b => b.type == binding.type && b.propertyName == binding.propertyName);
                Check(binding.path == "Body" && f.Item1.transform.Find(mapped.path) == f.Item2.transform &&
                    AnimationUtility.GetEditorCurve(clip, binding).keys.SequenceEqual(AnimationUtility.GetEditorCurve(output, mapped).keys),
                    "Lighting binding or values changed: " + binding.propertyName);
            }
            f.Item2.sharedMaterials = new[] { copies[0] };
            Check(before.Any(c => c.r != before[0].r) && PixelDifference(before, UvPixels(f.Item1)) <= 3,
                "UnlitWF light controls changed second-layer sampling");
        }

        private static void ProfileShadowLut()
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            var lut = Track(new Texture2D(256, 16, TextureFormat.RGBA32, false, false));
            lut.SetPixels32(Enumerable.Range(0, 4096).Select(i => new Color32((byte)(i % 256), (byte)(i / 16 % 256), (byte)(255 - i % 256), 255)).ToArray());
            lut.Apply(); f.Item3.SetTexture("_ShadowColorTex", lut); f.Item3.SetFloat("_ShadowColorType", 1);
            var before = UvPixels(f.Item1); var report = Process(f.Item1); var after = UvPixels(f.Item1);
            var retained = (Texture2D)f.Item2.sharedMaterial.GetTexture("_ShadowColorTex");
            Check(report.TransformedUvMaterials == 1 && PixelDifference(before, after) <= 3 &&
                retained.GetRawTextureData<byte>().SequenceEqual(lut.GetRawTextureData<byte>()), "Shadow LUT was rotated or rendering changed");
        }

        private static void ProfileScalarAnimation()
        {
            foreach (float weight in new[] { 0f, .4f, 1f })
            {
                var f = ProfileFixture("lilToon", "_MainTex"); var clip = Track(new AnimationClip());
                foreach (string property in new[] { "_UseBacklight", "_UseShadow", "_UseReflection", "_UseRim", "_UseBumpMap", "_UseMatCap" })
                {
                    f.Item3.SetFloat(property, weight);
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "material." + property),
                        AnimationCurve.Linear(0, 0, 1, 1));
                }
                Controller(f.Item1, clip); var before = UvPixels(f.Item1);
                Check(Process(f.Item1).TransformedUvMaterials == 1 && PixelDifference(before, UvPixels(f.Item1)) <= 3,
                    "Scalar feature sampling changed at " + weight);
            }
        }

        private static void ProfileUnsafeScalar(string property)
        {
            var f = ProfileFixture("lilToon", "_MainTex"); var clip = Track(new AnimationClip());
            f.Item3.SetFloat(property, 0);
            if (property == "_UseEmission") f.Item3.SetTexture("_EmissionBlendMask", f.Item4);
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "material." + property),
                AnimationCurve.Linear(0, 0, 1, 1)); Controller(f.Item1, clip);
            Check(Process(f.Item1).TransformedUvMaterials == 0, "Animated coordinate/compile branch was transformed: " + property);
        }

        private static void ProfileStreaming(bool ownedCopy)
        {
            Directory.CreateDirectory(Folder + "/Fixtures");
            string path = Folder + "/Fixtures/Streaming_" + Guid.NewGuid().ToString("N") + ".png";
            var f = ProfileFixture("lilToon", "_MainTex");
            File.WriteAllBytes(path, f.Item4.EncodeToPNG()); AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.isReadable = false; importer.mipmapEnabled = true; importer.streamingMipmaps = true;
            importer.textureCompression = TextureImporterCompression.Compressed; importer.SaveAndReimport();
            var source = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Check(source.streamingMipmaps && !source.isReadable && source.loadedMipmapLevel == 0, "Streaming fixture not fully resident");
            var sourceBytes = File.ReadAllBytes(path); var sourceMeta = File.ReadAllBytes(path + ".meta");
            int request = source.requestedMipmapLevel;
            var expected = Enumerable.Range(0, source.mipmapCount).Select(m => ReadProfileMip(source, m)).ToArray();
            f.Item3.SetTexture("_MainTex", source);
            f.Item1.GetComponent<AvatarBuildObfuscator>().renameAssets = ownedCopy;
            var processor = new GuardProcessor(f.Item1, new GuardSettings(f.Item1.GetComponent<AvatarBuildObfuscator>()), x => Track(x));
            string folder = Folder + "/Fixtures/StreamingCopy_" + Guid.NewGuid().ToString("N");
            Texture2D imported = null; int importedRequest = -1;
            if (ownedCopy)
            {
                Directory.CreateDirectory(folder); AssetDatabase.Refresh(); processor.PrepareImportedAssets(folder);
                imported = Directory.GetFiles(folder, "*.png").Select(p => AssetDatabase.LoadAssetAtPath<Texture2D>(p.Replace('\\', '/')))
                    .Single(t => t.streamingMipmaps);
                importedRequest = imported.requestedMipmapLevel;
            }
            var report = processor.Run(); var output = (Texture2D)f.Item2.sharedMaterial.GetTexture("_MainTex");
            Check(report.TransformedUvMaterials == (ownedCopy ? 1 : 0), "Streaming ownership policy failed: " + string.Join("; ", report.Notes));
            if (ownedCopy)
            {
                    Check(output != source && output.mipmapCount == source.mipmapCount && output.streamingMipmaps && output.format == source.format &&
                    imported.requestedMipmapLevel == importedRequest, "Build mip chain/request was not preserved");
                for (int mip = 0; mip < source.mipmapCount; mip++)
                    Check(PixelDifference(expected[mip], ReadProfileMip(output, mip).Reverse().ToArray()) <= 1, "Streaming decode changed mip " + mip);
            }
            Check(source.requestedMipmapLevel == request && source.streamingMipmaps && !source.isReadable &&
                sourceBytes.SequenceEqual(File.ReadAllBytes(path)) && sourceMeta.SequenceEqual(File.ReadAllBytes(path + ".meta")),
                "Source streaming request, pixels or importer changed");
        }

        private static void RotationStreaming(bool profile, bool mips)
        {
            var f = profile ? ProfileFixture("lilToon", "_MainTex") : UvFixture();
            var texture = Track(new Texture2D(8, 8, TextureFormat.RGBA32, mips, false));
            texture.SetPixels32(f.Item4.GetPixels32()); texture.Apply();
            using (var so = new SerializedObject(texture))
            {
                so.FindProperty("m_StreamingMipmaps").boolValue = false;
                so.FindProperty("m_StreamingMipmapsPriority").intValue = 5;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            f.Item3.mainTexture = texture;
            string before = EditorJsonUtility.ToJson(texture);
            var report = Process(f.Item1); var output = f.Item2.sharedMaterial.mainTexture as Texture2D;
            Check(output != null && output != texture && (profile ? report.TransformedUvMaterials : report.TransformedUvMeshes) > 0,
                "Expected rotation did not run");
            using (var so = new SerializedObject(output))
                Check(output.streamingMipmaps == mips && so.FindProperty("m_StreamingMipmapsPriority").intValue == 5,
                    "Generated streaming flag or priority was lost");
            Check(EditorJsonUtility.ToJson(texture) == before, "Source streaming settings changed");
        }

        private static void ProfileCompressedLayout()
        {
            var f = ProfileFixture("lilToon", "_MainTex");
            // Unity's compressor retains RGBA32 for unsupported NPOT inputs. Build
            // actual BC3 blocks so the 6x4 second mip exercises palette crossing.
            var texture = Track(new Texture2D(12, 8, TextureFormat.DXT5, true, false));
            for (int mip = 0; mip < texture.mipmapCount; mip++)
            {
                int width = Math.Max(1, texture.width >> mip), height = Math.Max(1, texture.height >> mip);
                texture.SetPixelData(new byte[((width + 3) / 4) * ((height + 3) / 4) * 16], mip);
            }
            texture.Apply(false, true);
            Check(texture.format == TextureFormat.DXT5 && texture.mipmapCount > 1, "Compressed rejection fixture was not compressed");
            f.Item3.mainTexture = texture; string before = EditorJsonUtility.ToJson(f.Item3);
            var scale = f.Item3.mainTextureScale; var offset = f.Item3.mainTextureOffset;
            Check(Process(f.Item1).TransformedUvMaterials == 0, "Incompatible block palettes were rotated");
            Check(f.Item2.sharedMaterial.mainTexture == texture && f.Item2.sharedMaterial.mainTextureScale == scale &&
                f.Item2.sharedMaterial.mainTextureOffset == offset && EditorJsonUtility.ToJson(f.Item3) == before,
                "Retained material texture or sampling changed");
        }

        private static void ProfileStorageGuard()
        {
            var source = Track(new Texture2D(8, 8, TextureFormat.RGBA32, true));
            source.Apply(); EditorUtility.CompressTexture(source, TextureFormat.DXT5, TextureCompressionQuality.Normal);
            var expanded = Track(new Texture2D(8, 8, TextureFormat.RGBA32, true));
            var cropped = Track(new Texture2D(8, 4, TextureFormat.DXT5, source.mipmapCount, false));
            var root = Root(); var processor = new GuardProcessor(root, new GuardSettings(root.GetComponent<AvatarBuildObfuscator>()), x => Track(x));
            var method = typeof(GuardProcessor).GetMethod("ConfigureRotatedTexture", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            foreach (var output in new[] { expanded, cropped })
            {
                bool rejected = false;
                try { method.Invoke(processor, new object[] { source, output }); }
                catch (System.Reflection.TargetInvocationException e) when (e.InnerException is InvalidOperationException) { rejected = true; }
                Check(rejected, "Format expansion or changed dimensions were accepted");
            }
        }
    }
}
