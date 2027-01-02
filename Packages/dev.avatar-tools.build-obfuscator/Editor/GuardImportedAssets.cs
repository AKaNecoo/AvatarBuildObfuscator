// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Unity.Collections;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private string importedAssetFolder;
        private bool sdkResourceCompletion;
        private ScriptableObject sdkResourceContainer;
        private readonly Dictionary<Object, Transform> copiedAnimationRoots = new Dictionary<Object, Transform>();
        internal bool DeferUnlockedShaderNames;
        internal bool UseNativeImportedAudio;
        internal bool UseNativeImportedTextures;
        internal bool AllowGeneratedCrunchCopies;
        private readonly HashSet<Shader> deferredShaders = new HashSet<Shader>();
        // Per-processor diagnostics. Never retain import results outside the current batch.
        internal int ImportBatches, ImportFileLoads, ImportRefreshes;

        /// <summary>
        /// Run before opening NDMF's serialization scope: asset imports must be allowed
        /// to complete. CopyAsset preserves compressed/imported data and importer settings
        /// without changing Read/Write, decoding textures or touching the source files.
        /// </summary>
        public void PrepareImportedAssets(string generatedFolder)
            => PrepareImportedAssets(generatedFolder, null);

        private void PrepareImportedAssets(string generatedFolder, Object[] dependencies)
            => TimeStage(sdkResourceCompletion ? "sdk-imports" : "imports", () => PrepareImportedAssetsCore(generatedFolder, dependencies));

        private void PrepareImportedAssetsCore(string generatedFolder, Object[] dependencies)
        {
            if (string.IsNullOrEmpty(generatedFolder)) return;
            generatedFolder = generatedFolder.Replace('\\', '/').TrimEnd('/');
            // NDMF's normal SDK/Play pipeline saves under its package's __Generated
            // tree. Manual/test builds can instead choose an Assets folder. Accept
            // both, without permitting arbitrary package sources or traversal.
            const string ndmfGenerated = "Packages/nadena.dev.ndmf/__Generated";
            bool allowed = generatedFolder.StartsWith("Assets/", StringComparison.Ordinal) ||
                generatedFolder == ndmfGenerated || generatedFolder.StartsWith(ndmfGenerated + "/", StringComparison.Ordinal);
            if (!allowed || generatedFolder.Split('/').Any(segment => segment == "." || segment == ".."))
                throw new ArgumentException("Generated assets must be inside Assets or NDMF's __Generated tree");
            if (!AssetDatabase.IsValidFolder(generatedFolder)) return;
            importedAssetFolder = generatedFolder;
            if (!settings.RenameAssets) return;
            if (sdkResourceCompletion)
            {
                // Recheck the current shader contract after the locking callback.
                foreach (var deferred in deferredShaders) sharedAssets.Remove(deferred);
                deferredShaders.Clear();
            }
            dependencies = dependencies ?? BuildMetadataInspection.Dependencies(root);
            // Count the whole dependency snapshot for progress and the mixed-graph
            // rule. Keep its order, including when revisiting an existing SDK copy.
            int sourceCount = 0, audioCount = 0;
            foreach (var dependency in dependencies)
            {
                if (dependency is Texture) sourceCount++;
                else if (dependency is AudioClip) { sourceCount++; audioCount++; }
            }
            // The Windows NDMF saver can lose audio subassets when both native routes
            // write to its generated assets in one build. Prefer native audio on a
            // mixed graph, and keep the first route if the SDK adds resources later.
            bool useNativeAudio = UseNativeImportedAudio && report.NativeTextureCopies == 0;
            bool useNativeTextures = UseNativeImportedTextures && texturePolicy.AllowNativeCopies && report.NativeAudioCopies == 0 &&
                (!useNativeAudio || audioCount == 0);
            var pending = new List<(Object source, string destination, string name, Object copy)>();
            var generated = new List<(Texture2D source, string destination, string name)>();
            int nativeAudioBefore = report.NativeAudioCopies;
            int nativeTexturesBefore = report.NativeTextureCopies;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            long nextProgressUpdate = 0, fileTicks = 0, nativeTicks = 0, importTicks = 0;
            int index = 0, folderLength = 0;
            // CopyAsset normally refreshes and imports for every single file. Hundreds
            // of avatar textures/audio then repeatedly enter import/postprocessor work.
            // Queue copies as one batch and load the new objects only after imports.
            // A normal SDK pass often finds only existing copies. Do not enter
            // Unity's import/postprocessor cycle until a copy is actually eligible.
            bool editing = false;
            void BeginCopy()
            {
                if (!editing)
                {
                    AssetDatabase.StartAssetEditing();
                    editing = true;
                    ImportBatches++;
                }
                if (watch.ElapsedMilliseconds < nextProgressUpdate) return;
                if (EditorUtility.DisplayCancelableProgressBar("Avatar Build Obfuscator",
                    texturePolicy.Target + " · 复制构建资源 " + index + "/" + sourceCount + "（完成后统一导入）", (float)(index - 1) / sourceCount))
                    throw new OperationCanceledException("用户取消了构建资源复制");
                nextProgressUpdate = watch.ElapsedMilliseconds + 100;
            }
            string Destination(string name, string extension)
            {
                if (folderLength == 0) folderLength = Path.GetFullPath(generatedFolder + "/").Length;
                return ImportedAssetPath(generatedFolder, folderLength, name, extension);
            }
            bool CopyFile(string path, string destination)
            {
                BeginCopy();
                long start = watch.ElapsedTicks;
                try { return AssetDatabase.CopyAsset(path, destination); }
                finally { fileTicks += watch.ElapsedTicks - start; }
            }
            try
            {
                foreach (var asset in dependencies)
                {
                    if (!(asset is Texture || asset is AudioClip)) continue;
                    index++;
                    if (owned.Contains(asset) || sharedAssets.ContainsKey(asset)) continue;
                    if (asset is RenderTexture) continue;
                    bool main = AssetDatabase.IsMainAsset(asset);
                    var crunch = !main && sdkResourceCompletion && AllowGeneratedCrunchCopies &&
                        texturePolicy.AllowNativeCopies ? asset as Texture2D : null;
                    if (!main && (crunch == null || !IsCrunch(crunch))) continue;
                    string path = AssetDatabase.GetAssetPath(asset);
                    var importer = main ? AssetImporter.GetAtPath(path) : null;
                    if (main && !(importer is TextureImporter || importer is AudioImporter)) continue;
                    if (texturePolicy.Mobile && asset is Texture mobile &&
                        (!(mobile is Texture2D image) || !texturePolicy.CanCopy(image.format, true) ||
                         !CanCopyMobileImport(importer as TextureImporter)))
                    {
                        RetainMobileTexture(mobile);
                        continue;
                    }
                    if (crunch != null)
                    {
                        try
                        {
                            if (!IsGeneratedCrunch(crunch, generatedFolder, path)) continue;
                            string label = NewName();
                            string output = Destination(label, ".asset");
                            if (output == null)
                                report.Note("构建目录过长，无法独立复制生成的 Crunch 贴图，请缩短工程路径或 Avatar 根对象名称");
                            else if (!File.Exists(output) && CopyFile(path, output))
                                generated.Add((crunch, output, label));
                            else report.Note("生成的 Crunch 贴图无法在构建目录独立复制，保留原引用");
                        }
                        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is UnityException)
                        {
                            report.Note("无法复制生成的 Crunch 贴图，保留原引用：" + e.GetType().Name);
                        }
                        continue;
                    }
                    if (useNativeAudio && asset is AudioClip audio)
                    {
                        BeginCopy();
                        long start = watch.ElapsedTicks;
                        var native = CopyImportedAudio(audio);
                        bool copied = native != null;
                        if (copied)
                        {
                            RegisterPreparedCopy(asset, native, NewName());
                            report.NativeAudioCopies++;
                        }
                        nativeTicks += watch.ElapsedTicks - start;
                        if (copied) continue;
                    }
                    if (useNativeTextures && asset is Texture2D texture && importer is TextureImporter textureImporter)
                    {
                        BeginCopy();
                        long start = watch.ElapsedTicks;
                        var native = CopyImportedTexture(texture, textureImporter);
                        bool copied = native != null;
                        if (copied)
                        {
                            RegisterPreparedCopy(asset, native, NewName());
                            report.NativeTextureCopies++;
                        }
                        nativeTicks += watch.ElapsedTicks - start;
                        if (copied) continue;
                    }
                    string name = NewName();
                    string destination = Destination(name, Path.GetExtension(path));
                    if (destination == null)
                    {
                        // Keep the source reference when even a compact independent copy
                        // cannot fit. Do not retry through Instantiate later in the pass.
                        if (texturePolicy.Mobile && asset is Texture retained) RetainMobileTexture(retained);
                        else sharedAssets[asset] = asset;
                        report.Note("构建输出目录过长，保留无法安全复制的贴图/音频；请缩短工程路径或 Avatar 根对象名称");
                        continue;
                    }
                    if (!CopyFile(path, destination))
                    {
                        if (texturePolicy.Mobile && asset is Texture retained) RetainMobileTexture(retained);
                        report.Note("导入资源无法复制，保留原资源：" + asset.GetType().Name);
                        continue;
                    }
                    pending.Add((asset, destination, name, null));
                }
            }
            finally
            {
                // Always release import suspension, including user cancellation/errors.
                if (editing)
                {
                    long start = watch.ElapsedTicks;
                    try { AssetDatabase.StopAssetEditing(); }
                    finally { EditorUtility.ClearProgressBar(); }
                    importTicks = watch.ElapsedTicks - start;
                }
            }
            long loadStart = watch.ElapsedTicks;
            bool refresh = generated.Count > 0;
#if !UNITY_6000_0_OR_NEWER
            // On 2022.3 the batch can finish before LoadAssetAtPath can find
            // the destination. Refresh once, avoiding a guaranteed failed probe.
            refresh |= pending.Count > 0;
#endif
            bool refreshed = LoadImportedFiles(pending, refresh);
            int crunchBefore = report.GeneratedCrunchCopies;
            foreach (var item in generated) RegisterCrunchCopy(item.source, item.destination, item.name);
            foreach (var item in pending)
            {
                var asset = item.source;
                var copy = item.copy;
                if (texturePolicy.Mobile && asset is Texture2D mobile &&
                    (!(copy is Texture2D candidate) || !SameMobileImport(mobile, candidate)))
                {
                    RetainMobileTexture(mobile);
                    continue;
                }
                if (copy == null) throw new InvalidOperationException("新复制资源无法导入：" + item.destination);
                if (asset is Texture2D a && copy is Texture2D b &&
                    (a.width != b.width || a.height != b.height || a.format != b.format || a.mipmapCount != b.mipmapCount ||
                     a.isReadable != b.isReadable || a.graphicsFormat != b.graphicsFormat))
                    throw new InvalidOperationException("复制贴图改变了导入格式：" + AssetDatabase.GetAssetPath(asset));
                // The native audio importer still rejects Windows paths >= 260 chars.
                // Disk names may be compact; the build object's name retains the
                // complete username prefix and 128-bit homoglyph name used by other assets.
                RegisterPreparedCopy(asset, copy, item.name);
                if (asset is Texture) report.ImportedTextureCopies++;
            }
            watch.Stop();
            string Seconds(long ticks) => ((double)ticks / System.Diagnostics.Stopwatch.Frequency).ToString("F3");
            report.Note("批量复制/导入 " + pending.Count + " 个贴图/音频，原生音频副本 " + (report.NativeAudioCopies - nativeAudioBefore) +
                " 个，原生贴图副本 " + (report.NativeTextureCopies - nativeTexturesBefore) +
                " 个，NDMF Crunch 副本 " + (report.GeneratedCrunchCopies - crunchBefore) +
                " 个，用时 " + watch.Elapsed.TotalSeconds.ToString("F2") + " 秒" +
                "（筛选与准备 " + Seconds(loadStart - nativeTicks - fileTicks - importTicks) +
                "，原生复制与登记 " + Seconds(nativeTicks) + "，文件复制 " + Seconds(fileTicks) +
                "，批量导入 " + Seconds(importTicks) + "，加载与校验 " + Seconds(watch.ElapsedTicks - loadStart) +
                " 秒，补充刷新 " + (refreshed ? 1 : 0) + " 次）");
            // Source-reading optimizers cannot consume a Shader subasset in a binary
            // NDMF container. Import these independent source files before the caller
            // opens its serialization scope (which suspends asset imports).
            foreach (var dependency in dependencies)
            {
                if (!(dependency is Shader shader)) continue;
                if (owned.Contains(shader) || sharedAssets.ContainsKey(shader) || !RequiresShaderSourceFile(shader)) continue;
                if (IsLockedShader(shader)) continue; // Its compiled data can be cloned directly.
                if (DeferUnlockedShaderNames || sdkResourceCompletion)
                {
                    sharedAssets[shader] = shader;
                    if (sdkResourceCompletion)
                        report.Note("SDK 收尾仍有未锁定的 Thry/Poiyomi Shader，保留其原名和源码：" + shader.name);
                    else
                    {
                        deferredShaders.Add(shader);
                        report.Note("待锁定 Shader 保留稳定源码至 SDK 收尾，再对已锁定的副本改名以复用锁定缓存");
                    }
                    continue;
                }
                var copy = CopyShader(shader, true);
                sharedAssets[shader] = copy;
                if (copy == shader) continue;
                nadena.dev.ndmf.ObjectRegistry.TryRegisterReplacedObject(nadena.dev.ndmf.ObjectRegistry.GetReference(shader), copy);
                Own(copy); report.RenamedAssets++;
            }
        }

        // StopAssetEditing normally completes the batch already. Some Editor
        // callbacks defer discovery. Stage all loads before publishing a single
        // replacement, then refresh at most once and reread the entire batch if
        // any file is missing. Never reuse handles across a refresh. Generated
        // Crunch subassets still require discovery of their whole containers.
        private bool LoadImportedFiles(List<(Object source, string destination, string name, Object copy)> pending, bool refresh)
        {
            while (true)
            {
                if (refresh)
                {
                    ImportRefreshes++;
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }
                int i = 0;
                for (; i < pending.Count; i++)
                {
                    var item = pending[i];
                    ImportFileLoads++;
                    item.copy = AssetDatabase.LoadAssetAtPath(item.destination, item.source.GetType());
                    if (!refresh && item.copy == null) break;
                    pending[i] = item;
                }
                if (i == pending.Count) return refresh;
                refresh = true;
            }
        }

        private void RegisterPreparedCopy(Object source, Object copy, string name)
        {
            copy.name = name;
            sharedAssets[source] = copy;
            if (TrackTextureCopies && source is Texture input && copy is Texture output)
                TrackTextureCopy(input, output, false);
            nadena.dev.ndmf.ObjectRegistry.TryRegisterReplacedObject(nadena.dev.ndmf.ObjectRegistry.GetReference(source), copy);
            Own(copy);
            report.RenamedAssets++;
        }

        private static bool IsCrunch(Texture2D texture) =>
            texture.format == TextureFormat.DXT1Crunched || texture.format == TextureFormat.DXT5Crunched;

        // NDMF persists a generated texture as a subasset of its own container.
        // Only revisit clean files after NDMF has finished saving. Never change
        // the original texture or attach another native copy to the audio saver.
        private static bool IsGeneratedCrunch(Texture2D texture, string folder, string path)
        {
            if (!folder.EndsWith("/_assets", StringComparison.Ordinal) || !texture.isReadable ||
                !AssetDatabase.IsSubAsset(texture) || EditorUtility.IsDirty(texture) ||
                !texture.imageContentsHash.isValid || texture.mipmapCount > 1 && !texture.streamingMipmaps)
                return false;
            if (!path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) ||
                path.Substring(0, path.LastIndexOf('/') + 1) != folder + "/") return false;
            var container = AssetDatabase.LoadMainAssetAtPath(path);
            if (!(container is nadena.dev.ndmf.runtime.SubAssetContainer) || EditorUtility.IsDirty(container)) return false;
            var parts = AssetDatabase.LoadAllAssetsAtPath(path);
            return parts.Length == 2 && parts.Contains(container) && parts.Contains(texture);
        }

        private static bool SameTextureSettings(Texture2D source, Texture2D copy) =>
            copy != null && copy != source && copy.width == source.width && copy.height == source.height &&
            copy.format == source.format && copy.graphicsFormat == source.graphicsFormat &&
            copy.mipmapCount == source.mipmapCount && copy.isReadable == source.isReadable &&
            copy.streamingMipmaps == source.streamingMipmaps && copy.streamingMipmapsPriority == source.streamingMipmapsPriority &&
            copy.ignoreMipmapLimit == source.ignoreMipmapLimit && copy.mipmapLimitGroup == source.mipmapLimitGroup &&
            copy.filterMode == source.filterMode && copy.anisoLevel == source.anisoLevel && copy.mipMapBias == source.mipMapBias &&
            copy.wrapModeU == source.wrapModeU && copy.wrapModeV == source.wrapModeV && copy.wrapModeW == source.wrapModeW &&
            copy.alphaIsTransparency == source.alphaIsTransparency;

        private static bool SameCrunchTexture(Texture2D source, Texture2D copy)
        {
            if (!SameTextureSettings(source, copy) || !copy.isReadable ||
                copy.hideFlags != source.hideFlags || copy.imageContentsHash != source.imageContentsHash) return false;
#if UNITY_6000_0
            // Compare the native buffers in place. A managed array per texture would
            // temporarily duplicate both compressed mip chains on the GC heap.
            var original = source.GetRawTextureData<byte>().AsReadOnlySpan();
            var candidate = copy.GetRawTextureData<byte>().AsReadOnlySpan();
            return !original.IsEmpty && original.SequenceEqual(candidate);
#else
            return false;
#endif
        }

        private void RegisterCrunchCopy(Texture2D source, string destination, string name)
        {
            Texture2D copy;
            try
            {
                copy = AssetDatabase.LoadAllAssetsAtPath(destination).OfType<Texture2D>().SingleOrDefault();
                if (source == null || EditorUtility.IsDirty(source) || !source.isReadable ||
                    !SameCrunchTexture(source, copy) || AssetDatabase.GetAssetPath(copy) != destination)
                {
                    report.Note("生成的 Crunch 贴图副本未通过数据或采样设置检查，保留原引用");
                    return;
                }
            }
            catch (Exception e) when (e is IOException || e is UnityException || e is InvalidOperationException ||
                e is ArgumentException || e is UnauthorizedAccessException)
            {
                report.Note("无法核对生成的 Crunch 贴图，保留原引用：" + e.GetType().Name);
                return;
            }
            RegisterPreparedCopy(source, copy, name);
            EditorUtility.SetDirty(copy);
            report.GeneratedCrunchCopies++;
        }

        private bool CanCopyMobileImport(TextureImporter importer)
        {
            if (importer == null) return false;
            var settings = importer.GetPlatformTextureSettings(texturePolicy.ImporterPlatform);
            return !settings.overridden || texturePolicy.CanCopyOverride(settings.format);
        }

        private bool SameMobileImport(Texture2D source, Texture2D copy)
        {
            if (!SameTextureSettings(source, copy) || !source.imageContentsHash.isValid ||
                source.imageContentsHash != copy.imageContentsHash ||
                !(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(source)) is TextureImporter original) ||
                !(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(copy)) is TextureImporter candidate)) return false;
            var a = original.GetPlatformTextureSettings(texturePolicy.ImporterPlatform);
            var b = candidate.GetPlatformTextureSettings(texturePolicy.ImporterPlatform);
            return a.overridden == b.overridden && a.format == b.format && a.maxTextureSize == b.maxTextureSize &&
                a.textureCompression == b.textureCompression && a.compressionQuality == b.compressionQuality &&
                a.crunchedCompression == b.crunchedCompression && a.allowsAlphaSplitting == b.allowsAlphaSplitting;
        }

        private Texture RetainMobileTexture(Texture source)
        {
            // Also prevent CloneAsset or a repeated SDK pass from retrying via Instantiate.
            sharedAssets[source] = source;
            report.PlatformRetainedTextures++;
            string format = source is Texture2D image ? image.format.ToString() : source.GetType().Name;
            report.Note(texturePolicy.Target + "：无法验证 " + format + " 贴图的独立副本，保留原引用和名称。请检查目标平台的导入格式");
            return source;
        }

        private Texture CopyMobileTexture(Texture2D source)
        {
            // Only uncompressed readable inputs get here. Imported textures must
            // retain their platform importer, even when Read/Write is enabled.
            string path = AssetDatabase.GetAssetPath(source);
            if ((!string.IsNullOrEmpty(path) && AssetImporter.GetAtPath(path) is TextureImporter) ||
                source.streamingMipmaps && (source.loadedMipmapLevel != 0 || source.requestedMipmapLevel > 0) ||
                source.mipmapCount > 1 && source.activeMipmapLimit != 0)
                return RetainMobileTexture(source);
            Texture2D copy = null;
            bool verified = false;
            try
            {
                copy = Object.Instantiate(source);
                verified = SameTextureSettings(source, copy) && SameMobilePixels(source, copy);
                if (verified) return copy;
            }
            catch (Exception e) when (e is UnityException || e is ArgumentException || e is InvalidOperationException)
            {
                // Unsupported generated inputs keep their original identity.
            }
            finally { if (!verified && copy != null && copy != source) Object.DestroyImmediate(copy); }
            return RetainMobileTexture(source);
        }

        private static bool SameMobilePixels(Texture2D source, Texture2D copy)
        {
            var a = source.GetRawTextureData<byte>();
            var b = copy.GetRawTextureData<byte>();
            if (a.Length == 0 || a.Length != b.Length) return false;
#if UNITY_6000_0
            return a.AsReadOnlySpan().SequenceEqual(b.AsReadOnlySpan());
#else
            // Unity 2022 lacks the native span view. Compare bounded windows rather
            // than allocating two managed copies of potentially large mip chains.
            var left = new byte[Math.Min(a.Length, 64 * 1024)];
            var right = new byte[left.Length];
            for (int offset = 0; offset < a.Length;)
            {
                int count = Math.Min(left.Length, a.Length - offset);
                NativeArray<byte>.Copy(a, offset, left, 0, count);
                NativeArray<byte>.Copy(b, offset, right, 0, count);
                if (!left.AsSpan(0, count).SequenceEqual(right.AsSpan(0, count))) return false;
                offset += count;
            }
            return true;
#endif
        }

        private Texture2D CopyImportedTexture(Texture2D source, TextureImporter importer)
        {
            // Special imports and partially resident textures keep the file/importer route.
            // NDMF expects generated mipmapped textures to support mip streaming.
            if (importer.textureShape != TextureImporterShape.Texture2D || importer.vtOnly ||
                (importer.textureType != TextureImporterType.Default && importer.textureType != TextureImporterType.NormalMap) ||
                (source.format != TextureFormat.DXT1 && source.format != TextureFormat.DXT5 && source.format != TextureFormat.BC7) ||
                (source.mipmapCount > 1 && (!source.streamingMipmaps || source.loadedMipmapLevel != 0 ||
                    source.requestedMipmapLevel > 0 || source.activeMipmapLimit != 0 ||
                    QualitySettings.globalTextureMipmapLimit != 0 || !string.IsNullOrEmpty(source.mipmapLimitGroup))))
                return null;

            var hash = source.imageContentsHash;
            if (!hash.isValid) return null;
            Texture2D copy = null;
            try
            {
                // Instantiate logs an error for imported textures with Read/Write off.
                // Copy the serialized import result into a fresh build-owned texture.
                copy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                EditorUtility.CopySerialized(source, copy);
                if (copy.imageContentsHash == hash && SameTextureSettings(source, copy) &&
                    (!copy.streamingMipmaps || copy.loadedMipmapLevel == 0) &&
                    // The importer marks source textures NotEditable. The clone is writable
                    // and must otherwise keep the same persistence flags.
                    ((copy.hideFlags ^ source.hideFlags) & ~HideFlags.NotEditable) == HideFlags.None)
                    return copy;
            }
            catch
            {
                report.Note("贴图编译数据无法直接复制，回退独立文件导入路线");
            }
            if (copy != null) Object.DestroyImmediate(copy);
            return null;
        }

        private AudioClip CopyImportedAudio(AudioClip source)
        {
            AudioClip copy = null;
            try
            {
                copy = Object.Instantiate(source);
                copy.name = source.name;
                // Compare every native serialized field, including the encoded
                // resource range, load/preload/background flags and compression.
                // Naming and saving happen only after this independent copy passes.
                if (EditorJsonUtility.ToJson(copy) != EditorJsonUtility.ToJson(source))
                    throw new InvalidOperationException("Native audio copy changed its serialized contract");
                return copy;
            }
            catch
            {
                if (copy != null) Object.DestroyImmediate(copy);
                report.Note("音频编译数据无法直接复制，回退独立文件导入路线");
                return null;
            }
        }

        private static string ImportedAssetPath(string folder, int folderLength, string name, string extension)
        {
            // Leave room below MAX_PATH for importer sidecars and unique-path suffixes.
            // Apply this budget on all hosts so the generated project stays portable.
            const int maxPath = 240, uniqueReserve = 8, minSuffix = 32; // 64 bits in the four-symbol alphabet.
            int budget = maxPath - uniqueReserve - folderLength - extension.Length;
            if (name.Length > budget)
            {
                int separator = name.Length - UsernameNameGenerator.SuffixLength - 1;
                int prefixLength = Math.Min(separator, budget - minSuffix - 1);
                if (prefixLength < 1) return null;
                int suffixLength = Math.Min(UsernameNameGenerator.SuffixLength, budget - prefixLength - 1);
                name = name.Substring(0, prefixLength) + "_" + name.Substring(separator + 1, suffixLength);
            }
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + name + extension);
            return Path.GetFullPath(path).Length <= maxPath ? path : null;
        }

        // SDK callbacks and late NDMF passes can add resources after the main pass.
        // Revisit only asset references, retaining the existing path/parameter maps;
        // do not run geometry, shape, UV or hierarchy transformations a second time.
        internal void FinishSdkBuild()
        {
            bool publish = DeliveryBuildRequest.Take();
            if (settings.EmbedDelivery && !publish && DeliveryBuildRequest.Publishing())
                Debug.LogWarning("[Avatar Build Obfuscator] Delivery watermark skipped. SDK upload request could not be confirmed.");
            FinishSdkPass(publish, DeliveryBuildRequest.DisplayName);
        }

        private void FinishSdkPass(bool publish, Func<string> displayName)
        {
            bool refresh = settings.RenameAssets || settings.RenameAnimatorInternals || settings.ReorderAnimator || parameterNames.Count != 0;
            if (refresh)
            {
                sdkResourceCompletion = true;
                try
                {
                    // Share the current SDK dependency graph with import preparation.
                    // Every SDK completion and public preparation starts with a fresh graph.
                    PrepareImportedAssets(importedAssetFolder, CaptureAuditSnapshot("sdk-source-audit"));
                    TimeStage("sdk-asset-references", RewriteComponentAssets);
                    TimeStage("sdk-owned-references", RefreshOwnedReferences);
                    TimeStage("sdk-metadata", () => EmbedBuildMetadata(false));
                }
                finally
                {
                    renderersByPath.Clear();
                    sdkResourceCompletion = false;
                }
            }
            deliveryWritten = EmbedDelivery(publish, displayName, out string expectedAccount);
            if (refresh || deliveryWritten) TimeStage("sdk-save", SaveDirtyAssets);
            // Read the live SDK graph after generated assets are saved. Keep the expected
            // display name local to this pass, including when no report is written.
            if (settings.AuditBuild) WriteAuditReport("sdk-preprocess", expectedAccount);
            else if (deliveryWritten || report.BakedLayers > 0)
            {
                var assets = BuildMetadataInspection.Dependencies(root);
                if (report.BakedLayers > 0) CheckLayerReferences(assets);
                if (deliveryWritten) ReadBackMetadata(assets.OfType<Material>(), expectedAccount);
            }
            if (report.MetadataMismatches != 0)
                Debug.LogWarning("[Avatar Build Obfuscator] SDK metadata readback found inconsistent or missing labels. Check the build copy.");
        }

        // Per-invocation test diagnostics only. No asset identities or paths in reports.
        internal int SdkClosedOwners, SdkReopenedOwners, SdkDirtyObjects, SdkSaveFiles;

        private void RefreshOwnedReferences()
        {
            // Always start after component replacement, with the live SDK graph. Reuse
            // only negative results of this walk, never a dirty flag or an earlier pass.
            SdkClosedOwners = SdkReopenedOwners = 0;
            var closed = new HashSet<Object>();
            foreach (var asset in BuildMetadataInspection.CollectDependencies(root, null, owned: owned, closed: closed))
            {
                if (!owned.Contains(asset)) continue;
                if (asset is Material material)
                {
                    if (NeedsMaterialRefresh(material, out var properties))
                    {
                        // Cloning can run savers and import callbacks. Later owners must
                        // see their edits even if the edited objects are still clean.
                        closed.Clear();
                        RewriteMaterialReferences(material, material, root.transform, properties);
                    }
                }
                else if (!(asset is Texture || asset is Mesh || asset is Avatar || asset is AudioClip || asset is Shader))
                {
                    if (closed.Contains(asset)) { SdkClosedOwners++; continue; }
                    SdkReopenedOwners++;
                    if (asset is ISerializationCallbackReceiver) closed.Clear();
                    if (RewriteOwnedAssetReferences(asset)) closed.Clear();
                }
            }
        }

        private bool NeedsMaterialRefresh(Material material, out int[] properties)
        {
            // Mirror only the identity cases of CloneAsset. Read the current
            // shader and all live slots on every pass, even for clean materials.
            // Any other reference needs the full shader/texture/transform rewrite.
            bool Unchanged(Object value) => value == null || owned.Contains(value) ||
                sharedAssets.TryGetValue(value, out var mapped) && mapped == value;

            properties = null;
            var shader = material.shader;
            if (!Unchanged(shader))
            {
                // A built-in or non-source shader may be intentionally shared without
                // a dictionary entry. Test the live contract again, never cache its
                // previous path/name or bypass a prepared replacement or lock check.
                if (sharedAssets.ContainsKey(shader) || !settings.RenameAssets ||
                    !RetainShaderContract(shader, AssetDatabase.GetAssetPath(shader))) return true;
            }
            properties = material.GetTexturePropertyNameIDs();
            foreach (int property in properties)
                if (!Unchanged(material.GetTexture(property))) return true;
            return false;
        }

        private void SaveDirtyAssets()
        {
            // NDMF has already saved most files. Check every owned object, including
            // late edits by other plugins, but resolve paths only for dirty assets.
            // Never assume the container's own dirty flag covers its subassets.
            var saved = new HashSet<string>(StringComparer.Ordinal);
            var pending = new List<Object>();
            SdkDirtyObjects = 0;
            foreach (var asset in owned) QueueDirty(asset);
            QueueDirty(sdkResourceContainer);
            SdkSaveFiles = pending.Count;

            // Saving several separate NDMF files can trigger a full import cycle
            // for each one. Delay imports only while writing this fixed set of
            // owned files. Never flush unrelated dirty assets in the project.
            bool batch = pending.Count > 1;
            if (batch) AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var asset in pending) AssetDatabase.SaveAssetIfDirty(asset);
            }
            finally
            {
                if (batch) AssetDatabase.StopAssetEditing();
            }

            void QueueDirty(Object asset)
            {
                if (asset == null || !EditorUtility.IsDirty(asset) || !EditorUtility.IsPersistent(asset)) return;
                SdkDirtyObjects++;
                string path = AssetDatabase.GetAssetPath(asset);
                if (string.IsNullOrEmpty(path) || saved.Add(path)) pending.Add(asset);
            }
        }

        private bool RewriteOwnedAssetReferences(Object asset)
        {
            bool expressionGraph = asset is VRCExpressionsMenu || asset is VRCExpressionParameters;
            var relativeRoot = copiedAnimationRoots.TryGetValue(asset, out var animatorRoot) ? animatorRoot : root.transform;
            using (var serialized = new SerializedObject(asset))
            {
                var p = serialized.GetIterator(); bool changed = false;
                var walker = new SerializedReferenceWalker(asset);
                while (walker.Next(p))
                {
                    // A late control can have been appended to an already-owned menu.
                    if (expressionGraph && p.propertyType == SerializedPropertyType.String)
                    {
                        var value = p.stringValue;
                        string mapped = MapSerializedString(asset, p, root.transform, value);
                        if (mapped != value) { p.stringValue = mapped; changed = true; }
                        continue;
                    }
                    if (p.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var source = p.objectReferenceValue;
                    if (source == null || source is GameObject || source is Component || source is MonoScript ||
                        owned.Contains(source) || p.propertyPath == "m_Script") continue;
                    var replacement = CloneAsset(source, relativeRoot);
                    if (replacement != source) { p.objectReferenceValue = replacement; changed = true; }
                }
                if (changed) serialized.ApplyModifiedPropertiesWithoutUndo();
                return changed || walker.HasManagedReferences;
            }
        }

        private void SaveSdkResource(Object value)
        {
            if (EditorUtility.IsPersistent(value)) return;
            if (string.IsNullOrEmpty(importedAssetFolder)) { saveAsset?.Invoke(value); return; }
            if (sdkResourceContainer == null)
            {
                // The NDMF saver has finished by this callback. Use a new, independent
                // container in its generated folder instead of reopening that saver.
                sdkResourceContainer = ScriptableObject.CreateInstance<nadena.dev.ndmf.runtime.SubAssetContainer>();
                sdkResourceContainer.name = NewName();
                AssetDatabase.CreateAsset(sdkResourceContainer, AssetDatabase.GenerateUniqueAssetPath(
                    importedAssetFolder + "/abo-final-" + report.BuildFingerprint + ".asset"));
            }
            AssetDatabase.AddObjectToAsset(value, sdkResourceContainer);
        }

        private static bool RequiresShaderSourceFile(Shader shader)
        {
            // Inspect the public shader contract, without taking an assembly/package
            // dependency on ThryEditor or changing any source material's lock state.
            for (int i = 0; i < shader.GetPropertyCount(); i++)
                if (shader.GetPropertyAttributes(i).Contains("ThryShaderOptimizerLockButton")) return true;
            return false;
        }

        private static bool IsLockedShader(Shader shader)
        {
            for (int i = 0; i < shader.GetPropertyCount(); i++)
                if (shader.GetPropertyAttributes(i).Contains("ThryShaderOptimizerLockButton"))
                    return shader.GetPropertyDefaultFloatValue(i) == 1;
            return false;
        }

        private Shader CopyCompiledShader(Shader source)
        {
            Shader copy = null;
            try
            {
                copy = Object.Instantiate(source);
                using (var serialized = new SerializedObject(copy))
                {
                    // Shader.name's setter does not update the native parsed name.
                    // Change only the copied identity, retaining all program blobs,
                    // keyword tables, properties, passes and default textures.
                    var parsedName = serialized.FindProperty("m_ParsedForm.m_Name");
                    if (parsedName == null) { Object.DestroyImmediate(copy); return null; }
                    var name = NewName(); parsedName.stringValue = name;
                    var objectName = serialized.FindProperty("m_Name");
                    if (objectName != null) objectName.stringValue = name;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    if (copy.name != name || copy.isSupported != source.isSupported || ShaderUtil.ShaderHasError(copy))
                        throw new InvalidOperationException("Compiled Shader copy did not retain its native contract");
                }
                return copy;
            }
            catch
            {
                if (copy != null) Object.DestroyImmediate(copy);
                report.Note("Shader 编译数据无法直接复制，回退源码副本路线");
                return null;
            }
        }

        private Shader CopyShader(Shader source, bool fileBacked = false)
        {
            var copy = CreateShaderCopy(source, fileBacked);
            BuildComparison.RecordShaderCopy(source, copy);
            return copy;
        }

        private bool RetainShaderContract(Shader source, string path)
        {
            if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) || !File.Exists(path) ||
                source.name.StartsWith("VRChat/Mobile/", StringComparison.Ordinal) || source.name.StartsWith("Hidden/Internal", StringComparison.Ordinal) ||
                source.name == "NadeVision/Depth Aware Nade")
            { report.Note("内置/移动白名单/非源码 Shader 保留契约名称与实现"); return true; }
            return false;
        }

        private Shader CreateShaderCopy(Shader source, bool fileBacked)
        {
            string path = AssetDatabase.GetAssetPath(source);
            if (RetainShaderContract(source, path)) return source;
            bool needsSource = RequiresShaderSourceFile(source) && !IsLockedShader(source);
            if (!needsSource)
            {
                var compiled = CopyCompiledShader(source);
                if (compiled != null) return compiled;
            }
            if (needsSource && !fileBacked)
            {
                report.Note("依赖源码文件的 Shader 未准备独立构建文件，保留原 Shader 以允许材质锁定");
                return source;
            }
            string code = File.ReadAllText(path);
            var declaration = Regex.Match(code, "\\bShader\\s*\"[^\"]+\"");
            if (!declaration.Success) return source;
            string name = NewName();
            code = code.Substring(0, declaration.Index) + "Shader \"" + name + "\"" + code.Substring(declaration.Index + declaration.Length);
            var directory = Path.GetDirectoryName(path).Replace('\\', '/');
            code = Regex.Replace(code, "(#\\s*(?:include|include_with_pragmas)\\s*\")([^\"]+)(\")", match =>
            {
                var include = match.Groups[2].Value;
                if (include.StartsWith("Assets/", StringComparison.Ordinal) || include.StartsWith("Packages/", StringComparison.Ordinal)) return match.Value;
                var resolved = directory + "/" + include;
                return File.Exists(resolved) ? match.Groups[1].Value + resolved + match.Groups[3].Value : match.Value;
            });
            if (EditorUtility.DisplayCancelableProgressBar("Avatar Build Obfuscator",
                "创建 Shader 副本（仅此构建）：" + source.name, .5f))
            { EditorUtility.ClearProgressBar(); throw new OperationCanceledException("用户取消了 Shader 副本创建"); }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Shader shader; string destination = null;
            try
            {
                if (fileBacked)
                {
                    // Thry also uses the input filename in its cache, whose directory
                    // already includes the full shader name. Keep the disk stem short;
                    // the shader's internal name still carries the complete prefix.
                    destination = AssetDatabase.GenerateUniqueAssetPath(importedAssetFolder +
                        "/abo-shader-" + Guid.NewGuid().ToString("N") + ".shader");
                    if (Path.GetFullPath(destination).Length > 240)
                    {
                        report.Note("构建输出目录过长，保留依赖源码文件的 Shader；请缩短工程路径或 Avatar 根对象名称");
                        return source;
                    }
                    File.WriteAllText(destination, code, new System.Text.UTF8Encoding(false));
                    AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
                    shader = AssetDatabase.LoadAssetAtPath<Shader>(destination);
                }
                else shader = ShaderUtil.CreateShaderAsset(code, true);
            }
            finally { EditorUtility.ClearProgressBar(); }
            report.Note("Shader 副本创建用时 " + watch.Elapsed.TotalSeconds.ToString("F2") + " 秒：" + source.name);
            if (shader == null || ShaderUtil.ShaderHasError(shader))
            {
                if (destination != null) AssetDatabase.DeleteAsset(destination);
                else if (shader != null) Object.DestroyImmediate(shader);
                throw new InvalidOperationException("复制 Shader 编译失败，停止本次构建：" + source.name);
            }
            return shader;
        }
    }
}
