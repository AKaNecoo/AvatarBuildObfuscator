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
        public static string RunShapeFrameBundle(string output)
        {
            results = new Results();
            Run("Reload baked and proportional shapes and sample the surviving animation", ShapeFrameBundle);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void ShapeFrameBundle()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Requires Windows Standalone x64");
            string token = Guid.NewGuid().ToString("N");
            string folder = "Assets/ABOShapeFrames-" + token;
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
                marker.mode = ProtectionMode.Aggressive;
                marker.mergeSynchronizedBlendShapes = marker.mergeProportionalBlendShapes = true;
                marker.freezeUnusedBlendShapes = true;
                marker.auditBuild = true;
                var mesh = Mesh();
                AddFrames(mesh, "Fit", 2, 25, 70, 100);
                AddFrames(mesh, "Small", 0, 100);
                AddFrames(mesh, "Large", 1, 100);
                AssetDatabase.CreateAsset(mesh, folder + "/SourceMesh.asset");
                var skin = Renderer(root, "Cloth", mesh);
                skin.SetBlendShapeWeight(0, 47); skin.SetBlendShapeWeight(1, 8); skin.SetBlendShapeWeight(2, 32);
                var clip = DrivenClip(new[] { "Small", "Large" }, new[] { .25f, 1f }, "smooth");
                AssetDatabase.CreateAsset(clip, folder + "/Source.anim");
                Controller(root, clip);
                string before = EditorJsonUtility.ToJson(clip);
                var initial = Baked(skin);
                using (new OverrideTemporaryDirectoryScope(folder + "/Generated"))
                    AvatarProcessor.ProcessAvatar(root);
                Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK completion");
                Check(skin.sharedMesh != mesh && skin.sharedMesh.blendShapeCount == 1, "Reduction skipped");
                MatchFrames(initial, Baked(skin), "after NDMF");
                string prefab = folder + "/Avatar.prefab";
                Check(PrefabUtility.SaveAsPrefabAsset(root, prefab) != null, "Cannot save shape fixture");
                const string name = "shape-frames.vrca";
                var build = new AssetBundleBuild { assetBundleName = name, assetNames = new[] { prefab } };
                Check(BuildPipeline.BuildAssetBundles(destination, new[] { build },
                    BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.UncompressedAssetBundle,
                    BuildTarget.StandaloneWindows64) != null, "Cannot build shape fixture");
                string path = Path.Combine(destination, name);
                bundle = AssetBundle.LoadFromFile(path);
                var instance = Track(UnityEngine.Object.Instantiate(bundle.LoadAsset<GameObject>(prefab)));
                var loaded = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                Check(loaded.sharedMesh.blendShapeCount == 1 && loaded.GetBlendShapeWeight(0) == 32, "Reloaded table");
                MatchFrames(initial, Baked(loaded), "reloaded initial");
                var animation = instance.GetComponent<Animator>().runtimeAnimatorController.animationClips.Single();
                var original = Track(new GameObject("Reference"));
                var reference = Renderer(original, "Cloth", mesh);
                reference.SetBlendShapeWeight(0, 47);
                foreach (float t in new[] { 0f, .125f, .25f, .5f, .75f, .875f, 1f })
                {
                    clip.SampleAnimation(original, t);
                    animation.SampleAnimation(instance, t);
                    Check(Mathf.Abs(loaded.GetBlendShapeWeight(0) - reference.GetBlendShapeWeight(2)) < .001f,
                        "Surviving curve lost its binding");
                    MatchFrames(Baked(reference), Baked(loaded), "reloaded sample " + t);
                }
                Check(mesh.blendShapeCount == 3 && before == EditorJsonUtility.ToJson(clip), "Source modified");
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
