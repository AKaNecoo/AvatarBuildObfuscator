// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        public static string RunNativeTextureCopies(string output)
        {
            Directory.CreateDirectory(Folder + "/Fixtures");
            AssetDatabase.Refresh();
            results = new Results();
            foreach (ProtectionMode mode in new[] { ProtectionMode.Conservative, ProtectionMode.Aggressive })
            {
                var selected = mode;
                if (GeneratedCrunchSupported)
                    foreach (string scenario in new[] { "DXT1", "DXT5", "mixed", "dirty", "foreign",
                        "unreadable", "no-stream", "disabled", "other-target" })
                        Run("Generated Crunch " + scenario + ": " + mode, () => GeneratedCrunch(selected, scenario));
                Run("Native DXT1 shared color texture: " + mode,
                    () => NativeTextureCopy(selected, TextureImporterFormat.DXT1, true, true, false, true));
                Run("Native DXT5 unreadable normal map: " + mode,
                    () => NativeTextureCopy(selected, TextureImporterFormat.DXT5, true, false, true, true));
                Run("Native BC7 late SDK texture: " + mode,
                    () => NativeTextureCopy(selected, TextureImporterFormat.BC7, true, false, false, true, true));
                Run("Native BC7 texture without mips: " + mode,
                    () => NativeTextureCopy(selected, TextureImporterFormat.BC7, false, false, false, true, mipmapped: false));
                Run("Mipmapped texture without streaming keeps its importer: " + mode,
                    () => NativeTextureCopy(selected, TextureImporterFormat.DXT5, false, false, false, false));
                Run("Unsupported format keeps its importer: " + mode,
                    () => NativeTextureCopy(selected, TextureImporterFormat.RGBA32, true, false, false, false));
                Run("Imported audio keeps the native route when textures are also present: " + mode,
                    () => NativeTextureCopy(selected, TextureImporterFormat.DXT1, true, true, false, false, withAudio: true));
                Run("Late SDK audio respects the route used for earlier texture copies: " + mode,
                    () => NativeTextureCopy(selected, TextureImporterFormat.DXT1, true, true, false, true, withAudio: true, lateAudio: true));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            string json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static bool GeneratedCrunchSupported
        {
            get
            {
#if UNITY_6000_0
                return Application.platform == RuntimePlatform.WindowsEditor &&
                    EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64 &&
                    SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Direct3D11;
#else
                return false;
#endif
            }
        }

        private static Texture2D CrunchFixture(string folder, bool alpha, string scenario = "")
        {
            Directory.CreateDirectory(folder);
            var pixels = Track(new Texture2D(64, 64, TextureFormat.RGBA32, false));
            pixels.SetPixels32(Enumerable.Range(0, 4096).Select(i => new Color32(
                (byte)(i * 23), (byte)(i * 31), (byte)(i * 13), alpha ? (byte)i : (byte)255)).ToArray());
            pixels.Apply();
            string path = folder + "/CrunchInput.png";
            File.WriteAllBytes(path, pixels.EncodeToPNG());
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.isReadable = scenario != "unreadable";
            importer.mipmapEnabled = true;
            importer.streamingMipmaps = scenario != "no-stream";
            importer.streamingMipmapsPriority = 2;
            importer.filterMode = FilterMode.Trilinear;
            importer.wrapModeV = TextureWrapMode.Clamp;
            importer.crunchedCompression = true;
            var platform = importer.GetPlatformTextureSettings("Standalone");
            platform.overridden = true;
            platform.format = alpha ? TextureImporterFormat.DXT5Crunched : TextureImporterFormat.DXT1Crunched;
            importer.SetPlatformTextureSettings(platform);
            importer.SaveAndReimport();
            var input = Track(new Texture2D(2, 2));
            EditorUtility.CopySerialized(AssetDatabase.LoadAssetAtPath<Texture2D>(path), input);
            input.name = "Optimizer_Texture";
            var container = ScriptableObject.CreateInstance<nadena.dev.ndmf.runtime.SubAssetContainer>();
            AssetDatabase.CreateAsset(container, folder + "/Optimizer.asset");
            AssetDatabase.AddObjectToAsset(input, container);
            if (scenario == "mixed") AssetDatabase.AddObjectToAsset(new Mesh { name = "Unrelated" }, container);
            AssetDatabase.SaveAssetIfDirty(container);
            Check(input.format == (alpha ? TextureFormat.DXT5Crunched : TextureFormat.DXT1Crunched) &&
                input.isReadable == (scenario != "unreadable") && input.streamingMipmaps == (scenario != "no-stream") &&
                input.mipmapCount > 1, "Invalid generated Crunch fixture");
            return input;
        }

        private static void CheckCrunchOutput(Texture2D source, Texture2D output)
        {
            Check(output != null && output != source && UsernameNameGenerator.IsGeneratedName(output.name) &&
                output.format == source.format && output.graphicsFormat == source.graphicsFormat &&
                output.width == source.width && output.height == source.height && output.isReadable &&
                output.mipmapCount == source.mipmapCount && output.streamingMipmaps == source.streamingMipmaps &&
                output.streamingMipmapsPriority == source.streamingMipmapsPriority &&
                output.filterMode == source.filterMode && output.wrapModeV == source.wrapModeV &&
                output.GetRawTextureData().SequenceEqual(source.GetRawTextureData()), "Generated Crunch payload or settings changed");
        }

        private static void GeneratedCrunch(ProtectionMode mode, string scenario)
        {
            string folder = AssetDatabase.GenerateUniqueAssetPath(Folder + "/Fixtures/Crunch");
            Check(!string.IsNullOrEmpty(folder), "Cannot allocate a Crunch fixture folder");
            string generated = folder + "/Generated/_assets";
            Directory.CreateDirectory(generated);
            var source = CrunchFixture(scenario == "foreign" ? folder + "/Other/_assets" : generated,
                scenario != "DXT1", scenario);
            string path = AssetDatabase.GetAssetPath(source);
            byte[] bytes = File.ReadAllBytes(path), meta = File.ReadAllBytes(path + ".meta");
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mode = mode;
            marker.renameAssets = scenario != "disabled";
            marker.auditBuild = true;
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            var menu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
            menu.controls.Add(new VRCExpressionsMenu.Control { icon = source, subMenu = menu });
            descriptor.expressionsMenu = menu;
            var material = Track(new Material(Shader.Find("Unlit/Texture")) { mainTexture = source });
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            var container = ScriptableObject.CreateInstance<nadena.dev.ndmf.runtime.SubAssetContainer>();
            AssetDatabase.CreateAsset(container, generated + "/Container.asset");
            Action<Object> save = value =>
            {
                if (!EditorUtility.IsPersistent(value)) AssetDatabase.AddObjectToAsset(value, container);
            };
            var prepare = typeof(GuardProcessor).GetMethod("PrepareNdmfBuild", BindingFlags.NonPublic | BindingFlags.Static);
            var processor = (GuardProcessor)prepare.Invoke(null, new object[]
                { root, new GuardSettings(marker), save, generated,
                    scenario == "other-target" ? BuildTarget.NoTarget : BuildTarget.StandaloneWindows64 });
            Object.DestroyImmediate(marker);
            var report = processor.Run();
            AssetDatabase.SaveAssetIfDirty(container);
            Check(renderer.sharedMaterial.mainTexture == source && report.GeneratedCrunchCopies == 0,
                "Replaced texture before SDK completion");
            if (scenario == "dirty") EditorUtility.SetDirty(source);
            Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK completion failed");
            var output = descriptor.expressionsMenu.controls[0].icon as Texture2D;
            bool copied = scenario == "DXT1" || scenario == "DXT5";
            if (copied)
            {
                CheckCrunchOutput(source, output);
                Check(AssetDatabase.GetAssetPath(output) != path, "Source container reused");
            }
            else Check(output == source, "Unsafe or disabled route replaced the input");
            var retained = report.AuditEntries.SingleOrDefault(e => e.type == "Texture2D" && e.name == source.name);
            Check(copied ? retained == null : retained != null &&
                (scenario == "disabled" || retained.reason.Contains("Crunch")), "Wrong Crunch audit result");
            typeof(GuardProcessor).GetMethod("FinishSdkBuild", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(processor, null);
            Check(report.GeneratedCrunchCopies == (copied ? 1 : 0) && output == renderer.sharedMaterial.mainTexture &&
                output == descriptor.expressionsMenu.controls[0].icon, "Lost sharing or repeated an SDK copy");
            Check(ImportCounter(processor, "ImportBatches") == (copied ? 1 : 0) &&
                ImportCounter(processor, "ImportRefreshes") == (copied ? 1 : 0),
                "A retained Crunch input or repeated completion triggered a redundant import batch");
            Check(source.name == "Optimizer_Texture" && material.mainTexture == source && menu.controls[0].icon == source &&
                bytes.SequenceEqual(File.ReadAllBytes(path)) && meta.SequenceEqual(File.ReadAllBytes(path + ".meta")),
                "Changed source container, importer, material or menu");
        }

        private static void NativeTextureCopy(ProtectionMode mode, TextureImporterFormat format, bool streaming,
            bool readable, bool normal, bool expectNative, bool late = false, bool mipmapped = true,
            bool withAudio = false, bool lateAudio = false)
        {
            // Only the reviewed Unity 6 Windows target enables native texture
            // copies. Older editors must preserve the importer even on D3D11.
            expectNative &= GeneratedCrunchSupported;
            string folder = Folder + "/Fixtures/NativeTexture_" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(folder + "/Generated");
            var input = Track(new Texture2D(32, 32, TextureFormat.RGBA32, false));
            input.SetPixels32(Enumerable.Range(0, 1024).Select(i =>
                new Color32((byte)(i * 7), (byte)(i * 13), (byte)(i * 37), (byte)(i * 11))).ToArray());
            input.Apply();
            string path = folder + "/Input.png";
            File.WriteAllBytes(path, input.EncodeToPNG());
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.isReadable = readable;
            importer.mipmapEnabled = mipmapped;
            importer.streamingMipmaps = streaming;
            importer.streamingMipmapsPriority = 4;
            importer.filterMode = FilterMode.Trilinear;
            importer.wrapModeU = TextureWrapMode.Mirror;
            importer.wrapModeV = TextureWrapMode.Clamp;
            if (!normal) importer.alphaIsTransparency = true;
            var platform = importer.GetPlatformTextureSettings("Standalone");
            platform.overridden = true;
            platform.format = format;
            importer.SetPlatformTextureSettings(platform);
            importer.SaveAndReimport();
            var source = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Check(source != null && (source.mipmapCount > 1) == mipmapped && source.streamingMipmaps == streaming,
                "Invalid texture fixture");
            byte[] sourceBytes = File.ReadAllBytes(path), sourceMeta = File.ReadAllBytes(path + ".meta");
            string sourceName = source.name;
            var sourceHash = source.imageContentsHash;

            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mode = mode;
            AudioSource speaker = null;
            AudioClip originalAudio = null;
            if (withAudio)
            {
                originalAudio = CreateNativeAudioFixture(folder + "/Input.wav", AudioClipLoadType.DecompressOnLoad);
                Check(originalAudio != null, "Invalid audio fixture");
                speaker = root.AddComponent<AudioSource>();
                if (!lateAudio) speaker.clip = originalAudio;
            }
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            var menu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "First", icon = late ? null : source, subMenu = menu });
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "Second", icon = late ? null : source });
            descriptor.expressionsMenu = menu;
            var container = ScriptableObject.CreateInstance<nadena.dev.ndmf.runtime.SubAssetContainer>();
            AssetDatabase.CreateAsset(container, folder + "/Generated/Container.asset");
            var processor = new GuardProcessor(root, new GuardSettings(marker), value =>
            {
                if (!EditorUtility.IsPersistent(value)) AssetDatabase.AddObjectToAsset(value, container);
            });
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(GuardProcessor).GetField("UseNativeImportedTextures", hidden).SetValue(processor, true);
            typeof(GuardProcessor).GetField("UseNativeImportedAudio", hidden).SetValue(processor, withAudio);
            processor.PrepareImportedAssets(folder + "/Generated");
            var report = processor.Run();
            var finish = typeof(GuardProcessor).GetMethod("FinishSdkBuild", hidden);
            if (late)
            {
                descriptor.expressionsMenu.controls[0].icon = source;
                descriptor.expressionsMenu.controls[1].icon = source;
                finish.Invoke(processor, null);
            }
            if (lateAudio)
            {
                speaker.clip = originalAudio;
                finish.Invoke(processor, null);
            }
            var copy = descriptor.expressionsMenu.controls[0].icon as Texture2D;
            Check(copy != null && copy != source && copy == descriptor.expressionsMenu.controls[1].icon &&
                UsernameNameGenerator.IsGeneratedName(copy.name), "Texture independence, naming or sharing changed");
            Check(report.NativeTextureCopies == (expectNative ? 1 : 0) && report.ImportedTextureCopies == (expectNative ? 0 : 1),
                "Texture took the wrong copy route");
            Check((AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(copy)) is TextureImporter) != expectNative,
                "Texture using the native route was reimported or the fallback lost its importer");
            Check(copy.graphicsFormat == source.graphicsFormat && copy.mipmapCount == source.mipmapCount &&
                copy.isReadable == readable && copy.streamingMipmaps == source.streamingMipmaps &&
                copy.streamingMipmapsPriority == source.streamingMipmapsPriority && copy.filterMode == source.filterMode &&
                copy.wrapModeU == source.wrapModeU && copy.wrapModeV == source.wrapModeV && copy.imageContentsHash == sourceHash,
                "Texture storage or sampling settings changed");
            if (readable) Check(copy.GetRawTextureData().SequenceEqual(source.GetRawTextureData()), "Encoded mip data changed");
            if (withAudio)
            {
                var copiedAudio = speaker.clip;
                Check(copiedAudio != null && copiedAudio != originalAudio && copiedAudio.loadType == originalAudio.loadType,
                    "Audio reference or import settings changed");
                bool audioImporter = lateAudio && expectNative;
                Check(report.NativeAudioCopies == (audioImporter ? 0 : 1) &&
                    (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(copiedAudio)) is AudioImporter) == audioImporter,
                    "Audio and texture copies did not keep independent routes");
            }
            finish.Invoke(processor, null);
            Check(copy == descriptor.expressionsMenu.controls[0].icon && report.NativeTextureCopies + report.ImportedTextureCopies == 1,
                "Repeated SDK completion copied the texture again");
            int files = (expectNative ? 0 : 1) + (lateAudio && expectNative ? 1 : 0);
            Check(ImportCounter(processor, "ImportFileLoads") == files &&
                ImportCounter(processor, "ImportRefreshes") == FileBatchRefreshes(files),
                $"Unexpected file loads for {files} files" + DescribeImports(processor));
            Check(source.name == sourceName && source.imageContentsHash == sourceHash && sourceBytes.SequenceEqual(File.ReadAllBytes(path)) &&
                sourceMeta.SequenceEqual(File.ReadAllBytes(path + ".meta")) && menu.controls[0].icon == (late ? null : source),
                "Source texture, importer or menu changed");
        }
    }
}
