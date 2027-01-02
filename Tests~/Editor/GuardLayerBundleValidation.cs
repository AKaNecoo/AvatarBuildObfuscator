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
        public static string RunLayerBundle(string output)
        {
            results = new Results();
            Run("Static layer is absent from the serialized Windows bundle", () => LayerBundle(false));
            Run("Mixed resolution layer removed from Windows bundle", () => LayerBundle(true));
            Run("Both ordered layers absent and all composite mips intact in Windows bundle", () => LayerBundle(true, true));
            Run("Two materials keep one composite and drop both original overlays", () => LayerBundle(true, true, true));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void LayerBundle(bool half, bool stack = false, bool shared = false)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Requires Windows Standalone x64");
            string token = Guid.NewGuid().ToString("N");
            string folder = "Assets/ABOLayer-" + token;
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
                marker.bakeStaticLayers = true;
                marker.limitTextureProtection = true;
                marker.renameAssets = true;
                marker.auditBuild = true;
                var renderer = root.AddComponent<MeshRenderer>();
                var mesh = Mesh();
                AssetDatabase.CreateAsset(mesh, folder + "/SourceMesh.asset");
                root.AddComponent<MeshFilter>().sharedMesh = mesh;
                var basis = LayerPixels(false, "second");
                var layer = half ? Track(new Texture2D(8, 8, TextureFormat.RGBA32, true, false)) : LayerPixels(true, "second");
                layer.filterMode = basis.filterMode;
                layer.anisoLevel = basis.anisoLevel;
                layer.SetPixels32(Enumerable.Range(0, half ? 64 : 256).Select(i => new Color32((byte)(i * 13),
                    (byte)(i * 17 + 21), (byte)(i * 7), 149)).ToArray());
                layer.Apply(half);
                var original = layer.GetRawTextureData<byte>().ToArray();
                var originalBase = basis.GetRawTextureData<byte>().ToArray();
                Texture2D third = null;
                byte[] originalThird = null;
                var material = Track(new Material(Shader.Find("lilToon")));
                AssetDatabase.CreateAsset(basis, folder + "/Base.asset");
                AssetDatabase.CreateAsset(layer, folder + "/Overlay.asset");
                material.SetTexture("_MainTex", basis);
                material.SetTexture("_Main2ndTex", layer);
                material.SetFloat("_UseMain2ndTex", 1);
                if (stack)
                {
                    third = LayerPixels(true, "third");
                    third.SetPixels32(Enumerable.Range(0, 256).Select(i => new Color32((byte)(i * 23 + 17),
                        (byte)(i * 11), (byte)(i * 31 + 3), (byte)(90 + i % 150))).ToArray());
                    third.Apply(true);
                    originalThird = third.GetRawTextureData<byte>().ToArray();
                    AssetDatabase.CreateAsset(third, folder + "/Top.asset");
                    SetLayerStack(material, basis, layer, third, .72f, .61f);
                }
                AssetDatabase.CreateAsset(material, folder + "/Source.mat");
                renderer.sharedMaterial = material;
                marker.textureProtectionMaterials = new[] { material };
                Material peer = null;
                string peerBefore = null;
                if (shared)
                {
                    peer = Track(new Material(material));
                    AssetDatabase.CreateAsset(peer, folder + "/Peer.mat");
                    var extra = new GameObject("Peer");
                    extra.transform.SetParent(root.transform, false);
                    extra.AddComponent<MeshFilter>().sharedMesh = mesh;
                    extra.AddComponent<MeshRenderer>().sharedMaterial = peer;
                    marker.textureProtectionMaterials = new[] { material, peer };
                    marker.limitTextureGrowth = true;
                    marker.textureGrowthMiB = 0;
                    peerBefore = EditorJsonUtility.ToJson(peer);
                }
                string before = EditorJsonUtility.ToJson(material);
                using (new OverrideTemporaryDirectoryScope(folder + "/Generated"))
                    AvatarProcessor.ProcessAvatar(root);
                Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK completion");
                var result = renderer.sharedMaterial;
                Check(result != material && result.GetFloat("_UseMain2ndTex") == 0 && !result.GetTexture("_Main2ndTex"),
                    "Layer retained or restored during processing");
                if (stack) Check(result.GetFloat("_UseMain3rdTex") == 0 && !result.GetTexture("_Main3rdTex"),
                    "Third layer retained or restored during processing");
                var texture = (Texture2D)result.GetTexture("_MainTex");
                Check(texture != basis && texture != layer && texture != third, "No composite");
                var included = texture.GetRawTextureData<byte>().ToArray();
                var control = included.Take(128).ToArray();
                Check(!control.SequenceEqual(original.Take(128)) && (!stack || !control.SequenceEqual(originalThird.Take(128))),
                    "Fixture needs distinct composite bytes");
                string prefab = folder + "/Avatar.prefab";
                Check(PrefabUtility.SaveAsPrefabAsset(root, prefab) != null, "Cannot save fixture");
                const string name = "static-layer.vrca";
                var build = new AssetBundleBuild { assetBundleName = name, assetNames = new[] { prefab } };
                Check(BuildPipeline.BuildAssetBundles(destination, new[] { build },
                    BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.UncompressedAssetBundle,
                    BuildTarget.StandaloneWindows64) != null, "Cannot build layer fixture");
                string path = Path.Combine(destination, name);
                var bytes = File.ReadAllBytes(path);
                Check(ContainsPixels(bytes, control), "Control signature missing");
                Check(!ContainsPixels(bytes, original.Take(128).ToArray()), "Original layer bytes still in bundle");
                if (stack) Check(!ContainsPixels(bytes, originalThird.Take(128).ToArray()), "Original third layer bytes still in bundle");
                bundle = AssetBundle.LoadFromFile(path);
                var avatar = bundle.LoadAsset<GameObject>(prefab);
                var loaded = avatar.GetComponent<MeshRenderer>().sharedMaterial;
                if (shared)
                {
                    var other = avatar.GetComponentsInChildren<MeshRenderer>(true).Single(r => r.gameObject != avatar).sharedMaterial;
                    Check(other != loaded && other.mainTexture == loaded.mainTexture &&
                        !other.GetTexture("_Main2ndTex") && !other.GetTexture("_Main3rdTex") &&
                        other.GetFloat("_UseMain2ndTex") == 0 && other.GetFloat("_UseMain3rdTex") == 0,
                        "Shared output was duplicated or lost");
                    Check(EditorJsonUtility.ToJson(peer) == peerBefore, "Peer changed");
                }
                var main = (Texture2D)loaded.GetTexture("_MainTex");
                Check(loaded.GetTexture("_Main2ndTex") == null && loaded.GetFloat("_UseMain2ndTex") == 0 &&
                    main != null && main.mipmapCount == basis.mipmapCount && main.format == basis.format &&
                    main.GetRawTextureData<byte>().SequenceEqual(included), "Bundle reload mismatch");
                if (stack)
                {
                    Check(!loaded.GetTexture("_Main3rdTex") && loaded.GetFloat("_UseMain3rdTex") == 0,
                        "Third layer reappeared after reload");
                    CheckLayerPixels(new[] { basis, layer, third }, main, .72f, .61f,
                        QualitySettings.activeColorSpace == ColorSpace.Linear);
                }
                Check(EditorJsonUtility.ToJson(material) == before && basis.GetRawTextureData<byte>().SequenceEqual(originalBase) &&
                    layer.GetRawTextureData<byte>().SequenceEqual(original) &&
                    (!stack || third.GetRawTextureData<byte>().SequenceEqual(originalThird)),
                    "Source inputs changed");
            }
            finally
            {
                if (bundle != null) bundle.Unload(true);
                AssetDatabase.DeleteAsset(folder);
                foreach (var path in Directory.GetFiles(destination)) File.Delete(path);
                Directory.Delete(destination);
            }
        }

        private static bool ContainsPixels(byte[] data, byte[] signature)
        {
            for (int i = 0; i <= data.Length - signature.Length; i++)
            {
                if (data[i] != signature[0]) continue;
                int j = 1;
                while (j < signature.Length && data[i + j] == signature[j]) j++;
                if (j == signature.Length) return true;
            }
            return false;
        }
    }
}
