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
                Run("Serialized shape animation, audio, menu and mask references: " + mode, () => BundleRoundTrip(mode));
            Run("Delivery metadata round-trips in a local bundle with a synthetic account",
                () => BundleRoundTrip(ProtectionMode.Conservative, true));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void BundleRoundTrip(ProtectionMode mode, bool simulateDelivery = false)
        {
            // Reserve room for NDMF's nested generated directories on Windows.
            string folder = AssetDatabase.GenerateUniqueAssetPath(Folder + "/Fixtures/Bundle");
            Check(!string.IsNullOrEmpty(folder), "Cannot allocate a bundle fixture folder");
            Directory.CreateDirectory(folder + "/Generated");
            AssetDatabase.Refresh();
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mode = mode;
            marker.embedOwnershipNotice = true;
            marker.embedDeliveryWatermark = true;
            marker.deliveryCreator = "Creator / 制作者";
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
            Texture2D crunch = null;
            if (GeneratedCrunchSupported)
            {
                // Pass a transient optimizer result to NDMF so its own saver creates the container.
                crunch = Track(new Texture2D(2, 2));
                EditorUtility.CopySerialized(CrunchFixture(folder, mode == ProtectionMode.Aggressive), crunch);
                material.SetTexture("_MainTex", crunch);
            }
            root.AddComponent<MeshRenderer>().sharedMaterial = material;
            root.AddComponent<MeshFilter>().sharedMesh = Mesh();
            var audio = CreateNativeAudioFixture(folder + "/Audio.wav", AudioClipLoadType.DecompressOnLoad);
            marker.mergeSynchronizedBlendShapes = true;
            var shapeMesh = Mesh("Upper", "Middle", "Lower");
            Renderer(root, "Face", shapeMesh);
            var motion = Clip("Face", "Upper", "AudioMotion");
            foreach (string shape in new[] { "Middle", "Lower" })
                AnimationUtility.SetEditorCurve(motion, EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer),
                    "blendShape." + shape), AnimationCurve.Linear(0, 0, 1, 50));
            var controller = Controller(root, motion);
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
            if (crunch != null)
                Check(AssetDatabase.IsSubAsset(crunch) && AssetDatabase.GetAssetPath(crunch).Contains("/_assets/"),
                    "NDMF did not persist the generated texture");
            Check(!BuildMetadataInspection.Inspect(root).delivery.Found, "Manual NDMF wrote delivery metadata");
            if (simulateDelivery) SimulateSdkFinish(root, true, () => "Fixture_User");
            else Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK completion failed");
            if (crunch != null) CheckCrunchOutput(crunch, root.GetComponent<MeshRenderer>().sharedMaterial.GetTexture("_MainTex") as Texture2D);
            Check(root.GetComponent<AvatarBuildObfuscator>() == null, "Build marker remained on prefab");
            string prefabPath = folder + "/Avatar.prefab";
            Check(PrefabUtility.SaveAsPrefabAsset(root, prefabPath) != null, "Prefab save failed");
            const string bundleName = "abo-avatar.vrca";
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
                var bundlePath = Path.Combine(destination, bundleName);
                var window = ScriptableObject.CreateInstance<BuildReportWindow>();
                try
                {
                    const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var read = typeof(BuildReportWindow).GetMethod("MeasureBundle", flags);
                    Check((bool)read.Invoke(window, new object[] { 0, bundlePath }), "Local bundle size unavailable");
                    var sizes = (long[])typeof(BuildReportWindow).GetField("bundleSizes", flags).GetValue(window);
                    Check(sizes[0] == File.ReadAllBytes(bundlePath).LongLength && sizes[1] < 0,
                        "Bundle measurement did not read the actual file length");
                    Check(!(bool)read.Invoke(window, new object[] { 1, bundlePath + ".manifest" }) &&
                        !(bool)read.Invoke(window, new object[] { 1, bundlePath + ".missing.vrca" }) && sizes[1] < 0,
                        "Invalid or missing file was measured");
                }
                finally { Object.DestroyImmediate(window); }
                bundle = AssetBundle.LoadFromFile(bundlePath);
                Check(bundle != null, "Windows AssetBundle could not be reopened");
                var prefab = bundle.LoadAsset<GameObject>(prefabPath);
                Check(prefab != null, "Missing avatar prefab");
                instance = Object.Instantiate(prefab);
                var delivery = BuildMetadataInspection.Inspect(instance).delivery;
                if (simulateDelivery)
                    Check(!delivery.Incomplete && !delivery.Conflict && delivery.Containers == 1 && delivery.Materials > 0 &&
                        delivery.Creators.Single() == "Creator / 制作者" && delivery.Accounts.Single() == "Fixture_User",
                        "Delivery metadata changed in the bundle");
                else Check(!delivery.Found, "Local build leaked a delivery name");
                var loadedMenu = instance.GetComponent<VRCAvatarDescriptor>().expressionsMenu;
                var button = loadedMenu.controls.Single();
                Check(button.name == "Outfit" && button.icon != null && button.icon.width == 16,
                    "Menu label or icon lost");
                var loaded = instance.GetComponent<MeshRenderer>().sharedMaterial;
                Check(loaded != null && loaded.GetTexture("_ReflectionColorTex") == button.icon &&
                    loaded.GetTexture("_MatCapBlendMask") == button.icon, "Material masks lost their shared reference");
                if (crunch != null) CheckCrunchOutput(crunch, loaded.GetTexture("_MainTex") as Texture2D);
                var notice = loaded.GetTag(GuardProcessor.NoticeTag, false, "");
                Check(notice.Contains("Resource label: avtr_12345678-1234-1234-1234-123\n") &&
                    !notice.Contains("123456789abc"), "Unexpected public label");
                var animator = instance.GetComponent<Animator>();
                var face = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                Check(face != null && face.sharedMesh.blendShapeCount == 1, "Bundle lost synchronized reduction");
                var clip = animator.runtimeAnimatorController.animationClips.Single();
                foreach (float time in new[] { .25f, .75f })
                {
                    clip.SampleAnimation(instance, time);
                    Check(Mathf.Abs(face.GetBlendShapeWeight(0) - time * 50) < .001f, "Merged curve lost its binding");
                    var expected = new Vector3(.1f, .03f, .02f) * (3 * time * .5f);
                    Check(Vector3.Distance(Baked(face).vertices[0], expected) < .0001f, "Reloaded grouped geometry changed");
                }
                var behaviour = animator.GetBehaviours<VRCAnimatorPlayAudio>().Single();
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
