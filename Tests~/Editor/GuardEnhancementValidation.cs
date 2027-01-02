// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.IO;
using System.Linq;
using AvatarTools.Obfuscation.Editor;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        public static string RunEnhanced(string output)
        {
            Directory.CreateDirectory(Folder + "/Fixtures"); AssetDatabase.Refresh();
            results = new Results();
            RunRigidAccessories();
            foreach (string scenario in new[] { "default", "uv", "mask", "compile", "animated", "material", "mesh",
                         "shared", "block", "indexed", "fur", "fur-default", "fur-animated" })
                Run("Vertex ID guard: " + scenario, () => VertexIdGuard(scenario));
            Run("New defaults enable audit/randomization/notice, keep experiments off", NewDefaults);
            Run("Random builds differ without mutating source settings", RandomBuilds);
            Run("Deterministic builds keep names and fingerprint repeatable", RepeatableBuilds);
            Run("Authorization tags isolate source material even with asset naming off", MetadataIsolation);
            Run("Disabling metadata adds no declaration or fingerprint objects", MetadataDisabled);
            Run("Fingerprint-only builds carry no authorization claim", FingerprintOnly);
            Run("Notice-only builds use one independent named metadata subtree", NoticeOnly);
            Run("Metadata subtree preserves original objects in both protection modes", MetadataSubtreeIsolation);
            Run("SDK completion audit sees later source references and names", LateAudit);
            Run("Animated zero-delta shapes and curves are removed with source isolation", () => EmptyShape(false, false));
            Run("Multiple zero-delta frames can be removed", () => EmptyShape(true, false));
            Run("Normal-only deltas remain meaningful", () => EmptyShape(false, true));
            Run("Tiny nonzero deltas are never approximated to zero", TinyShape);
            Run("Native viseme zero shapes retain their contracts", NativeEmptyShape);
            Run("Manual zero shapes and SDK proxy-bound shapes retain names", PreservedEmptyShapes);
            Run("An Animator parameter with a shape-like name survives zero pruning", ShapeLikeAnimatorParameter);
            Run("Removing zero-weight shapes preserves split vertex streams", PreserveSplitStreams);
            Run("Vertex shuffling keeps the original seeded block order", SeededVertexOrder);
            Run("Vertex reordering preserves packed streams, base vertices and submesh bounds", ReorderedStreams);
            Run("Vertex and palette remaps preserve variable weights across distinct skeletons", () => ReorderedSharedSkin(false, true));
            Run("Compact palettes preserve sparse weights and sharing without any shuffle or asset naming", () => ReorderedSharedSkin(true, false));
            Run("Compact palettes compose with vertex and bone shuffling", () => ReorderedSharedSkin(true, true));
            Run("Unused trailing slots can be trimmed down to slot zero", () => CompactTwoSlots(false));
            Run("Padding and the only weighted slot need no copy", () => CompactTwoSlots(true));
            Run("Explicit zero-weight indices are still referenced", ExplicitZeroWeight);
            Run("Comparison checks compacted palettes against the original referenced slots", CompareCompactSkin);
            foreach (var scenario in new[] { "manual", "excluded", "ambiguous", "swap", "static", "cloth", "incomplete", "unknown", "shader" })
                Run("Shared palette compaction guard: " + scenario, () => CompactSkinGuard(scenario));
            Run("Invalid skinning tables remain ineligible for palette remapping", InvalidPaletteWeights);
            RunSkinnedAccessories();
            Run("Synchronized groups retain independent curves in Conservative", () => SynchronizedGroups(ProtectionMode.Conservative));
            Run("Synchronized groups retain independent curves in Aggressive", () => SynchronizedGroups(ProtectionMode.Aggressive));
            Run("Shared clips obey each Animator root and excluded renderer", ScopedSynchronizedShapes);
            Run("Experimental merging retains protected MMD tables", ProtectedSynchronizedShapes);
            Run("Equal dynamic curves merge without changing sampled geometry", () => SynchronizedShapes("equal"));
            Run("Different initial weights prevent dynamic merging", () => SynchronizedShapes("weights"));
            Run("Different animation curves prevent dynamic merging", () => SynchronizedShapes("curves"));
            Run("A missing curve in another state prevents dynamic merging", () => SynchronizedShapes("missing"));
            Run("Native driven shapes never merge", () => SynchronizedShapes("native"));
            Run("Manually preserved shapes never merge", () => SynchronizedShapes("manual"));
            foreach (var wrap in new[] { TextureWrapMode.Repeat, TextureWrapMode.Clamp, TextureWrapMode.Mirror })
            {
                var mode = wrap;
                Run("UV texture rotation preserves GPU output and mips: " + wrap, () => UvRotation(mode));
            }
            Run("Custom shaders retain UV/texture data", () => UvUnsupported("shader"));
            Run("Unreadable textures retain UV/texture data", () => UvUnsupported("unreadable"));
            Run("Animated material coordinates prevent UV rotation", () => UvUnsupported("animation"));
            Run("Material sharing across different meshes prevents UV rotation", () => UvUnsupported("sharing"));
            Run("MirrorOnce sampling remains unchanged", () => UvUnsupported("mirror-once"));
            Run("Renderer property-block coordinates prevent UV rotation", () => UvUnsupported("property-block"));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(output, JsonUtility.ToJson(results, true));
            return JsonUtility.ToJson(results, true);
        }

        private static void NewDefaults()
        {
            var marker = Track(new GameObject("Defaults")).AddComponent<AvatarBuildObfuscator>();
            Check(marker.randomizeEachBuild && marker.auditBuild && marker.pruneEmptyBlendShapes && marker.embedOwnershipNotice && marker.embedBuildFingerprint, "New protections default off");
            Check(!marker.experimentalUvTransform && !marker.mergeSynchronizedBlendShapes, "Experiments default on");
            Check(marker.rightsHolder == "" && marker.rightsContact == "", "Invented owner/contact");
        }

        private static void RandomBuilds()
        {
            var a = Root(); var b = Root();
            var ma = a.GetComponent<AvatarBuildObfuscator>(); var mb = b.GetComponent<AvatarBuildObfuscator>();
            ma.randomizeEachBuild = mb.randomizeEachBuild = true;
            var ra = Renderer(a, "Body", Mesh("A")); var rb = Renderer(b, "Body", Mesh("A"));
            string before = EditorJsonUtility.ToJson(ma);
            var ar = Process(a); var br = Process(b);
            Check(ra.sharedMesh.name != rb.sharedMesh.name && ar.BuildFingerprint != br.BuildFingerprint, "Build salt ignored");
            Check(EditorJsonUtility.ToJson(ma) == before, "Build wrote a seed into the source component");
        }

        private static void RepeatableBuilds()
        {
            var a = Root(); var b = Root(); var ra = Renderer(a, "Body", Mesh("A")); var rb = Renderer(b, "Body", Mesh("A"));
            var ar = Process(a); var br = Process(b);
            Check(ra.sharedMesh.name == rb.sharedMesh.name && ar.BuildFingerprint == br.BuildFingerprint, "Deterministic mode varies");
        }

        private static void MetadataIsolation()
        {
            var root = Root(); var r = Renderer(root, "Body", Mesh());
            var source = Track(new Material(Shader.Find("Unlit/Color")) { name = "Original material" }); r.sharedMaterial = source;
            var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.renameAssets = false;
            marker.embedOwnershipNotice = marker.embedBuildFingerprint = true;
            marker.rightsHolder = "Example holder"; marker.rightsContact = "https://example.org";
            marker.userName = "avtr_12345678-1234-1234-1234-123456789abc";
            marker.usageRestrictions = "No redistribution";
            var report = Process(root); var copy = r.sharedMaterial;
            Check(copy != source && source.GetTag(GuardProcessor.NoticeTag, false, "") == "", "Source material tagged");
            string notice = copy.GetTag(GuardProcessor.NoticeTag, false, "");
            Check(notice.Contains(OwnershipNotice.Chinese) && notice.Contains(OwnershipNotice.English) && notice.Contains(OwnershipNotice.Japanese), "Three-language declaration missing");
            Check(notice.Contains("Example holder") && notice.Contains("No redistribution") && notice.Contains("has not verified"), "Owner declaration misrepresented");
            Check(notice.Contains("Resource label: " + marker.userName.Substring(0, 32) + "\n") &&
                !notice.Contains(marker.userName), "Notice discloses more than the public name prefix");
            Check(copy.GetTag(GuardProcessor.FingerprintTag, false, "") == report.BuildFingerprint, "Material fingerprint missing");
            Check(root.GetComponentsInChildren<Transform>(true).Any(t => t.name.Contains(report.BuildFingerprint)), "Hierarchy fingerprint missing");
            Check(!notice.Contains("Assets/") && !notice.Contains("Library/"), "Private source map leaked");
        }

        private static void MetadataDisabled()
        {
            var root = Root(); Renderer(root, "Body", Mesh()); Process(root);
            Check(root.GetComponentsInChildren<Transform>(true).Length == 2, "Unexpected metadata objects");
        }

        private static void FingerprintOnly()
        {
            var root = Root(); root.GetComponent<AvatarBuildObfuscator>().embedBuildFingerprint = true;
            Renderer(root, "Body", Mesh()); Process(root);
            var fingerprint = root.GetComponentsInChildren<Transform>(true).Single(t => t.name.StartsWith("BUILD_FINGERPRINT_", StringComparison.Ordinal));
            Check(root.GetComponentsInChildren<Transform>(true).Length == 4 && fingerprint.parent.parent == root.transform &&
                UsernameNameGenerator.IsGeneratedName(fingerprint.parent.name) &&
                !root.GetComponentsInChildren<Transform>(true).Any(t => t.name.Contains("AUTHORIZATION_NOTICE")), "Notice added despite being disabled");
        }

        private static void NoticeOnly()
        {
            var root = Root(); root.GetComponent<AvatarBuildObfuscator>().embedOwnershipNotice = true;
            Renderer(root, "Body", Mesh()); Process(root);
            var notice = root.GetComponentsInChildren<Transform>(true).Single(t => t.name == OwnershipNotice.Chinese);
            Check(root.GetComponentsInChildren<Transform>(true).Length == 6 && notice.parent.parent == root.transform &&
                notice.parent.childCount == 3 && UsernameNameGenerator.IsGeneratedName(notice.parent.name), "Notice container missing or extra fingerprint added");
        }

        private static void MetadataSubtreeIsolation()
        {
            foreach (var mode in new[] { ProtectionMode.Conservative, ProtectionMode.Aggressive })
                foreach (bool rename in new[] { false, true })
                {
                    var source = Root(); var marker = source.GetComponent<AvatarBuildObfuscator>();
                    marker.renameGameObjects = rename; marker.embedOwnershipNotice = marker.embedBuildFingerprint = true;
                    marker.rightsHolder = "Example holder"; marker.auditBuild = true;
                    var sourceRenderer = Renderer(source, "Body", Mesh());
                    sourceRenderer.transform.localPosition = new Vector3(1, 2, 3);
                    sourceRenderer.transform.localRotation = Quaternion.Euler(5, 15, 25);
                    sourceRenderer.transform.localScale = new Vector3(.8f, 1.2f, 1);
                    string sourceSettings = EditorJsonUtility.ToJson(marker);
                    var build = Track(Object.Instantiate(source)); var renderer = build.GetComponentInChildren<SkinnedMeshRenderer>();
                    var position = renderer.transform.localPosition; var rotation = renderer.transform.localRotation; var scale = renderer.transform.localScale;
                    var report = Process(build, mode);
                    var english = build.GetComponentsInChildren<Transform>(true).Single(t => t.name.StartsWith("AUTHORIZATION_NOTICE: ", StringComparison.Ordinal));
                    var container = english.parent;
                    Check(container.parent == build.transform && UsernameNameGenerator.IsGeneratedName(container.name) &&
                        container.name.StartsWith("Synthetic_User_", StringComparison.Ordinal) && container.childCount == 5, "Metadata is not grouped beneath an ordinary generated name");
                    Check(build.transform.childCount == 2 && container != renderer.transform && container.localPosition == Vector3.zero &&
                        container.localRotation == Quaternion.identity && container.localScale == Vector3.one, "Container alters functional hierarchy or transforms");
                    var leaves = container.GetComponentsInChildren<Transform>(true);
                    Check(leaves.All(t => t.GetComponents<Component>().Length == 1) && leaves.All(t => t.gameObject.hideFlags == HideFlags.None), "Metadata has runtime components or unsafe hide flags");
                    Check(leaves.Any(t => t.name == OwnershipNotice.Chinese) && leaves.Any(t => t.name == OwnershipNotice.Japanese) &&
                        leaves.Any(t => t.name == "BUILD_FINGERPRINT_" + report.BuildFingerprint) && leaves.Any(t => t.name == "DECLARED_RIGHTS_HOLDER: Example holder"), "Readable metadata lost");
                    Check(renderer.transform.parent == build.transform && renderer.transform.localPosition == position && renderer.transform.localRotation == rotation &&
                        renderer.transform.localScale == scale && source.transform.childCount == 1 && sourceRenderer.name == "Body" &&
                        EditorJsonUtility.ToJson(marker) == sourceSettings, "Source or functional object modified");
                    Check(!report.AuditEntries.Any(e => e.category == "retained-object-name" && leaves.Any(t =>
                        AnimationUtility.CalculateTransformPath(t, build.transform) == e.path)), "Intentional metadata misreported as a retained original name");
                }
        }

        private static void LateAudit()
        {
            string path = Folder + "/Fixtures/EnhancedSource.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null) { material = new Material(Shader.Find("Unlit/Color")); AssetDatabase.CreateAsset(material, path); }
            AssetDatabase.SaveAssetIfDirty(material); var bytes = File.ReadAllBytes(path);
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.auditBuild = true;
            var r = Renderer(root, "Body", Mesh()); r.sharedMaterial = material;
            var report = Process(root); Check(report.AuditStage == "ndmf-pass", "Wrong manual audit stage");
            r.name = "Body"; r.sharedMaterial = material;
            new BuildAuditCompletion().OnPreprocessAvatar(root);
            Check(report.AuditStage == "sdk-preprocess" && r.sharedMaterial != material &&
                UsernameNameGenerator.IsGeneratedName(r.sharedMaterial.name) &&
                !report.AuditEntries.Any(e => e.category == "source-resource-reference" && e.path == path), "Late material was not completed before audit");
            Check(report.AuditEntries.Any(e => e.category == "retained-object-name" && e.name == "Body"), "Late original name invisible");
            AssetDatabase.SaveAssetIfDirty(material); Check(bytes.SequenceEqual(File.ReadAllBytes(path)), "Audit changed source bytes");
        }

        private static Mesh ZeroMesh(bool multiple, Vector3 normal, Vector3 position)
        {
            var mesh = Mesh();
            if (multiple) mesh.AddBlendShapeFrame("Empty", 50, Enumerable.Repeat(position, 3).ToArray(), Enumerable.Repeat(normal, 3).ToArray(), new Vector3[3]);
            mesh.AddBlendShapeFrame("Empty", 100, Enumerable.Repeat(position, 3).ToArray(), Enumerable.Repeat(normal, 3).ToArray(), new Vector3[3]);
            return mesh;
        }

        private static void EmptyShape(bool multiple, bool normalOnly)
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.pruneEmptyBlendShapes = true; marker.freezeUnusedBlendShapes = false;
            var mesh = ZeroMesh(multiple, normalOnly ? Vector3.up * .1f : Vector3.zero, Vector3.zero);
            var r = Renderer(root, "Body", mesh); var clip = Clip("Body", "Empty"); Controller(root, clip);
            var before = Baked(r).vertices; var report = Process(root);
            Check(r.sharedMesh.blendShapeCount == (normalOnly ? 1 : 0), "Wrong zero-delta decision");
            Check(report.PrunedEmptyShapes == (normalOnly ? 0 : 1) && report.RemovedEmptyShapeCurves == (normalOnly ? 0 : 1)
                && report.RemovedMergedShapeCurves == 0, "Wrong prune count");
            Check(AnimationUtility.GetCurveBindings(root.GetComponent<Animator>().runtimeAnimatorController.animationClips.Single()).Length == (normalOnly ? 1 : 0), "Curve removal differs from shape removal");
            Check(mesh.blendShapeCount == 1 && AnimationUtility.GetCurveBindings(clip).Length == 1, "Source shape/curve changed");
            Check(Difference(before, Baked(r).vertices) < 1e-7f, "Pruning changed positions");
        }

        private static void TinyShape()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.pruneEmptyBlendShapes = true; marker.freezeUnusedBlendShapes = false;
            var source = ZeroMesh(false, Vector3.zero, Vector3.right * .0001f);
            var delta = new Vector3[3]; source.GetBlendShapeFrameVertices(0, 0, delta, new Vector3[3], new Vector3[3]);
            Check(delta.Any(v => v.x != 0), "Native mesh API discarded the test input before processing");
            var r = Renderer(root, "Body", source);
            Check(Process(root).PrunedEmptyShapes == 0 && r.sharedMesh.blendShapeCount == 1, "Nonzero data lost");
        }

        private static void NativeEmptyShape()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.pruneEmptyBlendShapes = true;
            var r = Renderer(root, "Body", ZeroMesh(false, Vector3.zero, Vector3.zero));
            var d = root.AddComponent<VRCAvatarDescriptor>(); d.lipSync = VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.VisemeBlendShape;
            d.VisemeSkinnedMesh = r; d.VisemeBlendShapes = new[] { "Empty" };
            Check(Process(root).PrunedEmptyShapes == 0 && r.sharedMesh.blendShapeCount == 1, "Viseme contract removed");
            Check(r.sharedMesh.GetBlendShapeIndex(d.VisemeBlendShapes[0]) >= 0, "Viseme rename stale");
        }

        private static void PreservedEmptyShapes()
        {
            foreach (bool proxy in new[] { false, true })
            {
                var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.pruneEmptyBlendShapes = true;
                var r = Renderer(root, "Body", ZeroMesh(false, Vector3.zero, Vector3.zero));
                if (proxy) Controller(root, Clip("Body", "Empty", "proxy_Fixed"));
                else marker.preserveBlendShapes = new[] { "Empty" };
                Check(Process(root).PrunedEmptyShapes == 0 && r.sharedMesh.GetBlendShapeIndex("Empty") == 0, "Preserved contract changed");
            }
        }

        private static void ShapeLikeAnimatorParameter()
        {
            const string name = "blendShape.Decoy";
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.pruneEmptyBlendShapes = true;
            marker.renameParameters = true;
            var mesh = Mesh();
            mesh.AddBlendShapeFrame("Decoy", 100, new Vector3[3], null, null);
            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            var clip = Track(new AnimationClip { name = "DriveParameter" });
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), name),
                AnimationCurve.Linear(0, 0, 1, 1));
            var controller = Controller(root, clip);
            controller.AddParameter(name, AnimatorControllerParameterType.Float);
            var report = Process(root);
            var output = (UnityEditor.Animations.AnimatorController)root.GetComponent<Animator>().runtimeAnimatorController;
            var copied = output.animationClips.Single();
            var bindings = AnimationUtility.GetCurveBindings(copied);
            Check(report.PrunedEmptyShapes == 1 && renderer.sharedMesh.blendShapeCount == 0, "Empty mesh shape remained");
            Check(bindings.Length == 1 && bindings[0].type == typeof(Animator) &&
                bindings[0].propertyName == output.parameters.Single().name &&
                Mathf.Approximately(AnimationUtility.GetEditorCurve(copied, bindings[0]).Evaluate(.5f), .5f),
                "A parameter curve was mistaken for a mesh shape");
            Check(mesh.blendShapeCount == 1 && controller.parameters.Single().name == name &&
                AnimationUtility.GetCurveBindings(clip).Single().propertyName == name, "Original parameter graph changed");
        }

        private static void PreserveSplitStreams()
        {
            var root = Root();
            var source = Track(new Mesh());
            source.SetVertexBufferParams(3,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3, 1),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4, 2));
            source.SetVertexBufferData(new[] { Vector3.zero, Vector3.up, Vector3.right }, 0, 0, 3, 0);
            source.SetVertexBufferData(Enumerable.Repeat(Vector3.forward, 3).ToArray(), 0, 0, 3, 1);
            source.SetVertexBufferData(new uint[] { 1234, 5678, 9000 }, 0, 0, 3, 2);
            source.triangles = new[] { 0, 1, 2 };
            source.AddBlendShapeFrame("Unused", 100, new[] { Vector3.up, Vector3.right, Vector3.zero }, null, null);
            var renderer = Renderer(root, "Clothes", source);
            var report = Process(root);
            var output = renderer.sharedMesh;
            Check(report.FrozenShapes == 1 && output.blendShapeCount == 0 && source.blendShapeCount == 1, "Shape not removed on copy");
            Check(output.GetVertexAttributes().SequenceEqual(source.GetVertexAttributes()), "Vertex layout changed");
            using (var original = UnityEngine.Mesh.AcquireReadOnlyMeshData(source))
            using (var copied = UnityEngine.Mesh.AcquireReadOnlyMeshData(output))
                for (int i = 0; i < source.vertexBufferCount; i++)
                    Check(original[0].GetVertexData<byte>(i).ToArray().SequenceEqual(copied[0].GetVertexData<byte>(i).ToArray()),
                        "Vertex stream bytes changed");
        }

        private static void SeededVertexOrder()
        {
            var method = typeof(GuardProcessor).GetMethod("VertexOrder",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            foreach (int count in new[] { 2, 127, 128, 129, 256, 259, 65539 })
            foreach (int seed in new[] { 0, -43, 7291 })
            {
                var random = new System.Random(seed);
                int[] Shuffle(int start, int length)
                {
                    var values = Enumerable.Range(start, length).ToArray();
                    for (int i = length - 1; i > 0; i--)
                    {
                        int j = random.Next(i + 1);
                        int old = values[i]; values[i] = values[j]; values[j] = old;
                    }
                    return values;
                }
                var expected = Shuffle(0, (count + 127) / 128)
                    .SelectMany(block => Shuffle(block * 128, Math.Min(128, count - block * 128)));
                var actual = (int[])method.Invoke(null, new object[] { count, seed });
                Check(actual.SequenceEqual(expected), "Seeded permutation changed for " + count + " vertices");
            }
        }

        private static void ReorderedStreams()
        {
            const int count = 65539;
            var root = Root();
            root.GetComponent<AvatarBuildObfuscator>().reorderMeshVertices = true;
            var source = Track(new Mesh());
            var vertices = Enumerable.Range(0, count).Select(i => new Vector3(i, i % 5, i % 7)).ToArray();
            source.SetVertexBufferParams(count,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4, 1),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord7, VertexAttributeFormat.UInt16, 2, 2));
            source.SetVertexBufferData(vertices, 0, 0, count, 0);
            for (int stream = 1; stream <= 2; stream++)
                source.SetVertexBufferData(Enumerable.Range(0, count).Select(i => (uint)(i * 137 + stream)).ToArray(),
                    0, 0, count, stream);
            source.subMeshCount = 2;
            source.SetIndices(new[] { 0, 1, 5 }, MeshTopology.Triangles, 0, false);
            source.SetIndices(new[] { 0, 2 }, MeshTopology.Lines, 1, false, 65536);
            for (int i = 0; i < 2; i++)
            {
                var descriptor = source.GetSubMesh(i);
                descriptor.bounds = new Bounds(Vector3.right * (i * 65536), Vector3.one * 20);
                source.SetSubMesh(i, descriptor, MeshUpdateFlags.DontRecalculateBounds);
            }
            var renderer = Renderer(root, "Packed", source);
            var report = Process(root, ProtectionMode.Aggressive);
            var output = renderer.sharedMesh;
            Check(report.ReorderedMeshes == 1 && output != source && output.subMeshCount == 2 &&
                source.indexFormat == IndexFormat.UInt16 && output.indexFormat == IndexFormat.UInt32, report.Summary);
            Check(source.vertices.SequenceEqual(vertices) && output.GetVertexAttributes().SequenceEqual(source.GetVertexAttributes()),
                "Source vertices or packed layout changed");
            var order = output.vertices.Select(p => (int)p.x).ToArray();
            Check(order.Distinct().Count() == count && !order.SequenceEqual(Enumerable.Range(0, count)), "Missing or repeated vertices");
            using (var before = UnityEngine.Mesh.AcquireReadOnlyMeshData(source))
            using (var after = UnityEngine.Mesh.AcquireReadOnlyMeshData(output))
                for (int stream = 0; stream < source.vertexBufferCount; stream++)
                {
                    int stride = source.GetVertexBufferStride(stream);
                    var input = before[0].GetVertexData<byte>(stream).ToArray();
                    var result = after[0].GetVertexData<byte>(stream).ToArray();
                    for (int i = 0; i < count; i++)
                        for (int b = 0; b < stride; b++)
                            Check(result[i * stride + b] == input[order[i] * stride + b], "Packed vertex bytes changed");
                }
            for (int i = 0; i < 2; i++)
                Check(output.GetTopology(i) == source.GetTopology(i) && output.GetSubMesh(i).bounds.Equals(source.GetSubMesh(i).bounds) &&
                    output.GetIndices(i).Select(j => order[j]).SequenceEqual(source.GetIndices(i)), "Submesh association changed");
        }

        private static void ReorderedSharedSkin(bool compact, bool shuffle)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.compactBonePalette = compact;
            marker.renameAssets = !compact;
            marker.reorderMeshVertices = marker.reorderBonePalette = shuffle;
            var mesh = Track(new Mesh());
            var counts = new byte[] { 1, 3, 5, 1, 5, 3, 1, 5, 1 };
            var vertices = Enumerable.Range(0, counts.Length).Select(i => new Vector3(i, i % 2, 0)).ToArray();
            mesh.vertices = vertices;
            mesh.triangles = Enumerable.Range(0, counts.Length).ToArray();
            var indices = compact ? new[] { 1, 3, 4, 5, 7 } : new[] { 0, 1, 2, 3, 4 };
            var poses = Enumerable.Range(0, compact ? 9 : 5).Select(i => Matrix4x4.Translate(Vector3.left * i)).ToArray();
            mesh.bindposes = poses;
            var weights = counts.SelectMany((n, vertex) => Enumerable.Range(0, n).Select(j => new BoneWeight1
            {
                boneIndex = indices[(vertex + j) % 5],
                weight = (j + 1 == n ? (65535 >> j) : (32768 >> j)) / 65535f
            })).ToArray();
            using (var c = new NativeArray<byte>(counts, Allocator.Temp))
            using (var w = new NativeArray<BoneWeight1>(weights, Allocator.Temp)) mesh.SetBoneWeights(c, w);
            var original = mesh.GetAllBoneWeights().ToArray();
            var bounds = mesh.bounds = new Bounds(Vector3.up, Vector3.one * 42);
            var users = new[] { Renderer(root, "Left", mesh), Renderer(root, "Right", mesh) };
            var skeletons = users.Select(user => Enumerable.Range(0, poses.Length).Select(i =>
            {
                var bone = new GameObject(user.name + i).transform;
                bone.SetParent(root.transform, false);
                bone.localPosition = Vector3.right * i;
                return bone;
            }).ToArray()).ToArray();
            for (int u = 0; u < users.Length; u++)
            {
                users[u].bones = skeletons[u];
                users[u].rootBone = skeletons[u][2];
                users[u].localBounds = new Bounds(Vector3.right * u, Vector3.one * (20 + u));
            }
            var localBounds = users.Select(r => r.localBounds).ToArray();
            var report = Process(root, ProtectionMode.Aggressive);
            var output = users[0].sharedMesh;
            Check(report.ReorderedMeshes == (shuffle ? 1 : 0) && report.ReorderedBonePalettes == (shuffle ? 1 : 0) &&
                report.CompactedBonePalettes == (compact ? 1 : 0) && report.RemovedBoneEntries == (compact ? 3 : 0) &&
                output != mesh && users[1].sharedMesh == output && output.bounds.Equals(bounds), report.Summary);
            var oldBones = users[0].bones.Select(b => Array.IndexOf(skeletons[0], b)).ToArray();
            var expected = compact ? new[] { 0, 1, 3, 4, 5, 7 } : indices;
            Check(oldBones.OrderBy(i => i).SequenceEqual(expected) && oldBones.SequenceEqual(expected) != shuffle,
                "Wrong compacted entries or unexpected palette order");
            Check(oldBones[0] == 0 && report.RemappedBoneEntries == oldBones.Where((b, i) => b != i).Count() &&
                output.bindposes.SequenceEqual(oldBones.Select(b => poses[b])), "Padding slot or bind pose changed");
            for (int u = 0; u < users.Length; u++)
                Check(users[u].rootBone == skeletons[u][2] && users[u].bones.SequenceEqual(oldBones.Select(b => skeletons[u][b])) &&
                    users[u].localBounds.Equals(localBounds[u]) && skeletons[u].All(t => t != null && t.parent == root.transform),
                    "Shared skeleton, root, hierarchy or local bounds changed");
            var mapped = output.GetAllBoneWeights().ToArray();
            var mappedCounts = output.GetBonesPerVertex().ToArray();
            int position = 0;
            foreach (var pair in output.vertices.Select((v, i) => new { original = (int)v.x, index = i }))
            {
                int start = counts.Take(pair.original).Sum(n => (int)n);
                Check(mappedCounts[pair.index] == counts[pair.original], "Influence count changed");
                for (int j = 0; j < counts[pair.original]; j++)
                {
                    var value = mapped[position++];
                    Check(oldBones[value.boneIndex] == original[start + j].boneIndex && value.weight == original[start + j].weight,
                        "Influence identity, order or weight changed");
                }
            }
            Check(position == mapped.Length && mesh.bounds.Equals(bounds) && mesh.vertices.SequenceEqual(vertices) && mesh.bindposes.SequenceEqual(poses) &&
                mesh.GetBonesPerVertex().ToArray().SequenceEqual(counts) && mesh.GetAllBoneWeights().ToArray().SequenceEqual(original),
                "Source skinning or vertices changed");
        }

        private static void CompactTwoSlots(bool useSecond)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.renameAssets = marker.reorderBonePalette = false;
            marker.compactBonePalette = true;
            var mesh = Mesh();
            mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = useSecond ? 1 : 0, weight0 = 1 }, 3).ToArray();
            var skin = Renderer(root, "Skin", mesh);
            var other = new GameObject("Anchor").transform;
            other.SetParent(root.transform, false);
            skin.bones = new[] { root.transform, other };
            skin.rootBone = other;
            var before = Baked(skin).vertices;
            var report = Process(root);
            Check(report.RemovedBoneEntries == (useSecond ? 0 : 1) && report.ReorderedBonePalettes == 0 &&
                (skin.sharedMesh == mesh) == useSecond && skin.bones.Length == (useSecond ? 2 : 1) &&
                skin.sharedMesh.bindposeCount == skin.bones.Length && mesh.bindposeCount == 2 &&
                other != null && skin.rootBone == other && skin.bones[0] == root.transform &&
                Difference(before, Baked(skin).vertices) < 1e-6f, report.Summary);
        }

        private static void ExplicitZeroWeight()
        {
            // Native setters can normalize stored weights. Test the raw index contract directly.
            var method = typeof(GuardProcessor).GetMethod("ReferencedPaletteTail",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            using (var weights = new NativeArray<BoneWeight1>(new[] {
                new BoneWeight1 { boneIndex = 4, weight = 1 }, new BoneWeight1 { boneIndex = 2, weight = 0 }
            }, Allocator.Temp))
                Check(((int[])method.Invoke(null, new object[] { weights, 6 })).SequenceEqual(new[] { 2, 4 }),
                    "An explicitly stored zero-weight influence disappeared");
        }

        private static void CompareCompactSkin()
        {
            var root = ComparisonRig(out var source);
            root.GetComponent<AvatarBuildObfuscator>().compactBonePalette = true;
            source.sharedMesh.bindposes = source.sharedMesh.bindposes.Concat(new[] { Matrix4x4.identity }).ToArray();
            source.bones = source.bones.Concat(new[] { source.bones[1] }).ToArray();
            using (var comparison = new BuildComparison())
            {
                var result = comparison.Run(root, ProtectionMode.Aggressive, true);
                Check(result.status == "sample-checks-passed" && result.posedMeshSamples == 3 &&
                    comparison.Obfuscated.GetComponentInChildren<SkinnedMeshRenderer>(true).bones.Length == 3 &&
                    source.bones.Length == 4 && result.sourceMemoryUnchanged && result.sourceFilesUnchanged, JsonUtility.ToJson(result));
            }
        }

        private static void CompactSkinGuard(string scenario)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.compactBonePalette = marker.reorderBonePalette = true;
            var mesh = Mesh();
            var bones = Enumerable.Range(0, 4).Select(i =>
            {
                var bone = new GameObject("Joint" + i).transform;
                bone.SetParent(root.transform, false);
                return bone;
            }).ToArray();
            mesh.bindposes = bones.Select(_ => Matrix4x4.identity).ToArray();
            mesh.boneWeights = new[] { 0, 2, 3 }.Select(i => new BoneWeight { boneIndex0 = i, weight0 = 1 }).ToArray();
            var a = Renderer(root, "Body", mesh);
            var b = Renderer(root, "Part", scenario == "swap" ? Track(Object.Instantiate(mesh)) : mesh);
            a.bones = b.bones = bones;
            a.rootBone = b.rootBone = bones[0];
            switch (scenario)
            {
                case "manual": marker.preserveBonePaletteRenderers = new[] { b }; break;
                case "excluded": marker.excludedRenderers = new[] { b }; break;
                case "ambiguous": new GameObject("Part").transform.SetParent(root.transform, false); break;
                case "cloth": b.gameObject.AddComponent<Cloth>(); break;
                case "incomplete": b.bones = new[] { bones[0] }; break;
                case "unknown": root.AddComponent<UnknownShapeDriver>(); break;
                case "shader": b.sharedMaterial = Track(new Material(Shader.Find("Hidden/Internal-Colored"))); break;
                case "static":
                    var go = new GameObject("Static");
                    go.transform.SetParent(root.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    go.AddComponent<MeshRenderer>();
                    break;
                case "swap":
                    var clip = Track(new AnimationClip());
                    AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Part", typeof(SkinnedMeshRenderer), "m_Mesh"),
                        new[] { new ObjectReferenceKeyframe { value = mesh } });
                    Controller(root, clip);
                    break;
            }
            var second = b.bones;
            var report = Process(root);
            Check(report.CompactedBonePalettes == 0 && report.ReorderedBonePalettes == 0 &&
                a.bones.SequenceEqual(bones) && b.bones.SequenceEqual(second) && a.sharedMesh.bindposeCount == 4 &&
                b.sharedMesh.bindposeCount == 4 && a.sharedMesh.boneWeights.SequenceEqual(mesh.boneWeights),
                scenario + ": " + report.Summary);
        }

        private static void InvalidPaletteWeights()
        {
            var method = typeof(GuardProcessor).GetMethod("ValidPaletteWeights",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            bool Valid(byte count, int index, float weight)
            {
                using (var c = new NativeArray<byte>(new[] { count }, Allocator.Temp))
                using (var w = new NativeArray<BoneWeight1>(new[] { new BoneWeight1 { boneIndex = index, weight = weight } }, Allocator.Temp))
                    return (bool)method.Invoke(null, new object[] { c, w, 3 });
            }
            Check(Valid(1, 0, 1) && !Valid(2, 0, 1) && !Valid(1, -1, 1) && !Valid(1, 3, 1) &&
                !Valid(1, 0, float.NaN) && !Valid(1, 0, float.PositiveInfinity) && !Valid(1, 0, -1),
                "Invalid skinning table accepted or padding slot rejected");
        }

        private static void SynchronizedGroups(ProtectionMode mode)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mergeSynchronizedBlendShapes = true;
            marker.shuffleBlendShapeOrder = true;
            marker.pruneEmptyBlendShapes = true;
            marker.preserveBlendShapes = new[] { "Manual" };
            string[] shapes = { "Upper", "Side", "Middle", "Corner", "Lower", "Manual", "Offset", "Partial" };
            var mesh = Mesh();
            for (int i = 0; i < shapes.Length; i++)
            {
                var dv = new Vector3[3]; var dn = new Vector3[3]; var dt = new Vector3[3];
                dv[i % 3] = new Vector3(i * .01f, .05f, -.03f);
                dn[(i + 1) % 3] = Vector3.right * .01f;
                dt[(i + 2) % 3] = Vector3.up * .02f;
                mesh.AddBlendShapeFrame(shapes[i], 100, dv, dn, dt);
            }
            var skin = Renderer(root, "Face", mesh);
            for (int i = 0; i < shapes.Length; i++) skin.SetBlendShapeWeight(i, i == 6 ? 20 : 10);
            var first = Clip("Face", shapes[0]);
            var second = Clip("Face", shapes[0], "Second");
            for (int i = 0; i < shapes.Length; i++)
            {
                var binding = EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer), "blendShape." + shapes[i]);
                float end = i == 1 || i == 3 ? 76 : 50;
                AnimationUtility.SetEditorCurve(first, binding, AnimationCurve.Linear(0, 0, 1, end));
                if (i != 7) AnimationUtility.SetEditorCurve(second, binding, AnimationCurve.Linear(0, end, 1, 0));
            }
            Controller(root, first).layers[0].stateMachine.AddState("Second").motion = second;
            var before = Baked(skin);
            var report = Process(root, mode);
            var output = skin.sharedMesh;
            Check(report.MergedShapeGroups == 2 && report.MergedShapePairs == 3 && output.blendShapeCount == 5 && report.ShapesAfter == 5 &&
                output.GetBlendShapeIndex("Manual") >= 0, "Expected 3+2 to become two groups, leaving three independent inputs");
            Check(report.RemovedEmptyShapeCurves == 0 && report.RemovedMergedShapeCurves == 6,
                "Redundant synchronized curves were reported as empty shapes");
            var after = Baked(skin);
            Check(Difference(before.vertices, after.vertices) < 1e-5f && Difference(before.normals, after.normals) < 1e-5f &&
                before.tangents.Zip(after.tangents, (x, y) => (x - y).magnitude).Max() < 1e-5f, "Initial pose changed");
            var copies = root.GetComponent<Animator>().runtimeAnimatorController.animationClips;
            foreach (var source in new[] { first, second })
            {
                var original = AnimationUtility.GetCurveBindings(source);
                Check(original.Length == (source == first ? 8 : 7), "Source clip changed");
                var copy = copies.Single(c => AnimationUtility.GetCurveBindings(c).Length == original.Length - 3);
                var bindings = AnimationUtility.GetCurveBindings(copy);
                foreach (var binding in bindings)
                    Check(binding.path == skin.name && output.GetBlendShapeIndex(binding.propertyName.Substring(11)) >= 0,
                        "Invalid binding after group merge");
                foreach (var t in new[] { 0f, .37f, 1f })
                {
                    skin.sharedMesh = mesh;
                    for (int i = 0; i < shapes.Length; i++) skin.SetBlendShapeWeight(i, 0);
                    foreach (var binding in original)
                        skin.SetBlendShapeWeight(mesh.GetBlendShapeIndex(binding.propertyName.Substring(11)),
                            AnimationUtility.GetEditorCurve(source, binding).Evaluate(t));
                    var expected = Baked(skin);
                    skin.sharedMesh = output;
                    for (int i = 0; i < output.blendShapeCount; i++) skin.SetBlendShapeWeight(i, 0);
                    foreach (var binding in bindings)
                        skin.SetBlendShapeWeight(output.GetBlendShapeIndex(binding.propertyName.Substring(11)),
                            AnimationUtility.GetEditorCurve(copy, binding).Evaluate(t));
                    var actual = Baked(skin);
                    Check(Difference(expected.vertices, actual.vertices) < 1e-5f &&
                        Difference(expected.normals, actual.normals) < 1e-5f &&
                        expected.tangents.Zip(actual.tangents, (x, y) => (x - y).magnitude).Max() < 1e-5f,
                        "A grouped curve changed the sampled pose");
                }
            }
            Check(mesh.blendShapeCount == 8, "Source mesh changed");
        }

        private static void ScopedSynchronizedShapes()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mergeSynchronizedBlendShapes = true;
            var clip = Clip("Face", "Upper");
            foreach (string shape in new[] { "Middle", "Lower" })
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer),
                    "blendShape." + shape), AnimationCurve.Linear(0, 0, 1, 50));
            var mesh = Mesh("Upper", "Middle", "Lower");
            var skins = new SkinnedMeshRenderer[3];
            for (int i = 0; i < skins.Length; i++)
            {
                var owner = new GameObject("Owner" + i);
                owner.transform.SetParent(root.transform, false);
                skins[i] = Renderer(owner, "Face", mesh);
                var controller = Controller(owner, clip);
                if (i == 1)
                    controller.layers[0].stateMachine.AddState("Independent").motion = Clip("Face", "Lower", "Independent");
            }
            marker.excludedRenderers = new[] { skins[2] };
            var report = Process(root);
            Check(report.MergedShapeGroups == 2 && report.MergedShapePairs == 3, "Merges leaked across Animator roots");
            for (int i = 0; i < skins.Length; i++)
            {
                var skin = skins[i];
                var runtime = skin.GetComponentInParent<Animator>().runtimeAnimatorController;
                var curves = runtime.animationClips.Select(AnimationUtility.GetCurveBindings).OrderByDescending(x => x.Length).First();
                Check(skin.sharedMesh.blendShapeCount == i + 1 && curves.Length == i + 1 &&
                    curves.All(b => b.path == skin.name && skin.sharedMesh.GetBlendShapeIndex(b.propertyName.Substring(11)) >= 0),
                    "Broken per-root mapping at index " + i);
            }
            Check(mesh.blendShapeCount == 3 && AnimationUtility.GetCurveBindings(clip).Length == 3, "Shared sources changed");
        }

        private static void ProtectedSynchronizedShapes()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mergeSynchronizedBlendShapes = true;
            var skin = Renderer(root, "Body", Mesh("blink", "DriveOne", "DriveTwo", "DriveThree"));
            var clip = Clip("Body", "DriveOne");
            foreach (string name in new[] { "DriveTwo", "DriveThree" })
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer),
                    "blendShape." + name), AnimationCurve.Linear(0, 0, 1, 50));
            Controller(root, clip);
            var report = Process(root, ProtectionMode.Aggressive);
            Check(report.MergedShapeGroups == 0 && skin.sharedMesh.blendShapeCount == 4 &&
                skin.sharedMesh.GetBlendShapeIndex("blink") == 0 && skin.name == "Body", "MMD contract changed");
        }

        private static void SynchronizedShapes(string variant)
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.mergeSynchronizedBlendShapes = true; marker.freezeUnusedBlendShapes = false;
            var mesh = Mesh("DriveLeft", "DriveRight"); var r = Renderer(root, "Body", mesh);
            r.SetBlendShapeWeight(0, 25); r.SetBlendShapeWeight(1, variant == "weights" ? 35 : 25);
            var clip = Clip("Body", "DriveLeft");
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "blendShape.DriveRight"),
                AnimationCurve.Linear(0, 0, 1, variant == "curves" ? 60 : 50));
            var controller = Controller(root, clip);
            if (variant == "missing") controller.layers[0].stateMachine.AddState("Second").motion = Clip("Body", "DriveLeft", "Second");
            if (variant == "manual") marker.preserveBlendShapes = new[] { "DriveLeft" };
            if (variant == "native")
            {
                var d = root.AddComponent<VRCAvatarDescriptor>(); d.lipSync = VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.VisemeBlendShape;
                d.VisemeSkinnedMesh = r; d.VisemeBlendShapes = new[] { "DriveLeft" };
            }
            var expected = Baked(r).vertices; var report = Process(root); bool merge = variant == "equal";
            Check(report.MergedShapePairs == (merge ? 1 : 0) && r.sharedMesh.blendShapeCount == (merge ? 1 : 2), "Wrong merge eligibility: " + variant);
            Check(Difference(expected, Baked(r).vertices) < 1e-6f, "Merging changed initial geometry");
            var mergedMesh = r.sharedMesh;
            if (merge)
                foreach (float weight in new[] { 0f, 13.5f, 50f, 100f })
                {
                    r.sharedMesh = mesh; r.SetBlendShapeWeight(0, weight); r.SetBlendShapeWeight(1, weight); var pose = Baked(r).vertices;
                    r.sharedMesh = mergedMesh;
                    r.SetBlendShapeWeight(0, weight); Check(Difference(pose, Baked(r).vertices) < 1e-6f, "Merged pose differs at " + weight);
                }
            Check(mesh.blendShapeCount == 2 && AnimationUtility.GetCurveBindings(clip).Length == 2, "Source blendshape basis changed");
        }

        private static void VertexIdGuard(string scenario)
        {
            var root = Root();
            var c = root.GetComponent<AvatarBuildObfuscator>();
            c.renameAssets = c.renameGameObjects = false;
            c.reorderMeshVertices = true;
            var mesh = IslandMesh("global");
            var original = mesh.vertices;
            var r = Renderer(root, "Target", mesh);
            var m = Track(new Material(Shader.Find(scenario.StartsWith("fur") ? "Hidden/lilToonFur" : "lilToon")));
            r.sharedMaterial = m;
            var free = Renderer(root, "Free", IslandMesh("global"));
            free.sharedMaterial = Track(new Material(Shader.Find("lilToon")));
            var mask = Track(new Material(Shader.Find("lilToon")));
            mask.SetFloat("_IDMask1", 1);
            mask.SetFloat("_IDMaskIndex1", 1);
            mask.SetFloat("_IDMaskIndex2", 3);
            if (scenario == "mask" || scenario == "uv" || scenario == "mesh") r.sharedMaterial = mask;
            if (scenario == "uv") mask.SetFloat("_IDMaskFrom", 1);
            if (scenario == "compile") m.SetFloat("_IDMaskCompile", 1);
            if (scenario == "fur") m.SetFloat("_FurRandomize", .4f);
            if (scenario == "shared") Renderer(root, "Shared", mesh).sharedMaterial = mask;
            if (scenario == "block" || scenario == "indexed")
            {
                var b = new MaterialPropertyBlock();
                b.SetFloat("_IDMask1", 1);
                if (scenario == "indexed") r.SetPropertyBlock(b, 0);
                else r.SetPropertyBlock(b);
            }
            SkinnedMeshRenderer receiver = null;
            if (scenario == "animated" || scenario == "material" || scenario == "mesh" || scenario == "fur-animated")
            {
                var clip = Track(new AnimationClip());
                if (scenario == "animated" || scenario == "fur-animated")
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Target", typeof(SkinnedMeshRenderer),
                        scenario == "animated" ? "material._IDMask1" : "material._FurRandomize"), AnimationCurve.Linear(0, 0, 1, 1));
                else
                {
                    Mesh swap = IslandMesh("global");
                    if (scenario == "mesh") receiver = Renderer(root, "SwapUser", swap);
                    AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Target",
                        typeof(SkinnedMeshRenderer), scenario == "mesh" ? "m_Mesh" : "m_Materials.Array.data[0]"),
                        new[] { new ObjectReferenceKeyframe { time = 0, value = scenario == "mesh" ? (Object)swap : mask } });
                }
                Controller(root, clip);
            }
            var report = Process(root, ProtectionMode.Aggressive);
            bool eligible = scenario == "default" || scenario == "uv" || scenario == "fur-default";
            Check(report.ReorderedMeshes == (eligible ? 2 : 1), report.Summary);
            Check(mesh.vertices.SequenceEqual(original) && !free.sharedMesh.vertices.SequenceEqual(original), "Source changed or unrelated mesh retained");
            Check(r.sharedMesh.vertices.SequenceEqual(original) != eligible, "Wrong primary order");
            if (receiver != null) Check(receiver.sharedMesh.vertices.SequenceEqual(original), "Reordered an animated replacement");
        }

        private static Tuple<GameObject, SkinnedMeshRenderer, Material, Texture2D> UvFixture()
        {
            var root = Root(); root.GetComponent<AvatarBuildObfuscator>().experimentalUvTransform = true;
            var mesh = Mesh(); mesh.uv = new[] { new Vector2(.02f, .07f), new Vector2(.83f, .04f), new Vector2(.12f, .91f) };
            var r = Renderer(root, "Body", mesh);
            var texture = Track(new Texture2D(8, 8, TextureFormat.RGBA32, true, false));
            texture.SetPixels32(Enumerable.Range(0, 64).Select(i => new Color32((byte)(i * 3), (byte)(255 - i * 3), (byte)(i * 2), (byte)(128 + i))).ToArray());
            texture.Apply(); texture.filterMode = FilterMode.Bilinear;
            var material = Track(new Material(Shader.Find("Unlit/Texture"))); material.mainTexture = texture;
            material.mainTextureScale = new Vector2(1.25f, -.75f); material.mainTextureOffset = new Vector2(.13f, .27f);
            r.sharedMaterial = material;
            return Tuple.Create(root, r, material, texture);
        }

        private static void UvRotation(TextureWrapMode wrap, string shaderName = "Unlit/Texture")
        {
            var fixture = UvFixture(); var root = fixture.Item1; var r = fixture.Item2; var material = fixture.Item3; var source = fixture.Item4;
            material.shader = Shader.Find(shaderName);
            source.wrapMode = wrap; var originalUv = r.sharedMesh.uv;
            var mips = Enumerable.Range(0, source.mipmapCount).Select(i => source.GetPixelData<byte>(i).ToArray()).ToArray();
            var before = UvPixels(root); var report = Process(root); var texture = (Texture2D)r.sharedMaterial.mainTexture; var after = UvPixels(root);
            Check(report.TransformedUvMeshes == 1 && texture != source && r.sharedMaterial != material, "UV transform did not isolate data");
            Check(texture.format == source.format && texture.graphicsFormat == source.graphicsFormat && texture.mipmapCount == source.mipmapCount, "Texture format changed");
            for (int mip = 0; mip < source.mipmapCount; mip++)
            {
                var pixels = texture.GetPixelData<byte>(mip).ToArray(); var old = mips[mip];
                Check(old.SequenceEqual(source.GetPixelData<byte>(mip).ToArray()), "Source mip changed");
                for (int i = 0; i < old.Length; i++) Check(old[i] == pixels[(old.Length / 4 - 1 - i / 4) * 4 + i % 4], "Mip rotation is lossy");
            }
            Check(originalUv.Zip(r.sharedMesh.uv, (a, b) => Vector2.Distance(Vector2.one - a, b)).Max() < 1e-7f, "UV transform wrong");
            int max = before.Zip(after, (a, b) => new[] { Math.Abs(a.r - b.r), Math.Abs(a.g - b.g), Math.Abs(a.b - b.b), Math.Abs(a.a - b.a) }.Max()).Max();
            Check(max <= 2 && before.Any(c => c.r != before[0].r), "GPU output changed or blank: " + max);
        }

        private static void UvUnsupported(string reason)
        {
            var fixture = UvFixture(); var root = fixture.Item1; var r = fixture.Item2;
            if (reason == "manual") root.GetComponent<AvatarBuildObfuscator>().excludeUvRenderers = new Renderer[] { r };
            if (reason == "shader") r.sharedMaterial.shader = Shader.Find("Standard");
            if (reason == "unreadable") fixture.Item4.Apply(false, true);
            if (reason == "mirror-once") fixture.Item4.wrapModeU = TextureWrapMode.MirrorOnce;
            if (reason == "property-block")
            { var block = new MaterialPropertyBlock(); block.SetVector("_MainTex_ST", new Vector4(1, 1, .5f, .5f)); r.SetPropertyBlock(block); }
            if (reason == "animation")
            {
                var clip = Track(new AnimationClip()); AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "material._MainTex_ST.x"), AnimationCurve.Linear(0, 0, 1, 1));
                Controller(root, clip);
            }
            if (reason == "sharing")
            { var second = Renderer(root, "Second", Object.Instantiate(r.sharedMesh)); Track(second.sharedMesh); second.sharedMaterial = fixture.Item3; }
            var uv = r.sharedMesh.uv; var report = Process(root);
            Check(report.TransformedUvMeshes == 0 && r.sharedMesh.uv.SequenceEqual(uv), "Unsupported UV contract changed: " + reason);
        }

        private static Color32[] UvPixels(GameObject root)
        {
            var scene = EditorSceneManager.NewPreviewScene(); var previous = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(128, 128, 24); var cpu = new Texture2D(128, 128, TextureFormat.RGBA32, false);
            var bakedMeshes = new System.Collections.Generic.List<Mesh>();
            try
            {
                var clone = Object.Instantiate(root); UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(clone, scene);
                foreach (var t in clone.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 31;
                foreach (var skin in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var baked = new Mesh(); skin.BakeMesh(baked); bakedMeshes.Add(baked);
                    var go = skin.gameObject; var mats = skin.sharedMaterials;
                    Object.DestroyImmediate(skin); go.AddComponent<MeshFilter>().sharedMesh = baked; go.AddComponent<MeshRenderer>().sharedMaterials = mats;
                }
                var cameraGo = new GameObject("Validation Camera"); UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cameraGo, scene);
                var camera = cameraGo.AddComponent<Camera>(); camera.enabled = false; camera.cullingMask = 1 << 31;
                camera.scene = scene; camera.overrideSceneCullingMask = EditorSceneManager.GetSceneCullingMask(scene);
                camera.orthographic = true; camera.orthographicSize = .65f; camera.transform.position = new Vector3(.5f, .5f, 2); camera.transform.LookAt(new Vector3(.5f, .5f, 0));
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black; camera.targetTexture = rt;
                var lightGo = new GameObject("Validation Light"); UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(lightGo, scene); lightGo.AddComponent<Light>().type = LightType.Directional;
                lightGo.transform.rotation = Quaternion.Euler(0, 180, 0);
                camera.Render(); RenderTexture.active = rt; cpu.ReadPixels(new Rect(0, 0, 128, 128), 0, 0); cpu.Apply(); return cpu.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous; RenderTexture.ReleaseTemporary(rt); Object.DestroyImmediate(cpu); EditorSceneManager.ClosePreviewScene(scene);
                foreach (var mesh in bakedMeshes) Object.DestroyImmediate(mesh);
            }
        }
    }
}
