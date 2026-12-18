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
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        // Opt-in Editor test. Uses a synthetic prefab and a local Windows AssetBundle.
        public static string RunBundleRoundTrip(string output)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Run the bundle check on Windows Standalone x64.");
            Directory.CreateDirectory(Folder + "/Fixtures");
            AssetDatabase.Refresh();
            results = new Results();
            foreach (ProtectionMode mode in Enum.GetValues(typeof(ProtectionMode)))
                Run("Serialized audio, menu and mask references: " + mode, () => BundleRoundTrip(mode));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void BundleRoundTrip(ProtectionMode mode)
        {
            var folder = LateFolder();
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mode = mode;
            marker.embedOwnershipNotice = true;
            marker.userName = "avtr_12345678-1234-1234-1234-123456789abc";
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            var menu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
            descriptor.expressionsMenu = menu;
            var sourceTexture = Track(new Texture2D(16, 16, TextureFormat.RGBA32, false));
            sourceTexture.SetPixels(Enumerable.Repeat(Color.cyan, 256).ToArray());
            sourceTexture.Apply();
            var path = folder + "/Mask.png";
            File.WriteAllBytes(path, sourceTexture.EncodeToPNG());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "Outfit", icon = mask });
            var material = Track(new Material(CreateMaskShader(out _)));
            material.SetTexture("_ReflectionColorTex", mask);
            material.SetTexture("_MatCapBlendMask", mask);
            root.AddComponent<MeshRenderer>().sharedMaterial = material;
            root.AddComponent<MeshFilter>().sharedMesh = Mesh();
            var audio = CreateNativeAudioFixture(folder + "/Audio.wav", AudioClipLoadType.DecompressOnLoad);
            var controller = Controller(root, Track(new AnimationClip { name = "AudioMotion" }));
            var state = controller.layers[0].stateMachine.defaultState;
            var play = state.AddStateMachineBehaviour<VRCAnimatorPlayAudio>();
            using (var data = new SerializedObject(play))
            {
                var clips = data.FindProperty("Clips");
                clips.arraySize = 3;
                clips.GetArrayElementAtIndex(0).objectReferenceValue = audio;
                clips.GetArrayElementAtIndex(1).objectReferenceValue = null;
                clips.GetArrayElementAtIndex(2).objectReferenceValue = audio;
                data.ApplyModifiedPropertiesWithoutUndo();
            }

            using (new OverrideTemporaryDirectoryScope(folder + "/Generated"))
                AvatarProcessor.ProcessAvatar(root);
            Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK completion failed");
            Check(root.GetComponent<AvatarBuildObfuscator>() == null, "Build marker remained on prefab");
            string prefabPath = folder + "/Avatar.prefab";
            Check(PrefabUtility.SaveAsPrefabAsset(root, prefabPath) != null, "Prefab save failed");
            const string bundleName = "abo-avatar";
            string destination = Path.Combine("Library", "AvatarBuildObfuscator", "Validation", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(destination);
            AssetBundle bundle = null;
            GameObject instance = null;
            try
            {
                var build = new AssetBundleBuild { assetBundleName = bundleName, assetNames = new[] { prefabPath } };
                var manifest = BuildPipeline.BuildAssetBundles(destination, new[] { build },
                    BuildAssetBundleOptions.StrictMode, BuildTarget.StandaloneWindows64);
                Check(manifest != null, "Windows AssetBundle build failed");
                bundle = AssetBundle.LoadFromFile(Path.Combine(destination, bundleName));
                Check(bundle != null, "Windows AssetBundle could not be reopened");
                var prefab = bundle.LoadAsset<GameObject>(prefabPath);
                Check(prefab != null, "Missing avatar prefab");
                instance = Object.Instantiate(prefab);
                var loadedMenu = instance.GetComponent<VRCAvatarDescriptor>().expressionsMenu;
                var button = loadedMenu.controls.Single();
                Check(button.name == "Outfit" && button.icon != null && button.icon.width == 16,
                    "Menu label or icon lost");
                var loaded = instance.GetComponent<MeshRenderer>().sharedMaterial;
                Check(loaded != null && loaded.GetTexture("_ReflectionColorTex") == button.icon &&
                    loaded.GetTexture("_MatCapBlendMask") == button.icon, "Material masks lost their shared reference");
                var notice = loaded.GetTag(GuardProcessor.NoticeTag, false, "");
                Check(notice.Contains("Resource label: avtr_12345678-1234-1234-1234-123\n") &&
                    !notice.Contains("123456789abc"), "Unexpected public label");
                var behaviour = instance.GetComponent<Animator>().GetBehaviours<VRCAnimatorPlayAudio>().Single();
                using (var data = new SerializedObject(behaviour))
                {
                    var clips = data.FindProperty("Clips");
                    var first = clips.GetArrayElementAtIndex(0).objectReferenceValue as AudioClip;
                    Check(clips.arraySize == 3 && first != null && first.samples == audio.samples &&
                        clips.GetArrayElementAtIndex(1).objectReferenceValue == null &&
                        clips.GetArrayElementAtIndex(2).objectReferenceValue == first, "Animator audio slots changed");
                }
            }
            finally
            {
                if (instance != null) Object.DestroyImmediate(instance);
                if (bundle != null) bundle.Unload(true);
                Directory.Delete(destination, true);
            }
        }
    }
}
