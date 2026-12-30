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
        public static string RunRotationBundle(string output)
        {
            results = new Results();
            Run("Reuse rotated pixels across lilToon and Unlit after bundle reload", RotationBundle);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void RotationBundle()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Requires Windows Standalone x64");
            string token = Guid.NewGuid().ToString("N");
            string folder = "Assets/ABOShared-" + token;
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
                marker.experimentalUvTransform = true;
                marker.auditBuild = true;
                marker.renameAssets = true;
                var source = Track(new Texture2D(64, 64, TextureFormat.RGBA32, true, false));
                var data = new byte[64 * 64 * 4];
                new System.Random(9128).NextBytes(data);
                source.SetPixelData(data, 0);
                source.Apply();
                source.wrapMode = TextureWrapMode.Clamp;
                AssetDatabase.CreateAsset(source, folder + "/Source.asset");
                var original = source.GetRawTextureData<byte>().ToArray();
                var profile = BudgetRenderer(root, "Profile", source, "lilToon");
                var simple = BudgetRenderer(root, "Unlit", source);
                var uv = simple.sharedMesh.uv;
                var materials = new[] { profile.sharedMaterial, simple.sharedMaterial };
                var meshes = new[] { profile.sharedMesh, simple.sharedMesh };
                for (int i = 0; i < meshes.Length; i++)
                {
                    AssetDatabase.CreateAsset(materials[i], folder + "/Mat" + i + ".mat");
                    AssetDatabase.CreateAsset(meshes[i], folder + "/Mesh" + i + ".asset");
                }
                using (new OverrideTemporaryDirectoryScope(folder + "/Generated"))
                    AvatarProcessor.ProcessAvatar(root);
                Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK completion");
                var rotated = (Texture2D)simple.sharedMaterial.mainTexture;
                Check(rotated != source && profile.sharedMaterial.GetTexture("_MainTex") == rotated &&
                    rotated.GetRawTextureData<byte>()[0] == data[data.Length - 4], "Not one shared rotation");
                var payload = rotated.GetRawTextureData<byte>().ToArray();
                string prefab = folder + "/Avatar.prefab";
                Check(PrefabUtility.SaveAsPrefabAsset(root, prefab) != null, "Cannot save shared fixture");
                const string name = "shared-rotation.vrca";
                var build = new AssetBundleBuild { assetBundleName = name, assetNames = new[] { prefab } };
                Check(BuildPipeline.BuildAssetBundles(destination, new[] { build },
                    BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ChunkBasedCompression,
                    BuildTarget.StandaloneWindows64) != null, "Cannot build shared fixture");
                bundle = AssetBundle.LoadFromFile(Path.Combine(destination, name));
                var loaded = bundle.LoadAsset<GameObject>(prefab);
                var skins = loaded.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var outputs = skins.Select(r => (Texture2D)r.sharedMaterial.GetTexture("_MainTex")).Distinct().ToArray();
                Check(skins.Length == 2 && outputs.Length == 1 && outputs[0].streamingMipmaps &&
                    outputs[0].mipmapCount == source.mipmapCount && outputs[0].format == source.format &&
                    outputs[0].GetRawTextureData<byte>().ToArray().SequenceEqual(payload), "Wrong reloaded payload");
                Check(skins.Count(r => r.sharedMesh.uv.SequenceEqual(uv)) == 1 &&
                    skins.Count(r => r.sharedMesh.uv.SequenceEqual(uv.Select(v => Vector2.one - v))) == 1,
                    "Shader compensation and mesh UV compensation must remain separate");
                Check(original.SequenceEqual(source.GetRawTextureData<byte>().ToArray()) &&
                    materials.All(m => m.GetTexture("_MainTex") == source) && meshes.All(m => m.uv.SequenceEqual(uv)),
                    "Source modified");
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
