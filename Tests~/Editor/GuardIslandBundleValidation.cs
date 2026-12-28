// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.IO;
using System.Linq;
using AvatarTools.Obfuscation.Editor;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        public static string RunIslandBundle(string output)
        {
            results = new Results();
            Run("Reload the UV stream and compressed atlas together", IslandBundle);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void IslandBundle()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Requires Windows Standalone x64");
            string token = Guid.NewGuid().ToString("N");
            string folder = "Assets/ABOIslands-" + token;
            string destination = Path.Combine("Library", "AvatarBuildObfuscator", "Validation", token);
            Directory.CreateDirectory(destination);
            Directory.CreateDirectory(folder + "/Generated");
            AssetDatabase.Refresh();
            AssetBundle bundle = null;
            try
            {
                var root = Root();
                root.AddComponent<VRCAvatarDescriptor>();
                var marker = root.GetComponent<AvatarBuildObfuscator>();
                marker.experimentalIslandLayout = true;
                marker.experimentalUvTransform = true;
                marker.limitTextureProtection = true;
                marker.renameAssets = true;
                marker.auditBuild = true;
                var renderer = root.AddComponent<MeshRenderer>();
                var mesh = IslandMesh("compressed");
                var sourceUv = mesh.uv;
                var image = IslandImageInput("compressed");
                var pixels = image.GetRawTextureData<byte>().ToArray();
                var material = Track(new Material(Shader.Find("lilToon")));
                AssetDatabase.CreateAsset(mesh, folder + "/SourceMesh.asset");
                AssetDatabase.CreateAsset(image, folder + "/Input.asset");
                material.mainTexture = image;
                AssetDatabase.CreateAsset(material, folder + "/Source.mat");
                root.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderer.sharedMaterial = material;
                marker.textureProtectionMaterials = new[] { material };
                string before = EditorJsonUtility.ToJson(material);
                using (new OverrideTemporaryDirectoryScope(folder + "/Generated"))
                    AvatarProcessor.ProcessAvatar(root);
                Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK completion");
                var transformed = root.GetComponent<MeshFilter>().sharedMesh.uv;
                var result = (Texture2D)renderer.sharedMaterial.mainTexture;
                var moved = result.GetRawTextureData<byte>().ToArray();
                Check(result != image && !pixels.SequenceEqual(moved) && pixels.Length == moved.Length &&
                    !transformed.SequenceEqual(sourceUv), "No layout, extra payload or unexpected rotation fallback");
                string prefab = folder + "/Avatar.prefab";
                Check(PrefabUtility.SaveAsPrefabAsset(root, prefab) != null, "Cannot save UV fixture");
                const string name = "island-layout.vrca";
                var build = new AssetBundleBuild { assetBundleName = name, assetNames = new[] { prefab } };
                Check(BuildPipeline.BuildAssetBundles(destination, new[] { build },
                    BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.UncompressedAssetBundle,
                    BuildTarget.StandaloneWindows64) != null, "Cannot build island fixture");
                string path = Path.Combine(destination, name);
                var bytes = File.ReadAllBytes(path);
                Check(ContainsPixels(bytes, moved) && !ContainsPixels(bytes, pixels), "Atlas payload mismatch");
                bundle = AssetBundle.LoadFromFile(path);
                var loaded = bundle.LoadAsset<GameObject>(prefab);
                var tex = (Texture2D)loaded.GetComponent<MeshRenderer>().sharedMaterial.mainTexture;
                Check(tex.streamingMipmaps && tex.format == image.format && tex.mipmapCount == image.mipmapCount &&
                    tex.GetRawTextureData<byte>().ToArray().SequenceEqual(moved) &&
                    transformed.SequenceEqual(loaded.GetComponent<MeshFilter>().sharedMesh.uv), "Bundle reload mismatch");
                Check(before == EditorJsonUtility.ToJson(material) && mesh.uv.SequenceEqual(sourceUv) &&
                    image.GetRawTextureData<byte>().ToArray().SequenceEqual(pixels), "Source modified");
            }
            finally
            {
                if (bundle != null) bundle.Unload(true);
                AssetDatabase.DeleteAsset(folder);
                foreach (var file in Directory.GetFiles(destination)) File.Delete(file);
                Directory.Delete(destination);
            }
        }
    }
}
