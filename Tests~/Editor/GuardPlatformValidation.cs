// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        // Run separately with each desired -buildTarget. Injected targets test the
        // decision logic only. Only the active target gets native importer fixtures.
        public static string RunPlatformPolicy(string output)
        {
            Directory.CreateDirectory(Folder + "/Fixtures");
            AssetDatabase.Refresh();
            results = new Results();
            var active = EditorUserBuildSettings.activeBuildTarget;
            Run("Active target " + active + " / " + Application.platform + " / " + SystemInfo.graphicsDeviceType,
                () => ActualTextureTarget(active));
            const RuntimePlatform windows = RuntimePlatform.WindowsEditor;
            const GraphicsDeviceType d3d11 = GraphicsDeviceType.Direct3D11;
            void Policy(BuildTarget target, RuntimePlatform host, GraphicsDeviceType gpu, bool builtIn, bool expected)
            {
                Run("Policy " + target + " / " + host + " / " + gpu + " / built-in=" + builtIn,
                    () => TexturePolicyMatrix(target, host, gpu, builtIn, expected));
            }
            Policy(BuildTarget.StandaloneWindows64, windows, d3d11, true, true);
            Policy(BuildTarget.StandaloneWindows64, windows, d3d11, false, false);
            Policy(BuildTarget.StandaloneWindows64, windows, GraphicsDeviceType.Direct3D12, true, false);
            Policy(BuildTarget.StandaloneWindows64, windows, GraphicsDeviceType.Null, true, false);
            Policy(BuildTarget.StandaloneWindows64, RuntimePlatform.LinuxEditor, d3d11, true, false);
            Policy(BuildTarget.StandaloneOSX, RuntimePlatform.OSXEditor, GraphicsDeviceType.Metal, true, false);
            Policy(BuildTarget.NoTarget, windows, d3d11, true, false);
            foreach (var target in new[] { BuildTarget.Android, BuildTarget.iOS })
            {
                Policy(target, windows, d3d11, true, false);
                Policy(target, RuntimePlatform.OSXEditor, GraphicsDeviceType.Metal, true, false);
                foreach (var mode in new[] { ProtectionMode.Conservative, ProtectionMode.Aggressive })
                    Run("Injected " + target + " / shared RGBA and mesh permutation / " + mode,
                        () => MobileTextureGraph(target, mode, "shared"));
                foreach (string scenario in new[] { "unreadable", "no-rename", "no-experiments" })
                    Run("Injected " + target + " / " + scenario,
                        () => MobileTextureGraph(target, ProtectionMode.Aggressive, scenario));
                if (SystemInfo.SupportsTextureFormat(TextureFormat.DXT5))
                    Run("Injected " + target + " / generated desktop DXT5 retained",
                        () => MobileTextureGraph(target, ProtectionMode.Aggressive, "DXT5"));
            }
            if (active == BuildTarget.Android || active == BuildTarget.iOS)
            {
                void Import(TextureImporterFormat format)
                {
                    string detail = null;
                    Run("Active " + active + " importer / " + format, () => detail = MobileImportedTexture(active, format));
                    if (detail != null && results.cases.Last().status == "PASS") results.cases.Last().detail = detail;
                }
                Import(TextureImporterFormat.RGBA32);
                Import(TextureImporterFormat.ASTC_6x6);
                if (active == BuildTarget.Android) Import(TextureImporterFormat.ETC2_RGBA8);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            string json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void ActualTextureTarget(BuildTarget active)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i].Equals("-buildTarget", StringComparison.OrdinalIgnoreCase))
                    foreach (var mobile in new[] { BuildTarget.Android, BuildTarget.iOS })
                        if (args[i + 1].Equals(mobile.ToString(), StringComparison.OrdinalIgnoreCase))
                            Check(active == mobile, "Requested " + mobile + ", Unity activated " + active);

            var fixture = UvFixture();
            var report = Process(fixture.Item1);
            bool desktop = active == BuildTarget.StandaloneWindows64 && Application.platform == RuntimePlatform.WindowsEditor &&
                SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11 && GraphicsSettings.currentRenderPipeline == null;
            Check(report.TextureTarget == active.ToString(), "Public processor ignored the active build target");
            if (desktop)
                Check(!report.LightweightTextures && !report.TextureExperimentsSkipped && report.UvEnabled &&
                    report.TransformedUvMeshes == 1 && report.TransformedUvTextures == 1,
                    "Windows D3D11 rotation regressed: " + report.Summary);
            else CheckTextureFallback(report, active, true);
        }

        private static void TexturePolicyMatrix(BuildTarget target, RuntimePlatform host, GraphicsDeviceType gpu,
            bool builtIn, bool expected)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(GuardProcessor).Assembly.GetType("AvatarTools.Obfuscation.Editor.TextureBuildPolicy", true);
            var policy = Activator.CreateInstance(type, flags, null, new object[] { target, host, gpu, builtIn }, null);
            bool Flag(string name) => (bool)type.GetField(name, flags).GetValue(policy);
            bool CanCopy(TextureFormat format, bool imported) =>
                (bool)type.GetMethod("CanCopy", flags).Invoke(policy, new object[] { format, imported });
            Check(Flag("AllowExperiments") == expected, "Unexpected experiment eligibility");
#if UNITY_6000_0
            bool native = target == BuildTarget.StandaloneWindows64 && host == RuntimePlatform.WindowsEditor &&
                gpu == GraphicsDeviceType.Direct3D11;
#else
            bool native = false;
#endif
            Check(Flag("AllowNativeCopies") == native, "Unexpected native copy eligibility");
            bool mobile = target == BuildTarget.Android || target == BuildTarget.iOS;
            Check(Flag("Mobile") == mobile, "Target classification changed");
            if (!mobile) return;
            bool Override(TextureImporterFormat format) =>
                (bool)type.GetMethod("CanCopyOverride", flags).Invoke(policy, new object[] { format });
            Check(!Override(TextureImporterFormat.DXT5) && !Override(TextureImporterFormat.BC7) &&
                Override(TextureImporterFormat.ASTC_6x6), "A target override bypassed the desktop format guard");
            foreach (var format in new[] { TextureFormat.DXT1, TextureFormat.DXT5, TextureFormat.DXT1Crunched,
                TextureFormat.DXT5Crunched, TextureFormat.BC4, TextureFormat.BC5, TextureFormat.BC6H,
                TextureFormat.BC7, (TextureFormat)int.MaxValue })
                Check(!CanCopy(format, true) && !CanCopy(format, false), "Accepted unsafe mobile format " + format);
            foreach (var format in new[] { TextureFormat.ASTC_4x4, TextureFormat.ASTC_5x5, TextureFormat.ASTC_6x6,
                TextureFormat.ASTC_8x8, TextureFormat.ASTC_10x10, TextureFormat.ASTC_12x12 })
                Check(CanCopy(format, true) && !CanCopy(format, false), "Lost importer-only ASTC rule " + format);
            foreach (var format in new[] { TextureFormat.ETC_RGB4, TextureFormat.ETC2_RGB, TextureFormat.ETC2_RGBA8,
                TextureFormat.ETC2_RGBA8Crunched, TextureFormat.EAC_RG })
                Check(CanCopy(format, true) == (target == BuildTarget.Android) && !CanCopy(format, false),
                    "Lost Android importer-only ETC/EAC rule " + format);
            Check(CanCopy(TextureFormat.RGBA32, true) && CanCopy(TextureFormat.RGBA32, false),
                "Lost safe RGBA copies");
        }

        private static GuardProcessor PrepareTextureBuild(GameObject root, GuardSettings settings, BuildTarget target, string folder = null)
        {
            Action<Object> save = asset => Track(asset);
            var prepare = typeof(GuardProcessor).GetMethod("PrepareNdmfBuild", BindingFlags.Static | BindingFlags.NonPublic);
            return (GuardProcessor)prepare.Invoke(null, new object[] { root, settings, save, folder, target });
        }

        private static void CheckTextureFallback(GuardReport report, BuildTarget target, bool requested)
        {
            Check(report.TextureTarget == target.ToString() && report.LightweightTextures &&
                !report.UvEnabled && report.TextureExperimentsSkipped == requested, "Wrong fallback status");
            Check(!report.Timings.Any(t => t.Stage == "uv-textures") &&
                report.TransformedUvTextures == 0 && report.TransformedUvMeshes == 0 &&
                report.DecodedUvTextures == 0 && report.RecompressedUvTextures == 0 && report.BakedLayers == 0 &&
                report.UvTextureBytes == 0 && report.LayerTextureBytes == 0 && report.UvRollbacks == 0,
                "An unsupported target entered texture processing");
            if (target == BuildTarget.Android || target == BuildTarget.iOS)
                Check(report.NativeTextureCopies == 0 && report.GeneratedCrunchCopies == 0, "Mobile used a Windows copy path");
        }

        private static void MobileTextureGraph(BuildTarget target, ProtectionMode mode, string scenario)
        {
            var fixture = UvFixture();
            var root = fixture.Item1;
            var renderer = fixture.Item2;
            var material = fixture.Item3;
            var source = fixture.Item4;
            if (scenario == "DXT5")
            {
                source = Track(new Texture2D(8, 8, TextureFormat.DXT5, false));
                source.LoadRawTextureData(new byte[64]);
                source.Apply(false, false);
                material.mainTexture = source;
            }
            if (scenario == "unreadable") source.Apply(false, true);
            source.name = "Original";
            var bytes = source.isReadable ? source.GetRawTextureData() : null;
            var mesh = renderer.sharedMesh;
            var uv = mesh.uv;
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            var menu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "Icon", icon = source });
            descriptor.expressionsMenu = menu;
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            bool requested = scenario != "no-experiments";
            marker.mode = mode;
            marker.experimentalUvTransform = marker.experimentalIslandLayout = marker.bakeStaticLayers = requested;
            marker.renameAssets = scenario != "no-rename";
            marker.reorderMeshVertices = true;
            var settings = new GuardSettings(marker);
            var processor = PrepareTextureBuild(root, settings, target);
            var report = processor.Run();
            CheckTextureFallback(report, target, requested);
            Check(settings.TransformUv == requested && settings.LayoutUv == requested && settings.BakeLayers == requested &&
                marker.experimentalUvTransform == requested && marker.experimentalIslandLayout == requested &&
                marker.bakeStaticLayers == requested, "Build target changed persistent or caller-owned options");
            var output = renderer.sharedMesh;
            var result = renderer.sharedMaterial;
            var copy = (Texture2D)result.mainTexture;
            Check(report.ReorderedMeshes == 1 && output != mesh &&
                output.triangles.Select(i => output.uv[i]).SequenceEqual(mesh.triangles.Select(i => uv[i])) &&
                result.mainTextureOffset == material.mainTextureOffset && result.mainTextureScale == material.mainTextureScale,
                "Mesh permutation stopped or UV sampling changed");
            if (marker.renameAssets)
                Check(result != material && UsernameNameGenerator.IsGeneratedName(result.name) &&
                    UsernameNameGenerator.IsGeneratedName(output.name), "Asset naming stopped with texture experiments");
            else Check(result == material, "Skipped experiments made a redundant material copy");
            bool retained = scenario == "unreadable" || scenario == "DXT5";
            Check(report.PlatformRetainedTextures == (retained ? 1 : 0), "Wrong number of retained inputs");
            if (retained || !marker.renameAssets) Check(copy == source, "Unsafe or disabled copy replaced the input");
            else Check(copy != source && UsernameNameGenerator.IsGeneratedName(copy.name) && copy.format == source.format &&
                copy.graphicsFormat == source.graphicsFormat && copy.mipmapCount == source.mipmapCount &&
                copy.streamingMipmaps == source.streamingMipmaps && copy.GetRawTextureData().SequenceEqual(bytes),
                "Generated RGBA copy changed its mip chain, settings or name");
            var finish = typeof(GuardProcessor).GetMethod("FinishSdkBuild", BindingFlags.NonPublic | BindingFlags.Instance);
            finish.Invoke(processor, null);
            Check(descriptor.expressionsMenu.controls[0].icon == copy && renderer.sharedMaterial.mainTexture == copy &&
                report.PlatformRetainedTextures == (retained ? 1 : 0), "SDK completion lost sharing or duplicated a retained input");
            Check(material.mainTexture == source && menu.controls[0].icon == source && source.name == "Original" &&
                mesh.uv.SequenceEqual(uv) && (bytes == null || bytes.SequenceEqual(source.GetRawTextureData())), "Changed source data");
        }

        private static string MobileImportedTexture(BuildTarget active, TextureImporterFormat format)
        {
            string folder = Folder + "/Fixtures/Mobile_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Directory.CreateDirectory(folder + "/Generated");
            string path = folder + "/Input.png";
            var image = Track(new Texture2D(32, 32, TextureFormat.RGBA32, false));
            image.SetPixels32(Enumerable.Range(0, 1024).Select(i => new Color32((byte)i, (byte)(i * 3),
                (byte)(i * 11), (byte)(i * 17))).ToArray());
            image.Apply();
            File.WriteAllBytes(path, image.EncodeToPNG());
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            string platform = active == BuildTarget.Android ? "Android" : "iPhone";
            var settings = importer.GetPlatformTextureSettings(platform);
            settings.overridden = true;
            settings.format = format;
            importer.SetPlatformTextureSettings(settings);
            importer.isReadable = false;
            importer.mipmapEnabled = importer.streamingMipmaps = true;
            importer.streamingMipmapsPriority = 3;
            importer.wrapModeV = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.SaveAndReimport();
            importer = (TextureImporter)AssetImporter.GetAtPath(path);
            var source = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Check(source != null && source.mipmapCount > 1 && source.streamingMipmaps && !source.isReadable &&
                importer.GetPlatformTextureSettings(platform).format == format, "Invalid target import");
            byte[] png = File.ReadAllBytes(path), meta = File.ReadAllBytes(path + ".meta");
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.experimentalUvTransform = marker.experimentalIslandLayout = marker.bakeStaticLayers = true;
            var material = Track(new Material(Shader.Find("Unlit/Texture")) { mainTexture = source });
            var renderer = Renderer(root, "Test", Mesh());
            renderer.sharedMaterial = material;
            var processor = PrepareTextureBuild(root, new GuardSettings(marker), active, folder + "/Generated");
            var report = processor.Run();
            CheckTextureFallback(report, active, true);
            var copy = renderer.sharedMaterial.mainTexture as Texture2D;
            Check(report.ImportedTextureCopies == 1 && copy != null && copy != source &&
                UsernameNameGenerator.IsGeneratedName(copy.name), "Missing independent imported copy: " + string.Join(" / ", report.Notes));
            var copyImporter = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(copy)) as TextureImporter;
            Check(copyImporter != null && copyImporter.GetPlatformTextureSettings(platform).overridden &&
                copyImporter.GetPlatformTextureSettings(platform).format == format && source.imageContentsHash == copy.imageContentsHash &&
                source.format == copy.format && source.graphicsFormat == copy.graphicsFormat && !copy.isReadable &&
                source.mipmapCount == copy.mipmapCount && copy.streamingMipmaps && copy.streamingMipmapsPriority == 3 &&
                source.wrapModeV == copy.wrapModeV && source.filterMode == copy.filterMode, "Changed importer format, storage or sampling");
            Check(source.name == "Input" && material.mainTexture == source && png.SequenceEqual(File.ReadAllBytes(path)) &&
                meta.SequenceEqual(File.ReadAllBytes(path + ".meta")), "Source import changed");
            return "Importer " + format + ", Editor texture " + source.format + " / " + source.graphicsFormat +
                ", mips " + source.mipmapCount + ", streaming " + source.streamingMipmaps;
        }
    }
}
