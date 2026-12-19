// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        public static string RunDependencySnapshots(string output)
        {
            results = new Results(); Directory.CreateDirectory(Folder + "/Fixtures"); AssetDatabase.Refresh();
            Run("Dependency traversal handles cyclic managed data and repeated IDs on separate hosts", ManagedReferenceGraph);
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
                new object[] { root, new GuardSettings(marker), saver, folder + "/Generated", false });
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
