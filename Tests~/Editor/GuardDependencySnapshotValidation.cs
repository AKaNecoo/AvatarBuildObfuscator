// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private static void AnalysisMembership()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = true;
            var processor = new GuardProcessor(root, new GuardSettings(marker), o => Track(o));
            var mesh = Mesh();
            var delta = new Vector3[mesh.vertexCount];
            delta[0] = Vector3.up;
            mesh.AddBlendShapeFrame("Later", 100f, delta, null, null);
            var skin = Renderer(root, "LaterChild", mesh);
            skin.gameObject.SetActive(false);
            var report = processor.Run();
            Check(report.ShapesBefore == mesh.blendShapeCount && report.ShapeTraces.Any(s => s.name == "Later"),
                "Analysis missed the inactive renderer");
            foreach (string field in new[] { "analysisComponents", "analysisSkins", "analysisAnimators" })
                Check(typeof(GuardProcessor).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(processor) == null, "Analysis retained " + field);
        }

        public static string RunDependencySnapshots(string output)
        {
            results = new Results(); Directory.CreateDirectory(Folder + "/Fixtures"); AssetDatabase.Refresh();
            Run("Analysis discovers inactive skins added after construction", AnalysisMembership);
            Run("SDK reads a closed cycle once, four states", () => ClosedSdkGraph(4));
            Run("SDK reads a closed cycle once, 96 states", () => ClosedSdkGraph(96));
            Run("SDK revisits animated textures and events added after an unchanged pass", LateTextureAnimation);
            Run("A saver edit during SDK repair invalidates later native owners", SdkSaverEditsLaterOwner);
            Run("Dense float curves and skinning tables preserve the live asset graph", DenseReferences);
            Run("Dependency traversal handles cyclic managed data and repeated IDs on separate hosts", ManagedReferenceGraph);
            Run("A UV replacement keeps the same full mip cost", () => ResourceUvCosts(false));
            Run("A surviving shared menu copy accounts for the UV increase", () => ResourceUvCosts(true));
            Run("Shared slots and independent textures with equal names stay distinct", SharedTextureCosts);
            Run("Compressed mip costs include the minimum block and do not require readable pixels", CompressedTextureCosts);
            Run("Unsupported textures stay unmeasured and disabled auditing captures nothing", UnknownTextureCosts);
            Run("SDK snapshots distinguish late additions from the obfuscator pass", LateTextureCosts);
            Run("Dependency traversal retains texture slots, object keys, events and additive poses", ClipReferenceGraph);
            foreach (ProtectionMode mode in new[] { ProtectionMode.Conservative, ProtectionMode.Aggressive })
            {
                var selected = mode;
                Run("Audit refreshes changed resource references without modifying them: " + mode, () => SnapshotAudit(selected));
                Run("Public preparation sees resources added after construction and between calls: " + mode, () => SnapshotPreparation(selected));
                Run("NDMF preparation shares imports and captures source provenance: " + mode, () => SnapshotNdmfPreparation(selected));
                foreach (bool audit in new[] { false, true })
                {
                    bool enabled = audit;
                    Run("SDK completion refreshes its graph on every invocation: " + mode + ", audit=" + audit,
                        () => SnapshotCompletion(selected, enabled));
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            string json = JsonUtility.ToJson(results, true); File.WriteAllText(output, json); return json;
        }

        private static int SdkWork(GuardProcessor processor, string name) =>
            (int)typeof(GuardProcessor).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(processor);

        private static void RepeatSdkPass(GuardProcessor processor) =>
            typeof(GuardProcessor).GetMethod("FinishSdkBuild", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(processor, null);

        private static void ClosedSdkGraph(int count)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.renameParameters = marker.renameAnimatorInternals = false;
            // An intentionally retained built-in shader must not force an unrelated
            // native graph through a second walk when every texture slot is empty.
            if (count == 4) root.AddComponent<MeshRenderer>().sharedMaterial =
                Track(new Material(Shader.Find("Unlit/Texture")) { mainTexture = null });
            var clip = Track(new AnimationClip { name = "Shared" });
            var controller = Controller(root, clip);
            var machine = controller.layers[0].stateMachine;
            var first = machine.states[0].state;
            var previous = first;
            for (int i = 1; i < count; i++)
            {
                var next = machine.AddState("State" + i);
                next.motion = clip;
                previous.AddTransition(next);
                previous = next;
            }
            previous.AddTransition(first);
            var processor = new GuardProcessor(root, new GuardSettings(marker), o => Track(o));
            var report = processor.Run();
            int copies = report.CopiedObjects;
            var output = (AnimatorController)root.GetComponent<Animator>().runtimeAnimatorController;
            var states = output.layers[0].stateMachine.states.Select(x => x.state).ToArray();
            Check(output != controller && states.Length == count && states[0].motion != clip &&
                states.All(s => s.motion != null && s.motion == states[0].motion && s.transitions.Length == 1 &&
                    states.Contains(s.transitions[0].destinationState)), "Cycle or shared clip changed");
            for (int i = 0; i < 2; i++)
            {
                RepeatSdkPass(processor);
                // The controller, machine, shared clip and every state and transition
                // are reachable. Increasing the graph must not add second opens.
                Check(SdkWork(processor, "SdkClosedOwners") >= 2 * count + 3 &&
                    SdkWork(processor, "SdkReopenedOwners") == 0 && report.CopiedObjects == copies,
                    "Repeated a serialized walk for an already closed Animator graph");
            }
            Check(first.motion == clip && previous.transitions.Single().destinationState == first,
                "Source cycle was edited");
        }

        private static void LateTextureAnimation()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.renameGameObjects = false;
            root.AddComponent<MeshRenderer>();
            var source = Track(new AnimationClip { name = "Before" });
            Controller(root, source);
            var processor = new GuardProcessor(root, new GuardSettings(marker), o => Track(o));
            processor.Run();
            var copy = root.GetComponent<Animator>().runtimeAnimatorController.animationClips.Single();
            RepeatSdkPass(processor);
            Check(copy != source && SdkWork(processor, "SdkReopenedOwners") == 0, "Missing closed baseline");
            var swap = Track(new Texture2D(4, 4) { name = "Late" });
            var retained = Track(new Texture2D(4, 4) { name = "Late" });
            retained.Apply(false, true);
            var binding = EditorCurveBinding.PPtrCurve("", typeof(MeshRenderer), "material._MainTex");
            AnimationUtility.SetObjectReferenceCurve(copy, binding, new[] {
                new ObjectReferenceKeyframe { time = 0, value = swap },
                new ObjectReferenceKeyframe { time = .5f, value = retained },
                new ObjectReferenceKeyframe { time = 1, value = swap }
            });
            AnimationUtility.SetAnimationEvents(copy, new[] {
                new AnimationEvent { time = .25f, functionName = "Signal", objectReferenceParameter = swap } });
            RepeatSdkPass(processor);
            var frames = AnimationUtility.GetObjectReferenceCurve(copy, binding);
            var replacement = frames[0].value;
            Check(SdkWork(processor, "SdkReopenedOwners") == 1 && frames.Length == 3 &&
                replacement != null && replacement != swap && frames[1].value == retained && frames[2].value == replacement &&
                AnimationUtility.GetAnimationEvents(copy).Single().objectReferenceParameter == replacement,
                "Late keys/events, sharing or retained unreadable texture lost");
            RepeatSdkPass(processor);
            Check(AnimationUtility.GetObjectReferenceCurve(copy, binding)[0].value == replacement &&
                AnimationUtility.GetObjectReferenceCurveBindings(source).Length == 0 &&
                AnimationUtility.GetAnimationEvents(source).Length == 0 && swap.name == "Late" && !retained.isReadable,
                "An SDK pass changed the original clip, source texture or replacement identity");
        }

        private static void SdkSaverEditsLaterOwner()
        {
            var root = Root();
            var original = Track(new AnimationClip { name = "Before" });
            var late = Track(new AnimationClip { name = "After" });
            var controller = Controller(root, original);
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            var input = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
            descriptor.expressionsMenu = input;
            AnimatorState pending = null;
            bool edited = false;
            var processor = new GuardProcessor(root, new GuardSettings(root.GetComponent<AvatarBuildObfuscator>()), o =>
            {
                Track(o);
                if (pending == null || !(o is Texture2D)) return;
                pending.motion = late;
                edited = true;
            });
            processor.Run();
            var output = (AnimatorController)root.GetComponent<Animator>().runtimeAnimatorController;
            pending = output.layers[0].stateMachine.states.Single().state;
            var before = pending.motion;
            var icon = Track(new Texture2D(4, 4));
            descriptor.expressionsMenu.controls.Add(new VRCExpressionsMenu.Control { icon = icon });
            RepeatSdkPass(processor);
            Check(edited && pending.motion != null && pending.motion != before && pending.motion != late &&
                descriptor.expressionsMenu.controls.Single().icon != icon && input.controls.Count == 0 &&
                controller.layers[0].stateMachine.states.Single().state.motion == original,
                "Skipped a saver edit or rewrote a source object");
        }

        private static void ResourceUvCosts(bool shared)
        {
            var fixture = UvFixture();
            var root = fixture.Item1;
            root.GetComponent<AvatarBuildObfuscator>().auditBuild = true;
            var texture = fixture.Item4;
            texture.name = "Pattern";
            if (shared)
            {
                var menu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
                menu.controls.Add(new VRCExpressionsMenu.Control { name = "Icon", icon = texture });
                root.AddComponent<VRCAvatarDescriptor>().expressionsMenu = menu;
            }
            var report = Process(root);
            var input = report.ResourceSnapshots.Single(s => s.stage == "input");
            var output = report.ResourceSnapshots.Single(s => s.stage == "ndmf");
            var source = input.textures.Single(t => t.sourceName == "Pattern");
            var rows = output.textures.Where(t => t.sourceId == source.sourceId).ToArray();
            Check(source.bytes == 340 && source.mipCount == 4 && source.slots == (shared ? 2 : 1) &&
                !source.uv && !source.copy && rows.Length == (shared ? 2 : 1) &&
                rows.Count(t => t.uv) == 1 && rows.All(t => t.copy && t.slots == 1 && t.sourceName == "Pattern") &&
                rows.Select(t => t.textureId).Distinct().Count() == rows.Length, "Wrong UV lineage or reference count");
            Check(output.uvBytes == 340 && output.knownTextureBytes - input.knownTextureBytes == (shared ? 340 : 0) &&
                output.textures.Count == report.OutputTextures && texture.name == "Pattern" && fixture.Item3.mainTexture == texture,
                "Rotated texture allocation was confused with growth or changed the source");
        }

        private static void SharedTextureCosts()
        {
            var root = Root();
            root.GetComponent<AvatarBuildObfuscator>().auditBuild = true;
            var first = Track(new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "Shared" });
            var second = Track(new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "Shared" });
            var menu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
            foreach (var image in new[] { first, second, first })
                menu.controls.Add(new VRCExpressionsMenu.Control { icon = image, subMenu = menu });
            root.AddComponent<VRCAvatarDescriptor>().expressionsMenu = menu;
            var report = Process(root);
            var stages = JsonUtility.FromJson<GuardReport>(JsonUtility.ToJson(report)).ResourceSnapshots;
            Check(report.ResourceSnapshotVersion == 1 && stages.Count == 2, "Resource views did not survive JSON");
            foreach (var stage in stages)
            {
                var rows = stage.textures.Where(t => t.sourceName == "Shared").ToArray();
                Check(rows.Length == 2 && rows.Sum(t => t.bytes) == 128 && rows.Sum(t => t.slots) == 3 &&
                    rows[0].sourceId != rows[1].sourceId, "Shared references counted as separate images or names used as keys");
            }
        }

        private static void CompressedTextureCosts()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = true; marker.renameAssets = false;
            var mesh = Renderer(root, "Prop", Mesh());
            var image = Track(new Texture2D(8, 8, TextureFormat.DXT1, true) { name = "Opaque" });
            image.Apply(false, true);
            mesh.sharedMaterial = Track(new Material(Shader.Find("Unlit/Texture")) { mainTexture = image });
            var report = Process(root);
            var row = report.ResourceSnapshots.Single(s => s.stage == "ndmf").textures.Single(t => t.sourceName == "Opaque");
            Check(!image.isReadable && row.bytes == 56 && row.mipCount == 4 && row.format == "DXT1" &&
                row.graphicsFormat.Length > 0, "Unexpected DXT1 payload " + row.bytes + " or source changed");
        }

        private static void UnknownTextureCosts()
        {
            foreach (bool audit in new[] { true, false })
            {
                var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
                marker.auditBuild = audit; marker.renameAssets = false;
                var rt = Track(new RenderTexture(16, 16, 0));
                Renderer(root, "Prop", Mesh()).sharedMaterial =
                    Track(new Material(Shader.Find("Unlit/Texture")) { mainTexture = rt });
                var report = Process(root);
                if (!audit)
                    Check(report.ResourceSnapshotVersion == 0 && report.ResourceSnapshots.Count == 0, "Unexpected resource audit");
                else
                    Check(report.ResourceSnapshots.All(s => s.unknownTextures == 1 && s.textures.Single().bytes < 0 &&
                        s.knownTextureBytes == 0), "Unknown format was treated as a measured zero");
            }
        }

        private static void LateTextureCosts()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = true;
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            descriptor.expressionsMenu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
            var report = Process(root);
            var image = Track(new Texture2D(8, 4, TextureFormat.RGBA32, false) { name = "Later" });
            descriptor.expressionsMenu.controls.Add(new VRCExpressionsMenu.Control { name = "Icon", icon = image });
            Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "Completion failed");
            var snapshots = report.ResourceSnapshots;
            Check(snapshots.Select(s => s.stage).SequenceEqual(new[] { "input", "ndmf", "sdk-input", "sdk" }) &&
                snapshots.Take(2).All(s => s.textures.All(t => t.sourceName != "Later")), "Late texture leaked into earlier stages");
            var late = snapshots[2].textures.Single(t => t.sourceName == "Later");
            var output = snapshots[3].textures.Single(t => t.sourceName == "Later");
            Check(!late.copy && output.copy && output.sourceId == late.sourceId && late.textureId != output.textureId &&
                snapshots[2].knownTextureBytes == snapshots[3].knownTextureBytes &&
                snapshots[2].knownTextureBytes - snapshots[1].knownTextureBytes == 128, "Late allocation misattributed");
        }

        private static Texture2D SnapshotTexture(string folder, string name)
        {
            var texture = Track(new Texture2D(4, 4, TextureFormat.RGBA32, false));
            texture.SetPixels(Enumerable.Repeat(new Color(.2f, .4f, .6f, .8f), 16).ToArray()); texture.Apply();
            string path = folder + "/" + name + ".png"; File.WriteAllBytes(path, texture.EncodeToPNG());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static string SnapshotFolder()
        {
            string folder = Folder + "/Fixtures/Snapshot_" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(folder + "/Generated"); AssetDatabase.Refresh(); return folder;
        }

        private static UnityEngine.Object[] SnapshotGraph(GameObject root) =>
            (UnityEngine.Object[])typeof(BuildMetadataInspection).GetMethod("Dependencies",
                BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { root });

        private static void ManagedReferenceGraph()
        {
            var root = Root();
            var first = Track(new Texture2D(2, 2));
            var second = Track(new Texture2D(2, 2));
            foreach (var image in new[] { first, second })
            {
                var driver = root.AddComponent<UnknownShapeDriver>();
                driver.graph = new UnknownShapeDriver.Link { next = new UnknownShapeDriver.Link { image = image } };
                driver.graph.next.next = driver.graph;
                UnityEngine.Serialization.ManagedReferenceUtility.SetManagedReferenceIdForObject(driver, driver.graph, 101);
                UnityEngine.Serialization.ManagedReferenceUtility.SetManagedReferenceIdForObject(driver, driver.graph.next, 102);
            }
            var graph = SnapshotGraph(root);
            Check(graph.Count(x => x == first) == 1 && graph.Count(x => x == second) == 1, "Nested managed asset lost");
            var report = Process(root);
            Check(report != null && root.GetComponents<UnknownShapeDriver>().All(d =>
                d.graph.next.next == d.graph && d.graph.next.image != null), "Managed link changed");
        }

        private static void DenseReferences()
        {
            var root = Root();
            var skin = Renderer(root, "Skin", Mesh());
            var chain = Enumerable.Range(0, 64).Select(i => new GameObject("Bone" + i).transform).ToArray();
            for (int i = 0; i < chain.Length; i++) chain[i].SetParent(i == 0 ? root.transform : chain[i - 1], false);
            skin.bones = chain;
            var image = Track(new Texture2D(4, 4));
            var m = Track(new Material(Shader.Find("Unlit/Texture")));
            m.mainTexture = image;
            skin.sharedMaterial = m;
            var swap = Track(new Material(m));
            var clip = Track(new AnimationClip());
            for (int i = 0; i < 64; i++)
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Skin", typeof(SkinnedMeshRenderer),
                    "blendShape.expression" + i), AnimationCurve.Linear(0, 0, 1, 100));
            var binding = EditorCurveBinding.PPtrCurve("Skin", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(clip, binding, new[] { new ObjectReferenceKeyframe { value = swap } });
            var evt = Track(new Texture2D(2, 2));
            AnimationUtility.SetAnimationEvents(clip, new[] { new AnimationEvent { time = .2f,
                functionName = "Signal", objectReferenceParameter = evt } });
            Controller(root, clip);
            var first = SnapshotGraph(root);
            foreach (var asset in new UnityEngine.Object[] { skin.sharedMesh, m, image, swap, clip, evt })
                Check(first.Count(o => o == asset) == 1, "Lost a live asset near a numeric table");
            AnimationUtility.SetObjectReferenceCurve(clip, binding, null);
            var next = SnapshotGraph(root);
            Check(!next.Contains(swap) && next.Contains(evt) && next.Contains(image), "Stale object binding after edit");
            Check(skin.bones.SequenceEqual(chain) && AnimationUtility.GetCurveBindings(clip).Length == 64, "Changed live inputs");
        }

        private static void ClipReferenceGraph()
        {
            var root = Root();
            var texture = Track(new Texture2D(2, 2));
            var material = Track(new Material(Shader.Find("Unlit/Texture")));
            material.mainTexture = texture;
            var other = Track(new Texture2D(2, 2));
            var pose = Track(new AnimationClip { name = "ReferencePose" });
            var clip = Clip(new string('x', 256), "LongName");
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.additiveReferencePoseClip = pose;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Body", typeof(SkinnedMeshRenderer),
                "m_Materials.Array.data[0]"), new[] { new ObjectReferenceKeyframe { time = 0, value = material } });
            AnimationUtility.SetAnimationEvents(clip, new[] {
                new AnimationEvent { time = .25f, functionName = "Signal", objectReferenceParameter = other } });
            Controller(root, clip);
            var graph = SnapshotGraph(root);
            foreach (var asset in new UnityEngine.Object[] { clip, pose, material, texture, other, material.shader })
                Check(graph.Count(x => x == asset) == 1, "Missing or duplicate reference: " + asset.GetType().Name);
        }

        private static void SnapshotAudit(ProtectionMode mode)
        {
            string folder = SnapshotFolder();
            var first = SnapshotTexture(folder, "First"); var second = SnapshotTexture(folder, "Later");
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.mode = mode; marker.auditBuild = true;
            marker.renameAssets = false; marker.renameGameObjects = false;
            var menu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>()); menu.name = "OriginalMenu";
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "Visible", icon = first, subMenu = menu });
            root.AddComponent<VRCAvatarDescriptor>().expressionsMenu = menu;
            var processor = new GuardProcessor(root, new GuardSettings(marker), x => Track(x));
            var report = processor.Run();
            int initial = report.OutputTextures; string sourceBefore = EditorJsonUtility.ToJson(first);
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "Late visible", icon = second });
            string menuBefore = EditorJsonUtility.ToJson(menu);
            processor.AuditOutput("changed-graph");
            Check(report.OutputTextures == initial + 1 && report.AuditEntries.Any(e => e.type == "Texture2D" && e.name == second.name),
                "Audit missed a resource introduced after the earlier snapshot");
            Check(report.AuditEntries.Single(e => e.type == "Texture2D" && e.name == second.name).sourceGlobalId ==
                GlobalObjectId.GetGlobalObjectIdSlow(second).ToString(), "Batched audit changed a persistent source identifier");
            Check(report.Timings.Any(t => t.Stage == "output-audit" && t.Seconds >= 0), "Output audit timing is missing");
            var entries = report.AuditEntries.Select(e => JsonUtility.ToJson(e)).ToArray();
            processor.AuditOutput("repeated-graph");
            Check(report.ResourceSnapshots.Select(s => s.stage).SequenceEqual(new[] { "input", "ndmf" }) &&
                report.ResourceSnapshots[1].textures.Count == report.ResourceSnapshots[0].textures.Count + 1,
                "Refreshing the output duplicated a stage or replaced the input");
            Check(entries.SequenceEqual(report.AuditEntries.Select(e => JsonUtility.ToJson(e))), "Unchanged graph produced different audit entries");
            Check(EditorJsonUtility.ToJson(menu) == menuBefore && EditorJsonUtility.ToJson(first) == sourceBefore &&
                menu.controls[0].icon == first && menu.controls[1].icon == second && menu.controls[0].subMenu == menu,
                "Read-only auditing changed resources or cyclic/shared references");
        }

        private static void SnapshotNdmfPreparation(ProtectionMode mode)
        {
            string folder = SnapshotFolder();
            var first = SnapshotTexture(folder, "Shared");
            var late = SnapshotTexture(folder, "Late");
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mode = mode;
            marker.auditBuild = true;
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            var menu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>());
            descriptor.expressionsMenu = menu;
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "First", icon = first, subMenu = menu });
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "Shared", icon = first });
            Action<UnityEngine.Object> saver = value => Track(value);
            var prepare = typeof(GuardProcessor).GetMethod("PrepareNdmfBuild", BindingFlags.Static | BindingFlags.NonPublic);
            var processor = (GuardProcessor)prepare.Invoke(null,
                new object[] { root, new GuardSettings(marker), saver, folder + "/Generated", BuildTarget.NoTarget });
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "Added after preparation", icon = late });
            processor.PrepareImportedAssets(folder + "/Generated");
            var report = processor.Run();
            var controls = descriptor.expressionsMenu.controls;
            Check(report.ImportedTextureCopies == 2 && controls[0].icon == controls[1].icon &&
                controls[0].icon != first && controls[2].icon != late && controls[0].subMenu == descriptor.expressionsMenu,
                "A shared source was duplicated or a later resource was missed");
            Check(report.Timings.Count(t => t.Stage == "source-audit") == 1 && report.Timings.Count(t => t.Stage == "imports") == 2,
                "Source capture or fresh public import timing is missing");
            Check(menu.controls[0].icon == first && menu.controls[2].icon == late, "Source menu changed");
        }

        private static void SnapshotPreparation(ProtectionMode mode)
        {
            string folder = SnapshotFolder(); var first = SnapshotTexture(folder, "First"); var second = SnapshotTexture(folder, "Later");
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.mode = mode;
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            var menu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>()); descriptor.expressionsMenu = menu;
            var processor = new GuardProcessor(root, new GuardSettings(marker), x => Track(x));
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "First", icon = first });
            processor.PrepareImportedAssets(folder + "/Generated");
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "Second", icon = second });
            menu.controls.Add(new VRCExpressionsMenu.Control { name = "Shared", icon = first });
            processor.PrepareImportedAssets(folder + "/Generated"); var report = processor.Run();
            var copy = descriptor.expressionsMenu;
            Check(report.ImportedTextureCopies == 2 && copy.controls[0].icon != first && copy.controls[1].icon != second &&
                copy.controls[0].icon == copy.controls[2].icon && copy.controls.All(c => UsernameNameGenerator.IsGeneratedName(c.icon.name)),
                "Public preparation reused an obsolete snapshot or lost texture sharing");
            Check(menu.controls[0].icon == first && menu.controls[1].icon == second, "Source menu changed");
        }

        private static void SnapshotCompletion(ProtectionMode mode, bool audit)
        {
            string folder = SnapshotFolder(); var first = SnapshotTexture(folder, "LateOne"); var second = SnapshotTexture(folder, "LateTwo");
            var inputs = new[] { first, second };
            var bytes = inputs.Select(t => File.ReadAllBytes(AssetDatabase.GetAssetPath(t))).ToArray();
            var metas = inputs.Select(t => File.ReadAllBytes(AssetDatabase.GetAssetPath(t) + ".meta")).ToArray();
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.mode = mode; marker.auditBuild = audit;
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            var menu = Track(ScriptableObject.CreateInstance<VRCExpressionsMenu>()); descriptor.expressionsMenu = menu;
            var processor = new GuardProcessor(root, new GuardSettings(marker), x => Track(x));
            processor.PrepareImportedAssets(folder + "/Generated"); var report = processor.Run(); var copy = descriptor.expressionsMenu;
            var finish = typeof(GuardProcessor).GetMethod("FinishSdkBuild", BindingFlags.Instance | BindingFlags.NonPublic);
            for (int i = 0; i < inputs.Length; i++)
            {
                copy.controls.Add(new VRCExpressionsMenu.Control { name = "Visible " + i, icon = inputs[i], subMenu = copy });
                finish.Invoke(processor, null);
                Check(report.ImportedTextureCopies == i + 1 && copy.controls[i].icon != inputs[i] &&
                    UsernameNameGenerator.IsGeneratedName(copy.controls[i].icon.name), "A later SDK invocation missed its new resource");
                Check(!audit || report.OutputTextures == i + 1 && !report.AuditEntries.Any(e => e.category == "source-resource-reference" && e.type == "Texture2D"),
                    "Final audit used a pre-rewrite snapshot or classified copied textures as sources");
            }
            var copies = copy.controls.Select(c => c.icon).ToArray(); finish.Invoke(processor, null);
            foreach (string stage in new[] { "sdk-owned-references", "sdk-metadata", "sdk-save" })
                Check(report.Timings.Count(t => t.Stage == stage && t.Seconds >= 0) == 3, "Missing SDK timing: " + stage);
            Check(report.ImportedTextureCopies == 2 && copies.SequenceEqual(copy.controls.Select(c => c.icon)) &&
                copy.controls.All(c => c.subMenu == copy) && menu.controls.Count == 0, "Repeated completion changed output identity or the source menu");
            for (int i = 0; i < inputs.Length; i++)
                Check(bytes[i].SequenceEqual(File.ReadAllBytes(AssetDatabase.GetAssetPath(inputs[i]))) &&
                    metas[i].SequenceEqual(File.ReadAllBytes(AssetDatabase.GetAssetPath(inputs[i]) + ".meta")), "Source texture/importer changed");
        }
    }
}
