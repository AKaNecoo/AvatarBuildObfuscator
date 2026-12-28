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
        public static string RunRepeatBundle(string output)
        {
            results = new Results();
            Run("Budget control and two randomized builds with the same source", RepeatBundle);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void RepeatBundle()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Requires Windows Standalone x64");
            string token = Guid.NewGuid().ToString("N");
            string folder = "Assets/ABORepeat-" + token;
            string destination = Path.Combine("Library", "AvatarBuildObfuscator", "Validation", token);
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(destination);
            AssetDatabase.Refresh();
            try
            {
                var original = Root();
                original.AddComponent<VRCAvatarDescriptor>();
                var m = original.GetComponent<AvatarBuildObfuscator>();
                m.mode = ProtectionMode.Aggressive;
                m.randomizeEachBuild = m.auditBuild = m.embedBuildFingerprint = m.embedOwnershipNotice = true;
                m.embedDeliveryWatermark = true;
                m.deliveryCreator = "Local creator";
                m.limitTextureProtection = m.bakeStaticLayers = m.experimentalUvTransform = true;

                // One intentionally exposed control, one reversible rotation and one static overlay.
                var basis = LayerPixels(false, "second");
                var overlay = LayerPixels(true, "second");
                var rotated = Track(new Texture2D(512, 512, TextureFormat.RGBA32, true, false));
                var control = Track(new Texture2D(32, 32, TextureFormat.RGBA32, true, false));
                var inputs = new[] { basis, overlay, rotated, control };
                var rng = new System.Random(210);
                for (int i = 0; i < inputs.Length; i++)
                {
                    var t = inputs[i];
                    var pixels = new byte[t.width * t.height * 4];
                    rng.NextBytes(pixels);
                    for (int j = 3; j < pixels.Length; j += 4) pixels[j] = (byte)(i == 1 ? 149 : 255);
                    t.SetPixelData(pixels, 0);
                    t.Apply();
                    t.wrapMode = TextureWrapMode.Clamp;
                    AssetDatabase.CreateAsset(t, folder + "/Input" + i + ".asset");
                }
                var face = Renderer(original, "Body", Mesh("まばたき", "LocalFace"));
                var cloth = Renderer(original, "Cloth", Mesh("Tailoring"));
                var layer = BudgetRenderer(original, "Makeup", basis, "lilToon");
                layer.sharedMaterial.SetTexture("_Main2ndTex", overlay);
                layer.sharedMaterial.SetFloat("_UseMain2ndTex", 1);
                face.sharedMaterial = Track(new Material(Shader.Find("Unlit/Texture")));
                face.sharedMaterial.SetTexture("_MainTex", control);
                cloth.sharedMesh.uv = layer.sharedMesh.uv;
                cloth.SetBlendShapeWeight(0, 35);
                cloth.sharedMaterial = Track(new Material(Shader.Find("Unlit/Texture")));
                cloth.sharedMaterial.SetTexture("_MainTex", rotated);
                m.textureProtectionMaterials = new[] { layer.sharedMaterial, cloth.sharedMaterial };
                var renderers = new[] { face, cloth, layer };
                for (int i = 0; i < renderers.Length; i++)
                {
                    AssetDatabase.CreateAsset(renderers[i].sharedMesh, folder + "/Mesh" + i + ".asset");
                    AssetDatabase.CreateAsset(renderers[i].sharedMaterial, folder + "/Material" + i + ".mat");
                }
                var raw = inputs.Select(t => t.GetRawTextureData<byte>().ToArray()).ToArray();
                var source = renderers.Select(r => EditorJsonUtility.ToJson(r.sharedMaterial)).ToArray();
                string settings = EditorJsonUtility.ToJson(m);
                var before = Baked(cloth).vertices;
                string fingerprint = null;
                string[] names = null;
                byte[][] previous = null;
                for (int pass = 0; pass < 3; pass++)
                {
                    int budget = pass == 0 ? 1 : 256;
                    var root = Track(UnityEngine.Object.Instantiate(original));
                    root.GetComponent<AvatarBuildObfuscator>().textureBudgetMiB = budget;
                    string generated = folder + "/Generated" + pass;
                    AssetDatabase.CreateFolder(folder, "Generated" + pass);
                    using (new OverrideTemporaryDirectoryScope(generated))
                        AvatarProcessor.ProcessAvatar(root);
                    Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK completion");
                    string path = folder + "/Avatar" + pass + ".prefab";
                    Check(PrefabUtility.SaveAsPrefabAsset(root, path) != null, "Cannot save avatar");
                    string name = "repeat" + pass + ".vrca";
                    var build = new AssetBundleBuild { assetBundleName = name, assetNames = new[] { path } };
                    Check(BuildPipeline.BuildAssetBundles(destination, new[] { build },
                        BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ChunkBasedCompression,
                        BuildTarget.StandaloneWindows64) != null, "Cannot build bundle");
                    string file = Path.Combine(destination, name);
                    var bundle = AssetBundle.LoadFromFile(file);
                    try
                    {
                        var loaded = Track(UnityEngine.Object.Instantiate(bundle.LoadAsset<GameObject>(path)));
                        var skins = loaded.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                        Check(skins.Length == 3, "Missing renderer");
                        var body = skins.Single(r => r.name == "Body");
                        var dress = skins.Single(r => r.sharedMaterial.mainTexture.width == 512);
                        var makeup = skins.Single(r => r.sharedMaterial.mainTexture.width == 16);
                        var materials = skins.Select(r => r.sharedMaterial).ToArray();
                        var info = BuildMetadataInspection.Inspect(loaded, materials, false);
                        Check(info.fingerprints.Count == 1 && info.hierarchyNotices == 3 && info.fingerprintMaterials > 0 &&
                            !info.delivery.Found, "Local build metadata mismatch");
                        Check(info.fingerprints[0] != fingerprint, "Fingerprint reused");
                        fingerprint = info.fingerprints[0];
                        Check(body.sharedMesh.blendShapeCount == 2 && body.sharedMesh.GetBlendShapeName(0) == "まばたき" &&
                            body.sharedMesh.GetBlendShapeName(1) != "LocalFace", "MMD or custom shape mismatch");
                        Check(dress.sharedMesh.blendShapeCount == 0 && Difference(before, Baked(dress).vertices) < .0001f,
                            "Fixed clothing shape mismatch");
                        Check(!makeup.sharedMaterial.GetTexture("_Main2ndTex") && makeup.sharedMaterial.GetFloat("_UseMain2ndTex") == 0,
                            "Independent layer retained");
                        var textures = new[] { body, dress, makeup }.Select(r => (Texture2D)r.sharedMaterial.mainTexture).ToArray();
                        var pixels = textures.Select(t => t.GetPixels32()).ToArray();
                        var sourcePixels = inputs.Select(t => t.GetPixels32()).ToArray();
                        int same = sourcePixels.Count(a => pixels.Any(b => b.SequenceEqual(a)));
                        int reverse = sourcePixels.Count(a => pixels.Any(b => b.SequenceEqual(a.Reverse())));
                        Check(same == (pass == 0 ? 2 : 1) && reverse == (pass == 0 ? 0 : 1), "Unexpected source matches " + same + "/" + reverse);
                        Check(pixels[0].SequenceEqual(sourcePixels[3]) && pixels[1].SequenceEqual(pass == 0 ?
                            sourcePixels[2] : sourcePixels[2].Reverse()), "Unexpected control or rotation");
                        var current = textures.Select(t => t.GetRawTextureData<byte>().ToArray()).ToArray();
                        var labels = new[] { dress.name, makeup.name, body.sharedMesh.GetBlendShapeName(1) };
                        if (pass == 2)
                        {
                            Check(!labels.Intersect(names).Any(), "Build names reused");
                            Check(current.All(a => previous.Count(b => a.SequenceEqual(b)) == 1), "Expected three matching pixel payloads");
                        }
                        names = labels;
                        previous = current;
                        Debug.Log($"ABO repeated pass={pass} budget={budget} direct={same} reverse={reverse} raw={current.Sum(x => x.Length)} bundle={new FileInfo(file).Length}");
                        UnityEngine.Object.DestroyImmediate(loaded);
                    }
                    finally { if (bundle != null) bundle.Unload(true); }

                    Check(source.SequenceEqual(renderers.Select(r => EditorJsonUtility.ToJson(r.sharedMaterial))) &&
                        inputs.Select((t, i) => raw[i].SequenceEqual(t.GetRawTextureData<byte>().ToArray())).All(x => x) &&
                        settings == EditorJsonUtility.ToJson(m) && cloth.GetBlendShapeWeight(0) == 35 &&
                        cloth.sharedMesh.blendShapeCount == 1 && face.sharedMesh.GetBlendShapeName(1) == "LocalFace", "Source changed");
                }
            }
            finally
            {
                AssetDatabase.DeleteAsset(folder);
                foreach (var path in Directory.GetFiles(destination)) File.Delete(path);
                Directory.Delete(destination);
            }
        }
    }
}
