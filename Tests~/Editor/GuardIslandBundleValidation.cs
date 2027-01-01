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
            Run("Reload the UV stream and compressed atlas together", () => IslandBundle(false));
            Run("Reload shifted texture bytes and shader transform together", () => IslandBundle(true));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void IslandBundle(bool shift)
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
                var mesh = IslandMesh(shift ? "one" : "compressed");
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
                    transformed.SequenceEqual(sourceUv) == shift, "Unexpected layout route or payload");
                var offset = renderer.sharedMaterial.mainTextureOffset;
                if (shift) Check(renderer.sharedMaterial.mainTextureScale == -Vector2.one &&
                    (offset.x == .5f || offset.y == .5f), "Missing shader compensation");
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
                var loadedMaterial = loaded.GetComponent<MeshRenderer>().sharedMaterial;
                var tex = (Texture2D)loadedMaterial.mainTexture;
                if (shift)
                {
                    Check(loadedMaterial.mainTextureScale == -Vector2.one && loadedMaterial.mainTextureOffset.Equals(offset),
                        "Lost material transform");
                    var raw = ReadProfileMip(image, 0);
                    var actual = ReadProfileMip(tex, 0);
                    Check(!actual.SequenceEqual(raw.Reverse()), "Only the original rotation survived");
                    for (int y = 0; y < image.height; y++)
                    for (int x = 0; x < image.width; x++)
                    {
                        int u = (image.width - 1 - x + (int)(offset.x * image.width)) % image.width;
                        int v = (image.height - 1 - y + (int)(offset.y * image.height)) % image.height;
                        Check(actual[v * image.width + u].Equals(raw[y * image.width + x]), "Reloaded shader pixel mismatch");
                    }
                }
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
